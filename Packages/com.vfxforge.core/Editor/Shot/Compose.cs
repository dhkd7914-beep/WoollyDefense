using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Shot
{
    /// 기획서 → 서로 다른 설계 → 편집 가능한 표준 조립표와 장면 → 기존 shot.
    public static class Compose
    {
        public sealed class Draft
        {
            public EffectIdeas.Idea idea;
            public JObject scene, ground, flight;
            public List<JObject> cues = new List<JObject>();
        }

        public static Draft Make(JObject source, JObject brief, EffectIdeas.Idea idea)
        {
            var scene = (JObject)source.DeepClone();
            string id = EffectIdeas.Text(brief, "projectile", "bolt");
            if (!(scene["fx"] is JArray fx)) throw new RecipeError("scene.fx","발사체가 있는 장면이 필요하다");
            var casts = scene["castHands"] as JArray;
            var decl = casts?.OfType<JObject>().FirstOrDefault(d => (string)d["projectile"] == id);
            if (decl == null) throw new RecipeError("scene.castHands", $"'{id}'를 내보내는 배우와 손을 선언한다");
            string actor=EffectIdeas.Text(decl,"actor"), hand=EffectIdeas.Text(decl,"hand");
            if (hand!="left" && hand!="right" && hand!="auto") throw new RecipeError("scene.castHands.hand","left, right 또는 auto가 필요하다");
            var bolt = fx.OfType<JObject>().FirstOrDefault(e => (string)e["id"] == id);
            if (bolt == null || bolt["to"]?.Type != JTokenType.String || bolt["at"]==null ||
                (bolt["dur"]?.Type != JTokenType.Float && bolt["dur"]?.Type != JTokenType.Integer))
                throw new RecipeError("scene.fx", $"'{id}'에 at, to(배우.부위), dur를 적는다");
            string joint = hand=="auto" ? EffectIdeas.Text(bolt,"where") : actor + (hand=="left"?".lhand":".rhand");
            if (joint!=actor+".lhand" && joint!=actor+".rhand" && joint!=actor+".tip")
                throw new RecipeError("scene.fx.where", "자동 시전은 배우의 lhand, rhand, tip에서 시작해야 한다");
            string[] destination = ((string)bolt["to"]).Split('.');
            bool HasActor(string name) => (scene["actors"] as JArray)?.OfType<JObject>().Any(a => (string)a["name"]==name) == true;
            if (destination.Length!=2 || !HasActor(destination[0]) || !HasActor(actor))
                throw new RecipeError("scene.fx.to","시전자와 받는 배우가 대본에 있어야 한다");
            float seconds = (float)bolt["dur"];
            if (!(seconds>=.12f && seconds<=2.5f)) throw new RecipeError("scene.fx.dur","비행 시간은 0.12~2.5초를 지원한다");
            if (brief["replace"] != null && !(brief["replace"] is JArray))
                throw new RecipeError("replace","교체할 기존 fx id의 배열이 필요하다");
            foreach (var old in (brief["replace"] as JArray ?? new JArray()))
            {
                var entry = fx.OfType<JObject>().FirstOrDefault(e => old.Type == JTokenType.String && (string)e["id"]==(string)old);
                if (entry == null || entry == bolt) throw new RecipeError("replace",$"교체할 보조 fx id를 확인한다({old})");
                entry.Remove();
            }
            var signals = scene["signal"] as JArray ?? new JArray();
            string markId = id + "_trace";
            if (fx.OfType<JObject>().Any(e => (string)e["id"] == markId))
                throw new RecipeError("scene.fx",$"생성할 id가 이미 있다({markId})");
            string hit = id + ":arrive";
            float lead = seconds+.26f;
            string Offset(float t) => hit + t.ToString("+0.####;-0.####",CultureInfo.InvariantCulture);
            var flight=EffectScore.Flight(idea,seconds);
            var ground=EffectScore.Ground(idea,lead);
            // 기존 프리팹의 팔로우·크기·속도·offset 등을 새 비행체에 물려 주지 않는다.
            var carrier = new JObject
            {
                ["id"]=id, ["at"]=bolt["at"], ["where"]=joint, ["to"]=bolt["to"], ["dur"]=seconds,
                ["recipe"]=flight["name"], ["look"]="", ["align3D"]=true
            };
            foreach (string k in new[] {"sound","pitch","gain","strength","role","arcHeight","ease"})
                if (bolt[k]!=null) carrier[k]=bolt[k];
            bolt.Replace(carrier);
            // auto는 사건 시각을 푼 뒤, 명시한 bind만 옮긴다. 수동 표본에서는 같은 배우의 charge/launch를 맞춘다.
            if (hand!="auto")
            {
                foreach (JObject item in fx.OfType<JObject>())
                {
                    var key = (string)item["id"];
                    var where = item["where"];
                    if ((key!="charge" && key!="launch") || where?.Type!=JTokenType.String ||
                        !((string)where).StartsWith(actor+".",StringComparison.Ordinal)) continue;
                    item["where"]=joint;
                    item["follow"]=key=="charge";
                }
            }
            var cues = new List<JObject>();
            if (brief["cues"]!=null)
            {
                if (!(brief["cues"] is JObject ids)) throw new RecipeError("cues","charge, launch, impact에 해당하는 fx id가 필요하다");
                var used=new HashSet<string> { id };
                foreach (var prop in ids.Properties())
                {
                    string phase=prop.Name, key="cues."+phase;
                    if (phase!="charge" && phase!="launch" && phase!="impact")
                        throw new RecipeError(key,"charge, launch, impact를 쓴다");
                    string cueId=EffectIdeas.Text(ids,phase,path:key);
                    var item=fx.OfType<JObject>().FirstOrDefault(e=>(string)e["id"]==cueId);
                    if (item==null || item["to"]!=null || !used.Add(cueId))
                        throw new RecipeError(key,"장면에 남아 있는 서로 다른 보조 fx id가 필요하다");
                    float life=0;
                    if (phase=="charge")
                    {
                        if ((item["life"]?.Type!=JTokenType.Float && item["life"]?.Type!=JTokenType.Integer) ||
                            !((float)item["life"]>=.15f && (float)item["life"]<=5f))
                            throw new RecipeError(key,"손에 맺힐 시간은 원본 fx.life에 0.15~5초로 적는다");
                        life=(float)item["life"];
                    }
                    if(phase!="impact")
                    {
                        if (hand=="auto" && !(decl["bind"] as JArray ?? new JArray()).Any(v=>(string)v==cueId))
                            throw new RecipeError(key,"발사 때 함께 움직일 효과를 castHands.bind에 적는다");
                        if (hand!="auto") item["where"]=joint;
                        item["follow"]=phase=="charge";
                    }
                    var cue=EffectScore.Cue(idea,phase,life);
                    cues.Add(cue);
                    foreach(string k in new[]{"prefab","size","rate","life","tail","tint","alpha","offset","variant"})
                        item.Remove(k);
                    item["recipe"]=cue["name"]; item["look"]="";
                }
            }
            fx.Add(new JObject
            {
                ["id"]=markId, ["at"]=Offset(-lead), ["where"]=destination[0]+".root", ["dir"]="to:"+actor+".root",
                ["ground"]=true, ["center"]="fixed", ["recipe"]=ground["name"], ["look"]=""
            });
            signals.Add(new JObject { ["at"]=hit, ["fx"]=markId, ["name"]=EffectScore.Trigger, ["flowInStop"]=true });
            scene["signal"]=signals;
            var beats = new JArray();
            void Beat(string name,JToken at,string expect) => beats.Add(new JObject { ["name"]=name,["at"]=at,["expect"]=expect });
            string label=hand=="auto"?"시전 손":hand=="left"?"왼손":"오른손";
            Beat("예고",Offset(-seconds-.07f),idea.setup);
            Beat("발사",carrier["at"],$"뻗은 {label}에서 {idea.name}의 첫 윤곽이 나온다. 반대편 손은 비어 있다.");
            Beat("비행",Offset(-seconds*.5f),"비행체에 그려진 모양과 먼저 생긴 지면의 모양이 서로 닮았다.");
            Beat("접촉",hit,"발사체가 닿는 지점과 먼저 그린 자국들의 중심이 일치한다.");
            if ((scene["hitstop"] as JArray)?.OfType<JObject>().Any(h => (string)h["at"]==hit &&
                ((float?)h["rate"]??0)==0 && (float?)h["dur"]>=.085f)==true)
                beats.Add(new JObject { ["name"]="정지 중 전환", ["at"]=hit, ["holdFrame"]=3, ["expect"]="기존 자국과 다음 움직임이 함께 보인다." });
            Beat("전개",Offset(.11f),idea.payoff);
            Beat("결실",Offset(.26f),idea.payoff);
            Beat("여운",Offset(.53f),idea.residue);
            Beat("해체",Offset(.98f),"표식이 남아 판정 범위가 계속되는 것처럼 보이지 않는다.");
            var review = new JObject { ["intent"]=idea.premise, ["motif"]=idea.name + " · " + idea.payoff, ["beats"]=beats };
            if (scene["review"]?["views"] is JArray views) review["views"]=views;
            scene["review"]=review;
            scene["about"]=idea.name+" — "+idea.setup+" "+idea.payoff+" "+idea.residue;
            scene["concept"]=JObject.FromObject(idea);
            return new Draft { idea=idea, scene=scene, flight=flight, ground=ground, cues=cues };
        }

        internal static JObject Read(string path,string key)
        {
            if (!File.Exists(path)) throw new RecipeError(key,$"파일이 없다({path})");
            try { return JObject.Parse(File.ReadAllText(path)); }
            catch (JsonReaderException e) { throw new RecipeError(key,e.Message); }
        }

        public static object Run(string file, Profile p, string pick, bool plan, bool shoot, bool video, bool full)
        {
            var input=Path.GetFullPath(Path.Combine(Forge.ProjectRoot,file));
            var brief=Read(input,"file");
            if(brief["studies"]!=null) return StudyCompose.Run(input,brief,p,pick,plan,shoot,video,full);
            if (brief["beats"]!=null)
                return CombatCompose.Run(input,brief,p,pick,plan,shoot,video,full);
            var ideas=EffectIdeas.Plan(brief);
            if (!string.IsNullOrEmpty(pick)) ideas.RemoveAll(i => i.id!=pick);
            if (ideas.Count==0) throw new RecipeError("pick","이 기획의 후보 id가 아니다. --plan으로 확인한다");
            var result=new JObject { ["ideas"]=JArray.FromObject(ideas) };
            if (plan)
            {
                if (shoot || video) throw new RecipeError("plan","기획 조회와 촬영은 따로 실행한다");
                return result;
            }
            var sourcePath=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(input),EffectIdeas.Text(brief,"scene")));
            var source=Read(sourcePath,"scene");
            var drafts=ideas.Select(i=>Make(source,brief,i)).ToList();
            return Save(drafts.Select(d=>("cast_"+d.idea.id,d.scene)),
                drafts.SelectMany(d=>new[]{d.flight,d.ground}.Concat(d.cues)),p,sourcePath,brief,result,shoot,video,full);
        }

        internal static JObject Save(IEnumerable<(string name,JObject scene)> scenes, IEnumerable<JObject> layers,
            Profile p,string sourcePath,JObject brief,JObject result,bool shoot,bool video,bool full)
        {
            var reg=KindRegistry.Load();
            var folder=Path.GetFullPath(Path.Combine(Forge.ProjectRoot,p.recipes));
            var recipes=new Dictionary<string,string>();
            foreach (var raw in layers)
            {
                var errors=RecipeCheck.Run(RecipeLoader.FromJObject(raw),p,reg);
                if (errors.Count>0) throw new RecipeError("compose.recipe",string.Join(", ",errors));
                var path=Path.Combine(folder,(string)raw["name"]+".json");
                if (File.Exists(path) && !JToken.DeepEquals(Read(path,"recipe"),JObject.Parse(raw.ToString(Formatting.None))))
                    throw new RecipeError("recipe",$"이미 편집한 조립표가 있어 덮어쓰지 않았다({path})");
                recipes[path]=raw.ToString(Formatting.Indented);
            }
            Directory.CreateDirectory(folder);
            foreach (var pair in recipes)
                if (!File.Exists(pair.Key)) File.WriteAllText(pair.Key,pair.Value);
            string dir=ShotStore.Next(Path.Combine(Forge.ProjectRoot,"Logs","VfxForge"),"compositions");
            var files=new List<string>();
            foreach (var d in scenes)
            {
                string name=d.name+"_"+ShotStore.SourceHash(d.scene).Substring(0,8);
                var path=Path.Combine(dir,name+".json");
                File.WriteAllText(path,d.scene.ToString(Formatting.Indented));
                files.Add(path);
            }
            result["dir"]=dir;
            result["scenes"]=JArray.FromObject(files);
            result["recipes"]=JArray.FromObject(recipes.Keys);
            result["source"]=sourcePath;
            result["brief"]=brief;
            var manifest=Path.Combine(dir,"composition.json");
            File.WriteAllText(manifest,result.ToString(Formatting.Indented));
            if (shoot || video)
            {
                var shot=JObject.FromObject(ShotRunner.Run(files,video,full));
                result["shot"]=shot;
                if (shot["error"]!=null) { result["error"]=shot["error"]; result["path"]=shot["path"]; }
                File.WriteAllText(manifest,result.ToString(Formatting.Indented));
            }
            return result;
        }
    }
}
