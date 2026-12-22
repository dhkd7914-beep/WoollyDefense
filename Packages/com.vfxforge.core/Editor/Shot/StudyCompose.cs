using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor.Shot
{
    /// Compare independent authored scenes under the same stage, camera and audio.
    /// Membership and input checks run for the entire set even when picking one.
    public static class StudyCompose
    {
        static readonly Regex Key=new Regex(@"\A[a-zA-Z][a-zA-Z0-9_-]{0,47}\z");
        static readonly string[] AudioKeys={"at","sound","gain","pitch","strength","step","rate","kind","role","cue","mixAs"};
        const int Fps=60;

        static string Text(JObject obj,string name,string path)
        {
            if(obj[name]?.Type!=JTokenType.String || string.IsNullOrWhiteSpace((string)obj[name]))
                throw new RecipeError(path+"."+name,"문자열이 필요하다");
            return ((string)obj[name]).Trim();
        }

        static void Rate(JObject obj,string path)
        {
            if(obj["fps"]!=null && (obj["fps"].Type!=JTokenType.Integer || (long)obj["fps"]!=Fps))
                throw new RecipeError(path+".fps","작업대의 촬영 속도는 60fps다");
        }

        // Explicit sound names override the prefab alias in sfx.py. For implicit sound
        // selection retain the same fallback key as Seq.Capture. Verify the mixed WAV
        // after capture as a separate guard against custom rules and generated audio.
        public static JObject Controls(JObject scene,string path)
        {
            Rate(scene,path);
            if(!(scene["fx"] is JArray effects))throw new RecipeError(path+".fx","fx 배열이 필요하다");
            if(!(scene["size"] is JArray size) || size.Count!=2 ||
               size.Any(x=>x.Type!=JTokenType.Integer || (long)x<=0))
                throw new RecipeError(path+".size","촬영 너비와 높이가 필요하다");
            var locked=(JObject)scene.DeepClone();
            foreach(var k in new[]{"fx","about","concept","review","_memo"})locked.Remove(k);
            locked["fps"]=Fps;
            var sound=new JArray();
            for(int i=0;i<effects.Count;i++)
            {
                if(!(effects[i] is JObject row))throw new RecipeError($"{path}.fx[{i}]","효과 또는 큐 객체가 필요하다");
                if(row["cue"]!=null && row["sound"]==null)continue;
                var entry=new JObject();
                foreach(var k in AudioKeys)
                    if(row[k]!=null)entry[k]=row[k].DeepClone();
                if(string.IsNullOrEmpty((string)row["sound"]))
                    entry["fallback"]=(string)row["mixAs"]??(string)row["cue"]??(string)row["recipe"]??
                        Path.GetFileNameWithoutExtension((string)row["prefab"]);
                sound.Add(entry);
            }
            locked["soundEvents"]=sound;
            return locked;
        }

        public static void Check(JObject first,JObject next,string path)
        {
            foreach(string key in first.Properties().Select(k=>k.Name).Union(next.Properties().Select(k=>k.Name)))
                if(!JToken.DeepEquals(first[key],next[key]))
                    throw new RecipeError(path+"."+key,"비교 조건이 첫 대본과 다르다. 같은 구도·배경·시계·소리로 맞춘다");
        }

        static void Captured(JObject result,bool video,JObject locked)
        {
            var data=(JObject)result["shot"];
            var shots=(data["shots"] as JArray)?.OfType<JObject>().ToList()??new List<JObject>{data};
            var evidence=new JArray();
            var ideas=(JArray)result["ideas"];
            if(shots.Count!=ideas.Count)throw new RecipeError("studies","촬영 수가 후보 수와 다르다");
            for(int i=0;i<shots.Count;i++)
            {
                string dir=Path.GetFullPath(Path.Combine(Forge.ProjectRoot,(string)shots[i]["dir"]));
                var receipt=Compose.Read(Path.Combine(dir,"receipt.json"),"receipt");
                string hash=null;
                if(video)
                {
                    var wav=Path.Combine(dir,"shot.wav");
                    if(!File.Exists(wav))throw new RecipeError("studies.audio","음향이 빠진 촬영본이다. "+dir);
                    hash=ShotDependencies.FileHash(wav);
                }
                evidence.Add(new JObject{["id"]=ideas[i]["id"],["dir"]=shots[i]["dir"],
                    ["fps"]=receipt["fps"],["width"]=receipt["width"],["height"]=receipt["height"],
                    ["keys"]=shots[i]["keys"],["wavSha256"]=hash});
            }
            result["captures"]=evidence;
            for(int i=0;i<evidence.Count;i++)
            {
                var capture=evidence[i];
                if((int?)capture["fps"]!=Fps || (int?)capture["width"]!=(int)locked["size"][0] ||
                   (int?)capture["height"]!=(int)locked["size"][1])
                    throw new RecipeError("studies.size","촬영 결과의 프레임 속도 또는 해상도가 기획과 다르다");
                if(!JToken.DeepEquals(capture["keys"],evidence[0]["keys"]))
                    throw new RecipeError("studies.keys","실제 타격 시각이 다르다");
                if(video && (string)capture["wavSha256"]!=(string)evidence[0]["wavSha256"])
                    throw new RecipeError("studies.audio","실제 혼합한 WAV가 서로 다르다");
            }
            result["audioMatch"]=video && shots.Count>1 ? new JValue(true) : JValue.CreateNull();
        }

        public static JObject Run(string input,JObject brief,Profile p,string pick,bool plan,bool shoot,bool video,bool full)
        {
            if(brief["beats"]!=null)throw new RecipeError("studies","beats와 studies는 별개의 기획 형식이다");
            if(plan && (shoot || video))throw new RecipeError("plan","기획 조회와 촬영은 따로 실행한다");
            if(!(brief["studies"] is JArray variants) || variants.Count==0)
                throw new RecipeError("studies","하나 이상의 후보가 필요하다");
            Rate(brief,"brief");
            string intent=Text(brief,"intent","brief");
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ideas=new JArray();
            var scenes=new List<(string name,JObject scene)>();
            JObject locked=null;
            for(int i=0;i<variants.Count;i++)
            {
                string key=$"studies[{i}]";
                if(!(variants[i] is JObject variant))throw new RecipeError(key,"후보 객체가 필요하다");
                string id=Text(variant,"id",key);
                if(!Key.IsMatch(id)||!ids.Add(id))throw new RecipeError(key+".id","후보 id가 중복되거나 잘못됐다");
                foreach(var k in new[]{"motion","finish","direction"})Text(variant,k,key);
                string rel=Text(variant,"scene",key);
                if(Path.IsPathRooted(rel) || !rel.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
                    throw new RecipeError(key+".scene","기획서 기준의 상대 JSON 경로가 필요하다");
                string path=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(input),rel));
                if(!paths.Add(path))throw new RecipeError(key+".scene","같은 대본을 두 번 비교할 수 없다");
                var scene=Compose.Read(path,key+".scene");
                var controls=Controls(scene,key);
                if(locked==null)locked=controls;else Check(locked,controls,key);
                if(!string.IsNullOrEmpty(pick) && pick!=id)continue;
                var idea=(JObject)variant.DeepClone();
                idea["id"]=id;
                idea["sourceHash"]=ShotDependencies.SceneHash(scene);
                ideas.Add(idea);
                scenes.Add(("study_"+id,scene));
            }
            if(scenes.Count==0)throw new RecipeError("pick","후보 id가 아니다. --plan으로 확인한다");
            var result=new JObject{["ideas"]=ideas,["intent"]=intent,["controls"]=locked,
                ["checkedStudies"]=variants.Count,["selectedStudies"]=scenes.Count};
            if(plan)return result;
            Compose.Save(scenes,Array.Empty<JObject>(),p,input,brief,result,shoot,video,full);
            if((shoot||video) && result["error"]==null)
            {
                try{Captured(result,video,locked);}
                catch(RecipeError ex){result["error"]=ex.Message;result["path"]=ex.Path;}
                File.WriteAllText(Path.Combine((string)result["dir"],"composition.json"),result.ToString(Formatting.Indented));
            }
            return result;
        }
    }
}
