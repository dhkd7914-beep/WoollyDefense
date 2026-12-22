using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 칼날 호. 호 메시 파티클 1개. appear 동안 한쪽 끝에서 휩쓸며 나타나고, fade 동안 침식으로 사라진다.
    [VfxLayerKind("arc")]
    public class ArcKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("radius", "number", 1f, "호 반지름(m, 겹 size 배)"),
            new ParamDoc("angle", "number", 160f, "호가 벌어진 각(도)"),
            new ParamDoc("thickness", "number", 0.15f, "칼날 두께(m)"),
            new ParamDoc("taper", "number", 0.85f, "양 끝이 얇아지는 정도(0 그대로 ~ 1 뾰족)"),
            new ParamDoc("tilt", "number", 0f, "앞축으로 기울이기(도). 겹 rot.z에 더한다"),
            new ParamDoc("lift", "number", 0.05f, "땅에서 띄우는 높이(m). 누운 호가 땅과 겹쳐 묻히지 않게. mesh \"swing\"이면 적지 않는 한 0"),
            new ParamDoc("segments", "number", 24f, "호 메시 마디 수"),
            new ParamDoc("sweep", "bool", true, "appear 동안 -X 끝에서 +X 끝으로 휩쓸며 나타난다. false면 한 번에"),
            new ParamDoc("headGlow", "number", 0f, "휩쓸기 앞머리 빛 세기"),
            new ParamDoc("headWidth", "number", 0.15f, "앞머리 빛 폭(호 길이 대비)"),
            new ParamDoc("tailFade", "number", 0.7f, "꼬리(-X 끝) 쪽을 옅게(0 안 옅음 ~ 1 다 지움)"),
            new ParamDoc("tailCurve", "number", 1f, "꼬리 옅어짐 곡선 지수(1 곧게 ~ 3이면 머리 쪽만 밝고 가운데부터 빨리 옅어짐). 밝은 심·테두리가 고리 전체에서 고르게 하얀 관처럼 보이면 올린다"),
            new ParamDoc("edgeFade", "number", 0.25f, "판을 모서리로 볼수록 옅게(0 끔 ~ 1). 메시 베기의 납작한 판 티를 없앤다"),
            new ParamDoc("erodeSweep", "number", 0f, "침식(erode)을 꼬리부터(0 띠 전체가 같이 ~ 1 꼬리가 다 먹힌 뒤 머리). 띠가 통째로 옅어지지 않고 지나간 자리부터 부스러진다"),
            new ParamDoc("fadeByErode", "number", 0f, "사라질 때 고르게 옅어지는 대신 침식만으로(0 같이 옅어짐 ~ 1 밝기 유지). erode·erodeSweep과 같이 쓰면 띠가 밝은 채로 꼬리부터 부스러진다"),
            new ParamDoc("warp", "number", 0f, "결 일렁임(v 단위, 0 곧음 ~ 0.5). 결 줄마다 다르게 길이를 따라 물결치고 사라지며 흐른다. 자로 그은 듯한 평행 결을 깬다"),
            new ParamDoc("warpFreq", "number", 3f, "띠 길이를 따라 일렁이는 물결 수"),
            new ParamDoc("mesh", "string", null, "바깥 메시 'Assets/..fbx#이름'. 주면 radius·angle·thickness·taper·segments 대신 쓴다. UV는 호와 같게: u는 -X 끝 0 → +X 끝 1, v는 안 0 → 바깥 1. \"swing\"이면 동작 베기로 띄울 때 그 베기의 칼 길 띠 메시로 바뀐다(굽기·미리보기는 band 구간의 절차 호)"),
            new ParamDoc("band", "vec2", new[] { 0f, 1f }, "mesh \"swing\"일 때 칼자루(0)~칼끝(1) 중 띠로 쓸 구간 [안, 바깥]. 1을 넘으면 칼끝 바깥"),
            new ParamDoc("cup", "number", 0f, "mesh \"swing\" 띠가 바깥으로 갈수록 법선(+Y) 쪽으로 휘는 정도(바깥 반지름 1 기준)"),
        }.Concat(KindKit.SpinDocs), erode: true);

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            var meshSpec = ParamDoc.S(pr, "mesh", null);
            Mesh mesh;
            var swing = new SwingLayer { sweepOn = ParamDoc.B(pr, "sweep"), taper = ParamDoc.F(pr, "taper"), cup = ParamDoc.F(pr, "cup") };
            if (meshSpec == "swing")
            {
                swing.swingMesh = true;
                swing.band = Band(pr["band"]);
                mesh = ArcMesh.Build((swing.band.x + swing.band.y) * 0.5f, ParamDoc.F(pr, "angle"), swing.band.y - swing.band.x,
                    (int)ParamDoc.F(pr, "segments"), swing.taper);
                mesh.name = layer.name + "_swing";
                ctx.addPart(mesh);
            }
            else if (meshSpec != null) mesh = KindKit.LoadMesh(meshSpec, "params.mesh");
            else
            {
                mesh = ArcMesh.Build(ParamDoc.F(pr, "radius"), ParamDoc.F(pr, "angle"), ParamDoc.F(pr, "thickness"),
                    (int)ParamDoc.F(pr, "segments"), ParamDoc.F(pr, "taper"));
                mesh.name = layer.name + "_arc";
                ctx.addPart(mesh);
            }
            var lp = ps.transform.localPosition;
            // 칼 궤적 띠는 베기 면에 그대로 둔다(띄우면 면 법선 쪽으로 반지름 × lift만큼 칼에서 떨어진다). 적었을 때만 띄운다.
            float lift = meshSpec == "swing" && layer.@params?["lift"] == null ? 0f : ParamDoc.F(pr, "lift");
            ps.transform.localPosition = new Vector3(lp.x, lp.y + lift, lp.z);
            var e = ps.transform.localEulerAngles;
            ps.transform.localEulerAngles = new Vector3(e.x, e.y, e.z + ParamDoc.F(pr, "tilt"));

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.alignment = ParticleSystemRenderSpace.Local;
            if (swing.swingMesh && (ParamDoc.F(pr, "startRot") != 0f || ParamDoc.F(pr, "spin") != 0f || KindKit.Given(pr, "spinTo")))
                throw new RecipeError("params.spin", "mesh \"swing\"은 칼 길을 그대로 따라가니 startRot·spin·spinTo를 쓰지 않는다");
            KindKit.Spin(ps, pr, meshY: true);
            KindKit.Streams(r);
            var m = ctx.Material(layer, pr, "arc-ink", new JObject { ["gen"] = "streak", ["taper"] = 0 });
            if (!ParamDoc.B(pr, "sweep")) m.SetFloat("_Sweep", 1f);
            r.sharedMaterial = m;
            ctx.swing = swing;
        }

        internal static Vector2 Band(JToken t)
        {
            if (t is JArray a && a.Count == 2)
            {
                var b = new Vector2(RecipeLoader.Num(a[0], "params.band[0]", 0f), RecipeLoader.Num(a[1], "params.band[1]", 1f));
                if (b.y <= b.x) throw new RecipeError("params.band", "[안, 바깥]이고 바깥이 안보다 커야 한다");
                return b;
            }
            throw new RecipeError("params.band", "[안, 바깥] 두 숫자여야 한다");
        }
    }
}
