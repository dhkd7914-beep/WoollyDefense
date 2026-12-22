using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// 소금 대성당. 명시적으로 구울 때만 동작한다. 수면은 PreviewStage의 y=0 평면을 그대로 쓴다.
    public static class LeviathanStage
    {
        const string Root = "Assets/VfxForge/Stages/Leviathan";
        const string Art = "Assets/VfxForge/Art/IlluGen/leviathan/";
        const string Label = "VfxForge-LeviathanStage";
        const float Radius = 23;
        const int Bays = 8;

        static Color C(int rgb) => (Color)new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        static T Prior<T>(string file) where T : Object
        {
            var path = Root + "/" + file;
            var obj = AssetDatabase.LoadMainAssetAtPath(path);
            if (!obj && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return null;
            if (obj is T old && Array.IndexOf(AssetDatabase.GetLabels(obj), Label) >= 0) return old;
            throw new InvalidOperationException($"다른 작업의 파일은 덮어쓸 수 없습니다. {path}");
        }

        // 이전에 만든 참조를 유지한다. 이 빌더가 관리하는 에셋에만 덮어쓴다.
        static T Store<T>(T obj, string file) where T : Object
        {
            obj.name = System.IO.Path.GetFileNameWithoutExtension(file);
            var old = Prior<T>(file);
            if (!old)
            {
                AssetDatabase.CreateAsset(obj, Root + "/" + file);
                AssetDatabase.SetLabels(obj, new[] { Label });
                return obj;
            }
            EditorUtility.CopySerialized(obj, old);
            Object.DestroyImmediate(obj);
            EditorUtility.SetDirty(old);
            return old;
        }

        [MenuItem("Tools/VfxForge/Build Leviathan Stage")]
        public static void Build()
        {
            var shader = Shader.Find("VfxForge/LeviathanStage");
            if (!shader || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("VfxForge/LeviathanStage 셰이더를 컴파일할 수 없습니다.");
            TextureCache.EnsureFolder(Root);
            Prior<GameObject>("Backdrop.prefab");
            var salt = AssetDatabase.LoadAssetAtPath<Texture2D>(Art + "SaltFlow.png");
            var sea = AssetDatabase.LoadAssetAtPath<Texture2D>(Art + "SeaCaustic.png");
            if (!salt || !sea) Debug.LogWarning($"LeviathanStage · {Art}에서 SaltFlow.png 또는 SeaCaustic.png가 빠져 대체 수면으로 굽습니다.");

            Material Surface(string file, string variant, int body = 0xffffff, int trim = 0xffffff)
            {
                var material = new Material(shader);
                if (variant != "") material.EnableKeyword(variant);
                material.SetColor("_BaseColor", C(body));
                material.SetColor("_Trim", C(trim));
                material.SetFloat("_Cull", variant == "_ARMOR" ? 2 : 0);
                material.SetFloat("_Bays", Bays);
                material.SetFloat("_Radius", Radius);
                material.SetFloat("_Coral", file == "Foe" ? 1 : 0);
                if (salt) material.SetTexture("_SaltFlow", salt);
                if (sea) material.SetTexture("_SeaCaustic", sea);
                return Store(material, file + ".mat");
            }
            Surface("Hero", "_ARMOR", 0xc5ccd0, 0xe1aa55);
            Surface("Foe", "_ARMOR", 0xe42540, 0xff6442);
            Surface("Floor", "", 0x0b2240, 0xc1b28f);
            var masonry = Surface("Arcade", "_ARCADE");
            var heavens = Surface("Moon", "_HEAVENS");
            var arcade = Store(new Carving().Cathedral(), "Cathedral.asset");
            var sky = Store(new Carving().Sky(), "Sky.asset");

            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("Backdrop");
                SceneManager.MoveGameObjectToScene(root, scene);
                GameObject Child(string name)
                {
                    var go = new GameObject(name);
                    SceneManager.MoveGameObjectToScene(go, scene);
                    go.transform.SetParent(root.transform, false);
                    return go;
                }
                void SetPiece(string name, Mesh m, Material mat)
                {
                    var go = Child(name);
                    go.AddComponent<MeshFilter>().sharedMesh = m;
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = mat;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    renderer.lightProbeUsage = LightProbeUsage.Off;
                    renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                }
                void Directional(string name, int rgb, float intensity, float pitch, float yaw, bool key)
                {
                    var l = Child(name).AddComponent<Light>();
                    l.transform.localRotation = Quaternion.Euler(pitch, yaw, 0);
                    l.type = LightType.Directional;
                    l.intensity = intensity;
                    l.color = C(rgb);
                    l.shadows = key ? LightShadows.Soft : LightShadows.None;
                    l.shadowStrength = .85f;
                    l.shadowBias = .04f;
                    l.shadowNormalBias = .26f;
                }
                SetPiece("Salt vaults", arcade, masonry);
                SetPiece("Moonlit horizon", sky, heavens);
                Directional("Lunar key", 0xe2efff, 1.16f, 52, 129, true);
                Directional("Water bounce", 0x86c4e0, .63f, 12, -62, false);
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, Root + "/Backdrop.prefab");
                if (!prefab) throw new InvalidOperationException("소금 대성당 프리팹을 저장할 수 없습니다.");
                AssetDatabase.SetLabels(prefab, new[] { Label });
                AssetDatabase.SaveAssets();
                Debug.Log($"LeviathanStage · {arcade.GetIndexCount(0) / 3} triangles · SaltFlow={salt} SeaCaustic={sea} · {Root}");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        sealed class Carving
        {
            const float Tau = 2 * Mathf.PI;
            static readonly Vector3 Y = Vector3.up;
            static Vector3 Ray(float t) => new Vector3(Mathf.Sin(t), 0, Mathf.Cos(t));
            readonly List<Vector3> positions = new List<Vector3>();
            readonly List<Color> colors = new List<Color>();
            readonly List<int> indices = new List<int>();
            const int Abyss = 0x152b48, Slate = 0x294365, Salt = 0x647e90, Ivory = 0xb7b09a, Gilt = 0xb28e5d, Foam = 0x71bcbf;
            void Add(Vector3 p, Color tint)
            {
                positions.Add(p);
                colors.Add(tint.linear);
            }
            void Quad(int a, int b, int c, int d)
            {
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(c); indices.Add(d); indices.Add(a);
            }
            Mesh Finish()
            {
                var m = new Mesh();
                if (positions.Count > 65535) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(positions);
                m.SetColors(colors);
                m.SetTriangles(indices, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                return m;
            }

            // Swept, closed cross-sections. Tangents and normals are shared across successive rings.
            void Sweep(int steps, int sides, int tint, Func<int, float, Vector3> section)
            {
                int start = positions.Count;
                Color shade = C(tint);
                for (int i = 0; i <= steps; i++)
                {
                    int row = start + i * sides;
                    for (int j = 0; j < sides; j++)
                    {
                        Add(section(i, j * Tau / sides), shade);
                        if (i == 0) continue;
                        int a = row + j, b = row + (j + 1) % sides;
                        Quad(a - sides, b - sides, b, a);
                    }
                }
            }

            // A succession of bevels rather than intersecting cylinders.
            void Lathe(Vector3 p, int sides, int tint, params (float y, float radius)[] profile)
            {
                Sweep(profile.Length - 1, sides, tint, (j, a) => p + Y * profile[j].y + Ray(a) * profile[j].radius);
            }

            void Rib(Vector3 depth, Func<float, Vector3> curve, int steps, float width, float thickness, int tint)
            {
                var center = new Vector3[steps + 1];
                var tangent = new Vector3[steps + 1];
                for (int i = 0; i <= steps; i++) center[i] = curve((float)i / steps);
                for (int i = 0; i <= steps; i++)
                {
                    var d = center[Math.Min(i + 1, steps)] - center[Math.Max(i - 1, 0)];
                    tangent[i] = Vector3.Cross(d.normalized, depth).normalized * width;
                }
                Sweep(steps, 8, tint, (j, a) => center[j] + tangent[j] * Mathf.Sin(a) + depth * (thickness * Mathf.Cos(a)));
            }

            // The hinge rests on the lowest step. Two fluted faces meet in a scalloped ivory lip.
            void Shell(Vector3 p, Vector3 side, Vector3 inward)
            {
                const int Folds = 11, Samples = Folds * 6, Depths = 8;
                Vector3 Fan(float u, float v, float rear)
                {
                    float a = (u - .5f) * 2.38f;
                    float pleat = .5f - .5f * Mathf.Cos(u * Tau * Folds);
                    float reach = (2.92f + .93f * Mathf.Cos(2 * a) + pleat * .20f) * (.075f + v * .925f);
                    float bulge = .74f * Mathf.Sin(v * 2.54f) + .18f * pleat * v - rear;
                    return p + reach * (side * Mathf.Sin(a) + Y * Mathf.Cos(a)) + bulge * inward;
                }
                for (int k = 0; k < 2; k++)
                {
                    int start = positions.Count;
                    for (int d = 0; d <= Depths; d++)
                    for (int j = 0; j <= Samples; j++)
                    {
                        float u = (float)j / Samples, v = (float)d / Depths;
                        float flute = .5f - .5f * Mathf.Cos(u * Tau * Folds);
                        Add(Fan(u, v, k * .17f), Color.Lerp(C(Slate), C(Ivory), (.2f + .8f * flute) * (.39f + .61f * v)));
                        int i = start + d * (Samples + 1) + j;
                        if (j > 0 && d > 0) Quad(i - Samples - 2, i - Samples - 1, i, i - 1);
                    }
                }
                Rib(inward, t => Fan(t, 1, .085f), Samples, .055f, .14f, Ivory);
                for (int j = 0; j <= Folds; j++)
                    Rib(inward, t => Fan((float)j / Folds, t, -.014f), Depths, .033f, .035f, Gilt);
                var hinge = p + inward * .37f;
                Lathe(hinge, 12, Gilt, (-.14f, .05f), (.15f, .46f), (.3f, .52f), (.38f, .47f), (.41f, .02f));
                Lathe(hinge, 12, Foam, (.35f, .31f), (.52f, .37f), (.7f, .3f), (.83f, .19f), (.88f, .01f));
            }

            void Pier(float azimuth)
            {
                var outwards = Ray(azimuth);
                var side = Ray(azimuth + Tau * .25f);
                var p = outwards * Radius;
                Lathe(p, 24, Slate, (-.32f, 3.1f), (.10f, 3.1f), (.17f, 2.99f), (.18f, 2.74f),
                    (.36f, 2.72f), (.40f, 2.61f), (.41f, 2.39f), (.63f, 2.33f), (.71f, 2.20f), (.72f, .42f));
                Lathe(p, 24, Gilt, (.15f, 3.06f), (.18f, 3.0f), (.195f, 2.86f));
                Lathe(p, 20, Abyss, (.55f, 1.74f), (.90f, 1.74f), (1.19f, 1.48f), (4.6f, 1.34f),
                    (5.14f, 1.89f), (5.4f, 1.91f), (5.8f, 1.5f), (11.5f, .9f), (14.6f, .2f));
                Lathe(p, 20, Ivory, (4.89f, 1.65f), (5.11f, 1.93f), (5.20f, 1.95f));
                Lathe(p, 20, Gilt, (5.33f, 1.93f), (5.39f, 1.96f), (5.44f, 1.92f));
                for (int i = 0; i < 10; i++)
                {
                    var foot = p + Ray(azimuth + Tau * i / 10) * 1.34f;
                    Lathe(foot, 8, Salt, (.7f, .42f), (1.08f, .38f), (1.39f, .28f), (4.57f, .22f), (5.12f, .51f));
                }
                // Graduated tide gauges on both sides of the shell.
                for (int s = -1; s <= 1; s += 2)
                {
                    var gauge = p + side * (1.99f * s) - outwards * .92f;
                    Lathe(gauge, 10, Slate, (.56f, .38f), (.9f, .3f), (3.86f, .19f), (4.02f, .27f), (4.6f, .02f));
                    for (int tick = 0; tick < 10; tick++)
                    {
                        float r = .312f - tick * .011f, y = .99f + tick * .304f;
                        bool full = tick % 3 == 0;
                        Lathe(gauge, 10, full ? Foam : Gilt, (y, r), (y + .024f, r + (full ? .088f : .025f)), (y + .068f, r));
                    }
                }
                Shell(p - outwards * 1.85f + Y * .65f, side, -outwards);
                // The high roof springs from the pillars and stops at an open oculus.
                for (int j = -1; j <= 1; j++)
                {
                    var axis = Ray(azimuth + j * .042f);
                    Rib(Ray(azimuth + j * .042f + Tau * .25f), t =>
                        axis * (Radius - 17.25f * (1 - Mathf.Cos(t * Tau * .25f))) + Y * (5.36f + 20 * Mathf.Sin(t * Tau * .25f)),
                        24, j == 0 ? .7f : .21f, j == 0 ? .85f : .21f, j == 0 ? Slate : Salt);
                }
            }

            void Arch(float center, bool distant)
            {
                float span = Tau / (distant ? 2 * Bays : Bays);
                float radius = distant ? 35 : Radius;
                var outward = Ray(center);
                var side = Ray(center + Tau * .25f);
                float half = radius * Mathf.Sin(span * .5f), spring = distant ? 1.24f : 5.36f;
                var o = outward * (radius * Mathf.Cos(span * .5f)) + Y * spring;
                if (distant)
                    Lathe(o - side * half - Y * spring, 12, Abyss, (-.2f, 1.67f), (.51f, 1.43f), (.69f, .98f), (1.28f, .96f));
                for (int s = -1; s <= 1; s += 2)
                {
                    // Each half follows an ogive. The transverse mouldings stand proud of the portal face.
                    void Archlet(float inset, float forward, float width, float thickness, int color)
                    {
                        Rib(outward, t => o + side * (s * (half - inset) * (1 - t * t)) +
                            Y * (t * (distant ? 7.6f : 10.4f) * (1.32f - .32f * t) - inset) - forward * outward,
                            18, width, thickness, color);
                    }
                    Archlet(0, 0, distant ? .8f : 1.33f, 1.42f, distant ? Abyss : Slate);
                    Archlet(.69f, 1, .22f, .34f, distant ? Slate : Salt);
                    if (distant) continue;
                    Archlet(1.12f, .56f, .29f, .39f, Ivory);
                    Archlet(1.23f, .92f, .056f, .067f, Gilt);
                    Archlet(-.37f, 1.35f, .17f, .24f, Salt);
                    Archlet(.81f, -1.07f, .32f, .41f, Salt);
                }
            }

            public Mesh Cathedral()
            {
                for (int i = 0; i < Bays; i++)
                {
                    Pier((i + .5f) * Tau / Bays);
                    Arch(i * Tau / Bays, false);
                    Arch(i * Tau / Bays, true);
                    Arch((i + .5f) * Tau / Bays, true);
                }
                Lathe(Vector3.zero, 64, Slate, (24.54f, 5.75f), (24.91f, 5.16f), (25.84f, 5.16f), (26.1f, 5.95f));
                Lathe(Vector3.zero, 64, Ivory, (24.77f, 5.36f), (24.98f, 5.07f), (25.12f, 5.12f));
                return Finish();
            }

            public Mesh Sky()
            {
                // The floor ends at 40 m. The sky shader continues the distant water below the horizon.
                int start = positions.Count;
                for (int j = 0; j < 4; j++)
                {
                    var p = 175 * Ray(j * Tau * .25f);
                    Add(p - Y * 155, Color.white);
                    Add(p + Y * 155, Color.white);
                    int a = start + 2 * j, b = start + 2 * ((j + 1) % 4);
                    Quad(a, a + 1, b + 1, b);
                }
                Quad(start, start + 2, start + 4, start + 6);
                Quad(start + 1, start + 3, start + 5, start + 7);
                return Finish();
            }
        }
    }
}
