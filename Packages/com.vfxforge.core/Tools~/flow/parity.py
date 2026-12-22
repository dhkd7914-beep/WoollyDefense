"""Compare rendered frames with paired no-water controls. No look adjustment or warping."""
from pathlib import Path
from PIL import Image
import numpy as np
import argparse
from review import read, save


def pixels(folder,i):
    with Image.open(folder/f'f{i:04d}.png') as im:
        return np.asarray(im,dtype=np.int16)[:,:,:3]


def bodies(a):
    # Strong red or teal pixels, excluding the neutral floor, ring and blades.
    b=a[:,:,2];g=a[:,:,1];r=a[:,:,0]
    return ((r>68)&(r-g>24)&(r-b>20))|((g>70)&(g-r>20)&(b-r>20))


def collect(folder,off,i):
    a=pixels(folder,i);b=pixels(off,i)
    if a.shape!=b.shape:raise ValueError("Different resolutions")
    change=np.abs(a-b).max(axis=-1)
    mask=change>12
    actor=bodies(b)
    return mask,actor,float(change.mean())


def score(a,b):
    union=np.count_nonzero(a|b)
    if not union:return 1.
    return float(np.count_nonzero(a&b)/union)


def center(mask):
    y,x=np.nonzero(mask)
    if not len(x):return None
    return np.array([x.mean(),y.mean()])


def compare(src,actual,off,out):
    scene=read(src/"stream.json")
    count=scene["count"]
    indices=[i for i in range(count) if (actual/f'f{i:04d}.png').is_file() and (off/f'f{i:04d}.png').is_file()]
    if len(indices)!=count:raise ValueError(f"Paired cameras incomplete ({len(indices)} / {count})")
    actors=any(p['part']!=0 for p in scene['parts'])
    shifts=list(range(-4,5))
    frames=[]
    pixelsTotal=0
    wetSamples=0
    coveredSum=0.
    absSum=0.
    stock={}
    for i in indices:
        b,bb,energy=collect(actual,off,i)
        for j in range(max(0,i-4),min(count,i+5)):
            if j not in stock:stock[j]=collect(src/'unity',src/'unity_off',j)
        a,aa,power=stock[i]
        diff=np.abs(pixels(actual,i)-pixels(src/'unity',i))
        absSum+=float(diff.sum())
        pixelsTotal+=int(diff.size)
        coveredSum+=float(diff[a].sum())
        wetSamples+=int(a.sum())*diff.shape[2]
        one,two=center(a),center(b)
        delta=float(np.linalg.norm(one-two)) if one is not None and two is not None else None
        fields={}
        for shift in shifts:
            j=i+shift
            if j<0 or j>=count:continue
            fields[shift]=[score(stock[j][0],b),score(stock[j][1],bb)]
        frames.append(dict(i=i,unityPixels=int(a.sum()),uePixels=int(b.sum()),overlap=score(a,b),
            actor=score(aa,bb),centroidPx=delta,unityEnergy=power,ueEnergy=energy,shift=fields))
        stock.pop(i-4,None)
    valid=[r for r in frames if r["unityPixels"]>=300]
    if not valid:raise ValueError("No visible water")
    stats={}
    for kind,col in [("water",0),("bodies",1)]:
        if col and not actors:
            stats[kind]=None
            continue
        group=valid if col==0 else frames
        offset={delta:float(np.mean([r['shift'][delta][col] for r in group if delta in r['shift']])) for delta in shifts}
        stats[kind]=dict(offset=offset,bestShift=max(offset,key=offset.get),meanIoU=offset[0])
    def quant(key):
        v=[r[key] for r in valid if r[key]!=None]
        return [round(float(x),5)for x in np.quantile(v,[.05,.5,.95])] if v else []
    stats.update(frames=len(frames),expected=count,active=len(valid),iouQuantiles=quant('overlap'),centroidPx=quant('centroidPx'),
        meanAbsoluteChannelError=absSum/pixelsTotal,meanAbsoluteWaterError=coveredSum/max(wetSamples,1),
        peakAreaUnity=max(frames,key=lambda r:r['unityPixels'])['i'],peakAreaUE=max(frames,key=lambda r:r['uePixels'])['i'],
        peakUnity=max(frames,key=lambda r:r['unityEnergy'])['i'],peakUE=max(frames,key=lambda r:r['ueEnergy'])['i'],
        missing=[r['i']for r in valid if r['uePixels']<20],largestErrors=[r['i'] for r in sorted(valid,key=lambda r:r['overlap'])[:8]])
    print("stats", {k:(round(v['meanIoU'],4),v['bestShift']) if isinstance(v,dict) else str(v)[:57]for k,v in stats.items()})
    save(out,dict(stats=stats,frames=frames))
    if len(indices)==count:
        if stats["water"]["bestShift"] or (actors and stats["bodies"]["bestShift"]) or stats["missing"]:
            raise ValueError("Phase or visibility mismatch")
        if stats["water"]["meanIoU"]<.68 or (actors and stats["bodies"]["meanIoU"]<.8):raise ValueError("Unexpected spatial mismatch")
    return stats


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    for key in ['source','frames','off','out']:p.add_argument(key,type=Path)
    args=p.parse_args()
    compare(args.source,args.frames,args.off,args.out)
