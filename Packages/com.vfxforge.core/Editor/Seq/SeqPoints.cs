using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Seq
{
    /// Seq 나눈 조각(12-12 검토 4단계, 동작은 그대로): 자리·방향: 배우 몸의 점, 칼 접촉점, 키 헛침 재기.
    public static partial class Seq
    {
        /// 칼 궤적 사이 표본 셋의 장면 시각: 지난 표본(lastT)에서 이번 장(st)까지를 넷으로 나눈다.
        /// 장 하나가 느려짐·빨라짐으로 Dt가 아니어도 궤적이 이어진다(검토 I3). 처음처럼 긴 틈은 마지막 두 장 반만 나눈다.
        public static float[] SubSampleTimes(float lastT, float st)
        {
            float from = Mathf.Max(lastT, st - Dt * 2.5f), span = st - from;
            return new[] { from + span * 0.25f, from + span * 0.5f, from + span * 0.75f };
        }

        /// 이름 붙은 자리: "배우.tip|blade|chest|hips|root|lhand|rhand"(칼이 없으면 tip은 오른손), "mid.배우1.배우2"(두 가슴 가운데),
        /// "contact.때린.맞는"(st ±0.12초 안 때린 배우의 베기·찌르기 칼 궤적 위, 맞는 배우 가슴에 가장 가까운 점).
        /// "sweep.때린.맞는"(자세와 이동 보정을 적용한 현재 장의 실제 칼 궤적 위에서 상대 몸통과 가장 가까운 점).
        static Vector3 Point(string spec, Dictionary<string, Actor> actors, float st = float.NaN)
        {
            var parts = spec.Split('.');
            if (parts[0] == "clash")
            {
                if (parts.Length != 3 || !actors.TryGetValue(parts[1],out var first) || !actors.TryGetValue(parts[2],out var second)
                    || first == second || !first.blade || !second.blade)
                    throw new RecipeError("fx.where", $"'{spec}' — clash.검사.상대검사 형식과 두 무기가 필요하다");
                var pair = SegSeg(first.HiltWorld,first.TipWorld,second.HiltWorld,second.TipWorld);
                return (pair.Item1+pair.Item2)*.5f;
            }
            if (parts[0] == "sweep")
            {
                if (parts.Length != 3 || !actors.TryGetValue(parts[1],out var attacker) || !actors.TryGetValue(parts[2],out var victim)
                    || attacker == victim || attacker.blade == null || attacker.samples.Count == 0)
                    throw new RecipeError("fx.where", $"'{spec}' — sweep.칼을든배우.상대배우 형식과 현재 칼 표본이 필요하다");
                return BladeSweep(attacker, victim.hips.position, victim.chest.position).a;
            }
            if (parts[0] == "mid") return (actors[parts[1]].chest.position + actors[parts[2]].chest.position) * 0.5f;
            if (parts[0] == "contact")
            {
                if (parts.Length != 3 || !actors.ContainsKey(parts[1]) || !actors.ContainsKey(parts[2])) throw new RecipeError("fx.where", $"'{spec}' — \"contact.때린배우.맞는배우\"");
                return Contact(actors[parts[1]], actors[parts[2]], st);
            }
            if (!actors.TryGetValue(parts[0], out var A)) throw new RecipeError("fx.where", $"'{parts[0]}' 배우가 없다");
            switch (parts.Length > 1 ? parts[1] : "root")
            {
                case "tip": return A.blade != null ? A.TipWorld : Hand(A, true);
                case "rhand": return Hand(A, true);
                case "lhand": return Hand(A, false);
                case "blade": return A.blade != null ? A.blade.TransformPoint(Vector3.Lerp(A.hilt, A.tip, 0.6f)) : A.chest.position;
                case "chest": return A.chest.position;
                case "head": return Head(A);
                case "hips": return A.hips.position;
                default: { var h = A.hips.position; return new Vector3(h.x, 0f, h.z); }
            }
        }

        /// 사람 몸의 손(마법 내보내기·활 자리). 손뼈가 없는 몸(Generic)은 가슴.
        static Vector3 Hand(Actor A, bool right)
        {
            var h = A.anim != null && A.anim.isHuman ? A.anim.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand) : null;
            return h != null ? h.position : A.chest.position;
        }

        static Vector3 Head(Actor A)
        {
            var h = A.anim != null && A.anim.isHuman ? A.anim.GetBoneTransform(HumanBodyBones.Head) : null;
            return h != null ? h.position : A.chest.position + Vector3.up * 0.35f;
        }

        /// follow 옵션용 뼈 Transform 찾기("actor.rhand|lhand|head|chest|hips|tip|blade|root|<BoneName>").
        static Transform PointTransform(string spec, Dictionary<string, Actor> actors)
        {
            if (string.IsNullOrEmpty(spec)) return null;
            var parts = spec.Split('.');
            if (parts[0] == "mid" || parts[0] == "contact" || parts[0] == "sweep" || parts[0] == "clash") return null;
            if (!actors.TryGetValue(parts[0], out var A)) return null;
            string part = parts.Length > 1 ? parts[1] : "root";
            switch (part)
            {
                case "tip":
                case "blade":
                    return A.blade != null ? A.blade : (A.anim != null && A.anim.isHuman ? A.anim.GetBoneTransform(HumanBodyBones.RightHand) ?? A.chest : A.chest);
                case "rhand": return A.anim != null && A.anim.isHuman ? A.anim.GetBoneTransform(HumanBodyBones.RightHand) ?? A.chest : A.chest;
                case "lhand": return A.anim != null && A.anim.isHuman ? A.anim.GetBoneTransform(HumanBodyBones.LeftHand) ?? A.chest : A.chest;
                case "head": return A.anim != null && A.anim.isHuman ? A.anim.GetBoneTransform(HumanBodyBones.Head) ?? A.chest : A.chest;
                case "chest": return A.chest;
                case "hips": return A.hips;
                case "root": return A.body.Root;
                default:
                    try { return A.body.Bone(part, "fx.follow"); }
                    catch (RecipeError) { return null; }
            }
        }

        static (Vector3 a, Vector3 b) BladeSweep(Actor A, Vector3 b0, Vector3 b1)
        {
            var sweeps = new List<IReadOnlyList<(float t, Vector3 h, Vector3 p)>> { WithPrev(A.prevSample, A.samples) };
            for (int k = 0; k < A.moreSamples.Count; k++) sweeps.Add(WithPrev(A.morePrev[k], A.moreSamples[k]));
            return SeqWhiff.Closest(sweeps, b0, b1);
        }

        /// 키 멈춤 첫 장 재기(SeqKeyHit 설명). 헛침을 볼지·어느 칼을 볼지는 SeqWhiff.
        static SeqKeyHit KeyHit(SeqClock.Hold h, Dictionary<string, Actor> actors, Dictionary<VfxForgePlayer, (float scene, bool ground, bool step)> fxMeta, Camera cam, bool ranged = false)
        {
            var o = new SeqKeyHit();
            if (h.by == null || h.on == null || !actors.TryGetValue(h.by, out var A) || !actors.TryGetValue(h.on, out var B)) return o;
            Vector3 b0 = B.hips.position, b1 = B.chest.position;
            bool armed = A.blade != null;
            // 그 순간 뜬 이펙트가 맞는 몸통에서 얼마나 먼가. 발자국 먼지(동작 plant·land)는 뺀다.
            // 바닥 이펙트(대본 ground)는 맨손일 때만 발~가슴 선까지 잰다(적 발밑에서 터지는 마법). 칼 든 몸의 바닥 이펙트는 전처럼 뺀다
            float best = float.MaxValue;
            foreach (var kv in fxMeta)
            {
                if (kv.Key == null || kv.Value.step || (kv.Value.ground && armed) || Mathf.Abs(kv.Value.scene - h.scene) > 0.05f + 1e-4f) continue;
                var q = kv.Key.transform.position;
                var low = kv.Value.ground ? new Vector3(b0.x, Mathf.Min(b0.y, q.y), b0.z) : b0;
                best = Mathf.Min(best, (q - SegSeg(q, q, low, b1).b).magnitude);
            }
            if (best < float.MaxValue) o.fxGap = best;
            Vector3 pa, pb;
            // 멀리서 맞힘·맨손 마법: 접촉은 맞는 가슴, 헛침은 fx 거리(fxGap)로만
            if (ranged || (!armed && o.fxGap >= 0f)) pa = pb = b1;
            else if (armed && A.samples.Count > 0)
            {
                // 칼마다 멈춤으로 들어오는 장의 쓸림(앞 장 마지막 표본부터)에서 몸통과 가장 가까운 칼선. 쌍검은 모든 칼
                (pa, pb) = BladeSweep(A, b0, b1);
            }
            else
            {
                var segs = new List<IReadOnlyList<(float t, Vector3 h, Vector3 p)>>();
                if (armed)
                    for (int k = 0; k < A.body.Blades.Length; k++) { var (bh, bt) = A.body.BladeWorld(k); segs.Add(new[] { (0f, bh, bt) }); }
                else
                {
                    var hand = A.body.IsHuman ? A.anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
                    segs.Add(new[] { (0f, A.chest.position, hand != null ? hand.position : A.chest.position + Facing(A) * Vector3.forward * 0.6f) });
                }
                (pa, pb) = SeqWhiff.Closest(segs, b0, b1);
            }
            o.bladeGap = SeqWhiff.BladeGap((pa - pb).magnitude, ranged, armed, o.fxGap);
            var vp = cam.WorldToViewportPoint((pa + pb) * 0.5f);
            if (vp.z > 0f) o.contact = new Vector2(vp.x, vp.y);
            return o;
        }

        static List<(float t, Vector3 h, Vector3 p)> WithPrev((float, Vector3, Vector3)? prev, List<(float, Vector3, Vector3)> s)
        {
            var sw = new List<(float t, Vector3 h, Vector3 p)>(s.Count + 1);
            if (prev != null) sw.Add(prev.Value);
            sw.AddRange(s);
            return sw;
        }

        /// 둘째 칼부터 칼자루·칼끝 표본(쌍검 헛침).
        static void SampleMore(Actor A, float t)
        {
            for (int k = 0; k < A.moreSamples.Count; k++) { var (bh, bt) = A.body.BladeWorld(k + 1); A.moreSamples[k].Add((t, bh, bt)); }
        }

        /// 두 선분 p0p1, q0q1의 가장 가까운 두 점.
        internal static (Vector3 a, Vector3 b) SegSeg(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
        {
            Vector3 d1 = p1 - p0, d2 = q1 - q0, r = p0 - q0;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-8f && e <= 1e-8f) return (p0, q0);
            if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                    s = den > 1e-8f ? Mathf.Clamp01((b * f - c * e) / den) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            return (p0 + d1 * s, q0 + d2 * t);
        }

        static Vector3 Contact(Actor A, Actor B, float st)
        {
            var target = B.chest.position;
            if (!float.IsNaN(st) && A.eventsOf != null)
            {
                SeqEvent best = default; float bd = 0.12f + 1e-4f; bool found = false;
                foreach (var ev in A.eventsOf())
                {
                    if (ev.world || (ev.e.kind != "swing" && ev.e.kind != "thrust" && ev.e.kind != "cast" && ev.e.kind != "release")) continue;
                    float d = Mathf.Abs(SeqTimes.Scene(ev, "contact") - st);
                    if (d < bd) { bd = d; best = ev; found = true; }
                }
                var cut = best.e;
                if (found && cut.tips != null && cut.tips.Length > 1)
                {
                    // 표본마다 그 시각의 몸 뿌리로(몸이 도는 베기에서 지금 뿌리 하나로 펴면 길 전체가 돌아간다)
                    return SeqEvents.ClosestOnBladeSweep(BladeWorld(A, best.seg, cut, cut.hilts), BladeWorld(A, best.seg, cut, cut.tips), target);
                }
            }
            // 사건이 없으면 지금 칼선(칼이 없으면 가슴→오른손) 위 가장 가까운 점
            Vector3 a0, a1;
            if (A.blade != null) { a0 = A.HiltWorld; a1 = A.TipWorld; }
            else
            {
                var hand = A.body.IsHuman ? A.anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
                a0 = A.chest.position; a1 = hand != null ? hand.position : A.chest.position + Facing(A) * Vector3.forward * 0.6f;
            }
            var ab = a1 - a0; float u = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(target - a0, ab) / ab.sqrMagnitude) : 0f;
            return a0 + ab * u;
        }

        static Vector3 Dir(string spec, Vector3 at, Dictionary<string, Actor> actors)
        {
            if (spec == null) return Vector3.forward;
            if (spec.StartsWith("to:")) { var d = Point(spec.Substring(3), actors) - at; d.y = 0; return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward; }
            if (spec.EndsWith(".fwd")) return Facing(actors[spec.Substring(0, spec.Length - 4)]) * Vector3.forward;
            return Quaternion.Euler(0, float.Parse(spec, System.Globalization.CultureInfo.InvariantCulture), 0) * Vector3.forward;
        }

        /// 베기 표본(칼끝 또는 칼자루, 규약 공간)을 표본마다 그 시각의 몸 뿌리로 편 세계 자리. 표본이 없으면 null.
        static List<Vector3> BladeWorld(Actor A, int seg, VfxMotionEvent cut, Vector3[] samples) =>
            samples?.Select((s, i) => RootWorldAt(A, seg, SampleTime(cut, i)).MultiplyPoint3x4(SeqEvents.SampleToRoot(cut, s))).ToList();

        /// 베기 표본 i의 동작 시각.
        static float SampleTime(VfxMotionEvent e, int i) => e.start + (e.times != null && i < e.times.Length ? e.times[i] : 0f);

        static Vector3 ToV3(JToken t) { var v = t.ToObject<float[]>(); return new Vector3(v[0], v[1], v[2]); }
    }
}
