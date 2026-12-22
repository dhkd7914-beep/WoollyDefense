"""Compare incremental takes against forced full rebuilds including packet hashes."""
from pathlib import Path
import argparse
import subprocess
import re
from review import read, save, verify, sha


def stream(file, kind):
    return subprocess.check_output(["ffmpeg","-v","error","-xerror","-i",str(file),"-map","0:"+kind+":0",
        "-c","copy","-hash","sha256","-f","hash","-"],text=True).strip().split("=")[-1]


def products(take):
    mp4,report=verify(take)
    return dict(video=stream(mp4,"v"),audio=stream(mp4,"a"),wav=sha(mp4.with_suffix(".wav")),
        frames=report["frames"],form=report["contact"]["formHash"],surface=report["contact"]["surfaceHash"],
        blade=report["contact"]["bladeHash"],contact=report["contact"]["impact"])


def compare(left,right):
    s,t=products(left),products(right)
    same={k:s[k]==t[k] for k in s}
    d=dict(source=left.name,rebuild=right.name,match=same,incremental=s,clean=t)
    if not all(same.values()):
        if not same["video"]:
            a,b=(next(folder.glob("shots/*/*/shot.mp4")) for folder in (left,right))
            ps=subprocess.run(["ffmpeg","-hide_banner","-i",str(a),"-i",str(b),"-lavfi","psnr","-an","-f","null","-"],
                stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,check=True).stdout
            d["decodedPSNR"]=re.findall("PSNR [^\\n]*",ps)[-1:]
        print("Mismatch",left,[(k,v) for k,v in same.items() if not v],d.get("decodedPSNR"))
    return d


def series(root,name):
    index=read(root/"series.json")["takes"]
    fresh=read(root/"clean.json")["takes"]
    if len(index)!=8 or len(fresh)!=7:raise ValueError("Expected 8 calls and 7 reference outputs")
    required=[["probe","geometry","material","render","audio"],[],["metadata"],["audio"],["material","render"],
              ["geometry","render"],["render"],["probe","geometry","render","audio"]]
    rows=[]
    for i,(row,stages) in enumerate(zip(index,required,strict=True)):
        r=row["revision"]
        left=Path(row["take"]);right=Path(fresh[max(0,i-1)]["take"])
        if left.parent.name!=name or right.parent.name!=name:raise ValueError("Wrong folder")
        eq=compare(left,right)
        print(i,r["action"],r["ms"],r["steps"],all(eq["match"].values()))
        rows.append(dict(revision=r,match=eq,expected=stages,correct=r["steps"]==stages))
    if rows[1]["revision"]["action"]!="reused" or rows[1]["revision"]["revision"]!=rows[0]["revision"]["revision"]:
        raise ValueError("Unchanged take was rebuilt")
    first=rows[0]["match"]["incremental"]
    sound=rows[3]["match"]["incremental"]
    if first["audio"]==sound["audio"] or first["video"]!=sound["video"]:
        raise ValueError("Sound-only edit did not preserve original video packets or update sound")
    save(root/"checks.json",rows)
    if not all(row["correct"] and all(row["match"]["match"].values()) for row in rows):
        raise ValueError("See checks.json for differences")


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("root",type=Path)
    p.add_argument("--name",default="FlowRevision")
    a=p.parse_args()
    series(a.root,a.name)
