using UnityEngine;
using static VfxForge.TideSurface;

namespace VfxForge
{
    // A continuous swimming spine. During collapse its cross-sections become
    // narrower streams on the same centreline, with a delay from snout to tail.
    public sealed class RiverMotion:TidePose
    {
        const int N=204;
        public const float Contact=3.32f;
        public override float DefaultLife=>4.84f;
        float? contact;
        public override float LifeFor(in VfxPlayback p)=>DefaultLife+(p.ContactTime??Contact)-Contact;
        public override void BindForPlayback(in VfxPlayback p,in VfxFlight f)
        {
            contact=p.ContactTime;
        }
        public override void ReleasePlayback(){contact=null;}
        static readonly Vector3[] Rail={
            new Vector3(1.20f,.72f,-.59f),new Vector3(.16f,.91f,-.29f),
            new Vector3(-1.12f,1.01f,.23f),new Vector3(-2.35f,.71f,.55f),
            new Vector3(-2.66f,.12f,.90f),new Vector3(-2.03f,-.43f,1.32f),
            new Vector3(-.44f,-.55f,1.57f),new Vector3(1.35f,-.39f,1.42f),
            new Vector3(2.61f,-.66f,.71f),new Vector3(2.25f,-1.26f,-.22f),
            new Vector3(.49f,-1.33f,-.53f),new Vector3(-1.31f,-1.29f,-.50f),
            new Vector3(-3.18f,-1.59f,-.10f)
        };
        readonly Vector3[] spine=new Vector3[N+1], belly=new Vector3[N+1];
        readonly float[] rates=new float[N+1], melts=new float[N+1];
        static Vector3 Knot(float f)
        {
            int i=Mathf.Clamp(Mathf.FloorToInt(f),0,Rail.Length-2);
            var a=Rail[Mathf.Max(i-1,0)]; var b=Rail[i]; var c=Rail[i+1];
            var d=Rail[Mathf.Min(Rail.Length-1,i+2)];
            float s=f-i;
            return b+.5f*s*((c-a)+s*((2*a-5*b+4*c-d)+s*(3*b-a-3*c+d)));
        }

        void Trace(float t,float recoil,float strike)
        {
            float turn=3.8f*(1-S(.28f,1.86f,t));
            for(int i=0;i<=N;i++)
            {
                float u=i/(float)N;
                float wave=Tau*u*1.52f-t*3.59f;
                float rise=S(.16f+.47f*u,1.55f+.52f*u,t);
                float local=t-u*.73f;
                float melt=S(2.74f,3.11f,local);
                float drop=S(2.91f,Contact,local);
                float lag=S(2.24f,2.52f,local)*(1-S(2.52f,2.82f,local));
                float snap=S(2.52f,2.82f,local);
                float neck=1-S(.018f,.48f,u);
                if(i==0){lag=recoil; snap=strike;}
                var c=Knot(Mathf.Lerp(turn,Rail.Length-1,u));
                c.x+=.15f*Mathf.Cos(wave)+(.51f*snap-.53f*lag)*neck;
                c.y+=.132f*Mathf.Sin(wave)+(.19f*lag-.61f*snap)*neck;
                c.z+=.31f*Mathf.Sin(wave+.73f)-.42f*snap*neck;
                c=Vector3.Lerp(P(-1.62f+.26f*c.x,-1.89f,.24f*c.z),c,rise);
                c.x+=melt*(.23f*Mathf.Sin(29*u+8*t)+.30f*neck);
                c.y=Mathf.Lerp(c.y,-1.89f,drop*drop);
                spine[i]=c;
                melts[i]=melt;
                rates[i]=(.321f+.057f*Mathf.Sin(u*9.1f+.34f))*(1-.49f*u)*(1-S(.77f,1,u))
                    *S(.21f+u*.72f,1.12f+u*.63f,t)*(1-S(Contact-.02f,Contact+.20f,local));
            }
            for(int i=0;i<=N;i++)
            {
                var tangent=spine[Mathf.Min(N,i+1)]-spine[Mathf.Max(0,i-1)];
                var v=Vector3.Cross(Vector3.forward,tangent);
                belly[i]=v.sqrMagnitude>.0000001f?v.normalized:Vector3.down;
            }
        }
        void Body(TideSurface g,float t)
        {
            for(int pass=0;pass<3;pass++)
            {
                for(int i=0;i<=N;i++)
                {
                    float r=rates[i]*(1-melts[i]);
                    var c=spine[i];
                    if(pass==1)c+=(.74f*belly[i]+Vector3.back*.34f)*r;
                    if(pass==2)c-=(.86f*belly[i]+Vector3.forward*.22f)*r;
                    float w=pass==0?1:pass==1?.28f:.135f;
                    g.Point(i,c,r*w,r*(pass==0?.96f:pass==1?.56f:.44f));
                }
                g.Tube(N,pass==0?22:11,pass==0?Scale:pass==1?Belly:Water,pass*.14f);
            }
            // Each fin points down the body, laid back by the travelling bend.
            for(int i=6;i<N-3;i+=4)
            {
                float u=i/(float)N;
                float r=rates[i]*(1-melts[i]);
                if(r<.007f)continue;
                var n=-belly[i];
                var along=(spine[i+1]-spine[i-1]).normalized;
                float run=r*(1.10f+.13f*Mathf.Cos(t*5-34*u));
                var p=spine[i]+n*.85f*r;
                g.Arc(p,p+n*run+along*.16f*r,p+along*1.37f*r+n*run*.58f,
                    r*.365f,0,i%12==6?Pearl:Water,.44f,7,6);
            }
            // Scales liquefy into actual round sections, not detached sparks.
            if(t<2.70f)return;
            for(int k=0;k<7;k++)
            {
                for(int i=0;i<=N;i++)
                {
                    float u=i/(float)N,m=melts[i],r=rates[i];
                    float phase=k*2.39996f+17*u-6*t;
                    var p=spine[i]+(belly[i]*Mathf.Sin(phase)+Vector3.forward*Mathf.Cos(phase))*r*m*1.13f;
                    p.x+=.114f*m*Mathf.Sin(phase+46*u);
                    p.y=Mathf.Max(-1.94f,p.y);
                    float width=r*m*(.85f+.22f*Mathf.Cos(50*u-16*t+k))*(k<3?.71f:.20f);
                    g.Point(i,p,width,width*.83f);
                }
                g.Tube(N,9,k<5?Water:Foam,.27f*k);
            }
        }

        void Paw(TideSurface g,int joint,float t,int side,bool rear)
        {
            float k=rates[joint]*(1-melts[joint])*(rear?2.32f:2.86f);
            if(k<.04f)return;
            float beat=Mathf.Sin(t*4.5f-.051f*joint+.9f*side);
            var p=spine[joint];
            var elbow=p+k*P(-.30f,-.36f-.09f*beat,side*.44f);
            var wrist=p+k*P(.12f+.27f*beat,-.69f+.11f*beat,.81f*side);
            var pad=wrist+k*P(.22f,.045f,.08f*side);
            g.Arc(p,elbow+k*P(.06f,.23f),elbow,.168f*k,.120f*k,Scale,1,12);
            g.Arc(elbow,elbow+k*P(.025f,-.36f),wrist,.124f*k,.074f*k,Water,1,12);
            g.Arc(wrist,wrist+k*P(.07f,-.023f),pad,.076f*k,.117f*k,Belly,1,8);
            for(int a=-1;a<=1;a++)
            {
                var knuckle=pad+k*P(.152f,.06f+.107f*a,side*.114f*a);
                var claw=knuckle+k*P(.096f,-.172f+.087f*a,.144f*side*a);
                g.Arc(pad,knuckle+k*P(-.11f,.06f),knuckle,.059f*k,.042f*k,Brass,1,8);
                g.Arc(knuckle,claw+k*P(.095f,.083f),claw,.046f*k,0,Pearl,1,9);
            }
            g.Arc(elbow,elbow+k*P(-.20f,-.19f),elbow+k*P(-.36f,-.11f),.071f*k,0,Pearl);
        }
        // Head coordinates follow the muzzle, forehead and cheek planes in 3D.
        // Jaw, swept beard, antler branches and pupils move with their sockets.
        void Head(TideSurface g,float t,float recoil,float strike)
        {
            float melt=S(2.75f,3.11f,t);
            float grow=S(.50f,1.46f,t);
            float k=grow*(1-melt)*(1+.11f*strike);
            if(k<.012f)return;
            float yaw=.26f+.16f*Mathf.Sin(t*2.48f-1.52f)+.43f*strike+.13f*recoil;
            float pitch=.47f*(1-S(1.11f,1.76f,t))-.11f+.25f*recoil-.19f*strike+.07f*Mathf.Cos(5*t);
            var side=P(Mathf.Sin(yaw),0,Mathf.Cos(yaw));
            var forward=P(Mathf.Cos(yaw)*Mathf.Cos(pitch),Mathf.Sin(pitch),-Mathf.Sin(yaw)*Mathf.Cos(pitch));
            var up=Vector3.Cross(side,forward);
            float jaw=.114f+.37f*S(1.52f,1.90f,t)-.23f*S(2.02f,2.34f,t)+.33f*S(2.38f,2.60f,t)-.39f*S(2.63f,2.83f,t);
            Crown(g,spine[0],forward,up,side,t,k,jaw);
        }

        // The existing moving jaw, antlers and whiskers can ride any oriented spine.
        internal static void Crown(TideSurface g,Vector3 anchor,Vector3 forward,Vector3 up,Vector3 side,float t,float k,float jaw)
        {
            Vector3 H(float x,float y,float z=0)=>anchor+k*(x*forward+y*up+z*side);
            Vector3 J(float x,float y,float z=0)=>H(x*Mathf.Cos(jaw)+y*Mathf.Sin(jaw),-.17f+y*Mathf.Cos(jaw)-x*Mathf.Sin(jaw),z);
            void Arc(Vector3 a,Vector3 b,Vector3 c,float r,float end,int id,float depth=1)
                =>g.Arc(a,b,c,k*r,k*end,id,depth,13,9);
            void Oval(float x,float y,float z,float len,float height,float depth,int id)
            {
                for(int i=0;i<=18;i++)
                {
                    float u=i/18f;
                    g.Point(i,H(x-len*Mathf.Cos(u*Mathf.PI),y,z),height*k*Bell(u),depth*k*Bell(u));
                }
                g.Tube(18,16,id);
            }
            Oval(-.014f,.027f,0,.56f,.421f,.396f,Scale);
            Oval(.33f,.003f,0,.475f,.262f,.306f,Water);
            // Long, narrow bridge and upturned nose.
            Arc(H(.24f,.043f),H(.61f,-.105f),H(.995f,.013f),.201f,.156f,Scale,1.38f);
            Oval(1.003f,.043f,0,.215f,.177f,.247f,Water);
            Arc(H(.21f,.295f),H(.66f,-.064f),H(1.165f,.126f),.072f,.048f,Brass,.68f);
            Arc(H(.068f,-.176f),H(.26f,-.22f),J(.43f,.066f),.144f,.071f,Ink,1.29f);
            Arc(J(0,0),J(.61f,-.13f),J(1.034f,.052f),.176f,.066f,Belly,1.46f);
            Arc(J(.14f,.075f),J(.48f,.018f),J(1.041f,.087f),.089f,.025f,Ink,1.89f);
            Arc(J(.21f,.136f),J(.43f,.06f),J(.845f,.089f),.049f,.008f,Brass,1.89f);
            for(int s=-1;s<=1;s+=2)
            {
                // The far eye is embedded behind the crown, revealed on the turn.
                Oval(.235f,.139f,.298f*s,.196f,.122f,.094f,Ink);
                Oval(.267f,.147f,.369f*s,.124f,.074f,.052f,Eye);
                Oval(.327f,.15f,.406f*s,.029f,.062f,.012f,Ink);
                Oval(.291f,.18f,.417f*s,.022f,.019f,.011f,Pearl);
                Oval(.971f,.087f,.231f*s,.067f,.047f,.021f,Ink);
                Arc(H(.479f,.156f,.288f*s),H(.17f,.24f,.399f*s),H(-.197f,.383f,.313f*s),.043f,.096f,Brass,.81f);
                Arc(H(.171f,.275f,.38f*s),H(-.217f,.33f,.52f*s),H(-.56f,.679f,.463f*s),.085f,0,Pearl,.61f);
                Arc(H(.415f,.025f,.29f*s),H(.035f,-.012f,.505f*s),H(-.57f,.25f,.58f*s),.074f,0,Water,1.05f);
                Arc(H(.379f,.03f,.289f*s),H(.028f,-.067f,.47f*s),H(-.24f,.019f,.57f*s),.031f,0,Brass);
                // Forked antlers grow from behind the brow and sweep toward the wake.
                var root=H(-.111f,.29f,.204f*s);
                var a=H(-.361f,.600f,.349f*s);
                var b=H(-.772f,.727f,.431f*s);
                Arc(root,H(-.126f,.54f,.25f*s),a,.105f,.076f,Brass);
                Arc(a,H(-.6f,.636f,.383f*s),b,.079f,.043f,Brass);
                Arc(b,H(-.987f,.769f,.56f*s),H(-1.137f,.97f,.62f*s),.044f,0,Pearl);
                Arc(a,H(-.339f,.787f,.396f*s),H(-.462f,.98f,.46f*s),.063f,0,Pearl);
                Arc(b,H(-.752f,.85f,.434f*s),H(-.882f,.979f,.491f*s),.034f,0,Brass);
                // Lip, curved ivory fangs, the two cheek barbs and lower teeth.
                Arc(H(.27f,-.102f,.271f*s),H(.691f,-.148f,.236f*s),H(1.146f,-.077f,.143f*s),.065f,.033f,Belly);
                Arc(J(.053f,-.015f,.182f*s),J(.574f,-.08f,.193f*s),J(1.019f,.06f,.111f*s),.058f,.026f,Brass);
                for(int j=0;j<5;j++)
                {
                    float x=.52f+j*.119f;
                    float z=(.213f-j*.012f)*s;
                    float h=j==4?.239f:.102f+j*.004f;
                    Arc(H(x,-.092f,z),H(x+.025f,-.134f-h*.54f,z),H(x-.066f,-.134f-h,z),j==4?.057f:.036f,0,Pearl);
                    Arc(J(x-.051f,.028f,z*.75f),J(x-.033f,.082f,z*.74f),J(x-.091f,.151f,z*.67f),.027f,0,Pearl);
                }
                for(int j=0;j<6;j++)
                {
                    float u=j*.20f;
                    float bend=.14f*Mathf.Sin(6*t+1.02f*j);
                    float reach=1.02f+.42f*Bell(u)+.09f*(j%2);
                    var p=H(-.124f,.31f-.54f*u,(.15f+.19f*Bell(u))*s);
                    var mid=H(-.64f,.62f-.97f*u,(.485f+.084f*Bell(u))*s);
                    var end=H(-reach,.475f-.90f*u+bend,(.466f+.091f*u)*s);
                    Arc(p,mid,end,.158f-.037f*u,0,j%3==2?Belly:Water,.53f);
                    Arc(p+up*(.031f*k),mid+up*(.19f*k),end+up*(.17f*k),.064f,0,Pearl,.56f);
                }
                // Long facial tendrils remain attached to the nostrils.
                for(int i=0;i<=55;i++)
                {
                    float u=i/55f;
                    float x=.984f+1.03f*Mathf.Sin(3.16f*u)-.84f*u+.076f*Mathf.Sin(t*7-8*u)*u;
                    float y=-.022f+.13f*Bell(u)-(.479f+.26f*s)*(1-Mathf.Cos(u*4.7f))+.13f*u*Mathf.Sin(6*t-9*u);
                    float z=s*(.211f+.96f*u-.288f*u*Mathf.Sin(8*u-t*4));
                    float r=.035f*k*(1-u*.97f);
                    g.Point(i,H(x,y,z),r,r*.78f);
                }
                g.Tube(55,7,Brass);
                for(int j=0;j<3;j++)
                {
                    float shift=.11f*j;
                    Arc(J(.50f+shift,-.074f,.085f*s),J(.27f+shift,-.429f,.291f*s),
                        J(-.24f+.21f*j,-.693f+.124f*j+.11f*Mathf.Sin(t*9+j),.23f*s),.074f,0,j==1?Brass:Belly,.58f);
                }
            }
        }
        void Surface(TideSurface g,float t,float start,float length,float center,float spread,bool late)
        {
            float u=(t-start)/length;
            if(u<=0 || u>=1)return;
            float size=S(0,.09f,u)*(1-S(.53f,1,u));
            for(int j=0;j<4;j++)
            {
                float progress=S(0,1,u+.09f*j);
                float radius=(.12f+spread*(1-(1-progress)*(1-progress)))*(1-.124f*j);
                float cx=center*(1-progress*.82f);
                for(int i=0;i<=132;i++)
                {
                    float a=Tau*i/132;
                    float crest=.52f+.34f*Mathf.Sin(a*7-9*u)+.13f*Mathf.Sin(a*17+14*u);
                    float r=radius*(1+.032f*Mathf.Sin(5*a+j)+.015f*Mathf.Sin(19*a+9*t));
                    float h=size*(j==0?.108f:.045f)*(.65f+.65f*crest);
                    var c=P(cx+r*Mathf.Cos(a),-1.932f+size*.067f*crest,.43f*r*Mathf.Sin(a));
                    g.Point(i,c,h,h*.69f);
                }
                g.Tube(132,7,j==1||j==3?Foam:Water,j);
            }
            if(u>.75f)return;
            // The sheet and its lacy leading edge share the same curved, rising lip.
            for(int side=-1;side<=1;side+=2)
            for(int j=0;j<5;j++)
            {
                float dt=u-.017f*j;
                float arch=Bell(Mathf.Clamp01(dt/.68f));
                if(arch<=.006f)continue;
                for(int i=0;i<=64;i++)
                {
                    float b=i/64f;
                    float lift=Bell(b)*arch*(late?1.51f:.87f)*(1-.105f*j);
                    float stretch=spread*(.13f+.61f*S(0,.69f,dt));
                    float curl=Bell(b)*(.57f-.89f*b);
                    float x=center*(1-.88f*S(0,.71f,dt))+side*(stretch*b+(curl+.057f*j)*arch);
                    float y=-1.91f+lift*(.88f+.11f*side+.053f*Mathf.Sin(17*b+14*t+j));
                    float z=.31f*side-.137f*j-.38f*Bell(b);
                    float h=Bell(b)*arch*(j==0?.033f:j==1?.157f:j==2?.122f:.052f);
                    g.Point(i,P(x,y,z),h,h*.65f);
                }
                g.Tube(64,8,j==0||j==4?Foam:Water,.11f*j);
            }
        }

        // The runout starts at the snout, strikes the stage and curls back at
        // the same side. Keeping one lip makes the direction of the fall readable.
        void Overturn(TideSurface g,float t)
        {
            if(t<2.81f || t>3.93f)return;
            float fall=S(2.81f,3.21f,t);
            float spill=S(3.14f,3.49f,t);
            float recoil=S(3.33f,3.88f,t);
            float hit=1-S(0,.029f,Mathf.Abs(t-Contact));
            var snout=spine[0]+(1-S(2.84f,3.08f,t))*P(.74f,-.19f,-.51f);
            for(int j=0;j<9;j++)
            {
                float phase=j*2.39996f;
                float delay=.039f*(j%3);
                float tip=S(2.81f+delay,3.21f+delay,t);
                float lift=S(3.11f+delay,3.32f+delay,t)*(1-S(3.39f+delay,3.82f+delay,t));
                float volume=fall*(1-S(3.44f+delay,3.85f+delay,t));
                float height=(1.06f+.36f*Mathf.Sin(phase)+.61f*hit)*lift;
                for(int i=0;i<=72;i++)
                {
                    float u=i/72f;
                    float v=tip*u;
                    float twist=phase+v*5.8f-10*t;
                    var sheet=Vector3.Lerp(snout,P(1.58f,-1.85f,-.34f),v*v);
                    float spread=1.13f+spill*2.57f+recoil*.53f;
                    sheet.x+=.84f*Bell(v)*(1-spill)-spread*v*lift;
                    sheet.y+=height*Bell(v)*(.43f+1.45f*v);
                    sheet.x+=.235f*volume*Bell(v)*Mathf.Sin(twist);
                    sheet.z+=.55f*volume*Bell(v)*Mathf.Cos(twist);
                    sheet.y=Mathf.Max(-1.93f,sheet.y+.13f*Bell(v)*Mathf.Sin(twist+v*6));
                    float radius=volume*Bell(u)*(j<4?.157f:.048f)*(1+.65f*hit);
                    g.Point(i,sheet,radius,radius*.72f);
                }
                g.Tube(72,9,j>=5?Foam:Water,.23f*j);
            }
        }
        public override void Draw(TideSurface g,float t)
        {
            if(contact is float clock && clock!=Contact) t=t>=clock?Contact+(t-clock):t*Contact/clock;
            if(t<0 || t>=4.79f)return;
            float recoil=S(2.24f,2.52f,t)*(1-S(2.52f,2.82f,t));
            float strike=S(2.52f,2.82f,t);
            Trace(t,recoil,strike);
            if(t>.21f && t<Contact+.93f)
            {
                Body(g,t);
                if(t>.39f && t<3.56f)
                {
                    Paw(g,28,t,-1,false); Paw(g,38,t,1,false);
                    Paw(g,104,t,-1,true); Paw(g,115,t,1,true);
                }
                Head(g,t,recoil,strike);
                Overturn(g,t);
            }
            Surface(g,t,.014f,1.56f,-1.72f,2.91f,false);
            Surface(g,t,Contact-.066f,1.535f,1.82f,3.39f,true);
        }
    }
}
