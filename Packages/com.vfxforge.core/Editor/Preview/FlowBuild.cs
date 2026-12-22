using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using VfxForge.Editor.Seq;
using VfxForge.Editor.Shot;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class FlowBuild
    {
        public const string Folder="Assets/VfxForge/Art/Flow/";
        public static readonly string[] ElementMaps={"elements/BasinSlope","elements/FlameEddy","elements/SlateGrain"};
        public static string ValidId(string id)
        {
            if (!Regex.IsMatch(id??"", @"\A[A-Za-z][A-Za-z0-9_-]{0,47}\z") ||
                Regex.IsMatch(id,@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$",RegexOptions.IgnoreCase))
                throw new RecipeError("flow.id","영문자로 시작하는 48자 이내 이름이 필요하다");
            return id;
        }
        public static void Finish(Material mat,JObject f)
        {
            var fields=new HashSet<string>{"maps"};
            void Set(string k,string prop,float fallback,float low,float high)
            {
                fields.Add(k);
                JToken j=f?[k];
                float v=(float?)j??fallback;
                if((j!=null && j.Type!=JTokenType.Float && j.Type!=JTokenType.Integer) || !(v>=low && v<=high)
                    || (k=="finish" && v!=Mathf.Round(v)))
                    throw new RecipeError("surface."+k,$"범위는 {low}~{high}이다");
                mat.SetFloat(prop,v);
            }
            void Tint(string k,string prop)
            {
                fields.Add(k);
                if(f?[k]==null)return;
                var v=(string)f[k];
                if(!Regex.IsMatch(v??"",@"\A#[0-9a-fA-F]{6}\z") || !ColorUtility.TryParseHtmlString(v,out var color))
                    throw new RecipeError("surface."+k,"색상은 #RRGGBB 형식이 필요하다");
                mat.SetColor(prop,color);
            }
            Set("finish","_Finish",0,0,3);
            Set("tearing","_Breakup",1,0,2);
            Set("foam","_Froth",1,0,2);
            Set("water","_Water",0,0,1);
            Set("roughness","_Roughness",.22f,.02f,1);
            Set("current","_Current",1,-3,3);
            Set("refraction","_Refraction",0,0,2);
            Set("density","_Density",1,.1f,5);
            Set("chop","_Chop",1,0,2);
            Tint("deep","_Deep");Tint("shallow","_Shallow");Tint("air","_FoamTint");
            if(f!=null)foreach(var field in f.Properties())
                if(!fields.Contains(field.Name))throw new RecipeError("surface."+field.Name,"지원하지 않는 물성이다");
        }
        public static Material MaterialFor(string id,JObject finish)
        {
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.vfxforge.core/Shaders/Flow.shader");
            if(!shader || shader.name!="VfxForge/FlowSheet" || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("FlowSheet shader unavailable");
            var mat=new Material(shader){name=id+" Water"};
            try
            {
                string[] slots={"_Slope","_Eddy","_Grain"};
                var maps=finish?["maps"]?.ToObject<string[]>()??ElementMaps;
                if(maps.Length!=3)throw new RecipeError("surface.maps","세 맵을 지정한다");
                for(int i=0;i<3;i++)
                {
                    if(!Regex.IsMatch(maps[i],@"\A[\w-]+/[\w-]+\z")) throw new RecipeError("surface.maps","set/map 형식이 필요하다");
                    var tex=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/"+maps[i]+".png");
                    if(!tex) throw new InvalidOperationException("Missing IlluGen output "+maps[i]);
                    var importer=AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) as TextureImporter;
                    if(!importer || importer.sRGBTexture || importer.wrapMode!=TextureWrapMode.Repeat || !importer.mipmapEnabled)
                        throw new RecipeError("surface.maps",maps[i]+" 선형 데이터, 반복, 밉맵 설정이 필요하다");
                    mat.SetTexture(slots[i],tex);
                }
                Finish(mat,finish);
                return mat;
            }
            catch
            {
                Object.DestroyImmediate(mat);
                throw;
            }
        }
        public static string Bake(string id, FlowScore score, FlowTrace trace, JObject finish,bool shape=true,bool paint=true)
        {
            string dir=Folder+ValidId(id)+"/";
            if(!shape && !paint)return dir+id+".prefab";
            TextureCache.EnsureFolder(dir.TrimEnd('/'));
            if(!shape)
            {
                using var patch=new GeneratedAssetBatch("VfxForge-Flow-"+id);
                var fresh=MaterialFor(id,finish);
                try
                {
                    patch.Save(fresh,dir+id+".mat");
                    patch.Commit();
                    return dir+id+".prefab";
                }
                finally {if(fresh && !EditorUtility.IsPersistent(fresh)) Object.DestroyImmediate(fresh);}
            }
            var world=EditorSceneManager.NewPreviewScene();
            var temp=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Flow-"+id);
                var mat=paint?MaterialFor(id,finish):AssetDatabase.LoadAssetAtPath<Material>(dir+id+".mat");
                if(!mat)throw new IOException("Missing material "+id);
                if(paint)temp.Add(mat);
                var root=new GameObject(id);
                SceneManager.MoveGameObjectToScene(root,world);
                var pose=root.AddComponent<FlowMotion>();
                pose.recording=trace; pose.score=score;
                pose.skin=root.AddComponent<MeshFilter>();
                var mesh=new Mesh{name=id+" Crest"};
                temp.Add(mesh);
                var geo=new FlowSurface();
                geo.Draw(new FlowPath(trace,score),score,Mathf.Lerp(score.release,score.rejoin,.6f));
                geo.Upload(mesh);
                pose.skin.sharedMesh=batch.Save(mesh,dir+id+"Rest.asset");
                var renderer=root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=paint?batch.Save(mat,dir+id+".mat"):mat;
                renderer.receiveShadows=false;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.lightProbeUsage=LightProbeUsage.Off;
                renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
                pose.surface=renderer;
                batch.Prefab(root,dir);
                batch.Commit();
                AssetDatabase.SaveAssets();
                return dir+id+".prefab";
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(world);
                foreach(var o in temp) if(o && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
            }
        }
        public static FlowScore Score(JObject spec,float length,float autoImpact)
        {
            var score=new FlowScore{impact=autoImpact};
            if(spec["score"] is JObject fields)
                JsonConvert.PopulateObject(fields.ToString(),score,new JsonSerializerSettings{MissingMemberHandling=MissingMemberHandling.Error});
            score.end=length;
            return score;
        }
        public static Action Synchronize(JObject spec,string id,FlowScore score)
        {
            var rows=new JArray();
            void Event(string key,string label,float t)=>rows.Add(new JObject{["id"]=key,["name"]=label,["at"]=t});
            Event("touch","물들이기",score.touch);
            Event("release","이탈",score.release);
            Event("rejoin","재결합",score.rejoin);
            Event("strike","타격",score.impact);
            Action apply=BeatClock.Stage(rows,(string)spec["timeline"],id,(string)spec["clockSource"]??"script");
            score.touch=(float)rows[0]["at"];
            score.release=(float)rows[1]["at"];
            score.rejoin=(float)rows[2]["at"];
            score.impact=(float)rows[3]["at"];
            score.Validate();
            return apply;
        }
        public sealed class FlowPlan
        {
            public FlowRecorder record;
            public FlowScore score;
            public Action commit;
            public JObject scene,metrics;
        }
        public static FlowPlan Probe(JObject source)=>Probe(source,null,0);
        internal static FlowPlan Probe(JObject source,FlowRecorder known,float initial)
        {
            var spec=(JObject)source["flow"]??throw new RecipeError("flow","설정이 필요하다");
            string id=ValidId((string)spec["id"]), actor=(string)spec["actor"], foe=(string)spec["target"];
            int index=(int?)spec["index"]??0;
            string hand=(string)spec["hand"];
            var scene=(JObject)source.DeepClone();
            scene.Remove("flow");
            var window=spec["window"]?.ToObject<float[]>();
            if(window==null || window.Length!=2) throw new RecipeError("flow.window","검격 시각 범위를 지정한다");
            var record=known??FlowRecorder.Record(scene,actor,hand,index,foe,window[0],window[1]);
            float before=known==null?record.nearest:initial;
            var score=Score(spec,(float)scene["length"],Mathf.Round(before*60)/60);
            var commit=Synchronize(spec,id,score);
            float shift=score.impact-before;
            if(spec["syncClip"]!=null && Mathf.Abs(shift)>.00001f)
            {
                var clips=scene["tracks"][actor].OfType<JObject>().ToList();
                var matches=clips.Where(k=>(string)k["clip"]==(string)spec["syncClip"]).ToList();
                if(matches.Count!=1)throw new RecipeError("flow.syncClip","조절할 검격 클립 하나를 지정한다");
                var clip=matches[0]; int n=clips.IndexOf(clip);
                float at=(float)clip["at"]+shift;
                if(at<0 || (n>0 && at<=(float)clips[n-1]["at"]) || (n+1<clips.Count && at>=(float)clips[n+1]["at"]))
                    throw new RecipeError("flow.syncClip","이동한 검격이 이웃 클립을 넘어선다");
                clip["at"]=at;
                if(known==null)record=FlowRecorder.Record(scene,actor,hand,index,foe,Mathf.Max(0,window[0]+shift),window[1]+shift);
            }
            score.strikeFraction=record.fraction;
            score.Validate();
            var metrics=new JObject {["id"]=id,["gap"]=record.gap,["nearest"]=record.nearest,
                ["before"]=before,["shift"]=shift,["angle"]=score.angle,["clockSource"]=(string)spec["clockSource"]??"script",
                ["speed"]=record.speed,["fraction"]=record.fraction,["impact"]=score.impact,
                ["skewFrames"]=Mathf.Abs(record.nearest-score.impact)*60,
                ["bladeHash"]=ShotStore.Hash(JsonUtility.ToJson(record.trace)),
                ["formHash"]=ShotStore.Hash(JsonUtility.ToJson(score)),
                ["surfaceHash"]=ShotStore.SourceHash(spec["surface"])};

            if(Mathf.Abs(score.impact-record.nearest)>.01667f)
                throw new RecipeError("flow.window","타격이 한 장 넘게 어긋났다");
            if(!(record.gap<=((float?)spec["maxGap"]??.2f)))
                throw new RecipeError("flow.target","칼과 표적의 거리가 허용치를 넘었다 ("+record.gap+" m)");
            return new FlowPlan{record=record,score=score,scene=scene,metrics=metrics,commit=commit};
        }
        public static JObject Compile(JObject source,string destination,bool shoot=true,bool full=false)=>
            WriteTake(source,destination,shoot,full,null,true,true,null,false);
        internal static JObject WriteTake(JObject source,string destination,bool shoot,bool full,FlowPlan plan,
            bool shape,bool paint,string prior,bool remix,string reuseWav=null)
        {
            var spec=(JObject)source["flow"]??throw new RecipeError("flow","설정이 필요하다");
            string id=ValidId((string)spec["id"]), actor=(string)spec["actor"], foe=(string)spec["target"];
            int index=(int?)spec["index"]??0;
            string hand=(string)spec["hand"];
            if(Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("Choose a new take directory: "+destination);
            Directory.CreateDirectory(destination);
            plan??=Probe(source);
            var scene=plan.scene;
            var score=plan.score;
            var record=plan.record;
            var metrics=plan.metrics;
            void Write(string name,JToken item)=>File.WriteAllText(Path.Combine(destination,name),item.ToString(Formatting.Indented));
            Write("contact.json",metrics);
            File.WriteAllText(Path.Combine(destination,"motion.json"),JsonUtility.ToJson(record));
            string prefab=Bake(id,score,record.trace,spec["surface"] as JObject,shape,paint);
            var beatMap=(JObject)scene["authorEvents"]??new JObject();
            beatMap["touch"]=new JObject {["at"]=score.touch};
            beatMap["strike"]=new JObject {["at"]=score.impact,["angle"]=score.angle};
            beatMap["release"]=new JObject {["at"]=score.release};
            beatMap["rejoin"]=new JObject {["at"]=score.rejoin};
            scene["authorEvents"]=beatMap;
            if (spec["reaction"] is JObject react)
            {
                var row=(JObject)react.DeepClone();
                row["at"]=score.impact;
                ((JArray)scene["tracks"][foe]).Add(row);
            }
            var effects=(JArray)scene["fx"]??new JArray();
            if(spec["light"] is JArray light)
            {
                var pose=record.trace.At(score.impact);
                var at=Vector3.Lerp(pose.hilt,pose.tip,score.strikeFraction);
                effects.Add(new JObject{["cue"]="flow_light",["where"]=new JArray(at.x,at.y,at.z),
                    ["contactGlow"]=light.DeepClone(),["eventRef"]="strike"});
            }
            effects.Insert(0,new JObject{["id"]="current",["at"]=0f,["where"]=new JArray(0,0,0),
                ["dir"]="0",["prefab"]=prefab,["tail"]=0f,["group"]="flow",["contactRef"]="strike",
                ["bladeBinding"]=new JObject{["actor"]=actor,["hand"]=hand,["index"]=index}});
            scene["fx"]=effects;
            scene["flowCheck"]=true;
            string file=Path.Combine(destination,id+".json");
            Write(id+".json",scene);
            Write("source.json",source);
            var output=new JObject{["prefab"]=prefab,["scene"]=file,["contact"]=metrics};
            if(shoot)
            {
                var shot=prior==null?JObject.FromObject(ShotRunner.Run(new[]{file},true,full,Path.Combine(destination,"shots"),reuseWav)):
                    FlowRemix.Copy(prior,destination,id,scene,remix,full);
                output["shot"]=shot;
                Write("result.json",output);
                if(shot["error"]!=null || shot["video"]==null) throw new InvalidOperationException(shot.ToString().Substring(0,Math.Min(720,shot.ToString().Length)));
            }
            plan.commit?.Invoke();
            Write("result.json",output);
            return output;
        }
        public static JObject Read(string filename)
        {
            JObject Resolve(string file,int depth)
            {
                if(depth>12)throw new RecipeError("base","순환 상속 또는 너무 깊은 설정이다");
                var input=JObject.Parse(File.ReadAllText(file),new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                if(input["base"]==null)return input;
                var parent=ValidId((string)input["base"]);
                input.Remove("base");
                var doc=Resolve(Path.Combine(Path.GetDirectoryName(file),parent+".json"),depth+1);
                doc.Merge(input,new JsonMergeSettings{MergeArrayHandling=MergeArrayHandling.Replace,MergeNullValueHandling=MergeNullValueHandling.Merge});
                return doc;
            }
            return Resolve(Path.GetFullPath(filename),0);
        }
        public static object Run(string files,string destination,bool shoot,bool full,bool revisions=false,bool clean=false)
        {
            if(clean && !revisions)throw new RecipeError("--clean","--revisions와 함께 쓴다");
            var items=new JArray();
            foreach(var f in files.Split(','))
            {
                var source=Read(f);
                var id=ValidId((string)source["flow"]?["id"]);
                items.Add(revisions?FlowRevisions.Publish(source,destination,full,clean):Compile(source,Path.Combine(destination,id),shoot,full));
            }
            return new JObject {["takes"]=items};
        }
    }
}
