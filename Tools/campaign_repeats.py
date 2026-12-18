from collections import defaultdict
from copy import deepcopy


STAGES_PER_SET = 10
# Repeated sets alternate tighter and looser normal-wave spawn timing.
SPAWN_TIME_FACTORS = (0.96, 1.04, 0.94, 1.06, 0.92, 1.08, 0.90, 1.10, 0.88)


def repeated_group(group_key, repeat):
    return f'WG_R{repeat + 1:02}_{group_key.removeprefix("WG_")}'


def repeat_campaign(name, rows):
    """Append stages 11–100 from the fully tuned first ten stages."""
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
                    additions.append(dict(row, Key=f'S_{index:02}', StageIndex=index,
                                          UnlockStageKey=f'S_{index - 1:02}'))
                    continue

                stage_key = row['StageKey']
                index = int(stage_key[2:]) + offset
                copy = dict(row, StageKey=f'S_{index:02}',
                            Key=row['Key'].replace(f'_{stage_key[2:]}_', f'_{index:02}_', 1))
                if name == 'StageDay':
                    copy['WaveGroupKey'] = repeated_group(row['WaveGroupKey'], repeat)
                additions.append(copy)
    # 반복 지역(S_11 등)은 기존 난이도 유지. 첫 스테이지에만 기존 1.10배 보정을 해제한다.
    if name == 'StageDay':
        for row in rows:
            if row['StageKey'] == 'S_01':
                for stat in ('HpMag', 'AtkMag'):
                    # 제안값. 1~9일차 조정만으로 첫 도전 패배가 10일차에 몰려 마지막 날만 추가 완화.
                    base = round(row[stat] / 1.10)
                    row[stat] = round(base * 0.79) if row['Day'] == 10 else base
    return rows + additions
