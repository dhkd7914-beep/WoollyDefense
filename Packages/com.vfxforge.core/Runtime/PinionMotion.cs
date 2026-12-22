using UnityEngine;

namespace VfxForge
{
    /// Deterministic bow, wing and falling-lance poses. The sequencer owns flight and hit stops.
    public sealed class PinionMotion : VfxArticulated
    {
        public enum Action { Vault, Nock, Bolt, Crown, Quill, Talon, Seal }
        public Action action;
        public MeshRenderer[] parts;
        public const float Draw = .80f;
        static readonly Vector3 X=Vector3.right, Y=Vector3.up, Z=Vector3.forward;
        static readonly int Pose=Shader.PropertyToID("_Pinion");
        MaterialPropertyBlock block;
        Quaternion launch, spread=Quaternion.identity;
        Vector3 displacement;
        float bank;
        Transform fingers, target, bow;
        static float S(float t,float a,float b) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));

        float flightSeconds, poseRate = 1f;

        public override float DefaultLife => action switch
        {
            Action.Nock => 1.05f,
            Action.Bolt => .34f,
            Action.Quill => .86f,
            Action.Seal => .79f,
            Action.Crown => .58f,
            Action.Vault => .50f,
            _ => .91f
        };

        public override void BindForPlayback(in VfxPlayback playback, in VfxFlight flight)
        {
            flightSeconds = flight.seconds;
            poseRate = playback.Rate ?? 1f;
            // A standalone fixture uses the launch axes, never another rig in the scene.
            fingers = playback.Bow?.StringHand;
            target = playback.Bow?.Target;
            bow = playback.Bow?.Bow;
        }

        public override void ReleasePlayback()
        {
            fingers = target = bow = null;
            flightSeconds = 0f;
            poseRate = 1f;
        }

        void Piece(int i, Vector3 p, Quaternion q, Vector3 scale,float t,float alpha,float pulse,float style)
        {
            MeshRenderer r=parts[i];
            r.enabled=alpha>.002f;
            if (!r.enabled) return;
            var tr=r.transform;
            tr.localPosition=displacement+spread*p;
            tr.localRotation=spread*q;
            tr.localScale=scale;
            if (block==null) block=new MaterialPropertyBlock();
            block.SetVector(Pose,new Vector4(t,Mathf.Clamp01(alpha),pulse,style));
            r.SetPropertyBlock(block);
        }

        void Ray(int i,Vector3 a,Vector3 b,Vector3 side,float width,float t,float alpha,float flash,float style)
        {
            var d=b-a;
            var axis=d.sqrMagnitude>.0000001f ? d.normalized : Z;
            var up=Vector3.Cross(axis,side);
            if (up.sqrMagnitude<.001f) up=Vector3.Cross(axis,Mathf.Abs(axis.y)>.95f?Z:Y);
            Piece(i,a,Quaternion.LookRotation(axis,up),new Vector3(width,width,d.magnitude),t,alpha,flash,style);
        }

        void Bow(float t)
        {
            if (t<=.00001f) launch = transform.rotation;
            var forward=target ? target.position-transform.position : launch*Z;
            if (forward.sqrMagnitude < 1e-8f) forward = launch*Z;
            var q=Quaternion.Inverse(transform.rotation)*Quaternion.LookRotation(forward,Mathf.Abs(forward.normalized.y)>.999f ? Z:Y);
            var right=q*X; var up=q*Y; var aim=q*Z;
            float draw=S(t,0,Draw-.047f), release=S(t,Draw,Draw+.097f);
            float alpha=S(t,0,.098f)*(1-S(t,Draw,Draw+.21f));
            float flash=S(t,Draw-.141f,Draw)*(1-S(t,Draw,Draw+.116f));
            var vertical=transform.InverseTransformDirection(Y);
            var back=Vector3.Cross(vertical,right);
            float fold=VfxArrayLayout.Ease(t,Draw-.131f,Draw+.057f);
            var kit=NockLayout.FromLength(parts.Length);
            var wings=kit.Wings;
            var nock=fingers ? transform.InverseTransformPoint(fingers.position) : -aim*(.27f+.44f*draw);
            nock=Vector3.Lerp(nock,-aim*.07f,release);
            for (int side=0;side<wings.Sides;side++)
            {
                int sign=wings.Sign(side);
                var x=right*sign;
                var horn=bow ? transform.InverseTransformPoint(bow.TransformPoint(new Vector3(0,sign*.728f,-.155f)))
                    : up*(sign*.717f)-aim*.124f;
                Ray(side,horn,nock,x,.009f,t,alpha,flash,2);
                // The primary vanes originate *behind* the bow. The central opening protects
                // the archer's face and draw hand, including a view straight down the shaft.
                Vector3 joint=back*.84f+x*.788f+vertical*.046f;
                var pivot=joint*(1-fold)*S(t,0,.257f);
                Ray(kit.Root(side),pivot+x*.16f,up*.086f,x+vertical,.112f,t,alpha*(1-fold),flash,.23f);
                for (int i=0;i<wings.Count;i++)
                {
                    float u=wings.U(i);
                    float open=wings.Reveal(i,t,.012f,.35f,8*.029f,8*.036f);
                    var start=pivot+(vertical*(.358f-u*.688f)+x*(u*.175f))*open*(1-fold);
                    var sweep=x*(2.56f+.719f*Mathf.Sin(u*3.14f)-1.99f*u)
                        +vertical*(1.87f-3.42f*u+.251f*Mathf.Cos(u*5.3f))+back*(.34f+.68f*u);
                    var d=Vector3.Lerp(vertical*(.35f+.33f*u)+back*.32f,sweep,open);
                    d=Vector3.Lerp(d,aim*(.31f+.20f*u)+x*.117f,fold);
                    var normal=Vector3.Cross(-back,d);
                    Ray(kit.Wing(side,i),start,start+d,normal*sign,.063f+.143f*open,t,
                        alpha*wings.Reveal(i,t,0,.106f,8*.029f,8*.029f)*(1-fold)*(1-fold),flash,.32f*u);
                }
            }
            var tip=aim*(.14f+.28f*draw);
            Ray(kit.Shaft,nock,Vector3.zero,right,.032f,t,alpha*(1-release),flash,2);
            Ray(kit.Shaft+1,Vector3.zero,tip,right,.032f,t,alpha*(1-release),flash,2);
            Ray(kit.Tip,tip-aim*.247f,tip,right,.11f,t,alpha*(1-release),flash,1);
        }

        void Arrow(float t,bool large)
        {
            // Path and collapse stay on the flight clock even if the feathers animate faster.
            float duration = flightSeconds > 0f ? flightSeconds : DefaultLife;
            float travel = flightSeconds > 0f ? t / Mathf.Max(.000001f, poseRate) : t;
            if (!large)
            {
                // The two branches fan out, then meet their original world-space targets.
                // Tilt each arrow along the derivative of its added lateral arc.
                if(t<=.00001f) bank=Mathf.Sign(transform.forward.x);
                float k=Mathf.Clamp01(travel/duration);
                float swing=1.52f*bank*Mathf.Lerp(.7f,1.4f,Mathf.InverseLerp(.72f,1.26f,transform.lossyScale.x));
                displacement=transform.InverseTransformVector(X*(4*k*(1-k)*swing));
                Vector3 tangent=transform.forward*Mathf.Lerp(3.74f,14.3f,Mathf.Abs(2*k-1))+X*(swing*4*(1-2*k));
                spread=Quaternion.FromToRotation(Z,transform.InverseTransformDirection(tangent.normalized));
            }
            float flash=(1-S(t,0,.11f))+S(travel,duration-.107f,duration);
            float grow=S(t,0,large ? .134f:.166f);
            float a=1-S(travel,duration,duration+.107f);
            float length=large ? .525f+grow*2.94f:.47f+grow*1.18f;
            // Extrude from the wrist only as the shot travels, keeping the fletching off the face.
            if(large) length=Mathf.Min(length,.079f+11.37f*t);
            float r=large ? .088f+grow*.189f:.098f;
            r=Mathf.Min(r,length*.235f);
            Ray(0,-Z*length,Vector3.zero,X,r*.138f,t,a,flash,2);
            for (int i=0;i<4;i++)
            {
                var d=Quaternion.AngleAxis(90*i+124*t,Z)*X;
                Ray(1+i,-Z*(3.64f*r),Z*.014f,d,r,t,a,flash,1);
                var p=-Z*(length*.46f);
                Ray(5+i,p,-Z*length+d*r*1.46f,d,r*.57f,t,a,flash,0);
            }
            for(int i=0;i<2;i++)
                Piece(9+i,-Z*length,Quaternion.AngleAxis(i*180-607*t,Z),
                    new Vector3(r*1.63f,r*1.63f,length),t,a*grow*.384f,flash,3);
        }

        void Burst(float t,bool vault,bool seal)
        {
            float life=vault ? .47f:seal ? .689f:.37f;
            float a=(1-S(t,.121f,life));
            float flash=1-S(t,.016f,.167f);
            float open=1-Mathf.Pow(1-Mathf.Clamp01(t/life),4);
            float radius=(vault?1.53f:seal?1.96f:1.24f)*(.18f+.84f*open);
            // A hit stop can hold the first local pose. Expose the arrow crown on contact
            // while preserving the slower expansion of the ground seal and the bow vault.
            float strike=vault || seal ? 0 : 1-S(t,.003f,.085f);
            radius=Mathf.Lerp(radius,1.06f+.12f*open,strike);
            for(int i=0;i<2;i++)
            {
                var q=Quaternion.AngleAxis(i*180-163*t,Y);
                if(!seal && !vault) q=Quaternion.AngleAxis(i*180-260*t,Z)*Quaternion.Euler(90,0,0);
                Piece(i,Vector3.zero,q,new Vector3(radius,.98f*radius,radius),t,a,flash,3);
            }
            for(int i=0;i<10;i++)
            {
                var d=Quaternion.AngleAxis(36*i,Y)*Z;
                float h=.69f+.32f*Mathf.Cos(i*2.53f);
                var dir=vault?d*.73f+Y*.47f:seal?d*.78f+Y*(.855f*h):
                    Quaternion.AngleAxis(36*i,Z)*Y-Z*.32f;
                var side=Vector3.Cross(dir,vault||seal?Y:Z);
                float reach=h+strike*(i%2==0 ? .34f:.10f);
                Ray(i+2,d*.034f,dir*radius*reach,side,(vault ? .094f:seal ? .132f:.076f+.044f*strike)*h,t,
                    a*(1-S(t,life*.32f,life)),flash+.82f*strike,seal?0:1);
            }
        }

        public override void Sample(float t)
        {
            displacement=Vector3.zero; spread=Quaternion.identity;
            switch(action)
            {
                case Action.Nock: Bow(t); break;
                case Action.Bolt: Arrow(t,true); break;
                case Action.Quill: Arrow(t,false); break;
                case Action.Talon:
                    float a=S(t,0,.06f)*(1-S(t,.37f,.882f));
                    float h=1.6f+.65f*(1-S(t,0,.09f));
                    Ray(0,Vector3.zero,Y*h,X,.026f,t,a,.21f,4);
                    Ray(1,Y*h,Y*(h-.69f),X,.215f,t,a,.27f,0);
                    Ray(2,Y*h,Y*(h-.69f),Z,.215f,t,a,.27f,0);
                    break;
                default: Burst(t,action==Action.Vault,action==Action.Seal); break;
            }
        }
    }
}
