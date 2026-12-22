using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class ElementBuild
    {
        public const string Art="Assets/VfxForge/Art/";
        public static Texture2D Map(string path,bool linear=true)
        {
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(!importer)throw new InvalidOperationException("Missing field "+path);
            if(importer.sRGBTexture==linear || importer.wrapMode!=TextureWrapMode.Repeat ||
                importer.textureCompression!=TextureImporterCompression.Uncompressed)
            {
                importer.sRGBTexture=!linear;
                importer.wrapMode=TextureWrapMode.Repeat;
                importer.textureCompression=TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        public static Texture2D Input(string id)=>Map(Art+"IlluGen/elements/"+id+".png");
        public static MeshRenderer Node(GameObject root,string name,Mesh mesh,Material mat)
        {
            var go=new GameObject(name);
            SceneManager.MoveGameObjectToScene(go,root.scene);go.transform.SetParent(root.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=mat;r.receiveShadows=false;
            r.shadowCastingMode=ShadowCastingMode.Off;r.lightProbeUsage=LightProbeUsage.Off;
            r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            return r;
        }
        public static JArray Load(ElementFrames motion,string folder)
        {
            var meta=JObject.Parse(AssetDatabase.LoadAssetAtPath<TextAsset>(folder+"frames.json").text);
            var frames=(JArray)meta["frames"];
            motion.frames=frames.Select(r=>AssetDatabase.LoadAssetAtPath<TextAsset>(folder+(string)r["file"])).ToArray();
            if(frames.Count<2||motion.frames.Any(f=>!f))throw new InvalidOperationException("Missing frame data");
            return frames;
        }
        public static Material Make(string name)
        {
            var s=Shader.Find("VfxForge/"+name);
            if(!s||ShaderUtil.ShaderHasError(s))throw new InvalidOperationException("Invalid shader "+name);
            return new Material(s);
        }

        [MenuItem("Tools/VfxForge/Build Natural Combustion")]
        public static void Build(){BakeFire(false);BakeFire(true);}
        static void BakeFire(bool plume)
        {
            string id=plume?"Plume":"Combustion";
            string folder=Art+"Elements/"+id+"/";
            var scene=EditorSceneManager.NewPreviewScene();
            var temps=new System.Collections.Generic.List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Natural-Combustion");
                var root=new GameObject(id);SceneManager.MoveGameObjectToScene(root,scene);
                var m=root.AddComponent<CombustionMotion>();
                m.delay=.2f;m.plume=plume;m.fps=plume?47:60;m.heat=plume?.58f:1f;
                var frames=Load(m,folder);
                float peak=frames.Max(x=>(float)x["energy"]);
                m.energy=frames.Select(x=>Mathf.Pow((float)x["energy"]/peak,.58f)).ToArray();
                var mat=Make("Combustion");temps.Add(mat);
                mat.SetTexture("_FlameEddy",Input("FlameEddy"));
                var floor=Make("BurnGround");temps.Add(floor);
                floor.SetTexture("_SlateGrain",Input("SlateGrain"));
                foreach(var field in new[]{"Color","NormalGL","Roughness","AmbientOcclusion"})
                    floor.SetTexture("_"+field,Map(Art+"Elements/Combustion/Ground110_1K-PNG_"+field+".png",field!="Color"));
                var box=new Mesh();temps.Add(box);
                box.vertices=new[]{new Vector3(-1,0,-1),new Vector3(1,0,-1),new Vector3(1,2,-1),new Vector3(-1,2,-1),
                    new Vector3(-1,0,1),new Vector3(1,0,1),new Vector3(1,2,1),new Vector3(-1,2,1)};
                box.triangles=new[]{0,2,1,0,3,2,4,5,6,4,6,7,0,1,5,0,5,4,2,3,7,2,7,6,1,2,6,1,6,5,0,4,7,0,7,3};
                box.RecalculateBounds();
                var plane=new Mesh();temps.Add(plane);
                plane.vertices=new[]{new Vector3(-50,.006f,-50),new Vector3(50,.006f,-50),new Vector3(50,.006f,50),new Vector3(-50,.006f,50)};
                plane.triangles=new[]{0,2,1,0,3,2};plane.RecalculateBounds();
                m.volume=Node(root,"Vapor",batch.Save(box,folder+"Domain.asset"),batch.Save(mat,folder+"Vapor.mat"));
                m.volume.transform.localScale=new Vector3(2.5f,2.5f*230/172,2.5f);
                m.floor=Node(root,"Scorched stone",batch.Save(plane,folder+"Stone.asset"),batch.Save(floor,folder+"Stone.mat"));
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
