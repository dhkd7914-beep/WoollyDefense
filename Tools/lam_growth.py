"""v0.8 램 등급 · 스탯 · 램 모집 풀 · 램별 출정/소환 카드를 Tools/LamRoster.json 에 써 넣는다.

사용: python Tools/lam_growth.py [LamRoster.json 경로]
여러 번 실행해도 결과가 같다 (이 스크립트가 만드는 행은 지우고 다시 쓴다).
데이터 테이블(xlsx) 쪽 변경은 기획서 _생성스크립트/build_tables.py (MinionType.Grade · MinionLevel · AccountLevelExp · Lam_Box).
"""
import json
import os
import sys

PATH = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), 'LamRoster.json')

# 등급 · 역할 — 같은 등급 안에서는 근접 / 원거리 기본 공격력이 같고, 역할에 따라 조금씩 다르다.
GRADE_CRIT = {'Common': 500, 'Rare': 600, 'Epic': 700, 'Legendary': 800, 'Mythic': 1000}
# 유닛 키: (등급, 공격력, 이름, 기본 편성 여부)
LAMS = {
    '10101_MeeLam':      ('Common', 21),     # 근접 · 박치기 기절
    '10102_BowLam':      ('Common', 14),     # 원거리 · 밀어내기
    '10103_WizLam':      ('Common', 14),     # 원거리 · 둔화 파동
    '10104_MedicLam':    ('Common', 14),     # 울타리 수리 · 영웅 회복
    '10201_SwordLam':    ('Common', 23),     # 근접 딜러 · 관통 검기
    '10202_DancerLam':   ('Rare', 24),
    '10203_SlingLam':    ('Rare', 16),
    '10204_RobeLam':     ('Rare', 16),
    '10301_TankLam':     ('Rare', 24),
    '10302_BoomLam':     ('Rare', 24),
    '10303_DeliveryLam': ('Epic', 18),
    '10304_WitchLam':    ('Epic', 18),
    '10401_DarkLam':     ('Epic', 27),
    '10403_WindLam':     ('Epic', 18),
    '10402_ShadowLam':   ('Legendary', 30),
    '10501_IdolLam':     ('Legendary', 20),
    '10502_AngelLam':    ('Legendary', 20),
    '10503_ArcLam':      ('Legendary', 20),
    '10601_GoddessLam':  ('Mythic', 23),
    '10602_PaladinLam':  ('Mythic', 35),
}
GUN = '20003_GunSheep'   # 뱅뱅 양 — xlsx(Character.xlsx) 쪽 유닛, 일반 등급
GRADE_TAGS = {'Common', 'Uncommon', 'Rare', 'Unique', 'Epic', 'Legendary', 'Mythic'}

# 기존 xlsx 카드 (이름이 이미 있는 것) — 유닛 키 → (출정 카드, 소환 카드, 1성 소환 효과, 2마리 소환 효과, 공격력 효과)
EXISTING = {
    '10201_SwordLam': ('CH_S_Sword', 'CH_N_SU_Sword', 'RE_Summon_Sword_1', 'RE_Summon_Sword_2x', 'RE_TypeAtk_Sword_20'),
    '10102_BowLam': ('CH_S_Bow', 'CH_N_SU_Bow', 'RE_Summon_Bow_1', 'RE_Summon_Bow_2x', 'RE_TypeAtk_Bow_20'),
    GUN: ('CH_S_Gun', 'CH_N_SU_Gun', 'RE_Summon_Gun_1', 'RE_Summon_Gun_2x', 'RE_TypeAtk_Gun_20'),
    '10104_MedicLam': (None, 'CH_N_SU_Medic', 'RE_Summon_Medic_1', None, None),
    '10103_WizLam': (None, 'CH_N_SU_Mage', 'RE_Summon_Mage_1', None, None),
}
MARK = '__v08'   # 이 스크립트가 만든 행 표시 (Key 접두사로 구분)


def main():
    with open(PATH, encoding='utf-8') as f:
        d = json.load(f)
    loc = {r['Key']: r for r in d['Localization']}
    names = {u['Key']: loc.get(u['NameKey'], {}).get('Ko', u['Key']) for u in d['UnitData']}
    names[GUN] = '뱅뱅 양'

    # 대장 양만 기본 지급. 추가 영웅은 영웅 모집에서 획득한다.
    for row in d['HeroUnlock']:
        if row['HeroKey'] in ('10004_MeeNecro', '10005_BlackMeadow', '10006_MeeSnow'):
            row.update(UnlockType='Gacha', ConditionKey='', MaterialKey='', MaterialValue=0)

    # ---- 유닛 스탯 · 등급 태그
    for u in d['UnitData']:
        if u['Key'] not in LAMS:
            continue
        grade, atk = LAMS[u['Key']]
        u['Attack'] = atk
        u['CriticalChance'] = GRADE_CRIT[grade]
        u['Tag'] = [t for t in u['Tag'] if t not in GRADE_TAGS] + [grade]

    # ---- MinionType 등급 · 균등 가중치
    for m in d['MinionType']:
        if m['MinionKey'] in LAMS:
            m['Grade'] = LAMS[m['MinionKey']][0]
            m['SummonWeight'] = 1000
    tag_of = {m['MinionKey']: m['SkillTag'] for m in d['MinionType']}
    tag_of[GUN] = 'Gun'

    # ---- 이 스크립트가 만든 행 지우기
    d['EquipGacha'] = [r for r in d.get('EquipGacha', []) if not r['Key'].startswith('Lam_Box_')]
    d['Choice'] = [r for r in d.get('Choice', []) if not r['Key'].startswith(('CH_S_L_', 'CH_N_SU_L_'))]
    d['RunEffect'] = [r for r in d.get('RunEffect', []) if not r['Key'].startswith('RE_L_')]
    made_loc = set()

    def text(key, ko):
        made_loc.add(key)
        loc[key] = {'Key': key, 'Ko': ko}

    # ---- 램 모집 풀 — 등급 안 균등
    pool_units = [(GUN, 'Common')] + [(k, v[0]) for k, v in LAMS.items()]
    for unit, grade in pool_units:
        tag = tag_of[unit]
        d['EquipGacha'].append({'Key': f'Lam_Box_{grade[0]}_{tag}', 'GroupKey': 'Lam_Box', 'GradeGroupKey': 'Grade_Lam',
                                'GachaGrade': grade, 'RewardType': 'Item', 'RewardKey': 'MinionCard_' + unit,
                                'RewardValue': 1, 'RewardRate': 1000})

    # ---- 램별 출정 · 소환 카드 (편성에 있을 때만 나옴 — ChoiceTree.Eligible: 편성 = Loadout.UnlockedMinions)
    def effect(key, etype, target, ref, count, stat, apply_, value, chip_color, chip):
        d['RunEffect'].append({'Key': key, 'EffectType': etype, 'Target': target, 'StatType': stat, 'ApplyType': apply_,
                               'Value': value, 'DurationDays': 0, 'RefKey': ref, 'Star': 1 if etype == 'SummonMinion' else 0,
                               'Count': count, 'ScaleByDay': False, 'ChipColor': chip_color, 'ChipTextKey': 'Chip_' + key})
        text('Chip_' + key, chip)
        text(key + '_Name', chip)

    def card(key, pool, tag, weight, max_pick, effects, tag_text, name, desc):
        # Family = 기술 트리 계열 — 트리가 있는 계열(EXISTING)만, 고유 기술만 있는 램은 비움
        fam = tag if any(tag_of.get(u) == tag for u in EXISTING) else ''
        d['Choice'].append({'Key': key, 'PoolKey': pool, 'Category': 'Summon', 'TagTarget': tag, 'Family': fam, 'Tier': 0,
                            'Weight': weight, 'MaxPick': max_pick, 'RequireHeroClass': '', 'RequireOnField': '',
                            'RequireMinStar': 0, 'RequireChoices': [], 'RequireAnyChoices': [], 'ExcludeChoices': [],
                            'ReplaceSkills': [], 'SkillKey': '', 'EffectKeys': effects, 'CardTagText': tag_text,
                            'NameKey': 'Name_' + key, 'DescKey': 'Desc_' + key, 'IconPath': ''})
        text('Name_' + key, name)
        text('Desc_' + key, desc)

    for unit, grade in pool_units:
        tag, nm = tag_of[unit], names[unit]
        ex = EXISTING.get(unit, (None, None, None, None, None))
        cls = tag
        s1 = ex[2] or f'RE_L_Summon_{cls}_1'
        s2 = ex[3] or f'RE_L_Summon_{cls}_2x'
        atk = ex[4] or f'RE_L_TypeAtk_{cls}_20'
        if not ex[2]:
            effect(s1, 'SummonMinion', 'Minion', unit, 1, '', '', 0, 'green', f'{nm} 1성 소환')
        if not ex[3]:
            effect(s2, 'SummonMinion', 'Minion', unit, 2, '', '', 0, 'green', f'{nm} 1성 ×2')
        if not ex[4]:
            effect(atk, 'StatMod', tag, '', 0, 'MinionAttack', 'Rate', 2000, 'blue', f'{nm} 공격력 +20%')
        if not ex[0]:
            card(f'CH_S_L_{cls}', 'PL_Start', tag, 1000, 1, [s2, atk], '출정', f'{nm} 2마리', f'1성 {nm} 2마리 + {nm} 공격력 +20%')
        if not ex[1]:
            card(f'CH_N_SU_L_{cls}', 'PL_Normal', tag, 250, 999, [s1], '소환', f'{nm} 합류', f'1성 {nm} 1마리 — {nm} 기술이 열림')

    d['Localization'] = sorted(loc.values(), key=lambda r: r['Key'])
    with open(PATH, 'w', encoding='utf-8') as f:
        json.dump(d, f, ensure_ascii=False, indent=1)
        f.write('\n')
    print(f'lam_growth: {len(pool_units)} pool rows, {sum(1 for c in d["Choice"] if c["Key"].startswith(("CH_S_L_", "CH_N_SU_L_")))} cards, '
          f'{sum(1 for r in d["RunEffect"] if r["Key"].startswith("RE_L_"))} effects')


if __name__ == '__main__':
    main()
