using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VfxForge.Editor.Bind;

namespace VfxForge.Editor
{
    /// Preflight for a first run: `vfx doctor [--starter]`.
    /// Reports, one line per check, whether this project can bake, shoot and encode, and what to do when it cannot.
    /// `--starter` first copies the smallest working kit (profile palette, one look with its four textures,
    /// the archetypes, two recipes) into the project. It never overwrites a file that is already there.
    public static class Doctor
    {
        public const string StarterHit = "fx_starter_hit", StarterArc = "fx_starter_arc", StarterLook = "starter";
        const string Ok = "ok", Warn = "warn", Fail = "fail";

        public static object Run(bool starter = false) => Forge.Safe(() =>
        {
            var checks = new JArray();
            void Add(string id, string status, string detail, string fix = null)
            {
                var c = new JObject { ["id"] = id, ["status"] = status, ["detail"] = detail };
                if (fix != null && status != Ok) c["fix"] = fix;
                checks.Add(c);
            }

            var installed = new JArray();
            if (starter) InstallStarter(installed);

            // --- editor ---
            Add("unity", Version() >= 6000_3 ? Ok : Warn, Application.unityVersion, "The package is developed on Unity 6000.3. Older editors are untested");
            if (EditorApplication.isPlayingOrWillChangePlaymode) Add("editor-state", Fail, "Play Mode is on", "Leave Play Mode. Baking and shooting only run in Edit Mode");
            else if (EditorApplication.isCompiling) Add("editor-state", Fail, "Scripts are compiling", "Wait for compilation to finish and run again");
            else Add("editor-state", Ok, "Edit Mode, not compiling");

            var device = SystemInfo.graphicsDeviceType;
            if (device == GraphicsDeviceType.Null) Add("graphics", Warn, "No graphics device (-nographics)", "check, build and list work. try, snap, shot and seq need a graphics device: start the editor without -nographics");
            else if (device == GraphicsDeviceType.Direct3D12) Add("graphics", Warn, "Direct3D12", "Preview capture has crashed under DirectX 12 on some machines. If shots hang or the editor quits, start it with -force-d3d11");
            else Add("graphics", Ok, device.ToString());

            // --- render pipeline and shaders ---
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) Add("urp", Fail, "The active render pipeline is not URP", "Assign a Universal Render Pipeline asset in Project Settings > Graphics (and in the active Quality level)");
            else
            {
                Add("urp", Ok, AssetDatabase.GetAssetPath(urp));
                Add("urp-opaque-texture", urp.supportsCameraOpaqueTexture ? Ok : Warn, urp.supportsCameraOpaqueTexture ? "on" : "off",
                    "Distortion and refraction materials (distort, ice, mesh-fx glass) read the Opaque Texture. Turn it on in the URP asset or those layers draw nothing");
                Add("urp-depth-texture", urp.supportsCameraDepthTexture ? Ok : Warn, urp.supportsCameraDepthTexture ? "on" : "off",
                    "Soft particles and depth fades read the Depth Texture. Turn it on in the URP asset");
            }
            Shaders(Add);

            // --- project files ---
            var warnings = new List<string>();
            Profile p = null;
            try
            {
                p = Forge.LoadProfile(warnings);
                bool has = File.Exists(Path.Combine(Forge.ProjectRoot, ProfileLoader.RelPath));
                Add("profile", warnings.Count == 0 ? Ok : Warn, has ? ProfileLoader.RelPath + (warnings.Count > 0 ? ": " + string.Join("; ", warnings) : "") : "none (defaults are used)",
                    "Fix the keys named above in " + ProfileLoader.RelPath);
            }
            catch (RecipeError e) { Add("profile", Fail, e.Message, "Fix " + ProfileLoader.RelPath + " at " + e.Path); }

            if (p != null)
            {
                int recipes = Count(p.recipes), archetypes = Count(p.archetypes), looks = Count(p.looks);
                Add("recipes", recipes > 0 ? Ok : Warn, $"{recipes} in {p.recipes}", "Nothing to bake yet. Run `vfx doctor --starter` to copy a first recipe, or write one");
                Add("archetypes", archetypes > 0 ? Ok : Warn, $"{archetypes} in {p.archetypes}", "`vfx archetypes` and `\"extends\": \"a_…\"` need them. Run `vfx doctor --starter`, or copy Samples~/Archetypes/*.json from the package");
                Add("looks", looks > 0 ? Ok : Warn, $"{looks} in {p.looks}", "Archetypes name colour slots (core, body, rim …). A look or the profile palette must define them. Run `vfx doctor --starter`");
                MissingFiles(p, Add);
                LookSlots(p, Add);
                StarterRecipe(StarterHit, null, p, Add);
                StarterRecipe(StarterArc, StarterLook, p, Add);
            }

            // --- outside tools ---
            Tool("ffmpeg", Media.Ffmpeg(p), "-version", Add, "Needed only for video (--video, bind). Install ffmpeg and put it on PATH, set the environment variable VFXFORGE_FFMPEG, or write \"ffmpeg\" in profile.json");
            Tool("python", Media.Python(p), "-c \"import numpy, scipy\"", Add, "Needed only for sound (sfx.py) and the Tools~ scripts. Install Python 3 with numpy and scipy, or write \"python\" in profile.json");
            var tools = Media.ToolsDir();
            Add("tools-folder", tools != null && Directory.Exists(tools) ? Ok : Warn, tools ?? "not found", "Tools~ is missing from the installed package, so sound synthesis is unavailable. Install the package from git or a full folder copy");

            // --- optional packages ---
            foreach (var (id, what) in new[]
            {
                ("com.unity.pipeline", "`unity command vfx …` on a running editor. Without it use -executeMethod VfxForge.Editor.Batch.Run"),
                ("com.unity.timeline", "combat direction (compose)"),
                ("com.unity.cinemachine", "direction cameras (compose)"),
                ("com.unity.visualeffectgraph", "VFX Graph prefabs in scenes"),
            })
            {
                bool there = UnityEditor.PackageManager.PackageInfo.FindForPackageName(id) != null;
                Add(id, Ok, there ? "installed" : "not installed (optional: " + what + ")");
            }

            int fails = checks.Count(c => (string)c["status"] == Fail), warns = checks.Count(c => (string)c["status"] == Warn);
            var o = new JObject
            {
                ["ready"] = fails == 0,
                ["summary"] = $"{checks.Count - fails - warns} ok, {warns} warn, {fails} fail",
                ["checks"] = checks,
            };
            if (installed.Count > 0) o["installed"] = installed;
            if (fails == 0)
                o["next"] = p != null && Exists(p.recipes, StarterHit)
                    ? $"vfx try --name {StarterHit}   (open the PNG at `sheet` in the result), then vfx try --name {StarterArc} --look {StarterLook}"
                    : "vfx doctor --starter   (copies the first-run kit), then vfx try --name " + StarterHit;
            else
            {
                var first = checks.First(c => (string)c["status"] == Fail);
                o["error"] = $"{first["id"]}: {first["detail"]} → {first["fix"]}";
                o["path"] = (string)first["id"];
            }
            return o;
        });

        static int Version()
        {
            var m = Regex.Match(Application.unityVersion, @"^(\d+)\.(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) * 10 + int.Parse(m.Groups[2].Value) : 0;
        }

        static string Abs(string rel) => Path.Combine(Forge.ProjectRoot, rel);
        static int Count(string folder) => Directory.Exists(Abs(folder)) ? Directory.GetFiles(Abs(folder), "*.json").Length : 0;
        static bool Exists(string folder, string name) => File.Exists(Path.Combine(Abs(folder), name + ".json"));

        static void Shaders(Action<string, string, string, string> add)
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Doctor).Assembly);
            if (info == null) { add("shaders", Warn, "Could not locate the package folder", "Install the package through Packages/manifest.json"); return; }
            var bad = new List<string>();
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { info.assetPath + "/Shaders" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var s = AssetDatabase.LoadAssetAtPath<Shader>(path);
                n++;
                if (s == null || ShaderUtil.ShaderHasError(s)) bad.Add(Path.GetFileName(path));
            }
            if (Shader.Find("VfxForge/Particle") == null) add("shaders", Fail, "VfxForge/Particle was not found", "The package shaders were not imported. Reimport the package (right-click it in the Project window > Reimport)");
            else if (bad.Count > 0) add("shaders", Warn, $"{bad.Count} of {n} with errors: {string.Join(", ", bad.Take(8))}", "Select the shader to read its error. Layers that use it will draw pink or nothing");
            else add("shaders", Ok, $"{n} imported", null);
        }

        /// Files a recipe names by path ("file": "Assets/…") that are not in the project.
        static void MissingFiles(Profile p, Action<string, string, string, string> add)
        {
            var missing = new SortedDictionary<string, List<string>>();
            foreach (var folder in new[] { p.recipes, p.archetypes, p.looks })
            {
                if (!Directory.Exists(Abs(folder))) continue;
                foreach (var f in Directory.GetFiles(Abs(folder), "*.json"))
                    foreach (Match m in Regex.Matches(File.ReadAllText(f), "\"(Assets/[^\"]+\\.[A-Za-z0-9]+)\""))
                    {
                        var asset = m.Groups[1].Value;
                        if (File.Exists(Abs(asset))) continue;
                        if (!missing.TryGetValue(asset, out var users)) missing[asset] = users = new List<string>();
                        var who = Path.GetFileNameWithoutExtension(f);
                        if (!users.Contains(who)) users.Add(who);
                    }
            }
            if (missing.Count == 0) { add("recipe-files", Ok, "Every file named by a recipe or look exists", null); return; }
            var lines = missing.Take(12).Select(kv => $"{kv.Key} (used by {string.Join(", ", kv.Value.Take(4))})");
            add("recipe-files", Warn, $"{missing.Count} missing: " + string.Join("; ", lines),
                "Those recipes and looks fail until the files exist. Generate textures with Tools~/art/patterns.py or Tools~/atlas.py into Assets/VfxForge/Art, or point the recipe at a texture you have. Other recipes are unaffected");
        }

        /// Texture slots that recipes leave to the look ({"look": "smoke"} with no "else") and no look fills.
        static void LookSlots(Profile p, Action<string, string, string, string> add)
        {
            var need = new SortedDictionary<string, List<string>>();
            void Walk(JToken t, string who)
            {
                if (t is JObject o)
                {
                    if (o["look"] != null && o["look"].Type == JTokenType.String && o["else"] == null && o.Count == 1)
                    {
                        var slot = (string)o["look"];
                        if (!need.TryGetValue(slot, out var users)) need[slot] = users = new List<string>();
                        if (!users.Contains(who)) users.Add(who);
                    }
                    foreach (var prop in o.Properties()) Walk(prop.Value, who);
                }
                else if (t is JArray a) foreach (var x in a) Walk(x, who);
            }
            var have = new HashSet<string>();
            int looks = 0;
            foreach (var (folder, isLook) in new[] { (p.recipes, false), (p.archetypes, false), (p.looks, true) })
            {
                if (!Directory.Exists(Abs(folder))) continue;
                foreach (var f in Directory.GetFiles(Abs(folder), "*.json"))
                {
                    JObject j;
                    try { j = JObject.Parse(File.ReadAllText(f)); } catch (Exception) { continue; }
                    if (!isLook) { Walk(j["layers"], Path.GetFileNameWithoutExtension(f)); continue; }
                    looks++;
                    if (j["textures"] is JObject tex) foreach (var prop in tex.Properties()) have.Add(prop.Name);
                }
            }
            if (need.Count == 0) return;
            var open = need.Where(kv => !have.Contains(kv.Key)).ToList();
            if (open.Count == 0)
                add("look-slots", Ok, $"Recipes that use look slots ({string.Join(", ", need.Keys)}) must be tried with --look <look> or baked through a set", null);
            else
                add("look-slots", Warn, $"No look defines the texture slot(s) {string.Join(", ", open.Select(kv => $"{kv.Key} (used by {string.Join(", ", kv.Value.Take(4))})"))}",
                    looks == 0 ? "Run `vfx doctor --starter` to install a look that fills them, then pass --look starter"
                               : "Add those names under \"textures\" in a look, or give the layers an \"else\" texture");
        }

        static void StarterRecipe(string name, string look, Profile p, Action<string, string, string, string> add)
        {
            if (!Exists(p.recipes, name)) return;
            try
            {
                var raw = RecipeFiles.Read(p, name, new List<string>());
                if (look != null) raw = LookApply.Apply(raw, LookLoader.Load(look, p));
                var doc = RecipeLoader.FromJObject(raw);
                var problems = RecipeCheck.Run(doc, p, KindRegistry.Load());
                if (problems.Count == 0) add("starter:" + name, Ok, "passes check", null);
                else add("starter:" + name, Fail, problems[0], name == StarterArc
                    ? "It is checked with the look '" + StarterLook + "'. Restore Looks/" + StarterLook + ".json from Samples~/Starter in the package"
                    : "Compare with Samples~/Starter/Recipes/" + name + ".json in the package");
            }
            catch (RecipeError e)
            {
                add("starter:" + name, Fail, e.Message, name == StarterArc
                    ? "It extends a_slash_arc and is read with the look '" + StarterLook + "'. `vfx doctor --starter` restores the missing archetypes, look and textures"
                    : "Compare with Samples~/Starter/Recipes/" + name + ".json in the package");
            }
        }

        static void Tool(string id, string exe, string args, Action<string, string, string, string> add, string fix)
        {
            try
            {
                var psi = new ProcessStartInfo { FileName = exe, Arguments = args, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
                using (var proc = Process.Start(psi))
                {
                    var err = proc.StandardError.ReadToEndAsync();
                    var outp = proc.StandardOutput.ReadToEndAsync();
                    if (!proc.WaitForExit(15000)) { try { proc.Kill(); } catch (Exception) { } add(id, Warn, exe + " did not answer in 15 s", fix); return; }
                    if (proc.ExitCode == 0) { add(id, Ok, exe, null); return; }
                    var tail = (err.Result + outp.Result).Trim();
                    add(id, Warn, exe + " failed: " + (tail.Length > 200 ? tail.Substring(tail.Length - 200) : tail), fix);
                }
            }
            catch (Exception e) { add(id, Warn, exe + " could not be started (" + e.Message + ")", fix); }
        }

        /// Copies Samples~/Starter and Samples~/Archetypes into the project. Existing files are left alone.
        static void InstallStarter(JArray installed)
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Doctor).Assembly);
            var samples = info != null ? Path.Combine(info.resolvedPath, "Samples~") : null;
            if (samples == null || !Directory.Exists(Path.Combine(samples, "Starter")))
                throw new RecipeError("starter", "Samples~/Starter is not in the installed package → install the package from git or a full folder copy");

            // The profile decides the folders, so place it first. Never replace one that exists.
            var profileAbs = Abs(ProfileLoader.RelPath);
            if (!File.Exists(profileAbs)) Copy(Path.Combine(samples, "Starter", "profile.json"), profileAbs, installed);
            var p = Forge.LoadProfile(new List<string>());

            foreach (var f in Directory.GetFiles(Path.Combine(samples, "Starter", "Recipes"), "*.json"))
                Copy(f, Path.Combine(Abs(p.recipes), Path.GetFileName(f)), installed);
            foreach (var f in Directory.GetFiles(Path.Combine(samples, "Starter", "Looks"), "*.json"))
                Copy(f, Path.Combine(Abs(p.looks), Path.GetFileName(f)), installed);
            // The starter look names these four by their default place, Assets/VfxForge/Art.
            foreach (var f in Directory.GetFiles(Path.Combine(samples, "Starter", "Art"), "*.png"))
                Copy(f, Path.Combine(Abs(new Profile().art), Path.GetFileName(f)), installed);
            var archetypes = Path.Combine(samples, "Archetypes");
            if (Directory.Exists(archetypes))
                foreach (var f in Directory.GetFiles(archetypes, "*.json"))
                    Copy(f, Path.Combine(Abs(p.archetypes), Path.GetFileName(f)), installed);
            if (installed.Count > 0) AssetDatabase.Refresh();
        }

        static void Copy(string from, string to, JArray installed)
        {
            if (File.Exists(to)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to);
            installed.Add(to.Substring(Forge.ProjectRoot.Length + 1).Replace('\\', '/'));
        }
    }
}
