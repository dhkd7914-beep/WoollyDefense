using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 번쩍임. 카메라를 보는 점 하나가 커지며 빛난다.
    [VfxLayerKind("flash")]
    public class FlashKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("sizeFrom", "number", 0.6f, "처음 크기(겹 size 배)"),
            new ParamDoc("sizeTo", "number", 1.4f, "끝 크기(겹 size 배)"),
            new ParamDoc("aspect", "number", 1f, "가로 / 세로. 1보다 크면 화면 가로로 긴 빛줄기(부딪힘의 가로 번쩍임)"),
            new ParamDoc("sizeKeys", "keys", null, "[[수명 0~1, 크기 배]…]. 있으면 sizeFrom·sizeTo 대신 이 점들을 지난다(툭 튀어나왔다 자리 잡기: [[0,0.7],[0.12,1.15],[0.3,1],[1,1.05]])"),
            new ParamDoc("face", "string", "view", "view: 카메라를 본다 | local: 겹 rot이 정한 면에 선다(겹의 XY 판. 세워 둔 인장·벽 자국) | ground: 땅에 눕는다"),
            new ParamDoc("travel", "vec3", null, "수명 동안 옮겨 가는 거리 [x, y] 또는 [x, y, z](m, 겹 기준). 내려오는 빛, 떠오르는 문양"),
        }.Concat(KindKit.SpinDocs));

        public IReadOnlyList<ParamDoc> Params => Docs;

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps)
        {
            var pr = ParamDoc.Effective(Docs, layer.@params);
            if (pr["sizeKeys"] != null && pr["sizeKeys"].Type != JTokenType.Null) KindKit.SizeKeys(ps, pr["sizeKeys"], "params.sizeKeys");
            else KindKit.SizeOverLife(ps, ParamDoc.F(pr, "sizeFrom"), ParamDoc.F(pr, "sizeTo"), true);
            float aspect = ParamDoc.F(pr, "aspect");
            if (aspect <= 0f) throw new RecipeError("params.aspect", "0보다 커야 한다");
            if (!Mathf.Approximately(aspect, 1f))
            {
                var main = ps.main;
                main.startSize3D = true;
                main.startSizeX = layer.size * aspect;
                main.startSizeY = layer.size;
                main.startSizeZ = layer.size;
            }
            var r = ps.GetComponent<ParticleSystemRenderer>();
            var face = ParamDoc.S(pr, "face", "view");
            if (face != "view" && face != "local" && face != "ground") throw new RecipeError("params.face", $"'{face}'은 모른다(view, local, ground)");
            if (face == "ground")
            {
                // HorizontalBillboard는 가로세로가 다르면 돌 때 일그러지고 이펙트 방향도 따라가지 않는다. 그래서 바닥 판 메시로 그린다.
                var quad = GroundQuad();
                quad.name = layer.name + "_quad";
                ctx.addPart(quad);
                r.renderMode = ParticleSystemRenderMode.Mesh;
                r.mesh = quad;
            }
            else r.renderMode = ParticleSystemRenderMode.Billboard;
            if (face != "view") r.alignment = ParticleSystemRenderSpace.Local;
            KindKit.Spin(ps, pr, meshY: face == "ground");
            Travel(ps, pr, ctx.timing);
            KindKit.Streams(r);
            r.sharedMaterial = ctx.Material(layer, pr, "add", new JObject { ["gen"] = "dot" });
        }

        /// XZ에 누운 1 m 판. 그림의 위쪽이 이펙트 앞(+Z).
        static Mesh GroundQuad()
        {
            var m = new Mesh
            {
                vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f) },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                triangles = new[] { 0, 2, 1, 1, 2, 3 },
            };
            m.RecalculateBounds();
            return m;
        }

        static void Travel(ParticleSystem ps, JObject pr, LayerTiming timing)
        {
            if (!KindKit.Given(pr, "travel")) return;
            if (!(pr["travel"] is JArray a) || a.Count < 2 || a.Count > 3) throw new RecipeError("params.travel", "[x, y] 또는 [x, y, z] 미터여야 한다");
            if (timing.sustainFlight) throw new RecipeError("params.travel", "sustain \"flight\"인 겹은 날아가는 자리를 따라가니 travel을 쓰지 않는다");
            float life = Mathf.Max(0.001f, timing.Life(0f));
            float V(int i) => i < a.Count ? RecipeLoader.Num(a[i], $"params.travel[{i}]", 0f) / life : 0f;
            var v = ps.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = V(0); v.y = V(1); v.z = V(2);
        }
    }
}
