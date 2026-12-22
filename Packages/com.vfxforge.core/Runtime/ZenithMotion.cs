using UnityEngine;

namespace VfxForge
{
    /// Reassemble the same slabs from their mapped floor positions on every seek.
    public sealed class ZenithMotion : VfxArticulated
    {
        [System.Serializable]
        public struct Part
        {
            public Renderer skin;
            public Vector3 pos, scale;
            public Quaternion rot;
            public int kind, digit, link;
            public float phase;
        }
        public Part[] parts;
        public bool focus;
        public override float DefaultLife => focus ? .70f : 4.59f;
        MaterialPropertyBlock properties;
        static readonly int Field=Shader.PropertyToID("_Field");
        static float S(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        static float L(float a,float b,float t)=>Mathf.InverseLerp(a,b,t);
        static Vector3 P(float x,float y,float z)=>new Vector3(x,y,z);

        public override void Sample(float seconds)
        {
            if(properties==null) properties=new MaterialPropertyBlock();
            float t=Mathf.Max(0,seconds);
            float lift=S(.47f,1.92f,t);
            float tip=S(1.89f,2.84f,t);
            float slam=L(2.59f,3.1f,t);
            float press=slam*slam*slam;
            // Transfer the entire palm into the paving before the rebound lifts the targets.
            float sink=S(3.104f,3.165f,t);
            float flare=1-S(3.135f,3.49f,t);
            float current=S(.38f,1.22f,t)+1.13f*S(2.39f,3.08f,t)*flare;
            var centre=P(2.31f-lift*.94f-1.37f*tip, .28f+5.8f*lift+1.09f*tip-6.81f*press-1.97f*sink,
                -3.71f+lift*.79f+3.76f*tip+.27f*press);
            var basis=Quaternion.Euler(-22f+lift*31f+81f*tip,-47f+61f*lift-14f*tip,-19f+27f*lift-8f*tip);
            var curl=1-S(1.12f,2.01f,t)+S(2.12f,2.54f,t)*.35f-.35f*S(2.55f,2.94f,t);
            foreach(var p in parts)
            {
                float phi=p.phase;
                var loc=p.pos;
                var q=p.rot;
                var sc=p.scale;
                float gain=current;
                if(focus)
                {
                    gain=S(0,.093f,t)*(1-S(.46f,.695f,t));
                    sc*=gain;
                    q=Quaternion.Euler(17+t*135,t*300,45)*q;
                }
                else if(p.kind<=2)
                {
                    if(p.digit>=0)
                    {
                        int d=p.digit;
                        bool thumb=d==4;
                        float spread=thumb ? 56 : (1.5f-d)*7;
                        loc=thumb ? P(-1.32f,-.56f,0) : P((d-1.5f)*.901f,1.09f-.109f*Mathf.Abs(d-1.47f),0);
                        var axis=Quaternion.Euler(0,0,spread*(1-.51f*curl));
                        for(int j=0;j<=p.link;j++)
                        {
                            float step=DigitLength(d,j);
                            axis*=Quaternion.Euler(4+curl*(j==0?14:38)-press*4,0,0);
                            loc+=axis*Vector3.up*(j<p.link ? step : (p.kind==1 ? .12f : .53f)*step);
                        }
                        q=axis;
                    }
                    float a=S(.37f+phi*.39f,1.41f+phi*.56f,t);
                    var goal=centre+basis*loc;
                    var seed=P(1.92f+2.01f*Mathf.Sin(phi*19),-2.24f,-2.89f+1.97f*Mathf.Cos(phi*19));
                    loc=Vector3.Lerp(seed,goal,a);
                    loc.y+=Mathf.Sin(a*Mathf.PI)*(1.46f+phi*.631f);
                    q=Quaternion.Slerp(Quaternion.Euler(31f*phi,321f*phi,61f),basis*q,a);
                    if(p.kind>0)
                    {
                        sc*=S(.939f,1,a)*(1-sink);
                        if(p.pos.z<-.60f) sc=Vector3.zero;
                    }
                    gain*=a*(1-sink);
                    if(p.kind==2) sc.z*=.57f;
                }
                else if(p.kind==3)
                {
                    // Concentric channels cut into the floor, then spreading shock.
                    float f=phi==0? S(.19f,.92f,t) : 1-Mathf.Pow(1-L(3.048f+phi*.043f,4.15f+phi*.32f,t),2);
                    gain=phi==0 ? f*(1-S(3.49f,4.51f,t)) : (1-S(.49f,.914f,f))*S(0,.026f,f);
                    sc*=phi==0?f:.304f+.696f*f;
                    q=Quaternion.Euler(0,t*33f,0);
                }
                else if(p.kind==4)
                {
                    // Heavy outer plates pivot around the palm. They never detach from the ground.
                    float h=L(3.066f+.088f*phi,4.65f,t);
                    // The gaps between plates follow the three knockback paths and the landing zone.
                    float bearing=Mathf.Atan2(loc.x,loc.z-1.16f);
                    float channel=S(.086f,.53f,Mathf.Abs(Mathf.Sin(bearing*2.11f)));
                    if(loc.z<-1.26f && loc.x>1.03f) channel*=.23f;
                    float rise=S(0,.118f,h)*(1-S(.172f,.749f,h))*(.46f+.54f*channel);
                    loc.y+=rise*(.74f+phi*.683f);
                    q*=Quaternion.Euler(41*rise,0,13*rise);
                    gain=rise*(1-S(.22f,.77f,h));
                    sc*=S(0,.07f,h)*(1-S(.76f,.98f,h));
                }
                else
                {
                    // The press forms a column between the palm and the arena only during release.
                    float a=S(2.447f,2.829f,t)*(1-S(3.072f,3.164f,t));
                    float y=Mathf.Max(.03f,centre.y-.35f);
                    loc=P(centre.x,.5f*y,centre.z);
                    sc=Vector3.Scale(sc,P(1-.74f*a,y,1-.74f*a));
                    gain=a;
                    q=Quaternion.Euler(0,t*162,0);
                }
                var skin=p.skin;
                skin.enabled=sc.sqrMagnitude>1e-11f && (p.kind==0||p.kind==4||gain>.003f) && (focus||p.kind>2||t<4.03f);
                if(!skin.enabled) continue;
                var tr=skin.transform;
                tr.SetLocalPositionAndRotation(loc,q);
                tr.localScale=sc;
                properties.SetVector(Field,new Vector4(t,gain,phi,p.kind));
                skin.SetPropertyBlock(properties);
            }
        }

        public static float DigitLength(int d,int i)
        {
            float m=d==4?.816f:d==3?.729f:d==2?.93f:d==1?1f:.908f;
            return m*(i==0?1.42f:i==1?.996f:.886f);
        }
    }
}
