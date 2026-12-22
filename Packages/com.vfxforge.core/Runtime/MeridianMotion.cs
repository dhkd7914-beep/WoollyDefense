using UnityEngine;
using static VfxForge.TideSurface;

namespace VfxForge
{
    // The clock, opening leaves, pointer and two luminous ribbons all derive
    // from the same reversible phase. The opening angle is in the seal plane.
    public sealed class MeridianMotion:TidePose
    {
        public const float Contact=2.04f;
        public const float Rewind=1.44f;
        public const float DefaultAngle=8f;
        public override float DefaultLife=>Contact+Contact/Rewind+.031f;
        float? at,angle;
        public override float LifeFor(in VfxPlayback p)=>DefaultLife+(p.ContactTime??Contact)-Contact;
        public override void BindForPlayback(in VfxPlayback p,in VfxFlight f)
        {
            at=p.ContactTime;
            angle=p.AxisDegrees;
        }
        public override void ReleasePlayback(){at=null;angle=null;}

        // Like the cutting plane, the last arc and the return keep their speed
        // when an author retimes contact. Preserve angular registration at the latch.
        public static float Phase(float seconds,float anchor)
        {
            if(seconds>=anchor)return Contact-(seconds-anchor)*Rewind;
            float last=Mathf.Min(.185f,anchor*.38f);
            return seconds>=anchor-last?Contact+(seconds-anchor):seconds*(Contact-last)/(anchor-last);
        }

        Quaternion plane;
        float show;

        Vector3 Map(Vector3 p)=>plane*(p*show);

        // A tapered blade with an actual diamond cross section.
        void Ray(TideSurface g,Vector3 from,Vector3 to,float width,int kind,float core=.27f,float depth=.44f)
        {
            if(width<.0007f)return;
            for(int i=0;i<=8;i++)
            {
                float u=i/8f;
                float r=show*width*(u<=core?u/core:(1-u)/(1-core));
                g.Point(i,Map(Vector3.Lerp(from,to,u)),r,r*depth);
            }
            g.Tube(8,4,kind);
        }

        void Rod(TideSurface g,Vector3 a,Vector3 b,float width,int kind)
        {
            if(width>.00072f)g.Arc(Map(a),Map((a+b)*.5f),Map(b),width*show,width*show,kind,1,2,6);
        }

        void Hoop(TideSurface g,Vector3 c,Quaternion q,float radius,float width,int kind,float depth=1)
        {
            if(radius<.003f || width<.0007f)return;
            for(int j=0;j<=108;j++)
            {
                var p=c+q*Polar(Tau*j/108f,radius);
                g.Point(j,Map(p),show*width,show*width*depth);
            }
            g.Tube(108,8,kind);
        }

        // Jet-black annular inlay and marked brass rims. The pivots at the
        // solstices travel with the meridians. No badge floats free of its ring.
        void Leaf(TideSurface g,int side,float p,float open,float strike)
        {
            float latch=S(.29f,.63f,p);
            float turn=94*(1-latch)+7*Mathf.Sin(Tau*S(.39f,1.57f,p))*(1-open);
            var root=Quaternion.AngleAxis(turn,Vector3.forward);
            var q=root*Quaternion.Euler(10*open,-side*39*open,-side*5*open);
            var center=root*P(side*(1.79f*open+.099f*strike),0,.10f+.23f*open);
            float window=.12f+1.44f*S(.04f,.55f,p);
            Vector3 At(float a,float r,float z=0)=>center+q*P(side*r*Mathf.Cos(a),r*Mathf.Sin(a),z);
            void Rail(float r,float w,float z,int style,float depth=1)
            {
                for(int j=0;j<=72;j++)
                {
                    float a=(j/36f-1)*window;
                    g.Point(j,Map(At(a,r,z)),w*show,w*depth*show);
                }
                g.Tube(72,10,style);
            }
            Rail(1.518f,.16f,0,Ink,.52f);
            Rail(1.686f,.048f,-.024f,Brass);
            Rail(1.357f,.043f,-.018f,Brass);
            Rail(1.603f,.0096f,-.091f,Brass);
            Rail(1.443f,.0101f,-.089f,Brass);
            Rail(1.222f,.016f,.015f,Eye);
            // Graduations are anchored to the moving shell. Long marks denote hours.
            for(int j=-30;j<=30;j++)
            {
                float a=window*(j/30f);
                int i=j<0?-j:j;
                if(i%5==0)
                {
                    Ray(g,At(a,1.347f,-.118f),At(a,1.72f,-.118f),.060f,Brass,.5f);
                    Ray(g,At(a,1.434f,-.148f),At(a,1.627f,-.148f),.032f,i%10==0?Pearl:Ink,.50f);
                    if(i<30)
                    {
                        var hinge=At(a,1.19f,-.011f);
                        Rod(g,hinge,At(a,1.383f,-.068f),.022f,Brass);
                        float arc=window/6;
                        g.Arc(Map(hinge),Map(At(a+arc*.49f,.97f)),Map(At(a+arc,1.19f,-.011f)),
                            .019f*show,.019f*show,Brass,1,11,6);
                    }
                }
                else Rod(g,At(a,1.578f,-.088f),At(a,i%2==0?1.462f:1.515f,-.088f),.0115f,Brass);
            }
            for(int j=-2;j<=2;j++)
            {
                float a=j*window*.414f;
                float length=(j==0?.82f:.285f)*(.30f+.70f*open);
                var tip=At(a,1.717f+length);
                Ray(g,At(a,1.56f),tip,j==0?.143f:.072f,Brass);
                Ray(g,At(a,1.678f,-.052f),tip+Vector3.back*.02f,j==0?.083f:.033f,j==0?Pearl:Ink,.19f);
                if(j==0)
                    for(int s=-1;s<=1;s+=2)
                        g.Arc(Map(At(a+s*.18f,1.697f)),Map(At(a+s*.135f,1.97f+.14f*open)),Map(tip),
                            .054f*show,0,Brass,.68f,18,7);
            }
            for(int s=-1;s<=1;s+=2)
            {
                var tip=At(s*window,1.514f);
                Hoop(g,tip,q,.124f,.038f,Brass);
                Ray(g,tip+q*P(0,-.126f,-.034f),tip+q*P(0,.126f,-.034f),.068f,Pearl,.5f);
            }
        }

        void Armillary(TideSurface g,float p,float open)
        {
            float unroll=S(.1f,.712f,p);
            float sweep=S(.248f,1.245f,p);
            float distance=1-.58f*open;
            for(int i=0;i<3;i++)
            {
                float sign=i==1?-1:1;
                var q=Quaternion.AngleAxis(i*60+sign*(64*sweep+31*p),Vector3.forward)*
                    Quaternion.Euler(61+18*Mathf.Cos(p*3+i),sign*(29+147*sweep),0);
                float r=(1.17f-.123f*i)*distance*unroll;
                Hoop(g,Vector3.zero,q,r,.033f,i==1?Pearl:Brass);
                Hoop(g,Vector3.zero,q,r*.939f,.012f,Brass);
                for(int j=0;j<4;j++)
                {
                    float a=.25f*Tau*j;
                    Ray(g,q*Polar(a,r*.796f),q*Polar(a,r*1.06f),.039f*unroll,Brass,.51f);
                }
            }
            // Index rides on an eccentric ring before folding across the seam.
            var hand=Quaternion.AngleAxis(167+247*sweep+90*open,Vector3.forward);
            float l=1.18f*(1-open)*unroll;
            if(l>.03f)
            {
                Ray(g,hand*P(-l*.83f,0,-.597f),hand*P(l,0,-.597f),.095f*l,Brass,.43f);
                Ray(g,hand*P(-l*.22f,0,-.663f),hand*P(l*.93f,0,-.663f),.026f*l,Eye,.12f);
            }
        }
        void Star(TideSurface g,Vector3 c,float r,float roll,int bright,bool central)
        {
            if(r<.002f)return;
            int n=central?8:4;
            for(int j=0;j<n;j++)
            {
                float a=Tau*j/n+roll;
                float reach=r*(j%2==1?(central?.585f:.79f):1);
                Ray(g,c-Polar(a,r*.099f),c+Polar(a,reach),r*(central?.153f:.198f),Brass,.31f);
                Ray(g,c-Polar(a,r*.067f)-P(0,0,r*.059f),c+Polar(a,reach*1.055f)-P(0,0,r*.024f),
                    r*(central?.073f:.121f),bright,.284f);
            }
            Hoop(g,c-P(0,0,r*.108f),Quaternion.identity,r*.307f,.038f*r,Brass);
            Ray(g,c-P(0,r*.31f,r*.143f),c+P(0,r*.31f,-r*.143f),r*.245f,bright,.5f,.68f);
        }

        // A Gerono curve in projection. The two crossings have different depth
        // until both travelling stars enter the socket on the last frame.
        static Vector3 Path(float u,int sign,float open,float strike)
        {
            float a=Mathf.PI*u;
            float x=sign*(2.34f+.20f*open)*Mathf.Sin(a);
            float y=(.62f+.415f*open)*Mathf.Sin(2*a);
            float z=-.58f+.35f*sign*Mathf.Cos(a)*(1-strike);
            return P(x,y,z);
        }

        void Orbit(TideSurface g,int sign,float p,float open,float strike)
        {
            float u=S(.774f,Contact,p);
            if(u<=.001f)return;
            // Lead and wake sweep from the central star to the two limbs.
            // Their endpoints stay attached even when the seal runs backwards.
            float phase=.51f*u+.49f*Mathf.InverseLerp(.774f,Contact,p);
            float trail=S(0,.13f,phase);
            for(int j=-1;j<=1;j++)
            {
                for(int i=0;i<=108;i++)
                {
                    float q=i/108f;
                    float f=phase*q;
                    float a=Mathf.PI*f;
                    float pitch=sign*Tau*f*1.37f+sign*p*2;
                    var loc=Path(f,sign,open,strike);
                    var normal=P(-2.06f*Mathf.Cos(2*a),sign*2.54f*Mathf.Cos(a)).normalized;
                    var plait=normal*Mathf.Cos(pitch)+Vector3.forward*Mathf.Sin(pitch);
                    float offset=.104f*j*Bell(q);
                    float thick=(j==0?.049f:.0136f)*(1+.35f*strike)*trail;
                    float w=thick*(.19f+.81f*q)*(.79f+.21f*Mathf.Cos(28*f-8*p));
                    g.Point(i,Map(loc+plait*offset),w*show,w*show*.88f);
                }
                int metal=sign==1?Eye:Pearl;
                g.Tube(108,j==0?10:6,j==0?metal:Brass);
            }
            var center=Path(phase,sign,open,strike);
            int core=sign==1?Eye:Pearl;
            Star(g,center,(.26f+.09f*Bell(phase))*trail*(1-strike),sign*(.63f+4.77f*phase),core,false);
        }

        public override void Draw(TideSurface g,float seconds)
        {
            float p=Phase(seconds,at??Contact);
            if(p<=.005f)return;
            show=S(.005f,.348f,p);
            float open=S(.691f,1.46f,p);
            float strike=S(Contact-.119f,Contact,p);
            float impact=S(Contact-.038f,Contact,p);
            float cock=S(.24f,.55f,p)*(1-S(.55f,.734f,p));
            show*=1+.036f*cock+.036f*impact;
            plane=Quaternion.AngleAxis((angle??DefaultAngle)+19*(1-S(.11f,.62f,p)),Vector3.forward);
            Leaf(g,-1,p,open,strike);
            Leaf(g,1,p,open,strike);
            Armillary(g,p,open);
            Orbit(g,-1,p,open,strike);
            Orbit(g,1,p,open,strike);
            var c=P(0,0,-.89f);
            float size=.43f+.267f*cock-.264f*open+.69f*strike;
            Star(g,c,size,Tau*S(.26f,1.91f,p),Eye,true);
            // A thin equatorial flare is only revealed by exact registration.
            if(strike>.005f)
            {
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var edge=c+P(sign*(1.33f+1.92f*strike),0,-.094f);
                    Ray(g,c,edge,.105f*impact,Eye,.12f);
                    Ray(g,c+Vector3.back*.094f,edge+Vector3.back*.12f,.022f*strike,Pearl,.11f);
                    Ray(g,c+Vector3.back*.03f,c+P(0,sign*1.312f,-.04f),.096f*impact,Pearl,.20f);
                }
            }
        }
    }
}
