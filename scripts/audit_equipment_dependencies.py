"""Read-only equipment migration evidence. Author: AAmistAI."""
import argparse
from collections import Counter, defaultdict
from contextlib import closing
import json
import os
from pathlib import Path, PurePosixPath
import posixpath
import re
import sqlite3
import struct
import xml.etree.ElementTree as ET


def normalized(value):
    return posixpath.normpath(value.replace('\\', '/')).lower()


def audit(root, compact, app):
    root = Path(root).resolve()
    files = {}
    duplicate_case = []
    for base in ('objects', 'textures'):
        for directory, _, names in os.walk(root / base):
            for name in names:
                relative = (Path(directory) / name).relative_to(root).as_posix()
                key = normalized(relative)
                if key in files:
                    duplicate_case.append([files[key], relative])
                files[key] = relative

    def resolve(reference, consumer, model=None, material=False, texture=False):
        reference = reference.strip().replace('\\', '/')
        if not reference or reference.startswith('$'):
            return None
        if material and not reference.lower().endswith('.mtl'):
            reference += '.mtl'
        variants = [reference]
        if texture and PurePosixPath(reference).suffix.lower() in ('.tif', '.tiff', '.tga', '.bmp', '.png'):
            variants.append(str(PurePosixPath(reference).with_suffix('.dds')))
        for variant in variants:
            virtual = variant.lstrip('/')
            if virtual.lower().startswith('game/'):
                virtual = virtual[5:]
            if virtual.lower().startswith(('objects/', 'textures/', 'object/')):
                candidates = [virtual]
                if virtual.lower().startswith('object/'):
                    candidates.append('objects/' + virtual[7:])
            else:
                candidates = [str(PurePosixPath(consumer).parent / virtual)]
                if model:
                    candidates.append(str(PurePosixPath(model).parent / virtual))
                candidates.append(virtual)
            for candidate in candidates:
                if normalized(candidate) in files:
                    return files[normalized(candidate)]
        return None

    xml = {}
    errors = []
    interior_boms = []
    extensions = Counter(PurePosixPath(p).suffix.lower() for p in files.values())
    for relative in files.values():
        if PurePosixPath(relative).suffix.lower() in ('.cdf', '.mtl', '.xml', '.chrparams', '.cal'):
            try:
                content = (root / relative).read_text(encoding='utf-8-sig')
                if '\ufeff' in content:
                    interior_boms.append(relative)
                # Match the viewer's existing BOM-tolerant parser, but report
                # the source defect instead of silently calling it clean XML.
                xml[relative] = ET.fromstring(content.replace('\ufeff', ''))
            except (ET.ParseError, OSError, ValueError) as error:
                errors.append({'path': relative, 'error': str(error)})
    material_consumers = defaultdict(list)
    chr_consumers = defaultdict(list)
    texture_consumers = defaultdict(list)
    cdfs = []
    missing = []
    for relative, tree in xml.items():
        if not relative.lower().endswith('.cdf'):
            continue
        model = next((n for n in tree if n.tag.split('}')[-1] == 'Model'), None)
        if model is None:
            missing.append({'cdf': relative, 'kind': 'model-node'})
            continue
        model_path = resolve(model.get('File', ''), relative)
        material_path = resolve(model.get('Material', ''), relative, model_path, material=True)
        if model_path:
            chr_consumers[model_path].append(relative)
        else:
            missing.append({'cdf': relative, 'kind': 'model', 'reference': model.get('File', '')})
        if material_path:
            material_consumers[material_path].append(relative)
        else:
            missing.append({'cdf': relative, 'kind': 'material', 'reference': model.get('Material', '')})
        cdfs.append({'cdf': relative, 'model': model_path, 'material': material_path,
                     'modelReference': model.get('File', ''), 'materialReference': model.get('Material', '')})
    for relative, tree in xml.items():
        if not relative.lower().endswith('.mtl'):
            continue
        for node in tree.iter():
            if node.tag.split('}')[-1] != 'Texture':
                continue
            reference = node.get('File', '')
            path = resolve(reference, relative, texture=True)
            if path:
                texture_consumers[path].append({'material': relative, 'map': node.get('Map', ''), 'reference': reference})
            elif reference and not reference.startswith('$'):
                missing.append({'material': relative, 'kind': 'texture', 'reference': reference})

    wearable = [c for c in cdfs if '/characters/wearables/' in c['cdf'].lower()]
    names = Counter()
    examples = defaultdict(list)
    material_textures = defaultdict(set)
    for path, consumers in texture_consumers.items():
        for consumer in consumers:
            material_textures[consumer['material']].add(path)
    for cdf in wearable:
        stem = PurePosixPath(cdf['cdf']).stem.lower()
        material = cdf['material']
        kind = 'missing' if not material else 'same-name' if PurePosixPath(material).stem.lower() == stem else 'different-name'
        names['material-' + kind] += 1
        if len(examples['material-' + kind]) < 8:
            examples['material-' + kind].append(cdf)
        if not material:
            continue
        textures = material_textures[material]
        for texture in textures:
            tex = PurePosixPath(texture).stem.lower()
            def starts(token):
                return tex == token or tex.startswith(token + '_')
            no_race = re.sub(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_', '', stem)
            no_context = re.sub(r'^[mf]_', '', no_race)
            kind = 'full-cdf-name' if starts(stem) else 'cdf-without-race' if starts(no_race) else 'cdf-without-race-gender' if starts(no_context) else 'other-name'
            names['texture-' + kind] += 1
            if len(examples['texture-' + kind]) < 8:
                examples['texture-' + kind].append({'cdf': cdf['cdf'], 'material': material, 'texture': texture})

    with closing(sqlite3.connect(Path(compact).resolve().as_uri() + '?mode=ro', uri=True)) as db:
        assets = [{'id': i, 'path': p} for i, p in db.execute('SELECT id,path FROM item_assets WHERE path IS NOT NULL')]
        path_columns = [list(row) for row in db.execute("SELECT m.name,p.name,p.type FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type='table' AND (p.name LIKE '%path%' OR p.name LIKE '%file%')")]
        other_db_references = {}
        for table, column, kind in path_columns:
            if table == 'item_assets' or kind.upper() in ('INTEGER', 'FLOAT'):
                continue
            quote = lambda name: '"' + name.replace('"', '""') + '"'
            values = db.execute('SELECT ' + quote(column) + ' FROM ' + quote(table) + ' WHERE ' + quote(column) + ' LIKE ?', ('%wearables%',)).fetchall()
            if values:
                other_db_references[table + '.' + column] = [v[0] for v in values]
    app_summary = {}
    with closing(sqlite3.connect(Path(app).resolve().as_uri() + '?mode=ro', uri=True)) as db:
        for table in ('equipment_baseline', 'equipment_edited', 'equipment_annotations', 'equipment_chr_owners'):
            exists = db.execute('SELECT 1 FROM sqlite_master WHERE name=?', (table,)).fetchone()
            if exists:
                app_summary[table] = db.execute('SELECT COUNT(*) FROM ' + table).fetchone()[0]
        if 'equipment_chr_owners' in app_summary:
            app_summary['owners'] = [json.loads(row[0]) for row in db.execute('SELECT owner_json FROM equipment_chr_owners')]
        if 'equipment_edited' in app_summary:
            app_summary['familyExamples'] = [row[0] for row in db.execute('SELECT family FROM equipment_edited ORDER BY family LIMIT 30')]

    external_refs = []
    external_binary = Counter()
    for base in ('scripts', 'worlds', 'ui'):
        for directory, _, names_in_dir in os.walk(root / base):
            for name in names_in_dir:
                path = Path(directory) / name
                if path.suffix.lower() not in ('.lua', '.txt', '.xml', '.json', '.html', '.lyr', '.g'):
                    continue
                content = path.read_bytes()
                if b'wearables' not in content.lower():
                    continue
                try:
                    text = content.decode('utf-8-sig')
                    if '\0' in text:
                        raise UnicodeError('binary')
                    refs = sorted(set(re.findall(r'''(?:game[/\\])?objects[/\\]characters[/\\]wearables[/\\][^\s<>"'\x00]+''', text, re.I)))
                    external_refs.append({'consumer': path.relative_to(root).as_posix(), 'references': refs})
                except UnicodeError:
                    external_binary[path.suffix.lower()] += 1

    relevant_mtls = {c['material'] for c in wearable if c['material']}
    relevant_models = {c['model'] for c in wearable if c['model']}
    shared_materials = {p: users for p, users in material_consumers.items() if p in relevant_mtls and len(users) > 1}
    shared_models = {p: users for p, users in chr_consumers.items() if p in relevant_models and len(users) > 1}
    binary_material_links = []
    binary_unresolved = []
    binary_layout_errors = []
    for relative in files.values():
        if not relative.lower().endswith(('.chr', '.cgf', '.skin')):
            continue
        try:
            with (root / relative).open('rb') as stream:
                header = stream.read(20)
                if header[:8] != b'CryTek\0\0':
                    raise ValueError('Not CryTek')
                version, table = struct.unpack_from('<II', header, 12)
                if version not in (0x744, 0x745):
                    raise ValueError('Unsupported file version')
                stream.seek(table)
                count, = struct.unpack('<I', stream.read(4))
                if count > 100000:
                    raise ValueError('Invalid chunk count')
                stride = 20 if version == 0x745 else 16
                entries = [struct.unpack('<' + 'I' * (stride // 4), stream.read(stride)) for _ in range(count)]
                for entry in entries:
                    kind, chunk_version, offset, identity = entry[:4]
                    if kind != 0xCCCC0014:
                        continue
                    stream.seek(offset)
                    data = stream.read(min(entry[4] if stride == 20 else 424, 4096))
                    for match in re.finditer(rb'(?:game[/\\])?objects[/\\]characters[/\\]wearables[/\\][A-Za-z0-9_./\\-]+', data, re.I):
                        reference = match[0].decode('ascii')
                        resolved = resolve(reference, relative, material=True)
                        item = {'model': relative, 'reference': reference, 'offset': offset + match.start(),
                                'material': resolved, 'chunkType': hex(kind), 'chunkVersion': hex(chunk_version)}
                        (binary_material_links if resolved else binary_unresolved).append(item)
        except (ValueError, OSError, struct.error) as error:
            binary_layout_errors.append({'model': relative, 'error': str(error)})
    wearable_missing = [m for m in missing if '/characters/wearables/' in (m.get('cdf', '') + m.get('material', '')).lower()]
    wearable_assets = [a for a in assets if '/characters/wearables/' in normalized(a['path'])]
    summary = {'inventoryFiles': len(files), 'extensions': dict(extensions), 'parsedXmlFiles': len(xml),
               'wearableCdfs': len(wearable), 'sharedWearableMaterials': len(shared_materials),
               'sharedWearableModels': len(shared_models), 'naming': dict(names),
               'xmlErrors': len(errors), 'interiorBomFiles': len(interior_boms), 'wearableMissingReferences': len(wearable_missing),
               'compactWearableRows': len(wearable_assets),
               'compactMissingWearablePaths': sum(normalized(a['path']) not in files for a in wearable_assets)}
    return {'summary': summary, 'examples': dict(examples), 'caseDuplicates': duplicate_case,
            'xmlErrors': errors, 'interiorBomFiles': interior_boms, 'missingReferences': wearable_missing, 'cdfs': cdfs,
            'sharedMaterials': shared_materials, 'sharedModels': shared_models,
            'textureConsumers': dict(texture_consumers), 'binaryMaterialLinks': binary_material_links,
            'unresolvedBinaryReferences': binary_unresolved, 'binaryLayoutErrors': binary_layout_errors, 'compactAssets': assets,
            'compactPathColumns': path_columns, 'otherCompactReferences': other_db_references,
            'externalTextReferences': external_refs, 'externalBinaryReferences': dict(external_binary),
            'app': app_summary}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', required=True)
    parser.add_argument('--compact', required=True)
    parser.add_argument('--app', required=True)
    parser.add_argument('--output', required=True)
    args = parser.parse_args()
    report = audit(args.root, args.compact, args.app)
    output = Path(args.output)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(report, indent=2), encoding='utf-8')
    print(json.dumps(report['summary'], indent=2))
