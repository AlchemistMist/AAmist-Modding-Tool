"""Raw shared-memory viewport transport. Author: AAmistAI."""
import mmap,struct,time,os,traceback
import bpy,gpu,numpy as np

class RawFrameStream:
    MAXIMUM=1280
    SIZE=4096+MAXIMUM*MAXIMUM*4
    def __init__(self,name,session,viewport):
        self.memory=mmap.mmap(-1,self.SIZE,tagname=name)
        self.session=session;self.viewport=viewport;self.offscreen=None;self.size=None;self.sequence=0
        self.orbit_bounds=None
        self.previous=(0,0,0,0,0);self.dirty=True;self.last_generation=-1;self.last_size=None;self.last_motion=-1000
    def control(self):
        m=self.memory;seq=struct.unpack_from('<q',m,128)[0]
        if seq&1:return None
        width,height,enabled=struct.unpack_from('<iii',m,136)
        movement=struct.unpack_from('<5d',m,152)
        if struct.unpack_from('<q',m,128)[0]!=seq:return None
        if not(64<=width<=self.MAXIMUM and 64<=height<=self.MAXIMUM):return None
        return width,height,enabled,movement
    def update(self,generation,framed):
        state=self.control()
        if not state:return
        width,height,enabled,movement=state
        delta=tuple(max(-4,min(4,a-b)) for a,b in zip(movement,self.previous));self.previous=movement
        view=self.viewport()
        if not enabled or not framed or not view:return
        from mathutils import Vector,Quaternion
        rv=view[1].spaces.active.region_3d;rotation=rv.view_rotation.copy()
        if any(delta):
            self.last_motion=time.monotonic()
            import math
            ox,oy,px,py,zoom=delta
            rv.view_rotation=(Quaternion(Vector((0,0,1)),-ox*math.pi)@Quaternion(rotation@Vector((1,0,0)),-oy*math.pi)@rotation).normalized()
            rv.view_location+=rotation@Vector((-px*rv.view_distance*2,py*rv.view_distance*2,0))
            rv.view_distance=max(.005,min(10000,rv.view_distance*math.exp(zoom)))
        # Keep camera interaction at a bounded pixel cost, then refine once idle.
        maximum=640 if time.monotonic()-self.last_motion<.15 else 1024
        factor=min(1,maximum/max(width,height));width=max(64,int(width*factor));height=max(64,int(height*factor))
        if not(any(delta) or self.dirty or generation!=self.last_generation or (width,height)!=self.last_size):return
        begin=time.perf_counter()
        if self.size!=(width,height):
            if self.offscreen:self.offscreen.free()
            self.offscreen=gpu.types.GPUOffScreen(width,height,format='RGBA8');self.size=(width,height)
        scene=bpy.context.scene;camera=scene.camera
        if camera is None:return
        # Use the actual viewport pivot/angle, independent of the hidden OS window geometry.
        camera.matrix_world=rv.view_rotation.to_matrix().to_4x4()
        axis=rv.view_rotation@Vector((0,0,1));distance=rv.view_distance
        if self.orbit_bounds:
            # Orthographic zoom controls scale, not proximity. Keep the near plane in front of the model.
            center,radius=self.orbit_bounds
            distance=max(distance,(center-rv.view_location).dot(axis)+radius+camera.data.clip_start+.01)
        camera.location=rv.view_location+axis*distance
        camera.data.type='ORTHO';camera.data.ortho_scale=rv.view_distance*2
        bpy.context.view_layer.update()
        window,area,region=view;space=area.spaces.active
        with bpy.context.temp_override(window=window,area=area,region=region):
            self.offscreen.draw_view3d(scene,bpy.context.view_layer,space,region,camera.matrix_world.inverted(),camera.calc_matrix_camera(bpy.context.evaluated_depsgraph_get(),x=width,y=height),do_color_management=True,draw_background=True)
            with self.offscreen.bind():buffer=gpu.state.active_framebuffer_get().read_color(0,0,width,height,4,0,'UBYTE')
        buffer.dimensions=width*height*4
        pixels=np.frombuffer(buffer,dtype=np.uint8).reshape((height,width,4))[::-1,:,:][:,:,[2,1,0,3]].tobytes()
        m=self.memory;self.sequence+=1;struct.pack_into('<q',m,16,self.sequence)
        struct.pack_into('<iiii',m,0,0x5453494D,width,height,width*4)
        struct.pack_into('<q',m,24,generation);struct.pack_into('<d',m,32,time.monotonic())
        struct.pack_into('<d',m,40,(time.perf_counter()-begin)*1000)
        m[4096:4096+len(pixels)]=pixels
        self.sequence+=1;struct.pack_into('<q',m,16,self.sequence)
        self.last_generation=generation;self.last_size=(width,height);self.dirty=False
