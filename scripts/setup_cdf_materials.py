"""Give every wearable CDF a dedicated material without replacing source MTLs.

Author: AAmistAI. Defaults to read-only preflight; --apply performs the setup.
Textures, CHRs and databases are never modified.
"""
import argparse
from collections import defaultdict
import hashlib
import html
import json
import os
from pathlib import Path, PurePosixPath
import posixpath
import re
import sys
import uuid
import xml.etree.ElementTree as ET

from equipment_asset_migration import inside, migration_lock, write_json


def key(path):
    return posixpath.normpath(path.replace('\\', '/')).lower()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def parse(data):
    # Match the application's existing handling of interior UTF-8 BOMs.
    return ET.fromstring(data.decode('utf-8-sig').replace('\ufeff', ''))


def inventory(root):
    result = {}
    for base in ('objects', 'textures'):
        for directory, _, names in os.walk(root / base):
            prefix = Path(directory).relative_to(root).as_posix() + '/'
            for name in names:
                relative = prefix + name
                if key(relative) in result:
                    raise ValueError('Case-ambiguous source: ' + relative)
                result[key(relative)] = relative
    return result


def resolve(files, reference, consumer, model=None, material=False):
    ref = reference.strip().replace('\\', '/')
    if not ref or ref.startswith('$'):
        return None
    if material and not ref.lower().endswith('.mtl'):
        ref += '.mtl'
    virtual = ref.lstrip('/')
    if virtual.lower().startswith('game/'):
        virtual = virtual[5:]
    if virtual.lower().startswith(('objects/', 'object/', 'textures/')):
        candidates = [virtual]
        if virtual.lower().startswith('object/'):
            candidates.append('objects/' + virtual[7:])
    else:
        candidates = [str(PurePosixPath(consumer).parent / virtual)]
        if model:
            candidates.append(str(PurePosixPath(model).parent / virtual))
        candidates.append(virtual)
    return next((files[key(c)] for c in candidates if key(c) in files), None)


MODEL = re.compile(rb'<Model\b[^>]*>', re.DOTALL)
MATERIAL = re.compile(rb'''\bMaterial\s*=\s*(["'])(.*?)\1''', re.DOTALL)
ATTRIBUTE = re.compile(rb'''(\b[\w:.-]+\s*=\s*)(["'])(.*?)\2''', re.DOTALL)


def cdf_content(raw, destination):
    models = list(MODEL.finditer(raw))
    if len(models) != 1:
        raise ValueError('CDF must have exactly one Model element')
    model = models[0]
    attributes = list(MATERIAL.finditer(model[0]))
    if len(attributes) != 1:
        raise ValueError('CDF Model must have exactly one Material attribute')
    attribute = attributes[0]
    start, end = model.start() + attribute.start(2), model.start() + attribute.end(2)
    # Only replace the material attribute bytes, retaining formatting and BOMs.
    result = raw[:start] + destination.encode('utf-8') + raw[end:]
    parse(result)
    return result


def material_content(raw, source, destination, files, model):
    parse(raw)
    if PurePosixPath(source).parent == PurePosixPath(destination).parent:
        return raw
    def replace(match):
        value = html.unescape(match[3].decode('utf-8')).replace('\\', '/')
        if not value or value.startswith(('$', '/')) or value.lower().startswith(('game/', 'objects/', 'object/', 'textures/')):
            return match[0]
        # Only path-like values can need relocation. Shader/colour/name fields
        # are deliberately not interpreted as filenames.
        if not PurePosixPath(value).suffix:
            return match[0]
        path = resolve(files, value, source, model)
        if path is None:
            # References to .tif/.tga may intentionally resolve to compiled DDS.
            extension = PurePosixPath(value).suffix.lower()
            if extension in ('.tif', '.tiff', '.tga', '.bmp', '.png'):
                path = resolve(files, str(PurePosixPath(value).with_suffix('.dds')), source, model)
            if path is None:
                if extension in ('.dds', '.tif', '.tiff', '.tga', '.bmp', '.png', '.mtl'):
                    raise ValueError('Cannot safely relocate relative material reference: ' + value + ' in ' + source)
                return match[0]
        escaped = html.escape(path, quote=True).encode('utf-8')
        return match[1] + match[2] + escaped + match[2]
    result = ATTRIBUTE.sub(replace, raw)
    parse(result)
    return result


def prepare(root):
    files = inventory(root)
    cdfs = sorted(p for p in files.values() if p.lower().startswith('objects/characters/wearables/') and p.lower().endswith('.cdf'))
    reserved = {key(str(PurePosixPath(p).with_suffix('.mtl'))) for p in cdfs}
    used = set()
    originals = {}
    materials = {}
    changes = []
    fallback = []
    cross_race = []
    for cdf in cdfs:
        raw = inside(root, cdf).read_bytes()
        tree = parse(raw)
        nodes = [n for n in tree if n.tag == 'Model']
        if len(nodes) != 1:
            raise ValueError('Expected one Model element in ' + cdf)
        node = nodes[0]
        model = resolve(files, node.get('File', ''), cdf)
        source = resolve(files, node.get('Material', ''), cdf, model, material=True)
        if source is None:
            raise ValueError('Missing material for ' + cdf + ': ' + node.get('Material', ''))
        if source not in materials:
            materials[source] = inside(root, source).read_bytes()
        source_bytes = materials[source]
        destination = str(PurePosixPath(cdf).with_suffix('.mtl'))
        content = material_content(source_bytes, source, destination, files, model)
        # Never replace an existing MTL. Different material edits or CHR fallback
        # consumers must retain the original bytes at their original path.
        if key(destination) in files and inside(root, files[key(destination)]).read_bytes() != content:
            stem = str(PurePosixPath(destination).with_suffix(''))
            number = 0
            while True:
                candidate = stem + ('_cdf' if number == 0 else '_cdf_' + str(number)) + '.mtl'
                number += 1
                if key(candidate) in reserved or key(candidate) in used:
                    continue
                if key(candidate) not in files or inside(root, files[key(candidate)]).read_bytes() == content:
                    destination = candidate
                    break
            fallback.append({'cdf': cdf, 'source': source, 'destination': destination})
        if key(destination) in used:
            raise ValueError('Material destination has two owners: ' + destination)
        used.add(key(destination))
        if key(destination) in files:
            destination = files[key(destination)]
        updated = cdf_content(raw, destination)
        race = lambda path: re.match(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_', PurePosixPath(path).name, re.I)
        cr, mr = race(cdf), race(source)
        if cr and mr and cr[1].lower() != mr[1].lower():
            cross_race.append({'cdf': cdf, 'material': source, 'newMaterial': destination})
        if updated != raw or key(destination) not in files:
            originals[cdf] = raw
            changes.append({'cdf': cdf, 'source': source, 'destination': destination,
                            'create': key(destination) not in files,
                            'materialBytes': content, 'cdfBytes': updated})
    return {'totalCdfs': len(cdfs), 'changes': changes, 'originals': originals,
            'materials': materials, 'fallbackDestinations': fallback, 'crossRaceBefore': cross_race}


def public_report(plan):
    return {'totalCdfs': plan['totalCdfs'], 'cdfsToUpdate': len(plan['changes']),
            'materialsToCreate': sum(c['create'] for c in plan['changes']),
            'crossRacePointersBefore': len(plan['crossRaceBefore']),
            'crossRaceExamples': plan['crossRaceBefore'][:10],
            'fallbackDestinations': plan['fallbackDestinations'],
            'changes': [{k: v for k, v in c.items() if not k.endswith('Bytes')} for c in plan['changes']]}


def check(root):
    files = inventory(root)
    users = defaultdict(list)
    cross_race = []
    errors = []
    for relative in files.values():
        if not relative.lower().startswith('objects/characters/wearables/') or not relative.lower().endswith('.cdf'):
            continue
        tree = parse(inside(root, relative).read_bytes())
        node = tree.find('Model')
        if node is None:
            errors.append(relative)
            continue
        material = resolve(files, node.get('Material', ''), relative, material=True)
        if material is None:
            errors.append(relative)
            continue
        users[key(material)].append(relative)
        race = lambda p: re.match(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_', PurePosixPath(p).name, re.I)
        a, b = race(relative), race(material)
        if a and b and a[1].lower() != b[1].lower():
            cross_race.append(relative)
    shared = {p: c for p, c in users.items() if len(c) > 1}
    return {'cdfsChecked': sum(map(len, users.values())), 'sharedMaterials': shared,
            'crossRaceCdfMaterialPointers': cross_race, 'missingMaterials': errors}


def rollback(root, run, journal):
    for relative in journal['createdMaterials']:
        path = inside(root, relative)
        if path.exists() and digest(path.read_bytes()) != journal['materialDigests'][relative]:
            raise ValueError('Created MTL changed after setup; refusing to delete: ' + relative)
    for relative, backup in journal['cdfBackups'].items():
        current = digest(inside(root, relative).read_bytes())
        original = digest((run / backup).read_bytes())
        if current not in (original, journal['cdfDigests'][relative]):
            raise ValueError('CDF edited after setup started; manual recovery required: ' + relative)
    for relative, backup in journal['cdfBackups'].items():
        data = (run / backup).read_bytes()
        if inside(root, relative).read_bytes() == data:
            continue
        temp = inside(root, relative + '.mist-material-restore')
        with temp.open('wb') as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temp, inside(root, relative))
    for relative in journal['cdfBackups']:
        temp = inside(root, relative + '.mist-material-write')
        if temp.exists():
            temp.unlink()
    for relative in journal['createdMaterials']:
        path = inside(root, relative)
        if path.exists():
            if digest(path.read_bytes()) != journal['materialDigests'][relative]:
                raise ValueError('Created MTL changed after interruption; refusing to delete: ' + relative)
            path.unlink()
    journal['status'] = 'rolled-back'
    write_json(run / 'journal.json', journal)


def execute(root, apply=False, report_path=None, fail_at=None):
    root = Path(root).resolve()
    with migration_lock(root) as history:
        for path in history.glob('*/journal.json'):
            state = json.loads(path.read_text(encoding='utf-8'))
            if state['status'] not in ('complete', 'prepared', 'rolled-back'):
                raise ValueError('Unfinished operation must be recovered first: ' + str(path.parent))
        plan = prepare(root)
        report = public_report(plan)
        if report_path:
            Path(report_path).parent.mkdir(parents=True, exist_ok=True)
            write_json(Path(report_path), report)
        if not apply or not plan['changes']:
            return report
        # Snapshot all dependency bytes before any writes; source identities are
        # path-based. Digests here only guard against concurrent local edits.
        for source, expected in plan['materials'].items():
            if inside(root, source).read_bytes() != expected:
                raise ValueError('MTL changed during preflight: ' + source)
        run = history / ('materials-' + uuid.uuid4().hex)
        run.mkdir()
        (run / 'backup').mkdir()
        backups = {}
        for i, (relative, raw) in enumerate(plan['originals'].items()):
            name = 'backup/' + str(i) + '.cdf'
            (run / name).write_bytes(raw)
            backups[relative] = name
        created = [c for c in plan['changes'] if c['create']]
        journal = {'kind': 'dedicated-cdf-materials', 'status': 'prepared', 'root': str(root),
                   'cdfBackups': backups, 'createdMaterials': [c['destination'] for c in created],
                   'materialDigests': {c['destination']: digest(c['materialBytes']) for c in created},
                   'cdfDigests': {c['cdf']: digest(c['cdfBytes']) for c in plan['changes']}}
        write_json(run / 'report.json', report)
        write_json(run / 'journal.json', journal)
        try:
            journal['status'] = 'writing-files'
            write_json(run / 'journal.json', journal)
            # Install every MTL before switching any CDF pointers.
            for entry in plan['changes']:
                if not entry['create']:
                    if inside(root, entry['destination']).read_bytes() != entry['materialBytes']:
                        raise ValueError('Existing destination changed: ' + entry['destination'])
                    continue
                path = inside(root, entry['destination'])
                if path.exists():
                    raise ValueError('Destination appeared after preflight: ' + entry['destination'])
                with path.open('xb') as stream:
                    stream.write(entry['materialBytes'])
                    stream.flush()
                    os.fsync(stream.fileno())
            if fail_at == 'materials':
                raise RuntimeError('Injected failure after material creation')
            for entry in plan['changes']:
                cdf = entry['cdf']
                path = inside(root, cdf)
                if path.read_bytes() != plan['originals'][cdf]:
                    raise ValueError('CDF changed during preflight: ' + cdf)
                temp = inside(root, cdf + '.mist-material-write')
                with temp.open('xb') as stream:
                    stream.write(entry['cdfBytes'])
                    stream.flush()
                    os.fsync(stream.fileno())
                os.replace(temp, path)
            if fail_at == 'cdfs':
                raise RuntimeError('Injected failure after CDF updates')
            validation = check(root)
            if any(validation[k] for k in ('sharedMaterials', 'crossRaceCdfMaterialPointers', 'missingMaterials')):
                raise ValueError('Post-apply validation failed: ' + json.dumps(validation))
            for source, raw in plan['materials'].items():
                if inside(root, source).read_bytes() != raw:
                    raise ValueError('Original material changed: ' + source)
            for entry in plan['changes']:
                if inside(root, entry['destination']).read_bytes() != entry['materialBytes']:
                    raise ValueError('Copied MTL does not match the planned material: ' + entry['destination'])
            report['validation'] = validation
            report['backupDirectory'] = str(run)
            journal['status'] = 'complete'
            write_json(run / 'journal.json', journal)
            write_json(run / 'report.json', report)
            if report_path:
                write_json(Path(report_path), report)
            return report
        except BaseException:
            rollback(root, run, journal)
            raise


def recover(run, completed=False):
    run = Path(run).resolve()
    journal = json.loads((run / 'journal.json').read_text(encoding='utf-8'))
    expected = 'complete' if completed else 'writing-files'
    if journal.get('kind') != 'dedicated-cdf-materials' or journal['status'] != expected:
        raise ValueError('Operation is not in the expected state: ' + expected)
    root = Path(journal['root']).resolve()
    with migration_lock(root):
        rollback(root, run, journal)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root')
    parser.add_argument('--report')
    parser.add_argument('--apply', action='store_true')
    parser.add_argument('--recover')
    parser.add_argument('--restore', help='Undo a completed run, refusing subsequent asset edits')
    args = parser.parse_args()
    try:
        if args.recover or args.restore:
            recover(args.recover or args.restore, completed=bool(args.restore))
            print('Dedicated-material setup rolled back.')
        else:
            if not args.root:
                parser.error('--root is required')
            result = execute(args.root, args.apply, args.report)
            print(json.dumps({k: v for k, v in result.items() if k not in ('changes', 'crossRaceExamples', 'fallbackDestinations')}, indent=2))
        return 0
    except Exception as error:
        print('MATERIAL SETUP FAILED: ' + str(error), file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
