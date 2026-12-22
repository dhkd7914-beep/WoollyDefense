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
    /// 낮은 카메라에서도 사방이 이어지는 세 무대. 움직이는 연출은 전부 대본에서 맡는다.
    public static class TrilogyStage
    {
        const string Root = "Assets/VfxForge/Stages/Trilogy/";
        const string Label = "VfxForge-TrilogyStage";

        [MenuItem("Tools/VfxForge/Build Trilogy Stages")]
        public static void Build()
        {
            Bake(0, "caldera", 0x383034, 0xbb7151, 0x89564e, 0x231d30, 0x463541, 0xff8046, 0x9297b2, 0xffda73, 0x3184ac, 0x8cedff);
            Bake(1, "lyra",    0x283c41, 0xb5a570, 0x558482, 0x14293d, 0x203e4b, 0xe5ba72, 0x52adab, 0xf7e1a8, 0xb44182, 0xff98da);
            Bake(2, "eclipse", 0x312d44, 0xa093c0, 0x675e91, 0x181538, 0x35294e, 0xcdaffa, 0xa28cc9, 0xdde5ff, 0x259b8e, 0x9cffd1);
            AssetDatabase.SaveAssets();
        }

        static Color C(int n) => (Color)new Color32((byte)(n>>16), (byte)(n>>8), (byte)n, 255);
        static Shader ShaderFor(string name) => Shader.Find(name) ?? throw new InvalidOperationException(name);
        static Material Body(Shader shader, int color, int trim)
        {
            var mat = new Material(shader);
            mat.SetColor("_BaseColor", C(color));
            mat.SetColor("_Trim", C(trim));
            mat.SetFloat("_Alloy", 1);
            mat.EnableKeyword("_ALLOY");
            return mat;
        }

        static T Previous<T>(string path) where T : Object
        {
            var old = AssetDatabase.LoadMainAssetAtPath(path);
            if (!old && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return null;
            if (old is T asset && Array.IndexOf(AssetDatabase.GetLabels(asset), Label) >= 0) return asset;
            throw new InvalidOperationException($"기존 무대 파일을 덮어쓸 수 없다. {path}");
        }

        static T Save<T>(T asset, string path) where T : Object
        {
            asset.name = System.IO.Path.GetFileNameWithoutExtension(path);
            var old = Previous<T>(path);
            if (!old)
            {
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SetLabels(asset, new[] { Label });
                return asset;
            }
            EditorUtility.CopySerialized(asset, old);
            Object.DestroyImmediate(asset);
            EditorUtility.SetDirty(old);
            return old;
        }

        static void Bake(int id, string key, int floor, int trim, int haze, int sky, int stone, int lamp,
            int hero, int heroTrim, int foe, int foeTrim)
        {
            var dir = Root + key;
            TextureCache.EnsureFolder(dir);
            var shader = ShaderFor("VfxForge/TrilogyStage");
            if (ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("TrilogyStage 셰이더 컴파일 오류");
            Previous<GameObject>(dir + "/Backdrop.prefab");
            var floorMat = new Material(shader);
            floorMat.SetColor("_BaseColor", C(floor));
            floorMat.SetColor("_Trim", C(trim));
            floorMat.SetColor("_Haze", C(haze));
            floorMat.SetFloat("_Theme", id);
            Save(floorMat, dir + "/Floor.mat");
            Save(Body(shader, hero, heroTrim), dir + "/Hero.mat");
            Save(Body(shader, foe, foeTrim), dir + "/Foe.mat");
            var backdrop = new Material(shader);
            backdrop.SetFloat("_Scenery", 1);
            backdrop.EnableKeyword("_SCENERY");
            backdrop = Save(backdrop, dir + "/Scenery.mat");
            var mesh = Save(new Vista().Construct(id, C(haze), C(sky), C(stone), C(lamp)), dir + "/Vista.asset");
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject Make(string name)
                {
                    var go = new GameObject(name);
                    SceneManager.MoveGameObjectToScene(go, scene);
                    return go;
                }
                var root = Make("Backdrop");
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = root.AddComponent<MeshRenderer>();
                mr.sharedMaterial = backdrop;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;
                mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                void LightAt(string name, float x, float y, Color color, float strength, bool keyLight = false)
                {
                    var tr = Make(name).transform;
                    tr.SetParent(root.transform, false);
                    tr.localRotation = Quaternion.Euler(x, y, 0f);
                    var light = tr.gameObject.AddComponent<Light>();
                    light.type = LightType.Directional;
                    light.intensity = strength;
                    light.color = color;
                    light.shadows = keyLight ? LightShadows.Soft : LightShadows.None;
                    light.shadowStrength = .85f;
                    light.shadowBias = .042f;
                    light.shadowNormalBias = .26f;
                }
                LightAt("Studio key", 54, 135, Color.Lerp(Color.white, C(lamp), .16f), 1.12f, true);
                LightAt("Colored rim", 16, -47, C(lamp), .78f);
                var saved = PrefabUtility.SaveAsPrefabAsset(root, dir + "/Backdrop.prefab");
                if (!saved) throw new InvalidOperationException($"무대 저장 실패 {dir}");
                AssetDatabase.SetLabels(saved, new[] { Label });
                Debug.Log($"TrilogyStage {key} · {mesh.vertexCount} vertices · {mesh.GetIndexCount(0)/3} triangles · {dir}");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        // 사각형 한 장은 네 정점과 두 삼각형이다. 모든 건축과 먼 풍경이 공통 재질을 쓴다.
        sealed class Vista
        {
            const float Tau = 2 * Mathf.PI;
            static readonly Vector3 Up = Vector3.up;
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Color> colors = new List<Color>();
            readonly List<int> indices = new List<int>();
            static Vector3 Ray(float a) => new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a));
            static Color Mix(Color a, Color b, float t) => Color.Lerp(a, b, t);
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color low, Color high)
            {
                int i = points.Count;
                points.AddRange(new[] { a, b, c, d });
                colors.AddRange(new[] { low.linear, low.linear, high.linear, high.linear });
                indices.AddRange(new[] { i, i+1, i+2, i+2, i+3, i });
            }

            // 밑면과 윗면의 폭이 다른 각기둥. 축은 중력 방향에 한정하지 않는다.
            void Beam(Vector3 a, Vector3 b, float r, float end, Color hue, int sides = 5)
            {
                var axis = (b-a).normalized;
                var u = Vector3.Cross(axis, Mathf.Abs(axis.y) > .99f ? Vector3.right : Up).normalized;
                var v = Vector3.Cross(axis, u);
                Vector3 N(int k) => u*Mathf.Cos(Tau*k/sides) + v*Mathf.Sin(Tau*k/sides);
                for (int i = 0; i < sides; i++)
                {
                    var m = N(i);
                    var n = N(i+1);
                    var side = hue * (.94f + .23f*Vector3.Dot(m, Vector3.right));
                    Face(a+m*r, a+n*r, b+n*end, b+m*end, side*.81f, side*1.09f);
                }
            }

            void Arc(Vector3 pivot, Vector3 x, Vector3 y, float radius, float width, Color color, float turns = 1)
            {
                Vector3 At(float t) => x*Mathf.Cos(t)+y*Mathf.Sin(t);
                int steps = Mathf.CeilToInt(40*turns);
                for (int i=0; i<steps; i++)
                {
                    var a = At(i*Tau*turns/steps);
                    var b = At((i+1)*Tau*turns/steps);
                    Face(pivot+a*radius, pivot+b*radius, pivot+b*(radius+width), pivot+a*(radius+width), color*.72f, color);
                }
            }

            public Mesh Construct(int id, Color haze, Color sky, Color dark, Color light)
            {
                var random = new System.Random(39041 + id);
                float R() => (float)random.NextDouble();
                for (int k=0; k<128; k++)
                {
                    float a = Tau*k/128, b = Tau*(k+1)/128;
                    var x = Ray(a);
                    var y = Ray(b);
                    Face(x*88-Up*5, y*88-Up*5, y*88+Up*32, x*88+Up*32, haze*1.2f, sky);
                    Face(x*88+Up*32, y*88+Up*32, Up*68, Up*68, sky, sky*.57f);
                    // 먼 산 두 겹. 수평선에서 바닥을 가려 카메라가 내려가도 80 m 평면의 모서리가 드러나지 않는다.
                    for (int j=0;j<2;j++)
                    {
                        float radius = 38 - j*12;
                        float H(float t) => 6.5f-3.3f*j+1.3f*Mathf.Cos(t*7+j)+1.2f*Mathf.Sin(t*17+j)+.8f*Mathf.Cos(t*43);
                        var tint = Mix(dark,haze,j==0 ? .56f : .25f);
                        Face(x*radius-Up*3, y*radius-Up*3, y*radius+Up*H(b), x*radius+Up*H(a), tint*.64f, tint);
                    }
                    Face(x*13-Up, y*13-Up, y*13+Up*.57f, x*13+Up*.57f, dark*.72f, dark);
                    Face(x*13+Up*.57f, y*13+Up*.57f, y*13+Up*.61f, x*13+Up*.61f, light*.47f, light*.65f);
                }

                int count = id==0 ? 16 : id==1 ? 20 : 12;
                for (int j=0;j<count;j++)
                {
                    float a = (j+.5f)*Tau/count;
                    var side = Ray(a+Tau*.25f);
                    var p = Ray(a)*15.2f;
                    var q = Ray(a+Tau/count)*15.2f;
                    var inward = -Ray(a);
                    // 계단 받침을 넓혔다가 안으로 접고, 주두 아래와 같은 재료로 금속 띠를 댄다.
                    Beam(p-Up, p+Up*.81f, 1.77f, 1.37f, dark*1.03f, 8);
                    Beam(p+Up*.81f,p+Up*.97f,1.37f,1.04f,Mix(dark,haze,.53f),8);
                    Beam(p+Up*.97f,p+Up*1.17f,1.04f,1.12f,dark,8);
                    Beam(p+Up*1.17f,p+Up*1.24f,1.12f,1.08f,light*.68f,8);
                    Beam(p+Up*1.24f,p+Up*1.39f,1.08f,.52f,Mix(dark,haze,.38f),8);
                    if (id==0)
                    {
                        // 쌍으로 갈라진 용광로 기둥과 주물 보, 사이로 드러나는 불빛
                        float h = 5.6f + (j%2)*3.7f;
                        Beam(p+Up,p+Up*(h-.5f),.47f,.13f,light*.91f);
                        foreach (int s in new[]{-1,1})
                        {
                            var end = p+side*(s*.69f)+Up*h;
                            Beam(p+Up+side*(s*.97f),end,1.02f,.64f,dark*1.08f,4);
                            var toe = p+side*(s*.94f)+inward*1.04f;
                            Beam(toe+Up*.62f, end+inward*.45f, .43f, .12f, Mix(dark,haze,.35f), 4);
                            Beam(toe+Up*1.62f, end+inward*.65f, .065f, .026f, light*.66f, 4);
                            Beam(end,end+Up*1.44f-side*(.32f*s),.66f,0,dark*1.27f,4);
                        }
                        Beam(p+Up*5,q+Up*5,.41f,.41f,dark,4);
                        Beam(p+Up*4.54f,q+Up*4.54f,.064f,.064f,light*.69f,4);
                        Beam(p+Up*3.1f, q+Up*5,.22f,.22f,dark,4);
                    }
                    else if (id==1)
                    {
                        // 돋을기둥과 잇단 금테 아치
                        var tint = Mix(dark,haze,.6f);
                        Beam(p+Up,p+Up*5,.59f,.35f,tint,8);
                        Beam(p+Up*1.39f,p+Up*1.66f,.68f,.58f,light*.54f,8);
                        foreach (int s in new[]{-1,1})
                        {
                            var strut = p + inward*.31f + side*(s*.49f);
                            var tip = p + inward*.23f + side*(s*.29f) + Up*4.95f;
                            Beam(strut+Up*1.66f,tip,.093f,.055f,tint*1.19f);
                            Beam(strut+Up*1.66f+inward*.10f,tip+inward*.06f,.018f,.008f,light*.75f,4);
                        }
                        var crown = p+inward*.61f+Up*1.57f;
                        Beam(crown,crown+Up*.69f,0,.16f,light*.84f);
                        Beam(crown+Up*.69f,crown+Up*1.38f,.16f,0,light*.96f);
                        Beam(p+Up*5,p+Up*5.56f,.4f,.85f,tint,8);
                        Beam(p+Up*5.56f,p+Up*5.7f,.85f,.85f,light*.81f,8);
                        Beam(p+Up*5.7f,p+Up*8.7f,.46f,0,tint,8);
                        var pivot = (p+q)*.5f+Up*5.7f;
                        float r = Vector3.Distance(p,q)*.5f;
                        Arc(pivot,(q-p).normalized,Up,r-.23f,.52f,tint,.5f);
                        Arc(pivot,(q-p).normalized,Up,r-.27f,.04f,light*.78f,.5f);
                        Beam(pivot+Up*.15f,pivot+Up*1.2f,0,.17f,light*.76f);
                        Beam(pivot+Up*1.2f,pivot+Up*r,.17f,0,light*.76f);
                    }
                    else
                    {
                        // 수직 일영침과 서로 경사진 혼천의
                        float h = j%3==0 ? 7.8f : 4.5f;
                        var o = p+Up*h;
                        Beam(p+Up,o,.79f,.087f,dark*1.29f,6);
                        Beam(p+Up*1.37f, p+Up*1.66f,.91f,.79f,Mix(dark,haze,.64f),8);
                        var jewel = p+inward*.78f+Up*2.13f;
                        Arc(jewel,side,Up,.32f,.055f,light*.83f);
                        Beam(jewel-Up*.52f,jewel,0,.12f,light*.86f);
                        Beam(jewel,jewel+Up*.76f,.12f,0,light*.91f);
                        foreach (int s in new[]{-1,1})
                            Beam(p+Up*1.49f+side*(s*.7f),o+side*(s*.12f),.15f,.054f,Mix(dark,haze,.56f),4);
                        Beam(o-Up*.45f,o,.16f,.45f,light*.96f);
                        Beam(o,o+Up*.81f,.45f,0,light*.96f);
                        Arc(o,side,Up,1.63f,.079f,light*.72f);
                        Arc(o,side,Up,1.86f,.22f,dark*1.45f);
                        Arc(o, (side+Up*.53f).normalized, Ray(a),2.45f,.08f,light*.84f);
                    }
                }
                for (int i=0;i<(id==2?425:145);i++)
                {
                    float t=R()*Tau;
                    float s=.014f+R()*.049f;
                    var p=Ray(t)*(17+R()*6)+Up*(.9f+R()*R()*19);
                    var x=Ray(t+Tau*.25f)*s;
                    var y=Up*s*(id==0?3:1.6f);
                    Face(p-x,p-y,p+x,p+y,light*.58f,light*(.72f+R()*.39f));
                }
                var mesh = new Mesh();
                mesh.SetVertices(points);
                mesh.SetColors(colors);
                mesh.SetTriangles(indices,0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
