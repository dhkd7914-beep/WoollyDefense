"""Read-only geometry verification and contact, cavity and jet measurements.
Use Python 3.13 with NumPy/SciPy. Stdout is a single JSON report.
"""
import sys,struct,json
import numpy as np
from pathlib import Path
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components

def read(path):
    with path.open('rb') as h:
        nv,ni=struct.unpack('<ii',h.read(8))
        if min(nv,ni)<=0 or ni%3 or path.stat().st_size!=8+24*nv+4*ni:
            raise ValueError('bad frame length')
        p=np.fromfile(h,'<f4',nv*3).reshape(-1,3)
        n=np.fromfile(h,'<f4',nv*3).reshape(-1,3)
        f=np.fromfile(h,'<i4',ni).reshape(-1,3)
    if not np.isfinite(p).all() or not np.isfinite(n).all() or f.min()<0 or f.max()>=nv:
        raise ValueError('bad frame contents')
    return p,n,f

def measure(path):
    p,n,f=read(path)
    fn=np.cross(p[f[:,1]]-p[f[:,0]],p[f[:,2]]-p[f[:,0]])
    dot=np.sum(fn*n[f].mean(1),axis=1)
    if (dot<0).any() or np.any(np.linalg.norm(fn,axis=1)<1e-10):
        raise ValueError(f'face winding or degenerate triangle {path}')
    lengths=np.linalg.norm(n,axis=1)
    if np.any(np.abs(lengths-1)>.0001):
        raise ValueError(f'non-unit normals {path}')
    # Determine if the main surface and the drop are connected rather than treating
    # the highest detached particle as the height of the jet itself.
    start=f.ravel()
    end=np.roll(f,1,axis=1).ravel()
    graph=coo_matrix((np.ones(len(start),dtype='uint8'),(start,end)),shape=(len(p),len(p)))
    k,labels=connected_components(graph,directed=False,return_labels=True)
    main=np.bincount(labels).argmax()
    y=p[:,1];q=np.maximum(np.abs(p[:,0]),np.abs(p[:,2]))
    mask=q>2.55
    radius=np.linalg.norm(p[:,[0,2]],axis=1)
    near=(labels==main)&(radius<.35)
    outer=(labels==main)&(radius>.65)&(radius<2.25)
    upper=y[labels==main]
    comps=np.full(k,-10.);np.maximum.at(comps,labels,y)
    sight=(comps>.12);sight[main]=False
    return dict(frame=int(path.stem[1:]),vertices=len(p),faces=len(f),maxY=float(y.max()),
                minY=float(upper.min()),mainPeak=float(upper.max()),airDrops=int(sight.sum()),
                centerPeak=float(y[near].max(initial=-10)),ringPeak=float(y[outer].max(initial=-10)),
                edgeNormalY=float(n[mask,1].mean()),minDot=float(dot.min()))

def main(folder):
    meta=json.loads((folder/'sequence.json').read_text())
    frames=[measure(folder/f'f{i:04d}.bin') for i in range(meta['frames'])]
    if len(frames)!=len(list(folder.glob('f*.bin'))):raise ValueError('extra frames')
    contact=next(s for s in frames if s['airDrops']==0)
    crater=min(frames,key=lambda s:s['minY'])
    # The falling drop itself may reach r=.65 before the crown rises. Ignore
    # those points by requiring the central cavity to have become concave.
    early=[s for s in frames[contact['frame']:crater['frame']+9] if s['centerPeak']<s['ringPeak']]
    late=frames[crater['frame']+1:]
    result=dict(directory=str(folder),frames=len(frames),vertexRange=[min(s['vertices'] for s in frames),max(s['vertices'] for s in frames)],
                meanEdgeNormalYMin=min(s['edgeNormalY'] for s in frames),minDot=min(s['minDot'] for s in frames),
                contact=contact,crater=crater,ring=max(early,key=lambda s:s['ringPeak']),
                jet=max(late,key=lambda s:s['mainPeak']),afterImpactTop=max(late,key=lambda s:s['maxY']),last=frames[-1],details=frames)
    print(json.dumps(result,indent=2))

if __name__=='__main__':main(Path(sys.argv[1]).resolve())
