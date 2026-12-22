"""v0.8.1: checks that used to pass silently, and the frame-exact UE encode."""
import os
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, "Unreal~"))
sys.path.insert(0, os.path.join(ROOT, "Tools~"))

from vf_core import mcp_client, niagara_map, ue_scene_runner, ue_seq, ue_shot  # noqa: E402
import critic  # noqa: E402


def _gray_means(args):
    import numpy as np
    raw = subprocess.run(["ffmpeg", "-loglevel", "error", *args, "-f", "rawvideo", "-pix_fmt", "gray", "-"],
                         capture_output=True, check=True).stdout
    return np.frombuffer(raw, np.uint8).reshape(-1, 64 * 64).mean(axis=1)


class EncodeKeepsEveryFrame(unittest.TestCase):
    def _roundtrip(self, n, first):
        import numpy as np
        from PIL import Image
        with tempfile.TemporaryDirectory() as tmp:
            frames = os.path.join(tmp, "frames")
            os.makedirs(frames)
            for i in range(n):
                Image.new("L", (64, 64), 16 + i * 3).convert("RGB").save(os.path.join(frames, f"f{first + i:04d}.png"))
            ref = _gray_means(["-framerate", str(n), "-start_number", str(first),
                               "-i", os.path.join(frames, "f%04d.png"), "-pix_fmt", "yuv420p"])
            self.assertEqual(n, len(ref))
            mp4 = os.path.join(tmp, "out", "shot.mp4")
            res = ue_shot.mix_and_encode(frames, mp4, sound_cues=None, fps=n)
            got = _gray_means(["-i", mp4])
            idx = [int(np.argmin(np.abs(ref - g))) for g in got]
            self.assertEqual(list(range(n)), idx)
            self.assertEqual(n, res["frameCount"])
            self.assertEqual([], [f for f in os.listdir(frames) if not f.startswith("f")], "temp files left behind")

    def test_60fps_keeps_all_60_frames_in_order(self):
        self._roundtrip(60, 0)

    def test_30fps_with_nonzero_start_number(self):
        self._roundtrip(30, 7)

    def test_gap_in_frame_numbers_is_an_error(self):
        from PIL import Image
        with tempfile.TemporaryDirectory() as tmp:
            frames = os.path.join(tmp, "frames")
            os.makedirs(frames)
            for i in (0, 1, 3):
                Image.new("RGB", (64, 64), (i, i, i)).save(os.path.join(frames, f"f{i:04d}.png"))
            with self.assertRaises(RuntimeError) as cm:
                ue_shot.mix_and_encode(frames, os.path.join(tmp, "o.mp4"), fps=30)
            self.assertIn("f0002", str(cm.exception))


class McpUrlMustBeChosen(unittest.TestCase):
    def test_no_url_anywhere_is_an_error_not_port_8000(self):
        with tempfile.TemporaryDirectory() as home, \
                mock.patch.dict(os.environ, {"USERPROFILE": home, "HOME": home}, clear=False):
            os.environ.pop("VFXFORGE_UE_MCP_URL", None)
            with self.assertRaises(RuntimeError) as cm:
                mcp_client.resolve_mcp_url(None)
            self.assertIn("--url", str(cm.exception))

    def test_arg_and_env_still_work(self):
        self.assertEqual("http://127.0.0.1:8001/mcp", mcp_client.resolve_mcp_url("http://127.0.0.1:8001/mcp/"))
        with mock.patch.dict(os.environ, {"VFXFORGE_UE_MCP_URL": "http://127.0.0.1:8002/mcp"}):
            self.assertEqual("http://127.0.0.1:8002/mcp", mcp_client.resolve_mcp_url(None))


class HitContactsNeedPositions(unittest.TestCase):
    def test_missing_positions_are_unmeasured_not_zero_distance(self):
        r = ue_seq.evaluate_hit_contacts([{"label": "no_positions", "at": 1.0}])
        self.assertFalse(r["ok"], r)
        self.assertEqual(["no_positions"], r["unmeasured"])
        self.assertNotIn("distCm", r["contacts"][0])

    def test_real_origin_is_still_a_position(self):
        r = ue_seq.evaluate_hit_contacts([{"label": "o", "at": 1.0, "atkPos": [0, 0, 0], "foePos": [0.0, 0.0, 0.0]}])
        self.assertTrue(r["ok"], r)
        self.assertEqual(0.0, r["contacts"][0]["distCm"])


class RecipeZeroIsNotMissing(unittest.TestCase):
    def test_sustain_level_zero_survives(self):
        self.assertEqual(0.0, niagara_map._compile_timing({"sustainLevel": 0})["sustainLevel"])
        self.assertEqual(1.0, niagara_map._compile_timing({})["sustainLevel"])


class CriticRejectsWhatItCannotRead(unittest.TestCase):
    AXES = {k: 2.0 for k, _ in critic.AXES}

    def test_unknown_defect_code_is_reported_and_blocks_adoption(self):
        ev = critic.evaluate_critic_card({"axes": self.AXES, "defects": ["missing_hit_animation"], "observations": ["0.8s: x"]})
        self.assertEqual(["missing_hit_animation"], ev["unknownDefects"])
        self.assertNotEqual("채택", ev["verdict"])

    def test_no_observations_is_provisional(self):
        ev = critic.evaluate_critic_card({"axes": self.AXES})
        self.assertTrue(ev["provisional"])
        self.assertNotEqual("채택", ev["verdict"])

    def test_clean_card_with_evidence_is_adopted(self):
        ev = critic.evaluate_critic_card({"axes": self.AXES, "observations": ["0.8s: 접촉과 섬광 일치"]})
        self.assertEqual("채택", ev["verdict"])
        self.assertEqual([], ev["unknownDefects"])
        self.assertFalse(ev["provisional"])


class RunSceneRefusesWhatItCannotResolve(unittest.TestCase):
    def test_event_names_and_contact_points_are_listed(self):
        scene = {"length": 3.0, "actors": [{"name": "hero"}, {"name": "foe"}],
                 "fx": [{"recipe": "a_hitstar", "at": "bolt:arrive", "where": "foe.chest"},
                        {"recipe": "a_hitstar", "at": 1.0, "where": "contact.hero.foe"},
                        {"recipe": "a_hitstar", "at": 1.2, "where": "ghost.head"}],
                 "hitstop": [{"at": "bolt:arrive", "dur": 0.1}]}
        got = ue_scene_runner.find_unsupported(scene)
        self.assertEqual(["fx[0].at", "fx[1].where", "fx[2].where", "hitstop[0].at"], sorted(u["path"] for u in got))
        with self.assertRaises(ue_scene_runner.UnsupportedSceneError) as cm:
            ue_scene_runner.check_supported(scene)
        self.assertIn("bolt:arrive", str(cm.exception))

    def test_plain_scene_has_nothing_unsupported(self):
        scene = {"length": 2.0, "actors": [{"name": "hero"}],
                 "fx": [{"recipe": "a_hitstar", "at": 0.5, "where": [0, 1, 0]},
                        {"recipe": "a_hitstar", "at": 0.6, "where": "hero.rhand"}]}
        self.assertEqual([], ue_scene_runner.find_unsupported(scene))

    def test_niagara_gets_a_duration_not_an_end_time(self):
        with open(os.path.join(ROOT, "Unreal~", "vf_core", "ue_scene_runner.py"), encoding="utf-8") as f:
            src = f.read()
        self.assertTrue("sq.niagara(na, f['at'], f['dur'])" in src, "run-scene must pass a duration to Seq.niagara")


class TestWrapperReportsFailure(unittest.TestCase):
    BASH = r"C:\Program Files\Git\bin\bash.exe"

    def _run(self, body):
        with tempfile.TemporaryDirectory() as tmp:
            fake = os.path.join(tmp, "unity.sh")
            with open(fake, "w", encoding="utf-8", newline="\n") as f:
                f.write("#!/usr/bin/env bash\n" + body)
            env = dict(os.environ, UNITY_CLI="bash " + fake.replace("\\", "/"))
            return subprocess.run([self.BASH, os.path.join(ROOT, "Tools~", "dev", "t.sh"), "X", tmp],
                                  env=env, capture_output=True, text=True, encoding="utf-8", errors="replace")

    @unittest.skipUnless(os.path.isfile(BASH), "Git Bash not installed")
    def test_cli_failure_exit_code_is_not_success(self):
        r = self._run('case "$*" in *recompile_status*) echo "status: completed";; *"test run"*) exit 42;; esac\n')
        self.assertNotEqual(0, r.returncode, r.stdout)

    @unittest.skipUnless(os.path.isfile(BASH), "Git Bash not installed")
    def test_zero_tests_run_is_not_success(self):
        r = self._run('case "$*" in *recompile_status*) echo "status: completed";; esac\n')
        self.assertNotEqual(0, r.returncode, r.stdout)

    @unittest.skipUnless(os.path.isfile(BASH), "Git Bash not installed")
    def test_passing_run_is_success(self):
        r = self._run('case "$*" in *recompile_status*) echo "status: completed";; *"test run"*) echo "VfxForge.T.A Passed (1ms)"; echo " x Passed ";; esac\n')
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)


class ProRulesReadRealKeys(unittest.TestCase):
    """Review 12-12 step 4: the advisory rules look at keys the kinds really have."""

    @staticmethod
    def warns(layer):
        from vf_core import schema
        chk = schema.check_recipe({"name": "t", "judge": {"shape": "circle", "range": 3.0}, "layers": [layer]})
        return "\n".join(chk["pro_warnings"]).lower()

    T = {"start": 0, "appear": 0.03, "peak": 0.02, "sustain": 0.3, "fade": 0.2}

    def test_growing_smoke_is_not_a_sticker(self):
        self.assertNotIn("sticker", self.warns({"name": "smoke", "kind": "shape", "anchor": "origin", "time": self.T,
                                                  "params": {"shape": "quad", "sizeKeys": [[0, 0.6], [1, 2]]}}))
        self.assertNotIn("sticker", self.warns({"name": "smoke", "kind": "flash", "anchor": "origin", "time": self.T, "params": {}}))

    def test_shatter_and_default_burst_are_not_uniform(self):
        self.assertNotIn("sizejitter", self.warns({"name": "rock", "kind": "shatter", "anchor": "origin", "time": self.T, "params": {"count": 20}}))
        self.assertNotIn("sizejitter", self.warns({"name": "sparks", "kind": "burst", "anchor": "origin", "time": self.T, "params": {"count": 20}}))
        self.assertNotIn("sizejitter", self.warns({"name": "sparks", "kind": "burst", "anchor": "origin", "time": self.T, "params": {"count": 20, "sizeJitter": None}}))

    def test_still_warns_when_it_should(self):
        self.assertIn("sizejitter", self.warns({"name": "sparks", "kind": "burst", "anchor": "origin", "time": self.T, "params": {"count": 20, "sizeJitter": 0.1}}))
        self.assertIn("sticker", self.warns({"name": "smoke", "kind": "flash", "anchor": "origin", "time": self.T, "params": {"sizeFrom": 1, "sizeTo": 1}}))


if __name__ == "__main__":
    unittest.main()
