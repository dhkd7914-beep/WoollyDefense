using UnityEngine;

namespace VfxForge
{
    public sealed class FrostMotion : VfxArticulated
    {
        public const float Bloom=1.6f;
        public override float DefaultLife=>3.08f;
        public MeshRenderer crystal;
        static readonly int Growth=Shader.PropertyToID("_Growth");
        MaterialPropertyBlock props;
        float? contact,angle;
        public override void BindForPlayback(in VfxPlayback input,in VfxFlight flight)
        {
            contact=input.ContactTime;
            angle=input.AxisDegrees;
        }
        public override void ReleasePlayback(){contact=angle=null;}
        public override float LifeFor(in VfxPlayback input)=>DefaultLife+(input.ContactTime??Bloom)-Bloom;
        static float S(float a,float b,float t)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        public override void Sample(float time)
        {
            float anchor=contact??Bloom;
            float t=time<anchor && anchor>0?Bloom*time/anchor:Bloom+(time-anchor);
            float rise=S(.01f,.48f,t), recoil=S(1.28f,1.53f,t), bloom=S(1.53f,1.68f,t);
            float thaw=S(2.08f,3.04f,t),twist=S(1.76f,2.96f,t);
            float reach=.025f+.27f*S(.29f,.78f,t)+.42f*S(.72f,1.42f,t)+.43f*bloom-1.23f*thaw;
            float glow=.39f*S(.24f,.79f,t)+1.18f*S(1.588f,1.6f,t)-1.22f*S(1.6f,1.624f,t);
            float scale=rise*(1-.21f*recoil+.29f*bloom-.09f*S(1.68f,1.97f,t))*(1-S(2.73f,3.06f,t));
            var tr=crystal.transform;
            tr.localRotation=Quaternion.Euler(6+35*(1-rise)-21*twist,69*(1-S(.18f,1.3f,t))-48*twist,
                (angle??0)-89+79*S(0,1.31f,t)+10*bloom+81*twist);
            tr.localPosition=new Vector3(0,.09f-.51f*(1-rise)+.18f*twist,0);
            tr.localScale=new Vector3(1.39f,1,1)*Mathf.Max(.001f,scale);
            crystal.enabled=scale>.001f;
            props??=new MaterialPropertyBlock();
            props.SetVector(Growth,new Vector4(reach,glow,t,thaw));
            crystal.SetPropertyBlock(props);
        }
    }
}
