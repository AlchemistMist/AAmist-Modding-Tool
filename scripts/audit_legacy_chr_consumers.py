"""Read-only sanity scan for legacy client CHR consumers. Author: AAmistAI."""
from pathlib import Path
from collections import Counter,defaultdict
from concurrent.futures import ThreadPoolExecutor
import json,re,os,hashlib

ROOTS={
 'beta_0_5':Path(r'S:\Archeage\editor servers and clients\Archeage 0.5 Beta\AA 0.5.1.35870 - XLGames - 2014-03-07\game\objects\characters'),
 'trion_1_2':Path(r'S:\Archeage\editor servers and clients\AA 1.2 trion unpacked\game\objects\characters')}
TEXT={'.cdf','.xml','.cal','.chrparams','.txt','.bonelodxml','.animevents','.mtl'}
CHR=re.compile(r'([a-z0-9_][a-z0-9_.-]*\.chr)\b',re.I)
def key(n):return re.sub(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_','',n,flags=re.I).lower()

def main():
 source=Path('artifacts/wearable-coverage-review/candidate-classification-corrections.json')
 names={Path(p).name.lower():p for p in json.loads(source.read_text())['paths']['remaining_nonlod_nonragdoll']}
 by_key=defaultdict(list)
 for n in names:by_key[key(n)].append(n)
 report={'scope':'CHR filename references in extracted text consumer files under the two supplied character roots; not packed archives or binary references','clients':{}}
 for label,root in ROOTS.items():
  if not root.is_dir():raise RuntimeError('Client root unavailable: '+str(root))
  files=[];inventory=Counter();models={};walk_errors=[]
  for directory,_,entries in os.walk(root,onerror=lambda e:walk_errors.append(str(e))):
   for name in entries:
    path=Path(directory,name);ext=path.suffix.lower();inventory[ext]+=1
    if ext in TEXT:files.append(path)
    if ext=='.chr':models.setdefault(name.lower(),[]).append(str(path))
  def scan(p):
   try:
    raw=p.read_bytes()
    text=raw.decode('utf-16') if raw.startswith((b'\xff\xfe',b'\xfe\xff')) else raw.decode('utf-8-sig',errors='replace')
    hits=[]
    for number,line in enumerate(text.splitlines(),1):
     for match in CHR.finditer(line):
      ref=match[1].lower();candidates=by_key.get(key(ref),[])
      for candidate in candidates:
       hits.append({'candidate':candidate,'match_type':'exact_filename' if candidate==ref else 'same_gender_component_name_other_race','referenced_chr':ref,'consumer':str(p),'line':number,'text':line.strip()[:1500],'matching_model_paths':models.get(ref,[])})
    return {'hits':hits}
   except (OSError,UnicodeError) as e:return {'error':str(p)+': '+str(e)}
  hits=[];errors=walk_errors[:]
  print('Scanning',label,len(files),'consumer files',flush=True)
  with ThreadPoolExecutor(max_workers=4) as pool:
   for result in pool.map(scan,files):
    hits.extend(result.get('hits',[]))
    if 'error' in result:errors.append(result['error'])
  exact={r['candidate'] for r in hits if r['match_type']=='exact_filename'}
  related={key(r['candidate']) for r in hits}
  report['clients'][label]={'root':str(root),'inventory':dict(inventory),'consumer_files_scanned':len(files),'errors':errors,'exact_candidate_count':len(exact),'related_gender_name_group_count':len(related),'hits':hits}
  print(label,'exact candidates',len(exact),'related groups',len(related),'errors',len(errors),flush=True)
 out=Path('artifacts/legacy-chr-consumer-audit');out.mkdir(exist_ok=True)
 (out/'results.json').write_text(json.dumps(report,indent=2))
 lines=['LEGACY CHR CONSUMER SANITY CHECK','Read-only. Review CSV and all assets are unchanged.','Exact means matching original filename, not a verified geometry/UV match.','Search covers extracted text consumers, not archived/packed/binary references.','']
 for label,data in report['clients'].items():
  lines += [label, 'Root: '+data['root'],'Consumer files checked: '+str(data['consumer_files_scanned']),'Exact candidate names referenced: '+str(data['exact_candidate_count']),'Same-gender component-name groups referenced: '+str(data['related_gender_name_group_count']),'Read errors: '+str(len(data['errors'])),'']
  for hit in data['hits']:
   if hit['match_type']=='exact_filename':lines += [hit['candidate'],hit['consumer']+':'+str(hit['line']),hit['text'],'']
  if not data['exact_candidate_count']:lines.append('No exact candidate-name references found.')
 (out/'findings.txt').write_text('\n'.join(lines),encoding='utf-8')
 print('Saved',out,flush=True)
if __name__=='__main__':main()
