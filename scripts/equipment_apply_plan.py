"""Read-only, exact-snapshot Equipment Apply planning. Author: AAmistAI."""
import base64
import copy
import html
from pathlib import Path, PurePosixPath
import re
import uuid
from xml.etree.ElementTree import ParseError

from equipment_apply_io import seal, sha, snapshot, write_json
from equipment_apply_paths import ATTRIBUTE, family_folder, inside, inventory, key, parse, resolve
from equipment_binary_materials import material_fields, rewrite_materials
from equipment_apply_progress import report


PATH_REFERENCE = re.compile(rb'''objects?/characters/wearables/[^\x00\s"'<>;,\)]+''', re.I)


def has_moved_reference(raw, tokens):
    """Extract candidate paths once, rather than rescan a mesh per move."""
    lower = raw.lower().replace(b'\\', b'/')
    if b'wearables' in lower:
        for match in PATH_REFERENCE.finditer(lower):
            try:
                value = match[0].decode('utf-8')
            except UnicodeError:
                continue
            if value.startswith('object/'):
                value = 'objects/' + value[7:]
            if key(value) in tokens:
                return True
    # Static UTF-16 references in otherwise unsupported files are blockers too.
    # Only extract these strings when the marker exists, not on every mesh.
    for marker, pattern, encoding in (
        (b'w\x00e\x00a\x00r\x00a\x00b\x00l\x00e\x00s\x00', rb'(?:[\x20-\x7e]\x00){12,}', 'utf-16-le'),
        (b'\x00w\x00e\x00a\x00r\x00a\x00b\x00l\x00e\x00s', rb'(?:\x00[\x20-\x7e]){12,}', 'utf-16-be')):
        if marker in lower:
            for value in re.findall(pattern, lower):
                if has_moved_reference(value.decode(encoding).encode(), tokens):
                    return True
    return False


def target_cdf(source, piece):
    path = PurePosixPath(source)
    match = re.match(r'^((?:nu|ha|el|fe|dw|wa|wb|fa|da)_[mf])_', path.name, re.I)
    if not match or not re.fullmatch(r'[A-Za-z0-9_]+', piece['PlannedName']):
        raise ValueError('Cannot derive a safe output name for ' + source)
    prefix = 'objects/characters/wearables/'
    if not source.lower().startswith(prefix):
        raise ValueError('Piece is outside wearables: ' + source)
    category = source[len(prefix):].split('/')[0]
    if category not in ('sets', 'unsorted', 'cosplay', 'capes', 'loose'):
        raise ValueError('Unsupported source category: ' + source)
    if category == 'unsorted':
        category = 'capes' if piece['Slot'] == 'cp' else 'sets'
    folder = prefix + category + '/' + family_folder(piece['Family'])
    if category == 'sets':
        folder += '/' + piece['Slot']
    return folder + '/' + match[1] + '_' + piece['PlannedName'] + path.suffix.lower()


class Planner:
    def __init__(self, request):
        self.request = request
        self.root = Path(request['root']).resolve()
        self.app_root = Path(request['appDatabase']).resolve().parent
        self.review_root = self.app_root / 'reviews' / 'equipment-textures'
        self.review_stat = snapshot(self.review_root)
        report('Scanning asset filenames...')
        self.files = inventory(self.root)
        report('Checking the game file snapshot...')
        self.stat = snapshot(self.root)
        self.moves, self.rewrites, self.inputs = {}, {}, {}
        self.xml_bytes = {}
        self.blockers, self.warnings, self.changes = [], [], []
        self.cdfs, self.materials, self.model_consumers = {}, {}, {}
        self.material_consumers = {}
        self.directories = set()

    def read(self, relative):
        if relative in self.xml_bytes:
            return self.xml_bytes[relative]
        data = inside(self.root, relative).read_bytes()
        current = sha(data)
        if relative in self.inputs and self.inputs[relative] != current:
            self.blockers.append('Input changed while preparing the review: ' + relative)
        self.inputs.setdefault(relative, current)
        if relative.lower().endswith(('.cdf', '.mtl')):
            self.xml_bytes[relative] = data
        return data

    def change(self, action, subject, before, after, details=''):
        self.changes.append(dict(Action=action, Subject=subject, Before=str(before), After=str(after), Details=details))

    def move(self, source, destination):
        inside(self.root, source)
        inside(self.root, destination)
        if key(source) == key(destination):
            return
        if key(source) in self.moves and self.moves[key(source)]['target'] != destination:
            self.blockers.append('Conflicting destinations for ' + source)
            return
        self.moves[key(source)] = dict(source=source, target=destination)

    def graph(self):
        for relative in self.files.values():
            if not relative.lower().endswith(('.cdf', '.mtl')):
                continue
            try:
                raw = self.read(relative)
                if not raw and relative.lower().endswith('.cdf') and self.request.get('kind') == 'live-family-preview':
                    continue
                tree = parse(raw)
                if relative.lower().endswith('.mtl'):
                    self.materials[relative] = tree
                    continue
                node = tree.find('Model')
                if node is None:
                    raise ValueError('Missing Model element')
                model = resolve(self.files, node.get('File', ''), relative)
                material = resolve(self.files, node.get('Material', ''), relative, model, material=True)
                self.cdfs[relative] = dict(model=model, material=material)
                if material:
                    self.material_consumers.setdefault(material, []).append(relative)
                if model:
                    self.model_consumers.setdefault(model, []).append(relative)
            except (ValueError, OSError, ParseError) as error:
                # Unknown consumers could contain a reference to a moved file.
                self.blockers.append('Unreadable consumer ' + relative + ': ' + str(error))

    def assignments(self):
        for piece in self.request['assets']:
            if piece['SourceToken'].lower() == piece['PlannedName'].lower():
                for source in piece['SourceFiles']:
                    if key(source) not in self.files:
                        self.warnings.append('Pre-existing unavailable source (not moved): ' + source)
                continue
            if not piece['SourceFiles']:
                self.blockers.append('No source files for changed piece: ' + piece['SourceToken'])
            for source in piece['SourceFiles']:
                source = self.files.get(key(source), source)
                if key(source) not in self.files:
                    self.blockers.append('Missing changed source: ' + source)
                    continue
                if not source.lower().endswith('.cdf'):
                    self.blockers.append('Changed direct model needs a CDF before Apply: ' + source)
                    continue
                try:
                    target = target_cdf(source, piece)
                    self.move(source, target)
                    material = self.cdfs.get(source, {}).get('material')
                    if not material:
                        raise ValueError('Missing material for ' + source)
                    users = self.material_consumers.get(material, [])
                    if len(users) != 1:
                        raise ValueError('MTL is shared; run dedicated-material setup first: ' + material)
                    self.move(material, str(PurePosixPath(target).with_suffix('.mtl')))
                except ValueError as error:
                    self.blockers.append(str(error))

    def live_assignments(self):
        pattern = re.compile(r'^objects/characters/wearables/(?:sets|unsorted|cosplay|capes|loose)/[^/]+(?:/[^/]+)*/((?:nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_(?:hm|ar|gv|pt|bo|bt|cp|sh|ac|eb))_[a-z0-9_]+\.cdf$', re.I)
        for entry in self.request['draftMoves']:
            source, target = entry['source'], entry['target']
            source = self.files.get(key(source), source)
            a, b = pattern.fullmatch(source), pattern.fullmatch(target)
            if not a or not b or a[1].lower() != b[1].lower():
                self.blockers.append('Draft must keep the CDF race, gender and slot: ' + source)
                continue
            if key(source) not in self.files:
                self.blockers.append('Draft source disappeared: ' + source)
                continue
            if key(source) == key(target) and source != target:
                self.blockers.append('Case-only names need a staged rename: ' + source)
                continue
            self.move(source, target)

    def live_link_review(self):
        from contextlib import closing
        from equipment_apply_state import connection
        expected = {key(move['source']): move for move in self.request['draftMoves']}
        by_path = {}
        with closing(connection(self.request['compact'])) as db:
            for asset_id, path in db.execute('SELECT id,path FROM item_assets WHERE path IS NOT NULL'):
                by_path.setdefault(key(path), []).append(asset_id)
        for source, move in self.moves.items():
            selected = expected[source]
            actual = sorted(by_path.get(source, []))
            if selected['status'] not in ('linked', 'unlinked') or actual != sorted(selected['assetIds']):
                self.blockers.append('Compact IDs need review before moving: ' + move['source'])
                continue
            if key(move['target']) not in self.moves and by_path.get(key(move['target'])):
                self.blockers.append('Compact already references the destination: ' + move['target'])
            for asset_id in actual:
                self.change('Compact path', f'item_assets #{asset_id}', move['source'], move['target'], 'Keep the same ID and other fields.')

    def live_dependency_review(self):
        affected = {}
        def maps(material):
            if material not in self.materials:
                return set()
            users = self.material_consumers.get(material, [])
            model = self.cdfs[users[0]]['model'] if len(users) == 1 else None
            result = set()
            for node in self.materials[material].iter('Texture'):
                reference = node.get('File', '')
                found = resolve(self.files, reference, material, model)
                if not found and PurePosixPath(reference).suffix.lower() in ('.tif', '.tiff', '.tga', '.bmp', '.png'):
                    found = resolve(self.files, str(PurePosixPath(reference).with_suffix('.dds')), material, model)
                if found:
                    result.add(found)
            return result

        for source, move in self.moves.items():
            links = self.cdfs.get(move['source'], {})
            for kind in ('model', 'material'):
                path = links.get(kind)
                if path:
                    self.change('Dependency stays', move['source'], path, path,
                                f'{kind.capitalize()} path unchanged in this draft; shared-file handoff is not staged.')
            stem = PurePosixPath(move['source']).stem.lower()
            model = links.get('model')
            if model and PurePosixPath(model).stem.lower() == stem:
                affected.setdefault(model, []).append((move['source'], 0))
            for texture in maps(links.get('material')):
                name = PurePosixPath(texture).stem.lower()
                variants = (stem, stem[3:], stem[5:])
                match = next((index for index, v in enumerate(variants) if name == v or name.startswith(v + '_')), None)
                if match is not None:
                    affected.setdefault(texture, []).append((move['source'], match))

        if not affected:
            return
        users = {path: set(self.model_consumers.get(path, ())) for path in affected}
        wanted = {path for path in affected if not users[path]}
        if wanted:
            for material in self.materials:
                for path in maps(material) & wanted:
                    users[path].update(self.material_consumers.get(material, ()))

        def family(path):
            parts = PurePosixPath(path).parts
            return '/'.join(parts[:5]).lower() if len(parts) >= 6 and parts[3] != 'unsorted' else None

        for asset, named in sorted(affected.items()):
            if len(named) != 1 or family(named[0][0]) is None:
                self.change('Ownership review', asset, ', '.join(sorted(path for path, _ in named)), 'Choice needed',
                            'The draft does not change this asset. More than one piece or an unsorted path implies ownership.')
                continue
            owner, scope = named[0]
            def projected(cdf):
                return self.moves.get(key(cdf), {}).get('target', cdf)
            def context(cdf):
                return PurePosixPath(cdf).stem.lower().split('_')[scope:3]
            candidates = sorted(projected(cdf) for cdf in users[asset] if cdf != owner
                                and family(projected(cdf)) == family(owner) and context(cdf) == context(owner))
            def order(cdf):
                match = re.search(r'([0-9]+)([a-z]?)$', PurePosixPath(cdf).stem, re.I)
                return (int(match[1]), match[2]) if match else (10**9, '')
            candidates.sort(key=order)
            if family(projected(owner)) == family(owner):
                suggestion = 'Check whether the filename should follow the owner reindex'
            elif candidates:
                suggestion = 'Check in-family candidate: ' + candidates[0] if len(candidates) == 1 or order(candidates[0]) < order(candidates[1]) else 'Choose between tied candidates'
            else:
                suggestion = 'Review whether this file should follow the move'
            self.change('Ownership review', asset, owner, suggestion,
                        'Advisory only. Filename and known CDF bindings suggest ownership. No dependency is renamed by this draft.')

    def chrs(self):
        owners = {}
        for owner in self.request.get('owners', []):
            source = self.files.get(key(owner['SourceChr']), owner['SourceChr'])
            cdf = self.files.get(key(owner['OwnerCdf']), owner['OwnerCdf'])
            if self.cdfs.get(cdf, {}).get('model') != source:
                self.blockers.append('Saved CHR owner no longer consumes its CHR: ' + cdf)
                continue
            if source in owners:
                self.blockers.append('CHR has multiple saved owners: ' + source)
            owners[source] = cdf
        for model, consumers in self.model_consumers.items():
            moving = [c for c in consumers if key(c) in self.moves]
            if not moving and model not in owners:
                continue
            named = [c for c in consumers if PurePosixPath(c).stem.lower() == PurePosixPath(model).stem.lower()]
            owner = owners.get(model) or (named[0] if len(named) == 1 else consumers[0] if len(consumers) == 1 else None)
            if owner is None:
                self.blockers.append('Select Make owner for CHR before applying its pieces: ' + model)
                continue
            destination = self.moves.get(key(owner), {}).get('target', owner)
            target = str(PurePosixPath(destination).parent / 'chr' / (PurePosixPath(destination).stem + PurePosixPath(model).suffix.lower()))
            self.move(model, target)

    def textures(self):
        # Identify owners by actual names, not by whichever consumer is visited
        # first. Race-less and gender-less texture stems can have several owners.
        proposals = {}
        material_textures = {}
        for material, tree in self.materials.items():
            users = self.material_consumers.get(material, [])
            model = self.cdfs[users[0]]['model'] if users else None
            paths = set()
            for node in tree.iter('Texture'):
                reference = node.get('File', '')
                if not reference or reference.startswith('$'):
                    continue
                path = resolve(self.files, reference, material, model)
                if path is None and PurePosixPath(reference).suffix.lower() in ('.tif', '.tiff', '.tga', '.bmp', '.png'):
                    path = resolve(self.files, str(PurePosixPath(reference).with_suffix('.dds')), material, model)
                if path:
                    paths.add(path)
                elif key(material) in self.moves:
                    self.warnings.append('Pre-existing missing texture in ' + material + ': ' + reference)
            material_textures[material] = paths
        for cdf, links in self.cdfs.items():
            old_stem = PurePosixPath(cdf).stem
            target = self.moves.get(key(cdf), {}).get('target', cdf)
            new_stem = PurePosixPath(target).stem
            variants = [(old_stem, new_stem)]
            strip_race = lambda s: re.sub(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_', '', s, flags=re.I)
            strip_gender = lambda s: re.sub(r'^[mf]_', '', strip_race(s), flags=re.I)
            variants += [(strip_race(old_stem), strip_race(new_stem)), (strip_gender(old_stem), strip_gender(new_stem))]
            for texture in material_textures.get(links['material'], []):
                name = PurePosixPath(texture).name
                for old, new in variants:
                    if name.lower().startswith(old.lower()) and name[len(old):len(old) + 1] in ('_', '.'):
                        destination = str(PurePosixPath(target).parent / (new + name[len(old):])) if target != cdf else texture
                        proposals.setdefault(texture, set()).add(destination)
                        break
        for source, destinations in proposals.items():
            distinct = {key(d): d for d in destinations}
            if len(distinct) > 1 and any(key(d) != key(source) for d in destinations):
                self.blockers.append('Texture has conflicting owner destinations: ' + source + ' -> ' + ', '.join(sorted(destinations)))
            elif len(distinct) == 1:
                self.move(source, next(iter(distinct.values())))

    def reference(self, value, consumer, material=False, model=None):
        original = html.unescape(value)
        found = resolve(self.files, original, consumer, model, material=material)
        if found is None and PurePosixPath(original).suffix.lower() in ('.tif', '.tiff', '.tga', '.bmp', '.png'):
            found = resolve(self.files, str(PurePosixPath(original).with_suffix('.dds')), consumer, model)
        if not found:
            return None
        mapped = self.moves.get(key(found))
        moving_consumer = key(consumer) in self.moves
        root_reference = original.replace('\\', '/').lower().startswith(('game/', 'objects/', 'object/', 'textures/', '/'))
        if mapped or (moving_consumer and not root_reference):
            target = mapped['target'] if mapped else found
            if material and not PurePosixPath(original).suffix and target.lower().endswith('.mtl'):
                target = target[:-4]
            return target
        return None

    def consumers(self):
        moved_tokens = set(self.moves) | {s[:-4] for s in self.moves if s.endswith('.mtl')}
        for relative in self.files.values():
            extension = PurePosixPath(relative).suffix.lower()
            if extension in ('.cdf', '.mtl'):
                raw = self.read(relative)
                model = self.cdfs.get(relative, {}).get('model')
                if extension == '.mtl':
                    users = self.material_consumers.get(relative, [])
                    model = self.cdfs[users[0]]['model'] if users else None
                def replace(match):
                    value = match[3].decode('utf-8')
                    attribute = match[1].decode('utf-8').split('=')[0].strip()
                    known = attribute in ('File', 'Material', 'Binding', 'Geometry', 'Model')
                    if not known and '/' not in value and '\\' not in value and not re.search(r'\.(?:cdf|chr|cgf|mtl|dds)(?:$|[\s;])', value, re.I):
                        return match[0]
                    new = self.reference(value, relative, material=attribute == 'Material', model=model)
                    if new is None or new == html.unescape(value):
                        return match[0]
                    if not known:
                        self.blockers.append('Moved path occurs in an unsupported XML attribute: ' + relative + ' [' + attribute + ']')
                        return match[0]
                    self.change('Reference', relative, html.unescape(value), new, 'XML attribute ' + attribute)
                    return match[1] + match[2] + html.escape(new, quote=True).encode('utf-8') + match[2]
                rewritten = ATTRIBUTE.sub(replace, raw)
                if rewritten != raw:
                    try:
                        parse(rewritten)
                        self.rewrites[key(relative)] = rewritten
                    except (ParseError, ValueError) as error:
                        self.blockers.append('Cannot verify rewritten XML ' + relative + ': ' + str(error))
            elif extension in ('.chr', '.cgf', '.skin'):
                # Parse only if the model is affected or a material changes. This
                # includes fallback users outside the selected sorter families.
                if not self.moves or self.request.get('kind') == 'live-family-preview':
                    continue
                try:
                    raw = self.read(relative)
                    replacements = {}
                    fields = material_fields(raw)
                    for offset, value in fields:
                        new = self.reference(value, relative, material=True)
                        if new is not None:
                            replacements[value] = new
                    if replacements:
                        rewritten, changes = rewrite_materials(raw, replacements)
                        for old, new, offset in changes:
                            self.change('Binary reference', relative, old, new, 'Validated material field at byte ' + str(offset))
                        self.rewrites[key(relative)] = rewritten
                    remaining = bytearray(raw)
                    for offset, value in fields:
                        remaining[offset:offset + 128] = b'\0' * 128
                    if has_moved_reference(bytes(remaining), moved_tokens):
                        self.blockers.append('Moved path occurs outside a supported binary material field: ' + relative)
                except (ValueError, UnicodeError) as error:
                    self.blockers.append('Cannot validate model ' + relative + ': ' + str(error))

    def unsupported_consumers(self):
        # The local game tree includes scripts and world files, not just wearable
        # files. Unknown formats with a moved path are explicit blockers.
        tokens = set(self.moves) | {s[:-4] for s in self.moves if s.endswith('.mtl')}
        if not tokens:
            return
        for relative in self.stat:
            extension = PurePosixPath(relative).suffix.lower()
            if extension in ('.cdf', '.mtl', '.chr', '.cgf', '.skin', '.dds', '.png', '.jpg', '.tga', '.ttf', '.bmp', '.cur'):
                continue
            with inside(self.root, relative).open('rb') as stream:
                tail = b''
                while True:
                    raw = stream.read(1024 * 1024)
                    if not raw:
                        break
                    if has_moved_reference(tail + raw, tokens):
                        self.blockers.append('Moved path is referenced by an unsupported consumer: ' + relative)
                        break
                    tail = raw[-4096:]

    def finish(self):
        sources = set(self.moves)
        targets = {}
        operations = []
        for source, move in self.moves.items():
            target = key(move['target'])
            if target in targets and targets[target] != source:
                self.blockers.append('Two files would have the same destination: ' + move['target'])
            targets[target] = source
            if target in self.files and target not in sources:
                self.blockers.append('Destination is occupied: ' + move['target'])
            self.change('Move / rename', move['source'], move['source'], move['target'])
        for relative in self.files.values():
            mapped = self.moves.get(key(relative))
            content = self.rewrites.get(key(relative))
            if not mapped and content is None:
                continue
            raw = self.read(relative)
            operations.append(dict(area='game', source=relative, target=mapped['target'] if mapped else relative,
                                   before=sha(raw), after=sha(content if content is not None else raw),
                                   content=base64.b64encode(content).decode('ascii') if content is not None else None))
        for move in self.moves.values():
            folder = PurePosixPath(move['target']).parent
            while str(folder) != '.' and not inside(self.root, str(folder)).is_dir():
                self.directories.add(str(folder))
                folder = folder.parent
        for folder in sorted(self.directories):
            self.change('Create folder', folder, '(absent)', folder)
        return operations

    def build(self):
        live = self.request.get('kind') == 'live-family-preview'
        report('Reading CDF and material dependencies...')
        self.graph()
        if live:
            self.live_assignments()
            self.live_dependency_review()
        else:
            report('Planning saved piece assignments and CHR ownership...')
            self.assignments()
            self.chrs()
            report('Resolving matching texture destinations...')
            self.textures()
        report('Checking all XML and model consumers...')
        self.consumers()
        if live:
            self.warnings.append('Draft scope: CDF and MTL references were checked. Binary, script and world consumers require a full preflight before Apply.')
        else:
            report('Checking scripts, worlds and other asset consumers...')
            self.unsupported_consumers()
        report('Preparing the exact file and database review...')
        operations = self.finish()
        plan_id = uuid.uuid4().hex
        plan = dict(version=2, planId=plan_id, sourceRevision=self.request['revision'],
                    root=str(self.root), compact=str(Path(self.request['compact']).resolve()),
                    appDatabase=str(Path(self.request['appDatabase']).resolve()),
                    backupDirectory=str(self.root / '.mist-equipment-migrations' / ('apply-' + plan_id)),
                    inventory=self.stat, reviewInventory=self.review_stat, inputs=self.inputs, files=operations, tables=[],
                    directories=sorted(self.directories), changes=self.changes,
                    blockers=self.blockers, warnings=self.warnings)
        from equipment_apply_state import add_state
        if live:
            plan['draftOnly'] = True
            self.live_link_review()
        else:
            add_state(self, plan)
        report('Checking that files did not change during preflight...')
        if snapshot(self.root) != self.stat:
            plan['blockers'].append('Game files changed while preparing the review. Generate a fresh plan.')
        if snapshot(self.review_root) != self.review_stat:
            plan['blockers'].append('Texture review files changed while preparing the review. Generate a fresh plan.')
        plan['blockers'] = list(dict.fromkeys(plan['blockers']))
        plan['warnings'] = list(dict.fromkeys(plan['warnings']))
        return plan


def save_plan(request, output):
    plan = Planner(request).build()
    plan['seal'] = seal(plan)
    Path(output).parent.mkdir(parents=True, exist_ok=True)
    write_json(Path(output), plan)
    return plan
