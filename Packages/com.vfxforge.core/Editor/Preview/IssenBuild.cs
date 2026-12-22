using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class IssenBuild
    {
        const string Art = "Assets/VfxForge/Art/IlluGen/";
        const string Root = Art + "issen/";
        const string Label = "VfxForge-Issen";
        static T Previous<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (!asset && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return null;
            if (asset is T value && Array.IndexOf(AssetDatabase.GetLabels(value), Label) >= 0) return value;
            throw new InvalidOperationException("Unrelated asset at " + path);
        }
        static T Write<T>(T item, string path) where T : Object
        {
            var prev = Previous<T>(path);
            item.name = Path.GetFileNameWithoutExtension(path);
            if (!prev)
            {
                AssetDatabase.CreateAsset(item, path);
                AssetDatabase.SetLabels(item,new[]{Label});
                return item;
            }
            EditorUtility.CopySerialized(item,prev);
            Object.DestroyImmediate(item);
            EditorUtility.SetDirty(prev);
            return prev;
        }
        [MenuItem("Tools/VfxForge/Build Issen")]
        public static void Build()
        {
            if (!AssetDatabase.IsValidFolder(Art+"issen"))
                AssetDatabase.CreateFolder(Art.TrimEnd('/'), "issen");
            var shader = Shader.Find("VfxForge/Issen");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Issen shader");
            Texture2D Texture(string name) => AssetDatabase.LoadAssetAtPath<Texture2D>(Art+name+".png")
                ?? throw new FileNotFoundException("IlluGen "+name);
            var sheet=Texture("pleat/PleatWashi");
            var metal=Texture("pleat/PleatFoil");
            var fold=Texture("duel/JadeFold");
            var mats=new Material[6];
            for(int i=0;i<mats.Length;i++)
            {
                var mat=new Material(shader);
                mat.SetFloat("_Part",i);
                mat.SetFloat("_ZTest",i==5 ? (int)CompareFunction.Always : (int)CompareFunction.LessEqual);
                mat.SetTexture("_Ink",sheet);
                mat.SetTexture("_Gold",metal);
                mat.SetTexture("_Fold",fold);
                mat.renderQueue=i==5 ? 3020 : 3021+i;
                mats[i]=Write(mat,Root+"Issen"+i+".mat");
            }
            var plate=new Mesh();
            plate.vertices=new[]{new Vector3(0,-.5f,-.5f),new Vector3(0,-.5f,.5f),
                                 new Vector3(0,.5f,.5f),new Vector3(0,.5f,-.5f)};
            plate.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
            plate.triangles=new[]{0,1,2,2,3,0};
            plate.RecalculateBounds();
            var fullscreen=Object.Instantiate(plate);
            fullscreen.bounds=new Bounds(Vector3.zero,Vector3.one*120);
            fullscreen=Write(fullscreen,Root+"CutScreen.asset");
            plate=Write(plate,Root+"CutFace.asset");
            var stage=EditorSceneManager.NewPreviewScene();
            try
            {
                foreach(IssenMotion.Gesture g in Enum.GetValues(typeof(IssenMotion.Gesture)))
                {
                    var root=new GameObject("Issen"+g);
                    SceneManager.MoveGameObjectToScene(root,stage);
                    var pose=root.AddComponent<IssenMotion>();
                    pose.gesture=g;
                    var leaves=new List<MeshRenderer>();
                    void Trace(string id,int mode,float length,float width,float angle,float x=0,float y=0,float z=0,bool ground=false)
                    {
                        var part=new GameObject(id);
                        SceneManager.MoveGameObjectToScene(part,stage);
                        part.transform.SetParent(root.transform,false);
                        part.transform.localRotation=Quaternion.Euler(-angle,0,ground ? 90 : 0);
                        part.transform.localPosition=new Vector3(x,y,z);
                        part.transform.localScale=new Vector3(1,width,length);
                        part.AddComponent<MeshFilter>().sharedMesh=mode==5 ? fullscreen : plate;
                        var r=part.AddComponent<MeshRenderer>();
                        r.sharedMaterial=mats[mode];
                        r.shadowCastingMode=ShadowCastingMode.Off;
                        r.receiveShadows=false;
                        r.allowOcclusionWhenDynamic=false;
                        r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                        r.lightProbeUsage=LightProbeUsage.Off;
                        leaves.Add(r);
                    }
                    switch(g)
                    {
                        case IssenMotion.Gesture.Draw:
                            Trace("At the guard",0,1.03f,.082f,6);
                            Trace("Catchlight",0,.396f,.052f,-79);
                            break;
                        case IssenMotion.Gesture.Stroke:
                            Trace("Single edge",1,9.6f,.189f,-.41f);
                            break;
                        case IssenMotion.Gesture.Score:
                            Trace("Held in armour",2,1.02f,.091f,-.41f,.282f);
                            break;
                        case IssenMotion.Gesture.Break:
                            Trace("Open",3,3.65f,.243f,-.41f,.33f);
                            Trace("Cross",3,1.31f,.096f,61,.324f);
                            break;
                        case IssenMotion.Gesture.Sundown:
                            Trace("Shear",5,1,1,0);
                            break;
                        case IssenMotion.Gesture.Slide:
                            Trace("Heel",4,3.11f,.121f,0,0,.022f,0,true);
                            Trace("Outsole",4,2.79f,.081f,0,.23f,.019f,-.131f,true);
                            break;
                    }
                    pose.leaves=leaves.ToArray();
                    string file=Root+root.name+".prefab";
                    Previous<GameObject>(file);
                    var saved=PrefabUtility.SaveAsPrefabAsset(root,file);
                    if(!saved) throw new InvalidOperationException(file);
                    AssetDatabase.SetLabels(saved,new[]{Label});
                    Object.DestroyImmediate(root);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(stage); }
        }
    }
}
