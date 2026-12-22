using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Stream = UnityEngine.ParticleSystemVertexStream;
using Curve = UnityEngine.ParticleSystem.MinMaxCurve;

namespace VfxForge.Editor
{
    /// 외부 메시와 재질을 복제하지 않는다. Mesh Lab의 같은 GUID 갱신과 재질 재편집이 그대로 전파된다.
    [VfxLayerKind("mesh-fx")]
    public sealed class MeshFxKind : IVfxLayerKind
    {
        public IReadOnlyList<ParamDoc> Params { get; } = new[]
        {
            new ParamDoc("mesh", "string", null, "Unity 메시 경로. .asset 또는 .fbx#메시명. UV0와 노멀이 있어야 한다"),
            new ParamDoc("materialAsset", "string", null, "입자용 .mat 경로. 색과 시간 알파는 셰이더가 정점 색을 읽을 때 보인다"),
            new ParamDoc("sizeKeys", "keys", null, "[[수명 0~1, 크기 배]…]. 겹 size에 곱한다"),
            new ParamDoc("custom1", "array", null, "CD1의 xyzw. 성분마다 수 또는 [[수명,값]…]. Essential의 기본값은 주 무늬와 마스크의 UV 이동"),
            new ParamDoc("custom2", "array", null, "CD2의 xyzw. Essential에서는 기본으로 침식, 부드러움, 왜곡, 정점 변위에 더한다"),
            new ParamDoc("space", "string", "local", "local은 기준점을 따라가고 world는 처음 자리에 남는다")
        }.Concat(KindKit.SpinDocs).ToArray();

        // VFX/Essential 비인스턴스 규약. TEXCOORD0.xyzw를 UV와 UV2가 먼저 채운다.
        static readonly List<Stream> BaseStreams = new List<Stream> { Stream.Position, Stream.Normal, Stream.Color, Stream.UV };
        static readonly List<Stream> DataStreams = new List<Stream>(BaseStreams)
            { Stream.UV2, Stream.Custom1XYZW, Stream.Custom2XYZW };

        static string Path(JObject pr, string key)
        {
            string path = ParamDoc.S(pr, key, "");
            if ((!path.StartsWith("Assets/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal))
                || path.Contains("\\") || path.Split('/').Any(p => p == ".." || p == "." || p.Length == 0))
                throw new RecipeError("params." + key, "Assets/ 또는 Packages/ 아래의 에셋 경로가 필요하다");
            return path;
        }

        // 셰이더, 램프, 텍스처, 메시 재임포트도 캐시 키에 넣어 스트림 규약을 다시 검사한다.
        internal static string DependencyHash(JObject pr)
        {
            return string.Join("|", new[] { "mesh", "materialAsset" }.Select(k =>
            {
                string path = Path(pr, k).Split('#')[0];
                return AssetDatabase.AssetPathToGUID(path) + ":" + AssetDatabase.GetAssetDependencyHash(path);
            }));
        }

        static float Number(JToken t, string path)
        {
            float v = RecipeLoader.Num(t, path, float.NaN);
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new RecipeError(path, "유한한 수가 필요하다");
            return v;
        }

        static Curve Channel(JToken value, string path, bool scale = false)
        {
            if (!(value is JArray) && !scale) return new Curve(Number(value, path));
            if (!(value is JArray keys) || keys.Count < 2) throw new RecipeError(path, "수명과 값을 잇는 점이 두 개 이상 필요하다");
            var curve = new Keyframe[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                string p = $"{path}[{i}]";
                if (!(keys[i] is JArray pair) || pair.Count != 2) throw new RecipeError(p, "[수명, 값] 두 수가 필요하다");
                float t = Number(pair[0], p + "[0]"), y = Number(pair[1], p + "[1]");
                if (t < 0 || t > 1 || (i > 0 && t <= curve[i-1].time))
                    throw new RecipeError(p + "[0]", "수명은 0~1 사이이며 앞 점보다 커야 한다");
                if (scale && y < 0) throw new RecipeError(p + "[1]", "크기 배는 음수일 수 없다");
                curve[i] = new Keyframe(t, y, 0, 0);
            }
            return new Curve(1f, new AnimationCurve(curve));
        }

        static Curve[] Channels(JToken value, string path)
        {
            if (value == null) return Enumerable.Repeat(new Curve(0), 4).ToArray();
            if (!(value is JArray a) || a.Count != 4) throw new RecipeError(path, "xyzw 네 성분이 필요하다");
            return a.Select((v, i) => Channel(v, $"{path}[{i}]")).ToArray();
        }

        static void SetData(ParticleSystem.CustomDataModule data, ParticleSystemCustomData id, Curve[] values)
        {
            data.SetMode(id, ParticleSystemCustomDataMode.Vector);
            data.SetVectorComponentCount(id, 4);
            for (int i = 0; i < values.Length; i++) data.SetVector(id, i, values[i]);
        }

        internal static void Validate(LayerSpec layer, ParticleSystem ps = null)
        {
            if (layer.material != null || layer.texture != null)
                throw new RecipeError("params.materialAsset", "재질과 텍스처를 .mat 파일에서 정하고 겹의 material, texture는 비운다");
            if (!(layer.size > 0) || float.IsInfinity(layer.size)) throw new RecipeError("size", "크기는 양수여야 한다");
            var t = layer.time;
            float life = t.appear + t.peak + t.sustain + t.fade;
            if (float.IsNaN(life) || float.IsInfinity(life) || t.appear < 0 || t.peak < 0 || t.sustain < 0 || t.fade < 0
                || (!t.sustainFlight && life <= 0))
                throw new RecipeError("time", "나타남·정점·유지·사라짐 시간은 0 이상이고 전체 수명은 양수여야 한다");

            var pr = layer.@params;
            var mesh = KindKit.LoadMesh(Path(pr, "mesh"), "params.mesh");
            if (mesh.vertexCount < 3 || mesh.subMeshCount != 1 || mesh.GetTopology(0) != MeshTopology.Triangles || mesh.GetIndexCount(0) < 3)
                throw new RecipeError("params.mesh", "삼각형으로 된 단일 서브메시가 필요하다");
            if (!mesh.HasVertexAttribute(VertexAttribute.Normal) || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0)
                || mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) < 2)
                throw new RecipeError("params.mesh", "노멀과 UV0가 필요하다");
            if (!mesh.isReadable) throw new RecipeError("params.mesh", "비인스턴스 메시 입자용으로 Read/Write를 켠다");
            var path = Path(pr, "materialAsset");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null || mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader")
                throw new RecipeError("params.materialAsset", $"'{path}'의 재질 또는 셰이더가 없다");

            bool custom = pr["custom1"] != null || pr["custom2"] != null;
            if (mat.shader.name == "VFX/Essential")
            {
                bool keyword = mat.IsKeywordEnabled("_USECUSTOMDATA_ON");
                if (keyword != (mat.GetFloat("_UseCustomData") > 0.5f) || (custom && !keyword))
                    throw new RecipeError("params.materialAsset", "Essential 재질의 Enable Custom Data와 셰이더 키워드를 함께 켠다");
                custom = keyword;
                if (mat.GetFloat("_Diff1UVMode") == 1 && (!custom || !mesh.HasVertexAttribute(VertexAttribute.TexCoord1)))
                    throw new RecipeError("params.mesh", "Essential에서 UV2를 읽으려면 두 번째 UV와 Enable Custom Data가 필요하다");
            }

            var size = pr["sizeKeys"] != null ? Channel(pr["sizeKeys"], "params.sizeKeys", true) : new Curve(1);
            var cd1 = Channels(pr["custom1"], "params.custom1");
            var cd2 = Channels(pr["custom2"], "params.custom2");
            if (ps == null) return;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.sharedMaterial = mat;
            r.alignment = ParticleSystemRenderSpace.Local;
            r.enableGPUInstancing = false;
            var data = ps.customData;
            data.enabled = custom;
            if (custom)
            {
                SetData(data, ParticleSystemCustomData.Custom1, cd1);
                SetData(data, ParticleSystemCustomData.Custom2, cd2);
            }
            r.SetActiveVertexStreams(custom ? DataStreams : BaseStreams);
            if (pr["sizeKeys"] != null)
            {
                var m = ps.sizeOverLifetime;
                m.enabled = true;
                m.size = size;
            }
            KindKit.Spin(ps, pr, meshY: true);
        }

        public void Build(LayerSpec layer, BuildContext ctx, ParticleSystem ps) => Validate(layer, ps);
    }
}
