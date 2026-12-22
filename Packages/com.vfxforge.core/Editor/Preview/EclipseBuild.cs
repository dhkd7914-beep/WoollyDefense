using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class EclipseBuild
    {
        const string Folder="Assets/VfxForge/Art/Eclipse/";
        static Mesh Grid(int n,int m,Func<float,float,Vector3> at,bool flip=false)
        {
            var points=new List<Vector3>();
            var uv=new List<Vector2>();
            var index=new List<int>();
            for(int j=0;j<=m;j++) for(int i=0;i<=n;i++)
            {
                float s=(float)i/n,t=(float)j/m;
                points.Add(at(s,t)); uv.Add(new Vector2(s,t));
                if(i*j==0)continue;
                int d=points.Count-1,b=d-n-1;
                index.AddRange(new[]{b-1,b,d-1,b,d,d-1});
            }
            if(flip)index.Reverse();
            var mesh=new Mesh();
            mesh.SetVertices(points);mesh.SetUVs(0,uv);mesh.SetTriangles(index,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            return mesh;
        }
        static Vector3 Ball(float u,float v)
        {
            float phi=2*Mathf.PI*u,lat=1.57079633f*v;
            return new Vector3(Mathf.Cos(phi)*Mathf.Cos(lat),Mathf.Sin(lat),Mathf.Sin(phi)*Mathf.Cos(lat));
        }
        [MenuItem("Tools/VfxForge/Build Eclipse Cut")]
        public static void Build()
        {
            var shader=Shader.Find("VfxForge/EclipseCut");
            if(!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("EclipseCut shader failed");
            TextureCache.EnsureFolder(Folder.TrimEnd('/'));
            var scene=EditorSceneManager.NewPreviewScene();
            var temp=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Eclipse-Cut");
                Mesh Save(string name,Mesh mesh)
                {
                    temp.Add(mesh);
                    return batch.Save(mesh,Folder+name+".asset");
                }
                var mat=new Material(shader);
                temp.Add(mat);
                void Add(string key,string file)
                {
                    var t=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/"+file+".png");
                    if(!t) throw new InvalidOperationException("Missing IlluGen output "+file);
                    mat.SetTexture(key,t);
                }
                Add("_Magma","sunder/SunderMolten");
                Add("_Ash","summit/SummitVeil");
                Add("_Blade","razor/RazorHamon");
                var paint=batch.Save(mat,Folder+"Obsidian.mat");
                var shell=Save("Hemisphere",Grid(112,28,Ball,true));
                var disc=Save("CrossSection",Grid(112,1,(u,v)=>Ball(u,0)*v,true));
                var corona=Save("Corona",Grid(128,2,(u,v)=>new Vector3(Mathf.Cos(Mathf.PI*u),Mathf.Sin(Mathf.PI*u),0)*(.94f+1.3f*v)));
                var strip=Save("Slash",Grid(128,2,(u,v)=>new Vector3(2*u-1,2*v-1,0)));
                var root=new GameObject("EclipseCut");
                SceneManager.MoveGameObjectToScene(root,scene);
                var pose=root.AddComponent<EclipseMotion>();
                MeshRenderer Part(string name,Mesh mesh,int layer)
                {
                    var node=new GameObject(name);
                    SceneManager.MoveGameObjectToScene(node,scene);
                    node.transform.SetParent(root.transform,false);
                    node.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var r=node.AddComponent<MeshRenderer>();
                    r.sharedMaterial=paint;r.receiveShadows=false;
                    r.shadowCastingMode=ShadowCastingMode.Off;
                    r.lightProbeUsage=LightProbeUsage.Off;
                    r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                    r.sortingOrder=layer;
                    return r;
                }
                pose.shell=new[]{Part("north",shell,3),Part("south",shell,3)};
                pose.interior=new[]{Part("cut.north",disc,4),Part("cut.south",disc,4)};
                pose.corona=new[]{Part("corona.north",corona,1),Part("corona.south",corona,1)};
                pose.wake=Part("shear",strip,5);
                pose.slash=Part("blade",strip,6);
                pose.spark=Part("tip",strip,7);
                pose.Sample(1.17f);
                batch.Prefab(root,Folder);
                batch.Commit();
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var v in temp) if(v && !EditorUtility.IsPersistent(v))Object.DestroyImmediate(v);
            }
        }
    }
}
