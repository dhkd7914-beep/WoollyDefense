using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class ResonanceBuild
    {
        const string Folder="Assets/VfxForge/Art/Resonance/";
        static Texture2D Field(string name, FilterMode filter)
        {
            string path="Assets/VfxForge/Art/IlluGen/resonance/"+name+".png";
            var i=AssetImporter.GetAtPath(path) as TextureImporter;
            if(!i)throw new InvalidOperationException("Missing IlluGen map "+path);
            if(i.sRGBTexture || i.mipmapEnabled || i.textureCompression!=TextureImporterCompression.Uncompressed
               || i.filterMode!=filter || i.wrapMode!=TextureWrapMode.Mirror)
            {
                i.sRGBTexture=false; i.mipmapEnabled=false;
                i.textureCompression=TextureImporterCompression.Uncompressed;
                i.wrapMode=TextureWrapMode.Mirror;
                i.filterMode=filter;
                i.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Partition each triangle by the flat labels in IlluGen's Plateau export.
        // Every triangle has one rigid hinge, including the small triangles at a junction.
        public static Mesh Split(int panel,Color32[] pixels,int width,int height)
        {
            if(panel<0||panel>=26||width<=0||height<=0||pixels.Length!=width*height)
                throw new ArgumentException("Invalid fracture field or panel index");
            int side=panel%2==0?1:-1;
            int Label(Vector2 p)
            {
                float u=(panel/2+.5f+side*(p.x-.5f))/7;
                float v=.5f+side*p.y*.43f;
                int x=Mathf.Min(width-1,(int)(Mathf.PingPong(u,1)*width));
                return pixels[(int)(v*height)*width+x].r;
            }
            Vector2 Border(Vector2 a,Vector2 b)
            {
                // Choose the same direction when the adjoining triangle traverses this edge backwards.
                if(Label(a)>Label(b))(a,b)=(b,a);
                int key=Label(a);
                for(int i=0;i<6;i++)
                {
                    var center=(a+b)*.5f;
                    if(Label(center)==key)a=center;else b=center;
                }
                return (a+b)*.5f;
            }
            var points=new List<Vector3>();
            var uv=new List<Vector2>();
            var hinges=new List<Vector3>();
            var indices=new List<int>();
            var centers=new Bounds[256];var seen=new bool[256];
            var vertices=new Dictionary<(Vector2,int),int>();
            int Vertex(Vector2 p,int key)
            {
                if(vertices.TryGetValue((p,key),out int old))return old;
                int n=points.Count;vertices[(p,key)]=n;
                var pos=new Vector3(2*p.x-1,p.y,.04f*Mathf.Sin(p.y*Mathf.PI));
                if(seen[key])centers[key].Encapsulate(pos);
                else{centers[key]=new Bounds(pos,Vector3.zero);seen[key]=true;}
                points.Add(pos);uv.Add(p);hinges.Add(new Vector3(key,0,0));return n;
            }
            void Tri(Vector2 a,Vector2 b,Vector2 c,int key)
            {
                indices.Add(Vertex(a,key));indices.Add(Vertex(b,key));indices.Add(Vertex(c,key));
            }
            void SplitTri(Vector2 a,Vector2 b,Vector2 c)
            {
                int x=Label(a),y=Label(b),z=Label(c);
                if(x==y&&x==z){Tri(a,b,c,x);return;}
                if(x==y){SplitTri(c,a,b);return;}
                if(x==z){SplitTri(b,c,a);return;}
                var m=Border(a,b);var n=Border(a,c);
                if(y==z)
                {
                    Tri(a,m,n,x);Tri(m,b,c,y);Tri(m,c,n,y);return;
                }
                var k=Border(b,c);var o=(m+n+k)/3;
                Tri(a,m,o,x);Tri(a,o,n,x);
                Tri(b,k,o,y);Tri(b,o,m,y);
                Tri(c,n,o,z);Tri(c,o,k,z);
            }
            const int cols=12,rows=36;
            for(int j=0;j<rows;j++)for(int i=0;i<cols;i++)
            {
                Vector2 U(int x,int y)=>new Vector2(x/(float)cols,y/(float)rows);
                var a=U(i,j);var b=U(i+1,j);var c=U(i+1,j+1);var d=U(i,j+1);
                SplitTri(a,b,c);SplitTri(c,d,a);
            }
            for(int j=0;j<hinges.Count;j++)
            {
                int key=(int)hinges[j].x;var center=centers[key].center;
                hinges[j]=new Vector3(key/255f,center.x,center.y);
            }
            var mesh=new Mesh();mesh.SetVertices(points);mesh.SetUVs(0,uv);mesh.SetUVs(1,hinges);
            mesh.SetTriangles(indices,0);mesh.RecalculateNormals();
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(6,4,4));return mesh;
        }

        [MenuItem("Tools/VfxForge/Build IlluGen Resonance")]
        public static void Build()
        {
            var src=AssetDatabase.LoadAssetAtPath<GameObject>(ChimeBuild.Folder+"Resonate.prefab");
            if(!src)
            {
                ChimeBuild.Build();
                src=AssetDatabase.LoadAssetAtPath<GameObject>(ChimeBuild.Folder+"Resonate.prefab");
            }
            var cells=Field("ChimeCells",FilterMode.Point);
            var fault=Field("ChimeFault",FilterMode.Bilinear);
            TextureCache.EnsureFolder(Folder.TrimEnd('/'));
            var scene=EditorSceneManager.NewPreviewScene();
            Material mat=null;
            var source=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            var meshes=new List<Mesh>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Resonance");
                var root=Object.Instantiate(src);
                SceneManager.MoveGameObjectToScene(root,scene);
                root.name="Fracture";
                var m=root.GetComponent<ChimeMotion>();
                mat=new Material(m.panels[0].sharedMaterial);
                if(!cells || !fault || !mat.HasProperty("_Fault") || ShaderUtil.ShaderHasError(mat.shader))
                    throw new InvalidOperationException("Fracture material unavailable");
                mat.SetTexture("_Cells",cells);
                mat.SetTexture("_Fault",fault);
                mat.SetFloat("_Fracture",1);
                var glass=batch.Save(mat,Folder+"FracturedGlass.mat");
                if(!source.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(cells))))
                    throw new InvalidOperationException("Unreadable fracture cells");
                var labels=source.GetPixels32();
                for(int i=0;i<m.panels.Length;i++)
                {
                    var piece=Split(i,labels,source.width,source.height);meshes.Add(piece);
                    m.panels[i].sharedMaterial=glass;
                    m.panels[i].GetComponent<MeshFilter>().sharedMesh=batch.Save(piece,Folder+"Pane"+i+".asset");
                }
                m.Sample(1.84f);
                batch.Prefab(root,Folder);
                batch.Commit();AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(source);
                foreach(var piece in meshes)if(piece&&!EditorUtility.IsPersistent(piece))Object.DestroyImmediate(piece);
                if(mat && !EditorUtility.IsPersistent(mat))Object.DestroyImmediate(mat);
            }
        }
    }
}
