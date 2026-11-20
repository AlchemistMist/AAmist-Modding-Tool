"""Validate inspection collection through the actual Blender importer. Author: AAmistAI."""
import bpy,sys,json,traceback,hashlib
from pathlib import Path
sys.path.insert(0,str(Path(bpy.utils.user_resource('SCRIPTS'))/'addons'))
import io_scene_archeage as addon
from io_scene_archeage.collection_file import read_collection
root=Path(r'E:\Mist-texture-remaster\temp-looking-at-unassigned-chr')
collection,_=read_collection(root/'unassigned-chrs.collection')
records=[]
for entry in collection['assets']:
 try:
  prepared=addon.prepare_asset(entry['path'],collection['game_root'],preview_only=True)
  imported=addon.build_asset(prepared)
  meshes=[o for o in imported.all_objects if o.type=='MESH']
  if not meshes:raise RuntimeError('No mesh objects imported')
  warnings=[]
  for obj in meshes:
   warnings.extend(json.loads(obj.get('mist_textures','{}')).get('warnings',[]))
  records.append({'name':entry['name'],'ok':True,'meshes':len(meshes),'warnings':sorted(set(warnings))})
 except Exception as e:records.append({'name':entry['name'],'ok':False,'error':str(e),'trace':traceback.format_exc()})
 # This isolated process validates one item at a time to avoid retaining 299
 # decoded texture sets. The real collection importer applies the stored grid.
 for obj in list(bpy.data.objects):bpy.data.objects.remove(obj,do_unlink=True)
 for coll in list(bpy.data.collections):bpy.data.collections.remove(coll)
 for group in [bpy.data.meshes,bpy.data.armatures,bpy.data.materials,bpy.data.images,bpy.data.texts]:
  for item in list(group):
   if item.users==0:group.remove(item)
 if len(records)%50==0:print('CHECKED',len(records),flush=True)
report={'assets':len(records),'passed':sum(r['ok'] for r in records),'failed':sum(not r['ok'] for r in records),'records':records}
(root/'blender-validation.json').write_text(json.dumps(report,indent=2))
print('VALIDATED',report['passed'],'FAILED',report['failed'],flush=True)
if report['failed']:raise RuntimeError('Some inspection assets failed; see blender-validation.json')
