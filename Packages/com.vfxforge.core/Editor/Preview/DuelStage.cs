using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using B = UnityEngine.HumanBodyBones;

namespace VfxForge.Editor
{

    /// Rain-cleared fortress. Asset writes only happen on an explicit build.
    public static partial class DuelStage
    {
        const string Label = "VfxForge-DuelStage";
        const string Root = "Assets/VfxForge/Stages/Duel";
        const string Dir = Root + "/";
        const string Source = "Assets/RefScene/MH/Hero_FullBody.fbx";
        static Color C(int rgb) => (Color)new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        [MenuItem("Tools/VfxForge/Build Duel Stage")]
        public static void Build()
        {
            var shader = Shader.Find("VfxForge/DuelStage");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("VfxForge/DuelStage");
            var rig = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
            if (!rig) throw new InvalidOperationException("견본 무대는 사람형 캐릭터 FBX가 " + Source + "에 있어야 만든다(패키지에 들어 있지 않다. README '견본')");
            TextureCache.EnsureFolder(Root);
            foreach (string key in new[] {"Jade", "Ember", "Backdrop"}) Existing<GameObject>(Dir + key + ".prefab");
            Material Paint(string file, string keyword, int primary = 0xffffff, int inlay = 0xffffff,
                bool heavy = false, string texture = "leviathan/SaltFlow")
            {
                var grain = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/" + texture + ".png");
                if (!grain) throw new InvalidOperationException("IlluGen export missing: " + texture);
                var m = new Material(shader);
                if (keyword != "") m.EnableKeyword(keyword);
                m.SetColor("_BaseColor", C(primary));
                m.SetColor("_Trim", C(inlay));
                m.SetFloat("_Heavy", heavy ? 1 : 0);
                m.SetTexture("_Grain", grain);
                return Save(m, Dir + file + ".mat");
            }
            var jade = Paint("Jade", "_PLATE", 0x279c9e, 0xc2e3e7, false, "razor/RazorSilk");
            var ember = Paint("Ember", "_PLATE", 0x983329, 0xedb15d, true, "sunder/SunderBlade");
            Paint("Katana", "_STEEL", 0x589ba6, 0xcafafa, false, "razor/RazorHamon");
            Paint("Great", "_STEEL", 0x96452a, 0xffce73, true, "sunder/SunderBlade");
            Paint("Floor", "", 0x353f52, 0xa98a61);
            var horizon = Paint("Horizon", "_HORIZON");
            var stone = Paint("Land", "_LAND", texture:"sunder/SunderStrata");
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                Suit(scene, rig, jade, false);
                Suit(scene, rig, ember, true);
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
                    var asset = Save(mesh, Dir + name + ".asset");
                    var go = Child(name);
                    go.AddComponent<MeshFilter>().sharedMesh = asset;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = cast ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.lightProbeUsage = LightProbeUsage.Off;
                    mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    Debug.Log($"DuelStage {name} · {asset.vertexCount} verts · {asset.GetIndexCount(0)/3} tris");
                }

                Landscape("Sky", new Sculpt().Sky(), horizon, false);
                Landscape("Mountains", new Sculpt().Ridges(), stone, false);
                Landscape("Fortress", new Sculpt().Fortress(), stone, false);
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

                LightAt("Key", 36, 106, 0xffdfc0, 1.25f, true);
                LightAt("Sky bounce", 22, -72, 0x98c8f4, .54f, false);
                Prefab(root);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            AssetDatabase.SaveAssets();
        }

        internal static void Prefab(GameObject go, string directory=Dir, string label=Label)
        {
            var path = directory + go.name + ".prefab";
            Existing<GameObject>(path,label);
            var asset = PrefabUtility.SaveAsPrefabAsset(go, path);
            if (!asset) throw new InvalidOperationException("Prefab creation failed: " + path);
            AssetDatabase.SetLabels(asset, new[]{label});
        }

        static T Existing<T>(string path, string label=Label) where T : Object
        {
            var obj = AssetDatabase.LoadMainAssetAtPath(path);
            if (!obj && string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) return null;
            if (obj is T previous && Array.IndexOf(AssetDatabase.GetLabels(obj), label) >= 0) return previous;
            throw new InvalidOperationException("다른 작업의 에셋을 덮어쓸 수 없습니다. " + path);
        }

        internal static T Save<T>(T obj, string path, string label=Label) where T : Object
        {
            obj.name = System.IO.Path.GetFileNameWithoutExtension(path);
            var previous = Existing<T>(path,label);
            if (!previous)
            {
                AssetDatabase.CreateAsset(obj, path);
                AssetDatabase.SetLabels(obj, new[] {label});
                return obj;
            }
            // CopySerialized can keep a previously imported skin's old vertex stream even when
            // the index buffer has changed. Replace all generated channels on the existing GUID.
            if (obj is Mesh source && previous is Mesh mesh)
            {
                mesh.Clear(false);
                mesh.indexFormat = source.indexFormat;
                mesh.vertices = source.vertices;
                mesh.normals = source.normals;
                if (source.HasVertexAttribute(VertexAttribute.Color)) mesh.colors32 = source.colors32;
                if (source.HasVertexAttribute(VertexAttribute.Tangent)) mesh.tangents = source.tangents;
                // UV1 이상에 값을 싣는 메시가 있다(공명의 경첩 값). 모든 채널을 옮긴다.
                for (int ch = 0; ch < 8; ch++)
                {
                    if (!source.HasVertexAttribute(VertexAttribute.TexCoord0 + ch)) continue;
                    var uv = new List<Vector4>();
                    source.GetUVs(ch,uv);
                    mesh.SetUVs(ch,uv);
                }
                if (source.bindposeCount > 0)
                {
                    mesh.bindposes = source.bindposes;
                    mesh.boneWeights = source.boneWeights;
                }
                mesh.triangles = source.triangles;
                mesh.bounds = source.bounds;
                if (mesh.vertexCount != source.vertexCount || mesh.GetIndexCount(0) != source.GetIndexCount(0))
                    throw new InvalidOperationException("Unexpected rebuilt mesh size at " + path);
            }
            else EditorUtility.CopySerialized(obj, previous);
            Object.DestroyImmediate(obj);
            EditorUtility.SetDirty(previous);
            return previous;
        }


        internal static void Suit(Scene scene, GameObject model, Material material, bool heavy,
            string role=null, string directory=Dir, string label=Label)
        {
            var go = Object.Instantiate(model);
            SceneManager.MoveGameObjectToScene(go, scene);
            go.name = role ?? (heavy ? "Ember" : "Jade");
            var animator = go.GetComponentInChildren<Animator>();
            if (!animator || !animator.isHuman || !animator.avatar.isValid)
                throw new InvalidOperationException("Missing Humanoid avatar on " + Source);
            foreach (var renderer in go.GetComponentsInChildren<Renderer>())
                renderer.sharedMaterials = Array.ConvertAll(renderer.sharedMaterials, _ => material);
            // Keep every original transform (including FBX axis conversion) and all original skin weights.
            var armour = new Armour(animator, go.transform, heavy);
            var mesh = Save(armour.Make(role), directory + go.name + "Armour.asset",label);
            var shell = new GameObject("Armour");
            SceneManager.MoveGameObjectToScene(shell, scene);
            shell.transform.SetParent(go.transform, false);
            var skin = shell.AddComponent<SkinnedMeshRenderer>();
            skin.bones = armour.Bones.ToArray();
            skin.rootBone = animator.GetBoneTransform(B.Hips);
            skin.sharedMesh = mesh;
            skin.sharedMaterial = material;
            skin.localBounds = new Bounds(Vector3.zero, Vector3.one * 3.8f);
            skin.updateWhenOffscreen = true;
            Prefab(go,directory,label);
            Debug.Log($"DuelStage {go.name}: {mesh.vertexCount} armour vertices on {skin.bones.Length} existing bones");
        }

        // One additional skin per character. Each rigid plate pivots on the same anatomical joint
        // as the base mesh. Material family lives in UV0.x above the two body texture tiles.
        sealed partial class Armour
        {
            const int Lacquer=10, Metal=11, Iron=12, Silk=13, Eye=14, Crest=15;
            const float Tau = Mathf.PI * 2;
            readonly Animator animator;
            readonly Transform root;
            readonly bool heavy;
            readonly List<Vector3> points = new List<Vector3>();
            readonly List<Vector4> tags = new List<Vector4>();
            readonly List<int> faces = new List<int>();
            readonly List<BoneWeight> weights = new List<BoneWeight>();
            public readonly List<Transform> Bones = new List<Transform>();
            readonly Vector3 X, Y, Z;

            public Armour(Animator animator, Transform root, bool heavy)
            {
                this.animator = animator;
                this.root = root;
                this.heavy = heavy;
                // The source FBX is Z-up. Work in the rest pose's anatomical frame in world space.
                X = (P(B.RightUpperArm) - P(B.LeftUpperArm)).normalized;
                Vector3 up = P(B.Head) - P(B.Hips);
                Z = Vector3.Cross(X, up).normalized;
                Y = Vector3.Cross(Z, X).normalized;
                if (up.magnitude < .5f || up.magnitude > .86f || Z.sqrMagnitude < .9f)
                    throw new InvalidOperationException("Unexpected scale or pose on " + Source);
            }
            Vector3 P(B id) => animator.GetBoneTransform(id).position;

            void Vertex(Vector3 p, int bone, int code, float u, float v)
            {
                points.Add(root.InverseTransformPoint(p));
                tags.Add(new Vector4(code,u,v,0));
                weights.Add(new BoneWeight { boneIndex0 = bone, weight0 = 1 });
            }

            // Elliptical rings on arbitrary axes. h is signed distance from the anchor in metres.
            void Shell(B joint, int code, Vector3 p, Vector3 axis, Vector3 front, int steps,
                params (float h, float w, float d)[] rings)
            {
                var t = animator.GetBoneTransform(joint);
                if (!Bones.Contains(t)) Bones.Add(t);
                int bone = Bones.IndexOf(t);
                Vector3 y = axis.normalized, x = Vector3.Cross(y, front).normalized, z = Vector3.Cross(x, y);
                if (z.sqrMagnitude < .9f) throw new InvalidOperationException("Invalid armour basis " + joint);
                int start = points.Count;
                for (int k=0;k<rings.Length;k++)
                {
                    var r = rings[k];
                    for (int i=0;i<=steps;i++)
                    {
                        float u = (float)i / steps;
                        var pos = p + y*r.h + x*(Mathf.Sin(Tau*u)*r.w) + z*(Mathf.Cos(Tau*u)*r.d);
                        Vertex(pos, bone, code, u, r.h);
                        if (k==0 || i==0) continue;
                        int c = start + k*(steps+1) + i, a = c-steps-2;
                        faces.Add(a); faces.Add(a+1); faces.Add(c);
                        faces.Add(c); faces.Add(c-1); faces.Add(a);
                    }
                }
            }

            void Pin(B joint, int code, Vector3 a, Vector3 b, float r, float end)
            {
                var axis = (b-a).normalized;
                var front = Mathf.Abs(Vector3.Dot(axis,Z))>.89f ? Y : Z;
                float h = (b-a).magnitude;
                Shell(joint,code,a,axis,front,8,(0,r,r),(h,end,end),(h+.001f,.0001f,.0001f));
            }

            void Helm()
            {
                const B head = B.Head;
                var p = P(head) + Z*.018f;
                // Face guard, visor recess, and raised mouth plates.
                Shell(head, Iron, p,Y,Z,16,(-.108f,.05f,.058f),(-.059f,.089f,.116f),(.018f,.099f,.126f),
                    (.112f,.094f,.104f),(.148f,.053f,.069f),(.156f,.006f,.006f));
                Shell(head, heavy ? Lacquer : Silk, p+Z*.018f,Y,Z,12,(-.093f,.064f,.092f),(-.039f,.097f,.117f),
                    (-.019f,.095f,.115f),(-.013f,.088f,.101f));
                for (int side=-1;side<=1;side+=2)
                {
                    var outwards = side*X;
                    Pin(head, Eye, p+outwards*.011f+Z*.127f+Y*.006f,p+outwards*.072f+Z*.091f+Y*.026f,.0057f,.003f);
                    Pin(head, Metal, p+outwards*.011f+Z*.129f+Y*.017f,p+outwards*.089f+Z*.084f+Y*.045f,.008f,.004f);
                    Pin(head, Metal, p+Z*.136f-Y*.056f,p+outwards*.082f+Z*.083f-Y*.023f,.005f,.003f);
                }
                if (heavy)
                {
                    // Lacquered neck lames and a bifurcated gilded crest.
                    Shell(head, Lacquer, p,Y,Z,16,(.037f,.125f,.144f),(.063f,.124f,.136f),(.137f,.084f,.091f),
                        (.163f,.038f,.042f),(.164f,.001f,.001f));
                    Shell(head,Metal,p,Y,Z,16,(.036f,.128f,.147f),(.046f,.126f,.144f));
                    for (int i=0;i<3;i++)
                    {
                        float r = .15f-.013f*i;
                        var back = p-Z*.056f+Y*(i*.044f-.093f);
                        Shell(head, Lacquer, back,Y,Z,14,(0,r,r*.79f),(.05f,r-.018f,r*.68f));
                        Shell(head, Metal, back,Y,Z,14,(0,r+.001f,r*.8f),(.005f,r,r*.8f));
                    }
                    for (int side=-1;side<=1;side+=2)
                    {
                        var a=p+side*X*.031f+Y*.066f+Z*.112f;
                        var b=p+side*X*.142f+Y*.133f+Z*.079f;
                        var c=p+side*X*.185f+Y*.252f+Z*.036f;
                        Pin(head, Metal,a,b,.031f,.024f);
                        Pin(head, Metal,b-Y*.009f,c,.025f,.001f);
                    }
                    Pin(head,Crest,p+Y*.072f+Z*.107f,p+Y*.072f+Z*.15f,.039f,.022f);
                }
                else
                {
                    // The nape sits below the broad brim in nearly every reverse shot.
                    var neck = p-Z*.055f-Y*.044f;
                    Shell(head, Silk,neck,Y,Z,16,(-.046f,.118f,.096f),(-.023f,.116f,.098f),
                        (.089f,.093f,.089f),(.112f,.066f,.069f));
                    Shell(head, Metal,neck,Y,Z,16,(-.038f,.119f,.101f),(-.031f,.119f,.102f));
                    Shell(head, Iron,neck,Y,Z,16,(.038f,.108f,.098f),(.063f,.106f,.098f));
                    Pin(head,Metal,neck-Z*.092f+Y*.048f,neck-Z*.104f+Y*.048f,.022f,.017f);
                    // Broad upward taper with an underside, silver binding and ribs.
                    var tilt = (Y+Z*.116f).normalized;
                    var hub = p+Y*.076f;
                    Shell(head,Iron,hub,tilt,Z,40,(.076f,.058f,.058f),(-.004f,.297f,.287f),(.006f,.301f,.291f));
                    Shell(head,Lacquer,hub,tilt,Z,40,(.005f,.301f,.291f),(.038f,.198f,.194f),
                        (.111f,.051f,.051f),(.116f,.002f,.002f));
                    Shell(head,Metal,hub,tilt,Z,40,(-.005f,.297f,.287f),(-.001f,.305f,.295f),(.008f,.303f,.293f),(.011f,.289f,.281f));
                    Shell(head,Metal,hub,tilt,Z,20,(.1f,.076f,.076f),(.116f,.049f,.049f),(.12f,.001f,.001f));
                    for (int i=0;i<10;i++)
                    {
                        float a = i*Tau/10;
                        var dir = X*Mathf.Sin(a) + Vector3.Cross(X,tilt)*Mathf.Cos(a);
                        Pin(head,Crest,hub+tilt*.114f+dir*.05f,hub+tilt*.006f+dir*.293f,.0037f,.0018f);
                    }
                }
            }

            void Torso()
            {
                var hip = P(B.Hips)-Z*.019f;
                var cx = hip+Y*.282f;
                var neck = P(B.Neck);
                float w = heavy ? .2f : .17f, d = heavy ? .159f : .142f;
                Shell(B.UpperChest, Lacquer,cx,Y,Z,16,(-.097f,w*.78f,d*.86f),(.035f,w,d),(.14f,w,d*.91f),
                    (.184f,w*.71f,d*.7f),(.195f,.077f,.075f));
                Shell(B.UpperChest, Iron,cx,Y,Z,16,(-.05f,w*.91f,d*.991f),(-.021f,w*.96f,d*1.01f));
                for (int k=0;k<3;k++)
                {
                    var plate = hip + Y*(.092f+k*.049f);
                    float size = w*(.847f+k*.031f);
                    Shell(B.Chest,k==1?Iron:Lacquer,plate,Y,Z,16,(0,size,d*.89f),(.05f,size*.972f,d*.84f));
                    Shell(B.Chest,Metal,plate,Y,Z,16,(0,size*1.009f,d*.9f),(.005f,size*1.007f,d*.9f));
                }
                Shell(B.Spine,Silk,hip,Y,Z,16,(-.024f,.177f,.143f),(.046f,.162f,.139f),(.12f,.157f,.132f));
                Shell(B.Spine,Iron,hip,Y,Z,16,(.006f,.182f,.151f),(.063f,.172f,.146f));
                Shell(B.Spine,Metal,hip,Y,Z,16,(.031f,.183f,.151f),(.041f,.18f,.152f));
                Shell(B.UpperChest,Silk,neck,Y,Z,18,(-.109f,.202f,.153f),(-.039f,.146f,.126f),(.017f,.108f,.106f));
                Shell(B.UpperChest,Metal,neck,Y,Z,18,(-.096f,.196f,.152f),(-.087f,.191f,.149f));
                for (int sign=-1;sign<=1;sign+=2)
                {
                    var dir = Z*sign;
                    var c = cx+dir*d+Y*.027f;
                    var buckle = hip+Y*.035f+dir*.135f;
                    Pin(B.Spine,Metal,buckle,buckle+dir*.023f,.044f,.04f);
                    Pin(B.Spine,Iron,buckle+dir*.023f,buckle+dir*.027f,.031f,.027f);
                    // Matched front and back mon; diagonals run all the way round the cuirass.
                    Shell(B.UpperChest,Metal,c,dir,Y,heavy?4:12,(-.017f,.086f,.087f),(.008f,.076f,.076f),
                        (.012f,.063f,.063f));
                    Pin(B.UpperChest,Iron,c,c+dir*.01f,.068f,.065f);
                    Shell(B.UpperChest,Crest,c,dir,Y,heavy?4:12,(.01f,.048f,.047f),(.018f,.025f,.025f),(.021f,.001f,.001f));
                    for (int j=-1;j<=1;j+=2)
                    {
                        var start=c+X*(.059f*j);
                        var end=c+X*(w*.79f*j)+Y*.09f-dir*.069f;
                        Pin(B.UpperChest,Iron,start-dir*.01f,end,.019f,.037f);
                        Pin(B.UpperChest,Metal,start,end+dir*.021f,.0055f,.008f);
                    }
                }
            }

            void Limbs(bool right)
            {
                var arm = right?B.RightUpperArm:B.LeftUpperArm;
                var elbow = right?B.RightLowerArm:B.LeftLowerArm;
                var hand = right?B.RightHand:B.LeftHand;
                var leg = right?B.RightUpperLeg:B.LeftUpperLeg;
                var shin = right?B.RightLowerLeg:B.LeftLowerLeg;
                var foot = right?B.RightFoot:B.LeftFoot;
                var toe = right?B.RightToes:B.LeftToes;
                var outward = right?X:-X;
                var shoulder = P(arm);
                var upper = (P(elbow)-shoulder).normalized;
                float size = heavy ? .147f : right ? .106f : .124f;
                Shell(arm, Iron, shoulder, upper,Z,12,(-.076f,.016f,.016f),(-.031f,size*.76f,size*.76f),
                    (.049f,size*.88f,size*.93f),(.177f,.077f,.072f),(.228f,.062f,.061f));
                int rows = heavy ? 3 : 2;
                for (int i=0;i<rows;i++)
                {
                    float r = size-i*.012f;
                    var centre=shoulder+upper*(i*.056f-.046f);
                    Shell(arm, i==0&&!heavy ? Metal : heavy && i==1 ? Iron : Lacquer,centre,upper,Z,12,(0,r*.64f,r*.65f),
                        (.032f,r*.93f,r*.91f),(.085f,r,r),(.087f,r*.79f,r*.8f));
                    Shell(arm, Metal,centre,upper,Z,12,(.071f,r,r),(.084f,r*1.018f,r*1.018f),(.09f,r*.87f,r*.87f));
                    for (int k=0;k<4;k++)
                    {
                        float a=k*Tau/4;
                        var normal = Vector3.Cross(upper,Z).normalized*Mathf.Sin(a)+Z*Mathf.Cos(a);
                        var at = centre+upper*.052f+normal*(r*.91f);
                        Pin(arm,Metal,at,at+normal*.015f,.009f,.007f);
                    }
                }
                var low = (P(hand)-P(elbow));
                float h = low.magnitude;
                var front=Vector3.Cross(low,Y).sqrMagnitude>.002f?Y:Z;
                Shell(elbow,Lacquer,P(elbow),low,front,12,(.027f,.072f,.068f),(.067f,.077f,.072f),
                    (h-.042f,.048f,.049f),(h-.008f,.048f,.047f));
                foreach (float t in new[]{.04f,.063f,h-.036f,h-.012f})
                {
                    float r = Mathf.Lerp(.076f,.048f,Mathf.InverseLerp(.06f,h-.031f,t));
                    Shell(elbow,Metal,P(elbow),low,front,12,(t,r+.002f,r+.002f),(t+.009f,r+.002f,r+.002f));
                }
                var thigh = (P(shin)-P(leg)).normalized;
                // Split tassets follow each thigh independently, avoiding a skirt stretched over a lunge.
                var hip = P(leg)+outward*.008f;
                Shell(leg, Silk,hip,thigh,Z,14,(-.021f,.108f,.141f),(.124f,.122f,.136f),
                    (.299f,.105f,.113f),(.37f,.072f,.074f));
                for (int i=0;i<3;i++)
                {
                    float r = (heavy ? .119f : .1f)+i*.009f;
                    var p = hip + thigh*(.003f+.074f*i)+outward*(.007f+.009f*i);
                    Shell(leg, i==1?Iron:Lacquer,p,thigh,Z,14,(0,r-.013f,.132f),(.09f,r,.155f),(.094f,r*.88f,.138f));
                    Shell(leg, Metal,p,thigh,Z,14,(.081f,r+.002f,.157f),(.091f,r+.003f,.158f));
                }
                var calf = P(foot)-P(shin);
                h = calf.magnitude;
                Shell(shin, Iron,P(shin),calf,Z,12,(-.043f,.047f,.06f),(.035f,.082f,.077f),(.135f,.083f,.079f),
                    (h-.06f,.057f,.059f),(h+.021f,.056f,.058f));
                Shell(shin,Lacquer,P(shin)+Z*.017f,calf,Z,10,(-.056f,.012f,.046f),(-.006f,.081f,.083f),
                    (.122f,.084f,.081f),(h-.07f,.053f,.052f));
                foreach(float t in new[]{.091f,.12f,h-.073f})
                {
                    float r = t<.2f ? .085f : .061f;
                    Shell(shin,Metal,P(shin)+Z*.012f,calf,Z,12,(t,r,r+.003f),(t+.012f,r,r+.003f));
                }
                var direction = animator.GetBoneTransform(toe)
                    ? Vector3.ProjectOnPlane(P(toe)-P(foot),Y).normalized : Z;
                var heel = P(foot)+direction*.068f;
                Shell(foot,Iron,heel,Y,direction,14,(-.068f,.054f,.138f),(-.044f,.065f,.148f),
                    (.001f,.064f,.127f),(.038f,.049f,.077f));
                Shell(foot,Metal,heel,Y,direction,14,(-.058f,.061f,.146f),(-.049f,.065f,.147f));
            }

            public Mesh Make(string role)
            {
                if (role=="Archer" || role=="Mage") Crown(role); else Helm();
                Torso(); Limbs(false); Limbs(true);
                var mesh = new Mesh();
                mesh.SetVertices(points);
                mesh.SetUVs(0,tags);
                mesh.SetTriangles(faces,0);
                mesh.bindposes = Bones.ConvertAll(t=>t.worldToLocalMatrix*root.localToWorldMatrix).ToArray();
                mesh.boneWeights = weights.ToArray();
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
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
                // Roof sections converge to a single point at the hip and under the eaves.
                if ((a-b).sqrMagnitude < 1e-9f || (c-d).sqrMagnitude < 1e-9f)
                {
                    Add(a, hue);
                    Add((a-b).sqrMagnitude < 1e-9f ? c : b, hue);
                    Add(d, hue);
                    faces.Add(i); faces.Add(i+1); faces.Add(i+2);
                    return;
                }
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
            public Mesh Ridges()
            {
                const int Steps = 210;
                for (int k = 0; k < 3; k++)
                {
                    float radius = 47 + k*34;
                    var opening = Ray(278 * Mathf.Deg2Rad);
                    for (int j = 0; j < Steps; j++)
                    {
                        float angle = j*Tau / Steps;
                        var axis = Ray(angle);
                        float form = .16f + .068f*Mathf.Sin(8*angle+.72f*k) + .048f*Mathf.Cos(17*angle+4*k)
                            + .028f*Mathf.Sin(angle*34+2*k) + Range(-.031f,.031f);
                        float cut = Mathf.SmoothStep(.18f, 1, Mathf.Clamp01((1-Vector3.Dot(axis,opening))*14));
                        float h = radius * (.52f + .27f*k) * form * cut;
                        var p = axis * (radius + Range(-2,2));
                        var shade = C(0x37405a) * Range(.87f,1.1f);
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


            // Double curvature: concave roof section from the ridge out and swept corners.
            void Roof(Vector3 p,Vector3 x,Vector3 z,float height)
            {
                const int columns=12, slopes=4;
                var centre = p+Y*height;
                Vector3 Corner(int side,int k)
                {
                    float a= -1+2f*k/columns;
                    switch(side)
                    {
                        case 0: return -z+x*a;
                        case 1: return x+z*a;
                        case 2: return z-x*a;
                        default: return -x-z*a;
                    }
                }
                Vector3 Tile(int side,int k,int row)
                {
                    float t = (float)row/slopes;
                    float a = Mathf.Abs(2f*k/columns-1);
                    float up = (1-t)*(1-t) + .358f*t*t*a*a*a*a;
                    var edge = Corner(side,k);
                    var ridge = Vector3.Project(edge,x)*.37f;
                    return p + Vector3.Lerp(ridge,edge,t) + Y*(up*height);
                }
                for (int f=0;f<4;f++)
                for (int k=0;k<columns;k++)
                {
                    var color=C(k%2==0?0x293446:0x303a4e);
                    for(int i=0;i<slopes;i++)
                        Quad(Tile(f,k,i),Tile(f,k+1,i),Tile(f,k+1,i+1),Tile(f,k,i+1),color);
                    var a=Tile(f,k,slopes);
                    var b=Tile(f,k+1,slopes);
                    Quad(a,b,b-Y*.105f,a-Y*.105f,C(0x7a6751));
                    Quad(a-Y*.105f,b-Y*.105f,p+Y*.15f,p+Y*.15f,C(0x2c2131));
                }
                Block(centre,x*.42f,z*.036f,.16f,C(0x394659));
                foreach (float k in new[]{-1f,1f})
                    Block(centre+x*(k*.395f),x*.04f,z*.035f,.38f,C(0x795445),.25f);
            }

            void Hall(float azimuth,float distance,int levels,float width,float baseY)
            {
                var z=Ray(azimuth*Mathf.Deg2Rad);
                var x=Side(z);
                var p=z*distance;
                Block(p-Y,x*width,z*width*.68f,1+baseY,C(0x35374a),.92f);
                p+=Y*baseY;
                for (int i=0;i<levels;i++)
                {
                    float h=2.08f-.122f*i;
                    Vector3 w=x*width, d=z*(width*.65f);
                    Block(p,w,d,.24f,C(0x555565));
                    Block(p,w*.719f,d*.68f,h,C(0x332634));
                    Block(p+Y*.37f,w*.724f,d*.70f,h*.56f,C(0x805034));
                    for(int j=-4;j<=4;j++)
                    {
                        var post=p+w*(j*.198f);
                        Block(post-d*.818f,x*.101f,z*.114f,h+.19f,C(0x662f2b));
                        Block(post-d*.815f+Y*(h-.307f),x*.24f,z*.33f,.296f,C(0x31605c),1.36f);
                        if (j<4)
                        {
                            var frame=post+w*.095f-d*.727f;
                            Block(frame,x*.035f,z*.04f,h,C(0x201c2b));
                            if (j%3==0)
                            {
                                tag.x = 1;
                                Block(frame-d*.194f+Y*(h-.79f),x*.116f,z*.116f,.37f,C(0xf8a550));
                                tag.x = 0;
                            }
                        }
                    }
                    Block(p+Y*(h-.081f),w*.981f,d*.958f,.241f,C(0x396764));
                    Block(p+Y*(h+.121f),w*1.061f,d*1.07f,.17f,C(0x612f32));
                    Roof(p+Y*h,w*1.31f,d*1.52f,Mathf.Min(width*.45f,1.63f));
                    p+=Y*(h+.885f);
                    width*=.842f;
                }
                if (levels>2) Stone(p+Y*.12f,.201f,1.99f,C(0x6e5136),false);
            }

            void Standard(Vector3 p,Vector3 x,Vector3 z,float height)
            {
                Block(p,x*.282f,z*.282f,.71f,C(0x333848),.659f);
                Block(p,x*.065f,z*.065f,height+.51f,C(0x512e2d));
                var top=p+Y*height;
                Block(top+x*.674f,x*.91f,z*.051f,.074f,C(0x886035));
                Stone(top+Y*.47f,.108f,.326f,C(0x836038),false);
                // The crossbar fixes the upper edge. At the hem the cloth separates into three tails.
                for (int j=0;j<16;j++)
                for (int i=0;i<12;i++)
                {
                    int panel=i/4;
                    void Corner(int u,int v)
                    {
                        float s=u/12f,t=v/16f;
                        var centre=top+x*(.115f+1.275f*s+.021f*panel);
                        var drift=z*(.103f*Mathf.Sin(7*s+8*t)+.165f*Mathf.Sin(6*t+.54f*height));
                        float len=height*(panel==1 ? .733f : .615f);
                        tag=new Vector4(2,s,t,height);
                        Add(centre+(drift+x*(.332f*t)-Y*len)*t,C(0x862f31));
                    }
                    int start=points.Count;
                    Corner(i,j);Corner(i+1,j);Corner(i+1,j+1);Corner(i,j+1);
                    Face(start,start+1,start+2,start+3);
                }
                tag=Vector4.zero;
            }

            public Mesh Fortress()
            {
                Hall(252,33,3,4.02f,1.16f); Hall(291,37,4,2.306f,.752f);
                Hall(313,32,2,5.64f,1.98f); Hall(224,33,2,5.79f,1.94f);
                Hall(339,35,3,3.341f,2.37f); Hall(202,34,4,2.534f,2.64f);
                for (int i=0;i<72;i++)
                {
                    float a=i*Tau/72;
                    var z=Ray(a);
                    var x=Side(z);
                    var p=z*19;
                    float h=Range(.34f,.827f);
                    Block(p-Y,x*.841f,z*.546f,h+1,C(0x454553));
                    Block(p+Y*(h-.071f),x*.85f,z*.614f,.153f,C(0x666274));
                    if(i%3!=1)
                    {
                        Block(p+Y*h,x*.642f,z*.471f,.431f,C(0x44475b),.918f);
                        Block(p+Y*(h+.431f),x*.676f,z*.485f,.103f,C(0x575466));
                    }
                    // Leave a clear opening between the standards for the setting sun at 278 degrees.
                    if(i%6==1 && i!=55) Standard(p-z*.73f,x,z,Range(4.7f,6.84f));
                    if(i%4==0 && i!=56)
                    {
                        var column=p+z*3;
                        float height=Range(1.11f,4.6f);
                        Block(column,x*.812f,z*.86f,.511f,C(0x4a485a));
                        Stone(column+Y*.51f,.545f,height,C(0x464353),false);
                        if(i%8==4) Block(column+Y*(.493f+height),x*.706f,z*.701f,.266f,C(0x696071));
                    }
                    if(i%3==0)
                    {
                        var lamp=p-z*1.44f;
                        Block(lamp,x*.363f,z*.363f,.227f,C(0x444757),.774f);
                        Block(lamp+Y*.223f,x*.188f,z*.188f,.57f,C(0x4f4b5c),.8f);
                        Block(lamp+Y*.773f,x*.347f,z*.347f,.106f,C(0x605563));
                        tag.x=1;
                        Block(lamp+Y*.876f,x*.185f,z*.183f,.34f,C(0xff9946));
                        tag.x=0;
                        for (int s=-1;s<=1;s+=2)
                            Block(lamp+Y*.871f+x*(.168f*s)-z*.18f,x*.025f,z*.027f,.373f,C(0x4d393e));
                        Block(lamp+Y*1.214f,x*.428f,z*.428f,.223f,C(0x393547),.24f);
                        Block(lamp+Y*1.436f,x*.077f,z*.077f,.115f,C(0x72523b),.53f);
                    }
                    for (int j=0;j<4;j++)
                        Stone(p-z*Range(.77f,1.42f)+x*Range(-.83f,.83f),Range(.08f,.439f),Range(.066f,.4f),C(0x4b4752));
                }
                return Finish();
            }
        }
    }
}
