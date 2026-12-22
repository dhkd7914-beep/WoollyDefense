using System.Collections.Generic;
using UnityEngine;

namespace VfxForge.Editor
{
    /// One analytical dark core and a rotating gas disk. Size is the diameter of the outer halo.
    [VfxLayerKind("umbra")]
    public sealed class UmbraKind : IVfxLayerKind
    {
        public IReadOnlyList<ParamDoc> Params { get; } = new[] {
            new ParamDoc("speed", "number", 1f, "가스 띠의 회전 속도 배수. 음수는 반대 방향"),
            new ParamDoc("intensity", "number", 1f, "바깥 불꽃의 밝기 배수"),
            new ParamDoc("inclination", "number", 12f, "원반의 화면 기울기(도)"),
            new ParamDoc("open", "number", .2f, "수명 중 개방에 쓰는 비율"),
            new ParamDoc("close", "number", .18f, "수명 끝에서 수축하는 비율"),
            new ParamDoc("sizeKeys", "keys", null, "[[수명 0~1, 지름 배수]…]. 발사 직전 압축이나 크기 변화를 지정한다"),
            new ParamDoc("ground", "bool", false, "수평으로 펼친 회오리")
        };
        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var p = ParamDoc.Effective(Params, layer.@params);
            float open = ParamDoc.F(p,"open"), close = ParamDoc.F(p,"close");
            if (!(open >= 0 && close >= 0 && open + close <= 1))
                throw new RecipeError("params.open","open과 close는 합이 1 이하인 음이 아닌 수");
            bool ground = ParamDoc.B(p,"ground");
            if (KindKit.Given(p, "sizeKeys")) KindKit.SizeKeys(ps, p["sizeKeys"], "params.sizeKeys");
            var shader = Shader.Find("VfxForge/Umbra") ?? throw new RecipeError("kind","VfxForge/Umbra 셰이더가 없다");
            var m = new Material(shader) { name=layer.name + "_umbra" };
            m.SetVector("_Disk",new Vector4(ParamDoc.F(p,"speed"), Mathf.Max(0,ParamDoc.F(p,"intensity")), ParamDoc.F(p,"inclination")*Mathf.Deg2Rad, ground ? 1f : 0f));
            m.SetVector("_Life",new Vector4(open,close,(ctx.seed%29)*.754f,0f));
            ctx.addPart(m);
            var r=ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode=ground ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard;
            r.maxParticleSize=10f;
            if (ground) { var main=ps.main; main.startSize=layer.size*KindKit.FlatBillboardFix; }
            r.SetActiveVertexStreams(new List<ParticleSystemVertexStream> {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
                ParticleSystemVertexStream.Custom1XY, ParticleSystemVertexStream.AgePercent,ParticleSystemVertexStream.InvStartLifetime
            });
            r.sharedMaterial=m;
        }
    }
}
