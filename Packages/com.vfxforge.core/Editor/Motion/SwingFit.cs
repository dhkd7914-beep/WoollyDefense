using System.Collections.Generic;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 베기 한 번의 면, 원 중심, 반지름, 휩쓴 각. 모두 몸 뿌리 공간.
    public struct SwingFrame
    {
        public Vector3 center, normal, mid;
        public float outer, inner, startDeg, endDeg;
        public bool fallbackCenter;

        /// 약속 좌표(면 XZ, 법선 +Y, 가운데 +Z, 칼은 -X → +X) → 몸 뿌리 공간 회전.
        public Quaternion Rotation => Quaternion.LookRotation(mid, normal);
    }

    /// 칼자루·칼끝 표본에서 베기 면과 원을 맞춘다.
    /// 면: 가중 공분산의 가장 작은 고유벡터. 원: 면 위 대수적 최소제곱(Kasa). 칼끝 반지름 흩어짐이 25%를 넘으면 칼자루 평균을 중심으로.
    public static class SwingFit
    {
        public const float FallbackSpread = 0.25f;

        public static SwingFrame Fit(IList<Vector3> hilts, IList<Vector3> tips, IList<float> weights)
        {
            int n = tips.Count;
            // 1. 면
            double sw = 0; var m = Vector3.zero;
            for (int i = 0; i < n; i++) { float w = W(weights, i); m += (tips[i] + hilts[i]) * w; sw += 2 * w; }
            m /= (float)System.Math.Max(sw, 1e-9);
            var cov = new double[3, 3];
            for (int i = 0; i < n; i++)
            {
                float w = W(weights, i);
                Acc(cov, tips[i] - m, w);
                Acc(cov, hilts[i] - m, w);
            }
            var nrm = SmallestEigenvector(cov).normalized;
            var u = Vector3.Cross(nrm, Mathf.Abs(nrm.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var v = Vector3.Cross(nrm, u);

            // 2. 원(칼끝, 면 위 2D)
            var c2 = CircleFit(tips, weights, m, u, v);
            var center = m + u * c2.x + v * c2.y;
            float mean = 0f, sq = 0f;
            for (int i = 0; i < n; i++) { float d = Planar(tips[i] - center, nrm).magnitude; mean += d; sq += d * d; }
            mean /= n;
            float spread = Mathf.Sqrt(Mathf.Max(0f, sq / n - mean * mean)) / Mathf.Max(mean, 1e-6f);
            bool fallback = float.IsNaN(c2.x) || spread > FallbackSpread;
            if (fallback)
            {
                var hm = Vector3.zero; float hw = 0f;
                for (int i = 0; i < n; i++) { float w = W(weights, i); hm += hilts[i] * w; hw += w; }
                hm /= Mathf.Max(hw, 1e-6f);
                center = hm - nrm * Vector3.Dot(hm - m, nrm);
            }

            // 3. 각(되감김 풀기). 줄어들면 법선을 뒤집는다.
            var ang = new float[n];
            for (int i = 0; i < n; i++)
            {
                var d = tips[i] - center;
                float a = Mathf.Atan2(Vector3.Dot(d, v), Vector3.Dot(d, u)) * Mathf.Rad2Deg;
                if (i > 0) a = ang[i - 1] + Mathf.DeltaAngle(ang[i - 1], a);
                ang[i] = a;
            }
            if (ang[n - 1] < ang[0])
            {
                nrm = -nrm; v = -v;
                for (int i = 0; i < n; i++) ang[i] = -ang[i];
            }
            float a0 = ang[0], a1 = ang[n - 1], am = (a0 + a1) * 0.5f;
            var mid = (Mathf.Cos(am * Mathf.Deg2Rad) * u + Mathf.Sin(am * Mathf.Deg2Rad) * v).normalized;

            float outer = 0f, inner = 0f;
            for (int i = 0; i < n; i++)
            {
                outer += Planar(tips[i] - center, nrm).magnitude;
                inner += Planar(hilts[i] - center, nrm).magnitude;
            }
            return new SwingFrame
            {
                center = center, normal = nrm, mid = mid,
                outer = outer / n, inner = inner / n,
                startDeg = a0 - am, endDeg = a1 - am,
                fallbackCenter = fallback,
            };
        }

        /// 몸 뿌리 공간 점 → 약속 좌표(바깥 반지름 1).
        public static Vector3 ToConvention(SwingFrame f, Vector3 p) =>
            Quaternion.Inverse(f.Rotation) * (p - f.center) / Mathf.Max(f.outer, 1e-6f);

        static float W(IList<float> w, int i) => w != null && i < w.Count ? Mathf.Max(0f, w[i]) : 1f;

        static Vector3 Planar(Vector3 d, Vector3 n) => d - n * Vector3.Dot(d, n);

        static void Acc(double[,] c, Vector3 d, float w)
        {
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++)
                    c[a, b] += w * d[a] * d[b];
        }

        /// x²+y²+Dx+Ey+F=0 가중 최소제곱. 2D 중심을 돌려준다(풀 수 없으면 NaN).
        static Vector2 CircleFit(IList<Vector3> pts, IList<float> weights, Vector3 m, Vector3 u, Vector3 v)
        {
            var A = new double[3, 3]; var B = new double[3];
            for (int i = 0; i < pts.Count; i++)
            {
                var d = pts[i] - m;
                double x = Vector3.Dot(d, u), y = Vector3.Dot(d, v), z = -(x * x + y * y), w = W(weights, i);
                double[] r = { x, y, 1 };
                for (int a = 0; a < 3; a++)
                {
                    for (int b = 0; b < 3; b++) A[a, b] += w * r[a] * r[b];
                    B[a] += w * r[a] * z;
                }
            }
            var s = Solve3(A, B);
            if (s == null) return new Vector2(float.NaN, float.NaN);
            return new Vector2((float)(-s[0] / 2), (float)(-s[1] / 2));
        }

        static double[] Solve3(double[,] A, double[] B)
        {
            var M = new double[3, 4];
            for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) M[i, j] = A[i, j]; M[i, 3] = B[i]; }
            for (int c = 0; c < 3; c++)
            {
                int p = c;
                for (int r = c + 1; r < 3; r++) if (System.Math.Abs(M[r, c]) > System.Math.Abs(M[p, c])) p = r;
                if (System.Math.Abs(M[p, c]) < 1e-12) return null;
                for (int j = 0; j < 4; j++) { var t = M[c, j]; M[c, j] = M[p, j]; M[p, j] = t; }
                for (int r = 0; r < 3; r++)
                {
                    if (r == c) continue;
                    double f = M[r, c] / M[c, c];
                    for (int j = c; j < 4; j++) M[r, j] -= f * M[c, j];
                }
            }
            return new[] { M[0, 3] / M[0, 0], M[1, 3] / M[1, 1], M[2, 3] / M[2, 2] };
        }

        /// 대칭 3×3 야코비 회전으로 가장 작은 고윳값의 벡터.
        public static Vector3 SmallestEigenvector(double[,] a0)
        {
            var a = (double[,])a0.Clone();
            var V = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 32; sweep++)
            {
                double off = a[0, 1] * a[0, 1] + a[0, 2] * a[0, 2] + a[1, 2] * a[1, 2];
                if (off < 1e-18) break;
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        if (System.Math.Abs(a[p, q]) < 1e-15) continue;
                        double th = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = System.Math.Sign(th) / (System.Math.Abs(th) + System.Math.Sqrt(th * th + 1));
                        if (th == 0) t = 1;
                        double c = 1 / System.Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < 3; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq; a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk; a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double vkp = V[k, p], vkq = V[k, q];
                            V[k, p] = c * vkp - s * vkq; V[k, q] = s * vkp + c * vkq;
                        }
                    }
            }
            int min = 0;
            for (int i = 1; i < 3; i++) if (a[i, i] < a[min, min]) min = i;
            return new Vector3((float)V[0, min], (float)V[1, min], (float)V[2, min]);
        }
    }
}
