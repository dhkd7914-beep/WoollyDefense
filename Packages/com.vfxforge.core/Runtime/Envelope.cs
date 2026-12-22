using System.Collections.Generic;
using UnityEngine;

namespace VfxForge
{
    /// 겹의 때를 파티클 설정으로 옮긴다. 굽기와 재생기가 같이 쓴다.
    public static class Envelope
    {
        public static float Alpha(LayerTiming t, float flightSeconds, float age)
        {
            if (age < 0f) return 0f;
            float s = t.Sustain(flightSeconds);
            if (age < t.appear) return t.appear > 0f ? age / t.appear : 1f;
            age -= t.appear;
            if (age < t.peak) return 1f;
            age -= t.peak;
            if (age < s) return t.sustainLevel;
            age -= s;
            if (age < t.fade) return t.sustainLevel * (1f - age / t.fade);
            return 0f;
        }

        /// 그라디언트 알파 점은 여덟까지다(Unity).
        const int MaxKeys = 8;

        /// 점 사이를 곧게 이은 값. 점은 시각 차례.
        public static float Line(Vector2[] keys, float t)
        {
            if (t <= keys[0].x) return keys[0].y;
            for (int i = 1; i < keys.Length; i++)
                if (t <= keys[i].x)
                    return Mathf.Lerp(keys[i - 1].y, keys[i].y, (t - keys[i - 1].x) / Mathf.Max(1e-6f, keys[i].x - keys[i - 1].x));
            return keys[keys.Length - 1].y;
        }

        /// 시간 모양 × 겹 색 알파. 두 쪽의 점을 다 쓰고, 여덟을 넘으면 빼도 모양이 가장 덜 바뀌는 점부터 뺀다.
        static GradientAlphaKey[] Tinted(GradientAlphaKey[] shape, Vector2[] tint)
        {
            var line = new Vector2[shape.Length];
            for (int i = 0; i < shape.Length; i++) line[i] = new Vector2(shape[i].time, shape[i].alpha);
            var pts = new List<Vector2>();
            void Put(float t)
            {
                t = Mathf.Clamp01(t);
                foreach (var p in pts) if (Mathf.Abs(p.x - t) < 1e-4f) return;
                pts.Add(new Vector2(t, Line(line, t) * Mathf.Clamp01(Line(tint, t))));
            }
            foreach (var k in line) Put(k.x);
            foreach (var k in tint) Put(k.x);
            pts.Sort((a, b) => a.x.CompareTo(b.x));
            while (pts.Count > MaxKeys)
            {
                int drop = 1; float least = float.MaxValue;
                for (int i = 1; i < pts.Count - 1; i++)
                {
                    Vector2 a = pts[i - 1], b = pts[i + 1];
                    // 빼면 생기는 세모의 넓이
                    float d = Mathf.Abs(pts[i].y - Mathf.Lerp(a.y, b.y, (pts[i].x - a.x) / (b.x - a.x))) * (b.x - a.x);
                    if (d < least) { least = d; drop = i; }
                }
                pts.RemoveAt(drop);
            }
            var o = new GradientAlphaKey[pts.Count];
            for (int i = 0; i < o.Length; i++) o[i] = new GradientAlphaKey(pts[i].y, pts[i].x);
            return o;
        }

        /// 시작 지연, 수명, 수명 동안의 알파(색 키는 그대로 둔다), custom data(x 침식, y 휩쓸기)를 맞춘다.
        /// tint: 겹 color의 alpha 점들 (수명 0~1, 알파). 있으면 시간 모양에 곱한다. 없거나 비면 시간 모양만.
        public static void Apply(ParticleSystem ps, LayerTiming t, float flightSeconds, Vector2[] tint = null)
            => Apply(ps, t, flightSeconds, tint, false);

        public static void Apply(ParticleSystem ps, LayerTiming t, float flightSeconds, Vector2[] tint, bool keepCustomData)
        {
            float life = Mathf.Max(0.001f, t.Life(flightSeconds));
            float s = t.Sustain(flightSeconds);
            var main = ps.main;
            main.startDelay = Mathf.Max(0f, t.start);
            main.startLifetime = life;
            main.duration = Mathf.Max(0.05f, life);

            float a = t.appear / life, ap = (t.appear + t.peak) / life, aps = (t.appear + t.peak + s) / life;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var old = col.color.mode == ParticleSystemGradientMode.Gradient ? col.color.gradient : null;
            var keys = old != null ? old.colorKeys : new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) };
            var alpha = new[]
            {
                new GradientAlphaKey(t.appear > 0f ? 0f : 1f, 0f),
                new GradientAlphaKey(1f, Mathf.Clamp(a, 0.0005f, 0.997f)),
                new GradientAlphaKey(1f, Mathf.Clamp(ap, 0.001f, 0.998f)),
                new GradientAlphaKey(t.sustainLevel, Mathf.Clamp(aps, 0.0015f, 0.999f)),
                new GradientAlphaKey(t.fade > 0f ? 0f : t.sustainLevel, 1f),
            };
            if (tint != null && tint.Length > 0) alpha = Tinted(alpha, tint);
            var g = new Gradient();
            g.SetKeys(keys, alpha);
            col.color = new ParticleSystem.MinMaxGradient(g);

            // 외부 셰이더의 CD1·CD2는 이미 수명 비율 기준이다. 비행 시간만 바뀌면 그대로 둔다.
            if (keepCustomData) return;
            var cd = ps.customData;
            cd.enabled = true;
            cd.SetMode(ParticleSystemCustomData.Custom1, ParticleSystemCustomDataMode.Vector);
            cd.SetVectorComponentCount(ParticleSystemCustomData.Custom1, 2);
            float erodeFrom = Mathf.Clamp01(aps);
            cd.SetVector(ParticleSystemCustomData.Custom1, 0, new ParticleSystem.MinMaxCurve(1f,
                t.fade > 0f ? new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(Mathf.Min(erodeFrom, 0.999f), 0f), new Keyframe(1f, 1f))
                            : AnimationCurve.Constant(0f, 1f, 0f)));
            float sw = t.sweep > 0f ? t.sweep : t.appear, sa = sw / life;
            cd.SetVector(ParticleSystemCustomData.Custom1, 1, new ParticleSystem.MinMaxCurve(1f,
                sw > 0f ? new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(Mathf.Clamp(sa, 0.001f, 1f), 1f), new Keyframe(1f, 1f))
                        : AnimationCurve.Constant(0f, 1f, 1f)));
        }
    }
}
