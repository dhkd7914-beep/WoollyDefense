"""14일 경제 제안값. 엑셀 추출 및 지역·램 추가 후 적용한다."""

SHOP = {
    'SP_G_AdSmall': dict(RewardValue=600, LimitCount=1),
    'SP_G_AdBig': dict(RewardValue=1200),
    'SP_D_FreeGold': dict(RewardValue=900),
    'SP_D_HeroScroll': dict(CostValue=600, RewardValue=10),
    'SP_S_AdStamina': dict(RewardValue=12, LimitCount=5),   # 2026-12-08 사용자 결정: 하루 5회 (이전 무제한)
}

GOLD_CRATE = dict(Key='SP_D_GoldCrate', Tab='Daily', CostType='Fund', CostKey='Gem',
                  CostValue=150, CostStep=0, AdPlacementKey='', RewardType='Fund',
                  RewardKey='Gold', RewardValue=3200, LimitCount=1, ResetInterval='Daily',
                  Order=2, ProductNameKey='SP_D_GoldCrate_Name')

# 10회 상품은 단발 9회 가격.
DRAW_PRICES = {'Normal': 100, 'Premium': 180, 'Hero': 120, 'Lam': 100}

LOGIN_REWARD = dict(Key='MS_A_Login10', Type='Achievement', Order=13, Counter='Login',
                    Target=10, RewardKey='HeroScroll', RewardValue=100, NameKey='Name_MS_A_Login10')

TEXT = {
    'Name_MS_A_Login10': '누적 10일 출석',
    'MS_A_Login10_Desc': '10일 동안 야영지를 방문하고 영웅 주문서 100장을 받으세요.',
    'SP_D_GoldCrate_Name': '성장 골드 상자',
    'SP_D_GoldCrate_Desc': '하루 한 번 보석을 골드로 교환합니다.',
    'SP_G_AdSmall_Desc': '광고 1회당 보석 600개 · 하루 1회',
    'SP_G_AdBig_Desc': '광고 1회당 보석 1,200개 · 하루 2회 · 30분마다 이용 가능',
    'SP_S_AdStamina_Desc': '광고 1회당 스태미나 12개 · 하루 5회',
    'MS_D_All_Desc': '일일 미션 5개의 보상을 받으세요.',
}


def apply_economy(name, rows):
    if name == 'ShopProduct':
        products = {row['Key']: row for row in rows}
        for key, changes in SHOP.items():
            products[key].update(changes)
        if GOLD_CRATE['Key'] in products:
            products[GOLD_CRATE['Key']].update(GOLD_CRATE)
        else:
            rows.append(dict(GOLD_CRATE))
        rows.sort(key=lambda row: row['Order'])
    elif name == 'Mission':
        if not any(row['Key'] == LOGIN_REWARD['Key'] for row in rows):
            rows.append(dict(LOGIN_REWARD))
    elif name == 'GachaProduct':
        products = {row['Key']: row for row in rows}
        # 통합 상자부터는 Gacha.xlsx의 가격을 그대로 사용한다.
        if 'Hero_1' not in products:
            return rows
        for group, price in DRAW_PRICES.items():
            products[group + '_1']['CostValue'] = price
            products[group + '_10']['CostValue'] = price * 9
    return rows
