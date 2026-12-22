# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# Asset measurements without Unity (12-11): wav PCM, FBX KeyTime length, effect prefab YAML, images.
import io, os, struct, sys, unittest, wave

import numpy as np

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "assets"))
import measure


def wav_bytes(secs=1.0, sr=22050, freq=440.0, attack=0.0, decay=None, bits=16):
    t = np.arange(int(secs * sr)) / sr
    env = np.ones_like(t)
    if attack > 0:
        env = np.minimum(1.0, t / attack)
    if decay is not None:
        env = env * np.exp(-t / decay)
    y = np.sin(2 * np.pi * freq * t) * 0.5 * env
    b = io.BytesIO()
    with wave.open(b, "wb") as w:
        w.setnchannels(1); w.setsampwidth(bits // 8); w.setframerate(sr)
        w.writeframes((y * 32767).astype("<i2").tobytes())
    return b.getvalue()


def fbx_bytes(seconds, keys=31, bones=40, curves=60):
    tick = measure.FBX_TICK_PER_SEC
    arr = struct.pack(f"<{keys}q", *[int(i * seconds / (keys - 1) * tick) for i in range(keys)])
    body = b"LimbNode" * bones + b"AnimationCurveNode" * curves
    return b"Kaydara FBX Binary  \x00" + body + b"KeyTime" + b"l" + struct.pack("<III", keys, 0, len(arr)) + arr


class WavTests(unittest.TestCase):
    def test_length_and_levels(self):
        m = measure.wav(wav_bytes(1.0))
        self.assertAlmostEqual(1.0, m["dur"], places=2)
        self.assertEqual(22050, m["sr"])
        self.assertAlmostEqual(-6.0, m["peakDb"], delta=0.3)
        self.assertAlmostEqual(3.0, m["crestDb"], delta=0.5, msg="sine crest is 3 dB")

    def test_attack_tail_and_tone(self):
        hit = measure.wav(wav_bytes(1.0, freq=120, decay=0.08))
        self.assertLess(hit["attackMs"], 20)
        self.assertLess(hit["tailSec"], 0.4)
        self.assertEqual("sub_bass", hit["tone"])
        swell = measure.wav(wav_bytes(1.0, freq=3000, attack=0.5))
        self.assertGreater(swell["attackMs"], 300)
        self.assertEqual("bright_crisp", swell["tone"])

    def test_not_wav(self):
        self.assertIsNone(measure.wav(b"OggS...."))

    def test_delayed_burst_onset_and_peak_sec(self):
        sr = 22050
        t = np.arange(sr) / sr
        env = np.where(t < 0.75, 0.05, np.exp(-(t - 0.75) / 0.08))
        y = np.sin(2 * np.pi * 880.0 * t) * 0.8 * env
        b = io.BytesIO()
        with wave.open(b, "wb") as w:
            w.setnchannels(1); w.setsampwidth(2); w.setframerate(sr)
            w.writeframes((y * 32767).astype("<i2").tobytes())
        m = measure.wav(b.getvalue())
        self.assertGreaterEqual(m["loudStartSec"], 0.73)
        self.assertLessEqual(m["loudStartSec"], 0.78)
        self.assertGreaterEqual(m["peakSec"], 0.74)
        self.assertLessEqual(m["peakSec"], 0.80)


class MeshBoundsTests(unittest.TestCase):
    def test_obj_bounds(self):
        obj = (
            "v -0.1 -0.1 -0.5\n"
            "v 0.1 0.1 0.5\n"
            "v 0.0 0.05 0.2\n"
        ).encode("utf-8")
        m = measure.mesh_bounds(obj, ".obj")
        self.assertEqual(3, m["verts"])
        self.assertEqual([0.2, 0.2, 1.0], m["size"])
        self.assertEqual("z", m["longAxis"])

    def test_fbx_binary_vertices_bounds(self):
        # Synthetic FBX binary in cm: 120cm x 20cm x 30cm -> auto-scaled to 1.2 x 0.2 x 0.3 m
        verts = (0.0, 0.0, 0.0, 120.0, 20.0, 30.0)
        arr = struct.pack("<6d", *verts)
        data = b"Kaydara FBX Binary  \x00" + b"Verticesd" + struct.pack("<III", 6, 0, len(arr)) + arr
        m = measure.mesh_bounds(data, ".fbx")
        self.assertEqual(2, m["verts"])
        self.assertEqual([1.2, 0.2, 0.3], m["size"])
        self.assertEqual("x", m["longAxis"])


class FbxTests(unittest.TestCase):
    def test_keytime_length_and_rig(self):
        meta = "ModelImporter:\n  animationType: 3\n  keepOriginalPositionXZ: 1\n  loopTime: 0\n"
        m = measure.fbx(fbx_bytes(2.5), meta)
        self.assertAlmostEqual(2.5, m["dur"], places=3)
        self.assertAlmostEqual(12.0, m["fps"], places=1)
        self.assertEqual(40, m["bones"])
        self.assertEqual(60, m["curves"])
        self.assertEqual("humanoid", m["rig"])
        self.assertTrue(m["keepXZ"])
        self.assertTrue(measure.is_actor_motion(m))

    def test_prop_with_clip_entry_is_not_actor(self):
        m = measure.fbx(b"Kaydara FBX Binary  \x00" + b"AnimationCurveNode" * 2, "ModelImporter:\n  animationType: 2\n")
        self.assertFalse(measure.is_actor_motion(m))
        self.assertEqual("generic", m["rig"])

    def test_anim_file(self):
        data = (b"%YAML 1.1\n--- !u!74 &7400000\nAnimationClip:\n  m_AnimationClipSettings:\n    m_StartTime: 0\n"
                b"    m_StopTime: 1.25\n    m_LoopTime: 1\n" + b"  - curve:\n      attribute: RootT.x\n" * 30)
        m = measure.anim(data)
        self.assertEqual(1.25, m["dur"])
        self.assertTrue(m["loop"])
        self.assertTrue(measure.is_actor_motion(m))


def _ps(length, loop, life, size=1.0, speed=0.0, radius=0.0, color=(1.0, 0.5, 0.0, 1.0), mesh=False, trail=False):
    r, g, b, a = color
    return (f"--- !u!198 &9\nParticleSystem:\n  lengthInSec: {length}\n  looping: {loop}\n  startDelay:\n    serializedVersion: 2\n"
            f"    minMaxState: 0\n    scalar: 0\n    minScalar: 0\n  InitialModule:\n    startLifetime:\n      serializedVersion: 2\n"
            f"      minMaxState: 0\n      scalar: {life}\n      minScalar: {life}\n    startSpeed:\n      serializedVersion: 2\n"
            f"      minMaxState: 0\n      scalar: {speed}\n      minScalar: {speed}\n    startSize:\n      serializedVersion: 2\n"
            f"      minMaxState: 0\n      scalar: {size}\n      minScalar: {size}\n    startColor:\n      serializedVersion: 2\n"
            f"      minMaxState: 0\n      maxColor: {{r: {r}, g: {g}, b: {b}, a: {a}}}\n  ShapeModule:\n    radius: {radius}\n"
            + ("  TrailModule:\n    serializedVersion: 2\n    enabled: 1\n" if trail else "")
            + ("--- !u!199 &10\nParticleSystemRenderer:\n  m_RenderMode: 4\n" if mesh else ""))


class UiAnimTests(unittest.TestCase):
    def test_ui_clip_with_many_paths_is_not_actor(self):
        ui = "%YAML 1.1\nAnimationClip:\n  m_FloatCurves:\n" + "".join(
            f"  - curve:\n      attribute: m_AnchoredPosition.x\n      path: Panel/Item{i}\n" for i in range(20))
        ui += "  m_AnimationClipSettings:\n    m_StopTime: 1\n"
        self.assertFalse(measure.is_actor_motion(measure.anim(ui.encode())), "UI properties, not bones")
        body = "%YAML 1.1\nAnimationClip:\n  m_RotationCurves:\n" + "".join(
            f"  - curve:\n      path: Root/Hips/Bone{i}\n" for i in range(20))
        body += "  m_FloatCurves:\n" + "".join(f"  - curve:\n      attribute: x{i}\n      path: a\n" for i in range(20))
        body += "  m_AnimationClipSettings:\n    m_StopTime: 1\n"
        self.assertTrue(measure.is_actor_motion(measure.anim(body.encode())))


class FxTests(unittest.TestCase):
    def test_extended_fx_info(self):
        data = ("%YAML 1.1\n" + _ps(1, 0, 2, size=2.0, radius=0.5, trail=True) + "--- !u!108 &3\nLight:\n").encode("utf-8")
        m = measure.fx(data)
        self.assertEqual(1, m["systems"])
        self.assertEqual(3.0, m["duration"])
        self.assertFalse(m["looping"])
        self.assertTrue(m["light"])
        self.assertTrue(m["trail"])
        self.assertFalse(m["audio"])
        self.assertEqual("#FF8000", m["color"])
        self.assertAlmostEqual(1.0, m["radius"], delta=0.01, msg="max(shape radius, size/2)")


class ImageTests(unittest.TestCase):
    def test_size_alpha_and_color_ignores_grey_background(self):
        from PIL import Image
        im = Image.new("RGBA", (64, 32), (82, 82, 82, 255))
        for y in range(32):   # Unity previews: grey gradient background
            for x in range(64):
                im.putpixel((x, y), (60 + y * 2, 60 + y * 2, 62 + y * 2, 255))
        for x in range(20, 40):
            for y in range(8, 24):
                im.putpixel((x, y), (40, 120, 255, 255))
        b = io.BytesIO(); im.save(b, "PNG")
        m = measure.image(b.getvalue(), preview=True)
        self.assertEqual((64, 32), (m["w"], m["h"]))
        self.assertFalse(m["alpha"], "opaque RGBA does not use alpha")
        self.assertEqual("blue", m["family"])

    def test_empty_checker_preview_has_no_colour(self):
        from PIL import Image
        im = Image.new("RGBA", (64, 64))
        for y in range(64):
            for x in range(64):
                v = 72 if (x // 4 + y // 4) % 2 else 88
                im.putpixel((x, y), (v, v, v, 255))
        b = io.BytesIO(); im.save(b, "PNG")
        self.assertIsNone(measure.image(b.getvalue(), preview=True)["family"], "Unity previews of particle prefabs are empty")

    def test_alpha_used(self):
        from PIL import Image
        im = Image.new("RGBA", (16, 16), (255, 255, 255, 0))
        b = io.BytesIO(); im.save(b, "PNG")
        self.assertTrue(measure.image(b.getvalue())["alpha"])

    def test_unreadable_image(self):
        self.assertIsNone(measure.image(b"not an image"))


if __name__ == "__main__":
    unittest.main()
