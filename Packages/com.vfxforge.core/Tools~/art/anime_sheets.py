# 작화풍(Anime / Sakuga) 8장 손그림풍 셀 시트 생성기.
# 규칙(kb/elements/anime/_common.md):
#   - 흐린 블러 없이 딱 떨어지는 하드 엣지(パキッ) + 안쪽에서 파먹어 찢어지는 소멸(ちぎれる)
#   - 4톤 이하(불꽃: 밝은 미색 심 · 노랑 몸통 · 주홍 테 3톤 / 연기: 빛·그늘 약 7:3의 2단 셀 음영)
#   - 8장(4×2 또는 2×4) 구성이라 수명 0.65초 안팎에서 12fps(2코마) 호흡으로 재생된다.
# 쓰는 법:
#   python anime_sheets.py all --out <Art/Made 폴더> [--seed 7]
#   python anime_sheets.py <flame|hit|smoke|bolt> --out <파일.png> [--seed 7]
import argparse
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

FILES = {
    "flame": "T_AnimeFlame_4x2.png",   # 1024×512 (256² × 8장): 3톤 셀 불꽃 혀 솟음·잘림
    "hit": "T_AnimeHit_4x2.png",       # 1024×512 (256² × 8장): GG Xrd·카나다식 비대칭 타격 파열
    "smoke": "T_AnimeSmoke_4x2.png",   # 1024×512 (256² × 8장): 하시모토식 2단 셀 연기(초승달 구멍 침식)
    "bolt": "T_AnimeBolt_2x4.png",     # 1024×512 (512×128 × 8장): 카나다식 굵기 급변 각진 번개(왼쪽 앞)
}
KINDS = tuple(FILES.keys())


def _clear_border(arr, b=2):
    arr[:b, :, 3] = 0
    arr[-b:, :, 3] = 0
    arr[:, :b, 3] = 0
    arr[:, -b:, 3] = 0
    return arr


def _downsample_cel(hi_rgba, out_w, out_h):
    """4× 슈퍼샘플 그림을 줄이되, 알파를 다시 단단한 셀 문턱(1px 안티앨리어싱만 허용)으로 조여 흐릿한 번짐을 막는다."""
    im = Image.fromarray(hi_rgba, "RGBA").resize((out_w, out_h), Image.BILINEAR)
    arr = np.asarray(im, np.float32) / 255.0
    a = np.clip((arr[..., 3] - 0.35) / 0.30, 0.0, 1.0)
    rgb = arr[..., :3] / np.maximum(arr[..., 3:4], 1e-3)
    out = np.concatenate([np.clip(rgb, 0.0, 1.0), a[..., None]], -1)
    return _clear_border((out * 255.0 + 0.5).astype(np.uint8), 2)


# ---------------------------------------------------------------- 1. 작화풍 3톤 불꽃 (4×2)
def _flame_tongue_poly(cx, base_y, top_y, base_w, s_amp, phase, hooks):
    """S자로 휘어 오르는 각진 작화 불꽃 다각형 + 옆 갈고리 혀."""
    steps = 20
    left, right = [], []
    h = base_y - top_y
    for i in range(steps + 1):
        t = i / steps
        y = base_y - h * t
        sway = s_amp * math.sin(t * math.pi * 1.35 + phase) * (t ** 0.85)
        w = base_w * (math.sin(math.pi * (min(1.0, t * 0.88 + 0.12))) ** 0.75) * ((1.0 - t) ** 0.55)
        # 옆으로 삐죽 튀어나온 작화 갈고리(ひっかかり)
        hl, hr = 0.0, 0.0
        for ht, hs, side in hooks:
            d = (t - ht) / 0.11
            if abs(d) < 1.0:
                bump = hs * (1.0 - d * d) * (1.0 + 0.4 * d)
                if side < 0:
                    hl += bump
                else:
                    hr += bump
        left.append((cx + sway - w - hl, y - hl * 0.35))
        right.append((cx + sway + w + hr, y - hr * 0.35))
    tip = (cx + s_amp * math.sin(math.pi * 1.35 + phase), top_y)
    return left + [tip] + right[::-1]


def flame(cell=256, seed=7):
    rng = np.random.default_rng(seed)
    cols, rows = 4, 2
    S = 4
    W = cell * S
    # CC2 3톤 비율: 주홍 외곽 · 황금 주색(가장 넓음) · 미색 뜨거운 심
    C_OUT = (242, 68, 14, 255)
    C_MID = (255, 198, 38, 255)
    C_CORE = (255, 246, 188, 255)
    CLEAR = (0, 0, 0, 0)

    sheet = np.zeros((cell * rows, cell * cols, 4), np.uint8)
    for f in range(8):
        t = f / 7.0
        im = Image.new("RGBA", (W, W), CLEAR)
        dr = ImageDraw.Draw(im)
        cx = W * 0.50
        base_y = W * (0.88 - 0.14 * max(0.0, t - 0.45))

        # 0~4장: 솟구치며 허리가 잘록해짐 / 5~7장: 위 불덩이가 떨어져 나가고 밑몸통은 안쪽부터 찢어져 사라짐
        top_y = W * (0.46 - 0.34 * min(1.0, t * 1.35))
        bw = W * (0.23 + 0.06 * math.sin(t * math.pi)) * (1.0 - 0.38 * max(0.0, (t - 0.5) / 0.5))
        sway = W * (0.07 + 0.03 * (f % 2)) * (1 if f % 3 != 0 else -0.8)
        phase = f * 0.75
        hooks = [
            (0.28 + 0.05 * (f % 2), W * 0.065, -1),
            (0.46 + 0.04 * ((f + 1) % 2), W * 0.070, 1),
            (0.68, W * 0.048, -1 if f < 5 else 1),
        ]

        if f <= 6:
            b_top = top_y if f < 4 else W * (0.24 + 0.14 * (f - 4))
            dr.polygon(_flame_tongue_poly(cx, base_y, b_top, bw, sway, phase, hooks), fill=C_OUT)
            dr.polygon(_flame_tongue_poly(cx, base_y - W * 0.015, b_top + W * 0.055, bw * 0.78, sway * 0.85, phase,
                                          [(ht, hs * 0.65, sd) for ht, hs, sd in hooks]), fill=C_MID)
            if f <= 4:
                dr.polygon(_flame_tongue_poly(cx, base_y - W * 0.03, b_top + W * 0.17, bw * 0.42, sway * 0.6, phase, []), fill=C_CORE)

        # 떨어져 나간 위쪽 마름모 불혀·불씨(ちぎれる)
        if f >= 3:
            et = (f - 3) / 4.0
            ey = W * (0.28 - 0.17 * et)
            ex = cx + sway * 0.75 + W * 0.03 * math.sin(f * 1.7)
            ew = W * 0.095 * (1.0 - 0.62 * et)
            eh = W * 0.17 * (1.0 - 0.55 * et)
            blob = [(ex, ey - eh), (ex + ew, ey - eh * 0.15), (ex + ew * 0.4, ey + eh * 0.75),
                    (ex, ey + eh), (ex - ew * 0.85, ey + eh * 0.15)]
            dr.polygon(blob, fill=C_OUT)
            if f <= 6:
                in_b = [(ex + (px - ex) * 0.66, ey + (py - ey) * 0.66) for px, py in blob]
                dr.polygon(in_b, fill=C_MID)

        # 작은 각진 불티 조각 2~3개
        for k in range(3):
            st = ((f * 0.23 + k * 0.31) % 1.0)
            if st < 0.15 or (f == 0 and k > 0):
                continue
            sx = cx + W * (0.22 * (1 if k % 2 == 0 else -1) * (0.5 + 0.6 * st))
            sy = W * (0.72 - 0.56 * st)
            sr = W * 0.024 * (1.0 - 0.6 * st)
            dr.polygon([(sx, sy - sr * 1.7), (sx + sr, sy), (sx, sy + sr * 1.4), (sx - sr, sy)],
                       fill=C_MID if k % 2 == 0 else C_OUT)

        # 후반부 소멸: 밑동부터 떠올라 아치형으로 뜯기고 옆구리를 초승달로 파먹어 자연스럽게 갈라짐(도넛 구멍 방지)
        if f >= 4:
            ct = (f - 3) / 4.0
            cr = W * (0.11 + 0.14 * ct)
            # 밑동 아래에서 위로 치고 올라오는 컷(아래가 열려 불꽃이 위로 딸려 올라감)
            hx = cx - sway * 0.25
            hy = base_y + cr * (0.35 - 0.55 * ct)
            dr.ellipse([hx - cr * 1.15, hy - cr * 1.35, hx + cr * 1.15, hy + cr * 1.35], fill=CLEAR)
            # 옆구리에서 비스듬히 파고드는 초승달 찢김
            sx_cut = cx + (1 if f % 2 == 0 else -1) * W * 0.15
            sy_cut = base_y - W * (0.20 + 0.08 * ct)
            dr.ellipse([sx_cut - cr * 0.85, sy_cut - cr * 0.7, sx_cut + cr * 0.85, sy_cut + cr * 0.7], fill=CLEAR)
            if f == 7:
                dr.ellipse([cx - cr * 1.6, base_y - cr * 2.0, cx + cr * 1.6, base_y + cr * 0.6], fill=CLEAR)

        tile = _downsample_cel(np.asarray(im, np.uint8), cell, cell)
        r, c = divmod(f, cols)
        sheet[r * cell:(r + 1) * cell, c * cell:(c + 1) * cell] = tile
    return sheet


# ---------------------------------------------------------------- 2. 작화풍 2D 타격 파열 (4×2)
def hit(cell=256, seed=7):
    """GG Xrd·카나다식 2D 히트 시퀀스 8장: 비대칭 섬광 → 각진 십자+충격원 → 찢어지는 초승달 파편 → 잔불티.
    흰색~미색(흰 RGB + 컷 알파)이라 어떤 원소 look 색표와도 바로 곱해진다."""
    rng = np.random.default_rng(seed)
    cols, rows = 4, 2
    S = 4
    W = cell * S
    c = W * 0.5
    WHITE = (255, 255, 255, 255)
    SUB = (225, 232, 245, 255)
    CLEAR = (0, 0, 0, 0)

    base_angles = [0.18, 1.35, 2.52, 3.68, 4.95]
    shard_angles = [0.35 + k * (2 * math.pi / 7) + float(rng.uniform(-0.18, 0.18)) for k in range(7)]

    sheet = np.zeros((cell * rows, cell * cols, 4), np.uint8)
    for f in range(8):
        im = Image.new("RGBA", (W, W), CLEAR)
        dr = ImageDraw.Draw(im)

        if f == 0:
            # 1장: 팍 튀는 비대칭 5각 별 섬광
            pts = []
            for k, a in enumerate(base_angles):
                L = W * (0.45 if k in (0, 2) else 0.34)
                pts.append((c + math.cos(a) * L, c + math.sin(a) * L))
                na = 0.5 * (a + (base_angles[k + 1] if k + 1 < 5 else base_angles[0] + 2 * math.pi))
                pts.append((c + math.cos(na) * W * 0.09, c + math.sin(na) * W * 0.09))
            dr.polygon(pts, fill=WHITE)
        elif f == 1:
            # 2장: 꽉 찬 타격 원판 + 네 방향 긴 창살
            r_disc = W * 0.25
            dr.ellipse([c - r_disc, c - r_disc, c + r_disc, c + r_disc], fill=SUB)
            dr.ellipse([c - r_disc * 0.55, c - r_disc * 0.55, c + r_disc * 0.55, c + r_disc * 0.55], fill=WHITE)
            for a, L, w in ((0.22, 0.47, 0.055), (math.pi + 0.22, 0.45, 0.050),
                            (math.pi * 0.5 + 0.22, 0.42, 0.042), (-math.pi * 0.5 + 0.22, 0.44, 0.045)):
                ux, uy = math.cos(a), math.sin(a)
                px, py = -uy, ux
                dr.polygon([(c + px * W * w, c + py * W * w),
                            (c + ux * W * L, c + uy * W * L),
                            (c - px * W * w, c - py * W * w)], fill=WHITE)
        elif f in (2, 3):
            # 3~4장: 가운데가 뻥 뚫리며 끊어진 칼날 고리 + 튀어나가는 삼각 쐐기
            t = (f - 1) / 3.0
            ro = W * (0.31 + 0.10 * t)
            ri = W * (0.20 + 0.14 * t)
            dr.ellipse([c - ro, c - ro, c + ro, c + ro], fill=WHITE)
            # 비대칭으로 속을 파내 초승달 두께 차이를 만듦
            ox, oy = W * 0.025, -W * 0.02
            dr.ellipse([c + ox - ri, c + oy - ri, c + ox + ri, c + oy + ri], fill=CLEAR)
            # 고리를 몇 조각으로 끊는 쐐기 틈
            for g in range(4 + f):
                ga = g * (2 * math.pi / (4 + f)) + f * 0.4
                ux, uy = math.cos(ga), math.sin(ga)
                px, py = -uy, ux
                gw = W * (0.025 + 0.02 * (f - 2))
                dr.polygon([(c, c), (c + ux * W * 0.5 + px * gw, c + uy * W * 0.5 + py * gw),
                            (c + ux * W * 0.5 - px * gw, c + uy * W * 0.5 - py * gw)], fill=CLEAR)
            for k, sa in enumerate(shard_angles):
                ux, uy = math.cos(sa), math.sin(sa)
                px, py = -uy, ux
                r0 = ro * 0.85
                r1 = min(W * 0.47, ro + W * (0.11 if k % 2 == 0 else 0.07))
                sw = W * 0.026
                dr.polygon([(c + ux * r0 + px * sw, c + uy * r0 + py * sw),
                            (c + ux * r1, c + uy * r1),
                            (c + ux * r0 - px * sw, c + uy * r0 - py * sw)], fill=WHITE)
        else:
            # 5~8장: 부서진 초승달 칼자국과 마름모 불티가 바깥으로 흩어지며 소멸
            pt = (f - 4) / 3.0
            for k, sa in enumerate(shard_angles):
                if f == 7 and k % 2 == 1:
                    continue
                ux, uy = math.cos(sa), math.sin(sa)
                px, py = -uy, ux
                dist = W * (0.31 + 0.13 * pt) * (0.88 + 0.16 * (k % 2))
                arc_len = W * 0.095 * (1.0 - 0.68 * pt)
                thick = W * 0.024 * (1.0 - 0.72 * pt)
                if thick < 2.0:
                    continue
                ax, ay = c + ux * dist, c + uy * dist
                dr.polygon([
                    (ax + px * arc_len, ay + py * arc_len),
                    (ax + ux * thick, ay + uy * thick),
                    (ax - px * arc_len, ay - py * arc_len),
                    (ax - ux * thick * 0.4, ay - uy * thick * 0.4),
                ], fill=WHITE if k % 2 == 0 else SUB)
                # 가는 방사 속도선
                if f <= 6:
                    r_in = dist - W * 0.07 * (1.0 - pt * 0.5)
                    r_out = min(W * 0.47, dist + W * 0.05)
                    dr.line([(c + ux * r_in, c + uy * r_in), (c + ux * r_out, c + uy * r_out)],
                            fill=WHITE, width=max(2, int(round(W * 0.008 * (1.0 - pt)))))

        tile = _downsample_cel(np.asarray(im, np.uint8), cell, cell)
        r, col = divmod(f, cols)
        sheet[r * cell:(r + 1) * cell, col * cell:(col + 1) * cell] = tile
    return sheet


# ---------------------------------------------------------------- 3. 작화풍 2단 셀 연기 (4×2)
def smoke(cell=256, seed=7):
    """하시모토·나구라식 2단 음영 셀 연기 8장:
    초반 2장 만에 뭉게구름 실루엣 완성(빛:그늘 ≈ 7:3 하드 경계) → 중반 홀드 → 후반 안쪽부터 초승달 구멍이 파먹어 소멸."""
    rng = np.random.default_rng(seed)
    cols, rows = 4, 2
    S = 4
    W = cell * S
    c = W * 0.5
    LIT = (242, 244, 248, 255)      # 밝은 면(약 70%)
    SHADE = (132, 138, 152, 255)    # 딱 끊기는 2단 셀 그늘(약 30%, 색 곱할 때 명암 유지)

    lobes = [
        (-0.08, -0.08, 0.25),
        (0.13, -0.04, 0.21),
        (-0.14, 0.11, 0.19),
        (0.11, 0.13, 0.20),
        (0.01, -0.17, 0.18),
        (-0.02, 0.04, 0.24),
    ]
    bites = [
        (-0.04, 0.05, 0.16),
        (0.10, -0.03, 0.14),
        (-0.13, -0.07, 0.15),
        (0.06, 0.13, 0.15),
    ]

    sheet = np.zeros((cell * rows, cell * cols, 4), np.uint8)
    y, x = np.indices((W, W), dtype=np.float32)

    for f in range(8):
        # 박자: 0→1 급팽창, 2→3 홀드(미세 팽창), 4→7 안쪽부터 구멍 침식
        grow = [0.58, 0.90, 0.98, 1.02, 1.05, 1.08, 1.11, 1.14][f]
        drift_y = -W * 0.012 * f

        body = np.zeros((W, W), bool)
        lit_mask = np.zeros((W, W), bool)
        # 왼쪽 위 빛 방향 오프셋(초승달 그늘이 오른쪽 아래에 30% 남도록)
        lx_off, ly_off = -W * 0.055 * grow, -W * 0.060 * grow

        for i, (ox, oy, rad) in enumerate(lobes):
            ang_drift = 0.04 * f * (1 if i % 2 == 0 else -1)
            px = c + W * (ox * grow + 0.015 * math.sin(f + i))
            py = c + drift_y + W * (oy * grow + 0.015 * math.cos(f + i + ang_drift))
            rr = W * rad * grow
            d2 = (x - px) ** 2 + (y - py) ** 2
            body |= d2 <= rr ** 2
            # 각 구름 봉우리마다 왼쪽 위가 밝은 셀 면
            dl2 = (x - (px + lx_off * 0.55)) ** 2 + (y - (py + ly_off * 0.55)) ** 2
            lit_mask |= dl2 <= (rr * 0.88) ** 2

        # 3장째부터 안쪽과 바깥 틈에서 투명 구멍이 자라나며 초승달 갈고리 실가닥으로 연기를 찢음(ちぎれる)
        if f >= 3:
            et = (f - 2) / 5.0
            for j, (bx, by, brad) in enumerate(bites):
                if f == 3 and j > 1:
                    continue
                spread = 1.0 + 0.45 * et
                px = c + W * bx * grow * spread
                py = c + drift_y + W * by * grow * spread
                rr = W * brad * (0.45 + 1.42 * (et ** 1.18))
                body &= ((x - px) ** 2 + (y - py) ** 2) > rr ** 2

        rgba = np.zeros((W, W, 4), np.uint8)
        rgba[body] = SHADE
        rgba[body & lit_mask] = LIT

        tile = _downsample_cel(rgba, cell, cell)
        r, col = divmod(f, cols)
        sheet[r * cell:(r + 1) * cell, col * cell:(col + 1) * cell] = tile
    return sheet


# ---------------------------------------------------------------- 4. 작화풍 카나다 번개 (2×4, 512×128 × 8장)
def _kanada_zig(rng, w, h, broken=False):
    """굵기가 극단적으로 바뀌는(쐐기 마디) 카나다풍 각진 번개 한 줄."""
    n = int(rng.integers(5, 8))
    xs = np.linspace(w * 0.04, w * 0.96, n + 1)
    xs[1:-1] += rng.uniform(-0.04, 0.04, n - 1) * w
    xs = np.sort(xs)
    ys = [h * (0.5 + float(rng.uniform(-0.10, 0.10)))]
    for i in range(1, n):
        sgn = 1.0 if i % 2 == 1 else -1.0
        ys.append(h * (0.5 + sgn * float(rng.uniform(0.18, 0.36))))
    ys.append(h * (0.5 + float(rng.uniform(-0.12, 0.12))))
    pts = list(zip(xs, ys))

    segs = []
    for i in range(n):
        if broken and (i % 2 == 1) and rng.random() < 0.65:
            continue
        # 꺾이는 꼭짓점마다 굵은 쐐기 → 가늘게 뻗음(카나다 특유의 칼날 번개)
        w0 = h * float(rng.uniform(0.11, 0.21)) * (1.0 - 0.35 * (i / n))
        w1 = h * float(rng.uniform(0.02, 0.06))
        if broken:
            w0 *= 0.45
            w1 *= 0.35
        segs.append((pts[i], pts[i + 1], w0, w1))
    return pts, segs


def _draw_wedge(dr, p0, p1, w0, w1, col):
    dx, dy = p1[0] - p0[0], p1[1] - p0[1]
    L = math.hypot(dx, dy) + 1e-6
    px, py = -dy / L, dx / L
    poly = [
        (p0[0] + px * w0, p0[1] + py * w0),
        (p1[0] + px * w1, p1[1] + py * w1),
        (p1[0] - px * w1, p1[1] - py * w1),
        (p0[0] - px * w0, p0[1] - py * w0),
    ]
    dr.polygon(poly, fill=col)


def bolt(cell_w=512, seed=7):
    """카나다풍 각진 번개 2×4(1024×512, 칸 512×128 × 8장):
    블러 글로우 대신 단단한 청백 테 + 순백 심 2톤 하드 셀, 후반 2장은 마디가 끊어진 잔전류."""
    rng = np.random.default_rng(seed)
    cols, rows = 2, 4
    cw, ch = cell_w, cell_w // 4
    S = 3
    W, H = cw * S, ch * S
    OUT = (110, 195, 255, 255)
    CORE = (255, 255, 255, 255)
    CLEAR = (0, 0, 0, 0)

    sheet = np.zeros((ch * rows, cw * cols, 4), np.uint8)
    for f in range(8):
        im = Image.new("RGBA", (W, H), CLEAR)
        dr = ImageDraw.Draw(im)
        broken = f >= 6
        pts, segs = _kanada_zig(rng, W, H, broken=broken)

        for p0, p1, w0, w1 in segs:
            _draw_wedge(dr, p0, p1, w0, w1, OUT)
        for p0, p1, w0, w1 in segs:
            _draw_wedge(dr, p0, p1, w0 * 0.52, w1 * 0.48, CORE)

        # 날카로운 곁가지 1~3개
        n_br = 1 if broken else int(rng.integers(2, 4))
        for _ in range(n_br):
            idx = int(rng.integers(1, len(pts) - 1))
            bx, by = pts[idx]
            ang = float(rng.uniform(-0.85, 0.85))
            if abs(ang) < 0.25:
                ang = 0.45
            bl = W * float(rng.uniform(0.10, 0.22))
            mx, my = bx + math.cos(ang) * bl * 0.55, np.clip(by + math.sin(ang) * bl * 0.55, H * 0.06, H * 0.94)
            ex, ey = mx + math.cos(ang * 0.5) * bl * 0.48, np.clip(my - math.sin(ang) * bl * 0.35, H * 0.06, H * 0.94)
            bw = H * (0.045 if not broken else 0.025)
            _draw_wedge(dr, (bx, by), (mx, my), bw, bw * 0.5, OUT)
            _draw_wedge(dr, (mx, my), (ex, ey), bw * 0.5, 1.5, OUT)
            _draw_wedge(dr, (bx, by), (mx, my), bw * 0.45, 1.5, CORE)

        tile = _downsample_cel(np.asarray(im, np.uint8), cw, ch)
        r, c = divmod(f, cols)
        sheet[r * ch:(r + 1) * ch, c * cw:(c + 1) * cw] = tile
    return sheet


def make(kind, seed=7):
    if kind == "flame":
        return flame(256, seed)
    if kind == "hit":
        return hit(256, seed)
    if kind == "smoke":
        return smoke(256, seed)
    if kind == "bolt":
        return bolt(512, seed)
    raise SystemExit(f"모르는 작화풍 시트 '{kind}' ({', '.join(KINDS)})")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("kind", help=f"all 또는 {', '.join(KINDS)}")
    ap.add_argument("--out", required=True)
    ap.add_argument("--seed", type=int, default=7)
    o = ap.parse_args()

    saved = []
    if o.kind == "all":
        os.makedirs(o.out, exist_ok=True)
        for k in KINDS:
            path = os.path.join(o.out, FILES[k])
            Image.fromarray(make(k, o.seed), "RGBA").save(path)
            saved.append(path)
            print("wrote", path)
    else:
        parent = os.path.dirname(os.path.abspath(o.out))
        if parent:
            os.makedirs(parent, exist_ok=True)
        Image.fromarray(make(o.kind, o.seed), "RGBA").save(o.out)
        saved.append(o.out)
        print("wrote", o.out)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(saved)


if __name__ == "__main__":
    main()
