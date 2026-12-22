using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 몸 표본(Seq가 장면 시간이 흐른 장마다 모은 것)에서 보는 검사 둘.
    /// float: 공중 동작(moves up)이 아닌데 가장 낮은 뼈가 바닥에서 floatHeight 넘게 floatTime 넘게 떠 있다(쓰러진 몸이 뜸, 시험 03).
    /// foot_slide: 반복(loop) 동작 구간에서 몸을 옮기는데 디딤발이 바닥에서 미끄러진다. 보폭에 맞는 speed를 제안한다(시험 03 걷기).
    /// snap: 몸이 몇 장 만에 홱 돈다(시험 04 Claude: 원본 연속기 0.05초 184°). move_drag: 대본 by·face가 디딘 발을 끈다(시험 04 카본: 옆으로 0.6 m).
    public static class BodyChecks
    {
        /// 한 장 사이 이보다 빨리 움직인 것은 순간이동으로 보고 미끄럼 재기에서 뺀다(m/s).
        const float Teleport = 8f;

        public static List<ShotFinding> Run(IList<SeqBodySample> samples, ShotLimits lim)
        {
            var o = new List<ShotFinding>();
            if (samples == null) return o;
            foreach (var g in samples.GroupBy(s => s.actor))
            {
                var s = g.OrderBy(x => x.scene).ToList();
                Float(s, lim, o);
                Slide(s, lim, o);
                Snap(s, lim, o);
                Drag(s, lim, o);
                StaticDash(s, lim, o);
            }
            return o;
        }

        static void Float(List<SeqBodySample> s, ShotLimits lim, List<ShotFinding> o)
        {
            int i = 0;
            while (i < s.Count)
            {
                if (s[i].aired || s[i].low <= lim.floatHeight) { i++; continue; }
                int j = i;
                while (j + 1 < s.Count && !s[j + 1].aired && s[j + 1].low > lim.floatHeight) j++;
                float t0 = s[i].scene, t1 = s[j].scene;
                if (t1 - t0 >= lim.floatTime)
                {
                    var lows = s.Skip(i).Take(j - i + 1).Select(x => x.low).OrderBy(x => x).ToList();
                    float h = lows[lows.Count / 2];
                    o.Add(new ShotFinding { check = "float", value = h, limit = lim.floatHeight, scene = t0, wall = s[i].wall,
                        message = $"'{s[i].actor}' 몸이 {t0:0.0}~{t1:0.0}초 바닥에서 {h:0.00} m 떠 있다(가장 낮은 뼈, 동작 '{s[i].clip}'). 공중 동작이 아니면 클립 높이 문제다: 다른 쓰러짐·누움 클립을 쓰거나 보고한다" });
                }
                i = j + 1;
            }
        }

        static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);

        const float PlantTol = 0.03f; // 디딤발로 보는 높이 폭(m)

        static float Median(List<float> x) { x.Sort(); return x[x.Count / 2]; }

        static void Slide(List<SeqBodySample> s, ShotLimits lim, List<ShotFinding> o)
        {
            // 이웃한 두 장이 같은 반복 구간이고 몸이 옮겨질 때만 본다. 그런 장이 이어지는 동안을 한 구간으로 묶는다.
            int i = 0;
            while (i + 1 < s.Count)
            {
                if (!Moving(s[i], s[i + 1], lim)) { i++; continue; }
                int j = i;
                while (j + 1 < s.Count && Moving(s[j], s[j + 1], lim)) j++;
                // 딛는 순간만: 아래쪽 발목이 두 장 모두 같은 발이고, 그 발이 이 구간에서 가장 낮았던 높이에서 PlantTol 안일 때.
                // 뒤꿈치를 들거나 흔드는 발이 잠깐 아래로 오는 장이 평균을 끌어올려, 보폭과 같은 속도로 옮겨도 미끄럼으로 잡던 것을 막는다(12-10 검토).
                float minL = float.MaxValue, minR = float.MaxValue;
                for (int k = i; k <= j; k++) { minL = Mathf.Min(minL, s[k].lfoot.y); minR = Mathf.Min(minR, s[k].rfoot.y); }
                var slides = new List<float>(); var Vs = new List<float>(); var us = new List<float>();
                for (int k = i; k < j; k++)
                {
                    var a = s[k]; var b = s[k + 1]; float dt = b.scene - a.scene;
                    bool left = a.lfoot.y <= a.rfoot.y;
                    if (left != (b.lfoot.y <= b.rfoot.y)) continue;
                    Vector3 fa = left ? a.lfoot : a.rfoot, fb = left ? b.lfoot : b.rfoot;
                    if (Mathf.Max(fa.y, fb.y) - (left ? minL : minR) > PlantTol) continue;
                    slides.Add((XZ(fb) - XZ(fa)).magnitude / dt);
                    Vs.Add((XZ(b.root) - XZ(a.root)).magnitude / dt);
                    us.Add((XZ(fb - b.root) - XZ(fa - a.root)).magnitude / dt);
                }
                float t0 = s[i].scene, t1 = s[j].scene;
                // 중앙값으로 본다(한두 장의 튐에 끌리지 않게)
                if (slides.Count >= 3 && t1 - t0 >= lim.slideTime && Median(slides) > lim.slideSpeed)
                {
                    float slide = Median(slides), V = Median(Vs), u = Median(us);
                    var a = s[i];
                    string fix = u < 0.1f
                        ? $"제자리 동작인데 몸을 {V:0.00} m/s로 옮겼다 → 걷기·달리기 클립을 쓴다"
                        : $"몸은 {V:0.00} m/s로 가는데 동작 보폭은 {u:0.00} m/s다 → 그 구간 speed {a.speed * V / u:0.00}로(또는 옮기기 dur를 {V / u:0.00}배로)";
                    o.Add(new ShotFinding { check = "foot_slide", value = slide, limit = lim.slideSpeed, scene = t0, wall = a.wall,
                        message = $"'{a.actor}' 발이 {t0:0.0}~{t1:0.0}초 바닥에서 {slide:0.00} m/s로 미끄러진다(동작 '{a.clip}'). {fix}" });
                }
                i = j + 1;
            }
        }

        /// 이웃한 두 표본이 이어진 장인지(사이에 끊김·건너뜀이 없음).
        static bool Next(SeqBodySample a, SeqBodySample b) => b.scene - a.scene > 1e-5f && b.scene - a.scene <= 0.05f;

        /// snap: 몸이 snapTime 안에 snapDeg 넘게, snapSpeed 넘는 빠르기로 돈다. 그 뒤로 같은 쪽으로 빠르게 이어 도는 장까지 한 번으로 센다.
        /// 골반 방향을 못 재는 장(옆으로 누움 등, yaw가 NaN)은 끊는다.
        static void Snap(List<SeqBodySample> s, ShotLimits lim, List<ShotFinding> o)
        {
            bool Ok(SeqBodySample a, SeqBodySample b) => Next(a, b) && !float.IsNaN(a.yaw) && !float.IsNaN(b.yaw);
            int i = 0;
            while (i + 1 < s.Count)
            {
                float acc = 0f, best = 0f; int bj = i;
                for (int j = i + 1; j < s.Count && s[j].scene - s[i].scene <= lim.snapTime + 1e-4f; j++)
                {
                    if (!Ok(s[j - 1], s[j])) break;
                    acc += Mathf.DeltaAngle(s[j - 1].yaw, s[j].yaw);
                    float a = Mathf.Abs(acc);
                    if (a >= lim.snapDeg && a / (s[j].scene - s[i].scene) >= lim.snapSpeed && a > Mathf.Abs(best)) { best = acc; bj = j; }
                }
                if (best == 0f) { i++; continue; }
                int k = bj; float total = best;
                while (k + 1 < s.Count && Ok(s[k], s[k + 1]))
                {
                    float d = Mathf.DeltaAngle(s[k].yaw, s[k + 1].yaw);
                    if (Mathf.Sign(d) != Mathf.Sign(best) || Mathf.Abs(d) / (s[k + 1].scene - s[k].scene) < lim.snapSpeed * 0.5f) break;
                    total += d; k++;
                }
                float dur = s[k].scene - s[i].scene;
                o.Add(new ShotFinding { check = "snap", value = Mathf.Abs(total), limit = lim.snapDeg, scene = s[i].scene, wall = s[i].wall,
                    message = $"'{s[i].actor}' 몸이 {s[i].scene:0.00}초에 {dur * 1000f:0} ms 만에 {Mathf.Abs(total):0}° 홱 돈다(동작 '{s[i].clip}'). " +
                              "원본 동작이 몇 장 만에 몸을 돌리는 자리라 몸·칼·호가 한 장에 튀어 흐느적거려 보인다 → 이 구간을 빼거나(to·from) 그런 돌기가 없는 동작을 쓴다" });
                i = k + 1;
            }
        }

        /// move_drag: 반복 걷기가 아닌 구간에서 대본이 배우 자리를 옮기거나 돌리는(by·face) 동안 디딘 발이 바닥에서 끌린 거리 합.
        /// 장마다 발이 실제로 움직인 거리와 배우 자리 움직임이 그 발을 옮긴 거리 중 작은 쪽만 센다(동작 섞기의 발 튐은 대본 끌림이 아니다).
        /// 발을 떼는 순간(디딤발이 바뀜, 그 구간에서 가장 낮던 높이보다 PlantTol 넘게 듦)과 맞고 밀려나는 몸(struck)은 뺀다.
        static void Drag(List<SeqBodySample> s, ShotLimits lim, List<ShotFinding> o)
        {
            bool Scripted(SeqBodySample a, SeqBodySample b)
            {
                if (!Next(a, b) || a.aired || b.aired || (a.loop && b.loop && a.clip == b.clip)) return false;
                float dt = b.scene - a.scene, V = (XZ(b.root) - XZ(a.root)).magnitude / dt;
                return V < Teleport && (V > 1e-3f || Mathf.Abs(Mathf.DeltaAngle(a.rigYaw, b.rigYaw)) > 0.05f);
            }
            int i = 0;
            while (i + 1 < s.Count)
            {
                if (!Scripted(s[i], s[i + 1])) { i++; continue; }
                int j = i;
                while (j + 1 < s.Count && Scripted(s[j], s[j + 1])) j++;
                float minL = float.MaxValue, minR = float.MaxValue;
                for (int k = i; k <= j; k++) { minL = Mathf.Min(minL, s[k].lfoot.y); minR = Mathf.Min(minR, s[k].rfoot.y); }
                float drag = 0f;
                for (int k = i; k < j; k++)
                {
                    var a = s[k]; var b = s[k + 1];
                    bool left = a.lfoot.y <= a.rfoot.y;
                    if (left != (b.lfoot.y <= b.rfoot.y)) continue;
                    Vector3 fa = left ? a.lfoot : a.rfoot, fb = left ? b.lfoot : b.rfoot;
                    if (Mathf.Max(fa.y, fb.y) - (left ? minL : minR) > PlantTol) continue;
                    var local = Quaternion.Euler(0f, -a.rigYaw, 0f) * (fa - a.root);
                    float carried = (XZ(b.root + Quaternion.Euler(0f, b.rigYaw, 0f) * local) - XZ(fa)).magnitude;
                    drag += Mathf.Min((XZ(fb) - XZ(fa)).magnitude, carried);
                }
                bool struck = false;
                for (int k = i; k <= j; k++) struck |= s[k].struck || s[k].forced;
                if (drag > lim.dragDist && !struck)
                    o.Add(new ShotFinding { check = "move_drag", value = drag, limit = lim.dragDist, scene = s[i].scene, wall = s[i].wall,
                        message = $"'{s[i].actor}' 대본 이동(moves by·face)이 {s[i].scene:0.00}~{s[j].scene:0.00}초에 디딘 발을 {drag:0.00} m 끈다(동작 '{s[i].clip}', {lim.dragDist} m까지). " +
                                  "몸이 바닥에서 미끄러져 휘청여 보인다 → 옮기는 거리·각을 줄이거나, 발이 떠 있는 때(돌진·도약)로 옮기거나, 상대 자리를 옮긴다" });
                i = j + 1;
            }
        }

        /// static_dash(권장 의견): 고속 수평 이동 중 양발이 몸 기준 거의 움직이지 않는 정지 포즈 평행이동('허공을 날아가는 사람' 느낌) 감지.
        static void StaticDash(List<SeqBodySample> s, ShotLimits lim, List<ShotFinding> o)
        {
            bool Gliding(SeqBodySample a, SeqBodySample b)
            {
                if (!Next(a, b) || a.struck || b.struck || a.forced || b.forced) return false;
                float dt = b.scene - a.scene;
                float v = (XZ(b.root) - XZ(a.root)).magnitude / dt;
                if (v < 4.0f || v >= Teleport) return false;
                float dl = (XZ(b.lfoot - b.root) - XZ(a.lfoot - a.root)).magnitude;
                float dr = (XZ(b.rfoot - b.root) - XZ(a.rfoot - a.root)).magnitude;
                return dl < 0.05f && dr < 0.05f;
            }
            int i = 0;
            while (i + 1 < s.Count)
            {
                if (!Gliding(s[i], s[i + 1])) { i++; continue; }
                int j = i;
                while (j + 1 < s.Count && Gliding(s[j], s[j + 1])) j++;
                float t0 = s[i].scene, t1 = s[j].scene;
                if (t1 - t0 >= 0.12f)
                    o.Add(new ShotFinding { check = "static_dash", value = t1 - t0, limit = 0.12f, scene = t0, wall = s[i].wall,
                        message = $"'{s[i].actor}'가 {t0:0.00}~{t1:0.00}초 고속 이동 중 발 자세 변화 없이 수평 이동한다(동작 '{s[i].clip}'). 낮은 돌진/크라우치 포즈나 궤적·먼지를 보강하면 '허공을 나는 느낌'을 줄인다(권장 의견)" });
                i = j + 1;
            }
        }

        static bool Moving(SeqBodySample a, SeqBodySample b, ShotLimits lim)
        {
            float dt = b.scene - a.scene;
            if (dt <= 1e-5f || !a.loop || !b.loop || a.clip != b.clip || a.aired || b.aired) return false;
            float V = (XZ(b.root) - XZ(a.root)).magnitude / dt;
            return V > lim.slideMove && V < Teleport;
        }
    }
}
