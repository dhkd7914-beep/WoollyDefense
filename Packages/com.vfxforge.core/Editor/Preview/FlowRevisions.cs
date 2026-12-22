using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VfxForge.Editor.Shot;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor
{
    public static class FlowRevisions
    {
        const int Version=1;
        static string FileKey(string path)=>File.Exists(path)?ShotDependencies.FileHash(path):"missing";
        static JObject Read(string path)=>JObject.Parse(File.ReadAllText(path));
        static void Save(string path,JToken value)=>File.WriteAllText(path,value.ToString(Formatting.Indented));
        static string Number(int n)=>n.ToString("000",CultureInfo.InvariantCulture);

        static SortedDictionary<string,string> Products(string dir,string id)
        {
            var items=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(string name in new[]{"source.json","motion.json","contact.json","result.json",id+".json"})
                items[name]=FileKey(Path.Combine(dir,name));
            string path=FlowRemix.Shot(dir,id);
            if(Directory.Exists(path))
            {
                foreach(var item in Directory.EnumerateFiles(path))
                {
                    string k=Path.GetFileName(item);
                    if(!k.StartsWith("shot.",StringComparison.Ordinal) && !k.StartsWith("hit_",StringComparison.Ordinal) &&
                       k!="sheet.png" && k!="metrics.json" && k!="receipt.json") continue;
                    items["shot/"+k]=FileKey(item);
                }
            }
            return items;
        }
        static double Elapsed(Stopwatch sw)=>Math.Round(sw.Elapsed.TotalMilliseconds,2);
        public static JObject Publish(JObject source,string root,bool full=false,bool clean=false)
        {
            var total=Stopwatch.StartNew();
            var spec=(JObject)source["flow"]??throw new RecipeError("flow","작품 설정이 필요하다");
            string id=FlowBuild.ValidId((string)spec["id"]);
            string directory=Path.Combine(Path.GetFullPath(root),id);
            Directory.CreateDirectory(directory);
            using var exclusive=new FileStream(Path.Combine(directory,".publishing"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var known=Directory.EnumerateDirectories(directory)
                .Select(d=>int.TryParse(Path.GetFileName(d),NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:0)
                .Where(n=>n>0).OrderByDescending(n=>n).ToArray();
            int n=checked(known.FirstOrDefault()+1);
            string next=Path.Combine(directory,Number(n));
            string prev=known.Select(k=>Path.Combine(directory,Number(k))).FirstOrDefault(d=>File.Exists(Path.Combine(d,"build.json")));
            string old=prev==null?null:Path.GetFileName(prev);
            var reasons=new JArray();var stages=new JArray();
            var time=new JObject();
            if(clean)reasons.Add("forced");
            else if(prev==null)reasons.Add("new");
            JObject prior=null;
            try
            {
                if(!clean && prev!=null)
                {
                    string path=Path.Combine(prev,"build.json");
                    if(!File.Exists(path+".sha256") || File.ReadAllText(path+".sha256").Trim()!=FileKey(path))
                        reasons.Add("invalid build manifest");
                    else
                    {
                        prior=Read(path);
                        if((int?)prior["version"]!=Version || (string)prior["id"]!=id)
                        {prior=null; reasons.Add("build format or id changed");}
                    }
                }
                bool redraw=false,remix=false,damage=false;
                bool shape=prior==null,paint=shape,measure=shape;
                JObject currentKeys=null;
                FlowRecorder record=null;
                float before=0;
                var inputs=(FlowInputs)null;
                if(prior!=null)
                {
                    var files=prior["files"].ToObject<SortedDictionary<string,string>>();
                    var hash=Products(prev,id);
                    foreach(var key in ShotDependencies.Changed(files,hash))
                    {
                        damage=true;
                        reasons.Add("changed output "+key);
                        if(key=="motion.json" || key=="contact.json" || key=="source.json")measure=true;
                        else if(new[]{"shot/shot.wav","shot/shot.png","shot/shot.json"}.Contains(key))remix=true;
                        else redraw=true;
                    }
                    var assets=prior["assets"].ToObject<SortedDictionary<string,string>>();
                    foreach(var key in ShotDependencies.Changed(assets,FlowInputs.Assets(id)))
                    {
                        reasons.Add("changed generated asset "+key);
                        if(key==".mat")paint=true;else shape=true;
                    }
                    if(!measure)
                    {
                        record=JsonUtility.FromJson<FlowRecorder>(File.ReadAllText(Path.Combine(prev,"motion.json")));
                        before=(float)Read(Path.Combine(prev,"contact.json"))["before"];
                        var estimate=FlowBuild.Score(spec,(float)source["length"],Mathf.Round(before*60)/60);
                        FlowBuild.Synchronize(spec,id,estimate);
                        estimate.strikeFraction=record.fraction;
                        inputs=new FlowInputs(source,estimate);
                        currentKeys=inputs.keys;
                        foreach(string key in new[]{"motion","shape","material","view","audio","source"})
                        {
                            if((string)prior["keys"][key]==(string)currentKeys[key])continue;
                            reasons.Add("changed "+key);
                            switch(key)
                            {
                                case "motion":measure=true;break;
                                case "shape":shape=true;break;
                                case "material":paint=true;break;
                                case "view":redraw=true;break;
                                case "audio":remix=true;break;
                            }
                        }
                        var was=prior["external"].ToObject<SortedDictionary<string,string>>();
                        foreach(string key in ShotDependencies.Changed(was,inputs.external).Take(12))reasons.Add(key);
                    }
                    // If the motion record itself changed, no cached key can prove the
                    // remaining inputs. Recreate the material as well.
                    if(currentKeys==null)paint=true;
                }
                var plan=measure?FlowBuild.Probe(source):FlowBuild.Probe(source,record,before);
                if(measure)
                {
                    inputs=new FlowInputs(source,plan.score);
                    currentKeys=inputs.keys;
                    stages.Add("probe");
                    shape=true;
                }
                if(shape)stages.Add("geometry");
                if(paint)stages.Add("material");
                redraw|=shape || paint;
                if(prior!=null && !redraw)
                {
                    // Viewers contain per-take comparisons and source paths. Never copy them
                    // to a new revision. Non-cue sound edits also need the full event resolver.
                    if(reasons.Count>0 && source["review"]!=null)redraw=true;
                    if(remix)
                    {
                        var cues=JArray.Parse(File.ReadAllText(Path.Combine(FlowRemix.Shot(prev,id),"shot.cues.json")));
                        var ids=new HashSet<string>(cues.Select(c=>(string)c["cueId"]).Where(k=>k!=null));
                        if((source["fx"] as JArray??new JArray()).OfType<JObject>().Where(FlowRemix.Named).Any(e=>!ids.Contains((string)e["cue"])))
                            redraw=true;
                    }
                }
                time["inputs"]=Elapsed(total);
                JObject Summary(string action,string number)=>new JObject{
                    ["id"]=id,["version"]=Version,["revision"]=number,["previous"]=old,["action"]=action,
                    ["steps"]=stages,["reasons"]=reasons,["ms"]=Elapsed(total),["timing"]=time};
                if(prior!=null && !redraw && !remix && reasons.Count==0 && (bool?)prior["full"]==full)
                {
                    plan.commit?.Invoke();
                    var live=Read(Path.Combine(prev,"result.json"));
                    live["revision"]=Summary("reused",old);
                    live["take"]=prev;
                    return live;
                }
                string action=redraw?"rendered":remix?"remixed":"metadata";
                if(redraw)stages.Add("render");
                if(!redraw && !remix)stages.Add("metadata");
                bool audioOk=prior!=null && !damage && !remix && (string)prior["keys"]["audio"]==(string)currentKeys["audio"];
                var result=FlowBuild.WriteTake(source,next,true,full,plan,shape,paint,redraw?null:prev,remix,
                    redraw && audioOk?FlowRemix.Shot(prev,id):null);
                if(remix || (redraw && (bool?)result["shot"]["soundReused"]!=true))stages.Add("audio");
                var stats=Read(Path.Combine(FlowRemix.Shot(next,id),"metrics.json"));
                if(stats["sound"]==null || stats["findings"].Any(f=>(bool)f["error"]))
                    throw new RecipeError("flow.verification","음향이나 동작 검사 실패. 촬영 기록을 확인한다");
                var products=Products(next,id);
                if(products.Any(p=>p.Value=="missing") || !new[]{"shot/shot.mp4","shot/shot.cues.json","shot/shot.keys.json",
                    "shot/shot.wav","shot/metrics.json","shot/receipt.json","shot/sheet.png"}.All(k=>products.ContainsKey(k)))
                    throw new IOException("Incomplete capture");
                time["shot"]=result["shot"]["steps"];
                var stamp=Summary(action,Number(n));
                var build=(JObject)stamp.DeepClone();
                build["catalog"]=FlowLibrary.Describe(source,result["contact"] as JObject,false);
                build["keys"]=currentKeys;build["full"]=full;
                build["external"]=JObject.FromObject(inputs.external);
                build["files"]=JObject.FromObject(products);
                build["assets"]=JObject.FromObject(FlowInputs.Assets(id));
                var output=Path.Combine(next,"build.json");
                Save(output,build);
                File.WriteAllText(output+".sha256",FileKey(output));
                result["revision"]=stamp;
                result["take"]=next;
                return result;
            }
            catch(Exception e)
            {
                if(!Directory.Exists(next))Directory.CreateDirectory(next);
                if(!File.Exists(Path.Combine(next,"failure.json")))
                {
                    Save(Path.Combine(next,"attempt.json"),source);
                    Save(Path.Combine(next,"failure.json"),new JObject{["id"]=id,["revision"]=Number(n),["error"]=e.Message,
                        ["catalog"]=FlowLibrary.Describe(source,null,true),["reason"]=e is RecipeError r?r.Path:e.GetType().Name,["steps"]=stages,["ms"]=Elapsed(total)});
                }
                throw;
            }
        }
    }
}
