using System;
using System.Collections.Generic;
using System.Linq;

namespace VfxForge.Editor.Seq
{
    /// 대본 시계(12-10): 장면 시간이 흐르는 빠르기를 벽시간 구간마다 정한 표. 멈춤(히트스톱)은 빠르기 rate(기본 0)인 구간,
    /// 느려짐(slow)은 1→rate→1 사다리꼴(ramp) 구간이다. 길이(dur)는 모두 벽시간(화면에 보이는 길이).
    /// 배치: 장면 순(같은 시각이면 멈춤 먼저 → 그 뒤 구간은 멈춤 끝에서). 어떤 구간 안에서 시작하는 구간은 그 구간을 쪼개
    /// 잠시 세우고, 끝나면 남은 몫을 잇는다(느려짐 안의 마무리 멈춤 → 멈춤 뒤에도 느려짐이 이어짐).
    /// 멈춤만 있으면 WallAt은 옛 Seq.WallAt(t + 앞 멈춤 합)과 같다.
    public sealed class SeqClock
    {
        public const float Dt = 1f / 60f;

        public class Hold
        {
            public float scene, dur, rate, ramp, wall;
            public bool stop, key;
            public string role, by, on;
            internal int order;
        }

        class Piece { public double w0, w1, local0; public Hold h; }

        readonly List<Hold> holds = new List<Hold>();
        readonly List<Piece> pieces = new List<Piece>();
        List<Hold> stops = new List<Hold>(), keys = new List<Hold>();
        int added;

        public List<Hold> Holds => holds;
        public IReadOnlyList<Hold> Stops => stops;
        public IReadOnlyList<Hold> Keys => keys;
        public bool Any => holds.Count > 0;

        static int Strength(string role) => role == "finisher" ? 3 : role == "heavy" ? 2 : role == "light" ? 1 : 0;

        /// 같은 장면 시각(1e-3)의 멈춤은 하나로: 긴 길이, 센 역할, key는 어느 쪽이든 키면 키.
        public void AddStop(float scene, float dur, float rate = 0f, string role = null, bool key = true, string by = null, string on = null)
        {
            var same = holds.FirstOrDefault(h => h.stop && Math.Abs(h.scene - scene) < 1e-3f);
            if (same != null)
            {
                if (dur > same.dur) { same.dur = dur; same.rate = rate; }
                if (Strength(role) > Strength(same.role)) same.role = role;
                same.key |= key;
                same.by = same.by ?? by; same.on = same.on ?? on;
            }
            else holds.Add(new Hold { scene = scene, dur = Math.Max(0f, dur), rate = Math.Max(0f, rate), role = role, key = key, by = by, on = on, stop = true, order = added++ });
            Build();
        }

        public void AddSlow(float scene, float dur, float rate, float ramp)
        {
            if (rate < 0.1f - 1e-6f || rate > 2f + 1e-6f) throw new RecipeError("slow.rate", $"{rate} — 0.1~2.0이어야 한다(1보다 크면 빨라짐)");
            if (dur <= 0f) throw new RecipeError("slow.dur", "0보다 커야 한다(벽시간 초)");
            holds.Add(new Hold { scene = scene, dur = dur, rate = rate, ramp = Math.Max(0f, Math.Min(ramp, dur * 0.5f)), stop = false, order = added++ });
            Build();
        }

        void Build()
        {
            pieces.Clear();
            foreach (var h in holds.OrderBy(h => h.scene).ThenBy(h => h.stop ? 0 : 1).ThenBy(h => h.order))
            {
                double w = WallOf(h.scene);
                // 같은 장면 시각에 이미 놓인 멈춤 뒤로
                foreach (var p in pieces) if (p.h.stop && p.h != h && Math.Abs(p.h.scene - h.scene) < 1e-4f && p.w1 > w) w = p.w1;
                // w를 품은 조각을 쪼갠다
                for (int i = 0; i < pieces.Count; i++)
                {
                    var p = pieces[i];
                    if (p.w0 < w - 1e-9 && p.w1 > w + 1e-9)
                    {
                        var rest = new Piece { w0 = w, w1 = p.w1, local0 = p.local0 + (w - p.w0), h = p.h };
                        p.w1 = w;
                        pieces.Insert(i + 1, rest);
                        break;
                    }
                }
                foreach (var p in pieces) if (p.w0 >= w - 1e-9) { p.w0 += h.dur; p.w1 += h.dur; }
                pieces.Add(new Piece { w0 = w, w1 = w + h.dur, local0 = 0, h = h });
                pieces.Sort((a, b) => a.w0.CompareTo(b.w0));
                h.wall = (float)w;
            }
            stops = holds.Where(h => h.stop).OrderBy(h => h.scene).ToList();
            keys = stops.Where(h => h.key).ToList();
        }

        /// 구간 하나의 자기 시간 [a, b] 동안 장면이 나아가는 양.
        static double Integral(Hold h, double a, double b)
        {
            if (b <= a) return 0;
            if (h.stop) return h.rate * (b - a);
            return (b - a) + (h.rate - 1.0) * (G(h, b) - G(h, a));
        }

        /// 느려짐 모양 g(τ)(0→1→0 사다리꼴)의 적분 0..x.
        static double G(Hold h, double x)
        {
            double D = h.dur, r = h.ramp;
            x = Math.Max(0, Math.Min(D, x));
            if (r <= 1e-9) return x;
            if (x <= r) return x * x / (2 * r);
            if (x <= D - r) return r / 2 + (x - r);
            double y = D - x;
            return r / 2 + (D - 2 * r) + (r / 2 - y * y / (2 * r));
        }

        static double RateOf(Hold h, double tau)
        {
            if (h.stop) return h.rate;
            double g = h.ramp <= 1e-9 ? 1 : Math.Min(1, Math.Min(tau / h.ramp, (h.dur - tau) / h.ramp));
            return 1 + (h.rate - 1) * Math.Max(0, g);
        }

        double SceneOf(double wall)
        {
            double wp = 0, sp = 0;
            foreach (var p in pieces)
            {
                if (wall <= p.w0) return sp + (wall - wp);
                double s0 = sp + (p.w0 - wp);
                if (wall < p.w1) return s0 + Integral(p.h, p.local0, p.local0 + (wall - p.w0));
                sp = s0 + Integral(p.h, p.local0, p.local0 + (p.w1 - p.w0)); wp = p.w1;
            }
            return sp + (wall - wp);
        }

        /// 장면 시각에 처음 닿는 벽시각.
        double WallOf(double scene)
        {
            double wp = 0, sp = 0;
            foreach (var p in pieces)
            {
                double s0 = sp + (p.w0 - wp);
                if (scene <= s0 + 1e-9) return wp + (scene - sp);
                double s1 = s0 + Integral(p.h, p.local0, p.local0 + (p.w1 - p.w0));
                if (scene <= s1 + 1e-9 && s1 > s0 + 1e-12)
                {
                    double lo = p.w0, hi = p.w1;
                    for (int i = 0; i < 60; i++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (s0 + Integral(p.h, p.local0, p.local0 + (mid - p.w0)) >= scene - 1e-12) hi = mid; else lo = mid;
                    }
                    return hi;
                }
                sp = s1; wp = p.w1;
            }
            return wp + (scene - sp);
        }

        public float WallAt(float scene) => (float)WallOf(scene);
        public float SceneAt(float wall) => (float)SceneOf(wall);

        /// 지금 장이 멈춤 안인가(옛 판정: 장면이 멈춤 시각에 닿았고 벽시각이 멈춤 창 안).
        public Hold StopAt(float wall, float scene)
        {
            foreach (var p in pieces)
                if (p.h.stop && scene >= p.h.scene - 1e-4f && wall >= p.w0 - 1e-4 && wall < p.w1 - 1e-4) return p.h;
            return null;
        }

        /// 이 장(wall~wall+Dt)에서 장면이 나아갈 빠르기. 멈춤이면 그 rate, 느려짐이면 그 장 안 평균(느려짐 조각만 본다 —
        /// 멈춤은 StopAt이 옛 판정대로 맡으므로 멈춤 직전 장은 1이다).
        public float FrameRate(float wall, float scene)
        {
            var s = StopAt(wall, scene);
            if (s != null) return s.rate;
            double a = wall, b = wall + Dt, dev = 0;
            foreach (var p in pieces)
            {
                if (p.h.stop || p.w1 <= a || p.w0 >= b) continue;
                double x0 = Math.Max(a, p.w0), x1 = Math.Min(b, p.w1);
                dev += Integral(p.h, p.local0 + (x0 - p.w0), p.local0 + (x1 - p.w0)) - (x1 - x0);
            }
            return (float)(1 + dev / Dt);
        }

        /// 지금 장의 빠르기(소리 피치용): 멈춤이면 그 rate, 느려짐이면 그 순간 값.
        public float RateNow(float wall, float scene)
        {
            var s = StopAt(wall, scene);
            if (s != null) return s.rate;
            foreach (var p in pieces)
                if (!p.h.stop && wall >= p.w0 && wall < p.w1) return (float)RateOf(p.h, p.local0 + (wall - p.w0));
            return 1f;
        }
    }
}
