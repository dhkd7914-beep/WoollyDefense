# -*- coding: utf-8 -*-
"""
Woolly Defense 데이터 테이블 추출 툴
  xlsx (D:\\기획서\\WoollyDefense_DataTable) -> Assets/WoollyDefense/Resources/Data/*.json
                                           -> Assets/WoollyDefense/Scripts/Data/TableRows.g.cs

테이블 규칙 (00_테이블구조_가이드.xlsx)
  1행 Key / 2행 타입 / 3행 설명 / 4행 비움 / 5행부터 데이터
  타입 none = 추출하지 않는 작업자용 컬럼, 시트 이름이 __ 로 시작하면 기획 전용
  리스트 = 쉼표 + 공백 구분

사용법
  python Tools/xlsx2json.py [데이터테이블 폴더]
수식 칸은 Excel 캐시 값을 읽으므로, 수정 후 Excel에서 한 번 저장해 주세요.
"""
import sys, os, json, re
import openpyxl
from chapter_maps import extend_table
from campaign_repeats import repeat_campaign, smooth_final_bosses
from economy import apply_economy, TEXT as ECONOMY_TEXT

SRC = sys.argv[1] if len(sys.argv) > 1 else r'D:\기획서\WoollyDefense_DataTable'
PROJ = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_JSON = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Resources', 'Data')
OUT_CS = os.path.join(PROJ, 'Assets', 'WoollyDefense', 'Scripts', 'Data', 'TableRows.g.cs')

CS_TYPES = {'string': 'string', 'int': 'int', 'long': 'long', 'float': 'float',
            'bool': 'bool', 'string[]': 'string[]', 'int[]': 'int[]'}

# 작업자용(none) 컬럼의 한국어 원문을 텍스트 키로 내보내는 규칙.
#   (대상, 원문 컬럼, 가공)  대상이 컬럼 이름이면 그 칸 값이 키, '@{Col}_Suffix' 면 합성 키
def short_name(s):
    for sep in (' (', ' — ', ' - '):
        if sep in s:
            s = s.split(sep)[0]
    return s.strip()

LOC_RULES = {
    'UnitData':      [('NameKey', '검색용 이름', None), ('DescKey', '__메모', None)],
    'HeroAbility':   [('@{Key}_Name', '검색용 이름', None), ('DescKey', '__설명', None)],
    'MinionType':    [('@{Key}_Name', '검색용 이름', None), ('@{Key}_Desc', '__설명', None)],
    'PassiveSkill':  [('NameKey', '검색용 이름', None), ('DescKey', '__설명', None)],
    'BuffEffect':    [('BuffEffectName', '검색용 이름', None), ('BuffEffectDesc', '__설명', None)],
    'Event':         [('@{Key}_Name', '검색용 이름', None), ('LogTextKey', '__로그문구', None)],
    'RunEffect':     [('@{Key}_Name', '검색용 이름', None), ('ChipTextKey', '__칩문구', None)],
    'EventShopGroup':[('@{ShopGroupKey}_Name', '검색용 이름', None)],
    'EventScene':    [('@{Key}_Name', '검색용 이름', None), ('TitleKey', '__제목', None), ('DescKey', '__설명문구', None)],
    'EventSceneOption': [('TextKey', '__버튼문구', None)],
    'EventSceneOutcome': [('TextKey', '__결과문구', None), ('LabelKey', '__짧은이름', None)],
    'ChoiceGroup':   [('@{Key}_Name', '검색용 이름', None)],
    'Choice':        [('NameKey', '검색용 이름', None), ('DescKey', '__카드설명', None)],
    'Stage':         [('NameKey', '검색용 이름', None)],
    'BattleMap':     [('@{Key}_Name', '검색용 이름', None)],
    'Equip':         [('NameKey', '검색용 이름', short_name), ('DescKey', '__스킬설명', None),
                      ('@{FamilyKey}_Name', '검색용 이름', short_name)],
    'EquipSlotInfo': [('@{EquipSlot}_Name', '검색용 이름', None)],
    'Item':          [('NameKey', '메모', short_name), ('DescKey', '메모', None)],
    'Talent':        [('@{Key}_Name', '검색용 이름', None), ('@{Key}_Desc', '__설명', None)],
    'HeroTraining':  [('@{Key}_Name', '검색용 이름', None)],
    'ShopProduct':   [('ProductNameKey', '검색용 이름', None), ('@{Key}_Desc', '__설명', None)],
    'AdPlacement':   [('@{Key}_Name', '검색용 이름', None)],
    'Mission':       [('NameKey', '검색용 이름', None), ('@{Key}_Desc', '__설명', None)],
    'GachaProduct':  [('ProductNameKey', '검색용 이름', None)],
    'GachaGroup':    [('@{GroupKey}_Name', '검색용 이름', None), ('@{GroupKey}_Desc', '__설명', None)],
    'HeroAwaken':    [('@Awaken_{Step}_Desc', '__설명', None)],
}


def cell_str(v):
    if v is None:
        return ''
    if isinstance(v, float) and v.is_integer():
        return str(int(v))
    return str(v).strip()


def convert(v, t):
    s = cell_str(v)
    if t == 'string':
        return s
    if t in ('int', 'long'):
        if s == '':
            return 0
        try:
            return int(round(float(s)))
        except ValueError:
            raise ValueError(f'int 변환 실패: {s!r}')
    if t == 'float':
        return float(s) if s != '' else 0.0
    if t == 'bool':
        if isinstance(v, bool):
            return v
        return s.lower() in ('true', '1', 'yes', 'y')
    if t == 'string[]':
        return [x.strip() for x in s.split(',') if x.strip() != ''] if s else []
    if t == 'int[]':
        return [int(round(float(x))) for x in s.split(',') if x.strip() != ''] if s else []
    raise ValueError(f'알 수 없는 타입 {t}')


def read_sheet(ws):
    rows = list(ws.iter_rows(values_only=True))
    if len(rows) < 2:
        return None
    keys = [cell_str(k) for k in rows[0]]
    types = [cell_str(t) for t in rows[1]]
    cols = []
    none_cols = {}
    for i, (k, t) in enumerate(zip(keys, types)):
        if not k:
            continue
        if t == 'none':
            none_cols[k] = i
            continue
        if t not in CS_TYPES:
            continue
        cols.append((i, k, t))
    if not cols:
        return None
    data = []
    raw = []
    for r in rows[4:]:
        if r is None:
            continue
        first = r[cols[0][0]] if cols[0][0] < len(r) else None
        if cell_str(first) == '':
            continue
        obj = {}
        for i, k, t in cols:
            v = r[i] if i < len(r) else None
            obj[k] = convert(v, t)
        data.append(obj)
        raw.append({k: (cell_str(r[i]) if i < len(r) else '') for k, i in none_cols.items()})
    return cols, data, raw


# Legacy workbook IDs remain readable until the source workbooks are retired.
MINION_REPLACEMENTS = {
    '20001_SwordSheep': ('10201_SwordLam', 'Sword', 'SwordLam', '검사 양', '소드램'),
    '20002_BowSheep': ('10102_BowLam', 'Bow', 'BowLam', '궁수 양', '보우램'),
    '20004_MedicSheep': ('10104_MedicLam', 'Medic', 'MedicLam', '메딕 양', '메에딕램'),
    '20005_MageSheep': ('10103_WizLam', 'Mage', 'WizLam', '마법사 양', '위즈램'),
}

def current_minion_text(text):
    for _, _, _, old_name, new_name in MINION_REPLACEMENTS.values():
        text = text.replace(old_name, new_name)
    return text

def current_minion_row(table, row):
    for old, (new, tag, new_tag, _, _) in MINION_REPLACEMENTS.items():
        if ((table == 'UnitData' and row['Key'] == old)
            or (table == 'MinionType' and row['MinionKey'] == old)
            or (table == 'Item' and row['Key'] == 'MinionCard_' + old)
            or (table == 'Reward' and row['ContentKey'] == 'MinionCard_' + old
                and row['GroupKey'] in ('RW_Gacha_Card_Normal', 'RW_Gacha_Card_Premium'))
            or (table == 'Localization' and old in row['Key'])):
            return False
        if table == 'RunEffect' and row['RefKey'] == old:
            row['RefKey'] = new
        if table == 'Reward' and row['ContentKey'] == 'MinionCard_' + old:
            row['ContentKey'] = 'MinionCard_' + new
        for field in {'Choice': ('TagTarget', 'Family', 'RequireOnField'),
                      'PassiveSkill': ('Owner',), 'RunEffect': ('Target',)}.get(table, ()):
            if row[field] == tag:
                row[field] = new_tag
    if table == 'Choice':
        row['CardTagText'] = current_minion_text(row['CardTagText'])
    if table == 'Localization':
        row['Ko'] = current_minion_text(row['Ko'])
    return True


def main():
    os.makedirs(OUT_JSON, exist_ok=True)
    os.makedirs(os.path.dirname(OUT_CS), exist_ok=True)
    tables = []   # (sheet, cols)
    generated = {}
    loc = {}
    with open(os.path.join(PROJ, 'Tools', 'LamRoster.json'), encoding='utf-8') as roster:
        extra = json.load(roster)
    with open(os.path.join(PROJ, 'Tools', 'WolfRoster.json'), encoding='utf-8') as roster:
        wolves = json.load(roster)
    wave_variants = wolves.pop('WaveVariants')
    encounter_changes = wolves.pop('EncounterChanges', {})
    for name, additions in wolves.items():
        extra.setdefault(name, []).extend(additions)
    loc.update({row['Key']: row['Ko'] for row in extra.pop('Localization')})
    seen = set()
    for fn in sorted(os.listdir(SRC)):
        if not fn.endswith('.xlsx') or fn.startswith('~$') or fn.startswith('00_'):
            continue
        wb = openpyxl.load_workbook(os.path.join(SRC, fn), data_only=True)
        # 새 기획 시트가 있으면 기획자가 입력한 값을 그대로 사용한다.
        legacy_economy = '__경제_PLC14' not in wb.sheetnames
        for ws in wb.worksheets:
            name = ws.title
            if name.startswith('__'):
                continue
            res = read_sheet(ws)
            if res is None:
                continue
            cols, data, raw = res
            changes = encounter_changes.pop(name, {})
            if changes:
                for row in data:
                    row.update(changes.pop(row['Key'], {}))
            if changes:
                raise ValueError(f'{name}: missing encounter rows {list(changes)}')
            if name == 'WaveGroup':
                if not any(k == 'UnitVariants' for _, k, _ in cols):
                    cols.append((-1, 'UnitVariants', 'string[]'))
                for row in data:
                    if row['Key'] in wave_variants:
                        row['UnitVariants'] = wave_variants.pop(row['Key'])
            if name in seen:
                raise SystemExit(f'시트 이름 중복: {name}')
            seen.add(name)
            pairs = [(obj, note) for obj, note in zip(data, raw) if current_minion_row(name, obj)]
            data = [obj for obj, _ in pairs]
            raw = [note for _, note in pairs]
            additions = extra.pop(name, [])
            if name == 'EquipGacha' and any(row['RewardKey'].startswith('MinionCard_') for row in data):
                # 통합 모집 표는 램과 영웅의 등급 내 상대 비중을 함께 관리한다.
                cards = {row['RewardKey'] for row in data if row['RewardKey'].startswith('MinionCard_')}
                if cards != {row['RewardKey'] for row in additions}:
                    raise ValueError('램 목록 변경 후 Gacha.xlsx를 다시 생성하세요.')
                additions = []
            existing = {row['Key'] for row in data} if additions else set()
            if any(row['Key'] in existing for row in additions):
                raise ValueError(f'{name}: duplicate roster key')
            data.extend(additions)
            source_pairs = list(zip(data, raw))
            data = extend_table(name, data)
            if legacy_economy:
                if name == 'ShopProduct':
                    loc.update(ECONOMY_TEXT)
                apply_economy(name, data)
            data = repeat_campaign(name, data)
            tables.append((name, cols))
            generated[name] = data
            for target, src_col, fn_ in LOC_RULES.get(name, []):
                for obj, rw in source_pairs:
                    text = rw.get(src_col, '')
                    if not text:
                        continue
                    if fn_:
                        text = fn_(text)
                    if target.startswith('@'):
                        key = re.sub(r'\{(\w+)\}', lambda m: str(obj.get(m.group(1), '')), target[1:])
                    else:
                        key = obj.get(target, '')
                    if key and key not in loc:
                        loc[key] = current_minion_text(text)
            print(f'{fn:<14} {name:<18} {len(data):>4} rows')

    loc.update({r['Key']: r['Ko'] for r in extend_table('Localization', [])})
    loc['Name_MS_D_All'] = '일일 미션 5개 완료'
    if extra:
        raise ValueError(f'Missing base tables: {list(extra)}')
    if wave_variants:
        raise ValueError(f'Missing wolf encounter rows: {list(wave_variants)}')
    if encounter_changes:
        raise ValueError(f'Missing encounter tables: {list(encounter_changes)}')
    smooth_final_bosses(generated)
    for name, data in generated.items():
        with open(os.path.join(OUT_JSON, name + '.json'), 'w', encoding='utf-8') as f:
            json.dump({'rows': data}, f, ensure_ascii=False, indent=1)
    with open(os.path.join(OUT_JSON, 'Localization.json'), 'w', encoding='utf-8') as f:
        json.dump({'rows': [{'Key': k, 'Ko': v} for k, v in sorted(loc.items())]}, f, ensure_ascii=False, indent=1)
    print(f'Localization      {len(loc)} keys')

    # ---- C# 행 클래스 생성 ----
    L = []
    L.append('// <auto-generated>')
    L.append('// Tools/xlsx2json.py 가 데이터 테이블(xlsx)에서 생성한 파일입니다. 직접 수정하지 마세요.')
    L.append('// </auto-generated>')
    L.append('using System;')
    L.append('')
    L.append('namespace WoollyDefense.Data')
    L.append('{')
    for name, cols in tables:
        L.append('    [Serializable]')
        L.append(f'    public class {name}Row')
        L.append('    {')
        for _, k, t in cols:
            L.append(f'        public {CS_TYPES[t]} {k};')
        L.append('    }')
        L.append('')
        L.append(f'    [Serializable] public class {name}Table {{ public {name}Row[] rows; }}')
        L.append('')
    L.append('    [Serializable] public class LocRow { public string Key; public string Ko; }')
    L.append('    [Serializable] public class LocTable { public LocRow[] rows; }')
    L.append('')
    L.append('    public partial class GameTables')
    L.append('    {')
    for name, _ in tables:
        L.append(f'        public {name}Row[] {name};')
    L.append('        public LocRow[] Localization;')
    L.append('')
    L.append('        public void LoadAll(Func<string, string> read)')
    L.append('        {')
    for name, _ in tables:
        L.append(f'            {name} = UnityEngine.JsonUtility.FromJson<{name}Table>(read("{name}")).rows ?? new {name}Row[0];')
    L.append('            Localization = UnityEngine.JsonUtility.FromJson<LocTable>(read("Localization")).rows ?? new LocRow[0];')
    L.append('        }')
    L.append('    }')
    L.append('}')
    with open(OUT_CS, 'w', encoding='utf-8-sig') as f:
        f.write('\n'.join(L) + '\n')
    print('C# ->', OUT_CS)


if __name__ == '__main__':
    main()
