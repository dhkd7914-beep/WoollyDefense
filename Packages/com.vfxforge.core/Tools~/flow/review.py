"""Validate rendered poses, contacts and muxed streams. Compare *actual* engine recordings."""
import argparse
from fractions import Fraction
from pathlib import Path
import hashlib
import json
import math
import os
import re
import subprocess


def read(path):
    return json.loads(Path(path).read_bytes().decode("utf-8-sig"))


def save(path, data):
    Path(path).write_text(json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False) + "\n", encoding="utf8")


def sha(path):
    with Path(path).open("rb") as fp:
        return hashlib.file_digest(fp, "sha256").hexdigest()


def ff(*args):
    subprocess.run(["ffmpeg", "-nostdin", "-loglevel", "error", "-xerror", *map(str, args)], check=True)


def check_video(path, audio=True):
    data=json.loads(subprocess.check_output(["ffprobe","-v","error","-show_streams","-of","json",str(path)]))
    vid=next(s for s in data["streams"] if s["codec_type"]=="video")
    sounds=[s["codec_name"] for s in data["streams"] if s["codec_type"]=="audio"]
    if audio and not sounds:
        raise ValueError("Missing soundtrack in "+str(path))
    ff("-i",path,"-map","0:v","-map","0:a?","-f","null","-")
    return dict(bytes=Path(path).stat().st_size,sha256=sha(path),codec=vid["codec_name"],
        audio=sounds,width=vid["width"],height=vid["height"],fps=float(Fraction(vid["avg_frame_rate"])),
        frames=int(vid["nb_frames"]),duration=float(vid["duration"]))


def verify(take):
    result=read(take / "result.json")
    contact=result["contact"]
    library=list((take/"shots").glob("*/*/metrics.json"))
    if len(library)!=1:
        raise ValueError("Select a single flow take in "+str(take))
    directory=library[0].parent
    measures=read(library[0])
    series=measures["flow"]
    phases=["Contact","Follow","Release","Free","Return","Strike","Dissolve"]
    observed=[s["phase"] for i,s in enumerate(series) if i==0 or series[i-1]["phase"]!=s["phase"]]
    if observed!=phases:
        raise ValueError(f"Unexpected state transitions {observed}")
    def samples(*names):
        return [s for s in series if s["phase"] in names]
    attached=max(s["tipError"] for s in samples("Follow","Strike"))
    blade=max(s["gap"] for s in samples("Contact"))
    free=min(s["gap"] for s in samples("Free"))
    drift=max(abs(s["clockError"]) for s in series)
    hit=samples("Dissolve")[0]
    cue=next(s for s in read(directory/"shot.cues.json") if s.get("cueId")=="contact")
    skew=abs((hit["wall"]-cue["t"])*60)
    key=min(abs(hit["wall"]-v) for v in measures["keys"])*60
    report=dict(contact=contact,frames=len(series),phaseFrames={p:len(samples(p)) for p in phases},
        edgeGap=attached,contactGap=blade,freeMinGap=free,clockError=drift,cueSkewFrames=skew,
        stopSkewFrames=key,soundOffsetMs=measures["sound"]["keys"][0]["offsetMs"],
        findings=measures["findings"],video=check_video(directory/"shot.mp4"))
    if (not all(math.isfinite(x) for x in (attached,blade,free,drift,skew,key)) or
        max(attached,blade)>.001 or drift>.001 or free<.12 or max(contact["skewFrames"],skew,key)>1.001
        or abs(report["soundOffsetMs"])>17 or any(f['error'] for f in measures['findings'])):
        raise ValueError(f"Pose or timing verification failed {report}")
    save(take/"verified.json",report)
    return directory/"shot.mp4",report


def label(name, width=384):
    # Put text in a separate header to preserve all of the rendered frame.
    if not re.fullmatch(r"[\w. +°·/×-]{1,50}",name):
        raise ValueError("Unsafe subtitle")
    font=Path(os.environ.get("WINDIR","C:/Windows"))/"Fonts/malgunbd.ttf"
    if not font.is_file():
        raise FileNotFoundError(font)
    face=font.as_posix().replace(":", r"\:")
    h=32 if width<=448 else 40
    return (f"pad=iw:ih+{h}:0:{h}:color=0x0a111e,drawtext=fontfile='{face}':text='{name}':"
            f"fontcolor=0xe1efff:fontsize={h//2}:x=(w-tw)/2:y=({h}-th)/2")


def compare(paths, labels, out, width=384, fps=30, speed=1, audio=0, crf=21):
    if len(paths)!=len(labels) or not paths or len(paths)>4:
        raise ValueError("1 to 4 named cameras")
    out=Path(out)
    out.parent.mkdir(parents=True,exist_ok=True)
    cmd=["-n"]
    filters=[]
    for i,(path,name) in enumerate(zip(paths,labels)):
        cmd.extend(["-i",path])
        filters.append(f"[{i}:v]setpts=(PTS-STARTPTS)/{speed},fps={fps},scale={width}:-2:flags=lanczos,setsar=1,"+
                       label(name,width)+f"[v{i}]")
    views="".join(f"[v{i}]" for i in range(len(paths)))
    if len(paths)>1:
        filters.append(f"{views}hstack=inputs={len(paths)}:shortest=1[panel]")
        views="[panel]"
    cmd+=["-filter_complex",";".join(filters),"-map",views]
    if audio is not None:
        cmd+=["-map",f"{audio}:a:0","-af",f"atempo={speed},apad","-shortest","-c:a","aac","-b:a","96k"]
    else:
        cmd+=["-an"]
    ff(*cmd,"-c:v","libx264","-preset","fast","-crf",crf,"-pix_fmt","yuv420p","-movflags","+faststart",out)
    report=check_video(out,audio is not None)
    save(out.with_suffix(".json"),report)
    return report


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("take",nargs="+",type=Path)
    parser.add_argument("--out",type=Path)
    parser.add_argument("--labels",nargs="+")
    parser.add_argument("--width",type=int,default=384)
    args=parser.parse_args()
    items=[verify(t) for t in args.take]
    for _,stats in items:
        print(stats["contact"]["id"],"pass",stats["frames"],"frames",[(f["check"],f["value"]) for f in stats["findings"]])
    if args.out:
        compare([p for p,r in items],args.labels or [r["contact"]["id"] for p,r in items],args.out,args.width)

if __name__=="__main__":
    main()
