using System.Collections.Generic;
using UnityEngine;

namespace VfxForge
{
    // Baked launch conditions. The vertex shader evaluates the trajectory at the
    // requested shot time, so stepping backwards and replaying do not resimulate.
    public sealed class QuenchSpray : MonoBehaviour
    {
        public MeshRenderer spray;
        [Range(0,2)] public float mist = 1;
        [Range(0,2)] public float droplets = 1;
        [Range(.5f,1.5f)] public float spread = 1;

        Mesh mesh, original;
        MeshFilter filter;
        MaterialPropertyBlock props;
        static readonly int Controls=Shader.PropertyToID("_Spray");
        static readonly int Observer=Shader.PropertyToID("_Observer");

        public void Pose(float time, Vector3 eye)
        {
            if (!spray) return;
            spray.enabled=time>1.6f && time<4.93f;
            if (!spray.enabled) return;
            if (!mesh)
            {
                filter=spray.GetComponent<MeshFilter>();
                original=filter.sharedMesh;
                mesh=Build();
                filter.sharedMesh=mesh;
            }
            props??=new MaterialPropertyBlock();
            props.SetVector(Controls,new Vector4(time,mist,droplets,spread));
            props.SetVector(Observer,eye);
            spray.SetPropertyBlock(props);
        }

        static Mesh Build()
        {
            var rnd=new System.Random(51179);
            float R(float lo=0,float hi=1) => Mathf.Lerp(lo,hi,(float)rnd.NextDouble());
            float N() => R(-.5f,.5f)+R(-.5f,.5f);
            var points=new List<Vector3>(56000);
            var launches=new List<Vector4>(56000);
            var corners=new List<Vector4>(56000);
            var shapes=new List<Vector4>(56000);
            var faces=new List<int>(84000);
            void Emit(Vector3 start, Vector3 speed, float t, float width,
                      float drag, float veil, float opacity, float length)
            {
                int i=points.Count;
                var launch=new Vector4(speed.x,speed.y,speed.z,t);
                var shape=new Vector4(drag,veil,opacity,length);
                float seed=R();
                for(int j=0;j<4;j++)
                {
                    points.Add(start);
                    launches.Add(launch);
                    shapes.Add(shape);
                    corners.Add(new Vector4((j&1)==0?-1:1,j<2?-1:1,width,seed));
                }
                faces.Add(i);faces.Add(i+1);faces.Add(i+2);
                faces.Add(i+1);faces.Add(i+3);faces.Add(i+2);
            }

            // A pulse of liquid leaves each point along the rim. Adjacent ligaments
            // share the bulk direction, but tear away at different speeds and times.
            for(int fan=0;fan<34;fan++)
            {
                float angle=(fan+R(-.44f,.44f))*2*Mathf.PI/34;
                float side=Mathf.Abs(Mathf.Cos(angle));
                float lift=.36f+.64f*side;
                float fanHeight=R(4.2f,6.95f)*lift;
                float fanSpeed=R(2.6f,4.45f)*(.71f+.29f*side);
                float delay=R(.01f,.12f);
                float bend=R(-.4f,.4f);
                float power=R(.61f,1.04f)*lift;
                for(int strand=0;strand<6;strand++)
                {
                    float d=(strand-2.5f)/2.5f;
                    float bearing=angle+d*.063f+N()*.026f;
                    float height=fanHeight*(1-.13f*d*d+.12f*N());
                    float radius=fanSpeed*(1+.1f*N()+.12f*d);
                    float onset=delay+R(0,.05f);
                    float feed=R(.19f,.41f);
                    for(int k=0;k<66;k++)
                    {
                        float u=(k+R())/66;
                        float age=onset+feed*u;
                        float phase=R();
                        bool cloud=phase<.17f;
                        bool film=phase>=.17f && phase<.34f;
                        float split=cloud?.17f:film?.02f:R(.015f,.114f);
                        float a=bearing+bend*u+N()*split;
                        var radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                        var start=radial*(.35f+age*1.08f+.036f*N())+Vector3.up*R(.02f,.09f);
                        float outward=radius*(1-.48f*u+N()*split*2);
                        float y=height*(1-.54f*u+N()*split*2.1f);
                        var v=radial*outward+Vector3.up*Mathf.Min(7.23f,y)+Vector3.right*.27f;
                        float size=R();
                        if(cloud)
                            Emit(start,v,1.6f+age,R(.047f,.116f),R(.94f,1.6f),1,
                                R(.038f,.094f)*power,R(.011f,.029f));
                        else if(film)
                            Emit(start,v,1.6f+age,R(.014f,.036f),.38f,.5f,
                                R(.19f,.42f)*power,R(.012f,.03f));
                        else
                            Emit(start,v,1.6f+age,.0035f+.0105f*size*size*size,
                                .18f+.41f*(1-size),0,R(.48f,.99f)*power,R(.001f,.0052f));
                    }
                }
            }
            // Smaller ejections as the top of the central jet returns to the pool.
            for(int eventNo=0;eventNo<5;eventNo++)
            {
                float onset=3.965f+.048f*eventNo;
                Vector3 site=new Vector3(.076f*N(),.016f,.09f*N());
                if(eventNo==0)site=new Vector3(3.50f,.016f,-2.10f);
                if(eventNo==1)site=new Vector3(2.04f,.016f,-1.26f);
                for(int j=0;j<103;j++)
                {
                    float a=R(0,Mathf.PI*2);
                    var radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    var v=radial*R(.45f,1.63f)+Vector3.up*R(.6f,2.35f);
                    Emit(site+radial*.18f,v,onset+R(0,.06f),R(.003f,.009f),
                         .27f,0,R(.28f,.76f),.004f);
                }
            }
            var m=new Mesh {name="Quench · liquid breakup",hideFlags=HideFlags.DontSave};
            if(points.Count>65534)m.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(points);
            m.SetUVs(0,corners);
            m.SetUVs(1,launches);
            m.SetUVs(2,shapes);
            m.SetTriangles(faces,0,false);
            m.bounds=new Bounds(new Vector3(0,1.3f,0),new Vector3(22,4.6f,22));
            return m;
        }

        void OnDestroy()
        {
            if (filter && mesh && filter.sharedMesh==mesh) filter.sharedMesh=original;
            if (!mesh) return;
            if (Application.isPlaying) Destroy(mesh);
            else DestroyImmediate(mesh);
        }
    }
}
