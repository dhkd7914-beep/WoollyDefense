using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 바닥 문양 중심과 몸의 어긋남. 어긋나는 것이 틀림인지는 연출마다 달라서(보스가 문양 밖으로 걸어 나가는 장면도 있다)
    /// 대본이 적은 의도(fx[].center)를 기준으로만 틀림을 낸다(시험 07 사용자: "다른 vfx에서도 막는게 맞냐를 어떻게 판단시키냐", 12-13).
    /// "fixed": 몸과 상관없이 그 자리. "<배우>": 떠 있는 동안 늘 그 배우 밑. "<배우>@land"·"@hit"·"@<초>": 그 순간에만 그 배우 밑.
    /// 안 적었으면 틀림이 아니라 안내(Notes)로 잰 거리만 알린다.
    public static class CenterChecks
    {
        public const string Fixed = "fixed", Land = "land", Hit = "hit";

        /// center 글자를 배우와 때로 나눈다. fixed면 actor가 null.
        public static (string actor, string when) Parse(string center)
        {
            if (string.IsNullOrEmpty(center) || center == Fixed) return (null, null);
            int i = center.IndexOf('@');
            return i < 0 ? (center, null) : (center.Substring(0, i), center.Substring(i + 1));
        }

        /// 어긋남 한도(m): 문양 반지름의 1/10, 0.3~0.6.
        public static float Tolerance(float radius) => Mathf.Clamp(radius * 0.1f, 0.3f, 0.6f);

        /// 안 적은 문양 가운데 알릴 만한 크기(반지름, m).
        const float NoteRadius = 1.5f;
        /// 안 적은 문양은 이보다 덜 벗어나면 알리지 않는다(m).
        const float NoteOff = 0.8f;

        /// keys: 키(히트스톱)의 장면 시각과 때린 배우(모르면 null).
        public static List<ShotFinding> Run(IList<SeqGround> grounds, IList<(float scene, string by)> keys, List<string> notes)
        {
            var o = new List<ShotFinding>();
            if (grounds == null) return o;
            foreach (var g in grounds)
            {
                if (g.samples.Count == 0 || g.center == Fixed) continue;
                if (g.center == null) { var n = Note(g, keys); if (n != null) notes.Add(n); continue; }
                var (actor, when) = Parse(g.center);
                float tol = Tolerance(g.samples.Max(s => s.radius));
                var at = When(g, actor, when, keys);
                if (at.Count == 0)
                {
                    notes.Add($"fx[{g.fx}] '{g.name}' center \"{g.center}\": 문양이 떠 있는 동안 그 순간이 없어 못 쟀다" + (when == Land ? "(착지는 moves의 up이 끝나는 때다. 동작만으로 뛰면 \"" + actor + "@<초>\"로 적는다)" : ""));
                    continue;
                }
                var worst = at.Select(s => (s, d: Dist(s, actor))).Where(x => x.d >= 0f).OrderByDescending(x => x.d).FirstOrDefault();
                if (worst.s == null || worst.d <= tol) continue;
                var b = worst.s.bodies.First(x => x.actor == actor).hips; var c = worst.s.center;
                o.Add(new ShotFinding { check = "center_off", value = worst.d, limit = tol, scene = worst.s.scene, wall = worst.s.wall,
                    message = $"fx[{g.fx}] '{g.name}'은 center \"{g.center}\"라 적었는데 {worst.s.scene:0.00}초에 '{actor}'가 중심에서 {worst.d:0.0} m 벗어났다(몸 {V(b)}, 중심 {V(c)}). " +
                              "문양 자리(where·follow)나 배우 자리(pos·moves)를 맞추거나, 의도가 다르면 center를 고쳐 적는다" });
            }
            return o;
        }

        static string V(Vector3 v) => $"[{v.x:0.0}, {v.z:0.0}]";

        static float Dist(SeqGroundSample s, string actor)
        {
            foreach (var b in s.bodies) if (b.actor == actor) return new Vector2(b.hips.x - s.center.x, b.hips.z - s.center.z).magnitude;
            return -1f;
        }

        static SeqGroundSample Near(SeqGround g, float t)
        {
            var s = g.samples.OrderBy(x => Mathf.Abs(x.scene - t)).First();
            return Mathf.Abs(s.scene - t) <= 0.05f ? s : null;
        }

        static List<SeqGroundSample> When(SeqGround g, string actor, string when, IList<(float scene, string by)> keys)
        {
            if (when == null) return g.samples;
            var o = new List<SeqGroundSample>();
            if (when == Land)
            {
                for (int i = 1; i < g.samples.Count; i++)
                    if (g.samples[i - 1].bodies.Any(b => b.actor == actor && b.aired) && g.samples[i].bodies.Any(b => b.actor == actor && !b.aired)) o.Add(g.samples[i]);
            }
            else if (when == Hit) o.AddRange(keys.Where(k => k.by == null || k.by == actor).Select(k => Near(g, k.scene)).Where(s => s != null));
            else if (float.TryParse(when, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t)) { var s = Near(g, t); if (s != null) o.Add(s); }
            return o;
        }

        /// 의도를 안 적은 큰 문양: 뜰 때 몸을 품고 있었고, 떠 있는 동안 온 타격 순간에 그 몸이 중심에서 벗어났으면 잰 거리를 알린다.
        static string Note(SeqGround g, IList<(float scene, string by)> keys)
        {
            float r = g.samples.Max(s => s.radius);
            if (r < NoteRadius) return null;
            var first = g.samples[0];
            var held = first.bodies.Select(b => (b.actor, d: Dist(first, b.actor))).Where(x => x.d <= r * 0.5f).OrderBy(x => x.d).ToList();
            if (held.Count == 0) return null;
            var hits = keys.Where(k => k.scene > first.scene + 0.3f).Select(k => (k.by, s: Near(g, k.scene))).Where(x => x.s != null).ToList();
            if (hits.Count == 0) return null;
            // 때린 배우가 문양 안에 있었으면 그 배우, 아니면 중심에 가장 가까웠던 배우
            string who = hits.Select(h => h.by).FirstOrDefault(by => by != null && held.Any(x => x.actor == by)) ?? held[0].actor;
            var off = hits.Select(h => (h.s.scene, d: Dist(h.s, who))).Where(x => x.d > NoteOff).ToList();
            if (off.Count == 0) return null;
            return $"fx[{g.fx}] '{g.name}' 중심에서 '{who}'가 타격 때 " + string.Join(", ", off.Select(x => $"{x.scene:0.00}초 {x.d:0.0} m")) + " 벗어나 있다. 의도한 자리면 그대로 둔다. " +
                   $"의도를 center에 적으면 그 기준으로만 잰다: \"fixed\"(그 자리 고정), \"{who}\"(늘 몸 밑), \"{who}@land\"·\"{who}@hit\"(착지·타격 순간에 몸 밑)";
        }
    }
}
