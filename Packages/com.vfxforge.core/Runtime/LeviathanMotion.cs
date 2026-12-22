using UnityEngine;

namespace VfxForge
{
    // The small animal in the palm and the breaching whale share a single rest mesh.
    // Everything is sampled from the same clock. No particles, physics, or per-frame integration.
    public sealed class LeviathanMotion : VfxArticulated
    {
        public MeshRenderer animal, shadow;
        public MeshRenderer[] wakes;
        public bool miniature, dive;
        MaterialPropertyBlock block;
        static readonly int Age = Shader.PropertyToID("_Age");
        static readonly int Phase = Shader.PropertyToID("_Phase");
        static readonly int Alpha = Shader.PropertyToID("_Alpha");

        static float L(float a, float b, float t) => Mathf.InverseLerp(a, b, t);
        static float S(float a, float b, float t) => Mathf.SmoothStep(0, 1, L(a, b, t));

        void Pose(MeshRenderer r, Vector3 p, Quaternion q, Vector3 scale, float age, float phase, float opacity)
        {
            r.enabled = opacity > .002f;
            if (!r.enabled) return;
            r.transform.SetLocalPositionAndRotation(p, q);
            r.transform.localScale = scale;
            block ??= new MaterialPropertyBlock();
            block.SetFloat(Age, age);
            block.SetFloat(Phase, phase);
            block.SetFloat(Alpha, opacity);
            r.SetPropertyBlock(block);
        }

        public override void Sample(float t)
        {
            if (miniature)
            {
                float u = dive ? L(0,.39f,t) : S(0,.38f,t);
                float scale = dive ? .093f - .042f*u*u : .093f*u;
                var rotation = dive ? Quaternion.Euler(-49 + 91*u,0,-13) :
                    Quaternion.Euler(-14 + 10 * Mathf.Sin(t*7), 0, 18*Mathf.Cos(5*t));
                // Follow the palm's position, keeping the animal upright while the wrist turns.
                var waterline = Quaternion.Inverse(transform.rotation);
                if (!dive) rotation = waterline * Quaternion.Euler(0,25,0) * rotation;
                Pose(animal, waterline * Vector3.up * (dive ? .163f * (1-u) : .163f*u),rotation,
                    Vector3.one*scale, t + (dive ? .8f : 0),0,1);
                return;
            }

            // Parabolic flight in the caster's sagittal plane. The tangent is the spine heading.
            float dt = t - 3.64f;
            float z = 2.45f + 4.52f*dt;
            float roll = 34 * Mathf.Sin((t - 2.31f)*2.15f) - 34 - 19*S(3.08f,3.71f,t)*(1-S(3.77f,4.17f,t));
            // Arch the tail before the downward beat, holding the flukes just above the
            // surface on the contact frame. The crossing drives the last concentric wave.
            float kick = .98f*S(4.87f,5.22f,t)*(1-S(5.30f,5.47f,t));
            Pose(animal, new Vector3(0, 5.45f - 3.82f*dt*dt + kick, z),
                Quaternion.LookRotation(new Vector3(0,-7.64f*dt,4.52f)) * Quaternion.Euler(0,0,roll),
                Vector3.one,t,0,t >= 1.87f && t < 5.65f ? 1 : 0);

            float grow = S(1.29f,2.48f,t);
            float depth = t < 4 ? S(1.29f,1.53f,t)*(1-S(2.21f,2.68f,t))
                : .39f * S(4.41f,4.85f,t)*(1-S(5.14f,6.15f,t));
            float run = t < 4 ? Mathf.Lerp(-3.88f,-.28f,S(1.29f,2.93f,t)) : z;
            Pose(shadow,new Vector3(0,.037f,run),Quaternion.identity,
                new Vector3(1.38f*grow,.003f,grow),t,0,depth);

            void Wake(int i, float start, float dur, float origin, float radius, float height, float yaw = 0)
            {
                float u = L(start, start+dur, t);
                float spread = 1 - (1-u)*(1-u);
                float r = .12f + spread*radius;
                float h = height * Mathf.Pow(Mathf.Max(0,Mathf.Sin(Mathf.PI*Mathf.Pow(u,.7f))),1.35f);
                float alpha = S(0,.082f,u)*(1-S(.52f,1,u));
                Pose(wakes[i],new Vector3(0,.012f+.002f*i,origin), Quaternion.Euler(0,yaw,0),
                    new Vector3(r, Mathf.Max(.003f,h),r),t,u,alpha);
            }
            void Sheet(int i, int side, float start, float dur, float origin, float height)
            {
                float u = L(start,start+dur,t);
                float h = Mathf.Max(.001f, Mathf.Sin(Mathf.PI*Mathf.Pow(u,.82f)));
                Pose(wakes[i],new Vector3(side*(.32f+2.09f*u),-.04f,origin+1.42f*u),
                    Quaternion.Euler(0,side*12,0), new Vector3(side*(.52f+2.4f*u),height*h,1.4f+2*u),
                    t,u,S(0,.11f,u)*(1-S(.73f,1,u)));
            }
            Wake(0,1.30f,1.40f,-3.88f,3.36f,.083f);
            Wake(1,1.43f,1.07f,-3.88f,1.79f,.11f);
            Wake(2,2.13f,2.32f,-1.77f,6.35f,.22f);
            Wake(3,2.17f,1.54f,-1.47f,4.66f,1.39f,-17);
            Wake(4,2.18f,1.87f,-1.47f,5.72f,1.02f,163);
            Sheet(5,1,2.17f,1.26f,-1.7f,1.54f);
            Sheet(6,-1,2.20f,1.47f,-1.7f,2.29f);
            Wake(7,4.42f,2.65f,7.76f,8.53f,.24f);
            Wake(8,4.48f,1.76f,7.26f,5.74f,.79f,117);
            Wake(9,4.56f,1.42f,7.26f,4.72f,.54f,-64);
            Sheet(10,1,4.46f,1.06f,6.11f,2.34f);
            Sheet(11,-1,4.49f,1.14f,6.11f,2.07f);
            Wake(12,5.262f,1.67f,8.08f,6.68f,.44f);
            Wake(13,5.295f,1.54f,8.08f,6.11f,1.99f,18);
        }
    }
}
