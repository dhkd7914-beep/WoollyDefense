# 무늬 생성기: 남의 그림 없이 VFX 그림을 숫자로 그린다(바탕 투명 RGBA PNG).
# python patterns.py <sigil|swirl|rays|spear|all> --out <png 또는 all이면 폴더> [--size 1024] [--seed 1]
#   sigil 룬 마법진: 동심 고리 + 룬 글자 띠(3×3 격자 획을 씨앗으로 고름) + 별 다각형 + 꼭짓점 작은 원. 흰색(유니티에서 색을 곱한다)
#   swirl 소용돌이 구름: 로그 나선 팔 + 잡음, 가운데 구멍. 밝기 결은 rgb에, 모양은 알파에. 흰색
#   rays  태양 빛살: 굵기·길이가 다른 빛줄기 + 가운데 심. 흰색
#   spear 불창: 가로로 긴 그림(세로 = 가로/4), 왼쪽이 머리(늘인 빌보드는 그림 왼쪽이 앞). 흰 심 → 주황 가장자리 색을 그림에 넣는다(늘인 빌보드용)
#   ripple 물결 고리: 가는 동심원 4~5개, 잡음으로 군데군데 끊김(바닥 decal). 흰색
#   drop  물방울: 가로로 긴 그림(세로 = 가로/2), 왼쪽이 둥근 머리, 오른쪽은 가는 꼬리, 머리에 반짝임(늘인 빌보드용). 흰색
#   splash 물보라 왕관: 아래 가운데 물웅덩이에서 부채꼴로 솟는 물줄기 + 끝에서 떨어져 나간 방울(툰 물 튐). 흰색
# 얼음 자료 그림(이어 붙음, VfxForge/Ice 재질이 읽는다). python patterns.py ice --out <폴더>면 T_IceCracks·T_IceFrost·T_IceSparkle
#   cracks  보로노이 금: R 굵은 금, G 잔금(칸 2배·선 0.6배), B 칸 값(금 자람 차례), A = max(R, G)
#   frost   서리 가지: 팔 6개(60°)에서 ±60° 곁가지, 밝기 0.5e^(-d/w)+0.08e^(-d/3w). 흰색, 알파에 무늬
#   sparkle 반짝임 칸: 점 cells개(역 Worley), A 점에 가까울수록 1, RGB 점마다 무작위 방향(셰이더가 시선과 내적)
# 원소별 맞음 섬광(흰색, 알파에 모양. python patterns.py flash --out <폴더>면 T_Flash*.png 다섯)
#   flash_crescent 초승달 칼섬광: 큰 원에서 비켜 놓은 원을 뺀 한쪽 날 + 옅은 번짐
#   flash_ice      얼음 별: 팔 6개(60°, 조금씩 비틀고 길이 들쭉날쭉) + 곁가시 + 육각 심
#   flash_bolt     번개: 위에서 아래로 지그재그 줄기 + 짧은 갈래 + 작은 심
#   flash_fire     불꽃 파열: 들쭉날쭉한 가시 14~20개 + 둥근 심, 잡음으로 가장자리를 찢음
#   flash_cross    신성·치유 십자: 긴 세로·가로 네 팔 + 45° 짧은 보조 바늘 + 마름모 심
import argparse
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

KINDS = ("sigil", "swirl", "rays", "spear", "ripple", "drop", "splash")
MAPS = ("cracks", "frost", "sparkle")
ICE_FILES = {"cracks": "T_IceCracks.png", "frost": "T_IceFrost.png", "sparkle": "T_IceSparkle.png"}
FLASHES = ("flash_crescent", "flash_ice", "flash_bolt", "flash_fire", "flash_cross")
FLASH_FILES = {
    "flash_crescent": "T_FlashCrescent.png",
    "flash_ice": "T_FlashIce.png",
    "flash_bolt": "T_FlashBolt.png",
    "flash_fire": "T_FlashFire.png",
    "flash_cross": "T_FlashCross.png",
}


def _smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def _polar(n):
    y, x = np.indices((n, n), dtype=np.float32)
    c = (n - 1) / 2
    dx, dy = (x - c) / c, (y - c) / c
    return np.hypot(dx, dy), np.arctan2(dy, dx), dx, dy


def _noise(rng, n, base=4, octaves=5):
    """값 잡음 fbm(0~1), n×n. 낮은 해상도 난수를 부드럽게 키워 겹친다."""
    out = np.zeros((n, n), np.float32)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        g = base * 2 ** o
        r = rng.random((g + 1, g + 1)).astype(np.float32)
        up = np.array(Image.fromarray(r, "F").resize((n, n), Image.BICUBIC))
        out += up * amp
        tot += amp
        amp *= 0.5
    out /= tot
    return (out - out.min()) / max(1e-6, out.max() - out.min())


def _sample(field, px, py):
    """field를 픽셀 좌표 (px, py)에서 쌍선형으로 읽는다(가장자리는 붙잡음)."""
    n = field.shape[0]
    px = np.clip(px, 0, n - 1.001)
    py = np.clip(py, 0, n - 1.001)
    x0, y0 = px.astype(int), py.astype(int)
    fx, fy = px - x0, py - y0
    a = field[y0, x0] * (1 - fx) + field[y0, x0 + 1] * fx
    b = field[y0 + 1, x0] * (1 - fx) + field[y0 + 1, x0 + 1] * fx
    return a * (1 - fy) + b * fy


def _rgba(rgb, a):
    rgb = np.clip(rgb, 0, 1)
    if rgb.ndim == 2:
        rgb = np.repeat(rgb[..., None], 3, -1)
    out = np.concatenate([rgb, np.clip(a, 0, 1)[..., None]], -1)
    return (out * 255 + 0.5).astype(np.uint8)


def _lead_left(img):
    """오른쪽에 머리를 그린 그림을 뒤집어 머리를 왼쪽에 둔다. 유니티 늘인 빌보드는 그림 왼쪽(u 0)이 날아가는 쪽 앞이다."""
    return np.ascontiguousarray(img[:, ::-1])


def sigil(size, seed):
    rng = np.random.default_rng(seed)
    S = size * 2                      # 두 배로 그려 줄여서 계단을 없앤다
    c = S / 2
    im = Image.new("L", (S, S), 0)
    d = ImageDraw.Draw(im)
    lw = max(2, int(S * 0.006))

    def ring(f, w=lw):
        r = f * c
        d.ellipse([c - r, c - r, c + r, c + r], outline=255, width=w)

    for f in (0.97, 0.91, 0.72, 0.66, 0.44, 0.14):
        ring(f, lw if f not in (0.97, 0.66) else int(lw * 1.6))

    # 룬 글자: 3×3 격자 점 사이 획 2~4개, 띠를 따라 돌려 놓는다
    grid = [(gx, gy) for gy in (-1, 0, 1) for gx in (-1, 0, 1)]

    def glyph_band(r_in, r_out, count):
        rm = (r_in + r_out) / 2 * c
        h = (r_out - r_in) * c * 0.36
        for i in range(count):
            a = (i + 0.5) / count * 2 * math.pi
            ux, uy = -math.sin(a), math.cos(a)       # 둘레 방향
            vx, vy = math.cos(a), math.sin(a)        # 바깥 방향
            ox, oy = c + vx * rm, c + vy * rm
            for _ in range(int(rng.integers(2, 5))):
                p, q = rng.choice(len(grid), 2, replace=False)
                (ax, ay), (bx, by) = grid[p], grid[q]
                P = (ox + (ax * ux + ay * vx) * h * 0.7, oy + (ax * uy + ay * vy) * h * 0.7)
                Q = (ox + (bx * ux + by * vx) * h * 0.7, oy + (bx * uy + by * vy) * h * 0.7)
                d.line([P, Q], fill=255, width=lw)

    glyph_band(0.72, 0.91, int(rng.integers(20, 28)))
    glyph_band(0.44, 0.66, int(rng.integers(12, 16)))

    # 별 다각형 {n/k}과 꼭짓점 작은 원
    n = int(rng.choice([5, 6, 7, 8]))
    k = 2 if n < 7 else 3
    r = 0.66 * c
    a0 = rng.random() * 2 * math.pi
    pts = [(c + r * math.cos(a0 + 2 * math.pi * i / n), c + r * math.sin(a0 + 2 * math.pi * i / n)) for i in range(n)]
    for i in range(n):
        d.line([pts[i], pts[(i + k) % n]], fill=255, width=lw)
    for x, y in pts:
        s = 0.045 * c
        d.ellipse([x - s, y - s, x + s, y + s], outline=255, width=lw)
    # 가운데 십자
    s = 0.1 * c
    d.line([(c - s, c), (c + s, c)], fill=255, width=lw)
    d.line([(c, c - s), (c, c + s)], fill=255, width=lw)

    glow = im.filter(ImageFilter.GaussianBlur(S * 0.012))
    a = np.maximum(np.asarray(im, np.float32), np.asarray(glow, np.float32) * 0.55) / 255
    a = np.asarray(Image.fromarray((a * 255).astype(np.uint8)).resize((size, size), Image.LANCZOS), np.float32) / 255
    return _rgba(np.ones_like(a), a)


def swirl(size, seed):
    rng = np.random.default_rng(seed)
    r, th, dx, dy = _polar(size)
    arms = int(rng.integers(3, 5))
    twist = 2.2 + rng.random() * 0.8
    lr = np.log(np.maximum(r, 1e-3))
    # 로그 나선 팔
    band = 0.5 + 0.5 * np.cos(arms * th - twist * arms * lr * 0.9)
    # 잡음도 같은 나선으로 비틀어 읽는다
    N = _noise(rng, size, base=4, octaves=6)
    rot = twist * np.clip(1 - r, 0, 1) ** 1.5   # 모서리(r>1)는 안 비튼다
    c = (size - 1) / 2
    sx = (dx * np.cos(rot) - dy * np.sin(rot)) * c * 0.9 + c
    sy = (dx * np.sin(rot) + dy * np.cos(rot)) * c * 0.9 + c
    n = _sample(N, sx, sy)
    v = 0.5 * band + 0.9 * n
    a = _smooth(0.5, 0.95, v)
    a *= _smooth(0.12, 0.32, r) * (1 - _smooth(0.78, 1.0, r))
    shade = 0.55 + 0.45 * _smooth(0.3, 1.0, n * 0.6 + band * 0.4)
    return _rgba(shade, a)


def rays(size, seed):
    rng = np.random.default_rng(seed)
    r, th, _, _ = _polar(size)
    a = np.zeros_like(r)
    count = int(rng.integers(22, 34))
    for i in range(count):
        ang = (i + rng.random() * 0.6) / count * 2 * math.pi - math.pi
        w = 0.012 + rng.random() * 0.03
        length = 0.55 + rng.random() * 0.45
        dth = np.angle(np.exp(1j * (th - ang)))
        beam = np.exp(-(dth / w) ** 2) * (1 - _smooth(length * 0.4, length, r))
        a = np.maximum(a, beam * (0.6 + rng.random() * 0.4))
    core = 1 - _smooth(0.0, 0.22, r)
    a = np.maximum(a, core) * (1 - _smooth(0.85, 1.0, r))
    return _rgba(np.ones_like(a), a)


def spear(size, seed):
    rng = np.random.default_rng(seed)
    W, H = size, size // 4
    y, x = np.indices((H, W), dtype=np.float32)
    u = x / (W - 1)                        # 0 꼬리 → 1 머리
    v = (y - (H - 1) / 2) / ((H - 1) / 2)  # -1 ~ 1 가로질러
    # 꼬리(u < 0.6): 머리 쪽으로 굵어지는 불꼬리. 창날(u ≥ 0.6): 어깨에서 부풀었다가 끝(u 1)에서 뾰족하게 0
    t = np.clip((u - 0.6) / 0.4, 0, 1)
    tail_w = 0.1 + 0.27 * np.clip(u / 0.6, 0, 1) ** 1.2
    head_w = (0.37 + 0.38 * _smooth(0.0, 0.25, t)) * (1 - t) ** 0.8
    N = _noise(rng, W, base=8, octaves=4)[:H, :]
    flick = (N - 0.5) * 0.3 * np.clip(1 - u / 0.6, 0, 1)
    width = np.where(u < 0.6, tail_w + flick, head_w)
    edge = 1 - _smooth(width * 0.8, width + 1e-3, np.abs(v))
    fade = _smooth(0.0, 0.45, u)           # 꼬리 끝은 옅게
    a = edge * fade
    core = 1 - _smooth(0.0, width * 0.45 + 1e-3, np.abs(v))
    heat = np.clip(core * (0.4 + 0.6 * u), 0, 1)
    rgb = np.stack([np.ones_like(u), 0.45 + 0.55 * heat, 0.12 + 0.88 * heat ** 1.5], -1)
    return _lead_left(_rgba(rgb, a))


def ripple(size, seed):
    rng = np.random.default_rng(seed)
    r, th, _, _ = _polar(size)
    count = int(rng.integers(4, 6))
    radii = np.sort(0.2 + 0.72 * (np.arange(count) + rng.random(count) * 0.4) / count)
    a = np.zeros_like(r)
    for k, rk in enumerate(radii):
        w = 0.022 * (1 - 0.4 * k / count)
        a = np.maximum(a, np.exp(-((r - rk) / w) ** 2) * (1 - 0.45 * k / count))
    N = _noise(rng, size, base=6, octaves=4)
    a *= 0.35 + 0.65 * _smooth(0.3, 0.55, N)            # 군데군데 끊긴 물결
    a *= 1 - _smooth(0.9, 1.0, r)
    return _rgba(np.ones_like(a), a)


def drop(size, seed):
    rng = np.random.default_rng(seed)
    W, H = size, size // 2
    y, x = np.indices((H, W), dtype=np.float32)
    cx, R = 0.78 * W, 0.34 * H                           # 둥근 머리(오른쪽), 끝에 닿지 않게
    dy = y - (H - 1) / 2
    head = np.hypot(x - cx, dy)
    u = np.clip((x - 0.04 * W) / (cx - 0.04 * W), 0, 1)
    half = R * u ** 1.6                                  # 왼쪽으로 가늘어지는 꼬리
    inside_tail = (x < cx) & (np.abs(dy) < half)
    d = np.where(inside_tail, np.minimum(head - R, np.abs(dy) - half), head - R)
    a = 1 - _smooth(-1.5, 1.0, d)                        # 가장자리 1~2px 부드럽게
    a *= _smooth(0.0, 0.35, u)                           # 꼬리 끝은 옅게
    hl = np.exp(-(((x - (cx + 0.3 * R)) / (0.28 * R)) ** 2 + ((dy + 0.35 * R) / (0.2 * R)) ** 2))
    shade = 0.58 + 0.22 * _smooth(0.2, 1.0, u) + hl * 0.7
    return _lead_left(_rgba(np.clip(shade, 0, 1), a))


def splash(size, seed):
    rng = np.random.default_rng(seed)
    S = size * 2
    im = Image.new("L", (S, S), 0)
    d = ImageDraw.Draw(im)
    bx, by = S / 2, S * 0.88                             # 물웅덩이 가운데
    d.ellipse([bx - S * 0.26, by - S * 0.06, bx + S * 0.26, by + S * 0.06], fill=255)
    n = int(rng.integers(7, 12))
    for i in range(n):
        t = (i + 0.5 + (rng.random() - 0.5) * 0.5) / n   # 0~1 왼쪽 → 오른쪽
        ang = math.radians((t - 0.5) * 2 * 55)           # 세로에서 ±55°
        x0 = bx + (t - 0.5) * S * 0.36
        length = S * (0.42 + 0.36 * rng.random()) * (1 - 0.35 * abs(t - 0.5) * 2)
        ux, uy = math.sin(ang), -math.cos(ang)
        w0 = S * (0.03 + 0.025 * rng.random())
        tip = (x0 + ux * length, by + uy * length)
        px, py = -uy, ux
        d.polygon([(x0 + px * w0, by + py * w0), (x0 - px * w0, by - py * w0), tip], fill=255)
        rd = S * (0.012 + 0.016 * rng.random())          # 끝에서 떨어져 나간 방울
        gap = length * (1.08 + 0.12 * rng.random())
        cx, cy = x0 + ux * gap, by + uy * gap
        if 0 < cx - rd and cx + rd < S and 0 < cy - rd:
            d.ellipse([cx - rd, cy - rd, cx + rd, cy + rd], fill=255)
    a = np.asarray(im.resize((size, size), Image.LANCZOS), np.float32) / 255
    yy = np.indices((size, size))[0] / (size - 1)
    shade = 0.78 + 0.22 * (1 - yy)                       # 위로 갈수록 밝게
    return _rgba(shade, a)


def _waves(rng, k=6, fmax=3):
    """이어 붙는 잡음 하나(u, v 0~1 → 대략 -1~1): 정수 주파수 사인 k개의 합."""
    fs = [(int(rng.integers(-fmax, fmax + 1)), int(rng.integers(1, fmax + 1))) for _ in range(k)]
    ph = rng.random(k) * 2 * np.pi
    amp = 1.0 / np.sqrt(np.array([fx * fx + fy * fy for fx, fy in fs], np.float32))

    def f(u, v):
        out = np.zeros_like(u)
        for (fx, fy), p, a in zip(fs, ph, amp):
            out += a * np.sin(2 * np.pi * (fx * u + fy * v) + p)
        return out / amp.sum() * 2.0
    return f


def _voronoi_edges(u, v, cells, rng, warp):
    """이어 붙는 보로노이: 가장 가까운 점까지가 아니라 이웃 점과의 이등분선까지 거리(iq 방식, 칸 단위)와 칸 값."""
    pts = rng.random((cells, cells, 2)).astype(np.float32)
    val = rng.random((cells, cells)).astype(np.float32)
    wx, wy = _waves(rng), _waves(rng)
    # 휘기: 칸 단위 warp·1.2만큼 비튼다(곧은 칸 경계가 얼음 금처럼 구불게)
    px = u * cells + warp * 1.2 * wx(u, v)
    py = v * cells + warp * 1.2 * wy(u, v)
    ci, cj = np.floor(px).astype(int), np.floor(py).astype(int)
    best = np.full(px.shape, 1e9, np.float32)
    mx, my, mi, mj = (np.zeros_like(px) for _ in range(4))
    for dj in (-1, 0, 1):
        for di in (-1, 0, 1):
            ni, nj = ci + di, cj + dj
            qx = ni + pts[nj % cells, ni % cells, 0]
            qy = nj + pts[nj % cells, ni % cells, 1]
            d = (qx - px) ** 2 + (qy - py) ** 2
            m = d < best
            best = np.where(m, d, best)
            mx, my = np.where(m, qx, mx), np.where(m, qy, my)
            mi, mj = np.where(m, ni, mi), np.where(m, nj, mj)
    mi, mj = mi.astype(int), mj.astype(int)
    edge = np.full(px.shape, 1e9, np.float32)
    for dj in range(-2, 3):
        for di in range(-2, 3):
            ni, nj = mi + di, mj + dj
            qx = ni + pts[nj % cells, ni % cells, 0]
            qy = nj + pts[nj % cells, ni % cells, 1]
            ex, ey = qx - mx, qy - my
            l2 = ex * ex + ey * ey
            ok = l2 > 1e-8
            ln = np.sqrt(np.maximum(l2, 1e-8))
            d = ((mx + qx) * 0.5 - px) * ex / ln + ((my + qy) * 0.5 - py) * ey / ln
            edge = np.where(ok, np.minimum(edge, d), edge)
    return edge, val[mj % cells, mi % cells]


def cracks(size, seed=1, width=0.04, cells=6):
    rng = np.random.default_rng(seed)
    y, x = np.indices((size, size), dtype=np.float32)
    u, v = (x + 0.5) / size, (y + 0.5) / size
    e1, cv = _voronoi_edges(u, v, cells, rng, warp=0.15)
    e2, _ = _voronoi_edges(u, v, cells * 2, np.random.default_rng(seed + 1), warp=0.15)
    edge_noise = _waves(rng, k=8, fmax=6)(u, v)
    r = (1 - _smooth(0, width, e1)) * (0.7 + 0.3 * np.clip(edge_noise * 0.5 + 0.5, 0, 1))
    g = (1 - _smooth(0, width * 0.6, e2)) * 0.8
    out = np.stack([r, g, cv, np.maximum(r, g)], -1)
    return (np.clip(out, 0, 1) * 255 + 0.5).astype(np.uint8)


def frost(size, seed=1):
    """서리 가지(눈 결정 팔 6개). 가는 줄기를 그린 뒤 줄기까지 거리로 밝기를 낸다."""
    from scipy import ndimage
    rng = np.random.default_rng(seed)
    big = size * 2
    img = Image.new("L", (big, big), 0)
    dr = ImageDraw.Draw(img)
    c = (big - 1) / 2
    R = c * 0.95

    def stem(x, y, ang, length, depth):
        ex, ey = x + np.cos(ang) * length, y + np.sin(ang) * length
        dr.line([(x, y), (ex, ey)], fill=255, width=max(1, 3 - depth))
        if depth >= 2 or length < R * 0.04:
            return
        gap = length * (0.1 if depth == 0 else 0.16)
        t = gap * (0.6 + 0.8 * rng.random())
        while t < length * 0.92:
            left = (length - t)
            side = left * (0.28 if depth == 0 else 0.4) * (0.6 + 0.4 * rng.random())
            bx, by = x + np.cos(ang) * t, y + np.sin(ang) * t
            pair = rng.random() < 0.55
            sides = (1, -1) if pair else ((1,) if rng.random() < 0.5 else (-1,))
            for sg in sides:
                stem(bx, by, ang + sg * np.pi / 3, side, depth + 1)
            t += gap * (0.7 + 0.6 * rng.random())

    for k in range(6):
        stem(c, c, k * np.pi / 3, R * (0.88 + 0.1 * rng.random()), 0)
    lines = np.array(img) > 0
    d = ndimage.distance_transform_edt(~lines) / 2.0  # 원래 크기 px
    w = max(0.8, size / 220)
    a = (0.5 * np.exp(-d / w) + 0.08 * np.exp(-d / (3 * w))) / 0.58
    a = np.array(Image.fromarray(a.astype(np.float32), "F").resize((size, size), Image.BILINEAR))
    a = np.where(a < 0.02, 0, a)
    return _rgba(np.ones((size, size), np.float32), a)


def sparkle(size, seed=1, cells=96):
    """드문 반짝임 점: 점에 가까울수록 A가 1, 점마다 무작위 방향을 RGB에(0.5가 0)."""
    rng = np.random.default_rng(seed)
    pts = rng.random((cells, 2)) * size
    dirs = rng.normal(size=(cells, 3))
    dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
    a = np.zeros((size, size), np.float32)
    rgb = np.full((size, size, 3), 0.5, np.float32)
    rad = max(2.0, size * 0.012)
    span = int(np.ceil(rad)) + 1
    for (px, py), dv in zip(pts, dirs):
        cx, cy = int(np.floor(px)), int(np.floor(py))
        for oy in range(cy - span, cy + span + 1):
            for ox in range(cx - span, cx + span + 1):
                d = np.hypot(ox + 0.5 - px, oy + 0.5 - py)
                if d >= rad:
                    continue
                val = (1 - d / rad) ** 2
                X, Y = ox % size, oy % size
                if val > a[Y, X]:
                    a[Y, X] = val
                    rgb[Y, X] = dv * 0.5 + 0.5
    return _rgba(rgb, a)


def _seg_dist(px, py, ax, ay, bx, by):
    """점들(px, py)에서 선분 a-b까지 거리와 선분 위 위치 t(0~1)."""
    vx, vy = bx - ax, by - ay
    t = np.clip(((px - ax) * vx + (py - ay) * vy) / max(1e-9, vx * vx + vy * vy), 0, 1)
    return np.hypot(px - ax - t * vx, py - ay - t * vy), t


def _edge_fade(a):
    """가장자리 6 %에서 0으로(귀퉁이 투명)."""
    _, _, dx, dy = _polar(a.shape[0])
    m = np.maximum(np.abs(dx), np.abs(dy))
    return a * (1 - _smooth(0.9, 0.99, m))


def flash_crescent(size, seed=1):
    rng = np.random.default_rng(seed)
    _, _, dx, dy = _polar(size)
    ang = rng.random() * 2 * math.pi
    ox, oy = math.cos(ang) * 0.32, math.sin(ang) * 0.32
    outer = 1 - _smooth(0.66, 0.72, np.hypot(dx, dy))
    inner = 1 - _smooth(0.58, 0.64, np.hypot(dx - ox, dy - oy))
    blade = np.clip(outer - inner, 0, 1)
    # 날 가운데가 가장 굵고 밝다: 비켜 놓은 반대쪽일수록 진하게
    side = np.clip(-(dx * ox + dy * oy) / (0.32 * 0.7) * 0.5 + 0.5, 0, 1)
    glow = np.exp(-np.maximum(0, np.hypot(dx, dy) - 0.5) / 0.12) * 0.25 * side
    return _rgba(np.ones_like(blade), _edge_fade(np.maximum(blade * (0.55 + 0.45 * side), glow)))


def flash_ice(size, seed=1):
    rng = np.random.default_rng(seed)
    _, _, dx, dy = _polar(size)
    a = np.zeros_like(dx)
    rot = rng.random() * math.pi / 3
    lengths = rng.permutation([0.97, 0.62, 0.9, 0.66, 0.85, 0.6])
    for k in range(6):
        th = rot + k * math.pi / 3 + (rng.random() - 0.5) * math.radians(8)
        L = lengths[k]
        ex, ey = math.cos(th) * L, math.sin(th) * L
        d, t = _seg_dist(dx, dy, 0.0, 0.0, ex, ey)
        w = 0.034 * (1 - t) + 0.006
        a = np.maximum(a, 1 - _smooth(w * 0.6, w, d))
        # 곁가시: 팔 0.3쯤과(긴 팔은) 0.7쯤에서 ±60°
        for at, blen in ((0.3, 0.11), (0.68, 0.1)) if L > 0.8 else ((0.3, 0.11),):
            bx, by = math.cos(th) * at, math.sin(th) * at
            for sgn in (-1, 1):
                bt = th + sgn * math.pi / 3
                d2, t2 = _seg_dist(dx, dy, bx, by, bx + math.cos(bt) * blen, by + math.sin(bt) * blen)
                w2 = 0.016 * (1 - t2) + 0.004
                a = np.maximum(a, (1 - _smooth(w2 * 0.6, w2, d2)) * 0.9)
    # 육각 심
    hexr = np.max([np.abs(dx * math.cos(rot + j * math.pi / 3) + dy * math.sin(rot + j * math.pi / 3)) for j in range(3)], axis=0)
    a = np.maximum(a, 1 - _smooth(0.13, 0.17, hexr))
    glow = np.exp(-np.hypot(dx, dy) / 0.18) * 0.3
    return _rgba(np.ones_like(a), _edge_fade(np.maximum(a, glow)))


def flash_bolt(size, seed=1):
    rng = np.random.default_rng(seed)
    _, _, dx, dy = _polar(size)
    a = np.zeros_like(dx)
    n = int(rng.integers(7, 10))
    ys = np.linspace(-0.85, 0.85, n + 1)
    xs = [(rng.random() - 0.5) * 0.1]
    for i in range(n):
        xs.append(((-1) ** i) * (0.14 + rng.random() * 0.16) + (rng.random() - 0.5) * 0.05)
    pts = list(zip(xs, ys))
    def stroke(p0, p1, w):
        d, _ = _seg_dist(dx, dy, p0[0], p0[1], p1[0], p1[1])
        return 1 - _smooth(w * 0.5, w, d)
    for i in range(n):
        a = np.maximum(a, stroke(pts[i], pts[i + 1], 0.028))
    # 짧은 갈래 둘
    for i in rng.choice(np.arange(1, n - 1), 2, replace=False):
        p = pts[i]
        q = (p[0] + np.sign(p[0] or 1) * (0.18 + rng.random() * 0.12), p[1] + 0.1 + rng.random() * 0.1)
        a = np.maximum(a, stroke(p, q, 0.016) * 0.9)
    a = np.maximum(a, 1 - _smooth(0.07, 0.12, np.hypot(dx, dy)))
    glow = np.exp(-np.hypot(dx, dy) / 0.15) * 0.3
    return _rgba(np.ones_like(a), _edge_fade(np.maximum(a, glow)))


def flash_fire(size, seed=1):
    rng = np.random.default_rng(seed)
    r, th, dx, dy = _polar(size)
    count = int(rng.integers(14, 21))
    rough = _noise(rng, size, base=6, octaves=3)
    rr = r * (0.9 + 0.2 * rough)
    a = 1 - _smooth(0.2, 0.26, rr)
    for i in range(count):
        ang = (i + (rng.random() - 0.5) * 0.4) / count * 2 * math.pi - math.pi
        L = 0.55 + rng.random() * 0.4
        w0 = 0.11 + rng.random() * 0.06
        dth = np.abs(np.angle(np.exp(1j * (th - ang))))
        half = w0 * np.clip(1 - rr / L, 0, 1) ** 0.8
        spike = (1 - _smooth(half * 0.55, half + 1e-4, dth)) * (rr < L)
        a = np.maximum(a, spike * (0.75 + 0.25 * rng.random()))
    glow = np.exp(-r / 0.25) * 0.3
    return _rgba(np.ones_like(a), _edge_fade(np.maximum(a, glow)))


def flash_cross(size, seed=1):
    """신성·치유·치명타 십자 섬광: 비대칭 네 팔(세로 조금 더 긺) + 45° 보조 바늘 넷 + 마름모 심."""
    rng = np.random.default_rng(seed)
    r, _, dx, dy = _polar(size)
    ang = (rng.random() - 0.5) * math.radians(6)
    ca, sa = math.cos(ang), math.sin(ang)
    ux, uy = dx * ca + dy * sa, -dx * sa + dy * ca
    a = np.zeros_like(r)
    for (ax, ay), L, w0 in (((1, 0), 0.86, 0.048), ((-1, 0), 0.86, 0.048),
                            ((0, 1), 0.96, 0.052), ((0, -1), 0.96, 0.052)):
        d, t = _seg_dist(ux, uy, 0.0, 0.0, ax * L, ay * L)
        w = w0 * (1 - t) ** 1.45 + 0.003
        a = np.maximum(a, 1 - _smooth(w * 0.45, w, d))
    # 45° 짧은 보조 빛살
    s45 = math.sqrt(0.5)
    for sx in (-1, 1):
        for sy in (-1, 1):
            L2 = 0.34 + 0.08 * rng.random()
            d, t = _seg_dist(ux, uy, 0.0, 0.0, sx * s45 * L2, sy * s45 * L2)
            w = 0.022 * (1 - t) ** 1.3 + 0.0025
            a = np.maximum(a, (1 - _smooth(w * 0.45, w, d)) * 0.85)
    # 마름모 심 + 은은한 후광
    diamond = np.abs(ux) / 0.14 + np.abs(uy) / 0.16
    a = np.maximum(a, 1 - _smooth(0.75, 1.05, diamond))
    glow = np.exp(-r / 0.16) * 0.34
    return _rgba(np.ones_like(a), _edge_fade(np.maximum(a, glow)))


def make(kind, size, seed=1):
    fn = {"sigil": sigil, "swirl": swirl, "rays": rays, "spear": spear, "ripple": ripple, "drop": drop, "splash": splash,
          "cracks": cracks, "frost": frost, "sparkle": sparkle,
          "flash_crescent": flash_crescent, "flash_ice": flash_ice, "flash_bolt": flash_bolt,
          "flash_fire": flash_fire, "flash_cross": flash_cross}.get(kind)
    if fn is None:
        raise SystemExit(f"모르는 무늬 '{kind}' ({', '.join(KINDS + MAPS + FLASHES)})")
    return fn(size, seed)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("kind")
    ap.add_argument("--out", required=True)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--seed", type=int, default=1)
    o = ap.parse_args()
    kinds = KINDS if o.kind == "all" else MAPS if o.kind == "ice" else FLASHES if o.kind == "flash" else (o.kind,)
    saved = []
    for k in kinds:
        path = (os.path.join(o.out, "T_Made%s.png" % k.capitalize()) if o.kind == "all"
                else os.path.join(o.out, ICE_FILES[k]) if o.kind == "ice"
                else os.path.join(o.out, FLASH_FILES[k]) if o.kind == "flash" else o.out)
        parent = os.path.dirname(os.path.abspath(path))
        if parent:
            os.makedirs(parent, exist_ok=True)
        Image.fromarray(make(k, o.size, o.seed), "RGBA").save(path)
        saved.append(path)
        print("wrote", path)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(saved)


if __name__ == "__main__":
    main()
