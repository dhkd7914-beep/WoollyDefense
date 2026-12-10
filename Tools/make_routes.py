"""Bake painted paths aligned to the playable tile centers (64 px/m)."""
from pathlib import Path
from math import cos, pi, sin
import random
import re
import uuid
from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageColor


# Fill, shaded border, highlights, inset details, surface pattern.
SURFACES = {
    'Meadow': ('c39c65','85734c','d8b77c','a18758','soil'),
    'FrostHill': ('b5cbd2','839eae','dce7e4','94b0c1','ice'),
    # 2026-12-10 밝게 — 어두운 숲 배경에서 늑대가 오는 길이 묻혀 보이던 문제 (옛 값 547764,3c5b57,789781,456557)
    'ShadowForest': ('9fae8a','33463f','c4cfa8','71826a','stone'),
    'Harvest': ('bc844b','8f643e','daa464','a16d43','soil'),
    # 2026-12-10 젖은 모래색 — 밝은 모래 배경에 길이 묻혀 보이던 문제 (옛 값 ddb783,b68e65,efd49c,c89c70)
    'TideCove': ('a9805a','6e4e34','c49a6e','8c6646','sand'),
    # 2026-12-10 밝은 흙먼지색 — 주황 협곡 바닥과 길이 같은 색이던 문제 (옛 값 ba7750,845440,d79768,a26749)
    'CopperCanyon': ('e3c29a','8a5032','f1dbb8','c7a27a','stone'),
    # 2026-12-10 밝은 라벤더 돌 — 보라 동굴 바닥에 길이 묻혀 보이던 문제 (옛 값 827292,594f71,a491b1,6c6082)
    'Amethyst': ('c2b3d2','4a3a62','ddd2e8','a595ba','stone'),
    'VineRuins': ('93927a','646c58','b1b099','777e66','paving'),
    # 2026-12-10 밝은 잿돌 — 어두운 용암 바위에 길이 묻혀 보이던 문제 (옛 값 796664,503f42,9d8270,665358)
    'EmberForge': ('b09a88','3d2e2e','cdb8a4','958070','paving'),
    # 2026-12-10 따뜻한 사암 — 회색 강철 바닥과 길이 같은 색이던 문제 (옛 값 78808b,4c5360,a1a4a8,5e6571)
    'IronKeep': ('c2b69c','474c56','ddd3bb','a59a80','paving'),
}


CELL = 80
SIZE = CELL * 11


def route_mask(points):
    """World footprint: 11 by 11 cells, centers x=-5..5 and y=-1..9."""
    mask = Image.new('L', (SIZE, SIZE))
    pen = ImageDraw.Draw(mask)
    radius = 34
    for x, y in sorted(points):
        u, v = (x + 5) * CELL + CELL // 2, (9 - y) * CELL + CELL // 2
        pen.ellipse((u-radius, v-radius, u+radius, v+radius), fill=255)
        if (x+1, y) in points:
            pen.rectangle((u, v-radius, u+CELL, v+radius), fill=255)
        if (x, y-1) in points:
            pen.rectangle((u-radius, v, u+radius, v+CELL), fill=255)
    return mask


def paint_surface(colors, style, rng):
    fill, _, light, dark = map(ImageColor.getrgb, colors)
    wash = Image.new('L', (28, 28))
    wash.putdata([rng.randrange(15, 85) for _ in range(28 * 28)])
    wash = wash.resize((SIZE, SIZE), Image.Resampling.BICUBIC)
    surface = Image.composite(Image.new('RGB', wash.size, light), Image.new('RGB', wash.size, fill), wash)
    pen = ImageDraw.Draw(surface, 'RGBA')
    if style == 'paving':
        for row, y in enumerate(range(-14, SIZE, 24)):
            for x in range(-(row % 2) * 20, SIZE, 40):
                hull = (x + 2, y + 2, x + 38, y + 23)
                pen.rounded_rectangle(hull, 6, fill=(*light, rng.randrange(12, 49)),
                                      outline=(*dark, 103), width=2)
                pen.line((x+8, y+4, x+25, y+4), fill=(*light, 125), width=1)
    for _ in range(1100):
        x, y = rng.randrange(SIZE), rng.randrange(SIZE)
        w, h = rng.randrange(4, 20), rng.randrange(2, 7)
        opacity = rng.randrange(18, 83)
        if style == 'stone':
            pen.ellipse((x, y, x+w, y+h), fill=(*dark, opacity))
            pen.arc((x, y-1, x+w, y+h+1), 185, 315, fill=(*light, opacity))
        elif style != 'paving':
            box = (x, y, x + w * 2, y + h * 2)
            pen.arc(box, 198, 335, fill=(*light, opacity), width=2)
    return surface.filter(ImageFilter.GaussianBlur(.75))


def finish_route(mask, colors, style, rng):
    _, border, light, _ = colors
    # Round joins and soften the lip while retaining the original collision-grid silhouette.
    outer = mask.filter(ImageFilter.MaxFilter(9)).filter(ImageFilter.GaussianBlur(1.2))
    inner = mask.filter(ImageFilter.GaussianBlur(1.15))
    image = Image.new('RGBA', mask.size, border)
    image.putalpha(outer.point(lambda a: a * 3 // 4))
    ground = paint_surface(colors, style, rng).convert('RGBA')
    ground.putalpha(inner)
    image.alpha_composite(ground)

    down = Image.new('L', mask.size)
    down.paste(mask, (0, 4))
    rim = ImageChops.subtract(mask, down).filter(ImageFilter.GaussianBlur(1.1))
    shine = Image.new('RGBA', mask.size, light)
    shine.putalpha(rim.point(lambda a: a // 2))
    image.alpha_composite(shine)
    return image


def visible_path_points(layout):
    points = {(point['x'], point['y']) for point in layout['path']}
    if not layout.get('portal'):
        return points
    start = layout['spawn']
    current = (start['x'], start['y'])
    remaining = points - {current}
    ordered = [current]
    while remaining:
        x, y = current
        next_steps = remaining.intersection(((x+1,y), (x-1,y), (x,y+1), (x,y-1)))
        if len(next_steps) != 1:
            raise ValueError(f"{layout['key']}: disconnected or forked portal path")
        current = next_steps.pop()
        ordered.append(current)
        remaining.remove(current)
    entry, exit = sorted(ordered.index((p['x'], p['y'])) for p in layout['portal'])
    return set(ordered[:entry+1] + ordered[exit:])


def paint_speed_ground(image, cells, fast, region):
    centers = [((cell['x'] + 5.5) * CELL, (9.5 - cell['y']) * CELL) for cell in cells]
    first, last = centers[0], centers[-1]
    dx = (last[0] - first[0]) / (CELL * (len(cells) - 1))
    dy = (last[1] - first[1]) / (CELL * (len(cells) - 1))
    assert abs(dx) + abs(dy) == 1 and not (dx and dy), cells

    def point(center, along, across):
        return (center[0] + along*dx - across*dy, center[1] + along*dy + across*dx)

    overlay = Image.new('RGBA', image.size)
    pen = ImageDraw.Draw(overlay)
    if fast:
        edge, face, light, mark = '#833a30', '#de693a', '#ffb863', '#fff2bf'
        for width, color in ((32, edge), (27, face)):
            pen.polygon([point(first,-40,-width), point(first,-40,width),
                         point(last,40,width), point(last,40,-width)], fill=color)
        for across in (-23,23):
            pen.line((point(first,-38,across), point(last,38,across)), fill=light, width=2)
        for center in centers:
            for along in (-12, 8):
                path = [point(center,along-8,-13), point(center,along+4,0), point(center,along-8,13)]
                pen.line(path, fill=edge, width=7, joint='curve')
                pen.line(path, fill=mark, width=4, joint='curve')
    else:
        # Keep the underlying soil, snow or sand visible through the frost.
        color = {'Meadow': (129, 185, 182), 'FrostHill': (101, 164, 189), 'TideCove': (108, 179, 190)}[region]
        rng = random.Random(region + ' frost')
        length = (len(cells) - 1) * CELL
        top, bottom = [], []
        for i in range(-40, length + 41, 8):
            taper = min(1., (i + 48) / 20., (length + 48 - i) / 20.)
            top.append(point(first,i,-rng.randint(29,34)*taper))
            bottom.append(point(first,i,rng.randint(28,33)*taper))
        outline = top + list(reversed(bottom))
        pen.polygon(outline, fill=(*color, 177))
        overlay = overlay.filter(ImageFilter.GaussianBlur(1.45))
        detail = Image.new('RGBA', image.size)
        pen = ImageDraw.Draw(detail)
        pen.line(top, fill=(216, 240, 232, 157), width=2, joint='curve')
        for center in centers:
            for side in (-1,1):
                pen.line([point(center,-34,side*25), point(center,-26,side*17),
                          point(center,-18,side*21), point(center,-9,side*13)],
                         fill=(225, 244, 240, 152), width=2)
                for _ in range(6):
                    pt = point(center, rng.randrange(-34, 35), side*rng.randrange(17, 29))
                    pen.ellipse((pt[0]-1,pt[1]-1,pt[0]+1,pt[1]+1), fill=(234, 251, 249, 150))
            x,y = center
            for ray in range(6):
                angle=ray*pi/3
                vx,vy=cos(angle),sin(angle)
                tip=(x+13*vx,y+13*vy)
                pen.line(((x,y),tip), fill=(237, 251, 251, 233), width=2)
                for side in (-1,1):
                    pen.line((tip,(x+7*vx-4*side*vy,y+7*vy+4*side*vx)), fill=(237, 251, 251, 233), width=1)
        overlay.alpha_composite(detail)
    overlay.putalpha(ImageChops.multiply(overlay.getchannel('A'), image.getchannel('A')))
    image.alpha_composite(overlay)


def bake_routes(layouts, resources):
    folder = Path(resources) / 'Routes'
    folder.mkdir(exist_ok=True)

    def meta(path, template):
        if not path.exists():
            path.write_text(re.sub(r'(?m)^guid: .*', 'guid: ' + uuid.uuid4().hex, template.read_text()), 'utf8')

    meta(folder.with_suffix('.meta'), folder.parent / 'Camp.meta')
    for layout in layouts:
        region = layout['key'].removeprefix('Map_')
        if region not in SURFACES:
            continue
        *palette, style = SURFACES[region]
        colors = ['#' + color for color in palette]
        mask = route_mask(visible_path_points(layout))
        if layout.get('alternatePath'):
            side = route_mask({(point['x'], point['y']) for point in layout['alternatePath']})
            mask = ImageChops.lighter(mask, side)
        target = folder / (region + '.png')
        image = finish_route(mask, colors, style, random.Random(region))
        for kind in ('fastGround', 'slowGround'):
            if layout.get(kind):
                paint_speed_ground(image, layout[kind], kind == 'fastGround', region)
        image.save(target, optimize=True)
        meta(target.with_suffix('.png.meta'), folder.parent / 'Camp/Meadow.png.meta')
