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
    // Cornell Lab, "Everything You Need To Know About Feathers"
    // https://academy.allaboutbirds.org/feathers-article/
    // Hand primaries spread independently, inner secondaries overlap, and two
    // shorter covert rows hide their roots. Each attachment follows the arm.
    public static class WingBuild
    {
        public const string Folder="Assets/VfxForge/Art/Wings/";
        sealed class Surface
        {
            readonly List<Vector3> v=new List<Vector3>();
            readonly List<Vector2> uv=new List<Vector2>();
            readonly List<Vector4> attr=new List<Vector4>();
            readonly List<int> tris=new List<int>();
            int index;

            // Shared rest shape in metres. Offset vanes on either side of a raised
            // shaft taper independently, with real splits on the trailing edge.
            public void Quill(float x,float y,float dx,float dy,float arc,float radius,int layer,float seed=0)
            {
                const int rings=36, across=6;
                var a=new Vector2(x,y); var d=new Vector2(dx,dy)-a;
                var acrossArm=new Vector2(-d.y,d.x).normalized;
                float code=Mathf.Repeat(.618034f*(++index)+seed,1);
                for(int j=0;j<=rings;j++)
                {
                    float t=(float)j/rings;
                    float s=Mathf.Sin(Mathf.PI*t);
                    float sweep=arc*(s*(.705f+.56f*t));
                    var mid=a+d*t+acrossArm*sweep;
                    float deriv=arc*(Mathf.Cos(Mathf.PI*t)*Mathf.PI*(.705f+.56f*t)+.56f*s);
                    Vector2 tangent=(d+acrossArm*deriv).normalized;
                    var normal=new Vector2(-tangent.y,tangent.x);
                    float w=Mathf.Max(.001f,s);
                    float taper=layer==0 ? Mathf.Pow(w,.91f)*(1.22f-.49f*t) :
                        layer==1 ? Mathf.Pow(w,.596f)*(.77f+.36f*t) :
                        layer==2 ? Mathf.Pow(w,.64f)*(.69f+.47f*t) : Mathf.Pow(w,.745f);
                    for(int i=0;i<=across;i++)
                    {
                        float q=2f*i/across-1f;
                        float width=taper*radius;
                        float camber=layer==0?.43f+.18f*code:layer==1?.19f+.21f*code:.09f+.13f*code;
                        width*=q>0?1-camber:1+camber;
                        if (i==0 && layer<2 && (j==18+index%7 || j==26+index%5)) width*=.49f+.32f*code;
                        if (i==0 && layer==0) width*=1-.34f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.51f+.24f*code,.73f+.19f*code,t));
                        Vector2 pt=mid+normal*(q*width);
                        float z=-.073f*layer-.0013f*index+.052f*Mathf.Abs(q)*taper
                            +.11f*arc*s-.089f*s+q*.022f*t;
                        v.Add(new Vector3(pt.x,pt.y,z));
                        uv.Add(new Vector2(q,t));
                        attr.Add(new Vector4(layer,code,x,y));
                        if(j==0 || i==0)continue;
                        int r=v.Count-1,b=r-across-1;
                        tris.Add(b-1);tris.Add(r-1);tris.Add(b);
                        tris.Add(b);tris.Add(r-1);tris.Add(r);
                    }
                }
            }

            public void Gem()
            {
                // Closed double pyramid with two concentric bevels on each face.
                for(int side=-1;side<=1;side+=2)
                for(int i=0;i<4;i++)
                {
                    for(int j=0;j<4;j++)
                    {
                        float ratio=j==0?1:j==1?.827f:j==2?.685f:.008f;
                        float depth=side*(j==0?0:j==1?.043f:j==2?.055f:.172f);
                        for(int c=0;c<2;c++)
                        {
                            float a=(i+c)*Mathf.PI*.5f;
                            float y=Mathf.Cos(a);
                            v.Add(new Vector3(.216f*ratio*Mathf.Sin(a),ratio*y*(y<0?.48f:.354f),depth));
                            uv.Add(new Vector2(c,ratio));
                            attr.Add(new Vector4(5,i,side,j));
                        }
                        if (j==0) continue;
                        int n=v.Count-4;
                        tris.Add(n);tris.Add(n+1);tris.Add(n+2);
                        tris.Add(n+2);tris.Add(n+1);tris.Add(n+3);
                    }
                }
            }
            public Mesh Mesh(string title)
            {
                var m=new Mesh{name=title};
                m.SetVertices(v);m.SetUVs(0,uv);m.SetUVs(1,attr);m.SetTriangles(tris,0);
                m.RecalculateNormals();
                m.bounds=new Bounds(Vector3.zero,new Vector3(8.3f,6,5));
                return m;
            }
        }

        static Mesh Wing()
        {
            var a=new Surface();
            // Distinct long, slotted primary tips, arranged along a bent wrist.
            a.Quill(1.03f,.726f,3.115f,1.746f,-.309f,.133f,0);
            a.Quill(1.12f,.695f,3.578f,1.398f,-.221f,.228f,0);
            a.Quill(1.19f,.656f,3.827f,.815f,-.133f,.189f,0);
            a.Quill(1.18f,.655f,3.403f,.545f,-.207f,.241f,0);
            a.Quill(1.14f,.621f,3.596f,.016f,-.076f,.173f,0);
            a.Quill(1.06f,.61f,3.178f,-.294f,-.153f,.251f,0);
            a.Quill(.952f,.606f,2.642f,-.476f,-.158f,.296f,0);
            a.Quill(.847f,.53f,2.537f,-.868f,-.064f,.205f,0);
            // Broad secondaries overlap close to the shoulder.
            a.Quill(.854f,.65f,2.045f,-.852f,-.192f,.285f,1);
            a.Quill(.761f,.565f,1.826f,-1.033f,-.067f,.212f,1);
            a.Quill(.621f,.438f,1.334f,-1.214f,-.185f,.269f,1);
            a.Quill(.474f,.302f,1.048f,-.966f,-.133f,.211f,1);
            a.Quill(.392f,.228f,.762f,-1.078f,-.091f,.168f,1);
            a.Quill(.262f,.192f,.429f,-.646f,-.123f,.156f,1);
            // Greater coverts. A swept scalloped edge separates the two planes.
            a.Quill(.768f,.684f,2.548f,.978f,.094f,.189f,2);
            a.Quill(.802f,.651f,2.337f,.578f,.115f,.211f,2);
            a.Quill(.733f,.56f,1.966f,.293f,.164f,.259f,2);
            a.Quill(.66f,.574f,2.086f,.043f,.065f,.168f,2);
            a.Quill(.607f,.476f,1.622f,-.156f,.086f,.227f,2);
            a.Quill(.484f,.371f,1.511f,-.424f,.071f,.197f,2);
            a.Quill(.352f,.27f,1.095f,-.369f,.067f,.168f,2);
            a.Quill(.25f,.199f,.832f,-.584f,.043f,.188f,2);
            a.Quill(.134f,.111f,.61f,-.469f,.018f,.134f,2);
            // Raised dark leading edge, ornamental gold alula and long root guards.
            a.Quill(.07f,.014f,1.49f,1.079f,.073f,.225f,3);
            a.Quill(.519f,.395f,1.98f,1.266f,.168f,.154f,3);
            a.Quill(.678f,.631f,1.683f,.582f,.18f,.183f,3);
            a.Quill(.452f,.402f,1.46f,.22f,.174f,.191f,3);
            a.Quill(.344f,.307f,1.079f,-.053f,.098f,.167f,3);
            a.Quill(.059f,.029f,.728f,-.235f,.072f,.151f,3);
            a.Quill(.075f,-.01f,.942f,.924f,.033f,.069f,4);
            a.Quill(.386f,.349f,1.806f,1.248f,.18f,.033f,4);
            a.Quill(.073f,-.137f,.407f,.402f,-.027f,.087f,4);
            a.Quill(.058f,.027f,.266f,-.888f,-.055f,.055f,4);
            return a.Mesh("Falcon");
        }

        [MenuItem("Tools/VfxForge/Build Wing Recut")]
        public static void Build()
        {
            var shader=Shader.Find("VfxForge/Wing");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Wing shader missing or invalid");
            var fiber=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/VfxForge/Art/IlluGen/edge/BladeFibre.png");
            if (!fiber) throw new InvalidOperationException("Missing IlluGen BladeFibre");
            var scene=EditorSceneManager.NewPreviewScene();
            var transient=new List<Object>();
            try
            {
                TextureCache.EnsureFolder(Folder.TrimEnd('/'));
                using var batch=new GeneratedAssetBatch("VfxForge-WingRecut");
                var paint=new Material(shader);transient.Add(paint);paint.SetTexture("_Fibres",fiber);
                var material=batch.Save(paint,Folder+"Wing.mat");
                var surface=new Surface();surface.Gem();
                var a=Wing();transient.Add(a);
                var b=surface.Mesh("Kite");transient.Add(b);
                Mesh SaveWithQuillData(Mesh source,string path)
                {
                    // The common mesh replacement path only preserves TEXCOORD0.
                    // Snapshot TEXCOORD1 before the temporary mesh is consumed.
                    var map=new List<Vector4>(source.vertexCount);
                    source.GetUVs(1,map);
                    var saved=batch.Save(source,path);
                    if (!saved.HasVertexAttribute(VertexAttribute.TexCoord1))
                    {
                        saved.SetUVs(1,map);
                        EditorUtility.SetDirty(saved);
                    }
                    return saved;
                }
                var mesh=SaveWithQuillData(a,Folder+"WingFlight.asset");
                var crystal=SaveWithQuillData(b,Folder+"WingKite.asset");
                var root=new GameObject("Wing");
                SceneManager.MoveGameObjectToScene(root,scene);
                var motion=root.AddComponent<WingMotion>();
                MeshRenderer Part(string title,Mesh shape,int order)
                {
                    var go=new GameObject(title);
                    SceneManager.MoveGameObjectToScene(go,scene);
                    go.transform.SetParent(root.transform,false);
                    go.AddComponent<MeshFilter>().sharedMesh=shape;
                    var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=material;
                    r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
                    r.lightProbeUsage=LightProbeUsage.Off;r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                    r.sortingOrder=order;return r;
                }
                motion.leftEcho=Part("Echo.L",mesh,0); motion.rightEcho=Part("Echo.R",mesh,0);
                motion.left=Part("Flight.L",mesh,1); motion.right=Part("Flight.R",mesh,1);
                motion.jewel=Part("Kite",crystal,2);
                motion.Sample(1.035f);
                batch.Prefab(root,Folder);batch.Commit();
                AssetDatabase.SaveAssets();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach(var v in transient) if(v && !AssetDatabase.Contains(v)) Object.DestroyImmediate(v);
            }
        }
    }
}
