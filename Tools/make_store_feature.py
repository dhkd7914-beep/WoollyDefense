"""Play feature graphic 1024x500 from game sprites. usage: make_feature.py <out.png>"""
import sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter
A = 'D:/Project_1/WollyDefece/WollyDefence/Assets/WoollyDefense'
T = A + '/Art/Tiles/Meadow/'
U = A + '/Resources/Sprites/Units/'
W, H = 1024, 500

def tile(name, px):
    return Image.open(T + name).convert('RGBA').resize((px, px), Image.NEAREST)

def sprite(name, h, flip=False):
    im = Image.open(U + name + '.png').convert('RGBA')
    im = im.crop(im.getbbox())
    im = im.resize((im.width * h // im.height, h), Image.NEAREST)
    return im.transpose(Image.FLIP_LEFT_RIGHT) if flip else im

img = Image.new('RGBA', (W, H))
px = 128
g = [tile(n, px) for n in ('Ground_A.png', 'Ground_A2.png', 'Ground_B.png', 'Ground_B2.png')]
for y in range(0, H, px):
    for x in range(0, W, px):
        img.alpha_composite(g[(x // px * 7 + y // px * 3) % 4], (x, y))
pa = [tile(n, px) for n in ('Path_A.png', 'Path_A2.png')]
for x in range(0, W, px):
    img.alpha_composite(pa[(x // px) % 2], (x, 300))
fl = tile('Flowers.png', 128)
for p in ((10, 175), (880, 170), (300, 420), (650, 425)):
    img.alpha_composite(fl, p)

def put(im, cx, bottom):
    sh = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(sh).ellipse((cx - im.width * 0.38, bottom - 10, cx + im.width * 0.38, bottom + 10), fill=(30, 50, 10, 120))
    img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(4)))
    img.alpha_composite(im, (int(cx - im.width / 2), int(bottom - im.height)))

# wolves from the right (back row first)
put(sprite('80013_EclipseWolf', 250, flip=False), 905, 405)
put(sprite('70002_SwiftWolf', 92), 745, 372)
put(sprite('70001_Wolf', 100), 690, 425)
put(sprite('70003_ArmorWolf', 104), 800, 455)
# fence line between
fence = Image.open(T + 'Fence.png').convert('RGBA')
fence = fence.resize((170, fence.height * 170 // fence.width), Image.NEAREST)
img.alpha_composite(fence, (492, 318))
# sheep team on the left
put(sprite('10102_BowLam', 112), 330, 360)
put(sprite('10103_WizLam', 112), 430, 395)
put(sprite('10201_SwordLam', 118), 300, 455)
put(sprite('10104_MedicLam', 108), 445, 480)
put(sprite('10001_Captain', 270), 165, 470)

# title
d = ImageDraw.Draw(img)
f1 = ImageFont.truetype(A + '/Resources/Fonts/neodgm.ttf', 96)
f2 = ImageFont.truetype(A + '/Resources/Fonts/neodgm.ttf', 34)
title, sub = '울리 디펜스', '양을 모아 늑대 무리를 막아라!'
band = Image.new('RGBA', (W, H), (0, 0, 0, 0))
ImageDraw.Draw(band).rounded_rectangle((250, 22, 774, 178), 26, fill=(40, 30, 20, 150))
img.alpha_composite(band.filter(ImageFilter.GaussianBlur(2)))
for text, font, y, fill in ((title, f1, 34, (255, 236, 170)), (sub, f2, 134, (255, 255, 255))):
    w = d.textlength(text, font=font)
    x = (W - w) / 2
    d.text((x, y), text, font=font, fill=fill, stroke_width=6 if font is f1 else 4, stroke_fill=(60, 35, 20))
img.convert('RGB').save(sys.argv[1])
print('ok')
