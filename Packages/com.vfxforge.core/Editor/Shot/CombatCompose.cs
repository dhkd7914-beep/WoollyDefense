using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor.Shot
{
    /// The optional Timeline assembly turns markers and camera impulses into portable scene data.
    public interface ICombatDirection
    {
        void Apply(JArray beats, string asset, string key, bool plan);
        JArray Sample(string shape, float duration, Vector3 direction);
    }

    /// A beat moves the attack, its victim, its materials and the camera together. The exported scene
    /// is self-contained: ordinary shot, approve and frame stepping do not depend on a live director.
    public static class CombatCompose
    {
        static readonly string[] Rows=Seq.SeqTimes.Keys;
        static readonly Regex Identifier=new Regex(@"^[a-zA-Z][a-zA-Z_0-9]{0,55}$");
        static string Key(JObject o,string path)
        {
            string id=EffectIdeas.Text(o,"id",path:path+".id");
            if (!Identifier.IsMatch(id)) throw new RecipeError(path+".id","영문자로 시작해 영문자, 숫자, 밑줄만 쓴다(56자까지)");
            return id;
        }
        static float Num(JToken t,string path,float min,float max)
        {
            if ((t?.Type==JTokenType.Float || t?.Type==JTokenType.Integer) && (double)t>=min && (double)t<=max)
                return (float)t;
            throw new RecipeError(path,$"{min}~{max} 사이 숫자가 필요하다");
        }
        static JToken When(JToken value,float at,float length,string path)
        {
            if (value?.Type==JTokenType.String && !string.IsNullOrWhiteSpace((string)value)) return value.DeepClone();
            double t=Math.Round(at+(value==null?0:Num(value,path,-length,length)),4);
            if (t<0 || t>length+.0001) throw new RecipeError(path,"박자 기준 시각이 장면을 벗어났다");
            return new JValue(t);
        }
        static JArray List(JObject dest,string key)
        {
            if(dest[key]==null) dest[key]=new JArray();
            return dest[key] as JArray ?? throw new RecipeError(key,"배열이 필요하다");
        }
        static void Add(JArray to,JToken rows,float at,float length,string path,bool track=false)
        {
            if (!(rows is JArray items)) throw new RecipeError(path,"배열이 필요하다");
            for(int i=0;i<items.Count;i++)
            {
                string p=$"{path}[{i}]";
                if (!(items[i]?.DeepClone() is JObject row)) throw new RecipeError(p,"객체가 필요하다");
                string field=track && row["hit"]!=null ? "hit":"at";
                if (field=="hit" && row["at"]!=null) throw new RecipeError(p,"at과 hit을 함께 쓸 수 없다");
                row[field]=When(row[field],at,length,p+"."+field);
                to.Add(row);
            }
        }

        // Peak blade speed and contact with the target need not coincide. Shift the dependent
        // cues once, in scene seconds. Numeric clip placement and start/end anchors stay intact.
        static void AlignContacts(JObject scene,JToken offsets)
        {
            if (!(offsets is JObject map)) throw new RecipeError("contactOffsets","동작 사건별 보정 초를 적는다");
            var actors=new HashSet<string>((scene["actors"] as JArray ?? new JArray()).OfType<JObject>().Select(a=>(string)a["name"]));
            var shifts=new Dictionary<string,float>();
            var used=new HashSet<string>();
            string Canonical(Seq.SeqTimes.Ref r)=>r.actor+":"+r.kind+(r.nth==1?"":"#"+r.nth);
            foreach (var pair in map.Properties())
            {
                var path="contactOffsets."+pair.Name;
                var r=Seq.SeqTimes.Parse(pair.Name,path);
                if (!actors.Contains(r.actor) || pair.Name!=Canonical(r))
                    throw new RecipeError(path,"배우와 사건 번호만 쓴다(첫 타격은 hero:swing, 다음은 hero:swing#2)");
                shifts.Add(pair.Name,Num(pair.Value,path,-.25f,.25f));
            }
            void Shift(JToken row,string field)
            {
                if (row?[field]?.Type!=JTokenType.String) return;
                var s=(string)row[field];
                if (!actors.Contains(s.Split(':')[0])) return; // also allows fx:arrive
                var r=Seq.SeqTimes.Parse(s,row[field].Path);
                string key=Canonical(r);
                if (r.point!="contact" || !shifts.TryGetValue(key,out var delta)) return;
                used.Add(key);
                double total=Math.Round(r.offset+delta,5);
                row[field]=key+(total==0?"":total.ToString("+0.#####;-0.#####",CultureInfo.InvariantCulture));
            }
            foreach (var k in Rows)
                if (scene[k] is JArray rows) foreach (JObject row in rows) Shift(row,"at");
            if (scene["tracks"] is JObject tracks)
                foreach (var t in tracks.Properties())
                    foreach (JObject row in t.Value) { Shift(row,"at"); Shift(row,"hit"); }
            foreach (JObject row in scene["review"]["beats"]) Shift(row,"at");
            foreach (var k in shifts.Keys)
                if (!used.Contains(k)) throw new RecipeError("contactOffsets."+k,"해당 접촉 시점을 쓰는 박자가 없다");
        }

        static void Recoil(JObject scene,JObject x,float at,float length,string p,ICombatDirection adapter,bool plan)
        {
            string shape=EffectIdeas.Text(x,"shape",path:p+".shape");
            if(!new[]{"Recoil","Bump","Explosion","Rumble"}.Contains(shape))
                throw new RecipeError(p+".shape","Recoil, Bump, Explosion, Rumble 중 하나를 쓴다");
            float dur=Num(x["dur"],p+".dur",.025f,2), amp=Num(x["amp"],p+".amp",0,1);
            if(!(x["direction"] is JArray a) || a.Count!=3) throw new RecipeError(p+".direction","카메라 기준 [오른쪽, 위, 앞]을 쓴다");
            float Axis(int i)=>Num(a[i],p+".direction",-10,10);
            var axis=new Vector3(Axis(0),Axis(1),Axis(2));
            if(axis.sqrMagnitude<.00001f) throw new RecipeError(p+".direction","0이 아닌 방향이 필요하다");
            var start=When(x["at"],at,length,p+".at");
            if(plan) return;
            if(adapter==null) throw new RecipeError(p,"Cinemachine 3과 Timeline 1.8이 필요하다");
            List(scene,"shake").Add(new JObject { ["at"]=start, ["amp"]=amp, ["dur"]=dur, ["shape"]=shape,
                ["samples"]=adapter.Sample(shape,dur,axis.normalized) });
        }

        public static JObject Build(JObject source,JObject brief,ICombatDirection adapter=null,bool plan=false)
        {
            foreach(var prop in brief.Properties())
                if(!new[]{"scene","intent","motif","id","beats","recipes","views","timeline","clockSource","contactOffsets"}.Contains(prop.Name))
                    throw new RecipeError(prop.Name,"모르는 전투 기획 항목이다");
            var scene=(JObject)source.DeepClone();
            string id=Key(brief,"brief"), intent=EffectIdeas.Text(brief,"intent");
            float len=Num(scene["length"],"scene.length",.01f,3600);
            if(!(brief["beats"]?.DeepClone() is JArray beats) || beats.Count==0 || beats.Count>24)
                throw new RecipeError("beats","전투 동작을 1~24개 적는다");
            var review=new JObject { ["intent"]=intent, ["motif"]=EffectIdeas.Text(brief,"motif"), ["beats"]=new JArray() };
            if ((brief["views"] ?? scene["review"]?["views"]) is JToken views) review["views"]=views;
            scene["review"]=review;
            var cueList=new JArray();
            var names=new HashSet<string>();
            void CheckTimes()
            {
                float last=-1;
                for(int i=0;i<beats.Count;i++)
                {
                    string p=$"beats[{i}]";
                    var b=beats[i] as JObject ?? throw new RecipeError(p,"박자는 객체로 적는다");
                    float t=Num(b["at"],p+".at",0,len);
                    if (t<=last) throw new RecipeError(p+".at","이전 박자보다 늦어야 한다");
                    last=t;
                }
            }
            CheckTimes();
            foreach(JObject b in beats)
            {
                if (!names.Add(Key(b,"beat"))) throw new RecipeError("beats.id","같은 id가 둘이다");
                foreach(var prop in b.Properties())
                    if(!Rows.Contains(prop.Name) && !new[]{"at","id","name","expect","see","holdFrame","tracks","impulse"}.Contains(prop.Name))
                        throw new RecipeError("beats."+prop.Name,"모르는 박자 항목이다");
            }
            Action synchronize=null;
            if(brief["clockSource"]!=null && brief["timeline"]==null)throw new RecipeError("clockSource","연결할 Timeline을 지정한다");
            if (brief["timeline"]!=null)
            {
                var path=EffectIdeas.Text(brief,"timeline");
                if(!Regex.IsMatch(path,@"^Assets/(?:[\w-]+/)*[\w-]+\.playable$"))
                    throw new RecipeError("timeline","Assets 아래 .playable 경로가 필요하다");
                if(adapter==null && !plan) throw new RecipeError("timeline","Timeline 1.8과 Cinemachine 3 패키지가 필요하다");
                if(brief["clockSource"]!=null) synchronize=BeatClock.Stage(beats,path,id,(string)brief["clockSource"],adapter as IBeatClock);
                else adapter?.Apply(beats,path,id,plan);
                CheckTimes();
            }
            for(int i=0;i<beats.Count;i++)
            {
                var b=(JObject)beats[i]; float at=(float)b["at"];
                string path=$"beats[{i}]";
                var checkpoint=new JObject{["name"]=EffectIdeas.Text(b,"name",path:path+".name"),
                    ["at"]=When(b["see"],at,len,path+".see"),["expect"]=EffectIdeas.Text(b,"expect",path:path+".expect")};
                if (b["holdFrame"]!=null) checkpoint["holdFrame"]=b["holdFrame"];
                ((JArray)review["beats"]).Add(checkpoint);
                if (b["tracks"]!=null)
                {
                    var added=b["tracks"] as JObject ?? throw new RecipeError(path+".tracks","배우별 동작이 필요하다");
                    if(scene["tracks"]==null) scene["tracks"]=new JObject();
                    foreach(var m in added.Properties())
                        Add(List((JObject)scene["tracks"],m.Name),m.Value,at,len,path+".tracks."+m.Name,true);
                }
                foreach(string row in Rows)
                    if (b[row]!=null) Add(List(scene,row),b[row],at,len,path+"."+row);
                if(b["impulse"]!=null) Recoil(scene,b["impulse"] as JObject ?? throw new RecipeError(path+".impulse","객체가 필요하다"),
                    at,len,path+".impulse",adapter,plan);
                cueList.Add(new JObject{["id"]=b["id"],["name"]=b["name"],["at"]=at,["intent"]=b["expect"],
                    ["actions"]=new JArray(b.Properties().Where(x=>Rows.Contains(x.Name)||x.Name=="tracks"||x.Name=="impulse").Select(x=>x.Name))});
            }
            scene["concept"]=new JObject { ["id"]=id,["intent"]=intent,["beats"]=cueList };
            if(brief["contactOffsets"]!=null)
            {
                AlignContacts(scene,brief["contactOffsets"]);
                scene["concept"]["contactOffsets"]=brief["contactOffsets"];
            }
            Seq.Seq.CheckCues(scene["fx"] as JArray, "fx");
            scene["about"]=intent;
            ReviewPlan.Parse(scene);
            if(!plan)synchronize?.Invoke();
            return scene;
        }

        internal static JObject Run(string input,JObject brief,Profile p,string pick,bool plan,bool shoot,bool video,bool full)
        {
            string id=Key(brief,"brief");
            if(!string.IsNullOrEmpty(pick) && pick!=id) throw new RecipeError("pick","이 전투 기획의 id와 다르다");
            if(plan && (shoot||video)) throw new RecipeError("plan","기획 조회와 촬영은 따로 실행한다");
            string Local(string name)=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(input),name));
            var sourcePath=Local(EffectIdeas.Text(brief,"scene"));
            var source=Compose.Read(sourcePath,"scene");
            var bridgeType=TypeCache.GetTypesDerivedFrom<ICombatDirection>().FirstOrDefault(t=>!t.IsAbstract && !t.IsInterface);
            var adapter=bridgeType==null?null:(ICombatDirection)Activator.CreateInstance(bridgeType);
            var scene=Build(source,brief,adapter,plan);
            var recipes=new Dictionary<string,JObject>();
            if (brief["recipes"]!=null)
            {
                if (!(brief["recipes"] is JArray paths)) throw new RecipeError("recipes","조립표 파일 경로의 배열이 필요하다");
                foreach(var path in paths)
                {
                    if(path.Type!=JTokenType.String) throw new RecipeError("recipes","조립표 경로가 필요하다");
                    var recipe=Compose.Read(Local((string)path),"recipes");
                    var name=EffectIdeas.Text(recipe,"name");
                    if(!Identifier.IsMatch(name) || recipes.ContainsKey(name)) throw new RecipeError("recipes","조립표 이름이 잘못됐거나 중복된다");
                    recipe["name"]=name+"_"+ShotStore.SourceHash(recipe).Substring(0,8);
                    recipes.Add(name,recipe);
                }
            }
            foreach (var item in (scene["fx"] as JArray ?? new JArray()).OfType<JObject>())
                if(item["recipe"]?.Type==JTokenType.String && recipes.TryGetValue((string)item["recipe"],out var r)) item["recipe"]=r["name"];
            var result=new JObject{["ideas"]=new JArray(scene["concept"]),["timeline"]=brief["timeline"],["directionAvailable"]=adapter!=null};
            if(plan) return result;
            return Compose.Save(new[]{("combat_"+id,scene)},recipes.Values,p,sourcePath,brief,result,shoot,video,full);
        }
    }
}
