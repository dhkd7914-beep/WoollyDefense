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
    public static class ChimeBuild
    {
        public const string Folder="Assets/VfxForge/Art/Chime/";
        const float Tau=Mathf.PI*2;
        static Vector3 V(float x,float y,float z=0)=>new Vector3(x,y,z);
        static Mesh Grid(int cols,int rows,Func<float,float,Vector3> position)
        {
            var vertices=new List<Vector3>();
            var uv=new List<Vector2>();
            var tris=new List<int>();
            for(int j=0;j<=rows;j++)
            for(int i=0;i<=cols;i++)
            {
                float u=(float)i/cols,v=(float)j/rows;
                vertices.Add(position(u,v));
                uv.Add(new Vector2(u,v));
                if(i*j==0)continue;
                int n=vertices.Count-1,k=n-cols-1;
                tris.Add(k-1);tris.Add(k);tris.Add(n);
                tris.Add(n);tris.Add(n-1);tris.Add(k-1);
            }
            var mesh=new Mesh();
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(tris,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
        static Mesh Bell()
        {
            // The lip curls into a real hollow underside and the crown tapers to a boss.
            float[] r={.02f,.196f,.246f,.274f,.39f,.48f,.497f,.491f,.456f,.435f,.383f,.353f,.355f,.319f,.303f,.281f,.272f,.248f,.199f,.152f,.149f,.105f,.105f,.01f};
            float[] h={.259f,.196f,.067f,-.164f,-.326f,-.424f,-.401f,-.354f,-.321f,-.32f,-.236f,-.143f,-.126f,-.094f,.092f,.197f,.24f,.318f,.39f,.408f,.437f,.456f,.502f,.503f};
            return Grid(96,r.Length-1,(u,v)=>{
                int i=Mathf.RoundToInt(v*(r.Length-1));
                float radius=r[i]*(1+.006f*Mathf.Cos(12*Tau*u));
                return V(radius*Mathf.Cos(Tau*u),h[i],radius*Mathf.Sin(Tau*u));
            });
        }
        static Vector3 Disc(float u,float v,float radius)=>V(Mathf.Cos(Tau*u),Mathf.Sin(Tau*u))*Mathf.Lerp(radius,1,v);

        [MenuItem("Tools/VfxForge/Build Chime Variations")]
        public static void Build()
        {
            var shader=Shader.Find("VfxForge/Chime");
            if(!shader||ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("Chime shader failed");
            TextureCache.EnsureFolder(Folder.TrimEnd('/'));
            var scene=EditorSceneManager.NewPreviewScene();
            var transient=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Chime");
                Mesh Save(string name,Mesh mesh,bool deform=false)
                {
                    if(deform)mesh.bounds=new Bounds(Vector3.zero,new Vector3(11,7,5));
                    transient.Add(mesh);return batch.Save(mesh,Folder+name+".asset");
                }
                Material Paint(string name,int write)
                {
                    var m=new Material(shader);transient.Add(m);m.SetFloat("_Depth",write);
                    var tex=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/pleat/PleatFoil.png");
                    if(!tex)throw new InvalidOperationException("Missing IlluGen PleatFoil");
                    m.SetTexture("_Foil",tex);
                    return batch.Save(m,Folder+name+".mat");
                }
                var glass=Paint("Veil",0);var solid=Paint("Metal",1);
                var body=Save("Bell",Bell());
                var ball=Save("Clapper",Grid(32,20,(u,v)=>V(Mathf.Sin(Mathf.PI*v)*Mathf.Cos(Tau*u),
                    Mathf.Cos(Mathf.PI*v),Mathf.Sin(Mathf.PI*v)*Mathf.Sin(Tau*u))));
                var hoop=Save("Handle",Grid(48,12,(u,v)=>V((1+.204f*Mathf.Cos(Tau*v))*Mathf.Cos(Tau*u),
                    (1+.204f*Mathf.Cos(Tau*v))*Mathf.Sin(Tau*u),.204f*Mathf.Sin(Tau*v))));
                var ring=Save("Ring",Grid(128,5,(u,v)=>Disc(u,v,.874f)));
                var shard=Save("Shard",Grid(8,64,(u,v)=>V(u*2-1,v,.04f*Mathf.Sin(v*Mathf.PI))));
                var seam=Save("Seam",Grid(96,2,(u,v)=>V(u*2-1,v*2-1)));
                var blade=Save("Arch",Grid(12,36,(u,v)=>V((u*2-1)*Mathf.Pow(Mathf.Clamp01(Mathf.Sin(Mathf.PI*v)),.585f),
                    v,.179f*Mathf.Sin(Mathf.PI*v)-.074f*Mathf.Abs(u*2-1))));
                var seal=Save("Seal",Grid(120,8,(u,v)=>Disc(u,v,.0001f)));
                var fabric=Save("Fabric",Grid(104,22,(u,v)=>V(2*u-1,v)),true);
                var rope=Save("Braid",Grid(376,12,(u,v)=>V(u,Mathf.Cos(Tau*v),Mathf.Sin(Tau*v))),true);
                foreach(ChimeMotion.Reading reading in Enum.GetValues(typeof(ChimeMotion.Reading)))
                {
                    var root=new GameObject(reading.ToString());SceneManager.MoveGameObjectToScene(root,scene);
                    var m=root.AddComponent<ChimeMotion>();m.reading=reading;
                    MeshRenderer Part(string title,Mesh shape,Material surface,int order)
                    {
                        var go=new GameObject(title);SceneManager.MoveGameObjectToScene(go,scene);
                        go.transform.SetParent(root.transform,false);
                        go.AddComponent<MeshFilter>().sharedMesh=shape;
                        var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=surface;
                        r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
                        r.lightProbeUsage=LightProbeUsage.Off;r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                        r.sortingOrder=order;return r;
                    }
                    m.bell=Part("Bronze",body,solid,2);m.handle=Part("Crown",hoop,solid,2);
                    m.clapper=Part("Tongue",ball,solid,2);
                    m.waves=new MeshRenderer[3];for(int i=0;i<3;i++)m.waves[i]=Part("Overtone."+i,ring,glass,1);
                    bool a=reading==ChimeMotion.Reading.Resonate,b=reading==ChimeMotion.Reading.Return;
                    m.panels=new MeshRenderer[a?26:b?16:2];
                    for(int i=0;i<m.panels.Length;i++)
                        m.panels[i]=a?Part("Pane."+i,shard,glass,0):b?
                            i<4?Part("Inward."+i,ring,glass,0):Part("Leaf."+i,blade,solid,1):
                            Part("Fold."+i,fabric,glass,0);
                    m.accent=a?Part("Fault",seam,glass,3):b?Part("Impression",seal,glass,0):Part("Cord",rope,solid,3);
                    m.Sample(1.36f);batch.Prefab(root,Folder);
                }
                batch.Commit();AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var o in transient)if(o&&!AssetDatabase.Contains(o))Object.DestroyImmediate(o);
            }
        }
    }
}
