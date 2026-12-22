using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class QuenchBuild
    {
        const string Base=ElementBuild.Art+"Elements/";
        const string Dir=Base+"Quench/";
        static TextAsset[] Sequence(string part,int expected)
        {
            string path=Base+part+"/";
            var src=AssetDatabase.LoadAssetAtPath<TextAsset>(path+"frames.json");
            if(!src)throw new InvalidOperationException("Stage the element cache first: "+part);
            var rows=JObject.Parse(src.text)["frames"];
            var all=rows.Select(r=>AssetDatabase.LoadAssetAtPath<TextAsset>(path+(string)r["file"])).ToArray();
            if(all.Length!=expected||all.Any(x=>!x))throw new InvalidOperationException("Incomplete sequence: "+part);
            return all;
        }
        [MenuItem("Tools/VfxForge/Build Quench")]
        public static void Build()
        {
            TextureCache.EnsureFolder(Dir.TrimEnd('/'));
            var scene=EditorSceneManager.NewPreviewScene();
            var temps=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Quench");
                var root=new GameObject("Quench");SceneManager.MoveGameObjectToScene(root,scene);
                var m=root.AddComponent<QuenchMotion>();
                m.plume=Sequence("Plume",101);m.blast=Sequence("Combustion",131);m.liquid=Sequence("Rainfall",136);
                Mesh MeshAt(string name)
                {
                    var x=AssetDatabase.LoadAssetAtPath<Mesh>(Base+name+".asset");
                    if(!x)throw new InvalidOperationException("Rebuild Elements before Quench: "+name);
                    return x;
                }
                MeshRenderer Make(string name,Mesh mesh,string code,int mode)
                {
                    var mat=ElementBuild.Make(code);temps.Add(mat);
                    if(mat.HasProperty("_Mode"))mat.SetFloat("_Mode",mode);
                    foreach(string key in new[]{"BasinSlope","SlateGrain","FlameEddy"})
                        if(mat.HasProperty("_"+key))mat.SetTexture("_"+key,ElementBuild.Input(key));
                    return ElementBuild.Node(root,name,mesh,batch.Save(mat,Dir+name+".mat"));
                }
                var box=MeshAt("Combustion/Domain");
                m.flight=Make("Entry",box,"QuenchFire",0);
                m.burst=Make("Vapour",box,"QuenchFire",1);
                m.burst.sharedMaterial.renderQueue=3003;
                m.sea=Make("Bay",MeshAt("Rainfall/Extent"),"QuenchSea",1);
                m.sky=Make("Sunset",MeshAt("Rainfall/Backdrop"),"QuenchSea",2);
                m.lip=Make("Crater",MeshAt("Rainfall/Shape"),"QuenchSea",0);
                m.surface=m.lip.GetComponent<MeshFilter>();
                m.ejecta=root.AddComponent<QuenchSpray>();
                m.ejecta.spray=Make("Spray",null,"QuenchSpray",0);
                batch.Prefab(root,Dir);batch.Commit();AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var x in temps)if(x&&!EditorUtility.IsPersistent(x))Object.DestroyImmediate(x);
            }
        }
    }
}
