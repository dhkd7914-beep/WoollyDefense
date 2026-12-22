using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Newtonsoft.Json.Linq;
using VfxForge.Editor.Seq;
using VfxForge.Editor.Shot;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    /// The export observes the live shot after pose and hit-stop. No separate animation
    /// solver runs here or in Unreal. Each part is one immutable index buffer and a
    /// frame-major series of little-endian floats in world metres.
    public static class FlowExchange
    {
        const string ShaderPath="Packages/com.vfxforge.core/Shaders/FlowStage.shader";
        static JArray A(Vector3 v)=>new JArray(v.x,v.y,v.z);

        sealed class Part : IDisposable
        {
            public readonly int kind;
            public readonly string label;
            public readonly MeshRenderer renderer;
            readonly Renderer actor;
            readonly Mesh mesh,skinned;
            readonly Material material;
            readonly FileStream stream;
            readonly int stride;
            readonly string file;
            readonly List<Vector3> positions=new List<Vector3>(),normals=new List<Vector3>();
            int vertices,indices;
            int[] triangles;
            float[] row;
            byte[] raw;
            Vector3 lo=Vector3.positiveInfinity,hi=Vector3.negativeInfinity;
            public Part(PreviewStage stage,string root,string name,int type,Renderer owner,Material m)
            {
                kind=type;actor=owner;material=m;label=name;
                var go=new GameObject(name);
                SceneManager.MoveGameObjectToScene(go,stage.Scene);
                mesh=new Mesh{name=name+" frame",indexFormat=IndexFormat.UInt32};
                mesh.MarkDynamic();go.AddComponent<MeshFilter>().sharedMesh=mesh;
                renderer=go.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                renderer.sharedMaterial=material;
                if(owner is SkinnedMeshRenderer)skinned=new Mesh();
                stride=type==0?10:6;
                file=Path.Combine(root,name+".f32");
                stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read,1<<18);
            }
            void Begin(int count,int[] tris,int countIndices)
            {
                if(vertices>0)
                {
                    if(count!=vertices || countIndices!=indices)throw new InvalidOperationException("Topology changed for "+label);
                    if(tris!=null)for(int j=0;j<indices;j++)if(tris[j]!=triangles[j])throw new InvalidOperationException("Triangle order changed");
                    return;
                }
                if(count==0 || countIndices==0 || countIndices%3!=0)throw new InvalidOperationException("Empty geometry "+label);
                vertices=count;indices=countIndices;
                row=new float[vertices*stride];
                raw=new byte[row.Length*4];
                triangles=tris.Take(indices).ToArray();
                using var index=new BinaryWriter(File.Open(Path.ChangeExtension(file,".i32"),FileMode.CreateNew));
                foreach(int i in triangles)
                {
                    if(i<0 || i>=count)throw new InvalidOperationException("Bad index "+label);
                    index.Write(i);
                }
            }
            void Set(int i,Vector3 v,Vector3 n)
            {
                lo=Vector3.Min(lo,v);hi=Vector3.Max(hi,v);
                int k=i*stride;
                row[k]=v.x;row[k+1]=v.y;row[k+2]=v.z;
                row[k+3]=n.x;row[k+4]=n.y;row[k+5]=n.z;
            }
            void Flush()
            {
                Buffer.BlockCopy(row,0,raw,0,raw.Length);
                stream.Write(raw,0,raw.Length);
            }
            public void Body()
            {
                if(!actor || !actor.enabled || !actor.gameObject.activeInHierarchy)
                    throw new RecipeError("exchange.actor","보이거나 사라지는 배우는 별도 구간으로 내보내야 한다");
                Mesh src;
                if(actor is SkinnedMeshRenderer skin){skin.BakeMesh(skinned,false);src=skinned;}
                else src=actor.GetComponent<MeshFilter>().sharedMesh;
                if(vertices==0){var tris=src.triangles;Begin(src.vertexCount,tris,tris.Length);}
                else Begin(src.vertexCount,null,indices);
                src.GetVertices(positions);src.GetNormals(normals);
                if(normals.Count!=vertices)throw new InvalidOperationException("Normals required on "+label);
                var trs=actor.localToWorldMatrix;var rotate=trs.inverse.transpose;
                for(int i=0;i<vertices;i++)
                {
                    var p=trs.MultiplyPoint3x4(positions[i]);
                    var n=rotate.MultiplyVector(normals[i]).normalized;
                    Set(i,p,n);
                    positions[i]=p;normals[i]=n;
                }
                mesh.SetVertices(positions);mesh.SetNormals(normals);
                if(mesh.subMeshCount==0 || mesh.GetIndexCount(0)==0)mesh.triangles=triangles;
                mesh.RecalculateBounds();
                Flush();
            }
            public void Water(FlowMotion actor,bool shown)
            {
                if(shown)
                {
                    var geo=actor.Geometry;
                    Begin(geo.Count,geo.indices,geo.Indices);
                    var trs=actor.transform.localToWorldMatrix;
                    if(!trs.isIdentity)throw new InvalidOperationException("Water export expects a world-space effect.");
                    for(int i=0;i<vertices;i++)
                    {
                        Set(i,geo.vertices[i],geo.normals[i]);
                        var uv=geo.uv[i];int k=i*stride;
                        row[k+6]=uv.x;row[k+7]=uv.y;row[k+8]=uv.z;row[k+9]=uv.w;
                    }
                    geo.Upload(mesh);
                    material.SetFloat("_Age",actor.Path.ToAuthored(actor.LastTime));
                    material.SetFloat("_Flash",actor.FlashLevel);
                }
                else
                {
                    if(vertices==0)throw new RecipeError("exchange.flow","첫 프레임에 활성화된 물이 필요하다");
                    for(int i=0;i<vertices;i++)row[i*stride+8]=0;
                }
                renderer.enabled=shown;
                Flush();
            }
            public JObject Description()
            {
                stream.Dispose(); // Release the write handle before reopening for the content hash.
                return new JObject{["name"]=label,["part"]=kind,["stride"]=stride,["vertices"]=vertices,["indices"]=indices,
                    ["min"]=A(lo),["max"]=A(hi),["stream"]=Path.GetFileName(file),["topology"]=Path.GetFileNameWithoutExtension(file)+".i32",
                    ["sha256"]=ShotDependencies.FileHash(file),["topologySha256"]=ShotDependencies.FileHash(Path.ChangeExtension(file,".i32"))};
            }
            public void Dispose()
            {
                stream.Dispose();
                if(skinned)Object.DestroyImmediate(skinned);
                if(renderer)Object.DestroyImmediate(renderer.gameObject);
                Object.DestroyImmediate(mesh);Object.DestroyImmediate(material);
            }
        }

        public static JObject Run(string input,string directory,bool noActors=false)
        {
            if(!BitConverter.IsLittleEndian)throw new InvalidOperationException("Little endian host required.");
            var source=FlowBuild.Read(input);
            string root=Path.GetFullPath(directory);
            if(Directory.Exists(root))throw new IOException("Choose an empty exchange destination "+root);
            Directory.CreateDirectory(root);
            var setup=FlowBuild.Compile(source,Path.Combine(root,"source"),false);
            var scene=JObject.Parse(File.ReadAllText((string)setup["scene"]));
            var spec=(JObject)source["flow"];
            var finish=spec["surface"] as JObject;
            string id=(string)spec["id"];
            string hero="Rig_"+(string)spec["actor"],foe="Rig_"+(string)spec["target"];
            const int w=768,h=432;
            var p=new Profile{sky=Color.black};
            p.ground.grid=p.ground.bar=0;
            var camera=p.cameras["game"];
            camera.pitch=10;camera.yaw=104;camera.distance=7.48f;camera.fov=34;
            camera.target=new Vector3(0,1.27f,.12f);
            var warnings=new List<string>();
            using var stage=new PreviewStage(p,"game",w,h,warnings);
            var simple=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if(!simple || ShaderUtil.ShaderHasError(simple))throw new RecipeError("exchange","FlowStage shader failed");
            Material StageMaterial(int part)
            {
                var m=new Material(simple);
                m.SetFloat("_Part",part);
                return m;
            }
            var floor=StageMaterial(4);
            var ground=stage.Scene.GetRootGameObjects().Single(o=>o.name=="Ground");
            ground.GetComponent<Renderer>().sharedMaterial=floor;
            var parts=new List<Part>();
            var frames=new JArray();
            var folders=new[]{"unity","unity_off"};
            foreach(string path in folders)Directory.CreateDirectory(Path.Combine(root,path));
            var mats=new JArray();
            foreach(string map in finish?["maps"]?.ToObject<string[]>()??FlowBuild.ElementMaps)
            {
                if(!System.Text.RegularExpressions.Regex.IsMatch(map,@"\A[\w-]+/[\w-]+\z"))throw new RecipeError("flow.maps","잘못된 맵 이름");
                string file="Assets/VfxForge/Art/IlluGen/"+map+".png";
                string name="Map"+mats.Count+".png";
                File.Copy(file,Path.Combine(root,name));
                mats.Add(new JObject{["source"]=map,["file"]=name,["sha256"]=ShotDependencies.FileHash(file)});
            }
            using var writer=new FrameWriter(4);
            var oldLight=Shader.GetGlobalVector("_DuelGlow");
            try
            {
                var water=FlowBuild.MaterialFor(id,finish);
                // Compare against the same dark backing without screen refraction or camera bloom.
                water.SetFloat("_Refraction",0);
                var colors=new JObject();
                foreach(string prop in new[]{"_Deep","_Shallow","_FoamTint"})
                {
                    var c=water.GetColor(prop).linear;
                    colors[prop]=new JArray(c.r,c.g,c.b);
                }
                var liquid=new Part(stage,root,"Water",0,null,water);
                parts.Add(liquid);
                var held=new List<Part>();
                void Frame(SeqFrame f)
                {
                    if(f.index==0 && !noActors)
                    {
                        foreach(var r in f.actorRenderers.Distinct())
                        {
                            if(!r || !r.enabled || !r.gameObject.activeInHierarchy ||
                                (!(r is SkinnedMeshRenderer) && !r.GetComponent<MeshFilter>()))continue;
                            var g=r.transform;
                            while(g && g.name!=hero && g.name!=foe)g=g.parent;
                            if(!g)continue;
                            int k=r is SkinnedMeshRenderer?(g.name==hero?1:2):3;
                            string name="Pose"+parts.Count;
                            var piece=new Part(stage,root,name,k,r,StageMaterial(k));
                            parts.Add(piece);held.Add(piece);
                        }
                        if(!held.Any(v=>v.kind==1) || !held.Any(v=>v.kind==2))
                            throw new RecipeError("exchange.actor","양쪽 배우의 실제 메시가 필요하다");
                    }
                    var motion=f.live.Where(v=>v && !v.Done).Select(v=>v.GetComponent<FlowMotion>()).SingleOrDefault(v=>v && v.Bound);
                    bool shown=motion && motion.surface && motion.surface.enabled;
                    liquid.Water(motion,shown);
                    foreach(var piece in held)piece.Body();
                    var row=new JObject{["i"]=f.index,["wall"]=f.wall,["scene"]=f.scene,["held"]=f.stopped,
                        ["age"]=shown?motion.Path.ToAuthored(motion.LastTime):f.scene,["flash"]=shown?motion.FlashLevel:0,["live"]=shown};
                    if(shown)
                    {
                        var blade=motion.Path.Pose(motion.LastTime);
                        row["hilt"]=A(blade.hilt);row["tip"]=A(blade.tip);row["head"]=A(motion.Geometry.Edge);
                        row["impact"]=A(motion.Geometry.HitPoint);
                    }
                    frames.Add(row);
                    stage.Clock=f.scene;
                    Shader.SetGlobalVector("_DuelGlow",Vector4.zero);
                    foreach(string sub in folders)
                    {
                        liquid.renderer.enabled=shown && sub=="unity";
                        var tex=stage.Render();
                        try{writer.Add(Path.Combine(root,sub,"f"+f.index.ToString("D4",CultureInfo.InvariantCulture)+".png"),tex);}
                        finally{Object.DestroyImmediate(tex);}
                    }
                }
                scene["size"]=new JArray(192,108);
                var res=Seq.Seq.Render(scene,id,new SeqOptions{onFrame=Frame});
                writer.Finish();
                var shot=new JObject{["schema"]="VfxForge.Flow/1",["id"]=id,["count"]=res.rendered,["fps"]=60,
                    ["size"]=new JArray(w,h),["frameSpace"]="Unity metres, right/up/forward",["contact"]=setup["contact"],
                    ["view"]=new JObject{["pitch"]=camera.pitch,["yaw"]=camera.yaw,["distance"]=camera.distance,
                        ["target"]=A(camera.target),["fov"]=camera.fov},
                    ["colorsLinear"]=colors,["maps"]=mats,["surface"]=finish??new JObject(),["refraction"]=false,
                    ["parts"]=new JArray(parts.Select(q=>q.Description())),["frames"]=frames,["warnings"]=new JArray(warnings)};
                File.WriteAllText(Path.Combine(root,"stream.json"),shot.ToString());
                return new JObject{["id"]=id,["frames"]=res.rendered,["parts"]=shot["parts"],["folder"]=root};
            }
            finally
            {
                Shader.SetGlobalVector("_DuelGlow",oldLight);
                foreach(var part in parts)part.Dispose();
                if(floor)Object.DestroyImmediate(floor);
            }
        }
    }
}
