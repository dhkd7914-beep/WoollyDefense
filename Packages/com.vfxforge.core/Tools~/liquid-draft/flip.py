# Blender -b --factory-startup --python-exit-code 1 --python flip.py -- new-output-path [resolution] [frames] [fps] [velocity] [radius] [depth] [height]
"""Mantaflow FLIP. Inclusive frame numbers in the raw cache start at 1.
No object or collection from the user's project is read. Use a fresh output directory.
"""
import bpy
import sys, time, json
from pathlib import Path

args=sys.argv[sys.argv.index('--')+1:]
run=Path(args[0]).resolve()
run.mkdir(parents=True,exist_ok=False)
res=int(args[1]) if len(args)>1 else 96
count=int(args[2]) if len(args)>2 else 120
fps=int(args[3]) if len(args)>3 else 60
v0=float(args[4]) if len(args)>4 else 5.4
radius=float(args[5]) if len(args)>5 else .46
depth=float(args[6]) if len(args)>6 else 1.2
height=float(args[7]) if len(args)>7 else 1.95
size=6.4
ceiling=min(size-depth,max(4.4,height+radius+.4))
bpy.ops.wm.read_factory_settings(use_empty=True)
sc=bpy.context.scene
sc.render.fps=fps
sc.frame_start=1
sc.frame_end=count
sc.gravity=(0.,0.,-9.81)
def box(name,dims,z):
    bpy.ops.mesh.primitive_cube_add(size=1.,location=(0,0,z))
    o=bpy.context.active_object
    o.name=name
    o.dimensions=dims
    bpy.ops.object.transform_apply(location=False,rotation=False,scale=True)
    return o

dom=box('Drop basin',(size,size,ceiling+depth),.5*(ceiling-depth))
mod=dom.modifiers.new('Splash FLIP','FLUID')
mod.fluid_type='DOMAIN'
ds=mod.domain_settings
ds.domain_type='LIQUID'
ds.simulation_method='FLIP'
ds.flip_ratio=.974
ds.resolution_max=res
ds.timesteps_min=1
ds.timesteps_max=5
ds.use_collision_border_top=False
ds.surface_tension=0
ds.particle_randomness=.085
ds.use_mesh=True
ds.mesh_generator='IMPROVED'
ds.mesh_scale=2
ds.mesh_particle_radius=1.93
ds.mesh_smoothen_pos=2
ds.mesh_smoothen_neg=2
ds.cache_type='ALL'
ds.cache_frame_start=1
ds.cache_frame_end=count
ds.cache_data_format='UNI'
ds.cache_directory=str(run/'cache')

def fill(o,vel=None):
    m=o.modifiers.new('Initial liquid','FLUID')
    m.fluid_type='FLOW'
    f=m.flow_settings
    f.flow_type='LIQUID'
    f.flow_behavior='GEOMETRY'
    f.surface_distance=0
    f.use_absolute=True
    if vel:
        f.use_initial_velocity=True
        f.velocity_coord=vel
    o.hide_render=True
    return o
bath=fill(box('Still liquid',(size+.2,size+.2,depth+.04),-.5*(depth+.04)))
bpy.ops.mesh.primitive_ico_sphere_add(radius=radius,subdivisions=4,location=(.016,.008,height))
drop=fill(bpy.context.active_object,(.035,0.,-v0))
drop.name='Drop'
bpy.ops.object.select_all(action='DESELECT')
bpy.context.view_layer.objects.active=dom
dom.select_set(True)
bpy.context.view_layer.update()
data=dict(size=size,depth=depth,ceiling=ceiling,radius=radius,height=height,v0=v0,fps=fps,res=res,frames=count,cache=ds.cache_mesh_format,domain=[list(r) for r in dom.matrix_world])
(run/'meta.json').write_text(json.dumps(data,indent=2))
print('Baking',data,flush=True)
t=time.monotonic()
with bpy.context.temp_override(object=dom,active_object=dom,scene=sc):
    status=bpy.ops.fluid.bake_all()
print('Baking done',status,round(time.monotonic()-t,2),flush=True)
if 'FINISHED' not in status:raise RuntimeError(str(status))
for f in {1,count//2,count}:
    sc.frame_set(f)
    dp=bpy.context.evaluated_depsgraph_get()
    obj=dom.evaluated_get(dp)
    print(f,'world-bounds',[tuple(round(j,4) for j in v) for v in obj.bound_box], 'vertices',len(obj.data.vertices),flush=True)
