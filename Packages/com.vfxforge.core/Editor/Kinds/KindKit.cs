using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 종류들이 같이 쓰는 파티클 조각.
    public static class KindKit
    {
        static readonly List<ParticleSystemVertexStream> BillboardStreams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Custom1XY,
        };
        static readonly List<ParticleSystemVertexStream> MeshStreams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Custom1XY,
        };

        /// Unity는 바닥·세로 판(Horizontal/VerticalBillboard)을 입자 크기의 1/√2로 그린다(카메라 각도와 무관, 6000.3에서 잼).
        /// 굽기가 이 배수를 곱해 두고, 재기는 같은 배수로 나눠 그려진 크기를 쓴다.
        public const float FlatBillboardFix = 1.41421356f;

        public static bool IsFlatBillboard(ParticleSystemRenderer r) =>
            r != null && (r.renderMode == ParticleSystemRenderMode.HorizontalBillboard || r.renderMode == ParticleSystemRenderMode.VerticalBillboard);

        /// 입자 크기(GetCurrentSize) → 화면에 그려지는 판의 한 변(m).
        public static float RenderedSize(ParticleSystemRenderer r, float particleSize) =>
            IsFlatBillboard(r) ? particleSize / FlatBillboardFix : particleSize;

        /// 셰이더가 읽는 정점 흐름: UV(xy) + Custom1.xy(zw).
        public static void Streams(ParticleSystemRenderer r)
        {
            r.SetActiveVertexStreams(r.renderMode == ParticleSystemRenderMode.Mesh ? MeshStreams : BillboardStreams);
        }

        /// 돌리기 항목(판 하나짜리 종류).
        public static readonly ParamDoc[] SpinDocs =
        {
            new ParamDoc("startRot", "number", 0f, "처음 각(도, 앞에서 보아 시계 반대 방향). 누운 판은 위에서 보아"),
            new ParamDoc("spin", "number", 0f, "도는 빠르기(도/초, 시계 반대 방향. 음수면 시계 방향). 마법진은 층마다 부호를 바꾸면 서로 반대로 돈다"),
            new ParamDoc("spinTo", "number", null, "수명 끝의 도는 빠르기(도/초). spin에서 이 값까지 고르게 바뀐다(확 돌다 멎기: spin 400, spinTo 0). 없으면 같은 빠르기"),
        };

        public static bool Given(JObject pr, string key) => pr?[key] != null && pr[key].Type != JTokenType.Null;

        /// startRot·spin·spinTo를 입자 회전으로. meshY면 메시 입자의 Y축(누운 호의 법선) 둘레로 돈다.
        /// spin이 [최소, 최대]면 조각마다 그 사이 값(range를 허락한 종류만).
        public static void Spin(ParticleSystem ps, JObject pr, bool meshY = false, bool range = false)
        {
            const float ToRad = -Mathf.Deg2Rad; // Unity 입자 회전은 양수가 시계 방향
            var main = ps.main;
            float rot = ParamDoc.F(pr, "startRot");
            if (rot != 0f)
            {
                if (meshY) { main.startRotation3D = true; main.startRotationX = 0f; main.startRotationY = rot * ToRad; main.startRotationZ = 0f; }
                else main.startRotation = rot * ToRad;
            }
            ParticleSystem.MinMaxCurve c;
            if (pr["spin"] is JArray a)
            {
                if (!range || a.Count != 2) throw new RecipeError("params.spin", range ? "수 하나나 [최소, 최대] 두 수여야 한다" : "수 하나(도/초)여야 한다");
                if (Given(pr, "spinTo")) throw new RecipeError("params.spinTo", "spin이 [최소, 최대]면 함께 쓰지 않는다");
                c = new ParticleSystem.MinMaxCurve(RecipeLoader.Num(a[0], "params.spin[0]", 0f) * ToRad, RecipeLoader.Num(a[1], "params.spin[1]", 0f) * ToRad);
            }
            else
            {
                float from = ParamDoc.F(pr, "spin"), to = Given(pr, "spinTo") ? ParamDoc.F(pr, "spinTo") : from;
                if (from == 0f && to == 0f) return;
                float peak = Mathf.Max(Mathf.Abs(from), Mathf.Abs(to));
                c = Mathf.Approximately(from, to) ? new ParticleSystem.MinMaxCurve(from * ToRad)
                    : new ParticleSystem.MinMaxCurve(peak * Mathf.Deg2Rad, AnimationCurve.Linear(0f, -from / peak, 1f, -to / peak));
            }
            var rol = ps.rotationOverLifetime;
            rol.enabled = true;
            if (meshY)
            {
                rol.separateAxes = true;
                // 세 축의 곡선 꼴이 같아야 한다
                var zero = c.mode == ParticleSystemCurveMode.Curve ? new ParticleSystem.MinMaxCurve(0f, AnimationCurve.Constant(0f, 1f, 0f)) : new ParticleSystem.MinMaxCurve(0f);
                rol.x = zero; rol.y = c; rol.z = zero;
            }
            else rol.z = c;
        }

        /// 플립북: params.flipbook [가로 칸, 세로 칸]이면 그림판을 수명 동안 한 번 넘긴다. 없으면 끈다.
        public static void Flipbook(ParticleSystem ps, JObject pr, string where)
        {
            var ts = ps.textureSheetAnimation;
            var fb = pr?["flipbook"];
            var random = ParamDoc.S(pr ?? new JObject(), "flipbookRandom", "none");
            if (random != "none" && random != "start" && random != "still")
                throw new RecipeError(where.Replace("flipbook", "flipbookRandom"), $"'{random}'은 모른다(none, start, still)");
            if (fb == null || fb.Type == JTokenType.Null)
            {
                if (random != "none") throw new RecipeError(where.Replace("flipbook", "flipbookRandom"), "flipbook [가로 칸, 세로 칸]과 함께 쓴다");
                ts.enabled = false; return;
            }
            if (!(fb is JArray a) || a.Count != 2) throw new RecipeError(where, "[가로 칸, 세로 칸] 두 수여야 한다");
            int x = Mathf.RoundToInt(RecipeLoader.Num(a[0], where + "[0]", 1f));
            int y = Mathf.RoundToInt(RecipeLoader.Num(a[1], where + "[1]", 1f));
            if (x < 1 || y < 1 || x * y > 256) throw new RecipeError(where, "칸 수는 1 이상, 모두 256 이하");
            ts.enabled = true;
            ts.mode = ParticleSystemAnimationMode.Grid;
            ts.numTilesX = x;
            ts.numTilesY = y;
            ts.animation = ParticleSystemAnimationType.WholeSheet;
            ts.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            ts.cycleCount = 1;
            // flipbookEnd(<1): 그 수명 비율에서 마지막 장에 닿고 멈춘다. 가는 동안은 처음 빠르고 점점 느리다(구르던 돌이 멎음, 2차 감속).
            float end = Mathf.Clamp(RecipeLoader.Num(pr["flipbookEnd"], where.Replace("flipbook", "flipbookEnd"), 1f), 0.05f, 1f);
            const float last = 0.9999f;
            ts.frameOverTime = end >= 0.999f
                ? new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, last))
                : new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0f, 0f, 2f * last / end), new Keyframe(end, last, 0f, 0f), new Keyframe(1f, last, 0f, 0f)));
            if (random == "still") ts.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            ts.startFrame = random == "none" ? new ParticleSystem.MinMaxCurve(0f) : new ParticleSystem.MinMaxCurve(0f, last);
        }

        /// "Assets/x.fbx#이름" → 그 파일 안의 메시. 이름이 없으면 첫 메시.
        public static Mesh LoadMesh(string spec, string where)
        {
            var parts = spec.Split('#');
            var all = AssetDatabase.LoadAllAssetsAtPath(parts[0]).OfType<Mesh>().ToList();
            if (all.Count == 0) throw new RecipeError(where, $"'{parts[0]}'에 메시가 없다");
            if (parts.Length < 2) return all[0];
            return all.FirstOrDefault(m => m.name == parts[1])
                ?? throw new RecipeError(where, $"'{parts[0]}'에 '{parts[1]}' 메시가 없다(있는 것: {string.Join(", ", all.Select(m => m.name))})");
        }

        /// 수명 동안 크기: from → to(배수). easeOut이면 처음에 빨리 커진다.
        /// [[수명 0~1, 크기 배]…]를 그대로 지나는 크기 곡선. 점마다 기울기 0이라 점 사이에서 점보다 커지거나 작아지지 않는다.
        public static void SizeKeys(ParticleSystem ps, JToken keys, string where)
        {
            var s = ps.sizeOverLifetime;
            s.enabled = true;
            s.size = KeyCurve(keys, where, "크기");
        }

        /// 수명 동안 속력 배수(velocityOverLifetime.speedModifier). [[0,0.05],[0.55,0.05],[0.6,1],[1,1]] = 멈춰 겨눴다가 찌르기.
        public static void SpeedKeys(ParticleSystem ps, JToken keys, string where)
        {
            var v = ps.velocityOverLifetime;
            v.enabled = true;
            v.speedModifier = KeyCurve(keys, where, "속력 배");
        }

        /// [[수명 0~1, 값]…] → 곡선(가장 큰 값으로 나눠 배수에 싣는다). 점 둘 이상, 수명은 차례로 커진다.
        static ParticleSystem.MinMaxCurve KeyCurve(JToken keys, string where, string what)
        {
            if (!(keys is JArray a) || a.Count < 2) throw new RecipeError(where, $"[[수명, {what}]…] 점이 둘 이상이어야 한다");
            var t = new float[a.Count];
            var v = new float[a.Count];
            for (int i = 0; i < a.Count; i++)
            {
                if (!(a[i] is JArray k) || k.Count != 2) throw new RecipeError($"{where}[{i}]", $"[수명 0~1, {what}] 두 수여야 한다");
                t[i] = RecipeLoader.Num(k[0], $"{where}[{i}][0]", 0f);
                v[i] = RecipeLoader.Num(k[1], $"{where}[{i}][1]", 1f);
                if (t[i] < 0f || t[i] > 1f) throw new RecipeError($"{where}[{i}][0]", "수명은 0~1");
                if (i > 0 && t[i] <= t[i - 1]) throw new RecipeError($"{where}[{i}][0]", "수명이 앞 점보다 커야 한다");
            }
            float peak = Mathf.Max(0.0001f, v.Select(Mathf.Abs).Max());
            var curve = new AnimationCurve(t.Select((ti, i) => new Keyframe(ti, v[i] / peak, 0f, 0f)).ToArray());
            return new ParticleSystem.MinMaxCurve(peak, curve);
        }

        public static void SizeOverLife(ParticleSystem ps, float from, float to, bool easeOut)
        {
            var s = ps.sizeOverLifetime;
            s.enabled = true;
            float peak = Mathf.Max(Mathf.Abs(from), Mathf.Abs(to), 0.0001f);
            float a = from / peak, b = to / peak;
            var curve = easeOut
                ? new AnimationCurve(new Keyframe(0f, a, 0f, 2f * (b - a)), new Keyframe(1f, b, 0f, 0f))
                : AnimationCurve.Linear(0f, a, 1f, b);
            s.size = new ParticleSystem.MinMaxCurve(peak, curve);
        }
    }
}
