using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    public sealed class FlowWindow : EditorWindow
    {
        [SerializeField] string file, backup, video;
        [SerializeField] float seconds=1.12f, yaw=88,pitch=12, distance=7.7f;
        [SerializeField] bool guides=true,showLayers=true,showKnots,showFinish;
        [SerializeField] int layer,knot;
        Vector2 scroll;
        JObject source;
        FlowBuild.FlowPlan probe;
        FlowSketch preview;
        Texture2D frame;
        string note,problem;
        bool dirty;

        [MenuItem("Tools/VfxForge/Flow 작업대")]
        public static void Open()
        {
            var win=GetWindow<FlowWindow>("Flow 작업대");
            win.minSize=new Vector2(424,590);
        }
        internal static void OpenTake(string path)
        {
            Open();
            var win=GetWindow<FlowWindow>();
            win.Guard(()=>win.Load(path));
        }
        void OnEnable()
        {
            if(!string.IsNullOrEmpty(backup)) source=JObject.Parse(backup);
        }
        void OnDisable()
        {
            if(source!=null)backup=source.ToString(Formatting.None);
            Clear();
        }
        void Clear()
        {
            preview?.Dispose();preview=null;
            if(frame)DestroyImmediate(frame);
            frame=null;probe=null;
        }
        JObject Spec=>(JObject)source["flow"];
        static string Samples=>Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(FlowBuild).Assembly).resolvedPath,"Samples~","Flow");
        void Load(string path)
        {
            if(string.IsNullOrEmpty(path))return;
            var next=FlowBuild.Read(path);
            FlowBuild.ValidId((string)next["flow"]?["id"]);
            if(hasUnsavedChanges && !EditorUtility.DisplayDialog("편집본","저장하지 않은 변경을 버리고 열까요?","열기","취소"))return;
            Clear();
            file=path;source=next;video=null;note=null;layer=knot=0;
            hasUnsavedChanges=false;
            backup=source.ToString(Formatting.None);
            Measure();
        }
        public override void SaveChanges()
        {
            if(source==null){ base.SaveChanges(); return; }
            string path=EditorUtility.SaveFilePanel("새 설정으로 저장",Path.GetDirectoryName(file),(string)Spec["id"]+"_edit","json");
            if(string.IsNullOrEmpty(path))return;
            using(var outFile=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write)))
                outFile.WriteLine(source.ToString(Formatting.Indented));
            file=path;
            base.SaveChanges();
        }
        void Measure()
        {
            probe=null;
            probe=FlowBuild.Probe(source);
            seconds=Mathf.Min(seconds,probe.score.end);
            dirty=true;
            note=$"검격 {probe.score.impact:0.000}초   간격 {probe.record.gap*100:0.00} cm   오차 {(float)probe.metrics["skewFrames"]:0.00} f";
        }
        void Film()
        {
            string dir=FlowLibrary.Root;
            var result=FlowRevisions.Publish(source,dir);
            video=(string)result["shot"]["video"];
            string take=(string)result["take"];
            var record=JsonUtility.FromJson<VfxForge.Editor.Seq.FlowRecorder>(File.ReadAllText(Path.Combine(take,"motion.json")));
            probe=FlowBuild.Probe(source,record,(float)result["contact"]["before"]);
            dirty=true;
            note=$"{result["revision"]["revision"]}   {result["revision"]["action"]}   {result["revision"]["ms"]} ms";
        }
        void Guard(Action work)
        {
            try{problem=null;work();}
            catch(ExitGUIException){throw;}
            catch(Exception e){problem=e.Message;}
        }
        void Change(bool measure)
        {
            if(measure){probe=null;note="동작 측정을 눌러 새 시각을 반영하세요.";}
            dirty=true;
            video=null;problem=null;
            hasUnsavedChanges=true;
            saveChangesMessage="수정한 대본을 새 파일로 저장할까요?";
            backup=source.ToString(Formatting.None);
            Repaint();
        }
        void OnGUI()
        {
            using(new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if(GUILayout.Button("열기",EditorStyles.toolbarButton))Guard(()=>Load(EditorUtility.OpenFilePanel("Flow 설정",Samples,"json")));
                if(GUILayout.Button("기록",EditorStyles.toolbarButton))FlowLibraryWindow.Open();
                if(GUILayout.Button("예제",EditorStyles.toolbarButton))
                {
                    var list=new GenericMenu();
                    foreach(string name in new[]{"FlowDraw","FlowTurn","WaterWhip","WaterWave","WaterDrake","FlowLate","TideSurge","TideClear","TideBreak","TideCoil","TideMilk","TideCopper"})
                        list.AddItem(new GUIContent(name),false,()=>Guard(()=>Load(Path.Combine(Samples,name+".json"))));
                    list.ShowAsContext();
                }
                using(new EditorGUI.DisabledScope(source==null))
                {
                    if(GUILayout.Button("새 파일",EditorStyles.toolbarButton))Guard(SaveChanges);
                    GUILayout.FlexibleSpace();
                    if(GUILayout.Button("동작 측정",EditorStyles.toolbarButton))Guard(Measure);
                    if(GUILayout.Button("촬영",EditorStyles.toolbarButton))Guard(Film);
                }
                if(!string.IsNullOrEmpty(video) && GUILayout.Button("영상 위치",EditorStyles.toolbarButton))EditorUtility.RevealInFinder(video);
            }
            if(!string.IsNullOrEmpty(problem))EditorGUILayout.HelpBox(problem,MessageType.Error);
            if(source==null)
            {
                EditorGUILayout.HelpBox("예제를 선택하거나 flow 설정이 있는 대본을 여세요.",MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField(Path.GetFileName(file),note??"",EditorStyles.miniLabel);
            if(probe!=null)
            {
                var r=GUILayoutUtility.GetAspectRect(16f/9,GUILayout.MaxHeight(342));
                r.width=Mathf.Min(r.width,r.height*16/9);r.x=(position.width-r.width)*.5f;
                if(Event.current.type==EventType.Repaint && dirty)
                {
                    dirty=false;
                    Guard(()=>
                    {
                        if(frame)DestroyImmediate(frame);
                        preview??=new FlowSketch(source);
                        var score=FlowBuild.Score(Spec,probe.score.end,probe.score.impact);
                        score.impact=probe.score.impact;score.touch=probe.score.touch;
                        score.release=probe.score.release;score.rejoin=probe.score.rejoin;
                        score.strikeFraction=probe.record.fraction;
                        frame=preview.Render(probe.record.trace,score,Spec["surface"] as JObject,seconds,yaw,pitch,distance);
                    });
                }
                if(frame)
                {
                    GUI.DrawTexture(r,frame,ScaleMode.StretchToFill,false);
                    if(guides && Event.current.type==EventType.Repaint)
                    {
                        Vector3 P(Vector3 v)=>new Vector3(r.x+v.x*r.width,r.yMax-v.y*r.height);
                        var color=Handles.color;
                        Handles.color=new Color(1,.71f,.31f);
                        Handles.DrawAAPolyLine(2.4f,P(preview.hilt),P(preview.tip));
                        Handles.color=Color.cyan;
                        Handles.DrawWireDisc(P(preview.head),Vector3.forward,4f);
                        Handles.color=color;
                    }
                }
                EditorGUI.BeginChangeCheck();
                seconds=EditorGUILayout.Slider("미리보기  ·  초",seconds,0,probe.score.end);
                using(new EditorGUILayout.HorizontalScope())
                {
                    foreach(var key in new[]{("이탈",probe.score.release),("복귀",probe.score.rejoin),("타격",probe.score.impact)})
                        if(GUILayout.Button(key.Item1)){seconds=key.Item2;dirty=true;}
                    guides=GUILayout.Toggle(guides,"칼날·선두");
                }
                var a=EditorGUILayout.Vector3Field("시점  ·  수평각 / 높이각 / 거리",new Vector3(yaw,pitch,distance));
                yaw=a.x;pitch=a.y;distance=Mathf.Clamp(a.z,.5f,30);
                if(EditorGUI.EndChangeCheck())dirty=true;
            }
            using(var area=new EditorGUILayout.ScrollViewScope(scroll))
            {
                scroll=area.scrollPosition;
                EditorGUI.BeginChangeCheck();
                var spec=Spec;
                if(spec["score"]==null)spec["score"]=new JObject();
                var s=(JObject)spec["score"];
                Text(spec,"id","작품 이름");
                if(source["_memo"]==null || source["_memo"].Type==JTokenType.String)Text(source,"_memo","판 메모");
                string[] modes={"script","timeline","merge"};
                int mode=Array.IndexOf(modes,(string)spec["clockSource"]??"script");
                int pick=EditorGUILayout.Popup("시각 기준",mode,new[]{"대본","Timeline","마지막 수정 반영"});
                if(mode!=pick)spec["clockSource"]=modes[pick];
                Text(spec,"timeline","Timeline 경로");
                using(new EditorGUILayout.HorizontalScope())
                {
                    if(GUILayout.Button("연결 경로 설정"))spec["timeline"]="Assets/VfxForge/Sequences/"+(string)spec["id"]+".playable";
                    if(GUILayout.Button("열기") && spec["timeline"]!=null)Guard(()=>
                    {
                        var asset=AssetDatabase.LoadMainAssetAtPath((string)spec["timeline"]);
                        if(!asset)throw new IOException("대본 기준으로 첫 촬영을 하면 Timeline이 생성됩니다.");
                        AssetDatabase.OpenAsset(asset);
                    });
                    if(GUILayout.Button("연결 해제")){spec.Remove("timeline");spec["clockSource"]="script";}
                }
                using(new EditorGUI.DisabledScope(pick==1))
                {
                    Field(s,"touch","칼 물들이기  ·  초",.18f);
                    Field(s,"release","이탈  ·  초",.49f);
                    Field(s,"rejoin","재결합  ·  초",1.32f);
                    Field(s,"impact","타격  ·  초",probe?.score.impact??0);
                    if(s["impact"]!=null && GUILayout.Button("칼과 표적의 최단 거리로 자동 설정"))s.Remove("impact");
                }
                if(probe!=null && pick!=0)
                    EditorGUILayout.LabelField($"적용 시각   {probe.score.touch:F3}    {probe.score.release:F3}    {probe.score.rejoin:F3}    {probe.score.impact:F3}");
                if(EditorGUI.EndChangeCheck())Change(true);
                EditorGUI.BeginChangeCheck();
                EditorGUILayout.LabelField("물길",EditorStyles.boldLabel);
                Field(s,"angle","물길 방향  ·  도",0);Field(s,"radius","반경 배율",1.28f);
                Field(s,"altitude","높이 배율",1);Field(s,"width","검흔 폭",.28f);
                Field(s,"freeWake","분리 중 잔흔",1);Field(s,"memory","검흔 수명",.27f);Field(s,"lean","좌우 배율",1);
                Field(s,"impactLight","타격 반사 강도",1);
                int sheets=(int?)s["wakeSheets"]??4;
                int count=EditorGUILayout.IntSlider("물줄기 수",sheets,1,4);
                if(count!=sheets)s["wakeSheets"]=count;
                if(s["layers"] is JArray layers && layers.Count>0 &&
                    (showLayers=EditorGUILayout.Foldout(showLayers,"단면",true)))
                {
                    layer=EditorGUILayout.IntSlider("단면 번호",layer,0,layers.Count-1);
                    var row=(JObject)layers[layer];
                    string[] forms=Enum.GetNames(typeof(FlowSection));
                    int index=Array.IndexOf(forms,(string)row["profile"]??"Ribbon");
                    int selected=EditorGUILayout.Popup("형태",index,forms);
                    if(index!=selected)row["profile"]=forms[selected];
                    Field(row,"size","크기",.2f);Field(row,"span","길이",.4f);Field(row,"bank","기울기",0);
                    Field(row,"twist","꼬임",0);Field(row,"wave","파고",.04f);Field(row,"spin","회전",1);
                    Field(row,"foam","거품",0);
                    if(selected==2 || selected==3 || selected==(int)FlowSection.Surge){Field(row,"fracture","마루 갈라짐",0);Field(row,"breadth","파도 너비",1.12f);}
                    if(selected==(int)FlowSection.Surge)
                    {
                        Field(row,"thickness","말림 반경",.8f);Field(row,"offset","파도 위치",0);
                        Field(s,"runoffDuration","타격 뒤 흐르는 시간",.48f);
                    }
                    if((bool?)row["crown"]==true){Field(row,"scale","머리 크기",.46f);Field(row,"jaw","턱",.5f);}
                }
                if(s["orbit"] is JArray points && points.Count>0 &&
                    (showKnots=EditorGUILayout.Foldout(showKnots,"물길 경유점",true)))
                {
                    knot=EditorGUILayout.IntSlider("지점",knot,0,points.Count-1);
                    var p=points[knot];var xyz=new Vector3((float)p["x"],(float)p["y"],(float)p["z"]);
                    var v=EditorGUILayout.Vector3Field("검에서 분리된 순간의 골반 기준",xyz);
                    if(v!=xyz)points[knot]=new JObject{["x"]=v.x,["y"]=v.y,["z"]=v.z};
                }
                if(showFinish=EditorGUILayout.Foldout(showFinish,"표면",true))
                {
                    var f=spec["surface"] as JObject??new JObject();
                    Field(f,"tearing","찢김",1);Field(f,"foam","거품",1);
                    Field(f,"water","물의 광학 반응",0);Field(f,"current","흐름 속도",1);
                    Field(f,"density","흡수",1);Field(f,"refraction","굴절",0);
                    Field(f,"chop","잔물결",1);Field(f,"roughness","거칠기",.22f);
                    Tint(f,"deep","깊은 부분","#04334f");Tint(f,"shallow","투과색","#29b8db");Tint(f,"air","포말색","#d6f7ff");
                    int finish=(int?)f["finish"]??0;
                    int look=EditorGUILayout.Popup("표현",finish,new[]{"재질","윤곽","흑백","단계색"});
                    if(look!=finish)f["finish"]=look;
                    var maps=f["maps"] as JArray??new JArray(FlowBuild.ElementMaps);
                    if(maps.Count==3)for(int i=0;i<3;i++)
                    {
                        string input=(string)maps[i];
                        string value=EditorGUILayout.TextField(new[]{"표면 높이","빛 무늬","포말 경계"}[i],input);
                        if(value!=input){maps[i]=value;f["maps"]=maps;}
                    }
                    if(f.HasValues && spec["surface"]==null)spec["surface"]=f;
                }
                if(EditorGUI.EndChangeCheck())Change(false);
            }
        }
        static void Tint(JObject o,string key,string title,string fallback)
        {
            if(!ColorUtility.TryParseHtmlString((string)o[key]??fallback,out var c))c=Color.white;
            var v=EditorGUILayout.ColorField(title,c);
            if(v!=c)o[key]="#"+ColorUtility.ToHtmlStringRGB(v);
        }
        static void Field(JObject o,string key,string title,float fallback)
        {
            float a=(float?)o[key]??fallback,b=EditorGUILayout.FloatField(title,a);
            if(a!=b)o[key]=b;
        }
        static void Text(JObject o,string key,string title)
        {
            string s=(string)o[key]??"";
            string t=EditorGUILayout.TextField(title,s);
            if(t!=s)o[key]=t;
        }
    }
}
