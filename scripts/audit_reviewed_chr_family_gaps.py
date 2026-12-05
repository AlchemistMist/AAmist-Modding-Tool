"""Reconcile owner-reviewed CHRs with the saved sorter plan. Read-only inputs.
Author: AAmistAI.
"""
import csv,json,re,sqlite3,os
from pathlib import Path
from collections import defaultdict,Counter
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor
from audit_wearable_coverage import fingerprint

ROOT=Path('.').resolve();GAME=ROOT/'game';BASE=Path(r'E:\Mist-texture-remaster\asset-folder-structure-change\version 2');APP=ROOT/'MistBin/data/app.sqlite3';COMPACT=ROOT/'MistBin/Mist_game_data/db/mist_compact.sqlite3';CSV=Path(r'E:\Downloads\archeage mist sorting loot packs for mob drop equipment - unused chr.csv');OUT=ROOT/'artifacts/reviewed-chr-family-gaps'
PATTERN=re.compile(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_(ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)_(.+)$',re.I)
def read_db(p):return sqlite3.connect(p.as_uri()+'?mode=ro',uri=True)
def normalize(path):return str(Path(path).resolve()).lower()
def key(name):return re.sub(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_','',Path(name).name,flags=re.I).lower()
def slot(name):
 directory=re.search(r'/parts/(hm|ar|gv|pt|bo|bt|cp)/',name.replace('\\','/'),re.I)
 if directory:return 'bo' if directory[1].lower()=='bt' else directory[1].lower()
 name=Path(name).name
 m=re.search(r'_(?:[0-9]+)?(hm|ar|gv|pt|bo|bt|cp|sh|ac|eb)[_0-9]',name,re.I);return ('bo' if m[1].lower()=='bt' else m[1].lower()) if m else ''
def main():
 OUT.mkdir(parents=True,exist_ok=True)
 reviewed=list(csv.DictReader(CSV.open(encoding='utf-8-sig',newline='')));assert len(reviewed)==299
 loc=json.loads((BASE/'asset-index/locators.json').read_text());source_by_name=defaultdict(list)
 with read_db(BASE/'asset-index/wearable-assets.sqlite3') as db:
  db.row_factory=sqlite3.Row
  for r in db.execute("select id,filename,context from files where stage='source' and extension='.chr'"):
   source_by_name[r['filename'].lower()].append(dict(r))
  counterparts=defaultdict(list)
  for table, in db.execute("select name from sqlite_master where type='table'"):
   if not re.fullmatch(r'(nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]',table):continue
   for r in db.execute('select * from '+table):
    if json.loads(r['new_chr_name']):counterparts[key(r['chr_name'])].append(dict(r))
 with read_db(APP) as db:
  db.row_factory=sqlite3.Row;rows=[dict(r) for r in db.execute('select * from equipment_edited')]
 paths=set()
 with read_db(COMPACT) as db:paths.update(r[0].replace('\\','/') for r in db.execute('select path from item_assets where path is not null'))
 for d,_,ns in os.walk(GAME/'objects/characters/wearables'):
  for n in ns:
   if Path(n).suffix.lower() in ('.cdf','.chr','.cgf'):paths.add((Path(d)/n).relative_to(GAME).as_posix())
 # Match EquipmentCatalogue.Scan's CDF-first, one-part-per-entry/context rule.
 cells={}
 for path in sorted(paths,key=lambda p:(0 if p.lower().endswith('.cdf') else 1,p)):
  if Path(path).suffix.lower() not in ('.cdf','.chr','.cgf'):continue
  m=PATTERN.match(Path(path).stem)
  if not m:continue
  token=(m[4].lower(),m[1].lower().replace('wb','wa')+'_'+m[2].lower(),m[3].lower())
  cells.setdefault(token,path)
 available=list(cells.values());lookup=defaultdict(list)
 for path in available:
  for token in [path,Path(path).stem,Path(path).stem[5:]]:lookup[token.lower()].append(path)
 current=[];failures=[]
 for row in rows:
  selected=[]
  for ctx,cell in json.loads(row['source_parts']).items():
   for part in cell['parts']:
    if part['part'] not in ['hm','ar','gv','pt','bo','bt']:selected.append((ctx,part['part'],part['cdf']))
  for part,column in [('hm','head'),('ar','chest'),('gv','gloves'),('pt','legs'),('bo','feet')]:
   for raw in row[column].split(';'):
    raw=raw.strip()
    if not raw:continue
    gender=raw[0] if len(raw)>2 and raw[1]==':' and raw[0] in 'mf' else ''
    token=raw[2:] if gender else raw;token=token.replace('\\','/');found=lookup.get(token.lower(),[])
    if not found and '/' in token and Path(token).suffix.lower() in ('.chr','.cdf','.cgf'):found=[token]
    if not found:failures.append({'family':row['family'],'token':raw,'reason':'unresolved'});continue
    for path in found:
     m=PATTERN.match(Path(path).stem)
     if not m or ('bo' if m[3].lower()=='bt' else m[3].lower())!=part:
      failures.append({'family':row['family'],'token':raw,'reason':'unsupported name/wrong slot'});continue
     if gender and m[2].lower()!=gender:continue
     selected.append((m[1].lower().replace('wb','wa')+'_'+m[2].lower(),part,path))
  for ctx,part,path in dict.fromkeys(selected):current.append({'family':row['family'],'row_id':row['row_id'],'context':ctx,'slot':'bo' if part=='bt' else part,'asset':path})
 def model(path):
  p=GAME/path
  try:
   if p.suffix.lower() in ('.chr','.cgf'):return str(p.resolve()) if p.is_file() else None
   node=ET.fromstring(p.read_text(encoding='utf-8-sig').replace('\ufeff','')).find('Model')
   if node is None:return None
   ref=node.get('File','').replace('\\','/');ref=ref[5:] if ref.lower().startswith('game/') else ref
   target=GAME/ref if ref.lower().startswith('objects/') else p.parent/ref
   return str(target.resolve()) if target.is_file() else None
  except (OSError,ET.ParseError):return None
 unique=sorted({r['asset'] for r in current})
 with ThreadPoolExecutor(max_workers=4) as pool:models=dict(zip(unique,pool.map(model,unique)))
 used=defaultdict(list);coverage=defaultdict(list);by_model_name=defaultdict(set)
 for r in current:
  r['model']=models[r['asset']];coverage[(r['family'],r['context'],r['slot'])].append(r)
  if r['model']:
   k=normalize(r['model']);used[k].append(r);by_model_name[Path(r['model']).name.lower()].add(k)
 generated={r['CDF'].lower():r for r in json.loads((BASE/'reports/family-binding-completion/finalized-plan.json').read_text())['records']}
 old_candidates=json.loads((ROOT/'artifacts/wearable-coverage-review/299-candidates-grouped-without-race.json').read_text());candidate_path={Path(p).name.lower():p for paths in old_candidates.values() for p in paths}
 fp={}
 def fingerprint_cached(p):
  k=normalize(p)
  if k not in fp:fp[k]=fingerprint(Path(p))
  return fp[k]
 results=[]
 families={r['family'] for r in current}
 for owner in reviewed:
  name=owner['name'].lower();src=candidate_path[name];srow=next((x for x in source_by_name[name] if normalize(loc[x['id']]['absolute_path'])==normalize(src)),None)
  ctx=srow['context'] if srow else name[:4];part=slot(src);links=[]
  for sibling in counterparts[key(name)]:
   for target in json.loads(sibling['new_chr_name']):
    for model_path in by_model_name.get(Path(target).name.lower(),[]):
     for r in used[model_path]:
      if r['context'][-1]!=ctx[-1]:continue
      existing=coverage.get((r['family'],ctx,r['slot']),[])
      status='missing_candidate_context_slot' if not existing else 'occupied_by_unproved_generated_binding' if any(e['asset'].lower() in generated and not generated[e['asset'].lower()].get('native_pair_proof') for e in existing) else 'slot_already_occupied'
      a,b=fingerprint_cached(src),fingerprint_cached(model_path)
      identity=next((k for k in ['sha256','material_neutral_sha256','non_material_payload_sha256','shape_candidate_sha256'] if k in a and k in b and a[k]==b[k]),'different_content')
      links.append({'family':r['family'],'slot':r['slot'],'used_context':r['context'],'used_asset':r['asset'],'used_model':r['model'],'source_counterpart':sibling['chr_name'],'candidate_slot_status':status,'candidate_context_current_assets':existing,'candidate_content_relation':identity})
  unique_links={json.dumps(x,sort_keys=True):x for x in links};links=list(unique_links.values())
  comment=owner['comment'];comment_leads=[]
  for family in sorted(families):
   base=re.sub(r'\d+[a-z]?$','',family)
   if re.search(r'(?<![a-z0-9_])'+re.escape(family)+r'(?![a-z0-9_])',comment,re.I):kind='exact_family_name_in_comment'
   elif len(base)>5 and re.search(r'(?<![a-z0-9_])'+re.escape(base)+r'(?![a-z0-9_])',comment,re.I):kind='family_group_name_in_comment'
   else:continue
   existing=coverage.get((family,ctx,part),[])
   comment_leads.append({'family':family,'basis':kind,'slot_present':bool(existing),'current_assets':existing})
  results.append({'review_order':owner['review_order'],'name':owner['name'],'comment':comment,'owner_decision':owner.get('',''),'candidate_context':ctx,'slot':part,'source':src,'same_gender_component_counterparts':links,'comment_family_leads':comment_leads})
  if len(results)%50==0:print('Matched',len(results),flush=True)
 report={'scope':'Saved equipment_edited plan, not unsaved live UI drafts. Same component filename is a lead, not UV/material proof. No inputs changed.','review_csv':str(CSV),'app_database':str(APP),'saved_families':len(rows),'composed_parts':len(current),'unresolved_plan_tokens':failures,'records':results}
 (OUT/'reviewed-family-gap-evidence.json').write_text(json.dumps(report,indent=2));(OUT/'saved-family-parts.json').write_text(json.dumps(current,indent=2))
 summary=Counter()
 for r in results:
  if r['same_gender_component_counterparts']:summary['candidates_with_used_component_named_counterparts']+=1
  statuses={x['candidate_slot_status'] for x in r['same_gender_component_counterparts']}
  for status in statuses:summary[status]+=1
  if any(not x['slot_present'] for x in r['comment_family_leads']):summary['candidates_with_comment_named_family_gaps']+=1
 print(json.dumps({'candidate_summary':dict(summary),'plan_token_failures':len(failures)},indent=2))
if __name__=='__main__':main()
