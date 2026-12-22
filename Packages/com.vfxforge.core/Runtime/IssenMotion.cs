using UnityEngine;

namespace VfxForge
{
    /// One stroke, held on the armour, then released across the whole view.
    public sealed class IssenMotion : VfxArticulated
    {
        public enum Gesture { Draw, Stroke, Score, Break, Sundown, Slide, Sound }
        public Gesture gesture;
        public MeshRenderer[] leaves;
        static readonly int Phase = Shader.PropertyToID("_IssenPhase");
        MaterialPropertyBlock block;
        static float S(float a, float b, float t) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a,b,t));

        public override void Sample(float seconds)
        {
            float t = Mathf.Max(0,seconds);
            if (gesture == Gesture.Sound) return;
            if (block == null) block = new MaterialPropertyBlock();
            float alpha = 1, head = 1, tail = 0;
            switch (gesture)
            {
                case Gesture.Draw:
                    alpha = S(0,.047f,t)*(1-S(.08f,.26f,t));
                    head = .43f+.57f*S(0,.074f,t);
                    break;
                case Gesture.Stroke:
                    // 9.6 m, same velocity as the katana's striking edge.
                    head = Mathf.Clamp01(.041f+t/.469f);
                    tail = .034f*S(.32f,.62f,t);
                    alpha = (1-.78f*S(.41f,.628f,t))*(1-S(.84f,1.39f,t));
                    break;
                case Gesture.Score:
                    head = .41f+.59f*S(0,.052f,t);
                    alpha = (1-.55f*S(.037f,.139f,t))*(1-S(.53f,1.23f,t));
                    break;
                case Gesture.Break:
                    head = .6f+.4f*S(0,.046f,t);
                    tail = S(.077f,.319f,t)*.88f;
                    alpha = 1-S(.056f,.281f,t);
                    break;
                case Gesture.Sundown:
                    alpha = 1-S(.15f,.391f,t);
                    break;
                case Gesture.Slide:
                    head = .22f+.78f*S(0,.28f,t);
                    tail = .82f*S(.21f,.59f,t);
                    alpha = 1-S(.118f,.654f,t);
                    break;
            }
            block.SetVector(Phase, new Vector4(t,alpha,head,tail));
            foreach (var r in leaves) r.SetPropertyBlock(block);
        }
    }
}
