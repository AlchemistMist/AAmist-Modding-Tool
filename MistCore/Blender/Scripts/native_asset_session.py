"""Persistent native ArcheAge preview session. Author: AAmistAI."""
import bpy, sys, json, time, traceback, os, hashlib, math
from pathlib import Path
from mathutils import Vector, Quaternion

# Session-local only: never save changes to the user's Blender preferences.
bpy.context.preferences.use_preferences_save=False
bpy.context.preferences.view.show_splash=False

SESSION=Path(sys.argv[sys.argv.index('--')+1]).resolve()
SESSION.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(Path(bpy.utils.user_resource('SCRIPTS'))/'addons'))
sys.path.insert(0,str(Path(__file__).parent))
import io_scene_archeage as addon
from weapon_preview_pose import pose_rotation
loaded={}; generation=0; framed=False; last_command=time.monotonic();input_events=0;last_metrics=None;frame_stream=None;next_command_scan=0;frame_clock=None;next_frame_retry=0;last_frame_error=None
orbit_initialized=False

def write(path,value):
    temp=path.with_suffix('.tmp');temp.write_text(json.dumps(value),encoding='utf-8');temp.replace(path)

def viewport():
    for window in bpy.context.window_manager.windows:
        for area in window.screen.areas:
            if area.type=='VIEW_3D':
                region=next((r for r in area.regions if r.type=='WINDOW'),None)
                if region:return window,area,region
    return None

def signature(paths):
    result={}
    for path in paths:
        path=Path(path)
        result[str(path)]=(path.stat().st_mtime_ns,path.stat().st_size) if path.is_file() else None
    return result

def remove(collection):
    for obj in list(collection.all_objects):bpy.data.objects.remove(obj,do_unlink=True)
    bpy.data.collections.remove(collection)

def snapshot(command):
    image=SESSION/('preview-'+command['id']+'.png');scene=bpy.context.scene;scene.render.filepath=str(image)
    view=viewport()
    if view and not bpy.app.background:
        view[1].tag_redraw()
        with bpy.context.temp_override(window=view[0],area=view[1],region=view[2]):bpy.ops.render.opengl(write_still=True,view_context=True)
    else:bpy.ops.render.render(write_still=True)
    return str(image)

def navigate(command):
    view=viewport()
    if not view or not framed:raise ValueError('Refresh the set preview first')
    def movement(key):
        value=float(command.get(key,0))
        if not math.isfinite(value):raise ValueError('Invalid viewport movement')
        return max(-4,min(4,value))
    rv=view[1].spaces.active.region_3d
    # Screen-relative orbit and pan. Keep the user's view when parts change.
    rotation=rv.view_rotation.copy()
    yaw=Quaternion(Vector((0,0,1)),-movement('orbitX')*math.pi)
    pitch=Quaternion(rotation@Vector((1,0,0)),-movement('orbitY')*math.pi)
    rv.view_rotation=(yaw@pitch@rotation).normalized()
    scale=max(rv.view_distance,.001)*2
    rv.view_location+=rotation@Vector((-movement('panX')*scale,movement('panY')*scale,0))
    rv.view_distance=max(.005,min(10000,rv.view_distance*math.exp(movement('zoom'))))
    if frame_stream:frame_stream.dirty=True
    return dict(ok=True,image=snapshot(command),warnings=[],pid=os.getpid(),imported=0,viewRotation=list(rv.view_rotation),viewDistance=rv.view_distance,viewLocation=list(rv.view_location))

def view_state():
    view=viewport()
    if not view:return dict(ok=True,warnings=[],image='',pid=os.getpid())
    rv=view[1].spaces.active.region_3d
    return dict(ok=True,warnings=[],image='',pid=os.getpid(),viewRotation=list(rv.view_rotation),viewLocation=list(rv.view_location),viewDistance=rv.view_distance,inputEvents=input_events,region=dict(x=view[2].x,y=view[2].y,width=view[2].width,height=view[2].height))

def process(command):
    global generation,framed,orbit_initialized
    root=Path(command['gameRoot']).resolve(); requested={}
    for part in command['parts']:
        path=(root/part['cdf']).resolve()
        if not path.is_relative_to(root):raise ValueError('Asset is outside the game root')
        if path.suffix.lower() not in ('.chr','.cgf','.cdf'):raise ValueError('Only native CGF/CHR/CDF assets are supported')
        requested[str(path)]=path
    if not requested:
        for _,collection in list(loaded.values()):remove(collection)
        loaded.clear();framed=False;generation+=1
        result=view_state();result.update(hasGeometry=False,generation=generation,loaded=0,imported=0)
        return result
    # Prepare all imports before replacing the current scene. Unchanged pieces stay loaded.
    current_signatures={key:signature(value[0]) for key,value in loaded.items()}
    prepared={};warnings=[];missing=set()
    for key,path in requested.items():
        if key not in loaded or loaded[key][0]!=current_signatures[key]:
            try:prepared[key]=addon.prepare_asset(str(path),str(root),preview_only=True)
            except FileNotFoundError as exc:
                missing.add(key)
                warnings.append(f'Skipped {path.name}: missing file {exc.filename or exc}')
    # Refresh an already loaded image if its backing texture changed on disk.
    if prepared:
        changed_paths={path for key,old in loaded.items() for path,stamp in old[0].items() if current_signatures[key].get(path)!=stamp}
        for image in bpy.data.images:
            if image.filepath and str(Path(bpy.path.abspath(image.filepath)).resolve()) in changed_paths:
                try:image.reload()
                except RuntimeError:pass
    before=set(bpy.data.collections);built={}
    try:
        for key,data in prepared.items():
            for linked in [data['path'],data.get('material_override')]:
                if linked and not Path(linked).resolve().is_relative_to(root):raise ValueError('Linked model/material is outside the game root')
            part_before=set(bpy.data.collections)
            try:collection=addon.build_asset(data)
            except FileNotFoundError as exc:
                # Remove only this piece's partial import, not successful outfit pieces.
                for partial in list(bpy.data.collections):
                    if partial not in part_before:remove(partial)
                missing.add(key)
                warnings.append(f'Skipped {Path(key).name}: missing file {exc.filename or exc}')
                continue
            dependencies={data['requested'],data['path']}
            if data.get('material_override'):dependencies.add(data['material_override'])
            for obj in collection.all_objects:
                info=json.loads(obj.get('mist_textures','{}'))
                if info.get('material_path'):dependencies.add(info['material_path'])
                dependencies.update(info.get('material_candidates',[]))
                for texture in info.get('maps',[]):dependencies.update(texture.get('candidates',[]))
            built[key]=(signature(dependencies),collection)
    except Exception:
        for collection in list(bpy.data.collections):
            if collection not in before:remove(collection)
        raise
    for key,(_,collection) in list(loaded.items()):
        if key not in requested or key in built or key in missing:remove(collection);del loaded[key]
    loaded.update(built)
    # Bound importer leftovers between swaps without discarding the loaded scene.
    for group in (bpy.data.meshes,bpy.data.armatures,bpy.data.materials,bpy.data.images,bpy.data.texts):
        for block in list(group):
            if block.users==0:group.remove(block)
    for _,collection in loaded.values():
        for obj in collection.all_objects:
            obj.hide_select=True
            if obj.get('mist_textures'):warnings.extend(json.loads(obj['mist_textures']).get('warnings',[]))
    bpy.context.view_layer.update();meshes=[o for o in bpy.context.scene.objects if o.type=='MESH' and not o.hide_render]
    if not meshes:
        if not warnings:raise ValueError('No visible geometry was imported')
        framed=False;generation+=1
        result=view_state()
        result.update(warnings=sorted(set(warnings)),hasGeometry=False,generation=generation,loaded=len(loaded),imported=len(built))
        return result
    points=[o.matrix_world@Vector(c) for o in meshes for c in o.bound_box]
    lo=Vector(tuple(min(p[i] for p in points) for i in range(3)));hi=Vector(tuple(max(p[i] for p in points) for i in range(3)));center=(lo+hi)/2
    pose=command.get('previewPose')
    rotation=pose_rotation(pose) if pose is not None else None
    if rotation is not None:
        projected=[rotation.inverted()@(p-center) for p in points]
        extents=[max(p[i] for p in projected)-min(p[i] for p in projected) for i in range(2)]
    stable_orbit=command.get('stableOrbit',False)
    if frame_stream:frame_stream.orbit_bounds=(center,(hi-lo).length/2) if stable_orbit or rotation is not None else None
    scene=bpy.context.scene;scene.render.engine='BLENDER_WORKBENCH';scene.display.shading.light='STUDIO';scene.display.shading.color_type='TEXTURE';scene.display.shading.show_shadows=False
    scene.render.resolution_x=800;scene.render.resolution_y=1200;scene.render.resolution_percentage=100;scene.render.image_settings.file_format='PNG';scene.render.image_settings.color_mode='RGBA';scene.render.film_transparent=True
    view=viewport()
    if view:
        bpy.context.preferences.use_preferences_save=False
        bpy.context.preferences.view.show_splash=False
        window,area,region=view;space=area.spaces.active
        space.show_region_ui=False;space.show_region_toolbar=False;space.overlay.show_overlays=False;space.shading.type='SOLID';space.shading.light='STUDIO';space.shading.color_type='TEXTURE';space.shading.show_shadows=False;space.shading.show_cavity=False
        # Recenter the orbit on every composition update, without resetting angle or zoom.
        space.region_3d.view_location=center
        if not framed or command.get('fit'):
            space.region_3d.view_distance=max(hi.z-lo.z,(hi.x-lo.x)*1.5,.2)*.9;space.region_3d.view_perspective='ORTHO'
            if rotation is not None:
                space.region_3d.view_rotation=rotation
                space.region_3d.view_distance=max(extents[1],extents[0]*1.5,.2)*.9
            elif not stable_orbit or not orbit_initialized:
                space.region_3d.view_rotation=(Vector((0,5,.05))).to_track_quat('Z','Y')
        orbit_initialized=True
    if not scene.camera:
        camera=bpy.data.cameras.new('Mist preview camera');camera.type='ORTHO';obj=bpy.data.objects.new('Mist preview camera',camera);scene.collection.objects.link(obj);scene.camera=obj
    if not framed or command.get('fit'):
        scene.camera.location=center+Vector((.18,5,.15));scene.camera.rotation_euler=(center-scene.camera.location).to_track_quat('-Z','Y').to_euler();scene.camera.data.ortho_scale=max(hi.z-lo.z,(hi.x-lo.x)*1.5,.05)*1.12
        if rotation is not None:
            scene.camera.rotation_euler=rotation.to_euler()
            scene.camera.location=center+rotation@Vector((0,0,max((hi-lo).length,1)+5))
            scene.camera.data.ortho_scale=max(extents[1],extents[0]*1.5,.05)*1.12
    if view:view[1].tag_redraw()
    framed=True;generation+=1
    image=snapshot(command) if command.get('snapshot',True) else ''
    return dict(ok=True,image=image,warnings=sorted(set(warnings)),hasGeometry=True,generation=generation,loaded=len(loaded),imported=len(built),pid=os.getpid(),viewRotation=list(view[1].spaces.active.region_3d.view_rotation) if view else [],viewLocation=list(view[1].spaces.active.region_3d.view_location) if view else [],viewDistance=view[1].spaces.active.region_3d.view_distance if view else 0)


def read_uvs(command):
    root=Path(command['gameRoot']).resolve();path=(root/command['asset']).resolve()
    if not path.is_relative_to(root):raise ValueError('Model is outside the game root')
    data=addon.prepare_asset(str(path),str(root),preview_only=True)
    before=set(bpy.data.collections);edges=set()
    try:
        collection=addon.build_asset(data)
        target=str((root/command['texture']).resolve()).lower()
        for obj in collection.all_objects:
            if obj.type!='MESH' or not obj.data.uv_layers.active:continue
            info=json.loads(obj.get('mist_textures','{}'));maps=info.get('maps',[])
            # Texture metadata is object-wide. Restrict faces by the native
            # material ID, not merely by the presence of a map anywhere in the mesh.
            ids={m['material_id'] for m in maps if m.get('resolved') and str(Path(m['resolved']).resolve()).lower()==target}
            layer=obj.data.uv_layers.active.data
            for poly in obj.data.polygons:
                if poly.material_index>=len(obj.data.materials):continue
                material=obj.data.materials[poly.material_index]
                if not material or material.get('mist_material_id',-1) not in ids:continue
                shader=str(material.get('mist_shader','')).lower();name=str(material.get('mist_material_name','')).lower()
                if command.get('excludeSkin',True) and ('skin' in shader or 'nude' in target):continue
                if command.get('excludeCut',True) and (material.get('mist_is_cutter',False) or 'cut' in shader or 'cut' in name):continue
                loops=list(poly.loop_indices)
                for index,a in enumerate(loops):
                    b=loops[(index+1)%len(loops)];u=tuple(round(v,6) for v in layer[a].uv);v=tuple(round(v,6) for v in layer[b].uv)
                    edges.add(tuple(sorted((u,v))))
        return dict(ok=True,image='',warnings=[],edges=list(edges))
    finally:
        for collection in list(bpy.data.collections):
            if collection not in before:remove(collection)
        for group in (bpy.data.meshes,bpy.data.armatures,bpy.data.materials,bpy.data.images,bpy.data.texts):
            for block in list(group):
                if block.users==0:group.remove(block)

def tick():
    started=time.monotonic()
    global last_command,last_metrics,next_command_scan,next_frame_retry,last_frame_error
    if started>=next_command_scan:
        next_command_scan=started+.05
        view=viewport()
        if view and not frame_stream:
            window,area,region=view
            metrics=dict(windowWidth=window.width,windowHeight=window.height,x=region.x,y=region.y,width=region.width,height=region.height)
            if metrics!=last_metrics:write(SESSION/"viewport-metrics.json",metrics);last_metrics=metrics
        if (SESSION/'shutdown').exists():bpy.ops.wm.quit_blender();return None
        # The app writes a heartbeat while this window is attached to it.
        beat=SESSION/'heartbeat'
        if beat.exists() and time.time()-beat.stat().st_mtime>90:bpy.ops.wm.quit_blender();return None
        for request in sorted(SESSION.glob('request-*.json')):
            command=json.loads(request.read_text(encoding='utf-8-sig'));response=SESSION/('response-'+command['id']+'.json')
            try:result=read_uvs(command) if command.get('kind')=='uv' else view_state() if command.get('kind')=='state' else navigate(command) if command.get('kind')=='navigate' else process(command)
            except Exception as exc:result=dict(ok=False,error=str(exc),trace=traceback.format_exc(),pid=os.getpid())
            write(response,result);request.unlink(missing_ok=True);last_command=time.monotonic();break
    if frame_stream and started>=next_frame_retry:
        try:
            frame_stream.update(generation,framed)
            last_frame_error=None
        except Exception:
            # Keep command processing alive, without a failing render/file-write loop.
            error=traceback.format_exc()
            if error!=last_frame_error:(SESSION/'frame-error.txt').write_text(error,encoding='utf-8')
            last_frame_error=error;next_frame_retry=time.monotonic()+1
    return max(.001,1/60-(time.monotonic()-started))

# The process already uses --factory-startup. Clear its scene without
# reloading startup UI, which can restore a maximized desktop window.
for obj in list(bpy.data.objects):bpy.data.objects.remove(obj,do_unlink=True)
for collection in list(bpy.data.collections):bpy.data.collections.remove(collection)
bpy.context.preferences.use_preferences_save=False
bpy.context.preferences.view.show_splash=False
if bpy.app.background:
    write(SESSION/'ready.json',dict(pid=os.getpid(),native=True,splashSuppressed=not bpy.context.preferences.view.show_splash))
    while not (SESSION/'shutdown').exists():tick();time.sleep(.05)
else:
    def start_input():
        global frame_stream,frame_clock
        view=viewport()
        if not view:return .1
        bpy.context.preferences.use_preferences_save=False
        bpy.context.preferences.view.show_splash=False
        window,area,region=view;space=area.spaces.active
        space.show_region_ui=False;space.show_region_toolbar=False;space.show_region_header=False;space.overlay.show_overlays=False
        if os.environ.get('MIST_FRAME_MAP'):
            from raw_frame_stream import RawFrameStream
            frame_stream=RawFrameStream(os.environ['MIST_FRAME_MAP'],SESSION,viewport)
            # Keep the isolated hidden worker's event loop awake for live frames.
            frame_clock=bpy.context.window_manager.event_timer_add(1/120,window=window)
        write(SESSION/'ready.json',dict(pid=os.getpid(),native=True,splashSuppressed=not bpy.context.preferences.view.show_splash))
        bpy.app.timers.register(tick,first_interval=.05)
        return None
    bpy.app.timers.register(start_input,first_interval=.2)
