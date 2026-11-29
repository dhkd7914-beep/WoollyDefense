"""Campaign extensions shared by the table exporter and the tilemap builder."""
from copy import deepcopy


# The route runs from the den to the commander in 1.25 m grid cells.
# Each corner is orthogonal and the barricade is on the final approach.
REGIONS = [
    ('Harvest', '노을 풍차 들판', 'Meadow', '80006_OakCrown', [(-3,8),(-3,5),(2,5),(2,3),(0,3),(0,0)]),
    ('TideCove', '조개빛 만', 'FrostHill', '80008_StormMask', [(3,8),(3,4),(-2,4),(-2,2),(0,2),(0,0)]),
    ('CopperCanyon', '구릿빛 광산 협곡', 'Meadow', '80009_SiegeWolf', [(0,8),(0,6),(-3,6),(-3,3),(0,3),(0,0)]),
    ('Amethyst', '자수정 동굴', 'ShadowForest', '80010_MoonOracle', [(-2,8),(-2,6),(3,6),(3,4),(0,4),(0,0)]),
    ('VineRuins', '덩굴문 유적', 'Meadow', '80012_PlagueWolf', [(2,8),(2,6),(-2,6),(-2,4),(1,4),(1,2),(0,2),(0,0)]),
    ('EmberForge', '잿불 용광로', 'ShadowForest', '80011_MagmaWolf', [(-3,8),(2,8),(2,5),(-2,5),(-2,3),(0,3),(0,0)]),
    ('IronKeep', '검은 두건의 기계 요새', 'FrostHill', '80014_BlackHoodRider', [(3,8),(-3,8),(-3,5),(2,5),(2,2),(0,2),(0,0)]),
]


def grid_rows(corners):
    path = [corners[0]]
    for end in corners[1:]:
        x, y = path[-1]
        dx, dy = end[0] - x, end[1] - y
        assert (dx == 0) != (dy == 0)
        for _ in range(abs(dx) + abs(dy)):
            x += (dx > 0) - (dx < 0)
            y += (dy > 0) - (dy < 0)
            path.append((x, y))
    terrain = dict.fromkeys(path, '#')
    terrain[path[0]], terrain[path[-3]], terrain[path[-1]] = 'S', 'B', 'H'
    for y in (1, 3, 5, 7):
        for side in (-1, 1):
            candidates = [(side * x, y) for x in (1, 2, 3, 4) if (side * x, y) not in terrain]
            def distance(cell):
                return min(abs(cell[0]-px) + abs(cell[1]-py) for px, py in path)
            terrain[min(candidates, key=distance)] = 'o'
    return [''.join(terrain.get((x,y), '.') for x in range(-4,5)) for y in range(8,-1,-1)]


def extend_table(name, rows):
    """Expand the chapter 3 schedule using shared reward and wave groups."""
    result = list(rows)
    for chapter, (theme, title, _, boss, _) in enumerate(REGIONS, 4):
        stage = f'S_{chapter:02}'
        map_key = 'Map_' + theme
        final_group = f'WG_{chapter:02}_30'
        if name == 'Stage':
            base = next(r for r in rows if r['Key'] == 'S_03')
            result.append(dict(base, Key=stage, StageIndex=chapter, BattleMapKey=map_key,
                               UnlockStageKey=f'S_{chapter-1:02}', BgPath='StageBg/'+theme,
                               NameKey=stage+'_Name', DescKey=stage+'_Desc',
                               RecommendPower=base['RecommendPower'] + (chapter-3)*2000))
        elif name == 'BattleMap':
            base = next(r for r in rows if r['Key'] == 'Map_ShadowForest')
            result.append(dict(base, Key=map_key, BgPrefab='Map/'+map_key))
        elif name in ('StageDay', 'SurviveReward'):
            for row in rows:
                if row['StageKey'] != 'S_03':
                    continue
                copy = dict(row, StageKey=stage, Key=row['Key'].replace('_03_', f'_{chapter:02}_', 1))
                if name == 'StageDay':
                    for stat in ('HpMag', 'AtkMag'):
                        copy[stat] = round(row[stat] * (1 + (chapter-3) * 0.08))
                    if copy['WaveGroupKey'] == 'WG_03_30':
                        copy['WaveGroupKey'] = final_group
                result.append(copy)
        elif name == 'WaveGroup':
            for row in rows:
                if row['GroupKey'] != 'WG_03_30':
                    continue
                copy = deepcopy(row)
                copy.update(Key=row['Key'].replace('WG_03_30', final_group), GroupKey=final_group)
                if row['UnitKey'].startswith('8'):
                    copy['UnitKey'] = boss
                    copy.pop('UnitVariants', None)
                result.append(copy)
        elif name == 'Localization':
            result.extend([dict(Key=stage+'_Name', Ko=title), dict(Key=map_key+'_Name', Ko=title),
                           dict(Key=stage+'_Desc', Ko=title+'에서 늑대의 습격을 막아내세요.')])
    return result
