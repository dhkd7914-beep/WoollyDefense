using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor
{
    // The immutable build or failure receipt is the catalogue. This avoids a global
    // last-writer-wins index when different effects are published at the same time.
    public static class FlowLibrary
    {
        public static string Root=>Path.GetFullPath(Path.Combine("Logs","VfxForge","flow"));
        static JObject Read(string path)=>JObject.Parse(File.ReadAllText(path));
        internal static JObject Describe(JObject source,JObject contact,bool failed)
        {
            var spec=source["flow"] as JObject??new JObject();
            var score=spec["score"] as JObject??new JObject();
            var surface=spec["surface"] as JObject??new JObject();
            var layers=score["layers"] as JArray??new JArray();
            var names=layers.OfType<JObject>().Select(o=>o["profile"]?.ToString()??"Ribbon").Distinct();
            var audio=(source["fx"] as JArray??new JArray()).OfType<JObject>().Select(f=>f["sound"]?.ToString())
                .Where(f=>!string.IsNullOrWhiteSpace(f)).Distinct();
            return new JObject{
                ["format"]="VfxForge.FlowLibrary/1",["state"]=failed?"failed":"review",
                ["memo"]=source["_memo"]?.ToString()??"",["forms"]=new JArray(names),
                ["maps"]=surface["maps"]?.DeepClone()??new JArray(FlowBuild.ElementMaps),
                ["actors"]=new JArray((source["actors"] as JArray??new JArray()).OfType<JObject>()
                    .Select(a=>a["rig"]?.ToString()).Where(a=>a!=null).Distinct()),
                ["clips"]=source["clips"]?.DeepClone(),["audio"]=new JArray(audio),
                ["hand"]=spec["hand"]?.DeepClone(),["timing"]=contact?.DeepClone(),
                ["settings"]=new JObject{["shape"]=score.DeepClone(),["surface"]=surface.DeepClone()},
                ["source"]=failed?"attempt.json":"source.json",
                ["preview"]=failed?null:"shots/"+spec["id"]+"/001/shot.mp4"
            };
        }
        static IEnumerable<string> Children(string parent)
        {
            if(!Directory.Exists(parent))return Enumerable.Empty<string>();
            return Directory.EnumerateDirectories(parent).Where(d=>(File.GetAttributes(d)&FileAttributes.ReparsePoint)==0);
        }
        public static JArray List(string root,bool check=false)
        {
            var list=new List<JObject>();
            foreach(string folder in Children(Path.GetFullPath(root)))
            {
                string id=Path.GetFileName(folder);
                try {FlowBuild.ValidId(id);}catch(RecipeError){continue;}
                foreach(string dir in Children(folder))
                {
                    string revision=Path.GetFileName(dir);
                    if(!Regex.IsMatch(revision,@"\A[0-9]{3,10}\z"))continue;
                    bool failed=File.Exists(Path.Combine(dir,"failure.json"));
                    string record=Path.Combine(dir,failed?"failure.json":"build.json");
                    if(!File.Exists(record))continue;
                    var row=new JObject{["id"]=id,["revision"]=revision,["folder"]=dir,
                        ["when"]=File.GetLastWriteTimeUtc(record).Ticks,["state"]=failed?"failed":"review"};
                    try
                    {
                        var manifest=Read(record);
                        if((string)manifest["id"]!=id || (string)manifest["revision"]!=revision)
                            throw new InvalidDataException("작품명 또는 판 번호가 일치하지 않습니다.");
                        string source=Path.Combine(dir,failed?"attempt.json":"source.json");
                        if(!File.Exists(source))throw new FileNotFoundException(source);
                        string preview=Path.Combine(FlowRemix.Shot(dir,id),"shot.mp4");
                        if(!failed)
                        {
                            if(ShotDependencies.FileHash(record)!=File.ReadAllText(record+".sha256").Trim())
                                throw new InvalidDataException("제작 기록의 해시가 달라졌습니다.");
                            if(!File.Exists(preview))throw new FileNotFoundException(preview);
                            if(check)foreach(var pair in ((JObject)manifest["files"]).Properties())
                            {
                                var name=pair.Name;
                                string baseDir=name.StartsWith("shot/",StringComparison.Ordinal)?FlowRemix.Shot(dir,id):dir;
                                var file=baseDir==dir?name:name.Substring(5);
                                if(Path.GetFileName(file)!=file || file.Contains(":") || file.Contains("\\") ||
                                   ShotDependencies.FileHash(Path.Combine(baseDir,file))!=(string)pair.Value)
                                    throw new InvalidDataException("기록과 다른 파일 · "+name);
                            }
                            row["video"]=preview;
                        }
                        var entry=manifest["catalog"] as JObject??Describe(Read(source),
                            failed?null:Read(Path.Combine(dir,"contact.json")),failed);
                        row["catalog"]=entry.DeepClone();
                        row["source"]=source;
                        row["why"]=manifest["error"]?.ToString()??"";
                        row["action"]=manifest["action"]?.ToString()??"";
                    }
                    catch(Exception e)
                    {
                        row["state"]="invalid";row["why"]=e.Message;row.Remove("video");row.Remove("source");
                    }
                    list.Add(row);
                }
            }
            return new JArray(list.OrderByDescending(row=>(long)row["when"]));
        }
    }

    public sealed class FlowLibraryWindow : EditorWindow
    {
        [SerializeField] string folder,query="";
        int state;
        JArray rows;
        Vector2 scroll;
        string problem;
        [MenuItem("Tools/VfxForge/Flow 작업 기록")]
        public static void Open()
        {
            var w=GetWindow<FlowLibraryWindow>("Flow 작업 기록");
            w.minSize=new Vector2(388,310);
            if(string.IsNullOrEmpty(w.folder))w.folder=FlowLibrary.Root;
            w.Read(false);
        }
        void OnFocus(){if(!string.IsNullOrEmpty(folder))Read(false);}
        void Read(bool check)
        {
            try {problem=null;rows=FlowLibrary.List(folder,check);}
            catch(Exception e){problem=e.Message;rows=new JArray();}
        }
        void OnGUI()
        {
            if(string.IsNullOrEmpty(folder))folder=FlowLibrary.Root;
            if(rows==null)Read(false);
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if(GUILayout.Button("기본 폴더",EditorStyles.toolbarButton)){folder=FlowLibrary.Root;Read(false);}
                if(GUILayout.Button("폴더 선택",EditorStyles.toolbarButton))
                {
                    string p=EditorUtility.OpenFolderPanel("작품별 판이 있는 상위 폴더",folder,"");
                    if(!string.IsNullOrEmpty(p)){folder=p;Read(false);}
                }
                GUILayout.FlexibleSpace();
                if(GUILayout.Button("원본 대조",EditorStyles.toolbarButton))Read(true);
            }
            EditorGUILayout.LabelField(folder,EditorStyles.miniLabel);
            if(problem!=null)EditorGUILayout.HelpBox(problem,MessageType.Error);
            query=EditorGUILayout.TextField("작품·재료·메모·사유",query);
            state=GUILayout.Toolbar(state,new[]{"모두","검토 전","제작 실패","파일 변경"});
            using(var area=new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll=area.scrollPosition;
                int count=0;
                foreach(var item in rows)
                {
                    string status=(string)item["state"];
                    if(state>0 && status!=new[]{"","review","failed","invalid"}[state])continue;
                    if(!string.IsNullOrWhiteSpace(query) && item.ToString(Formatting.None).IndexOf(query.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
                    count++;
                    using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        string label=status=="review"?"검토 전":status=="failed"?"제작 실패":"파일 변경";
                        EditorGUILayout.LabelField($"{item["id"]}  /  {item["revision"]}     {label}",EditorStyles.boldLabel);
                        string text=status=="review"?item["catalog"]?["memo"]?.ToString():item["why"]?.ToString();
                        if(!string.IsNullOrEmpty(text))EditorGUILayout.LabelField(text,EditorStyles.wordWrappedLabel);
                        using(new EditorGUILayout.HorizontalScope())
                        {
                            if(item["source"]!=null && GUILayout.Button("설정 열기")) FlowWindow.OpenTake((string)item["source"]);
                            if(item["video"]!=null && GUILayout.Button("재생"))Application.OpenURL(new Uri((string)item["video"]).AbsoluteUri);
                            if(GUILayout.Button("기록 위치"))EditorUtility.RevealInFinder((string)item["folder"]);
                        }
                    }
                }
                if(count==0)EditorGUILayout.HelpBox("이 조건에 맞는 촬영 기록이 없습니다.",MessageType.Info);
            }
        }
    }
}
