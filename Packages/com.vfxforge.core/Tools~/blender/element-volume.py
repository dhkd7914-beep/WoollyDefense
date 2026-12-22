"""Pack JangaFX gasoline VDB grids in Unity texture order. Run in Python 3.13 with Blender 5.2 installed."""
from pathlib import Path
import argparse, os, sys, zlib, struct, json, hashlib
from concurrent.futures import ThreadPoolExecutor
import numpy as np
from scipy.ndimage import zoom

ap=argparse.ArgumentParser(description=__doc__)
ap.add_argument('out',type=Path)
ap.add_argument('--blender',type=Path,default=Path('C:/Program Files/Blender Foundation/Blender 5.2'))
ap.add_argument('--source',type=Path,default=Path('G:/VfxMaterials/jangafx/Gasoline_Explosion_01/Gasoline_Explosion_01'))
ap.add_argument('--workers',type=int,default=4)
ap.add_argument('--plume',action='store_true',help='Use JangaFX Fire_01 with --source')
args=ap.parse_args()
lib=os.add_dll_directory(str(args.blender/'blender.shared'))
sys.path.append(str(args.blender/'5.2/python/lib/site-packages'))
import openvdb as vdb

def convert(i):
    src=args.source/(f'embergen_fire_a_{i}.vdb' if args.plume else f'embergen_gasoline_explosion_a_{i}.vdb')
    grids={g.name:g for g in vdb.readAll(str(src))[0]}
    shape=(172,172,230)
    out=np.zeros((*shape,4),dtype=np.uint8)
    energy=0.
    for j,name in enumerate(('flames','temperature','density')):
        g=grids.get(name)
        if not g or not g.activeVoxelCount():
            continue
        values=np.zeros((172,172,230) if args.plume else (258,258,345),dtype=np.float32)
        g.copyToArray(values,ijk=(6,-18,-1) if args.plume else (0,0,0))
        field=values if args.plume else zoom(values,2/3,order=1,prefilter=False,grid_mode=True,mode='nearest')
        del values
        if j==0: energy=float(field.sum())
        if j==2:
            # Preintegrate the extinction to a broad overhead skylight.
            optical=np.cumsum(field[:,:,::-1],axis=2)[:,:,::-1]
            out[...,3]=np.where(field>.00025,255*np.exp(-.124*optical),0).astype(np.uint8)
        x=field/((.39,1.55,1.09) if args.plume else (.86,1.7,1.09))[j]
        out[...,j]=np.rint(np.sqrt(np.clip(x,0,1))*255).astype(np.uint8)
    # Grid XYZ -> world XZY. Texture storage varies fastest along X, then world Y.
    buf=np.ascontiguousarray(out.transpose(1,2,0,3)).tobytes()
    codec=zlib.compressobj(2,zlib.DEFLATED,-15)
    blob=struct.pack('<I',len(buf))+codec.compress(buf)+codec.flush()
    if zlib.decompress(blob[4:],-15)!=buf:raise RuntimeError(src)
    dest=args.out/f'f{i:04d}.bytes'
    with dest.open('xb') as fp:fp.write(blob)
    return dict(file=dest.name,energy=round(energy,1),bytes=len(blob),sha256=hashlib.sha256(blob).hexdigest())

args.out.mkdir(parents=True,exist_ok=False)
with ThreadPoolExecutor(args.workers) as executor:
    rows=list(executor.map(convert,range(101 if args.plume else 131)))
(args.out/'frames.json').write_text(json.dumps(dict(width=172,height=230,depth=172,frames=rows),indent=2))
print(len(rows),'frames',sum(r['bytes'] for r in rows),'bytes')
