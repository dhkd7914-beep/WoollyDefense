using System.Linq;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor.Seq
{
    // Resolve on the render copy only. Source script and receipt keep the authored names.
    public static class AuthorEvents
    {
        static float Number(JToken v,string path)
        {
            if(v==null || (v.Type!=JTokenType.Float&&v.Type!=JTokenType.Integer) ||
                float.IsNaN((float)v)||float.IsInfinity((float)v))
                throw new RecipeError(path,"유한한 수가 필요합니다.");
            return (float)v;
        }
        public static void Resolve(JObject script)
        {
            if(script["authorEvents"]==null)return;
            if(!(script["authorEvents"] is JObject map))throw new RecipeError("authorEvents","사건 목록이 필요합니다.");
            foreach(var group in new[]{"fx","hitstop","cams","shake"})
            foreach(var row in (script[group] as JArray??new JArray()).OfType<JObject>())
            {
                bool launch=row["contactRef"]!=null;
                var id=row[launch?"contactRef":"eventRef"];
                if(id==null)continue;
                if(id.Type!=JTokenType.String || !(map[(string)id] is JObject beat))
                    throw new RecipeError(id.Path,"정의한 사건 이름이 필요합니다.");
                float at=Number(beat["at"],beat.Path+".at");
                if(launch)
                {
                    if(group!="fx"||row["prefab"]==null||row["eventRef"]!=null||row["axisDegrees"]!=null||row["contactTime"]!=null)
                        throw new RecipeError(id.Path,"단독 프리팹에 한 가지 접촉 기준만 지정합니다.");
                    var local=(at-Number(row["at"],row.Path+".at"))*Number(row["rate"]??new JValue(1),row.Path+".rate");
                    if(local<=0)throw new RecipeError(id.Path,"접촉은 시작보다 늦어야 합니다.");
                    row["contactTime"]=local;
                    if(beat["angle"]!=null)row["axisDegrees"]=Number(beat["angle"],beat.Path+".angle");
                    row.Remove("contactRef");
                }
                else
                {
                    if(row["at"]!=null)throw new RecipeError(id.Path,"at와 eventRef를 중복 지정했습니다.");
                    at+=Number(row["offset"]??new JValue(0),row.Path+".offset");
                    if(at<0) throw new RecipeError(id.Path,"사건이 장면 시작보다 앞에 있습니다.");
                    row["at"]=at;row.Remove("eventRef");row.Remove("offset");
                }
            }
        }
    }
}
