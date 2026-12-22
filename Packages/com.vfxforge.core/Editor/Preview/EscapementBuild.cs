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
    /// Assembles the actual six IlluGen meshes. Local +X is 3 o'clock, -Z faces the audience.
    public static class EscapementBuild
    {
        const string Root = "Assets/VfxForge/Art/IlluGen/escapement/";
        const string Mark = "VfxForge-Escapement";

        [MenuItem("Tools/VfxForge/Build Escapement")]
        public static void Build()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                new Shop(scene).Assemble();
                AssetDatabase.SaveAssets();
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        sealed class Shop
        {
            readonly Scene scene;
            readonly Dictionary<string,Mesh> shapes = new Dictionary<string,Mesh>();
            readonly List<Renderer> lit = new List<Renderer>();
            readonly Texture2D engine, etched;
            readonly Shader alloy;
            Material bronze, gold, mint, jade, midnight, dial, ivory, ruby, slate, dark, wallTrim;

            public Shop(Scene scene)
            {
                this.scene=scene;
                foreach (var part in new[]{"Gear","Bezel","Hours","Hand","Plate","Spring"})
                {
                    string path=Root+"Clock"+part+".obj";
                    var source=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    var filters=source ? source.GetComponentsInChildren<MeshFilter>(true) : null;
                    if (filters==null || filters.Length!=1 || !filters[0].sharedMesh)
                        throw new InvalidOperationException("Expected one IlluGen mesh at "+path);
                    var mesh=filters[0].sharedMesh;
                    if(mesh.bounds.size.x<=0 || mesh.bounds.size.z<=0 || mesh.bounds.size.y<=0)
                        throw new InvalidOperationException("Missing thickness on "+path);
                    shapes.Add(part,mesh);
                }
                engine=AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"ClockGuilloche.png");
                etched=AssetDatabase.LoadAssetAtPath<Texture2D>(Root+"ClockEtching.png");
                alloy=Shader.Find("VfxForge/Escapement");
                if(!engine || !etched || !alloy || ShaderUtil.ShaderHasError(alloy))
                    throw new InvalidOperationException("Escapement requires both IlluGen PNGs and its compiled shader.");
            }

            static Color Rgb(int c) => (Color)new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,255);
            static Object Existing(string path)
            {
                var asset=AssetDatabase.LoadMainAssetAtPath(path);
                if(asset && Array.IndexOf(AssetDatabase.GetLabels(asset), Mark)<0)
                    throw new InvalidOperationException("Unrelated file at "+path);
                return asset;
            }
            Material Paint(string name, int baseColor, int trim, int style, float glow=0)
            {
                string path=Root+name+".mat";
                var old=Existing(path) as Material;
                var mat=new Material(style<0 ? Shader.Find("VfxForge/TrilogyStage") : alloy){name=name};
                mat.SetColor("_BaseColor",Rgb(baseColor));
                mat.SetColor("_Trim",Rgb(trim));
                if(style<0)
                {
                    mat.SetFloat("_Alloy",1);
                    mat.EnableKeyword("_ALLOY");
                }
                else
                {
                    mat.SetFloat("_Mode",style);
                    mat.SetFloat("_Emission",glow);
                    mat.SetFloat("_Radius",shapes["Plate"].bounds.extents.x);
                    mat.SetTexture("_Guilloche",engine);
                    mat.SetTexture("_Etching",etched);
                }
                if(old)
                {
                    EditorUtility.CopySerialized(mat,old);
                    Object.DestroyImmediate(mat);
                    EditorUtility.SetDirty(old);
                    return old;
                }
                AssetDatabase.CreateAsset(mat,path);
                AssetDatabase.SetLabels(mat,new[]{Mark});
                return mat;
            }

            Transform Group(string name, Transform parent=null, float x=0, float y=0, float z=0)
            {
                var go=new GameObject(name);
                SceneManager.MoveGameObjectToScene(go,scene);
                var tr=go.transform;
                if(parent) tr.SetParent(parent,false);
                tr.localPosition=new Vector3(x,y,z);
                return tr;
            }

            // The OBJ exporter writes a horizontal XZ face. Normalize the importer's units and X mirror once.
            Transform Part(Transform parent, string part, Material metal, float radius, float z,
                float angle=0, float depth=1, bool pulse=false)
            {
                var mesh=shapes[part];
                var b=mesh.bounds;
                float size=radius/Mathf.Max(Mathf.Abs(b.min.x),Mathf.Abs(b.max.x));
                float facing=part=="Hand" && -b.min.x>b.max.x ? 180 : 0;
                var tr=Group(part+" "+metal.name,parent,0,0,z);
                tr.localRotation=Quaternion.AngleAxis(angle+facing,Vector3.forward)*Quaternion.Euler(-90,0,0);
                tr.localScale=new Vector3(size,size*depth,size);
                tr.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
                var mr=tr.gameObject.AddComponent<MeshRenderer>();
                mr.sharedMaterial=metal;
                mr.shadowCastingMode=ShadowCastingMode.Off;
                mr.receiveShadows=false;
                mr.lightProbeUsage=LightProbeUsage.Off;
                mr.reflectionProbeUsage=ReflectionProbeUsage.Off;
                if(pulse) lit.Add(mr);
                return tr;
            }

            void Save(Transform model)
            {
                var path=Root+model.name+".prefab";
                Existing(path);
                var prefab=PrefabUtility.SaveAsPrefabAsset(model.gameObject,path);
                if(!prefab) throw new InvalidOperationException("Could not save "+path);
                AssetDatabase.SetLabels(prefab,new[]{Mark});
                Object.DestroyImmediate(model.gameObject);
            }

            public void Assemble()
            {
                Paint("Hero",0x4cabb5,0xffedb9,-1);
                Paint("Foe",0xe2223d,0xffc08c,-1);
                Paint("Floor",0x465566,0xc38c4a,2);
                bronze=Paint("Brass",0x9b4e21,0xf7a740,0,.04f);
                gold=Paint("Gilt",0xbd7932,0xffcc73,0,.088f);
                jade=Paint("Jade",0x005952,0x20b68e,3,.038f);
                mint=Paint("Lume",0x11988d,0x73fad3,3,.41f);
                ruby=Paint("Garnet",0x971127,0xff7330,3,.19f);
                ivory=Paint("Hands",0xfbd778,0xffe593,0,.59f);
                midnight=Paint("BlueSteel",0x071629,0x174056,0,.017f);
                dial=Paint("Dial",0x0b1c2b,0xffcd73,1);
                slate=Paint("Pillars",0x335261,0x709792,4);
                dark=Paint("Vault",0x1e3445,0x33556c,4);
                wallTrim=Paint("Cornice",0x87552b,0xeeab50,4,.145f);
                Stage();
                foreach(EscapementMotion.Mechanism kind in Enum.GetValues(typeof(EscapementMotion.Mechanism)))
                {
                    lit.Clear();
                    var root=Group(kind.ToString());
                    var motion=root.gameObject.AddComponent<EscapementMotion>();
                    motion.mechanism=kind;
                    motion.carriage=Group("Works",root);
                    if(kind==EscapementMotion.Mechanism.Clock) Works(motion);
                    else Key(motion);
                    motion.inlays=lit.ToArray();
                    Save(root);
                }
            }

            void Wheel(Transform axle, bool green)
            {
                Part(axle,"Gear",green?jade:bronze,.67f,0,0,2.19f);
                Part(axle,"Bezel",green?mint:gold,.529f,-.083f,0,1,true);
                Part(axle,"Bezel",gold,.48f,-.088f);
                Part(axle,"Plate",midnight,.174f,-.075f,0,7);
                Part(axle,"Bezel",gold,.144f,-.122f);
                Part(axle,"Gear",green?bronze:jade,.119f,-.136f);
                Part(axle,"Plate",green?gold:mint,.058f,-.148f,0,2,true);
            }

            void Works(EscapementMotion m)
            {
                var a=m.carriage;
                var face=m.dial=Group("Enamel",a);
                Part(face,"Plate",midnight,2.497f,.255f,0,1.83f);
                Part(face,"Bezel",gold,2.543f,.404f,0,.75f);
                Part(face,"Bezel",jade,2.525f,.235f,0,.72f);
                Part(face,"Plate",dial,2.372f,.13f);
                Part(face,"Bezel",bronze,2.55f,.077f);
                Part(face,"Bezel",gold,2.426f,-.02f,0,.91f,true);
                Part(face,"Bezel",jade,2.329f,-.021f);
                Part(face,"Bezel",bronze,1.724f,.011f);
                Part(face,"Bezel",mint,1.626f,.024f,0,.39f,true);
                Part(face,"Hours",ivory,2.293f,.021f,15,.55f,true);
                Part(face,"Hours",jade,1.593f,.011f,0,.54f);

                m.train=new Transform[5];
                m.satellites=new Transform[2];
                for(int j=0;j<5;j++)
                {
                    var tr=Group("Arbor "+j,a,(j-2)*1.2225f,0,-.183f);
                    m.train[j]=tr;
                    Wheel(tr,j%2!=0);
                    if(j==0 || j==4)
                    {
                        m.satellites[j==0?0:1]=tr;
                        Part(tr,"Hours",gold,.45f,-.112f,0,.6f);
                    }
                }
                m.minute=Group("Minute",a);
                m.hour=Group("Hour",a);
                Part(m.minute,"Hand",bronze,2.018f,0,0,1.4f);
                Part(m.minute,"Hand",ivory,1.99f,-.056f,0,.51f,true);
                Part(m.hour,"Hand",jade,2.018f,0,0,1.4f);
                Part(m.hour,"Hand",mint,1.99f,-.056f,0,.51f,true);
                m.hub=Group("Cap",a);
                Part(m.hub,"Gear",bronze,.222f,0);
                Part(m.hub,"Bezel",ivory,.186f,-.023f,0,1,true);
                Part(m.hub,"Plate",ruby,.148f,-.027f,0,3,true);
                m.spring=Group("Spring spindle",a);
                Part(m.spring,"Spring",gold,.144f,0,0,3.98f);

                // A pair of rods hold the rack away from the dial to clear both hands.
                m.rack=Group("Carriage rails",a,0,0,-.83f);
                for(int s=-1;s<=1;s+=2)
                {
                    var rail=Group("Rail "+s,m.rack,0,s*.163f,0);
                    rail.localRotation=Quaternion.Euler(0,90,0);
                    Part(rail,"Plate",gold,.031f,0,0,1940);
                    var post=Group("End cap "+s,m.rack,s*2.445f,0,0);
                    Part(post,"Plate",bronze,.133f,.334f,0,61);
                    Part(post,"Plate",midnight,.249f,0,0,5);
                    Part(post,"Bezel",gold,.255f,-.052f);
                    Part(post,"Plate",jade,.155f,-.066f,0,3);
                    Part(post,"Plate",mint,.099f,-.088f,0,2,true);
                }
                m.carrier=Group("Prisoner",m.rack);
                m.wheel=Group("Travelling pinion",m.carrier,0,0,-.064f);
                Part(m.wheel,"Gear",bronze,.793f,0,0,1.5f);
                Part(m.wheel,"Bezel",gold,.645f,-.083f);
                Part(m.wheel,"Plate",midnight,.621f,-.089f,0,2.9f);
                Part(m.wheel,"Bezel",jade,.574f,-.158f);
                Part(m.wheel,"Hours",mint,.514f,-.161f,15,1,true);

                m.plunger=Group("Escapement spring",m.carrier);
                Part(m.plunger,"Plate",jade,.071f,-.5f,0,175);
                Part(m.plunger,"Spring",gold,.142f,-.5f,0,4.11f,true);
                Part(m.plunger,"Bezel",ivory,.17f,-.024f,0,2.4f);
                Part(m.plunger,"Plate",bronze,.172f,-.942f,0,9);
                Part(m.plunger,"Bezel",mint,.183f,-.968f,0,2,true);
            }

            void Key(EscapementMotion m)
            {
                var a=m.carriage;
                bool flying=m.mechanism==EscapementMotion.Mechanism.Key;
                bool clang=m.mechanism==EscapementMotion.Mechanism.Contact;
                bool stamp=m.mechanism==EscapementMotion.Mechanism.Stamp;
                Part(a,"Bezel",gold,.88f,0,0,1,true);
                Part(a,"Hours",mint,.99f,-.04f,0,1,true);
                if(clang || stamp)
                {
                    Part(a,"Bezel",ivory,.74f,-.023f,0,.5f,true);
                    if(stamp) Part(a,"Hours",ivory,1.14f,-.071f,15,1,true);
                    return;
                }
                Part(a,"Gear",bronze,.75f,0);
                Part(a,"Bezel",jade,.426f,-.077f);
                Part(a,"Plate",ruby,.213f,-.094f);
                if(flying)
                {
                    var lance=Group("Winding key",a);
                    lance.localRotation=Quaternion.Euler(0,-90,0);
                    Part(lance,"Hand",ivory,1.82f,0,0,1,true);
                    Part(a,"Spring",jade,.325f,-.42f,0,2);
                }
                else
                {
                    m.minute=Group("Winder",a);
                    Part(m.minute,"Hand",ivory,.99f,-.14f,0,1,true);
                }
            }

            void Stage()
            {
                var room=Group("Backdrop");
                var wall=Group("Casing",room,0,6,0);
                wall.localRotation=Quaternion.Euler(90,0,0);
                Part(wall,"Plate",dark,18,0,0,15);
                for(int j=0;j<16;j++)
                {
                    var bay=Group("Gallery "+j,room);
                    bay.localRotation=Quaternion.Euler(0,j*22.5f,0);
                    var post=Group("Pillar",bay,-2.4f,5.75f,12.11f);
                    post.localRotation=Quaternion.Euler(90,0,0);
                    Part(post,"Plate",slate,.376f,0,0,398);
                    Part(post,"Bezel",wallTrim,.527f,-5.33f,0,2.6f);
                    Part(post,"Plate",slate,.592f,4.865f,0,40);
                    Part(post,"Bezel",wallTrim,.651f,3.898f,0,2);
                    var ornament=Group("Regulator",bay,0,4.54f,12.88f);
                    Part(ornament,"Plate",slate,2.334f,.08f);
                    Part(ornament,"Gear",dark,2.145f,-.22f,j*11.25f);
                    Part(ornament,"Bezel",wallTrim,2.147f,-.21f);
                    Part(ornament,"Bezel",wallTrim,.713f,-.305f);
                    Part(ornament,"Hand",wallTrim,1.929f,-.36f,35+j*45);
                }
                var sun=Group("Sun",room);
                sun.localRotation=Quaternion.Euler(55,142,0);
                var lamp=sun.gameObject.AddComponent<Light>();
                lamp.type=LightType.Directional;
                lamp.intensity=1.32f;
                lamp.color=new Color(1,.927f,.779f);
                lamp.shadows=LightShadows.Soft;
                lamp.shadowStrength=.85f;
                Save(room);
            }
        }
    }
}
