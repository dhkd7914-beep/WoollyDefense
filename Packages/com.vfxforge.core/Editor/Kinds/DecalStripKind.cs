using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 직선 지면 띠 자국. z=0에서 +Z로 length(m)만큼 뻗는 XZ 평면 메시(연속 균열·직선 충격파용, 원형 데칼 도장 반복 대체).
    [VfxLayerKind("decal-strip")]
    public class DecalStripKind : IVfxLayerKind
    {
        static readonly IReadOnlyList<ParamDoc> Docs = ParamDoc.With(new[]
        {
            new ParamDoc("length", "number", 6f, "앞으로 뻗는 길이(m, 겹 size 배)"),
            new ParamDoc("width", "number", 1.2f, "가로 폭(m, 겹 size 배)"),
            new ParamDoc("lift", "number", 0.03f, "땅에서 띄우는 높이(m). Z-fighting 방지"),
            new ParamDoc("taper", "number", 0.25f, "끝부분 폭 비율(0~1, 1이면 직사각형)"),
            new ParamDoc("headTaper", "number", 0.15f, "시작(머리) 쪽 폭·투명도 부드럽게 퍼지는 구간 비율(0~0.49)"),
            new ParamDoc("tailTaper", "number", 0.25f, "끝(꼬리) 쪽 투명도 부드럽게 사라지는 구간 비율(0~0.49)"),
            new ParamDoc("segments", "number", 12f, "길이 방향 분할 수"),
            new ParamDoc("scroll", "number", 0f, "길이 방향 UV 흐름 속도(초당)"),
        }, erode: true)
            // 이 겹의 scroll은 길이 방향 숫자 하나다. 공통 인자의 scroll([x, y])까지 실리면 같은 이름이 둘이 되어 vfx layer 목록에 두 번 나온다
            .Where(d => !(d.name == "scroll" && d.type == "vec2")).ToList();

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
            var p = ps.transform.localPosition;
            ps.transform.localPosition = new Vector3(p.x, p.y + ParamDoc.F(pr, "lift"), p.z);

            float length = Mathf.Max(0.1f, ParamDoc.F(pr, "length"));
            float width = Mathf.Max(0.05f, ParamDoc.F(pr, "width"));
            float taper = Mathf.Clamp01(ParamDoc.F(pr, "taper"));
            float headTaper = Mathf.Clamp(ParamDoc.F(pr, "headTaper"), 0f, 0.48f);
            float tailTaper = Mathf.Clamp(ParamDoc.F(pr, "tailTaper"), 0f, 0.48f);
            int segs = Mathf.Clamp((int)ParamDoc.F(pr, "segments"), 2, 64);

            var mesh = BuildStripMesh(layer.name + "_strip", length, width, taper, segs, headTaper, tailTaper);
            ctx.addPart(mesh);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.alignment = ParticleSystemRenderSpace.Local;
            r.SetActiveVertexStreams(Streams);

            var shader = Shader.Find("VfxForge/Flow");
            if (shader != null && (layer.material == null || layer.material == "add" || layer.material == "alpha" || layer.material == "premul"))
            {
                var mat = new Material(shader) { name = layer.name + "_stripMat" };
                MaterialFactory.SetBlend(mat, layer.material ?? "alpha");
                var spec = layer.texture ?? new JObject { ["gen"] = "crack", ["seed"] = ctx.seed + ctx.index };
                mat.SetTexture("_NoiseMap", ctx.texture(spec));
                mat.SetVector("_Tiling", new Vector4(1f, 1f, 1f, 1f));
                mat.SetVector("_Flow", new Vector4(0f, -ParamDoc.F(pr, "scroll"), 0f, 0f));
                mat.SetVector("_Edge", new Vector4(0.18f, 0.22f, 0f, 0f));
                mat.SetFloat("_Twist", 0f);
                mat.SetFloat("_Power", 1f);
                mat.SetFloat("_Cut", 0.08f);
                mat.SetFloat("_Feather", 0.4f);
                mat.SetFloat("_Hot", 0.25f);
                mat.SetColor("_BaseColor", Color.white * ParamDoc.F(pr, "intensity"));
                mat.SetFloat("_CamPush", ParamDoc.F(pr, "camPush"));
                if (ParamDoc.B(pr, "erode")) mat.EnableKeyword("_ERODE");
                ctx.addPart(mat);
                r.sharedMaterial = mat;
            }
            else
            {
                r.sharedMaterial = ctx.Material(layer, pr, "alpha", new JObject { ["gen"] = "crack", ["seed"] = ctx.seed + ctx.index });
            }
        }

        public static Mesh BuildStripMesh(string name, float length, float width, float taper, int segments) =>
            BuildStripMesh(name, length, width, taper, segments, 0.15f, 0.25f);

        public static Mesh BuildStripMesh(string name, float length, float width, float taper, int segments, float headTaper, float tailTaper)
        {
            int rows = segments + 1;
            var pos = new Vector3[2 * rows];
            var nrm = new Vector3[2 * rows];
            var uv = new Vector2[2 * rows];
            var col = new Color32[2 * rows];
            for (int j = 0; j < rows; j++)
            {
                float v = (float)j / segments;
                float headW = headTaper > 1e-4f ? Mathf.SmoothStep(0.15f, 1f, Mathf.Clamp01(v / headTaper)) : 1f;
                float wMul = headW * Mathf.Lerp(1f, taper, v);
                float hw = 0.5f * width * wMul;
                float z = v * length;
                float aHead = headTaper > 1e-4f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(v / headTaper)) : 1f;
                float aTail = tailTaper > 1e-4f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - v) / tailTaper)) : 1f;
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(aHead * aTail) * 255f);
                pos[j * 2] = new Vector3(-hw, 0f, z);
                pos[j * 2 + 1] = new Vector3(hw, 0f, z);
                nrm[j * 2] = Vector3.up;
                nrm[j * 2 + 1] = Vector3.up;
                uv[j * 2] = new Vector2(0f, v);
                uv[j * 2 + 1] = new Vector2(1f, v);
                col[j * 2] = new Color32(255, 255, 255, a);
                col[j * 2 + 1] = new Color32(255, 255, 255, a);
            }
            var tri = new int[segments * 6];
            int t = 0;
            for (int j = 0; j < segments; j++)
            {
                int a = j * 2, b = a + 1, c = a + 2, d = a + 3;
                tri[t++] = a; tri[t++] = c; tri[t++] = b;
                tri[t++] = b; tri[t++] = c; tri[t++] = d;
            }
            var m = new Mesh { name = name };
            m.vertices = pos;
            m.normals = nrm;
            m.uv = uv;
            m.colors32 = col;
            m.triangles = tri;
            m.RecalculateBounds();
            return m;
        }
    }
}
