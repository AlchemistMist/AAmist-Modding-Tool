"""Verify actual CDF links and mesh identity for legacy candidates. Author: AAmistAI."""
from pathlib import Path
import json,xml.etree.ElementTree as ET
from collections import Counter
from audit_wearable_coverage import fingerprint

def resolve(value,consumer,game,material=False):
 value=value.strip().replace('\\','/')
 if not value:return None
 if material and not value.lower().endswith('.mtl'):value+='.mtl'
 if value.lower().startswith('game/'):value=value[5:]
 options=[Path(value)] if Path(value).is_absolute() else [game/value,consumer.parent/value]
 return next((p for p in options if p.is_file()),None)
def main():
 out=Path('artifacts/legacy-chr-consumer-audit');report=json.loads((out/'results.json').read_text())
 paths=json.loads(Path('artifacts/wearable-coverage-review/candidate-classification-corrections.json').read_text())['paths']['remaining_nonlod_nonragdoll'];sources={Path(p).name.lower():Path(p) for p in paths};cache={};results=[]
 for label,data in report['clients'].items():
  seen=set();game=Path(data['root']).parents[1]
  for hit in data['hits']:
   if hit['match_type']!='exact_filename' or Path(hit['consumer']).suffix.lower()!='.cdf':continue
   token=(hit['candidate'],hit['consumer'])
   if token in seen:continue
   seen.add(token);row={'client':label,'candidate':hit['candidate'],'cdf':hit['consumer']}
   try:
    p=Path(hit['consumer']);raw=p.read_bytes();text=raw.decode('utf-16') if raw.startswith((b'\xff\xfe',b'\xfe\xff')) else raw.decode('utf-8-sig')
    t=ET.fromstring(text);models=[m for m in t.iter() if m.tag.split('}')[-1]=='Model' and Path(m.get('File','').replace('\\','/')).name.lower()==hit['candidate']]
    if not models:row['status']='text_reference_not_primary_model';results.append(row);continue
    node=models[0];chr_path=resolve(node.get('File',''),p,game);mtl=resolve(node.get('Material',''),p,game,True)
    row.update(model=str(chr_path) if chr_path else None,material=str(mtl) if mtl else None,model_reference=node.get('File'),material_reference=node.get('Material'))
    if not chr_path:row['status']='missing_referenced_model'
    else:
     if str(chr_path) not in cache:cache[str(chr_path)]=fingerprint(chr_path)
     source=sources[hit['candidate']]
     if str(source) not in cache:cache[str(source)]=fingerprint(source)
     a,b=cache[str(source)],cache[str(chr_path)];row['status']='different_content'
     for key in ['sha256','material_neutral_sha256','non_material_payload_sha256','shape_candidate_sha256']:
      if key in a and key in b and a[key]==b[key]:row['status']=key;break
     if mtl:
      mt=ET.fromstring(mtl.read_text(encoding='utf-8-sig').replace('\ufeff',''))
      row['diffuse_references']=[x.get('File') for x in mt.iter() if x.tag.split('}')[-1]=='Texture' and x.get('Map','').lower()=='diffuse']
   except Exception as exc:row['error']=str(exc)
   results.append(row)
 summary={label:{'exact_CDF_candidates':len({r['candidate'] for r in results if r['client']==label}),'status_counts':dict(Counter(r.get('status','error') for r in results if r['client']==label)),'candidates_with_existing_model_and_explicit_material':len({r['candidate'] for r in results if r['client']==label and r.get('model') and r.get('material')})} for label in report['clients']}
 (out/'verified-cdf-links.json').write_text(json.dumps({'summary':summary,'records':results},indent=2));print(json.dumps(summary,indent=2))
if __name__=='__main__':main()
