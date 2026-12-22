# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 소리 조립표(JSON → 파형)와 크기 재기(LUFS·트루피크) 12-10.
import os, sys, json, tempfile, unittest
import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import sound_recipe as rec
import loudness

SR = 48000
SAMPLES = os.path.join(os.path.dirname(__file__), "..", "..", "Samples~", "Sounds")
NAMES = ["s_slash_air", "s_hit", "s_thunder", "s_fire", "s_ice_break", "s_light_burst", "s_riser", "s_finisher"]


def centroid(y, sr):
    X = np.abs(np.fft.rfft(y * np.hanning(len(y))))
    f = np.fft.rfftfreq(len(y), 1 / sr)
    return float((f * X).sum() / (X.sum() + 1e-12))


def dominant(y, sr, lo, hi):
    n = 1 << 17
    X = np.abs(np.fft.rfft(y * np.hanning(len(y)), n))
    f = np.fft.rfftfreq(n, 1 / sr)
    m = (f >= lo) & (f <= hi)
    return float(f[m][np.argmax(X[m])])


NOISE = {"seed": 3, "layers": [{"src": "noise", "dur": 0.3, "env": [0.005, 0.1, 0.08, 1], "filter": {"type": "bp", "f": 1000, "q": 2}}]}


class RecipeTests(unittest.TestCase):
    def test_recipe_same_seed_same_wave(self):
        a = rec.render_recipe(NOISE, SR)
        b = rec.render_recipe(json.loads(json.dumps(NOISE)), SR)
        self.assertTrue(np.array_equal(a, b))
        self.assertFalse(np.allclose(a, rec.render_recipe(dict(NOISE, seed=4), SR)))
        self.assertGreater(np.abs(a).max(), 0.01)

    def test_recipe_pitch_shifts_centroid(self):
        tone = {"layers": [{"src": "saw", "freq": 300, "dur": 0.4, "filter": {"type": "lp", "f": 2000, "order": 4}},
                           {"src": "noise", "dur": 0.4, "filter": [{"type": "bp", "f": 900, "q": 4}, {"type": "bp", "f": 900, "q": 4}], "gain": -12}]}
        lo = centroid(rec.render_recipe(tone, SR), SR)
        hi = centroid(rec.render_recipe(dict(tone, pitch=12), SR), SR)
        self.assertAlmostEqual(hi / lo, 2.0, delta=0.35)

    def test_sine_glide_reaches_end_and_gain_is_db(self):
        y = rec.render_recipe({"layers": [{"src": "sine", "dur": 0.6, "freq": [400, 100], "tau": 0.02, "env": [0.001, 0.6, 1, 1], "gain": -6}]}, SR)
        self.assertAlmostEqual(np.abs(y[: SR // 10]).max(), 0.5, delta=0.05)
        self.assertAlmostEqual(dominant(y[int(0.3 * SR):int(0.55 * SR)], SR, 50, 500), 100, delta=3)

    def test_extends_set_and_add(self):
        d = tempfile.mkdtemp()
        with open(os.path.join(d, "base.json"), "w") as f:
            json.dump({"seed": 1, "layers": [{"name": "body", "src": "sine", "freq": 100, "dur": 0.2}]}, f)
        with open(os.path.join(d, "kid.json"), "w") as f:
            json.dump({"extends": "base", "gain": -3, "set": {"body": {"freq": 400}}, "add": [{"src": "click", "dur": 0.002}]}, f)
        spec = rec.load("kid", [d])
        self.assertEqual(400, spec["layers"][0]["freq"])
        self.assertEqual(2, len(spec["layers"]))
        self.assertEqual(-3, spec["gain"])
        self.assertIsNone(rec.find("nothing", [d]))

    def test_bad_key_names_path(self):
        with self.assertRaises(rec.SoundRecipeError) as e:
            rec.render_recipe({"layers": [{"src": "noise", "frq": 3}]}, SR, path="sounds/x")
        self.assertIn("sounds/x.layers[0].frq", str(e.exception))
        with self.assertRaises(rec.SoundRecipeError) as e:
            rec.render_recipe({"layers": [{"src": "laser"}]}, SR, path="sounds/x")
        self.assertIn("sounds/x.layers[0].src", str(e.exception))

    def test_extends_cycle_is_error(self):
        d = tempfile.mkdtemp()
        for a, b in (("a", "b"), ("b", "a")):
            with open(os.path.join(d, a + ".json"), "w") as f:
                json.dump({"extends": b}, f)
        with self.assertRaises(rec.SoundRecipeError) as e:
            rec.load("a", [d])
        self.assertIn("a", str(e.exception))

    def test_samples_all_render(self):
        for n in NAMES:
            y = rec.render_recipe(rec.load(n, [SAMPLES]), SR, path="sounds/" + n)
            self.assertTrue(np.all(np.isfinite(y)), n)
            self.assertGreater(len(y), 0.15 * SR, n)
            self.assertGreater(np.abs(y).max(), 0.01, n)


class LoudnessTests(unittest.TestCase):
    def test_lufs_of_reference_sine(self):
        t = np.arange(SR * 3) / SR
        self.assertAlmostEqual(loudness.integrated(0.1 * np.sin(2 * np.pi * 1000 * t), SR), -23.0, delta=0.5)

    def test_stereo_sums_channels(self):
        t = np.arange(SR * 3) / SR
        y = 0.1 * np.sin(2 * np.pi * 1000 * t)
        self.assertAlmostEqual(loudness.integrated(np.stack([y, y], 1), SR), -20.0, delta=0.5)

    def test_true_peak_above_sample_peak(self):
        n = np.arange(SR)
        y = np.sin(2 * np.pi * 0.25 * n + np.pi / 4)  # 표본은 ±0.707, 실제 파형 꼭대기는 1
        sample = 20 * np.log10(np.abs(y).max())
        tp = loudness.true_peak_db(y, SR)
        self.assertGreater(tp, sample + 2.0)
        self.assertAlmostEqual(tp, 0.0, delta=0.3)

    def test_silence_has_no_loudness(self):
        self.assertEqual(float("-inf"), loudness.integrated(np.zeros(SR), SR))


if __name__ == "__main__":
    unittest.main()
