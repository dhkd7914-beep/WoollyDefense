using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 헛침 재기(키 멈춤 첫 장, Seq.KeyHit). 12-10에 오경보 둘을 고쳤다.
    /// - 쌍검·두 앞발: 첫 칼만 재서 다른 손으로 찔러도 헛침이 났다 → 모든 칼의 쓸림 중 몸통에 가장 가까운 것.
    /// - 맨손 마법(시험 02): 날아가는 fx 없이 적 곁에서 터지면 가슴~손 선을 재서 "칼선이 4.31 m"가 났다
    ///   → 칼 없는 몸은 그 순간 맞는 몸 곁 이펙트를 잴 수 있으면 그 거리(fxGap)로만 본다. 이펙트가 없으면 주먹 헛침으로 손을 잰다.
    public static class SeqWhiff
    {
        /// 칼마다 표본 꺾은선(앞 장 마지막 표본부터 이번 장까지, 장 사이 넷으로 나눔)이 몸통 선분 b0~b1에 가장 가까운 두 점.
        /// 칼끝은 한 장(1/60초)에 1 m 넘게 지나가므로 멈춘 장 칼선만 재면 제대로 벤 것도 멀게 나온다.
        public static (Vector3 a, Vector3 b) Closest(IReadOnlyList<IReadOnlyList<(float t, Vector3 h, Vector3 p)>> sweeps, Vector3 b0, Vector3 b1)
        {
            (Vector3 a, Vector3 b) best = (b1, b1);
            float bd = float.MaxValue;
            void Take((Vector3 a, Vector3 b) c)
            {
                float d = (c.a - c.b).sqrMagnitude;
                if (d < bd) { bd = d; best = c; }
            }
            foreach (var sw in sweeps)
            {
                if (sw == null || sw.Count == 0) continue;
                Take(Seq.SegSeg(sw[0].h, sw[0].p, b0, b1));
                for (int i = 1; i < sw.Count; i++)
                    for (int q = 1; q <= 4; q++)
                    {
                        float u = q / 4f;
                        Take(Seq.SegSeg(Vector3.Lerp(sw[i - 1].h, sw[i].h, u), Vector3.Lerp(sw[i - 1].p, sw[i].p, u), b0, b1));
                    }
            }
            return best;
        }

        /// 칼선(맨손이면 가슴~손) 헛침 거리를 볼지. −1 = 안 본다(헛침은 fxGap으로만).
        /// 멀리서 맞힘(날아가 닿는 fx)이면 안 본다. 칼 없는 몸은 그 순간 맞는 몸 곁 이펙트를 쟀으면 안 본다.
        /// 베기 칼선 표본(칼자루, 칼끝)들이 몸통 선분 b0~b1에 가장 가까웠던 거리(이웃 표본 사이는 넷으로 나눔). 표본이 없으면 −1.
        public static float SwingGap(IList<(Vector3 h, Vector3 p)> path, Vector3 b0, Vector3 b1)
        {
            if (path == null || path.Count == 0) return -1f;
            var sw = new List<(float t, Vector3 h, Vector3 p)>();
            foreach (var (h, p) in path) sw.Add((0f, h, p));
            var (a, b) = Closest(new[] { sw }, b0, b1);
            return (a - b).magnitude;
        }

        /// 여러 몸통 가운데 칼길에 가장 가까운 것까지의 거리. 몸통이 없으면 −1.
        public static float NearestGap(IList<(Vector3 h, Vector3 p)> path, IEnumerable<(Vector3 hips, Vector3 chest)> torsos) =>
            torsos.Select(t => SwingGap(path, t.hips, t.chest)).DefaultIfEmpty(-1f).Min();

        public static float BladeGap(float gap, bool ranged, bool armed, float fxGap) => ranged || (!armed && fxGap >= 0f) ? -1f : gap;
    }
}
