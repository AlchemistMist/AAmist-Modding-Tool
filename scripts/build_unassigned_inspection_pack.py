"""Build a separate, explicitly guessed Blender inspection pack. Author: AAmistAI."""
import json, hashlib, shutil, re, sqlite3, xml.etree.ElementTree as ET
from pathlib import Path
from collections import defaultdict
from equipment_binary_materials import material_fields

SOURCE=Path(r'E:\Mist-texture-remaster\texture-source')
BASE=Path(r'E:\Mist-texture-remaster\asset-folder-structure-change\version 2')
DEST=Path(r'E:\Mist-texture-remaster\temp-looking-at-unassigned-chr')
INPUT=Path('artifacts/wearable-coverage-review/candidate-classification-corrections.json')

def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def context(name):
 m=re.match(r'^(nu|ha|el|fe|dw|wa|wb|fa|da)_([mf])_',name,re.I)
 return (m[1].lower(),m[2].lower()) if m else ('','')
def tokens(name):return set(Path(name).stem.lower().split('_')[2:])
def slot(name):
 m=re.search(r'_(?:[0-9]+)?(ar|hm|gv|pt|bo|bt|cp|sh|ac|eb)',name,re.I)
 return m[1].lower() if m else ''

def main():
 DEST.mkdir(parents=True,exist_ok=True)
 marker=DEST/'.inspection-pack-AAmistAI'
 if any(DEST.iterdir()) and not marker.exists():raise RuntimeError('Destination contains unrelated files; refusing overwrite.')
 marker.write_text('Generated inspection pack; source CHRs are never changed.')
 loc=json.loads((BASE/'asset-index/locators.json').read_text())
 mtls=defaultdict(list);peers=[]
 with sqlite3.connect((BASE/'asset-index/wearable-assets.sqlite3').as_uri()+'?mode=ro',uri=True) as db:
  for fid,name in db.execute("select id,filename from files where stage='source' and extension='.mtl'"):
   mtls[name.lower()].append(Path(loc[fid]['absolute_path']))
  for (table,) in db.execute("select name from sqlite_master where type='table'"):
   if not re.fullmatch(r'(nu|ha|el|fe|dw|wa|wb|fa|da)_[mf]',table):continue
   for name,materials in db.execute('select chr_name,mtl from '+table):
    for mat in json.loads(materials):
     for path in mtls.get(mat.lower(),[]):peers.append((name,path))
 paths=json.loads(INPUT.read_text())['paths']['remaining_nonlod_nonragdoll']
 paths.sort(key=lambda s:(Path(s).name[5:],Path(s).name[3:5],Path(s).name[:2]))
 for directory in ['models','materials','definitions','textures']:(DEST/directory).mkdir(exist_ok=True)
 copied={};records=[];assets=[]
 def texture(ref,material):
  ref=ref.replace('\\','/');v=ref[5:] if ref.lower().startswith('game/') else ref
  candidates=[Path(v)] if Path(v).is_absolute() else [SOURCE/v,material.parent/v]
  if Path(v).suffix.lower() in ['.tif','.tiff','.tga','.png','.bmp']:candidates += [p.with_suffix('.dds') for p in candidates]
  for p in candidates:
   if p.is_file():
    digest=sha(p)
    if digest not in copied:
     dst=DEST/'textures'/(digest[:24]+'_'+p.name)
     shutil.copyfile(p,dst);copied[digest]=dst
    return copied[digest]
  return None
 for i,path in enumerate(paths):
  src=Path(path);name=src.stem;ctx=context(name);fields=[v for _,v in material_fields(src.read_bytes())]
  choices=[]
  for order,value in enumerate(fields):
   for mtl in mtls.get(Path(value.replace('\\','/')).stem.lower()+'.mtl',[]):
    if mtl.is_file():choices.append((10000-order*10+(500 if context(mtl.name)==ctx else 0),mtl,'embedded material-name match'))
  if True:
   for peer,mtl in peers:
    pc=context(peer)
    if pc[1]!=ctx[1] or slot(peer)!=slot(name) or not mtl.is_file():continue
    overlap=len(tokens(peer)&tokens(name));score=overlap*100+(50 if pc[0]==ctx[0] else 0)-abs(len(tokens(peer))-len(tokens(name)))
    choices.append((score,mtl,'similar component-name preview guess: '+peer))
  choices.sort(key=lambda x:(-x[0],str(x[1])))
  warnings=[];selected=None;tree=None;chosen=[]
  for score,mtl,reason in choices:
   try:t=ET.fromstring(mtl.read_text(encoding='utf-8-sig').replace('\ufeff',''))
   except (ET.ParseError,UnicodeError,OSError):continue
   resolved=[];missing=[]
   for parent in t.iter():
    for node in list(parent):
     if node.tag=='Texture':
      tex=texture(node.get('File',''),mtl)
      if tex:node.set('File',tex.relative_to(DEST).as_posix());resolved.append((node.get('Map',''),str(tex)))
      else:missing.append(node.get('File',''));parent.remove(node)
     elif node.tag=='Material' and node.get('File'):
      missing.append('Omitted external material/effect: '+node.get('File'));parent.remove(node)
   if any(kind.lower()=='diffuse' for kind,_ in resolved):
    selected=(score,mtl,reason);tree=t;chosen=resolved;warnings=missing;break
  if tree is None:raise RuntimeError('No usable diffuse/material guess for '+str(src))
  model=DEST/'models'/(name+'.chr')
  if model.exists() and sha(model)!=sha(src):raise RuntimeError('Different existing model: '+name)
  if not model.exists():shutil.copyfile(src,model)
  material=DEST/'materials'/(name+'.mtl');ET.ElementTree(tree).write(material,encoding='utf-8',xml_declaration=True)
  cdf=DEST/'definitions'/(name+'.cdf');definition=ET.Element('CharacterDefinition');ET.SubElement(definition,'Model',File=model.relative_to(DEST).as_posix(),Material=material.relative_to(DEST).as_posix());ET.ElementTree(definition).write(cdf,encoding='utf-8',xml_declaration=True)
  assets.append({'file':cdf.relative_to(DEST).as_posix(),'name':name+' | PREVIEW MATERIAL GUESS','position':[(i%18)*3,(i//18)*3,0],'preview_only':True})
  records.append({'source':str(src),'copied_chr':str(model),'source_sha256':sha(src),'copy_sha256':sha(model),'material_template':str(selected[1]),'match_reason':selected[2],'score':selected[0],'maps':chosen,'omitted_missing_or_effect_links':warnings,'cdf':str(cdf),'material':str(material),'UV_compatibility_verified':False})
  if (i+1)%50==0:print('Prepared',i+1,flush=True)
 collection={'version':1,'name':'Unassigned CHRs - guessed materials, inspection only','game_root':str(DEST),'assets':assets}
 (DEST/'unassigned-chrs.collection').write_text(json.dumps(collection,indent=2))
 # Bare CHR variant is intentionally omitted: CDF wrappers preserve original CHR
 # bytes while supplying a distinct material override for every copied mesh.
 (DEST/'inspection-manifest.json').write_text(json.dumps({'author':'AAmistAI','inspection_only':True,'records':records,'textures':{k:str(v) for k,v in copied.items()}},indent=2))
 (DEST/'README.txt').write_text('INSPECTION ONLY - GUESSED MATERIALS\nImport unassigned-chrs.collection using the ArcheAge collection importer.\n299 original CHRs are copied byte-for-byte. CDF wrappers apply the per-mesh MTLs without patching CHR binaries.\nThe collection lays out the meshes in a grid. Materials and textures are preview guesses, not game-ready bindings. UV fit is not verified.\nCopied textures are shared inside this inspection pack. Missing maps/effects omitted from preview MTLs are recorded in inspection-manifest.json.\nNo source files, client files, sorting data or databases were changed.\n')
 print('FINISHED',len(records),'CHRs, materials and CDF wrappers;',len(copied),'unique texture files',flush=True)
if __name__=='__main__':main()
