# 번개·균열 그림 셋(번개 내려찍기 주문, 12-09).
# T_Bolt_1x4.png      512×512: 512×128 번개 줄기 네 장을 세로로 쌓은 그림판. 왼쪽→오른쪽으로 가는 줄기 + 곁가지.
#                     심은 흰색, 둘레는 푸른 보랏빛을 그림에 구워 둔다(조립표 색은 흰빛 칸 "core"로 준다).
#                     burst align "velocity" + flipbook [1,4] + 짧은 수명 → 모양이 바뀌며 깜빡인다.
# T_BoltLong_1x4.png  1024×512: 1024×128(8:1) 긴 줄기 네 장. 하늘에서 내리치는 번개(burst align "velocity", aspect 8~10).
# T_LaserLine.png 1024×64: 양 끝이 뾰족한 긴 베기 선(화면을 가르는 일섬). T_ImpactLines.png 1024²: 검은 바탕 흰 집중선(만화 임팩트 장면).
# T_BoltRadial_2x2.png 1024×1024: 가운데에서 사방으로 뻗는 땅 번개 네 장. decal + flipbook [2,2].
# T_CrackRadial.png   1024×1024: 가운데에서 갈라져 나간 땅 균열. 흰 RGB + 알파 틀
#                     (alpha 재질에 어두운 색 = 갈라진 틈, add 재질에 빛 색 = 빛나는 틈).
# 쓰는 법: python bolts.py <내보낼 폴더> [씨앗]
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

rng = np.random.default_rng(int(sys.argv[2]) if len(sys.argv) > 2 else 7)
GLOW = np.array([0.42, 0.62, 1.0])    # 번개 둘레 빛(푸른 보랏빛)


def jag(p0, p1, rough, n=6):
    """두 점 사이를 가운데 점 흔들기로 n번 쪼개 들쭉날쭉한 줄을 만든다."""
    pts = [np.array(p0, float), np.array(p1, float)]
    for _ in range(n):
        out = [pts[0]]
        for a, b in zip(pts[:-1], pts[1:]):
            d = b - a
            L = math.hypot(*d) + 1e-9
            m = (a + b) / 2 + np.array([-d[1], d[0]]) / L * rng.normal(0, rough * L)
            out += [m, b]
        pts = out
    return pts


def taper(dr, pts, w0, w1):
    """굵기가 w0에서 w1로 줄어드는 꺾은선."""
    n = len(pts) - 1
    for i in range(n):
        w = w0 + (w1 - w0) * i / max(1, n - 1)
        dr.line([tuple(pts[i]), tuple(pts[i + 1])], fill=255, width=max(1, int(round(w))))
        r = w / 2
        dr.ellipse([pts[i][0] - r, pts[i][1] - r, pts[i][0] + r, pts[i][1] + r], fill=255)


def branch_from(pts, lo, hi, length, spread):
    i = int(rng.integers(int(len(pts) * lo), max(int(len(pts) * lo) + 1, int(len(pts) * hi))))
    a = pts[i]
    d = pts[min(i + 4, len(pts) - 1)] - pts[max(i - 4, 0)]
    ang = math.atan2(d[1], d[0]) + rng.choice([-1, 1]) * rng.uniform(*spread)
    return i, a, a + length * np.array([math.cos(ang), math.sin(ang)])


def bolt_rgba(core, glow_r, glow_k, core_soft=1.0):
    """흰 심(core 틀) + 흐린 둘레 빛 → RGBA(둘레는 GLOW 색, 심은 흰색)."""
    c = np.asarray(core.filter(ImageFilter.GaussianBlur(core_soft)), float) / 255
    g = np.asarray(core.filter(ImageFilter.GaussianBlur(glow_r)), float) / 255
    a = np.clip(c + g * glow_k, 0, 1)
    whit = np.clip(c * 1.4, 0, 1)[..., None]
    rgb = GLOW[None, None, :] * (1 - whit) + whit
    return np.dstack([rgb, a])


def to_img(arr, size):
    im = Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), "RGBA")
    return im.resize(size, Image.LANCZOS)


def bolt_frame(W=512, H=128, S=2, branches=(2, 4)):
    w, h = W * S, H * S
    core = Image.new("L", (w, h), 0)
    dr = ImageDraw.Draw(core)
    y0, y1 = h / 2 + rng.uniform(-0.12, 0.12) * h, h / 2 + rng.uniform(-0.12, 0.12) * h
    main = jag((0.03 * w, y0), (0.97 * w, y1), 0.14)
    main = [np.array([p[0], np.clip(p[1], 0.12 * h, 0.88 * h)]) for p in main]
    taper(dr, main, 5.0 * S, 2.0 * S)
    for _ in range(int(rng.integers(*branches))):
        _, a, b = branch_from(main, 0.1, 0.8, w * rng.uniform(0.12, 0.3), (0.3, 0.8))
        br = [np.array([p[0], np.clip(p[1], 0.06 * h, 0.94 * h)]) for p in jag(a, b, 0.16, 5)]
        taper(dr, br, 2.2 * S, 1.0 * S)
    return to_img(bolt_rgba(core, 7 * S, 1.3, 0.8 * S), (W, H))


def radial_frame(R=512, S=2, arms=7):
    r = R * S
    c = np.array([r / 2, r / 2])
    core = Image.new("L", (r, r), 0)
    dr = ImageDraw.Draw(core)
    base = rng.uniform(0, 2 * math.pi)
    for k in range(arms):
        ang = base + 2 * math.pi * k / arms + rng.uniform(-0.3, 0.3)
        L = r * 0.48 * rng.uniform(0.6, 1.0)
        arm = jag(c, c + L * np.array([math.cos(ang), math.sin(ang)]), 0.13, 6)
        taper(dr, arm, 6.0 * S, 1.5 * S)
        for _ in range(int(rng.integers(1, 3))):
            _, a, b = branch_from(arm, 0.25, 0.8, L * rng.uniform(0.2, 0.4), (0.35, 0.9))
            taper(dr, jag(a, b, 0.16, 5), 2.5 * S, 1.0 * S)
    rgba = bolt_rgba(core, 9 * S, 1.2, 0.8 * S)
    # 가장자리로 갈수록 흐려 네모 테두리가 보이지 않게
    yy, xx = np.mgrid[0:r, 0:r]
    fall = np.clip(1.0 - (np.hypot(xx - r / 2, yy - r / 2) / (r * 0.5)) ** 3, 0, 1)
    rgba[..., 3] *= fall
    return to_img(rgba, (R, R))


def crack(R=1024, S=2, arms=9):
    r = R * S
    c = np.array([r / 2, r / 2])
    m = Image.new("L", (r, r), 0)
    dr = ImageDraw.Draw(m)
    # 가운데 움푹 팬 자리(들쭉날쭉한 원)
    ring = [c + r * 0.07 * rng.uniform(0.7, 1.2) * np.array([math.cos(t), math.sin(t)]) for t in np.linspace(0, 2 * math.pi, 18, endpoint=False)]
    dr.polygon([tuple(p) for p in ring], fill=255)
    base = rng.uniform(0, 2 * math.pi)
    ends = []
    for k in range(arms):
        ang = base + 2 * math.pi * k / arms + rng.uniform(-0.25, 0.25)
        L = r * 0.47 * rng.uniform(0.55, 1.0)
        arm = jag(c, c + L * np.array([math.cos(ang), math.sin(ang)]), 0.09, 7)
        taper(dr, arm, 28.0 * S, 2.5 * S)
        ends.append(arm)
        for _ in range(int(rng.integers(1, 4))):
            _, a, b = branch_from(arm, 0.2, 0.85, L * rng.uniform(0.15, 0.35), (0.4, 1.0))
            taper(dr, jag(a, b, 0.12, 5), 9.0 * S, 1.5 * S)
    # 이웃 팔 사이를 잇는 짧은 금(동심원처럼 깨진 조각)
    for k in range(arms):
        A, B = ends[k], ends[(k + 1) % arms]
        t = rng.uniform(0.3, 0.6)
        a, b = A[int(len(A) * t)], B[int(len(B) * t)]
        if rng.random() < 0.7:
            taper(dr, jag(a, b, 0.12, 5), 6.0 * S, 2.0 * S)
    a = np.asarray(m.filter(ImageFilter.GaussianBlur(0.8 * S)), float) / 255
    rgba = np.dstack([np.ones_like(a), np.ones_like(a), np.ones_like(a), a])
    return to_img(rgba, (R, R))


def laser_line(W=1024, H=64):
    """긴 베기 선(1024×64): 가운데 가는 흰 심 + 부드러운 빛, 양 끝이 뾰족하다. burst align "velocity" + aspect 40~80."""
    x = np.linspace(-1, 1, W)[None, :]; y = np.linspace(-1, 1, H)[:, None]
    taper_x = np.clip(1 - np.abs(x) ** 3, 0, 1)
    core = np.exp(-(y / (0.06 * taper_x + 1e-4)) ** 2) * taper_x
    glow = np.exp(-(y / 0.45) ** 2) * taper_x ** 1.5 * 0.45
    a = np.clip(core + glow, 0, 1)
    rgb = np.clip(0.55 + 0.45 * core / (a + 1e-6), 0, 1)
    out = np.dstack([rgb, rgb, rgb, a])
    return Image.fromarray((out * 255).astype(np.uint8), "RGBA")


def impact_lines(R=1024, n=110):
    """만화 임팩트 장면(1024²): 검은 바탕에 가장자리에서 가운데로 꽂히는 흰 집중선, 가운데는 비었다. alpha 재질로 2~3장만."""
    S = 2; W = R * S
    img = Image.new("RGB", (W, W), (0, 0, 0)); d = ImageDraw.Draw(img)
    c = W / 2
    for _ in range(n):
        ang = rng.uniform(0, 2 * np.pi); w = rng.uniform(0.004, 0.022)
        r0 = rng.uniform(0.09, 0.34) * W; r1 = W * 0.75
        p = lambda r, da: (c + r * np.cos(ang + da), c + r * np.sin(ang + da))
        d.polygon([p(r0, 0), p(r1, -w), p(r1, w)], fill=(255, 255, 255))
    return img.resize((R, R), Image.LANCZOS).convert("RGBA")


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    sheet = Image.new("RGBA", (512, 512))
    for i in range(4):
        sheet.paste(bolt_frame(), (0, 128 * i))
    p_bolt = os.path.join(out, "T_Bolt_1x4.png")
    sheet.save(p_bolt)
    rad = Image.new("RGBA", (1024, 1024))
    for i in range(4):
        rad.paste(radial_frame(), (512 * (i % 2), 512 * (i // 2)))
    p_rad = os.path.join(out, "T_BoltRadial_2x2.png")
    rad.save(p_rad)
    p_crack = os.path.join(out, "T_CrackRadial.png")
    crack().save(p_crack)
    long = Image.new("RGBA", (1024, 512))
    for i in range(4):
        long.paste(bolt_frame(1024, 128, 2, (4, 7)), (0, 128 * i))
    p_long = os.path.join(out, "T_BoltLong_1x4.png")
    long.save(p_long)
    p_laser = os.path.join(out, "T_LaserLine.png")
    laser_line().save(p_laser)
    p_imp = os.path.join(out, "T_ImpactLines.png")
    impact_lines().save(p_imp)
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets"))
    from auto_note import note_outputs
    note_outputs(p_bolt, p_rad, p_crack, p_long, p_laser, p_imp)
    print("ok", out)


if __name__ == "__main__":
    main()
