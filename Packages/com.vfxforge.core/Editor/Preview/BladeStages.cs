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
    /// Two sword stages. Only the explicit build command touches the project's Assets folder.
    public static class BladeStages
    {
        const string Label = "VfxForge-BladeStages";
        const string Root = "Assets/VfxForge/Stages/";
        static Color C(int rgb) => (Color)new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        [MenuItem("Tools/VfxForge/Build Blade Stages")]
        public static void Build()
        {
            var shader = Shader.Find("VfxForge/BladeStages");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("VfxForge/BladeStages");
            var grain = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/leviathan/SaltFlow.png");
            Bake("Sunder", false, shader, grain);
            Bake("Razor", true, shader, grain);
            AssetDatabase.SaveAssets();
        }

        static T Existing<T>(string path) where T : Object
        {
            var obj = AssetDatabase.LoadMainAssetAtPath(path);
            if (!obj && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return null;
            if (obj is T previous && Array.IndexOf(AssetDatabase.GetLabels(obj), Label) >= 0) return previous;
            throw new InvalidOperationException("다른 작업의 에셋을 덮어쓸 수 없습니다. " + path);
        }

        static T Save<T>(T obj, string path) where T : Object
        {
            obj.name = System.IO.Path.GetFileNameWithoutExtension(path);
            var previous = Existing<T>(path);
            if (!previous)
            {
                AssetDatabase.CreateAsset(obj, path);
                AssetDatabase.SetLabels(obj, new[] {Label});
                return obj;
            }
            EditorUtility.CopySerialized(obj, previous);
            Object.DestroyImmediate(obj);
            EditorUtility.SetDirty(previous);
            return previous;
        }

        static void Bake(string key, bool night, Shader shader, Texture2D grain)
        {
            var dir = Root + key + "/";
            TextureCache.EnsureFolder(Root + key);
            Existing<GameObject>(dir + "Backdrop.prefab");
            Material Paint(string file, string keyword, int primary = 0xffffff, int inlay = 0xffffff)
            {
                var m = new Material(shader);
                if (!string.IsNullOrEmpty(keyword)) m.EnableKeyword(keyword);
                m.SetColor("_BaseColor", C(primary));
                m.SetColor("_Trim", C(inlay));
                m.SetFloat("_Night", night ? 1 : 0);
                m.SetFloat("_Enemy", file == "Foe" ? 1 : 0);
                m.SetFloat("_Cull", keyword == "_PLATE" ? 2 : 0);
                if (grain) m.SetTexture("_Grain", grain);
                return Save(m, dir + file + ".mat");
            }
            if (night)
            {
                Paint("Floor", "", 0x182d42, 0x779a9c);
                Paint("Hero", "_PLATE", 0x289b9b, 0xd6f2e9);
                Paint("Foe", "_PLATE", 0xc83659, 0xff9876);
                Paint("Blade", "_STEEL", 0x89c5cb, 0xdbfff8);
            }
            else
            {
                Paint("Floor", "", 0x39333e, 0xae7454);
                Paint("Hero", "_PLATE", 0xc44b2e, 0xffbd66);
                Paint("Foe", "_PLATE", 0x347baa, 0x94d9fc);
                Paint("Blade", "_STEEL", 0xb28c71, 0xffdd92);
            }
            var horizon = Paint("Horizon", "_HORIZON");
            var stone = Paint("Land", "_LAND");
            var stalk = night ? Paint("Bamboo", "_BAMBOO") : null;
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
                void Landscape(string name, Mesh mesh, Material mat, bool cast)
                {
                    var asset = Save(mesh, dir + name + ".asset");
                    var go = Child(name);
                    go.AddComponent<MeshFilter>().sharedMesh = asset;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = cast ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    Debug.Log($"BladeStages {key} {name} · {asset.vertexCount} verts · {asset.GetIndexCount(0)/3} tris");
                }
                Landscape("Horizon", new Sculpt().Sky(), horizon, false);
                Landscape("Ridges", new Sculpt().Ridges(night), stone, false);
                Landscape("Land", new Sculpt().Land(night), stone, false);
                if (night) Landscape("Bamboo", new Sculpt().Bamboo(), stalk, true);
                void LightAt(string name, float pitch, float yaw, int rgb, float intensity, bool main)
                {
                    var sun = Child(name).AddComponent<Light>();
                    sun.transform.localRotation = Quaternion.Euler(pitch, yaw, 0);
                    sun.type = LightType.Directional;
                    sun.color = C(rgb);
                    sun.intensity = intensity;
                    sun.shadows = main ? LightShadows.Soft : LightShadows.None;
                    sun.shadowStrength = .94f;
                    sun.shadowBias = .032f;
                    sun.shadowNormalBias = .19f;
                }
                LightAt("Key", night ? 43 : 39, night ? 116 : 132, night ? 0xc1e6ff : 0xffe5c8, 1.15f, true);
                LightAt("Bounce", 18, -67, night ? 0x88d7cf : 0xfa9a6a, .65f, false);
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, dir + "Backdrop.prefab");
                if (!prefab) throw new InvalidOperationException("무대 저장 실패 " + dir);
                AssetDatabase.SetLabels(prefab, new[] {Label});
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        sealed class Sculpt
        {
            const float Tau = Mathf.PI * 2;
            static readonly Vector3 Y = Vector3.up;
            readonly System.Random rng = new System.Random(2117);
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Color32> colors = new List<Color32>();
            readonly List<Vector4> motion = new List<Vector4>();
            readonly List<int> faces = new List<int>();
            Vector4 tag;
            float Range(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            static Vector3 Ray(float azimuth) => new Vector3(Mathf.Sin(azimuth), 0, Mathf.Cos(azimuth));
            static Vector3 Side(Vector3 z) => new Vector3(z.z, 0, -z.x);
            void Add(Vector3 p, Color col)
            {
                points.Add(p);
                colors.Add(col.linear);
                motion.Add(tag);
            }
            void Face(int a, int b, int c, int d)
            {
                faces.Add(a); faces.Add(b); faces.Add(c);
                faces.Add(c); faces.Add(d); faces.Add(a);
            }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color hue)
            {
                int i = points.Count;
                Add(a, hue); Add(b, hue); Add(c, hue); Add(d, hue);
                Face(i, i+1, i+2, i+3);
            }
            Mesh Finish()
            {
                var mesh = new Mesh();
                if (points.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(points);
                mesh.SetColors(colors);
                mesh.SetUVs(0, motion);
                mesh.SetTriangles(faces, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }

            public Mesh Sky()
            {
                for (int i = 0; i < 4; i++)
                {
                    var p = 210 * Ray(i * Tau / 4);
                    Add(p - 173 * Y, Color.white);
                    Add(p + 173 * Y, Color.white);
                    int j = ((i + 1) % 4) * 2;
                    Face(2*i, 2*i+1, j+1, j);
                }
                Face(0,2,4,6); Face(1,3,5,7);
                return Finish();
            }

            // Folded ridgelines at three depths, with a saddle below the sun or moon.
            public Mesh Ridges(bool night)
            {
                const int Steps = 210;
                for (int k = 0; k < 3; k++)
                {
                    float radius = 36 + k*37;
                    var opening = Ray((night ? 282 : 305) * Mathf.Deg2Rad);
                    for (int j = 0; j < Steps; j++)
                    {
                        float angle = j*Tau / Steps;
                        var axis = Ray(angle);
                        float form = .16f + .068f*Mathf.Sin(8*angle+.72f*k) + .048f*Mathf.Cos(17*angle+4*k)
                            + .028f*Mathf.Sin(angle*34+2*k) + Range(-.031f,.031f);
                        float cut = Mathf.SmoothStep(.18f, 1, Mathf.Clamp01((1-Vector3.Dot(axis,opening))*14));
                        float h = radius * (.37f + .36f*k) * form * cut;
                        var p = axis * (radius + Range(-2,2));
                        var shade = C(night ? 0x192f45 : 0x453542) * Range(.87f,1.1f);
                        int i = points.Count;
                        Add(p - Y*10, shade);
                        Add(p - axis*Range(.8f,2.7f) + Y*h*.31f, shade);
                        Add(p + Y*h, shade*1.27f);
                        int n = j+1 == Steps ? i-3*j : i+3;
                        Face(i,n,n+1,i+1);
                        Face(i+1,n+1,n+2,i+2);
                    }
                }
                return Finish();
            }

            // Angular fractured solids. Adjacent stones retain distinct normals and slanted caps.
            void Stone(Vector3 p, float r, float h, Color col, bool broken = true)
            {
                int sides = broken ? rng.Next(5,8) : 6;
                float phase = Range(0,1.04f);
                var drift = Ray(phase*6) * (broken ? .14f*r : 0);
                Vector3 Edge(int i) => Ray(phase + i*Tau/sides);
                Vector3 Top(int i) => p+drift+Y*(h+Vector3.Dot(Edge(i),drift)) + Edge(i)*r*.93f;
                for (int i = 0; i < sides; i++)
                {
                    var a = Top(i); var b = Top(i+1);
                    var u = a + Edge(i)*r*.069f - Y*r*.106f;
                    var v = b + Edge(i+1)*r*.069f - Y*r*.106f;
                    Quad(p+Edge(i)*r, p+Edge(i+1)*r, v, u, col);
                    Quad(u,v,b,a,col*1.39f);
                    int n = points.Count;
                    Add(a,col*1.15f); Add(b,col*1.15f); Add(p+drift+Y*h,col*1.15f);
                    faces.Add(n); faces.Add(n+1); faces.Add(n+2);
                }
            }

            void Block(Vector3 p, Vector3 x, Vector3 z, float h, Color tint, float taper = 1)
            {
                var corners = new[]{-x-z,x-z,x+z,-x+z};
                for (int i = 0; i < 4; i++)
                {
                    var a = corners[i]; var b = corners[(i+1)%4];
                    Quad(p+a,p+b,p+taper*b+Y*h,p+taper*a+Y*h,tint);
                }
                p += Y*h;
                Quad(p+taper*corners[0],p+taper*corners[1],p+taper*corners[2],p+taper*corners[3],tint*1.19f);
            }

            void Ruin(float degrees, float radius, float scale, bool intact)
            {
                var z = Ray(degrees*Mathf.Deg2Rad);
                var x = Side(z);
                var p = z*radius;
                var rock = C(0x493847);
                var copper = C(0x936052);
                for (int k = -1; k <= 1; k += 2)
                {
                    var o = p + x*(k*2.38f*scale);
                    void Course(float h, float w, float y, Color c, float taper = 1)
                    {
                        Block(o+Y*(y*scale),x*(w*scale),z*(w*scale),h*scale,c,taper);
                    }
                    Course(.83f,.92f,-.10f,rock, .86f);
                    Course(.31f,.76f,.73f,copper,.94f);
                    int count = intact || k < 0 ? 5 : 2;
                    for (int i = 0; i < count; i++)
                    {
                        float w = .59f-.032f*i;
                        Course(1.02f,w,1.04f+i,rock*Range(.9f,1.23f),.935f);
                        Course(.053f,w*1.034f,1.08f+i,copper*.77f);
                    }
                    float top = 1.04f+count;
                    Course(.39f,.49f,top,rock,1.46f);
                    Course(.13f,.8f,top+.39f,copper);
                    for (int j = 0; j < 7; j++)
                        Stone(o+Ray(j*Tau/7)*Range(.76f,1.7f)*scale-Y*.19f, Range(.19f,.49f)*scale, Range(.32f,.86f)*scale, rock);
                }
                if (!intact) return;
                Block(p+Y*6.56f*scale, x*(3.68f*scale), z*(.62f*scale), .63f*scale,rock,1.05f);
                Block(p+Y*7.19f*scale, x*(4.03f*scale), z*(.78f*scale), .17f*scale,copper);
            }

            void Basalt()
            {
                for (int k=0; k<36; k++)
                {
                    float a = k*Tau/36;
                    float height = .85f + 4.3f*Mathf.Pow(.5f+.5f*Mathf.Sin(7*a-.5f), 2);
                    if (Vector3.Dot(Ray(a),Ray(-.96f))>.915f) height *= .32f;
                    for (int j=0;j<6;j++)
                    {
                        float h = height*Range(.47f,1.53f);
                        var p = Ray(a + j*.028f) * Range(19.5f,25.8f);
                        Stone(p-Y*.53f,Range(.68f,1.41f),h+.53f,C(0x3f3341)*Range(.83f,1.20f));
                    }
                    var b = Ray(a+.08f)*Range(13.6f,18.1f);
                    for (int j=0;j<3;j++) Stone(b+Ray(j*2)*.72f-Y*.19f,Range(.29f,.99f),Range(.44f,1.37f),C(0x3b3038));
                }
                Ruin(245,18,1.21f,true);
                Ruin(283,17,.89f,false);
                Ruin(331,17.6f,1.03f,true);
                Ruin(359,19,.76f,false);
                Ruin(54,17,.7f,false);
                Ruin(128,22,1.44f,true);
                Ruin(206,19,.83f,false);
            }

            // Segmented culms. A stalk, the bevel at its nodes, and its hollow end share rings.
            void Tube(Vector3 p, Vector3 lean, int sides, Color color,
                params (float h, float radius, bool bevel)[] rings)
            {
                int start = points.Count;
                for (int k=0;k<rings.Length;k++)
                {
                    var ring = rings[k];
                    for (int i=0;i<sides;i++)
                    {
                        var radial = Ray(Tau*i/sides)*ring.radius;
                        float y = ring.bevel ? (ring.h+.165f*radial.x)/(1-.165f*lean.x) : ring.h;
                        Add(p + lean*y + radial, color);
                        if (k==0) continue;
                        int a=start+k*sides+i, b=start+k*sides+(i+1)%sides;
                        Face(a-sides,b-sides,b,a);
                    }
                }
            }

            void Leaves(Vector3 p, float heading, float span, Color hue)
            {
                var ahead = Ray(heading);
                var right = Side(ahead);
                var branch = span*(ahead+Y*Range(.23f,.64f));
                Quad(p-Y*.014f,p+Y*.014f,p+branch+Y*.005f,p+branch-Y*.005f,hue);
                for (int k=0;k<7;k++)
                {
                    float u = .27f + k*.117f;
                    var center = p + branch*u;
                    var along = Ray(heading + Range(.27f,1.13f)*(k%2==0 ? -1:1));
                    var chisel = along*Range(.34f,.55f)*span;
                    var tip = center + chisel - Y*Range(.16f,.46f)*span;
                    var mid = center + chisel*.41f + Y*Range(.02f,.13f)*span;
                    var wide = (right+Y*.67f).normalized*span*.047f;
                    Quad(center,mid+wide,tip,mid-wide,hue*Range(.84f,1.47f));
                }
            }

            void Grove()
            {
                for (int group=0;group<78;group++)
                {
                    float a = group*Tau/78;
                    float range = Range(13.5f,32.8f);
                    var root = Ray(a)*range;
                    // A break in the nearest tier leaves a clear view of the low moon.
                    if (Vector3.Dot(root.normalized, Ray(282*Mathf.Deg2Rad))>.979f) continue;
                    for (int i=0;i<4;i++)
                    {
                        var p=root + Ray(i*1.55f)*Range(.25f,1.85f);
                        var lean = Y + Ray(a+Range(-2,2))*Range(.016f,.145f);
                        float r = Range(.068f,.211f), h = Range(8,20);
                        Color tint = Color.Lerp(C(0x10273a),C(0x3c7268),Range(.03f,.87f));
                        Tube(p,lean,6,tint,(-.14f,r,false),(h*.72f,r*.72f,false),(h,r*.11f,false));
                        if (i<=1 && range < 24)
                        {
                            for (int j=1;j<=7;j++)
                            {
                                float t = j*.86f;
                                float rr = r*(1-.388f*t/h);
                                Tube(p,lean,6,tint*1.5f,(t,rr,false),(t+.056f,rr*1.13f,false),(t+.098f,rr,false));
                            }
                        }
                        int count = range < 24 ? 4 : 2;
                        for (int j=0;j<count;j++) Leaves(p+lean*Range(1.7f,h*.89f),Range(0,Tau),Range(.64f,1.77f),tint);
                    }
                    if (group % 2 == 1) Stone(root-Y*.31f,Range(.48f,1.25f),Range(.62f,1.95f),C(0x253548));
                }
            }

            public Mesh Land(bool night)
            {
                if (night) Grove(); else Basalt();
                return Finish();
            }

            public Mesh Bamboo()
            {
                const int sides = 14;
                for (int i=0;i<8;i++)
                {
                    float x = (i-3.5f)*.653f + Range(-.061f,.061f);
                    float cut = 1.35f+.165f*x;
                    float r = Range(.084f,.148f);
                    float z = 7.4f + Mathf.Sin(i*2.26f)*.44f;
                    var p = new Vector3(x,0,z);
                    var lean = Y + Ray(i*Tau/8)*Range(.014f,.043f);
                    float h = Range(7.8f,10.87f);
                    var shell = Color.Lerp(C(0x216553),C(0x417965),Range(.01f,.92f));
                    var ivory = C(0xe4d697);
                    var fibre = C(0x577646);
                    void Part(bool top)
                    {
                        tag = new Vector4(top ? 1 : -1, x, r, 0);
                        if (top) Tube(p,lean,sides,shell,(cut,r,true),(h*.62f,r*.85f,false),(h,.015f,false));
                        else Tube(p,lean,sides,shell,(-.181f,r*1.08f,false),(cut,r,true));
                        float wall = top ? .26f : -.26f;
                        Tube(p,lean,sides,fibre,(cut,r*.66f,true),(cut+wall,r*.66f,false));
                        tag.w=1;
                        Tube(p,lean,sides,ivory,(cut,r,true),(cut,r*.66f,true));
                        tag.w=0;
                        for (int n=0;n<(top?10:3);n++)
                        {
                            float y = cut + (top ? 1:-1)*(.297f+n*.62f);
                            if (y<.018f || y>=h*.83f) continue;
                            float radius = r*(top ? 1.03f-.05f*(y-cut):1.06f);
                            Tube(p,lean,sides,shell*1.39f,(y,radius,false),(y+.035f,radius*1.10f,false),(y+.086f,radius,false));
                            if (top && n>=2 && n%2==0) Leaves(p+lean*y,Range(0,Tau),Range(.55f,1.1f),shell*.79f);
                        }
                    }
                    Part(false); Part(true);
                }
                var mesh = Finish();
                var bounds = mesh.bounds;
                bounds.Expand(new Vector3(1.45f,.62f,.72f));
                mesh.bounds = bounds;
                return mesh;
            }
        }
    }
}
