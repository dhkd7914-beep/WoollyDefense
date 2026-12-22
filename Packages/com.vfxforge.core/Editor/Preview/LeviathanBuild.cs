using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VfxForge.Editor
{
    // Preserve the sweep station (IlluGen X) and the UV of each exported ribbon.
    // Part and station in TEXCOORD1 drive independent flipper and fluke articulation.
    public static class LeviathanBuild
    {
        const string Root = "Assets/VfxForge/Art/IlluGen/leviathan/";
        const string Label = "VfxForge-Leviathan";

        static void Guard(string path)
        {
            var old = AssetDatabase.LoadMainAssetAtPath(path);
            if (old && Array.IndexOf(AssetDatabase.GetLabels(old),Label)<0)
                throw new IOException("Unmanaged asset at " + path);
        }

        static T Store<T>(T asset,string suffix) where T : UnityEngine.Object
        {
            var path = Root + asset.name + suffix;
            Guard(path);
            var previous = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!previous) AssetDatabase.CreateAsset(asset,path);
            else
            {
                EditorUtility.CopySerialized(asset,previous);
                UnityEngine.Object.DestroyImmediate(asset);
                asset = previous;
                EditorUtility.SetDirty(asset);
            }
            AssetDatabase.SetLabels(asset,new[]{Label});
            return asset;
        }

        sealed class Hull
        {
            readonly List<Vector3> positions = new List<Vector3>(), normals = new List<Vector3>();
            readonly List<Vector2> tex = new List<Vector2>(), parts = new List<Vector2>();
            readonly List<int> tris = new List<int>();
            static float F(string s) => float.Parse(s,CultureInfo.InvariantCulture);
            public void Join(string name, int part,
                Func<Vector3,float,Vector2,(Vector3 pos,Vector3 normal)> skin)
            {
                int first = positions.Count;
                var pts = new List<Vector3>();
                var uv = new List<Vector2>();
                // IlluGen 1.2.1 exports a single indexed stream, with split vertices along seams.
                foreach (var line in File.ReadLines(Root+name+".obj"))
                {
                    var a = line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    if (a.Length==0) continue;
                    if (a[0]=="v") pts.Add(new Vector3(F(a[1]),F(a[2]),F(a[3])));
                    if (a[0]=="vt") uv.Add(new Vector2(F(a[1]),F(a[2])));
                    if (a[0]!="f") continue;
                    int Index(int j)
                    {
                        var idx = a[j].Split('/');
                        if (idx.Length<2 || idx[0]!=idx[1]) throw new InvalidDataException(name+" needs unified UV indices.");
                        return first+int.Parse(idx[0],CultureInfo.InvariantCulture)-1;
                    }
                    for (int j=3;j<a.Length;j++) { tris.Add(Index(1)); tris.Add(Index(j-1)); tris.Add(Index(j)); }
                }
                if (pts.Count!=uv.Count || pts.Count<64) throw new InvalidDataException(name);
                for (int i=0;i<pts.Count;i++)
                {
                    var p = pts[i];
                    var u = Mathf.Clamp01(.5f+.01f*p.x);
                    var v = skin(p,u,uv[i]);
                    positions.Add(v.pos);
                    normals.Add(v.normal.normalized);
                    tex.Add(uv[i]);
                    parts.Add(new Vector2(part,u));
                }
            }
            public Mesh Bake(string name)
            {
                var m = new Mesh {name=name};
                m.SetVertices(positions);
                m.SetNormals(normals);
                m.SetUVs(0,tex);
                m.SetUVs(1,parts);
                m.SetTriangles(tris,0);
                m.bounds = new Bounds(m.bounds.center,m.bounds.size+Vector3.one*3.5f);
                return Store(m,".asset");
            }
        }

        static Mesh Whale()
        {
            var h = new Hull();
            h.Join("Baleen",0,(p,t,uv)=>(
                new Vector3(p.z*.05f,p.y*.0405f+(t-.35f)*.14f,(.375f-t)*8.65f),
                new Vector3(p.z/25,p.y/21,1.25f*Mathf.Exp(-15*t)+.17f-.46f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.17f,.64f,t)))));
            foreach (int s in new[]{-1,1})
            {
                h.Join("Pectoral",1,(p,t,uv)=>(
                    new Vector3(s*(.92f+2.46f*t),-.31f-.65f*t+.43f*t*t+.005f*p.y,
                        .68f-1.72f*t-.44f*t*t+.017f*p.z),
                    new Vector3(s*(.2f*p.z+.09f*p.y),p.y,p.z*.32f)));
                h.Join("Fluke",2,(p,t,uv)=>(
                    new Vector3(s*(.008f+1.95f*t),.09f+.32f*t*t+p.y*.003f,
                        -4.51f-.87f*Mathf.Pow(t,1.45f)-.43f*Mathf.Pow(1-t,4)+p.z*.013f),
                    new Vector3(s*(-.2f*t*p.y+.08f*p.z),p.y,p.z*.24f)));
                void Eye(int id,float x,float y,float z,float r) =>
                    h.Join("Eye",id,(p,t,uv)=>(new Vector3(s*x,y,z)+Vector3.Scale(p,new Vector3(.45f,.86f,1.20f))*(r/50),p));
                Eye(4,1.115f,-.053f,1.36f,.147f);
                Eye(5,1.148f,-.054f,1.36f,.112f);
                Eye(6,1.192f,-.021f,1.4f,.024f);
            }
            h.Join("Pectoral",3,(p,t,uv)=>(
                new Vector3(.005f*p.y,.48f+.64f*t,-2.02f-.48f*t+.015f*p.z),
                new Vector3(p.y,.07f*p.z,p.z*.31f)));
            return h.Bake("Megaptera");
        }

        static Mesh Wave(string name)
        {
            var h = new Hull();
            h.Join(name,0,(p,t,uv)=>{
                float a=uv.x, b=uv.y;
                if (name=="Spout")
                    return (new Vector3(t+.18f*t*t,p.y/36-.04f,p.z/34),Vector3.up);
                float top = Mathf.Sin(Mathf.PI*a);
                if (name=="Breaker")
                {
                    float crest = Mathf.Pow(Mathf.Max(0,Mathf.Sin(Mathf.PI*b)),.72f);
                    var radial = new Vector3(p.x,0,p.z).normalized;
                    return (radial*(.42f+.67f*a-.17f*top)
                        +Vector3.up*(Mathf.Pow(Mathf.Max(top,0),1.36f)*crest*(1+.08f*Mathf.Sin(41*b))),Vector3.up);
                }
                return (new Vector3(.01f*p.x,top,.01f*p.z),Vector3.up);
            });
            return h.Bake(name+"Surface");
        }

        [MenuItem("Tools/VfxForge/Build Leviathan")]
        public static void Build()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var shader=Shader.Find("VfxForge/Leviathan");
            if(!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Leviathan shader");
            var body=Whale();
            var fall=Wave("Spout");
            var bow=Wave("Breaker");
            var ring=Wave("Undertow");
            Material Paint(string name,int mode)
            {
                var mat=new Material(shader){name=name};
                mat.SetFloat("_Mode",mode);
                foreach(var tex in new[]{"SaltFlow","SeaCaustic","SurfLace"})
                {
                    var image=AssetDatabase.LoadAssetAtPath<Texture2D>(Root+tex+".png");
                    if(!image) throw new FileNotFoundException(tex);
                    mat.SetTexture("_"+tex,image);
                }
                if(mode>=2) { mat.renderQueue=mode==2?2985:3005; mat.SetInt("_Write",0); }
                return Store(mat,".mat");
            }
            var ocean=Paint("Midnight",0);
            var pearl=Paint("Whisper",1);
            var under=Paint("Below",2);
            var ripple=Paint("Crown",3);
            var peak=Paint("Coronet",4);
            var spray=Paint("Breach",5);
            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                foreach(string name in new[]{"Leviathan","Whisper","Dive"})
                {
                    var root=new GameObject(name);
                    SceneManager.MoveGameObjectToScene(root,scene);
                    MeshRenderer Part(string id,Mesh shape,Material mat)
                    {
                        var part=new GameObject(id);
                        SceneManager.MoveGameObjectToScene(part,scene);
                        part.transform.SetParent(root.transform,false);
                        part.AddComponent<MeshFilter>().sharedMesh=shape;
                        var mr=part.AddComponent<MeshRenderer>();
                        mr.sharedMaterial=mat;
                        mr.shadowCastingMode=ShadowCastingMode.Off;
                        mr.receiveShadows=false;
                        return mr;
                    }
                    var rig=root.AddComponent<LeviathanMotion>();
                    rig.miniature=name!="Leviathan"; rig.dive=name=="Dive";
                    rig.animal=Part("Megaptera",body,rig.miniature?pearl:ocean);
                    if(!rig.miniature)
                    {
                        rig.shadow=Part("Underside",body,under);
                        rig.wakes=new MeshRenderer[14];
                        for(int i=0;i<rig.wakes.Length;i++)
                        {
                            bool curl=i==3 || i==4 || i==8 || i==9 || i==13;
                            bool sheet=i==5 || i==6 || i==10 || i==11;
                            rig.wakes[i]=Part("Wake "+i,sheet?fall:curl?bow:ring,sheet?spray:curl?peak:ripple);
                        }
                    }
                    rig.Sample(0);
                    var path=Root+name+".prefab";
                    Guard(path);
                    var prefab=PrefabUtility.SaveAsPrefabAsset(root,path);
                    if(!prefab) throw new IOException(path);
                    AssetDatabase.SetLabels(prefab,new[]{Label});
                    UnityEngine.Object.DestroyImmediate(root);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
