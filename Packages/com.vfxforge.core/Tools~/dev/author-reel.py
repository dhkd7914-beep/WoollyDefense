"""Make steps.mp4 (960×540/60), steps-small.mp4 (480×270/30), and a cut sheet.

python -B -X utf8 Tools~/dev/author-reel.py reel.json new-directory
"""
import argparse
from fractions import Fraction
import json
import math
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unicodedata


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def ff(*args, cwd=None, capture=False):
    return subprocess.run(["ffmpeg", "-nostdin", "-hide_banner", "-v", "error", "-xerror", "-n", *map(str, args)],
                          cwd=cwd, stdout=subprocess.PIPE if capture else None, check=True).stdout


def streams(path):
    meta = subprocess.check_output(["ffprobe", "-v", "error", "-show_streams", "-of", "json", str(path)])
    return {s["codec_type"]: s for s in json.loads(meta)["streams"]}


def check_format(v, width, fps, file):
    if ((v["width"], v["height"]) != (width, width*9//16) or Fraction(v["avg_frame_rate"]) != fps or
            Fraction(v["r_frame_rate"]) != fps):
        raise ValueError(f"Expected {width}×{width*9//16} {fps} fps in {file}")


def raw_frames(shot):
    path = shot / "shot.mp4"
    v = streams(path)["video"]
    check_format(v, 960, 60, path)
    frames = int(v["nb_frames"])
    if frames <= 0 or abs(float(v["duration"]) - frames/60) > .01:
        raise ValueError(f"Unexpected frame timing in {path}")
    return frames


def safe_width(folder):
    """Conservative shared zoom, only with a stationary camera and an empty reference frame."""
    metrics = folder / "metrics.json"
    if not metrics.is_file():
        return 960
    try:
        import numpy as np
    except ImportError:
        return 960
    meta = read(metrics)
    cam = meta.get("axes", {}).get("cam", [])
    poses = meta.get("frames") or []
    if (not cam or not poses or
            any(any(abs(c.get(k, 1)) > .0001 for k in ("move", "turn", "fov")) for c in cam)
            or min(t.get("fxArea", 1) for t in poses) > .00001
            or max(t.get("edgeCut", 1) for t in poses) > .001):
        return 960
    # Count even a single active frame in a 4-pixel-wide column, with 40px safety on either side.
    buf = ff("-i", folder / "shot.mp4", "-an", "-vf", "scale=240:136:flags=area,format=rgb24",
             "-f", "rawvideo", "pipe:1", capture=True)
    frames = np.frombuffer(buf, dtype=np.uint8).reshape(-1, 136, 240, 3)
    change = np.ptp(frames, axis=0).max(axis=2)
    columns = np.flatnonzero(((change >= 14).sum(axis=0) >= 2) | (change.max(axis=0) >= 26))
    if columns.size == 0:
        return 960
    span = max(120-int(columns.min()), int(columns.max())+1-120)
    return min(960, 8*(span+10))


def plan(config):
    rows = read(config)
    if not isinstance(rows, list) or not rows:
        raise ValueError("Expected a nonempty reel.json array")
    sizes, widths = {}, {}
    cuts, cursor = [], 0
    for i, row in enumerate(rows):
        shots = row.get("shots")
        if not isinstance(shots, list) or not 1 <= len(shots) <= 3:
            raise ValueError(f"Item {i+1} must have 1 to 3 shots")
        labels = row.get("labels") or []
        if not isinstance(labels, list) or labels and len(labels) != len(shots):
            raise ValueError(f"Provide one label per panel in item {i+1}")
        if not isinstance(row.get("label"), str) or not all(isinstance(s, str) for s in labels):
            raise ValueError(f"Expected text labels in item {i+1}")
        paths = [(config.parent / path).resolve(strict=True) for path in shots]
        for folder in paths:
            if folder not in sizes:
                sizes[folder] = raw_frames(folder)
            if len(paths) > 1 and row.get("crop", True) and folder not in widths:
                widths[folder] = safe_width(folder)
        audio = streams(paths[0] / "shot.wav")["audio"]
        if int(audio["sample_rate"]) != 48000 or audio["channels"] != 2:
            raise ValueError(f"Expected 48 kHz stereo shot.wav in {paths[0]}")
        n = len(paths)
        if n == 1 or not row.get("crop", True):
            crop = 960
        else:
            crop = max(616 if n == 2 else 412, max(widths[f] for f in paths))
        frames = max(sizes[f] for f in paths)
        cuts.append(dict(label=row["label"], labels=labels, shots=[str(f) for f in paths],
                         sourceFrames=[sizes[f] for f in paths], freezeFrames=[frames-sizes[f] for f in paths],
                         startFrame=cursor, startSeconds=round(cursor/60, 6), frames=frames,
                         samples=frames*800, cropWidth=crop))
        cursor += frames
    return cuts


def textfile(work, key, raw, left, center, width, size, color, box=False):
    # Neither the user's text nor their path is interpreted as an FFmpeg expression.
    content = " ".join(raw.replace("\0", "").splitlines()).strip()
    if not content:
        return None
    length = sum(1.05 if unicodedata.east_asian_width(c) in "WF" else .72 for c in content)
    size = min(size, int(width/max(1, length)))
    if size < 14:
        raise ValueError(f"Shorten the label: {content}")
    name = key + ".txt"
    (work / name).write_text(content, encoding="utf-8")
    style = ":box=1:boxcolor=0x050C19@0.82:boxborderw=10" if box else ""
    return (f"drawtext=fontfile=malgunbd.ttf:textfile={name}:expansion=none:fontsize={size}"
            f":fontcolor={color}:x={left}:y={center}-text_h/2:fix_bounds=1{style}")


def overlays(work, index, row, height, top):
    result = []
    text = textfile(work, f"head{index}", row["label"], "35", 38, 882, 26, "0xF2F7FC", box=True)
    if text:
        result.extend([text, "drawbox=x=18:y=17:w=4:h=42:color=0x77E7CD:t=fill"])
    width = 960 // len(row["shots"])
    for j in range(1, len(row["shots"])):
        x = width*j-1
        result.append(f"drawbox=x={x}:y={top}:w=2:h={height}:color=0x23374A:t=fill")
    for j, label in enumerate(row["labels"]):
        y = min(512, top+height+35)
        cap = textfile(work, f"tag{index}_{j}", label, f"{width*j+width//2}-text_w/2", y,
                       width-46, 24, "0xA8EDD9", box=height == 540)
        if cap:
            result.append(cap)
    return ",".join(result) or "null"


def graph(work, cuts):
    inputs, nodes, concat = [], [], []
    input_index = 0
    for i, row in enumerate(cuts):
        n = len(row["shots"])
        width, crop = 960//n, row["cropWidth"]
        height = round(540*width/crop/2)*2
        top = ((540-height)//2)//2*2
        panels = []
        for j, folder in enumerate(row["shots"]):
            inp = Path(folder) / "shot.mp4"
            inputs += ["-threads", "2", "-i", inp]
            filters = ["setpts=PTS-STARTPTS"]
            if crop < 960:
                filters.append(f"crop={crop}:540:{(960-crop)//2}:0")
            if n > 1:
                filters.append(f"scale={width}:{height}:flags=lanczos")
            pad = row["freezeFrames"][j]
            if pad:
                filters.append(f"tpad=stop_mode=clone:stop={pad}")
            filters += ["setsar=1", "format=yuv420p", "settb=expr=1/60", "setpts=N"]
            port = f"[p{i}_{j}]"
            panels.append(port)
            nodes.append(f"[{input_index}:v:0]" + ",".join(filters) + port)
            input_index += 1
        layout = f"hstack=inputs={n}:shortest=1,pad=960:540:0:{top}:color=0x08101C," if n > 1 else ""
        nodes.append("".join(panels) + layout + overlays(work, i, row, height, top) + f"[v{i}]")
        inputs += ["-i", Path(row["shots"][0]) / "shot.wav"]
        samples = row["samples"]
        nodes.append(f"[{input_index}:a:0]aformat=sample_rates=48000:channel_layouts=stereo,"
                     f"apad=whole_len={samples},atrim=end_sample={samples},asetpts=N/SR/TB[a{i}]")
        input_index += 1
        concat.append(f"[v{i}][a{i}]")
    nodes.append("".join(concat) + f"concat=n={len(cuts)}:v=1:a=1[v][a]")
    (work / "filters.txt").write_text(";\n".join(nodes), encoding="utf-8")
    return inputs


def encode(path, work, args, small):
    profile = ["-profile:v", "baseline", "-level:v", "3.0", "-maxrate", "760k", "-bufsize", "1250k"] if small else []
    fps = 30 if small else 60
    ff(*args, "-r", fps, "-fps_mode", "cfr", "-c:v", "libx264", "-preset", "fast", *profile,
       "-crf", 21 if small else 16, "-g", fps, "-tag:v", "avc1", "-pix_fmt", "yuv420p",
       "-c:a", "aac", "-b:a", "80k" if small else "160k", "-ar", 48000, "-ac", 2,
       "-movflags", "+faststart", path, cwd=work)


def verify(path, frames, small):
    media = streams(path)
    v, a = media["video"], media["audio"]
    check_format(v, 480 if small else 960, 30 if small else 60, path)
    want = (frames+1)//2 if small else frames
    if (int(v["nb_frames"]) != want or v["codec_name"] != "h264" or v["pix_fmt"] != "yuv420p"
            or a["codec_name"] != "aac" or int(a["sample_rate"]) != 48000 or a["channels"] != 2
            or small and "Baseline" not in v["profile"] or abs(float(a["duration"])-frames/60) > .04):
        raise ValueError(f"Unexpected encoding or timing in {path} ({v['nb_frames']} frames, expected {want})")
    with path.open("rb") as f:
        header = f.read(4*1024*1024)
    if not 0 < header.find(b"moov") < header.find(b"mdat"):
        raise ValueError(f"Expected fast start in {path}")
    ff("-i", path, "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-")
    print(path.name, v["nb_frames"], v["duration"], path.stat().st_size, flush=True)
    return dict(name=path.name, frames=want, fps=v["avg_frame_rate"], videoSeconds=float(v["duration"]),
                audioSeconds=float(a["duration"]), bytes=path.stat().st_size, fullDecode=True)


def build(config, output):
    if output.exists():
        raise FileExistsError("Provide a new output directory")
    font = Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts" / "malgunbd.ttf"
    if not font.is_file():
        raise FileNotFoundError(font)
    cuts = plan(config)
    if any(output.is_relative_to(Path(f)) for row in cuts for f in row["shots"]):
        raise ValueError("Keep the output outside the shot directories")
    frames = sum(row["frames"] for row in cuts)
    output.mkdir(parents=True)
    full, compact = output / "steps.mp4", output / "steps-small.mp4"
    with tempfile.TemporaryDirectory(dir=output, prefix="encode-") as temp:
        work = Path(temp)
        shutil.copyfile(font, work / "malgunbd.ttf")
        args = graph(work, cuts)
        encode(full, work, ["-filter_complex_threads", 3, *args, "-/filter_complex", "filters.txt",
                            "-map", "[v]", "-map", "[a]"], False)
        encode(compact, work, ["-i", full, "-vf", "fps=30:round=up,scale=480:270:flags=lanczos,setsar=1"], True)
    verified = [verify(full, frames, False), verify(compact, frames, True)]
    info = dict(cuts=cuts, totalFrames=frames, seconds=round(frames/60, 6), verified=verified)
    (output / "reel.json").write_text(json.dumps(info, ensure_ascii=False, indent=2)+"\n", encoding="utf8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("config", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    build(args.config.resolve(strict=True), args.output.resolve())
