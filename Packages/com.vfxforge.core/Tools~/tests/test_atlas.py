# python -m unittest discover -s "G:/VfxForge/Tools~/tests"
# 그림판 묶기: 옅어짐 0(계속 타는 불꽃처럼 끝까지 진하게)이어도 된다(12-10).
import os, sys, glob, tempfile, subprocess, unittest
import numpy as np
from PIL import Image

HERE = os.path.dirname(__file__)
ATLAS = os.path.join(HERE, "..", "atlas.py")


class AtlasTests(unittest.TestCase):
    def test_fade_zero_keeps_last_frame_opaque(self):
        with tempfile.TemporaryDirectory() as d:
            fr = os.path.join(d, "frames"); os.makedirs(fr)
            for i in range(4):
                Image.new("RGBA", (16, 16), (255, 128, 0, 255)).save(os.path.join(fr, "f%04d.png" % (i + 1)))
            out = os.path.join(d, "a.png")
            r = subprocess.run([sys.executable, ATLAS, "--frames", fr, "--out", out, "--grid", "2", "--first", "0", "--fade", "0", "--border", "0"],
                               capture_output=True, text=True)
            self.assertEqual(r.returncode, 0, r.stderr)
            a = np.array(Image.open(out))
            self.assertEqual(a.shape, (32, 32, 4))
            self.assertTrue((a[16:, 16:, 3] == 255).all(), "마지막 칸도 진하게")

    def test_hold_repeats_frames_for_koma_playback_and_supports_rect_grid(self):
        with tempfile.TemporaryDirectory() as d:
            fr = os.path.join(d, "frames"); os.makedirs(fr)
            for i in range(4):
                val = 40 * (i + 1)
                Image.new("RGBA", (16, 16), (val, val, val, 255)).save(os.path.join(fr, "f%04d.png" % (i + 1)))
            out = os.path.join(d, "koma.png")
            r = subprocess.run([sys.executable, ATLAS, "--frames", fr, "--out", out, "--cols", "4", "--rows", "2",
                                "--first", "0", "--hold", "2", "--fade", "0", "--border", "0"],
                               capture_output=True, text=True)
            self.assertEqual(r.returncode, 0, r.stderr)
            a = np.array(Image.open(out))
            self.assertEqual(a.shape, (32, 64, 4))
            # 칸 0과 칸 1은 같은 장(2코마 홀드), 칸 2와 칸 3도 같은 장, 칸 0과 칸 2는 다른 장
            c0 = a[:16, :16, 0].mean()
            c1 = a[:16, 16:32, 0].mean()
            c2 = a[:16, 32:48, 0].mean()
            self.assertEqual(c0, c1, "2코마 홀드: 연속 두 칸이 같은 포즈")
            self.assertNotEqual(c0, c2, "다음 포즈로 넘어감")


if __name__ == "__main__":
    unittest.main()
