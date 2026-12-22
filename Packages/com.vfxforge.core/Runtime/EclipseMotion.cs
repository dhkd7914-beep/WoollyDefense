using UnityEngine;

namespace VfxForge
{
    // The two shells have actual planar cross sections. They share their tangent,
    // normal, clock and cut plane with the blade, even if the emitter is rotated.
    public sealed class EclipseMotion : VfxArticulated
    {
        public MeshRenderer[] shell, interior, corona;
        public MeshRenderer slash, spark, wake;
        public float cutAngle = 16f;
        public const float Contact=.9f;
        float? targetTime, axis;
        static readonly int Offset = Shader.PropertyToID("_SinceCut");
        public override float LifeFor(in VfxPlayback input) => DefaultLife+(input.ContactTime??Contact)-Contact;
        public override void BindForPlayback(in VfxPlayback input,in VfxFlight flight)
        {
            targetTime=input.ContactTime;
            axis=input.AxisDegrees;
        }
        public override void ReleasePlayback(){ targetTime=null; axis=null; }
        public override float DefaultLife => 2.14f;
        static readonly int State=Shader.PropertyToID("_Eclipse");
        MaterialPropertyBlock props;
        static float S(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        static float Out(float t)=>1-Mathf.Pow(1-Mathf.Clamp01(t),3);
        void Set(MeshRenderer r,Vector3 at,Quaternion rot,Vector3 scale,float t,int part,int side,float alpha)
        {
            r.enabled=alpha>.0001f;
            r.transform.localPosition=at;
            r.transform.localRotation=rot;
            r.transform.localScale=scale;
            props.SetVector(State,new Vector4(t,part,side,Mathf.Clamp01(alpha)));
            props.SetFloat(Offset,t-Contact);
            r.SetPropertyBlock(props);
        }
        public override void Sample(float t)
        {
            props??=new MaterialPropertyBlock();
            // Warp anticipation only. The sweep and subsequent separation keep their velocities.
            float anchor=targetTime??Contact;
            if(anchor!=Contact)
            {
                float sweep=Mathf.Min(.13f,anchor*.45f);
                t=t>=anchor-sweep ? Contact+(t-anchor) : t*(Contact-sweep)/(anchor-sweep);
            }
            float h=t-Contact, strike=Out(h/.115f), pull=S(.075f,.54f,h), scatter=S(.33f,.99f,h);
            float rise=Out(t/.54f);
            float radius=(.04f+1.31f*rise-.19f*S(.43f,.877f,t)+.13f*strike-.08f*pull)*(1-.54f*scatter);
            float light=S(.025f,.2f,t)*(1-S(.62f,1.09f,h));
            var plane=Quaternion.AngleAxis(axis??cutAngle,Vector3.forward);
            var offset=new Vector3(0,.12f-.68f*(1-rise),.46f*(1-rise));
            for(int i=0;i<2;i++)
            {
                int side=i==0?1:-1;
                float shear=-.23f*strike-.81f*pull-1.43f*scatter;
                float gap=.073f*strike+.252f*pull+.51f*scatter;
                var pos=offset+plane*(side*new Vector3(shear,gap,.16f*pull));
                var q=plane*Quaternion.AngleAxis(side*(4.8f*strike+6*pull+7*scatter),Vector3.right)*
                    Quaternion.AngleAxis(side*(4*pull+11*scatter),Vector3.up)*
                    Quaternion.AngleAxis((i==0?0:180)-side*(2*strike+6*pull+9*scatter),Vector3.forward);
                Set(shell[i],pos,q,Vector3.one*radius,t,0,side,light);
                Set(interior[i],pos,q,Vector3.one*radius,t,1,side,light*S(-.008f,.019f,h));
                Set(corona[i],pos,q,Vector3.one*radius,t,2,side,light);
            }
            var front=offset+new Vector3(0,0,-1.48f);
            Set(slash,front,plane,new Vector3(3.92f,1,1),t,3,1,S(-.094f,-.047f,h)*(1-S(.27f,.78f,h)));
            Set(wake,front+Vector3.forward*.15f,plane,new Vector3(3.95f,1,1),t,4,1,S(-.02f,.038f,h)*(1-S(.2f,.6f,h)));
            float cursor=Mathf.Lerp(-3.74f,3.74f,Mathf.Clamp01(.5f+h*5.9f));
            Set(spark,front+plane*new Vector3(cursor,0,-.016f),plane,Vector3.one,t,5,1,
                S(-.084f,-.05f,h)*(1-S(.042f,.085f,h)));
        }
    }
}
