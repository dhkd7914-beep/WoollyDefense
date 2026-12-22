# 공용 원소·유기물 2D 재료 생성기(자연·바람·피·독·얼음 눈송이·방사형 지면 균열).
# 남의 그림 없이 수학·기하·3D 투영으로 바탕 투명 RGBA PNG(또는 이어 붙는 잡음 PNG)를 만든다.
# 쓰는 법:
#   python elements.py all --out <Art/Made 폴더> [--size 1024] [--seed 5]
#   python elements.py <종류> --out <파일.png> [--size 1024] [--seed 5]
#
# 생성 목록(all):
#   leaf            → T_Leaf.png             (512×256, 왼쪽이 잎끝 = 늘인 빌보드 앞, 잎맥 명암 + 또렷한 컷 알파)
#   leaf_spin       → T_LeafSpin_4x4.png     (1024×1024, 휘어진 3D 잎이 바람에 한 바퀴 구르며 뒤집히는 16장)
#   petal           → T_Petal.png            (512×256, 왼쪽이 갈라진 꽃잎 끝, 세로 결 명암)
#   petal_spin      → T_PetalSpin_4x4.png    (1024×1024, 오목한 3D 꽃잎이 흩날리며 도는 16장)
#   feather         → T_Feather.png          (512×192, 왼쪽이 깃끝, 깃대와 갈라진 깃털 결)
#   blood_splat     → T_BloodSplat.png       (1024×1024, 핏자국 데칼: 두꺼운 중심 + 방사 물줄기 + 위성 방울, erode 문턱 대응)
#   blood_streak    → T_BloodStreak.png      (512×128, 왼쪽이 굵은 피 덩어리 머리, 뒤로 끊어지는 핏줄기·방울)
#   blood_burst     → T_BloodBurst_4x4.png   (1024×1024, 피 덩이가 터져 가닥으로 늘어나다 방울로 끊어지는 16장)
#   poison_bubble   → T_PoisonBubble_4x4.png (1024×1024, 독 거품이 일렁이며 부풀다 12장째 터져 고리·방울을 남기는 16장)
#   acid_pool       → T_AcidPool.png         (1024×1024, 산성·독 웅덩이: 유기적 테두리 안쪽에 기포 구멍과 밝은 테)
#   poison_gas      → T_PoisonGas.png        (512×512, 이음매 없는 세포+소용돌이 독안개 잡음, shape Flow 재질용)
#   snowflake       → T_Snowflake.png        (512×512, 육각 수지상 눈결정 한 송이)
#   snowflake_sheet → T_Snowflake_2x2.png    (1024×1024, 서로 다른 6각 눈결정 4종 묶음)
#   crack_star      → T_CrackStar.png        (1024×1024, 벌집 느낌 없는 지각 파열 방사형 균열: 주 단층 + 예각 곁금)
import argparse
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

FILES = {
    "leaf": "T_Leaf.png",
    "leaf_spin": "T_LeafSpin_4x4.png",
    "petal": "T_Petal.png",
    "petal_spin": "T_PetalSpin_4x4.png",
    "feather": "T_Feather.png",
    "blood_splat": "T_BloodSplat.png",
    "blood_streak": "T_BloodStreak.png",
    "blood_burst": "T_BloodBurst_4x4.png",
    "poison_bubble": "T_PoisonBubble_4x4.png",
    "acid_pool": "T_AcidPool.png",
    "poison_gas": "T_PoisonGas.png",
    "snowflake": "T_Snowflake.png",
    "snowflake_sheet": "T_Snowflake_2x2.png",
    "crack_star": "T_CrackStar.png",
}
KINDS = tuple(FILES.keys())


def _smooth(e0, e1, x):
    t = np.clip((x - e0) / np.maximum(1e-6, e1 - e0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def _rgba(rgb, a):
    rgb = np.clip(rgb, 0.0, 1.0)
    if rgb.ndim == 2:
        rgb = np.repeat(rgb[..., None], 3, -1)
    out = np.concatenate([rgb, np.clip(a, 0.0, 1.0)[..., None]], -1)
    return (out * 255.0 + 0.5).astype(np.uint8)


def _noise(rng, h, w, base=4, octaves=5):
    out = np.zeros((h, w), np.float32)
    amp, tot = 1.0, 0.0
    aspect = max(1, round(w / max(1, h)))
    for o in range(octaves):
        gy = max(2, base * (2 ** o))
        gx = max(2, gy * aspect)
        r = rng.random((gy + 1, gx + 1)).astype(np.float32)
        up = np.array(Image.fromarray(r, "F").resize((w, h), Image.BICUBIC))
        out += up * amp
        tot += amp
        amp *= 0.5
    out /= max(1e-6, tot)
    return (out - out.min()) / max(1e-6, out.max() - out.min())


def _tile_waves(rng, u, v, terms=10, fmax=5):
    """이음매 없는 주기 파동 합(0~1 정규화 전 신호)."""
    out = np.zeros_like(u, np.float32)
    tot = 0.0
    for _ in range(terms):
        fx = int(rng.integers(-fmax, fmax + 1))
        fy = int(rng.integers(-fmax, fmax + 1))
        if fx == 0 and fy == 0:
            fx = 1
        amp = 1.0 / math.hypot(fx, fy)
        ph = float(rng.random() * 2.0 * math.pi)
        out += amp * np.sin(2.0 * math.pi * (fx * u + fy * v) + ph)
        tot += amp
    return out / max(1e-6, tot)


def _tile_fbm(rng, size, octaves=5):
    y, x = np.indices((size, size), dtype=np.float32)
    u, v = x / size, y / size
    out = np.zeros((size, size), np.float32)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        f = 2 * (2 ** o)
        # 격자 주기 보간으로 완전한 타일링 보장
        g = rng.random((f, f)).astype(np.float32)
        pad = np.pad(g, ((0, 1), (0, 1)), mode="wrap")
        px, py = u * f, v * f
        x0, y0 = np.floor(px).astype(int) % f, np.floor(py).astype(int) % f
        fx, fy = _smooth(0.0, 1.0, px - np.floor(px)), _smooth(0.0, 1.0, py - np.floor(py))
        a = pad[y0, x0] * (1 - fx) + pad[y0, x0 + 1] * fx
        b = pad[y0 + 1, x0] * (1 - fx) + pad[y0 + 1, x0 + 1] * fx
        out += (a * (1 - fy) + b * fy) * amp
        tot += amp
        amp *= 0.5
    out /= tot
    return (out - out.min()) / max(1e-6, out.max() - out.min())


def _rot3(axis, ang):
    a = np.asarray(axis, float)
    a /= max(1e-9, np.linalg.norm(a))
    K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]], float)
    return np.eye(3) + math.sin(ang) * K + (1.0 - math.cos(ang)) * (K @ K)


def _clear_cell_border(arr, b=2):
    if b > 0:
        arr[:b, :, 3] = 0
        arr[-b:, :, 3] = 0
        arr[:, :b, 3] = 0
        arr[:, -b:, 3] = 0
    return arr


# ---------------------------------------------------------------- 자연 · 바람
def leaf(size, seed=1):
    """방향성 잎(가로:세로 = 2:1, 왼쪽 u=0이 뾰족한 잎끝, 오른쪽이 잎자루)."""
    rng = np.random.default_rng(seed)
    W = max(64, size // 2 if size >= 512 else size)
    H = max(32, W // 2)
    y, x = np.indices((H, W), dtype=np.float32)
    u = x / (W - 1)                                # 0 = 왼쪽 잎끝, 1 = 오른쪽 잎자루
    v = (y - (H - 1) / 2.0) / ((H - 1) / 2.0)      # -1 ~ 1

    # 살짝 휘는 중심 잎맥
    bend = 0.08 * np.sin(np.pi * u) * (1.0 if rng.random() > 0.5 else -1.0)
    vc = v - bend
    # 잎몸 구간: u in [0.04, 0.86], 오른쪽 [0.86, 0.96]은 가는 잎자루
    t = np.clip((u - 0.04) / 0.82, 0.0, 1.0)
    # 잎끝(t=0)은 날카롭게, 배(t≈0.55)는 넓게, 밑동(t=1)은 둥글게 모임
    profile = (t ** 0.78) * ((1.0 - t) ** 0.52) * 2.15
    serrate = 0.045 * np.sin(2.0 * np.pi * (t * 9.0 + 0.15)) * _smooth(0.12, 0.85, t)
    half_w = np.clip(0.68 * profile + serrate, 0.0, 0.82)
    in_body = (u >= 0.04) & (u <= 0.86)
    body_a = (1.0 - _smooth(half_w - 0.035, half_w + 0.01, np.abs(vc))) * in_body

    # 잎자루
    stem_w = 0.038 * (1.0 - 0.3 * np.clip((u - 0.84) / 0.13, 0.0, 1.0))
    in_stem = (u >= 0.83) & (u <= 0.96)
    stem_a = (1.0 - _smooth(stem_w * 0.6, stem_w, np.abs(vc))) * in_stem
    a = np.maximum(body_a, stem_a)

    # 주 잎맥 + 빗살 곁잎맥 명암(흰색 기준 0.68~1.0이라 유니티에서 초록·단풍색 곱할 때 결이 살아남)
    midrib = np.exp(-(vc / 0.032) ** 2) * _smooth(0.05, 0.2, t)
    lat_phase = t * 8.5 - np.abs(vc) * 3.1
    lateral = np.exp(-((np.sin(np.pi * lat_phase)) ** 2) / 0.08) * _smooth(0.05, 0.5, np.abs(vc)) * (np.abs(vc) < half_w * 0.9)
    shade = 0.72 + 0.14 * (1.0 - np.abs(vc) / np.maximum(0.08, half_w)) + 0.18 * midrib + 0.10 * lateral
    shade += 0.05 * (_noise(rng, H, W, base=4, octaves=3) - 0.5)
    return _rgba(np.clip(shade, 0.55, 1.0), a)


def _render_curved_sheet(size, seed, kind="leaf"):
    """휘어진 3D 잎/꽃잎 곡면 격자를 16장(4×4) 회전 투영해 자연스럽게 뒤집히는 그림판을 만든다."""
    rng = np.random.default_rng(seed)
    grid = 4
    cell = size // grid
    S = 2
    W = cell * S
    nu, nv = 22, 12
    us = np.linspace(0.0, 1.0, nu)
    vs = np.linspace(-1.0, 1.0, nv)

    # 3D 곡면 정점 생성
    pts = np.zeros((nu, nv, 3), float)
    for i, u in enumerate(us):
        if kind == "leaf":
            hw = 0.44 * ((u ** 0.75) * ((1.0 - u) ** 0.52) * 2.15)
            arch_z = 0.18 * math.sin(math.pi * u)
            curl_x = (u - 0.5) * 1.45
        else:
            # 꽃잎: 끝(u=1)이 넓고 가운데가 살짝 패인 하트 끝(벚꽃잎)
            notch = 0.10 * math.exp(-((0.0) ** 2))
            base_w = 0.58 * (u ** 0.55) * ((1.08 - 0.45 * u ** 3))
            arch_z = 0.22 * math.sin(math.pi * u)
            curl_x = (u - 0.48) * 1.30
        for j, v in enumerate(vs):
            if kind == "petal":
                # 끝부분(u→1, v→0)에 벚꽃 홈
                indent = 0.16 * (u ** 4) * math.exp(-((v / 0.28) ** 2))
                x = curl_x - indent
                y = v * base_w
                z = arch_z - 0.16 * (v ** 2) * (0.4 + 0.6 * u)
            else:
                x = curl_x
                y = v * hw
                z = arch_z + 0.12 * abs(v) * math.sin(math.pi * u) + 0.06 * math.sin(u * 4.5) * v
            pts[i, j] = (x, y, z)

    light = np.array([-0.4, 0.65, 0.65], float)
    light /= np.linalg.norm(light)
    axis1 = np.array([0.35, 1.0, 0.25], float) + rng.normal(0, 0.08, 3)
    axis2 = np.array([1.0, 0.15, -0.3], float)
    tilt0 = _rot3([0.4, 0.2, 1.0], 0.45)

    sheet = np.zeros((size, size, 4), np.uint8)
    for f in range(16):
        ang = 2.0 * math.pi * f / 16.0
        # 주 회전 + 살짝 흔들리는 횡요(flutter)
        R = _rot3(axis1, ang) @ _rot3(axis2, 0.42 * math.sin(ang)) @ tilt0
        P = pts @ R.T
        im = Image.new("RGBA", (W, W), (0, 0, 0, 0))
        dr = ImageDraw.Draw(im)
        quads = []
        for i in range(nu - 1):
            for j in range(nv - 1):
                q = [P[i, j], P[i + 1, j], P[i + 1, j + 1], P[i, j + 1]]
                n = np.cross(q[1] - q[0], q[3] - q[0])
                nl = np.linalg.norm(n)
                if nl < 1e-8:
                    continue
                n /= nl
                # 양면 조명(잎 뒷면은 약간 더 차분한 명도)
                ndotl = float(n @ light)
                front = n[2] >= 0
                lit = 0.62 + 0.36 * abs(ndotl) if front else 0.52 + 0.28 * abs(ndotl)
                vmid = abs(0.5 * (vs[j] + vs[j + 1]))
                vein = 0.10 * math.exp(-((vmid / 0.12) ** 2))
                val = int(np.clip((lit + vein) * 255.0, 120, 255))
                zmean = sum(p[2] for p in q) * 0.25
                quads.append((zmean, q, (val, val, val, 255)))
        quads.sort(key=lambda item: item[0])
        scale = W * 0.46
        for _, q, col in quads:
            poly = [(W * 0.5 + p[0] * scale, W * 0.5 - p[1] * scale) for p in q]
            dr.polygon(poly, fill=col, outline=col)
        tile = np.asarray(im.resize((cell, cell), Image.LANCZOS), np.uint8).copy()
        _clear_cell_border(tile, 2)
        r, c = divmod(f, grid)
        sheet[r * cell:(r + 1) * cell, c * cell:(c + 1) * cell] = tile
    return sheet


def leaf_spin(size, seed=1):
    return _render_curved_sheet(size, seed, "leaf")


def petal(size, seed=1):
    """방향성 벚꽃잎(가로:세로 = 3:2, 왼쪽 u=0이 넓고 살짝 갈라진 꽃잎 앞끝, 오른쪽이 좁은 밑동)."""
    rng = np.random.default_rng(seed)
    W = max(96, size // 2 if size >= 512 else size)
    H = max(64, (W * 2) // 3)
    y, x = np.indices((H, W), dtype=np.float32)
    u = x / (W - 1)                                # 0 = 왼쪽 넓은 앞끝, 1 = 오른쪽 뾰족한 밑동
    v = (y - (H - 1) / 2.0) / ((H - 1) / 2.0)

    # 왼쪽 앞끝 가운데 벚꽃 V홈 + 풍성한 하트형 어깨(u≈0.24에서 가장 넓고 오른쪽 밑동으로 뾰족하게 모임)
    notch = 0.13 * np.exp(-((v / 0.14) ** 2))
    u_start = 0.05 + notch
    t = np.clip((u - u_start) / (0.93 - u_start), 0.0, 1.0)
    half_w = 0.84 * (np.maximum(0.0, np.sin(np.pi * (t ** 0.58))) ** 0.78) * (1.0 - 0.25 * t)
    inside = (u >= u_start) & (u <= 0.94)
    a = (1.0 - _smooth(half_w - 0.04, half_w + 0.012, np.abs(v))) * inside

    # 부채꼴로 퍼지는 섬세한 꽃잎 결 + 앞끝은 밝고 밑동은 차분한 그라데이션
    fan_angle = v / np.maximum(0.18, half_w)
    veins = 0.045 * np.cos(fan_angle * 16.0 + (_noise(rng, H, W, base=4, octaves=2) - 0.5) * 0.8)
    shade = 0.78 + 0.19 * ((1.0 - t) ** 0.7) + veins * (1.0 - 0.5 * t)
    return _rgba(np.clip(shade, 0.65, 1.0), a)


def petal_spin(size, seed=1):
    return _render_curved_sheet(size, seed, "petal")


def feather(size, seed=1):
    """바람용 깃털(가로:세로 ≈ 8:3, 왼쪽 u=0이 깃끝, 오른쪽이 깃촉, 고운 깃가지 결 + 가장자리 갈라짐)."""
    rng = np.random.default_rng(seed)
    W = max(128, size // 2 if size >= 512 else size)
    H = max(48, (W * 3) // 8)
    y, x = np.indices((H, W), dtype=np.float32)
    u = x / (W - 1)
    v = (y - (H - 1) / 2.0) / ((H - 1) / 2.0)

    arch = 0.08 * np.sin(np.pi * u)
    vc = v - arch
    t = np.clip((u - 0.04) / 0.78, 0.0, 1.0)
    vane_w = 0.72 * (t ** 0.52) * ((1.0 - t) ** 0.44) * 1.82

    # 바깥 가장자리에서 안으로 비스듬히 파고드는 자연스러운 깃털 갈라짐(V-틈)
    splits = np.ones_like(u)
    for su, side, depth in ((0.22, 1.0, 0.45), (0.38, -1.0, 0.40), (0.54, 1.0, 0.52), (0.67, -1.0, 0.48)):
        su_j = su + float(rng.uniform(-0.03, 0.03))
        diag = (u - su_j) + 0.22 * np.abs(vc)
        radial_cut = _smooth(vane_w * depth, vane_w * 0.95, np.abs(vc))
        gap = 1.0 - 0.94 * np.exp(-((diag / 0.011) ** 2)) * (vc * side > 0) * radial_cut
        splits = np.minimum(splits, gap)

    in_vane = (u >= 0.04) & (u <= 0.82)
    vane_a = (1.0 - _smooth(vane_w - 0.04, vane_w + 0.015, np.abs(vc))) * in_vane * splits
    shaft_w = 0.022 + 0.016 * u
    shaft_a = (1.0 - _smooth(shaft_w * 0.55, shaft_w, np.abs(vc))) * ((u >= 0.05) & (u <= 0.96))
    a = np.maximum(vane_a, shaft_a)

    # 아주 촘촘하고 섬세한 사선 깃가지(barb) 결 + 밝은 중심 깃대
    fine_barbs = 0.038 * np.sin((u * 135.0 + np.abs(vc) * 28.0) * math.pi)
    rim_light = 0.10 * _smooth(0.3, 0.95, np.abs(vc) / np.maximum(0.08, vane_w))
    shaft_hi = np.exp(-((vc / 0.020) ** 2)) * 0.24
    shade = 0.78 + 0.10 * (1.0 - t * 0.5) + fine_barbs + rim_light + shaft_hi
    return _rgba(np.clip(shade, 0.65, 1.0), a)


# ---------------------------------------------------------------- 피(Blood)
def blood_splat(size, seed=1):
    """바닥·벽 핏자국 데칼: 유기적으로 일그러진 중심 웅덩이 + 물방울 목이 잘록한 튀김 + 위성 방울.
    도메인 워핑으로 자로 그은 직선 느낌을 없애고 안쪽 두께 값을 품어 erode로 자연스럽게 마른다."""
    rng = np.random.default_rng(seed)
    y, x = np.indices((size, size), dtype=np.float32)
    c = (size - 1) * 0.5
    dx, dy = (x - c) / c, (y - c) / c

    # 도메인 워핑으로 모든 방사 가닥과 중심 웅덩이를 액체처럼 자연스럽게 휘게 함
    n_warp1 = _noise(rng, size, size, base=4, octaves=4) - 0.5
    n_warp2 = _noise(rng, size, size, base=4, octaves=4) - 0.5
    wx = dx + 0.09 * n_warp1
    wy = dy + 0.09 * n_warp2
    r = np.hypot(wx, wy)
    th = np.arctan2(wy, wx)

    # 불규칙한 중심 액체 웅덩이
    ang_noise = (0.055 * np.sin(th * 3.0 + rng.random() * 6)
                 + 0.040 * np.cos(th * 5.0 + rng.random() * 6)
                 + 0.025 * np.sin(th * 9.0 + rng.random() * 6))
    core_r = 0.24 + ang_noise
    field = np.clip(1.0 - _smooth(core_r - 0.03, core_r + 0.015, r), 0.0, 1.0)

    # 굵기와 길이가 제각각인 액체 돌기 + 잘록한 목 + 끝 눈물방울 + 위성 방울
    n_fingers = int(rng.integers(15, 22))
    for i in range(n_fingers):
        ang = 2.0 * math.pi * i / n_fingers + float(rng.uniform(-0.18, 0.18))
        L = float(rng.uniform(0.36, 0.84))
        w_base = float(rng.uniform(0.035, 0.085))
        dth = np.abs(np.angle(np.exp(1j * (th - ang))))
        # 바깥으로 갈수록 잘록해졌다가 끝에서 방울로 맺힘
        u = np.clip((r - 0.16) / max(0.08, L - 0.16), 0.0, 1.2)
        neck = (1.0 - 0.76 * _smooth(0.0, 0.85, u)) + 0.34 * np.exp(-(((u - 0.96) / 0.09) ** 2))
        ang_w = (w_base * neck) / np.maximum(0.18, r)
        finger = (1.0 - _smooth(ang_w * 0.65, ang_w, dth)) * (r <= L * 1.03) * (r >= 0.14)
        # 긴 줄기는 중간이 한 번 끊어져 액체 튐 느낌을 살림
        if L > 0.62 and rng.random() < 0.65:
            gap_u = float(rng.uniform(0.68, 0.82))
            finger *= 1.0 - 0.95 * np.exp(-(((u - gap_u) / 0.055) ** 2))
        field = np.maximum(field, finger)

        # 떨어져 나간 크고 작은 위성 핏방울(진행 방향으로 살짝 길쭉함)
        ux, uy = math.cos(ang), math.sin(ang)
        px, py = -uy, ux
        for k in range(int(rng.integers(1, 5))):
            dist = L + float(rng.uniform(0.05, 0.24)) * (0.6 + 0.4 * k)
            if dist > 0.93:
                continue
            off = float(rng.uniform(-0.045, 0.045))
            bx, by = ux * dist + px * off, uy * dist + py * off
            along = (dx - bx) * ux + (dy - by) * uy
            across = (dx - bx) * px + (dy - by) * py
            drad = float(rng.uniform(0.012, 0.034)) / (1.0 + 0.25 * k)
            drop_d = np.hypot(along / 1.45, across)
            field = np.maximum(field, 1.0 - _smooth(drad * 0.68, drad, drop_d))

    n_fine = _noise(rng, size, size, base=8, octaves=3)
    inside_dist = ndimage.distance_transform_edt(field > 0.38) / max(1.0, size * 0.055)
    thickness = np.clip(0.58 + 0.42 * np.tanh(inside_dist) + 0.12 * (n_fine - 0.5), 0.0, 1.0)
    a = _smooth(0.32, 0.52, field) * np.clip(0.75 + 0.25 * thickness, 0.0, 1.0)
    rim_wet = np.exp(-((inside_dist - 0.20) / 0.13) ** 2) * 0.24
    rgb = np.clip(0.64 + 0.20 * (1.0 - np.tanh(inside_dist * 0.85)) + rim_wet + 0.08 * n_fine, 0.55, 1.0)
    return _rgba(rgb, a)


def blood_streak(size, seed=1):
    """방향성 피 줄기(가로:세로 = 4:1, 왼쪽 u=0이 굵은 피 덩어리 머리, 오른쪽은 끊어지는 가닥·방울)."""
    rng = np.random.default_rng(seed)
    W = size
    H = max(32, size // 4)
    S = 2
    w, h = W * S, H * S
    im = Image.new("L", (w, h), 0)
    dr = ImageDraw.Draw(im)
    cy = h * 0.5

    # 왼쪽 앞머리 굵은 액체 덩어리(u ≈ 0.08~0.24)
    hx, hr = w * 0.13, h * 0.30
    dr.ellipse([hx - hr * 1.15, cy - hr, hx + hr * 1.25, cy + hr], fill=255)

    # 뒤(오른쪽)로 뻗으며 끊어지는 액체 가닥 3줄
    for k, off in enumerate((0.0, -0.17, 0.16)):
        y0 = cy + off * h
        segs = 26
        xs = np.linspace(hx, w * rng.uniform(0.72, 0.90), segs)
        for i in range(segs - 1):
            t = i / (segs - 1)
            # Plateau-Rayleigh 액체 목 잘림: 뒤로 갈수록 잘록해지다 끊김
            pinch = 0.55 + 0.45 * math.sin(t * math.pi * (4.5 + k) + k)
            if t > 0.52 and pinch < 0.38:
                continue
            rad = h * (0.22 if k == 0 else 0.11) * ((1.0 - t) ** 0.75) * pinch
            if rad < 1.0:
                continue
            wy = y0 + h * 0.05 * math.sin(t * 7.0 + k * 2.1)
            dr.line([(xs[i], wy), (xs[i + 1], wy)], fill=245, width=max(1, int(round(rad * 2))))
            dr.ellipse([xs[i] - rad, wy - rad, xs[i] + rad, wy + rad], fill=245)

    # 뒤쪽에 떨어져 나간 핏방울들
    for _ in range(14):
        dx = w * rng.uniform(0.45, 0.95)
        dy = cy + h * rng.uniform(-0.34, 0.34)
        rr = h * rng.uniform(0.035, 0.10) * (1.15 - 0.6 * (dx / w))
        dr.ellipse([dx - rr * 1.3, dy - rr, dx + rr * 1.3, dy + rr], fill=240)

    a = np.asarray(im.resize((W, H), Image.LANCZOS), np.float32) / 255.0
    a = _smooth(0.22, 0.48, a)
    n = _noise(rng, H, W, base=4, octaves=3)
    dist = ndimage.distance_transform_edt(a > 0.3) / max(1.0, H * 0.22)
    rgb = np.clip(0.68 + 0.24 * np.exp(-((dist - 0.35) / 0.28) ** 2) + 0.08 * n, 0.6, 1.0)
    return _rgba(rgb, a)


def blood_burst(size, seed=1):
    """피 터짐 4×4(16장): 뭉친 덩이 → 방사 가닥 뻗음 → 가닥이 끊어져 방울로 흩어짐."""
    rng = np.random.default_rng(seed)
    grid = 4
    cell = size // grid
    S = 2
    W = cell * S
    c = W * 0.5

    n_arms = 13
    arm_ang = np.array([2.0 * math.pi * i / n_arms + rng.uniform(-0.16, 0.16) for i in range(n_arms)])
    arm_spd = rng.uniform(0.68, 1.0, n_arms)
    arm_w = rng.uniform(0.75, 1.25, n_arms)
    drops = [(float(rng.uniform(0, 2 * math.pi)), float(rng.uniform(0.55, 1.05)), float(rng.uniform(0.022, 0.05))) for _ in range(26)]

    sheet = np.zeros((size, size, 4), np.uint8)
    for f in range(16):
        t = f / 15.0
        reach = 0.10 + 0.35 * (1.0 - (1.0 - t) ** 2.1)
        im = Image.new("L", (W, W), 0)
        dr = ImageDraw.Draw(im)

        # 중심 덩어리(초반에만 있고 중반에 가닥으로 다 빠져나감)
        if t < 0.58:
            cr = W * (0.09 + 0.07 * math.sin(min(1.0, t / 0.58) * math.pi)) * (1.0 - t / 0.62)
            if cr > 1.5:
                pts = [(c + cr * (1 + 0.22 * math.sin(a * 4 + f)) * math.cos(a),
                        c + cr * (1 + 0.22 * math.cos(a * 3 - f)) * math.sin(a))
                       for a in np.linspace(0, 2 * math.pi, 20, endpoint=False)]
                dr.polygon(pts, fill=255)

        # 방사 가닥 → 중후반에는 목이 끊어지며 바깥쪽 방울로만 남음
        for ang, spd, wf in zip(arm_ang, arm_spd, arm_w):
            ux, uy = math.cos(ang), math.sin(ang)
            r_in = W * max(0.03, (t - 0.22) * 0.34 * spd)
            r_out = W * min(0.45, reach * spd)
            if r_out <= r_in + 2.0:
                continue
            segs = 10
            for s in range(segs):
                u0, u1 = s / segs, (s + 1) / segs
                if t > 0.45 and ((s + int(spd * 10)) % 3 == 1) and t > 0.62:
                    continue
                ra = r_in + (r_out - r_in) * u0
                rb = r_in + (r_out - r_in) * u1
                thick = max(1.0, W * 0.026 * wf * (1.0 - 0.72 * t) * (0.55 + 0.45 * u1))
                if t < 0.78:
                    dr.line([(c + ux * ra, c + uy * ra), (c + ux * rb, c + uy * rb)], fill=245, width=max(1, int(round(thick))))
            # 가닥 앞머리 방울
            head_r = W * 0.024 * wf * (1.0 - 0.55 * max(0.0, (t - 0.5) / 0.5))
            if head_r > 1.2:
                hx, hy = c + ux * r_out, c + uy * r_out
                dr.ellipse([hx - head_r, hy - head_r, hx + head_r, hy + head_r], fill=255)

        # 잔 방울
        for ang, spd, drad in drops:
            rr = W * min(0.46, (0.07 + 0.42 * (1.0 - (1.0 - t) ** 1.8)) * spd)
            rad = W * drad * (1.0 - 0.65 * t)
            if rad > 1.0 and rr < W * 0.46:
                dx, dy = c + math.cos(ang) * rr, c + math.sin(ang) * rr
                dr.ellipse([dx - rad, dy - rad, dx + rad, dy + rad], fill=240)

        mask = np.asarray(im.resize((cell, cell), Image.LANCZOS), np.float32) / 255.0
        a = _smooth(0.24, 0.5, mask) * (1.0 if t < 0.8 else (1.0 - 0.45 * (t - 0.8) / 0.2))
        dist = ndimage.distance_transform_edt(a > 0.3) / max(1.0, cell * 0.08)
        rgb = np.clip(0.66 + 0.26 * np.exp(-((dist - 0.25) / 0.22) ** 2), 0.62, 1.0)
        tile = _rgba(rgb, a)
        _clear_cell_border(tile, 2)
        r, col = divmod(f, grid)
        sheet[r * cell:(r + 1) * cell, col * cell:(col + 1) * cell] = tile
    return sheet


# ---------------------------------------------------------------- 독 · 산(Poison & Acid)
def poison_bubble(size, seed=1):
    """독 거품 4×4(16장): 0~10장 일렁이며 부풀음(얇은 막 + 초승달 반사광) → 11장째 파열 고리 → 12~15장 잔방울."""
    rng = np.random.default_rng(seed)
    grid = 4
    cell = size // grid
    y, x = np.indices((cell, cell), dtype=np.float32)
    c = (cell - 1) * 0.5
    dx, dy = (x - c) / c, (y - c) / c
    r = np.hypot(dx, dy)
    th = np.arctan2(dy, dx)

    sheet = np.zeros((size, size, 4), np.uint8)
    pop_drops = [(float(rng.uniform(0, 2 * math.pi)), float(rng.uniform(0.85, 1.15)), float(rng.uniform(0.035, 0.065))) for _ in range(14)]

    for f in range(16):
        if f < 11:
            t = f / 10.0
            rad = 0.28 + 0.46 * (t ** 0.72)
            # 표면장력 일렁임
            wob = 1.0 + 0.035 * np.sin(3.0 * th + f * 0.9) + 0.022 * np.cos(2.0 * th - f * 0.7)
            rr = r / (rad * wob)
            inside = rr <= 1.03
            rim = np.exp(-((rr - 0.95) / 0.065) ** 2)
            fill = 0.20 * (1.0 - _smooth(0.95, 1.02, rr)) * (0.5 + 0.5 * (rr ** 2))
            # 왼쪽 위 초승달 하이라이트 + 오른쪽 아래 작은 반사점
            hx, hy = dx / max(0.1, rad) + 0.36, dy / max(0.1, rad) + 0.38
            spec1 = np.exp(-((hx / 0.20) ** 2 + (hy / 0.13) ** 2)) * 0.95
            spec2 = np.exp(-(((dx / rad - 0.34) / 0.10) ** 2 + ((dy / rad - 0.34) / 0.10) ** 2)) * 0.45
            a = np.clip((fill + rim * 0.88 + spec1 + spec2) * (1.0 - _smooth(0.99, 1.05, rr)), 0.0, 1.0) * inside
            rgb = np.clip(0.68 + 0.32 * np.clip(rim + spec1 + spec2, 0.0, 1.0), 0.0, 1.0)
        else:
            # 11~15장: 막이 터져 끊어진 고리와 작은 물방울로 흩어짐
            pt = (f - 11) / 4.0
            rad = 0.74 + 0.16 * pt
            gap_noise = 0.5 + 0.5 * np.sin(7.0 * th + 1.3) * np.cos(5.0 * th - 0.8)
            ring = np.exp(-((r - rad) / (0.035 * (1.0 - 0.5 * pt) + 0.008)) ** 2)
            broken = _smooth(0.32 + 0.38 * pt, 0.55 + 0.38 * pt, gap_noise)
            a = ring * broken * (1.0 - 0.78 * pt)
            for ang, spd, drad in pop_drops:
                dr_pos = (0.70 + 0.22 * pt) * spd
                px, py = math.cos(ang) * dr_pos, math.sin(ang) * dr_pos
                rr_d = drad * (1.0 - 0.55 * pt)
                drop = 1.0 - _smooth(rr_d * 0.6, rr_d, np.hypot(dx - px, dy - py))
                a = np.maximum(a, drop * (1.0 - 0.55 * pt))
            rgb = np.ones_like(a) * 0.95

        tile = _rgba(rgb, a)
        _clear_cell_border(tile, 2)
        row, col = divmod(f, grid)
        sheet[row * cell:(row + 1) * cell, col * cell:(col + 1) * cell] = tile
    return sheet


def acid_pool(size, seed=1):
    """산성·독 웅덩이 마스크: 유기적 테두리 안에 크고 작은 기포 구멍과 밝은 테두리(decal + erode 대응)."""
    rng = np.random.default_rng(seed)
    y, x = np.indices((size, size), dtype=np.float32)
    c = (size - 1) * 0.5
    dx, dy = (x - c) / c, (y - c) / c
    r = np.hypot(dx, dy)
    n1 = _noise(rng, size, size, base=4, octaves=5)
    n2 = _noise(rng, size, size, base=10, octaves=3)

    shore = r + 0.24 * (n1 - 0.5) + 0.08 * (n2 - 0.5)
    puddle = 1.0 - _smooth(0.70, 0.74, shore)

    # 안쪽 산성 기포 구멍들(서로 겹쳐 큰 검은 덩이가 되지 않게 최소 간격 유지 + 밝은 표면장력 테)
    holes = np.zeros_like(r)
    rims = np.zeros_like(r)
    placed = []
    for _ in range(90):
        if len(placed) >= 20:
            break
        ang = float(rng.uniform(0, 2 * math.pi))
        dist = float(rng.uniform(0.06, 0.50))
        bx, by = math.cos(ang) * dist, math.sin(ang) * dist
        br = float(rng.uniform(0.038, 0.095))
        if any(math.hypot(bx - ox, by - oy) < (br + obr) * 1.32 for ox, oy, obr in placed):
            continue
        placed.append((bx, by, br))
        d = np.hypot(dx - bx, dy - by)
        holes = np.maximum(holes, 1.0 - _smooth(br * 0.84, br, d))
        rims = np.maximum(rims, np.exp(-((d - br * 1.06) / (br * 0.22 + 0.008)) ** 2))

    shore_rim = np.exp(-((shore - 0.69) / 0.032) ** 2) * puddle
    a = np.clip(puddle * (1.0 - 0.92 * holes), 0.0, 1.0)
    # RGB: 웅덩이 속은 중간 명도(0.62), 물가와 기포 테두리는 1.0이라 한 장으로도 테두리가 또렷함
    rgb = np.clip(0.58 + 0.16 * n1 + 0.36 * np.maximum(shore_rim, rims * puddle), 0.0, 1.0)
    return _rgba(rgb, a)


def poison_gas(size, seed=1):
    """이음매 없는 독안개·산성 흐름 잡음(512², Repeat 타일링, shape VfxForge/Flow용)."""
    rng = np.random.default_rng(seed)
    n = min(size, 512) if size > 512 else size
    fbm1 = _tile_fbm(rng, n, octaves=5)
    fbm2 = _tile_fbm(rng, n, octaves=4)
    y, x = np.indices((n, n), dtype=np.float32)
    u, v = x / n, y / n
    # 소용돌이 도메인 워핑(주기 보존)
    wx = 0.10 * _tile_waves(rng, u, v, terms=8, fmax=3)
    wy = 0.10 * _tile_waves(rng, u, v, terms=8, fmax=3)
    px = ((u + wx) % 1.0) * n
    py = ((v + wy) % 1.0) * n
    x0, y0 = np.floor(px).astype(int) % n, np.floor(py).astype(int) % n
    warped = fbm1[y0, x0]
    # 세포 거품 기운을 섞어 단순 구름과 다른 부글거리는 독기 결
    bubbles = 1.0 - np.abs(2.0 * fbm2 - 1.0)
    val = np.clip(0.65 * warped + 0.35 * (bubbles ** 1.4), 0.0, 1.0)
    val = (val - val.min()) / max(1e-6, val.max() - val.min())
    return _rgba(val, val)


# ---------------------------------------------------------------- 눈송이 · 지면 균열
def _single_snowflake(size, rng, style=0):
    big = size * 2
    im = Image.new("L", (big, big), 0)
    dr = ImageDraw.Draw(im)
    c = (big - 1) * 0.5
    R = c * 0.88
    lw = max(2, int(round(big * 0.014)))

    # 대칭 곁가지 제원을 미리 뽑아 6개 팔 모두 똑같은 결정 대칭을 이루게 함
    n_branches = 3 + (style % 2)
    b_pos = np.sort(rng.uniform(0.24, 0.82, n_branches))
    b_len = [R * (1.0 - p * 0.72) * float(rng.uniform(0.32, 0.52)) for p in b_pos]
    plate_r = R * (0.20 + 0.08 * (style % 3))

    # 가운데 육각 판
    hex_pts = [(c + plate_r * math.cos(k * math.pi / 3), c + plate_r * math.sin(k * math.pi / 3)) for k in range(6)]
    dr.polygon(hex_pts, outline=255, fill=165 if style % 2 == 0 else 60)
    for k in range(6):
        dr.line([hex_pts[k], hex_pts[(k + 1) % 6]], fill=255, width=lw)

    for k in range(6):
        ang = k * math.pi / 3.0
        ex, ey = c + R * math.cos(ang), c + R * math.sin(ang)
        dr.line([(c, c), (ex, ey)], fill=255, width=int(round(lw * 1.25)))
        for p, bl in zip(b_pos, b_len):
            bx, by = c + R * p * math.cos(ang), c + R * p * math.sin(ang)
            for sgn in (-1, 1):
                ba = ang + sgn * math.pi / 3.0
                qx, qy = bx + bl * math.cos(ba), by + bl * math.sin(ba)
                dr.line([(bx, by), (qx, qy)], fill=255, width=lw)
                if style >= 1 and bl > R * 0.16:
                    mx, my = bx + bl * 0.55 * math.cos(ba), by + bl * 0.55 * math.sin(ba)
                    sa = ba + sgn * math.pi / 3.0
                    sl = bl * 0.36
                    dr.line([(mx, my), (mx + sl * math.cos(sa), my + sl * math.sin(sa))],
                            fill=235, width=max(1, lw - 1))

    sharp = np.asarray(im.resize((size, size), Image.LANCZOS), np.float32) / 255.0
    glow = np.asarray(im.filter(ImageFilter.GaussianBlur(big * 0.014)).resize((size, size), Image.LANCZOS), np.float32) / 255.0
    a = np.clip(np.maximum(sharp, glow * 0.45), 0.0, 1.0)
    return _rgba(np.ones_like(a), a)


def snowflake(size, seed=1):
    n = min(size, 512) if size >= 1024 else size
    return _single_snowflake(n, np.random.default_rng(seed), style=1)


def snowflake_sheet(size, seed=1):
    rng = np.random.default_rng(seed)
    cell = size // 2
    sheet = np.zeros((size, size, 4), np.uint8)
    for i in range(4):
        tile = _single_snowflake(cell, rng, style=i)
        _clear_cell_border(tile, 2)
        r, c = divmod(i, 2)
        sheet[r * cell:(r + 1) * cell, c * cell:(c + 1) * cell] = tile
    return sheet


def _fracture_path(rng, p0, p1, steps=6, rough=0.10):
    pts = [np.asarray(p0, float), np.asarray(p1, float)]
    for s in range(steps):
        nxt = [pts[0]]
        for a, b in zip(pts[:-1], pts[1:]):
            d = b - a
            L = float(np.linalg.norm(d)) + 1e-9
            perp = np.array([-d[1], d[0]]) / L
            # 지각 단층처럼 한 번씩 날카롭게 꺾임
            off = rng.normal(0.0, rough * L)
            mid = a + d * float(rng.uniform(0.38, 0.62)) + perp * off
            nxt.extend([mid, b])
        pts = nxt
    return pts


def _draw_tapered(dr, pts, w0, w1, v0=255, v1=145):
    n = max(1, len(pts) - 1)
    for i in range(n):
        t = i / max(1, n - 1)
        w = max(1, int(round(w0 * ((1.0 - t) ** 1.15) + w1 * t)))
        val = int(round(v0 * (1.0 - 0.42 * t) + v1 * (0.42 * t)))
        dr.line([tuple(pts[i]), tuple(pts[i + 1])], fill=val, width=w)
        r = w * 0.48
        dr.ellipse([pts[i][0] - r, pts[i][1] - r, pts[i][0] + r, pts[i][1] + r], fill=val)


def crack_star(size, seed=1):
    """벌집(보로노이 육각 격자) 느낌이 전혀 없는 방사형 지각 파열 균열(T_CrackStar).
    중심 파쇄점 → 굵기가 다른 주 단층 11줄 → 예각(22~44°)으로 뻗어 나가는 2·3차 잔금.
    이웃 단층을 둥글게 이어 닫지 않아 거미줄·벌집이 되지 않으며, 끝으로 갈수록 밝기가 낮아져 erode에 잘 먹는다."""
    rng = np.random.default_rng(seed)
    S = 2
    W = size * S
    c = np.array([W * 0.5, W * 0.5], float)
    im = Image.new("L", (W, W), 0)
    dr = ImageDraw.Draw(im)

    # 중심 작은 각진 파쇄 구덩이(둥근 원 대신 뾰족한 파편 자국)
    n_core = 11
    c_pts = []
    for k in range(n_core):
        a = 2.0 * math.pi * k / n_core + rng.uniform(-0.15, 0.15)
        rr = W * (0.022 if k % 2 else 0.044) * rng.uniform(0.8, 1.25)
        c_pts.append(tuple(c + rr * np.array([math.cos(a), math.sin(a)])))
    dr.polygon(c_pts, fill=255)

    n_arms = 11
    base_a = float(rng.uniform(0, 2 * math.pi))
    lengths = [0.46, 0.31, 0.43, 0.25, 0.47, 0.34, 0.41, 0.27, 0.45, 0.30, 0.39]
    rng.shuffle(lengths)

    for k in range(n_arms):
        ang = base_a + 2.0 * math.pi * k / n_arms + float(rng.uniform(-0.18, 0.18))
        L = W * lengths[k]
        end = c + L * np.array([math.cos(ang), math.sin(ang)])
        main_pts = _fracture_path(rng, c, end, steps=6, rough=0.085)
        w_main = W * (0.013 if lengths[k] > 0.38 else 0.0085)
        _draw_tapered(dr, main_pts, w_main, 1.2 * S, 255, 165)

        # 예각으로 바깥을 향해 갈라지는 2차·3차 금(닫힌 다각형을 만들지 않음)
        n_forks = int(rng.integers(2, 5))
        for _ in range(n_forks):
            idx = int(rng.integers(int(len(main_pts) * 0.16), int(len(main_pts) * 0.82)))
            p_start = main_pts[idx]
            tangent = main_pts[min(len(main_pts) - 1, idx + 3)] - main_pts[max(0, idx - 3)]
            t_ang = math.atan2(tangent[1], tangent[0])
            sgn = 1.0 if rng.random() > 0.5 else -1.0
            f_ang = t_ang + sgn * math.radians(float(rng.uniform(22.0, 44.0)))
            f_len = L * float(rng.uniform(0.18, 0.38)) * (1.0 - idx / len(main_pts) * 0.45)
            f_pts = _fracture_path(rng, p_start, p_start + f_len * np.array([math.cos(f_ang), math.sin(f_ang)]), steps=4, rough=0.10)
            _draw_tapered(dr, f_pts, w_main * 0.48, 1.0 * S, 235, 130)

            if rng.random() < 0.55 and len(f_pts) > 4:
                j = int(rng.integers(2, len(f_pts) - 1))
                s_ang = f_ang + sgn * math.radians(float(rng.uniform(18.0, 35.0)))
                s_len = f_len * float(rng.uniform(0.35, 0.55))
                s_pts = _fracture_path(rng, f_pts[j], f_pts[j] + s_len * np.array([math.cos(s_ang), math.sin(s_ang)]), steps=3, rough=0.11)
                _draw_tapered(dr, s_pts, w_main * 0.24, 1.0, 200, 110)

    a = np.asarray(im.resize((size, size), Image.LANCZOS), np.float32) / 255.0
    # 가장자리 경계에서 네모로 끊기지 않게 바깥 6% 감쇠
    y, x = np.indices((size, size), dtype=np.float32)
    rad = np.hypot(x - (size - 1) * 0.5, y - (size - 1) * 0.5) / (size * 0.5)
    a *= 1.0 - _smooth(0.90, 0.99, rad)
    return _rgba(np.ones_like(a), a)


def make(kind, size=1024, seed=1):
    fn = globals().get(kind)
    if kind not in KINDS or fn is None:
        raise SystemExit(f"모르는 재료 '{kind}' ({', '.join(KINDS)})")
    return fn(size, seed)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("kind", help=f"all 또는 {', '.join(KINDS)}")
    ap.add_argument("--out", required=True)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--seed", type=int, default=5)
    o = ap.parse_args()

    saved = []
    if o.kind == "all":
        os.makedirs(o.out, exist_ok=True)
        for k in KINDS:
            path = os.path.join(o.out, FILES[k])
            Image.fromarray(make(k, o.size, o.seed), "RGBA").save(path)
            saved.append(path)
            print("wrote", path)
    else:
        parent = os.path.dirname(os.path.abspath(o.out))
        if parent:
            os.makedirs(parent, exist_ok=True)
        Image.fromarray(make(o.kind, o.size, o.seed), "RGBA").save(o.out)
        saved.append(o.out)
        print("wrote", o.out)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(saved)


if __name__ == "__main__":
    main()
