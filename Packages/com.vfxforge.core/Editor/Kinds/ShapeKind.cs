using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 흐르는 잡음 메시. 회전체(원통·원뿔·돔·원판·구) 하나에 잡음 두 장을 입자 나이로 흘려
    /// 빛기둥·소용돌이 원판·마법진 회전·불덩이·터지는 돔을 만든다. 셰이더 VfxForge/Flow.
    [VfxLayerKind("shape")]
    public class ShapeKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("shape", "string", "cylinder", "모양: cylinder(밑 원점, 위로 height), cone(위 반지름 = radius×topRadius), dome(반구), disc(누운 원판, 가운데 구멍 inner), sphere(가운데 원점), quad(직교 UV 평면 판 — 마법진·참격 텍스처 왜곡 방지)"),
            new ParamDoc("radius", "number", 1f, "반지름(m, 겹 size 배)"),
            new ParamDoc("height", "number", 2f, "cylinder·cone 높이(m, 겹 size 배)"),
            new ParamDoc("topRadius", "number", 0f, "cone 위 반지름 비(0 뾰족 ~ 1 원통, 1보다 크면 위가 넓은 깔때기)"),
            new ParamDoc("inner", "number", 0f, "disc 가운데 구멍 반지름 비(0~1)"),
            new ParamDoc("segments", "number", 48f, "둘레 마디 수"),
            new ParamDoc("rings", "number", 12f, "옆선 마디 수"),
            new ParamDoc("tiling", "vec2", new[] { 2f, 1f }, "잡음 1 반복 [둘레 u, 옆선 v]. 원통 둘레는 정수여야 이음매가 안 보인다"),
            new ParamDoc("flow", "vec2", new[] { 0f, -0.6f }, "잡음 1 흐름(초당 UV). v 음수 = 위로 흐름(원통)·바깥으로 퍼짐(원판), u = 둘레로 돎"),
            new ParamDoc("tiling2", "vec2", new[] { 3f, 2f }, "잡음 2 반복"),
            new ParamDoc("flow2", "vec2", new[] { 0.1f, -1.1f }, "잡음 2 흐름(초당 UV). 1과 다르게 주면 결이 겹쳐 꿈틀댄다"),
            new ParamDoc("twist", "number", 0f, "옆선을 따라 u를 비튼다(v 1에서 둘레 몇 바퀴). 원판이면 소용돌이 팔, 원통이면 꼬인 기둥"),
            new ParamDoc("power", "number", 1.5f, "잡음 대비(1 그대로, 클수록 가늘고 또렷한 결)"),
            new ParamDoc("cut", "number", 0.15f, "이 값 아래 잡음은 지운다(0~1). 올리면 듬성듬성 갈라진 불길"),
            new ParamDoc("feather", "number", 0.4f, "cut 가장자리 부드러움(0.01~1)"),
            new ParamDoc("hot", "number", 1f, "짙은 곳을 희게 달군다(0 끔 ~ 3). 불·빛기둥의 뜨거운 심"),
            new ParamDoc("edge", "vec2", new[] { 0.15f, 0.35f }, "옆선 양 끝을 옅게 하는 길이 [v 0 쪽, v 1 쪽](0이면 칼같이 끊김)"),
            new ParamDoc("sizeKeys", "keys", null, "[[수명 0~1, 크기 배]…]. 돔이 부풀거나 태양이 달아오르며 커질 때"),
            new ParamDoc("steps", "number", 0f, "알파를 이 수의 계단으로 끊는다(툰, 칼같은 가장자리). 0이면 매끈. 불·물 3~4"),
            new ParamDoc("foam", "number", 0f, "문턱 경계(물과 공기 사이)를 foamColor로 칠하는 세기(0~1). 물기둥·물보라의 흰 거품"),
            new ParamDoc("foamWidth", "number", 0.12f, "거품 띠 두께(잡음 값 기준, 0.05~0.3)"),
            new ParamDoc("foamColor", "color", new[] { 1f, 1f, 1f }, "거품 색 [r, g, b]"),
            new ParamDoc("rim", "number", 0f, "모서리로 볼수록 옅게(0 끔 ~ 3). 원통·구가 납작한 판 대신 부피로 보인다"),
        }.Concat(MaterialFactory.IceDocs), erode: true);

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
            var shape = ParamDoc.S(pr, "shape", "cylinder");
            if (System.Array.IndexOf(RevolveMesh.Shapes, shape) < 0)
                throw new RecipeError("params.shape", $"'{shape}'은 모르는 모양({string.Join(", ", RevolveMesh.Shapes)})");
            var mesh = RevolveMesh.Build(shape, ParamDoc.F(pr, "radius"), ParamDoc.F(pr, "height"), ParamDoc.F(pr, "topRadius"),
                ParamDoc.F(pr, "inner"), (int)ParamDoc.F(pr, "segments"), (int)ParamDoc.F(pr, "rings"));
            mesh.name = layer.name + "_" + shape;
            ctx.addPart(mesh);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.alignment = ParticleSystemRenderSpace.Local;
            r.SetActiveVertexStreams(Streams);
            if (pr["sizeKeys"] != null && pr["sizeKeys"].Type != JTokenType.Null) KindKit.SizeKeys(ps, pr["sizeKeys"], "params.sizeKeys");
            if (layer.material == "ice")
            {
                // 얼음 재질: 매끈한 회전체를 화면 미분 면 노멀로 각지게(원뿔 6마디 = 얼음 가시)
                var ice = MaterialFactory.Create("ice", ctx.profile);
                ice.name = layer.name + "_ice";
                MaterialFactory.ApplyIce(ice, pr, true, 0.02f);
                ctx.addPart(ice);
                r.sharedMaterial = ice;
                return;
            }

            var shader = Shader.Find("VfxForge/Flow") ?? throw new RecipeError("material", "'VfxForge/Flow' 셰이더가 없다");
            var m = new Material(shader) { name = layer.name + "_flow" };
            MaterialFactory.SetBlend(m, Blend(layer.material));
            var spec = layer.texture ?? new JObject { ["gen"] = "fbm", ["scale"] = 4, ["octaves"] = 5, ["seed"] = ctx.seed + ctx.index };
            m.SetTexture("_NoiseMap", ctx.texture(spec));
            Vector2 t1 = V2(pr, "tiling"), f1 = V2(pr, "flow"), t2 = V2(pr, "tiling2"), f2 = V2(pr, "flow2"), edge = V2(pr, "edge");
            m.SetVector("_Tiling", new Vector4(t1.x, t1.y, t2.x, t2.y));
            m.SetVector("_Flow", new Vector4(f1.x, f1.y, f2.x, f2.y));
            m.SetVector("_Edge", new Vector4(edge.x, edge.y, 0f, 0f));
            m.SetFloat("_Twist", ParamDoc.F(pr, "twist"));
            m.SetFloat("_Power", Mathf.Max(0.05f, ParamDoc.F(pr, "power")));
            m.SetFloat("_Cut", ParamDoc.F(pr, "cut"));
            m.SetFloat("_Feather", Mathf.Max(0.01f, ParamDoc.F(pr, "feather")));
            m.SetFloat("_Hot", ParamDoc.F(pr, "hot"));
            m.SetFloat("_Rim", ParamDoc.F(pr, "rim"));
            m.SetFloat("_Steps", Mathf.Max(0f, Mathf.Round(ParamDoc.F(pr, "steps"))));
            m.SetFloat("_Foam", Mathf.Clamp01(ParamDoc.F(pr, "foam")));
            m.SetFloat("_FoamWidth", Mathf.Max(0.005f, ParamDoc.F(pr, "foamWidth")));
            m.SetColor("_FoamColor", Rgb(pr, "foamColor"));
            float intensity = ParamDoc.F(pr, "intensity");
            m.SetColor("_BaseColor", Color.white * intensity);
            m.SetFloat("_CamPush", ParamDoc.F(pr, "camPush"));
            if (ParamDoc.B(pr, "erode")) m.EnableKeyword("_ERODE");
            ctx.addPart(m);
            r.sharedMaterial = m;
        }

        /// 겹 material 이름 → 섞기. 빛 재질은 더하기, 먹 재질은 미리 곱한 투명.
        static string Blend(string material)
        {
            switch (material)
            {
                case null: case "add": case "particle-light": case "arc-light": return "add";
                case "alpha": return "alpha";
                case "premul": case "particle-ink": case "arc-ink": return "premul";
                case "multiply": return "multiply";
                default: throw new RecipeError("material", $"shape 겹은 add·alpha·premul·multiply만 받는다('{material}')");
            }
        }

        static Color Rgb(JObject pr, string key)
        {
            if (pr[key] is JArray a && (a.Count == 3 || a.Count == 4))
                return new Color(RecipeLoader.Num(a[0], $"params.{key}[0]", 0f), RecipeLoader.Num(a[1], $"params.{key}[1]", 0f), RecipeLoader.Num(a[2], $"params.{key}[2]", 0f), 1f);
            throw new RecipeError("params." + key, "[r, g, b]여야 한다");
        }

        static Vector2 V2(JObject pr, string key)
        {
            if (pr[key] is JArray a && a.Count == 2)
                return new Vector2(RecipeLoader.Num(a[0], $"params.{key}[0]", 0f), RecipeLoader.Num(a[1], $"params.{key}[1]", 0f));
            throw new RecipeError("params." + key, "[두 숫자]여야 한다");
        }
    }
}
