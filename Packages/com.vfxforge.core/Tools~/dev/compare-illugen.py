"""Compare synchronized VfxForge takes using FFmpeg only, one source frame per output frame.

Usage: python compare-illugen.py first.mp4 second.mp4 --right-label "+ IlluGen 제작본" --output pair.mp4
The inputs can also be Forge result JSON files. Crop and labels are identical except for the two headers.
References: FFmpeg https://ffmpeg.org/ffmpeg-filters.html#hstack and #setpts_002c-asetpts,
Documentation~/trials/compare.py. Keep source 60 fps samples, discard no frames and add no interpolation.
"""

import os
import argparse
import json
import subprocess
from fractions import Fraction
from pathlib import Path

BG = "0x0B0C16"
SILVER = "0xC4C6E3"
MINT = "0x7BE5DA"


def metadata(path, project):
    anchors = []
    if path.suffix.lower() == ".json":
        doc = json.loads(path.read_text(encoding="utf-8-sig"))
        directory = project / doc["shot"]["dir"]
        path = directory / "shot.mp4"
        review = directory / "review" / "review.json"
        if review.exists():
            cues = json.loads(review.read_text(encoding="utf-8-sig"))
            anchors = [round(beat["wall"] * cues["fps"]) for beat in cues["beats"]]
    probe = subprocess.check_output([
        "ffprobe", "-v", "error", "-select_streams", "v:0", "-show_entries",
        "stream=width,height,avg_frame_rate,nb_frames", "-of", "json", str(path)
    ])
    stream = json.loads(probe)["streams"][0]
    spec = (stream["width"], stream["height"], Fraction(stream["avg_frame_rate"]),
            int(stream["nb_frames"]))
    return path, spec, anchors


def main():
    ap = argparse.ArgumentParser(description="Frame-locked, half-speed split screen.")
    ap.add_argument("left", type=Path)
    ap.add_argument("right", type=Path)
    ap.add_argument("--project", type=Path, default=Path(os.environ.get("VFXFORGE_PROJECT","G:/VfxTrial/codex")))
    ap.add_argument("--output", type=Path, required=True)
    ap.add_argument("--left-label", default="기존 셰이더")
    ap.add_argument("--right-label", default="+ IlluGen 제작본")
    ap.add_argument("--captions", nargs=3, default=["일식 등장", "공전", "마지막 충돌"])
    ap.add_argument("--times", nargs=4, type=float, default=[2.2, 3.05, 5.08, 6.4],
                    help="Source seconds: start, two section changes and exclusive end.")
    ap.add_argument("--center", type=float, default=.539, help="Shared horizontal focal point, 0 to 1.")
    ap.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgunbd.ttf"))
    args = ap.parse_args()
    left, spec, first = metadata(args.left, args.project)
    right, other, second = metadata(args.right, args.project)
    if spec != other or (first and second and first != second):
        ap.error("The sources must have matching geometry, FPS, frame counts and cue frames.")
    if args.output.resolve() in {left.resolve(), right.resolve()} or args.output.suffix.lower() != ".mp4":
        ap.error("Choose a separate MP4 output path.")
    w, h, fps, length = spec
    frames = [round(t * fps) for t in args.times]
    if not (0 <= frames[0] < frames[1] < frames[2] < frames[3] <= length):
        ap.error(f"Required: four increasing cue times within {length / fps:.3f} s.")
    if not 0 <= args.center <= 1 or not args.font.is_file():
        ap.error("Check --center and --font.")
    width = 2 * round(h * 956 / 1800)
    if width > w:
        ap.error("The source must be at least 956:900 wide.")
    x0 = max(0, min(w - width, 2 * round((args.center*w-width/2)/2)))
    rate = fps / 2
    font = args.font.resolve().as_posix().replace(":", "\\:")
    start, end = frames[0], frames[-1]
    cut = (f"trim=start_frame={start}:end_frame={end},settb=1/({rate}),setpts=N,"
           f"crop={width}:{h}:{x0}:0,scale=956:900:flags=lanczos,setsar=1")
    filters = [f"[0:v]{cut}[a]", f"[1:v]{cut}[b]"]
    graphics = [f"[a][b]hstack,pad=1920:1080:4:104:color={BG}"]
    # Cut a narrow seam from inside both panels. Labels and stage indicators stay outside the picture.
    def box(x, y, bw, bh, color, enable=""):
        graphics.append(f"drawbox=x={x}:y={y}:w={bw}:h={bh}:color={color}:t=fill{enable}")

    def caption(value, x, y, px, color, enable=""):
        if any(c in value for c in "'\\:\n\r"):
            ap.error("Use single-line captions without quotes, backslashes or colons.")
        graphics.append(
            f"drawtext=fontfile='{font}':text='{value}':expansion=none:fontsize={px}:"
            f"fontcolor={color}:x={x}-tw/2:y={y}-th/2{enable}"
        )

    box(956, 104, 8, 900, BG)
    box(4, 101, 952, 3, SILVER + "@0.68")
    box(964, 101, 952, 3, MINT + "@0.75")
    caption(args.left_label, 480, 50, 39, "0xF2F2FE")
    caption(args.right_label, 1440, 50, 39, "0xF2F2FE")
    caption("A", 54, 50, 25, SILVER)
    caption("B", 1866, 50, 25, MINT)
    caption("0.5x", 960, 50, 29, "0xEBDAAF")
    for x in (889, 1029):
        box(x, 34, 2, 36, "0x383948")
    for k, value in enumerate(args.captions):
        left_edge = 640 * k
        active = f":enable='between(n,{frames[k]-start},{frames[k+1]-start-1})'"
        title = f"0{k+1}    {value}"
        caption(title, left_edge+320, 1038, 25, "0x888BA9")
        caption(title, left_edge+320, 1038, 25, "0xFBFAFF", active)
        box(left_edge+4, 1074, 632, 6, "0x25273C")
        box(left_edge+4, 1074, 632, 6, "0xB5A6ED", active)
    graph = ";".join(filters + [",".join(graphics) + "[v]"])
    subprocess.run([
        "ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error", "-n",
        "-i", str(left), "-i", str(right), "-filter_complex", graph, "-map", "[v]", "-an",
        "-c:v", "libx264", "-preset", "fast", "-crf", "15", "-pix_fmt", "yuv420p",
        "-r", str(rate), "-fps_mode", "cfr", "-movflags", "+faststart", str(args.output)
    ], check=True)
    _, result, _ = metadata(args.output, args.project)
    if result != (1920, 1080, rate, end-start):
        raise RuntimeError(f"Unexpected export {result}")
    print(f"{args.output}  {result[3]} frames at {rate} fps, {result[3]/rate:.3f} s")


if __name__ == "__main__":
    main()
