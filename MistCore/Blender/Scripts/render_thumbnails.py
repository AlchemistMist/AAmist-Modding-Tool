"""Incremental, read-only ArcheAge previews through Blender's installed add-on. Author: AAmistAI."""
from pathlib import Path
from datetime import datetime, timezone
import sys, json, hashlib, traceback, os, math
import bpy
from mathutils import Vector
sys.path.insert(0, str(Path(__file__).parent))
from weapon_preview_pose import pose_rotation


def atomic(path, value):
    temp = path.with_name(path.name + '.tmp')
    temp.write_text(json.dumps(value, indent=2), encoding='utf-8')
    temp.replace(path)


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest() if Path(path).is_file() else 'missing'


def file_stamp(path):
    try:
        stat = path.stat()
    except FileNotFoundError:
        return None
    return [stat.st_size, stat.st_mtime_ns // 100] if path.is_file() else None


# Worker scheduling does not change image output. Keep existing image-cache signatures.
# Change this version only when the render algorithm changes.
RENDER_VERSION = '322cb8c49f4e4cc8595e308402f3e36e49b32585b48499792e5ea8f7ba629322'

def main():
    request = json.loads(Path(sys.argv[sys.argv.index('--') + 1]).read_text(encoding='utf-8-sig'))
    root, output = Path(request['gameRoot']).resolve(), Path(request['output']).resolve()
    output.mkdir(parents=True, exist_ok=True)
    (output / 'images').mkdir(exist_ok=True)
    total = sum(len(entry['cells']) for family in request['catalogue']['families'] for entry in family['entries'])
    processed = 0
    counts = dict(rendered=0, reused=0, failed=0, warned=0)
    def progress():
        print('MIST_PROGRESS ' + json.dumps(dict(processed=processed, total=total, **counts)), flush=True)
    progress()
    sys.path.insert(0, str(Path(bpy.utils.user_resource('SCRIPTS')) / 'addons'))
    import io_scene_archeage as addon
    addon_stamp = hashlib.sha256(''.join(digest(p) for p in sorted(Path(addon.__file__).parent.glob('*.py'))).encode()).hexdigest()
    width, height = request.get('width', 240), request.get('height', 300)
    if not (64 <= width <= 2048 and 64 <= height <= 2048): raise ValueError('Preview dimensions must be between 64 and 2048')
    renderer_stamp = RENDER_VERSION + addon_stamp + bpy.app.version_string + str((width, height))
    manifest_path = Path(request.get('manifestFile', output / 'thumbnail-manifest.json'))
    manifest_path.parent.mkdir(parents=True, exist_ok=True)
    base_manifest = Path(request.get('baseManifest', manifest_path))
    manifest = json.loads(base_manifest.read_text()) if base_manifest.is_file() else {}
    if request.get('manifestFile'):
        keys = {cell['jobKey'] for family in request['catalogue']['families'] for entry in family['entries'] for cell in entry['cells'].values()}
        manifest = {key: value for key, value in manifest.items() if key in keys}
    hash_cache = {}
    def file_hash(path):
        path = str(path)
        if path not in hash_cache: hash_cache[path] = digest(path)
        return hash_cache[path]
    def safe(path):
        path = Path(path).resolve()
        if not path.is_relative_to(root): raise ValueError('Dependency is outside the selected game root: ' + str(path))
        return path
    for family in request['catalogue']['families']:
        for entry in family['entries']:
            for context, cell in entry['cells'].items():
                key = cell['jobKey']
                parts_text = json.dumps(cell['parts'], separators=(',', ':'), ensure_ascii=False)
                identity = json.dumps([entry['id'], context, cell['parts']], sort_keys=True)
                old = manifest.get(key, {})
                try:
                    if cell.get('selectionErrors'): raise ValueError('; '.join(cell['selectionErrors']))
                    inputs = [safe(root / p['cdf']) for p in cell['parts']]
                    if not inputs: raise ValueError('No parts selected')
                    pose = cell.get('weaponPose')
                    signature = renderer_stamp
                    weapon_image = None
                    if pose is not None:
                        if (len(inputs) != 1 or not any(inputs[0].is_relative_to(root / 'objects' / folder)
                                                       for folder in ('item', 'holdables'))
                                or len(pose) != 3 or not all(math.isfinite(a) and abs(a) <= 360 for a in pose)
                                or len(key) != 64 or any(c not in '0123456789abcdef' for c in key)):
                            raise ValueError('Invalid weapon thumbnail request')
                        signature += ':weapon-v2:' + json.dumps(pose)
                        weapon_image = 'images/' + key + '.png'
                    published = cell.get('publishedImage')
                    if published:
                        part = cell['parts'][0]['part']
                        if (len(inputs) != 1 or part not in ('ar', 'hm', 'gv', 'pt', 'bo', 'bt', 'cp', 'sh', 'ac', 'eb')
                                or published != f'{part}/{Path(cell["parts"][0]["cdf"]).stem}.png'
                                or not (output / published).resolve().is_relative_to(output)):
                            raise ValueError('Invalid wearable thumbnail path: ' + published)
                    available = [p for p in inputs if p.is_file()]
                    if not available: raise FileNotFoundError('Missing game asset: ' + ', '.join(str(p.relative_to(root)) for p in inputs))
                    if old.get('identity') == identity and old.get('renderer') == signature and old.get('image'):
                        if published or weapon_image:
                            stamps = old.get('dependencyStamps', {})
                            fresh = (old['image'] == (published or weapon_image) and stamps
                                     and all(file_stamp(safe(p)) == stamp for p, stamp in stamps.items()))
                        else:
                            hashes = old.get('dependencies', {})
                            fresh = hashes and all(file_hash(safe(p)) == h for p, h in hashes.items())
                        if fresh and digest(output / old['image']) == old.get('imageHash'):
                            if published: old['compact'] = cell.get('compact')
                            counts['reused'] += 1
                            if old.get('warnings'): counts['warned'] += 1
                            continue
                    bpy.ops.wm.read_factory_settings(use_empty=True)
                    dependencies = set(inputs)
                    warnings = ['Skipped missing game asset: ' + str(p.relative_to(root)) for p in inputs if not p.is_file()]
                    for path in available:
                        before = set(bpy.data.collections)
                        try:
                            prepared = addon.prepare_asset(str(path), str(root), preview_only=True)
                            dependencies.add(safe(prepared['path']))
                            if prepared.get('material_override'): dependencies.add(safe(prepared['material_override']))
                            addon.build_asset(prepared)
                        except FileNotFoundError as exc:
                            for collection in list(bpy.data.collections):
                                if collection not in before:
                                    for obj in list(collection.all_objects): bpy.data.objects.remove(obj, do_unlink=True)
                                    bpy.data.collections.remove(collection)
                            # Watch the missing dependency so a restored file invalidates this preview.
                            if exc.filename: dependencies.add(safe(exc.filename))
                            warnings.append(f'Skipped {path.name}: missing file {exc.filename or exc}')
                    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH' and not o.hide_render]
                    if not meshes: raise ValueError('Importer produced no visible mesh')
                    bindings = []
                    for obj in meshes:
                        info = json.loads(obj.get('mist_textures', '{}'))
                        warnings.extend(info.get('warnings', []))
                        if info.get('material_path'): dependencies.add(safe(info['material_path']))
                        for candidate in info.get('material_candidates', []): dependencies.add(safe(candidate))
                        for tex in info.get('maps', []):
                            for candidate in tex.get('candidates', []): dependencies.add(safe(candidate))
                            if tex.get('resolved'): dependencies.add(safe(tex['resolved']))
                            if published:
                                bindings.append(dict(mesh=obj.name, **tex))
                    # Missing textures/materials are warnings. Keep the imported geometry visible.
                    bpy.context.view_layer.update()
                    corners = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
                    lo = Vector(tuple(min(p[i] for p in corners) for i in range(3)))
                    hi = Vector(tuple(max(p[i] for p in corners) for i in range(3)))
                    center = (lo + hi) / 2
                    scene = bpy.context.scene
                    camera = bpy.data.cameras.new('Equipment preview camera'); camera.type = 'ORTHO'
                    camera.ortho_scale = max(hi.z-lo.z, (hi.x-lo.x)*height/width, .05)*1.12
                    obj = bpy.data.objects.new('Equipment preview camera', camera); scene.collection.objects.link(obj)
                    obj.location = center + Vector((.18, 5, .15))
                    obj.rotation_euler = (center-obj.location).to_track_quat('-Z','Y').to_euler(); scene.camera = obj
                    if pose is not None:
                        rotation = pose_rotation(pose)
                        direction = rotation @ Vector((0, 0, 1))
                        obj.rotation_mode = 'QUATERNION'
                        obj.rotation_quaternion = rotation
                        obj.location = center + direction * (max((hi-lo).length, 1) + 5)
                        projected = [rotation.inverted() @ (p-center) for p in corners]
                        extents = [max(p[i] for p in projected)-min(p[i] for p in projected) for i in range(2)]
                        camera.ortho_scale = max(extents[0], extents[1]*width/height, .05)*1.12
                        right, up = (rotation @ Vector(v) for v in ((1, 0, 0), (0, 1, 0)))
                        obj.location += right * ((max(p.x for p in projected)+min(p.x for p in projected))/2)
                        obj.location += up * ((max(p.y for p in projected)+min(p.y for p in projected))/2)
                    scene.render.engine = 'BLENDER_WORKBENCH'
                    if os.environ.get('MIST_RENDER_THREADS'):
                        scene.render.threads_mode = 'FIXED'
                        scene.render.threads = int(os.environ['MIST_RENDER_THREADS'])
                    scene.display.shading.light = 'STUDIO'; scene.display.shading.color_type = 'TEXTURE'
                    scene.display.shading.show_shadows = False; scene.display.shading.show_cavity = False
                    scene.render.resolution_x = width; scene.render.resolution_y = height; scene.render.resolution_percentage = 100
                    scene.render.film_transparent = True
                    if published:
                        relative = published
                        source_record = dict(cdf=cell['parts'][0]['cdf'], compact=cell.get('compact'),
                                             mapBindings=bindings,
                                             dependencyStamps={str(p): file_stamp(p) for p in sorted(dependencies)})
                    elif weapon_image:
                        relative = weapon_image
                        source_record = dict(dependencyStamps={str(p): file_stamp(p) for p in sorted(dependencies)})
                    else:
                        hashes = {str(p): file_hash(p) for p in sorted(dependencies)}
                        thumb_key = hashlib.sha256(json.dumps([renderer_stamp, identity, hashes], sort_keys=True).encode()).hexdigest()
                        relative = 'images/' + thumb_key + '.png'
                        source_record = dict(dependencies=hashes)
                    target = output / relative
                    target.parent.mkdir(parents=True, exist_ok=True)
                    temp = target.with_suffix('.tmp.png')
                    scene.render.filepath = str(temp); scene.render.image_settings.file_format = 'PNG'; scene.render.image_settings.color_mode = 'RGBA'
                    bpy.ops.render.render(write_still=True)
                    temp.replace(target)
                    if published: source_record['renderedUtc'] = datetime.now(timezone.utc).isoformat()
                    manifest[key] = dict(parts=parts_text,identity=identity,renderer=signature,image=relative,imageHash=digest(target),status='partial' if warnings else 'rendered',warnings=sorted(set(warnings)),width=width,height=height,**source_record)
                    counts['rendered'] += 1
                    if warnings: counts['warned'] += 1
                except Exception as exc:
                    counts['failed'] += 1
                    manifest[key] = dict(parts=parts_text,identity=identity,image='',status='error',warnings=[str(exc)])
                    print('HELD', key, str(exc), flush=True)
                finally:
                    processed += 1
                    progress()
                if processed % 25 == 0: atomic(manifest_path, manifest)
    atomic(manifest_path, manifest)
    summary = 'Thumbnail scan complete: {rendered} rendered, {reused} reused, {failed} missing or failed, {warned} with warnings. Game files were not changed.'.format(**counts)
    Path(request.get('summaryFile', output/'thumbnail-summary.txt')).write_text(summary,encoding='utf-8')
    print(summary, flush=True)

if __name__ == '__main__': main()
