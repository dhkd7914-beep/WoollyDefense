using UnityEngine;

namespace VfxForge
{
    /// Three readings of one chime. All motion and shader times are local, including seeks.
    public sealed class ChimeMotion : VfxArticulated
    {
        public enum Reading { Resonate, Return, Knot }
        public Reading reading;
        public MeshRenderer bell,clapper,handle,accent;
        public MeshRenderer[] waves,panels;
        public const float Ring=.34f,Impact=1.72f,End=3.06f;
        public override float DefaultLife=>End;
        public override float LifeFor(in VfxPlayback input)=>End+(input.ContactTime??Impact)-Impact;
        float? cue;
        public override void BindForPlayback(in VfxPlayback input,in VfxFlight flight){cue=input.ContactTime;}
        public override void ReleasePlayback(){cue=null;}
        static readonly int State=Shader.PropertyToID("_Chime");
        static readonly int Params=Shader.PropertyToID("_ChimeParams");
        MaterialPropertyBlock mp;
        static float S(float t,float a,float b)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        static float Out(float x)=>1-Mathf.Pow(1-Mathf.Clamp01(x),3);
        static float Bell(float t,float a,float b,float c)=>S(t,a,b)*(1-S(t,b,c));
        static Vector3 V(float x,float y,float z=0)=>new Vector3(x,y,z);
        static Quaternion Spin(float a)=>Quaternion.AngleAxis(a,Vector3.forward);

        void Set(MeshRenderer r,float t,int kind,Vector3 p,Quaternion rot,Vector3 size,float alpha,
            float id=0,float x=0,float y=0,float z=0)
        {
            r.enabled=alpha>.002f;
            r.transform.localPosition=p;r.transform.localRotation=rot;r.transform.localScale=size;
            mp.SetVector(State,new Vector4(t,kind,id,Mathf.Clamp01(alpha)));
            mp.SetVector(Params,new Vector4(x,y,z,t-Impact));r.SetPropertyBlock(mp);
        }

        public override void Sample(float seconds)
        {
            if(mp==null)mp=new MaterialPropertyBlock();
            float anchor=cue??Impact;
            float t=seconds<anchor?seconds*Impact/Mathf.Max(.001f,anchor):Impact+seconds-anchor;
            float h=t-Impact;
            float strike=Bell(t,Ring-.033f,Ring,Ring+.093f)+Bell(h,-.042f,0,.052f);
            float ring=Mathf.Max(0,t-Ring);
            float scale=.05f+1.09f*Out(t/.226f)-.14f*S(t,.196f,.306f)-.206f*S(t,.76f,1.51f);
            float fade=S(t,.014f,.166f)*(1-S(t,1.47f,1.694f));
            float shift=.34f+1.37f*(1-Out(t/.361f))-.36f*S(t,.372f,1.27f);
            float angle=-25f*(1-S(t,0,.325f))+Mathf.Sin(26*ring)*24*Mathf.Exp(-3.2f*ring);
            var origin=V(0,shift,-.13f);
            Quaternion q=Spin(angle)*Quaternion.Euler(-14,134*t,0);
            Set(bell,t,0,origin,q,Vector3.one*scale,fade,0,strike);
            Set(handle,t,2,origin+q*V(0,.536f)*scale,Spin(angle)*Quaternion.Euler(-14,31*Mathf.Sin(t*7),0),Vector3.one*(.136f*scale),fade);
            Set(clapper,t,1,origin+Spin(-angle+36*Bell(t,.18f,Ring,.478f))*V(0,-.519f)*scale,
                Quaternion.identity,Vector3.one*(.112f*scale),fade,0,strike);
            for(int i=0;i<waves.Length;i++)
            {
                float dt=ring-.078f*i;
                float r=.19f+1.83f*Out(dt/.66f);
                Set(waves[i],t,3,V(0,.106f,.19f+i*.033f),Quaternion.Euler(24+12*i,4*i,0),
                    V(r*1.29f,r,1),S(dt,0,.094f)*(1-S(dt,.18f,.67f)),i);
            }
            if(reading==Reading.Resonate)Resonate(t,h);
            else if(reading==Reading.Return)Return(t,h);
            else Knot(t,h);
        }

        void Resonate(float t,float h)
        {
            float snap=Out(h/.132f),split=S(h,.081f,.61f),rest=S(h,.447f,1.13f);
            float lockIn=S(t,1.224f,1.648f);
            float amplitude=(1-lockIn)*.385f;
            var axis=V(0,.164f);
            var rail=Spin(8f);
            for(int k=0;k<panels.Length;k++)
            {
                int i=k/2-6,side=k%2==0?1:-1;
                float phase=i*1.71f-.45f*side;
                float span=Mathf.Abs(i)*.053f;
                float grow=Out((t-.472f-span)/.366f);
                float shake=amplitude*Mathf.Sin(15*t+phase);
                float gap=.017f+(.18f+.11f*Mathf.Cos(phase))*(1-lockIn)+snap*.21f+.29f*split;
                float x=.432f*i+(.144f*amplitude)*Mathf.Sin(phase+11*t)-side*(.44f*snap+.19f*split);
                // A fracture travels from the centre to the ends of both banks.
                float crack=Bell(h,.03f+span*.56f,.13f+span*.56f,.55f+span*.62f);
                float y=side*(gap+crack*(.176f+.1f*Mathf.Cos(i*3.14f)))+shake;
                float height=(1.42f-.022f*i*i+.207f*Mathf.Sin(i*2.68f+side))*grow*(1-.943f*rest);
                var p=axis+rail*V(x,y,.265f+.11f*Mathf.Sin(i*1.44f)*(1-lockIn)+side*split*.26f);
                var rot=rail*Spin((side<0?180:0)+shake*26+side*split*5)
                    *Quaternion.Euler(0,amplitude*58*Mathf.Cos(phase-13*t)+side*(rest*79+crack*54),0);
                Set(panels[k],t,4,p,rot,V(.202f+.012f*lockIn,height,1),grow*(1-rest),
                    i,side,snap,lockIn);
            }
            Set(accent,t,5,axis+V(0,0,-.33f),rail,V(.13f+3.42f*Out((t-1.42f)/.282f),.032f+.156f*Bell(h,-.022f,0,.035f),1),
                S(t,1.44f,1.69f)*(1-S(h,.059f,.274f)));
        }

        void Return(float t,float h)
        {
            float collapse=S(t,.694f,1.572f);
            float swing=S(h,-.07f,.251f);
            var center=V(0,-1.902f,1.05f);
            for(int i=0;i<4;i++)
            {
                float phase=t-.549f-i*.105f;
                float radius=Mathf.Lerp(2.593f,.285f,S(phase,.046f,.83f));
                Set(panels[i],t,6,center+V(0,i*.031f),Quaternion.Euler(90,0,0),
                    V(radius,radius,1),S(phase,0,.081f)*(1-S(h,-.137f,.106f)),i);
            }
            for(int j=4;j<panels.Length;j++)
            {
                int k=j-4;
                float v=k*30f+14f;
                float rise=S(t,.846f+.016f*k,1.498f+.008f*k);
                float high=(k%2==0?3.513f:2.739f)+.16f*Mathf.Sin(v);
                float angle=90-81*rise+6*Mathf.Sin(k*3)*rise-99*swing;
                float length=Mathf.Lerp(.693f,high,rise)*(1-.38f*swing);
                Quaternion radial=Quaternion.AngleAxis(v+42f*collapse+27*swing,Vector3.up);
                var foot=center+radial*V(0,.176f-.138f*swing,1.39f-1.13f*collapse);
                Set(panels[j],t,7,foot,radial*Quaternion.AngleAxis(angle,Vector3.right),
                    V(.393f,length,1),S(t,.644f+.013f*k,1.014f+.018f*k)*(1-S(h,.226f,.522f)),k,swing);
            }
            float r=2.287f*Out((h-.124f)/.246f);
            Set(accent,t,8,center+V(0,.012f),Quaternion.Euler(90,0,0),V(r,r,1),
                S(h,.142f,.263f)*(1-S(h,.806f,1.243f)));
        }

        void Knot(float t,float h)
        {
            float gathered=S(t,1.212f,1.714f);
            float unhook=Out(h/.505f), recoil=Bell(h,.014f,.227f,.839f);
            float draw=S(t,.513f,1.337f);
            for(int i=0;i<panels.Length;i++)
            {
                int side=i==0?1:-1;
                Set(panels[i],t,9,V(.86f*recoil,0,.712f+i*.07f),Quaternion.identity,Vector3.one,
                    S(t,.563f,.981f)*(1-S(h,.567f,1.156f)),side,gathered,unhook,recoil);
            }
            Set(accent,t,10,Vector3.zero,Quaternion.identity,Vector3.one,
                S(t,.481f,.69f)*(1-S(h,.453f,.8f)),draw,gathered,unhook,recoil);
        }
    }
}
