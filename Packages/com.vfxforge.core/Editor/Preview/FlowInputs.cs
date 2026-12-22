using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor
{
    internal sealed class FlowInputs
    {
        public readonly JObject keys=new JObject();
        public readonly SortedDictionary<string,string> external;
        static string Digest(string s)
        {
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","").ToLowerInvariant();
        }
        static string Digest(JToken j)=>Digest(j.ToString(Formatting.None));
        static void Remove(JObject j,params string[] names){foreach(string n in names)j.Remove(n);}
        static string Files(string root,IEnumerable<string> paths)
        {
            var inputs=paths.OrderBy(s=>s,StringComparer.Ordinal).Select(s=>s+"="+ShotDependencies.FileHash(Path.Combine(root,s)));
            return Digest(string.Join("\n",inputs));
        }
        static JObject Except(JObject source,params string[] names)
        {
            var j=(JObject)source.DeepClone();
            Remove(j,names);
            return j;
        }
        public static SortedDictionary<string,string> Assets(string id)
        {
            string path=FlowBuild.Folder+FlowBuild.ValidId(id)+"/"+id;
            var files=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(string suffix in new[]{"Rest.asset",".mat",".prefab"})
            {
                string p=path+suffix;
                var item=AssetDatabase.LoadMainAssetAtPath(p);
                files[suffix]=!File.Exists(p) || !item || EditorUtility.IsDirty(item) ? "missing-or-unsaved"
                    : AssetDatabase.AssetPathToGUID(p)+"/"+ShotDependencies.FileHash(p);
            }
            return files;
        }

        public FlowInputs(JObject source,FlowScore resolved)
        {
            var profile=Forge.LoadProfile(new List<string>());
            var visual=Except(source,"_memo");
            var flow=(JObject)visual["flow"];
            string root=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FlowBuild).Assembly).resolvedPath;
            var maps=flow["surface"]?["maps"]?.ToObject<string[]>()??FlowBuild.ElementMaps;
            var material=(JObject)flow["surface"]??new JObject();
            var mx=new JArray(maps.Select(m=>"Assets/VfxForge/Art/IlluGen/"+m+".png"));
            const string shader="Packages/com.vfxforge.core/Shaders/Flow.shader";
            mx.Add(shader);
            mx.Add("Packages/com.vfxforge.core/Shaders/FlowSurface.hlsl");
            var paint=ShotDependencies.Capture(new JObject{["maps"]=mx},profile);
            var paintFiles=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(string path in mx.Values<string>())
            {
                foreach(string prefix in new[]{"asset:","code:"})
                    if(paint.TryGetValue(prefix+path,out string h))paintFiles[prefix+path]=h;
                if(path.StartsWith("Assets/",StringComparison.Ordinal) && File.Exists(path))
                    paintFiles["pixels:"+path]=ShotDependencies.FileHash(path);
            }
            paintFiles["code:FlowSurface.hlsl"]=ShotDependencies.FileHash(Path.Combine(root,"Shaders","FlowSurface.hlsl"));
            Remove(flow,"surface","score","clockSource","timeline");
            var pose=Except(visual,"fx","stage","camera","size","review","cams","shake","signal","hitstop","slow","castHands","body","ghost","flowCheck","authorEvents");
            Remove((JObject)pose["flow"],"light","reaction");
            ((JObject)pose["flow"])["impact"]=resolved.impact;
            var sound=new JObject();
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach(var e in (visual["fx"] as JArray??new JArray()).OfType<JObject>().Where(FlowRemix.Named))
            {
                string key=(string)e["cue"];
                if(!ids.Add(key))throw new RecipeError("flow.cue","같은 큐가 두 번 사용됐다. "+key);
                var mix=new JObject();
                foreach(string f in new[]{"sound","pitch","gain","step"})
                    if(e[f]!=null){mix[f]=e[f];e.Remove(f);}
                sound[key]=mix;
                e["sound"]="_namedCue";
            }
            var rigs=new JArray();
            // References in JSON do not appear in AssetDatabase.GetDependencies().
            foreach(var a in (source["actors"] as JArray??new JArray()).OfType<JObject>())
            {
                string key=(string)a["rig"];
                if(string.IsNullOrEmpty(key))continue;
                string path=profile.rigs.TrimEnd('/')+"/"+FlowBuild.ValidId(key)+".json";
                if(File.Exists(path))rigs.Add(JObject.Parse(File.ReadAllText(path)));
            }
            pose["_rigs"]=rigs;
            var all=Except(source,"flow","_memo");
            all["_rigs"]=rigs;
            var motion=ShotDependencies.Capture(pose,profile);
            external=ShotDependencies.Capture(all,profile);
            var audio=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(var k in external.Keys.Where(k=>k.StartsWith("sound:",StringComparison.Ordinal)).ToArray())
            {audio[k]=external[k];external.Remove(k);}
            foreach(string k in motion.Keys.Where(k=>k.StartsWith("sound:",StringComparison.Ordinal)).ToArray())motion.Remove(k);
            var seq=Directory.EnumerateFiles(Path.Combine(root,"Editor","Seq"),"*.cs")
                .Select(f=>"Editor/Seq/"+Path.GetFileName(f));
            string poseCode=Files(root,seq.Concat(new[]{"Editor/Preview/FlowBuild.cs","Editor/Shot/BeatClock.cs","Editor/Direction/TimelineDirection.cs"}));
            string formCode=Files(root,new[]{"Runtime/FlowPath.cs","Runtime/FlowSurface.cs","Runtime/FlowForms.cs","Runtime/FlowMotion.cs","Runtime/FlowSurge.cs",
                "Runtime/RiverMotion.cs","Runtime/TideMotion.cs"});
            string renderCode=Files(root,Directory.EnumerateFiles(Path.Combine(root,"Editor","Shot"),"*.cs")
                .Select(f=>"Editor/Shot/"+Path.GetFileName(f)).Concat(new[]{"Editor/Bind/Media.cs","Editor/Preview/FlowRemix.cs","Editor/Preview/FlowInputs.cs","Editor/Preview/FlowRevisions.cs"}));
            keys["motion"]=Digest(new JArray(pose,poseCode,JObject.FromObject(motion)));
            keys["shape"]=Digest(new JArray(JsonUtility.ToJson(resolved),formCode));
            keys["material"]=Digest(new JArray(material,JObject.FromObject(paintFiles)));
            keys["view"]=Digest(new JArray(visual,JObject.FromObject(external),renderCode));
            keys["audio"]=Digest(new JArray(sound,JObject.FromObject(audio)));
            keys["source"]=Digest(source);
            foreach(var entry in audio)external[entry.Key]=entry.Value;
            foreach(var entry in paintFiles)external[entry.Key]=entry.Value;
        }
    }
}
