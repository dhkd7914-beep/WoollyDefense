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
    /// Assemble the IlluGen duel ribbons and the existing fracture profiles.
    public static class EmberBuild
    {
        const string Root="Assets/VfxForge/Art/IlluGen/duel/";
        const string Label="VfxForge-Ember";

        [MenuItem("Tools/VfxForge/Build Ember")]
        public static void Build()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var scene=EditorSceneManager.NewPreviewScene();
            try { new Assembly(scene).Create(); AssetDatabase.SaveAssets(); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        sealed class Assembly
        {
            readonly Scene scene;
            readonly Dictionary<string,Mesh> parts=new Dictionary<string,Mesh>();
            readonly Dictionary<int,Material> mats=new Dictionary<int,Material>();
            readonly List<Renderer> marks=new List<Renderer>();
            const string Stone="Assets/VfxForge/Art/IlluGen/sunder/Sunder";
            readonly Texture2D heat,cinder,lava;
            readonly Shader shader;
            static Texture2D ReadMap(string path)
            {
                var t=AssetDatabase.LoadAssetAtPath<Texture2D>(path+".png");
                if(!t) throw new InvalidOperationException("Missing IlluGen texture "+path);
                return t;
            }

            public Assembly(Scene inScene)
            {
                scene=inScene;
                shader=Shader.Find("VfxForge/Ember");
                if(!shader || ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("Ember shader failed");
                heat=ReadMap(Root+"EmberGlow");
                cinder=ReadMap(Root+"EmberCinder");
                lava=ReadMap(Stone+"Molten");
                foreach(var name in new[]{"Basalt","Scarp","Shale"}) ReadMesh(name,Stone+name);
                foreach(var name in new[]{"Ribbon","Lip","Road","Brand","Tongue"}) ReadMesh(name,Root+"Ember"+name);
            }
            void ReadMesh(string name,string path)
            {
                var obj=AssetDatabase.LoadAssetAtPath<GameObject>(path+".obj");
                var fs=obj ? obj.GetComponentsInChildren<MeshFilter>(true) : null;
                if(fs==null || fs.Length!=1 || !fs[0].sharedMesh)
                    throw new InvalidOperationException("Expected one IlluGen mesh at "+path);
                parts.Add(name,fs[0].sharedMesh);
            }

            static Object Existing(string path)
            {
                var old=AssetDatabase.LoadMainAssetAtPath(path);
                if(old && Array.IndexOf(AssetDatabase.GetLabels(old),Label)<0)
                    throw new InvalidOperationException("Refusing to overwrite unrelated asset at "+path);
                return old;
            }
            void Paint(string name,int mode)
            {
                string path=Root+"Ember"+name+".mat";
                var old=Existing(path) as Material;
                var m=new Material(shader){name=name};
                m.SetFloat("_Mode",mode);
                m.SetTexture("_Lava",lava);
                m.SetTexture("_Heat",heat);
                m.SetTexture("_Cinder",cinder);
                string shape=mode==4 ? "Lip" : mode==6 ? "Brand" : mode==7 ? "Tongue" :
                    (mode==1 || mode==2) ? "Road" : "Ribbon";
                var b=parts[shape].bounds;
                m.SetFloat("_Unit",1/Mathf.Max(.00001f,b.extents.x));
                m.SetFloat("_Side",b.center.z<0 ? -1:1);
                m.SetInt("_Dst",mode==0 ? (int)BlendMode.Zero : (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_Write",mode==0 ? 1 : 0);
                m.renderQueue=mode==0 ? 2000 : 3010+mode;
                if(old)
                {
                    EditorUtility.CopySerialized(m,old);
                    Object.DestroyImmediate(m);
                    EditorUtility.SetDirty(old);
                    m=old;
                }
                else
                {
                    AssetDatabase.CreateAsset(m,path);
                    AssetDatabase.SetLabels(m,new[]{Label});
                }
                mats.Add(mode,m);
            }
            Transform Group(string name,Transform parent=null)
            {
                var go=new GameObject(name);
                SceneManager.MoveGameObjectToScene(go,scene);
                if(parent) go.transform.SetParent(parent,false);
                return go.transform;
            }
            Renderer Part(string name,Transform parent,int mode,Vector3 size,Quaternion rot,Vector3 at)
            {
                var mesh=parts[name];
                var tr=Group(name+" "+mats[mode].name,parent);
                var ext=mesh.bounds.size;
                tr.localRotation=rot;
                tr.localPosition=at;
                tr.localScale=new Vector3(size.x/ext.x, ext.y<.00001f ? size.x/ext.x : size.y/ext.y,size.z/ext.z);
                tr.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                var mr=tr.gameObject.AddComponent<MeshRenderer>();
                mr.sharedMaterial=mats[mode];
                mr.shadowCastingMode=ShadowCastingMode.Off;
                mr.receiveShadows=false;
                mr.lightProbeUsage=LightProbeUsage.Off;
                mr.reflectionProbeUsage=ReflectionProbeUsage.Off;
                if(mode!=0) marks.Add(mr);
                return mr;
            }
            void Ground(EmberMotion motion,bool dash)
            {
                var a=motion.root;
                float length=dash ? 3.3f:4;
                var q=Quaternion.Euler(0,-90,0);
                Part("Road",a,dash ? 2:1,new Vector3(length,1,dash ? 1.22f:1.85f),
                    q,new Vector3(0,.029f,length*.5f));
                if(dash) return;

                // Two broken low banks, with gaps at the initial contact and no loose fragments.
                float[] levels={.218f,.41f,.527f,.264f,.355f,.276f,.182f,.343f,.194f,.414f,.282f,.155f};
                var names=new[]{"Scarp","Shale","Basalt"};
                motion.rocks=new EmberMotion.Ridge[levels.Length];
                for(int j=0;j<levels.Length;j++)
                {
                    float side=j%2==0 ? -1:1;
                    float z=.279f+.61f*(j/2)+.17f*(j%2)+.064f*Mathf.Sin(8.17f*j);
                    float h=levels[j];
                    var r=Part(names[(j*5)%3],a,0,new Vector3(.34f+.32f*h,h,.64f+.36f*h),
                        Quaternion.identity,Vector3.zero);
                    motion.rocks[j]=new EmberMotion.Ridge{stone=r,start=.012f+z*.064f,height=h,
                        x=side*(.213f+.022f*(j%5)+z*.043f),z=z,yaw=51f*j,bank=18+((j*17)%26)};
                }
            }
            void Arc(Transform a,string type,int mode,float radius,float tilt,float roll)
            {
                var b=parts[type].bounds;
                float k=radius/Mathf.Max(Mathf.Abs(b.min.z),Mathf.Abs(b.max.z));
                var pose=Quaternion.Euler(tilt,0,roll)*Quaternion.Euler(0,b.center.z<0 ? 180:0,0);
                Part(type,a,mode,b.size*k,pose,Vector3.zero);
            }
            void Sweep(Transform a)
            {
                Arc(a,"Ribbon",3,2.324f,0,3.7f);
                Arc(a,"Lip",4,2.297f,0,3.7f);
                Arc(a,"Ribbon",5,2.249f,0,3.7f);
            }
            void Mark(Transform a,Vector3 axis,float length,float width)
            {
                var q=Quaternion.FromToRotation(Vector3.right,axis.normalized);
                Part("Brand",a,6,new Vector3(length,width,width),q,Vector3.zero);
                if(parts["Brand"].bounds.size.y<.0001f)
                    Part("Brand",a,6,new Vector3(length,width,width),q*Quaternion.Euler(90,0,0),Vector3.zero);
            }
            void Impact(Transform a,bool heavy)
            {
                var d=heavy ? new Vector3(.097f,1,-.139f) : new Vector3(.35f,.25f,1);
                Mark(a,d,heavy ? 2.4f:1.364f,heavy ? .114f:.074f);
                Mark(a,new Vector3(1,-.262f,.31f),heavy ? 1.373f:.763f,heavy ? .092f:.056f);
                Mark(a,new Vector3(-.16f,.413f,1),heavy ? 1.445f:.811f,.053f);
                // Short, continuous fire cuffs. Both terminate at the struck point.
                for(int i=0;i<2;i++)
                {
                    float side=i==0?1:-1;
                    var axis=heavy ? new Vector3(.35f*side,.89f,.57f*side) : new Vector3(.32f,.255f*side,side);
                    var q=Quaternion.FromToRotation(Vector3.right,axis.normalized)*Quaternion.Euler(73,0,0);
                    float h=heavy ? .855f : .456f;
                    Part("Tongue",a,7,new Vector3(h,.047f,h*.622f),q,axis.normalized*h*.241f);
                }
            }
            public void Create()
            {
                Paint("Basalt",0); Paint("Breach",1); Paint("Skid",2); Paint("Arc",3);
                Paint("Lip",4); Paint("Crown",5); Paint("Steel",6); Paint("Wick",7);
                foreach(EmberMotion.Move move in Enum.GetValues(typeof(EmberMotion.Move)))
                {
                    marks.Clear();
                    string path=Root+"Ember"+move+".prefab";
                    Existing(path);
                    var root=Group("Ember"+move);
                    var fx=root.gameObject.AddComponent<EmberMotion>();
                    fx.root=Group("Strike",root);
                    fx.move=move;
                    if(move==EmberMotion.Move.Fault || move==EmberMotion.Move.Dash)
                        Ground(fx,move==EmberMotion.Move.Dash);
                    else if(move==EmberMotion.Move.Sweep) Sweep(fx.root);
                    else Impact(fx.root,move==EmberMotion.Move.Break);
                    fx.skins=marks.ToArray();
                    fx.Sample(0);
                    var prefab=PrefabUtility.SaveAsPrefabAsset(root.gameObject,path);
                    if(!prefab) throw new InvalidOperationException("Unable to save "+path);
                    AssetDatabase.SetLabels(prefab,new[]{Label});
                    Object.DestroyImmediate(root.gameObject);
                }
            }
        }
    }
}
