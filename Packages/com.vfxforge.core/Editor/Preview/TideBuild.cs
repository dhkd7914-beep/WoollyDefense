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
    public static class TideBuild
    {
        [MenuItem("Tools/VfxForge/Build Tide Sword")]
        public static void Build()=>Bake<TideMotion>("Tide",.56f);
        public static void Bake<T>(string id,float poster) where T:TidePose
        {
            var shader=Shader.Find("VfxForge/Tide");
            if(!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Tide shader unavailable");
            string folder="Assets/VfxForge/Art/"+id+"/";
            TextureCache.EnsureFolder(folder.TrimEnd('/'));
            var scene=EditorSceneManager.NewPreviewScene();
            var temp=new List<Object>();
            try
            {
                using var batch=new GeneratedAssetBatch("VfxForge-Tide-"+id);
                var mat=new Material(shader){name=id+" Current"};
                temp.Add(mat);
                foreach(var n in new[]{"SaltFlow","SurfLace","SeaCaustic"})
                {
                    var tex=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/leviathan/"+n+".png");
                    if(!tex) throw new InvalidOperationException("Missing IlluGen output "+n);
                    mat.SetTexture("_"+n,tex);
                }
                mat.SetFloat("_FlowTime",poster);
                var root=new GameObject(id);
                SceneManager.MoveGameObjectToScene(root,scene);
                var pose=root.AddComponent<T>();
                pose.skin=root.AddComponent<MeshFilter>();
                var m=pose.Poster(poster);
                temp.Add(m);
                pose.skin.sharedMesh=batch.Save(m,folder+id+"Rest.asset");
                var r=root.AddComponent<MeshRenderer>();
                r.sharedMaterial=batch.Save(mat,folder+id+".mat");
                r.receiveShadows=false;
                r.shadowCastingMode=ShadowCastingMode.Off;
                r.lightProbeUsage=LightProbeUsage.Off;
                r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                pose.surface=r;
                batch.Prefab(root,folder);
                batch.Commit();
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var o in temp) if(o && !EditorUtility.IsPersistent(o)) Object.DestroyImmediate(o);
            }
        }
    }
}
