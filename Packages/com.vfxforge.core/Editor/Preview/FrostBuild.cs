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
    public static class FrostBuild
    {
        const string Folder="Assets/VfxForge/Art/Frost/";
        // Each limb shares the growth coordinate of its parent at the fork.
        public static Mesh Dendrite()
        {
            var p=new List<Vector3>();
            var uv=new List<Vector4>();
            var ix=new List<int>();
            void Limb(Vector3 a,Vector3 b,float width,float start,float end,int level)
            {
                var axis=(b-a).normalized;
                var side=Vector3.Cross(axis,Vector3.forward).normalized;
                var back=Vector3.Cross(axis,side);
                Vector3 Ring(float u,int i)
                {
                    float k=i*Mathf.PI/3+.31f;
                    return Vector3.Lerp(a,b,u)+(side*Mathf.Cos(k)+back*Mathf.Sin(k))*width*(u<.4f?1:.72f);
                }
                void V(Vector3 v,float s,float t)
                {
                    ix.Add(p.Count);p.Add(v);uv.Add(new Vector4(s,t,Mathf.Lerp(start,end,t),level));
                }
                float lo=level==0?.38f:.18f,hi=level==0?.62f:.74f;
                for(int i=0;i<6;i++)
                {
                    var x=Ring(lo,i);var y=Ring(lo,i+1);var z=Ring(hi,i);var w=Ring(hi,i+1);
                    V(a,.5f,0);V(y,1,lo);V(x,0,lo);
                    V(x,0,lo);V(y,1,lo);V(z,0,hi);
                    V(z,0,hi);V(y,1,lo);V(w,1,hi);
                    V(z,0,hi);V(w,1,hi);V(b,.5f,1);
                }
            }
            Limb(Vector3.down*.84f,Vector3.up*.84f,.55f,0,0,0);
            for(int i=0;i<6;i++)
            {
                var r=Quaternion.AngleAxis(i*60,Vector3.forward);
                var u=r*Vector3.up;
                var v=r*Vector3.right;
                Limb(Vector3.zero,u*1.96f,.145f,0,.972f,1);
                Limb(u*.18f,(u*.866f+v*.5f)*1.23f+Vector3.forward*.48f,.17f,.11f,.62f,2);
                foreach(int sign in new[]{-1,1})
                {
                    for(int j=0;j<3;j++)
                    {
                        float root=.63f+.325f*j,h=.85f-.195f*j;
                        var a=u*root;
                        var b=a+(u*.57f+sign*v*.82f-Vector3.forward*.23f)*h;
                        Limb(a,b,.097f-.013f*j,root*.496f,(root+h)*.496f,2);
                        var c=Vector3.Lerp(a,b,.58f);
                        Limb(c,c+u*(h*.45f),.042f,(root+.58f*h)*.496f,(root+1.03f*h)*.496f,3);
                    }
                }
            }
            var mesh=new Mesh();
            mesh.SetVertices(p);mesh.SetUVs(0,uv);mesh.SetTriangles(ix,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            return mesh;
        }
        [MenuItem("Tools/VfxForge/Build Frost")]
        public static void Build()
        {
            var shader=Shader.Find("VfxForge/Frost");
            if(!shader||ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("Frost shader failed");
            TextureCache.EnsureFolder(Folder.TrimEnd('/'));
            var scene=EditorSceneManager.NewPreviewScene();
            var temp=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Frost");
                var source=Dendrite();temp.Add(source);
                var mesh=batch.Save(source,Folder+"Branch.asset");
                Texture2D Get(string file)
                {
                    var t=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/"+file+".png");
                    if(!t)throw new InvalidOperationException("Missing IlluGen output "+file);
                    return t;
                }
                foreach(bool old in new[]{false,true})
                {
                    string id=old?"FrostOriginal":"Frost";
                    var mat=new Material(shader);temp.Add(mat);
                    mat.SetTexture("_Fault",Get(old?"summit/SummitLode":"frost/IceFault"));
                    mat.SetTexture("_Fibre",Get(old?"summit/SummitVeil":"frost/IceFibre"));
                    var root=new GameObject(id);
                    var child=new GameObject("Crystal");
                    SceneManager.MoveGameObjectToScene(root,scene);
                    SceneManager.MoveGameObjectToScene(child,scene);
                    child.transform.SetParent(root.transform,false);
                    var motion=root.AddComponent<FrostMotion>();
                    child.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var r=motion.crystal=child.AddComponent<MeshRenderer>();
                    r.sharedMaterial=batch.Save(mat,Folder+id+".mat");
                    r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
                    motion.Sample(1.91f);
                    batch.Prefab(root,Folder);
                }
                batch.Commit();AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var o in temp)if(o&&!EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
            }
        }
    }
}
