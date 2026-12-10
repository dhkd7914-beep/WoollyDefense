# -*- coding: utf-8 -*-
"""Generate common UI icons and deployment markers. Combat sprites are authored PNGs."""
import os, math, shutil
from PIL import Image, ImageDraw, ImageFilter

PROJ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RES = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Resources')
FONT_DIRS = [os.path.join(os.environ.get('LOCALAPPDATA', ''), 'Microsoft', 'Windows', 'Fonts'), r'C:\Windows\Fonts']

OUT = '#372a21'   # 굵은 외곽선 색
SS = 4            # 슈퍼샘플링 배율


def mk(path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    return path


def canvas(w, h):
    return Image.new('RGBA', (w * SS, h * SS), (0, 0, 0, 0))


def finish(im, w, h, path):
    im = im.resize((w, h), Image.LANCZOS)
    im.save(mk(path))


def S(v):
    return int(round(v * SS))


def poly(d, pts, fill, outline=OUT, width=6):
    pts = [(S(x), S(y)) for x, y in pts]
    if outline and width:
        d.line(pts + [pts[0]], fill=outline, width=S(width), joint='curve')
    d.polygon(pts, fill=fill)
    if outline and width:
        d.line(pts + [pts[0]], fill=outline, width=S(width * 0.55), joint='curve')


def ellipse(d, cx, cy, rx, ry, fill, outline=OUT, width=6):
    box = [S(cx - rx), S(cy - ry), S(cx + rx), S(cy + ry)]
    if outline and width:
        d.ellipse([box[0] - S(width / 2), box[1] - S(width / 2), box[2] + S(width / 2), box[3] + S(width / 2)], fill=outline)
    d.ellipse(box, fill=fill)


def rrect(d, x0, y0, x1, y1, r, fill, outline=OUT, width=6):
    if outline and width:
        d.rounded_rectangle([S(x0 - width / 2), S(y0 - width / 2), S(x1 + width / 2), S(y1 + width / 2)], radius=S(r + width / 2), fill=outline)
    d.rounded_rectangle([S(x0), S(y0), S(x1), S(y1)], radius=S(r), fill=fill)


def fonts():
    dst = os.path.join(RES, 'Fonts')
    os.makedirs(dst, exist_ok=True)
    for name in ('NanumSquareRoundB.ttf', 'NanumSquareRoundEB.ttf'):
        for d in FONT_DIRS:
            p = os.path.join(d, name)
            if os.path.exists(p):
                shutil.copy(p, os.path.join(dst, name))
                break
        else:
            print('!! font not found:', name)
    print('fonts ok')


def slot_plate():
    for name, plus in (('SlotEmpty', True), ('SlotPlate', False)):
        im = canvas(160, 120)
        d = ImageDraw.Draw(im)
        rrect(d, 38, 18, 122, 105, 8, (126, 105, 72), width=3)
        rrect(d, 38, 13, 122, 98, 8, (208, 192, 152), width=3)
        rrect(d, 43, 18, 117, 93, 6, (227, 212, 177), outline=None)
        if plus:
            d.line([(S(71), S(56)), (S(89), S(56))], fill=OUT, width=S(4))
            d.line([(S(80), S(47)), (S(80), S(65))], fill=OUT, width=S(4))
        finish(im, 160, 120, os.path.join(RES, 'Sprites', 'Battle', name + '.png'))
    ring = canvas(111, 111)
    d = ImageDraw.Draw(ring)
    for inset, color, width in ((3, (117, 76, 40, 135), 6), (4, (255, 240, 181, 255), 3)):
        d.rounded_rectangle((S(inset), S(inset), S(110-inset), S(110-inset)),
                            radius=S(9), outline=color, width=S(width))
    finish(ring, 111, 111, os.path.join(RES, 'Sprites', 'FX', 'SlotSelect.png'))
    im = canvas(128, 48)
    d = ImageDraw.Draw(im)
    ellipse(d, 64, 24, 60, 20, (57, 41, 26, 72), outline=None)
    finish(im.filter(ImageFilter.GaussianBlur(S(1))), 128, 48, os.path.join(RES, 'Sprites', 'Battle', 'Shadow.png'))


# ---------------------------------------------------------------- icons (128px)
def icon(name, draw_fn, size=128):
    path = os.path.join(RES, 'Sprites', 'UI', 'Icon_' + name + '.png')
    # Preserve authored icons when generating placeholder art.
    if os.path.exists(path):
        return
    im = canvas(size, size)
    d = ImageDraw.Draw(im)
    draw_fn(d, size)
    finish(im, size, size, path)


def star_pts(cx, cy, r0, r1, n=5, rot=-90):
    pts = []
    for i in range(n * 2):
        r = r0 if i % 2 == 0 else r1
        a = math.radians(rot + i * 180 / n)
        pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def i_heart(d, s):
    ellipse(d, 44, 48, 24, 24, (232, 72, 85), width=8)
    ellipse(d, 84, 48, 24, 24, (232, 72, 85), width=8)
    poly(d, [(22, 58), (106, 58), (64, 108)], (232, 72, 85), width=8)
    d.ellipse([S(28), S(34), S(100), S(80)], fill=(232, 72, 85))
    ellipse(d, 42, 44, 7, 7, (255, 170, 170), outline=None)


def i_coin(d, s):
    ellipse(d, 64, 64, 50, 50, (230, 169, 58), width=8)
    ellipse(d, 64, 64, 34, 34, (255, 207, 88), outline=(214, 154, 40), width=5)
    ellipse(d, 52, 50, 9, 9, (255, 240, 180), outline=None)


def i_sword(d, s):
    poly(d, [(92, 14), (112, 14), (112, 34), (52, 94), (34, 76)], (220, 228, 236), width=8)
    poly(d, [(26, 66), (36, 56), (72, 92), (62, 102)], (160, 110, 60), width=7)
    poly(d, [(16, 100), (30, 86), (42, 98), (28, 112)], (120, 80, 48), width=7)


def i_gem(d, s):
    poly(d, [(34, 22), (94, 22), (116, 50), (64, 110), (12, 50)], (176, 96, 230), width=8)
    poly(d, [(34, 22), (94, 22), (82, 50), (46, 50)], (206, 150, 250), outline=None, width=0)
    poly(d, [(46, 50), (82, 50), (64, 104)], (150, 72, 210), outline=None, width=0)


def i_bolt(d, s):
    poly(d, [(72, 8), (26, 72), (58, 72), (48, 120), (102, 52), (68, 52), (84, 8)], (74, 163, 255), width=8)


def i_skull(d, s):
    ellipse(d, 64, 56, 44, 40, (240, 240, 244), width=8)
    rrect(d, 40, 76, 88, 108, 8, (240, 240, 244), width=8)
    d.ellipse([S(30), S(40), S(60), S(70)], fill=OUT)
    d.ellipse([S(68), S(40), S(98), S(70)], fill=OUT)
    poly(d, [(64, 72), (56, 86), (72, 86)], OUT, outline=None, width=0)


def i_star(d, s):
    poly(d, star_pts(64, 68, 56, 24), (255, 205, 60), width=8)
    poly(d, star_pts(64, 68, 30, 13), (255, 230, 130), outline=None, width=0)


def i_gear(d, s):
    pts = []
    for i in range(16):
        r = 56 if i % 2 == 0 else 42
        a = math.radians(i * 22.5)
        pts.append((64 + r * math.cos(a), 64 + r * math.sin(a)))
    poly(d, pts, (236, 240, 246), width=8)
    ellipse(d, 64, 64, 16, 16, (90, 100, 130), width=6)


def i_lock(d, s):
    d.arc([S(34), S(14), S(94), S(80)], 180, 360, fill=OUT, width=S(16))
    d.arc([S(34), S(14), S(94), S(80)], 180, 360, fill=(200, 204, 214), width=S(8))
    rrect(d, 22, 54, 106, 116, 12, (246, 196, 72), width=8)
    ellipse(d, 64, 80, 9, 9, OUT, outline=None)
    rrect(d, 60, 82, 68, 100, 2, OUT, outline=None, width=0)


def i_chest(d, s):
    rrect(d, 14, 54, 114, 112, 8, (190, 120, 66), width=8)
    rrect(d, 14, 24, 114, 60, 20, (214, 140, 76), width=8)
    rrect(d, 54, 46, 74, 74, 4, (250, 206, 80), width=6)
    d.line([(S(14), S(84)), (S(114), S(84))], fill=OUT, width=S(5))


def i_plus(d, s):
    rrect(d, 50, 16, 78, 112, 8, (255, 255, 255), width=8)
    rrect(d, 16, 50, 112, 78, 8, (255, 255, 255), width=8)
    d.rounded_rectangle([S(50), S(16), S(78), S(112)], radius=S(8), fill=(255, 255, 255))


def i_shop(d, s):
    rrect(d, 20, 56, 108, 112, 6, (238, 222, 196), width=8)
    rrect(d, 46, 74, 82, 112, 4, (176, 112, 70), width=6)
    poly(d, [(10, 56), (118, 56), (104, 18), (24, 18)], (232, 90, 80), width=8)
    for x in (38, 64, 90):
        d.line([(S(x), S(20)), (S(x - 4 if x < 64 else x + 4 if x > 64 else x), S(55))], fill=(255, 240, 230), width=S(6))


def i_battle(d, s):
    for flip in (1, -1):
        def X(x):
            return 64 + (x - 64) * flip
        poly(d, [(X(100), 12), (X(116), 12), (X(116), 28), (X(48), 96), (X(32), 80)], (226, 232, 240), width=7)
        poly(d, [(X(26), 70), (X(36), 60), (X(68), 92), (X(58), 102)], (160, 110, 60), width=6)


def i_scroll(d, s):
    rrect(d, 24, 22, 104, 106, 10, (244, 230, 196), width=8)
    ellipse(d, 24, 30, 12, 12, (214, 190, 150), width=6)
    ellipse(d, 104, 98, 12, 12, (214, 190, 150), width=6)
    for y in (48, 64, 80):
        d.line([(S(40), S(y)), (S(88), S(y))], fill=(170, 140, 100), width=S(5))


def i_key(d, s):
    ellipse(d, 40, 44, 26, 26, (250, 200, 70), width=8)
    ellipse(d, 40, 44, 9, 9, OUT, outline=None)
    poly(d, [(56, 58), (66, 48), (114, 96), (104, 106)], (250, 200, 70), width=8)
    poly(d, [(88, 80), (98, 70), (108, 80), (98, 90)], (250, 200, 70), width=6)


def i_card(d, s):
    rrect(d, 28, 12, 100, 116, 10, (110, 200, 110), width=8)
    rrect(d, 38, 24, 90, 76, 6, (236, 250, 230), width=5)
    poly(d, star_pts(64, 94, 13, 6), (255, 230, 120), width=4)


def i_play(d, s):
    ellipse(d, 64, 64, 52, 52, (60, 64, 80), width=8)
    poly(d, [(50, 36), (50, 92), (94, 64)], (255, 255, 255), width=0, outline=None)


def i_refresh(d, s):
    d.arc([S(20), S(20), S(108), S(108)], 30, 300, fill=OUT, width=S(22))
    d.arc([S(20), S(20), S(108), S(108)], 30, 300, fill=(255, 255, 255), width=S(12))
    poly(d, [(96, 20), (118, 58), (78, 54)], (255, 255, 255), width=6)


def i_check(d, s):
    d.line([(S(22), S(66)), (S(52), S(96)), (S(108), S(30))], fill=OUT, width=S(28), joint='curve')
    d.line([(S(22), S(66)), (S(52), S(96)), (S(108), S(30))], fill=(120, 220, 120), width=S(16), joint='curve')


def i_close(d, s):
    for a, b in (((26, 26), (102, 102)), ((102, 26), (26, 102))):
        d.line([(S(a[0]), S(a[1])), (S(b[0]), S(b[1]))], fill=OUT, width=S(28))
    for a, b in (((26, 26), (102, 102)), ((102, 26), (26, 102))):
        d.line([(S(a[0]), S(a[1])), (S(b[0]), S(b[1]))], fill=(255, 255, 255), width=S(14))


def i_shield(d, s):
    poly(d, [(64, 10), (112, 26), (106, 76), (64, 118), (22, 76), (16, 26)], (90, 140, 220), width=8)
    poly(d, [(64, 24), (98, 36), (94, 72), (64, 102)], (130, 180, 245), outline=None, width=0)


def i_hammer(d, s):
    poly(d, [(56, 50), (70, 40), (114, 104), (100, 114)], (170, 116, 66), width=7)
    rrect(d, 14, 18, 84, 56, 8, (190, 196, 210), width=8)


def i_clover(d, s):
    for ox, oy in ((-22, -20), (22, -20), (-22, 20), (22, 20)):
        ellipse(d, 64 + ox, 56 + oy, 22, 22, (90, 190, 90), width=7)
    ellipse(d, 64, 56, 14, 14, (90, 190, 90), outline=None)
    d.line([(S(64), S(70)), (S(76), S(118))], fill=OUT, width=S(10))


def i_fence(d, s):
    for x in (24, 54, 84):
        poly(d, [(x, 110), (x, 34), (x + 10, 20), (x + 20, 34), (x + 20, 110)], (214, 146, 84), width=7)
    rrect(d, 12, 50, 116, 62, 3, (196, 128, 70), width=6)
    rrect(d, 12, 84, 116, 96, 3, (196, 128, 70), width=6)


def i_hourglass(d, s):
    poly(d, [(28, 16), (100, 16), (64, 64)], (250, 220, 150), width=8)
    poly(d, [(64, 64), (100, 112), (28, 112)], (250, 220, 150), width=8)
    poly(d, [(46, 112), (82, 112), (64, 84)], (230, 180, 80), outline=None, width=0)


def i_menu(d, s):
    for y in (32, 64, 96):
        rrect(d, 18, y - 8, 110, y + 8, 8, (255, 255, 255), width=6)


def i_speed(d, s):
    poly(d, [(14, 26), (62, 64), (14, 102)], (255, 255, 255), width=7)
    poly(d, [(62, 26), (110, 64), (62, 102)], (255, 255, 255), width=7)


def i_arrow_down(d, s):
    poly(d, [(40, 10), (88, 10), (88, 60), (114, 60), (64, 116), (14, 60), (40, 60)], (240, 70, 70), width=8)


def i_wheel(d, s):
    # 행운의 돌림판 (v0.9 로비 버튼) — 8칸 원판 + 가운데 축 + 위 바늘
    cx, cy, r = 64, 70, 50
    cols = [(246, 214, 120), (226, 104, 88), (250, 238, 210), (112, 168, 212)]
    box = [S(cx - r), S(cy - r), S(cx + r), S(cy + r)]
    for i in range(8):
        a0 = -90 - 22.5 + i * 45
        d.pieslice(box, a0, a0 + 45, fill=cols[i % 4], outline=OUT, width=S(3))
    d.ellipse(box, outline=OUT, width=S(7))
    ellipse(d, cx, cy, 11, 11, (250, 220, 120), width=6)
    poly(d, [(48, 6), (80, 6), (64, 32)], (226, 74, 66), width=6)


def i_wheel_pin(d, s):
    # 돌림판 바늘 (아래를 가리킴)
    poly(d, [(24, 14), (104, 14), (64, 118)], (226, 74, 66), width=8)
    ellipse(d, 64, 40, 14, 14, (255, 236, 200), width=6)


def icons():
    for n, f in [('Heart', i_heart), ('Coin', i_coin), ('Sword', i_sword), ('Gem', i_gem), ('Bolt', i_bolt),
                 ('Skull', i_skull), ('Star', i_star), ('Gear', i_gear), ('Lock', i_lock), ('Chest', i_chest),
                 ('Plus', i_plus), ('Shop', i_shop), ('Battle', i_battle), ('Scroll', i_scroll), ('Key', i_key),
                 ('Card', i_card), ('Play', i_play), ('Refresh', i_refresh), ('Check', i_check), ('Close', i_close),
                 ('Shield', i_shield), ('Hammer', i_hammer), ('Clover', i_clover), ('Fence', i_fence),
                 ('Hourglass', i_hourglass), ('Menu', i_menu), ('Speed', i_speed), ('ArrowDown', i_arrow_down),
                 ('Wheel', i_wheel), ('WheelPin', i_wheel_pin)]:
        if n not in {"Coin", "Gem", "Heart", "Star", "Sword", "Shield", "Chest", "Scroll"}:
            icon(n, f)
    print('icons ok')


# ---------------------------------------------------------------- projectiles / fx (위쪽을 향한 모양, 코드에서 회전)
def fx(name, w, h, fn, blur=0):
    im = canvas(w, h)
    d = ImageDraw.Draw(im)
    fn(d, w, h)
    if blur:
        im = im.filter(ImageFilter.GaussianBlur(S(blur)))
    finish(im, w, h, os.path.join(RES, 'Sprites', 'FX', name + '.png'))


def projectile_accents():
    folder = os.path.join(RES, 'Sprites', 'FX')
    wake = Image.new('RGBA', (24, 64))
    d = ImageDraw.Draw(wake)
    d.polygon([(10, 0), (19, 4), (16, 22), (11, 39), (8, 61), (7, 28)], fill=(255, 255, 255, 135))
    d.polygon([(11, 1), (16, 2), (14, 16), (10, 31)], fill='white')
    d.polygon([(21, 11), (23, 9), (21, 29), (17, 42)], fill=(255, 255, 255, 100))
    wake.save(os.path.join(folder, 'ShotWake.png'))

    # Four poses: contact, expansion, breakup and the last drifting glints.
    for name, count, color, shade in [
            ('Spark', 7, '#ffc554', '#b95537'), ('Crystal', 5, '#83eaff', '#4764c1'),
            ('Arcane', 6, '#e3acff', '#8a4db8'), ('Steel', 4, '#caf9ef', '#548d9c')]:
        sheet = Image.new('RGBA', (256, 64))
        for frame in range(4):
            tile = Image.new('RGBA', (64, 64))
            pen = ImageDraw.Draw(tile)
            for ray in range(count):
                angle = ray * 2 * math.pi / count - 1.1
                dx, dy = math.cos(angle), math.sin(angle)
                reach = (0.8 if ray % 2 else 1) * (12, 24, 29, 30)[frame]
                inner = reach * (0.1, 0.2, 0.62, 0.87)[frame]
                width = (3, 4, 2.6, 1.5)[frame]
                def point(length, side=0):
                    return (round(32 + dx * length - dy * side), round(32 + dy * length + dx * side))
                shoulder = inner + (reach - inner) * 0.35
                pen.polygon([point(inner), point(shoulder, width), point(reach), point(shoulder, -width)], fill=shade)
                pen.polygon([point(inner), point(shoulder, -width), point(reach)], fill=color)
            if name == 'Arcane' and frame in (1, 2):
                radius = 11 + frame * 4
                for start in (20, 140, 260):
                    pen.arc((32-radius, 32-radius, 32+radius, 32+radius), start, start+76, fill=color, width=2)
            if frame < 2:
                size = 7 - frame * 3
                pen.polygon([(32,32-size), (32+size,32), (32,32+size), (32-size,32)], fill='#fff9e6')
            sheet.paste(tile, (frame * 64, 0))
        sheet.save(os.path.join(folder, 'Cast_Impact' + name + '.png'))


def fx_all():
    projectile_accents()
    from projectile_art import generate
    generate(fx, poly, ellipse, S)

    def magic_missile(d, w, h):
        # Grayscale layers let the projectile tint carry the element color.
        poly(d, [(24, 4), (34, 10), (39, 18), (37, 27), (30, 35),
                 (22, 52), (20, 36), (12, 45), (15, 32), (9, 23),
                 (10, 16), (15, 9)], (235, 235, 235, 100), outline=None)
        poly(d, [(24, 9), (32, 13), (35, 20), (32, 27), (26, 32),
                 (21, 43), (20, 33), (14, 27), (13, 20), (17, 13)],
             (218, 218, 218), outline=(91, 91, 91), width=2)
        poly(d, [(24, 12), (30, 16), (32, 20), (28, 25), (23, 29),
                 (18, 24), (17, 19), (20, 15)], (255, 255, 255), outline=None)
    fx('PJ_MagicOrb', 48, 56, magic_missile)

    def bolt(d, w, h):
        points = [(42, 2), (14, 77), (27, 74), (8, 133), (26, 122), (17, 158),
                  (56, 89), (38, 94), (59, 42), (44, 48), (54, 2)]
        poly(d, points, (255, 153, 47, 120), outline=None)
        poly(d, [(46, 3), (24, 70), (35, 66), (18, 123), (32, 113), (21, 148),
                 (48, 96), (34, 101), (51, 51), (38, 58), (50, 4)], '#ffe685', outline=None)
        poly(d, [(47, 10), (30, 64), (39, 60), (26, 109), (37, 103),
                 (27, 133), (43, 100), (31, 106), (44, 60), (33, 65)], '#fffbd5', outline=None)
    fx('PJ_Lightning', 64, 160, bolt)

    def explosion(d, w, h):
        cx, cy = w / 2, h / 2
        poly(d, star_pts(cx, cy, 49, 34, 7, -90), (185, 62, 53, 170), outline=None)
        poly(d, star_pts(cx, cy, 39, 26, 7, -76), '#ed7b43', outline=None)
        poly(d, star_pts(cx, cy, 30, 19, 6, -90), '#ffbc68', outline=None)
        poly(d, star_pts(cx, cy, 21, 14, 5, -78), '#fff2b8', outline=None)
        for x, y in ((32, 23), (95, 25), (106, 72), (79, 108), (22, 80)):
            poly(d, [(x, y - 5), (x + 3, y), (x, y + 5), (x - 3, y)], '#ffd692', outline=None)

    def small_blast(d, w, h):
        cx, cy = w / 2, h / 2
        poly(d, star_pts(cx, cy, 35, 14, 7, -105), (238, 112, 53, 165), outline=None)
        poly(d, star_pts(cx, cy, 28, 12, 6, -95), '#ffd17a', outline=None)
        poly(d, star_pts(cx, cy, 19, 8, 5, -93), '#fff7cf', outline=None)

    def burst(color, spikes=6):
        def f(d, w, h):
            poly(d, star_pts(w / 2, h / 2, w / 2 - 4, w / 2 * 0.46, spikes, -90), color, width=5)
            ellipse(d, w / 2, h / 2, w * 0.24, h * 0.24, (255, 250, 220), outline=None)
        return f
    fx('PJ_Explosion', 128, 128, explosion)
    fx('PJ_SmallBlast', 96, 96, small_blast)
    fx('PJ_ShieldBash', 72, 72, burst((240, 240, 255), 8))
    fx('Hit', 64, 64, burst((255, 255, 255), 6))

    def ice(d, w, h):
        for x, hh, ww in ((w * 0.3, 0.7, 14), (w * 0.7, 0.62, 12), (w * 0.5, 0.95, 18)):
            poly(d, [(x, h * (1 - hh)), (x + ww, h - 6), (x - ww, h - 6)], (150, 230, 255), width=5)
    fx('PJ_Ice', 96, 96, ice)

    def heal(d, w, h):
        ellipse(d, w / 2, h / 2, w / 2 - 2, h / 2 - 2, (120, 255, 140, 90), outline=None)
        rrect(d, w / 2 - 8, 12, w / 2 + 8, h - 12, 4, (90, 220, 110), width=5)
        rrect(d, 12, h / 2 - 8, w - 12, h / 2 + 8, 4, (90, 220, 110), width=5)
        d.rounded_rectangle([S(w / 2 - 8), S(12), S(w / 2 + 8), S(h - 12)], radius=S(4), fill=(90, 220, 110))
    fx('PJ_Heal', 64, 64, heal)

    def ring(d, w, h):
        d.ellipse([S(6), S(6), S(w - 6), S(h - 6)], outline=(255, 245, 203), width=S(6))
        d.ellipse([S(16), S(16), S(w - 16), S(h - 16)], outline=(115, 85, 54), width=S(2))
    fx('PJ_Shockwave', 128, 128, ring)

    def glow(d, w, h):
        ellipse(d, w / 2, h / 2, w / 2 - 8, h / 2 - 8, (255, 255, 255), outline=None)
    fx('Glow', 64, 64, glow, blur=5)

    def white(d, w, h):
        d.rectangle([0, 0, S(w), S(h)], fill=(255, 255, 255))
    fx('White', 8, 8, white)

    def ring_sel(d, w, h):
        d.ellipse([S(4), S(4), S(w - 4), S(h - 4)], outline=(255, 230, 80), width=S(8))
    fx('SelectRing', 128, 64, ring_sel)

    def blockx(d, w, h):
        ellipse(d, w / 2, h / 2, w / 2 - 4, h / 2 - 4, (120, 60, 180, 160), outline=(80, 30, 130), width=5)
        for a, b in (((30, 30), (w - 30, h - 30)), ((w - 30, 30), (30, h - 30))):
            d.line([(S(a[0]), S(a[1])), (S(b[0]), S(b[1]))], fill=(230, 200, 255), width=S(12))
    fx('SlotBlock', 96, 96, blockx)
    print('fx ok')


if __name__ == '__main__':
    fonts()
    slot_plate()
    icons()
