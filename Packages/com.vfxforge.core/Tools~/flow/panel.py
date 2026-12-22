"""Encode a compact side-by-side with the same optional soundtrack and no spatial corrections."""
import argparse
from pathlib import Path
from review import check_video, compare, ff, read


def encode(src, rendered, out, wav=None):
    data=read(src/'stream.json')
    fps=data['fps']
    n=data['count']
    if out.exists():
        raise FileExistsError(out)
    out.parent.mkdir(parents=True,exist_ok=True)
    paths=[]
    for name,folder in [('Unity',src/'unity'),('Niagara',rendered)]:
        if len(list(folder.glob("f????.png")))!=n:raise ValueError(f"Incomplete frames in {folder}")
        clip=out.with_name(out.stem+'-'+name+'.mp4')
        cmd=['-n','-framerate',fps,'-i',folder/'f%04d.png']
        if wav and not paths:
            cmd+=['-i',wav,'-af',f'aresample=48000,apad,atrim=end_sample={round(n*48000/fps)}',
                  '-c:a','aac','-b:a','160k']
        else:
            cmd+=['-an']
        ff(*cmd,'-c:v','libx264','-pix_fmt','yuv420p','-crf',16,'-movflags','+faststart',clip)
        video=check_video(clip,bool(wav and not paths))
        if video['frames']!=n or abs(fps-video['fps'])>.01 or [video['width'],video['height']]!=data['size']:
            raise ValueError(f"Unexpected encoding in {clip}")
        paths.append(clip)
    return compare(paths,['Unity URP','Unreal · Niagara'],out,width=416,audio=0 if wav else None)


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for key in ('source','frames','out'):p.add_argument(key,type=Path)
    p.add_argument('--wav',type=Path)
    a=p.parse_args()
    print(encode(a.source,a.frames,a.out,a.wav))
