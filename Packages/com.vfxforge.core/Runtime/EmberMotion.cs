using UnityEngine;

namespace VfxForge
{
    /// The sword itself is sampled by Seq. These five reactions use scene seconds at the contact point.
    public sealed class EmberMotion : VfxArticulated
    {
        public enum Move { Cut, Sweep, Break, Fault, Dash }
        [System.Serializable]
        public struct Ridge
        {
            public Renderer stone;
            public float start, height, x, z, yaw, bank;
        }
        public Move move;
        public Transform root;
        public Renderer[] skins;
        public Ridge[] rocks;
        MaterialPropertyBlock props;
        static readonly int Phase=Shader.PropertyToID("_Phase");

        static float S(float a,float b,float t)
            => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,t));

        public override void Sample(float seconds)
        {
            float t=Mathf.Max(0,seconds);
            if(props==null) props=new MaterialPropertyBlock();
            float size=1, strength=1;
            switch(move)
            {
                case Move.Cut:
                case Move.Break:
                    bool heavy=move==Move.Break;
                    float life=t/(heavy ? .30f : .25f);
                    size=.963f+.312f*S(0,.184f,life)-.48f*S(.21f,.98f,life);
                    strength=(1-.29f*S(.084f,.424f,life))*(1-S(.36f,.981f,life));
                    root.localRotation=Quaternion.Euler(0,0,(heavy ? -1:1)*7*S(0,.632f,life));
                    if(heavy)
                    {
                        // Contact time advances through hit stop. Follow the 87 ms blade plant.
                        float fall=S(.104f,.191f,t);
                        float drop=Mathf.Max(0,transform.position.y-.165f)*fall;
                        root.localPosition=transform.InverseTransformVector(Vector3.down*drop);
                        size*=1-.36f*fall;
                        strength*=1-.72f*S(.155f,.267f,t);
                    }
                    break;
                case Move.Sweep:
                    // At t=0 the leading edge has already reached the opponent at +Z.
                    strength=(1-.45f*S(.045f,.213f,t))*(1-S(.208f,.445f,t));
                    break;
                case Move.Dash:
                    strength=1-S(.411f,.512f,t);
                    break;
                case Move.Fault:
                    strength=1-S(1.012f,1.669f,t);
                    foreach(var r in rocks)
                    {
                        float u=t-r.start;
                        r.stone.enabled=u>=0 && u<=.942f;
                        if(!r.stone.enabled) continue;
                        float p=S(0,.112f,u)*(1-.16f*S(.111f,.265f,u))*(1-S(.265f,.939f,u));
                        float tilt=S(.018f,.238f,u);
                        float side=Mathf.Sign(r.x);
                        // A banked slab can have a corner above ground even at zero lift.
                        float y=(-.77f+p*1.079f)*r.height-.11f*(1-p)*(1-p);
                        r.stone.transform.localPosition=new Vector3(r.x+side*.097f*tilt,y,r.z);
                        r.stone.transform.localRotation=Quaternion.Euler(-14f-11f*tilt,r.yaw,-side*r.bank*tilt);
                        props.SetVector(Phase,new Vector4(t,(1-S(.106f,.79f,u))*p,0,0));
                        r.stone.SetPropertyBlock(props);
                    }
                    break;
            }
            root.localScale=Vector3.one*size;
            props.SetVector(Phase,new Vector4(t,strength,move==Move.Break?1:0,0));
            foreach(var r in skins) r.SetPropertyBlock(props);
        }
    }
}
