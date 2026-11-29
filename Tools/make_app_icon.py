"""App icon from game sprites. usage: make_app_icon.py <outdir>  (만든 뒤 icon_1024 → Art/AppIcon/AppIcon.png, adaptive_* → AppIcon_Background/Foreground.png, icon_512 → 스토어 아이콘)"""
import sys, os
from PIL import Image, ImageDraw, ImageFilter
A = 'D:/Project_1/WollyDefece/WollyDefence/Assets/WoollyDefense'
T = A + '/Art/Tiles/Meadow/'
out = sys.argv[1]; os.makedirs(out, exist_ok=True)

def sprite(path):
    im = Image.open(path).convert('RGBA')
    return im.crop(im.getbbox())

def ground(size, tile_px):
    g = Image.new('RGBA', (size, size))
    tiles = [Image.open(T + n).convert('RGBA').resize((tile_px, tile_px), Image.NEAREST) for n in ('Ground_A.png', 'Ground_A2.png', 'Ground_B.png', 'Ground_B2.png')]
    k = 0
    for y in range(0, size, tile_px):
        for x in range(0, size, tile_px):
            g.alpha_composite(tiles[(x // tile_px * 7 + y // tile_px * 3) % 4], (x, y)); k += 1
    return g

def scaled(im, f):
    return im.resize((im.width * f, im.height * f), Image.NEAREST)

def background(size):
    s = size / 1024
    bg = ground(size, int(256 * s))
    fl = scaled(Image.open(T + 'Flowers.png').convert('RGBA'), 1).resize((int(256 * s),) * 2, Image.NEAREST)
    for (x, y) in ((-40, 40), (790, 120), (60, 620), (820, 640)):
        bg.alpha_composite(fl, (int(x * s), int(y * s)))
    # soft light behind the hero
    glow = Image.new('L', (size, size), 0)
    ImageDraw.Draw(glow).ellipse((int(170 * s), int(120 * s), int(854 * s), int(804 * s)), fill=120)
    glow = glow.filter(ImageFilter.GaussianBlur(int(90 * s)))
    bg = Image.composite(Image.new('RGBA', (size, size), (255, 246, 205, 255)), bg, glow)
    return bg

def foreground(size, hero_h_ratio, cy_ratio):
    fg = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    cap = sprite(A + '/Resources/Sprites/Units/10001_Captain.png')
    h = int(size * hero_h_ratio)
    cap = cap.resize((cap.width * h // cap.height, h), Image.NEAREST)
    # dark outline-shadow under the hero
    sh = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(sh).ellipse((size // 2 - cap.width * 0.42, cy_ratio * size + h * 0.44, size // 2 + cap.width * 0.42, cy_ratio * size + h * 0.54), fill=(40, 60, 20, 110))
    fg.alpha_composite(sh.filter(ImageFilter.GaussianBlur(size // 120)))
    fg.alpha_composite(cap, (size // 2 - cap.width // 2, int(cy_ratio * size - h / 2)))
    return fg

# legacy / Play Store icon: full square art
for size in (1024, 512):
    im = background(size)
    im.alpha_composite(foreground(size, 0.86, 0.52))
    fence = Image.open(T + 'Fence.png').convert('RGBA')
    fw = int(size * 0.34)
    fence = fence.resize((fw, fence.height * fw // fence.width), Image.NEAREST)
    for x in (-int(size * 0.05), size - fw + int(size * 0.05)):
        im.alpha_composite(fence, (x, size - fence.height + int(size * 0.02)))
    im.convert('RGB').save(f'{out}/icon_{size}.png')

# adaptive layers (432 x 432; visible area = centre 2/3, safe circle = 61%)
background(432).convert('RGB').save(f'{out}/adaptive_background.png')
foreground(432, 0.60, 0.50).save(f'{out}/adaptive_foreground.png')
prev = background(432); prev.alpha_composite(foreground(432, 0.60, 0.50))
m = Image.new('L', (432, 432), 0); ImageDraw.Draw(m).ellipse((72, 72, 360, 360), fill=255)
circ = Image.new('RGBA', (432, 432), (255, 255, 255, 0)); circ.paste(prev, (0, 0), m)
circ.crop((72, 72, 360, 360)).save(f'{out}/adaptive_preview_circle.png')
print('done')
