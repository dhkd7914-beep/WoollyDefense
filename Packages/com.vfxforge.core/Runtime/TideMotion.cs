using UnityEngine;
using UnityEngine.Rendering;
using System;
using System.Collections.Generic;

namespace VfxForge
{
    /// Absolute-time sweeps. A section stores two radii and a material coordinate.
    /// The carried normal avoids seams where the spine turns towards the camera.
    public sealed class TideSurface
    {
        public const int Water=0, Foam=1, Steel=2, Brass=3, Ink=4, Pearl=5, Scale=6, Belly=7, Eye=8;
        Vector3[] vertices=new Vector3[16384],normals=new Vector3[16384];
        Vector4[] data=new Vector4[16384];
        int[] indices=new int[92000];
        readonly Vector3[] path=new Vector3[513];
        readonly Vector2[] radii=new Vector2[513];
        readonly Dictionary<int,Vector3[]> circles=new Dictionary<int,Vector3[]>();
        readonly List<(int spans,int sides)> topology=new List<(int,int)>();
        int count,indexCount,strip;
        public int Count=>count;
        internal int IndexCount=>indexCount;
        internal void AppendTo(Vector3[] dst,Vector3[] n,Vector4[] uv,int[] tris,int offset,int start)
        {
            Array.Copy(vertices,0,dst,offset,count);
            Array.Copy(normals,0,n,offset,count);
            Array.Copy(data,0,uv,offset,count);
            for(int i=0;i<indexCount;i++)tris[start+i]=offset+indices[i];
        }
        public void Clear(){count=indexCount=strip=0;}
        public void Upload(Mesh mesh)
        {
            mesh.Clear();
            if(count>65534 && mesh.indexFormat!=IndexFormat.UInt32) mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(vertices,0,count);
            mesh.SetNormals(normals,0,count);
            mesh.SetUVs(0,data,0,count);
            mesh.SetTriangles(indices,0,indexCount,0,true);
        }
        Vector3[] Prepare(int spans,int sides)
        {
            if(!circles.TryGetValue(sides,out var ring))
            {
                ring=new Vector3[sides+1];
                for(int j=0;j<=sides;j++)
                {
                    float turn=j/(float)sides, a=6.2831853f*turn;
                    ring[j]=new Vector3(Mathf.Cos(a),Mathf.Sin(a),turn);
                }
                circles.Add(sides,ring);
            }
            int end=count+(spans+1)*(sides+1);
            if(end>vertices.Length)
            {
                int cap=Mathf.NextPowerOfTwo(end);
                Array.Resize(ref vertices,cap);Array.Resize(ref normals,cap);Array.Resize(ref data,cap);
            }
            // Only unchanged prefixes can keep their absolute triangle indices.
            if(strip<topology.Count && topology[strip]!=(spans,sides))
                topology.RemoveRange(strip,topology.Count-strip);
            if(strip==topology.Count)
            {
                int finish=indexCount+6*spans*sides;
                if(finish>indices.Length)Array.Resize(ref indices,Mathf.NextPowerOfTwo(finish));
                int n=indexCount;
                for(int i=1;i<=spans;i++)
                for(int j=1;j<=sides;j++)
                {
                    int d=count+(sides+1)*i+j,b=d-sides-1;
                    indices[n++]=b-1;indices[n++]=b;indices[n++]=d-1;
                    indices[n++]=b;indices[n++]=d;indices[n++]=d-1;
                }
                topology.Add((spans,sides));
            }
            strip++;
            indexCount+=6*spans*sides;
            return ring;
        }
        public void Point(int i,Vector3 center,float r,float depth)
        {
            path[i]=center;
            radii[i]=new Vector2(Mathf.Max(.00005f,r),Mathf.Max(.00005f,depth));
        }
        public void Tube(int spans,int sides,int style,float seed=0,float roll=0)
        {
            var ring=Prepare(spans,sides);
            Vector3 across=Vector3.zero, previous=Vector3.right;
            float distance=0;
            for(int i=0;i<=spans;i++)
            {
                var v=path[Mathf.Min(spans,i+1)]-path[Mathf.Max(i-1,0)];
                var tan=v.sqrMagnitude<1e-10f ? previous : v.normalized;
                if(i==0)
                {
                    across=Vector3.Cross(Mathf.Abs(tan.z)>.94f?Vector3.up:Vector3.forward,tan).normalized;
                    if(roll!=0) across=Quaternion.AngleAxis(roll,tan)*across;
                }
                else
                {
                    across=Quaternion.FromToRotation(previous,tan)*across;
                    distance+=Vector3.Distance(path[i],path[i-1]);
                }
                previous=tan;
                var other=Vector3.Cross(tan,across);
                var radius=radii[i];
                Vector3 p=path[i];
                for(int j=0;j<=sides;j++)
                {
                    var unit=ring[j];
                    float xx=across.x*unit.x,xy=across.y*unit.x,xz=across.z*unit.x;
                    float yx=other.x*unit.y,yy=other.y*unit.y,yz=other.z*unit.y;
                    vertices[count]=new Vector3(p.x+radius.x*xx+radius.y*yx,
                        p.y+radius.x*xy+radius.y*yy,p.z+radius.x*xz+radius.y*yz);
                    float nx=radius.y*xx+radius.x*yx,ny=radius.y*xy+radius.x*yy,nz=radius.y*xz+radius.x*yz;
                    float len=Mathf.Sqrt(nx*nx+ny*ny+nz*nz);
                    normals[count]=len>1e-5f?new Vector3(nx/len,ny/len,nz/len):Vector3.zero;
                    data[count++]=new Vector4(distance,unit.z,style,seed);
                }
            }
        }
        public void Arc(Vector3 a,Vector3 b,Vector3 c,float r,float end,int style,float depth=1,int n=16,int sides=8)
        {
            for(int i=0;i<=n;i++)
            {
                float u=i/(float)n;
                float w=Mathf.Lerp(r,end,u);
                Point(i,(1-u)*(1-u)*a+2*(1-u)*u*b+u*u*c,w,w*depth);
            }
            Tube(n,sides,style);
        }
    }

    public abstract class TidePose:VfxArticulated
    {
        public MeshFilter skin;
        public MeshRenderer surface;
        Mesh instance, original;
        MaterialPropertyBlock block;
        readonly TideSurface geometry=new TideSurface();
        protected const float Tau=6.2831853f;
        protected static float S(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        protected static float Bell(float u)=>Mathf.Max(0,Mathf.Sin(Mathf.PI*u));
        protected static Vector3 P(float x,float y,float z=0)=>new Vector3(x,y,z);
        protected static Vector3 Polar(float a,float r)=>P(Mathf.Cos(a)*r,Mathf.Sin(a)*r);
        public abstract void Draw(TideSurface g,float t);
        public Mesh Poster(float t)
        {
            var m=new Mesh();
            geometry.Clear(); Draw(geometry,t); geometry.Upload(m);
            return m;
        }
        public override void Sample(float seconds)
        {
            if(!skin || !surface)return;
            if(!instance)
            {
                original=skin.sharedMesh;
                instance=new Mesh{name="Current · instance",hideFlags=HideFlags.DontSave};
                instance.MarkDynamic();
                skin.sharedMesh=instance;
            }
            geometry.Clear();
            Draw(geometry,seconds);
            surface.enabled=geometry.Count>0;
            if(!surface.enabled)return;
            geometry.Upload(instance);
            block??=new MaterialPropertyBlock();
            block.SetFloat("_FlowTime",seconds);
            surface.SetPropertyBlock(block);
        }
        protected void OnDestroy()
        {
            if(!instance)return;
            if(skin && skin.sharedMesh==instance) skin.sharedMesh=original;
            if(Application.isPlaying) Destroy(instance);else DestroyImmediate(instance);
        }
    }

    public sealed class TideMotion:TidePose
    {
        public override float DefaultLife=>3.38f;
        public const float Temper=2.36f;
        float? contact,axisDegrees;
        public override float LifeFor(in VfxPlayback input)=>DefaultLife+(input.ContactTime??Temper)-Temper;
        public override void BindForPlayback(in VfxPlayback input,in VfxFlight flight)
        {
            contact=input.ContactTime;
            axisDegrees=input.AxisDegrees;
        }
        public override void ReleasePlayback(){ contact=null; axisDegrees=null; }
        public override void Draw(TideSurface g,float t)
        {
            if(contact is float at && at!=Temper) t=t>=at?Temper+(t-at):t*Temper/at;
            if(t<=0 || t>=3.32f)return;
            float grow=S(0,.34f,t);
            float pull=S(.33f,.74f,t);
            float swing=S(.74f,1.13f,t);
            float recover=S(1.61f,2.34f,t);
            float thrust=S(2.30f,2.45f,t);
            float leave=S(2.67f,3.32f,t);
            float angle=.34f+.41f*pull-1.24f*swing+.91f*recover-.22f*thrust+.12f*leave;
            if(axisDegrees is float axisOverride)
                angle+=(axisOverride*Mathf.Deg2Rad-(.42f-.22f*S(2.30f,2.45f,Temper)))*S(1.8f,Temper,t);
            Vector3 axis=Polar(angle,1),up=Polar(angle+1.5707963f,1);
            Vector3 hilt=P(-1.71f-.19f*pull+.66f*swing-.98f*recover+.95f*thrust,
                -.84f-.18f*pull+.48f*swing-.30f*recover+.52f*thrust);
            Vector3 Sword(float u,float v=0,float d=0)=>hilt+axis*(u*(1-leave))+up*(v*grow*(1-leave))+P(0,0,d);
            float Melt(float u)=>S(.69f+.40f*(1-u),.88f+.44f*(1-u),t)*(1-S(1.75f+.36f*u,2.06f+.30f*u,t));
            float keep=(1-Melt(0))*(1-leave)*grow;
            if(keep>.001f)
            {
                // Faceted tang, wrapped grip, upswept double quillons and a bezel.
                g.Arc(Sword(-1.13f),Sword(-.56f),Sword(0),.087f*keep,.118f*keep,TideSurface.Ink);
                for(int i=0;i<7;i++)
                {
                    float d=-1.03f+.127f*i;
                    g.Arc(Sword(d),Sword(d+.016f),Sword(d+.032f),.113f*keep,.113f*keep,TideSurface.Brass,1,2);
                }
                foreach(int side in new[]{-1,1})
                {
                    g.Arc(Sword(-.05f),Sword(-.22f,.47f*side),Sword(.37f,.74f*side),.13f*keep,0,TideSurface.Brass);
                    g.Arc(Sword(.02f),Sword(.15f,.4f*side),Sword(.59f,.46f*side),.075f*keep,0,TideSurface.Pearl);
                }
                g.Arc(Sword(-1.39f),Sword(-1.24f),Sword(-1.09f),0,.164f*keep,TideSurface.Brass,1,5);
                g.Arc(Sword(-.2f,0,-.13f),Sword(.06f,0,-.13f),Sword(.34f,0,-.13f),.18f*keep,0,TideSurface.Brass,.52f,8,4);
                g.Arc(Sword(-.07f,0,-.205f),Sword(.018f,0,-.215f),Sword(.2f,0,-.205f),.087f*keep,0,TideSurface.Water,.58f,8,4);
            }
            const int n=100;
            for(int line=-2;line<=2;line++)
            {
                for(int i=0;i<=n;i++)
                {
                    float u=grow*i/n;
                    float w=(.22f+.06f*S(0,.06f,u)-.085f*S(.04f,.28f,u)+.033f*S(.35f,.78f,u))*(1-S(.82f,1,u));
                    float m=Melt(u);
                    float z=line==0?0:-.095f*(1-Mathf.Abs(line)*.4f);
                    float r=line==0?w:Mathf.Abs(line)==1?.018f:.027f;
                    var p=Sword(4.03f*u,w*.47f*line,z);
                    r*=grow*(1-m)*(1-leave);
                    g.Point(i,p,r,line==0?r*.40f:r*.42f);
                }
                g.Tube(n,line==0?4:7,line==0?TideSurface.Steel:Mathf.Abs(line)==1?TideSurface.Brass:TideSurface.Pearl);
            }
            if(t<.68f || t>2.74f)return;
            // Liquid leaves the blade from its tip. Every band follows the same crest
            // with a delayed tangent and a distinct cross-section around the spine.
            for(int k=0;k<10;k++)
            {
                const int cuts=128;
                for(int i=0;i<=cuts;i++)
                {
                    float u=i/(float)cuts;
                    float lag=(k%4)*.026f;
                    float dt=t-lag;
                    float m=S(.69f+.40f*(1-u),.88f+.44f*(1-u),dt)*(1-S(1.75f+.36f*u,2.06f+.30f*u,dt));
                    float a=3.8f+7.72f*u-(dt-1.39f)*3.83f+lag*4;
                    float phase=k*2.39996f+u*9-3.1f*dt;
                    float arcRadius=1.73f-1.32f*S(.12f,1,u)+.24f*Mathf.Sin(3.1f*u+1.2f);
                    float wrap=arcRadius+.29f*Mathf.Sin(phase)+.055f*Mathf.Sin(31*u+5*phase);
                    Vector3 curl=P(.20f+1.46f*wrap*Mathf.Cos(a),.135f+.765f*wrap*Mathf.Sin(a),.42f*Mathf.Cos(phase)+.25f*Mathf.Sin(a*.5f));
                    var p=Vector3.Lerp(Sword(4.03f*u),curl,m);
                    float r=(k<3?.175f:k<6?.087f:.033f)*m*grow;
                    r*=Mathf.Pow(Bell(u),.56f)*(.91f+.18f*Mathf.Sin(u*19-t*12+k)+.07f*Mathf.Sin(u*51+t*9+k))*(1+.6f*u);
                    g.Point(i,p,r,r*.78f);
                }
                g.Tube(cuts,k<3?12:7,k>6?TideSurface.Foam:TideSurface.Water,k*.27f);
            }
            float burst=S(2.26f,Temper,t)*(1-S(Temper,2.69f,t));
            if(burst>.001f)
                for(int k=-1;k<=1;k++)
                {
                    float reach=S(2.255f,2.40f,t), tail=S(2.39f,2.68f,t);
                    g.Arc(Sword(-1+4.5f*tail,.15f*k,-.22f),Sword(1+2.4f*tail,.54f*k,-.22f),
                        Sword(2.2f+2.99f*reach,.15f*k,-.22f),.065f*burst,0,TideSurface.Foam,1,36);
                }
        }
    }
}
