using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor
{
    internal static class FlowRemix
    {
        public static string Shot(string take,string id)=>Path.Combine(take,"shots",id,"001");
        public static bool Named(JObject fx)=>!string.IsNullOrWhiteSpace((string)fx["cue"]) &&
            fx["sound"]?.Type==JTokenType.String && !string.IsNullOrWhiteSpace((string)fx["sound"]);

        // Never trust an estimated duration. Compare the resolved cues, role, stop keys
        // and mix length emitted by the new take before copying any audio.
        public static bool TryReuseAudio(string old,string folder,IList<Seq.SeqCue> cues,IList<object> keys,float seconds)
        {
            string In(string name)=>Path.Combine(old,name);
            var docs=new[]{"shot.wav","shot.json","shot.cues.json","shot.keys.json","metrics.json"};
            if(!docs.All(d=>File.Exists(In(d))))return false;
            var duration=(float?)JObject.Parse(File.ReadAllText(In("metrics.json")))["audioLength"];
            if(!duration.HasValue || Math.Abs(duration.Value-seconds)>.000005f)return false;
            if(!JToken.DeepEquals(JArray.FromObject(Bind.Media.CueRows(cues,seconds)),JArray.Parse(File.ReadAllText(In("shot.cues.json")))) ||
               !JToken.DeepEquals(JArray.FromObject(keys),JArray.Parse(File.ReadAllText(In("shot.keys.json")))))return false;
            foreach(string f in docs.Take(4).Concat(new[]{"shot.png"}))if(File.Exists(In(f)))File.Copy(In(f),Path.Combine(folder,f));
            return true;
        }

        // Only named, already scheduled cues can be remixed. Changes to event timing, added
        // sounds or anonymous cues go through the ordinary sequence clock.
        public static JObject Copy(string previous,string destination,string id,JObject scene,bool remix,bool full)
        {
            var sw=Stopwatch.StartNew();
            string before=Shot(previous,id),folder=Shot(destination,id);
            Directory.CreateDirectory(folder);
            string In(string f)=>Path.Combine(before,f);
            string Out(string f)=>Path.Combine(folder,f);
            var shot=(JObject)JObject.Parse(File.ReadAllText(Path.Combine(previous,"result.json")))["shot"];
            var receipt=JsonConvert.DeserializeObject<ShotReceipt>(File.ReadAllText(In("receipt.json")));
            var report=JObject.Parse(File.ReadAllText(In("metrics.json")));
            var profile=Forge.LoadProfile(new List<string>());
            string source=Path.GetFullPath(Path.Combine(destination,id+".json"));
            // Positive list. Never carry over a review decision, sign-off or viewer.
            var images=Directory.EnumerateFiles(before,"hit_*.png").Select(Path.GetFileName).OrderBy(v=>v).ToArray();
            foreach(string name in images.Concat(new[]{"sheet.png","shot.keys.json"}))File.Copy(In(name),Out(name));
            if(remix)
            {
                var rows=JArray.Parse(File.ReadAllText(In("shot.cues.json")));
                var keyed=rows.OfType<JObject>().Where(v=>v["cueId"]!=null).ToDictionary(v=>(string)v["cueId"]);
                foreach(var e in ((JArray)scene["fx"]).OfType<JObject>().Where(Named))
                {
                    if(!keyed.TryGetValue((string)e["cue"],out var cue))throw new RecipeError("flow.cue","기존 녹음에 없는 소리다");
                    cue["sound"]=e["sound"];
                    cue["step"]=(int?)e["step"]??0;
                    cue["pitch"]=Math.Round((float?)e["pitch"]??0,3);
                    cue["gain"]=Math.Round((float?)e["gain"]??0,3);
                }
                File.WriteAllText(Out("shot.cues.json"),rows.ToString(Formatting.None));
                Bind.Media.Remix(In("shot.mp4"),Out("shot.wav"),Out("shot.mp4"),(float)report["audioLength"],profile,(int)report["renderedFrames"]);
                var sound=JObject.Parse(File.ReadAllText(Out("shot.json")));
                report["sound"]=sound;
                var findings=(JArray)report["findings"];
                foreach(var old in findings.Where(f=>((string)f["check"]).StartsWith("sound_",StringComparison.Ordinal)).ToList())old.Remove();
                var added=ShotChecks.Sound(sound,JArray.Parse(File.ReadAllText(Out("shot.keys.json"))).Count,new ShotLimits());
                foreach(var f in added) findings.Add(JObject.FromObject(new{f.check,f.error,f.keyIndex,f.value,f.limit,f.wall,f.scene,f.message}));
                shot["sound"]=ShotRunner.SoundLine(sound);
                var split=ShotRunner.Split(findings.ToObject<List<ShotFinding>>(),full);
                shot["findings"]=JArray.FromObject(split.findings);
                shot["opinions"]=full?JArray.FromObject(split.opinions):new JValue(split.opinionNote);
                shot["patches"]=new JArray(((JArray)shot["patches"]).Where(f=>!((string)f["check"]).StartsWith("sound_")).ToArray());
                // Do not inherit any previous "no audio" report if a new mix succeeded.
                shot["warnings"]=new JArray(((JArray)shot["warnings"]).Where(s=>!((string)s).StartsWith("소리 못 만듦")).ToArray());
            }
            else
            {
                foreach(string name in new[]{"shot.mp4","shot.cues.json","shot.wav","shot.png","shot.json"})
                    if(File.Exists(In(name)))File.Copy(In(name),Out(name));
            }
            File.WriteAllText(Out("metrics.json"),report.ToString(Formatting.Indented));
            receipt.scene=source;
            receipt.sceneHash=ShotStore.Hash(File.ReadAllText(source));
            receipt.when=null;
            receipt.inputHash=ShotDependencies.SceneHash(scene);
            receipt.dependencies=ShotDependencies.Capture(scene,profile);
            receipt.products=ShotDependencies.Outputs(folder);
            receipt.ms=Math.Round(sw.Elapsed.TotalMilliseconds);
            receipt.stepsMs=new Dictionary<string,double>{{remix?"remix":"metadata",receipt.ms}};
            receipt.metrics=new{keys=report["keys"],findings=report["findings"]};
            ShotStore.WriteReceipt(folder,receipt);
            shot["soundReused"]=!remix;
            shot["dir"]=folder;shot["video"]=Out("shot.mp4");shot["sheet"]=Out("sheet.png");
            shot["hits"]=new JArray(images.Select(Out));
            shot["steps"]=JObject.FromObject(receipt.stepsMs);shot["ms"]=receipt.ms;
            if(full)shot["frames"]=report["frames"];
            else shot.Remove("frames");
            return shot;
        }
    }
}
