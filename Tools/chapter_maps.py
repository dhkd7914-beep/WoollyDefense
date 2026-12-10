"""Campaign extensions shared by the table exporter and the tilemap builder."""
from copy import deepcopy


# Proposed encounter multipliers (10,000 = 1x). The same unit can appear in other regions.
# Each tuple holds the day-15 HP, final HP and final attack magnitudes.
REGIONAL_BOSS_MAG = {
    '80006_OakCrown':       (14500, 26100, 16100),   # 2026-12-08 26100·16100: 최종 보스 초당 피해가 지역 순서대로 오르게 (사용자 결정 '순서대로 맞춤')
    '80008_StormMask':      (16400, 29000, 12800),
    '80009_SiegeWolf':      (7400,  12000,  8700),
    '80010_MoonOracle':     (8600,  14100, 10000),
    '80012_PlagueWolf':     (4450,   7350,  7600),
    '80011_MagmaWolf':      (8800,  14500, 10000),
    '80014_BlackHoodRider': (4600,   7350,  9000),
}

# 14일 · 하루 3회 · 회당 10분 기준 제안값. 보스가 나오는 해당 웨이브에만 적용한다.
# 각 값은 기존 일차별 적 체력·공격력의 백분율이다.
PLC_BOSS_WAVE_PERCENT = {
    (2, 15): (82, 84),
    (3, 30): (87, 89),
    **{(chapter, 25): (90, 88) for chapter in range(3, 11)},
}

# 2026-12-08 사용자 결정 '다 적정 수준으로 난이도를 낮춰봐' · 목표 '첫 도전 승률 40~50%'.
# 값은 Claude 제안값: 그 지역에 처음 왔을 때의 성장(BalanceSimulator.RunArrivalBatch 가정)으로 자동 런 12판 × 열린 영웅을 돌려
# 승률이 45% 근처가 되는 배율을 골랐다. 그 지역 모든 날의 늑대 체력·공격력에 곱한다 (1.0 = 그대로). 1지역은 '너무 쉽다'(사용자) 해서 올림.
REGION_DIFFICULTY = {1: 1.10, 2: 0.82, 3: 0.74, 4: 0.61, 5: 0.83, 6: 0.83, 7: 0.95}

# 2026-12-08 사용자 요청 '소환을 더 빠르게 · 마리 수를 늘리고 · 전투 시간을 조금 줄이자' (한 마리씩 나오는 것을 기다리는 시간이 길다).
# 모든 스테이지 · 모든 웨이브에 적용한다. 값은 Claude 제안값.
SPAWN_TIME_SCALE = 0.6       # 등장 시각 · 간격 — 마지막 늑대가 40% 일찍 나온다
WOLF_COUNT_SCALE = 1.3       # 일반 늑대(70xxx) 마리 수. 정예 · 보스는 그대로. 늘어난 무리도 같은 시간 안에 다 나온다
WAVE_DURATION = {'WR_Normal': 34, 'WR_Elite': 38, 'WR_Boss': 52, 'WR_FinalBoss': 65}   # 제한 시간 (전 40 · 45 · 60 · 75초)

# 30일 지역이 공유하는 11일차 이후 일반 웨이브. 5일 단위 보스전은 별도 편성이다.
PLC_REINFORCEMENT_GROUPS = {f'WG_03_{day:02}' for day in range(11, 30) if day % 5 != 0}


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
                    _, final_hp, final_attack = REGIONAL_BOSS_MAG[boss]
                    copy.update(UnitKey=boss, HpMag=final_hp, AtkMag=final_attack)
                    if boss == '80014_BlackHoodRider':
                        # Close the long opening stretch of Iron Keep before slowing to normal speed.
                        copy['RushDist'] = 5.0
                    copy.pop('UnitVariants', None)
                result.append(copy)
        elif name == 'Localization':
            result.extend([dict(Key=stage+'_Name', Ko=title), dict(Key=map_key+'_Name', Ko=title),
                           dict(Key=stage+'_Desc', Ko=title+'에서 늑대의 습격을 막아내세요.')])
    return tune_campaign(name, result)

# Intermediate encounters foreshadow each region's final wave. Formation is the day-eight vanguard.
CHAPTER_ENCOUNTERS = [
    ('70003_ArmorWolf', '71003_BriarWolf', 'EquipScroll_Armor'),
    ('70002_SwiftWolf', '71002_RimeWolf', 'EquipScroll_Ring'),
    ('70003_ArmorWolf', '71004_CopperWolf', 'EquipScroll_Weapon'),
    ('70002_SwiftWolf', '71005_DuskWolf', 'EquipScroll_Necklace'),
    ('70001_Wolf', '71003_BriarWolf', 'EquipScroll_Armor'),
    ('70002_SwiftWolf', '71006_EmberWolf', 'EquipScroll_Weapon'),
    ('70003_ArmorWolf', '71004_CopperWolf', 'EquipScroll_Necklace'),
]


def tune_campaign(name, rows):
    if name == 'StageDay':
        for r in rows:
            chapter = int(r['StageKey'][2:])
            day = r['Day']
            if chapter >= 3:
                # Ease the transition to thirty days. Later maps retain their relative scaling.
                ramp = min(1, max(0, (day - 3) / 20))
                for field, reduction in [('HpMag', 0.39), ('AtkMag', 0.38)]:
                    transition = 0.18 if chapter == 3 else -0.035 if chapter == 4 else 0
                    r[field] = round(r[field] * (1 - (reduction + transition) * ramp))
            if (chapter, day) in PLC_BOSS_WAVE_PERCENT:
                hp, attack = PLC_BOSS_WAVE_PERCENT[chapter, day]
                r['HpMag'] = round(r['HpMag'] * hp / 100)
                r['AtkMag'] = round(r['AtkMag'] * attack / 100)
            if chapter >= 4 and day in (8, 15):
                r['WaveGroupKey'] = f'WG_{chapter:02}_{day:02}'
            if chapter in REGION_DIFFICULTY:
                for field in ('HpMag', 'AtkMag'):
                    r[field] = round(r[field] * REGION_DIFFICULTY[chapter])
    elif name == 'Stage':
        for s in rows:
            chapter = s['StageIndex']
            if chapter >= 3:
                s['RecommendPower'] = 27000 + (chapter - 3) * 3200
            if chapter >= 4:
                s['FirstClearReward'] = f'RW_S_{chapter:02}_First'
                s['ClearReward'] = f'RW_S_{chapter:02}_Clear'
                s['ClearAccountExp'] = 50 + (chapter - 3) * 5
    elif name == 'WaveGroup':
        for r in rows:
            if r['GroupKey'] in PLC_REINFORCEMENT_GROUPS and r['SpawnCount'] > 1:
                r['SpawnInterval'] = round(r['SpawnInterval'] * 0.82, 2)
        # 이 웨이브들은 늑대 본대가 중간 보스로 바뀌므로 날쌘 호위에 4마리를 더한다.
        for r in rows:
            if r['GroupKey'] in ('WG_02_07', 'WG_03_07', 'WG_03_15', 'WG_03_25') and r['UnitKey'] == '70002_SwiftWolf':
                count = r['SpawnCount']
                r['SpawnCount'] = count + 4
                r['SpawnInterval'] = round(0.85 * r['SpawnInterval'] * (count - 1) / (count + 3), 2)
        originals = list(rows)
        for chapter, (vanguard, elite, _) in enumerate(CHAPTER_ENCOUNTERS, 4):
            for day in (8, 15):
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
                    if day == 15 and old['UnitKey'].startswith('71'):
                        r.update(UnitKey=elite, SpawnTime=9+chapter%4, SpawnCount=1+chapter//7)
                        r.pop('UnitVariants', None)
                    if day == 15 and old['UnitKey'].startswith('8'):
                        boss = REGIONS[chapter-4][3]
                        preview_hp, _, _ = REGIONAL_BOSS_MAG[boss]
                        r.update(UnitKey=boss, HpMag=preview_hp, AtkMag=6200)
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
                if r['ContentKey'] == focus:
                    r['Amount'] += 2 + chapter-3
                rows.append(r)
    elif name == 'GameRule' and not any(r['Key'] == 'RunTelemetryEndpoint' for r in rows):
        sample = next(r for r in rows if r['Key'] == 'AdMobAppIdAndroid')
        rows.append(dict(sample, Key='RunTelemetryEndpoint', StrValue=''))
    elif name == 'Mission':
        for r in rows:
            if r['Key'] == 'MS_D_All':
                r['Target'] = 5
    return rows
