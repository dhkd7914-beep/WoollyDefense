"""Turn FLIP's gzipped BOBJECT cache into Unity mesh frames.
Usage: python -B pack.py PATH_TO_FLIP_RUN [--follow] [--out YOUR_FOLDER]
One binary file per frame. Little-endian int32 count of vertices, int32 count of indices,
float32 xyz positions, float32 normals and int32 triples. Y is up; still water level is zero.
"""
from pathlib import Path
import argparse,gzip,struct,json,time
import numpy as np

def bobj(src):
    with gzip.open(src, 'rb') as raw:
        def decode(dtype):
            count,=struct.unpack('<i', raw.read(4))
            if count<1 or count>10000000: raise ValueError('bad mesh count')
            return np.frombuffer(raw.read(count*12),dtype=dtype).reshape(count,3)
        points=decode('<f4');normals=decode('<f4');faces=decode('<i4')
    if len(points)!=len(normals) or faces.min()<0 or faces.max()>=len(points):
        raise ValueError('bad cache arrays')
    return points,normals,faces

def unit(v):
    return v/np.maximum(np.linalg.norm(v,axis=1,keepdims=True),1e-12)

def extract(file,meta,waterline,extent):
    p,n,f=bobj(file)
    # The BOBJECT coordinates are in a cube of unit side. The swap to Y-up reverses winding.
    p=np.ascontiguousarray(p[:,[0,2,1]]*meta['size'],dtype='<f4')
    n=np.ascontiguousarray(n[:,[0,2,1]],dtype='<f4')
    f=f[:,[0,2,1]]
    q=np.maximum(np.abs(p[:,0]),np.abs(p[:,2]))
    if waterline is None:
        waterline=float(np.median(p[(q>1.2)&(n[:,1]>.995),1]))
    p[:,1]-=waterline
    # Keep the plunging cavity, exclude the floor and sides of the simulation box.
    # A short flat collar joins the patch to an infinite ground plane.
    keep=(q<=extent+1e-4)&(p[:,1]>-.91*meta['depth'])
    f=f[np.all(keep[f],axis=1)]
    used=np.zeros(len(p),dtype=bool);used[f]=True
    f=(np.cumsum(used,dtype='<i4')-1)[f]
    p=p[used];n=n[used];q=q[used]
    u=np.clip((extent-q)/.41,0,1);u=u*u*(3-2*u)
    p[:,1]*=u
    n=unit(n*u[:,None]+(1-u)[:,None]*np.array([0,1,0],dtype='<f4'))
    fn=np.cross(p[f[:,1]]-p[f[:,0]],p[f[:,2]]-p[f[:,0]])
    ok=(fn**2).sum(1)>1e-18
    f=f[ok];fn=fn[ok]
    # Rare coincident particles have zero normals in the source solver. Use
    # the incident area-weighted normal, falling back to the water-plane normal
    # only if the surviving triangles have no defined direction at this vertex.
    invalid=np.sum(n*n,axis=1)<.5
    if invalid.any():
        for key in np.flatnonzero(invalid):
            normal=fn[(f==key).any(1)].sum(axis=0)
            length=np.linalg.norm(normal)
            n[key]=normal/length if length>1e-12 else (0,1,0)
    neg=(fn*n[f].mean(1)).sum(1)<0
    f[neg]=f[neg,::-1]
    if not np.isfinite(p).all() or not np.isfinite(n).all():raise ValueError('non-finite frame')
    r=np.linalg.norm(p[:,[0,2]],axis=1)
    peak=float(p[:,1].max())
    stats=dict(vertices=len(p),indices=int(f.size),minY=float(p[:,1].min()),peak=peak,center=float(np.max(p[r<.22,1],initial=-10)),
               core=float(np.max(p[r<.67,1],initial=-10)),crest=float(np.max(p[(r>.45)&(r<1.8),1],initial=-10)),
               thickPeak=float(np.quantile(p[:,1],.998)),reversed=int(neg.sum()),edge=float(p[:,0].max()))
    return p,n,f,waterline,stats

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('run',type=Path)
    ap.add_argument('--follow',action='store_true')
    ap.add_argument('--out',type=Path)
    a=ap.parse_args()
    run=a.run.resolve()
    out=a.out.resolve() if a.out else run/'unity'
    meta=json.loads((run/'meta.json').read_text())
    out.mkdir(exist_ok=False)
    size=meta['size'];res=meta['res']
    extent=size*(.5-3.75/res)
    waterline=None
    frames=[]
    for i in range(meta['frames']):
        src=run/'cache/mesh'/f'fluid_mesh_{i+1:04d}.bobj.gz'
        start=time.monotonic()
        while True:
            try:
                p,n,f,waterline,s=extract(src,meta,waterline,extent)
                break
            except (FileNotFoundError,EOFError,struct.error,gzip.BadGzipFile) as e:
                if not a.follow or time.monotonic()-start>180:raise
                time.sleep(.28)
        target=out/f'f{i:04d}.bin'
        temp=target.with_suffix('.incomplete')
        with temp.open('xb') as h:
            h.write(struct.pack('<ii',len(p),f.size))
            p.astype('<f4',copy=False).tofile(h)
            n.astype('<f4',copy=False).tofile(h)
            f.astype('<i4',copy=False).tofile(h)
        temp.rename(target)
        frames.append(dict(index=i,**s))
        if i%10==0 or i==meta['frames']-1:
            print(i,'waterY0',waterline,'nv',len(p),'peak',round(s['peak'],3),'thickPeak',round(s['thickPeak'],3),'crest',round(s['crest'],3),flush=True)
    meta.update(visibleHalfWidth=extent,waterline=waterline,stats=frames)
    (out/'sequence.json').write_text(json.dumps(meta,indent=2))

if __name__=='__main__':main()
