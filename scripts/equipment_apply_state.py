"""Saved sorter and texture-review rebasing for Equipment Apply. Author: AAmistAI."""
import base64
import copy
import csv
from contextlib import closing
import hashlib
import html
import io
import json
from pathlib import Path, PurePosixPath
import re
import sqlite3

from equipment_apply_plan import sha
from setup_cdf_materials import key
from equipment_asset_migration import inside


def quote(name):
    return '"' + name.replace('"', '""') + '"'


def read_table(db, name, columns=None):
    if not db.execute('SELECT 1 FROM sqlite_master WHERE type=? AND name=?', ('table', name)).fetchone():
        return None
    columns = columns or [r[1] for r in db.execute('PRAGMA table_info(' + quote(name) + ')')]
    rows = [dict(zip(columns, r)) for r in db.execute('SELECT ' + ','.join(map(quote, columns)) + ' FROM ' + quote(name))]
    schema = [list(r) for r in db.execute('SELECT type,name,sql FROM sqlite_master WHERE tbl_name=? ORDER BY type,name', (name,))]
    return dict(columns=columns, rows=sort_rows(rows), schema=schema)


def sort_rows(rows):
    return sorted(rows, key=lambda r: json.dumps(r, sort_keys=True))


def connection(path):
    return sqlite3.connect(Path(path).resolve().as_uri() + '?mode=ro', uri=True)


def gender(path):
    match = re.match(r'^(?:nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_', PurePosixPath(path).name, re.I)
    return match[1].lower() if match else ''


def token(path):
    return re.sub(r'^(?:nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_', '', PurePosixPath(path).stem, flags=re.I)


def identity(value, sex=None):
    return sha((value.lower() + (('|' + sex) if sex is not None else '')).encode())


def add_table(planner, plan, area, table, snapshot, after):
    if snapshot is None:
        return
    after = sort_rows(after)
    plan['tables'].append(dict(area=area, table=table, columns=snapshot['columns'], schema=snapshot['schema'], before=snapshot['rows'], after=after))
    if snapshot['rows'] == after:
        return
    triggers = [r[1] for r in snapshot['schema'] if r[0] == 'trigger']
    if triggers:
        plan['blockers'].append('Changed table has unsupported triggers: ' + area + '.' + table + ' [' + ', '.join(triggers) + ']')
    id_column = next((c for c in ('row_id', 'subject_key', 'chr_path', 'id', 'sequence', 'subject_id') if c in snapshot['columns']), snapshot['columns'][0])
    # Every changed value is represented, including source_parts. Composite-key
    # tables such as flags are shown as complete before/after rows.
    if table in ('review_flags',):
        old = {json.dumps(r, sort_keys=True) for r in snapshot['rows']}
        new = {json.dumps(r, sort_keys=True) for r in after}
        for row in sorted(old - new):
            planner.change('Saved data', area + '.' + table, row, '(removed)')
        for row in sorted(new - old):
            planner.change('Saved data', area + '.' + table, '(absent)', row)
        return
    old = {r[id_column]: r for r in snapshot['rows']}
    new = {r[id_column]: r for r in after}
    for ident in sorted(set(old) | set(new), key=str):
        a, b = old.get(ident), new.get(ident)
        subject = area + '.' + table + '[' + str(ident) + ']'
        if a is None or b is None:
            planner.change('Saved data', subject, json.dumps(a), json.dumps(b))
        else:
            for column in snapshot['columns']:
                if a[column] != b[column]:
                    planner.change('Saved data', subject + '.' + column, a[column], b[column])


def baseline_rows(paths, edited, original):
    rows = {}
    fields = ['row_id', 'family', 'set_name', 'ilvl', 'head', 'chest', 'gloves', 'legs', 'feet', 'comment', 'agent_comment', 'action', 'source_parts']
    metadata = {r['family'].lower(): r for r in original}
    metadata.update({r['family'].lower(): r for r in edited})
    regex = re.compile(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_(ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)_(.+)$', re.I)
    for path in sorted(paths, key=lambda p: (not p.lower().endswith('.cdf'), p)):
        if PurePosixPath(path).suffix.lower() not in ('.cdf', '.chr', '.cgf'):
            continue
        match = regex.match(PurePosixPath(path).stem)
        if not match:
            continue
        race, sex, slot, family = match.groups()
        context = race.lower().replace('wb', 'wa') + '_' + sex.lower()
        family_key = family.lower()
        if family_key not in rows:
            row = {c: '' for c in fields}
            row.update(copy.deepcopy(metadata.get(family_key, {})))
            row.update(row_id=family, family=family, source_parts={})
            rows[family_key] = row
        row = rows[family_key]
        parts = row['source_parts'].setdefault(context, {'parts': []})['parts']
        if any(p['part'] == slot.lower() for p in parts):
            continue
        parts.append(dict(part=slot.lower(), cdf=path))
    for row in rows.values():
        parts = [p for cell in row['source_parts'].values() for p in cell['parts']]
        for field, slots in dict(head=['hm'], chest=['ar'], gloves=['gv'], legs=['pt'], feet=['bo', 'bt']).items():
            row[field] = ';'.join(sorted({token(p['cdf']) for p in parts if p['part'] in slots}))
        row['source_parts'] = json.dumps(row['source_parts'], separators=(',', ':'))
    return list(rows.values())


def add_state(planner, plan):
    mapped = lambda p: planner.moves.get(key(p), {}).get('target', p)
    with closing(connection(plan['compact'])) as db:
        assets = read_table(db, 'item_assets', ['id', 'path'])
        if assets is None:
            plan['blockers'].append('Compact DB has no item_assets table')
            return
        after = copy.deepcopy(assets['rows'])
        old_paths = {r['id']: r['path'] for r in assets['rows']}
        for row in after:
            if row['path'] and key(row['path']) in planner.moves:
                row['path'] = mapped(row['path'])
        destinations = {}
        for row in after:
            if row['path']:
                destinations.setdefault(key(row['path']), set()).add(key(old_paths[row['id']]))
        for destination, origins in destinations.items():
            if len(origins) > 1:
                plan['blockers'].append('Compact destination is referenced by different source assets: ' + destination)
        add_table(planner, plan, 'game', 'item_assets', assets, after)
        # Paths outside item_assets are not silently left stale.
        columns = db.execute("SELECT m.name,p.name FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type='table' AND (p.name LIKE '%path%' OR p.name LIKE '%file%') AND m.name<>'item_assets'").fetchall()
        for table, column in columns:
            for (value,) in db.execute('SELECT ' + quote(column) + ' FROM ' + quote(table) + ' WHERE ' + quote(column) + ' LIKE ?', ('%wearables%',)):
                if isinstance(value, str) and key(value) in planner.moves:
                    plan['blockers'].append('Additional compact reference requires support: ' + table + '.' + column + ' = ' + value)
    with closing(connection(plan['appDatabase'])) as db:
        snapshots = {name: read_table(db, name) for name in ('equipment_baseline', 'equipment_edited', 'equipment_annotations', 'equipment_chr_owners', 'review_subjects', 'review_flags', 'review_workflow', 'review_history')}
    for required in ('equipment_baseline', 'equipment_edited'):
        if snapshots[required] is None:
            plan['blockers'].append('Missing saved sorter table: ' + required)
            return
    edited = copy.deepcopy(snapshots['equipment_edited']['rows'])
    request_rows = planner.request.get('rows')
    if request_rows is not None:
        columns = dict(RowId='row_id', Family='family', SetName='set_name', Ilvl='ilvl', Head='head', Chest='chest', Gloves='gloves', Legs='legs', Feet='feet', Comment='comment', AgentComment='agent_comment', Action='action', SourceParts='source_parts')
        expected = sort_rows([{v: r[k] for k, v in columns.items()} for r in request_rows])
        if expected != snapshots['equipment_edited']['rows']:
            plan['blockers'].append('Save changes before Apply. The current sorter does not match the app DB.')
    from equipment_apply_saved_request import export
    saved_assets = export(plan['root'], plan['compact'], plan['appDatabase'])['assets']
    def comparable(pieces):
        return sorted((p['AssetId'], p['RowId'], p['Family'], p['SourceToken'].lower(), p['PlannedName'].lower(), p['Gender'], tuple(sorted(key(f) for f in p['SourceFiles']))) for p in pieces)
    if comparable(saved_assets) != comparable(planner.request['assets']):
        plan['blockers'].append('The saved source index or piece assignments changed. Reopen Equipment Manager and generate a fresh review.')
    # Empty new families can create their destination directory without moving
    # unrelated unsorted files or inventing source paths for missing items.
    known = {r['family'] for r in snapshots['equipment_baseline']['rows']}
    from equipment_apply_plan import family_folder
    for row in edited:
        if row['family'] not in known and not any(p['RowId'] == row['row_id'] and p['SourceFiles'] for p in planner.request['assets']):
            folder = 'objects/characters/wearables/sets/' + family_folder(row['family'])
            if not inside(planner.root, folder).exists():
                if folder not in plan['directories']:
                    plan['directories'].append(folder)
                    planner.change('Create folder', folder, '(absent)', folder, 'New empty family')
    if not planner.moves:
        for name, state in snapshots.items():
            if state is not None:
                add_table(planner, plan, 'app', name, state, state['rows'])
        return

    ids, legacy_candidates = {}, {}
    for piece in planner.request['assets']:
        old, new, sex = piece['SourceToken'], piece['PlannedName'], piece['Gender']
        ids[piece['AssetId']] = identity(new, sex)
        legacy_candidates.setdefault(identity(old), set()).add(identity(new))
    annotation = snapshots['equipment_annotations']
    if annotation:
        notes = copy.deepcopy(annotation['rows'])
        occupied = set()
        for row in notes:
            if row['subject_key'].startswith('asset:'):
                old = row['subject_key'][6:]
                if old in ids:
                    row['subject_key'] = 'asset:' + ids[old]
                elif old in legacy_candidates:
                    targets = legacy_candidates[old]
                    if len(targets) != 1:
                        plan['blockers'].append('Legacy comment has ambiguous gender destinations: ' + old)
                    else:
                        row['subject_key'] = 'asset:' + next(iter(targets))
            if row['subject_key'] in occupied:
                plan['blockers'].append('Comment identity collision: ' + row['subject_key'])
            occupied.add(row['subject_key'])
        add_table(planner, plan, 'app', 'equipment_annotations', annotation, notes)

    by_row = {}
    for piece in planner.request['assets']:
        by_row.setdefault(piece['RowId'], []).append(piece)
    for row in edited:
        parts, core = {}, {k: [] for k in ('head', 'chest', 'gloves', 'legs', 'feet')}
        for piece in by_row.get(row['row_id'], []):
            field = dict(hm='head', ar='chest', gv='gloves', pt='legs', bo='feet').get(piece['Slot'])
            if field:
                core[field].append(piece['Gender'] + ':' + piece['PlannedName'])
            for path in piece['SourceFiles']:
                path = mapped(path)
                match = re.match(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_([^_]+)_', PurePosixPath(path).name, re.I)
                if not match:
                    plan['blockers'].append('Cannot rebase source context: ' + path)
                    continue
                context = match[1].lower().replace('wb', 'wa') + '_' + match[2].lower()
                item = dict(part=match[3].lower(), cdf=path)
                cell = parts.setdefault(context, {'parts': []})['parts']
                if item not in cell:
                    cell.append(item)
        row.update({k: ';'.join(sorted(set(v))) for k, v in core.items()})
        row['source_parts'] = json.dumps(parts, separators=(',', ':'))
    add_table(planner, plan, 'app', 'equipment_edited', snapshots['equipment_edited'], edited)
    available = {mapped(p) for p in planner.files.values() if PurePosixPath(p).suffix.lower() in ('.cdf', '.chr', '.cgf')}
    available.update(r['path'] for r in after if r['path'])
    baseline = baseline_rows(available, edited, snapshots['equipment_baseline']['rows'])
    known_families = {r['family'].lower() for r in snapshots['equipment_baseline']['rows']} | {r['family'].lower() for r in edited}
    assigned_paths = {key(mapped(path)) for p in planner.request['assets'] for path in p['SourceFiles']}
    def belongs_to_saved_plan(row):
        if row['family'].lower() in known_families:
            return True
        parts = json.loads(row['source_parts'])
        paths = {key(p['cdf']) for cell in parts.values() for p in cell['parts']}
        return bool(paths) and paths <= assigned_paths
    # Do not mark newly discovered, unrelated families as already seeded. The
    # normal next store refresh must still be able to expose them as new rows.
    # Planned variant filenames are included because their paths are assigned.
    baseline = [r for r in baseline if belongs_to_saved_plan(r)]
    add_table(planner, plan, 'app', 'equipment_baseline', snapshots['equipment_baseline'], baseline)
    owners = snapshots['equipment_chr_owners']
    if owners:
        result = copy.deepcopy(owners['rows'])
        for row in result:
            value = json.loads(row['owner_json'])
            row['chr_path'] = mapped(row['chr_path'])
            value['ChrPath'] = mapped(value['ChrPath'])
            value['OwnerCdf'] = mapped(value['OwnerCdf'])
            value['OwnerAssetId'] = ids.get(value['OwnerAssetId'], value['OwnerAssetId'])
            row['owner_json'] = json.dumps(value, separators=(',', ':'))
        add_table(planner, plan, 'app', 'equipment_chr_owners', owners, result)
    add_reviews(planner, plan, snapshots, mapped)


def add_reviews(planner, plan, snapshots, mapped):
    subjects = snapshots['review_subjects']
    if subjects is None:
        return
    result = copy.deepcopy(subjects['rows'])
    identities, paths = {}, {}
    for row in result:
        if row['module'] != 'equipment-textures' or mapped(row['path']) == row['path']:
            continue
        old_id, old_path = row['id'], row['path']
        new_path = mapped(old_path)
        new_id = sha((row['module'] + '|' + new_path.replace('\\', '/').lower()).encode())
        identities[old_id] = new_id
        paths[old_path] = new_path
        row.update(id=new_id, path=new_path)
    if len({r['id'] for r in result}) != len(result):
        plan['blockers'].append('Texture-review identity collision')
    add_table(planner, plan, 'app', 'review_subjects', subjects, result)
    for name in ('review_flags', 'review_workflow', 'review_history'):
        state = snapshots[name]
        if state:
            rows = copy.deepcopy(state['rows'])
            for row in rows:
                row['subject_id'] = identities.get(row['subject_id'], row['subject_id'])
            add_table(planner, plan, 'app', name, state, rows)
    if not identities:
        return
    review_dir = 'reviews/equipment-textures/'
    for old, new in identities.items():
        old_path = next(r['path'] for r in subjects['rows'] if r['id'] == old)
        for extension in ('.json', '.svg'):
            source = review_dir + 'annotations/' + old + extension
            path = inside(planner.app_root, source)
            if not path.exists():
                continue
            raw = path.read_bytes()
            target = review_dir + 'annotations/' + new + extension
            if extension == '.json':
                value = json.loads(raw.decode('utf-8-sig'))
                value.update(SubjectId=new, TexturePath=paths[old_path])
                content = json.dumps(value, indent=2).encode()
            else:
                text = raw.decode('utf-8-sig')
                content, count = re.subn(r'(<title>).*?(</title>)', lambda m: m[1] + html.escape(paths[old_path]) + m[2], text, count=1, flags=re.S)
                if count != 1:
                    plan['blockers'].append('Cannot preserve SVG annotation title: ' + source)
                    continue
                content = content.encode()
            app_file(planner, plan, source, target, raw, content)
    for relative in (review_dir + 'texture-review.csv', review_dir + 'texture-review-workflow.json'):
        path = inside(planner.app_root, relative)
        if not path.exists():
            continue
        raw = path.read_bytes()
        if relative.endswith('.csv'):
            reader = csv.DictReader(io.StringIO(raw.decode('utf-8-sig')))
            fieldnames = reader.fieldnames
            rows = list(reader)
            for row in rows:
                row['subject_id'] = identities.get(row.get('subject_id'), row.get('subject_id'))
                row['path'] = paths.get(row.get('path'), row.get('path'))
                for column in ('annotation_svg', 'annotation_json'):
                    value = row.get(column, '')
                    for old, new in identities.items():
                        value = value.replace('annotations/' + old + '.', 'annotations/' + new + '.')
                    if column in row:
                        row[column] = value
            stream = io.StringIO(newline='')
            writer = csv.DictWriter(stream, fieldnames=fieldnames, quoting=csv.QUOTE_ALL, lineterminator='\r\n')
            writer.writeheader()
            writer.writerows(rows)
            content = stream.getvalue().encode('utf-8-sig')
        else:
            values = json.loads(raw.decode('utf-8-sig'))
            for row in values:
                row['Id'] = identities.get(row.get('Id'), row.get('Id'))
                row['Path'] = paths.get(row.get('Path'), row.get('Path'))
            content = json.dumps(values, indent=2).encode('utf-8-sig')
        app_file(planner, plan, relative, relative, raw, content)


def app_file(planner, plan, source, target, raw, content):
    if source != target and inside(planner.app_root, target).exists():
        # Identity swaps are safe only when all destinations are source paths.
        # Conservative blocker for review artifacts avoids overwriting later notes.
        plan['blockers'].append('Review artifact destination is occupied: ' + target)
    plan['files'].append(dict(area='app', source=source, target=target, before=sha(raw), after=sha(content), content=base64.b64encode(content).decode()))
    planner.change('Review artifact', source, source, target, 'Preserve marks and update subject/path metadata')
