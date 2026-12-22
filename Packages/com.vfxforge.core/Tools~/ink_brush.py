"""먹 붓 결 텍스처(T_InkBrush.png): 호 겹의 streak 칸을 먹 모습에서 바꿔 끼운다.

u(가로) = 호 길이(0 꼬리 → 1 머리), v(세로) = 안 0 → 바깥 1. 레시피 겹이 쓰는 T_SlashStreak와 같은 배치.
- 털 결: v 방향으로 촘촘하고 u 방향으로 길게 늘어난 줄. 털 사이가 비어 마른 붓 자국이 된다.
- 몸통: 바깥 날 쪽(v 0.45~0.97)에 먹이 짙게 몰린다. 안쪽 가장자리는 u를 따라 들쭉날쭉하다.
- 마름: 꼬리(u→0)로 갈수록 털이 끊긴다. 머리 쪽은 거의 다 찬다.
- 색(rgb)은 거의 1(모습 팔레트가 먹 농도를 정한다), 털 결만 조금 어둡게.

numpy, scipy, Pillow만 쓴다(블렌더 없음). 같은 seed면 같은 그림.
    python ink_brush.py --out <Assets/VfxForge/Art> [--seed 7]
"""
import argparse
import os
import sys

import numpy as np
from PIL import Image
from scipy.ndimage import zoom

W, H = 512, 128


def stretched(rng, cu, cv, octaves=4):
    """u로 길고 v로 촘촘한 값 잡음(0~1). cu, cv = 첫 옥타브 격자 수."""
    acc = np.zeros((H, W))
    amp, total = 1.0, 0.0
    for k in range(octaves):
        gu, gv = cu * 2 ** k, cv * 2 ** k
        g = rng.random((gv + 3, gu + 3))
        z = zoom(g, ((H + 3 * H / gv) / (gv + 3), (W + 3 * W / gu) / (gu + 3)), order=3)
        acc += amp * z[:H, :W]
        total += amp
        amp *= 0.55
    acc /= total
    lo, hi = np.percentile(acc, 2), np.percentile(acc, 98)
    return np.clip((acc - lo) / max(hi - lo, 1e-6), 0, 1)


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def build(seed):
    rng = np.random.default_rng(seed)
    u = np.ones((H, 1)) * np.linspace(0, 1, W)[None, :]
    v = np.linspace(0, 1, H)[:, None] * np.ones((1, W))
    bristle = stretched(rng, 3, 40)          # 털 한 올 한 올(가로로 긴 줄)
    clump = stretched(rng, 6, 10, 3)         # 털 뭉치(먹이 고인 곳)
    rag = stretched(rng, 10, 2, 3)[0]        # 안쪽 가장자리 들쭉날쭉(u 따라)

    inner = 0.42 + 0.16 * (rag[None, :] - 0.5)
    body = smooth(inner, inner + 0.1, v) * smooth(1.0, 0.95, v)
    dry = 0.55 * (1 - u) ** 1.3 + 0.12            # 꼬리일수록 높은 문턱 = 더 마름
    fibre = 0.65 * bristle + 0.35 * clump
    cover = smooth(dry - 0.08, dry + 0.08, fibre)
    edge = np.exp(-((v - 0.9) / 0.05) ** 2)       # 바깥 날에 먹이 몰린 줄
    alpha = np.clip(body * (0.25 + 0.75 * cover) + 0.6 * edge * body, 0, 1)
    lum = np.clip(1.0 - 0.18 * (1 - bristle) - 0.1 * edge, 0, 1)
    return np.dstack([lum, lum, lum, alpha])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--seed", type=int, default=7)
    a = ap.parse_args()
    rgba = build(a.seed)
    # 맨 위 줄이 v=1(바깥)이 되게 뒤집어 저장(유니티 UV는 아래가 0)
    img = Image.fromarray((np.flipud(rgba) * 255 + 0.5).astype(np.uint8), "RGBA")
    os.makedirs(a.out, exist_ok=True)
    path = os.path.join(a.out, "T_InkBrush.png")
    img.save(path)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets"))
    from auto_note import note_outputs
    note_outputs(path)
    print("saved", path, img.size, "alpha mean %.2f" % rgba[..., 3].mean())


if __name__ == "__main__":
    main()
