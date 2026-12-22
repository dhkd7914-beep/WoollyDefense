using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace VfxForge
{
    /// A sheet's cross sections are shared by the Unity mesh and the engine-neutral export.
    /// The path coordinate is continuous over time, even if the topology is rendered from a cache.
    public sealed class FlowSurface
    {
        const int MaxCount=32768;
        public readonly Vector3[] vertices=new Vector3[MaxCount], normals=new Vector3[MaxCount];
        public readonly Vector4[] uv=new Vector4[MaxCount];
        public readonly int[] indices=new int[MaxCount*6];
        public int Count { get; private set; }
        public int Indices { get; private set; }
        public Vector3 Edge { get; private set; }
        public Vector3 HitPoint { get; private set; }
        public struct Row
        {
            public Vector3 p, across;
            public float width, alpha, fold, foam;
        }
        readonly Row[] rows=new Row[257];
        readonly FlowForms forms=new FlowForms();

        public void Reset() { Count=Indices=0; }
        public void Import(TideSurface asset,float alpha)
        {
            int first=Count;
            if(Count+asset.Count>MaxCount || Indices+asset.IndexCount>indices.Length)
                throw new InvalidOperationException("Flow profile too complex.");
            asset.AppendTo(vertices,normals,uv,indices,Count,Indices);
            Count+=asset.Count;
            Indices+=asset.IndexCount;
            for(int i=first;i<Count;i++)
            {
                int part=(int)uv[i].z;
                uv[i]=new Vector4(uv[i].x,uv[i].y,alpha,2+part);
            }
        }
        public void Upload(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(vertices,0,Count);
            mesh.SetNormals(normals,0,Count);
            mesh.SetUVs(0,uv,0,Count);
            mesh.SetTriangles(indices,0,Indices,0,true);
        }
        public void Grid(int start,int n,int w)
        {
            for(int i=0;i<=n;i++)
            {
                for(int j=0;j<=w;j++)
                {
                    int k=start+i*(w+1)+j;
                    Vector3 x=vertices[j==w?k:k+1]-vertices[j==0?k:k-1];
                    Vector3 y=vertices[i==n?k:k+w+1]-vertices[i==0?k:k-w-1];
                    Vector3 norm=Vector3.Cross(y,x);
                    normals[k]=norm.sqrMagnitude<1e-12f? Vector3.up : norm.normalized;
                    if(i==n || j==w)continue;
                    int a=k+w+1;
                    indices[Indices++]=k; indices[Indices++]=a; indices[Indices++]=a+1;
                    indices[Indices++]=k; indices[Indices++]=a+1; indices[Indices++]=k+1;
                }
            }
        }
        public int Reserve(int n,int w)
        {
            int start=Count;
            Count+=(n+1)*(w+1);
            if(Count>MaxCount) throw new InvalidOperationException("Flow surface vertex budget exceeded.");
            return start;
        }
        public ref Row Section(int i) => ref rows[i];

        // Parallel transport between successive cross-sections keeps bends from flipping.
        // Supplying a row axis constrains that section to the blade or to an authored crest.
        public void Sheet(int n,int w,float seconds,float phase,float chatter=1)
        {
            int first=Reserve(n,w), k=first;
            Vector3 carried=Vector3.zero;
            for(int i=0;i<=n;i++)
            {
                float u=i/(float)n;
                Row row=rows[i];
                Vector3 tangent=rows[Min(n,i+1)].p-rows[Max(0,i-1)].p;
                tangent=tangent.sqrMagnitude<1e-10f ? Vector3.forward : tangent.normalized;
                Vector3 side=row.across;
                if(side.sqrMagnitude<1e-8f)
                {
                    side=Vector3.ProjectOnPlane(carried,tangent);
                    if (side.sqrMagnitude<1e-7f)
                        side=Vector3.ProjectOnPlane(Abs(tangent.y)>.93f?Vector3.right:Vector3.up,tangent);
                }
                carried=side.normalized;
                Vector3 face=Vector3.Cross(tangent,carried).normalized;
                float angle=phase+7.51f*seconds+u*15.85f;
                float surge=Sin(angle)+.46f*Sin(2.74f*angle)+.19f*Cos(5.32f*angle);
                float wave=chatter*Min(1,u*14);
                for(int j=0;j<=w;j++)
                {
                    float v=j/(float)w, x=v*2-1;
                    float fin=Cos(x*3.8f+angle)+.49f*Sin(x*7.7f-angle*2.05f)+.24f*Cos(angle*5.6f+x*11.3f);
                    float lip=x+.104f*wave*(x*surge+x*x*fin);
                    float roll=row.fold*(1-x*x)+wave*.147f*fin;
                    vertices[k]=row.p+row.width*(lip*carried+roll*face+wave*.12f*x*x*surge*tangent);
                    uv[k++]=new Vector4(u,v,row.alpha,row.foam);
                }
            }
            Grid(first,n,w);
        }

        public void Draw(FlowPath path,FlowScore s,float local)
        {
            Reset();
            float t=path.ToAuthored(local);
            var contact=path.Pose(Min(local,path.Hit));
            HitPoint=Vector3.Lerp(contact.hilt,contact.tip,s.strikeFraction);
            Edge=path.Head(local);
            Wake(path,s,local,t);
            if(s.layers.Length>0) forms.Emit(this,path,s,t);
            Cut(path,s,t);
            Splash(path,s,t,contact);
            Coat(path,s,local,t);
        }

        void Wake(FlowPath path,FlowScore s,float local,float t)
        {
            const int N=74;
            float travel=FlowPath.Ramp(s.release-.05f,s.release+.14f,t)*
                (1-FlowPath.Ramp(s.rejoin-.035f,s.rejoin+.17f,t));
            float load=FlowPath.Ramp(.002f,.115f,t)*(1-FlowPath.Ramp(s.rejoin,s.rejoin+.235f,t));
            // Once a plunging wave has risen, its lip is the visible return path.
            // Fade the drawn filament into the foot instead of looping it through the barrel.
            foreach(var layer in s.layers)
                if(layer.profile==FlowSection.Surge)
                {
                    load*=1-FlowPath.Ramp(.25f,.416f,(t-s.release)/(s.rejoin-s.release)-layer.delay);
                    break;
                }
            float lag=Lerp(.084f,s.memory,travel);
            for(int layer=0;layer<s.wakeSheets;layer++)
            {
                float phase=layer*2.1f;
                int n=layer==0?N:41;
                for(int i=0;i<=n;i++)
                {
                    float u=i/(float)n, beat=Max(0,t-lag*u*(1-.058f*layer));
                    float clock=path.ToLocal(beat);
                    Vector3 center=path.Head(clock);
                    var pose=path.Pose(clock);
                    float free=FlowPath.Ramp(s.release,s.release+.115f,beat)*(1-FlowPath.Ramp(s.rejoin-.18f,s.rejoin,beat));
                    float f=phase+20*u+t*8;
                    if(beat<=s.release)
                    {
                        Vector3 basePoint=Vector3.Lerp(pose.hilt,pose.tip,.08f);
                        center=Vector3.Lerp(center,basePoint,u*(1-FlowPath.Ramp(s.release,s.release+lag,t)));
                    }
                    float belly=Pow(Max(.0001f,Sin(PI*Pow(u,.71f))),.63f);
                    float r=s.width*belly*free;
                    float width=Lerp(.018f*(1-u*.7f),s.width*belly*(s.layers.Length>0?(s.wakeSheets==1?.55f:.29f):1f),free);
                    if(layer>0)
                    {
                        center+=r*new Vector3(.46f*Cos(f*.48f+phase),.44f*Sin(f*.66f)+.74f*Cos(phase),.57f*Sin(f*.48f+phase));
                        width*=.13f+.064f*Sin(f);
                    }
                    float drain=free*Min(1,t*3)*u*u;
                    center.y-=drain*(.095f+layer*.033f);
                    rows[i]=new Row{p=center,across=Vector3.zero,width=width,
                        alpha=load*(layer==0?1:free)*(1-FlowPath.Ramp(.46f,1,u))*Lerp(1,s.freeWake,free),
                        fold=Min(1,u*12)*(.27f+.16f*Sin(f*.54f)),foam=layer==0?.08f:.55f};
                }
                Sheet(n,layer==0?10:3,t,phase);
            }
        }

        void Cut(FlowPath path,FlowScore s,float t)
        {
            const int n=62;
            float age=t-s.impact;
            float alpha=FlowPath.Ramp(s.rejoin,s.impact-.012f,t)*(1-FlowPath.Ramp(.005f,.188f,age));
            float span=Min(.195f,s.memory);
            for(int layer=0;layer<3;layer++)
            {
                for(int i=0;i<=n;i++)
                {
                    float u=i/(float)n;
                    float beat=Min(t,Max(s.rejoin,t-u*span));
                    var pose=path.Pose(path.ToLocal(beat));
                    var delta=pose.tip-pose.hilt;
                    float weight=FlowPath.Ramp(s.rejoin,s.impact-.012f,beat);
                    float amp=Sin(PI*u);
                    float extension=amp*(.20f+.27f*weight)*(1+layer*.13f);
                    float half=layer==0?.36f*(1-.84f*u):(.030f+.012f*Sin(42*u+layer));
                    float extent=layer==0?1-half:1-.19f*(layer-1);
                    Vector3 center=pose.hilt+delta*(extent+extension);
                    center.y+=layer*amp*.075f-1.35f*Max(0,t-beat)*u;
                    rows[i]=new Row{p=center,across=delta,width=half*delta.magnitude,
                        alpha=alpha*(1-FlowPath.Ramp(.36f,.99f,u))*FlowPath.Ramp(s.rejoin,s.rejoin+.07f,beat),
                        fold=.21f*amp,foam=layer==0?.11f:.54f};
                }
                Sheet(n,layer==0?9:3,t,layer*2.35f);
            }
        }

        void Splash(FlowPath path, FlowScore s, float t,FlowPose contact)
        {
            float a=t-s.impact;
            Vector3 forward=(contact.tip-contact.hilt).normalized;
            Vector3 side=(contact.tip-path.Pose(path.ToLocal(Min(t,s.impact)-.018f)).tip).normalized;
            side=Vector3.ProjectOnPlane(side,forward).normalized;
            if(side.sqrMagnitude<.05f)side=Vector3.right;
            Vector3 normal=Vector3.Cross(forward,side).normalized;
            for(int k=0;k<11;k++)
            {
                float j=(k+1)*2.39996f;
                float life=.21f+.16f*(.5f+.5f*Sin(j*2.3f));
                float q=Clamp01(a/life), alpha=a>=-.0001f?1-FlowPath.Ramp(.23f,.99f,q):0;
                Vector3 axis=(forward*(.65f+.32f*Cos(j*3))+side*Cos(j)+normal*.7f*Sin(j)).normalized;
                int n=19;
                for(int i=0;i<=n;i++)
                {
                    float u=i/(float)n, v=Max(0,q-u*.61f);
                    float distance=(.56f+(.84f+.36f*Cos(j))*v*(2-v))*(1+.28f*Sin(5*j));
                    float arc=Sin(u*PI);
                    Vector3 p=HitPoint+(1-u*.91f)*axis*distance;
                    p+=.23f*arc*Sin(j+q*3)*side+(.32f+.12f*Cos(j))*arc*forward;
                    p.y+=.26f*Sin(u*3+j)*q-4.9f*life*life*q*q;
                    rows[i]=new Row{p=p,across=Vector3.zero,width=(.003f+.061f*arc*(1+.29f*Sin(14*u+j)))*(1-q)*(k<5?1.5f:.53f),
                        alpha=alpha*(1-FlowPath.Ramp(.6f,1,u)),fold=.28f,foam=.63f};
                }
                Sheet(n,4,t,j);
            }
        }

        void Coat(FlowPath path, FlowScore s, float local, float t)
        {
            var p=path.Pose(local);
            Vector3 axis=(p.tip-p.hilt).normalized;
            Vector3 normal=Vector3.Cross(axis,Abs(axis.y)>.96f?Vector3.right:Vector3.up).normalized;
            Vector3 side=Vector3.Cross(normal,axis);
            float strength=FlowPath.Ramp(0,.069f,t)*(1-FlowPath.Ramp(.1f,.48f,t-s.impact));
            float growth=FlowPath.Ramp(0,s.touch,t);
            for(int k=0;k<2;k++)
            {
                const int n=32;
                for(int i=0;i<=n;i++)
                {
                    float u=i/(float)n;
                    float arc=4.1f*u-5*t+k*1.57f;
                    float pool=1-FlowPath.Ramp(0,.23f,u);
                    rows[i]=new Row{p=Vector3.Lerp(p.hilt,p.tip,growth*(1-.94f*u)),across=side*Sin(arc)+normal*Cos(arc),
                        width=(.022f+.021f*pool+.013f*Sin(PI*u))*(.92f+.11f*Sin(u*29-24*t)),
                        alpha=strength*(.8f+.2f*pool)*(1-FlowPath.Ramp(.85f,1,u)),fold=0,foam=.34f+.24f*pool};
                }
                Sheet(n,4,t,2*k,.32f);
            }
        }
    }
}
