using UnityEngine;
using static UnityEngine.Mathf;
using static VfxForge.FlowPath;

namespace VfxForge
{
    // A plunging section, with the oldest water at the foot. Only the front lip
    // catches the blade. Sections released by the cut arrive at the target in order.
    internal sealed class FlowSurge
    {
        static float Cube(float x)=>x*x*x;
        struct Section { public float age, flow, run; public Vector3 target; }
        readonly Section[] sections=new Section[37];

        public void Draw(FlowSurface mesh,FlowPath path,FlowScore score,FlowLoft layer,float t)
        {
            int n=layer.segments,w=layer.sides;
            int first=mesh.Reserve(n,w),k=first;
            float interval=score.rejoin-score.release;
            float q=(t-score.release)/interval-layer.delay;
            float hit=t-score.impact;
            float rise=Ramp(.18f,.62f,q),tide=Ramp(.41f,.94f,q);
            float catchUp=Ramp(.775f,.996f,q);
            float height=layer.size*rise*(.84f+.16f*tide);
            float width=layer.breadth;
            float outlet=score.runoffDuration;
            Vector3 pivot=path.Pose(path.ToLocal(score.release)).pivot;
            pivot.y=layer.floor+.023f;
            var rot=Quaternion.Euler(0,path.Yaw+layer.bank,0);
            var front=rot*Vector3.forward;
            var side=rot*Vector3.right;
            float origin=-3.16f+.82f*tide+layer.offset;
            float drift=layer.spin*t;
            // Time of flight is constant across a row. Resolve it once per section.
            for(int j=0;j<=w;j++)
            {
                float v=j/(float)w;
                float beat=t-layer.span*Pow(1-v,1.13f);
                float age=beat-score.impact;
                float turn=Ramp(score.rejoin+.04f,score.impact+.012f,beat);
                var target=path.Head(path.ToLocal(Min(score.impact,Max(score.release,beat))));
                if(age>=0)target=path.After(mesh.HitPoint,Clamp01(age/outlet));
                sections[j]=new Section {age=age,run=Ramp(0,.21f,age),target=target,
                    flow=Lerp(Ramp(.665f,.996f,v)*catchUp,1,turn)};
            }
            for(int i=0;i<=n;i++)
            {
                float u=i/(float)n,x=u*2-1;
                float foot=Ramp(0,.45f,1-Abs(x));
                float rib=.56f*Sin(12*x-4.7f*drift)+.27f*Sin(27*x+6.2f*drift)+.17f*Sin(47*x-8.3f*drift);
                float rill=Pow(Clamp01(.44f+.32f*Sin(42*x+drift*8)+.21f*Sin(78*x-drift*6)+.18f*Cos(123*x+drift*5)),2.2f);
                float peel=Ramp(.41f+.10f*x,.91f+.05f*x,q);
                float swell=(1-.28f*x*x)*(.94f+.06f*Sin(5*x+3*drift)+.098f*layer.fracture*rib);
                float radius=height*swell;
                float curlPeak=1.73f+1.10f*peel+.22f*x+.15f*rib;
                float core=origin-.26f*x+.19f*x*x+.091f*rib*rise;
                float wet=Ramp(.153f,.33f,q)*(1-Ramp(.33f,.82f,hit/outlet));
                for(int j=0;j<=w;j++)
                {
                    float v=j/(float)w;
                    float edge=Ramp(.73f,1,v),top=Ramp(.27f,.68f,v),strand=rill*edge*layer.fracture;
                    float climb=Clamp01(v/.36f),roll=Clamp01((v-.36f)/.64f);
                    float angle=roll*curlPeak;
                    float curve=layer.thickness*(1-Cos(angle));
                    float z=core+(1.01f+.28f*rib)*Cube(1-climb)+radius*(curve+.061f*Sin(3.7f*roll+q*9)*roll);
                    float y=radius*(1.09f*climb*climb+.99f*Sin(angle)+.06f*Sin(9*roll-4*t)*roll);
                    float eddies=layer.wave*(.57f*Sin(27*x+13*v-9*t)+.28f*Cos(54*x-17*v+8*t)+.15f*Sin(118*x+7*v-16*t));
                    y+=rise*(eddies*climb+.33f*strand*(1-1.73f*peel)+.1f*edge*rib);
                    z+=.43f*strand+.063f*top*Sin(8*x+13*v-5*drift);
                    Vector3 p=pivot+side*(width*x*(1.2f-.68f*top)+top*layer.lift)+front*z+Vector3.up*Max(0,y);
                    // A narrow stream ties the mouth of the breaker to a real, retimed weapon.
                    // Time of flight runs from the lip towards the foot without a topology swap.
                    var s=sections[j];
                    float age=s.age,run=s.run;
                    float tail=Sin(PI*v);
                    float split=Clamp01(age*6);
                    float fan=width*x*(.136f+.24f*tail+.81f*run);
                    float frontEdge=Ramp(.006f,.207f,age);
                    float splitFoam=Clamp01(.54f+.3f*Sin(9*x+5*v+t*3)+.16f*Sin(44*x+6*t)+.12f*rib);
                    float reach=.14f*Sin(16*x+3*v)+.079f*Cos(43*x-5*v+drift*4)+.21f*splitFoam;
                    float throwHeight=frontEdge*(.37f+.31f*rill+.42f*splitFoam)*(.46f+.54f*x+.23f*rib);
                    float tongue=run*(.17f*x*x+.35f*strand+.12f*rib+.08f*Cos(8*x+14*v-9*t));
                    float lift=throwHeight+.51f*tail*(1-run)+tongue*Ramp(0,.3f,age)+(.06f+.19f*tail)*Sin(10*x+7*v+8*t)*x;
                    Vector3 jet=s.target+side*fan+front*(.077f*tail*rib+split*(.47f*strand-.13f*x*x+reach))+
                        Vector3.up*(lift+(.071f+.17f*run)*Sin(6*x+6*t)*x);
                    p=Vector3.Lerp(p,jet,s.flow);
                    p.y=Max(p.y,pivot.y);
                    mesh.vertices[k]=p;
                    float breakEdge=layer.foam+layer.fracture*(.106f*top+.26f*edge+.41f*strand+.31f*run+.45f*(1-Ramp(.12f,.29f,v)));
                    float sheet=wet*foot*Ramp(.0f,.14f,v)*(.93f+.07f*edge);
                    sheet*=(1-Ramp(.22f+.14f*splitFoam,.87f,age/outlet))*(1-Ramp(.03f,.38f,hit)*(1-Ramp(.13f,.63f,v)));
                    sheet*=1-.31f*(1-Ramp(.2f,.9f,v))*Ramp(.82f,1,q);
                    mesh.uv[k++]=new Vector4(u,.046f+.887f*v,sheet,Clamp(breakEdge,0,1.48f));
                }
            }
            mesh.Grid(first,n,w);
        }
    }
}
