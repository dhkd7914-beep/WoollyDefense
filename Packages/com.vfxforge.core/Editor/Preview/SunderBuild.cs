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
    /// Assemble the six OBJ sweeps and stone profiles exported by Samples~/IlluGen/sunder.json.
    public static class SunderBuild
    {
        const string Root="Assets/VfxForge/Art/IlluGen/sunder/";
        const string Label="VfxForge-Sunder";

        [MenuItem("Tools/VfxForge/Build Sunder")]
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
            readonly Texture2D molten,strata,blade;
            readonly Shader shader;

            static Texture2D Texture(string s)
            {
                string path=Root+"Sunder"+s+".png";
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path)
                    ?? throw new InvalidOperationException("Missing IlluGen export "+path);
            }

            public Assembly(Scene inScene)
            {
                scene=inScene;
                shader=Shader.Find("VfxForge/Sunder");
                if(!shader || ShaderUtil.ShaderHasError(shader))
                    throw new InvalidOperationException("Sunder shader failed");
                molten=Texture("Molten"); strata=Texture("Strata"); blade=Texture("Blade");
                foreach(string name in new[]{"Basalt","Scarp","Shale","Crescent","Seam","Glint"})
                {
                    string path=Root+"Sunder"+name+".obj";
                    var obj=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    var fs=obj ? obj.GetComponentsInChildren<MeshFilter>(true) : null;
                    if(fs==null || fs.Length!=1 || !fs[0].sharedMesh)
                        throw new InvalidOperationException("Expected one mesh in "+path);
                    parts.Add(name,fs[0].sharedMesh);
                }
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
                string path=Root+name+".mat";
                var old=Existing(path) as Material;
                var m=new Material(shader){name=name};
                m.SetFloat("_Mode",mode);
                m.SetTexture("_Molten",molten);
                m.SetTexture("_Strata",strata);
                m.SetTexture("_Blade",blade);
                m.SetInt("_Dst",mode==0 ? (int)BlendMode.Zero : (int)BlendMode.One);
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
                tr.localScale=new Vector3(size.x/ext.x, ext.y<.00001f ? 1 : size.y/ext.y,size.z/ext.z);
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
            void Fracture(SunderMotion fx)
            {
                var list=new List<SunderMotion.Slab>();
                // Asymmetric pairs share a widening spine. Outer shelves roll out after the first ridge.
                float[] crowns={.45f,1.67f,1.03f,2.641f,1.31f,2.93f,1.33f,2.82f,1.46f};
                float[] slopes={1.1f,.736f,1.263f,.821f,1.739f,.925f,2.409f,1.08f,.745f};
                float[] widths={.993f,.866f,1.74f,1.063f,1.094f,1.47f,.842f,1.151f,1.42f};
                float[] gash={-.108f,.021f,.105f,.018f,-.18f,-.04f,.284f,-.182f,.056f};
                string[] shape={"Basalt","Scarp","Shale"};
                for(int i=0;i<crowns.Length;i++)
                for(int bank=0;bank<2;bank++)
                for(int layer=0;layer<2;layer++)
                {
                    int s=bank==0 ? -1:1;
                    if(layer==1 && (i+bank)%4==1) continue;
                    int pattern=(i*5+bank*3+layer*7)%9;
                    float z=i*.754f-.186f+.237f*bank+.159f*layer+gash[pattern];
                    float x=.42f+.029f*i+(i>1 && i<6 ? .395f : .064f)+layer*.69f+gash[pattern]*s;
                    float h=bank==0 ? crowns[i]*1.29f : slopes[i]*1.16f;
                    if(layer==1) h=.67f*slopes[pattern]+.103f;
                    float width=widths[pattern]*(layer==0 ? 1.087f : .823f);
                    var r=Part(shape[(i+bank+layer*2)%3],fx.rig,0,new Vector3(width,h,.979f+.219f*slopes[pattern]),
                        Quaternion.identity,Vector3.zero);
                    list.Add(new SunderMotion.Slab{body=r.transform,face=r,x=s*x,z=z,height=h,
                        pitch=-32f+((19*i+bank*17)%46),yaw=(i*47+bank*92+layer*34)%360,
                        cant=(layer==0 ? 18f : 33f)+((11*i+7*bank)%23),
                        delay=.103f+.106f*z+layer*.066f+.028f*bank+gash[pattern]*.235f});
                }
                fx.slabs=list.ToArray();
                Part("Seam",fx.rig,1,new Vector3(7.68f,1,4.91f),Quaternion.Euler(0,90,0),new Vector3(0,.026f,3.23f));
                Part("Seam",fx.rig,4,new Vector3(7.33f,1,1.36f),Quaternion.AngleAxis(90,Vector3.forward)*Quaternion.Euler(0,90,0),new Vector3(0,.166f,3.21f));
            }
            void Cut(SunderMotion fx)
            {
                var q=Quaternion.Euler(0,parts["Crescent"].bounds.center.z>0 ? 0:180,0)*Quaternion.Euler(0,0,90);
                Part("Crescent",fx.rig,2,new Vector3(4.02f,1,2.34f),q,Vector3.zero);
                Part("Crescent",fx.rig,5,new Vector3(4.21f,1,2.45f),q,Vector3.zero);
            }
            void Strike(SunderMotion fx,bool edge)
            {
                // Thin sheets have a common centre at the actual tip or contact sample.
                int count=edge ? 2 : 4;
                for(int i=0;i<count;i++)
                {
                    Quaternion q=Quaternion.AngleAxis(i%2==0 ? 76 : -10,Vector3.right)*
                        Quaternion.Euler(0,i<2 ? 90:34,0);
                    float reach=edge ? (i==0 ? .72f:1.63f) : i==0 ? 2.71f:i==1 ? 3.42f:i==2 ? 2.12f:2.72f;
                    Part("Glint",fx.rig,3,new Vector3(reach,1,edge ? .052f : .182f),q,Vector3.zero);
                }
            }
            public void Create()
            {
                Paint("Basalt beds",0); Paint("Fissure",1); Paint("Cutting edge",2);
                Paint("Flash",3); Paint("Incandescence",4); Paint("Bevel",5);
                foreach(SunderMotion.Phase phase in Enum.GetValues(typeof(SunderMotion.Phase)))
                {
                    marks.Clear();
                    string path=Root+phase+".prefab";
                    Existing(path);
                    var root=Group(phase.ToString());
                    var fx=root.gameObject.AddComponent<SunderMotion>();
                    fx.rig=Group("Formation",root);
                    fx.phase=phase;
                    if(phase==SunderMotion.Phase.Fault) Fracture(fx);
                    else if(phase==SunderMotion.Phase.Slice) Cut(fx);
                    else if(phase!=SunderMotion.Phase.Draw) Strike(fx,phase==SunderMotion.Phase.Edge);
                    // Draw is a sound-only cue. The animated blade already has an attached highlight.
                    fx.marks=marks.ToArray();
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
