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
    /// Build a jointed stone hand from the existing IlluGen profiles.
    public static class ZenithBuild
    {
        const string Root="Assets/VfxForge/Art/IlluGen/zenith/";
        const string Label="VfxForge-Zenith";

        [MenuItem("Tools/VfxForge/Build Zenith")]
        public static void Build()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            if(!AssetDatabase.IsValidFolder(Root.TrimEnd('/')))
                AssetDatabase.CreateFolder("Assets/VfxForge/Art/IlluGen","zenith");
            var scene=EditorSceneManager.NewPreviewScene();
            try { new Assembly(scene).Create(); AssetDatabase.SaveAssets(); }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        sealed class Assembly
        {
            readonly Scene scene;
            readonly Dictionary<string,Mesh> parts=new Dictionary<string,Mesh>();
            readonly Dictionary<int,Material> mats=new Dictionary<int,Material>();
            readonly List<ZenithMotion.Part> list=new List<ZenithMotion.Part>();
            const string Src="Assets/VfxForge/Art/IlluGen/";
            public Assembly(Scene inScene)
            {
                scene=inScene;
                var shader=Shader.Find("VfxForge/Zenith");
                if(!shader||ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Zenith shader failed");
                foreach(var key in new[]{"Basalt","Scarp","Shale"}) ReadMesh(key,Src+"sunder/Sunder"+key);
                ReadMesh("Band",Src+"escapement/ClockBezel");
                ReadMesh("Disc",Src+"escapement/ClockPlate");
                ReadMesh("Eye",Src+"leviathan/Eye");
                for(int i=0;i<2;i++)
                {
                    var path=Root+(i==0?"ZenithStone":"ZenithLight")+".mat";
                    var mat=Existing(path) as Material;
                    if(!mat)
                    {
                        mat=new Material(shader);
                        AssetDatabase.CreateAsset(mat,path);
                        AssetDatabase.SetLabels(mat,new[]{Label});
                    }
                    mat.shader=shader;
                    mat.SetTexture("_Rock",Map("sunder/SunderStrata"));
                    mat.SetTexture("_Vein",Map("leviathan/SeaCaustic"));
                    mat.SetTexture("_Gold",Map("escapement/ClockGuilloche"));
                    mat.SetTexture("_Salt",Map("leviathan/SaltFlow"));
                    mat.SetInt("_Dst",i);
                    mat.SetInt("_Write",1-i);
                    mat.renderQueue=i==0?2000:3020;
                    EditorUtility.SetDirty(mat);
                    mats.Add(i,mat);
                }
            }
            static Texture2D Map(string name)
            {
                var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(Src+name+".png");
                if(!tex) throw new InvalidOperationException(name);
                return tex;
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
            Transform Group(string name,Transform parent=null)
            {
                var go=new GameObject(name);
                SceneManager.MoveGameObjectToScene(go,scene);
                if(parent) go.transform.SetParent(parent,false);
                return go.transform;
            }

            Transform root;
            static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
            void Add(string key,int kind,Vector3 pos,Vector3 size,float phase,Vector3 angle=default,int digit=-1,int link=0)
            {
                var part=Group(key+" "+list.Count,root);
                var mesh=parts[key];
                part.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                var skin=part.gameObject.AddComponent<MeshRenderer>();
                skin.sharedMaterial=mats[kind==3||kind==5?1:0];
                skin.receiveShadows=false;
                skin.shadowCastingMode=ShadowCastingMode.Off;
                var ext=mesh.bounds.size;
                list.Add(new ZenithMotion.Part{skin=skin,kind=kind,pos=pos,phase=phase,digit=digit,link=link,
                    scale=V(size.x/ext.x,size.y/ext.y,size.z/ext.z),rot=Quaternion.Euler(angle)});
            }
            void Hand()
            {
                Add("Basalt",0,V(0,-.04f,-.05f),V(3.57f,3.33f,1.22f),.19f);
                for(int i=-1;i<=1;i+=2)
                {
                    Add("Scarp",0,V(i*1.18f,-.04f,0),V(1.39f,2.81f,1.16f),.28f+i*.081f,V(0,0,-i*12));
                    Add("Band",1,V(0,0,i*.669f),V(1.81f,.174f,1.81f),.66f,V(90,0,0));
                    Add("Eye",2,V(0,0,i*.654f),V(1.426f,1.426f,.577f),.27f);
                }
                Add("Basalt",0,V(0,-1.69f,0),V(2.23f,1.78f,1.34f),.031f);
                Add("Band",1,V(0,-1.69f,0),V(2.68f,.543f,1.86f),.16f);
                Add("Band",1,V(0,-2.1f,0),V(2.4f,.114f,1.65f),.21f);
                for(int d=0;d<5;d++) for(int j=0;j<3;j++)
                {
                    float w=(d==3?.681f:d==4?.928f:.861f)*(1-j*.077f);
                    float h=ZenithMotion.DigitLength(d,j);
                    float phi=.294f+.085f*d+.137f*j;
                    Add(j==1?"Shale":"Basalt",0,Vector3.zero,V(w,h*1.24f,w*.998f),phi,default,d,j);
                    Add("Band",1,Vector3.zero,V(w*.949f,.151f,w*.983f),phi,default,d,j);
                }
                Add("Disc",3,V(0,.016f,1.16f),V(10.84f,.017f,10.84f),0);
                Add("Disc",3,V(0,.042f,1.16f),V(19.61f,.021f,19.61f),.31f);
                Add("Disc",3,V(0,.063f,1.16f),V(14.17f,.013f,14.17f),.79f);
                Add("Eye",5,Vector3.zero,V(4.97f,1,4.97f),.43f);
                for(int j=0;j<19;j++)
                {
                    float a=j*360f/19;
                    float f=(j*37%23)/23f;
                    float r=3.53f+f*.815f;
                    Add(j%2==0?"Shale":"Scarp",4,V(r*Mathf.Sin(a*Mathf.Deg2Rad),-.8f,1.16f+r*Mathf.Cos(a*Mathf.Deg2Rad)),
                        V(.89f+f*.45f,1.25f,1.7f),f,V(0,a,0));
                }
            }
            void Save(bool focus)
            {
                list.Clear();
                string key=focus?"ZenithFocus":"ZenithPalm";
                string path=Root+key+".prefab";
                Existing(path);
                root=Group(key);
                if(focus)
                {
                    Add("Eye",2,Vector3.zero,Vector3.one*.243f,.387f);
                    Add("Band",1,Vector3.zero,V(.476f,.047f,.476f),.53f);
                }
                else Hand();
                var pose=root.gameObject.AddComponent<ZenithMotion>();
                pose.focus=focus;
                pose.parts=list.ToArray();
                pose.Sample(0);
                var prefab=PrefabUtility.SaveAsPrefabAsset(root.gameObject,path);
                if(!prefab) throw new InvalidOperationException(path);
                AssetDatabase.SetLabels(prefab,new[]{Label});
                Object.DestroyImmediate(root.gameObject);
            }
            public void Create(){ Save(false); Save(true); }
        }
    }
}
