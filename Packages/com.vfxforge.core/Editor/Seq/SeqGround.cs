using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 바닥 문양 한 장의 표본: 중심, 보이는 반지름(m), 그때 보이는 배우들의 골반 자리와 떠 있는지(moves up).
    public class SeqGroundSample
    {
        public float scene, wall, radius;
        public Vector3 center;
        public List<(string actor, Vector3 hips, bool aired)> bodies = new List<(string, Vector3, bool)>();
    }

    /// 대본의 바닥 이펙트(ground: true 또는 center를 적은 fx) 하나. fx는 대본 fx[] 번호, center는 적은 의도(없으면 null).
    public class SeqGround
    {
        public int fx;
        public string name, center;
        /// 이 장면 시각까지만 잰다(대본 life 끝. 그 뒤는 바래 가는 꼬리라 자리로 보지 않는다).
        public float until = float.PositiveInfinity;
        public List<SeqGroundSample> samples = new List<SeqGroundSample>();
    }

    public static partial class Seq
    {
        static void SampleGround(SeqGround g, VfxForgePlayer f, IEnumerable<Actor> actors, float st, float wall)
        {
            if (f == null || f.Done || st > g.until || (g.samples.Count > 0 && st <= g.samples[g.samples.Count - 1].scene + 1e-5f)) return;
            var s = new SeqGroundSample { scene = st, wall = wall, center = f.transform.position, radius = FlatRadius(f) };
            foreach (var A in actors) if (A.visible && A.hips != null) s.bodies.Add((A.name, A.hips.position, A.lift > 0.02f));
            g.samples.Add(s);
        }

        /// 바닥에 펼쳐진 반지름: 납작한 메시 판을 먼저 보고, 없으면(입자 프리팹) 모든 렌더러.
        static float FlatRadius(VfxForgePlayer f)
        {
            float flat = 0f, any = 0f;
            foreach (var r in f.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                var e = r.bounds.extents; float m = Mathf.Max(e.x, e.z);
                any = Mathf.Max(any, m);
                if (r is MeshRenderer && e.y < 0.2f * m) flat = Mathf.Max(flat, m);
            }
            return flat > 0f ? flat : any;
        }
    }
}
