# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 소리 손보기(12-12 검토 3단계): wav 읽기 하나(float·24비트·EXTENSIBLE·여러 채널), 녹음 스테레오 보존,
# 녹음 울림 보냄 0, resample_poly 리피치, 프로젝트 소리 이름표(_map.json).
import os, sys, json, struct, wave, tempfile, unittest
import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import wavio
import sfx
import loudness
import sound_recipe as recipes


def write_raw(path, y, sr, tag=1, bits=16, extensible=False):
    """[표본, 채널] float(−1~1) → wav. tag 1=PCM, 3=float. extensible이면 WAVE_FORMAT_EXTENSIBLE."""
    y = np.asarray(y, float)
    if y.ndim == 1:
        y = y[:, None]
    ch = y.shape[1]
    if tag == 3:
        data = y.astype("<f4" if bits == 32 else "<f8").tobytes()
    elif bits == 16:
        data = (y * 32767).astype("<i2").tobytes()
    elif bits == 24:
        v = np.round(y * (2 ** 23 - 1)).astype(np.int32).reshape(-1)
        data = np.stack([v & 255, (v >> 8) & 255, (v >> 16) & 255], 1).astype(np.uint8).tobytes()
    elif bits == 32:
        data = (y * (2 ** 31 - 1)).astype("<i4").tobytes()
    else:
        raise ValueError(bits)
    ba = ch * bits // 8
    if extensible:
        guid = struct.pack("<H", tag) + b"\x00\x00\x00\x00\x10\x00\x80\x00\x00\xaa\x00\x38\x9b\x71"
        fmt = struct.pack("<HHIIHHHHI", 0xFFFE, ch, sr, sr * ba, ba, bits, 22, bits, 0) + guid
    else:
        fmt = struct.pack("<HHIIHH", tag, ch, sr, sr * ba, ba, bits)
    body = b"WAVE" + b"fmt " + struct.pack("<I", len(fmt)) + fmt + b"LIST" + struct.pack("<I", 4) + b"INFO" \
        + b"data" + struct.pack("<I", len(data)) + data
    with open(path, "wb") as f:
        f.write(b"RIFF" + struct.pack("<I", len(body)) + body)


def sine(secs, sr, freq=440.0, amp=0.5):
    t = np.arange(int(secs * sr)) / sr
    return np.sin(2 * np.pi * freq * t) * amp


def read_st(path):
    with wave.open(path, "rb") as w:
        n, ch, sr = w.getnframes(), w.getnchannels(), w.getframerate()
        return np.frombuffer(w.readframes(n), "<i2").astype(float).reshape(-1, ch) / 32767, sr


def rms(x):
    return float(np.sqrt(np.mean(x ** 2))) if len(x) else 0.0


class ReadTests(unittest.TestCase):
    def setUp(self):
        self.d = tempfile.mkdtemp()

    def check(self, name, **kw):
        p = os.path.join(self.d, name)
        x = sine(0.1, 32000)
        write_raw(p, x, 32000, **kw)
        y, sr = wavio.read(p)
        self.assertEqual(sr, 32000)
        self.assertEqual(y.shape, (len(x), 1))
        self.assertLess(np.abs(y[:, 0] - x).max(), 2e-3, name)

    def test_formats(self):
        self.check("f32.wav", tag=3, bits=32)
        self.check("f64.wav", tag=3, bits=64)
        self.check("i24.wav", bits=24)
        self.check("i32.wav", bits=32)
        self.check("i16.wav", bits=16)
        self.check("ext_f32.wav", tag=3, bits=32, extensible=True)
        self.check("ext_i24.wav", bits=24, extensible=True)

    def test_not_wav_and_unknown_format_name_the_file(self):
        p = os.path.join(self.d, "junk.wav")
        open(p, "wb").write(b"nope" * 10)
        with self.assertRaises(wavio.WavError) as e:
            wavio.read(p)
        self.assertIn("junk.wav", str(e.exception))

    def test_multichannel_to_stereo(self):
        y = np.zeros((100, 6))
        y[:, 0] = 0.5   # FL
        y[:, 2] = 0.2   # FC → 양쪽
        y[:, 3] = 0.9   # LFE → 뺀다
        st = wavio.to_stereo(y)
        self.assertEqual(st.shape, (100, 2))
        self.assertGreater(st[0, 0], st[0, 1])
        self.assertGreater(st[0, 1], 0.0, "가운데는 오른쪽에도")
        self.assertLessEqual(np.abs(st).max(), np.abs(y).max() + 1e-9)
        self.assertEqual(wavio.to_stereo(np.ones((5, 1))).shape, (5, 2))

    def test_recipe_and_loudness_read_float(self):
        p = os.path.join(self.d, "f.wav")
        write_raw(p, np.stack([sine(0.2, 44100), sine(0.2, 44100) * 0.1], 1), 44100, tag=3, bits=32)
        m = recipes.load_wav(p, 48000)
        self.assertEqual(m.ndim, 1, "조립표 겹은 모노")
        self.assertAlmostEqual(len(m) / 48000, 0.2, delta=0.002)
        y, sr = loudness.read_wav(p)
        self.assertEqual((y.shape[1], sr), (2, 44100))


class RepitchTests(unittest.TestCase):
    def test_octave_up_halves_length_and_doubles_freq(self):
        sr = 48000
        x = sine(0.5, sr, 1000)
        y = recipes.repitch(x, 12)
        self.assertAlmostEqual(len(y), len(x) / 2, delta=3)
        f = np.fft.rfftfreq(len(y), 1 / sr)[np.argmax(np.abs(np.fft.rfft(y * np.hanning(len(y)))))]
        self.assertAlmostEqual(f, 2000, delta=10)

    def test_small_shift_and_stereo(self):
        x = np.stack([sine(0.2, 48000, 500), sine(0.2, 48000, 700)], 1)
        y = recipes.repitch(x, 0.37)
        self.assertEqual(y.shape[1], 2)
        self.assertAlmostEqual(len(y) / len(x), 2 ** (-0.37 / 12), delta=0.003)

    def test_no_alias_when_pitching_up(self):
        # 테이프 올리기에서 15 kHz는 30 kHz가 되어 나이퀴스트(24 kHz) 밖이다: 접혀 내려오면(18 kHz) 안 된다
        sr = 48000
        y = recipes.repitch(sine(0.3, sr, 15000), 12)
        X = np.abs(np.fft.rfft(y * np.hanning(len(y))))
        f = np.fft.rfftfreq(len(y), 1 / sr)
        ref = np.abs(np.fft.rfft(sine(0.15, sr, 1000) * np.hanning(int(0.15 * sr)))).max()
        self.assertLess(X[(f > 10000)].max() / ref, 0.05)


class MixTests(unittest.TestCase):
    def setUp(self):
        self.d = tempfile.mkdtemp()
        self.out = os.path.join(self.d, "out.wav")

    def test_recorded_stereo_is_kept(self):
        p = os.path.join(self.d, "left.wav")
        write_raw(p, np.stack([sine(0.3, 44100), np.zeros(int(0.3 * 44100))], 1), 44100)
        sfx.render([{"t": 0.3, "sound": p}], self.out, {}, length=1.2)
        y, sr = read_st(self.out)
        seg = y[int(0.35 * sr):int(0.55 * sr)]
        self.assertGreater(rms(seg[:, 0]), 4 * rms(seg[:, 1]) + 1e-6, "왼쪽 녹음은 왼쪽에 남는다")

    def test_recorded_wav_has_no_room_tail(self):
        p = os.path.join(self.d, "click.wav")
        write_raw(p, sine(0.1, 48000, 800), 48000)
        sfx.render([{"t": 0.2, "sound": p}], self.out, {}, length=1.5)
        y, sr = read_st(self.out)
        body, tail = rms(y[int(0.22 * sr):int(0.29 * sr)]), rms(y[int(0.45 * sr):int(0.9 * sr)])
        self.assertLess(tail, body * 0.01, "녹음에는 인공 울림을 보내지 않는다(이미 제 공간이 있다)")

    def test_recipe_wav_layer_default_send_zero(self):
        p = os.path.join(self.d, "rec.wav")
        write_raw(p, sine(0.1, 48000, 800), 48000)
        spec = {"layers": [{"src": "wav:" + p}]}
        dry, wet = recipes.render_recipe(spec, 48000, "r", with_send=True)
        self.assertEqual(float(np.abs(wet).max()), 0.0)
        spec = {"layers": [{"src": "wav:" + p, "send": 0.4}]}
        _, wet = recipes.render_recipe(spec, 48000, "r", with_send=True)
        self.assertGreater(float(np.abs(wet).max()), 0.0, "send를 적으면 그대로")

    def test_project_sound_map_renames_before_samples(self):
        # 프로젝트 소리 폴더의 _map.json: 장면 틀의 소리 이름(s_hit 등)을 산 녹음·프로젝트 조립표로 바꾼다
        p = os.path.join(self.d, "real_hit.wav")
        write_raw(p, sine(0.2, 48000, 1500), 48000)
        with open(os.path.join(self.d, "_map.json"), "w", encoding="utf-8") as f:
            json.dump({"s_hit": "real_hit.wav"}, f)
        sfx.render([{"t": 0.2, "sound": "s_hit"}], self.out, {}, length=1.0, sounds=[self.d])
        m = json.load(open(self.out[:-4] + ".json", encoding="utf-8"))
        self.assertEqual(m["sources"]["recorded"], 1)
        self.assertEqual(m["sources"]["synth"], 0)
        self.assertEqual(m["sources"].get("mapped"), {"s_hit": os.path.join(self.d, "real_hit.wav")})

    def test_map_values_are_trimmed_and_map_is_not_a_sound(self):
        p = os.path.join(self.d, "real_hit.wav")
        write_raw(p, sine(0.2, 48000, 1500), 48000)
        with open(os.path.join(self.d, "_map.json"), "w", encoding="utf-8") as f:
            json.dump({" s_hit ": " real_hit.wav "}, f)
        self.assertEqual(sfx.project_map([self.d]), {"s_hit": os.path.join(self.d, "real_hit.wav")})
        with self.assertRaises(SystemExit) as cm:
            sfx.pick({"sound": "_map"}, {}, [self.d])
        self.assertIn("이름표", str(cm.exception))

    def test_mapped_swing_name_keeps_swing_handling(self):
        # s_slash_*를 녹음으로 바꿔도 바람 소리로 다룬다(온셋 당기기 없음): 바꿔 끼운 원래 이름을 본다
        p = os.path.join(self.d, "air.wav")
        write_raw(p, np.concatenate([np.zeros(4800), sine(0.2, 48000, 900)]), 48000)
        with open(os.path.join(self.d, "_map.json"), "w", encoding="utf-8") as f:
            json.dump({"s_slash_air": "air.wav"}, f)
        origin = [None]
        self.assertEqual(sfx.pick({"sound": "s_slash_air"}, {}, [self.d], pmap=sfx.project_map([self.d]), origin_out=origin), p)
        self.assertEqual(origin, ["s_slash_air"])
        sfx.render([{"t": 0.5, "sound": "s_slash_air"}], self.out, {}, length=1.5, sounds=[self.d])
        y, sr = read_st(self.out)
        first = int(np.argmax(np.abs(y[:, 0]) > 0.01)) / sr
        self.assertGreater(first, 0.5, "바람 소리는 앞 쉼을 당겨 오지 않는다(0.5 + 0.1초 쉼)")


class EdgeTests(unittest.TestCase):
    """12-12 검토 3단계 제미나이 지적: 망가진 wav·쿼드·RF64·짧은 입력."""

    def setUp(self):
        self.d = tempfile.mkdtemp()

    def riff(self, name, fmt, data, head=b"RIFF", extra=b""):
        body = b"WAVE" + extra + b"fmt " + struct.pack("<I", len(fmt)) + fmt + b"data" + struct.pack("<I", len(data)) + data
        p = os.path.join(self.d, name)
        with open(p, "wb") as f:
            f.write(head + struct.pack("<I", len(body)) + body)
        return p

    def test_broken_headers_are_wav_errors(self):
        data = np.zeros(100, "<i2").tobytes()
        for name, fmt in (("short.wav", struct.pack("<HHI", 1, 1, 48000)),
                          ("sr0.wav", struct.pack("<HHIIHH", 1, 1, 0, 0, 2, 16)),
                          ("b12.wav", struct.pack("<HHIIHH", 1, 1, 48000, 96000, 2, 12)),
                          ("adpcm.wav", struct.pack("<HHIIHH", 2, 1, 48000, 96000, 2, 16))):
            p = self.riff(name, fmt, data)
            with self.assertRaises(wavio.WavError, msg=name) as cm:
                wavio.read(p)
            self.assertIn(name, str(cm.exception))

    def test_truncated_ds64_is_wav_error(self):
        p = os.path.join(self.d, "cut.wav")
        with open(p, "wb") as f:
            f.write(b"RF64" + struct.pack("<I", 0xFFFFFFFF) + b"WAVE" + b"ds64" + struct.pack("<I", 28) + b"\x00" * 4)
        with self.assertRaises(wavio.WavError):
            wavio.read(p)

    def test_rf64_reads_size_from_ds64(self):
        x = (sine(0.05, 8000) * 32767).astype("<i2").tobytes()
        fmt = struct.pack("<HHIIHH", 1, 1, 8000, 16000, 2, 16)
        ds64 = b"ds64" + struct.pack("<I", 28) + struct.pack("<QQQI", 0, len(x), len(x) // 2, 0)
        body = b"WAVE" + ds64 + b"fmt " + struct.pack("<I", len(fmt)) + fmt + b"data" + struct.pack("<I", 0xFFFFFFFF) + x \
            + b"LIST" + struct.pack("<I", 4) + b"INFO"
        p = os.path.join(self.d, "rf.wav")
        with open(p, "wb") as f:
            f.write(b"RF64" + struct.pack("<I", 0xFFFFFFFF) + body)
        y, sr = wavio.read(p)
        self.assertEqual((sr, len(y)), (8000, len(x) // 2), "뒤 LIST 덩이를 소리로 읽지 않는다")

    def test_quad_keeps_back_right_and_empty_multichannel(self):
        y = np.zeros((10, 4))
        y[:, 3] = 0.5  # BR
        st = wavio.to_stereo(y)
        self.assertEqual(float(np.abs(st[:, 0]).max()), 0.0, "뒤 오른쪽은 왼쪽으로 새지 않는다")
        self.assertGreater(float(np.abs(st[:, 1]).max()), 0.3)
        self.assertEqual(wavio.to_stereo(np.zeros((0, 6))).shape, (0, 2))

    def test_8bit_pcm(self):
        v = np.array([128, 255, 0, 128] * 10, np.uint8).tobytes()
        y, _ = wavio.read(self.riff("u8.wav", struct.pack("<HHIIHH", 1, 1, 8000, 8000, 1, 8), v))
        self.assertAlmostEqual(float(y[1, 0]), 127 / 128, 4)
        self.assertAlmostEqual(float(y[2, 0]), -1.0, 4)

    def test_loudness_counts_16bit_full_scale_as_clipped(self):
        x = np.full(48000, 1.0)
        p = os.path.join(self.d, "clip.wav")
        write_raw(p, x, 48000)
        y, sr = loudness.read_wav(p)
        self.assertEqual(loudness.clipped_count(y), len(x))
        self.assertEqual(loudness.clipped_count(y * 0.99), 0)

    def test_repitch_bounds(self):
        x = sine(0.1, 48000)
        with self.assertRaises(recipes.SoundRecipeError):
            recipes.repitch(x, -132)
        self.assertLess(len(recipes.repitch(x, 60)), len(x) / 30, "조립표 pitch + 겹 pitch 합(48 넘음)도 된다")
        y = recipes.repitch(x, 47.9)
        self.assertAlmostEqual(len(y) / len(x), 2 ** (-47.9 / 12), delta=0.01)

    def test_master_short_input(self):
        self.assertEqual(sfx.master(np.full((10, 2), 0.1)).shape, (10, 2))

    def test_measure_uses_shared_reader(self):
        from assets import measure
        p = os.path.join(self.d, "f.wav")
        write_raw(p, sine(0.1, 32000), 32000, tag=3, bits=32, extensible=True)
        with open(p, "rb") as f:
            r = measure._pcm(f.read())
        self.assertEqual(r[1:], (32000, 1, 32))


if __name__ == "__main__":
    unittest.main()
