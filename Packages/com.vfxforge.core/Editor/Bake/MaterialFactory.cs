using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VfxForge.Editor
{
    /// 재질 프리셋 → Material. 설정(profile.materials)의 같은 이름이 기본을 덮는다.
    public static class MaterialFactory
    {
        static readonly Dictionary<string, (string shader, string blend)> Builtin = new Dictionary<string, (string, string)>
        {
            ["alpha"] = ("VfxForge/Particle", "alpha"),
            ["add"] = ("VfxForge/Particle", "add"),
            ["premul"] = ("VfxForge/Particle", "premul"),
            ["multiply"] = ("VfxForge/Particle", "multiply"),
            ["arc-light"] = ("VfxForge/Arc", "add"),
            ["arc-ink"] = ("VfxForge/Arc", "premul"),
            // 호가 아닌 겹의 빛/먹 짝: 모습의 style이 고른다(LookApply)
            ["particle-light"] = ("VfxForge/Particle", "add"),
            ["particle-ink"] = ("VfxForge/Particle", "premul"),
            ["distort"] = ("VfxForge/Distort", "alpha"),
            // 입체 조각(돌·파편): 빛을 받는 불투명 재질. 조각 색은 꼭짓점 색으로 곱한다.
            ["lit"] = ("Universal Render Pipeline/Particles/Simple Lit", "opaque"),
            // 얼음: 색 띠·프레넬 불투명도·속 금·굴절·반짝임(crystal 겹, shape 겹에 입혀도 된다)
            ["ice"] = ("VfxForge/Ice", "premul"),
        };
        static readonly string[] Blends = { "alpha", "add", "premul", "multiply" };

        /// 기본 프리셋 이름들.
        public static IEnumerable<string> Names => Builtin.Keys;

        /// 더하기로 섞는 프리셋인가(설정이 덮은 blend까지 본다).
        public static bool IsAdditive(string preset, Profile p)
        {
            if (string.IsNullOrEmpty(preset)) return false;
            if (p != null && p.materials.TryGetValue(preset, out var c) && !string.IsNullOrEmpty(c.blend)) return c.blend == "add";
            return Builtin.TryGetValue(preset, out var b) && b.blend == "add";
        }

        /// 재질을 안 적은 겹이 쓰는 프리셋(종류의 기본). 모르면 null.
        public static string DefaultPreset(string kind, JObject pr)
        {
            switch (kind)
            {
                case "flash": case "shape": return "add";
                case "burst": return pr?["mesh"] == null || pr["mesh"].Type == JTokenType.Null ? "add" : "lit";
                default: return null;
            }
        }

        public static bool Has(string preset, Profile p) => p.materials.ContainsKey(preset) || Builtin.ContainsKey(preset);

        public static Material Create(string preset, Profile p)
        {
            string shaderName, blend;
            MaterialPreset custom = null;
            if (p.materials.TryGetValue(preset, out custom))
            {
                var hasBase = Builtin.TryGetValue(preset, out var b);
                shaderName = string.IsNullOrEmpty(custom.shader) ? (hasBase ? b.shader : "VfxForge/Particle") : custom.shader;
                blend = string.IsNullOrEmpty(custom.blend) ? (hasBase ? b.blend : "alpha") : custom.blend;
            }
            else if (Builtin.TryGetValue(preset, out var b2)) { shaderName = b2.shader; blend = b2.blend; }
            else throw new RecipeError("material", $"'{preset}' 재질 프리셋이 없다(기본: {string.Join(", ", Builtin.Keys)})");

            var shader = Shader.Find(shaderName) ?? throw new RecipeError("material", $"'{shaderName}' 셰이더가 없다");
            var m = new Material(shader) { name = preset };
            if (blend == "opaque") SetOpaque(m); else SetBlend(m, blend);
            if (custom != null)
            {
                foreach (var kv in custom.floats) m.SetFloat(kv.Key, kv.Value);
                foreach (var kv in custom.colors) m.SetColor(kv.Key, kv.Value);
                foreach (var k in custom.keywords) m.EnableKeyword(k);
            }
            return m;
        }

        /// URP 파티클 셰이더(Simple Lit)를 불투명으로: 깊이를 쓰고 Geometry 차례.
        public static void SetOpaque(Material m)
        {
            m.SetFloat("_Surface", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.One);
            m.SetFloat("_DstBlend", (float)BlendMode.Zero);
            m.SetFloat("_ZWrite", 1f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.1f);
            m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Opaque");
            m.renderQueue = (int)RenderQueue.Geometry;
        }

        public static void SetBlend(Material m, string blend)
        {
            BlendMode src, dst;
            switch (blend)
            {
                case "alpha": src = BlendMode.SrcAlpha; dst = BlendMode.OneMinusSrcAlpha; break;
                case "add": src = BlendMode.SrcAlpha; dst = BlendMode.One; break;
                case "premul": src = BlendMode.One; dst = BlendMode.OneMinusSrcAlpha; break;
                case "multiply": src = BlendMode.DstColor; dst = BlendMode.Zero; break;
                default: throw new RecipeError("material.blend", $"'{blend}'은 모르는 섞기({string.Join(", ", Blends)})");
            }
            m.SetFloat("_SrcBlend", (float)src);
            m.SetFloat("_DstBlend", (float)dst);
            m.SetFloat("_ZWrite", 0f);
            foreach (var b in Blends) m.DisableKeyword("_BLEND_" + b.ToUpperInvariant());
            m.EnableKeyword("_BLEND_" + blend.ToUpperInvariant());
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        /// 겹 params의 공통 재질 값: erode(bool), erodeSoft, erodeTiling, scroll[x,y], soft(m), camPush(m), intensity, headGlow, headWidth, tailFade, edgeFade, erodeSweep, warp, warpFreq, fadeByErode, tailCurve.
        public static void ApplyLayer(Material m, LayerSpec layer, Texture2D baseTex, Texture2D erodeTex)
        {
            var pr = layer.@params;
            if (baseTex != null) m.SetTexture("_BaseMap", baseTex);
            if (Bool(pr, "erode", false) && erodeTex != null)
            {
                m.EnableKeyword("_ERODE");
                m.SetTexture("_ErodeMap", erodeTex);
                float tiling = Num(pr, "erodeTiling", 1f);
                m.SetTextureScale("_ErodeMap", new Vector2(tiling, tiling));
                m.SetFloat("_ErodeSoft", Num(pr, "erodeSoft", 0.15f));
            }
            if (pr["scroll"] is JArray sc && sc.Count == 2)
            {
                m.EnableKeyword("_SCROLL");
                m.SetVector("_ScrollSpeed", new Vector4((float)sc[0], (float)sc[1], 0, 0));
            }
            float soft = Num(pr, "soft", 0f);
            if (soft > 0f) { m.EnableKeyword("_SOFT"); m.SetFloat("_SoftFade", soft); }
            if (pr["camPush"] != null) m.SetFloat("_CamPush", Num(pr, "camPush", 0f));
            float intensity = Num(pr, "intensity", 1f);
            if (!Mathf.Approximately(intensity, 1f)) m.SetColor("_BaseColor", Color.white * intensity);
            if (m.HasProperty("_Distort")) m.SetFloat("_Distort", Num(pr, "distort", 0.03f));
            if (m.HasProperty("_HeadGlow"))
            {
                m.SetFloat("_HeadGlow", Num(pr, "headGlow", 0f));
                m.SetFloat("_HeadWidth", Num(pr, "headWidth", 0.15f));
                m.SetFloat("_TailFade", Num(pr, "tailFade", 0.5f));
                m.SetFloat("_TailCurve", Mathf.Clamp(Num(pr, "tailCurve", 1f), 0.2f, 8f));
                m.SetFloat("_EdgeFade", Num(pr, "edgeFade", 0f));
                m.SetFloat("_ErodeSweep", Mathf.Clamp01(Num(pr, "erodeSweep", 0f)));
                m.SetFloat("_Warp", Mathf.Clamp(Num(pr, "warp", 0f), 0f, 0.5f));
                m.SetFloat("_WarpFreq", Num(pr, "warpFreq", 3f));
                m.SetFloat("_WarpSeed", Seed(layer.name));
                m.SetFloat("_FadeByErode", Mathf.Clamp01(Num(pr, "fadeByErode", 0f)));
            }
        }

        /// 겹 이름에서 고정된 노이즈 자리(0~97). 결 겹마다 다르게 일렁이게.
        static float Seed(string name)
        {
            uint h = 2166136261;
            foreach (char ch in name ?? "") { h ^= ch; h *= 16777619; }
            return (h % 9700) / 100f;
        }

        /// 얼음 재질 손잡이(crystal 겹·ice 재질 shape 겹). 기본값은 셰이더에 있고, 적은 것만 덮는다.
        public static readonly ParamDoc[] IceDocs =
        {
            new ParamDoc("iceDeep", "color", null, "얼음 심 색 [r, g, b](정면·두꺼운 곳). 기본 [0.03, 0.14, 0.36]"),
            new ParamDoc("iceBody", "color", null, "얼음 몸 색. 기본 [0.25, 0.62, 0.92]"),
            new ParamDoc("iceRim", "color", null, "테두리 색(1 넘으면 HDR). 기본 [0.82, 1.18, 1.2]"),
            new ParamDoc("iceFresnel", "number", null, "테두리 좁히기(프레넬 거듭제곱 1~6). 기본 2.5"),
            new ParamDoc("iceRimPower", "number", null, "테두리 세기(0~3). 기본 1.2"),
            new ParamDoc("iceAlpha", "number", null, "몸 불투명도(0.3~0.8). 기본 0.55"),
            new ParamDoc("iceAlphaFresnel", "number", null, "테두리에 더하는 불투명도(테두리가 비지 않게). 기본 0.45"),
            new ParamDoc("iceTiling", "vec2", null, "금·서리 그림 반복 [둘레 u, 높이 v]. 기본 [2, 3]"),
            new ParamDoc("iceInner", "number", null, "속 금·기포 세기(0~1.5). 기본 0.6"),
            new ParamDoc("iceInnerDepth", "vec2", null, "속 금 두 장의 깊이 [얕은, 깊은](음수 = 표면 아래). 기본 [-0.2, -1.0]"),
            new ParamDoc("iceCrack", "number", null, "겉금 자람 고정값(0~1). 결정 깨짐은 crystal의 crack·신호가 몬다. 기본 0"),
            new ParamDoc("iceRefract", "number", null, "뒤 화면 비틀기(0~0.05, 0이면 끔). URP 에셋 Opaque Texture가 켜져 있어야 한다. 기본 0.02"),
            new ParamDoc("iceSparkle", "number", null, "반짝임 세기(2~8). 기본 4"),
            new ParamDoc("iceSparkleCut", "number", null, "반짝임 문턱(0.9~0.99, 클수록 드물다). 기본 0.96"),
            new ParamDoc("iceGlow", "vec3", null, "속빛 [바탕, 갓 솟을 때 더함, 초당 가라앉음] = 바탕 + 더함·e^(−가라앉음·나이). 기본 [0.24, 1.4, 3.5]"),
            new ParamDoc("iceSweep", "vec3", null, "빛 쓸기 [시작 초, 걸리는 초, 세기](걸리는 초 0이면 끔). 기본 [0.15, 0.25, 1.5]"),
            new ParamDoc("iceFrost", "vec2", null, "서리 [덮임 0~1, 끝 서리 0~1]. 기본 [0, 0.3]"),
            new ParamDoc("iceFlash", "number", null, "태어날 때 하얗게 번쩍이는 초(조각은 0.035 = 두어 장). 기본 0"),
            new ParamDoc("iceFacet", "bool", null, "화면 미분 면 노멀(매끈한 메시도 각지게). shape 겹 기본 true, crystal 겹 기본 false(메시가 이미 각짐)"),
        };

        /// 얼음 재질에 겹 params를 옮긴다. facet·refract는 종류마다 기본이 다르다.
        public static void ApplyIce(Material m, JObject pr, bool facetDefault, float refractDefault)
        {
            m.SetTexture("_InnerMap", IceMap("T_IceCracks.png"));
            m.SetTexture("_CrackMap", IceMap("T_IceCracks.png"));
            m.SetTexture("_SparkleMap", IceMap("T_IceSparkle.png"));
            m.SetTexture("_FrostMap", IceMap("T_IceFrost.png"));
            void Col(string key, string prop) { if (pr[key] != null) m.SetColor(prop, Rgb(pr, key)); }
            void F(string key, string prop) { if (pr[key] != null) m.SetFloat(prop, Num(pr, key, 0f)); }
            Col("iceDeep", "_Deep"); Col("iceBody", "_Body"); Col("iceRim", "_Rim");
            F("iceFresnel", "_Fresnel"); F("iceRimPower", "_RimPow"); F("iceAlpha", "_Alpha"); F("iceAlphaFresnel", "_AlphaFresnel");
            F("iceCrack", "_CrackGrow"); F("iceSparkle", "_Sparkle"); F("iceSparkleCut", "_SparkleCut"); F("iceFlash", "_Flash");
            if (pr["iceTiling"] != null) { var t = Vec(pr, "iceTiling", 2); m.SetVector("_Tiling", new Vector4(t[0], t[1], 0, 0)); }
            var inner = m.GetVector("_InnerDepth");
            if (pr["iceInnerDepth"] != null) { var d = Vec(pr, "iceInnerDepth", 2); inner.x = d[0]; inner.y = d[1]; }
            if (pr["iceInner"] != null) inner.w = Num(pr, "iceInner", 0.6f);
            m.SetVector("_InnerDepth", inner);
            if (pr["iceGlow"] != null) { var g = Vec(pr, "iceGlow", 3); m.SetVector("_Glow", new Vector4(g[0], g[1], g[2], 0)); }
            if (pr["iceSweep"] != null) { var w = Vec(pr, "iceSweep", 3); var old = m.GetVector("_Sweep"); m.SetVector("_Sweep", new Vector4(w[0], w[1], w[2], old.w)); }
            if (pr["iceFrost"] != null) { var f = Vec(pr, "iceFrost", 2); m.SetVector("_Frost", new Vector4(f[0], f[1], 0, 0)); }
            float refract = Num(pr, "iceRefract", refractDefault);
            m.SetFloat("_Refract", refract);
            if (refract > 0f) m.EnableKeyword("_REFRACT"); else m.DisableKeyword("_REFRACT");
            if (Bool(pr, "iceFacet", facetDefault)) m.EnableKeyword("_FACET"); else m.DisableKeyword("_FACET");
            if (pr["camPush"] != null) m.SetFloat("_CamPush", Num(pr, "camPush", 0f));
        }

        /// 패키지 Textures의 얼음 그림(Tools~/art/patterns.py ice로 만든다). 자료 그림이라 선형·반복으로 맞춘다.
        public static Texture2D IceMap(string file)
        {
            var root = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(MaterialFactory).Assembly)?.assetPath ?? "Packages/com.vfxforge.core";
            var path = $"{root}/Textures/{file}";
            var ti = AssetImporter.GetAtPath(path) as TextureImporter
                ?? throw new RecipeError("material", $"얼음 그림이 없다: {path} (python Tools~/art/patterns.py ice --out <패키지>/Textures)");
            if (ti.sRGBTexture || ti.wrapMode != TextureWrapMode.Repeat)
            {
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color Rgb(JObject pr, string key)
        {
            var v = Vec(pr, key, 3);
            return new Color(v[0], v[1], v[2], 1f);
        }

        static float[] Vec(JObject pr, string key, int n)
        {
            if (!(pr[key] is JArray a) || a.Count != n) throw new RecipeError("params." + key, $"숫자 {n}개 [..]여야 한다");
            var o = new float[n];
            for (int i = 0; i < n; i++) o[i] = RecipeLoader.Num(a[i], $"params.{key}[{i}]", 0f);
            return o;
        }

        public static float Num(JObject pr, string key, float def) => RecipeLoader.Num(pr[key], "params." + key, def);
        public static bool Bool(JObject pr, string key, bool def) =>
            pr[key] == null ? def : pr[key].Type == JTokenType.Boolean ? (bool)pr[key] : throw new RecipeError("params." + key, "true나 false여야 한다");
    }
}
