using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using B=UnityEngine.HumanBodyBones;
using static UnityEngine.Mathf;

namespace VfxForge.Editor
{
    public static partial class DuelStage
    {
        sealed partial class Armour
        {
            // A crown with a pierced gold disc for the caster, a short hawk visor and
            // a diagonal quiver for the archer. All attachments share the original bind poses.
            void Crown(string role)
            {
                bool hawk=role=="Archer";
                const B h=B.Head, spine=B.UpperChest;
                var p=P(h)+.014f*Z;
                Shell(h,Iron,p,Y,Z,20,(-.109f,.065f,.066f),(-.057f,.097f,.119f),
                    (.061f,.099f,.12f),(.129f,.078f,.085f),(.161f,.023f,.023f));
                Shell(h,Silk,p-.03f*Z,Y,Z,20,(-.148f,.157f,.14f),(-.071f,.118f,.103f),
                    (.084f,.113f,.134f),(.137f,.092f,.111f),(.187f,.006f,.018f));
                Shell(h,Lacquer,p+.031f*Z,Y,Z,16,(-.101f,.051f,.066f),(-.031f,.094f,.112f),(-.014f,.088f,.106f));
                Shell(h,Metal,p+.005f*Z,Y,Z,16,(.046f,.121f,.135f),(.061f,.12f,.132f));
                for (int side=-1;side<=1;side+=2)
                {
                    var x=X*side;
                    Pin(h,Eye,p+Z*.124f+Y*.005f,p+Z*.102f+x*.074f+Y*.024f,.006f,.002f);
                    Pin(h,Metal,p+Z*.14f+Y*.009f,p+Z*.087f+x*.107f+Y*.048f,.011f,.006f);
                    var a=p+Z*.022f+.104f*x+.021f*Y;
                    for(int i=0;i<3;i++)
                    {
                        var start=a-.039f*i*Y;
                        var d=hawk ? -.222f*Z+.048f*x+(.151f-.039f*i)*Y :
                            .07f*x-Z*(.083f+i*.041f)+Y*(.267f-i*.031f);
                        Shell(h,i==1?Metal:Lacquer,start,d,x,6,(0,.024f,.015f),(.062f,.029f,.013f),
                            (d.magnitude,.001f,.001f));
                        Pin(h,Metal,start+.014f*x,start+d,.004f,.0004f);
                    }
                }
                if(!hawk)
                {
                    var halo=p+Y*.069f-Z*.145f;
                    Shell(h,Metal,halo,Z,Y,48,(0,.239f,.239f),(.008f,.251f,.251f),(.017f,.236f,.236f));
                    Shell(h,Eye,halo,Z,Y,48,(0,.208f,.208f),(.004f,.211f,.211f));
                    for(int i=0;i<9;i++)
                    {
                        float a=(i-4)*.446f;
                        var d=X*Sin(a)+Y*Cos(a);
                        Pin(h,i==4?Eye:Metal,halo+d*.237f,halo+d*(i%2==0?.325f:.28f),.017f,.001f);
                    }
                    var neck=P(B.Neck);
                    Shell(spine,Lacquer,neck-Z*.039f,Y,Z,12,(-.182f,.283f,.162f),
                        (-.09f,.274f,.171f),(.005f,.158f,.135f));
                    Shell(spine,Metal,neck-Z*.039f,Y,Z,12,(-.171f,.285f,.165f),(-.158f,.285f,.167f));
                    for(int s=-1;s<=1;s+=2)
                    {
                        var leg=s>0?B.RightUpperLeg:B.LeftUpperLeg;
                        var knee=P(s>0?B.RightLowerLeg:B.LeftLowerLeg);
                        Shell(leg,Silk,P(leg),knee-P(leg),Z,12,(.032f,.094f,.096f),
                            (.302f,.126f,.119f),(.398f,.141f,.135f));
                        Shell(leg,Metal,P(leg),knee-P(leg),Z,12,(.371f,.14f,.135f),(.384f,.142f,.137f));
                    }
                }
                else
                {
                    Pin(h,Metal,p+Z*.139f+Y*.052f,p+Z*.167f-Y*.062f,.026f,.002f);
                    var a=P(B.Spine)-.194f*Z-.145f*X;
                    var up=(Y+.475f*X-.09f*Z).normalized;
                    Shell(spine,Iron,a,up,Z,14,(0,.062f,.064f),(.52f,.081f,.083f));
                    Shell(spine,Metal,a,up,Z,14,(.461f,.082f,.084f),(.493f,.083f,.085f));
                    for(int i=-2;i<3;i++)
                    {
                        var tail=a+(.697f+.039f*Sin(i*4))*up+X*i*.032f+Z*((i&1)*.041f);
                        Pin(spine,Metal,a+up*.414f,tail,.007f,.005f);
                        Pin(spine,Crest,tail-.102f*up,tail,.007f,.02f);
                    }
                }
            }
        }
    }

    public static class SummitStage
    {
        const string Path="Assets/VfxForge/Stages/Summit/";
        const string Label="VfxForge-SummitStage";
        static Color C(int n)=>new Color32((byte)(n>>16),(byte)(n>>8),(byte)n,255);
        static Material Material(string id,Shader shader) => new Material(shader){name=id};

        [MenuItem("Tools/VfxForge/Build Three Ultimates")]
        public static void BuildCollection()
        {
            Build();
            BuildEffects();
        }
        public static void BuildEffects()
        {
            ZenithBuild.Build();
            IssenBuild.Build();
            PinionBuild.Build();
        }

        [MenuItem("Tools/VfxForge/Build Summit Stages")]
        public static void Build()
        {
            var metal=Shader.Find("VfxForge/DuelStage");
            var env=Shader.Find("VfxForge/Summit");
            if(!env||!metal||ShaderUtil.ShaderHasError(env)||ShaderUtil.ShaderHasError(metal)) throw new InvalidOperationException("Summit shader import");
            TextureCache.EnsureFolder(Path.TrimEnd('/'));
            var rig=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/RefScene/MH/Hero_FullBody.fbx");
            Texture2D Tex(string id)=>AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/summit/Summit"+id+".png");
            var veil=Tex("Veil"); var lode=Tex("Lode");
            if (!veil || !lode || !rig) throw new InvalidOperationException("견본 무대 재료가 없다: Assets/RefScene/MH/Hero_FullBody.fbx(사람형 캐릭터), Assets/VfxForge/Art/IlluGen/summit/SummitVeil.png·SummitLode.png(Samples~/IlluGen/summit.json을 IlluGen으로 내보낸 것). README '견본'");
            Scene scene=EditorSceneManager.NewPreviewScene();
            try
            {
                void Plate(string id,int rgb,int trim,bool heavy=false,bool weapon=false)
                {
                    var m=Material(id,metal);
                    m.EnableKeyword(weapon?"_STEEL":"_PLATE");
                    m.SetColor("_BaseColor",C(rgb));m.SetColor("_Trim",C(trim));m.SetFloat("_Heavy",heavy?1:0);
                    m.SetTexture("_Grain",veil);
                    m=DuelStage.Save(m,Path+id+".mat",Label);
                    if(!weapon) DuelStage.Suit(scene,rig,m,heavy,id,Path,Label);
                }
                Plate("Mage",0x9264ca,0xffdf9b);
                Plate("Ronin",0xbfc9d9,0xffefd1);
                Plate("Archer",0x218d86,0xffdc7a);
                Plate("Guard",0xa03b30,0xdcad77,true);
                Plate("Steel",0x623b33,0xd39656,true,true);
                Plate("Katana",0x8d9abd,0xf5ecdb,false,true);
                Plate("Bow",0xb07926,0xffeb8e,false,true);
                for(int mode=0;mode<3;mode++)
                {
                    string id=new[]{"Zenith","Issen","Pinion"}[mode];
                    var root=new GameObject(id);
                    SceneManager.MoveGameObjectToScene(root,scene);
                    GameObject Child(string name)
                    {
                        var child=new GameObject(name);
                        SceneManager.MoveGameObjectToScene(child,scene);
                        child.transform.SetParent(root.transform,false);
                        return child;
                    }
                    Material Look(string kind,int zone)
                    {
                        var m=Material(id+kind,env);
                        m.SetTexture("_Veil",veil);m.SetTexture("_Lode",lode);
                        m.SetFloat("_Region",mode);m.SetFloat("_Zone",zone);
                        return DuelStage.Save(m,Path+m.name+".mat",Label);
                    }
                    Look("Floor",0);
                    var set=new Set(mode);
                    void MeshObject(Mesh source,string name,int layer)
                    {
                        var go=Child(name);
                        go.AddComponent<MeshFilter>().sharedMesh=DuelStage.Save(source,Path+id+name+".asset",Label);
                        var r=go.AddComponent<MeshRenderer>();
                        r.sharedMaterial=Look(name,layer);
                        r.shadowCastingMode=ShadowCastingMode.Off;
                        r.receiveShadows=false;
                    }
                    MeshObject(set.Sky(),"Vault",1);
                    MeshObject(set.Surround(),"Surround",2);
                    var key=Child("Key").AddComponent<Light>();key.type=LightType.Directional;
                    key.transform.rotation=Quaternion.Euler(34,107,0);
                    key.color=C(new[]{0xb7baf5,0xffc0a1,0xffe1ad}[mode]);key.intensity=1.25f;
                    key.shadows=LightShadows.Soft;key.shadowStrength=.96f;key.shadowBias=.032f;key.shadowNormalBias=.145f;
                    DuelStage.Prefab(root,Path,Label);
                }
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
        // Geometry defines silhouettes and parallax. Sky shading stays directional in all cuts.
        sealed class Set
        {
            readonly int mode;
            readonly System.Random random=new System.Random(3471);
            readonly List<Vector3> p=new List<Vector3>();
            readonly List<Vector4> uv=new List<Vector4>();
            readonly List<int> tri=new List<int>();
            static readonly Vector3 Y=Vector3.up;
            public Set(int mode){this.mode=mode;}
            float Rand(float min,float max)=>Mathf.Lerp(min,max,(float)random.NextDouble());
            static Vector3 D(float a)=>new Vector3(Sin(a),0,Cos(a));
            static Vector3 S(Vector3 z)=>new Vector3(z.z,0,-z.x);
            void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int type,float sway=0)
            {
                int n=p.Count;
                p.Add(a);p.Add(b);p.Add(c);p.Add(d);
                uv.Add(new Vector4(type,0,0,sway));uv.Add(new Vector4(type,1,0,sway));
                uv.Add(new Vector4(type,1,1,sway));uv.Add(new Vector4(type,0,1,sway));
                tri.Add(n);tri.Add(n+1);tri.Add(n+2);tri.Add(n+2);tri.Add(n+3);tri.Add(n);
            }
            Mesh Bake()
            {
                var m=new Mesh{indexFormat=IndexFormat.UInt32};
                m.SetVertices(p);m.SetUVs(0,uv);m.SetTriangles(tri,0);m.RecalculateNormals();m.RecalculateBounds();
                p.Clear();uv.Clear();tri.Clear();return m;
            }
            public Mesh Sky()
            {
                for(int j=0;j<4;j++)
                {
                    var n=D(j*PI/2);var a=170*(n+S(n));var b=170*(n-S(n));
                    Face(a-170*Y,b-170*Y,b+170*Y,a+170*Y,0);
                }
                foreach(int s in new[]{-1,1})
                    Face(new Vector3(-170,170*s,-170),new Vector3(170,170*s,-170),new Vector3(170,170*s,170),new Vector3(-170,170*s,170),0);
                return Bake();
            }
            void Drum(Vector3 a,float h,float r,float end,int type,int steps=8,float angle=0)
            {
                var b=a+Y*h;
                for (int k=0;k<steps;k++)
                {
                    Vector3 u=D(angle+2*PI*k/steps),v=D(angle+2*PI*(k+1)/steps);
                    Face(a+u*r,a+v*r,b+v*end,b+u*end,type);
                }
            }
            void Beam(Vector3 p,Vector3 x,Vector3 y,Vector3 z,int t)
            {
                for(int i=0;i<2;i++)
                {
                    Face(p+x+y-z,p-x+y-z,p-x+y+z,p+x+y+z,t);
                    Face(p+x+y-z,p+x+y+z,p+x-y+z,p+x-y-z,t);
                    Face(p+x+y+z,p-x+y+z,p-x-y+z,p+x-y+z,t);
                    x=-x;z=-z;y=-y;
                }
            }
            void Ring(Vector3 p,Vector3 x,Vector3 y,float r,float thickness,int t)
            {
                for(int k=0;k<96;k++)
                {
                    Vector3 V(float u)=>x*Sin(u*PI/48)+y*Cos(u*PI/48);
                    var a=V(k);var b=V(k+1);
                    Face(p+a*r,p+b*r,p+b*(r+thickness),p+a*(r+thickness),t);
                }
            }
            void Gate(Vector3 p,Vector3 n,float k)
            {
                var x=S(n)*k;var z=n*k;var y=Y*k;
                foreach(int s in new[]{-1,1})
                {
                    Vector3 foot=p+x*(s*2.15f);
                    Drum(foot-y*.94f,6*k,.223f*k,.172f*k,2,10);
                    Drum(foot-y*.94f,2*k,.31f*k,.283f*k,1,10);
                    Drum(foot+y*.86f,.09f*k,.319f*k,.318f*k,3);
                    Drum(foot+y*4.146f,.12f*k,.203f*k,.201f*k,3);
                }
                Beam(p+4.28f*y,x*3.08f,y*.102f,z*.142f,2);
                Beam(p+4.7f*y,x*.293f,y*.4f,z*.07f,3);
                for(int i=0;i<12;i++)
                {
                    Vector3 A(float u)=>p+y*(5.01f+u*u*u*u*.44f)+x*u*3.78f;
                    var a=A(i/6f-1);var b=A((i+1)/6f-1);
                    Beam((a+b)*.5f,(b-a)*.503f,y*.122f,z*.21f,2);
                    Beam((a+b)*.5f+y*.19f,(b-a)*.503f,y*.104f,z*.33f,1);
                    Beam((a+b)*.5f+y*.078f,(b-a)*.503f,y*.012f,z*.34f,3);
                }
            }
            void Pine(Vector3 foot,float height,float azimuth)
            {
                // Irregular whorls with serrated hanging tips. Every branch shares
                // a root at the trunk and a raised crease along its central rib.
                int levels=height>5?10:7;
                float narrow=Rand(.125f,.233f);
                Vector3 tilt=D(azimuth)*Rand(-.04f,.04f);
                Drum(foot-Y*2,height+2,height*.019f,height*.002f,1,6);
                for(int k=0;k<levels;k++)
                {
                    float u=(float)k/levels;
                    var hub=foot+Y*(.264f+.736f*u)*height;
                    float extent=height*(1-.78f*u);
                    for (int j=0;j<7;j++)
                    {
                        float a=j*.8976f+azimuth+Rand(-.23f,.23f)+k*2.4f;
                        var f=D(a);var side=S(f);
                        float len=extent*narrow*Rand(.68f,1.25f);
                        var tip=hub+f*len+Y*(len*Rand(-.38f,.17f))+tilt*extent;
                        var peak=hub+Y*extent*.155f;
                        var vein=Vector3.Lerp(hub,tip,.75f)+Y*.019f*extent;
                        foreach(float s in new[]{-1f,1f})
                        {
                            var edge=Vector3.Lerp(hub,tip,.58f)+s*side*len*.39f-Y*extent*.048f;
                            Face(peak,hub,edge,vein,5);
                            Face(peak,vein,tip,edge,6);
                        }
                    }
                }
                Drum(foot+Y*height*.92f,.145f*height,.04f*height,.0001f,5,6);
            }
            public Mesh Surround()
            {
                // Four ranges of serrated mountains, each displaced by its own camera parallax.
                for(int l=0;l<4;l++)
                {
                    float r=26+l*18;
                    Vector3 Peak(int i,float y)
                    {
                        float a=PI*2*(i%147)/147;
                        float h=2.1f+l*1.92f+2*Sin(7*a+l)+3.3f*Sin(4*a+2*l)+.79f*Sin(39*a)+.41f*Cos(109*a+l);
                        return D(a)*(r+2*Sin(19*a+l))+Y*(y==0?h:y);
                    }
                    for(int i=0;i<147;i++)Face(Peak(i,-9),Peak(i+1,-9),Peak(i+1,0),Peak(i,0),10+l);
                }
                if(mode==0)
                {
                    // Broken orbital colonnade and a brass armillary sphere above every fourth pier.
                    for(int j=0;j<24;j++)
                    {
                        float a=(j+.43f)*PI/12;
                        Vector3 z=D(a),x=S(z),b=19*z;
                        float h=j%4==0?7.2f:Rand(1.4f,5.4f);
                        Drum(b-Y*2,h+2,.66f,.42f,1);
                        Drum(b+Y*(h-.34f),.11f,.52f,.51f,3);
                        Drum(b+Y*h,.68f,.44f,.012f,3,4,a);
                        Beam(b+Y*(h*.5f)-z*.59f,x*.034f,Y*h*.38f,z*.046f,4);
                        if(j%4!=0)continue;
                        var c=b+Y*9.88f;
                        Ring(c,x,Y,2.2f,.13f,3);Ring(c,x,.82f*z+.57f*Y,2.44f,.08f,3);
                        Ring(c,x,Y,1.62f,.026f,4);Ring(c,z,Y,1.68f,.09f,3);
                        Drum(c-Y*.88f,1.76f,.56f,.022f,4,6);
                    }
                    Ring(Y*7.6f,Vector3.forward,Vector3.right,19,.58f,3);
                    Ring(Y*7.43f,Vector3.forward,Vector3.right,19,.067f,4);
                }
                if(mode==1)
                {
                    for(int j=0;j<9;j++)
                    {
                        float a=4.88f+2*PI*(j+.5f)/9;var d=D(a);
                        Gate(18*d,d,1.17f);Gate(26*d,d,1.35f);
                    }
                    for(int j=0;j<64;j++)
                    {
                        var p=D(j*PI/32)*15;
                        Drum(p-Y,.98f,.115f,.13f,1);
                        Drum(p,.351f,.135f,.135f,4);Drum(p+.35f*Y,.12f,.279f,.04f,1);
                    }
                }
                if(mode==2 || mode==1)
                {
                    for(int j=0;j<(mode==2?208:82);j++)
                    {
                        float a=Rand(0,PI*2),r=Rand(mode==2?15:27,49);
                        var p=D(a)*r;
                        float h=Rand(3.8f,11.4f)+1.83f*Sin(5*a);
                        if(mode==2) h*=.43f+.68f*Abs(Cos(2*a+.4f));
                        Pine(p,h,a);
                    }
                }
                for(int j=0;j<56;j++)
                {
                    float a=PI*j/28;
                    var d=D(a);var x=S(d);var p=d*(mode==1?16:14);
                    Beam(p-Y*.54f,x*.811f,Y*.66f,d*.366f,1);
                    Beam(p+.11f*Y,x*.803f,Y*.024f,d*.394f,3);
                }
                return Bake();
            }
        }
    }
}
