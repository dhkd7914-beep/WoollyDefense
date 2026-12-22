using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class RazorBuild
    {
        const string Root = "Assets/VfxForge/Art/IlluGen/razor/";
        const string Label = "VfxForge-Razor";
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
            EditorUtility.CopySerialized(asset, old);
            Object.DestroyImmediate(asset);
            EditorUtility.SetDirty(old);
            return old;
        }

        // Read the exported OBJ source in its original axes. Unity's ModelImporter
        // may mirror or rescale these and discard CPU vertex access after import.
        static Mesh Source(string part)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var uv = new List<Vector2>();
            float Number(string s) => float.Parse(s, CultureInfo.InvariantCulture);
            foreach (string row in File.ReadLines(Root + "Razor" + part + ".obj"))
            {
                if (!row.StartsWith("v ") && !row.StartsWith("f ")) continue;
                var c = row.Split(new []{' '}, StringSplitOptions.RemoveEmptyEntries);
                if (c[0] == "f")
                {
                    if (c.Length != 4) throw new FormatException("Triangulate Razor" + part);
                    for (int j = 1; j < 4; ++j) indices.Add(int.Parse(c[j].Split('/')[0]) - 1);
                    continue;
                }
                var p = new Vector3(Number(c[1]), Number(c[2]), Number(c[3]));
                // IlluGen bends the longitudinal axis through 86 (or 78) degrees.
                // Rotate into the chord frame without flattening the bowed section.
                Vector2 st;
                if (part == "Ray")
                {
                    st = new Vector2(.5f + p.y/100, Mathf.Clamp01(.5f + p.x/4.2f));
                    p = new Vector3(p.y, p.x, p.z) * .01f;
                }
                else
                {
                    bool broad = part == "Wake", ridge = part == "Ridge";
                    float radians = (broad ? 78 : 86) * Mathf.Deg2Rad;
                    float radius = 100 / radians;
                    float chord = 2 * radius * Mathf.Sin(radians/2);
                    float a = Mathf.Atan2(p.y+50, radius-p.x);
                    float u = Mathf.Clamp01(a/radians);
                    float taper = 1 - (broad ? .96f : .98f) * Mathf.Abs(2*u-1);
                    float outer = broad ? 13 : 8.4f;
                    float radial = new Vector2(p.y+50, radius-p.x).magnitude - radius;
                    float side = .5f + .5f * radial / Mathf.Max(.01f, (ridge ? 1.28f : outer)*taper);
                    st = new Vector2(u, Mathf.Clamp01(side));
                    if (ridge) radial += (outer - 1.28f)*taper;
                    float theta = a - radians*.5f;
                    float x = (radius+radial) * Mathf.Sin(theta);
                    float z = (radius+radial) * Mathf.Cos(theta) - radius - outer;
                    p = new Vector3(x, p.z * (ridge ? .84f : broad ? .162f : .115f), z) / chord;
                }
                vertices.Add(p);
                uv.Add(st);
            }
            if (vertices.Count < 3 || indices.Count < 3) throw new FormatException("Empty IlluGen " + part);
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        [MenuItem("Tools/VfxForge/Build Razor")]
        public static void Build()
        {
            var shader = Shader.Find("VfxForge/Razor");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Razor shader");
            Texture2D Sheet(string part) => AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "Razor" + part + ".png")
                ?? throw new FileNotFoundException("IlluGen " + part);
            var hamon = Sheet("Hamon");
            var silk = Sheet("Silk");
            var grain = Sheet("Temper");
            Material Mat(string title, int style, int queue)
            {
                var m = new Material(shader);
                m.SetFloat("_Style", style);
                m.SetTexture("_Hamon", hamon);
                m.SetTexture("_Silk", silk);
                m.SetTexture("_Temper", grain);
                m.renderQueue = 3000 + queue;
                return Save(m, Root + title + ".mat");
            }
            var shell = Mat("Jade", 0, 13);
            var glint = Mat("Silver", 1, 14);
            var veil = Mat("Veil", 2, 11);
            var pale = Mat("Glaze", 3, 12);
            var ray = Mat("RayCore", 4, 16);
            var bloom = Mat("RayMist", 5, 15);
            var pool = Mat("Reflected", 6, 9);
            Mesh Part(string part) => Save(Source(part), Root + part + ".asset");
            var moon = Part("Moon");
            var ridge = Part("Ridge");
            var broad = Part("Wake");
            var spike = Part("Ray");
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
                    Prior<GameObject>(path);
                    var prefab = PrefabUtility.SaveAsPrefabAsset(tr.gameObject, path);
                    if (!prefab) throw new InvalidOperationException("Save failed at " + path);
                    AssetDatabase.SetLabels(prefab, new[] { Label });
                    Object.DestroyImmediate(tr.gameObject);
                }
                foreach (RazorMotion.Part g in Enum.GetValues(typeof(RazorMotion.Part)))
                {
                    var root = Make("Razor" + g);
                    var rig = root.gameObject.AddComponent<RazorMotion>();
                    rig.part = g;
                    MeshRenderer Slice(string label, Mesh mesh, Material mat) =>
                        Make(label, root, mesh, mat).GetComponent<MeshRenderer>();
                    if (g == RazorMotion.Part.Wave)
                    {
                        rig.body = Slice("Tempered bevel", moon, shell);
                        rig.edge = Slice("Edge", ridge, glint);
                        rig.wake = Slice("Slipstream", broad, veil);
                        rig.echo = Slice("Inner edge", ridge, pale);
                        rig.reflection = Slice("Glancing reflection", broad, pool);
                    }
                    else if (g == RazorMotion.Part.Draw)
                    {
                        rig.edge = Slice("Reflection rim", ridge, pale);
                        rig.body = Slice("Moonlit floor", broad, pool);
                    }
                    else
                    {
                        rig.body = Slice("Refraction", spike, bloom);
                        rig.edge = Slice("Sever", spike, ray);
                        if (g != RazorMotion.Part.Bamboo) rig.echo = Slice("Facing", spike, glint);
                    }
                    rig.Sample(g == RazorMotion.Part.Wave ? .42f : g == RazorMotion.Part.Draw ? .78f : .036f);
                    Finish(root);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
