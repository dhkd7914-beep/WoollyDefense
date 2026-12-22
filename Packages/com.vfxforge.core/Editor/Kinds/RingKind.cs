using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 퍼지는 고리. 반지름이 radiusFrom → radiusTo(m, 겹 size 배)로 빠르게 커진다.
    [VfxLayerKind("ring")]
    public class RingKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("flat", "bool", true, "true면 땅에 눕고, false면 카메라를 본다"),
            new ParamDoc("radiusFrom", "number", 0.2f, "처음 반지름(m, 겹 size 배)"),
            new ParamDoc("radiusTo", "number", 1f, "끝 반지름(m, 겹 size 배)"),
            new ParamDoc("width", "number", 0.15f, "고리 두께(반지름 대비 0~1)"),
            new ParamDoc("lift", "number", 0.03f, "땅에서 띄우는 높이(m). 누운 고리가 땅과 겹쳐 묻히지 않게"),
        }.Concat(KindKit.SpinDocs));

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            float to = Mathf.Max(0.001f, ParamDoc.F(pr, "radiusTo"));
            var lp = ps.transform.localPosition;
            ps.transform.localPosition = new Vector3(lp.x, lp.y + ParamDoc.F(pr, "lift"), lp.z);
            var main = ps.main;
            main.startSize = layer.size * 2f * to;
            KindKit.SizeOverLife(ps, ParamDoc.F(pr, "radiusFrom") / to, 1f, true);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParamDoc.B(pr, "flat") ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard;
            KindKit.Spin(ps, pr);
            KindKit.Streams(r);
            float inner = Mathf.Clamp01(1f - ParamDoc.F(pr, "width"));
            r.sharedMaterial = ctx.Material(layer, pr, "alpha", new JObject { ["gen"] = "ring", ["inner"] = System.Math.Round(inner, 3), ["soft"] = 0.08 });
        }
    }
}
