"""Bake terrain-specific pixel paths aligned to the playable tile centers (32 px/m)."""
from pathlib import Path
import random
import re
import uuid
from PIL import Image, ImageDraw


# Fill, shaded border, highlights, inset details, surface pattern.
SURFACES = {
    'Meadow': ('c39c65','85734c','d8b77c','a18758','soil'),
    'FrostHill': ('b5cbd2','839eae','dce7e4','94b0c1','ice'),
    'ShadowForest': ('547764','3c5b57','789781','456557','stone'),
    'Harvest': ('bc844b','8f643e','daa464','a16d43','soil'),
    'TideCove': ('ddb783','b68e65','efd49c','c89c70','sand'),
    'CopperCanyon': ('ba7750','845440','d79768','a26749','stone'),
    'Amethyst': ('827292','594f71','a491b1','6c6082','stone'),
    'VineRuins': ('93927a','646c58','b1b099','777e66','paving'),
    'EmberForge': ('796664','503f42','9d8270','665358','paving'),
    'IronKeep': ('78808b','4c5360','a1a4a8','5e6571','paving'),
}


def bake_routes(layouts, resources):
    folder = Path(resources) / 'Routes'
    folder.mkdir(exist_ok=True)
    def meta(path, template):
        if not path.exists():
            path.write_text(re.sub(r'(?m)^guid: .*', 'guid: '+uuid.uuid4().hex, template.read_text()), 'utf8')
    meta(folder.with_suffix('.meta'), folder.parent / 'Camp.meta')
    for layout in layouts:
        region = layout['key'].removeprefix('Map_')
        if region not in SURFACES:
            continue
        fill, border, light, dark, style = SURFACES[region]
        colors = ['#'+c for c in (fill,border,light,dark)]
        rng = random.Random(region)
        # Fixed bounds: 11 x 11 cells, centers x=-5..5, y=-1..9.
        mask = Image.new('L', (440,440))
        draw = ImageDraw.Draw(mask)
        points = {(p['x'],p['y']) for p in layout['path']}
        for x,y in sorted(points):
            u,v = (x+5)*40+20, (9-y)*40+20
            draw.ellipse((u-17,v-17,u+17,v+17), fill=255)
            if (x+1,y) in points: draw.rectangle((u,v-17,u+40,v+17),fill=255)
            if (x,y-1) in points: draw.rectangle((u-17,v,u+17,v+40),fill=255)
        surface = Image.new('RGB', mask.size, colors[0])
        paint = ImageDraw.Draw(surface)
        if style=='paving':
            for row,y in enumerate(range(0,440,9)):
                for x in range(-(row%2)*10,440,20):
                    paint.line((x+1,y,x+18,y),fill=colors[3])
                    paint.line((x,y+1,x,y+7),fill=colors[3])
                    paint.line((x+2,y+1,x+9,y+1),fill=colors[2])
        for _ in range(4600):
            x,y = rng.randrange(440),rng.randrange(440)
            length = rng.randrange(2,8) if style in ('ice','sand') else rng.randrange(1,5)
            paint.line((x,y,x+length,y),fill=rng.choice((colors[2],colors[3])))
            if style=='stone': paint.line((x+1,y+1,x+length-1,y+1),fill=colors[3])
        from PIL import ImageFilter
        edge = Image.new('RGBA',mask.size,colors[1])
        edge.putalpha(mask.filter(ImageFilter.MaxFilter(5)).point(lambda a: a*3//4))
        surface.putalpha(mask)
        edge.alpha_composite(surface)
        target=folder/(region+'.png')
        edge.save(target, optimize=True)
        meta(target.with_suffix('.png.meta'),folder.parent/'Camp/Meadow.png.meta')
