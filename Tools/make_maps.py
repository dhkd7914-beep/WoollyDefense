# -*- coding: utf-8 -*-
"""
Woolly Defense 기본 전투 맵 3종 배치 데이터 → Assets/WoollyDefense/Art/Tiles/map_layouts.json
Unity 메뉴 WoollyDefense › 맵 › 기본 맵 프리팹 만들기 가 이 파일을 읽어 Tilemap 프리팹(Resources/Map/<Key>.prefab)을 만든다.
만든 뒤에는 프리팹을 Tile Palette 로 직접 칠해서 고치면 된다 (이 스크립트는 처음 한 번 뼈대용).

전투 영역(가로 -4..4, 세로 0..8)의 글자:
  .  바닥(장식 자동)    ,  바닥(장식 없음)
  #  적이 걷는 길      S  스폰(길 시작)    B  바리케이드 자리(길 위)    H  영웅 자리(길 끝)
  o  미니언 배치 칸
바깥(양옆 · 위 숲 · 아래 울타리)과 장식은 시드 고정 난수로 채운다.
사용법: python Tools/make_maps.py [미리보기 PNG 폴더]
"""
import os, sys, json, random
from PIL import Image
from chapter_maps import REGIONS, grid_rows
from make_routes import bake_routes, visible_path_points

PROJ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TILES = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Art', 'Tiles')
OUT = os.path.join(TILES, 'map_layouts.json')

X0, X1 = -7, 7        # 바닥을 깔 범위 (넓은 화면 여유)
Y0, Y1 = -3, 18       # 아래 울타리 ~ 위 숲 (긴 화면 여유)
PLAY_X = 4            # 전투 영역 가로 -4..4
PLAY_TOP = 8          # 전투 영역 세로 0..8

MAPS = {
    'Map_Meadow': dict(theme='Meadow', seed=11, rows=[
        '.......S.',
        '..o...o#.',
        '.#######.',
        '.#o..o...',
        '.####....',
        '...oBo...',
        '....#....',
        '...o#o...',
        '....H....',
    ]),
    'Map_FrostHill': dict(theme='FrostHill', seed=23, rows=[
        '.S.......',
        '.#.o..o..',
        '.#######.',
        '..o...o#.',
        '....####.',
        '...oBo...',
        '....#....',
        '...o#o...',
        '....H....',
    ]),
    'Map_ShadowForest': dict(theme='ShadowForest', seed=37, rows=[
        '....S....',
        '.####o...',
        '.#.o.....',
        '.#o..o...',
        '.####....',
        '...oBo...',
        '....#....',
        '...o#o...',
        '....H....',
    ]),
}


for chapter, (region, _, tiles, _, route) in enumerate(REGIONS, 4):
    MAPS['Map_' + region] = dict(theme=tiles, seed=chapter * 13, rows=grid_rows(route))


# Harvest retains the original deployment cells and adds a right-hand path.
MAPS['Map_Harvest'].update(
    rows=[
        '.S.......',
        '.#o..o...',
        '.#.......',
        'o###...o.',
        '...##....',
        '...o#..o.',
        '....B....',
        '...o#o...',
        '....H....',
    ],
    alternate=[(3, 8), (3, 7), (3, 6), (2, 6), (2, 5), (2, 4), (1, 4), (0, 4)],
)


# Proposed zone positions. Both routes in Iron Keep share their final approach.
MAPS['Map_IronKeep'].update(
    rows=[
        '.S.......',
        '.#.o.o...',
        '.###.....',
        'o..#...o.',
        '...##....',
        '...o#o...',
        '....B....',
        '...o#o...',
        '....H....',
    ],
    alternate=[(3, 8), (3, 7), (3, 6), (2, 6), (2, 5), (2, 4), (1, 4), (0, 4)],
)

MAPS['Map_Meadow']['slowGround'] = [(1, 6), (0, 6), (-1, 6)]
MAPS['Map_ShadowForest']['portal'] = [(-3, 6), (-2, 4)]
MAPS['Map_TideCove']['slowGround'] = [(2, 4), (1, 4), (0, 4)]
MAPS['Map_CopperCanyon']['fastGround'] = [(-1, 6), (-2, 6)]
MAPS['Map_VineRuins']['portal'] = [(-1, 6), (-1, 4)]
MAPS['Map_Amethyst']['portal'] = [(2, 6), (1, 4)]
MAPS['Map_FrostHill']['slowGround'] = [(-1, 6), (0, 6), (1, 6), (2, 6)]
MAPS['Map_EmberForge']['fastGround'] = [(1, 5), (0, 5), (-1, 5)]


def deployment_grid(key):
    # Two compact blocks leave the central approach open. Base slots start near the hero.
    left_x, left_y = (-3, -2, -1), (0, 1)
    if key != 'Map_TideCove':
        left_x, left_y = (-2, -1), (1, 2, 3)
    if key in ('Map_CopperCanyon', 'Map_EmberForge'):
        left_y = (0, 1, 2)
    right_x = (2, 3) if key == 'Map_VineRuins' else (1, 2)
    left = [(x, y) for x in left_x for y in left_y]
    right = [(x, y) for x in right_x for y in (1, 2, 3)]
    nearest = lambda cell: (cell[0] ** 2 + cell[1] ** 2, cell[0], cell[1])
    left.sort(key=nearest)
    right.sort(key=nearest)
    return left[:4] + right[:4], left[4:] + right[4:]


def build(key, spec):
    rnd = random.Random(spec['seed'])
    theme = spec['theme']
    cells = {}
    for i, row in enumerate(spec['rows']):
        y = PLAY_TOP - i
        assert len(row) == 2 * PLAY_X + 1, (key, row)
        for j, ch in enumerate(row):
            cells[(j - PLAY_X, y)] = ch
    path = {p for p, c in cells.items() if c in '#SBH'}
    alternate = set(spec.get('alternate', ()))
    slots, extra = deployment_grid(key)
    spawn = next(p for p, c in cells.items() if c == 'S')
    barricade = next(p for p, c in cells.items() if c == 'B')
    hero = next(p for p, c in cells.items() if c == 'H')

    def near(p, sset, r=1, diag=True):
        x, y = p
        for dx in range(-r, r + 1):
            for dy in range(-r, r + 1):
                if (dx or dy) and (diag or abs(dx) + abs(dy) == 1) and (x + dx, y + dy) in sset:
                    return True
        return False

    layout_slots = set(slots + extra)
    route = path | alternate
    assert len(layout_slots) == 12 and not route.intersection(layout_slots), key
    occupied = route | layout_slots
    deco = []
    reserved = set()
    # 늑대 굴(스폰 위) · 영웅 광장 · 아래 울타리
    den = (spawn[0], spawn[1] + 1)
    deco.append((den[0], den[1], 'Den'))
    for dx in range(-1, 2):
        for dy in range(0, 3):
            reserved.add((den[0] + dx, den[1] + dy))
    deco.append((hero[0], hero[1], 'Plaza'))
    for dx in range(-1, 2):
        reserved.add((hero[0] + dx, hero[1]))
        reserved.add((hero[0] + dx, hero[1] - 1))
    for x in range(X0, X1 + 1):
        if abs(x) >= 2:
            deco.append((x, -1, 'Fence'))
            reserved.add((x, -1))

    tall = ['Tree', 'Pine'] if theme != 'ShadowForest' else ['Tree', 'Pine', 'Tree']
    small = ['Bush', 'Rock', 'Stump', 'Flowers', 'Flowers', 'Logs'] + (['Mushroom', 'Mushroom'] if theme == 'ShadowForest' else ['Bush'])

    def canopy_ok(x, y):
        # 키 큰 나무는 바로 위 · 위 양옆에 길이나 칸이 있으면 가린다
        for dx in (-1, 0, 1):
            for dy in (1, 2):
                if (x + dx, y + dy) in occupied or (x + dx, y + dy) in reserved and dy == 1 and dx == 0 and (x, y + 1) != den:
                    return False
        return True

    for y in range(Y1, Y0 - 1, -1):
        for x in range(X0, X1 + 1):
            p = (x, y)
            if p in occupied or p in reserved:
                continue
            ch = cells.get(p, '.')
            if ch == ',':
                continue
            inside = abs(x) <= PLAY_X and 0 <= y <= PLAY_TOP
            r = rnd.random()
            if not inside:
                if y <= -2:
                    if r < 0.18:
                        deco.append((x, y, rnd.choice(['Flowers', 'Bush', 'Rock'])))
                    continue
                dens = 0.62 if y >= PLAY_TOP + 1 else 0.5
                if r < dens and canopy_ok(x, y):
                    deco.append((x, y, rnd.choice(tall)))
                elif r < dens + 0.18:
                    deco.append((x, y, rnd.choice(small)))
                continue
            if near(p, occupied, diag=False):
                if r < 0.14:
                    deco.append((x, y, 'Flowers'))
                continue
            if r < 0.16 and canopy_ok(x, y):
                deco.append((x, y, rnd.choice(tall)))
            elif r < 0.44:
                deco.append((x, y, rnd.choice(small)))

    xy = lambda p: {'x': p[0], 'y': p[1]}
    # Unity JsonUtility 로 읽을 수 있게 배열 대신 객체로 쓴다. 좌표는 영웅 칸 (0, 0) 기준 칸 번호.
    return dict(
        key=key, theme=theme, cell=1.25,
        groundMin=xy((X0, Y0)), groundMax=xy((X1, Y1)),
        path=[xy(p) for p in sorted(path)],
        **({'alternatePath': [xy(p) for p in sorted(alternate)]} if alternate else {}),
        **{kind: [xy(p) for p in spec[kind]] for kind in ('portal', 'fastGround', 'slowGround') if spec.get(kind)},
        slots=[xy(p) for p in slots],
        spawn=xy(spawn), barricade=xy(barricade), hero=xy(hero),
        deco=[{'x': x, 'y': y, 'n': n} for x, y, n in deco],
        extraSlots=[xy(p) for p in extra],
    )


def preview(m, out_dir, px=64):
    w, h = (X1 - X0 + 1) * px, (Y1 - Y0 + 1) * px
    im = Image.new('RGBA', (w, h))
    th = m['theme']

    def load(name):
        p = os.path.join(TILES, th, name + '.png')
        return Image.open(p).convert('RGBA') if os.path.exists(p) else None

    scale = px / 160

    def put(name, x, y, pivot):
        s = load(name)
        if s is None:
            return
        s = s.resize((max(1, int(s.width * scale)), max(1, int(s.height * scale))), Image.LANCZOS)
        cx = (x - X0 + 0.5) * px
        cy = (Y1 - y + 0.5) * px
        im.alpha_composite(s, (int(cx - pivot[0] * s.width), int(cy - (1 - pivot[1]) * s.height)))

    man = json.load(open(os.path.join(TILES, 'tiles_manifest.json'), encoding='utf-8'))
    piv = {(t['theme'], t['name']): t['pivot'] for t in man['tiles']}
    path = visible_path_points(m) | {(p['x'], p['y']) for p in m.get('alternatePath', [])}
    for y in range(Y1, Y0 - 1, -1):
        for x in range(X0, X1 + 1):
            par = 'A' if (x + y) % 2 == 0 else 'B'
            var = '2' if (x * 7 + y * 13) % 5 == 0 else ''
            put(('Path_' if (x, y) in path else 'Ground_') + par + var, x, y, (0.5, 0.5))
    for p in m['slots'] + m['extraSlots']:
        put('Slot', p['x'], p['y'], (0.5, 0.5))
    for d in sorted(m['deco'], key=lambda d: -d['y']):
        put(d['n'], d['x'], d['y'], piv.get((th, d['n']), (0.5, 0.5)))
    # 카메라 영역 (세로 360x640 기준 대략 가로 12.8m, 아래 -1.25)
    os.makedirs(out_dir, exist_ok=True)
    im.save(os.path.join(out_dir, m['key'] + '.png'))


if __name__ == '__main__':
    maps = [build(k, v) for k, v in MAPS.items()]
    with open(OUT, 'w', encoding='utf-8') as f:
        json.dump({'maps': maps}, f, ensure_ascii=False, indent=1)
    bake_routes(maps, os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Resources'))
    print('maps ok', [m['key'] for m in maps], [len(m['deco']) for m in maps])
    if len(sys.argv) > 1:
        for m in maps:
            preview(m, sys.argv[1])
