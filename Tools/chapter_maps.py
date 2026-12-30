"""Campaign extensions shared by the table exporter and the tilemap builder."""
from copy import deepcopy


# 10일 편성 제안값. 첫 도전 승률 40~50% 기준으로 일반 무리와 최종 보스를 별도로 조정한다.
# 1지역은 기존 10일 곡선 유지. 2~10지역은 짧아진 성장 구간과 맵별 사거리 차이를 반영한다.
REGION_DIFFICULTY = (1.10, 0.81, 0.84, 1.18, 1.21, 0.78, 0.93, 0.93, 0.80, 0.73)

# 최종 보스 개체의 체력·공격력 배율 (만분율). 지역에 따라 달라지는 기본 능력치를 보정한다.
FINAL_BOSS_MAG = {
    '80002_GreyWolfKing':   (7600,  7000),
    '80013_EclipseWolf':    (4500,  5200),
    '80006_OakCrown':      (16300, 11700),
    '80008_StormMask':     (18300, 11600),
    '80009_SiegeWolf':      (8000,  7800),
    '80010_MoonOracle':     (9300,  8200),
    '80012_PlagueWolf':     (4800,  5800),
    '80011_MagmaWolf':      (9200,  8200),
    '80014_BlackHoodRider': (4800,  6200),
}

# 2026-12-08 사용자 요청 '소환을 더 빠르게 · 마리 수를 늘리고 · 전투 시간을 조금 줄이자' (한 마리씩 나오는 것을 기다리는 시간이 길다).
# 모든 스테이지 · 모든 웨이브에 적용한다. 값은 Claude 제안값.
SPAWN_TIME_SCALE = 0.6       # 등장 시각 · 간격 — 마지막 늑대가 40% 일찍 나온다
WOLF_COUNT_SCALE = 1.3       # 일반 늑대(70xxx) 마리 수. 정예 · 보스는 그대로. 늘어난 무리도 같은 시간 안에 다 나온다
WAVE_DURATION = {'WR_Normal': 34, 'WR_Elite': 38, 'WR_Boss': 52, 'WR_FinalBoss': 65}   # 제한 시간 (전 40 · 45 · 60 · 75초)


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
        final_group = f'WG_{chapter:02}_10'
        if name == 'Stage':
            base = next(r for r in rows if r['Key'] == 'S_03')
            result.append(dict(base, Key=stage, StageIndex=chapter, BattleMapKey=map_key,
                               UnlockStageKey=f'S_{chapter-1:02}', BgPath='StageBg/'+theme,
                               NameKey=stage+'_Name', DescKey=stage+'_Desc'))
        elif name == 'BattleMap':
            base = next(r for r in rows if r['Key'] == 'Map_ShadowForest')
            result.append(dict(base, Key=map_key, BgPrefab='Map/'+map_key))
        elif name in ('StageDay', 'SurviveReward'):
            for row in rows:
                if row['StageKey'] != 'S_03':
                    continue
                copy = dict(row, StageKey=stage, Key=row['Key'].replace('_03_', f'_{chapter:02}_', 1))
                if name == 'StageDay':
                    if copy['WaveGroupKey'] == 'WG_03_10':
                        copy['WaveGroupKey'] = final_group
                result.append(copy)
        elif name == 'WaveGroup':
            for row in rows:
                if row['GroupKey'] != 'WG_03_10':
                    continue
                copy = deepcopy(row)
                copy.update(Key=row['Key'].replace('WG_03_10', final_group), GroupKey=final_group)
                if row['UnitKey'].startswith('8'):
                    copy['UnitKey'] = boss
                    if boss == '80014_BlackHoodRider':
                        # Close the long opening stretch of Iron Keep before slowing to normal speed.
                        copy['RushDist'] = 5.0
                    copy.pop('UnitVariants', None)
                elif chapter in (4, 5):
                    # 이동 거리가 긴 두 지역은 최종전 호위가 울타리에 닿기 전에 전멸하지 않게 보정한다.
                    copy['HpMag'] = 11500
                result.append(copy)
        elif name == 'Localization':
            result.extend([dict(Key=stage+'_Name', Ko=title), dict(Key=map_key+'_Name', Ko=title),
                           dict(Key=stage+'_Desc', Ko=title+'에서 늑대의 습격을 막아내세요.')])
    return tune_campaign(name, result)

# 지역별 8일차 선봉, 5일차 정예, 클리어 보상에 포함할 장비 주문서.
CHAPTER_ENCOUNTERS = [
    ('70003_ArmorWolf', '71003_BriarWolf', 'EquipScroll_Armor'),
    ('70002_SwiftWolf', '71002_RimeWolf', 'EquipScroll_Ring'),
    ('70003_ArmorWolf', '71004_CopperWolf', 'EquipScroll_Weapon'),
    ('70002_SwiftWolf', '71005_DuskWolf', 'EquipScroll_Necklace'),
    ('70001_Wolf', '71003_BriarWolf', 'EquipScroll_Armor'),
    ('70002_SwiftWolf', '71006_EmberWolf', 'EquipScroll_Weapon'),
    ('70003_ArmorWolf', '71004_CopperWolf', 'EquipScroll_Necklace'),
]


# 4~10지역의 7일차 중간 보스와 개체별 체력·공격력 배율 (만분율)
MID_BOSSES = [
    ('80001_WolfChief',  8400, 8900),
    ('80007_GlacierWolf',4100, 6700),
    ('80005_FangFist',  10000, 9900),
    ('80003_ShadowWolfLord', 2500, 4500),
    ('80010_MoonOracle', 5100, 7100),
    ('80009_SiegeWolf',  4500, 7000),
    ('80003_ShadowWolfLord', 2700, 4800),
]


def tune_campaign(name, rows):
    if name == 'StageDay':
        for r in rows:
            chapter = int(r['StageKey'][2:])
            day = r['Day']
            if chapter >= 4 and day in (5, 7, 8):
                r['WaveGroupKey'] = f'WG_{chapter:02}_{day:02}'
            # 3지역 이후 최종전은 공통 배율과 FINAL_BOSS_MAG로 지역 순서대로 강해진다.
            scale = REGION_DIFFICULTY[chapter - 1]
            if chapter >= 3 and r['WaveRuleKey'] == 'WR_FinalBoss':
                scale = REGION_DIFFICULTY[2]
            for field in ('HpMag', 'AtkMag'):
                r[field] = round(r[field] * scale)
    elif name == 'Stage':
        for s in rows:
            chapter = s['StageIndex']
            if chapter == 2:
                s['RecommendPower'] = 10000
            if chapter >= 3:
                s['RecommendPower'] = 13000 + (chapter - 3) * 200
            if chapter >= 4:
                s['FirstClearReward'] = f'RW_S_{chapter:02}_First'
                s['ClearReward'] = f'RW_S_{chapter:02}_Clear'
                s['ClearAccountExp'] += (chapter - 3) * 5
    elif name == 'WaveGroup':
        for r in rows:
            if r['GroupKey'].endswith('_10') and r['UnitKey'] in FINAL_BOSS_MAG:
                r['HpMag'], r['AtkMag'] = FINAL_BOSS_MAG[r['UnitKey']]
        originals = list(rows)
        for chapter, (vanguard, elite, _) in enumerate(CHAPTER_ENCOUNTERS, 4):
            for day in (5, 7, 8):
                group = f'WG_03_{day:02}'
                for old in (r for r in originals if r['GroupKey'] == group):
                    r = deepcopy(old)
                    r['GroupKey'] = f'WG_{chapter:02}_{day:02}'
                    r['Key'] = old['Key'].replace(group, r['GroupKey'])
                    if day == 8 and old['Key'].endswith('_1'):
                        count = 5 + chapter // 2
                        interval = 1.0 + (chapter % 3) * 0.25
                        r.update(UnitKey=vanguard, SpawnCount=count + 5,
                                 SpawnInterval=round(0.85 * interval * (count - 1) / (count + 4), 2), RushDist=12.0)
                    if day == 5 and old['UnitKey'].startswith('71'):
                        r.update(UnitKey=elite, SpawnTime=9+chapter%4, SpawnCount=1+chapter//7)
                        r.pop('UnitVariants', None)
                    if day == 7 and old['UnitKey'].startswith('8'):
                        # 기존 후반 보스도 중간 보스로 남기되 최종전보다 약하게 배치한다.
                        unit, hp, attack = MID_BOSSES[chapter - 4]
                        r.update(UnitKey=unit, HpMag=hp, AtkMag=attack)
                        r.pop('UnitVariants', None)
                    rows.append(r)
        for r in rows:
            r['SpawnTime'] = round(r['SpawnTime'] * SPAWN_TIME_SCALE, 2)
            count = r['SpawnCount']
            span = r['SpawnInterval'] * max(0, count - 1) * SPAWN_TIME_SCALE
            if r['UnitKey'].startswith('70') and count > 1:
                count = round(count * WOLF_COUNT_SCALE)
                r['SpawnCount'] = count
            r['SpawnInterval'] = round(span / (count - 1), 2) if count > 1 else round(r['SpawnInterval'] * SPAWN_TIME_SCALE, 2)
    elif name == 'WaveRule':
        for r in rows:
            if r['Key'] in WAVE_DURATION:
                r['Duration'] = WAVE_DURATION[r['Key']]
    elif name == 'Reward':
        originals = list(rows)
        for chapter, (_, _, focus) in enumerate(CHAPTER_ENCOUNTERS, 4):
            for old in originals:
                if old['GroupKey'] not in ('RW_S_03_Clear', 'RW_S_03_First'):
                    continue
                # 특정 지역의 영웅 해금 조각은 후속 지역의 최초 보상에 복제하지 않는다.
                if old['GroupKey'] == 'RW_S_03_First' and old['ContentKey'].startswith('HeroShard_'):
                    continue
                r = dict(old, Key=old['Key'].replace('S_03', f'S_{chapter:02}'),
                         GroupKey=old['GroupKey'].replace('S_03', f'S_{chapter:02}'))
                if r['ContentKey'] in ('Gold', 'Gem'):
                    r['Amount'] = round(r['Amount'] * (1 + (chapter-3) * 0.08))
                if old['GroupKey'] == 'RW_S_03_Clear' and r['ContentKey'] == focus:
                    r['Amount'] += 2 * (2 + chapter-3)
                rows.append(r)
    elif name == 'GameRule' and not any(r['Key'] == 'RunTelemetryEndpoint' for r in rows):
        sample = next(r for r in rows if r['Key'] == 'AdMobAppIdAndroid')
        rows.append(dict(sample, Key='RunTelemetryEndpoint', StrValue=''))
    elif name == 'Mission':
        for r in rows:
            if r['Key'] == 'MS_D_All':
                r['Target'] = 5
    return rows
