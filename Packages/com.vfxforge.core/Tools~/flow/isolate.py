"""Audit the surface and shape experiments using the actual source, frame reports and encoded images."""
import argparse
import json
import numpy as np
from pathlib import Path
import subprocess
from review import read, save, verify


def cut(file):
    # Decode the developed free wave only. The hit and camera motion are identical.
    raw=subprocess.check_output(["ffmpeg","-loglevel","error","-ss","1.0","-i",str(file),
        "-t","1.55","-vf","fps=10,scale=480:270","-pix_fmt","rgb24","-f","rawvideo","-"])
    return np.frombuffer(raw,dtype=np.uint8).reshape(-1,270,480,3).astype(np.int16)


def diff(a,b,path=""):
    if isinstance(a,dict) and isinstance(b,dict):
        for k in sorted(set(a).union(b)):
            if k in a and k in b: yield from diff(a[k],b[k],path+"."+k)
            else: yield path+"."+k
    elif a!=b:
        yield path


def audit(folder):
    names={"TideClear":[],"TideCopper":["surface.deep","surface.shallow","surface.air"],
        "TideMilk":["surface.foam","surface.tearing","surface.roughness","surface.chop","surface.current","surface.density","surface.refraction"],
        "TideBreak":["score.layers"]}
    data={}
    for name,keys in names.items():
        d=folder/name
        src=read(d/"source.json")
        src["flow"].pop("id")
        clip,report=verify(d)
        contact=report["contact"]
        values=cut(clip)
        sequence=read(clip.parent/"metrics.json")["flow"]
        if not data:
            base,initial,raw,flow=src,contact,values,sequence
        fields=sorted(diff(base,src))
        if fields!=sorted(".flow."+key for key in keys):
            raise ValueError(f"unexpected independent variable change {name} {fields}")
        if contact["bladeHash"]!=initial["bladeHash"] or contact["impact"]!=initial["impact"]:
            raise ValueError("Blade timing changed")
        for i,j in zip(sequence,flow,strict=True):
            if any(i[k]!=j[k] for k in ("scene","wall","phase","gap","crest","tipError","clockError")):
                raise ValueError("Live edge or time changed")
        shape="score.layers" in keys
        if (contact["formHash"]!=initial["formHash"])!=shape or (contact["surfaceHash"]!=initial["surfaceHash"])!=(not shape and bool(keys)):
            raise ValueError("Unexpected baked inputs")
        changed=np.max(np.abs(raw-values),axis=-1)>16
        if keys and not np.any(changed):raise ValueError("No visible difference")
        data[name]=dict(changedFields=fields,sameBlade=True,sameLivePath=True,form=contact["formHash"],
            surface=contact["surfaceHash"],sampledFrames=len(raw),pixelsChangedAbove16=float(changed.mean()),
            peakFraction=float(changed.mean(axis=(1,2)).max()),findings=report["findings"])
        print(name,round(float(changed.mean())*100,2),"% of the full image changed",len(report["findings"]),"notes")
    save(folder/"isolation.json",data)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("directory",type=Path)
    audit(p.parse_args().directory)
