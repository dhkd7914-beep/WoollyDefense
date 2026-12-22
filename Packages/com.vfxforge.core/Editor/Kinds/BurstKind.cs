using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 튀는 조각. start에 count개를 원뿔(+Z 축)로 한 번에 뿌린다(over면 나눠서, from "swing"이면 베기 띠 위에서). 입자 수명은 time 대신 life.
    [VfxLayerKind("burst")]
    public class BurstKind : IVfxLayerKind
    {
        /// 메시 파편이 이보다 느리면(m/s) 바닥에 멎은 것으로 보고 돌리지 않는다.
        /// 누운 돌도 한 장마다 중력만큼 빨라졌다가 바닥에 막히므로, 초당 30장일 때 한 장의 중력 속력보다 크게 잡는다.
        static float RestSpeed(float gravity) => Mathf.Max(0.25f, Mathf.Abs(gravity) * 9.81f / 30f);

        static readonly string[] Shapes = { "cone", "circle", "hemisphere", "sphere" };

        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("count", "number", 12f, "조각 수"),
            new ParamDoc("speed", "number", 6f, "처음 속도(m/s)"),
            new ParamDoc("speedJitter", "number", 0.3f, "속도 흔들림(비율, 0.3이면 ±30%)"),
            new ParamDoc("sizeJitter", "number", 0.3f, "크기 흔들림(비율)"),
            new ParamDoc("spread", "number", 40f, "원뿔 반각(도). 겹 rot으로 방향을 돌린다"),
            new ParamDoc("gravity", "number", 1f, "중력 배수"),
            new ParamDoc("life", "number", 0.3f, "조각 하나의 수명(초). time의 알파 모양은 이 수명에 맞춰 줄어든다"),
            new ParamDoc("stretch", "number", 0f, "0보다 크면 속도 방향으로 늘인다(속도×이 값 m)"),
            new ParamDoc("randomRot", "bool", false, "조각마다 화면 안에서 무작위로 돌려 세운다(연기 뭉치가 복제처럼 안 보이게)"),
            new ParamDoc("grow", "vec2", null, "[처음, 끝] 수명 동안 크기 배수. 연기가 퍼지며 커질 때(예: [0.6, 2.2]). 없으면 그대로"),
            new ParamDoc("drag", "number", 0f, "공기 저항(1/초). 크면 빨리 멎는다(불티·먼지가 확 퍼졌다 멈춤). 0이면 끔"),
            new ParamDoc("radius", "number", 0f, "0보다 크면 이 반지름(m) 구의 겉껍질에서 뿌린다(spread 무시, 방향은 바깥). speed가 음수면 가운데로 빨려 든다(기 모으기)"),
            new ParamDoc("shape", "string", null, "뿌리는 모양. cone(기본: +Z로 spread만큼) | circle(겹의 XY 판에서 바깥으로 고르게. 땅에 눕히려면 rot [-90,0,0]) | hemisphere(+Z 쪽 반구. 위로만 튀게 하려면 rot [-90,0,0]) | sphere(온 방향). circle·hemisphere·sphere는 radius가 둘레 반지름이다"),
            new ParamDoc("arc", "number", 360f, "shape이 뿌리는 둘레 각(도). 90이면 부채꼴 한 쪽만"),
            new ParamDoc("arcStart", "number", 0f, "둘레가 시작하는 각(도, +X에서 시계 반대 방향)"),
            new ParamDoc("even", "bool", false, "조각을 둘레에 같은 간격으로 놓는다(방사 가시·칼날 고리). false면 무작위. shape circle·cone에서"),
            new ParamDoc("lifeJitter", "number", 0f, "수명 흩기(0~1). 0.4면 조각마다 life의 60~100%를 산다. 연기·불티 끝이 한꺼번에 꺼지지 않게"),
            new ParamDoc("startRot", "number", 0f, "조각의 처음 각(도, 시계 반대 방향). randomRot이면 무작위가 먼저"),
            new ParamDoc("spin", "number", 0f, "조각이 화면에서 도는 빠르기(도/초). [-60, 60]이면 조각마다 그 사이 값(연기 뭉치가 제각각 돈다). 늘인 조각(stretch·align)과 mesh는 스스로 방향을 잡아 쓰지 않는다"),
            new ParamDoc("spinTo", "number", null, "수명 끝의 도는 빠르기(도/초). spin이 수 하나일 때"),
            new ParamDoc("from", "string", null, "\"swing\"이면 베기 칼 길 띠(band 구간) 위에서 뿌린다. over와 함께 쓰면 꼬리(먼저 지나간 칼 길)부터 머리 쪽으로 차례로 나온다: 띠가 부스러지며 흩어지는 가루. 겹 pos·rot은 0으로"),
            new ParamDoc("band", "vec2", new[] { 0.4f, 1f }, "from \"swing\"일 때 칼자루(0)~칼끝(1) 중 가루가 나올 구간 [안, 바깥]"),
            new ParamDoc("over", "number", 0f, "0보다 크면 count개를 이 초 동안 나눠 뿌린다(0이면 start에 한 번에)"),
            new ParamDoc("turbulence", "number", 0f, "0보다 크면 소용돌이 노이즈로 흔든다(m/s). 가루·연기가 곧게 날지 않고 말려 흩어진다"),
            new ParamDoc("turbScale", "number", 0.6667f, "소용돌이 크기(m). 작으면 잘게 떨고 크면 크게 휜다"),
            new ParamDoc("turbOctaves", "number", 2f, "1~4. 큰 흐름 위에 얹는 잔떨림 단계"),
            new ParamDoc("turbScroll", "number", 0.6f, "소용돌이가 흐르는 빠르기"),
            new ParamDoc("speedKeys", "keys", null, "[[수명 0~1, 속력 배]…] 수명 동안 속력 곡선. [[0,0.05],[0.55,0.05],[0.6,1],[1,1]]이면 떠서 겨눴다가 한꺼번에 찌른다"),
            new ParamDoc("align", "string", "none", "\"velocity\"면 조각을 나는 방향으로 세워 aspect 비율로 늘인다(칼날·창끝). 속력이 작아도 길이가 줄지 않는다. 그림은 앞(나는 쪽)이 왼쪽(U 0)이어야 한다(T_Blade_*는 그렇게 그렸다)"),
            new ParamDoc("aspect", "number", 3f, "align \"velocity\"일 때 길이 ÷ 폭"),
            new ParamDoc("spawnOffset", "vec3", null, "뿌리는 모양의 자리(겹 기준 m). radial과 함께 쓰면 '주인공 둘레에서 나와 적(겹 원점)에게 꽂힘'"),
            new ParamDoc("radial", "number", 0f, "겹 원점 기준 방사 속도(m/s). 음수면 원점으로 모인다"),
            new ParamDoc("floor", "number", null, "주면 이펙트 원점 높이의 바닥에 부딪혀 튄다(되튀는 정도 0~1, 0.3이면 낮게 통통). 돌조각·파편이 땅에 떨어져 흩어져 남게. 없으면 바닥을 뚫는다"),
            new ParamDoc("mesh", "string", null, "메시 파일 경로(FBX·asset, 첫 메시). 주면 조각이 그 입체(돌·파편)가 되어 빛을 받고, 날 때만 구르고, 수명 끝에 작아지며 사라진다. 재질 기본은 \"lit\"(불투명), 겹 texture로 돌 그림을 입힌다"),
            new ParamDoc("trail", "number", 0f, "0보다 크면 지나간 자리에 꼬리 선을 남긴다(조각 수명 대비 길이, 0.5면 수명의 절반). 중력과 함께 쓰면 휘는 불티 선"),
        }, space: "world");

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            float life = Mathf.Max(0.01f, ParamDoc.F(pr, "life")), speed = ParamDoc.F(pr, "speed");
            float sj = Mathf.Clamp01(ParamDoc.F(pr, "speedJitter")), zj = Mathf.Clamp01(ParamDoc.F(pr, "sizeJitter"));
            var main = ps.main;
            float lj = ParamDoc.F(pr, "lifeJitter");
            if (lj < 0f || lj >= 1f) throw new RecipeError("params.lifeJitter", "0 이상 1 미만이어야 한다");
            main.startLifetime = lj > 0f ? new ParticleSystem.MinMaxCurve(life * (1f - lj), life) : new ParticleSystem.MinMaxCurve(life);
            main.duration = Mathf.Max(0.05f, life);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * (1f - sj), speed * (1f + sj));
            main.startSize = new ParticleSystem.MinMaxCurve(layer.size * (1f - zj), layer.size * (1f + zj));
            main.gravityModifier = ParamDoc.F(pr, "gravity");
            var em = ps.emission;
            int count = Mathf.Clamp((int)ParamDoc.F(pr, "count"), 1, 500);
            float over = ParamDoc.F(pr, "over");
            if (over > 0f)
            {
                em.SetBursts(new ParticleSystem.Burst[0]);
                em.rateOverTime = count / over;
                main.duration = over;
            }
            else em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var sh = ps.shape;
            sh.enabled = true;
            float shell = ParamDoc.F(pr, "radius");
            var from = ParamDoc.S(pr, "from", null);
            var shape = KindKit.Given(pr, "shape") ? ParamDoc.S(pr, "shape", null) : null;
            if (shape != null && System.Array.IndexOf(Shapes, shape) < 0) throw new RecipeError("params.shape", $"'{shape}'은 모르는 모양({string.Join(", ", Shapes)})");
            if (shape != null && from != null) throw new RecipeError("params.shape", "from \"swing\"이면 칼 길에서 뿌리니 shape을 쓰지 않는다");
            float arc = ParamDoc.F(pr, "arc");
            if (arc <= 0f || arc > 360f) throw new RecipeError("params.arc", "0 초과 360 이하여야 한다");
            if (from == "swing")
            {
                // 굽기·미리보기는 band 구간 절차 호(160도). 동작 베기로 띄우면 그 베기의 띠 메시로 바뀐다(VfxMotionLaunch).
                var band = ArcKind.Band(pr["band"]);
                var mesh = ArcMesh.Build((band.x + band.y) * 0.5f, 160f, band.y - band.x, 24, 0f);
                mesh.name = layer.name + "_shed";
                ctx.addPart(mesh);
                sh.shapeType = ParticleSystemShapeType.Mesh;
                sh.meshShapeType = ParticleSystemMeshShapeType.Edge;
                sh.mesh = mesh;
                // 띠 메시는 꼬리(u 0)부터 머리(u 1) 차례로 정점·삼각형이 놓였다: 차례 돌기(Loop)로 over 동안 한 바퀴.
                sh.meshSpawnMode = ParticleSystemShapeMultiModeValue.Loop;
                sh.meshSpawnSpeed = over > 0f ? 1f / over : 0f;
                sh.randomPositionAmount = 0.02f;
                ctx.shedBand = band;
            }
            else if (from != null) throw new RecipeError("params.from", $"'{from}'은 모른다(\"swing\"만)");
            else if (shape == "circle" || shape == "hemisphere" || shape == "sphere")
            {
                sh.shapeType = shape == "circle" ? ParticleSystemShapeType.Circle : shape == "hemisphere" ? ParticleSystemShapeType.Hemisphere : ParticleSystemShapeType.Sphere;
                sh.radius = Mathf.Max(0.01f, shell);
                sh.radiusThickness = 0f;
            }
            else if (shape == null && shell > 0f)
            {
                sh.shapeType = ParticleSystemShapeType.Sphere;
                sh.radius = shell;
                sh.radiusThickness = 0f;
            }
            else
            {
                sh.shapeType = ParticleSystemShapeType.Cone;
                sh.angle = Mathf.Clamp(ParamDoc.F(pr, "spread"), 0f, 90f);
                sh.radius = 0.01f;
            }
            sh.arc = arc;
            float arcStart = ParamDoc.F(pr, "arcStart");
            if (arcStart != 0f) sh.rotation = new Vector3(0f, 0f, arcStart);
            if (ParamDoc.B(pr, "even"))
            {
                if (from != null || shape != "circle" && sh.shapeType != ParticleSystemShapeType.Cone) throw new RecipeError("params.even", "shape circle이나 cone에서만 쓴다");
                sh.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
                if (over > 0f) throw new RecipeError("params.even", "over로 나눠 뿌리면 같은 간격으로 놓지 못한다. over를 0으로");
            }
            if (pr["spawnOffset"] != null && pr["spawnOffset"].Type != JTokenType.Null) sh.position = RecipeLoader.Vec(pr["spawnOffset"], "params.spawnOffset");

            float radial = ParamDoc.F(pr, "radial");
            if (Mathf.Abs(radial) > 1e-5f)
            {
                var vol = ps.velocityOverLifetime;
                vol.enabled = true;
                vol.space = ParticleSystemSimulationSpace.Local;
                vol.x = vol.y = vol.z = new ParticleSystem.MinMaxCurve(0f);
                vol.radial = radial;
            }
            if (pr["speedKeys"] != null && pr["speedKeys"].Type != JTokenType.Null) KindKit.SpeedKeys(ps, pr["speedKeys"], "params.speedKeys");

            var r = ps.GetComponent<ParticleSystemRenderer>();
            var meshPath = ParamDoc.S(pr, "mesh", null);
            Mesh rock = null;
            List<Mesh> rockPieces = null;
            if (!string.IsNullOrEmpty(meshPath))
                rock = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(meshPath).OfType<Mesh>().FirstOrDefault()
                    ?? throw new RecipeError("params.mesh", $"메시를 못 찾았다: {meshPath}");
            float stretch = ParamDoc.F(pr, "stretch");
            var align = ParamDoc.S(pr, "align", "none");
            if (align != "none" && align != "velocity") throw new RecipeError("params.align", $"'{align}'은 모른다(\"none\" 또는 \"velocity\")");
            if (align == "velocity")
            {
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0f;
                r.lengthScale = Mathf.Max(0.1f, ParamDoc.F(pr, "aspect"));
            }
            else if (stretch > 0f)
            {
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = stretch;
                r.lengthScale = 1f;
            }
            else r.renderMode = ParticleSystemRenderMode.Billboard;
            if (rock != null)
            {
                r.renderMode = ParticleSystemRenderMode.Mesh;
                // 인스턴싱은 끈다: 인스턴스 자료에 Custom1 흐름이 끼면 URP 파티클 셰이더 구조와 어긋나 색이 원색으로 깨진다.
                r.enableGPUInstancing = false;
                // 돌 여러 개가 한 메시면 떼어서 파편마다 하나씩 무작위로(대형째 날면 붙어 매달린 듯 보인다).
                var pieces = MeshIslands.Split(rock);
                if (pieces.Count > 1)
                {
                    foreach (var m in pieces) { m.name = layer.name + "_" + m.name; ctx.addPart(m); }
                    r.SetMeshes(pieces.ToArray());
                    r.meshDistribution = ParticleSystemMeshDistribution.UniformRandom;
                    rockPieces = pieces;
                }
                else r.mesh = rock;
                r.alignment = ParticleSystemRenderSpace.Local;
                main.startRotation3D = true;
                var full = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
                main.startRotationX = full; main.startRotationY = full; main.startRotationZ = full;
                // 날 때만 구른다: 속력 0이면 0, 처음 속력이면 초당 ±2바퀴. 바닥에 멎으면 돌도 멎는다.
                // 곡선이 속력 0에서도 ±1이면 멎은 돌이 제자리에서 초당 400~650도로 계속 돈다(번개 2판).
                // 바닥에 누운 돌도 속력이 0이 아니다(중력에 끌렸다 막힘). RestSpeed 아래는 0으로 본다.
                var rbs = ps.rotationBySpeed;
                rbs.enabled = true;
                rbs.separateAxes = true;
                var spin = new ParticleSystem.MinMaxCurve(4f * Mathf.PI, AnimationCurve.Linear(0f, 0f, 1f, -1f), AnimationCurve.Linear(0f, 0f, 1f, 1f));
                rbs.x = spin; rbs.y = spin; rbs.z = spin;
                float rest = RestSpeed(main.gravityModifier.constant);
                rbs.range = new Vector2(rest, Mathf.Max(rest + 0.5f, speed));
            }
            bool turns = ParamDoc.F(pr, "startRot") != 0f || pr["spin"] is JArray || ParamDoc.F(pr, "spin") != 0f || KindKit.Given(pr, "spinTo");
            if (turns && r.renderMode != ParticleSystemRenderMode.Billboard)
                throw new RecipeError("params.spin", "startRot·spin·spinTo는 카메라를 보는 조각에만 쓴다(stretch·align \"velocity\"는 나는 방향을 따르고, mesh는 날 때 저절로 구른다)");
            if (turns) KindKit.Spin(ps, pr, range: true);
            if (rock == null && ParamDoc.B(pr, "randomRot")) main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
            KindKit.Streams(r);
            r.sharedMaterial = rock != null
                ? ctx.Material(layer, pr, "lit", null)
                : ctx.Material(layer, pr, "add", new JObject { ["gen"] = stretch > 0f || align == "velocity" ? "spark" : "dot" });

            var grow = pr["grow"];
            if (grow != null && grow.Type != JTokenType.Null)
            {
                if (!(grow is JArray g) || g.Count != 2) throw new RecipeError("params.grow", "[처음, 끝] 두 수여야 한다");
                KindKit.SizeOverLife(ps, RecipeLoader.Num(g[0], "params.grow[0]", 1f), RecipeLoader.Num(g[1], "params.grow[1]", 1f), true);
            }
            else if (rock != null)
            {
                // 불투명 돌은 흐려지지 않으니 수명 끝 15%에 작아지며 사라진다.
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.85f, 1f), new Keyframe(1f, 0f)));
            }

            float drag = ParamDoc.F(pr, "drag");
            if (drag > 0f)
            {
                var lv = ps.limitVelocityOverLifetime;
                lv.enabled = true;
                lv.limit = 100000f;
                lv.dampen = 0f;
                lv.drag = drag;
                lv.multiplyDragByParticleSize = false;
                lv.multiplyDragByParticleVelocity = false;
            }

            float turb = ParamDoc.F(pr, "turbulence");
            if (turb > 0f)
            {
                float turbScale = ParamDoc.F(pr, "turbScale");
                if (turbScale <= 0f) throw new RecipeError("params.turbScale", "0보다 커야 한다(m)");
                float octaves = ParamDoc.F(pr, "turbOctaves");
                if (octaves < 1f || octaves > 4f) throw new RecipeError("params.turbOctaves", "1~4여야 한다");
                var nz = ps.noise;
                nz.enabled = true;
                nz.strength = turb;
                // 기본 0.6667 m는 예전 고정 주파수 1.5와 같다(옛 조립표는 그대로 나온다).
                nz.frequency = Mathf.Abs(turbScale - 0.6667f) < 1e-4f ? 1.5f : 1f / turbScale;
                nz.scrollSpeed = ParamDoc.F(pr, "turbScroll");
                nz.damping = true;
                nz.octaveCount = Mathf.RoundToInt(octaves);
                nz.quality = ParticleSystemNoiseQuality.Medium;
            }

            var floorTok = pr["floor"];
            if (floorTok != null && floorTok.Type != JTokenType.Null)
            {
                // 바닥 판: 겹(pos·rot이 있어도)이 아니라 이펙트 원점(앵커 묶음) 높이·방향에 둔다. 판의 위쪽(Y)이 법선.
                var floor = new GameObject(layer.name + "_floor").transform;
                floor.SetParent(ps.transform, false);
                var anchor = ps.transform.parent != null ? ps.transform.parent : ps.transform;
                floor.SetPositionAndRotation(anchor.position, anchor.rotation);
                floor.gameObject.AddComponent<VfxForgeFloor>();   // 띄울 때 플레이어가 세계 바닥으로 내린다
                var col = ps.collision;
                col.enabled = true;
                col.type = ParticleSystemCollisionType.Planes;
                col.SetPlane(0, floor);
                col.bounce = Mathf.Clamp01(RecipeLoader.Num(floorTok, "params.floor", 0.3f));
                col.dampen = 0.5f;
                col.lifetimeLoss = 0f;
                // 부딪힘 반지름 = 크기 × 0.5 × radiusScale. 그림판은 1×1 판이라 0.4. 메시는 크기가 배수일 뿐이라
                // 메시 실제 치수로 바꾼다: 가장 얇은 쪽의 반이면 누운 돌이 바닥에 닿는다(1cm 메시×18이 공중 5m에 걸리던 일).
                if (rock != null)
                {
                    // 떼어 낸 돌이 여럿이면 각 돌의 가장 얇은 쪽을 평균한다(반지름은 겹 하나에 하나뿐).
                    var shapes = rockPieces ?? new List<Mesh> { rock };
                    col.radiusScale = Mathf.Max(1e-4f, shapes.Average(m => Mathf.Min(m.bounds.size.x, Mathf.Min(m.bounds.size.y, m.bounds.size.z))));
                }
                else col.radiusScale = 0.4f;
            }

            float trail = ParamDoc.F(pr, "trail");
            if (trail > 0f)
            {
                var tr = ps.trails;
                tr.enabled = true;
                tr.mode = ParticleSystemTrailMode.PerParticle;
                tr.ratio = 1f;
                tr.lifetime = trail;
                tr.worldSpace = true;
                tr.dieWithParticles = true;
                tr.minVertexDistance = 0.02f;
                tr.textureMode = ParticleSystemTrailTextureMode.Stretch;
                tr.inheritParticleColor = true;
                tr.sizeAffectsWidth = true;
                tr.sizeAffectsLifetime = false;
                tr.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
                var fade = new Gradient();
                fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                tr.colorOverTrail = new ParticleSystem.MinMaxGradient(fade);
                r.trailMaterial = ctx.Material(layer, pr, "add", new JObject { ["gen"] = "streak", ["taper"] = 0 });
            }
        }
    }
}
