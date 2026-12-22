using UnityEngine;

namespace VfxForge
{
    /// The clock opens 0.10 s after the winding key hits. These are local, stoppable scene seconds.
    public sealed class EscapementMotion : VfxArticulated
    {
        public enum Mechanism { Clock, Key, Contact, Stamp, Wind }
        public Mechanism mechanism;
        public Transform carriage, dial, minute, hour, hub, spring;
        public Transform[] train, satellites;
        public Transform rack, carrier, wheel, plunger;
        public Renderer[] inlays;
        MaterialPropertyBlock changes;
        static readonly int Surge = Shader.PropertyToID("_Surge");

        static float Ease(float t, float a, float b)
            => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));
        static Quaternion Spin(float angle) => Quaternion.AngleAxis(angle, Vector3.forward);
        static float Pulse(float t, float center, float length)
            => Mathf.Max(0, 1f - Mathf.Abs(t-center)/length);

        // A catch has a short kick at the end. Reversing this function also reverses the kick.
        static float Catch(float t, float at) =>
            Ease(t, at-.155f, at) + .063f * Pulse(t, at+.02f, .039f);

        public override void Sample(float seconds)
        {
            float t = Mathf.Max(0, seconds);
            if (mechanism != Mechanism.Clock)
            {
                bool stamp = mechanism == Mechanism.Stamp;
                bool wind = mechanism == Mechanism.Wind;
                bool key = mechanism == Mechanism.Key;
                float open = wind ? Ease(t,0,.26f) * (1-Ease(t,.44f,.55f)) :
                    key ? 1 : Ease(t,-.03f,.059f)*(1-Ease(t,stamp ? .14f : .05f, stamp ? .42f : .175f));
                carriage.localScale = Vector3.one * Mathf.Max(.0001f,open);
                carriage.localRotation = Spin((wind ? 260f : key ? -960f : stamp ? 390f : 620f)*t);
                if (minute) minute.localRotation = Spin(95 - t*740);
                Glow((wind ? .55f : key ? 1.35f : 2.1f) * open);
                return;
            }

            float u = Mathf.Clamp01(t/3.92f);
            float lift = 1.535f*4*u*(1-u);
            float slam = Ease(t,3.68f,3.92f);
            float layFlat = Ease(t,3.955f,4.56f);
            float retract = 1-Ease(t,4.62f,5.12f);
            float openCase = Ease(t,0,.55f);
            // Keep the lower bezel above the dais through the entire fall, then unfold it flat.
            float tilt = 90*layFlat;
            float bottom = 2.556f*Mathf.Cos(tilt*Mathf.Deg2Rad)+.495f*layFlat;
            float height = Mathf.Lerp(1.215f+lift,.51f,layFlat);
            height += .93f*Mathf.Sin(layFlat*Mathf.PI);
            float size = openCase * retract * Mathf.Min(1, (height-.01f)/bottom);
            carriage.localPosition = new Vector3(0, height, -1.286f*(1-openCase)-slam*.535f-layFlat*.69f);
            carriage.localScale = Vector3.one * Mathf.Max(.0001f,size);
            carriage.localRotation = Quaternion.Euler(tilt, -68*(1-openCase), -27*(1-openCase));
            // Wind three notches, then retrace them at more than twice the speed.
            float history = t < 2.48f ? t : 2.18f-(t-2.48f)*2.32f;
            float first=Catch(history,.88f), second=Catch(history,1.38f), third=Catch(history,1.88f);
            float ratchet = first+second+third;
            float unwind = Ease(t,3.19f,3.57f);
            float run = Ease(t,3.405f,3.875f);
            float settle = Ease(t,3.97f,4.66f);
            float phase = 46f*openCase+ratchet*45f-236f*unwind+423f*run-52f*settle;
            dial.localRotation = Spin((1-openCase)*-85f - 12f*unwind + 12f*run - 45f*settle);
            for (int i=0;i<train.Length;i++)
                train[i].localRotation = Spin(i%2==0 ? phase : 11.25f-phase);
            for (int i=0;i<satellites.Length;i++)
            {
                float side=i==0?-1:1;
                float extend=Ease(t,.236f,.714f)*(1-Ease(t,3.24f,3.72f));
                satellites[i].localPosition = new Vector3(side*Mathf.Lerp(1.58f,2.445f,extend),.0f,.165f-.346f*extend);
                satellites[i].localScale=Vector3.one*Mathf.Max(.0001f,extend);
            }

            // Two hands on the same axle become shears. Depth is separated from the actor until the cut.
            float advance=80f*first+105f*second+105f*third;
            float angle = 150f-advance + 165f*unwind - 225f*run;
            float pulse = Pulse(t,.88f,.069f)+Pulse(t,1.38f,.069f)+Pulse(t,1.88f,.069f);
            float punch = Pulse(t,3.92f,.136f);
            float outFront = Ease(t,.37f,.72f)*(1-Ease(t,4,4.42f));
            float front = -.305f - .133f*outFront - .895f * slam * (1-layFlat);
            minute.localRotation = Spin(angle);
            hour.localRotation = Spin(180f-angle);
            minute.localPosition = new Vector3(0,0,front-.09f);
            hour.localPosition = new Vector3(0,0,front);
            float reach = (.62f+.38f*Ease(t,.31f,.72f))*(1+.11f*pulse+.26f*run+.13f*punch-.48f*settle);
            minute.localScale = new Vector3(reach,.70f,1);
            hour.localScale = new Vector3(reach*.85f,.65f,1);
            hub.localPosition = new Vector3(0,0,front-.165f);
            hub.localRotation = Spin(phase);
            hub.localScale = Vector3.one * (.56f+.08f*pulse+.15f*punch);
            spring.localPosition = new Vector3(0,0,front*.54f);
            spring.localScale = new Vector3(1,1,Mathf.Max(.001f,-front));
            spring.localRotation = Spin(-phase*2);

            // A sliding collet carries the prisoner in front of both blades. Retract before noon.
            // The matching actor track uses the same 0.236 s slides and their exact 2.32x return.
            float lockIn = Ease(t,.27f,.63f)*(1-Ease(t,3.19f,3.54f));
            float index = -Ease(history,.644f,.88f)+2*Ease(history,1.144f,1.38f)-Ease(history,1.644f,1.88f);
            rack.localScale = Vector3.one*Mathf.Max(.0001f,lockIn);
            carrier.localPosition = new Vector3(1.165f*index/Mathf.Max(.44f,size),0,0);
            wheel.localRotation = Spin(phase+index*162f);
            // Keep the spring seated on the back of the prisoner as the clock diameter changes.
            float travel = (1.443f+.064f*pulse)/Mathf.Max(.59f,size)-1.045f;
            plunger.localPosition=new Vector3(0,-.15f,-.215f);
            plunger.localScale=new Vector3(1,1,Mathf.Max(.1f,travel));
            Glow(.01f+.48f*pulse+1.21f*punch+.24f*unwind*(1-slam));
        }

        void Glow(float value)
        {
            if (inlays == null) return;
            if (changes == null) changes = new MaterialPropertyBlock();
            changes.SetFloat(Surge,value);
            foreach (var r in inlays) r.SetPropertyBlock(changes);
        }
    }
}
