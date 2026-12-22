using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 동작을 고르게 튼 표본. 모두 몸 뿌리 공간, 시간 간격 dt.
    public class MotionSamples
    {
        public float dt;
        public int count;
        public Vector3[][] hilt = new Vector3[0][], tip = new Vector3[0][];
        public Vector3[][] feet = new Vector3[0][];
        public Vector3[] hips = new Vector3[0];
        /// 엉덩이 방향(도). 되감김을 풀지 않은 값.
        public float[] hipsYaw = new float[0];
        /// 손(왼·오른 순)과 가슴. 사람 몸이 아니면 비어 있다.
        public Vector3[][] hands = new Vector3[0][];
        public Vector3[] chest = new Vector3[0];
    }

    /// 사건 찾기 기준. 캐릭터 설정의 detect가 덮는다.
    public class DetectSpec
    {
        public float swingMinSpeed = 4f, swingRelSpeed = 0.35f, gap = 0.03f, minLen = 0.06f,
            thrustMaxDeg = 40f, thrustStraight = 0.9f, plantFrom = 1.5f, plantTo = 0.3f, floor = 0.08f, dashSpeed = 4f,
            spinRate = 360f, spinTotal = 180f, chargeStill = 1f, chargeMin = 0.2f, chargeTopFrac = 0.3f, chargeRamp = 0.25f,
            landFall = 1.5f, landWindow = 0.15f,
            /// 상대 기준의 "최고": 기준(swingMinSpeed)을 넘는 표본들의 이 백분위. 한두 장 튀는 끊어 치기 프레임이 기준을 끌어올리지 않게.
            swingTopPercentile = 0.9f,
            /// minLen보다 짧아도 칼끝 길이 이만큼(m) 넘으면 베기로 남긴다.
            minPath = 0.6f,
            /// 시전(cast): 손이 castSpeed(m/s) 넘게 뻗다가 castStopWindow초 안에 봉우리의 castStopFrac 밑으로 멈추고
            /// castHold초 그대로 있으며, 그때 손–가슴 거리가 castReach × 엉덩이 높이(몸 크기)를 넘는다.
            castSpeed = 2.5f, castStopFrac = 0.25f, castStopWindow = 0.12f, castHold = 0.06f, castReach = 0.45f,
            /// 높이 기반 발 디딤(제자리 달리기 등): 발 최소 높이 + plantHeightTol 아래 구간에서 가장 깊은 장을 고르고, plantDeepTol 이상 깊어질 때만 갱신.
            plantHeightTol = 0.05f, plantDeepTol = 0.005f,
            /// 회수 표시: 구간 동안 칼끝–가슴 거리가 동작 최대 거리의 recoveryShrink 넘게 줄거나,
            /// 동작 끝 칼끝 자리로 recoveryToRest 넘게 다가가 recoveryRest 안에서 끝난다(모두 동작 최대 거리 비율).
            /// 12-11 실측: 대검 Skill03 2.90초(끝 자세로 0.65, 남은 0.27), 카타나 Skill01·Combo01_02·Attack03·S2_Skill01 꼬리(줄어듦 0.37~0.74)가 회수, 공격 베기는 줄어듦 0.08 이하·끝 자세 0.46 이하.
            recoveryShrink = 0.3f, recoveryToRest = 0.5f, recoveryRest = 0.4f,
            /// 끝 자세 단서는 칼끝이 조금이라도 당겨질 때만(Skill03 회수 0.11, 끝 자세를 지키는 공격 베기 0 안팎).
            recoveryShrinkRest = 0.08f;
    }

    public static class MotionDetect
    {
        /// 찾기 방식이 바뀌면 올린다(옛 동작 기록을 다시 굽게 캐릭터 설정 해시에 섞인다).
        public const string Version = "3-height-plant";

        /// 베기·찌르기에 회수 표시(DetectSpec.recovery*). 칼끝 거리는 가슴(없으면 엉덩이) 기준.
        static void MarkRecovery(MotionSamples s, List<VfxMotionEvent> cuts, DetectSpec d)
        {
            int n = s.count;
            var body = s.chest.Length == n ? s.chest : s.hips;
            if (body.Length != n) return;
            foreach (var c in cuts)
            {
                var tip = s.tip[c.blade];
                float reach = 0f;
                for (int i = 0; i < n; i++) reach = Mathf.Max(reach, (tip[i] - body[i]).magnitude);
                if (reach < 1e-4f) continue;
                int a = Mathf.Clamp(Mathf.RoundToInt(c.start / s.dt), 0, n - 1), z = Mathf.Clamp(Mathf.RoundToInt(c.end / s.dt), 0, n - 1);
                float shrink = ((tip[a] - body[a]).magnitude - (tip[z] - body[z]).magnitude) / reach;
                var rest = tip[n - 1];
                float toRest = ((tip[a] - rest).magnitude - (tip[z] - rest).magnitude) / reach, left = (tip[z] - rest).magnitude / reach;
                c.recovery = shrink > d.recoveryShrink || shrink > d.recoveryShrinkRest && toRest > d.recoveryToRest && left < d.recoveryRest;
            }
        }

        /// 시간 순 사건 목록. 종류마다 index는 시간 순 0부터.
        public static List<VfxMotionEvent> Run(MotionSamples s, DetectSpec d)
        {
            var ev = new List<VfxMotionEvent>();
            int n = s.count;
            if (n < 3) return ev;
            float dt = s.dt;

            // ---- 칼: 베기·찌르기·hit ----
            var speeds = new float[s.tip.Length][];
            var tops = new float[s.tip.Length];
            float top = 0f;
            for (int b = 0; b < s.tip.Length; b++)
            {
                speeds[b] = Speed(s.tip[b], dt);
                tops[b] = Top(speeds[b], d.swingMinSpeed, d.swingTopPercentile);
                top = Mathf.Max(top, tops[b]);
            }
            var cuts = new List<VfxMotionEvent>();
            int minLen = Mathf.RoundToInt(d.minLen / dt);
            for (int b = 0; b < s.tip.Length; b++)
            {
                var v = speeds[b];
                float thr = Mathf.Max(d.swingMinSpeed, tops[b] * d.swingRelSpeed);
                foreach (var (a, z) in Runs(v, x => x > thr, Mathf.RoundToInt(d.gap / dt), 1))
                {
                    if (z - a + 1 < minLen && PathLength(s.tip[b], a, z) < d.minPath) continue;
                    cuts.Add(Cut(s, b, a, z, v, top, d));
                }
            }
            MarkRecovery(s, cuts, d);
            ev.AddRange(cuts);
            foreach (var c in cuts)
            {
                int pk = Mathf.Clamp(Mathf.RoundToInt(c.time / dt), 0, n - 1);
                int peak = PeakIndex(speeds[c.blade], Mathf.RoundToInt(c.start / dt), Mathf.RoundToInt(c.end / dt));
                var vel = s.tip[c.blade][Mathf.Min(peak + 1, n - 1)] - s.tip[c.blade][Mathf.Max(peak - 1, 0)];
                ev.Add(new VfxMotionEvent
                {
                    kind = "hit", blade = c.blade, time = peak * dt, start = c.start, end = c.end, recovery = c.recovery,
                    position = s.tip[c.blade][peak], direction = vel.normalized, speed = c.speed, strength = c.strength,
                    rotation = Quaternion.LookRotation(vel.sqrMagnitude > 1e-10f ? vel : Vector3.forward, Vector3.up),
                });
            }

            // ---- 모으기: 빠르기 상위 베기 앞에 칼끝이 멈춤 ----
            var swings = cuts.Where(c => c.kind == "swing").OrderByDescending(c => c.speed).ToList();
            int topN = Mathf.Max(1, Mathf.CeilToInt(swings.Count * d.chargeTopFrac));
            foreach (var sw in swings.Take(topN))
            {
                var v = speeds[sw.blade];
                int a = Mathf.RoundToInt(sw.start / dt);
                int i = a - 1, rampEnd = a - Mathf.RoundToInt(d.chargeRamp / dt);
                while (i >= 0 && v[i] >= d.chargeStill && i > rampEnd) i--;
                if (i < 0 || v[i] >= d.chargeStill) continue;
                int stillEnd = i;
                while (i >= 0 && v[i] < d.chargeStill) i--;
                int stillStart = i + 1;
                if ((stillEnd - stillStart + 1) * dt < d.chargeMin) continue;
                ev.Add(new VfxMotionEvent
                {
                    kind = "charge", blade = sw.blade, time = stillStart * dt, start = stillStart * dt, end = sw.start,
                    position = s.tip[sw.blade][stillEnd], strength = sw.strength, speed = sw.speed,
                });
            }

            // ---- 발 디딤 ----
            var plants = new List<VfxMotionEvent>();
            float floorY = float.PositiveInfinity;
            foreach (var f in s.feet) foreach (var p in f) floorY = Mathf.Min(floorY, p.y);
            for (int f = 0; f < s.feet.Length; f++)
            {
                var v = Speed(s.feet[f], dt);
                bool moving = false; float fast = 0f;
                int before = plants.Count;
                for (int i = 0; i < n; i++)
                {
                    if (v[i] > d.plantFrom) { moving = true; fast = Mathf.Max(fast, v[i]); }
                    else if (moving && v[i] < d.plantTo && s.feet[f][i].y < floorY + d.floor)
                    {
                        var p = s.feet[f][i];
                        plants.Add(new VfxMotionEvent { kind = "plant", blade = f, time = i * dt, start = i * dt, end = i * dt, position = new Vector3(p.x, floorY, p.z), speed = fast, strength = Mathf.Clamp01(fast / 6f) });
                        moving = false; fast = 0f;
                    }
                }
                // 제자리 달리기(InPlace)처럼 발이 몸 기준으로 계속 미끄러져 속력이 plantTo 아래로 떨어지지 않으면 높이 구간으로 디딤을 찾는다
                if (plants.Count == before && s.feet[f].Length == n)
                {
                    float fMin = float.PositiveInfinity, fMax = float.NegativeInfinity;
                    for (int i = 0; i < n; i++) { float yy = s.feet[f][i].y; fMin = Mathf.Min(fMin, yy); fMax = Mathf.Max(fMax, yy); }
                    if (fMax - fMin >= d.plantHeightTol * 1.5f)
                    {
                        var wins = new List<List<int>>();
                        List<int> cur = null;
                        for (int i = 0; i < n; i++)
                        {
                            if (s.feet[f][i].y <= fMin + d.plantHeightTol)
                            {
                                if (cur == null) { cur = new List<int>(); wins.Add(cur); }
                                cur.Add(i);
                            }
                            else cur = null;
                        }
                        // 반복 클립 첫 장과 끝 장이 모두 디딤이면 한 번으로 합친다(이음매 중복 방지)
                        if (wins.Count >= 2 && wins[0][0] == 0 && wins[wins.Count - 1][wins[wins.Count - 1].Count - 1] == n - 1)
                        {
                            var merged = new List<int>(wins[wins.Count - 1]);
                            merged.AddRange(wins[0]);
                            wins[0] = merged;
                            wins.RemoveAt(wins.Count - 1);
                        }
                        foreach (var w in wins)
                        {
                            int best = w[0];
                            float bestY = s.feet[f][best].y;
                            foreach (int idx in w)
                                if (s.feet[f][idx].y <= bestY - d.plantDeepTol) { best = idx; bestY = s.feet[f][idx].y; }
                            var p = s.feet[f][best];
                            float sp = Mathf.Max(1.5f, v[best]);
                            plants.Add(new VfxMotionEvent { kind = "plant", blade = f, time = best * dt, start = best * dt, end = best * dt, position = new Vector3(p.x, floorY, p.z), speed = sp, strength = Mathf.Clamp01(sp / 6f) });
                        }
                    }
                }
            }

            // ---- 착지: 엉덩이가 빠르게 내려오다 멈추고 두 발이 함께 ----
            var vy = new float[n];
            for (int i = 0; i < n; i++) vy[i] = (s.hips[Mathf.Min(i + 1, n - 1)].y - s.hips[Mathf.Max(i - 1, 0)].y) / ((Mathf.Min(i + 1, n - 1) - Mathf.Max(i - 1, 0)) * dt);
            var used = new HashSet<VfxMotionEvent>();
            bool falling = false; float fall = 0f;
            for (int i = 0; i < n; i++)
            {
                if (vy[i] < -d.landFall) { falling = true; fall = Mathf.Max(fall, -vy[i]); continue; }
                if (!falling || vy[i] < -d.plantTo) continue;
                falling = false;
                float t = i * dt;
                var near = plants.Where(p => !used.Contains(p) && Mathf.Abs(p.time - t) <= d.landWindow).ToList();
                if (near.Select(p => p.blade).Distinct().Count() < 2) { fall = 0f; continue; }
                var mid = near.Aggregate(Vector3.zero, (acc, p) => acc + p.position) / near.Count;
                ev.Add(new VfxMotionEvent { kind = "land", time = near.Average(p => p.time), start = t, end = t, position = mid, speed = fall, strength = Mathf.Clamp01(fall / 6f) });
                foreach (var p in near) used.Add(p);
                fall = 0f;
            }
            ev.AddRange(plants.Where(p => !used.Contains(p)));

            // ---- 회전 ----
            var yaw = new float[n];
            yaw[0] = s.hipsYaw.Length > 0 ? s.hipsYaw[0] : 0f;
            for (int i = 1; i < n; i++) yaw[i] = yaw[i - 1] + Mathf.DeltaAngle(s.hipsYaw[i - 1], s.hipsYaw[i]);
            var rate = new float[n];
            for (int i = 0; i < n; i++) rate[i] = Mathf.Abs(yaw[Mathf.Min(i + 1, n - 1)] - yaw[Mathf.Max(i - 1, 0)]) / ((Mathf.Min(i + 1, n - 1) - Mathf.Max(i - 1, 0)) * dt);
            foreach (var (a, z) in Runs(rate, x => x > d.spinRate, Mathf.RoundToInt(0.05f / dt), 1))
            {
                float total = yaw[z] - yaw[a];
                if (Mathf.Abs(total) < d.spinTotal) continue;
                var hp = s.hips[(a + z) / 2];
                ev.Add(new VfxMotionEvent
                {
                    kind = "spin", time = a * dt, start = a * dt, end = z * dt, position = hp, angle = Mathf.Abs(total),
                    direction = new Vector3(0f, Mathf.Sign(total), 0f), speed = Mathf.Abs(total) / Mathf.Max(dt, (z - a) * dt),
                });
            }

            // ---- 시전: 손을 뻗어 급히 멈춤(칼 베기·찌르기와 겹치면 뺀다) ----
            float body = 1f;
            if (s.hips.Length > 0) body = Mathf.Max(0.3f, s.hips.Average(h => h.y));
            for (int h = 0; h < s.hands.Length; h++)
            {
                var hand = s.hands[h];
                var v = Speed(hand, dt);
                foreach (var (a, z) in Runs(v, x => x > d.castSpeed, Mathf.RoundToInt(d.gap / dt), 1))
                {
                    int pk = PeakIndex(v, a, z);
                    float peak = v[pk], low = peak * d.castStopFrac;
                    int stop = pk;
                    while (stop < n - 1 && v[stop] >= low) stop++;
                    if (v[stop] >= low || (stop - pk) * dt > d.castStopWindow) continue;
                    int hold = Mathf.Min(n - 1, stop + Mathf.RoundToInt(d.castHold / dt));
                    bool still = true;
                    for (int i = stop; i <= hold; i++) if (v[i] >= low * 1.4f) { still = false; break; }
                    if (!still) continue;
                    var chest = s.chest.Length == n ? s.chest[stop] : s.hips[stop] + new Vector3(0f, 0.35f * body, 0f);
                    var reach = hand[stop] - chest;
                    if (reach.magnitude < d.castReach * body) continue;
                    float t0 = a * dt, t1 = stop * dt;
                    if (cuts.Any(c => c.start <= t1 && c.end >= t0)) continue;
                    var dir = reach.normalized;
                    ev.Add(new VfxMotionEvent
                    {
                        kind = "cast", blade = h, time = t1, start = t0, end = t1, position = hand[stop], direction = dir,
                        rotation = Quaternion.LookRotation(dir, Vector3.up), speed = peak, strength = Mathf.Clamp01(peak / 8f),
                    });
                }
            }

            // ---- 돌진(엉덩이 수평 이동) ----
            var hv = new List<(float, Vector3)>();
            for (int i = 0; i < n; i++)
            {
                var dd = s.hips[Mathf.Min(i + 1, n - 1)] - s.hips[Mathf.Max(i - 1, 0)];
                dd.y = 0f;
                hv.Add((i * dt, dd / ((Mathf.Min(i + 1, n - 1) - Mathf.Max(i - 1, 0)) * dt)));
            }
            foreach (var e in Dash(hv, d.dashSpeed)) { e.position = s.hips[Mathf.Clamp(Mathf.RoundToInt(e.start / dt), 0, n - 1)]; e.position.y = 0f; ev.Add(e); }

            return Order(ev);
        }

        /// 몸 뿌리(또는 배우) 수평 속도 표에서 돌진 구간. 0.1초 넘게 speed를 넘는 구간.
        public static List<VfxMotionEvent> Dash(IList<(float t, Vector3 v)> vel, float speed)
        {
            var o = new List<VfxMotionEvent>();
            int i = 0;
            while (i < vel.Count)
            {
                if (vel[i].v.magnitude <= speed) { i++; continue; }
                int a = i;
                var sum = Vector3.zero; float top = 0f;
                while (i < vel.Count && vel[i].v.magnitude > speed) { sum += vel[i].v; top = Mathf.Max(top, vel[i].v.magnitude); i++; }
                int z = i - 1;
                if (vel[z].t - vel[a].t < 0.1f) continue;
                var dir = sum.normalized;
                o.Add(new VfxMotionEvent
                {
                    kind = "dash", time = vel[a].t, start = vel[a].t, end = vel[z].t, direction = dir, speed = top,
                    rotation = Quaternion.LookRotation(dir.sqrMagnitude > 1e-8f ? dir : Vector3.forward, Vector3.up),
                    strength = Mathf.Clamp01(top / 12f),
                });
            }
            return o;
        }

        /// 시간 순으로 세우고 종류마다 순번을 다시 매긴다(같은 때면 칼 순번 순).
        public static List<VfxMotionEvent> Order(List<VfxMotionEvent> ev)
        {
            var o = ev.OrderBy(e => e.time).ThenBy(e => e.blade).ToList();
            var cnt = new Dictionary<string, int>();
            foreach (var e in o)
            {
                cnt.TryGetValue(e.kind, out int k);
                e.index = k; cnt[e.kind] = k + 1;
            }
            return o;
        }

        static VfxMotionEvent Cut(MotionSamples s, int b, int a, int z, float[] v, float top, DetectSpec d)
        {
            float dt = s.dt;
            var hs = new List<Vector3>(); var ts = new List<Vector3>(); var ws = new List<float>();
            float path = 0f, bladeTurn = 0f;
            var dir0 = (s.tip[b][a] - s.hilt[b][a]).normalized;
            for (int i = a; i <= z; i++)
            {
                hs.Add(s.hilt[b][i]); ts.Add(s.tip[b][i]); ws.Add(v[i]);
                if (i > a) path += (s.tip[b][i] - s.tip[b][i - 1]).magnitude;
                bladeTurn = Mathf.Max(bladeTurn, Vector3.Angle(dir0, s.tip[b][i] - s.hilt[b][i]));
            }
            int peak = PeakIndex(v, a, z);
            var chord = s.tip[b][z] - s.tip[b][a];
            float straight = path > 1e-6f ? chord.magnitude / path : 0f;
            var e = new VfxMotionEvent { blade = b, time = a * dt, start = a * dt, end = z * dt, speed = v[peak], strength = top > 0f ? Mathf.Min(1f, v[peak] / top) : 0f };
            if (bladeTurn < d.thrustMaxDeg && straight >= d.thrustStraight)
            {
                e.kind = "thrust";
                e.direction = chord.normalized;
                e.position = s.tip[b][a];
                e.radius = chord.magnitude;
                e.rotation = Quaternion.LookRotation(e.direction, Vector3.up);
                e.angle = bladeTurn;
                return e;
            }
            var f = SwingFit.Fit(hs, ts, ws);
            e.kind = "swing";
            e.position = f.center; e.rotation = f.Rotation;
            e.radius = f.outer; e.inner = f.inner; e.angle = f.endDeg - f.startDeg;
            e.direction = f.normal;
            int m = z - a + 1;
            e.hilts = new Vector3[m]; e.tips = new Vector3[m]; e.times = new float[m];
            for (int i = 0; i < m; i++)
            {
                e.hilts[i] = SwingFit.ToConvention(f, hs[i]);
                e.tips[i] = SwingFit.ToConvention(f, ts[i]);
                e.times[i] = i * dt;
            }
            return e;
        }

        /// 기준을 넘는 표본들의 p 백분위(셋보다 적으면 최고값).
        public static float Top(float[] v, float floor, float p)
        {
            var on = v.Where(x => x > floor).OrderBy(x => x).ToList();
            if (on.Count < 3) return v.Length > 0 ? v.Max() : 0f;
            return on[Mathf.Clamp(Mathf.RoundToInt(p * (on.Count - 1)), 0, on.Count - 1)];
        }

        static float PathLength(Vector3[] p, int a, int z)
        {
            float len = 0f;
            for (int i = a + 1; i <= z; i++) len += (p[i] - p[i - 1]).magnitude;
            return len;
        }

        static int PeakIndex(float[] v, int a, int z)
        {
            int p = a;
            for (int i = a; i <= z && i < v.Length; i++) if (v[i] > v[p]) p = i;
            return p;
        }

        public static float[] Speed(Vector3[] p, float dt)
        {
            int n = p.Length;
            var v = new float[n];
            for (int i = 0; i < n; i++)
            {
                int a = Mathf.Max(i - 1, 0), b = Mathf.Min(i + 1, n - 1);
                v[i] = b > a ? (p[b] - p[a]).magnitude / ((b - a) * dt) : 0f;
            }
            return v;
        }

        /// 조건이 참인 구간들. gap 표본보다 짧은 틈은 잇고, minLen 표본보다 짧은 구간은 버린다.
        public static List<(int a, int z)> Runs(float[] v, System.Func<float, bool> on, int gap, int minLen)
        {
            var raw = new List<(int a, int z)>();
            int i = 0;
            while (i < v.Length)
            {
                if (!on(v[i])) { i++; continue; }
                int a = i;
                while (i < v.Length && on(v[i])) i++;
                raw.Add((a, i - 1));
            }
            var merged = new List<(int a, int z)>();
            foreach (var r in raw)
            {
                if (merged.Count > 0 && r.a - merged[merged.Count - 1].z - 1 <= gap)
                    merged[merged.Count - 1] = (merged[merged.Count - 1].a, r.z);
                else merged.Add(r);
            }
            return merged.Where(r => r.z - r.a + 1 >= Mathf.Max(1, minLen)).ToList();
        }
    }
}
