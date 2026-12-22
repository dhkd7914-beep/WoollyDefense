"""Verify catalog.try_note and auto-note hooks across Sfx, Atlas, InkBrush, and Art generators."""
import json
import os
import subprocess
import sys
import tempfile
import unittest

TOOLS_DIR = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
ASSETS_DIR = os.path.join(TOOLS_DIR, "assets")
if ASSETS_DIR not in sys.path:
    sys.path.insert(0, ASSETS_DIR)
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)

import catalog  # noqa: E402
from PIL import Image  # noqa: E402


def _read_made(cat_dir):
    p = os.path.join(cat_dir, "assets.json")
    if not os.path.isfile(p):
        return []
    with open(p, encoding="utf-8") as f:
        data = json.load(f)
    return [a["path"].replace("\\", "/") for a in data.get("assets", []) if a.get("pkg") == "made"]


class NoteHooksTests(unittest.TestCase):
    def test_try_note_guards_temp_and_env_disable(self):
        with tempfile.TemporaryDirectory() as tmp:
            fp = os.path.join(tmp, "sample.txt")
            with open(fp, "w", encoding="utf-8") as f:
                f.write("ok")

            old_out = os.environ.pop("VFXFORGE_CATALOG_OUT", None)
            old_no = os.environ.pop("VFXFORGE_NO_NOTE", None)
            try:
                # 1. Temp file with no explicit catalog out must NOT touch default catalog
                self.assertIsNone(catalog.try_note([fp]))

                # 2. VFXFORGE_NO_NOTE=1 disables recording even when explicit out is given
                os.environ["VFXFORGE_NO_NOTE"] = "1"
                cat_dir = os.path.join(tmp, "cat")
                self.assertIsNone(catalog.try_note([fp], out=cat_dir))
                self.assertFalse(os.path.exists(os.path.join(cat_dir, "assets.json")))

                # 3. With explicit out and NO_NOTE unset, file is recorded under 'made'
                os.environ.pop("VFXFORGE_NO_NOTE", None)
                res = catalog.try_note([fp], out=cat_dir)
                self.assertEqual(len(res["noted"]), 1)
                self.assertIn(fp.replace("\\", "/"), _read_made(cat_dir))
            finally:
                if old_out is not None:
                    os.environ["VFXFORGE_CATALOG_OUT"] = old_out
                if old_no is not None:
                    os.environ["VFXFORGE_NO_NOTE"] = old_no

    def test_sfx_and_atlas_and_generators_note_to_isolated_catalog(self):
        with tempfile.TemporaryDirectory() as tmp:
            cat_dir = os.path.join(tmp, "cat")
            env = dict(os.environ)
            env["VFXFORGE_CATALOG_OUT"] = cat_dir
            env.pop("VFXFORGE_NO_NOTE", None)

            # 1. atlas.py
            frames_dir = os.path.join(tmp, "frames")
            os.makedirs(frames_dir)
            for i in range(4):
                Image.new("RGBA", (16, 16), (255, 255, 255, 200)).save(os.path.join(frames_dir, f"f{i+1:04d}.png"))
            atlas_out = os.path.join(tmp, "T_TestAtlas_2x2.png")
            r = subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "atlas.py"), "--frames", frames_dir, "--out", atlas_out, "--grid", "2", "--first", "0", "--border", "0"],
                env=env, capture_output=True, text=True, check=True,
            )
            self.assertTrue(os.path.isfile(atlas_out), r.stdout)

            # 2. sfx.py
            cues_path = os.path.join(tmp, "cues.json")
            wav_out = os.path.join(tmp, "test_sfx.wav")
            with open(cues_path, "w", encoding="utf-8") as f:
                json.dump([{"t": 0.0, "sound": "hit", "strength": 0.8}], f)
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "sfx.py"), "--cues", cues_path, "--out", wav_out],
                env=env, capture_output=True, text=True, check=True,
            )
            self.assertTrue(os.path.isfile(wav_out))

            # 3. ink_brush.py
            ink_dir = os.path.join(tmp, "ink")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "ink_brush.py"), "--out", ink_dir, "--seed", "3"],
                env=env, capture_output=True, text=True, check=True,
            )
            ink_out = os.path.join(ink_dir, "T_InkBrush.png")
            self.assertTrue(os.path.isfile(ink_out))

            # 4. art generators (patterns, elements, cutline, fang, blades, rocks, bolts, anime_sheets, unpack)
            pat_out = os.path.join(tmp, "T_Sigil.png")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "patterns.py"), "sigil", "--out", pat_out, "--size", "64"],
                env=env, capture_output=True, text=True, check=True,
            )
            elem_out = os.path.join(tmp, "T_Leaf.png")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "elements.py"), "leaf", "--out", elem_out, "--size", "64"],
                env=env, capture_output=True, text=True, check=True,
            )
            cut_out = os.path.join(tmp, "T_Cut.png")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "cutline.py"), cut_out],
                env=env, capture_output=True, text=True, check=True,
            )
            fang_dir = os.path.join(tmp, "fang_cwd")
            os.makedirs(fang_dir)
            fang_out = os.path.join(tmp, "T_Fang.png")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "fang.py"), fang_out],
                env=env, cwd=fang_dir, capture_output=True, text=True, check=True,
            )
            blades_dir = os.path.join(tmp, "blades")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "blades.py"), blades_dir],
                env=env, capture_output=True, text=True, check=True,
            )
            rocks_dir = os.path.join(tmp, "rocks")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "rocks.py"), rocks_dir, "3"],
                env=env, capture_output=True, text=True, check=True,
            )
            bolts_dir = os.path.join(tmp, "bolts")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "bolts.py"), bolts_dir, "7"],
                env=env, capture_output=True, text=True, check=True,
            )
            anime_out = os.path.join(tmp, "T_AnimeFlame.png")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "anime_sheets.py"), "flame", "--out", anime_out],
                env=env, capture_output=True, text=True, check=True,
            )
            unpack_out = os.path.join(tmp, "T_Unpacked.png")
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "unpack.py"), pat_out, unpack_out, "--mode", "light"],
                env=env, capture_output=True, text=True, check=True,
            )

            # 5. feather_edge.py detects border leak and feathers edges cleanly + notes output
            leaky = os.path.join(tmp, "T_Leaky.png")
            feathered = os.path.join(tmp, "T_Feathered.png")
            Image.new("RGBA", (64, 64), (255, 255, 255, 255)).save(leaky)
            chk_out = subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "feather_edge.py"), leaky, "--check-only"],
                env=env, capture_output=True, text=True, check=True,
            ).stdout
            self.assertIn("'hasLeak': True", chk_out)
            subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "feather_edge.py"), leaky, feathered, "--mode", "radial"],
                env=env, capture_output=True, text=True, check=True,
            )
            chk_out2 = subprocess.run(
                [sys.executable, os.path.join(TOOLS_DIR, "art", "feather_edge.py"), feathered, "--check-only"],
                env=env, capture_output=True, text=True, check=True,
            ).stdout
            self.assertIn("'hasLeak': False", chk_out2)

            made = set(_read_made(cat_dir))
            expected = [
                atlas_out,
                wav_out,
                ink_out,
                pat_out,
                elem_out,
                cut_out,
                fang_out,
                os.path.join(blades_dir, "T_Blade_Sword.png"),
                os.path.join(rocks_dir, "T_RockTumble_4x4.png"),
                os.path.join(bolts_dir, "T_Bolt_1x4.png"),
                anime_out,
                unpack_out,
                feathered,
            ]
            for path in expected:
                self.assertIn(os.path.abspath(path).replace("\\", "/"), made)


if __name__ == "__main__":
    unittest.main()
