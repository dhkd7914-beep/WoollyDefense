"""critic.py: 읽을 수 없는 카드는 점수를 부풀리지 않는다(검토 12-12 4단계)."""
import math
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
import critic  # noqa: E402

OBS = ["0.8s: 접촉과 섬광 일치"]


def full(**over):
    axes = {k: 2.0 for k, _ in critic.AXES}
    axes.update(over)
    return axes


class CriticCardInput(unittest.TestCase):
    def test_nan_axis_is_not_full_marks(self):
        ev = critic.evaluate_critic_card({"axes": full(placement_dir=float("nan")), "observations": OBS})
        self.assertEqual(ev["axes"]["placement_dir"], 0.0)
        self.assertIn("placement_dir", ev["invalidAxes"])
        self.assertNotEqual(ev["verdict"], "채택")
        self.assertFalse(math.isnan(ev["score"]))

    def test_text_axis_does_not_crash(self):
        ev = critic.evaluate_critic_card({"axes": full(fx_organic="좋음"), "observations": OBS})
        self.assertIn("fx_organic", ev["invalidAxes"])
        self.assertEqual(ev["axes"]["fx_organic"], 0.0)

    def test_numeric_text_axis_is_read(self):
        ev = critic.evaluate_critic_card({"axes": full(fx_organic="1.5"), "observations": OBS})
        self.assertEqual(ev["axes"]["fx_organic"], 1.5)
        self.assertEqual(ev["invalidAxes"], [])

    def test_bool_and_inf_axes_are_invalid(self):
        ev = critic.evaluate_critic_card({"axes": full(style_identity=True, gamefeel_impact=float("inf")), "observations": OBS})
        self.assertEqual(sorted(ev["invalidAxes"]), ["gamefeel_impact", "style_identity"])

    def test_duplicate_defect_counts_once(self):
        ev = critic.evaluate_critic_card({"axes": full(), "defects": ["combo_clip_repeat", "combo_clip_repeat"], "observations": OBS})
        self.assertEqual(ev["penalty"], 2.0)
        self.assertEqual(ev["criticalDefects"], ["combo_clip_repeat"])
        self.assertEqual(ev["score"], 6.5, "한 결함이 두 번 적혀도 치명 결함 하나(6.5 상한)")

    def test_defects_as_single_string(self):
        ev = critic.evaluate_critic_card({"axes": full(), "defects": "floor_skidmark", "observations": OBS})
        self.assertEqual(ev["penalty"], 2.0)
        self.assertEqual(ev["unknownDefects"], [])

    def test_non_text_defect_is_unknown(self):
        ev = critic.evaluate_critic_card({"axes": full(), "defects": [3], "observations": OBS})
        self.assertEqual(ev["unknownDefects"], ["3"])
        self.assertNotEqual(ev["verdict"], "채택")


if __name__ == "__main__":
    unittest.main()
