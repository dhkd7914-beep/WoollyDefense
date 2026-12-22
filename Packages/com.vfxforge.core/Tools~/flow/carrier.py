"""Run in Blender with -b --factory-startup. Keep the original triangle order.
UV0 encodes source index and UV1 holds surface coordinates. Both survive splitting.
"""
import bpy
import json
import hashlib
import sys
from pathlib import Path
import numpy as np

out=Path(sys.argv[sys.argv.index('--')+1])
d=json.loads((out/'packing.json').read_text(encoding='utf8'))
p=Path(d['source'])
stats=[]
for part in d["parts"]:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    v=part["vertices"]
    name=part["name"]
    left=np.memmap(p/part['stream'],dtype='<f4',mode='r',shape=(d['count'],v,part['stride']))
    tris=np.fromfile(p/part['topology'],dtype='<i4').reshape(-1,3)
    # The renderer places every vertex through WPO, including motionless poses.
    # Spread coincident points of folded sheets lightly in the rest mesh so import
    # optimization never welds or discards a section that becomes visible later.
    coords=left[d['count']//3 if part['part']==0 else 0,:,:3][:,[2,0,1]].copy()
    if part['part']==0:coords+=np.random.default_rng(341).uniform(-.035,.035,coords.shape)
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata(coords.tolist(),[],tris.tolist())
    mesh.update()
    obj=bpy.data.objects.new(name,mesh)
    bpy.context.collection.objects.link(obj)
    bpy.context.view_layer.objects.active=obj
    obj.select_set(True)
    poly=np.empty(len(mesh.loops),dtype=np.int32)
    mesh.loops.foreach_get("vertex_index",poly)
    address=np.column_stack((((poly%512)+.5)/512,1-((poly//512)+.5)/512)).astype(np.float32)
    mesh.uv_layers.new(name="VertexNumber").data.foreach_set("uv",address.ravel())
    if part['part']==0:
        uv=left[0,poly,6:8].copy()
        uv[:,1]=1-uv[:,1]
        mesh.uv_layers.new(name="Sheet").data.foreach_set("uv",uv.ravel())
    mesh.uv_layers.active_index=0
    mesh.uv_layers[0].active_render=True
    mesh.polygons.foreach_set("use_smooth",np.ones(len(mesh.polygons),dtype=bool))
    if len(mesh.polygons)!=len(tris) or len(mesh.vertices)!=v:raise RuntimeError(name+" topology failed")
    path=out/(name+'.fbx')
    if path.exists():raise FileExistsError(path)
    res=bpy.ops.export_scene.fbx(filepath=str(path),use_selection=True,object_types={'MESH'},
        use_mesh_modifiers=False,global_scale=1,apply_unit_scale=True,apply_scale_options='FBX_SCALE_ALL',
        mesh_smooth_type='FACE',add_leaf_bones=False,bake_anim=False,axis_forward='-Y',axis_up='Z')
    if "FINISHED" not in res:raise RuntimeError('FBX export failed')
    stats.append(dict(name=name,vertices=v,faces=len(tris),uv=len(mesh.uv_layers),bytes=path.stat().st_size,
                      sha256=hashlib.sha256(path.read_bytes()).hexdigest()))
    del left,mesh,obj
(out/'fbx.json').write_text(json.dumps(stats,indent=2),encoding='utf8')
