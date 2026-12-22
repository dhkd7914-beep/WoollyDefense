"""Decode the final TGA lookup tables independently of their packing path."""
from pathlib import Path
import argparse
import numpy as np
import struct
from review import read, save, sha


def table(path):
    with path.open("rb") as f:
        head=f.read(18)
    width,height,bits,flags=struct.unpack("<HHBB",head[12:])
    if not (bits==32 and (flags&32) and head[2]==2):raise ValueError("Expected uncompressed 32-bit top-left TGA")
    return np.memmap(path,offset=18,dtype=np.uint8,mode="r",shape=(height*width,4))


def audit(folder):
    meta=read(folder/"packing.json")
    root=Path(meta["source"])
    source=read(root/"stream.json")
    samples=source["frames"]
    clock=table(folder/"FlowClock.tga")[:len(samples),:]
    seconds=(clock[:,2]*256.+clock[:,1])/1024.
    assert max(abs(seconds-np.array([s["age"] for s in samples])))<.0005
    assert max(abs(clock[:,0]/255.-np.array([s["flash"]for s in samples])))<.002
    report=[]
    for part in meta["parts"]:
        f=np.memmap(root/part["stream"],mode="r",dtype="<f4",shape=(len(samples),part["vertices"],part["stride"]))
        n=f.shape[1]
        addr=np.arange(n)
        u=np.float16(((addr%512)+.5)/512)
        v=np.float16(((addr//512)+.5)/512)
        index=np.floor(u.astype(float)*512).astype(int)+512*np.floor(v.astype(float)*512).astype(int)
        assert np.array_equal(addr,index)
        field=[]
        for k in ["Hi","Lo","N"]:
            p=folder/(part["name"]+k+".tga")
            if sha(p)!=part["tables"][k]:raise ValueError(p)
            field.append(table(p))
        sheet=None
        if 'UV' in part['tables']:
            path=folder/(part['name']+'UV.tga')
            if sha(path)!=part['tables']['UV']:raise ValueError(path)
            sheet=table(path)
        mx=alpha=mean=normal=coords=tags=0.
        for i in range(len(samples)):
            idx=index+i*part['rows']*part["columns"]
            high,low,dirs=[a[idx] for a in field]
            world=(high[:,2::-1]*256.+low[:,2::-1])/65535.*np.array(part["span"])+np.array(part["minimum"])
            delta=np.linalg.norm(world-f[i,:,:3],axis=1)
            mx=max(mx,delta.max())
            normal=max(normal,np.abs((dirs[:,2::-1]/127.5-1)-f[i,:,3:6]).max())
            mean+=float(delta.mean())/len(samples)
            if not part["part"]:
                if sheet is not None:
                    values=sheet[idx][:,[2,1,0,3]]
                    uv=(values[:,:2]*256.+values[:,2:])/65535*np.array(part["uvSpan"])+np.array(part["uvMin"])
                    coords=max(coords,np.max(np.abs(uv-f[i,:,6:8])))
                k=low[:,3].astype(np.float64)
                tags=max(tags,np.abs(np.where(k>=224,k-222,k/60-2)-f[i,:,9]).max())
                alpha=max(alpha,np.abs(high[:,3]/255.-f[i,:,8]).max())
        if mx>.00035 or alpha>.002 or normal>.004 or coords>.0001 or tags>.0084:raise ValueError((part['name'],mx,normal,alpha))
        report.append(dict(name=part['name'],vertices=n,count=n*len(samples),maxMm=float(mx*1000),meanMm=mean*1000,
            maxNormalComponent=float(normal),maxAlpha=float(alpha),maxTag=float(tags),maxAnimatedUV=float(coords)))
        print(part['name'],round(mx*1000,5),'mm')
    save(folder/'decoded.json',report)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('folder',type=Path)
    audit(p.parse_args().folder)
