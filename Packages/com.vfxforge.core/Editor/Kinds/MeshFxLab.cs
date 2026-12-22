using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// 선택 설치한 Mesh Lab의 생성기와 VFX/Essential을 한 번에 준비한다.
    /// 실제 겹은 .asset과 .mat만 참조하므로 게임과 패키지 컴파일에 Lab의 어셈블리 의존성이 없다.
    public static class MeshFxLab
    {
        public const string Folder = "Assets/VfxForge/Art/ForgeLab";
        public const string Template = "Packages/com.pudinkiller.vfx-mesh-lab/Editor/Presets/Templates/Slash.asset";
        const string Label = "VfxForge-IceSlash";
        const string Art = "Assets/VfxForge/Art/";

        [MenuItem("Tools/VfxForge/Mesh Lab/Build Ice Slash")]
        public static void BuildIceSlash() => Bake(Folder);

        static FieldInfo Field(object obj, string name) => obj.GetType().GetField(name)
            ?? throw new RecipeError("meshLab", $"Mesh Lab 공개 필드가 다르다({obj.GetType().Name}.{name})");

        /// Optional editor-only adapter. The installed presets are never edited in place.
        public static Mesh GenerateTemplate(string name, float scale = 1f)
        {
            if (name!="Slash" && name!="Fan" && name!="Spiral")
                throw new RecipeError("meshLab.template","Slash, Fan, Spiral 중 하나를 선택한다");
            if (!(scale>0 && scale<=100)) throw new RecipeError("meshLab.scale","0 초과 100 이하 배율이 필요하다");
            string path=Template.Replace("/Slash.asset","/"+name+".asset");
            var source=AssetDatabase.LoadMainAssetAtPath(path);
            if (!source) throw new RecipeError("meshLab.template","Mesh Lab 프리셋이 없다. "+path);
            var preset=Object.Instantiate(source);
            Mesh mesh=null;
            try
            {
                var type=preset.GetType().Assembly.GetType("PudinKiller.VFXMeshLab.Editor.VFXMeshBuilder");
                var method=type?.GetMethod("Build",BindingFlags.Static|BindingFlags.Public)
                    ?? throw new RecipeError("meshLab","VFXMeshBuilder.Build API가 필요하다");
                var recipe=Field(preset,"recipe").GetValue(preset);
                var output=Field(recipe,"output").GetValue(recipe);
                Field(output,"readWriteEnabled").SetValue(output,true);
                var result=method.Invoke(null,new[]{recipe});
                mesh=Field(result,"mesh").GetValue(result) as Mesh;
                if (!mesh || !mesh.isReadable || mesh.vertexCount<3 || mesh.subMeshCount!=1 ||
                    mesh.GetIndexCount(0)<3 || mesh.normals.Length!=mesh.vertexCount || mesh.uv.Length!=mesh.vertexCount)
                    throw new RecipeError("meshLab.template",name+"의 정점, 노멀 또는 UV0가 올바르지 않다");
                if (scale!=1)
                {
                    var v=mesh.vertices;
                    for (int i=0;i<v.Length;i++) v[i]*=scale;
                    mesh.vertices=v;
                    mesh.RecalculateBounds();
                }
                mesh.name=name;
                return mesh;
            }
            catch
            {
                if (mesh && !AssetDatabase.Contains(mesh)) Object.DestroyImmediate(mesh);
                throw;
            }
            finally { Object.DestroyImmediate(preset); }
        }

        [MenuItem("Tools/VfxForge/Mesh Lab/Build Array Presets")]
        public static void BakeArrayPresets()
        {
            var args=Environment.GetCommandLineArgs();
            int option=Array.IndexOf(args,"-meshPreset");
            if (option==args.Length-1) throw new RecipeError("meshLab.template","-meshPreset 뒤에 이름이 필요하다");
            string[] templates=option<0 ? new[]{"Slash","Fan","Spiral"} : new[]{args[option+1]};
            TextureCache.EnsureFolder(Folder);
            using var batch=new GeneratedAssetBatch("VfxForge-MeshLabPresets");
            foreach (var name in templates)
            {
                var mesh=GenerateTemplate(name);
                try
                {
                    var output=batch.Save(mesh,Folder+"/"+name+".asset");
                    Debug.Log($"VfxForge Mesh Lab · {name} · {output.vertexCount} vertices");
                }
                finally { if (mesh && !AssetDatabase.Contains(mesh)) Object.DestroyImmediate(mesh); }
            }
            batch.Commit();
        }

        static Mesh Shell()
        {
            var source = AssetDatabase.LoadMainAssetAtPath(Template);
            if (!source) throw new RecipeError("meshLab", $"선택 패키지 com.pudinkiller.vfx-mesh-lab의 Slash 프리셋이 없다({Template})");
            // 설치본의 절차적 메시 생성 API를 호출한다. 기본 프리셋은 절대 변경하지 않는다.
            var preset = Object.Instantiate(source);
            try
            {
                var builder = preset.GetType().Assembly.GetType("PudinKiller.VFXMeshLab.Editor.VFXMeshBuilder");
                var build = builder?.GetMethod("Build", BindingFlags.Static | BindingFlags.Public)
                    ?? throw new RecipeError("meshLab", "Mesh Lab의 VFXMeshBuilder.Build API가 필요하다");
                var recipe = Field(preset, "recipe").GetValue(preset);
                var shape = Field(recipe, "shape").GetValue(recipe);
                var output = Field(recipe, "output").GetValue(recipe);
                void Set(string name, object value) => Field(shape, name).SetValue(shape, value);
                // 손잡이가 원점인 168도 호. 얇은 꼬리에서 날 끝까지 폭을 달리하고, 양쪽 면을 바깥 날에서 잇는다.
                Set("radius", 1.8f);
                Set("innerRadius", .94f);
                Set("angleOffset", 6f);
                Set("arcDegrees", 168f);
                Set("radialSegments", 88);
                Set("widthSegments", 9);
                Set("mirrorArcAcrossShapePlane", true);
                Set("pivot", Enum.Parse(Field(shape, "pivot").FieldType, "Custom"));
                Set("arcWidthOrigin", Enum.Parse(Field(shape, "arcWidthOrigin").FieldType, "OuterRim"));
                Set("arcWidthCurve", new AnimationCurve(new Keyframe(0, 0), new Keyframe(.16f, .47f),
                    new Keyframe(.56f, .83f), new Keyframe(.78f, 1), new Keyframe(1, 0)));
                Set("radialElevationCurve", new AnimationCurve(new Keyframe(0, .015f), new Keyframe(.4f, .14f),
                    new Keyframe(.78f, .068f), new Keyframe(1, 0)));
                // 셰이더의 양면 렌더링을 쓰므로 겹치는 뒷면 삼각형을 추가하지 않는다.
                Field(output, "doubleSided").SetValue(output, false);
                Field(output, "readWriteEnabled").SetValue(output, true);
                var result = build.Invoke(null, new[] { recipe });
                var mesh = Field(result, "mesh").GetValue(result) as Mesh;
                if (!mesh) throw new RecipeError("meshLab", $"Mesh Lab 생성 실패. {Field(result, "error").GetValue(result)}");
                mesh.name = "IceSlash";
                // Slash의 V축은 안쪽에서 날 끝으로 향한다. 거울면 양쪽을 같은 폭 기준으로 칠해
                // 회전 중 아주 얇게 보일 때에도 날과 푸른 몸통을 분리한다.
                var colors = new Color32[mesh.vertexCount];
                var uv = mesh.uv;
                for (int i = 0; i < colors.Length; i++)
                {
                    float v = uv[i].y;
                    var body = Color.Lerp(new Color(.05f, .17f, .61f, .35f), new Color(.24f, .67f, 1f, .94f), v);
                    colors[i] = Color.Lerp(body, Color.white, Mathf.SmoothStep(0f, 1f, (v - .66f) / .23f));
                }
                mesh.colors32 = colors;
                return mesh;
            }
            finally { Object.DestroyImmediate(preset); }
        }

        static Texture2D Texture(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(Art + name + ".png")
            ?? throw new RecipeError("materialAsset", $"필요한 기존 텍스처가 없다({Art}{name}.png)");

        static Material Frost()
        {
            var shader = Shader.Find("VFX/Essential");
            if (!shader || shader.FindPropertyIndex("_DissolveRangeCoord") < 0 || shader.FindPropertyIndex("_UseCustomData") < 0)
                throw new RecipeError("materialAsset", "VFX Essential Shader 1.0의 Shaders 및 Editor 폴더를 Assets에 설치한다");
            var streak = Texture("T_SlashStreak");
            var erode = Texture("T_Erode");
            var mat = new Material(shader) { name = "IceSlash" };
            mat.SetTexture("_DiffuseTex1", streak);
            mat.SetFloat("_EmissionScaler", 1.52f);
            mat.SetColor("_ColorRGBA", new Color(.22f, .76f, 1f, .94f));
            // _Time 대신 입자 나이별 CD1.x와 CD2.x/동일 씨앗 텍스처를 사용한다. 느려짐과 정지에도 같은 결을 유지한다.
            mat.SetFloat("_UseCustomData", 1);
            mat.EnableKeyword("_USECUSTOMDATA_ON");
            mat.SetFloat("_DissolveOn", 1);
            mat.EnableKeyword("_DISSOLVEON_ON");
            mat.SetTexture("_DissolveTex", erode);
            mat.SetTextureScale("_DissolveTex", new Vector2(2.75f, .83f));
            mat.SetFloat("_DissolveBlendType", 2);
            mat.DisableKeyword("_DISSOLVEBLENDTYPE_ADD");
            mat.EnableKeyword("_DISSOLVEBLENDTYPE_TINT");
            mat.SetFloat("_DissolveEdgeRange", .036f);
            mat.SetColor("_DissolveEdgeColor", new Color(.49f, 1.2f, 1.68f, .9f));
            mat.SetFloat("_SmoothIntensityCustom2y", .024f);
            mat.SetFloat("_NoiseTexOn", 1);
            mat.EnableKeyword("_NOISETEXON_ON");
            mat.SetTexture("_NoiseTex", erode);
            mat.SetTextureScale("_NoiseTex", new Vector2(4.6f, 1.3f));
            mat.SetFloat("_NoiseIntensityCustom2z", .068f);
            mat.SetFloat("_NoiseDirection", 75f);
            mat.SetFloat("_NoiseTargets", 1);
            return mat;
        }

        static T Existing<T>(string path) where T : Object
        {
            var current = AssetDatabase.LoadMainAssetAtPath(path);
            if (!current && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return null;
            if (!(current is T asset) || !AssetDatabase.GetLabels(current).Contains(Label))
                throw new RecipeError("meshLab", $"직접 만든 파일을 덮어쓸 수 없다({path})");
            return asset;
        }

        static void Write(Object src, Object saved, string path)
        {
            if (saved)
            {
                EditorUtility.CopySerialized(src, saved);
                EditorUtility.SetDirty(saved);
            }
            else
            {
                AssetDatabase.CreateAsset(src, path);
                AssetDatabase.SetLabels(src, new[] { Label });
            }
        }

        public static void Bake(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !folder.StartsWith("Assets/", StringComparison.Ordinal) ||
                folder.Contains("\\") || folder.Split('/').Any(p => string.IsNullOrWhiteSpace(p) || p == ".." || p == "."))
                throw new RecipeError("meshLab", "출력 폴더는 Assets/ 아래에 둔다");
            string path = folder + "/IceSlash";
            var oldMesh = Existing<Mesh>(path + ".asset");
            var oldMat = Existing<Material>(path + ".mat");
            Mesh mesh = null;
            Material mat = null;
            try
            {
                mesh = Shell();
                mat = Frost();
                TextureCache.EnsureFolder(folder);
                Write(mesh, oldMesh, path + ".asset");
                Write(mat, oldMat, path + ".mat");
                AssetDatabase.SaveAssets();
                Debug.Log($"VfxForge Mesh Lab · {path} (.asset, .mat) · {mesh.vertexCount} vertices · {mesh.bounds} · {mat.shader.name}");
            }
            finally
            {
                if (mesh && !AssetDatabase.Contains(mesh)) Object.DestroyImmediate(mesh);
                if (mat && !AssetDatabase.Contains(mat)) Object.DestroyImmediate(mat);
            }
        }
    }
}
