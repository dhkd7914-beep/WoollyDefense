"""Pack an exported fixed-topology Flow shot into 16-bit positions and per-vertex data.
The TGA files are numeric GPU lookup tables. Row zero is the first frame, not the last.
"""
from pathlib import Path
import json
import numpy as np
import argparse
import struct
from review import read, save, sha


def power(n):
    return 1<<(int(n)-1).bit_length()


def table(path, data):
    # TC_VectorDisplacementmap uses unsigned BGRA8 on the desktop.
    h,w,c=data.shape
    if c!=4 or data.dtype!=np.uint8 or h>8192 or w>8192:
        raise ValueError((path,data.shape,data.dtype))
    with path.open('xb') as f:
        f.write(struct.pack('<BBBHHBHHHHBB',0,0,2,0,0,0,0,0,w,h,32,40))
        for j in range(0,h,64):
            f.write(data[j:j+64,:,[2,1,0,3]].tobytes(order="C"))
    return sha(path)


def validate(source,doc):
    if doc["schema"]!="VfxForge.Flow/1" or doc["fps"]!=60 or len(doc["frames"])!=doc["count"]:
        raise ValueError("Unknown capture format")
    if not all(f["i"]==i and abs(f["wall"]-i/doc["fps"])<.002 for i,f in enumerate(doc["frames"])):
        raise ValueError("Discontinuous timing")
    for desc in doc['maps']:
        if sha(source/desc['file'])!=desc['sha256']:raise ValueError('Map hash mismatch')
    for part in doc['parts']:
        if sha(source/part['stream'])!=part['sha256'] or sha(source/part['topology'])!=part['topologySha256']:
            raise ValueError('Capture hash mismatch')
        k=part["vertices"]
        if k>512*512 or k<3:raise ValueError("Split mesh first")
        raw=np.fromfile(source/part['topology'],dtype='<i4')
        if len(raw)!=part["indices"] or len(raw)%3 or raw.max()>=k or raw.min()<0:raise ValueError("Invalid index buffer")


def pack(source,output):
    source=source.resolve()
    data=read(source/'stream.json')
    validate(source,data)
    output.mkdir(parents=True,exist_ok=False)
    count=data['count']
    cw=max(16,power(count))
    clock=np.zeros((4,cw,4),np.uint8)
    q=np.array([round(row["age"]*1024) for row in data["frames"]],dtype=np.uint16)
    clock[:,:count,0]=q>>8
    clock[:,:count,1]=q&255
    clock[:,:count,2]=np.rint([f["flash"]*255 for f in data["frames"]])
    clock[:,:count,3]=np.array([int(f['live'])*255 for f in data['frames']])
    meta={k:v for k,v in data.items() if k!="frames"}
    meta.update(source=str(source),clockWidth=cw,frames=count,clockSha=table(output/'FlowClock.tga',clock))
    for part in meta['parts']:
        v=part["vertices"]; name=part["name"]
        # Keep each frame aligned to the beginning of a row. The FBX's first UV
        # encodes a pair of exactly representable 9-bit numbers, even in binary16.
        atlas=min((power(w*power(((v+w-1)//w)*count)), -w) for w in (256,512,1024,2048,4096,8192)
            if ((v+w-1)//w)*count<=8192 and w<=max(1024,power(v)))
        w=-atlas[1];rows=(v+w-1)//w;h=power(rows*count)
        block=rows*w
        f=np.memmap(source/part["stream"],mode='r',dtype='<f4',shape=(count,v,part["stride"]))
        lo=np.array(part["min"],dtype=np.float64)-.001
        span=np.array(part["max"],dtype=np.float64)-lo+.001
        sheet=None
        if part["part"]==0 and np.max(np.abs(f[:,:,6:8]-f[:1,:,6:8]))>1.e-6:
            sheet=np.zeros((h*w,4),np.uint8)
            uvlo=f[:,:,6:8].min(axis=(0,1)).astype(np.float64)
            extent=np.maximum(1.e-5,f[:,:,6:8].max(axis=(0,1))-uvlo)
            part.update(uvMin=uvlo.tolist(),uvSpan=extent.tolist())
        err=0
        high=np.zeros((h*w,4),np.uint8); low=np.zeros_like(high);normal=np.zeros_like(high)
        for i in range(count):
            frame=f[i]
            if not np.isfinite(frame).all():raise ValueError("Nonfinite data in "+name)
            pos=np.rint((frame[:,:3]-lo)/span*65535)
            if pos.min()<0 or pos.max()>65535:raise ValueError("Clipped bounds")
            err=max(err,float(np.linalg.norm(pos/65535*span+lo-frame[:,:3],axis=1).max()))
            pos=pos.astype(np.uint16)
            sl=slice(i*block,i*block+v)
            high[sl,:3]=pos>>8; low[sl,:3]=pos&255
            normal[sl,:3]=np.clip(np.rint(frame[:,3:6]*127.5+127.5),0,255)
            normal[sl,3]=255
            if part['part']==0:
                high[sl,3]=np.clip(np.rint(frame[:,8]*255),0,255)
                if sheet is not None:
                    encoded=np.rint((frame[:,6:8]-uvlo)/extent*65535).astype(np.uint16)
                    sheet[sl,:2]=encoded>>8
                    sheet[sl,2:]=encoded&255
                tags=frame[:,9]
                if tags.max()>33 or tags.min()<-2.00001:raise ValueError("Tag is outside supported range")
                low[sl,3]=np.where(tags>=1.65,np.rint(tags-2)+224,
                    np.clip(np.rint((tags+2)*60),0,222)).astype(np.uint8)
            else:
                high[sl,3]=255;low[sl,3]=255
        part.update(columns=w,rows=rows,height=h,minimum=lo.tolist(),span=span.tolist(),maxMm=err*1000,tables={})
        for key,arr in [('Hi',high),('Lo',low),('N',normal)]:
            part['tables'][key]=table(output/(name+key+'.tga'),arr.reshape(h,w,4))
        if sheet is not None:
            part['tables']['UV']=table(output/(name+'UV.tga'),sheet.reshape(h,w,4))
        print(name,v,w,h,round(part['maxMm'],5),'mm')
        del f,high,low,normal,arr
    save(output/'packing.json',meta)
    return meta


if __name__=="__main__":
    arg=argparse.ArgumentParser(description=__doc__)
    arg.add_argument("source",type=Path)
    arg.add_argument("output",type=Path)
    args=arg.parse_args()
    pack(args.source,args.output)
