using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    public class FixReport
    {
        public int materials, models, audio;
        public List<string> notes = new List<string>();
    }

    /// 산 꾸러미에서 꺼낸 에셋 손보기(`vfx assets-fix --folder Assets/Bought/<꾸러미>`).
    /// 재질: URP를 모르는 셰이더(Standard·Legacy·Mobile·옛 CG 셰이더·빠진 셰이더) → URP Lit 또는 Particles/Unlit(텍스처·색·섞기 옮김).
    /// 모델: 뼈 이름이 사람 몸이면 Humanoid(아바타가 안 맞으면 되돌림). 소리: ogg·mp3 옆에 wav(우리 소리 도구는 wav만 읽는다).
    public static class AssetFix
    {
        const string Lit = "Universal Render Pipeline/Lit", Particles = "Universal Render Pipeline/Particles/Unlit";
        static readonly string[] LegacyPrefixes = { "Legacy Shaders/", "Mobile/", "Particles/", "Nature/", "Hidden/InternalErrorShader" };
        static readonly string[] LegacyNames = { "Standard", "Standard (Specular setup)", "Autodesk Interactive", "Sprites/Diffuse" };

        public static FixReport Fix(string folder)
        {
            folder = folder.TrimEnd('/');
            if (!AssetDatabase.IsValidFolder(folder)) throw new RecipeError("folder", $"'{folder}' 폴더가 없다(Assets/Bought/<꾸러미>)");
            var r = new FixReport();
            // 입자 렌더러가 쓰는 재질: 셰이더가 죽은 재질을 입자 셰이더로 돌릴지 가른다
            var particleMats = new HashSet<string>();
            foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g));
                if (go == null) continue;
                foreach (var pr in go.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    foreach (var pm in pr.sharedMaterials.Append(pr.trailMaterial))
                        if (pm != null) particleMats.Add(AssetDatabase.GetAssetPath(pm));
            }
            foreach (var g in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m != null && Material(m, r, particleMats.Contains(path))) { r.materials++; EditorUtility.SetDirty(m); }
            }
            AssetDatabase.SaveAssets();
            foreach (var g in AssetDatabase.FindAssets("t:Model", new[] { folder }))
                if (Model(AssetDatabase.GUIDToAssetPath(g), r)) r.models++;
            foreach (var g in AssetDatabase.FindAssets("t:AudioClip", new[] { folder }))
                if (Audio(AssetDatabase.GUIDToAssetPath(g), r)) r.audio++;
            return r;
        }

        // ---------- 재질 ----------

        // URP가 그리지 않는 내장 파이프라인 전용 패스(URP는 이것들을 분홍 오류로 그린다). 태그 없는 패스·SRPDefaultUnlit는 그린다.
        static readonly Regex BuiltinPass = new Regex(@"""LightMode""\s*=\s*""(ForwardBase|ForwardAdd|Always|PrepassBase|PrepassFinal|Deferred|Vertex|VertexLM|VertexLMRGBM|Meta)""", RegexOptions.IgnoreCase);

        /// URP가 그릴 수 있는 셰이더인가. 내장 Standard·Legacy·Mobile은 바꾼다(URP 변환기와 같다).
        /// 꾸러미 .shader는 Surface 셰이더(#pragma surface)이거나 내장 전용 LightMode 패스만 있으면 바꾸고,
        /// 조명 없는 CG/HLSL 셰이더(LightMode 없음)는 URP도 그리니 꾸러미가 만든 그대로 둔다(흐름·왜곡·깊이 같은 기능을 잃지 않게).
        static bool IsUrp(Shader s)
        {
            if (s == null || !s.isSupported || s.name == "Hidden/InternalErrorShader") return false;
            var n = s.name;
            if (n.StartsWith("Universal Render Pipeline/") || n.StartsWith("Shader Graphs/") || n.StartsWith("VfxForge/")) return true;
            if (LegacyNames.Contains(n) || LegacyPrefixes.Any(p => n.StartsWith(p))) return false;
            var path = AssetDatabase.GetAssetPath(s);
            if (path.EndsWith(".shadergraph")) return true;
            if (!path.EndsWith(".shader") || !File.Exists(path)) return true; // 모르는 내장 셰이더는 건드리지 않는다
            var src = File.ReadAllText(path);
            if (src.Contains("UniversalPipeline") || src.Contains("UniversalForward") || src.Contains("SRPDefaultUnlit")) return true;
            if (Regex.IsMatch(src, @"#pragma\s+surface\s")) return false;
            // 내장 전용 LightMode 패스가 있고, 태그 없는 패스가 하나도 없으면 URP에서 안 보인다
            int passes = Regex.Matches(src, @"(?<![A-Za-z_])Pass\s*\{").Count, builtin = BuiltinPass.Matches(src).Count;
            return builtin == 0 || passes > builtin;
        }

        /// 섞기: 0 알파, 1 미리곱, 2 더하기, 3 곱하기, −1 불투명.
        static int BlendOf(Shader s)
        {
            string n = s.name.ToLowerInvariant();
            var path = AssetDatabase.GetAssetPath(s);
            if (path.EndsWith(".shader") && File.Exists(path))
            {
                var m = Regex.Match(File.ReadAllText(path), @"Blend\s+(\w+)\s+(\w+)");
                if (m.Success)
                {
                    string a = m.Groups[1].Value, b = m.Groups[2].Value;
                    if (b == "One") return 2;
                    if (a == "DstColor" || (a == "Zero" && b == "SrcColor")) return 3;
                    if (a == "One" && b == "OneMinusSrcAlpha") return 1;
                    if (b == "OneMinusSrcAlpha") return 0;
                }
                return n.Contains("add") ? 2 : -1;
            }
            if (n.Contains("additive") || n.Contains("/add")) return 2;
            if (n.Contains("multiply")) return 3;
            if (n.Contains("premultiply")) return 1;
            if (n.Contains("alpha") || n.Contains("blend") || n.Contains("transparent") || n.Contains("particle")) return 0;
            return -1;
        }

        static readonly string[] MainNames = { "_MainTex", "_BaseMap", "_MainTexture", "_Albedo", "_Texture" };

        static Texture MainTex(Material m)
        {
            foreach (var p in MainNames)
                if (m.HasProperty(p) && m.GetTexture(p) != null) return m.GetTexture(p);
            foreach (var p in m.GetTexturePropertyNames())
                if (m.GetTexture(p) is Texture t && !p.ToLowerInvariant().Contains("bump") && !p.ToLowerInvariant().Contains("normal")) return t;
            return Saved(m).tex;
        }

        /// 셰이더가 죽은 재질도 파일에 남은 값은 읽힌다(m_SavedProperties): 주 텍스처(이름 순 → 노멀 아닌 첫 것)와 색.
        static (Texture tex, Color? color) Saved(Material m)
        {
            var so = new SerializedObject(m);
            Texture tex = null; int best = int.MaxValue;
            var envs = so.FindProperty("m_SavedProperties.m_TexEnvs");
            for (int i = 0; envs != null && i < envs.arraySize; i++)
            {
                var e = envs.GetArrayElementAtIndex(i);
                var name = e.FindPropertyRelative("first").stringValue;
                if (!(e.FindPropertyRelative("second.m_Texture").objectReferenceValue is Texture t)) continue;
                var low = name.ToLowerInvariant();
                if (low.Contains("bump") || low.Contains("normal")) continue;
                int rank = System.Array.IndexOf(MainNames, name); if (rank < 0) rank = MainNames.Length + i;
                if (rank < best) { best = rank; tex = t; }
            }
            Color? color = null;
            var cols = so.FindProperty("m_SavedProperties.m_Colors");
            for (int i = 0; cols != null && i < cols.arraySize; i++)
            {
                var e = cols.GetArrayElementAtIndex(i);
                var name = e.FindPropertyRelative("first").stringValue;
                if (name == "_TintColor" || name == "_Color" || name == "_BaseColor") { color = e.FindPropertyRelative("second").colorValue; if (name != "_BaseColor") break; }
            }
            return (tex, color);
        }

        static bool Material(Material m, FixReport r, bool usedByParticles)
        {
            var old = m.shader;
            if (IsUrp(old)) return false;
            string oldName = old != null ? old.name : "(없음)";
            // 셰이더가 없거나 죽었으면 섞기를 모른다: 입자가 쓰면 알파 섞기 입자 셰이더, 아니면 Lit
            bool broken = old == null || old.name == "Hidden/InternalErrorShader" || !old.isSupported;
            int blend = broken ? (usedByParticles ? 0 : -1) : BlendOf(old);
            var tex = MainTex(m);
            var scale = m.HasProperty("_MainTex") ? m.GetTextureScale("_MainTex") : Vector2.one;
            var offset = m.HasProperty("_MainTex") ? m.GetTextureOffset("_MainTex") : Vector2.zero;
            bool tint = m.HasProperty("_TintColor");
            var color = tint ? m.GetColor("_TintColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : broken ? Saved(m).color ?? Color.white : Color.white;
            if (tint && oldName.StartsWith("Legacy Shaders/Particles")) { color.r *= 2f; color.g *= 2f; color.b *= 2f; color.a = Mathf.Min(1f, color.a * 2f); }
            var bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
            var emitMap = m.HasProperty("_EmissionMap") ? m.GetTexture("_EmissionMap") : null;
            var emit = m.HasProperty("_EmissionColor") ? m.GetColor("_EmissionColor") : Color.black;
            bool cutout = oldName.ToLowerInvariant().Contains("cutout");
            float cutoff = m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff") : 0.5f;
            float smooth = m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0.3f;
            float metal = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f;

            bool particles = blend >= 0;
            m.shader = Shader.Find(particles ? Particles : Lit);
            m.SetTexture("_BaseMap", tex);
            m.SetTextureScale("_BaseMap", scale);
            m.SetTextureOffset("_BaseMap", offset);
            m.SetColor("_BaseColor", color);
            if (particles) Transparent(m, blend);
            else
            {
                m.SetFloat("_Smoothness", smooth);
                m.SetFloat("_Metallic", metal);
                if (bump != null) { m.SetTexture("_BumpMap", bump); m.EnableKeyword("_NORMALMAP"); }
                if (emitMap != null || emit.maxColorComponent > 0.01f)
                {
                    m.SetTexture("_EmissionMap", emitMap);
                    m.SetColor("_EmissionColor", emit);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                }
                Opaque(m);
            }
            if (cutout)
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", cutoff);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = 2450;
            }
            r.notes.Add($"{AssetDatabase.GetAssetPath(m)}: {oldName} → {m.shader.name}{(particles ? $" (섞기 {new[] { "알파", "미리곱", "더하기", "곱하기" }[blend]})" : "")}");
            return true;
        }

        static void Opaque(Material m)
        {
            m.SetFloat("_Surface", 0f);
            m.SetFloat("_SrcBlend", 1f); m.SetFloat("_DstBlend", 0f);
            m.SetFloat("_SrcBlendAlpha", 1f); m.SetFloat("_DstBlendAlpha", 0f);
            m.SetFloat("_ZWrite", 1f);
            m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = -1;
        }

        static void Transparent(Material m, int blend)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", blend);
            m.SetFloat("_ZWrite", 0f);
            var (src, dst) = blend switch
            {
                1 => (UnityEngine.Rendering.BlendMode.One, UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha),
                2 => (UnityEngine.Rendering.BlendMode.SrcAlpha, UnityEngine.Rendering.BlendMode.One),
                3 => (UnityEngine.Rendering.BlendMode.DstColor, UnityEngine.Rendering.BlendMode.Zero),
                _ => (UnityEngine.Rendering.BlendMode.SrcAlpha, UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha),
            };
            m.SetFloat("_SrcBlend", (float)src); m.SetFloat("_DstBlend", (float)dst);
            m.SetFloat("_SrcBlendAlpha", (float)(blend == 3 ? UnityEngine.Rendering.BlendMode.Zero : UnityEngine.Rendering.BlendMode.One));
            m.SetFloat("_DstBlendAlpha", (float)dst);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (blend == 1) m.EnableKeyword("_ALPHAPREMULTIPLY_ON"); else m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            if (blend == 3) m.EnableKeyword("_ALPHAMODULATE_ON"); else m.DisableKeyword("_ALPHAMODULATE_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = 3000;
        }

        // ---------- 모델 ----------

        static readonly string[][] HumanBones =
        {
            new[] { "hips", "pelvis" }, new[] { "spine" }, new[] { "head" },
            new[] { "upperarm", "upper_arm", "arm_l", "leftarm", "l_arm", "arm.l" },
            new[] { "thigh", "upleg", "upperleg", "leg_l", "leftupleg", "l_thigh" },
        };
        // Biped 뼈대는 용·짐승에도 쓰인다(DesertDragon: Biped + Tail·Wing). 이런 뼈가 있으면 사람이 아니다
        static readonly string[] NotHuman = { "tail", "wing", "tentacle" };

        static bool Model(string path, FixReport r)
        {
            if (!(AssetImporter.GetAtPath(path) is ModelImporter mi) || mi.animationType == ModelImporterAnimationType.Human) return false;
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) return false;
            var names = root.GetComponentsInChildren<Transform>(true).Select(t => t.name.ToLowerInvariant().Replace(" ", "")).ToList();
            if (!HumanBones.All(alts => names.Any(n => alts.Any(n.Contains)))) return false;
            if (names.Any(n => NotHuman.Any(n.Contains))) return false;
            var before = mi.animationType;
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.SaveAndReimport();
            var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                mi.animationType = before;
                mi.SaveAndReimport();
                r.notes.Add($"{path}: 사람 뼈 이름이지만 Humanoid 아바타가 안 맞아 그대로 둔다");
                return false;
            }
            r.notes.Add($"{path}: Humanoid");
            return true;
        }

        // ---------- 소리 ----------

        static bool Audio(string path, FixReport r)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".ogg" && ext != ".mp3") return false;
            var wav = Path.ChangeExtension(path, ".wav");
            if (File.Exists(wav)) return false;
            if (AssetImporter.GetAtPath(path) is AudioImporter ai && ai.defaultSampleSettings.loadType != AudioClipLoadType.DecompressOnLoad)
            {
                var s = ai.defaultSampleSettings;
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                ai.defaultSampleSettings = s;
                ai.SaveAndReimport();
            }
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null || clip.samples == 0 || !clip.LoadAudioData()) { r.notes.Add($"{path}: 소리를 못 풀었다"); return false; }
            var data = new float[clip.samples * clip.channels];
            if (!clip.GetData(data, 0)) { r.notes.Add($"{path}: 소리를 못 읽었다"); return false; }
            WriteWav(wav, data, clip.channels, clip.frequency);
            AssetDatabase.ImportAsset(wav);
            r.notes.Add($"{wav}: {clip.length:0.00}초 {clip.channels}ch {clip.frequency}Hz");
            return true;
        }

        static void WriteWav(string path, float[] data, int channels, int rate)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                int bytes = data.Length * 2;
                w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
                w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)channels);
                w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
                w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                foreach (var v in data) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767));
            }
        }
    }
}
