"""Detect and feather hard square border leaks in VFX textures/sheets (ComfyUI / Nano Banana / procedural)."""
import argparse
import os
import sys

import numpy as np
from PIL import Image


def check_border_leak(rgba, threshold=0.04):
    """Return {'borderMax': float, 'borderMean': float, 'hasLeak': bool} for an HxWx4 float/uint8 array."""
    arr = np.asarray(rgba, dtype=np.float32)
    if arr.max() > 1.0:
        arr = arr / 255.0
    if arr.ndim == 2:
        ch = arr
    elif arr.shape[2] == 4:
        # For additive black-bg RGB textures with opaque alpha=1, measure RGB edge; for alpha textures measure A*maxRGB
        alpha = arr[..., 3]
        rgb_max = arr[..., :3].max(axis=-1)
        ch = alpha * rgb_max if alpha.min() < 0.99 else rgb_max
    else:
        ch = arr[..., :3].max(axis=-1)
    border = np.concatenate([ch[0, :], ch[-1, :], ch[:, 0], ch[:, -1]])
    b_max = float(border.max()) if border.size else 0.0
    b_mean = float(border.mean()) if border.size else 0.0
    return {"borderMax": round(b_max, 4), "borderMean": round(b_mean, 4), "hasLeak": b_max > float(threshold)}


def feather_image(img, mode="radial", inner=0.72, outer=0.98):
    """Apply smooth radial or box edge feathering to RGBA PIL Image to prevent square clipping artifacts."""
    im = img.convert("RGBA")
    w, h = im.size
    arr = np.asarray(im, dtype=np.float32) / 255.0
    yy, xx = np.mgrid[0:h, 0:w]
    nx = (xx + 0.5) / w * 2.0 - 1.0
    ny = (yy + 0.5) / h * 2.0 - 1.0
    d = np.hypot(nx, ny) if mode == "radial" else np.maximum(np.abs(nx), np.abs(ny))
    t = np.clip((d - float(inner)) / max(1e-4, float(outer) - float(inner)), 0.0, 1.0)
    mask = 1.0 - (t * t * (3.0 - 2.0 * t))

    # Preserve transparent vs additive black-bg semantics cleanly
    if arr[..., 3].min() >= 0.99:
        arr[..., :3] *= mask[..., None]
    else:
        arr[..., 3] *= mask
    return Image.fromarray(np.clip(arr * 255.0 + 0.5, 0, 255).astype(np.uint8), "RGBA")


def main():
    ap = argparse.ArgumentParser(description="Check or feather hard square edges on VFX textures")
    ap.add_argument("src")
    ap.add_argument("dst", nargs="?")
    ap.add_argument("--mode", choices=["radial", "box"], default="radial")
    ap.add_argument("--inner", type=float, default=0.72)
    ap.add_argument("--outer", type=float, default=0.98)
    ap.add_argument("--check-only", action="store_true")
    o = ap.parse_args()

    im = Image.open(o.src)
    info = check_border_leak(np.asarray(im.convert("RGBA")))
    if o.check_only or not o.dst:
        print(info)
        return
    out = feather_image(im, mode=o.mode, inner=o.inner, outer=o.outer)
    parent = os.path.dirname(os.path.abspath(o.dst))
    if parent:
        os.makedirs(parent, exist_ok=True)
    out.save(o.dst)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(o.dst)
    print("wrote", o.dst, info)


if __name__ == "__main__":
    main()
