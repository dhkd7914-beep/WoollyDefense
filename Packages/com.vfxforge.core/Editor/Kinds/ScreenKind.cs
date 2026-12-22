using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 화면 겹: 화면 전체에 그린다(타격 컷·집중선·비네트·색수차). 겹 자리·크기·카메라와 상관없다. 세기는 겹 색 알파와 때(곡선)로.
    [VfxLayerKind("screen")]
    public class ScreenKind : IVfxLayerKind
    {
        public static readonly string[] Modes = { "impact_bw", "radial_lines", "vignette", "ca" };

        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("mode", "string", "vignette", "impact_bw(화면 흑백 타격 컷, 겹 색 = 흰 쪽 색) | radial_lines(가운데로 모이는 집중선) | vignette(가장자리 덮기) | ca(색수차). impact_bw·ca는 URP Opaque Texture가 켜져 있어야 한다"),
            new ParamDoc("inner", "number", 0.45f, "가운데에서 비우는 넓이(0 가운데 ~ 1 귀퉁이). vignette·radial_lines"),
            new ParamDoc("width", "number", 0.35f, "집중선 굵기(한 칸에 대한 몫, 0~1)"),
            new ParamDoc("lines", "number", 40f, "집중선 개수"),
            new ParamDoc("offset", "number", 0.01f, "색수차 어긋남(화면 UV, 귀퉁이 기준)"),
            new ParamDoc("threshold", "number", 0.35f, "impact_bw 밝기 문턱(0~1). 이보다 밝으면 흰 쪽"),
            new ParamDoc("invert", "bool", false, "impact_bw 흑백 뒤집기(밝은 곳이 검게)"),
        });

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            var mode = ParamDoc.S(pr, "mode", "vignette");
            int mi = System.Array.IndexOf(Modes, mode);
            if (mi < 0) throw new RecipeError("params.mode", $"'{mode}'은 모르는 화면 겹({string.Join(", ", Modes)})");
            var shader = Shader.Find("VfxForge/Screen") ?? throw new RecipeError("kind", "VfxForge/Screen 셰이더가 없다");
            var m = new Material(shader) { name = layer.name + "_screen" };
            m.SetFloat("_Mode", mi);
            m.SetFloat("_Inner", Mathf.Clamp01(ParamDoc.F(pr, "inner")));
            m.SetFloat("_Width", Mathf.Clamp(ParamDoc.F(pr, "width"), 0.01f, 1f));
            m.SetFloat("_Lines", Mathf.Max(1f, ParamDoc.F(pr, "lines")));
            m.SetFloat("_Offset", ParamDoc.F(pr, "offset"));
            m.SetFloat("_Threshold", Mathf.Clamp01(ParamDoc.F(pr, "threshold")));
            m.SetFloat("_Invert", ParamDoc.B(pr, "invert") ? 1f : 0f);
            m.SetFloat("_Seed", ctx.seed + ctx.index);
            ctx.addPart(m);

            // 입자 하나를 크게: 셰이더가 자리를 무시하지만, 겹이 화면 밖에 있어도 그리기에서 빠지지 않게 경계를 키운다
            var main = ps.main;
            main.startSize3D = false;
            main.startSize = 1000f;
            main.startRotation = 0f;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.maxParticleSize = 1000f;
            r.minParticleSize = 0f;
            KindKit.Streams(r);
            r.sharedMaterial = m;
        }
    }
}
