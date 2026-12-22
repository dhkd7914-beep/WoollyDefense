using UnityEngine;

namespace VfxForge
{
    /// Clocked in stoppable scene time. All rock bases stay below ground throughout the shot.
    public sealed class SunderMotion : VfxArticulated
    {
        public enum Phase { Fault, Slice, Strike, Edge, Draw }
        [System.Serializable]
        public struct Slab
        {
            public Transform body;
            public Renderer face;
            public float x, z, height, yaw, pitch, cant, delay;
        }
        public Phase phase;
        public Transform rig;
        public Slab[] slabs;
        public Renderer[] marks;
        MaterialPropertyBlock properties;
        static readonly int Age = Shader.PropertyToID("_Age");
        static readonly int Heat = Shader.PropertyToID("_Heat");
        static float Ease(float t, float a, float b)
            => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));

        public override void Sample(float seconds)
        {
            float t=Mathf.Max(0,seconds);
            if (properties==null) properties=new MaterialPropertyBlock();
            properties.SetFloat(Age,t);
            float hot=1;
            switch (phase)
            {
                case Phase.Fault:
                    foreach (var slab in slabs)
                    {
                        float u=t-slab.delay;
                        float open=Ease(u,-.012f,.132f);
                        float settle=Ease(u,.161f,.416f);
                        float sink=Ease(u,.981f,1.728f);
                        float rise=open*(1-.156f*settle)*(1-sink);
                        float side=Mathf.Sign(slab.x);
                        float spread=Ease(u,.026f,.254f);
                        slab.body.localPosition=new Vector3(
                            slab.x+side*(.19f+.09f*slab.height)*spread,
                            (-.672f+rise*1.051f)*slab.height-.05f,
                            slab.z+.09f*spread);
                        slab.body.localRotation=Quaternion.Euler(
                            slab.pitch*(.5f+rise*.5f),slab.yaw+side*6f*spread,
                            -side*slab.cant*(.22f+.8f*spread));
                        slab.face.enabled=u>-.02f && u<1.725f;
                        if (!slab.face.enabled) continue;
                        float heat=(1.38f-.55f*Ease(u,.09f,.31f))*(1-Ease(u,.36f,1.5f));
                        properties.SetFloat(Heat,heat);
                        slab.face.SetPropertyBlock(properties);
                    }
                    break;
                case Phase.Slice:
                    float fall=Ease(t,0,.199f);
                    rig.localRotation=Quaternion.AngleAxis(-29f+34f*fall,Vector3.right);
                    rig.localScale=Vector3.one*(.898f+.102f*fall);
                    hot=Ease(t,.078f,.138f)*(1-Ease(t,.228f,.381f));
                    break;
                case Phase.Strike:
                    float snap=Ease(t,-.009f,.052f);
                    rig.localScale=Vector3.one*(.28f+.72f*snap+.185f*Ease(t,.06f,.208f));
                    hot=1-Ease(t,.065f,.201f);
                    break;
                case Phase.Edge:
                    hot=Ease(t,0,.108f)*(1-Ease(t,.129f,.248f));
                    rig.localScale=Vector3.one*(.24f+hot*.76f);
                    break;
            }
            properties.SetFloat(Heat,hot);
            foreach (var r in marks) r.SetPropertyBlock(properties);
        }
    }
}
