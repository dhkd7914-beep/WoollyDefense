using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 부서짐. 아무 메시(닫힌 입체)나 상자를 굽기 때 조각내 두고, 깨질 때 조각마다 입자 하나로 맞은 점에서 날린다.
    /// 겹 자신은 그리지 않는다. 자식 이름: whole(원본, 깨지기 전에만), piece_00….
    /// crystal은 얼음 가시 전용이고 shatter는 판석·기둥·바위·방패 같은 아무 메시나 깬다. 조각끼리는 부딪히지 않는다.
    [VfxLayerKind("shatter")]
    public class ShatterKind : IVfxLayerKind
    {
        const int MaxTris = 20000, MinPieces = 2, MaxPieces = 48;

        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("mesh", "string", null, "메시 파일 경로(FBX·asset, 첫 메시, 닫힌 입체, 삼각형 2만 개까지). 덩어리가 이미 여럿이면 자르지 않고 덩어리마다 조각. 없으면 box"),
            new ParamDoc("box", "vec3", new[] { 1f, 0.25f, 1f }, "mesh가 없을 때 상자 [가로, 높이, 깊이](m, 바닥 가운데 원점). 판석·벽"),
            new ParamDoc("pieces", "number", 12f, "조각 수(2~48). 굽기 때 보로노이로 자른다(씨앗 고정, 찍을 때마다 같다)"),
            new ParamDoc("hit", "vec3", null, "맞은 점(겹 기준 m). 없으면 원본 가운데"),
            new ParamDoc("focus", "number", 0.5f, "0~1. 클수록 맞은 점 가까이 조각이 잘다"),
            new ParamDoc("breakAt", "number", 0f, "깨지는 이펙트 나이(초). 그때까지 원본이 서 있다. 겹 start 이하면 시작에 바로 깨진다. −1이면 신호(breakSignal)를 기다린다"),
            new ParamDoc("breakSignal", "string", "break", "breakAt −1일 때 깨는 신호 이름(대본 signal {at, fx, name})"),
            new ParamDoc("speed", "vec2", new[] { 2f, 5f }, "맞은 점에서 바깥으로 나는 속력 [최소, 최대](m/s). 맞은 점에 가까운 조각일수록 최대 쪽"),
            new ParamDoc("up", "vec2", new[] { 1f, 3f }, "위로 더하는 속력 [최소, 최대](m/s)"),
            new ParamDoc("push", "vec3", null, "모든 조각에 더하는 속도(겹 기준 m/s). 공격 방향으로 밀어 낸다"),
            new ParamDoc("spin", "vec2", new[] { 3f, 9f }, "구르기(rad/s) [최소, 최대]. 날 때만 구르고 바닥에 멎으면 멎는다"),
            new ParamDoc("life", "number", 1.2f, "조각 수명(초). 끝 15%에 작아지며 사라진다"),
            new ParamDoc("gravity", "number", 1f, "조각 중력 배"),
            new ParamDoc("floor", "number", 0.3f, "이펙트 원점 높이 바닥에서 튀는 정도(0~1). 음수면 바닥을 뚫는다"),
        }, space: "world");

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            int count = Mathf.RoundToInt(ParamDoc.F(pr, "pieces"));
            if (count < MinPieces || count > MaxPieces) throw new RecipeError("params.pieces", $"{MinPieces}~{MaxPieces}여야 한다");
            float breakAt = ParamDoc.F(pr, "breakAt");
            string signal = ParamDoc.S(pr, "breakSignal", "break");
            var speed = Range(pr, "speed"); var up = Range(pr, "up"); var spin = Range(pr, "spin");
            float life = Mathf.Max(0.05f, ParamDoc.F(pr, "life")), gravity = ParamDoc.F(pr, "gravity"), floorBounce = ParamDoc.F(pr, "floor");
            var push = Has(pr, "push") ? RecipeLoader.Vec(pr["push"], "params.push") : Vector3.zero;
            float size = Mathf.Max(1e-4f, layer.size);

            // 원본
            Mesh src;
            var meshPath = ParamDoc.S(pr, "mesh", null);
            if (!string.IsNullOrEmpty(meshPath))
            {
                src = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(meshPath).OfType<Mesh>().FirstOrDefault()
                    ?? throw new RecipeError("params.mesh", $"메시를 못 찾았다: {meshPath}");
                long tris = 0;
                for (int s = 0; s < src.subMeshCount; s++) tris += src.GetIndexCount(s) / 3;
                if (tris > MaxTris) throw new RecipeError("params.mesh", $"삼각형 {tris}개: {MaxTris}개까지만 자른다(가벼운 메시를 쓴다)");
            }
            else
            {
                var box = RecipeLoader.Vec(pr["box"], "params.box");
                if (box.x <= 0f || box.y <= 0f || box.z <= 0f) throw new RecipeError("params.box", "세 치수 모두 0보다 커야 한다");
                src = MeshFracture.Box(box);
                src.name = layer.name + "_whole";
                ctx.addPart(src);
            }
            var hit = Has(pr, "hit") ? RecipeLoader.Vec(pr["hit"], "params.hit") : src.bounds.center * size;
            int seed = ctx.seed * 7919 + ctx.index * 131 + 29;
            var parts = MeshFracture.Pieces(src, count, hit / size, Mathf.Clamp01(ParamDoc.F(pr, "focus")), seed);
            if (parts.Count == 0) throw new RecipeError("params.mesh", "조각을 못 만들었다(닫힌 입체여야 한다)");
            if (parts.Count > MaxPieces)
            {
                foreach (var extra in parts) if (extra.mesh != null) UnityEngine.Object.DestroyImmediate(extra.mesh);
                throw new RecipeError("params.mesh", $"덩어리 {parts.Count}개: {MaxPieces}개까지만 날린다");
            }

            var timing = ctx.timing;
            bool onSignal = breakAt < 0f;
            float tb = onSignal ? 0f : Mathf.Max(breakAt, timing.start);

            // 자식 틀: 공통 설정(색·때·씨앗·좌표계)이 든 지금의 입자계를 복사해 둔다. 그 뒤 겹 자신은 그리지 않게 한다.
            var template = Object.Instantiate(ps.gameObject);
            try
            {
                var em = ps.emission; em.SetBursts(new ParticleSystem.Burst[0]);
                ps.GetComponent<ParticleSystemRenderer>().enabled = false;
                var mat = ctx.Material(layer, pr, "lit", null);

                // 깨지기 전 원본: 겹 시작부터 깨질 때까지 제자리에 서 있다.
                if (onSignal || tb > timing.start + 1e-4f)
                {
                    var w = Child(template, ps.transform, "whole", Vector3.zero, seed);
                    var t = timing;
                    if (!onSignal)
                    {
                        float wl = tb - t.start, head = t.appear + t.peak;
                        if (head > wl) { t.appear *= wl / head; t.peak *= wl / head; head = wl; }
                        t.sustain = wl - head; t.fade = 0f; t.sustainFlight = false;
                    }
                    Envelope.Apply(w, t, 0f, ctx.alpha);
                    Render(w, src, mat);
                    if (onSignal)
                    {
                        var wait = w.gameObject.AddComponent<VfxForgeSignal>();
                        wait.until = signal; wait.untilDelay = 0f;
                    }
                }

                var rng = new System.Random(seed + 1);
                float R() => (float)rng.NextDouble();
                float far = parts.Max(p => (p.center * size - hit).magnitude);
                float rest = Mathf.Max(0.25f, Mathf.Abs(gravity) * 9.81f / 30f);
                // 위로 차기는 기준 자리(바닥과 같은 곳)의 위다. 겹을 rot로 눕혀도 옆으로 가지 않는다. push만 겹 기준.
                var upAnchor = ps.transform.parent != null ? ps.transform.parent : ps.transform;
                var upL = ps.transform.InverseTransformDirection(upAnchor.up);
                for (int i = 0; i < parts.Count; i++)
                {
                    var pc = parts[i];
                    pc.mesh.name = $"{layer.name}_piece_{i:00}";
                    ctx.addPart(pc.mesh);
                    var pos = pc.center * size;
                    var away = pos - hit;
                    float dist = away.magnitude;
                    var dir = dist > 1e-5f ? away / dist : Random3(R);
                    float spd = Mathf.Lerp(speed.y, speed.x, far > 1e-5f ? dist / far : 0f);
                    var v = dir * spd + upL * Mathf.Lerp(up.x, up.y, R()) + push;

                    var c = Child(template, ps.transform, $"piece_{i:00}", pos, seed + 2 + i);
                    Envelope.Apply(c, new LayerTiming { start = onSignal ? 0f : tb, appear = 0f, peak = life, sustain = 0f, fade = 0f, sustainLevel = 1f }, 0f, ctx.alpha);
                    var main = c.main;
                    main.startSize = size;
                    main.startSpeed = v.magnitude;
                    main.gravityModifier = gravity;
                    main.startRotation3D = true;
                    main.startRotationX = 0f; main.startRotationY = 0f; main.startRotationZ = 0f;
                    var cem = c.emission;
                    cem.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
                    // 방향: 각 0 원뿔을 속도 쪽으로 돌린다(겹 기준이라 겹 rot을 따라 돈다).
                    var sh = c.shape;
                    sh.enabled = true;
                    sh.shapeType = ParticleSystemShapeType.Cone;
                    sh.angle = 0f;
                    sh.radius = 1e-4f;
                    sh.arc = 360f;
                    sh.position = Vector3.zero;
                    sh.rotation = v.sqrMagnitude > 1e-10f ? Quaternion.LookRotation(v).eulerAngles : Vector3.zero;
                    sh.randomDirectionAmount = 0f;
                    sh.sphericalDirectionAmount = 0f;

                    if (spin.y > 0f)
                    {
                        // 날 때만 구른다: 속력 rest 아래는 0(바닥에 누운 조각이 제자리에서 돌지 않게, BurstKind와 같은 까닭).
                        var rbs = c.rotationBySpeed;
                        rbs.enabled = true;
                        rbs.separateAxes = true;
                        ParticleSystem.MinMaxCurve Axis() => new ParticleSystem.MinMaxCurve(Mathf.Lerp(spin.x, spin.y, R()) * (R() < 0.5f ? -1f : 1f), AnimationCurve.Linear(0f, 0f, 1f, 1f));
                        rbs.x = Axis(); rbs.y = Axis(); rbs.z = Axis();
                        rbs.range = new Vector2(rest, Mathf.Max(rest + 0.5f, v.magnitude));
                    }
                    var sol = c.sizeOverLifetime;
                    sol.enabled = true;
                    sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.85f, 1f), new Keyframe(1f, 0f)));
                    Render(c, pc.mesh, mat);

                    if (floorBounce >= 0f)
                    {
                        var floor = new GameObject("floor").transform;
                        floor.SetParent(c.transform, false);
                        var anchor = ps.transform.parent != null ? ps.transform.parent : ps.transform;
                        floor.SetPositionAndRotation(anchor.position, anchor.rotation);
                        floor.gameObject.AddComponent<VfxForgeFloor>();
                        var col = c.collision;
                        col.enabled = true;
                        col.type = ParticleSystemCollisionType.Planes;
                        col.SetPlane(0, floor);
                        col.bounce = Mathf.Clamp01(floorBounce);
                        col.dampen = 0.5f;
                        col.lifetimeLoss = 0f;
                        // 부딪힘 반지름 = 크기 × 0.5 × radiusScale: 가장 얇은 치수면 누운 조각이 바닥에 닿는다.
                        var bs = pc.mesh.bounds.size;
                        col.radiusScale = Mathf.Max(1e-4f, Mathf.Min(bs.x, Mathf.Min(bs.y, bs.z)));
                    }
                    if (onSignal) c.gameObject.AddComponent<VfxForgeSignal>().on = signal;
                }
            }
            finally { Object.DestroyImmediate(template); }
        }

        static void Render(ParticleSystem ps, Mesh mesh, Material mat)
        {
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.enabled = true;
            r.renderMode = ParticleSystemRenderMode.Mesh;
            // 인스턴싱은 끈다: 인스턴스 자료에 Custom1 흐름이 끼면 URP 파티클 셰이더 구조와 어긋난다(BurstKind와 같음).
            r.enableGPUInstancing = false;
            r.mesh = mesh;
            r.alignment = ParticleSystemRenderSpace.Local;
            KindKit.Streams(r);
            r.sharedMaterial = mat;
        }

        static ParticleSystem Child(GameObject template, Transform parent, string name, Vector3 pos, int seed)
        {
            var go = Object.Instantiate(template, parent, false);
            go.name = name;
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var ps = go.GetComponent<ParticleSystem>();
            ps.randomSeed = (uint)seed;
            return ps;
        }

        static Vector3 Random3(System.Func<float> r)
        {
            for (int k = 0; k < 32; k++)
            {
                var d = new Vector3(r() * 2f - 1f, r() * 2f - 1f, r() * 2f - 1f);
                if (d.sqrMagnitude > 1e-4f && d.sqrMagnitude <= 1f) return d.normalized;
            }
            return Vector3.up;
        }

        static bool Has(JObject pr, string key) => pr[key] != null && pr[key].Type != JTokenType.Null;

        static Vector2 Range(JObject pr, string key)
        {
            if (pr[key] is JArray a && a.Count == 2)
            {
                var v = new Vector2(RecipeLoader.Num(a[0], $"params.{key}[0]", 0f), RecipeLoader.Num(a[1], $"params.{key}[1]", 0f));
                if (v.y < v.x) throw new RecipeError("params." + key, "[최소, 최대] 순서여야 한다");
                return v;
            }
            throw new RecipeError("params." + key, "[최소, 최대] 두 숫자여야 한다");
        }
    }
}
