"""Export a read-only saved-DB request for offline Apply preflight.

Author: AAmistAI. The UI normally captures this request from EquipmentStore.
This helper permits disk-state investigation without building or starting it.
It never applies the request or saves an open window's unsaved edits.
"""
import argparse
from collections import defaultdict
from contextlib import closing
import json
from pathlib import Path, PurePosixPath
import re

from equipment_apply_state import connection, read_table, identity, gender, token


def export(root, compact, app):
    with closing(connection(app)) as db:
        db.execute('BEGIN')
        baseline = read_table(db, 'equipment_baseline')['rows']
        rows = read_table(db, 'equipment_edited')['rows']
        owners = read_table(db, 'equipment_chr_owners')
    origins = {}
    for row in baseline:
        for cell in json.loads(row['source_parts']).values():
            for part in cell['parts']:
                path = part['cdf'].replace('\\', '/')
                name = token(path)
                origin = origins.setdefault(name.lower(), dict(row=row['row_id'], family=row['family'], files=defaultdict(set)))
                if gender(path):
                    origin['files'][gender(path)].add(path)
    result = []
    for row in rows:
        values = [v.strip() for field in ('head', 'chest', 'gloves', 'legs', 'feet') for v in row[field].split(';') if v.strip()]
        for cell in json.loads(row['source_parts']).values():
            for part in cell['parts']:
                if part['part'] not in ('hm', 'ar', 'gv', 'pt', 'bo', 'bt'):
                    values.append(gender(part['cdf']) + ':' + token(part['cdf']))
        distinct = dict.fromkeys(v.lower() for v in values)
        for value in distinct:
            scope = value[:1] if len(value) > 2 and value[1] == ':' and value[0] in 'mf' else ''
            raw = value[2:] if scope else value
            name = token(raw)
            origin = origins.get(name.lower(), dict(row='', family='', files={}))
            sexes = [scope or gender(raw)] if scope or gender(raw) else list(origin['files']) or ['m', 'f']
            for sex in sexes:
                prefix = name.split('_')[0]
                result.append(dict(AssetId=identity(name, sex), SourceToken=name, OriginalRowId=origin['row'], OriginalFamily=origin['family'],
                                   RowId=row['row_id'], Family=row['family'], Slot='bo' if prefix == 'bt' else prefix,
                                   PlannedName=prefix + '_' + row['family'], SourceFiles=sorted(origin['files'].get(sex, [])), Gender=sex))
    groups = defaultdict(list)
    for piece in result:
        groups[(piece['Gender'], piece['PlannedName'].lower())].append(piece)
    for values in groups.values():
        if len(values) > 1:
            for i, piece in enumerate(sorted(values, key=lambda p: p['SourceToken'].lower())):
                piece['PlannedName'] += '_v' + str(i + 1).zfill(2)
    if len({p['AssetId'] for p in result}) != len(result):
        raise ValueError('Saved data assigns a source piece more than once')
    by_id = {p['AssetId']: p for p in result}
    ownership = []
    for row in (owners or {}).get('rows', []):
        owner = json.loads(row['owner_json'])
        piece = by_id[owner['OwnerAssetId']]
        context = '_'.join(PurePosixPath(owner['OwnerCdf']).name.split('_')[:2])
        ownership.append(dict(SourceChr=owner['ChrPath'], OwnerAssetId=owner['OwnerAssetId'], OwnerCdf=owner['OwnerCdf'], Family=piece['Family'], PlannedFileName=context + '_' + piece['PlannedName'] + '.chr'))
    columns = dict(RowId='row_id', Family='family', SetName='set_name', Ilvl='ilvl', Head='head', Chest='chest', Gloves='gloves', Legs='legs', Feet='feet', Comment='comment', AgentComment='agent_comment', Action='action', SourceParts='source_parts')
    return dict(root=str(Path(root).resolve()), compact=str(Path(compact).resolve()), appDatabase=str(Path(app).resolve()), revision='offline-saved-state',
                assets=result, owners=ownership, rows=[{k: r[v] for k, v in columns.items()} for r in rows])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', required=True)
    parser.add_argument('--compact', required=True)
    parser.add_argument('--app', required=True)
    parser.add_argument('--output', required=True)
    args = parser.parse_args()
    request = export(args.root, args.compact, args.app)
    output = Path(args.output)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(request, indent=2), encoding='utf-8')
    print('Saved assets:', len(request['assets']))
