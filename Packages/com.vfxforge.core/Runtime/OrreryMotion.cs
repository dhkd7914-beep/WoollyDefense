using System;
using UnityEngine;

namespace VfxForge
{
    // All poses are evaluated from local seconds. The two views of the mechanism
    // share the same rest geometry and pivot transforms as the finished version.
    public sealed class OrreryMotion : VfxArticulated
    {
        public enum Finish { Enamel, Silhouette, Value }
        [Serializable] public sealed class Arm
        {
            public Transform chassis, shoulder, forearm, wrist, drive, wheel, pinion, barrel, rod;
            public Transform[] plates;
        }
        public Arm left,right;
        public Transform carriage, dial, cage, spindle, lens;
        public MeshRenderer[] skins;
        public Finish finish;
        [Range(.2f,1.25f)] public float intensity=1;
        [Range(.1f,1)] public float spread=1;
        [Range(0,.12f)] public float delay=.065f;
        [Range(.65f,1.02f)] public float extension=.868f;
        [Range(1.8f,4)] public float duration=2.86f;
        public override float DefaultLife=>duration;
        static readonly int State=Shader.PropertyToID("_Orrery");
        MaterialPropertyBlock block;
        static float S(float t,float a,float b)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));
        static float P(float t,float a,float b,float c)=>S(t,a,b)*(1-S(t,b,c));
        static Quaternion Z(float deg)=>Quaternion.AngleAxis(deg,Vector3.forward);
        static Vector3 Polar(float deg,float radius)=>Z(deg)*new Vector3(radius,0,0);
        static float Latch(float t,float at,float len)
            =>S(t,at,at+len)+.046f*P(t,at+len-.048f,at+len+.009f,at+len+.107f);
        static readonly float[] Angles={22,3,-19,-44,-68,-88};

        void Pose(Arm arm,float t,int sign)
        {
            float sweep=P(t,1.32f,1.52f,1.746f);
            float down=P(t,1.548f,1.727f,2.087f);
            float catchUp=P(t,1.736f,2.048f,2.235f);
            float outA=Latch(t,.16f,.41f)*(1-S(t,2.246f,2.667f))*spread;
            float outB=Latch(t,.41f,.406f)*(1-S(t,2.202f,2.543f))*spread;
            float outC=Latch(t,.592f,.303f)*(1-S(t,2.168f,2.403f))*spread;
            float A=-68+108*outA+6*sweep-20*down+3*catchUp;
            float B=80-80*outB+4*sweep-24*down+2*catchUp;
            float C=-78+101*outC-5*sweep-25*down;
            arm.chassis.localPosition=new Vector3(sign*.269f,0,0);
            arm.chassis.localScale=new Vector3(sign,1,1)*extension*(.61f+.39f*outB);
            arm.chassis.localRotation=Quaternion.Euler(0,sign*(-43+27*outB+31*down-12*sweep+11*catchUp),0);
            arm.shoulder.localRotation=Z(A);
            arm.forearm.localRotation=Z(B-A);
            arm.wrist.localRotation=Z(C-B);
            arm.drive.localRotation=Z(-A*2-138*t);
            arm.wheel.localRotation=Z(184*t+A-B);
            arm.pinion.localRotation=Z(-368*t-2*(A-B)+22.5f);
            // Barrel fixed at the shoulder, rod fixed at the forearm. In the
            // chassis plane both ends remain attached through the hinge turn.
            var basePin=Polar(A,.116f);
            var farPin=Polar(A,1.113f)+Polar(B,.634f);
            basePin.z=farPin.z=-.146f;
            var axis=farPin-basePin;
            var tilt=Z(Mathf.Atan2(axis.y,axis.x)*Mathf.Rad2Deg);
            arm.barrel.localPosition=basePin;
            arm.barrel.localRotation=tilt;
            arm.rod.localPosition=farPin;
            arm.rod.localRotation=tilt*Z(180);
            arm.barrel.localScale=new Vector3(Mathf.Min(.946f,axis.magnitude*.82f),1,1);
            arm.rod.localScale=new Vector3(Mathf.Max(.17f,axis.magnitude-arm.barrel.localScale.x+.092f),1,1);
            for(int i=0;i<arm.plates.Length;i++)
            {
                var tr=arm.plates[i];
                float q=t-delay*i;
                float open=Latch(q,.708f,.253f)*(1-S(t+i*.019f,2.053f,2.336f))*spread;
                float flap=P(q,1.586f-.045f*i,1.733f-.047f*i,2.066f-.054f*i);
                float aim=Angles[i]+(i<4?1:-1)*sweep*5-(i<4?32:15)*flap;
                float parent=i<4?C:i==4?B:A;
                float alpha=Mathf.LerpUnclamped(-6-3*i,aim-parent,open);
                tr.localRotation=Z(alpha)*Quaternion.Euler(54*(1-open)+8*Mathf.Sin(q*5+i),0,0);
                tr.localScale=new Vector3(.27f+.73f*open,.43f+.57f*open,1);
            }
        }

        public override void Sample(float seconds)
        {
            float t=seconds*2.86f/Mathf.Max(.01f,duration);
            float show=S(t,.01f,.276f)*(1-S(t,2.48f,2.837f));
            float snap=P(t,1.702f,1.72f,1.739f);
            float torque=S(t,.168f,.941f)+.34f*S(t,1.28f,1.72f)-.79f*S(t,2.08f,2.746f);
            carriage.localScale=Vector3.one*Mathf.Max(.0001f,show);
            carriage.localPosition=new Vector3(0,.09f*P(t,1.22f,1.54f,1.71f)-.085f*P(t,1.57f,1.734f,1.92f),0);
            Pose(left,t-.013f,-1);Pose(right,t,1);
            dial.localRotation=Z(-t*37-108*torque);
            spindle.localRotation=Z(79*t+221*torque);
            cage.localRotation=Quaternion.Euler(27,42+162*torque+36*t,27);
            lens.localRotation=Quaternion.Euler(0,100*t+180*torque,0);
            if(block==null) block=new MaterialPropertyBlock();
            block.SetVector(State,new Vector4(t,intensity,snap+.48f*P(t,1.127f,1.24f,1.405f),(float)finish));
            foreach(var r in skins){r.enabled=show>.003f;if(r.enabled)r.SetPropertyBlock(block);}
        }
    }
}
