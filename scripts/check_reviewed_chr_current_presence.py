"""Context-scoped current mesh presence check. Author: AAmistAI."""
from pathlib import Path
import json
from collections import defaultdict,Counter
from concurrent.futures import ThreadPoolExecutor
from audit_wearable_coverage import fingerprint
ROOT=Path('artifacts/reviewed-chr-family-gaps')
def main():
 report=json.loads((ROOT/'reviewed-family-gap-evidence.json').read_text());parts=json.loads((ROOT/'saved-family-parts.json').read_text());paths=sorted({r['model'] for r in parts if r.get('model') and Path(r['model']).suffix.lower()=='.chr'});print('Current used models',len(paths),flush=True)
 contexts=defaultdict(list)
 for r in parts:
  if r.get('model'):contexts[r['model']].append(r)
 indices=defaultdict(lambda:defaultdict(list));keys=['sha256','material_neutral_sha256','non_material_payload_sha256','shape_candidate_sha256']
 with ThreadPoolExecutor(max_workers=4) as pool:
  for i,r in enumerate(pool.map(lambda p:fingerprint(Path(p)),paths),1):
   for context in {x['context'] for x in contexts[r['path']]}:
    for key in keys:
     if key in r:indices[(context,key)][r[key]].append(r['path'])
   if i%2000==0:print('Checked',i,flush=True)
 results=[]
 for row in report['records']:
  sf=fingerprint(Path(row['source']));matches=[];status='not_matched'
  for key in keys:
   found=indices[(row['candidate_context'],key)].get(sf.get(key),[])
   if found:
    status=key;matches=[{'model':p,'current_uses':contexts[p]} for p in found];break
  results.append({'name':row['name'],'context':row['candidate_context'],'status':status,'matches':matches})
 (ROOT/'current-presence-check.json').write_text(json.dumps(results,indent=2));print(dict(Counter(r['status'] for r in results)),flush=True)
if __name__=='__main__':main()
