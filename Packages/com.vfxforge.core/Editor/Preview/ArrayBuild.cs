using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// Converts data-only radial array descriptions to standalone mesh prefabs.
    /// No editor libraries or JSON are needed by the generated prefab.
    public static class ArrayBuild
    {
        public const string Folder="Assets/VfxForge/Art/Arrays/";
        static readonly Regex NamePattern=new Regex(@"^[A-Za-z][A-Za-z0-9_]{0,38}$");
        static readonly string[] Profiles={"pleat","rib","streak","plume"};
        sealed class Layer
        {
            public string name;
            public float inner, bend;
            public VfxArrayMotion.Row row;
        }

        static string Identifier(string id)
        {
            if (id==null || !NamePattern.IsMatch(id))
                throw new RecipeError("array.name","영문자로 시작하는 단순 이름이 필요하다.");
            return id;
        }

        static float Number(JToken t, string path, float min=-32, float max=32)
        {
            if ((t?.Type!=JTokenType.Float && t?.Type!=JTokenType.Integer) || !((float)t>=min && (float)t<=max))
                throw new RecipeError(path,$"{min}~{max} 사이 숫자가 필요하다.");
            return (float)t;
        }

        static float[] Tuple(JToken t, int size,string path, float min=-4096, float max=4096)
        {
            if (!(t is JArray a) || a.Count!=size) throw new RecipeError(path,$"숫자 {size}개가 필요하다.");
            return a.Select(x=>Number(x,path,min,max)).ToArray();
        }

        static void CheckKeys(JObject o,string keys)
        {
            var accepted=keys.Split(' ');
            foreach (var p in o.Properties())
                if (!accepted.Contains(p.Name)) throw new RecipeError(p.Path,"알 수 없는 배열 속성이다.");
        }

        static List<Layer> Parse(JObject json, float life)
        {
            CheckKeys(json,"schemaVersion name life poster palette motions rows");
            if ((int?)json["schemaVersion"]!=1) throw new RecipeError("array.schemaVersion","지원 버전은 1이다.");
            if (!(json["motions"] is JObject motions) || !(json["rows"] is JArray rows) || rows.Count<1 || rows.Count>20)
                throw new RecipeError("array","motions 및 1~20개 rows가 필요하다.");
            var layers=new List<Layer>();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int total=0;
            foreach (var source in rows)
            {
                if (!(source is JObject o)) throw new RecipeError(source.Path,"행은 객체여야 한다.");
                CheckKeys(o,"name count mirror profile motion envelope stagger pulse front width length taper arch twist inner bend");
                var name=Identifier((string)o["name"]);
                if (!names.Add(name)) throw new RecipeError(o.Path,"행 이름이 중복됐다.");
                int profile=Array.IndexOf(Profiles,(string)o["profile"]);
                if (profile<0 || o["count"]?.Type!=JTokenType.Integer ||
                    (o["mirror"]!=null && o["mirror"].Type!=JTokenType.Boolean))
                    throw new RecipeError(o.Path,"형상과 개수, 좌우 반전을 확인한다.");
                int count=(int)Number(o["count"],o.Path+".count",1,64);
                bool mirror=(bool?)o["mirror"]??false;
                var layout=new VfxArrayLayout(count,mirror);
                total+=layout.Total;
                if (total>320) throw new RecipeError(o.Path,"한 프리팹에 최대 320개 부품을 사용한다.");
                float Read(string key,float d,float min=-32,float max=32) =>
                    o[key]==null ? d : Number(o[key],o.Path+"."+key,min,max);
                float[] a=Tuple(o["envelope"],4,o.Path+".envelope",0,life);
                float lag=Read("stagger",0,-life,life);
                if (!(a[0]<a[1] && a[1]<=a[2] && a[2]<a[3]) || a[3]+Mathf.Abs(lag)>life+.0001f)
                    throw new RecipeError(o.Path+".envelope","시작과 종료 구간, 지연 시간이 수명 안에 있어야 한다.");
                var keys=new List<VfxArrayMotion.Pose>();
                if (!(motions[Identifier((string)o["motion"])] is JArray frames) || frames.Count<1 || frames.Count>96)
                    throw new RecipeError(o.Path+".motion","동작 키가 필요하다.");
                foreach (var frame in frames)
                {
                    var k=Tuple(frame,8,frame.Path);
                    if (k[0]<0 || k[0]>life || (keys.Count>0 && k[0]<=keys[keys.Count-1].time) ||
                        k[4]<.01f || k[4]>360 || k[4]/count>150 || k[5]<0 || k[5]>64)
                        throw new RecipeError(frame.Path,"키 순서·폭·길이를 확인한다.");
                    keys.Add(new VfxArrayMotion.Pose{time=k[0], x=k[1], y=k[2], heading=k[3], span=k[4],
                        radius=k[5], tilt=k[6], yaw=k[7]});
                }
                var row=new VfxArrayMotion.Row { count=count, mirror=mirror, start=a[0], rise=a[1],
                    fall=a[2], end=a[3], stagger=lag, pulse=Read("pulse",-2), style=5+profile,
                    front=Read("front",0), width=Read("width",1,.001f,8), length=Read("length",1,.001f,8),
                    taper=Read("taper",0), arch=Read("arch",0), twist=Read("twist",0,-360,360),
                    keys=keys.ToArray(), parts=new MeshRenderer[layout.Total] };
                layers.Add(new Layer { name=name, inner=Read("inner",.02f,.001f,.999f), bend=Read("bend",0), row=row });
            }
            return layers;
        }

        // One shared ruled surface per row. All profiles use the same folded cross-section.
        static Mesh Shape(Layer layer)
        {
            const int W=6, H=32;
            var vertices=new List<Vector3>();
            var uv=new List<Vector2>();
            var faces=new List<int>();
            int profile=(int)layer.row.style-5;
            for (int j=0;j<=H;j++)
            {
                float t=j/(float)H;
                float u=Mathf.Lerp(layer.inner,1,t);
                float bell=Mathf.Max(0,Mathf.Sin(Mathf.PI*t));
                float width=profile==0 ? u :
                    profile==1 ? .44f+.56f*u :
                    profile==2 ? .007f+.91f*bell*(1.43f-t) :
                    .012f+Mathf.Pow(bell,.68f)*(.32f+1.49f*t);
                for (int i=0;i<=W;i++)
                {
                    float q=i/(float)W;
                    float x=q*2-1;
                    float z=(Mathf.Abs(x)-1)*width*(profile==0?.20f:.32f);
                    vertices.Add(new Vector3(x*width+layer.bend*bell,u,z));
                    uv.Add(new Vector2(q,t));
                    if (i==0 || j==0) continue;
                    int d=vertices.Count-1, b=d-W-1;
                    faces.Add(b-1); faces.Add(d-1); faces.Add(b);
                    faces.Add(b); faces.Add(d-1); faces.Add(d);
                }
            }
            var m=new Mesh();
            m.SetVertices(vertices); m.SetUVs(0,uv); m.SetTriangles(faces,0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Material Paint(JObject json)
        {
            var shader=Shader.Find("VfxForge/Pinion");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new RecipeError("shader","VfxForge/Pinion");
            var m=new Material(shader);
            try
            {
                void Mask(string key,string path)
                {
                    var tex=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/"+path+".png");
                    if (!tex) throw new RecipeError(key,"IlluGen 출력이 없다. "+path);
                    m.SetTexture(key,tex);
                }
                Mask("_Foil","pleat/PleatFoil");
                Mask("_Fibres","edge/BladeFibre");
                Mask("_Wave","razor/RazorHamon");
                foreach (var key in new[]{"Shadow","Body","Metal","Glint"})
                {
                    var c=Tuple(json["palette"]?[key],3,"palette."+key,0,16);
                    m.SetColor("_"+key,new Color(c[0],c[1],c[2],1));
                }
                return m;
            }
            catch { Object.DestroyImmediate(m); throw; }
        }

        public static GameObject Bake(JObject json)
        {
            string name=Identifier((string)json["name"]);
            float life=Number(json["life"],"life",.1f,30);
            float poster=Number(json["poster"],"poster",0,life);
            var layers=Parse(json,life);
            var scene=EditorSceneManager.NewPreviewScene();
            var temporary=new List<Object>();
            try
            {
                var paint=Paint(json); temporary.Add(paint);
                foreach (var l in layers) temporary.Add(Shape(l));
                TextureCache.EnsureFolder(Folder.TrimEnd('/'));
                using var assets=new GeneratedAssetBatch("VfxForge-Array-"+name);
                var material=assets.Save(paint,Folder+name+".mat");
                var root=new GameObject(name);
                SceneManager.MoveGameObjectToScene(root,scene);
                var motion=root.AddComponent<VfxArrayMotion>();
                motion.life=life;
                motion.rows=layers.Select(l=>l.row).ToArray();
                for (int n=0;n<layers.Count;n++)
                {
                    var layer=layers[n];
                    var row=layer.row;
                    var mesh=assets.Save((Mesh)temporary[n+1],Folder+name+"_"+layer.name+".asset");
                    var layout=new VfxArrayLayout(row.count,row.mirror);
                    for (int side=0;side<layout.Sides;side++)
                    for (int i=0;i<layout.Count;i++)
                    {
                        string wing=row.mirror ? (side==0?".left":".right") : "";
                        var part=new GameObject(layer.name+wing+"."+i);
                        SceneManager.MoveGameObjectToScene(part,scene);
                        part.transform.SetParent(root.transform,false);
                        part.AddComponent<MeshFilter>().sharedMesh=mesh;
                        var r=part.AddComponent<MeshRenderer>();
                        r.sharedMaterial=material;
                        r.shadowCastingMode=ShadowCastingMode.Off;
                        r.receiveShadows=false;
                        r.lightProbeUsage=LightProbeUsage.Off;
                        r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                        r.sortingOrder=n;
                        row.parts[layout.Index(side,i)]=r;
                    }
                }
                motion.Sample(poster);
                assets.Prefab(root,Folder);
                assets.Commit();
                return AssetDatabase.LoadAssetAtPath<GameObject>(Folder+name+".prefab");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach (var o in temporary)
                    if (o && !AssetDatabase.Contains(o)) Object.DestroyImmediate(o);
            }
        }

        public static GameObject FromFile(string path) => Bake(JObject.Parse(File.ReadAllText(path)));

        // Only for the prepared demonstration host. Individual builds stay independent.
        public static void BuildWorkbenchFixtures()
        {
            Build();
            PinionBuild.BuildNockVariants();
            MeshFxLab.BakeArrayPresets();
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Tools/VfxForge/Build Array Samples")]
        public static void Build()
        {
            var args=Environment.GetCommandLineArgs();
            int file=Array.IndexOf(args,"-arrayFile");
            if (file>=0) { FromFile(args[file+1]); return; }
            int i=Array.IndexOf(args,"-arrayName");
            var package=UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ArrayBuild).Assembly);
            if (package==null) throw new InvalidOperationException("Install VfxForge as a package or pass -arrayFile.");
            foreach (var n in i<0 ? new[]{"Scarlet","Jade"} : new[]{Identifier(args[i+1])})
                FromFile(Path.Combine(package.resolvedPath,"Samples~","Arrays",n+".json"));
        }
    }
}
