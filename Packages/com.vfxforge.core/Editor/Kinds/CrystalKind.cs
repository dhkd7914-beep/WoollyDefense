using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 얼음 결정 무리. 결정 하나하나가 자식 입자계(메시 한 자루)라 따로 솟고, 깨질 때 결정마다 조각 입자계가 튄다.
    /// 겹 자신은 그리지 않는다. 자식 이름: crystal_0(본체, 가운데)…, shard_0….
    /// 깨짐: breakAt(이펙트 나이)이면 그때 결정이 사라지고 조각이 튄다(그 전 crack초 동안 셰이더가 금을 키운다).
    /// breakAt −1이면 신호 breakSignal을 기다린다: 신호부터 crack초 동안 금이 자라고 그 뒤 깨진다.
    /// crackSignal까지 지정하면 금과 파쇄를 각기 다른 동작으로 제어한다.
    [VfxLayerKind("crystal")]
    public class CrystalKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("sides", "number", 6f, "단면 면 수(4~7)"),
            new ParamDoc("radius", "number", 0.1f, "본체 반지름(m, 겹 size 배)"),
            new ParamDoc("length", "number", 0.9f, "본체 길이(m). 길이/지름 3.5~5.5가 얼음 가시답다"),
            new ParamDoc("jitter", "number", 0.25f, "단면 꼭짓점 반지름 흔들기(0~0.3)"),
            new ParamDoc("tip", "number", 0.3f, "뾰족한 끝 길이 / 전체(0.15~0.5)"),
            new ParamDoc("bevel", "number", 2f, "꼭지 아래 모서리 깎인 면 수(0~3)"),
            new ParamDoc("blade", "number", 0.25f, "단면을 한쪽으로 눌러 칼날처럼(0 둥근 단면 ~ 0.6)"),
            new ParamDoc("count", "number", 5f, "결정 수(본체 1 + 위성, 1~9)"),
            new ParamDoc("satRadius", "number", 1.5f, "위성이 본체에서 떨어진 거리(본체 반지름 배, 1.35~1.7)"),
            new ParamDoc("satHeight", "vec2", new[] { 0.32f, 0.6f }, "위성 크기(본체 배) [최소, 최대]"),
            new ParamDoc("tilt", "vec2", new[] { 22f, 36f }, "위성이 바깥으로 기우는 각(도) [최소, 최대]. 본체는 최소의 0.25~0.5배"),
            new ParamDoc("spread", "number", 0.15f, "위성 거리 흔들기(± 비)"),
            new ParamDoc("sizeJitter", "number", 0.2f, "결정마다 크기 흔들기(± 비). 같은 크기가 한꺼번에 나오면 기계적이다"),
            new ParamDoc("hueJitter", "number", 0.03f, "결정마다 색조 흔들기(±, 0~0.1)"),
            new ParamDoc("rise", "number", 0.12f, "솟는 시간(초). 타격 가시 0.08~0.15, 큰 기둥 0.25~0.3"),
            new ParamDoc("riseCurve", "number", 3.2f, "솟기 곡선 1−(1−x)^이 값(클수록 처음에 빠르다)"),
            new ParamDoc("overshoot", "number", 1.06f, "솟을 때 살짝 넘치는 높이 배(1~1.1). 0.08초 뒤 제 크기"),
            new ParamDoc("wave", "number", 0.2f, "파동: 가운데에서 1 m 멀어질 때마다 늦게 솟는 초(0이면 동시)"),
            new ParamDoc("breakAt", "number", -1f, "깨지는 이펙트 나이(초). −1이면 신호(breakSignal)를 기다린다"),
            new ParamDoc("breakSignal", "string", "break", "breakAt −1일 때 깨는 신호 이름(대본 signal {at, fx, name})"),
            new ParamDoc("crackSignal", "string", "", "별도 신호로 금을 키우고 breakSignal이 들어오는 순간 파쇄한다"),
            new ParamDoc("crack", "number", 0.35f, "깨지기 전 금이 자라는 초. 신호면 신호부터 이만큼 뒤에 깨진다(0.3~0.5)"),
            new ParamDoc("shards", "vec2", new[] { 4f, 6f }, "결정마다 조각 수 [최소, 최대]"),
            new ParamDoc("shardSpeed", "vec2", new[] { 2f, 4f }, "조각이 결정 면에서 바깥으로 튀는 속력(m/s)"),
            new ParamDoc("shardUp", "vec2", new[] { 1.6f, 3.4f }, "조각 위로 속력(m/s)"),
            new ParamDoc("spin", "vec2", new[] { 3f, 9f }, "조각 회전(rad/s)"),
            new ParamDoc("shardLife", "number", 0.8f, "조각 수명(초)"),
            new ParamDoc("gravity", "number", 1f, "조각 중력 배"),
            new ParamDoc("floor", "number", 0.25f, "조각이 이펙트 원점 높이 바닥에서 튀는 정도(0~1). 음수면 바닥을 뚫는다"),
        }.Concat(MaterialFactory.IceDocs));

        public IReadOnlyList<ParamDoc> Params => Docs;

        static readonly List<ParticleSystemVertexStream> Streams = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Custom1XY,
            ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.InvStartLifetime,
        };

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            int sides = Mathf.Clamp(Mathf.RoundToInt(ParamDoc.F(pr, "sides")), 3, 12);
            int count = Mathf.Clamp(Mathf.RoundToInt(ParamDoc.F(pr, "count")), 1, 12);
            float radius = Mathf.Max(0.005f, ParamDoc.F(pr, "radius")), length = Mathf.Max(radius * 2f, ParamDoc.F(pr, "length"));
            float rise = Mathf.Max(0.01f, ParamDoc.F(pr, "rise")), crack = Mathf.Max(0f, ParamDoc.F(pr, "crack"));
            float breakAt = ParamDoc.F(pr, "breakAt");
            var tilt = Range(pr, "tilt"); var satH = Range(pr, "satHeight"); var shards = Range(pr, "shards");
            var speed = Range(pr, "shardSpeed"); var up = Range(pr, "shardUp"); var spin = Range(pr, "spin");
            string signal = ParamDoc.S(pr, "breakSignal", "break");
            string score = ParamDoc.S(pr, "crackSignal", "");
            bool split = !string.IsNullOrEmpty(score);
            if (split && (breakAt >= 0f || score == signal || string.IsNullOrWhiteSpace(score) || string.IsNullOrWhiteSpace(signal)))
                throw new RecipeError("params.crackSignal", "breakAt을 −1로 두고 금과 파쇄에 서로 다른 신호 이름을 쓴다");
            var timing = ctx.timing;
            if (breakAt >= 0f && breakAt <= timing.start + 0.01f)
                throw new RecipeError("params.breakAt", $"겹 start({timing.start:0.###})보다 뒤여야 한다(−1이면 신호)");

            var crystalMat = Ice(layer, pr, ctx, "crystal", breakAt >= 0f ? crack : 0f, 0f);
            var shardMat = Ice(layer, pr, ctx, "shard", 0f, 0.035f);

            // 자식 틀: 공통 설정(색·때·씨앗·좌표계)이 든 지금의 입자계를 복사해 둔다. 그 뒤 겹 자신은 그리지 않게 한다.
            var template = Object.Instantiate(ps.gameObject);
            try
            {
                var em = ps.emission; em.SetBursts(new ParticleSystem.Burst[0]);
                ps.GetComponent<ParticleSystemRenderer>().enabled = false;

                var rng = new System.Random(ctx.seed * 7919 + ctx.index * 131 + 17);
                float R() => (float)rng.NextDouble();
                float Between(Vector2 r) => Mathf.Lerp(r.x, r.y, R());
                float sizeJ = Mathf.Clamp01(ParamDoc.F(pr, "sizeJitter")), hueJ = Mathf.Clamp(ParamDoc.F(pr, "hueJitter"), 0f, 0.2f);
                float a0 = R() * Mathf.PI * 2f, step = Mathf.PI * 2f / Mathf.Max(1, count - 1);
                float floorBounce = ParamDoc.F(pr, "floor");
                for (int i = 0; i < count; i++)
                {
                    // 자리·기울기·크기: 본체는 가운데에서 조금 기울고, 위성은 둘레에서 바깥으로 더 기운다
                    Vector3 pos, outward;
                    float lean, scale;
                    if (i == 0) { pos = Vector3.zero; float az = R() * Mathf.PI * 2f; outward = new Vector3(Mathf.Cos(az), 0f, Mathf.Sin(az)); lean = tilt.x * Mathf.Lerp(0.25f, 0.5f, R()); scale = 1f; }
                    else
                    {
                        float az = a0 + (i - 1) * step + (R() - 0.5f) * 0.5f * step;
                        outward = new Vector3(Mathf.Cos(az), 0f, Mathf.Sin(az));
                        float dist = radius * ParamDoc.F(pr, "satRadius") * (1f + (R() * 2f - 1f) * ParamDoc.F(pr, "spread"));
                        pos = outward * dist;
                        lean = Between(tilt); scale = Between(satH);
                    }
                    scale *= 1f + (R() * 2f - 1f) * sizeJ;
                    float rad = lean * Mathf.Deg2Rad;
                    var rot = Quaternion.FromToRotation(Vector3.up, Vector3.up * Mathf.Cos(rad) + outward * Mathf.Sin(rad)) * Quaternion.Euler(0f, R() * 360f, 0f);
                    float s = layer.size * scale;
                    float delay = ParamDoc.F(pr, "wave") * pos.magnitude;
                    var tint = Color.HSVToRGB(Mathf.Repeat(0.55f + (R() * 2f - 1f) * hueJ, 1f), Mathf.Abs(R() * 2f - 1f) * hueJ * 4f, 1f);
                    int seed = ctx.seed * 1000 + ctx.index * 37 + i;

                    var mesh = CrystalMesh.Build(sides, radius, length, ParamDoc.F(pr, "jitter"), ParamDoc.F(pr, "tip"),
                        Mathf.RoundToInt(ParamDoc.F(pr, "bevel")), ParamDoc.F(pr, "blade"), seed);
                    mesh.name = $"{layer.name}_crystal_{i}";
                    ctx.addPart(mesh);

                    // 결정 한 자루
                    var c = Child(template, ps.transform, "crystal_" + i, pos * layer.size, rot, seed);
                    var t = timing; t.start = timing.start + delay;
                    if (breakAt >= 0f)
                    {
                        float life = Mathf.Max(0.05f, breakAt - t.start);
                        float head = t.appear + t.peak;
                        if (head > life) { t.appear *= life / head; t.peak *= life / head; head = life; }
                        t.sustain = life - head; t.fade = 0f; t.sustainFlight = false;
                    }
                    Envelope.Apply(c, t, 0f, ctx.alpha);
                    var main = c.main;
                    main.startSize3D = true;
                    main.startSizeX = s; main.startSizeY = s; main.startSizeZ = s;
                    var sc = main.startColor.color; main.startColor = new Color(tint.r, tint.g, tint.b, sc.a);
                    float lifeNow = Mathf.Max(0.001f, t.Life(0f));
                    Rise(c, rise / lifeNow, 0.08f / lifeNow, ParamDoc.F(pr, "riseCurve"), Mathf.Max(1f, ParamDoc.F(pr, "overshoot")));
                    var r = c.GetComponent<ParticleSystemRenderer>();
                    r.enabled = true;
                    r.renderMode = ParticleSystemRenderMode.Mesh;
                    r.mesh = mesh;
                    r.alignment = ParticleSystemRenderSpace.Local;
                    r.SetActiveVertexStreams(Streams);
                    r.sharedMaterial = crystalMat;
                    if (breakAt < 0f)
                    {
                        var wait = c.gameObject.AddComponent<VfxForgeSignal>();
                        wait.until = signal; wait.untilDelay = crack; wait.crackOn = score;
                    }

                    // 조각: 결정을 비스듬히 자른 덩이들이 결정 면에서 튄다
                    var pieces = CrystalMesh.Shards(mesh, Mathf.Max(1, Mathf.RoundToInt(shards.y)), seed + 1);
                    foreach (var pc in pieces) { pc.name = $"{layer.name}_{pc.name}_{i}"; ctx.addPart(pc); }
                    var sh = Child(template, ps.transform, "shard_" + i, pos * layer.size, rot, seed + 1);
                    float shardLife = Mathf.Max(0.1f, ParamDoc.F(pr, "shardLife"));
                    Envelope.Apply(sh, new LayerTiming { start = breakAt >= 0f ? breakAt : split ? 0f : crack, appear = 0f, peak = 0.05f, sustain = shardLife * 0.5f, fade = shardLife * 0.45f, sustainLevel = 1f }, 0f, ctx.alpha);
                    var sm = sh.main;
                    sm.startSize = s;
                    sm.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
                    sm.gravityModifier = ParamDoc.F(pr, "gravity");
                    sm.startRotation3D = true;
                    sm.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    sm.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    sm.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    var ssc = sm.startColor.color; sm.startColor = new Color(tint.r, tint.g, tint.b, ssc.a);
                    var sem = sh.emission;
                    sem.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.RoundToInt(shards.x), (short)Mathf.RoundToInt(shards.y)) });
                    var shape = sh.shape;
                    shape.enabled = true;
                    shape.shapeType = ParticleSystemShapeType.Mesh;
                    shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
                    shape.mesh = mesh;
                    shape.scale = Vector3.one * s;
                    shape.randomDirectionAmount = 0.2f;
                    var vol = sh.velocityOverLifetime;
                    vol.enabled = true;
                    vol.space = ParticleSystemSimulationSpace.World;
                    vol.x = new ParticleSystem.MinMaxCurve(0f, 0f);
                    vol.y = new ParticleSystem.MinMaxCurve(up.x, up.y);
                    vol.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                    var rol = sh.rotationOverLifetime;
                    rol.enabled = true;
                    rol.separateAxes = true;
                    rol.x = new ParticleSystem.MinMaxCurve(spin.x, spin.y);
                    rol.y = new ParticleSystem.MinMaxCurve(-spin.y, -spin.x);
                    rol.z = new ParticleSystem.MinMaxCurve(spin.x, spin.y);
                    var sol = sh.sizeOverLifetime; sol.enabled = false;
                    var sr = sh.GetComponent<ParticleSystemRenderer>();
                    sr.enabled = true;
                    sr.renderMode = ParticleSystemRenderMode.Mesh;
                    sr.SetMeshes(pieces);
                    sr.meshDistribution = ParticleSystemMeshDistribution.UniformRandom;
                    sr.alignment = ParticleSystemRenderSpace.Local;
                    sr.SetActiveVertexStreams(Streams);
                    sr.sharedMaterial = shardMat;
                    if (floorBounce >= 0f)
                    {
                        var floor = new GameObject("floor").transform;
                        floor.SetParent(sh.transform, false);
                        var anchor = ps.transform.parent != null ? ps.transform.parent : ps.transform;
                        floor.SetPositionAndRotation(anchor.position, anchor.rotation);
                        floor.gameObject.AddComponent<VfxForgeFloor>();
                        var col = sh.collision;
                        col.enabled = true;
                        col.type = ParticleSystemCollisionType.Planes;
                        col.SetPlane(0, floor);
                        col.bounce = Mathf.Clamp01(floorBounce);
                        col.dampen = 0.5f;
                        col.lifetimeLoss = 0f;
                        col.radiusScale = Mathf.Max(1e-4f, pieces.Average(m => Mathf.Min(m.bounds.size.x, Mathf.Min(m.bounds.size.y, m.bounds.size.z))) * 0.5f);
                    }
                    if (breakAt < 0f) sh.gameObject.AddComponent<VfxForgeSignal>().on = signal;
                }
            }
            finally { Object.DestroyImmediate(template); }
        }

        static ParticleSystem Child(GameObject template, Transform parent, string name, Vector3 pos, Quaternion rot, int seed)
        {
            var go = Object.Instantiate(template, parent, false);
            go.name = name;
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = Vector3.one;
            var ps = go.GetComponent<ParticleSystem>();
            ps.randomSeed = (uint)seed;
            return ps;
        }

        /// 높이(y)는 0 → 넘침 → 1, 굵기(x, z)는 0.55 → 조금 넘침 → 1. 수명 비 riseFrac 동안 1−(1−u)^p, 그 뒤 settleFrac 동안 제 크기로.
        static void Rise(ParticleSystem ps, float riseFrac, float settleFrac, float p, float over)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.separateAxes = true;
            var xz = Curve(riseFrac, settleFrac, p, 1f + (over - 1f) * 0.5f, 0.55f);
            sol.x = xz; sol.z = xz;
            sol.y = Curve(riseFrac, settleFrac, p, over, 0f);
        }

        static ParticleSystem.MinMaxCurve Curve(float rf, float sf, float p, float over, float from)
        {
            rf = Mathf.Clamp(rf, 0.001f, 0.999f);
            p = Mathf.Max(1f, p);
            float peak = Mathf.Max(over, 1f);
            var keys = new List<Keyframe>();
            const int n = 8;
            for (int k = 0; k <= n; k++)
            {
                float u = k / (float)n;
                float v = from + (over - from) * (1f - Mathf.Pow(1f - u, p));
                float slope = k == n ? 0f : (over - from) * p * Mathf.Pow(1f - u, p - 1f) / rf;
                keys.Add(new Keyframe(u * rf, v / peak, slope / peak, slope / peak));
            }
            float settle = Mathf.Min(rf + Mathf.Max(0.001f, sf), 0.9995f);
            if (settle > rf + 1e-4f) keys.Add(new Keyframe(settle, 1f / peak, 0f, 0f));
            if (keys[keys.Count - 1].time < 1f - 1e-4f) keys.Add(new Keyframe(1f, 1f / peak, 0f, 0f));
            return new ParticleSystem.MinMaxCurve(peak, new AnimationCurve(keys.ToArray()));
        }

        static Material Ice(LayerSpec layer, JObject pr, BuildContext ctx, string what, float crackTime, float flash)
        {
            if (layer.material != null && layer.material != "ice" && !ctx.profile.materials.ContainsKey(layer.material))
                throw new RecipeError("material", $"crystal 겹은 ice 재질(또는 설정의 얼음 재질 프리셋)만 받는다('{layer.material}')");
            var m = MaterialFactory.Create(layer.material ?? "ice", ctx.profile);
            m.name = $"{layer.name}_{what}_ice";
            MaterialFactory.ApplyIce(m, pr, false, 0.02f);
            m.SetFloat("_CrackTime", crackTime);
            if (flash > 0f && pr["iceFlash"] == null) m.SetFloat("_Flash", flash);
            float intensity = ParamDoc.F(pr, "intensity");
            if (!Mathf.Approximately(intensity, 1f)) m.SetColor("_Body", m.GetColor("_Body") * intensity);
            ctx.addPart(m);
            return m;
        }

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
