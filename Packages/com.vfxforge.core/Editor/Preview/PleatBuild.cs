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
    public static class PleatBuild
    {
        const string Root = "Assets/VfxForge/Art/IlluGen/pleat/";
        const string Label = "VfxForge-Pleat";
        const int Count = PleatMotion.Leaves;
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
            foreach (string row in File.ReadLines(Root + "Pleat" + part + ".obj"))
            {
                if (!row.StartsWith("v ") && !row.StartsWith("f ")) continue;
                var c = row.Split(new []{' '}, StringSplitOptions.RemoveEmptyEntries);
                if (c[0] == "f")
                {
                    if (c.Length != 4) throw new FormatException("Triangulate Pleat" + part);
                    for (int j = 1; j < 4; ++j) indices.Add(int.Parse(c[j].Split('/')[0]) - 1);
                    continue;
                }
                var p = new Vector3(Number(c[1]), Number(c[2]), Number(c[3]));
                Vector2 st;
                if (part == "Paper")
                {
                    float radial = .5f - p.z * .01f;
                    float y = Mathf.Lerp(1 / 1.93f, 1, radial);
                    float x = p.x / 14.475f;
                    st = new Vector2(.5f + .5f * x / y, radial);
                    p = new Vector3(x * Mathf.Sin(.5f * PleatMotion.MaxSpread / Count * Mathf.Deg2Rad), y, 0);
                }
                else if (part == "Guard" || part == "Rib")
                {
                    p = Vector3.Scale(p, part == "Guard" ? new Vector3(.01f, .01f, .01f) :
                        new Vector3(.006f, .01f, .006f)) + Vector3.up * .5f;
                    st = new Vector2(p.x * 18 + .5f, p.y);
                }
                else
                {
                    p /= part == "Pin" ? 96 : 84;
                    st = new Vector2(p.x + .5f, p.z + .5f);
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

        [MenuItem("Tools/VfxForge/Build Pleat")]
        public static void Build()
        {
            var shader = Shader.Find("VfxForge/Pleat");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Pleat shader");
            Texture2D Sheet(string part) => AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "Pleat" + part + ".png")
                ?? throw new FileNotFoundException("IlluGen " + part);
            var washi = Sheet("Washi");
            var mist = Sheet("Kasumi");
            var foil = Sheet("Foil");
            Material Mat(string title, int style)
            {
                var m = new Material(shader);
                m.SetFloat("_Style", style);
                m.SetTexture("_Washi", washi);
                m.SetTexture("_Kasumi", mist);
                m.SetTexture("_Foil", foil);
                return Save(m, Root + title + ".mat");
            }
            var red = Mat("Vermilion", 0);
            var moon = Mat("Moon", 1);
            var wood = Mat("Lacquer", 2);
            var brass = Mat("Brass", 3);
            var cut = Mat("Cut", 4);
            var sumi = Mat("Sumi", 5);
            Mat("Floor", 6);
            var mural = Mat("Mural", 7);
            Mat("Hero", 8);
            Mat("Foe", 9);
            var paper = Source("Paper");
            var parts = new Mesh[Count];
            for (int i = 0; i < Count; ++i)
            {
                var panel = Object.Instantiate(paper);
                var uv = panel.uv;
                for (int j = 0; j < uv.Length; ++j) uv[j].x = (i + uv[j].x) / Count;
                panel.uv = uv;
                parts[i] = Save(panel, Root + $"Leaf{i:D2}.asset");
            }
            Object.DestroyImmediate(paper);
            Mesh Part(string part) => Save(Source(part), Root + part + ".asset");
            var bone = Part("Rib");
            var edge = Part("Guard");
            var pin = Part("Pin");
            var ring = Part("Knuckle");
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                Transform Make(string name, Transform parent = null, Mesh mesh = null, Material mat = null, bool cast = true)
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
                        r.shadowCastingMode = cast ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off;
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
                var backdrop = Make("Backdrop");
                var wall = Make("Byobu", backdrop, pin, mural, false);
                wall.localPosition = Vector3.up * 8;
                wall.localScale = new Vector3(32, 90, 32);
                var key = Make("Shoji", backdrop);
                key.localRotation = Quaternion.Euler(49, 132, 0);
                var sun = key.gameObject.AddComponent<Light>();
                sun.type = LightType.Directional;
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = .76f;
                sun.shadowNormalBias = .27f;
                sun.shadowBias = .06f;
                sun.intensity = 1.1f;
                Finish(backdrop);

                foreach (PleatMotion.Gesture g in Enum.GetValues(typeof(PleatMotion.Gesture)))
                {
                    var root = Make("Pleat" + g);
                    var rig = root.gameObject.AddComponent<PleatMotion>();
                    rig.gesture = g;
                    if (g == PleatMotion.Gesture.Vermilion || g == PleatMotion.Gesture.Moon)
                    {
                        var leaf = g == PleatMotion.Gesture.Moon ? moon : red;
                        rig.hinge = Make("Kaname", root);
                        rig.leaves = new Transform[Count];
                        rig.ribs = new Transform[Count + 1];
                        for (int i = 0; i <= Count; ++i)
                        {
                            bool guard = i == 0 || i == Count;
                            rig.ribs[i] = Make($"Rib {i:D2}", rig.hinge, guard ? edge : bone, wood);
                            if (i != Count) rig.leaves[i] = Make($"Leaf {i:D2}", rig.hinge, parts[i], leaf);
                        }
                        void Rivet(string name, Mesh form, Material mat, float size, float depth)
                        {
                            var tr = Make(name, rig.hinge, form, mat);
                            tr.localRotation = Quaternion.Euler(90, 0, 0);
                            tr.localPosition = Vector3.forward * depth;
                            tr.localScale = Vector3.one * size;
                        }
                        Rivet("Pivot", pin, wood, .144f, 0);
                        Rivet("Axle", pin, brass, .076f, -.017f);
                        Rivet("Lock", ring, brass, .107f, -.017f);
                        Rivet("Countersink", ring, brass, .112f, .017f);
                        Rivet("Seal", pin, cut, .052f, -.024f);
                    }
                    else
                    {
                        bool ink = g == PleatMotion.Gesture.Imprint;
                        rig.brush = Make("Stroke", root, edge, ink ? sumi : cut, false);
                        rig.gilt = Make("Edge", root, edge, ink ? cut : brass, false);
                    }
                    rig.Sample(.32f);
                    Finish(root);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
