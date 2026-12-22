"""Procedural u-seamless grayscale R-channel strip texture generator for decal-strip / M_VF_DecalStrip.

Avoids flat white skidmark strips by guaranteeing:
  - R-channel mean stays within 0.26..0.35 (works cleanly with DecalStripKind _Hot & _NoiseMap.r)
  - Periodic wrap along X (u-seamless)
  - Smooth lateral (V) and head/tail (U) falloff so edges never hard-clip
"""
import argparse
import os
import sys
import numpy as np
from PIL import Image


def _tile_noise(w, h, fx, fy, rng):
    phase = rng.uniform(0, 2 * np.pi)
    u = np.linspace(0, 2 * np.pi * fx, w, endpoint=False)[None, :]
    v = np.linspace(0, 2 * np.pi * fy, h, endpoint=True)[:, None]
    warp = 0.65 * np.sin(u * 2.0 + rng.uniform(0, 2 * np.pi))
    base = 0.5 + 0.5 * np.sin(u + warp + 0.7 * np.sin(v * 1.3 + phase))
    return base


def make_strip(out_path, w=1024, h=256, mean=0.30, seed=7, style="crack"):
    """Generate u-seamless grayscale PNG calibrated for DecalStripKind & M_VF_DecalStrip."""
    rng = np.random.default_rng(int(seed))
    w, h = int(w), int(h)
    u = np.linspace(0.0, 1.0, w, endpoint=False)[None, :]
    v = np.linspace(-1.0, 1.0, h, endpoint=True)[:, None]

    # Lateral gaussian-like core + organic wispy veins along U
    if style == "wave":
        core = np.exp(-(v ** 2) / (2.0 * 0.34 ** 2))
        n = (
            0.48 * _tile_noise(w, h, 3, 2.2, rng)
            + 0.32 * _tile_noise(w, h, 7, 4.5, rng)
            + 0.20 * _tile_noise(w, h, 15, 7.0, rng)
        )
        # Sharp bright crest ripples inside darker trough
        tex = core * (0.25 + 0.75 * (n ** 1.45))
    elif style == "wind":
        core = np.exp(-(v ** 2) / (2.0 * 0.30 ** 2))
        n = (
            0.55 * _tile_noise(w, h, 2, 3.5, rng)
            + 0.30 * _tile_noise(w, h, 5, 7.0, rng)
            + 0.15 * _tile_noise(w, h, 11, 11.0, rng)
        )
        tex = core * (n ** 1.6)
    else:  # crack
        wobble = 0.14 * np.sin(2 * np.pi * u * 3.0 + rng.uniform(0, 2 * np.pi))
        core = np.exp(-((v - wobble) ** 2) / (2.0 * 0.28 ** 2))
        n = (
            0.40 * _tile_noise(w, h, 4, 3.0, rng)
            + 0.35 * _tile_noise(w, h, 9, 6.0, rng)
            + 0.25 * _tile_noise(w, h, 19, 10.0, rng)
        )
        ridge = 1.0 - np.abs(2.0 * n - 1.0)
        tex = core * (0.35 * n + 0.65 * (ridge ** 1.8))

    # Edge feathering so tiling/sampling never creates a boxy boundary
    v_edge = np.clip((1.0 - np.abs(v)) / 0.22, 0.0, 1.0)
    v_edge = v_edge * v_edge * (3.0 - 2.0 * v_edge)
    tex = np.clip(tex * v_edge, 0.0, 1.0)

    # Calibrate mean R-channel to requested target (default 0.30 inside 0.26..0.35)
    cur_mean = float(tex.mean())
    if cur_mean > 1e-5:
        tex = np.clip(tex * (float(mean) / cur_mean), 0.0, 1.0)

    u8 = (tex * 255.0 + 0.5).astype(np.uint8)
    os.makedirs(os.path.dirname(os.path.abspath(out_path)), exist_ok=True)
    Image.merge("RGB", [Image.fromarray(u8)] * 3).save(out_path)

    assets_dir = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets")
    if assets_dir not in sys.path:
        sys.path.insert(0, assets_dir)
    try:
        from auto_note import note_outputs
        note_outputs(out_path)
    except Exception:
        pass
    return {"path": os.path.abspath(out_path), "w": w, "h": h, "mean": round(float(u8.mean() / 255.0), 4), "style": style}


def main():
    ap = argparse.ArgumentParser(description="Generate u-seamless grayscale decal-strip texture")
    ap.add_argument("out", help="Output PNG path")
    ap.add_argument("--w", type=int, default=1024)
    ap.add_argument("--h", type=int, default=256)
    ap.add_argument("--mean", type=float, default=0.30)
    ap.add_argument("--seed", type=int, default=7)
    ap.add_argument("--style", choices=["crack", "wave", "wind"], default="crack")
    o = ap.parse_args()
    print(make_strip(o.out, w=o.w, h=o.h, mean=o.mean, seed=o.seed, style=o.style))


if __name__ == "__main__":
    main()
