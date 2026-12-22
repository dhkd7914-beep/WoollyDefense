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
    /// Seq 나눈 조각(12-12 검토 4단계, 동작은 그대로): 몸 뿌리 움직임(루트 모션)과 자세: 동작 구간을 섞어 그 장의 자세를 놓는다.
    public static partial class Seq
    {
        static Vector3[] RootTable(Actor A, AnimationClip clip)
        {
            // 동작만 틀었을 때 엉덩이가 배우 자리에서 얼마나 벗어나는지(배우 기준 좌표, 30Hz)
            var cp = AnimationClipPlayable.Create(A.graph, A.heights.Grounded(clip)); cp.SetApplyFootIK(false); cp.SetSpeed(0);
            if (A.hasB) A.graph.Disconnect(A.mixer, 1);
            A.graph.Connect(cp, 0, A.mixer, 1); A.mixer.SetInputWeight(0, 0f); A.mixer.SetInputWeight(1, 1f);
            int n = Mathf.CeilToInt(clip.length * 30f) + 1;
            var tbl = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                cp.SetTime(Mathf.Min(i / 30f, clip.length));
                A.graph.Evaluate(0f);
                var l = A.rig.InverseTransformPoint(A.hips.position); tbl[i] = new Vector3(l.x, 0f, l.z);
            }
            A.graph.Disconnect(A.mixer, 1); cp.Destroy();
            if (A.hasB) A.graph.Connect(A.b, 0, A.mixer, 1);
            return tbl;
        }

        static Vector3 RootAt(Actor A, string clip, float t)
        {
            var tb = A.roots[clip]; float f = Mathf.Clamp(t * 30f, 0f, tb.Length - 1);
            int i = Mathf.FloorToInt(f); int j = Mathf.Min(i + 1, tb.Length - 1);
            return Vector3.Lerp(tb[i], tb[j], f - i);
        }

        /// 동작의 뿌리 길(30Hz): 게임에서 applyRootMotion=true로 틀면 몸 뿌리가 가는 길(XZ·펼친 yaw, 첫 장 기준 아님 — 동작 원점 기준).
        /// 몸 돌림·걸음까지 굽은 사본(뿌리가 서 있고 몸이 원본대로 감)과 높이만 굽은 사본(몸이 뿌리 기준)의 엉덩이 차이로 잰다.
        /// Frank 대검처럼 굽기가 꺼진 채 들어온 동작을 Seq가 그냥 틀면 회전·이동이 버려져 몸이 제자리에서 비틀렸다(시험 04, 12-10).
        /// 30Hz 사이에서 방향이 크게 넘어가면 그 사이를 반씩 더 잰다. 공중제비로 몸이 거꾸로 선 순간엔 뿌리 방향이 20 ms 안에 반 바퀴 넘게 넘어가는데
        /// (자세 쪽이 거꾸로 돌아 상쇄), 30Hz로만 이으면 반대쪽으로 이어져 몸이 원본에 없는 돌기를 했다(시험 06·07 Skill03, 12-13).
        static (float t, Vector3 p, float yaw)[] RootPath(Actor A, AnimationClip clip)
        {
            if (!A.body.IsHuman || !ClipHeight.LosesRoot(clip)) return null;
            var g = A.heights.Grounded(clip); var au = A.heights.Authored(clip);
            var body = A.body.Body.transform;
            var keepP = body.localPosition; var keepR = body.localRotation;
            body.localPosition = Vector3.zero; body.localRotation = Quaternion.identity;
            var cg = AnimationClipPlayable.Create(A.graph, g); cg.SetApplyFootIK(false); cg.SetSpeed(0);
            var ca = AnimationClipPlayable.Create(A.graph, au); ca.SetApplyFootIK(false); ca.SetSpeed(0);
            if (A.hasB) A.graph.Disconnect(A.mixer, 1);
            A.mixer.SetInputWeight(0, 0f); A.mixer.SetInputWeight(1, 1f);
            (Vector3 p, Quaternion q) Hips(AnimationClipPlayable cp, float t)
            {
                A.graph.Connect(cp, 0, A.mixer, 1); cp.SetTime(t); A.graph.Evaluate(0f);
                var r = (A.rig.InverseTransformPoint(A.hips.position), Quaternion.Inverse(A.rig.rotation) * A.hips.rotation);
                A.graph.Disconnect(A.mixer, 1);
                return r;
            }
            (Vector3 p, float yaw) At(float t, float near)
            {
                var (pa, qa) = Hips(ca, t);
                var (pg, qg) = Hips(cg, t);
                var f = qa * Quaternion.Inverse(qg) * Vector3.forward;
                float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                yaw = near + Mathf.DeltaAngle(near, yaw);
                var p = pa - Quaternion.Euler(0f, yaw, 0f) * pg; p.y = 0f;
                return (p, yaw);
            }
            var tbl = new List<(float t, Vector3 p, float yaw)>();
            // 왼쪽부터 차례로 채워 방향을 이어 편다. 두 점 방향 차이가 PathStep을 넘으면 가운데를 먼저 잰다
            void Fill(float t1, int depth)
            {
                var a = tbl[tbl.Count - 1];
                var b = At(t1, a.yaw);
                if (depth < PathDepth && Mathf.Abs(b.yaw - a.yaw) > PathStep)
                {
                    Fill((a.t + t1) * 0.5f, depth + 1); Fill(t1, depth + 1);
                    return;
                }
                tbl.Add((t1, b.p, b.yaw));
            }
            int n = Mathf.CeilToInt(clip.length * 30f) + 1;
            var first = At(0f, 0f); tbl.Add((0f, first.p, first.yaw));
            for (int i = 1; i < n; i++) Fill(Mathf.Min(i / 30f, clip.length), 0);
            cg.Destroy(); ca.Destroy();
            if (A.hasB) A.graph.Connect(A.b, 0, A.mixer, 1);
            body.localPosition = keepP; body.localRotation = keepR;
            return tbl.ToArray();
        }

        /// 뿌리 길에서 이웃 두 점의 방향 차이(도) 한도와, 30Hz 한 칸을 반으로 나누는 최대 횟수(6 = 약 0.5 ms).
        const float PathStep = 12f; const int PathDepth = 6;

        static (Vector3 p, float yaw) PathAt((float t, Vector3 p, float yaw)[] tb, float t)
        {
            int i = 0, j = tb.Length - 1;
            if (t <= tb[0].t) return (tb[0].p, tb[0].yaw);
            if (t >= tb[j].t) return (tb[j].p, tb[j].yaw);
            while (j - i > 1) { int m = (i + j) / 2; if (tb[m].t <= t) i = m; else j = m; }
            float k = Mathf.InverseLerp(tb[i].t, tb[j].t, t);
            return (Vector3.Lerp(tb[i].p, tb[j].p, k), Mathf.Lerp(tb[i].yaw, tb[j].yaw, k));
        }

        /// 구간 L의 동작 시각 clipTime 때 몸 뿌리(배우 자리 기준): 출발점에서 뿌리 길이 간 만큼.
        static (Vector3 p, float yaw) LegAtClip(Actor A, RootLeg L, float clipTime)
        {
            if (L.still) return (L.startP, L.startYaw);
            var now = PathAt(A.paths[A.segs[L.seg].clip], clipTime);
            var dp = Quaternion.Euler(0f, -L.fromYaw, 0f) * (now.p - L.fromP);
            return (L.startP + Quaternion.Euler(0f, L.startYaw, 0f) * dp, L.startYaw + now.yaw - L.fromYaw);
        }

        static (Vector3 p, float yaw) LegAt(Actor A, RootLeg L, Dictionary<string, AnimationClip> clips, float st)
        {
            if (L.still) return (L.startP, L.startYaw);
            var s = A.segs[L.seg];
            return LegAtClip(A, L, ClipTime(s, clips[s.clip], st));
        }

        /// 지금 몸 뿌리: 섞는 동안엔 앞 구간 길과 새 구간 길을 무게 w로 섞는다(게임이 뿌리 움직임을 무게로 섞듯).
        static (Vector3 p, float yaw) RootNow(Actor A, Dictionary<string, AnimationClip> clips, float st, float w)
        {
            if (A.legB == null) return (A.rmP, A.rmYaw);
            var b = LegAt(A, A.legB, clips, st);
            if (!A.hasA || w >= 1f || A.legA == null) return b;
            var a = LegAt(A, A.legA, clips, st);
            return (Vector3.Lerp(a.p, b.p, w), Mathf.Lerp(a.yaw, b.yaw, w));
        }

        /// 장면 시각 end 때 몸 뿌리 방향(배우 자리 기준): 지금 구간의 길에 그 뒤로 시작할 구간들이 돌릴 몫을 더한다.
        /// face가 이것을 빼고 돌면, 거꾸로 선 순간 뿌리 방향이 흔들려도 배우 자리는 고르게 돈다.
        static float YawAtEnd(Actor A, Dictionary<string, AnimationClip> clips, float end)
        {
            if (A.legB == null) return A.rmYaw;
            float Stop(int i) => i + 1 < A.segs.Count ? Mathf.Min(end, A.segs[i + 1].at) : end;
            float yaw = LegAt(A, A.legB, clips, Stop(A.seg)).yaw;
            for (int i = A.seg + 1; i < A.segs.Count && A.segs[i].at < end; i++)
            {
                var s = A.segs[i]; var path = A.paths[s.clip];
                if (s.loop || path == null) continue;
                yaw += PathAt(path, ClipTime(s, clips[s.clip], Stop(i))).yaw - PathAt(path, ClipTime(s, clips[s.clip], s.at)).yaw;
            }
            return yaw;
        }

        /// 몸이 보는 방향(배우 자리 yaw + 동작이 돌린 몸 yaw). 대본의 "배우.fwd"·흔들림 축·카메라 around가 쓴다.
        static Quaternion Facing(Actor A) => A.rig.rotation * Quaternion.Euler(0f, A.rmYaw, 0f);

        /// 구간 seg 동작의 시각 clipTime 때 몸 뿌리(세계). 사건은 제 구간의 길로 편다(같은 동작을 둘로 끊어도 섞이지 않게).
        /// 지금·바로 앞 구간이 아니면 지금 몸 뿌리.
        static Matrix4x4 RootWorldAt(Actor A, int seg, float clipTime)
        {
            var L = A.legB != null && A.legB.seg == seg ? A.legB : A.legA != null && A.legA.seg == seg ? A.legA : null;
            var (p, yaw) = L != null ? LegAtClip(A, L, clipTime) : (A.rmP, A.rmYaw);
            // 뿌리 길은 몸(Body)에 입힌다. 사건 좌표는 Animator 뿌리 기준이라 몸→뿌리 차이를 곱한다(대개 같은 물체)
            var bodyToRoot = A.body.Body.transform.worldToLocalMatrix * A.body.Root.localToWorldMatrix;
            return A.rig.localToWorldMatrix * Matrix4x4.TRS(p, Quaternion.Euler(0f, yaw, 0f), A.body.Body.transform.localScale) * bodyToRoot;
        }

        static float ClipTime(Seg s, AnimationClip c, float st)
        {
            float t = s.from + (st - s.at) * s.speed;
            if (s.loop) return Mathf.Repeat(t, c.length);
            float lim = s.to >= 0f ? Mathf.Min(s.to, c.length) : c.length;
            return Mathf.Clamp(t, 0f, lim);
        }

        // Keep the ordinary move endpoints. Unwrap the polar angle around a fixed ground pivot
        // so a return to the starting point can still describe one or more complete revolutions.
        public static Vector3 OrbitalPosition(Vector3 start, Vector3 end, Vector3 pivot, float t)
        {
            if (t <= 0) return start;
            if (t >= 1) return end;
            var a = new Vector2(start.x - pivot.x, start.z - pivot.y);
            var b = new Vector2(end.x - pivot.x, end.z - pivot.y);
            float from = Mathf.Atan2(a.y, a.x) * Mathf.Rad2Deg, to = Mathf.Atan2(b.y, b.x) * Mathf.Rad2Deg;
            if (a.sqrMagnitude < 1e-8f) from = to;
            if (b.sqrMagnitude < 1e-8f) to = from;
            float angle = (from + t * (Mathf.DeltaAngle(from, to) + pivot.z * 360f)) * Mathf.Deg2Rad;
            float r = Mathf.Lerp(a.magnitude, b.magnitude, t);
            return new Vector3(pivot.x + r * Mathf.Cos(angle), Mathf.Lerp(start.y, end.y, t), pivot.y + r * Mathf.Sin(angle));
        }

        static void Pose(Actor A, float st, Dictionary<string, AnimationClip> clips, Dictionary<string, Actor> actors, Dictionary<Move, Vector3> moveStart, Dictionary<Face, float> faceStart)
        {
            // 동작 구간 바꾸기: 앞 동작과 새 동작의 엉덩이 차이만큼 섞는 동안 배우 자리를 옮긴다(몸이 튀지 않게 이어짐).
            int want = -1; for (int i = 0; i < A.segs.Count; i++) if (A.segs[i].at <= st + 1e-4f) want = i;
            if (want != A.seg && want >= 0)
            {
                var s = A.segs[want];
                // 새 구간의 뿌리 길은 지금 몸 뿌리에서 이어 간다(앞 동작이 돌려 놓은 방향 그대로). loop 구간은 제자리.
                var now = (p: A.rmP, yaw: A.rmYaw);
                if (A.seg >= 0)
                {
                    var oc = A.segs[A.seg];
                    now = RootNow(A, clips, st, A.hasA ? Mathf.Clamp01((st - oc.at) / Mathf.Max(1e-3f, oc.blend)) : 1f);
                }
                bool still = s.loop || A.paths[s.clip] == null;
                var from = still ? (p: Vector3.zero, yaw: 0f) : PathAt(A.paths[s.clip], ClipTime(s, clips[s.clip], st));
                A.legA = A.legB;
                A.legB = new RootLeg { seg = want, still = still, startP = now.p, startYaw = now.yaw, fromP = from.p, fromYaw = from.yaw };
                if (A.seg >= 0)
                {
                    var o = A.segs[A.seg];
                    var offOld = RootAt(A, o.clip, ClipTime(o, clips[o.clip], st));
                    var offNew = RootAt(A, s.clip, ClipTime(s, clips[s.clip], st));
                    A.carried += A.shift;
                    A.shift = A.rig.rotation * Quaternion.Euler(0f, now.yaw, 0f) * (offOld - offNew) * A.rig.localScale.x; A.shiftStart = st;
                    if (A.hasA) { A.graph.Disconnect(A.mixer, 0); A.a.Destroy(); A.hasA = false; }
                    if (A.hasB) { A.graph.Disconnect(A.mixer, 1); A.a = A.b; A.graph.Connect(A.a, 0, A.mixer, 0); A.hasA = true; A.hasB = false; }
                }
                A.b = AnimationClipPlayable.Create(A.graph, A.heights.Grounded(clips[s.clip])); A.b.SetApplyFootIK(true); A.b.SetSpeed(0);
                A.graph.Connect(A.b, 0, A.mixer, 1); A.hasB = true;
                A.seg = want;
            }
            float w = 1f;
            if (A.seg >= 0)
            {
                var cur = A.segs[A.seg];
                w = A.hasA ? Mathf.Clamp01((st - cur.at) / Mathf.Max(1e-3f, cur.blend)) : 1f;
                A.mixer.SetInputWeight(0, A.hasA ? 1f - w : 0f); A.mixer.SetInputWeight(1, w);
                A.blending = A.hasA && w < 1f; // 동작을 섞는 동안엔 칼이 급히 움직여도 궤적을 그리지 않는다
                A.b.SetTime(ClipTime(cur, clips[cur.clip], st));
                if (A.hasA && A.seg > 0) { var prev = A.segs[A.seg - 1]; A.a.SetTime(ClipTime(prev, clips[prev.clip], st)); }
                // 몸 뿌리 = 뿌리 길(게임의 applyRootMotion과 같은 회전·이동). 배우 자리(rig)는 대본 moves·face가 정한다.
                (A.rmP, A.rmYaw) = RootNow(A, clips, st, w);
                var bt = A.body.Body.transform;
                bt.localPosition = A.rmP; bt.localRotation = Quaternion.Euler(0f, A.rmYaw, 0f);
            }
            // 자리 = 옮기기 키가 정한 자리 + 동작을 바꿀 때 넘긴 엉덩이 몫 (+ up 높이: 동작 구간이 없는 배우도 옮긴다)
            A.lift = 0f; A.forcedMove = false;
            float lean = 0f;
            foreach (var m in A.moves)
            {
                if (st < m.at - 1e-4f) break;
                if (!moveStart.ContainsKey(m))
                {
                    moveStart[m] = A.planned;
                    // 상대를 향한 이동: 시작 장의 실제 골반끼리로 목적지를 다시 정한다(gap 앞에서 멈춤)
                    if (m.toActor != null && actors.TryGetValue(m.toActor, out var T))
                    {
                        var d = T.hips.position - A.hips.position; d.y = 0f;
                        m.to = d.sqrMagnitude > 1e-6f ? A.planned + d.normalized * Mathf.Max(0f, d.magnitude - m.gap) : A.planned;
                        m.by = false;
                    }
                }
                if (st > m.at + m.dur + Dt) continue;
                if (m.forced) A.forcedMove = true;
                float k = Mathf.Clamp01((st - m.at) / m.dur);
                // 양 끝에서 각도와 각속도가 모두 0이다. 베기 시각의 본래 자세로 정확히 돌아간다.
                if (m.lean != 0f) lean += m.lean * (.5f - .5f * Mathf.Cos(2f * Mathf.PI * k));
                float e = m.ease == "linear" ? k : m.ease == "in" ? k * k : m.ease == "inout" ? Mathf.SmoothStep(0, 1, k) : 1f - (1f - k) * (1f - k);
                var goalPos = m.by ? moveStart[m] + m.to : m.to;
                A.planned = m.orbit.HasValue ? OrbitalPosition(moveStart[m], goalPos, m.orbit.Value, e)
                                             : Vector3.Lerp(moveStart[m], goalPos, e);
                if (m.up > 0f && st <= m.at + m.dur + 1e-4f) A.lift = Mathf.Max(A.lift, m.up * 4f * k * (1f - k));
            }
            A.rig.position = A.planned + A.carried + A.shift * w + Vector3.up * A.lift;
            foreach (var f in A.faces)
            {
                if (st < f.at - 1e-4f) break;
                if (!faceStart.ContainsKey(f)) faceStart[f] = A.rig.eulerAngles.y;
                if (st > f.at + f.dur + Dt) continue;
                float goal = f.yaw;
                if (f.target != null && actors.TryGetValue(f.target, out var o))
                {
                    var d = o.hips.position - A.hips.position; d.y = 0f;
                    if (d.sqrMagnitude > 1e-4f) goal = Quaternion.LookRotation(d).eulerAngles.y;
                }
                float k = Mathf.Clamp01((st - f.at) / Mathf.Max(1e-3f, f.dur));
                // 끝날 때 몸 뿌리가 goal을 보게(그때까지 뿌리 길이 돌려 놓을 만큼 뺀다). 배우 자리를 몸 뿌리 둘레로 돌려 몸이 원을 그리며 밀리지 않게 한다.
                var bodyWorld = A.rig.position + A.rig.rotation * A.rmP;
                A.rig.rotation = Quaternion.Euler(0, Mathf.LerpAngle(faceStart[f], goal - YawAtEnd(A, clips, f.at + f.dur), Mathf.SmoothStep(0, 1, k)), 0);
                var moved = bodyWorld - A.rig.rotation * A.rmP - A.rig.position;
                A.carried += moved; A.rig.position += moved;
            }
            if (A.seg >= 0)
            {
                A.graph.Evaluate(0f);
                if (Mathf.Abs(lean) > 1e-4f)
                {
                    var spine = A.anim.GetBoneTransform(HumanBodyBones.Spine);
                    var chest = A.anim.GetBoneTransform(HumanBodyBones.Chest);
                    var right = Facing(A) * Vector3.right;
                    float angle = Mathf.Clamp(lean, -35f, 45f);
                    if (spine != null) spine.rotation = Quaternion.AngleAxis(angle * (chest == null ? 1f : .6f), right) * spine.rotation;
                    if (chest != null) chest.rotation = Quaternion.AngleAxis(angle * (spine == null ? 1f : .4f), right) * chest.rotation;
                }
                A.bladePlant?.Apply(st);
            }
            else if (!A.restPosed && A.body.IsHuman)
            {
                // 동작 구간이 없는 휴머노이드: 한 번만 빈 섞개로 평가해 선 자세로 세운다. 안 하면 뼈가 FBX 원래 자세(바닥에 누운 채)에
                // 남아 가슴·골반 자리(contact·to 배우·lookAt)가 엉뚱해진다. 빈 평가는 골반이 땅에 박히므로 발바닥이 땅에 닿게 올린다.
                A.graph.Evaluate(0f);
                var lf = A.anim.GetBoneTransform(HumanBodyBones.LeftFoot); var rf = A.anim.GetBoneTransform(HumanBodyBones.RightFoot);
                if (lf != null && rf != null)
                {
                    float bottom = Mathf.Min(lf.position.y - A.anim.leftFeetBottomHeight, rf.position.y - A.anim.rightFeetBottomHeight);
                    A.hips.position += Vector3.up * (A.rig.position.y - bottom);
                }
                A.restPosed = true;
            }
        }
    }
}
