using System;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace VfxForge.Editor.Shot
{
    public interface IBeatClock
    {
        Action Stage(JArray beats, string asset, string owner, string source);
    }

    public static class BeatClock
    {
        public static bool Same(double a,double b)=>Math.Abs(a-b)<.00001;
        public static void CheckSource(string source)
        {
            if(source!="script" && source!="timeline" && source!="merge")
                throw new RecipeError("clockSource","script, timeline, merge 중 하나를 지정한다");
        }

        // A marker can lead without writing back to an external author's JSON file.
        // Track both inputs, since they need not match after a successful Timeline edit.
        public static double Choose(string key,string source,double script,double marker,double scriptBase,double markerBase)
        {
            CheckSource(source);
            foreach(double t in new[]{script,marker,scriptBase,markerBase})
                if(!(t>=0 && t<=3600))throw new RecipeError("clock."+key,"잘못된 시각이다");
            if(Same(script,marker))return script;
            bool s=!Same(script,scriptBase),m=!Same(marker,markerBase);
            string msg=$"{key} 대본 {script:0.#####}초, Timeline {marker:0.#####}초";
            if(s && m)
                throw new RecipeError("clock.conflict",msg+" 둘 다 수정됐다. 두 값을 맞추거나 한쪽을 이전 값으로 되돌린다");
            if(s && source=="timeline")
                throw new RecipeError("clock.script",msg+" 대본 변경이 남아 있다. 대본 기준으로 동기화한다");
            if(!s && source=="script")
                throw new RecipeError("clock.timeline",msg+" 마커 편집을 유지하려면 timeline 또는 merge를 선택한다");
            return s ? script : marker;
        }

        public static Action Stage(JArray beats,string asset,string owner,string source,IBeatClock bridge=null)
        {
            CheckSource(source);
            if(string.IsNullOrWhiteSpace(asset))
            {
                if(source!="script") throw new RecipeError("timeline","동기화할 Timeline 경로가 필요하다");
                return null;
            }
            if(!Regex.IsMatch(asset,@"\AAssets/(?:[\w-]+/)*[\w-]+\.playable\z"))
                throw new RecipeError("timeline","Assets 아래 .playable 경로가 필요하다");
            if(bridge==null)
            {
                var type=TypeCache.GetTypesDerivedFrom<IBeatClock>().FirstOrDefault(t=>!t.IsAbstract && !t.IsInterface);
                if(type==null)throw new RecipeError("timeline","Timeline 1.8과 Cinemachine 3 패키지가 필요하다");
                bridge=(IBeatClock)Activator.CreateInstance(type);
            }
            return bridge.Stage(beats,asset,owner,source);
        }
    }
}
