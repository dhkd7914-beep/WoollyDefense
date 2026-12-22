using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class WaterImpactBuild
    {
        [MenuItem("Tools/VfxForge/Build Water Impact")]
        public static void Build(){Bake("Rainfall",57);Bake("Crown",30);}
        static void Bake(string id,int hero)
        {
            string folder=ElementBuild.Art+"Elements/"+id+"/";
            var scene=EditorSceneManager.NewPreviewScene();
            var temps=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-RealWater-"+id);
                var root=new GameObject(id);SceneManager.MoveGameObjectToScene(root,scene);
                var m=root.AddComponent<WaterImpactMotion>();
                m.delay=.08f; m.fps=60f;
                ElementBuild.Load(m,folder);
                var slope=ElementBuild.Input("BasinSlope");
                var bed=ElementBuild.Map(ElementBuild.Art+"Elements/Combustion/Ground110_1K-PNG_Color.png",false);
                Material Paint(string name,int mode)
                {
                    var mat=ElementBuild.Make("WaterLens");temps.Add(mat);
                    mat.SetTexture("_BasinSlope",slope);mat.SetFloat("_Mode",mode);
                    mat.SetTexture("_Bed",bed);
                    return batch.Save(mat,folder+name+".mat");
                }
                Mesh Quad(string name,Vector3 origin,Vector3 u,Vector3 v)
                {
                    var q=new Mesh();temps.Add(q);
                    q.vertices=new[]{origin-u-v,origin+u-v,origin+u+v,origin-u+v};
                    q.triangles=new[]{0,1,2,0,2,3};
                    q.RecalculateNormals();q.RecalculateBounds();
                    return batch.Save(q,folder+name+".asset");
                }
                var poster=new Mesh();temps.Add(poster);
                m.Upload(hero,poster);
                m.pool=ElementBuild.Node(root,"Fluid",batch.Save(poster,folder+"Shape.asset"),Paint("Water",0));
                m.surface=m.pool.GetComponent<MeshFilter>();
                m.extension=ElementBuild.Node(root,"Waterline",Quad("Extent",new Vector3(0,-.002f,0),Vector3.right*45,Vector3.back*45),Paint("Waterline",1));
                m.backdrop=ElementBuild.Node(root,"Studio",Quad("Backdrop",Vector3.forward*21,Vector3.right*55,Vector3.up*37),Paint("Backdrop",2));
                batch.Prefab(root,folder);batch.Commit();AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var x in temps)if(x&&!EditorUtility.IsPersistent(x))Object.DestroyImmediate(x);
            }
        }
    }
}
