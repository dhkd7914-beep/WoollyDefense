using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 땅 자국. 땅에 누운 판 하나(기본 갈라짐 무늬).
    [VfxLayerKind("decal")]
    public class DecalKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("lift", "number", 0.03f, "땅에서 띄우는 높이(m). 땅과 겹쳐 깜빡이지 않게"),
            new ParamDoc("randomRot", "bool", true, "누운 채 무작위로 돌린다(씨앗 고정이라 굽기마다 같다). startRot을 적으면 그 각으로 놓는다"),
        }.Concat(KindKit.SpinDocs), erode: true);

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            var p = ps.transform.localPosition;
            ps.transform.localPosition = new Vector3(p.x, p.y + ParamDoc.F(pr, "lift"), p.z);
            if (ParamDoc.B(pr, "randomRot") && !KindKit.Given(layer.@params, "startRot"))
            {
                var main = ps.main;
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            }
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            KindKit.Spin(ps, pr);
            KindKit.Streams(r);
            r.sharedMaterial = ctx.Material(layer, pr, "alpha", new JObject { ["gen"] = "crack", ["seed"] = ctx.seed + ctx.index });
        }
    }
}
