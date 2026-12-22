# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 공용 원소 재료(elements.py)와 작화풍 8장 시트(anime_sheets.py) 검증.
import os
import sys
import unittest
import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "art"))
import elements
import anime_sheets


class ElementsTests(unittest.TestCase):
    def test_all_element_kinds_produce_valid_rgba(self):
        for k in elements.KINDS:
            img = elements.make(k, 256, seed=3)
            self.assertEqual(img.dtype, np.uint8, k)
            self.assertEqual(img.ndim, 3, k)
            self.assertEqual(img.shape[2], 4, k)
            self.assertGreater(int(img[..., 3].max()), 200, f"{k}: 알파 최대값이 충분히 진해야 함")
            if k != "poison_gas":
                self.assertEqual(int(img[..., 3].min()), 0, f"{k}: 바탕 투명")

    def test_blood_streak_and_petal_are_directional_left_headed(self):
        bs = elements.make("blood_streak", 256, seed=2)
        self.assertEqual(bs.shape[:2], (64, 256))
        a_bs = bs[..., 3].astype(float)
        self.assertGreater(a_bs[:, :80].sum(), a_bs[:, 176:].sum() * 1.4, "피 줄기는 왼쪽(앞머리)이 더 굵고 짙다")

        pt = elements.make("petal", 512, seed=2)
        self.assertEqual(pt.shape[:2], (170, 256))
        a_pt = pt[..., 3].astype(float)
        self.assertGreater(a_pt[:, :128].sum(), a_pt[:, 128:].sum() * 1.15, "벚꽃잎은 왼쪽 앞부분이 밑동보다 넓다")

    def test_poison_gas_tiles_seamlessly(self):
        img = elements.make("poison_gas", 256, seed=4)[..., 0].astype(float) / 255.0
        self.assertLess(np.abs(img[:, 0] - img[:, -1]).mean(), 0.04, "좌우 경계가 매끄럽게 이어진다")
        self.assertLess(np.abs(img[0, :] - img[-1, :]).mean(), 0.04, "상하 경계가 매끄럽게 이어진다")

    def test_poison_bubble_inflates_then_pops(self):
        sheet = elements.make("poison_bubble", 256, seed=3)[..., 3].astype(float) / 255.0
        cell = 64
        # 0장(작은 거품) < 9장(부푼 거품), 12장 이후(터진 뒤)는 가운데가 비어 있음
        f0 = sheet[:cell, :cell]
        f9 = sheet[2 * cell:3 * cell, cell:2 * cell]
        f12 = sheet[3 * cell:4 * cell, :cell]
        self.assertGreater(f9.sum(), f0.sum() * 1.5, "거품이 자란다")
        self.assertLess(f12[24:40, 24:40].mean(), 0.05, "터진 뒤 가운데는 완전히 빈다")

    def test_crack_star_is_radial_and_clear_at_corners(self):
        a = elements.make("crack_star", 512, seed=5)[..., 3].astype(float) / 255.0
        for cy, cx in ((0, 0), (0, -1), (-1, 0), (-1, -1)):
            self.assertEqual(a[cy, cx], 0.0)
        on = a > 0.3
        self.assertGreater(on[248:264, 248:264].mean(), 0.25, "중심 파쇄점이 차 있다")
        self.assertLess(on.mean(), 0.12, "가는 단층 금이라 면 전체를 덮지 않는다")


class AnimeSheetsTests(unittest.TestCase):
    def test_all_anime_sheets_are_1024x512_hard_edged_cel(self):
        for k in anime_sheets.KINDS:
            img = anime_sheets.make(k, seed=7)
            self.assertEqual(img.shape, (512, 1024, 4), k)
            a = img[..., 3].astype(float) / 255.0
            self.assertGreater((a > 0.9).sum(), 1500, f"{k}: 불투명 셀 면적이 충분함")
            # 흐릿한 반투명 픽셀 비율이 불투명 픽셀 대비 낮아야 하드 엣지(パキッ)
            soft_ratio = ((a > 0.15) & (a < 0.85)).sum() / max(1, (a >= 0.85).sum())
            self.assertLess(soft_ratio, 0.45, f"{k}: 블러 없이 단단한 셀 경계({soft_ratio:.2f})")

    def test_anime_smoke_has_two_step_cel_shading_and_dissolves(self):
        img = anime_sheets.make("smoke", seed=7)
        # 2번째 칸(팽창 직후)에서 불투명 영역의 밝기가 밝은 면과 그늘 면 두 단계로 나뉨
        f1 = img[:256, 256:512]
        opaque = f1[..., 3] > 230
        lum = f1[..., 0][opaque]
        lit_frac = (lum > 200).mean()
        shade_frac = (lum < 180).mean()
        self.assertGreater(lit_frac, 0.55, "빛 면적이 주를 이룸(약 7:3)")
        self.assertGreater(shade_frac, 0.12, "2단 셀 그늘 면적이 뚜렷함")
        # 마지막 8번째 칸은 초승달 침식으로 면적이 크게 줄어듦
        f7 = img[256:, 768:]
        self.assertLess((f7[..., 3] > 128).sum(), opaque.sum() * 0.25, "마지막 장은 실가닥으로 찢어져 줄어든다")


if __name__ == "__main__":
    unittest.main()
