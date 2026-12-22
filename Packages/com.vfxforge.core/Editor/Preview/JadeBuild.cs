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
    public static class JadeBuild
    {
        const string Root = "Assets/VfxForge/Art/IlluGen/duel/";
        const string SourceRoot = "Assets/VfxForge/Art/IlluGen/razor/";
        const string Label = "VfxForge-DuelJade";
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
            bool duel = part == "Guard" || part == "Crest" || part == "Reed";
            string source = (duel ? Root + "Jade" : SourceRoot + "Razor") + part + ".obj";
            foreach (string row in File.ReadLines(source))
            {
                if (!row.StartsWith("v ") && !row.StartsWith("f ")) continue;
                var c = row.Split(new []{' '}, StringSplitOptions.RemoveEmptyEntries);
                if (c[0] == "f")
                {
                    if (c.Length != 4) throw new FormatException("Triangulate " + source);
                    for (int j = 1; j < 4; ++j) indices.Add(int.Parse(c[j].Split('/')[0]) - 1);
                    continue;
                }
                var p = new Vector3(Number(c[1]), Number(c[2]), Number(c[3]));
                // IlluGen bends the longitudinal axis into traced arcs.
                // Rotate into the chord frame without flattening the bowed section.
                Vector2 st;
                if (part == "Reed")
                {
                    st = new Vector2(.5f + p.y/100, Mathf.Clamp01(.5f+p.x/5.34f));
                    p = new Vector3(p.y, p.x, p.z) * .01f;
                }
                else if (part == "Guard")
                {
                    st = new Vector2(.5f+p.x/90,.5f+p.z/90);
                    p = new Vector3(p.x, p.z, p.y) / 90;
                }
                else
                {
                    bool broad = part == "Wake", ridge = part == "Ridge", crest = part == "Crest";
                    float radians = (broad ? 78 : crest ? 89 : 86) * Mathf.Deg2Rad;
                    float radius = 100 / radians;
                    float chord = 2 * radius * Mathf.Sin(radians/2);
                    float a = Mathf.Atan2(p.y+50, radius-p.x);
                    float u = Mathf.Clamp01(a/radians);
                    float end = crest ? (u < .5f ? .012f : .032f) : broad ? .04f : .02f;
                    float taper = 1 - (1-end)*Mathf.Abs(2*u-1);
                    float outer = broad ? 13 : crest ? 8.55f : 8.4f;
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

        [MenuItem("Tools/VfxForge/Build Jade")]
        public static void Build()
        {
            var shader = Shader.Find("VfxForge/Jade");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Jade shader");
            Texture2D Sheet(string part) => AssetDatabase.LoadAssetAtPath<Texture2D>(part == "Fold" ? Root + "JadeFold.png" : SourceRoot + "Razor" + part + ".png")
                ?? throw new FileNotFoundException("IlluGen " + part);
            var hamon = Sheet("Hamon");
            var silk = Sheet("Silk");
            var fold = Sheet("Fold");
            Material Mat(string name, int style, int layer, float copper = 0)
            {
                var m = new Material(shader);
                m.SetFloat("_Style", style);
                m.SetFloat("_Copper", copper);
                m.SetTexture("_Hamon", hamon);
                m.SetTexture("_Silk", silk);
                m.SetTexture("_Fold", fold);
                m.renderQueue = 3000 + layer;
                return Save(m, Root + "Jade" + name + ".mat");
            }
            var silver = Mat("Silver", 1, 18);
            var edge = Mat("Edge", 0, 17);
            var slip = Mat("Slip", 2, 15);
            var jade = Mat("Bow", 3, 16);
            var ember = Mat("Ember", 3, 16, 1);
            var ray = Mat("Point", 4, 19);
            var soft = Mat("Fillet", 5, 15);
            var gold = Mat("Clash", 4, 20, .56f);
            var arc = Mat("Corona", 6, 16);
            var bronze = Mat("Lock", 6, 16, .56f);
            Mesh Part(string part) => Save(Source(part), Root + "Jade" + part + ".asset");
            var moon = Part("Moon");
            var ridge = Part("Ridge");
            var broad = Part("Wake");
            var crest = Part("Crest");
            var reed = Part("Reed");
            var guard = Part("Guard");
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
                foreach (JadeMotion.Gesture g in Enum.GetValues(typeof(JadeMotion.Gesture)))
                {
                    var root = Make(g.ToString());
                    var rig = root.gameObject.AddComponent<JadeMotion>();
                    rig.gesture = g;
                    MeshRenderer Slice(string label, Mesh mesh, Material mat) =>
                        Make(label, root, mesh, mat).GetComponent<MeshRenderer>();
                    switch (g)
                    {
                        case JadeMotion.Gesture.JadeMoon:
                            rig.bevel = Slice("Moon", moon, edge);
                            rig.edge = Slice("Silver", ridge, silver);
                            rig.wake = Slice("Slipstream", broad, slip);
                            rig.counter = Slice("Inner temper", crest, jade);
                            break;
                        case JadeMotion.Gesture.JadeRise:
                            rig.bevel = Slice("Climbing edge", crest, jade);
                            rig.edge = Slice("Leading line", ridge, silver);
                            rig.wake = Slice("Turn", broad, slip);
                            rig.glint = Slice("Heel", reed, ray);
                            break;
                        case JadeMotion.Gesture.JadeThrust:
                            rig.bevel = Slice("Shaft", reed, soft);
                            rig.edge = Slice("Point", reed, ray);
                            rig.glint = Slice("Contact", reed, ray);
                            rig.rim = Slice("Pressure", guard, arc);
                            break;
                        case JadeMotion.Gesture.Parry:
                            rig.bevel = Slice("Jade", crest, jade);
                            rig.counter = Slice("Vermilion", crest, ember);
                            rig.edge = Slice("Clash", reed, gold);
                            rig.glint = Slice("Return", reed, gold);
                            rig.rim = Slice("Lock", guard, bronze);
                            break;
                        default:
                            rig.bevel = Slice("Cheek", crest, jade);
                            rig.edge = Slice("Shear", reed, ray);
                            rig.glint = Slice("Contact", reed, ray);
                            break;
                    }
                    rig.Sample(g == JadeMotion.Gesture.JadeMoon || g == JadeMotion.Gesture.JadeRise ? .153f : .04f);
                    Finish(root);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
