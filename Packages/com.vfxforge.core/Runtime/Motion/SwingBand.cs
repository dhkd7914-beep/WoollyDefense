using System.Collections.Generic;
using UnityEngine;

namespace VfxForge
{
    /// 베기 표본(칼자루→칼끝)에서 띠 메시를 만든다. 약속 좌표(바깥 반지름 1) 그대로라 띄울 때 반지름만큼 키운다.
    /// 바깥 가장자리 = lerp(칼자루, 칼끝, bandOut): 칼끝 길을 그대로 따른다. 안쪽은 바깥에서 띠 폭 × w(u)만큼 안으로.
    /// w(u) = 1 - taper·((u-0.62)/(u<0.62 ? 0.62 : 0.38))². UV: u = 베기 안 시간 비율, v = 안 0 → 바깥 1. 노멀 +Y.
    public static class SwingBand
    {
        public const float WidestAt = 0.62f;
        static readonly Dictionary<(VfxMotionEvent, int, int, int, int), Mesh> cache = new Dictionary<(VfxMotionEvent, int, int, int, int), Mesh>();

        static int Q(float x) => Mathf.RoundToInt(x * 1000f);

        /// 만든 띠 메시를 모두 지운다. 재생을 시작할 때 저절로 불린다(도메인 리로드를 끈 재생에서도 남지 않게).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Clear()
        {
            foreach (var m in cache.Values)
                if (m != null) { if (Application.isPlaying) Object.Destroy(m); else Object.DestroyImmediate(m); }
            cache.Clear();
        }

        public static Mesh Get(VfxMotionEvent e, float bandIn, float bandOut, float taper, float cup)
        {
            var key = (e, Q(bandIn), Q(bandOut), Q(taper), Q(cup));
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = Build(e, bandIn, bandOut, taper, cup);
            cache[key] = m;
            return m;
        }

        /// 표본 사이에 칼날이 StepDeg보다 많이 돌거나 칼(자루·끝) 길이 그만큼 꺾이면 그 사이를 나눈다:
        /// 자루는 표본을 지나는 곡선(캣멀-롬)을 따라, 칼날(자루→칼끝)은 호를 따라(Slerp).
        /// 아주 빠른 베기(한두 장에 수십 도)나 몸이 돌며 칼이 크게 옮겨 가는 베기가 꺾은선으로 보이지 않게.
        public const float StepDeg = 6f;

        static float Turn(Vector3[] p, int i)
        {
            if (i <= 0 || i >= p.Length - 1) return 0f;
            Vector3 a = p[i] - p[i - 1], b = p[i + 1] - p[i];
            if (a.sqrMagnitude < 1e-12f || b.sqrMagnitude < 1e-12f) return 0f;
            return Vector3.Angle(a, b);
        }

        /// p1→p2 사이 f(0~1) 자리. 이웃 p0·p3로 기울기를 잡는 균일 캣멀-롬(표본을 그대로 지난다).
        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float f)
        {
            float f2 = f * f, f3 = f2 * f;
            return 0.5f * (2f * p1 + (p2 - p0) * f + (2f * p0 - 5f * p1 + 4f * p2 - p3) * f2 + (3f * p1 - p0 - 3f * p2 + p3) * f3);
        }

        /// 끝 표본 밖의 가상 표본: 셋 이상이면 이차로 이어(곡률 유지), 둘이면 곧게.
        static Vector3 Before(Vector3[] p) => p.Length >= 3 ? 3f * p[0] - 3f * p[1] + p[2] : 2f * p[0] - p[1];
        static Vector3 After(Vector3[] p) { int n = p.Length; return n >= 3 ? 3f * p[n - 1] - 3f * p[n - 2] + p[n - 3] : 2f * p[n - 1] - p[n - 2]; }

        /// 띠가 쓰는 촘촘한 표본(칼자루, 칼끝, 시각). 재기도 이것으로 그려진 띠와 같은 길을 본다.
        public static (System.Collections.Generic.List<Vector3> h, System.Collections.Generic.List<Vector3> t, System.Collections.Generic.List<float> tm) Dense(VfxMotionEvent e)
        {
            var H = new System.Collections.Generic.List<Vector3>(); var T = new System.Collections.Generic.List<Vector3>(); var M = new System.Collections.Generic.List<float>();
            int n = e.tips.Length;
            var hs = e.hilts; var ts = e.tips;
            for (int i = 0; i < n; i++)
            {
                if (i > 0)
                {
                    Vector3 d0 = ts[i - 1] - hs[i - 1], d1 = ts[i] - hs[i];
                    float deg = Mathf.Max(Vector3.Angle(d0, d1), Turn(ts, i - 1), Turn(ts, i), Turn(hs, i - 1), Turn(hs, i));
                    int sub = Mathf.Min(32, Mathf.CeilToInt(deg / StepDeg));
                    Vector3 h0 = i >= 2 ? hs[i - 2] : Before(hs), h3 = i + 1 < n ? hs[i + 1] : After(hs);
                    for (int k = 1; k < sub; k++)
                    {
                        float f = k / (float)sub;
                        var h = CatmullRom(h0, hs[i - 1], hs[i], h3, f);
                        H.Add(h); T.Add(h + Vector3.Slerp(d0, d1, f)); M.Add(Mathf.Lerp(e.times[i - 1], e.times[i], f));
                    }
                }
                H.Add(hs[i]); T.Add(ts[i]); M.Add(e.times[i]);
            }
            return (H, T, M);
        }

        public static Mesh Build(VfxMotionEvent e, float bandIn, float bandOut, float taper, float cup, int maxSegments = 256)
        {
            if (e.tips == null || e.tips.Length < 2) throw new System.ArgumentException("베기 표본이 둘보다 적다");
            var (hs, ts, tm) = Dense(e);
            int n = ts.Count;
            int segs = Mathf.Min(n - 1, Mathf.Max(1, maxSegments));
            var idx = new int[segs + 1];
            for (int k = 0; k <= segs; k++) idx[k] = Mathf.RoundToInt(k * (n - 1) / (float)segs);
            float t0 = tm[0], t1 = tm[n - 1], span = Mathf.Max(1e-6f, t1 - t0);

            var v = new Vector3[(segs + 1) * 2];
            var uv = new Vector2[v.Length];
            var nor = new Vector3[v.Length];
            var col = new Color32[v.Length];
            var tri = new int[segs * 6];
            for (int k = 0; k <= segs; k++)
            {
                int i = idx[k];
                float u = (tm[i] - t0) / span;
                var h = hs[i]; var t = ts[i];
                var outer = Vector3.LerpUnclamped(h, t, bandOut);
                var full = Vector3.LerpUnclamped(h, t, bandIn);
                float x = (u - WidestAt) / (u < WidestAt ? WidestAt : 1f - WidestAt);
                float w = Mathf.Max(0f, 1f - taper * x * x);
                var inner = outer + (full - outer) * w;
                outer.y += cup;
                v[k * 2] = inner; v[k * 2 + 1] = outer;
                uv[k * 2] = new Vector2(u, 0f); uv[k * 2 + 1] = new Vector2(u, 1f);
                nor[k * 2] = nor[k * 2 + 1] = Vector3.up;
                col[k * 2] = col[k * 2 + 1] = new Color32(255, 255, 255, 255);
            }
            for (int k = 0; k < segs; k++)
            {
                int a = k * 2, o = k * 6;
                tri[o] = a; tri[o + 1] = a + 1; tri[o + 2] = a + 2;
                tri[o + 3] = a + 2; tri[o + 4] = a + 1; tri[o + 5] = a + 3;
            }
            var m = new Mesh { name = $"SwingBand_{e.kind}{e.index}", hideFlags = HideFlags.DontSave };
            m.vertices = v; m.uv = uv; m.normals = nor; m.colors32 = col; m.triangles = tri;
            m.RecalculateBounds();
            return m;
        }
    }
}
