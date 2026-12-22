# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 받아 둔 소리 파일(wav)을 소리 이름 자리에 그대로 쓰기(12-09).
import os, sys, json, wave, tempfile, unittest
import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import sfx
import loudness


def write_wav(path, secs, sr=22050, ch=1, freq=440.0):
    t = np.arange(int(secs * sr)) / sr
    y = (np.sin(2 * np.pi * freq * t) * 0.5 * 32767).astype("<i2")
    data = np.repeat(y[:, None], ch, 1)
    with wave.open(path, "wb") as w:
        w.setnchannels(ch); w.setsampwidth(2); w.setframerate(sr); w.writeframes(data.tobytes())


def read_mono(path):
    with wave.open(path, "rb") as w:
        n, ch, sr = w.getnframes(), w.getnchannels(), w.getframerate()
        y = np.frombuffer(w.readframes(n), "<i2").astype(float).reshape(-1, ch).mean(1) / 32767
    return y, sr


def rms(y, sr, a, b):
    s = y[int(a * sr):int(b * sr)]
    return float(np.sqrt(np.mean(s ** 2))) if len(s) else 0.0


class FileSoundTests(unittest.TestCase):
    def setUp(self):
        self.d = tempfile.mkdtemp()
        self.a = os.path.join(self.d, "a.wav")
        self.b = os.path.join(self.d, "b.wav")
        write_wav(self.a, 0.2, sr=22050, ch=1)
        write_wav(self.b, 0.3, sr=44100, ch=2, freq=220)

    def render(self, cues):
        out = os.path.join(self.d, "out.wav")
        sfx.render(cues, out, {}, length=1.5)
        return read_mono(out)

    def test_wav_path_plays_at_cue_time(self):
        y, sr = self.render([{"t": 0.6, "sound": self.a}])
        self.assertEqual(sr, sfx.SR)
        self.assertLess(rms(y, sr, 0.0, 0.5), 0.01)
        self.assertGreater(rms(y, sr, 0.62, 0.78), 0.1)

    def test_plus_layers_two_files_with_other_rates(self):
        y, sr = self.render([{"t": 0.2, "sound": self.a + "+" + self.b}])
        self.assertGreater(rms(y, sr, 0.42, 0.48), 0.05)  # a는 0.4에 끝나고 b(0.3초)가 남는다

    def test_missing_file_names_the_path(self):
        with self.assertRaises(SystemExit) as e:
            self.render([{"t": 0.1, "sound": os.path.join(self.d, "nope.wav")}])
        self.assertIn("nope.wav", str(e.exception))

    def test_unknown_name_still_rejected(self):
        with self.assertRaises(SystemExit):
            self.render([{"t": 0.1, "sound": "nothing_here"}])


def read_stereo(path):
    with wave.open(path, "rb") as w:
        n, ch, sr = w.getnframes(), w.getnchannels(), w.getframerate()
        y = np.frombuffer(w.readframes(n), "<i2").astype(float).reshape(-1, ch) / 32767
    return y, sr


def dominant(y, sr, lo, hi):
    n = 1 << 17
    X = np.abs(np.fft.rfft(y * np.hanning(len(y)), n))
    f = np.fft.rfftfreq(n, 1 / sr)
    m = (f >= lo) & (f <= hi)
    return float(f[m][np.argmax(X[m])])


class MixTests(unittest.TestCase):
    """소리 조립표·큐 손잡이(pitch·gain·step·rate)·LUFS 믹스·소리 재기(12-10)."""

    def setUp(self):
        self.d = tempfile.mkdtemp()
        self.out = os.path.join(self.d, "out.wav")
        with open(os.path.join(self.d, "tone.json"), "w") as f:
            json.dump({"layers": [{"src": "sine", "freq": 110, "dur": 0.3, "env": [0.002, 0.25, 0.05, 1], "send": 0}]}, f)

    def render(self, cues, keys=None, length=3.0):
        sfx.render(cues, self.out, {}, length=length, sounds=[self.d], keys=keys)
        return read_stereo(self.out)

    def test_mix_hits_target_lufs(self):
        y, sr = self.render([{"t": t, "sound": "s_hit"} for t in (0.3, 0.8, 1.3)])
        self.assertAlmostEqual(loudness.integrated(y, sr), -16.0, delta=1.0)
        self.assertLessEqual(loudness.true_peak_db(y, sr), -0.9)

    def test_step_raises_pitch_per_hit(self):
        y, sr = self.render([{"t": 0.2 + 0.6 * i, "sound": "tone", "step": i} for i in range(3)])
        m = y.mean(1)
        f = [dominant(m[int((0.25 + 0.6 * i) * sr):int((0.45 + 0.6 * i) * sr)], sr, 60, 250) for i in range(3)]
        for a, b in zip(f, f[1:]):
            self.assertAlmostEqual(12 * np.log2(b / a), 1.0, delta=0.3, msg=str(f))

    def test_cue_pitch_gain_and_rate(self):
        y, sr = self.render([{"t": 0.2, "sound": "tone"}, {"t": 0.9, "sound": "tone", "pitch": 12, "gain": -12},
                             {"t": 1.6, "sound": "tone", "rate": 0.2}, {"t": 2.3, "sound": "tone", "rate": 0.0}])
        m = y.mean(1)
        seg = lambda t: m[int((t + 0.05) * sr):int((t + 0.2) * sr)]
        self.assertAlmostEqual(dominant(seg(0.9), sr, 60, 400), 220, delta=3)
        self.assertAlmostEqual(20 * np.log10(np.sqrt(np.mean(seg(0.9) ** 2)) / np.sqrt(np.mean(seg(0.2) ** 2))), -12, delta=2.0)
        self.assertAlmostEqual(dominant(seg(1.6), sr, 60, 250), 110 * 0.2 ** 0.2, delta=3, msg="느려짐 0.2 → r^0.2배")
        self.assertAlmostEqual(dominant(seg(2.3), sr, 60, 250), 110, delta=3, msg="멈춤(빠르기 0)은 음높이 그대로")

    def test_sounds_dir_wins_over_builtin_and_samples(self):
        with open(os.path.join(self.d, "hit.json"), "w") as f:
            json.dump({"layers": [{"src": "sine", "freq": 1000, "dur": 0.3, "env": [0.002, 0.25, 0.05, 1], "send": 0}]}, f)
        y, sr = self.render([{"t": 0.2, "sound": "hit"}], length=1.0)
        self.assertAlmostEqual(dominant(y.mean(1)[int(0.25 * sr):int(0.45 * sr)], sr, 200, 4000), 1000, delta=5)

    def test_metrics_finisher_margin(self):
        keys = [{"t": 0.4, "role": "light"}, {"t": 1.0, "role": "light"}, {"t": 1.6, "role": "heavy"}, {"t": 2.4, "role": "finisher"}]
        cues = [{"t": k["t"], "sound": "s_hit", "kind": "hit", "role": k["role"]} for k in keys[:3]]
        cues += [{"t": 2.25, "kind": "swing", "sound": "s_slash_air"}, {"t": 2.4, "sound": "s_finisher", "kind": "hit", "role": "finisher"}]
        y, sr = self.render(cues, keys=keys, length=4.0)
        m = json.load(open(self.out[:-4] + ".json", encoding="utf-8"))
        self.assertEqual(4, len(m["keys"]))
        for k in m["keys"]:
            self.assertLessEqual(abs(k["offsetMs"]), 10, str(k))
            for f in ("momentaryLufs", "centroid", "crest", "low", "pitchHz"):
                self.assertIn(f, k)
        self.assertGreaterEqual(m["finisherMarginLU"], 4.0)
        self.assertLessEqual(m["preFinisherGapDb"], -30.0)
        self.assertEqual(0, m["clipped"])
        self.assertLessEqual(m["truePeak"], -0.9)
        self.assertAlmostEqual(m["lufs"], -16.0, delta=1.0)

    def test_finisher_cue_slightly_early_is_not_gated(self):
        """마무리 큐가 키보다 10~20 ms 일찍 와도(멈춤 반올림) 마무리 앞 쉼(−60 dB)에 눌리지 않는다(검토 C1)."""
        keys = [{"t": 0.4, "role": "light"}, {"t": 1.0, "role": "light"}, {"t": 1.7, "role": "finisher"}]
        margins = []
        for early in (0.0, 0.012, 0.02):
            cues = [{"t": k["t"], "sound": "s_hit", "kind": "hit", "role": k["role"]} for k in keys[:2]]
            cues += [{"t": 1.7 - early, "sound": "s_finisher", "kind": "hit", "role": "finisher"}]
            self.render(cues, keys=keys, length=3.0)
            margins.append(json.load(open(self.out[:-4] + ".json", encoding="utf-8"))["finisherMarginLU"])
        for x in margins[1:]:
            self.assertGreaterEqual(x, margins[0] - 1.0, str(margins))
        self.assertTrue(os.path.isfile(self.out[:-4] + ".png"))


class SourceCountTests(unittest.TestCase):
    """소리 출처 세기: 녹음(wav 파일·wav 겹이 있는 조립표)과 합성(합성음·합성 겹만 있는 조립표)을 나눠 낸다(12-11)."""

    def setUp(self):
        self.d = tempfile.mkdtemp()
        self.out = os.path.join(self.d, "out.wav")
        self.w = os.path.join(self.d, "rec.wav")
        write_wav(self.w, 0.2, sr=22050, ch=1)
        with open(os.path.join(self.d, "tone.json"), "w") as f:
            json.dump({"layers": [{"src": "sine", "freq": 110, "dur": 0.3, "send": 0}]}, f)
        with open(os.path.join(self.d, "real.json"), "w") as f:
            json.dump({"layers": [{"src": "wav:rec.wav", "dur": 0.2, "send": 0}]}, f)

    def test_sources_split_recorded_and_synth(self):
        cues = [{"t": 0.1, "sound": self.w}, {"t": 0.4, "sound": "real"}, {"t": 0.7, "sound": "tone"}, {"t": 1.0, "sound": "s_hit"}]
        sfx.render(cues, self.out, {}, length=2.0, sounds=[self.d])
        with open(self.out[:-4] + ".json", encoding="utf-8") as f:
            m = json.load(f)
        self.assertEqual(m["sources"]["recorded"], 2)
        self.assertEqual(m["sources"]["synth"], 2)
        self.assertEqual(sorted(m["sources"]["synthNames"]), ["s_hit", "tone"])


class V05AudioMixAndOnsetTests(unittest.TestCase):
    def setUp(self):
        self.d = tempfile.mkdtemp()

    def _write_delayed_wav(self, path, lead_sec=0.15, tone_sec=0.25, sr=22050, amp=0.5):
        n_lead = int(lead_sec * sr)
        n_tone = int(tone_sec * sr)
        t = np.arange(n_tone) / sr
        tone = np.sin(2 * np.pi * 440.0 * t) * amp * 32767
        y = np.concatenate([np.zeros(n_lead), tone]).astype("<i2")
        with wave.open(path, "wb") as w:
            w.setnchannels(1); w.setsampwidth(2); w.setframerate(sr); w.writeframes(y.tobytes())

    def test_wav_onset_lead_shifts_unless_nolead_or_swing(self):
        w = os.path.join(self.d, "delayed.wav")
        self._write_delayed_wav(w, lead_sec=0.15, tone_sec=0.25)

        out_auto = os.path.join(self.d, "auto.wav")
        sfx.render([{"t": 0.5, "sound": w}], out_auto, {}, length=1.2)
        y_auto, sr = read_mono(out_auto)
        self.assertGreater(rms(y_auto, sr, 0.48, 0.54), 0.05)

        out_nolead = os.path.join(self.d, "nolead.wav")
        sfx.render([{"t": 0.5, "sound": w, "noLead": True}], out_nolead, {}, length=1.2)
        y_nl, _ = read_mono(out_nolead)
        self.assertLess(rms(y_nl, sr, 0.50, 0.62), 0.01)

        out_swing = os.path.join(self.d, "swing.wav")
        sfx.render([{"t": 0.5, "sound": w, "kind": "swing"}], out_swing, {}, length=1.2)
        y_sw, _ = read_mono(out_swing)
        self.assertLess(rms(y_sw, sr, 0.50, 0.62), 0.01)

    def test_finisher_curve_min_ramp_and_tail_fade(self):
        sr = sfx.SR
        c = sfx.finisher_curve(int(1.6 * sr), 1.25, 0.10, min_ramp_t=1.10)
        self.assertGreater(float(c[int(1.05 * sr)]), 0.95)
        self.assertLess(float(c[int(1.20 * sr)]), 0.01)

        w = os.path.join(self.d, "long.wav")
        write_wav(w, 1.8, sr=22050, ch=1)
        out_fade = os.path.join(self.d, "fade.wav")
        sfx.render([{"t": 0.0, "sound": w}], out_fade, {}, length=1.2, tail_fade=0.35)
        y_f, sr_f = read_mono(out_fade)
        dur = len(y_f) / sr_f
        self.assertLess(rms(y_f, sr_f, dur - 0.03, dur), 0.025)
        self.assertLess(rms(y_f, sr_f, dur - 0.05, dur), 0.3 * rms(y_f, sr_f, 0.40, 0.60))
        self.assertGreater(rms(y_f, sr_f, 0.40, 0.60), 0.10)

    def test_loudness_quiet_heavy_keys(self):
        sr = 22050
        n = int(2.0 * sr)
        y = np.zeros(n, dtype=float)
        # Quiet heavy at t=0.40s
        s0, e0 = int(0.40 * sr), int(0.55 * sr)
        y[s0:e0] = 0.004 * np.sin(2 * np.pi * 200 * np.arange(e0 - s0) / sr)
        # Loud finisher at t=1.40s
        s1, e1 = int(1.40 * sr), int(1.65 * sr)
        y[s1:e1] = 0.85 * np.sin(2 * np.pi * 120 * np.arange(e1 - s1) / sr)
        res = loudness.measure(y, sr, [{"t": 0.40, "role": "heavy"}, {"t": 1.40, "role": "finisher"}])
        self.assertIn("quietHeavyKeys", res)
        self.assertEqual(len(res["quietHeavyKeys"]), 1)

    def test_partial_missing_wav_skips_instead_of_killing_mix(self):
        good_wav = os.path.join(self.d, "good.wav")
        write_wav(good_wav, 0.25, sr=22050, ch=1)
        out = os.path.join(self.d, "partial.wav")
        cues = [
            {"t": 0.2, "sound": good_wav},
            {"t": 0.6, "sound": os.path.join(self.d, "missing_cue.wav")},
        ]
        sfx.render(cues, out, {}, length=1.2)
        y, sr = read_mono(out)
        self.assertGreater(rms(y, sr, 0.15, 0.40), 0.05)
        with open(out[:-4] + ".json", encoding="utf-8") as f:
            m = json.load(f)
        self.assertIn("missingWavs", m)
        self.assertEqual(len(m["missingWavs"]), 1)


if __name__ == "__main__":
    unittest.main()
