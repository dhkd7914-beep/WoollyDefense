using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    public static partial class Seq
    {
        // Two surfaces in one dynamic mesh. The first joins measured sub-frame blade
        // segments. The second lights the actual blade even while the actor is still.
        internal sealed class BladeLight
        {
            const string Art = "Assets/VfxForge/Art/IlluGen/edge/";
            readonly float start, strike, end, lead, width, power;
            readonly bool ember;
            readonly List<Vector3> pos = new List<Vector3>(256);
            readonly List<Vector3> axes = new List<Vector3>(256);
            readonly List<Vector4> uv = new List<Vector4>(256);
            readonly List<int> indices = new List<int>(768);

            internal BladeLight(JToken config, string path)
            {
                if (!(config is JObject j)) throw new RecipeError(path,"칼날 연출은 start, strike, end를 담은 객체여야 한다");
                foreach (var key in new[]{"start","strike","end"}) NeedNum(j,key,path,true);
                foreach (var key in new[]{"lead","width","power"}) NeedNum(j,key,path,false);
                start=(float)j["start"];
                strike=(float)j["strike"];
                end=(float)j["end"];
                lead=(float?)j["lead"] ?? .26f;
                power=(float?)j["power"] ?? 1f;
                string style=(string)j["style"] ?? "jade";
                if (style!="jade" && style!="ember") throw new RecipeError(path+".style","jade 또는 ember를 고른다");
                ember=style=="ember";
                width=(float?)j["width"] ?? (ember ? .19f : .123f);
                if (!(start>=0 && strike>start && end>strike && lead>0 && width>0 && power>0))
                    throw new RecipeError(path,"0 ≤ start < strike < end 순서로 두고 lead, width, power는 양수로 둔다");
            }

            internal float Start => start;
            internal float End => end;
            internal void Apply(Material mat)
            {
                mat.SetFloat("_Forge",ember?1:0);
                mat.SetFloat("_Power",power);
            }
            internal bool Sweeping(float t) => t>=Mathf.Max(start,strike-lead) && t<=end;

            internal Material MaterialFor(Color color, string path)
            {
                // 이 두 장은 패키지에 들어 있지 않다(IlluGen 출력). 없으면 만드는 길을 알려 준다.
                if (!UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"BladeFibre.png") || !UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"BladeHamon.png"))
                    throw new RecipeError(path,$"bladeLight는 칼날 맵 두 장({Art}BladeFibre.png, BladeHamon.png)이 필요하다 → 패키지의 Samples~/IlluGen/edge.json 그래프를 IlluGen으로 내보내 그 폴더에 넣는다(README '선택 재료')");
                var fibre=Tex(Art+"BladeFibre.png",path);
                var hamon=Tex(Art+"BladeHamon.png",path);
                var shader=Shader.Find("VfxForge/BladeLight");
                if(!shader) throw new RecipeError(path,"BladeLight 셰이더가 필요하다");
                var mat=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                mat.SetTexture("_BaseMap",fibre);
                mat.SetTexture("_Hamon",hamon);
                mat.SetColor("_Ink",color);
                Apply(mat);
                return mat;
            }

            void Pair(Vector3 a, Vector3 b, Vector3 axis, float age, float size, float kind, bool connect)
            {
                int n=pos.Count;
                pos.Add(a);pos.Add(b); axes.Add(axis);axes.Add(axis);
                uv.Add(new Vector4(age,0,size,kind));uv.Add(new Vector4(age,1,size,kind));
                if(!connect) return;
                indices.Add(n-2); indices.Add(n-1); indices.Add(n);
                indices.Add(n); indices.Add(n-1); indices.Add(n+1);
            }

            internal void Populate(Mesh mesh,List<(float t,Vector3 h,Vector3 p)> points,
                Vector3 hilt,Vector3 tip,float now,float lifetime)
            {
                pos.Clear(); axes.Clear(); uv.Clear(); indices.Clear();
                mesh.Clear();
                if (now<start || now>=end+lifetime) return;
                if (points.Count>1)
                {
                    var rows=SmoothTrail(points,4);
                    for (int i=0; i<rows.Count;i++)
                    {
                        var row=rows[i];
                        float age=Mathf.Clamp01((now-row.t)/lifetime);
                        var along=(row.p-row.h).normalized;
                        // Close the two borders toward a single tangent as the stroke ages.
                        float anchor=Mathf.Lerp(ember?.16f:.27f,.975f,age*age);
                        float force=Mathf.SmoothStep(.1f,1,Mathf.InverseLerp(strike-lead,strike-.02f,row.t));
                        Pair(Vector3.Lerp(row.h,row.p,anchor),row.p+along*.022f,along,age,force,0,
                            i>0 && row.t-rows[i-1].t < Dt*.6f);
                    }
                }
                if (now<end && (tip-hilt).sqrMagnitude>1e-7f)
                {
                    var axis=(tip-hilt).normalized;
                    // Both endpoints are exactly on the blade. The camera-facing cross
                    // section is expanded in the vertex shader for each review view.
                    Pair(hilt,hilt,axis,0,width,1,false);
                    Pair(tip+axis*.042f,tip+axis*.042f,axis,1,width,1,true);
                }
                if(pos.Count==0) return;
                mesh.SetVertices(pos);mesh.SetNormals(axes);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);
                var bounds=mesh.bounds;
                bounds.Expand(width*2);
                mesh.bounds=bounds;
            }

            internal Vector4 Timing(float t) => new Vector4(t,Mathf.InverseLerp(start,strike,t),
                Mathf.InverseLerp(strike,end,t),t-strike);
        }
    }
}
