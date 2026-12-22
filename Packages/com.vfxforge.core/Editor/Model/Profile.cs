using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    public class CameraPreset
    {
        public float pitch = 56f, yaw = 0f, distance = 16f, fov = 38f;
        public Vector3 target = new Vector3(0f, 1f, 0f);
    }

    public class GroundSpec
    {
        public string material;
        public Color color = new Color(0.3f, 0.24f, 0.18f);
        public float bar = 1.8f, grid = 10f;
    }

    public class MaterialPreset
    {
        public string shader, blend; // 비면 같은 이름의 기본 프리셋(없으면 Particle·alpha)을 따른다
        public Dictionary<string, float> floats = new Dictionary<string, float>();
        public Dictionary<string, Color> colors = new Dictionary<string, Color>();
        public string[] keywords = new string[0];
    }

    /// 게임마다 하나. Assets/VfxForge/profile.json. 없는 항목은 기본값.
    public class Profile
    {
        public string recipes = "Assets/VfxForge/Recipes", output = "Assets/VfxForge/Baked", outputPrefix = "Recipe_",
            work = "Assets/VfxForge/_Work", textures = "Assets/VfxForge/Textures", refs = "Assets/VfxForge/Refs",
            rules = "Assets/VfxForge/RULES.md",
            rigs = "Assets/VfxForge/Rigs", motions = "Assets/VfxForge/Motions", sets = "Assets/VfxForge/Sets", looks = "Assets/VfxForge/Looks",
            stages = "Assets/VfxForge/Stages", styles = "Assets/VfxForge/Styles", art = "Assets/VfxForge/Art",
            archetypes = "Assets/VfxForge/Archetypes", approvals = "Assets/VfxForge/Approvals", scenes = "Assets/VfxForge/Scenes",
            sounds = "Assets/VfxForge/Sounds";
        public Dictionary<string, Color> palette = new Dictionary<string, Color>
        {
            ["White"] = Color.white, ["Black"] = Color.black, ["Gray"] = new Color(0.5f, 0.5f, 0.5f),
        };
        public Dictionary<string, CameraPreset> cameras = new Dictionary<string, CameraPreset> { ["game"] = new CameraPreset() };
        public string defaultCamera = "game";
        public GroundSpec ground = new GroundSpec();
        public string backdrop, volume, previewPost;
        /// 미리보기 카메라 바탕색(바닥 너머).
        public Color sky = new Color(0.12f, 0.12f, 0.12f, 1f);
        /// 영상·소리 도구. 비면 ffmpeg은 환경변수 VFXFORGE_FFMPEG, 그다음 "ffmpeg"; python은 "python".
        public string ffmpeg, python;
        /// 배경 프리팹 안에서 시퀀서·bind가 끄는 이름들(대본에 hideInBackdrop이 없을 때). 배경에 굳은 사람·칼이 있을 때.
        public string[] backdropHide;
        public int rendererIndex = -1;
        public float vanishTolerance = 0.3f, afterPostExposure = 1f;
        public Dictionary<string, MaterialPreset> materials = new Dictionary<string, MaterialPreset>();
        public float[] times = { -0.05f, 0f, 0.05f, 0.1f, 0.2f, 0.35f, 0.5f, 0.8f };
        public int cellW = 400, cellH = 250, perLine = 4;
        /// 해시에 넣는 원문(읽은 그대로).
        public string json = "{}";

        /// 얕은 복사(ground는 따로). 무대만 바꿔 쓸 때.
        public Profile Clone()
        {
            var c = (Profile)MemberwiseClone();
            c.ground = new GroundSpec { material = ground.material, color = ground.color, bar = ground.bar, grid = ground.grid };
            return c;
        }

        public CameraPreset Camera(string name) =>
            cameras.TryGetValue(string.IsNullOrEmpty(name) ? defaultCamera : name, out var c) ? c
            : throw new RecipeError("camera", $"'{name}' 카메라가 설정에 없다({string.Join(", ", cameras.Keys)})");
    }

    public static class ProfileLoader
    {
        public const string RelPath = "Assets/VfxForge/profile.json";

        public static Profile Load(string projectRoot, List<string> warnings)
        {
            var path = Path.Combine(projectRoot, RelPath);
            return File.Exists(path) ? FromJson(File.ReadAllText(path), warnings) : new Profile();
        }

        public static Profile FromJson(string json, List<string> warnings)
        {
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Exception e) { throw new RecipeError("profile", e.Message); }
            var p = new Profile { json = o.ToString(Newtonsoft.Json.Formatting.None) };
            p.recipes = S(o, "recipes", p.recipes);
            p.output = S(o, "output", p.output);
            p.outputPrefix = S(o, "outputPrefix", p.outputPrefix);
            p.work = S(o, "work", p.work);
            p.textures = S(o, "textures", p.textures);
            p.refs = S(o, "refs", p.refs);
            p.rules = S(o, "rules", p.rules);
            p.rigs = S(o, "rigs", p.rigs);
            p.motions = S(o, "motions", p.motions);
            p.sets = S(o, "sets", p.sets);
            p.looks = S(o, "looks", p.looks);
            p.stages = S(o, "stages", p.stages);
            p.styles = S(o, "styles", p.styles);
            p.art = S(o, "art", p.art);
            p.archetypes = S(o, "archetypes", p.archetypes);
            p.approvals = S(o, "approvals", p.approvals);
            p.scenes = S(o, "scenes", p.scenes);
            p.sounds = S(o, "sounds", p.sounds);
            p.backdrop = S(o, "backdrop", null);
            p.volume = S(o, "volume", null);
            p.previewPost = S(o, "previewPost", null);
            if (o["sky"] != null) p.sky = Col(o["sky"], "sky");
            p.ffmpeg = S(o, "ffmpeg", null);
            p.python = S(o, "python", null);
            if (o["backdropHide"] != null)
            {
                if (!(o["backdropHide"] is JArray bh) || bh.Any(x => x.Type != JTokenType.String)) throw new RecipeError("backdropHide", "이름 문자열 목록이어야 한다");
                p.backdropHide = bh.Select(x => (string)x).ToArray();
            }
            p.defaultCamera = S(o, "defaultCamera", p.defaultCamera);
            p.rendererIndex = (int)F(o["rendererIndex"], "rendererIndex", p.rendererIndex);
            p.vanishTolerance = F(o["vanishTolerance"], "vanishTolerance", p.vanishTolerance);
            p.afterPostExposure = F(o["afterPostExposure"], "afterPostExposure", p.afterPostExposure);
            p.cellW = (int)F(o["cellW"], "cellW", p.cellW);
            p.cellH = (int)F(o["cellH"], "cellH", p.cellH);
            p.perLine = (int)F(o["perLine"], "perLine", p.perLine);
            if (o["times"] is JArray ta) p.times = ta.Select((t, i) => F(t, $"times[{i}]", 0)).ToArray();
            if (o["palette"] is JObject pal)
                foreach (var prop in pal.Properties()) p.palette[prop.Name] = Col(prop.Value, "palette." + prop.Name);
            if (o["cameras"] is JObject cams)
                foreach (var prop in cams.Properties())
                {
                    var c = p.cameras.TryGetValue(prop.Name, out var ex) ? ex : new CameraPreset();
                    var co = prop.Value as JObject ?? throw new RecipeError("cameras." + prop.Name, "객체여야 한다");
                    string cp = "cameras." + prop.Name;
                    c.pitch = F(co["pitch"], cp + ".pitch", c.pitch);
                    c.yaw = F(co["yaw"], cp + ".yaw", c.yaw);
                    c.distance = F(co["distance"], cp + ".distance", c.distance);
                    c.fov = F(co["fov"], cp + ".fov", c.fov);
                    if (co["target"] != null) c.target = RecipeLoader.Vec(co["target"], cp + ".target");
                    p.cameras[prop.Name] = c;
                }
            if (o["ground"] is JObject g)
            {
                p.ground.material = S(g, "material", null);
                if (g["color"] != null) p.ground.color = Col(g["color"], "ground.color");
                p.ground.bar = F(g["bar"], "ground.bar", p.ground.bar);
                p.ground.grid = F(g["grid"], "ground.grid", p.ground.grid);
            }
            if (o["materials"] is JObject mats)
                foreach (var prop in mats.Properties())
                {
                    var mo = prop.Value as JObject ?? throw new RecipeError("materials." + prop.Name, "객체여야 한다");
                    var m = new MaterialPreset { shader = S(mo, "shader", null), blend = S(mo, "blend", null) };
                    if (mo["floats"] is JObject fl) foreach (var f in fl.Properties()) m.floats[f.Name] = F(f.Value, $"materials.{prop.Name}.floats.{f.Name}", 0);
                    if (mo["colors"] is JObject cl) foreach (var f in cl.Properties()) m.colors[f.Name] = Col(f.Value, $"materials.{prop.Name}.colors.{f.Name}");
                    if (mo["keywords"] is JArray kw) m.keywords = kw.Select(k => (string)k).ToArray();
                    p.materials[prop.Name] = m;
                }
            CheckAsset(p.backdrop, "backdrop", warnings);
            CheckAsset(p.volume, "volume", warnings);
            CheckAsset(p.ground.material, "ground.material", warnings);
            return p;
        }

        static readonly string[] StageKeys = { "ground", "sky", "backdrop", "backdropHide", "volume", "note" };
        static readonly string[] GroundKeys = { "material", "color", "grid", "bar" };

        /// 무대만 바꾼 복사본(원본은 그대로). 준 칸만 덮고, null을 주면 비운다(backdrop·volume·ground.material).
        public static Profile WithStage(Profile p, JObject stage, string path)
        {
            if (stage == null) return p;
            foreach (var prop in stage.Properties())
                if (!StageKeys.Contains(prop.Name)) throw new RecipeError($"{path}.{prop.Name}", $"모르는 키다({string.Join(", ", StageKeys)})");
            var c = p.Clone();
            if (stage.ContainsKey("backdrop")) c.backdrop = Str(stage["backdrop"], path + ".backdrop");
            if (stage.ContainsKey("volume")) c.volume = Str(stage["volume"], path + ".volume");
            if (stage.ContainsKey("sky")) c.sky = Col(stage["sky"], path + ".sky");
            if (stage.ContainsKey("backdropHide"))
            {
                var t = stage["backdropHide"];
                if (t.Type == JTokenType.Null) c.backdropHide = null;
                else if (t is JArray bh && bh.All(x => x.Type == JTokenType.String)) c.backdropHide = bh.Select(x => (string)x).ToArray();
                else throw new RecipeError(path + ".backdropHide", "이름 문자열 목록이어야 한다");
            }
            if (stage.ContainsKey("ground"))
            {
                var g = stage["ground"] as JObject ?? throw new RecipeError(path + ".ground", "객체여야 한다");
                foreach (var prop in g.Properties())
                    if (!GroundKeys.Contains(prop.Name)) throw new RecipeError($"{path}.ground.{prop.Name}", $"모르는 키다({string.Join(", ", GroundKeys)})");
                if (g.ContainsKey("material")) c.ground.material = Str(g["material"], path + ".ground.material");
                else if (g["color"] != null && g["color"].Type != JTokenType.Null) c.ground.material = null;
                if (g["color"] != null && g["color"].Type != JTokenType.Null) c.ground.color = Col(g["color"], path + ".ground.color");
                c.ground.grid = F(g["grid"], path + ".ground.grid", c.ground.grid);
                c.ground.bar = F(g["bar"], path + ".ground.bar", c.ground.bar);
            }
            return c;
        }

        static string Str(JToken t, string path) =>
            t == null || t.Type == JTokenType.Null ? null : t.Type == JTokenType.String ? (string)t : throw new RecipeError(path, "에셋 경로 글자나 null이어야 한다");

        static void CheckAsset(string path, string field, List<string> warnings)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (AssetDatabase.LoadMainAssetAtPath(path) == null) warnings?.Add($"{field}: '{path}' 에셋이 없어 빼고 그린다");
        }

        static string S(JObject o, string key, string def) => o[key] == null || o[key].Type == JTokenType.Null ? def : (string)o[key];
        static float F(JToken t, string path, float def) => RecipeLoader.Num(t, path, def);

        public static Color Col(JToken t, string path)
        {
            if (t is JArray a && (a.Count == 3 || a.Count == 4))
                return new Color(F(a[0], path, 0), F(a[1], path, 0), F(a[2], path, 0), a.Count == 4 ? F(a[3], path, 1) : 1f);
            throw new RecipeError(path, "[r, g, b] 또는 [r, g, b, a]여야 한다");
        }
    }

    /// 겹의 color: 색표 이름 | [r,g,b(,a)] | {"keys":[[t,색]...], "alpha":[[t,a]...]}
    public static class ColorResolver
    {
        public static Gradient Resolve(JToken color, Profile p, string path)
        {
            var g = new Gradient();
            if (color == null || color.Type == JTokenType.Null) { g.SetKeys(Keys(Color.white), Alpha(1f)); return g; }
            if (color is JObject o)
            {
                var keys = new List<GradientColorKey>();
                var alphas = new List<GradientAlphaKey>();
                if (o["keys"] is JArray ka)
                    for (int i = 0; i < ka.Count; i++)
                    {
                        var k = ka[i] as JArray ?? throw new RecipeError($"{path}.keys[{i}]", "[시각, 색]이어야 한다");
                        if (k.Count != 2) throw new RecipeError($"{path}.keys[{i}]", "[시각, 색]이어야 한다");
                        var c = One(k[1], p, $"{path}.keys[{i}]");
                        keys.Add(new GradientColorKey(c, RecipeLoader.Num(k[0], $"{path}.keys[{i}][0]", 0)));
                    }
                if (o["alpha"] is JArray aa)
                    for (int i = 0; i < aa.Count; i++)
                    {
                        var k = aa[i] as JArray ?? throw new RecipeError($"{path}.alpha[{i}]", "[시각, 알파]여야 한다");
                        if (k.Count != 2) throw new RecipeError($"{path}.alpha[{i}]", "[시각, 알파]여야 한다");
                        alphas.Add(new GradientAlphaKey(RecipeLoader.Num(k[1], $"{path}.alpha[{i}][1]", 1), RecipeLoader.Num(k[0], $"{path}.alpha[{i}][0]", 0)));
                    }
                if (keys.Count > 8) throw new RecipeError(path + ".keys", $"점은 8개까지다({keys.Count}개)");
                if (alphas.Count > 8) throw new RecipeError(path + ".alpha", $"점은 8개까지다({alphas.Count}개)");
                if (keys.Count == 0) keys.AddRange(Keys(Color.white));
                if (alphas.Count == 0) alphas.AddRange(Alpha(1f));
                g.SetKeys(keys.ToArray(), alphas.ToArray());
                return g;
            }
            var col = One(color, p, path);
            g.SetKeys(Keys(col), Alpha(col.a));
            return g;
        }

        /// 알파가 수명 동안 바뀌면 (시각, 알파) 점들, 한 값이면 빈 배열.
        public static Vector2[] AlphaKeys(Gradient g)
        {
            var ks = g.alphaKeys;
            return ks.Any(k => Mathf.Abs(k.alpha - ks[0].alpha) > 1f / 512f) ? ks.Select(k => new Vector2(k.time, k.alpha)).ToArray() : new Vector2[0];
        }

        static Color One(JToken t, Profile p, string path)
        {
            if (t.Type == JTokenType.String)
                return p.palette.TryGetValue((string)t, out var c) ? c
                    : throw new RecipeError(path, $"'{(string)t}'은 색표에 없다({string.Join(", ", p.palette.Keys)})");
            return ProfileLoader.Col(t, path);
        }

        static GradientColorKey[] Keys(Color c) => new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) };
        static GradientAlphaKey[] Alpha(float a) => new[] { new GradientAlphaKey(a, 0f), new GradientAlphaKey(a, 1f) };
    }
}
