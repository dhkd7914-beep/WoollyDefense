# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 무늬 생성기(룬 마법진·소용돌이 구름·빛살·불창): 남의 그림 없이 그림판을 직접 만든다(12-10).
import os, sys, unittest
import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "art"))
import patterns


def radial_profile(a):
    """가운데에서 바깥으로 반지름 1px마다 알파 평균."""
    h, w = a.shape
    y, x = np.indices(a.shape)
    r = np.hypot(x - (w - 1) / 2, y - (h - 1) / 2).astype(int)
    s = np.bincount(r.ravel(), a.ravel().astype(float))
    n = np.bincount(r.ravel())
    return s[: w // 2] / np.maximum(n[: w // 2], 1)


class PatternTests(unittest.TestCase):
    def test_every_kind_is_rgba_with_clear_background(self):
        for k in patterns.KINDS:
            img = patterns.make(k, 256, seed=1)
            self.assertEqual(img.dtype, np.uint8, k)
            self.assertEqual(img.shape[2], 4, k)
            self.assertEqual(img.shape[1], 256, k)
            self.assertEqual(int(img[..., 3].min()), 0, f"{k}: 바탕은 투명")
            self.assertGreaterEqual(int(img[..., 3].max()), 200, f"{k}: 무늬는 진하게")

    def test_sigil_has_at_least_three_rings(self):
        a = patterns.make("sigil", 512, seed=3)[..., 3]
        p = radial_profile(a)
        peaks = [i for i in range(1, len(p) - 1) if p[i] >= p[i - 1] and p[i] > p[i + 1] and p[i] > 0.5 * p.max()]
        self.assertGreaterEqual(len(peaks), 3, f"고리 봉우리 {peaks}")

    def test_swirl_has_a_hole_in_the_middle(self):
        a = patterns.make("swirl", 256, seed=2)[..., 3]
        c = a[128 - 12:128 + 12, 128 - 12:128 + 12]
        self.assertLess(float(c.mean()), 10, "가운데는 비어 있다(태양이 내려올 구멍)")
        self.assertGreater(float(a.mean()), 30, "구름은 넓게 깔린다")

    # 유니티 늘인 빌보드(align velocity)는 그림의 왼쪽(u 0)이 날아가는 쪽 앞이다(12-10 렌더로 확인).
    def test_spear_is_long_with_head_on_the_left(self):
        img = patterns.make("spear", 256, seed=1)
        self.assertEqual(img.shape[:2], (64, 256), "가로로 긴 그림(늘인 빌보드용)")
        a = img[..., 3].astype(float)
        self.assertGreater(a[:, :64].sum(), a[:, 192:].sum() * 1.5, "머리(왼쪽, 앞)가 꼬리보다 짙다")

    def test_ripple_has_at_least_three_rings(self):
        a = patterns.make("ripple", 512, seed=3)[..., 3]
        p = radial_profile(a)
        peaks = [i for i in range(1, len(p) - 1) if p[i] >= p[i - 1] and p[i] > p[i + 1] and p[i] > 0.3 * p.max()]
        self.assertGreaterEqual(len(peaks), 3, f"물결 고리 봉우리 {peaks}")

    def test_drop_is_long_with_round_head_on_the_left(self):
        img = patterns.make("drop", 256, seed=1)
        self.assertEqual(img.shape[:2], (128, 256), "가로로 긴 그림(늘인 빌보드용, spear와 같은 방향)")
        a = img[..., 3].astype(float)
        self.assertGreater(a[:, :96].sum(), a[:, 160:].sum() * 1.5, "둥근 머리(왼쪽, 앞)가 가는 꼬리(오른쪽)보다 짙다")

    def test_splash_rises_from_the_bottom_middle(self):
        a = patterns.make("splash", 256, seed=2)[..., 3].astype(float)
        self.assertGreater(a[200:250, 96:160].mean(), 60, "아래 가운데(물이 튀어 오르는 자리)는 차 있다")
        self.assertLess(a[:40, :40].mean() + a[:40, -40:].mean(), 10, "위 모서리는 비어 있다")
        self.assertGreater(a[40:150].mean(), 8, "물줄기가 위로 솟는다")

    def test_same_seed_same_image_and_seed_changes_it(self):
        a = patterns.make("sigil", 256, seed=7)
        b = patterns.make("sigil", 256, seed=7)
        c = patterns.make("sigil", 256, seed=8)
        self.assertTrue(np.array_equal(a, b))
        self.assertFalse(np.array_equal(a, c))



class IceMapTests(unittest.TestCase):
    """얼음 재질 그림(12-10 4단계): 금·서리·반짝임. 이어 붙는 자료 그림이라 투명 바탕 검사와 따로 둔다."""

    def test_cracks_has_thin_edges(self):
        img = patterns.cracks(256, seed=3, width=0.04)
        self.assertEqual(img.shape, (256, 256, 4))
        r = img[..., 0] / 255.0
        on = r > 0.5
        self.assertGreater(on.mean(), 0.02, "금이 보여야 한다")
        self.assertLess(on.mean(), 0.2, "금은 가는 선이다(칸을 다 덮지 않는다)")
        # 가로줄마다 켜진 구간 길이 평균: 선 굵기(0.04 칸 폭 → 몇 px)를 넘지 않는다
        runs = []
        for row in on:
            n = 0
            for v in row:
                if v: n += 1
                elif n: runs.append(n); n = 0
        self.assertLess(np.median(runs), 12, "선 굵기가 고르게 가늘다")
        # 이어 붙는다: 왼쪽 끝과 오른쪽 끝 열이 비슷하다
        self.assertLess(np.abs(r[:, 0] - r[:, -1]).mean(), 0.08)
        # 칸 값(B)은 칸마다 다르다(금 자람 순서)
        self.assertGreater(len(np.unique(img[..., 2])), 10)
        # 잔금(G)은 굵은 금(R)과 다른 그림
        self.assertGreater(np.abs(img[..., 1].astype(int) - img[..., 0].astype(int)).mean(), 5)

    def test_frost_branches(self):
        img = patterns.frost(256, seed=2)
        a = img[..., 3] / 255.0
        self.assertEqual(int(img[..., 3].min()), 0)
        self.assertGreater(a.max(), 0.8)
        # 반지름 0.5 원을 따라 돌면 팔 6개와 곁가지가 여러 번 걸린다
        n = 256; c = (n - 1) / 2
        th = np.linspace(0, 2 * np.pi, 1440, endpoint=False)
        ring = a[(c + 0.5 * c * np.sin(th)).astype(int), (c + 0.5 * c * np.cos(th)).astype(int)] > 0.35
        crossings = int(np.sum(ring & ~np.roll(ring, 1)))
        self.assertGreaterEqual(crossings, 12, f"가지가 많다({crossings})")
        # 팔 방향(60° 간격) 부채꼴이 그 사이 부채꼴보다 진하다
        y, x = np.indices(a.shape)
        ang = np.degrees(np.arctan2(y - c, x - c)) % 60
        rad = np.hypot(x - c, y - c) / c
        band = (rad > 0.15) & (rad < 0.85)
        on_arm = a[band & ((ang < 6) | (ang > 54))].mean()
        off_arm = a[band & (ang > 24) & (ang < 36)].mean()
        self.assertGreater(on_arm, off_arm * 1.5)

    def test_sparkle_sparse(self):
        img = patterns.sparkle(256, seed=4, cells=96)
        a = img[..., 3] / 255.0
        self.assertLess((a > 0.9).mean(), 0.03, "반짝임은 드물다")
        # 밝은 점 덩이 수 ≈ 칸 수
        from scipy import ndimage
        lab, k = ndimage.label(a > 0.6)
        self.assertGreater(k, 96 * 0.6)
        self.assertLess(k, 96 * 1.4)
        # RGB는 점마다 다른 방향(0~255 고르게)
        self.assertGreater(img[..., 0][a > 0.6].std(), 30)


class FlashShapeTests(unittest.TestCase):
    """원소별 맞음 섬광 그림(12-10 4단계): 모든 타의 섬광이 같은 흰 별이 되지 않게."""

    def test_flash_shapes_differ(self):
        masks = {}
        for k in patterns.FLASHES:
            img = patterns.make(k, 256, seed=2)
            self.assertEqual(img.shape, (256, 256, 4), k)
            a = img[..., 3] / 255.0
            for cy, cx in ((0, 0), (0, -1), (-1, 0), (-1, -1)):
                self.assertEqual(a[cy, cx], 0, f"{k}: 귀퉁이는 투명")
            on = a > 0.35
            self.assertGreater(on.mean(), 0.015, f"{k}: 보이는 모양")
            self.assertLess(on.mean(), 0.45, f"{k}: 원판이 아니다")
            masks[k] = on
        names = list(masks)
        for i in range(len(names)):
            for j in range(i + 1, len(names)):
                a, b = masks[names[i]], masks[names[j]]
                iou = (a & b).sum() / max(1, (a | b).sum())
                self.assertLess(iou, 0.5, f"{names[i]}와 {names[j]}가 너무 닮았다(IoU {iou:.2f})")

    def test_flash_crescent_is_one_sided(self):
        a = patterns.make("flash_crescent", 256, seed=2)[..., 3] / 255.0
        y, x = np.indices(a.shape)
        cx = (a * x).sum() / a.sum() - 127.5
        cy = (a * y).sum() / a.sum() - 127.5
        self.assertGreater(np.hypot(cx, cy), 20, "초승달은 무게중심이 한쪽으로 쏠린다")

    def test_flash_ice_has_six_uneven_arms(self):
        a = patterns.make("flash_ice", 256, seed=2)[..., 3] / 255.0
        y, x = np.indices(a.shape)
        r = np.hypot(x - 127.5, y - 127.5)
        th = np.arctan2(y - 127.5, x - 127.5)
        ring = (r > 60) & (r < 70)
        bins = np.bincount(((th[ring] + np.pi) / (2 * np.pi) * 72).astype(int) % 72, a[ring], 72)
        peaks = [i for i in range(72) if bins[i] > 0.3 * bins.max() and bins[i] >= bins[i - 1] and bins[i] > bins[(i + 1) % 72]]
        self.assertEqual(len(peaks), 6, f"팔 여섯 개: {peaks}")
        far = (r > 100) & (a > 0.3)
        self.assertGreater(far.sum(), 0, "긴 팔이 있다")
        self.assertLess(len(np.unique(((th[far] + np.pi) / (np.pi / 3)).astype(int) % 6)), 6, "팔 길이가 고르지 않다(모두 끝까지 가지 않는다)")

    def test_flash_bolt_is_thin_zigzag(self):
        a = patterns.make("flash_bolt", 256, seed=2)[..., 3] / 255.0
        on = a > 0.35
        self.assertLess(on.mean(), 0.15, "번개는 가늘다")
        # 줄기마다 방향이 꺾인다: 같은 가로줄의 켜진 구간이 위아래로 엇갈린다
        rows = [np.flatnonzero(r) for r in on]
        mids = [r.mean() for r in rows if len(r)]
        self.assertGreater(np.abs(np.diff(np.sign(np.diff(mids[::6])))).sum(), 2, "지그재그로 꺾인다")

    def test_flash_fire_has_many_ragged_spikes(self):
        a = patterns.make("flash_fire", 256, seed=2)[..., 3] / 255.0
        y, x = np.indices(a.shape)
        r = np.hypot(x - 127.5, y - 127.5)
        th = np.arctan2(y - 127.5, x - 127.5)
        ring = (r > 55) & (r < 65)
        bins = np.bincount(((th[ring] + np.pi) / (2 * np.pi) * 120).astype(int) % 120, a[ring], 120)
        peaks = [i for i in range(120) if bins[i] > 0.3 * bins.max() and bins[i] >= bins[i - 1] and bins[i] > bins[(i + 1) % 120]]
        self.assertGreaterEqual(len(peaks), 9, "불꽃 파열은 가시가 많다")


if __name__ == "__main__":
    unittest.main()
