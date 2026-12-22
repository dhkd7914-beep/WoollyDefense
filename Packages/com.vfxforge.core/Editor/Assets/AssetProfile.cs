using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// Asset profiling step (12-11, `vfx profile`). What Unity alone can measure, next to the Unity-free catalog
    /// (Tools~/assets/catalog.py): effect prefab size/length/loop/colours incl. VFX Graph (PrefabSize), clip length/loop/
    /// humanoid/root motion, sound length, texture size/alpha. Writes Profiles/<folder>.json; `assets-fix` runs it on the
    /// folder it fixed, `build` records the baked prefab in Profiles/_made.json.
    public static class AssetProfile
    {
        public const string Dir = "Assets/VfxForge/Profiles";

        public class Clip
        {
            public string path, name; public float length, frameRate; public bool loop, humanoid;
            /// Root motion to the clip end [x, z] m, turn in degrees, in place (MotionList.RootSummary).
            public float[] rootMove; public float rootTurn; public bool inPlace;
        }
        public class Sound { public string path; public float length; public int channels, frequency; }
        public class Tex { public string path; public int width, height; public bool alpha; }

        public class Result
        {
            public string folder, file, time;
            public List<PrefabSize.Result> fx = new List<PrefabSize.Result>();
            public List<Clip> clips = new List<Clip>();
            public List<Sound> sounds = new List<Sound>();
            public List<Tex> textures = new List<Tex>();
        }

        static IEnumerable<string> Find(string filter, string folder) =>
            AssetDatabase.FindAssets(filter, new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(x => x, StringComparer.Ordinal);

        static bool IsFx(GameObject go) =>
            go != null && (go.GetComponentsInChildren<ParticleSystem>(true).Length > 0 || go.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true).Length > 0);

        public static List<Clip> Clips(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                .Select(c =>
                {
                    var root = MotionList.RootSummary(c.averageSpeed, c.averageAngularSpeed, c.length);
                    return new Clip
                    {
                        path = path, name = c.name, length = R(c.length), frameRate = R(c.frameRate), loop = c.isLooping, humanoid = c.humanMotion,
                        rootMove = root.move, rootTurn = root.turn, inPlace = root.inPlace,
                    };
                }).ToList();

        public static Result Folder(string folder, string outDir = Dir)
        {
            folder = (folder ?? "").TrimEnd('/');
            if (!AssetDatabase.IsValidFolder(folder)) throw new RecipeError("folder", $"'{folder}' 폴더가 없다");
            var r = new Result { folder = folder, time = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") };
            foreach (var p in Find("t:Prefab", folder))
                if (IsFx(AssetDatabase.LoadAssetAtPath<GameObject>(p))) r.fx.Add(PrefabSize.Of(p));
            foreach (var p in Find("t:AnimationClip", folder)) r.clips.AddRange(Clips(p));
            foreach (var p in Find("t:AudioClip", folder))
            {
                var a = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
                if (a != null) r.sounds.Add(new Sound { path = p, length = R(a.length), channels = a.channels, frequency = a.frequency });
            }
            foreach (var p in Find("t:Texture2D", folder))
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                var imp = AssetImporter.GetAtPath(p) as TextureImporter;
                if (t != null) r.textures.Add(new Tex { path = p, width = t.width, height = t.height, alpha = imp != null && imp.DoesSourceTextureHaveAlpha() });
            }
            string name = folder.StartsWith("Assets/", StringComparison.Ordinal) ? folder.Substring(7) : folder;
            r.file = $"{outDir.TrimEnd('/')}/{string.Join("_", name.Split('/', '\\').Where(s => s.Length > 0))}.json";
            Write(r.file, JObject.FromObject(r, Serializer));
            return r;
        }

        /// Record a made asset (a baked prefab) in <outDir>/_made.json, one entry per asset path.
        public static void RecordMade(string prefab, string outDir = Dir)
        {
            string file = $"{outDir.TrimEnd('/')}/_made.json";
            string full = Path.Combine(Forge.ProjectRoot, file);
            var j = File.Exists(full) ? JObject.Parse(File.ReadAllText(full, Encoding.UTF8)) : new JObject();
            var fx = j["fx"] as JArray ?? new JArray();
            foreach (var old in fx.Where(x => (string)x["prefab"] == prefab).ToList()) old.Remove();
            var e = JObject.FromObject(PrefabSize.Of(prefab), Serializer);
            e["time"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
            fx.Add(e);
            j["fx"] = fx;
            Write(file, j);
        }

        static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });

        static void Write(string file, JObject j)
        {
            string full = Path.Combine(Forge.ProjectRoot, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, j.ToString(Formatting.Indented), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(file);
        }

        static float R(float v) => (float)Math.Round(v, 3);
    }
}
