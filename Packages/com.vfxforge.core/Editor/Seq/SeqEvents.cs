using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 대본의 동작 구간 하나. to &lt; 0이면 동작 끝까지. 구간은 다음 구간의 at까지(마지막은 대본 끝까지).
    public struct SeqSegment
    {
        public float at, from, to, speed;
        public bool loop;
        public string clip;
        public float clipLength;
    }

    /// 장면 시각으로 푼 사건. world면 e.position·e.direction이 세계 좌표(배우 moves에서 나온 돌진).
    public struct SeqEvent
    {
        public float scene;
        /// 이 사건이 난 구간의 재생 속도(동작 1초 = 장면 1/speed초). 0이면 1로 본다.
        public float speed;
        public VfxMotionEvent e;
        public string actor, clip;
        /// 사건이 나온 동작 구간 번호(대본 tracks 순서). 세계 좌표 사건은 -1.
        public int seg;
        public bool world;
    }

    public static class SeqEvents
    {
        /// 구간마다 [at, 다음 at) 안에서 동작 시각 from~to 사이 사건만 장면 시각으로. loop면 바퀴마다. 장면 시각 순.
        public static List<SeqEvent> Resolve(string actor, IList<SeqSegment> segs, Func<string, VfxMotionTrack> track, float end = float.PositiveInfinity)
        {
            var o = new List<SeqEvent>();
            for (int i = 0; i < segs.Count; i++)
            {
                var s = segs[i];
                var tr = track(s.clip);
                if (tr == null || tr.events == null) continue;
                float until = i + 1 < segs.Count ? segs[i + 1].at : end;
                float speed = Mathf.Max(1e-4f, s.speed);
                float len = s.clipLength > 0f ? s.clipLength : Mathf.Max(1e-4f, tr.length);
                if (!s.loop)
                {
                    float lim = s.to >= 0f ? Mathf.Min(s.to, len) : len;
                    foreach (var e in tr.events)
                    {
                        if (e.time < s.from - 1e-5f || e.time > lim + 1e-5f) continue;
                        float at = s.at + (e.time - s.from) / speed;
                        if (at < until - 1e-5f) o.Add(new SeqEvent { scene = at, speed = speed, e = e, actor = actor, clip = s.clip, seg = i });
                    }
                    continue;
                }
                if (float.IsInfinity(until)) until = s.at + len / speed;
                // 바퀴 k에서 사건 시각 e.time은 장면 at + (e.time - from + k·len)/speed
                int kMax = Mathf.CeilToInt((until - s.at) * speed / len) + 1;
                for (int k = 0; k <= kMax; k++)
                    foreach (var e in tr.events)
                    {
                        float at = s.at + (e.time - s.from + k * len) / speed;
                        if (at < s.at - 1e-5f || at >= until - 1e-5f) continue;
                        o.Add(new SeqEvent { scene = at, speed = speed, e = e, actor = actor, clip = s.clip, seg = i });
                    }
            }
            return o.OrderBy(x => x.scene).ToList();
        }

        /// hit 사건은 맞는 구간(장면 초 [시작, 끝]) 안의 것만 남긴다. windows가 null이면 모두(보여 주기용). 다른 사건은 그대로.
        public static List<SeqEvent> FilterHits(IList<SeqEvent> evs, IList<Vector2> windows)
        {
            if (windows == null) return evs.ToList();
            return evs.Where(x => x.e.kind != "hit" || windows.Any(w => x.scene >= w.x - 1e-4f && x.scene <= w.y + 1e-4f)).ToList();
        }

        /// 칼끝이 이보다 빠르면(m/s) 휘두른 것이 아니라 순간이동이나 컷이다. 칼 궤적·칼 부딪힘이 그 틈은 건너뛴다.
        public const float MaxBladeSpeed = 150f;

        /// 두 칼날 선(자루→칼끝)이 dist 안으로 들어오고 둘 다 칼끝이 minSpeed보다 빠르면(MaxBladeSpeed 아래) 참.
        public static bool Clash(Vector3 h0, Vector3 t0, Vector3 h1, Vector3 t1, float v0, float v1, float dist = 0.1f, float minSpeed = 4f)
        {
            if (v0 < minSpeed || v1 < minSpeed) return false;
            if (v0 > MaxBladeSpeed || v1 > MaxBladeSpeed) return false;
            return SegmentDistance(h0, t0, h1, t1, out _, out _) <= dist;
        }

        /// 한 장 동안(앞 장 → 이 장) 두 칼날 선이 가장 가까웠던 거리와 그때의 두 점.
        /// 칼끝이 한 장에 1 m 넘게 가므로 장마다 재면 서로 지나친 칼을 놓친다. 끝점을 곧게 이어 step(m)보다 잘게 나눠 잰다(최대 64칸).
        public static float SweptDistance(Vector3 ha0, Vector3 ta0, Vector3 ha1, Vector3 ta1, Vector3 hb0, Vector3 tb0, Vector3 hb1, Vector3 tb1,
            out Vector3 c1, out Vector3 c2, float step = 0.02f)
        {
            float move = Mathf.Max(Mathf.Max((ta1 - ta0).magnitude, (ha1 - ha0).magnitude), Mathf.Max((tb1 - tb0).magnitude, (hb1 - hb0).magnitude));
            int n = Mathf.Clamp(Mathf.CeilToInt(move / step), 1, 64);
            float best = float.MaxValue; c1 = c2 = Vector3.zero;
            for (int i = 0; i <= n; i++)
            {
                float u = (float)i / n;
                float d = SegmentDistance(Vector3.Lerp(ha0, ha1, u), Vector3.Lerp(ta0, ta1, u), Vector3.Lerp(hb0, hb1, u), Vector3.Lerp(tb0, tb1, u), out var x1, out var x2);
                if (d < best) { best = d; c1 = x1; c2 = x2; }
            }
            return best;
        }

        /// 두 선분 사이 가장 짧은 거리와 그 두 점.
        public static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-9f && e <= 1e-9f) { s = t = 0f; }
            else if (a <= 1e-9f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-9f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), den = a * e - b * b;
                    s = den > 1e-9f ? Mathf.Clamp01((b * f - c * e) / den) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            c1 = p1 + d1 * s; c2 = p2 + d2 * t;
            return (c1 - c2).magnitude;
        }

        /// 몸이 보는 방향(도, +Z가 0, +X가 90): 왼쪽→오른쪽 엉덩이를 땅에 눕혀 위쪽과 외적.
        public static float FacingYaw(Vector3 leftHip, Vector3 rightHip)
        {
            var r = rightHip - leftHip; r.y = 0f;
            var f = Vector3.Cross(r, Vector3.up);
            return f.sqrMagnitude < 1e-10f ? 0f : Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        /// 베기 표본(규약 공간: 중심 원점, 반지름 1, SwingFit.ToConvention) → 몸 뿌리 공간.
        /// 사건의 칼 번호(쌍검·두 앞발). 몸에 없는 번호면 첫 칼.
        public static int BladeIndex(int eventBlade, int count) => eventBlade >= 0 && eventBlade < count ? eventBlade : 0;

        public static Vector3 SampleToRoot(VfxMotionEvent swing, Vector3 conv) => swing.position + swing.rotation * (conv * swing.radius);

        /// 꺾은선 위에서 target에 가장 가까운 점(타격 자리: 칼끝 길 위 상대 가슴에 가장 가까운 곳).
        public static Vector3 ClosestOnPath(IList<Vector3> path, Vector3 target)
        {
            if (path == null || path.Count == 0) return target;
            if (path.Count == 1) return path[0];
            Vector3 best = path[0]; float bd = float.MaxValue;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                var a = path[i]; var ab = path[i + 1] - a;
                float t = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(target - a, ab) / ab.sqrMagnitude) : 0f;
                var p = a + ab * t;
                float d = (p - target).sqrMagnitude;
                if (d < bd) { bd = d; best = p; }
            }
            return best;
        }

        /// 칼날이 쓸고 간 자리(이웃 표본의 칼자루·칼끝 넷이 만드는 면, 삼각형 둘)에서 target에 가장 가까운 점.
        /// 칼 가운데로 벤 타격이 칼끝 길 위(몸 밖)에 뜨지 않게 한다. 칼자루가 없거나 수가 다르면 칼끝 길(ClosestOnPath).
        public static Vector3 ClosestOnBladeSweep(IList<Vector3> hilts, IList<Vector3> tips, Vector3 target)
        {
            var best = ClosestOnPath(tips, target);
            if (hilts == null || tips == null || hilts.Count != tips.Count || tips.Count == 0) return best;
            float bd = (best - target).sqrMagnitude;
            void Try(Vector3 p) { float d = (p - target).sqrMagnitude; if (d < bd) { bd = d; best = p; } }
            if (tips.Count == 1) { Try(ClosestOnPath(new[] { hilts[0], tips[0] }, target)); return best; }
            for (int i = 0; i + 1 < tips.Count; i++)
            {
                Try(ClosestOnTriangle(hilts[i], tips[i], tips[i + 1], target));
                Try(ClosestOnTriangle(hilts[i], tips[i + 1], hilts[i + 1], target));
            }
            return best;
        }

        /// 삼각형 abc 위에서 p에 가장 가까운 점(Ericson, Real-Time Collision Detection 5.1.5).
        public static Vector3 ClosestOnTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 p)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            if (Vector3.Cross(ab, ac).sqrMagnitude < 1e-12f) return ClosestOnPath(new[] { a, b, c, a }, p); // 납작한(선·점) 삼각형: 세 변 위에서
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / Mathf.Max(d1 - d3, 1e-12f));
            Vector3 cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / Mathf.Max(d2 - d6, 1e-12f));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) return b + (c - b) * ((d4 - d3) / Mathf.Max((d4 - d3) + (d5 - d6), 1e-12f));
            float s = va + vb + vc;
            if (!(Mathf.Abs(s) > 1e-12f)) return ClosestOnPath(new[] { a, b, c, a }, p); // 아주 좁은 삼각형: float 소거로 s가 0이 될 수 있다
            float v = vb / s, w = vc / s;
            return a + ab * v + ac * w;
        }
    }
}
