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
    public static class PinionBuild
    {
        const string Root = "Assets/VfxForge/Art/Pinion/";
        const string Label = "VfxForge-Pinion";
        static T Prior<T>(string file) where T : Object
        {
            var item = AssetDatabase.LoadMainAssetAtPath(file);
            if (!item && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(file))) return null;
            if (item is T old && Array.IndexOf(AssetDatabase.GetLabels(old), Label) >= 0) return old;
            throw new InvalidOperationException("Unrelated existing asset at " + file);
        }

        static T Save<T>(T asset, string file) where T : Object
        {
            asset.name = Path.GetFileNameWithoutExtension(file);
            var old = Prior<T>(file);
            if (!old)
            {
                AssetDatabase.CreateAsset(asset, file);
                AssetDatabase.SetLabels(asset, new[] { Label });
                return asset;
            }
            if (asset is Mesh source && old is Mesh mesh)
            {
                mesh.Clear(false);
                mesh.vertices=source.vertices;
                mesh.uv=source.uv;
                mesh.triangles=source.triangles;
                mesh.bounds=source.bounds;
            }
            else EditorUtility.CopySerialized(asset, old);
            Object.DestroyImmediate(asset);
            EditorUtility.SetDirty(old);
            return old;
        }


        // A ridge along the shaft catches the light at oblique angles. Every vane is
        // a continuous pointed shell. The two other profiles trace a helix and half a wind ring.
        enum Form { Vane, Barb, Rod, Twist, Ring }
        static Mesh Shape(Form shape)
        {
            var points=new List<Vector3>();
            var tex=new List<Vector2>();
            var faces=new List<int>();
            int n=shape==Form.Rod ? 8 : 12;
            int count=shape==Form.Rod ? 2 : 46;
            for(int j=0;j<=count;j++)
            {
                float t=(float)j/count;
                float u=Mathf.PI*t;
                for(int i=0;i<=n;i++)
                {
                    float a=i*Mathf.PI*2/n;
                    float x=Mathf.Sin(a), y=Mathf.Cos(a);
                    Vector3 p;
                    float bell=Mathf.Pow(Mathf.Max(0,Mathf.Sin(u)),.718f);
                    switch(shape)
                    {
                        case Form.Vane:
                            float sweep=.823f*bell*(.66f+.73f*t)+.011f;
                            p=new Vector3(x*sweep-.568f*Mathf.Sin(2*u)*t,y*sweep*.197f+.45f*bell,t);
                            break;
                        case Form.Barb:
                            float k=t<.19f ? .36f+3.36f*t : .013f+1.21f*(1-t);
                            p=new Vector3(k*x,k*y*.315f,t-.135f*Mathf.Abs(x)*k);
                            break;
                        case Form.Twist:
                            float angle=u*2.47f;
                            float r=(.79f+x*.076f+y*.043f)*bell+.012f;
                            p=new Vector3(Mathf.Cos(angle)*r,Mathf.Sin(angle)*r,t+x*.041f);
                            break;
                        case Form.Ring:
                            float b=u*1.054f;
                            float rim=Mathf.Max(.008f,bell);
                            float radial=.88f+.114f*t+x*.086f*rim;
                            p=new Vector3(Mathf.Sin(b)*radial,.043f+y*.032f*rim,Mathf.Cos(b)*radial);
                            break;
                        default: p=new Vector3(x,y,t); break;
                    }
                    points.Add(p);
                    tex.Add(new Vector2(.5f+.5f*x,t));
                    if(i==0 || j==0) continue;
                    int c=points.Count-1,prev=c-n-2;
                    faces.Add(prev);faces.Add(prev+1);faces.Add(c);
                    faces.Add(c);faces.Add(c-1);faces.Add(prev);
                }
            }
            var result=new Mesh();
            result.SetVertices(points);result.SetUVs(0,tex);result.SetTriangles(faces,0);
            result.RecalculateBounds();
            return result;
        }

        [MenuItem("Tools/VfxForge/Build Pinion")]
        public static void Build() => Bake(null);

        [MenuItem("Tools/VfxForge/Build Nock Variants")]
        public static void BuildNockVariants()
        {
            foreach (int perSide in new[]{5,9,12}) BuildNock(perSide);
        }

        public static void BuildNock(int perSide) => Bake(new NockLayout(perSide));

        static void Bake(NockLayout? requested)
        {
            var shader=Shader.Find("VfxForge/Pinion");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("VfxForge/Pinion");
            TextureCache.EnsureFolder(Root.TrimEnd('/'));
            // A variant references the installed original material and profiles. Do not
            // regenerate or replace a user's hand-edited originals just to change a row count.
            T Source<T>(string file) where T : Object =>
                AssetDatabase.LoadAssetAtPath<T>(Root+file) ??
                throw new InvalidOperationException("Run PinionBuild.Build first. Missing "+Root+file);
            var material=requested.HasValue ? Source<Material>("Pinion.mat") : new Material(shader);
            void Mask(string key,string name)
            {
                var tex=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/"+name+".png");
                if(!tex) throw new InvalidOperationException("Missing IlluGen export "+name);
                material.SetTexture(key,tex);
            }
            if (!requested.HasValue)
            {
                Mask("_Foil","pleat/PleatFoil");
                Mask("_Fibres","edge/BladeFibre");
                Mask("_Wave","razor/RazorHamon");
                material=Save(material,Root+"Pinion.mat");
            }
            Mesh Part(Form form) => requested.HasValue ? Source<Mesh>(form+".asset") : Save(Shape(form), Root+form+".asset");
            var vane=Part(Form.Vane);
            var barb=Part(Form.Barb);
            var rod=Part(Form.Rod);
            var twist=requested.HasValue ? null : Part(Form.Twist);
            var ring=requested.HasValue ? null : Part(Form.Ring);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                Transform Make(string name, Transform parent = null, Mesh mesh = null, Material mat = null)
                {
                    var go = new GameObject(name);
                    SceneManager.MoveGameObjectToScene(go, scene);
                    var tr = go.transform;
                    if (parent) tr.SetParent(parent, false);
                    if (mesh)
                    {
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var r = go.AddComponent<MeshRenderer>();
                        r.sharedMaterial = mat;
                        r.shadowCastingMode = ShadowCastingMode.Off;
                        r.receiveShadows = false;
                        r.lightProbeUsage = LightProbeUsage.Off;
                        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    }
                    return tr;
                }
                void Finish(Transform tr)
                {
                    string path = Root + tr.name + ".prefab";
                    if (requested.HasValue)
                    {
                        using (var batch = new GeneratedAssetBatch("VfxForge-NockArray"))
                        {
                            batch.Prefab(tr.gameObject,Root);
                            batch.Commit();
                        }
                        Object.DestroyImmediate(tr.gameObject);
                        return;
                    }
                    Prior<GameObject>(path);
                    var prefab = PrefabUtility.SaveAsPrefabAsset(tr.gameObject, path);
                    if (!prefab) throw new InvalidOperationException("Save failed at " + path);
                    AssetDatabase.SetLabels(prefab, new[] { Label });
                    Object.DestroyImmediate(tr.gameObject);
                }
                foreach (PinionMotion.Action action in Enum.GetValues(typeof(PinionMotion.Action)))
                {
                    if (requested.HasValue && action!=PinionMotion.Action.Nock) continue;
                    var layout=requested ?? new NockLayout(9);
                    var root=Make(action.ToString()+(requested.HasValue ? layout.Wings.Count.ToString() : ""));
                    var pose=root.gameObject.AddComponent<PinionMotion>();
                    pose.action=action;
                    var list=new List<MeshRenderer>();
                    void Parts(string name,Mesh mesh,int count=1)
                    {
                        for(int i=0;i<count;i++)
                            list.Add(Make(name+" "+i,root,mesh,material).GetComponent<MeshRenderer>());
                    }
                    switch(action)
                    {
                        case PinionMotion.Action.Nock:
                            Parts("String",rod,2);
                            Parts("Wing",vane,layout.Wings.Total);
                            Parts("Nocked shaft",rod,2);
                            Parts("Arrowhead",barb);
                            Parts("Wing roots",vane,2);
                            break;
                        case PinionMotion.Action.Bolt:
                        case PinionMotion.Action.Quill:
                            Parts("Shaft",rod);
                            Parts("Barb",barb,4);
                            Parts("Fletching",vane,4);
                            Parts("Vortex",twist,2);
                            break;
                        case PinionMotion.Action.Talon:
                            Parts("Pin",rod);
                            Parts("Crest",vane,2);
                            break;
                        default:
                            Parts("Ripple",ring,2);
                            Parts("Rising vanes",vane,10);
                            break;
                    }
                    if (action==PinionMotion.Action.Nock && list.Count!=layout.Total) throw new InvalidOperationException("Bad Nock layout");
                    pose.parts=list.ToArray();
                    pose.Sample(0);
                    pose.Sample(action==PinionMotion.Action.Nock ? .698f : .123f);
                    Finish(root);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
