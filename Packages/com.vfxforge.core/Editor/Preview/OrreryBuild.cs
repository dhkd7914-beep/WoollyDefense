using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace VfxForge.Editor
{
    public static class OrreryBuild
    {
        public const string Folder="Assets/VfxForge/Art/Orrery/";
        // Colour is a material index and a secondary roughness weight.
        const int Iron=0,Brass=1,Gold=2,Glaze=3,Glass=4,Steel=5,Ink=6;
        static Vector3 V(float x,float y,float z=0)=>new Vector3(x,y,z);
        static Vector3 R(float a,float r,float z=0)=>V(Mathf.Cos(a)*r,Mathf.Sin(a)*r,z);

        sealed class Solid
        {
            readonly List<Vector3> v=new List<Vector3>();
            readonly List<Vector2> uv=new List<Vector2>();
            readonly List<int> idx=new List<int>();
            public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int material)
            {
                int n=v.Count;
                v.Add(a);v.Add(b);v.Add(c);v.Add(d);
                for(int k=0;k<4;k++)uv.Add(new Vector2(material,k==0||k==3?0:1));
                idx.Add(n);idx.Add(n+1);idx.Add(n+2);
                idx.Add(n);idx.Add(n+2);idx.Add(n+3);
            }
            public void Prism(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float depth,int material)
            {
                Vector3 z=Vector3.forward*(depth*.5f);
                Quad(a-z,b-z,c-z,d-z,material);Quad(d+z,c+z,b+z,a+z,material);
                int side=material==Gold?Brass:material==Glass?Glaze:Iron;
                Quad(a-z,a+z,b+z,b-z,side);Quad(b-z,b+z,c+z,c-z,side);
                Quad(c-z,c+z,d+z,d-z,side);Quad(d-z,d+z,a+z,a-z,side);
            }
            public void Bar(Vector3 a,Vector3 b,float w,float depth,int material)
            {
                var n=Vector3.Cross(Vector3.forward,b-a).normalized*w*.5f;
                Prism(a-n,a+n,b+n,b-n,depth,material);
            }
            public void Ring(Vector3 pivot,float r,float w,float depth,int material,int n=36)
            {
                for(int i=0;i<n;i++)
                {
                    float a=2*Mathf.PI*i/n,b=2*Mathf.PI*(i+1)/n;
                    var m=pivot+R(a,r);var p=pivot+R(b,r);
                    var j=pivot+R(a,r-w);var k=pivot+R(b,r-w);
                    var z=Vector3.forward*(depth*.5f);
                    Quad(m-z,p-z,k-z,j-z,material);Quad(j+z,k+z,p+z,m+z,material);
                    Quad(m+z,p+z,p-z,m-z,Brass);Quad(j-z,k-z,k+z,j+z,Iron);
                }
            }
            public Mesh Finish()
            {
                Mesh m=new Mesh();m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(idx,0);
                m.RecalculateNormals();m.RecalculateBounds();return m;
            }
        }

        static Solid Gear(float radius,int teeth)
        {
            var g=new Solid();
            float r=radius;
            g.Ring(Vector3.zero,r*.925f,r*.213f,.083f,Brass,teeth*2);
            g.Ring(V(0,0,-.045f),r*.842f,r*.061f,.008f,Gold,teeth*2);
            g.Ring(Vector3.zero,r*.329f,r*.201f,.122f,Steel,18);
            g.Ring(V(0,0,-.072f),r*.218f,r*.217f,.04f,Glass,10);
            for(int i=0;i<teeth;i++)
            {
                float a=i*2*Mathf.PI/teeth;
                g.Bar(R(a,r*.879f),R(a,r*1.032f),r*2.59f/teeth,.074f,Gold);
                if(i%2==0)g.Bar(R(a,.276f*r),R(a+.26f,r*.761f),r*.096f,.06f,Brass);
            }
            return g;
        }
        static Solid Bridge(float length,float height)
        {
            var s=new Solid();var u=V(.01f,0);var v=V(length,0);
            var crown=V(length*.571f,height);
            s.Bar(u,crown,.085f,.115f,Brass);s.Bar(crown,v,.076f,.115f,Gold);
            s.Bar(u,v,.067f,.16f,Iron);
            s.Bar(V(.079f,0,-.084f),V(length-.048f,0,-.084f),.013f,.008f,Glass);
            s.Bar(V(.235f*length,.008f),crown,.036f,.044f,Steel);
            s.Bar(V(.868f*length,.007f),crown,.036f,.044f,Steel);
            s.Prism(V(.037f,.052f,-.066f),V(length*.568f,height+.053f,-.066f),
                V(.722f*length,height*.68f,-.066f),V(length*.517f,height-.058f,-.066f),.036f,Glaze);
            s.Ring(crown,.064f,.038f,.174f,Gold,12);
            s.Ring(V(length,0,.015f),.186f,.047f,.149f,Steel,26);
            return s;
        }
        static Solid Piston(bool rod)
        {
            var s=new Solid();
            s.Bar(Vector3.zero,V(1,0),rod?.026f:.079f,rod?.032f:.094f,rod?Steel:Brass);
            s.Ring(Vector3.zero,rod?.037f:.092f,rod?.023f:.048f,.127f,Gold,12);
            if(!rod)
            {
                s.Bar(V(.142f,0),V(.831f,0),.091f,.103f,Iron);
                for(int i=0;i<4;i++)s.Bar(V(.733f+.07f*i,0),V(.765f+.07f*i,0),.112f,.123f,Gold);
                s.Bar(V(.192f,0,-.057f),V(.649f,0,-.057f),.026f,.009f,Glass);
            }
            return s;
        }
        static Solid Plate(float length,float w,int id)
        {
            var p=new Solid();
            float arch=(id%2==0?.194f:.118f)*length;
            var tip=V(length,arch*.41f,-.023f);
            var bend=V(length*.617f,arch);
            var a=V(.015f,.009f);var b=V(length*.27f,-w*.58f);var c=V(length*.76f,arch*.51f-w*.35f);
            p.Bar(a,bend,.052f,.086f,Brass);
            p.Bar(bend,tip,.041f,.06f,Gold);
            p.Bar(a,b,.032f,.062f,Steel);
            p.Bar(b,c,.028f,.05f,Brass);p.Bar(c,tip,.019f,.048f,Gold);
            p.Bar(b,bend,.033f,.058f,Brass);
            p.Bar(V(b.x+.134f,b.y+.034f),V(bend.x+.136f,bend.y-.034f),.014f,.053f,Steel);
            // Open truss in the centre, deep enamel on the leading and trailing rails.
            p.Prism(V(.044f,.029f,-.046f),V(.36f*length,arch*.96f,-.046f),
                V(bend.x,bend.y+.019f,-.046f),V(.26f*length,arch*.23f,-.046f),.029f,Glaze);
            p.Prism(bend,V(bend.x+.062f,bend.y-.062f),c,tip,.044f,id==2?Steel:Glaze);
            p.Prism(b,V(length*.451f,-w*.864f),V(c.x,c.y-.026f),V(length*.392f,-w*.401f),.062f,id%3==0?Glaze:Iron);
            p.Bar(V(.093f,.047f,-.072f),V(length*.343f,arch*.831f,-.072f),.019f,.008f,Glass);
            p.Ring(bend+V(0,0,-.061f),.053f,.039f,.057f,Gold,10);
            p.Bar(V(c.x,c.y,-.041f),tip+V(0,0,-.034f),.011f,.014f,Glass);
            p.Ring(a,.113f,.041f,.139f,Brass,16);
            return p;
        }
        static Solid Clock(int part)
        {
            var s=new Solid();
            if(part==0)
            {
                s.Ring(Vector3.zero,.471f,.046f,.109f,Gold,56);
                s.Ring(Vector3.zero,.403f,.026f,.133f,Iron,52);
                for(int i=0;i<36;i++)
                {
                    float a=i*Mathf.PI/18;
                    s.Bar(R(a,.418f,-.066f),R(a,i%3==0?.546f:.469f,-.066f),i%3==0?.026f:.014f,.035f,i%3==0?Gold:Steel);
                }
            }
            else if(part==1)
            {
                s.Ring(Vector3.zero,.672f,.025f,.038f,Gold,64);
                s.Ring(Vector3.zero,.638f,.012f,.019f,Steel,64);
                s.Ring(V(.659f,0),.092f,.082f,.11f,Glass,16);
                s.Ring(V(-.659f,0),.067f,.065f,.069f,Brass,16);
            }
            else if(part==2)
            {
                for(int i=0;i<4;i++)
                {
                    float a=i*Mathf.PI*.5f;
                    s.Prism(R(a,.118f),R(a+.39f,.259f),R(a,i%2==0?.596f:.373f),R(a-.391f,.259f),.093f,Gold);
                    s.Bar(R(a,.204f,-.057f),R(a,.34f,-.057f),.042f,.028f,Ink);
                }
            }
            else
            {
                for(int i=0;i<10;i++)
                {
                    float a=i*Mathf.PI/5,b=a+Mathf.PI/5;
                    var p=V(.184f*Mathf.Cos(a),0,.184f*Mathf.Sin(a));
                    var q=V(.184f*Mathf.Cos(b),0,.184f*Mathf.Sin(b));
                    s.Quad(p,q,V(0,.315f),V(0,.315f),i%2==0?Glass:Glaze);
                    s.Quad(p,q,V(0,-.364f),V(0,-.364f),i%2==0?Glaze:Glass);
                }
            }
            return s;
        }

        [MenuItem("Tools/VfxForge/Build Orrery")]
        public static void Build()
        {
            var shader=Shader.Find("VfxForge/Orrery");
            if(!shader || ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("Invalid Orrery shader");
            var scene=EditorSceneManager.NewPreviewScene();
            var transient=new List<Object>();
            try
            {
                TextureCache.EnsureFolder(Folder.TrimEnd('/'));
                using var batch=new GeneratedAssetBatch("VfxForge-Orrery");
                var paint=new Material(shader);transient.Add(paint);
                var mat=batch.Save(paint,Folder+"Mechanism.mat");
                var root=new GameObject("Orrery");SceneManager.MoveGameObjectToScene(root,scene);
                var m=root.AddComponent<OrreryMotion>();
                var saved=new Dictionary<string,Mesh>();
                Transform Node(Transform parent,string name,string key=null,Func<Solid> build=null,Vector3 offset=default)
                {
                    var go=new GameObject(name);SceneManager.MoveGameObjectToScene(go,scene);
                    var tr=go.transform;tr.SetParent(parent,false);tr.localPosition=offset;
                    if (key==null)return tr;
                    if (!saved.TryGetValue(key,out var mesh))
                    {
                        var tmp=build().Finish();transient.Add(tmp);
                        mesh=batch.Save(tmp,Folder+key+".asset");saved.Add(key,mesh);
                    }
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;
                    var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=mat;r.shadowCastingMode=ShadowCastingMode.Off;
                    r.receiveShadows=false;r.lightProbeUsage=LightProbeUsage.Off;r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                    return tr;
                }
                m.carriage=Node(root.transform,"Carriage");
                m.dial=Node(m.carriage,"Dial","Dial",()=>Clock(0),V(0,0,-.187f));
                m.cage=Node(m.carriage,"Ecliptic","Ecliptic",()=>Clock(1),V(0,0,-.091f));
                m.spindle=Node(m.carriage,"Compass","Compass",()=>Clock(2),V(0,0,-.255f));
                m.lens=Node(m.carriage,"Lens","Lens",()=>Clock(3),V(0,0,-.452f));
                float[] spans={1.812f,1.671f,1.734f,1.478f,1.524f,1.343f};
                OrreryMotion.Arm Half(string title)
                {
                    var h=new OrreryMotion.Arm();
                    h.chassis=Node(m.carriage,title);
                    h.shoulder=Node(h.chassis,"Humerus","Bridge",()=>Bridge(1.113f,.246f));
                    h.forearm=Node(h.shoulder,"Forearm","BridgeB",()=>Bridge(.928f,.22f),V(1.113f,0,.116f));
                    h.wrist=Node(h.forearm,"Wrist","Strut",()=>Bridge(.526f,.128f),V(.928f,0,.11f));
                    h.drive=Node(h.shoulder,"Escapement","Drive",()=>Gear(.241f,16),V(0,0,-.184f));
                    h.wheel=Node(h.forearm,"Wheel","Wheel",()=>Gear(.248f,16),V(0,0,-.319f));
                    h.pinion=Node(h.forearm,"Pinion","Pinion",()=>Gear(.124f,8),V(.363f,0,-.319f));
                    Node(h.wrist,"Boss","Drive",null,V(0,0,-.347f));
                    h.barrel=Node(h.chassis,"Piston","Barrel",()=>Piston(false));
                    h.rod=Node(h.chassis,"Rod","Rod",()=>Piston(true));
                    h.plates=new Transform[6];
                    for(int i=0;i<6;i++)
                    {
                        var host=i<4?h.wrist:i==4?h.forearm:h.shoulder;
                        var origin=i<4?V(.457f-.138f*i,0,-.064f*i):i==4?V(.526f,0,.035f):V(.84f,0,.019f);
                        h.plates[i]=Node(host,"Plate"+i,"Plate"+i,()=>Plate(spans[i],.226f+.013f*i,i),origin);
                    }
                    return h;
                }
                m.left=Half("Port");m.right=Half("Starboard");m.skins=root.GetComponentsInChildren<MeshRenderer>(true);
                foreach(var finish in new[]{OrreryMotion.Finish.Enamel,OrreryMotion.Finish.Silhouette,OrreryMotion.Finish.Value})
                {
                    m.finish=finish;root.name=finish==OrreryMotion.Finish.Enamel?"Orrery":finish==OrreryMotion.Finish.Value?"OrreryGray":"OrrerySil";
                    m.Sample(1.302f);batch.Prefab(root,Folder);
                }
                batch.Commit();AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var o in transient)if(o && !AssetDatabase.Contains(o)) Object.DestroyImmediate(o);
            }
        }
    }
}
