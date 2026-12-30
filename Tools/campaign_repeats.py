from collections import defaultdict
from copy import deepcopy
from math import exp, log


STAGES_PER_SET = 10
# Repeated sets alternate tighter and looser normal-wave spawn timing.
SPAWN_TIME_FACTORS = (0.96, 1.04, 0.94, 1.06, 0.92, 1.08, 0.90, 1.10, 0.88, 1.12, 0.86)


# 단축된 반복 지역의 첫 도전 성장에 맞춘 제안값 (스테이지, 적 배율, 권장 전투력).
# BalanceSimulator의 장비 교체 지점(28, 76) 전후는 별도로 보간한다.
ARRIVAL_CURVE = (
    (11, 1.08, 14700), (12, 1.09, 15000), (27, 1.24, 18000), (28, 1.51, 21000),
    (51, 1.99, 27500), (75, 2.71, 38000), (76, 3.00, 39000),
    (100, 4.06, 52500), (120, 4.80, 63000),
)


# 1지역은 원본이 첫 도전용으로 약해, 반복할 때 주변 지역과 비슷한 승률이 되도록 더 올린다 (제안값).
FIRST_REGION_BOOST = {11: 2.15, 21: 2.15, 31: 1.95, 41: 1.93, 51: 1.88, 61: 1.87, 71: 1.85, 81: 1.78, 91: 1.78, 101: 1.78, 111: 1.78}
# 마지막 날은 다음 지역 최종 보스보다 세지지 않는 선까지만 올린다.
FIRST_REGION_FINAL_CAP = {'HpMag': 1.95, 'AtkMag': 1.25}


# 후반 성장 제안값. 첫 영웅 장비 구간(76지역)부터 적용하며 이전 지역은 보존한다.
# 76~80지역에서 체력 보정을 25%에서 35%로 올린다. 첫 이틀은 기존 공격력 유지.
# 반복 묶음의 경계에서 클리어율이 급변하는 마지막 날만 보정한다.
# 체력, 공격력 순으로, 같은 묶음 내 보스 체력과 초당 피해 순서를 보존한다.
FINAL_BOSS_FACTORS = {
    76: (1.035, 1.030), 77: (1.020, 1.020),
    79: (0.967, 0.950), 80: (0.944, 0.935),
    81: (1.150, 1.075), 82: (1.030, 1.068),
    88: (0.975, 0.965), 89: (0.957, 0.920), 90: (0.941, 0.910),
    91: (1.150, 1.075), 92: (1.030, 1.068),
    99: (0.985, 0.955),
}


def tune_late_wave(index, day):
    if index < 76:
        return
    extra = min(0.35, 0.25 + (index - 76) * 0.025)
    # 반복 두 번째 지역의 일반 무리는 첫 도전 난이도가 유독 낮다. 보스 순서는 유지한다.
    if index % 10 == 2 and day['WaveRuleKey'] == 'WR_Normal':
        extra += 0.20
    day['HpMag'] = round(day['HpMag'] * (1 + extra))
    if day['Day'] > 2:
        day['AtkMag'] = round(day['AtkMag'] * (1 + extra * 0.45))
    if day['WaveRuleKey'] == 'WR_FinalBoss' and index in FINAL_BOSS_FACTORS:
        hp, atk = FINAL_BOSS_FACTORS[index]
        day['HpMag'] = round(day['HpMag'] * hp)
        day['AtkMag'] = round(day['AtkMag'] * atk)


def arrival(index):
    for (a, left, power), (b, right, end_power) in zip(ARRIVAL_CURVE, ARRIVAL_CURVE[1:]):
        if a <= index <= b:
            t = (index - a) / (b - a)
            return left + (right - left) * t, round((power + (end_power - power) * t) / 100) * 100
    raise ValueError(f'성장 곡선 누락: {index}')


def repeated_group(group_key, repeat):
    return f'WG_R{repeat + 1:02}_{group_key.removeprefix("WG_")}'


def repeat_campaign(name, rows):
    """Append stages 11–120 from the fully tuned first ten stages."""
    if name not in ('Stage', 'StageDay', 'SurviveReward', 'WaveGroup'):
        return rows

    additions = []
    if name == 'WaveGroup':
        groups = defaultdict(list)
        for row in rows:
            groups[row['GroupKey']].append(row)
        for repeat, factor in enumerate(SPAWN_TIME_FACTORS, 1):
            for group_key, group in groups.items():
                new_group = repeated_group(group_key, repeat)
                has_boss = any(row['UnitKey'].startswith('8') for row in group)
                for row in group:
                    copy = deepcopy(row)
                    copy.update(Key=new_group + row['Key'][len(group_key):], GroupKey=new_group)
                    if not has_boss:
                        for field in ('SpawnTime', 'SpawnInterval'):
                            copy[field] = round(row[field] * factor, 3)
                    additions.append(copy)
    else:
        for repeat in range(1, len(SPAWN_TIME_FACTORS) + 1):
            offset = repeat * STAGES_PER_SET
            for row in rows:
                if name == 'Stage':
                    index = row['StageIndex'] + offset
                    copy = dict(row, Key=f'S_{index:02}', StageIndex=index, UnlockStageKey=f'S_{index - 1:02}')
                    copy['RecommendPower'] = arrival(index)[1]
                    additions.append(copy)
                    continue

                stage_key = row['StageKey']
                index = int(stage_key[2:]) + offset
                copy = dict(row, StageKey=f'S_{index:02}',
                            Key=row['Key'].replace(f'_{stage_key[2:]}_', f'_{index:02}_', 1))
                if name == 'StageDay':
                    copy['WaveGroupKey'] = repeated_group(row['WaveGroupKey'], repeat)
                    base = arrival(index)[0]
                    boost = FIRST_REGION_BOOST.get(index, 1)
                    scale = base * boost
                    # 2지역은 첫 진입 때만 영웅·장비 성장이 한 단계 낮다.
                    if stage_key == 'S_02':
                        scale *= 1.30 if row['WaveRuleKey'] == 'WR_FinalBoss' else 1.50
                    for stat in ('HpMag', 'AtkMag'):
                        copy[stat] = round(row[stat] * scale)
                    if stage_key == 'S_01' and row['WaveRuleKey'] == 'WR_FinalBoss':
                        for stat, cap in FIRST_REGION_FINAL_CAP.items():
                            copy[stat] = round(row[stat] * base * min(boost, cap))
                    # 후반에도 첫 무리가 울타리를 바로 부수지 않도록 초반 이틀 공격력만 제한한다.
                    if row['Day'] <= 2:
                        cap = 48000 if row['Day'] == 1 else 62000
                        copy['AtkMag'] = min(copy['AtkMag'], cap)
                    tune_late_wave(index, copy)
                additions.append(copy)
    # 첫 스테이지에만 기존 1.10배 보정을 해제한다.
    if name == 'StageDay':
        for row in rows:
            if row['StageKey'] == 'S_01':
                for stat in ('HpMag', 'AtkMag'):
                    # 제안값. 1~9일차 조정만으로 첫 도전 패배가 10일차에 몰려 마지막 날만 추가 완화.
                    base = round(row[stat] / 1.10)
                    row[stat] = round(base * 0.79) if row['Day'] == 10 else base
    result = rows + additions
    if name == 'Stage':
        for stage in result:
            if stage['StageIndex'] > 1:
                stage['TotalDays'] = 15
    if name == 'StageDay':
        return extend_days(result)
    return result


def extend_days(rows):
    """제안값. 초입 10일은 그대로, 이후에는 10~14일차에 지역별 증원 부대를 넣는다."""
    by_stage = defaultdict(dict)
    for row in rows:
        by_stage[row['StageKey']][row['Day']] = row
    result = []
    for key, days in by_stage.items():
        if key == 'S_01':
            result.extend(days.values())
            continue
        result.extend(days[d] for d in range(1, 10))
        # 5일 정예, 8일 지역 선봉, 6·9일 일반 무리를 교차 배치한다. 기존 최종전은 맨 뒤로 옮긴다.
        pressure = 0.4 - 0.25 * max(0, int(key[2:]) - 80) / 40
        for day, source in enumerate((5, 8, 6, 5, 9), 10):
            template = days[source]
            row = dict(template, Key=f'SD_{key[2:]}_{day:02}', Day=day,
                       RunCoinReward=68 + 4 * (day - 10),
                       EventPoolKey='EP_BeforeBoss' if day == 14 else 'EP_Daily',
                       ClearChoiceGroup='CG_Normal' if day % 2 == 0 else '')
            row['HpMag'] = round(days[9]['HpMag'] * (1.02 + 0.04 * (day - 10)) * (1 + pressure))
            row['AtkMag'] = round(days[9]['AtkMag'] * (1.01 + 0.02 * (day - 10)) * (1 + pressure * .5))
            result.append(row)
        result.append(dict(days[10], Key=f'SD_{key[2:]}_15', Day=15))
    return result


def smooth_final_bosses(tables):
    """구간이 바뀌어도 다음 최종 보스의 최솟값이 직전 최댓값보다 높게 유지된다."""
    stages = {s['Key']: s['StageIndex'] for s in tables['Stage']}
    units = {u['Key']: u for u in tables['UnitData']}
    bosses = {w['GroupKey']: w for w in tables['WaveGroup'] if units[w['UnitKey']]['UnitType'] == 'Boss'}
    days = sorted((d for d in tables['StageDay'] if d['WaveRuleKey'] == 'WR_FinalBoss'),
                  key=lambda d: stages[d['StageKey']])
    # 제안값. 만분율 반올림 뒤에도 차이를 남기도록 역전 구간에 최소 0.25% 간격을 둔다.
    gap = 1.0025
    for stat in ('HpMag', 'AtkMag'):
        entries, blocks = [], []
        offset = 0.0
        # 새 묶음을 붙여도 이미 플레이 중인 1~100지역의 최종 보스는 바뀌지 않는다.
        for day in days[:100]:
            wave = bosses[day['WaveGroupKey']]
            variants = [units[k] for k in [wave['UnitKey']] + (wave.get('UnitVariants') or [])]
            raw = [u['MaxHP'] if stat == 'HpMag' else u['Attack'] * u['AttackSpeed'] / 10000
                   for u in variants]
            low = min(raw) * day[stat] / 10000
            entries.append((wave, low, offset))
            # 무작위 보스 간 편차와 목표 간격을 뺀 로그값에 단조 회귀를 적용한다.
            # 역전된 이웃만 묶어서 기존 수치 대비 비율 변화를 양쪽에 분산한다.
            blocks.append((log(low * wave[stat] / 10000) - offset, 1))
            while len(blocks) > 1:
                a, n = blocks[-2]
                b, m = blocks[-1]
                if a / n <= b / m:
                    break
                blocks[-2:] = [(a + b, n + m)]
            offset += log(gap * max(raw) / min(raw))

        rows = iter(entries)
        for total, count in blocks:
            for _ in range(count):
                wave, low, offset = next(rows)
                wave[stat] = round(exp(total / count + offset) * 10000 / low)

        last = 0
        for day in days[99:]:
            wave = bosses[day['WaveGroupKey']]
            variants = [units[k] for k in [wave['UnitKey']] + (wave.get('UnitVariants') or [])]
            raw = [u['MaxHP'] if stat == 'HpMag' else u['Attack'] * u['AttackSpeed'] / 10000
                   for u in variants]
            low = min(raw) * day[stat] / 10000
            wave[stat] = max(wave[stat], round(last * gap * 10000 / low))
            last = max(raw) * day[stat] * wave[stat] / 1e8
