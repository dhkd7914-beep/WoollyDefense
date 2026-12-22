using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 지나간 자리 꼬리. 보이지 않는 입자 하나가 묶음을 따라가며 세상 좌표에 꼬리를 남긴다(보통 projectile 묶음).
    [VfxLayerKind("trail")]
    public class TrailKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("length", "number", 0.25f, "꼬리 길이(초). 이 시간 전 자리까지 남는다"),
            new ParamDoc("widthFrom", "number", 1f, "머리 쪽 폭(겹 size 배)"),
            new ParamDoc("widthTo", "number", 0f, "꼬리 끝 폭(겹 size 배)"),
            new ParamDoc("minVertexDistance", "number", 0.05f, "꼬리 점 사이 최소 거리(m)"),
        });

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            float length = Mathf.Max(0.01f, ParamDoc.F(pr, "length"));
            ctx.trailSeconds = length;
            float life = Mathf.Max(0.001f, ctx.timing.Life(0f));
            var tr = ps.trails;
            tr.enabled = true;
            tr.mode = ParticleSystemTrailMode.PerParticle;
            tr.ratio = 1f;
            tr.lifetime = length / life;
            tr.worldSpace = true;
            tr.dieWithParticles = false;
            tr.minVertexDistance = ParamDoc.F(pr, "minVertexDistance");
            tr.textureMode = ParticleSystemTrailTextureMode.Stretch;
            tr.inheritParticleColor = true;
            tr.sizeAffectsWidth = true;
            tr.sizeAffectsLifetime = false;
            float w0 = ParamDoc.F(pr, "widthFrom"), w1 = ParamDoc.F(pr, "widthTo");
            var wCurve = new AnimationCurve(
                new Keyframe(0f, w0),
                new Keyframe(0.65f, Mathf.Lerp(w0, w1, 0.65f) * 0.55f),
                new Keyframe(1f, w1)
            );
            tr.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, wCurve);
            var alphaGrad = new Gradient();
            alphaGrad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.65f, 0.55f), new GradientAlphaKey(0f, 1f) }
            );
            tr.colorOverTrail = new ParticleSystem.MinMaxGradient(alphaGrad);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.None;
            KindKit.Streams(r);
            r.trailMaterial = ctx.Material(layer, pr, "alpha", new JObject { ["gen"] = "streak", ["taper"] = 0.3 });
        }
    }
}
