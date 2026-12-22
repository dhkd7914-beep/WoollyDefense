using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 점광원. 이펙트가 땅과 몸을 비춘다. 겹의 때대로 밝아졌다 꺼지고, 색은 겹 color를 따른다. 그리는 입자는 없다.
    [VfxLayerKind("light")]
    public class LightKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = new[]
        {
            new ParamDoc("intensity", "number", 4f, "가장 밝을 때의 세기. 어두운 장면은 2~6, 낮 장면은 10 위부터 눈에 띈다"),
            new ParamDoc("range", "number", 4f, "빛이 닿는 거리(m, 겹 size 배). 이펙트 반지름의 2~3배면 둘레까지 물든다"),
            new ParamDoc("lift", "number", 0.6f, "땅에서 띄우는 높이(m). 낮으면 땅에 작고 세게, 높으면 넓고 옅게 비친다"),
            new ParamDoc("flicker", "number", 0f, "일렁임(0~1). 불 0.3, 번개 0.7쯤"),
            new ParamDoc("flickerSpeed", "number", 12f, "일렁이는 빠르기(초당)"),
        };

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            float intensity = ParamDoc.F(pr, "intensity"), range = ParamDoc.F(pr, "range"), flicker = ParamDoc.F(pr, "flicker");
            if (intensity < 0f) throw new RecipeError("params.intensity", "0 이상이어야 한다");
            if (range <= 0f) throw new RecipeError("params.range", "0보다 커야 한다(m)");
            if (flicker < 0f || flicker > 1f) throw new RecipeError("params.flicker", "0~1이어야 한다");
            var lp = ps.transform.localPosition;
            ps.transform.localPosition = new Vector3(lp.x, lp.y + ParamDoc.F(pr, "lift"), lp.z);

            // 입자는 내지 않는다. 입자계는 겹의 때를 들고 있는 자리로만 남는다.
            var em = ps.emission;
            em.SetBursts(new ParticleSystem.Burst[0]);
            em.enabled = false;
            ps.GetComponent<ParticleSystemRenderer>().enabled = false;

            var lamp = ps.gameObject.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.shadows = LightShadows.None;
            lamp.intensity = intensity;
            lamp.range = range * layer.size;
            lamp.enabled = false;
            var l = ps.gameObject.AddComponent<VfxForgeLight>();
            l.intensity = intensity;
            l.range = range * layer.size;
            l.flicker = flicker;
            l.flickerSpeed = ParamDoc.F(pr, "flickerSpeed");
            l.seed = (ctx.seed + ctx.index) * 1.37f + 0.5f;
            l.color = ColorResolver.Resolve(layer.color, ctx.profile, $"layers[{ctx.index}].color");
        }
    }
}
