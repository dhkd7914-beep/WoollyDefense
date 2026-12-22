using System.IO;
using UnityEngine;

namespace VfxForge.Editor
{
    public class CompareResult
    {
        /// 0(같음)~1. RGB 차이의 평균.
        public float meanDiff;
        /// 3×3 구역별 평균 차이(왼쪽 위부터 행 순서).
        public float[] regionDiff = new float[9];
        public float lumaA, lumaB;
    }

    /// 두 그림을 비교한다(게임 화면 대 미리보기 등). 크기가 다르면 B를 A 크기로 맞추고, 나란히 붙인 그림을 저장한다.
    public static class Compare
    {
        public static CompareResult Run(string pngA, string pngB, string outPng)
        {
            var a = Load(pngA);
            var b = Load(pngB);
            try
            {
                int w = a.width, h = a.height;
                var pa = a.GetPixels32();
                var pb = new Color32[w * h];
                if (b.width == w && b.height == h) pb = b.GetPixels32();
                else
                    for (int j = 0; j < h; j++)
                        for (int i = 0; i < w; i++)
                            pb[j * w + i] = b.GetPixelBilinear((i + 0.5f) / w, (j + 0.5f) / h);

                var res = new CompareResult();
                var regSum = new double[9]; var regN = new int[9];
                double sum = 0, la = 0, lb = 0;
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        var x = pa[j * w + i]; var y = pb[j * w + i];
                        double d = (System.Math.Abs(x.r - y.r) + System.Math.Abs(x.g - y.g) + System.Math.Abs(x.b - y.b)) / (3.0 * 255.0);
                        sum += d;
                        la += Luma(x); lb += Luma(y);
                        int rx = Mathf.Min(2, i * 3 / w), ry = Mathf.Min(2, (h - 1 - j) * 3 / h);
                        regSum[ry * 3 + rx] += d; regN[ry * 3 + rx]++;
                    }
                int n = w * h;
                res.meanDiff = (float)(sum / n);
                res.lumaA = (float)(la / n);
                res.lumaB = (float)(lb / n);
                for (int k = 0; k < 9; k++) res.regionDiff[k] = regN[k] > 0 ? (float)(regSum[k] / regN[k]) : 0f;

                if (!string.IsNullOrEmpty(outPng))
                {
                    var side = new Texture2D(w * 2, h, TextureFormat.RGB24, false);
                    try
                    {
                        side.SetPixels32(0, 0, w, h, pa);
                        side.SetPixels32(w, 0, w, h, pb);
                        side.Apply(false);
                        var dir = Path.GetDirectoryName(outPng);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.WriteAllBytes(outPng, side.EncodeToPNG());
                    }
                    finally { Object.DestroyImmediate(side); }
                }
                return res;
            }
            finally
            {
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        static double Luma(Color32 c) => (0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b) / 255.0;

        static Texture2D Load(string path)
        {
            if (!File.Exists(path)) throw new RecipeError("compare", $"그림이 없다: {path}");
            var t = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (!t.LoadImage(File.ReadAllBytes(path))) { Object.DestroyImmediate(t); throw new RecipeError("compare", $"그림을 못 읽었다: {path}"); }
            return t;
        }
    }
}
