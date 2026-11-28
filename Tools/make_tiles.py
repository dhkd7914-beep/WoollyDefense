# -*- coding: utf-8 -*-
"""
Woolly Defense 전투 맵 타일 아트 (임시, PIL)
  - 테마 3종(Meadow · FrostHill · ShadowForest) 바닥 · 길 체크 타일, 미니언 배치 칸, 장식 소품
  - 맵 편집용 마커(스폰 · 바리케이드 · 영웅) — 게임에서는 숨김
출력: Assets/WoollyDefense/Art/Tiles/<Theme>/<Name>.png + tiles_manifest.json (피벗 · PPU)
타일 한 칸 = 160px = 1.25m (PPU 128). Unity 메뉴 WoollyDefense › 맵 › 타일 에셋 · 팔레트 갱신 이 매니페스트를 읽어 Tile 에셋을 만든다.
사용법: python Tools/make_tiles.py
"""
import os, json, math, random
from PIL import Image, ImageDraw, ImageFilter, ImageFont

PROJ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DST = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Art', 'Tiles')
FONT = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Resources', 'Fonts', 'NanumSquareRoundEB.ttf')

T = 160          # 타일 한 칸 픽셀
PPU = 128        # 160px = 1.25m
SS = 4           # 슈퍼샘플링
OUT = (43, 39, 51)
LW = 6           # 소품 외곽선 두께(px)

manifest = []


def S(v):
    return int(round(v * SS))


def canvas(w, h, fill=(0, 0, 0, 0)):
    return Image.new('RGBA', (w * SS, h * SS), fill)


def save(im, theme, name, w, h, pivot=(0.5, 0.5), kind='deco'):
    im = im.resize((w, h), Image.LANCZOS)
    path = os.path.join(DST, theme, name + '.png')
    os.makedirs(os.path.dirname(path), exist_ok=True)
    im.save(path)
    manifest.append({'theme': theme, 'name': name, 'file': f'{theme}/{name}.png', 'pivot': [round(pivot[0], 4), round(pivot[1], 4)],
                     'ppu': PPU, 'kind': kind, 'w': w, 'h': h})


def ellipse(d, cx, cy, rx, ry, fill, outline=OUT, width=LW):
    if outline and width:
        d.ellipse([S(cx - rx - width / 2), S(cy - ry - width / 2), S(cx + rx + width / 2), S(cy + ry + width / 2)], fill=outline)
    d.ellipse([S(cx - rx), S(cy - ry), S(cx + rx), S(cy + ry)], fill=fill)


def rrect(d, x0, y0, x1, y1, r, fill, outline=OUT, width=LW):
    if outline and width:
        d.rounded_rectangle([S(x0 - width / 2), S(y0 - width / 2), S(x1 + width / 2), S(y1 + width / 2)], radius=S(r + width / 2), fill=outline)
    d.rounded_rectangle([S(x0), S(y0), S(x1), S(y1)], radius=S(r), fill=fill)


def poly(d, pts, fill, outline=OUT, width=LW):
    p = [(S(x), S(y)) for x, y in pts]
    if outline and width:
        d.line(p + [p[0]], fill=outline, width=S(width), joint='curve')
    d.polygon(p, fill=fill)
    if outline and width:
        d.line(p + [p[0]], fill=outline, width=S(width * 0.5), joint='curve')


def shade(c, k):
    return tuple(max(0, min(255, int(v * k))) for v in c[:3])


THEMES = {
    'Meadow': dict(
        g=((131, 184, 106), (128, 181, 103)), gd=(106, 172, 80), gf=[(255, 255, 255), (255, 216, 92), (255, 160, 178)],
        p=((231, 199, 145), (228, 196, 142)), pd=(214, 194, 146),
        slot=(232, 226, 210), slot_lip=(176, 164, 140),
        leaf=((96, 178, 98), (70, 146, 82)), trunk=(146, 100, 64), rock=(200, 196, 190), bush=(100, 182, 96),
        snow=False, dark=False),
    'FrostHill': dict(
        g=((222, 236, 243), (219, 233, 241)), gd=(196, 214, 236), gf=[(170, 220, 255), (210, 236, 255), (255, 255, 255)],
        p=((203, 186, 158), (200, 183, 155)), pd=(172, 156, 134),
        slot=(214, 226, 238), slot_lip=(148, 168, 194),
        leaf=((70, 136, 132), (52, 110, 110)), trunk=(128, 96, 76), rock=(178, 198, 222), bush=(232, 240, 250),
        snow=True, dark=False),
    'ShadowForest': dict(
        g=((70, 106, 99), (67, 103, 96)), gd=(46, 80, 78), gf=[(190, 255, 220), (150, 220, 255), (220, 170, 255)],
        p=((154, 175, 148), (151, 172, 145)), pd=(122, 158, 138),
        slot=(196, 208, 214), slot_lip=(112, 128, 140),
        leaf=((84, 70, 128), (62, 52, 102)), trunk=(84, 66, 92), rock=(116, 126, 138), bush=(80, 122, 110),
        snow=False, dark=True),
}


# ---------------------------------------------------------------- 바닥 · 길

def ground_tile(theme, t, name, base, detail, flowers, seed):
    rnd = random.Random(seed)
    im = canvas(T, T, base + (255,))
    d = ImageDraw.Draw(im)
    for _ in range(2):
        x, y = rnd.uniform(14, T - 14), rnd.uniform(18, T - 10)
        if t['snow']:
            r = rnd.uniform(3, 6)
            d.ellipse([S(x - r), S(y - r * 0.5), S(x + r), S(y + r * 0.5)], fill=detail + (255,))
        else:
            for k in (-4, 0, 4):
                d.line([(S(x + k), S(y)), (S(x + k * 1.4), S(y - 9 + abs(k)))], fill=detail + (255,), width=S(2.6))
    for _ in range(flowers):
        x, y = rnd.uniform(20, T - 20), rnd.uniform(20, T - 20)
        c = rnd.choice(t['gf'])
        if t['dark']:
            ellipse(d, x, y, 3, 2, shade(c, 0.66), outline=None)
        elif t['snow']:
            d.line([(S(x - 6), S(y)), (S(x + 6), S(y))], fill=c + (255,), width=S(2))
            d.line([(S(x), S(y - 6)), (S(x), S(y + 6))], fill=c + (255,), width=S(2))
        else:
            for a in range(5):
                ang = a * 72 * math.pi / 180
                ox, oy = math.cos(ang) * 4.2, math.sin(ang) * 4.2
                d.ellipse([S(x + ox - 3.4), S(y + oy - 3.4), S(x + ox + 3.4), S(y + oy + 3.4)], fill=c + (255,))
            d.ellipse([S(x - 2.4), S(y - 2.4), S(x + 2.4), S(y + 2.4)], fill=(255, 200, 70, 255))
    save(im, theme, name, T, T, kind='ground')


def path_tile(theme, t, name, base, detail, pebbles, seed):
    rnd = random.Random(seed)
    im = canvas(T, T, base + (255,))
    d = ImageDraw.Draw(im)
    for _ in range(pebbles):
        x, y = rnd.uniform(16, T - 16), rnd.uniform(16, T - 16)
        r = rnd.uniform(3, 6.5)
        d.ellipse([S(x - r), S(y - r * 0.7), S(x + r), S(y + r * 0.7)], fill=detail + (255,))
    save(im, theme, name, T, T, kind='path')


def slot_tile(theme, t):
    im = canvas(T, T)
    d = ImageDraw.Draw(im)
    # Low stepping stones leave open ground visible between adjacent slots.
    lip = t['slot_lip']
    face = tuple(round(a * 0.52 + b * 0.48) for a, b in zip(t['slot'], t['g'][0]))
    edge = shade(lip, 0.62)
    rim = [(18, 70), (43, 54), (113, 52), (140, 66), (144, 91),
           (122, 107), (49, 111), (17, 96)]
    poly(d, [(x, y + 5) for x, y in rim], lip, outline=edge, width=4)
    poly(d, rim, face, outline=edge, width=4)
    d.line([(S(37), S(73)), (S(49), S(65)), (S(66), S(64))],
           fill=shade(face, 1.10), width=S(3))
    save(im, theme, 'Slot', T, T, kind='slot')


# ---------------------------------------------------------------- 소품 (피벗 = 땅 닿는 점)

def prop(theme, name, w, h, ground_y, draw, shadow=None, drop=0):
    """drop: 땅 닿는 점을 칸 가운데보다 drop px 아래로 내린다 (늑대 굴처럼 칸 아래 경계에 붙는 소품)."""
    im = canvas(w, h)
    d = ImageDraw.Draw(im)
    if shadow:
        sw, sh = shadow
        sh_im = canvas(w, h)
        sd = ImageDraw.Draw(sh_im)
        sd.ellipse([S(w / 2 - sw), S(ground_y - sh), S(w / 2 + sw), S(ground_y + sh)], fill=(0, 0, 0, 70))
        im.alpha_composite(sh_im.filter(ImageFilter.GaussianBlur(S(2.5))))
        d = ImageDraw.Draw(im)
    draw(d, w, h, ground_y)
    save(im, theme, name, w, h, pivot=(0.5, (h - ground_y + drop) / h))


def round_tree(t, snow=False):
    def f(d, w, h, gy):
        cx = w / 2
        rrect(d, cx - 11, gy - 58, cx + 11, gy + 2, 5, t['trunk'])
        l0, l1 = t['leaf']
        for ox, oy, r, c in ((-34, -92, 42, l1), (34, -92, 42, l1), (0, -128, 52, l0), (-22, -100, 40, l0), (24, -104, 38, l0)):
            ellipse(d, cx + ox, gy + oy, r, r * 0.92, c)
        # 겹친 외곽선 정리용 안쪽 덧칠
        for ox, oy, r, c in ((-34, -92, 38, l1), (34, -92, 38, l1), (0, -128, 48, l0), (-22, -100, 36, l0), (24, -104, 34, l0)):
            ellipse(d, cx + ox, gy + oy, r, r * 0.92, c, outline=None, width=0)
        ellipse(d, cx - 18, gy - 146, 14, 9, shade(l0, 1.18), outline=None, width=0)
        if snow:
            ellipse(d, cx, gy - 160, 34, 14, (250, 252, 255), outline=None, width=0)
    return f


def pine_tree(t, snow=False):
    def f(d, w, h, gy):
        cx = w / 2
        rrect(d, cx - 10, gy - 40, cx + 10, gy + 2, 4, t['trunk'])
        l0, l1 = t['leaf']
        tiers = [(62, 150, 40, l1), (52, 196, 88, l0), (38, 236, 132, l1)]
        for i, (hw, top, bot, c) in enumerate(tiers):
            poly(d, [(cx, gy - top), (cx + hw, gy - bot), (cx - hw, gy - bot)], c)
            if snow:
                k = 0.42
                poly(d, [(cx, gy - top), (cx + hw * k, gy - top + (top - bot) * k), (cx - hw * k, gy - top + (top - bot) * k)],
                     (250, 252, 255), outline=None, width=0)
    return f


def dark_tree(t):
    def f(d, w, h, gy):
        cx = w / 2
        poly(d, [(cx - 16, gy + 2), (cx - 9, gy - 90), (cx - 30, gy - 130), (cx - 20, gy - 136), (cx, gy - 104), (cx + 14, gy - 150),
                 (cx + 26, gy - 144), (cx + 10, gy - 92), (cx + 16, gy + 2)], t['trunk'])
        for ox, oy, r in ((-30, -146, 30), (24, -160, 34), (0, -176, 26)):
            ellipse(d, cx + ox, gy + oy, r, r * 0.8, t['leaf'][0])
        for ox, oy in ((-22, -150), (30, -164), (6, -180)):
            ellipse(d, cx + ox, gy + oy, 4, 4, (200, 255, 230), outline=None, width=0)
    return f


def bush(t):
    def f(d, w, h, gy):
        cx = w / 2
        c = t['bush']
        for ox, oy, r in ((-36, -30, 30), (36, -30, 30), (0, -50, 38)):
            ellipse(d, cx + ox, gy + oy, r, r * 0.86, c)
        for ox, oy, r in ((-36, -30, 26), (36, -30, 26), (0, -50, 34)):
            ellipse(d, cx + ox, gy + oy, r, r * 0.86, c, outline=None, width=0)
        if not t['snow']:
            for ox, oy in ((-10, -60), (20, -42), (-34, -34)):
                ellipse(d, cx + ox, gy + oy, 5, 5, (255, 120, 120) if not t['dark'] else (200, 140, 255), outline=None, width=0)
        else:
            ellipse(d, cx - 8, gy - 70, 16, 6, (255, 255, 255), outline=None, width=0)
    return f


def rock(t, ice=False):
    def f(d, w, h, gy):
        cx = w / 2
        c = t['rock']
        if ice:
            poly(d, [(cx - 50, gy), (cx - 34, gy - 56), (cx - 6, gy - 88), (cx + 20, gy - 60), (cx + 46, gy - 70), (cx + 54, gy)], c)
            poly(d, [(cx - 6, gy - 80), (cx + 8, gy - 54), (cx - 18, gy - 30)], (236, 248, 255), outline=None, width=0)
        else:
            ellipse(d, cx, gy - 34, 54, 36, c)
            ellipse(d, cx - 14, gy - 48, 20, 10, shade(c, 1.12), outline=None, width=0)
            if t['dark']:
                ellipse(d, cx + 10, gy - 62, 26, 9, (96, 156, 110), outline=None, width=0)
    return f


def stump(t):
    def f(d, w, h, gy):
        cx = w / 2
        rrect(d, cx - 34, gy - 46, cx + 34, gy, 8, t['trunk'])
        ellipse(d, cx, gy - 46, 34, 13, shade(t['trunk'], 1.35))
        ellipse(d, cx, gy - 46, 18, 6, shade(t['trunk'], 1.15), outline=None, width=0)
    return f


def mushrooms(t):
    def f(d, w, h, gy):
        cx = w / 2
        for ox, s, c in ((-28, 0.8, (110, 170, 250)), (22, 1.0, (180, 110, 230)), (-2, 0.62, (120, 230, 190))):
            x = cx + ox
            rrect(d, x - 8 * s, gy - 56 * s, x + 8 * s, gy, 4, (226, 220, 236))
            ellipse(d, x, gy - 58 * s, 34 * s, 22 * s, c)
            for k in (-12, 6, 16):
                ellipse(d, x + k * s, gy - 64 * s, 4.5 * s, 4.5 * s, (255, 255, 255), outline=None, width=0)
    return f


def log_pile(t):
    def f(d, w, h, gy):
        cx = w / 2
        for ox, oy in ((-26, -18), (26, -18), (0, -48)):
            rrect(d, cx + ox - 44, gy + oy - 16, cx + ox + 44, gy + oy + 16, 14, t['trunk'])
            ellipse(d, cx + ox + 40, gy + oy, 13, 16, shade(t['trunk'], 1.35))
    return f


def den(t):
    def f(d, w, h, gy):
        cx = w / 2
        c = shade(t['rock'], 0.86)
        # 바위 언덕 + 동굴 입구
        ellipse(d, cx - 96, gy - 60, 74, 64, c)
        ellipse(d, cx + 96, gy - 60, 74, 64, c)
        ellipse(d, cx, gy - 110, 116, 96, c)
        for ox, oy, r in ((-96, -60, 70), (96, -60, 70), (0, -110, 112)):
            ellipse(d, cx + ox, gy + oy, r, r * 0.86, c, outline=None, width=0)
        ellipse(d, cx - 40, gy - 168, 34, 14, shade(c, 1.12), outline=None, width=0)
        poly(d, [(cx - 66, gy), (cx - 58, gy - 74), (cx - 30, gy - 114), (cx + 30, gy - 114), (cx + 58, gy - 74), (cx + 66, gy)], (34, 28, 44))
        # 늑대 눈
        for ox in (-20, 20):
            ellipse(d, cx + ox, gy - 66, 7, 5, (255, 210, 80), outline=None, width=0)
        if t['snow']:
            ellipse(d, cx, gy - 196, 70, 18, (250, 252, 255), outline=None, width=0)
            ellipse(d, cx - 100, gy - 116, 40, 12, (250, 252, 255), outline=None, width=0)
        # 발자국 흙
        ellipse(d, cx, gy + 4, 60, 10, shade(t['p'][0], 0.86), outline=None, width=0)
    return f


def plaza(t):
    def f(d, w, h, gy):
        cx = w / 2
        ellipse(d, cx, gy + 6, 150, 62, (0, 0, 0, 50), outline=None, width=0)
        ellipse(d, cx, gy, 146, 58, shade(t['slot'], 1.0), outline=shade(t['slot_lip'], 0.8), width=7)
        ellipse(d, cx, gy - 3, 104, 40, shade(t['slot'], 1.05), outline=shade(t['slot'], 0.86), width=4)
        for a in range(8):
            ang = a * math.pi / 4
            x, y = cx + math.cos(ang) * 126, gy + math.sin(ang) * 49
            ellipse(d, x, y, 7, 4, shade(t['slot'], 0.85), outline=None, width=0)
    return f


def fence_seg(t):
    def f(d, w, h, gy):
        wood = (196, 128, 70) if not t['dark'] else (138, 104, 92)
        rrect(d, 0, gy - 58, w, gy - 46, 3, wood, width=5)
        rrect(d, 0, gy - 30, w, gy - 19, 3, wood, width=5)
        for x in (36, w - 36):
            poly(d, [(x - 13, gy), (x - 13, gy - 72), (x, gy - 86), (x + 13, gy - 72), (x + 13, gy)], shade(wood, 1.1), width=5)
        if t['snow']:
            rrect(d, 0, gy - 64, w, gy - 56, 3, (250, 252, 255), outline=None, width=0)
    return f


def flowers_overlay(theme, t, seed):
    rnd = random.Random(seed)
    im = canvas(T, T)
    d = ImageDraw.Draw(im)
    for _ in range(9):
        x, y = rnd.uniform(18, T - 18), rnd.uniform(18, T - 18)
        c = rnd.choice(t['gf'])
        if t['snow']:
            poly(d, [(x, y - 12), (x + 5, y), (x, y + 12), (x - 5, y)], c, outline=(120, 160, 200), width=2)
        elif t['dark']:
            for r, a in ((9, 60), (4, 255)):
                d.ellipse([S(x - r), S(y - r), S(x + r), S(y + r)], fill=c + (a,))
        else:
            d.line([(S(x), S(y)), (S(x), S(y + 10))], fill=(70, 140, 70, 255), width=S(2.5))
            for a in range(5):
                ang = a * 72 * math.pi / 180
                ox, oy = math.cos(ang) * 5, math.sin(ang) * 5
                d.ellipse([S(x + ox - 4), S(y + oy - 4), S(x + ox + 4), S(y + oy + 4)], fill=c + (255,))
            d.ellipse([S(x - 3), S(y - 3), S(x + 3), S(y + 3)], fill=(255, 196, 60, 255))
    save(im, theme, 'Flowers', T, T)


def path_edges(theme, t):
    # Bits represent open path connections facing N, E, S and W.
    size = 40
    sheet = Image.new('RGBA', (size * 4, size * 8))
    for variant in range(2):
        for mask in range(16):
            rnd = random.Random(73 + variant * 19 + mask)
            base = t['p'][variant]
            tile = Image.new('RGBA', (size, size))
            pixels = tile.load()
            for y in range(size):
                for x in range(size):
                    margins = ((y, x), (39 - x, y), (39 - y, x), (x, y))
                    edge = min((distance - (2, 3, 2, 4, 3, 2, 3, 2)[along // 5]
                                for bit, (distance, along) in enumerate(margins)
                                if not mask & (1 << bit)), default=40)
                    if edge < 0:
                        continue
                    tone = 0.86 if edge == 0 else 0.94 if edge == 1 else 1.0
                    pixels[x, y] = shade(base, tone) + (255,)
            draw = ImageDraw.Draw(tile)
            for _ in range(7):
                x, y = rnd.randrange(6, 33), rnd.randrange(6, 33)
                draw.line((x, y, x + rnd.randrange(1, 4), y), fill=shade(base, 0.96))
            if mask in (3, 6, 12, 9):
                # Paired hoofprints cross only the inside of each turn.
                marks = Image.new('RGBA', (size, size))
                pen = ImageDraw.Draw(marks)
                for x, y in [(18, 11), (22, 18), (28, 20)]:
                    pen.line((x, y, x + 1, y + 2), fill=shade(base, 0.80))
                    pen.line((x + 3, y, x + 3, y + 1), fill=shade(base, 0.84))
                tile.alpha_composite(marks.rotate(-90 * (3, 6, 12, 9).index(mask)))
            sheet.paste(tile, ((mask % 4) * size, (variant * 4 + mask // 4) * size))
    sheet.save(os.path.join(DST, theme, 'PathEdges.png'))


def theme_tiles(theme, t):
    path_edges(theme, t)
    seed = sum(map(ord, theme))
    for i, (nm, base) in enumerate((('Ground_A', t['g'][0]), ('Ground_B', t['g'][1]))):
        ground_tile(theme, t, nm, base, shade(base, 0.9) if t['snow'] else t['gd'], 0, seed + i)
        ground_tile(theme, t, nm + '2', base, shade(base, 0.9) if t['snow'] else t['gd'], 1, seed + 10 + i)
    for i, (nm, base) in enumerate((('Path_A', t['p'][0]), ('Path_B', t['p'][1]))):
        path_tile(theme, t, nm, base, t['pd'], 1, seed + 20 + i)
        path_tile(theme, t, nm + '2', base, t['pd'], 2, seed + 30 + i)
    slot_tile(theme, t)
    flowers_overlay(theme, t, seed + 40)
    if theme == 'ShadowForest':
        prop(theme, 'Tree', 200, 230, 210, dark_tree(t), shadow=(40, 10))
        prop(theme, 'Pine', 190, 270, 252, pine_tree(t), shadow=(46, 10))
        prop(theme, 'Mushroom', 150, 120, 104, mushrooms(t), shadow=(50, 8))
    elif theme == 'FrostHill':
        prop(theme, 'Tree', 200, 250, 228, round_tree(t, snow=True), shadow=(50, 11))
        prop(theme, 'Pine', 190, 270, 252, pine_tree(t, snow=True), shadow=(46, 10))
    else:
        prop(theme, 'Tree', 200, 250, 228, round_tree(t), shadow=(50, 11))
        prop(theme, 'Pine', 190, 270, 252, pine_tree(t), shadow=(46, 10))
    prop(theme, 'Bush', 170, 120, 104, bush(t), shadow=(60, 9))
    prop(theme, 'Rock', 150, 120, 104, rock(t, ice=t['snow']), shadow=(52, 9))
    prop(theme, 'Stump', 120, 90, 76, stump(t), shadow=(40, 7))
    prop(theme, 'Logs', 190, 110, 94, log_pile(t), shadow=(70, 8))
    prop(theme, 'Den', 380, 280, 250, den(t), drop=80)
    prop(theme, 'Plaza', 320, 150, 75, plaza(t))
    prop(theme, 'Fence', 160, 100, 92, fence_seg(t))


def markers():
    font = ImageFont.truetype(FONT, S(64)) if os.path.exists(FONT) else ImageFont.load_default()
    for name, c, letter in (('Mark_Spawn', (230, 70, 70), 'S'), ('Mark_Barricade', (240, 150, 40), 'B'), ('Mark_Hero', (60, 130, 240), 'H')):
        im = canvas(T, T)
        d = ImageDraw.Draw(im)
        rrect(d, 10, 10, T - 10, T - 10, 18, c + (90,), outline=c + (255,), width=8)
        d.text((S(T / 2), S(T / 2)), letter, font=font, fill=(255, 255, 255, 255), anchor='mm', stroke_width=S(3), stroke_fill=c + (255,))
        save(im, 'Common', name, T, T, kind='marker')


if __name__ == '__main__':
    for th, t in THEMES.items():
        theme_tiles(th, t)
    markers()
    with open(os.path.join(DST, 'tiles_manifest.json'), 'w', encoding='utf-8') as f:
        json.dump({'cell': 1.25, 'ppu': PPU, 'tiles': manifest}, f, ensure_ascii=False, indent=1)
    print('tiles ok', len(manifest))
