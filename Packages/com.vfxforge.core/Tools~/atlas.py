# 연기 시뮬레이션 장들(PNG)을 n×n(또는 cols×rows) 그림판 하나로 모은다(Particle 겹 flipbook용).
# python atlas.py --frames <폴더(f*.png)> --out <png> [--grid 6] [--cols C --rows R] [--first 4] [--last -1] [--hold 1] [--fade 0.45] [--border 2] [--preview <png>]
# --hold 2를 주면 뽑은 포즈를 2칸씩 유지해(2코마) 유니티 기본 등속 플립북에서도 12fps 작화 끊김이 난다.
# 지금 값(시험 전투 연기): 4장부터 끝(47)까지 고르게 36장, 끝 45% 동안 옅어져 0, 칸 가장자리 2px 비움(이웃 칸 번짐 막기).
import argparse
import glob
import math
import os
import sys

import numpy as np
from PIL import Image


def main():
    a = argparse.ArgumentParser()
    a.add_argument("--frames", required=True)
    a.add_argument("--out", required=True)
    a.add_argument("--grid", type=int, default=6)
    a.add_argument("--cols", type=int, default=0)
    a.add_argument("--rows", type=int, default=0)
    a.add_argument("--first", type=int, default=4)
    a.add_argument("--last", type=int, default=-1)
    a.add_argument("--hold", type=int, default=1, help="같은 장을 연속 몇 칸 유지할지(2 = 2코마)")
    a.add_argument("--fade", type=float, default=0.45)
    a.add_argument("--border", type=int, default=2)
    a.add_argument("--preview")
    o = a.parse_args()

    fs = sorted(glob.glob(os.path.join(o.frames, "f*.png")))
    if not fs:
        raise SystemExit(f"장이 없다: {o.frames}/f*.png")
    last = len(fs) - 1 if o.last < 0 else min(o.last, len(fs) - 1)
    cols = o.cols if o.cols > 0 else o.grid
    rows = o.rows if o.rows > 0 else o.grid
    N = cols * rows
    hold = max(1, o.hold)
    poses = max(1, math.ceil(N / hold)) if hold > 1 else N
    if poses == 1:
        pose_idx = [o.first]
    else:
        pose_idx = [round(o.first + (last - o.first) * i / (poses - 1)) for i in range(poses)]
    idx = [pose_idx[min(len(pose_idx) - 1, k // hold)] for k in range(N)]
    im0 = Image.open(fs[0])
    pw, ph = im0.width, im0.height
    atlas = np.zeros((ph * rows, pw * cols, 4), np.float32)
    keep = 1.0 - o.fade
    b = o.border
    for k, i in enumerate(idx):
        img = np.array(Image.open(fs[i]).convert("RGBA")).astype(np.float32) / 255
        t = k / max(1, N - 1)
        img[:, :, 3] *= 1.0 if o.fade <= 0 or t < keep else max(0.0, 1 - (t - keep) / o.fade) ** 1.6
        if b > 0:
            img[:b, :, 3] = 0; img[-b:, :, 3] = 0; img[:, :b, 3] = 0; img[:, -b:, 3] = 0
        r, c = divmod(k, cols)
        atlas[r * ph:(r + 1) * ph, c * pw:(c + 1) * pw] = img
    out = Image.fromarray((np.clip(atlas, 0, 1) * 255).astype(np.uint8), "RGBA")
    out.save(o.out)
    if o.preview:
        bg = Image.new("RGBA", out.size, (40, 50, 70, 255))
        bg.alpha_composite(out)
        bg.convert("RGB").resize((768, 768)).save(o.preview)
    print(idx, out.size)
    # 만들 때 프로파일링(12-11): 만든 플립북을 카탈로그 "made"에 적는다(임시 폴더/비활성 시 자동 생략).
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets"))
    from auto_note import note_outputs
    note_outputs(o.out)


if __name__ == "__main__":
    main()
