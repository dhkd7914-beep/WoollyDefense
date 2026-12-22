using UnityEngine;

namespace VfxForge
{
    // All poses are functions of local time. The wing geometry stores the rest position
    // of each quill and its attachment point along the arm, including the wrist.
    public sealed class WingMotion : VfxArticulated
    {
        public MeshRenderer left, right, leftEcho, rightEcho, jewel;
        public override float DefaultLife => 3.16f;
        const float Contact=1.98f;
        float? targetTime;
        public override float LifeFor(in VfxPlayback p)=>DefaultLife+(p.ContactTime??Contact)-Contact;
        public override void BindForPlayback(in VfxPlayback p,in VfxFlight f)=>targetTime=p.ContactTime;
        public override void ReleasePlayback()=>targetTime=null;
        static readonly int Bend=Shader.PropertyToID("_Bend");
        static readonly int Light=Shader.PropertyToID("_WingLight");
        static readonly int Detail=Shader.PropertyToID("_Detail");
        MaterialPropertyBlock block;
        static float S(float t,float a,float b) => Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(a,b,t));
        static float Bell(float t,float a,float b,float c) => S(t,a,b)*(1-S(t,b,c));

        void Paint(MeshRenderer r,float alpha,Vector4 bend,float t,float echo,float jewelMask,float sheen,float strength,float side)
        {
            r.enabled=alpha>.003f;
            if (!r.enabled) return;
            block.SetVector(Bend,bend);
            block.SetVector(Light,new Vector4(t,alpha,sheen,strength));
            block.SetVector(Detail,new Vector4(side,echo,jewelMask,0));
            r.SetPropertyBlock(block);
        }

        void Side(MeshRenderer r, int sign, float seconds, bool echo)
        {
            float t=seconds-(sign<0?.015f:0)-(echo?.044f:0);
            float show=S(t,.105f,.43f)*(1-S(t,2.67f,3f));
            float loose=S(t,.45f,.89f);
            float close=S(t,2.45f,2.98f);
            float gather=Bell(t,1.32f,1.77f,1.954f);
            float beat=Bell(t,1.858f,1.991f,2.243f);
            float rebound=Bell(t,2.04f,2.302f,2.57f);
            float settle=Bell(t,.90f,1.352f,1.69f);

            // A partially folded wing first hangs under its shoulder. The hand opens late,
            // accelerates through the downbeat and recedes in depth on the return stroke.
            float upper=-50f+53f*loose-13f*settle+10f*gather-24f*beat-.5f*rebound+41f*close;
            float wrist=-34f+35f*S(t,.56f,.94f)-11f*settle-18f*gather-6f*beat-48f*close;
            float fold=.7f*(1-loose)+.33f*settle+.53f*gather-.27f*beat+.91f*close;
            float lag=-.33f*Bell(t,.44f,.687f,.927f)+.46f*Bell(t,1.79f,1.927f,1.993f)
                      -.225f*Bell(t,1.98f,2.067f,2.239f)+.042f*rebound;
            float grow=(.12f+.39f*S(t,.13f,.44f)+.49f*loose)*(1-.94f*close);
            r.transform.localScale=new Vector3(sign*grow,grow,grow);
            r.transform.localPosition=new Vector3(0, .09f*gather-.085f*beat-.105f*(1-loose),echo?.35f:0f);
            float streak=Bell(t,.46f,.74f,.93f)+Bell(t,1.806f,1.946f,2.11f)+.53f*Bell(t,2.066f,2.19f,2.337f);
            float shimmer=Bell(t,.67f,.93f,1.154f)+.7f*Bell(t,1.64f,1.821f,1.963f)+Bell(t,2.17f,2.39f,2.7f);
            float energy=Bell(seconds,.862f,.94f,1.08f)*.54f+Bell(seconds,1.963f,1.98f,2.009f);
            Paint(r,echo?streak*.37f:show,new Vector4(upper*Mathf.Deg2Rad,wrist*Mathf.Deg2Rad,fold,lag),
                t,echo?1:0,0,shimmer,energy,sign);
        }

        public override void Sample(float seconds)
        {
            if(targetTime is float at && at!=Contact)
                seconds=seconds>=at ? Contact+(seconds-at) : seconds*Contact/at;
            if(block==null) block=new MaterialPropertyBlock();
            Side(leftEcho,-1,seconds,true);
            Side(rightEcho,1,seconds,true);
            Side(left,-1,seconds,false);
            Side(right,1,seconds,false);
            float k=S(seconds,.012f,.186f)*(1-S(seconds,2.87f,3.095f));
            float pulse=Bell(seconds,.115f,.214f,.362f)+.59f*Bell(seconds,.86f,.94f,1.107f)+
                        Bell(seconds,1.94f,1.98f,2.137f)+.66f*Bell(seconds,2.79f,2.89f,3.011f);
            jewel.transform.localScale=Vector3.one*k*(.92f+.16f*pulse);
            jewel.transform.localRotation=Quaternion.Euler(0,175*(1-S(seconds,0,.385f))+17*Mathf.Sin(6*seconds)+
                180*S(seconds,2.62f,3.12f),0);
            jewel.transform.localPosition=new Vector3(0,.036f*Mathf.Sin(seconds*6)-.01f,-.31f);
            Paint(jewel,k,Vector4.zero,seconds,0,1,pulse,pulse,1);
        }
    }
}
