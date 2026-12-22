using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VfxForge.Editor.Shot
{
    // A direct prefab can keep its GUID and YAML while a referenced shader or pose changes.
    public static class ShotDependencies
    {
        public const int Version = 2;
        const string Package = "Packages/com.vfxforge.core/";
        public static string FileHash(string path)
        {
            using (var f = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        public static string SceneHash(JObject doc)
        {
            var data = (JObject)doc.DeepClone();
            data.Remove("_memo");
            return ShotStore.SourceHash(data);
        }

        // Samples~ is invisible to AssetDatabase. Follow sfx.py's project-first lookup
        // for explicit cue names and the relative wav: layers used by sound_recipe.py.
        static void Sounds(JObject scene, Profile profile, IDictionary<string,string> result, string package)
        {
            if (string.IsNullOrEmpty(package)) return;
            var project=Path.GetFullPath(Forge.ProjectRoot);
            var folder=Path.GetFullPath(Path.Combine(project,profile?.sounds ?? "Assets/VfxForge/Sounds"));
            var samples=Path.Combine(package,"Samples~","Sounds");
            bool Inside(string p,string root) => p.StartsWith(root.TrimEnd('/','\\')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
            string Record(string p)
            {
                p=Path.GetFullPath(p);
                var root=Inside(p,project)?project:Inside(p,package)?package:null;
                if(root==null) return null;
                var id=(root==project?"":Package)+p.Substring(root.TrimEnd('/','\\').Length+1).Replace('\\','/');
                var exists=File.Exists(p);
                result["sound:"+id]=exists?FileHash(p):"missing";
                return exists?p:null;
            }
            JObject Read(string file)
            {
                if(file!=null) try { return JObject.Parse(File.ReadAllText(file)); }
                catch(Newtonsoft.Json.JsonException) { } // The mixer reports invalid JSON.
                return new JObject();
            }
            foreach(var f in new[]{"sfx.py","sound_recipe.py","loudness.py"})
                Record(Path.Combine(package,"Tools~",f));
            var map=Read(Record(Path.Combine(folder,"_map.json")));
            var visited=new HashSet<string>(StringComparer.Ordinal);
            void Visit(string name)
            {
                if(string.IsNullOrWhiteSpace(name)||!visited.Add(name)) return;
                if(name.EndsWith(".wav",StringComparison.OrdinalIgnoreCase))
                {
                    foreach(var file in name.Split('+')) Record(Path.Combine(project,file.Trim()));
                    return;
                }
                if(name.IndexOfAny(new[]{'/','\\',':'})>=0 || name=="..") return;
                var path=Record(Path.Combine(folder,name+".json")) ?? Record(Path.Combine(samples,name+".json"));
                if(path==null) return;
                var spec=Read(path);
                Visit((string)spec["extends"]);
                foreach(var src in spec.SelectTokens("$..src").Where(x=>x.Type==JTokenType.String).Select(x=>(string)x))
                {
                    if(!src.StartsWith("wav:",StringComparison.Ordinal)) continue;
                    var file=src.Substring(4);
                    if(Record(Path.Combine(Path.GetDirectoryName(path),file))==null)
                        Record(Path.Combine(project,file));
                }
            }
            foreach(var s in scene.SelectTokens("$..sound").Where(x=>x.Type==JTokenType.String).Select(x=>(string)x).Distinct())
            {
                var mapped=map[s]?.Type==JTokenType.String?(string)map[s]:null;
                if(mapped!=null && mapped.EndsWith(".wav",StringComparison.OrdinalIgnoreCase))
                {
                    foreach(var f in mapped.Split('+')) Record(Path.Combine(folder,f.Trim()));
                }
                else Visit(mapped ?? s);
            }
        }

        public static SortedDictionary<string,string> Capture(JObject scene, Profile profile)
        {
            var result = new SortedDictionary<string,string>(StringComparer.Ordinal);
            var roots = new HashSet<string>(StringComparer.Ordinal);
            void Add(string s)
            {
                if (string.IsNullOrEmpty(s)) return;
                s = s.Replace('\\','/');
                if (!(s.StartsWith("Assets/",StringComparison.Ordinal) || s.StartsWith("Packages/",StringComparison.Ordinal))
                    || s.Split('/').Contains("..")) return;
                var p = s.Split('#')[0];
                if (!string.IsNullOrEmpty(Path.GetExtension(p))) roots.Add(p);
            }
            void ReadPaths(JToken node)
            {
                if (node is JValue val && val.Type == JTokenType.String)
                {
                    var str=(string)val;
                    if (str!=null && str.Contains(".wav+"))
                    {
                        foreach (var part in str.Split('+')) Add(part);
                    }
                    else Add(str);
                }
                else if (node is JContainer c)
                    foreach (var child in c.Children()) ReadPaths(child);
            }
            foreach (var prop in scene.Properties())
                if (prop.Name!="_memo") ReadPaths(prop.Value);
            if (profile!=null)
            {
                foreach (string id in (scene["fx"] as JArray ?? new JArray()).OfType<JObject>()
                    .Select(v=>(string)v["recipe"]).Where(v=>!string.IsNullOrEmpty(v)).Distinct())
                    ReadPaths(RecipeFiles.Read(profile,id));
            }
            result["environment:unity"] = Application.unityVersion;
            result["environment:graphics"] = SystemInfo.graphicsDeviceType.ToString();
            result["environment:target"] = EditorUserBuildSettings.activeBuildTarget.ToString();
            result["environment:space"] = QualitySettings.activeColorSpace.ToString();
            if (GraphicsSettings.currentRenderPipeline)
                Add(AssetDatabase.GetAssetPath(GraphicsSettings.currentRenderPipeline));
            Add("Assets/VfxForge/profile.json");
            foreach (var a in (scene["actors"] as JArray ?? new JArray()).OfType<JObject>())
                if(a["rig"]!=null)
                {
                    string key=(string)a["rig"];
                    if(key.IndexOfAny(new[]{'/','\\',':'})>=0 || key=="..")continue;
                    string path=(profile?.rigs??"Assets/VfxForge/Rigs").TrimEnd('/')+"/"+key+".json";
                    Add(path);
                    if(path.StartsWith("Assets/",StringComparison.Ordinal) && !path.Split('/').Contains("..") && File.Exists(path))
                    {
                        result["rig:"+path]=FileHash(path);
                        try{ReadPaths(JObject.Parse(File.ReadAllText(path)));}
                        catch(Newtonsoft.Json.JsonException){ } // the rig reader supplies diagnostics
                    }
                }
            foreach(var s in new[]{"Runtime/VfxForgePlayer.cs","Runtime/VfxPlayback.cs","Runtime/VfxForgePool.cs","Runtime/VfxArticulated.cs","Editor/Seq/Seq.cs",
                "Editor/Seq/SeqFx.cs","Editor/Seq/AuthorEvents.cs","Editor/Preview/PreviewStage.cs","package.json"}) Add(Package+s);

            var all = new HashSet<string>(roots,StringComparer.Ordinal);
            var valid = roots.Where(p=>!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(p))).ToArray();
            if (valid.Length>0) all.UnionWith(AssetDatabase.GetDependencies(valid,true));
            // A struct called by a pose is not a serialized Unity asset reference.
            if (all.Contains(Package+"Runtime/PinionMotion.cs") || all.Contains(Package+"Runtime/VfxArrayMotion.cs"))
                all.Add(Package+"Runtime/VfxArrayLayout.cs");
            if (all.Contains(Package+"Runtime/RiverMotion.cs") || all.Contains(Package+"Runtime/MeridianMotion.cs"))
                all.Add(Package+"Runtime/TideMotion.cs");
            if (all.Contains(Package+"Runtime/QuenchMotion.cs"))
                all.Add(Package+"Runtime/WaterImpactMotion.cs");
            if (all.Contains(Package+"Runtime/FlowMotion.cs"))
            {
                all.Add(Package+"Runtime/FlowPath.cs");
                all.Add(Package+"Runtime/FlowSurface.cs");
                all.Add(Package+"Runtime/FlowForms.cs");
                all.Add(Package+"Runtime/RiverMotion.cs");
                all.Add(Package+"Runtime/TideMotion.cs");
                all.Add(Package+"Editor/Seq/FlowRecorder.cs");
                all.Add(Package+"Editor/Preview/FlowBuild.cs");
                all.Add(Package+"Editor/Bind/Media.cs");
            }
            if (all.Contains(Package+"Runtime/WaterImpactMotion.cs") || all.Contains(Package+"Runtime/CombustionMotion.cs"))
                all.Add(Package+"Runtime/ElementFrames.cs");
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ShotDependencies).Assembly);
            var soundInputs=(JObject)scene.DeepClone();
            soundInputs.Remove("_memo");
            Sounds(soundInputs,profile,result,package?.resolvedPath);
            foreach(string path in all)
            {
                if (!path.StartsWith("Assets/",StringComparison.Ordinal) && !path.StartsWith("Packages/",StringComparison.Ordinal)) continue;
                var guid=AssetDatabase.AssetPathToGUID(path);
                if (string.IsNullOrEmpty(guid)) { result["asset:"+path]="missing"; continue; }
                result["asset:"+path]=guid+":"+AssetDatabase.GetAssetDependencyHash(path);
                if (path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".shader",StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".hlsl",StringComparison.OrdinalIgnoreCase))
                {
                    var src = path.StartsWith(Package,StringComparison.Ordinal) && package!=null
                        ? Path.Combine(package.resolvedPath,path.Substring(Package.Length)) : Path.Combine(Forge.ProjectRoot,path);
                    if (File.Exists(src)) result["code:"+path] = FileHash(src);
                }
            }
            return result;
        }

        public static IEnumerable<string> Changed(IDictionary<string,string> recorded, IDictionary<string,string> current)
        {
            return recorded.Keys.Union(current.Keys).OrderBy(k=>k,StringComparer.Ordinal)
                .Where(k=>!recorded.TryGetValue(k,out var old) || !current.TryGetValue(k,out var now) || old!=now);
        }

        static readonly string[] Products={"shot.mp4","shot.wav","shot.cues.json","shot.keys.json","sheet.png"};
        public static Dictionary<string,string> Outputs(string folder)
        {
            return Products.Where(p=>File.Exists(Path.Combine(folder,p)))
                .ToDictionary(p=>p,p=>FileHash(Path.Combine(folder,p)));
        }
    }
}
