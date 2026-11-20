"""Read-only native asset coverage evidence. Never rewrites models, textures or databases.
Author: AAmistAI.
"""
import argparse
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import sqlite3
import struct
from equipment_binary_materials import material_fields

LOD = re.compile(r"[_.]lod[0-9]+$", re.I)
CONTEXT = re.compile(r"^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_", re.I)
PART = re.compile(r"^(?:nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]_(?:[0-9]+)?(?:ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)[_0-9]", re.I)

def digest(raw):
    return hashlib.sha256(raw).hexdigest()

def chunks(raw):
    if raw[:8] != b'CryTek\0\0' or len(raw)<24:
        raise ValueError('Not a CryTek model')
    version,table=struct.unpack_from('<II',raw,12)
    if version not in (0x744,0x745) or not 20<=table<=len(raw)-4:
        raise ValueError('Unsupported directory')
    count,=struct.unpack_from('<I',raw,table)
    stride=20 if version==0x745 else 16
    if count>100000 or table+4+count*stride>len(raw):
        raise ValueError('Truncated directory')
    entries=[struct.unpack_from('<'+'I'*(stride//4),raw,table+4+i*stride) for i in range(count)]
    bounds=sorted({e[2] for e in entries}|{table,len(raw)})
    following=dict(zip(bounds,bounds[1:]))
    result=[]
    for e in entries:
        kind,revision,offset,identity=e[:4]
        size=e[4] if stride==20 else following.get(offset,offset)-offset
        if offset<20 or size<16 or offset+size>len(raw):
            raise ValueError('Invalid chunk extent')
        result.append((kind,revision,offset,size))
    return result

def fingerprint(path):
    record={'path':str(path),'name':path.name,'lod':bool(LOD.search(path.stem))}
    try:
        raw=path.read_bytes();record.update(bytes=len(raw),sha256=digest(raw))
        fields=material_fields(raw)
        masked=bytearray(raw)
        for offset,_ in fields:masked[offset:offset+128]=bytes(128)
        record['material_neutral_sha256']=digest(masked)
        record['materials']=[value for _,value in fields]
        # Remove only export metadata and material chunks, and normalize directory
        # offsets/IDs by hashing payloads, not their embedded 16-byte headers.
        payloads=[];shape=[];imports=[]
        for kind,revision,offset,size in chunks(raw):
            payload=raw[offset:offset+size]
            embedded=payload[:8]==struct.pack('<II',kind,revision)
            body=payload[16:] if embedded else payload
            if kind==0xCCCC0013:
                imports.extend(x.decode('utf-8','replace') for x in re.findall(rb'[ -~]{6,}',body) if b'.max' in x.lower() or b'.chr' in x.lower() or b'.cgf' in x.lower())
            if kind not in (0xCCCC0013,0xCCCC0014):payloads.append((kind,revision,digest(body)))
            # Positions + index streams + skeleton. Candidate evidence only: UVs,
            # material assignments and node transforms are intentionally excluded.
            if kind==0xCCCC0016 and size>=40:
                stream,n,stride=struct.unpack_from('<III',raw,offset+20)
                if stream in (0,5) and 40+n*stride<=size:
                    shape.append((kind,stream,n,stride,digest(raw[offset+40:offset+40+n*stride])))
            elif kind==0xACDC0000:shape.append((kind,revision,digest(body)))
        record['non_material_payload_sha256']=digest(json.dumps(sorted(payloads)).encode())
        if shape:record['shape_candidate_sha256']=digest(json.dumps(sorted(shape)).encode())
        record['import_hints']=imports[:8]
    except (OSError,ValueError,UnicodeError,struct.error) as exc:record['error']=str(exc)
    return record

def model_files(root):
    for directory,_,names in os.walk(root):
        for name in names:
            if name.lower().endswith('.chr'):yield Path(directory,name)

def main():
    ap=argparse.ArgumentParser();ap.add_argument('--current',required=True);ap.add_argument('--restructure',required=True);ap.add_argument('--loose',required=True);ap.add_argument('--output',required=True)
    args=ap.parse_args();out=Path(args.output);out.mkdir(parents=True,exist_ok=True)
    base=Path(args.restructure).parent
    locators=json.loads((base/'asset-index/locators.json').read_text())
    next_id={v['absolute_path'].lower():k for k,v in locators.items() if v['stage']=='source'}
    db=sqlite3.connect((base/'asset-index/wearable-assets.sqlite3').as_uri()+'?mode=ro',uri=True);db.row_factory=sqlite3.Row
    source={row['id']:dict(row) for row in db.execute("SELECT * FROM files WHERE stage='source' AND extension='.chr'")}
    omissions={r['source_file_id']:dict(r) for r in db.execute('SELECT * FROM omitted_chrs')}
    mapping=json.loads((base/'reports/current-restructure-asset-map.json').read_text())
    mapped=defaultdict(list)
    for row in mapping:
        if row['file_type']=='chr':mapped[row['old_game_path'].lower()].append(row['new_game_path'])
    trees={'current':Path(args.current),'restructure':Path(args.restructure),'loose':Path(args.loose)}
    groups={key:list(model_files(root)) for key,root in trees.items()}
    groups['source']=[Path(locators[k]['absolute_path']) for k in source if k in locators]
    fingerprints={};by_path={}
    for label,paths in groups.items():
        print('Scanning',label,len(paths),flush=True)
        with ThreadPoolExecutor(max_workers=4) as pool:records=list(pool.map(fingerprint,paths))
        fingerprints[label]=records;by_path.update((r['path'].lower(),r) for r in records)
        (out/(label+'-models.json')).write_text(json.dumps(records,indent=2))
        print('Finished',label,'errors',sum('error' in r for r in records),flush=True)
    current=fingerprints['current'];indices={key:defaultdict(list) for key in ['sha256','material_neutral_sha256','non_material_payload_sha256','shape_candidate_sha256']}
    for r in current:
        for key,index in indices.items():
            if key in r:index[r[key]].append(r['path'])
    coverage=[]
    for label in ['source','loose']:
        for r in fingerprints[label]:
            path=Path(r['path']);context=CONTEXT.match(path.name)
            if not context or not PART.match(path.stem):continue
            item={'tree':label,'path':r['path'],'name':r['name'],'lod':r['lod'],'context':context[1].lower()+'_'+context[2].lower(),'import_hints':r.get('import_hints',[])}
            if r['lod']:item['status']='lod_excluded'
            elif 'error' in r:item.update(status='parse_or_read_error',error=r['error'])
            else:
                for key in indices:
                    matches=indices[key].get(r.get(key),[])
                    if matches:
                        item.update(status=key,matches=matches);break
                else:item['status']='no_content_match'
            if label=='source':
                source_id=next_id.get(r['path'].lower())
                if source_id in omissions:item['explicit_omission']=omissions[source_id]
                relative=locators[source_id]['game_relative_path'] if source_id else ''
                item['mapped_targets']=mapped.get(relative.lower(),[])
                item['existing_mapped_targets']=[p for p in item['mapped_targets'] if (trees['current']/p).is_file()]
                item['source_id']=source_id
            else:
                relative=path.relative_to(trees['loose']).as_posix()
                item['mapped_targets']=mapped.get(relative.lower(),[])
                item['existing_mapped_targets']=[p for p in item['mapped_targets'] if (trees['current']/p).is_file()]
            coverage.append(item)
    (out/'coverage.json').write_text(json.dumps(coverage,indent=2))
    current_rel={Path(r['path']).relative_to(trees['current']).as_posix().lower():r for r in current}
    missing_restructure=[];changed_restructure=[]
    for r in fingerprints['restructure']:
        rel=Path(r['path']).relative_to(trees['restructure']).as_posix().lower();now=current_rel.get(rel)
        if not now:missing_restructure.append(rel)
        elif r.get('sha256')!=now.get('sha256'):changed_restructure.append({'path':rel,'material_only':r.get('material_neutral_sha256')==now.get('material_neutral_sha256')})
    candidates=[r for r in coverage if not r['lod'] and r['status'] in ('no_content_match','shape_candidate_sha256') and not r.get('existing_mapped_targets') and not r.get('explicit_omission')]
    summary={'read_only':True,'roots':{k:str(v) for k,v in trees.items()},'inventories':{k:len(v) for k,v in fingerprints.items()},'statuses':{label:dict(Counter(r['status'] for r in coverage if r['tree']==label)) for label in ['source','loose']},'missing_restructure_models':missing_restructure,'changed_restructure_models':changed_restructure,'unrepresented_candidates':len(candidates),'explicit_omission_rows':len(omissions)}
    (out/'candidates.json').write_text(json.dumps(candidates,indent=2));(out/'summary.json').write_text(json.dumps(summary,indent=2));print(json.dumps(summary,indent=2),flush=True)

if __name__=='__main__':
    main()
