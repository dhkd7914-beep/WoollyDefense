# -*- coding: utf-8 -*-
"""
만남 이벤트 (데이터 테이블 v1.0) 창 머리 그림 — Event.xlsx EventScene.Icon.
make_art.py 의 그리기 도구만 빌려 새 아이콘 5개만 만든다 (다른 그림은 건드리지 않음).
  python Tools/make_scene_icons.py
"""
from make_art import icon, poly, ellipse, rrect, star_pts, S, OUT


def i_cave(d, s):
    # 바위 언덕 + 어두운 동굴 입구 + 안쪽 반짝임
    poly(d, [(6, 116), (18, 58), (44, 28), (78, 22), (104, 42), (122, 116)], (150, 136, 122), width=8)
    poly(d, [(30, 116), (34, 82), (50, 62), (78, 60), (94, 80), (98, 116)], (52, 40, 44), width=6)
    poly(d, star_pts(64, 94, 11, 4), (255, 226, 120), width=4)
    d.line([(S(70), S(36)), (S(88), S(48))], fill=OUT, width=S(4))


def i_altar(d, s):
    # 돌 제단 + 붉은 보석 + 양쪽 촛불
    rrect(d, 18, 64, 110, 82, 4, (170, 164, 156), width=7)
    rrect(d, 32, 80, 96, 116, 4, (146, 140, 134), width=7)
    poly(d, [(64, 26), (80, 46), (64, 66), (48, 46)], (214, 70, 84), width=6)
    for x in (24, 104):
        rrect(d, x - 5, 40, x + 5, 64, 2, (246, 234, 206), width=4)
        poly(d, [(x, 22), (x + 7, 34), (x, 40), (x - 7, 34)], (255, 190, 80), width=4)


def i_hurt_sheep(d, s):
    # 복슬복슬 양 + 반창고
    for ox, oy, r in ((-26, 8, 22), (0, -4, 26), (26, 8, 22), (-14, 24, 22), (14, 24, 22)):
        ellipse(d, 60 + ox, 70 + oy, r, r * 0.9, (250, 246, 236), width=7)
    ellipse(d, 60, 74, 34, 22, (250, 246, 236), outline=None)
    ellipse(d, 100, 54, 16, 14, (90, 74, 70), width=6)
    rrect(d, 34, 52, 76, 64, 4, (244, 206, 170), width=5)
    rrect(d, 49, 40, 61, 76, 4, (244, 206, 170), width=5)


def i_chest_gold(d, s):
    # 반짝이는 금빛 상자 (대성공)
    rrect(d, 14, 58, 114, 114, 8, (230, 176, 66), width=8)
    rrect(d, 14, 30, 114, 64, 20, (246, 206, 96), width=8)
    rrect(d, 54, 50, 74, 78, 4, (255, 246, 196), width=6)
    d.line([(S(14), S(88)), (S(114), S(88))], fill=OUT, width=S(5))
    poly(d, star_pts(104, 22, 14, 5), (255, 250, 210), width=4)
    poly(d, star_pts(22, 18, 9, 3), (255, 250, 210), width=3)


def i_train(d, s):
    # 훈련용 아령
    rrect(d, 30, 56, 98, 72, 6, (190, 196, 210), width=7)
    for x in (14, 90):
        rrect(d, x, 30, x + 24, 98, 8, (112, 100, 120), width=8)
    for x in (6, 112):
        rrect(d, x - 2, 44, x + 12, 84, 5, (140, 128, 150), width=6)


if __name__ == '__main__':
    for n, f in [('Cave', i_cave), ('Altar', i_altar), ('HurtSheep', i_hurt_sheep), ('ChestGold', i_chest_gold), ('Train', i_train)]:
        icon(n, f)
    print('scene icons ok')
