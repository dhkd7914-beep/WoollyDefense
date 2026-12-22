using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 동작 쓰임 안내(틀림 아님, notes). 장면에 따라 맞을 수도 있어 막지 않고 잰 것만 알린다(시험 08 사용자 지적 둘, 12-13).
    public static class ActingNotes
    {
        /// 뒷걸음질: 앞으로 걷거나 달리는 반복 동작을 튼 채 보는 쪽과 반대로 옮겨진다.
        /// 동작이 어느 쪽으로 가는 걸음인지는 낮은 발이 몸에 대해 쓸리는 쪽의 반대로 안다. 그래서 진짜 뒤로 걷는 동작은 걸리지 않는다.
        const float MinSpeed = 1.5f, MinDist = 0.5f, MinAngle = 110f, MinStride = 0.8f, MaxSpeed = 40f;

        public static List<string> Backward(IList<SeqBodySample> samples)
        {
            var o = new List<string>();
            if (samples == null) return o;
            foreach (var g in samples.GroupBy(x => x.actor))
            {
                var s = g.OrderBy(x => x.scene).ToList();
                int i = 0;
                while (i + 1 < s.Count)
                {
                    if (!Against(s[i], s[i + 1])) { i++; continue; }
                    int j = i;
                    while (j + 1 < s.Count && Against(s[j], s[j + 1])) j++;
                    float dist = 0f, ang = 0f, stride = 0f, time = 0f;
                    for (int k = i; k < j; k++)
                    {
                        var a = s[k]; var b = s[k + 1]; float d = Flat(b.root - a.root).magnitude;
                        dist += d; ang = Mathf.Max(ang, Angle(a, b)); time += b.scene - a.scene;
                        bool left = a.lfoot.y <= a.rfoot.y;
                        // 낮은 발이 몸에 대해 앞뒤로 간 거리(몸 앞쪽 +). 앞으로 가는 걸음이면 뒤(−)로 쓸린다
                        stride += Local(b, left).z - Local(a, left).z;
                    }
                    if (dist >= MinDist && -stride / time >= MinStride)
                        o.Add($"'{s[i].actor}'가 {s[i].scene:0.00}~{s[j].scene:0.00}초에 앞으로 가는 동작('{s[i].clip}')을 하면서 보는 쪽과 반대({ang:0}°)로 {dist:0.0} m 옮겨진다. 뒷걸음질로 보일 수 있다. " +
                              "의도한 것이면 그대로 둔다. 아니면 옮기기(moves) 전에 face로 가는 쪽을 먼저 보게 하거나, 뒤로 뛰는 동작을 쓴다");
                    i = j;
                }
            }
            return o;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
        static Vector3 Local(SeqBodySample s, bool left) => Quaternion.Euler(0f, -s.rigYaw, 0f) * ((left ? s.lfoot : s.rfoot) - s.root);
        static float Angle(SeqBodySample a, SeqBodySample b) => Vector3.Angle(Flat(b.root - a.root), Quaternion.Euler(0f, a.rigYaw, 0f) * Vector3.forward);

        static bool Against(SeqBodySample a, SeqBodySample b)
        {
            float dt = b.scene - a.scene;
            if (dt <= 1e-5f || dt > 0.05f || !a.loop || !b.loop || a.clip != b.clip || a.struck || b.struck) return false;
            float v = Flat(b.root - a.root).magnitude / dt;
            return v >= MinSpeed && v < MaxSpeed && Angle(a, b) >= MinAngle;
        }

        /// 이름으로 맞는 동작인 것이 뚜렷한 낱말. "Hit"만으로는 때리는 동작도 있어 보지 않는다.
        static readonly Regex Hurt = new Regex(@"(?<![a-z])(damage|damaged|death|die|dead|dying|hurt|stun|stunned|groggy|knock_?down|knock_?back)(?![a-z])", RegexOptions.IgnoreCase);

        public static bool HurtName(string n) => !string.IsNullOrEmpty(n) && Hurt.IsMatch(Regex.Replace(n, "(?<=[a-z])(?=[A-Z])", "_"));

        /// 때리는 순간 때리는 배우가 쓰러지거나 맞는 동작을 하고 있다. 배우·동작마다 한 번.
        public static List<string> Strikes(IEnumerable<SeqStrike> strikes)
        {
            var o = new List<string>(); var seen = new HashSet<(string, string)>();
            if (strikes == null) return o;
            foreach (var k in strikes.OrderBy(x => x.scene))
            {
                string why = k.lie != null ? $"동작 {k.lie.Value.x:0.0}~{k.lie.Value.y:0.0}초에 바닥에 눕는다" : HurtName(k.name) ? "이름이 맞거나 쓰러지는 동작이다" : null;
                if (why == null || !seen.Add((k.actor, k.clip))) continue;
                o.Add($"'{k.actor}'가 {k.scene:0.00}초 타격 때 쓰는 동작 '{k.clip}'({k.name})은 {why}. 때리는 동작이 아니라 맞는 동작일 수 있다. 그림판에서 자세를 보고, 의도한 것이면 그대로 둔다");
            }
            return o;
        }
    }
}
