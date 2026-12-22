using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.Timeline;
using VfxForge.Editor.Shot;

namespace VfxForge.Editor.Direction
{
    public sealed class TimelineDirection : ICombatDirection, IBeatClock
    {
        public void Apply(JArray beats, string asset, string key, bool plan)
        {
            var timeline=AssetDatabase.LoadAssetAtPath<TimelineAsset>(asset);
            if (timeline==null)
            {
                if(File.Exists(asset)) throw new RecipeError("timeline","다른 에셋이 이미 있다. 새 경로를 쓴다");
                if(plan) return;
                var folder=Path.GetDirectoryName(asset);
                if(!Directory.Exists(folder)) { Directory.CreateDirectory(folder); AssetDatabase.Refresh(); }
                timeline=ScriptableObject.CreateInstance<TimelineAsset>();
                timeline.editorSettings.fps=60;
                AssetDatabase.CreateAsset(timeline,asset);
                timeline.CreateMarkerTrack();
                foreach (JObject beat in beats)
                {
                    var m=timeline.markerTrack.CreateMarker<CombatMarker>((double)beat["at"]);
                    m.owner=key;
                    m.key=(string)beat["id"];
                    m.name=(string)beat["name"];
                    m.intention=(string)beat["expect"];
                    m.authoredTime=m.time;
                    EditorUtility.SetDirty(m);
                }
                EditorUtility.SetDirty(timeline.markerTrack);
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
            }
            var markers=timeline.markerTrack?.GetMarkers().OfType<CombatMarker>().Where(m=>m.owner==key).ToArray();
            if(markers==null || markers.Length!=beats.Count)
                throw new RecipeError("timeline","기획의 박자 구성과 Timeline이 다르다. 원본을 보존하고 새 .playable 경로를 지정한다");
            foreach (JObject b in beats)
            {
                var match=markers.Where(m=>m.key==(string)b["id"]).ToArray();
                if(match.Length!=1) throw new RecipeError("timeline","박자마다 같은 id의 마커가 하나씩 필요하다");
                var m=match[0];
                // Moving the brief's baseline keeps the artist's Timeline edit as a delta.
                b["at"]=Math.Round((double)b["at"]+m.time-m.authoredTime,4);
                if (b["impulse"] is JObject impulse && impulse["amp"]!=null &&
                    (impulse["amp"].Type==JTokenType.Float || impulse["amp"].Type==JTokenType.Integer))
                    impulse["amp"]=(double)impulse["amp"]*m.cameraGain;
            }
        }

        public Action Stage(JArray beats,string asset,string owner,string source)
        {
            var original=AssetDatabase.LoadAssetAtPath<TimelineAsset>(asset);
            var copy=(JArray)beats.DeepClone();
            if(!original)
            {
                if(File.Exists(asset) || Directory.Exists(asset))
                    throw new RecipeError("timeline","지정한 경로에 다른 파일이 있다");
                if(source=="timeline")throw new RecipeError("timeline","먼저 대본으로 Timeline을 만든다");
                return ()=>
                {
                    if(File.Exists(asset) || AssetDatabase.LoadMainAssetAtPath(asset))
                        throw new RecipeError("clock.conflict","검사 도중 새 파일이 생겼다");
                    // Apply only writes when creating a new timeline.
                    Apply(copy,asset,owner,false);
                };
            }
            var markers=original.markerTrack?.GetMarkers().OfType<CombatMarker>().Where(m=>m.owner==owner).ToArray();
            if(markers==null || markers.Length!=beats.Count)
                throw new RecipeError("timeline","마커 소유자나 박자 구성이 다르다. 원래 Timeline을 보존하고 새 경로를 지정한다");
            var pending=new System.Collections.Generic.List<(CombatMarker marker,double input,double output,double old,double sb,double mb)>();
            foreach(JObject row in beats)
            {
                string key=(string)row["id"];
                var group=markers.Where(m=>m.key==key).ToArray();
                if(group.Length!=1)throw new RecipeError("timeline","마커 id가 맞지 않는다. "+key);
                var m=group[0];
                double before=(double)row["at"];
                double at=BeatClock.Choose(key,source,before,m.time,m.synchronized?m.scriptBase:m.authoredTime,
                    m.synchronized?m.markerBase:m.authoredTime);
                pending.Add((m,before,at,m.time,m.scriptBase,m.markerBase));
                row["at"]=at;
                if(row["impulse"] is JObject impulse && impulse["amp"]!=null &&
                   (impulse["amp"].Type==JTokenType.Float || impulse["amp"].Type==JTokenType.Integer))
                    impulse["amp"]=(double)impulse["amp"]*m.cameraGain;
            }
            return ()=>
            {
                if(!original || AssetDatabase.LoadAssetAtPath<TimelineAsset>(asset)!=original ||
                    pending.Any(p=>!p.marker || !BeatClock.Same(p.old,p.marker.time) ||
                        !BeatClock.Same(p.sb,p.marker.scriptBase) || !BeatClock.Same(p.mb,p.marker.markerBase)))
                    throw new RecipeError("clock.conflict","검사 도중 마커가 변경됐다");
                bool dirty=false;
                foreach(var p in pending)
                {
                    var m=p.marker;
                    if(m.synchronized && BeatClock.Same(p.input,m.scriptBase) &&
                        BeatClock.Same(p.output,m.markerBase) && BeatClock.Same(m.time,p.output))continue;
                    Undo.RecordObject(m,"Synchronize VfxForge beats");
                    m.synchronized=true;
                    m.scriptBase=m.authoredTime=p.input;
                    m.time=m.markerBase=p.output;
                    EditorUtility.SetDirty(m);
                    dirty=true;
                }
                if(dirty)
                {
                    EditorUtility.SetDirty(original.markerTrack);
                    EditorUtility.SetDirty(original);
                    AssetDatabase.SaveAssetIfDirty(original);
                }
            };
        }

        public JArray Sample(string shape, float duration, Vector3 direction)
        {
            var def=new CinemachineImpulseDefinition {
                ImpulseType=CinemachineImpulseDefinition.ImpulseTypes.Uniform,
                ImpulseShape=(CinemachineImpulseDefinition.ImpulseShapes)Enum.Parse(typeof(CinemachineImpulseDefinition.ImpulseShapes),shape),
                ImpulseDuration=duration, ImpulseChannel=0, DissipationDistance=1f
            };
            // Channel zero cannot reach other cameras. Sample immediately at a fixed rate, independent
            // of the editor clock, then cancel only this temporary source.
            var e=def.CreateAndReturnEvent(Vector3.zero,direction);
            if(e==null) throw new RecipeError("impulse","Cinemachine 신호를 만들 수 없다");
            try
            {
                var samples=new JArray();
                int count=Mathf.CeilToInt(duration*120);
                for(int i=0;i<=count;i++)
                {
                    e.SignalSource.GetSignal(duration*i/count,out var p,out _);
                    samples.Add(new JArray(Math.Round(p.x,6),Math.Round(p.y,6),Math.Round(p.z,6)));
                }
                return samples;
            }
            finally { e.Cancel(e.StartTime,true); }
        }
    }
}
