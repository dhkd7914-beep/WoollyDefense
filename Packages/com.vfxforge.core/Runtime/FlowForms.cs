using System;
using UnityEngine;
using static UnityEngine.Mathf;
using static VfxForge.FlowPath;

namespace VfxForge
{
    /// Stackable sections on the same moving spine, in metres and turns.
    public enum FlowSection { Ribbon, Round, Breaker, Crest, Fin, Surge }
    [Serializable]
    public sealed class FlowLoft
    {
        public FlowSection profile;
        public int segments=72,sides=9;
        public float span=.4f, delay, size=.2f, thickness=.8f, twist, wave=.04f, cycles=1, spin=1, bank, foam;
        public float offset, taper=1, tip=.5f, lift, incline;
        public float floor, breadth=1.12f, fracture;
        public bool crown;
        public float jaw=.5f, scale=.46f;
        public void Validate()
        {
            if(!Enum.IsDefined(typeof(FlowSection),profile) || segments<4 || segments>220 || sides<2 || sides>36 ||
               !(span>.01f && span<=1.6f && delay>=0 && delay<=.95f && size>.0001f && size<=5 && thickness>0 && thickness<=5 &&
                 Abs(twist)<=20 && Abs(wave)<=5 && Abs(cycles)<=40 && Abs(spin)<=15 && Abs(bank)<=720 && foam>=0 && foam<=1 &&
                 Abs(offset)<=5 && taper>=0 && taper<=4 && tip>=0 && tip<=4 && Abs(lift)<6 && Abs(incline)<=5 &&
                 Abs(floor)<100 && fracture>=0 && fracture<=1 && breadth>.01f && breadth<20 && jaw>=0 && jaw<=1.5f && scale>.01f && scale<=4))
                throw new ArgumentException("Invalid loft profile or section dimensions.");
        }
    }

    /// Transports a stable basis along the recorded water path, then sweeps open and
    /// closed sections. The same ordered grid can be baked into a vertex texture.
    public sealed class FlowForms
    {
        const float Tau=2*PI;
        readonly Vector3[] centers=new Vector3[224], axes=new Vector3[224], up=new Vector3[224], lateral=new Vector3[224];
        readonly float[] radius=new float[224], mask=new float[224], theta=new float[224];
        TideSurface ornament;
        readonly FlowSurge surge=new FlowSurge();
        public void Emit(FlowSurface dst,FlowPath path,FlowScore score,float t)
        {
            int n=0;
            float duration=score.rejoin-score.release;
            bool after=score.runoff.Length>0 && t>=score.impact;
            float q=after?(t-score.impact)/score.runoffDuration:(t-score.release)/duration;
            float size=after?score.runoffSize:1;
            var rotation=Quaternion.Euler(0,path.Yaw,0);
            foreach(var layer in score.layers)
            {
                if(layer.profile==FlowSection.Surge)
                {
                    surge.Draw(dst,path,score,layer,t);
                    n++;
                    continue;
                }
                int seg=layer.segments;
                float phase=(q-layer.delay);
                float life=Ramp(0,.093f,phase)*(1-Ramp(after?.59f:.79f,1,q));
                // Keep the same number and order of vertices before release and after recall.
                for(int i=0;i<=seg;i++)
                {
                    float u=i/(float)seg;
                    float age=Clamp01(phase-u*layer.span);
                    Vector3 pos=after?path.After(dst.HitPoint,age):path.Head(path.ToLocal(score.release+duration*age));
                    float a=Tau*(u*layer.cycles+phase*layer.spin);
                    float taper=Pow(Max(0,1-u),layer.taper);
                    float grow=Ramp(0,.09f,age);
                    float k=Sin(PI*u);
                    float w=layer.wave*(.75f+.25f*Sin(2.73f*a+q*18))*Min(1,u*7);
                    theta[i]=a;
                    Vector3 offset=new Vector3(Cos(a)*w,Sin(a)*w+layer.lift*k+layer.incline*u,0);
                    centers[i]=pos+rotation*offset*grow*size;
                    radius[i]=layer.size*size*grow*life*taper*Lerp(layer.tip,1,Ramp(0,.18f,u));
                    mask[i]=life*grow*(1-Ramp(.78f,1,u));
                }
                // The crown follows the longer local tangent. A single sample can reverse
                // when the lift slows at the top of its arch.
                for(int i=0;i<=seg;i++)
                {
                    var direction=centers[Max(0,i-2)]-centers[Min(seg,i+2)];
                    var f=direction.sqrMagnitude>1e-8f ? direction.normalized:i>0?axes[i-1]:Vector3.forward;
                    axes[i]=f;
                    if(i==0)
                    {
                        Vector3 side=Vector3.Cross(f,Vector3.up);
                        lateral[i]=side.sqrMagnitude>.0001f?side.normalized:Vector3.left;
                    }
                    else
                    {
                        var slide=Vector3.ProjectOnPlane(lateral[i-1],f);
                        lateral[i]=slide.sqrMagnitude>1e-6f?slide.normalized:Vector3.Cross(f,up[i-1]).normalized;
                    }
                    up[i]=Vector3.Cross(lateral[i],f).normalized;
                }
                if(layer.profile==FlowSection.Ribbon || layer.profile==FlowSection.Fin)
                {
                    for(int i=0;i<=seg;i++)
                    {
                        float u=i/(float)seg, a=layer.bank*Deg2Rad+Tau*layer.twist*u;
                        var y=Cos(a)*up[i]+Sin(a)*lateral[i];
                        float scallop=layer.profile==FlowSection.Fin?.66f+.34f*Sin(theta[i]):1;
                        dst.Section(i)=new FlowSurface.Row {
                            p=centers[i]+y*(layer.offset*mask[i]+(layer.profile==FlowSection.Fin?radius[i]*scallop:0)),
                            across=y,width=radius[i]*scallop,alpha=mask[i],foam=layer.foam,
                            fold=.27f*layer.thickness*Sin(theta[i]+n)
                        };
                    }
                    dst.Sheet(seg,layer.sides,t,n*1.27f,.72f);
                }
                else if(layer.profile==FlowSection.Round) Tube(dst,layer,t);
                else Break(dst,layer,t,phase,path.Yaw,life,size);
                if(layer.crown)
                {
                    if(ornament==null) ornament=new TideSurface();
                    ornament.Clear();
                    float bite=Ramp(.30f,.55f,phase)*(1-Ramp(.68f,.79f,phase));
                    RiverMotion.Crown(ornament,centers[0],axes[0],up[0],lateral[0],t,Max(.002f,layer.scale*size*life),.094f+bite*layer.jaw);
                    dst.Import(ornament,life);
                }
                n++;
            }
        }

        void Tube(FlowSurface dst,FlowLoft layer,float t)
        {
            int seg=layer.segments,w=layer.sides;
            int first=dst.Reserve(seg,w),k=first;
            for(int i=0;i<=seg;i++)
            {
                float u=i/(float)seg;
                for(int j=0;j<=w;j++)
                {
                    float v=j/(float)w, a=Tau*(v+u*layer.twist)+layer.bank*Deg2Rad;
                    float r=radius[i]*(1+.089f*Sin(3*a+theta[i])+.059f*Cos(6*a+33*u+t*6));
                    dst.vertices[k]=centers[i]+up[i]*(r*Cos(a)+mask[i]*layer.offset)+lateral[i]*(layer.thickness*r*Sin(a));
                    dst.uv[k++]=new Vector4(u,v,mask[i],-1-layer.foam);
                }
            }
            dst.Grid(first,seg,w);
        }

        // A moving lip peels over a standing trough. The lip profile winds forward
        // with a different phase at each longitudinal station. The side jets share
        // that section, so they cannot float away when the crest changes height.
        void Break(FlowSurface dst,FlowLoft layer,float t,float phase,float yaw,float life,float size)
        {
            int n=layer.segments,w=layer.sides;
            int first=dst.Reserve(n,w),k=first;
            bool crest=layer.profile==FlowSection.Crest;
            Vector3 front=Quaternion.Euler(0,yaw+layer.bank,0)*Vector3.forward;
            Vector3 side=new Vector3(front.z,0,-front.x);
            float travel=Ramp(.03f,.37f,phase);
            float breakage=Ramp(.48f,.87f,phase);
            Vector3 center=Vector3.Lerp(centers[0],centers[Mathf.Min(n,n/6)],.29f);
            float height=layer.size*size*life*(.61f+.39f*travel);
            for(int i=0;i<=n;i++)
            {
                float u=i/(float)n,x=2*u-1;
                float swell=Max(0,Sin(PI*u));
                float ridge=Pow(swell,.42f)*(.91f+.08f*Cos(x*6-4*t)+.065f*Sin(x*10+6*t));
                // Wind pulls a few longer, still connected tongues off the crest. A rolling
                // breaker collapses progressively across its width, never as a rigid arch.
                float cut=layer.fracture;
                float wind=(x-.13f*phase);
                float chop=.56f*Sin(10*wind+4.1f*t)+.28f*Sin(23*wind-2.81f*t)+.16f*Cos(41*wind+6*t);
                float reach=Pow(Clamp01(.52f+.31f*Sin(32*wind-5*t)+.24f*Cos(61*wind+7*t)+.17f*Sin(87*wind-4*t)),2.4f);
                float topple=Ramp(.33f+.18f*x+.14f*chop,.75f+.12f*x,phase);
                float scale=height*ridge*(1+cut*(.15f*chop+.094f*Sin(6*x+8*t)-.24f*topple));
                var bottom=center+side*(x*layer.breadth*size*(.43f+.57f*life))+front*(x*x*.38f*size);
                bottom.y=layer.floor+.028f;
                float breakup=.58f+.49f*Sin(x*4-4*phase)+.14f*Sin(19*x+7*t);
                float tilt=Clamp01(breakage*breakup+.04f*Cos(theta[i]));
                for(int j=0;j<=w;j++)
                {
                    float v=j/(float)w, h=crest?.879f+v*.148f:v;
                    float lip=Ramp(.58f,1,h);
                    float tongue=Ramp(.72f,1,h);
                    float curl=Max(0,h-.37f)/.63f*(3.64f+tilt*.62f+breakage*.44f+
                        cut*(-.54f+.71f*topple+.36f*chop+.67f*(reach-.4f)*tongue));
                    float longitudinal=-1.55f*Pow(Max(0,1-h/.5f),2)+.97f*(1-Cos(curl))+.09f*lip;
                    float y=1.33f*Ramp(0,.46f,h)+.98f*Sin(curl)-lip*.18f*tilt;
                    float strands=.11f*Sin(28*x+17*h+5*t)+.059f*Cos(49*x-16*t)+.026f*Sin(79*x+t*13);
                    float noise=layer.wave*Sin(24*x+15*h-8*t);
                    float surge=lip*(strands+noise);
                    if(cut>0)
                    {
                        float creases=.032f*Sin(31*x+5*h-4*t)+.023f*Cos(54*x+7*h-7*t);
                        float crown=Ramp(.28f,.72f,h);
                        float fray=(.105f+.63f*reach)*tongue*cut;
                        y+=cut*crown*(creases+.11f*chop*Sin(12*h+9*x+4*t)-.19f*topple);
                        y+=fray*(.92f-2.01f*topple-.49f*tongue);
                        longitudinal+=cut*(crown*chop*.25f+.32f*topple+.41f*creases)+fray*(.63f+.68f*topple);
                        surge+=cut*lip*(.079f*Sin(47*x+18*h-6*t)+.13f*chop);
                    }
                    Vector3 p=bottom+front*(scale*(longitudinal*layer.thickness+surge))+
                        Vector3.up*Max(0,scale*(y+surge*1.38f+.045f*Sin(18*h+7*x-4*t)));
                    p+=side*(scale*lip*.11f*Sin(theta[i]+h));
                    dst.vertices[k]=p;
                    float opacity=life*Ramp(0,.5f,swell)*(crest?.61f:Ramp(0,.16f,h)*.8f);
                    float aeration=layer.foam+lip*.18f+cut*(.16f*tongue+.24f*reach*lip+.07f*topple);
                    dst.uv[k++]=new Vector4(u,v,opacity,Min(1.5f,aeration));
                }
            }
            dst.Grid(first,n,w);
        }
    }
}
