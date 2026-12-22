# Asset measurements without Unity. Used by catalog.py scan (package and loose files).
# Methods follow Gemini's 12-11 profiler (Documentation~/research/research_notes/에셋 프로파일링/gemini/),
# rewritten with numpy and with English keys only.
import colorsys
import io
import re
import struct
import zlib

import numpy as np

FBX_TICK_PER_SEC = 46186158000
ACTOR_BONES = 15     # LimbNode count: a skeleton, not a prop with one animated node
ACTOR_CURVES = 20    # AnimationCurveNode count (about 3 per bone)
ACTOR_PATHS = 15     # distinct animated transform paths in a generic .anim


# ---------- audio ----------

def _pcm(data):
    """wav 바이트 → (모노 평균, 표본율, 채널, 비트) 또는 None. 읽기는 Tools~/wavio.py 하나로(12-12 검토)."""
    import os
    import sys
    tools = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    if tools not in sys.path:
        sys.path.insert(0, tools)
    import wavio
    try:
        y, sr, bits = wavio.parse(data)
    except wavio.WavError:
        return None
    if len(y) < 10:
        return None
    return y.mean(axis=1), sr, y.shape[1], bits


def wav(data):
    """RIFF wav → {dur, sr, ch, bits, peakDb, rmsDb, crestDb, attackMs, tailSec, zcrHz, tone, loop}. None if not a wav."""
    got = _pcm(data)
    if got is None:
        return None
    y, sr, ch, bits = got
    a = np.abs(y)
    peak = float(a.max())
    rms = float(np.sqrt(np.mean(y * y)))
    peak_db = 20 * np.log10(max(peak, 1e-6))
    rms_db = 20 * np.log10(max(rms, 1e-6))
    # 10 ms envelope: attack = first bin above -30 dB of peak → peak bin; tail = peak bin → last bin above -28 dB
    hop = max(1, int(sr * 0.01))
    env = np.maximum.reduceat(a, np.arange(0, len(a), hop))
    top = int(env.argmax())
    above = np.nonzero(env >= peak * 0.0316)[0]
    first = int(above[0]) if len(above) else 0
    loud_above = np.nonzero(env >= peak * 0.25)[0]
    loud_first = int(loud_above[0]) if len(loud_above) else top
    above = np.nonzero(env >= peak * 0.04)[0]
    last = int(above[-1]) if len(above) else len(env) - 1
    dt = hop / sr
    zcr = float(np.count_nonzero(np.signbit(y[1:]) != np.signbit(y[:-1]))) * sr / (2.0 * max(1, len(y) - 1))
    dur = len(y) / sr
    return {
        "dur": round(dur, 3), "sr": sr, "ch": ch, "bits": bits,
        "peakDb": round(float(peak_db), 1), "rmsDb": round(float(rms_db), 1), "crestDb": round(float(peak_db - rms_db), 1),
        "peakSec": round(top * dt, 3), "loudStartSec": round(loud_first * dt, 3),
        "attackMs": round(max(0, top - first) * dt * 1000, 1), "tailSec": round(max(0, last - top) * dt, 3),
        "zcrHz": round(zcr, 1),
        "tone": "sub_bass" if zcr < 650 else ("mid_body" if zcr < 2400 else "bright_crisp"),
        # steady level to the end and long enough: a loop candidate
        "loop": bool(dur >= 1.5 and peak_db - rms_db < 13.5 and env[-1] >= peak * 0.15),
    }


# ---------- motion ----------

RIG = {"0": "none", "1": "legacy", "2": "generic", "3": "humanoid"}


def fbx_data(data):
    """FBX bytes → {curves, bones, dur, fps}. dur/fps from the first KeyTime array (binary FBX only)."""
    m = {"curves": data.count(b"AnimationCurveNode"), "bones": data.count(b"LimbNode"), "dur": None, "fps": None}
    i = data.find(b"KeyTime")
    if data[:18] == b"Kaydara FBX Binary" and i >= 0 and data[i + 7:i + 8] == b"l" and i + 20 <= len(data):
        count, enc, size = struct.unpack("<III", data[i + 8:i + 20])
        if 2 <= count <= 1000000:
            body = data[i + 20:i + 20 + size]
            try:
                arr = zlib.decompress(body) if enc == 1 else body
            except zlib.error:
                arr = b""
            if len(arr) >= count * 8:
                t0, t1 = struct.unpack("<q", arr[:8])[0], struct.unpack("<q", arr[(count - 1) * 8:count * 8])[0]
                d = (t1 - t0) / FBX_TICK_PER_SEC
                if 0.03 <= d <= 600:
                    m["dur"], m["fps"] = round(d, 3), round((count - 1) / d, 1)
    return m


def fbx_meta(meta):
    """ModelImporter .meta → {rig, keepXZ, loop}."""
    rig = re.search(r"\banimationType: (\d)", meta or "")
    return {"rig": RIG.get(rig.group(1), "unknown") if rig else "unknown",
            "keepXZ": bool(re.search(r"\bkeepOriginalPositionXZ: 1\b", meta or "")),
            "loop": bool(re.search(r"\bloopTime: 1\b", meta or ""))}


def fbx(data, meta=""):
    return {**fbx_data(data), **fbx_meta(meta)}


def mesh_bounds(data, ext=".obj"):
    """Mesh bytes (.obj text or binary .fbx) → {verts, size:[wx,wy,wz], longAxis}. None if unreadable."""
    if not data:
        return None
    pts = None
    ext_l = (ext or "").lower()
    if ext_l == ".fbx" or data[:18] == b"Kaydara FBX Binary":
        if data[:18] != b"Kaydara FBX Binary":
            return None
        idx = 0
        all_pts = []
        while True:
            i = data.find(b"Vertices", idx)
            if i < 0:
                break
            idx = i + 8
            if i + 21 <= len(data) and data[i + 8:i + 9] == b"d":
                count, enc, size = struct.unpack("<III", data[i + 9:i + 21])
                body = data[i + 21:i + 21 + size]
                try:
                    arr = zlib.decompress(body) if enc == 1 else body
                except zlib.error:
                    arr = b""
                if count >= 3 and count % 3 == 0 and len(arr) >= count * 8:
                    v = np.frombuffer(arr[:count * 8], "<f8").reshape(-1, 3)
                    all_pts.append(v)
        if not all_pts:
            return None
        pts = np.vstack(all_pts)
        span_raw = pts.max(axis=0) - pts.min(axis=0)
        if float(span_raw.max()) > 20.0:
            pts = pts * 0.01  # FBX authored in cm → convert to meters
    elif ext_l == ".obj" or ext_l == "":
        text = data.decode("utf-8", "replace")
        rows = []
        for line in text.splitlines():
            if line.startswith("v "):
                parts = line.split()
                if len(parts) >= 4:
                    try:
                        rows.append((float(parts[1]), float(parts[2]), float(parts[3])))
                    except ValueError:
                        pass
        if not rows:
            return None
        pts = np.asarray(rows, dtype=np.float64)
    else:
        return None

    bmin = pts.min(axis=0)
    bmax = pts.max(axis=0)
    span = bmax - bmin
    axes = ("x", "y", "z")
    long_axis = axes[int(np.argmax(span))]
    return {
        "verts": int(len(pts)),
        "min": [round(float(v), 4) for v in bmin],
        "max": [round(float(v), 4) for v in bmax],
        "size": [round(float(v), 4) for v in span],
        "longAxis": long_axis,
    }


TRANSFORM_CURVES = {"m_RotationCurves", "m_CompressedRotationCurves", "m_EulerCurves", "m_PositionCurves", "m_ScaleCurves"}


def anim(data):
    """AnimationClip YAML → {dur, loop, curves, paths, rig}. rig humanoid when it drives Root/muscle curves."""
    text = data.decode("utf-8", "replace")
    stop = re.search(r"\bm_StopTime: ([-\d.eE]+)", text)
    start = re.search(r"\bm_StartTime: ([-\d.eE]+)", text)
    attrs = re.findall(r"\battribute: (\S+)", text)
    # bone paths: only transform curves count (UI/material clips animate m_FloatCurves on many paths)
    paths, section = set(), ""
    for line in text.splitlines():
        sm = re.match(r"  (m_\w+Curves):", line)
        if sm:
            section = sm.group(1)
            continue
        if re.match(r"  \w", line):
            section = ""
        pm = re.match(r"\s+path: (\S.*)", line)
        if pm and section in TRANSFORM_CURVES:
            paths.add(pm.group(1))
    humanoid = any(a.startswith(("RootT.", "RootQ.", "MotionT.", "MotionQ.")) for a in attrs)
    return {"dur": round(float(stop.group(1)) - (float(start.group(1)) if start else 0.0), 3) if stop else None,
            "loop": bool(re.search(r"\bm_LoopTime: 1\b", text)),
            "curves": len(attrs), "paths": len(paths), "rig": "humanoid" if humanoid else "generic"}


def is_actor_motion(m):
    """A body moving (character, creature, weapon rig), not a prop/UI/door clip. From measured counts, not names."""
    if m.get("rig") == "humanoid" and m.get("curves", 0) >= ACTOR_CURVES:
        return True
    if "bones" in m:
        return m["bones"] >= ACTOR_BONES and m.get("curves", 0) >= ACTOR_CURVES
    return m.get("paths", 0) >= ACTOR_PATHS and m.get("curves", 0) >= ACTOR_CURVES


# ---------- effect prefab ----------

PS_BLOCK = re.compile(rb"--- !u!198 [^\n]*\n(.*?)(?=\n--- !u!|\Z)", re.S)
START_COLOR = re.compile(rb"startColor:\s*\n(?:[ \t]+\w+:[^\n]*\n)*?[ \t]+maxColor: \{r: ([-\d.eE]+), g: ([-\d.eE]+), b: ([-\d.eE]+), a: ([-\d.eE]+)\}")


def _num(block, pat):
    m = re.search(pat, block)
    return float(m.group(1)) if m else 0.0


def _curve_max(block, name):
    """MinMaxCurve upper bound: the larger constant when minMaxState is 3 (random between two constants), else scalar."""
    m = re.search(rb"\n\s*" + name + rb":\s*\n(?:\s+\w+:[^\n]*\n)*?\s+scalar: ([-\d.eE]+)(?:\s*\n\s*minScalar: ([-\d.eE]+))?", block)
    if not m:
        return 0.0
    st = re.search(rb"\n\s*" + name + rb":\s*\n(?:\s+\w+:[^\n]*\n)*?\s+minMaxState: (\d+)", block)
    sc = float(m.group(1))
    return max(sc, float(m.group(2))) if st and st.group(1) == b"3" and m.group(2) else sc


def hexcolor(r, g, b):
    c = [max(0, min(255, int(round(v * 255)))) for v in (r, g, b)]
    return "#%02X%02X%02X" % tuple(c)


def fx(data):
    """Effect prefab YAML → {systems, looping, duration, vfxGraph, light, trail, audio, meshParticles, radius, color}.
    duration = longest (delay + emit length + max lifetime). radius (m) is a rough reach: max(shape radius, size/2) + speed
    × lifetime(0.2–1.2 s) × 0.35, times root scale. VFX Graph values need Unity (vfx prefab-size)."""
    data = data or b""
    blocks = PS_BLOCK.findall(data)
    dur, loop, reach, color = 0.0, False, 0.0, None
    for b in blocks:
        loop |= _num(b, rb"\n\s*looping: (\d+)") > 0
        life = _curve_max(b, rb"startLifetime")
        dur = max(dur, _curve_max(b, rb"startDelay") + _num(b, rb"\n\s*lengthInSec: ([-\d.eE]+)") + life)
        reach = max(reach, max(_num(b, rb"\n\s*radius: ([-\d.eE]+)"), _curve_max(b, rb"startSize") * 0.5)
                    + _curve_max(b, rb"startSpeed") * min(max(life, 0.2), 1.2) * 0.35)
        c = START_COLOR.search(b)
        if c and float(c.group(4)) > 0.05:
            hx = hexcolor(*(float(c.group(k)) for k in (1, 2, 3)))
            if color is None or (color == "#FFFFFF" and hx != "#FFFFFF"):
                color = hx
    sc = re.search(rb"m_LocalScale: \{x: ([-\d.eE]+), y: ([-\d.eE]+), z: ([-\d.eE]+)\}", data)
    scale = max(0.1, min(20.0, max(abs(float(v)) for v in sc.groups()))) if sc else 1.0
    return {"systems": len(blocks), "looping": loop, "duration": round(dur, 2), "vfxGraph": b"--- !u!2083052967 " in data,
            "light": b"--- !u!108 " in data,
            "trail": bool(re.search(rb"TrailModule:\s*\n\s*serializedVersion: \d+\s*\n\s*enabled: 1", data)) or b"--- !u!96 " in data,
            "audio": b"--- !u!82 " in data, "meshParticles": b"m_RenderMode: 4" in data,
            "radius": round(min(40.0, reach * scale), 2), "color": color}


# ---------- images ----------

def family(r, g, b):
    """Colour family from 0–255 RGB: white/grey/black for low saturation, else a hue name."""
    h, s, v = colorsys.rgb_to_hsv(r / 255.0, g / 255.0, b / 255.0)
    if s < 0.2 or v < 0.12:
        return "black" if v < 0.2 else ("white" if v > 0.85 else "grey")
    deg = h * 360
    for top, name in ((15, "red"), (45, "orange"), (70, "yellow"), (160, "green"), (195, "cyan"), (255, "blue"),
                      (290, "purple"), (335, "pink"), (361, "red")):
        if deg < top:
            return name


def image(data, preview=False):
    """Image bytes → {w, h, alpha(uses transparency), hex, family}. preview=True drops the flat background (the most
    common border colour, Unity previews are grey) before averaging. None if PIL cannot read it."""
    try:
        from PIL import Image
        im = Image.open(io.BytesIO(data))
        w, h = im.size
        im.draft("RGB", (128, 128))
        im = im.convert("RGBA")
        im.thumbnail((96, 96))
    except Exception:
        return None
    px = np.asarray(im, dtype=np.float64).reshape(-1, 4)
    alpha = bool(px[:, 3].min() < 250)
    keep = px[px[:, 3] > 32]
    if preview and len(keep):
        a = np.asarray(im, dtype=np.float64)
        border = np.concatenate([a[0], a[-1], a[:, 0], a[:, -1]])[:, :3]
        q = (border // 8).astype(int)
        vals, counts = np.unique(q, axis=0, return_counts=True)
        bg = vals[counts.argmax()] * 8 + 4
        fg = keep[np.abs(keep[:, :3] - bg).max(axis=1) > 24]
        # effect colour = saturated pixels; a preview with only greys (empty particle preview, checker) has none
        rgb = fg[:, :3]
        sat = (rgb.max(axis=1) - rgb.min(axis=1)) / np.maximum(rgb.max(axis=1), 1)
        fg = fg[(sat > 0.25) & (rgb.max(axis=1) > 40)]
        if len(fg) < max(4, 0.01 * len(keep)):
            return {"w": w, "h": h, "alpha": alpha, "hex": None, "family": None}
        keep = fg
    if not len(keep):
        return {"w": w, "h": h, "alpha": alpha, "hex": None, "family": None}
    rgb = keep[:, :3].mean(axis=0)
    return {"w": w, "h": h, "alpha": alpha, "hex": hexcolor(*(rgb / 255.0)), "family": family(*rgb)}


def image_size(data):
    """Header only: {w, h, mode} (mode e.g. RGBA means an alpha channel exists). None if PIL cannot read it."""
    try:
        from PIL import Image
        im = Image.open(io.BytesIO(data))
        return {"w": im.size[0], "h": im.size[1], "mode": im.mode}
    except Exception:
        return None


def thumbnail(data, path, size=128):
    from PIL import Image
    im = Image.open(io.BytesIO(data))
    im.draft("RGB", (size, size))
    im = im.convert("RGBA")
    im.thumbnail((size, size))
    im.save(path)


def inspect_file(path):
    """Measure a local asset file (.wav, .fbx, .obj, image) without Unity."""
    import json as _json
    import os
    ext = os.path.splitext(path)[1].lower()
    with open(path, "rb") as f:
        data = f.read()
    out = {"path": os.path.abspath(path), "ext": ext, "bytes": len(data)}
    if ext == ".wav":
        out["wav"] = wav(data)
    elif ext in (".fbx", ".obj"):
        out["meshBounds"] = mesh_bounds(data, ext)
        if ext == ".fbx":
            out["fbx"] = fbx_data(data)
    elif ext in (".png", ".jpg", ".jpeg", ".tga"):
        out["image"] = image(data)
    return out


if __name__ == "__main__":
    import argparse
    import json as _json
    ap = argparse.ArgumentParser(description="Measure WAV onset/loudness or FBX/OBJ bounds without Unity")
    ap.add_argument("paths", nargs="+", help="One or more asset file paths")
    args = ap.parse_args()
    items = [inspect_file(p) for p in args.paths]
    print(_json.dumps(items[0] if len(items) == 1 else items, ensure_ascii=False, indent=2))
