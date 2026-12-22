using UnityEngine;

namespace VfxForge
{
    /// Poses are entirely relative to the launch point. VfxForgePlayer owns flight,
    /// aiming and follow, including any sub-frame movement during a camera cut.
    public sealed class JadeMotion : VfxArticulated
    {
        public enum Gesture { JadeCut, JadeRise, JadeMoon, JadeThrust, Parry }
        public Gesture gesture;
        public MeshRenderer bevel, edge, wake, counter, glint, rim;
        MaterialPropertyBlock block;
        static readonly int State = Shader.PropertyToID("_JadeState");
        static readonly int Window = Shader.PropertyToID("_JadeWindow");
        static float Ease(float t, float a, float b) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, t));

        // The OBJ chord is X. Orient local +Z to the leading side of a cut.
        static Quaternion Arc(Vector3 along, Vector3 front)
        {
            var axis = Vector3.Cross(front, along);
            return Quaternion.LookRotation(Vector3.Cross(along, axis), axis);
        }
        static Quaternion Ray(Vector3 along) => Quaternion.FromToRotation(Vector3.right, along);

        void Place(MeshRenderer r, Vector3 p, Quaternion q, Vector3 s,
            float t, float alpha, float flash, float from = -.1f, float to = 1.1f, float depthBias = 0)
        {
            var tr = r.transform;
            tr.localPosition = p;
            tr.localRotation = q;
            tr.localScale = s;
            if (block == null) block = new MaterialPropertyBlock();
            block.SetVector(State, new Vector4(t, Mathf.Clamp01(alpha), flash, depthBias));
            block.SetVector(Window, new Vector4(from, to, 0, 0));
            r.SetPropertyBlock(block);
        }

        public override void Sample(float seconds)
        {
            switch (gesture)
            {
                case Gesture.JadeCut: Diagonal(seconds); break;
                case Gesture.JadeRise: Lift(seconds); break;
                case Gesture.JadeMoon: Crescent(seconds); break;
                case Gesture.JadeThrust: Pierce(seconds); break;
                case Gesture.Parry: Catch(seconds); break;
            }
        }

        void Diagonal(float t)
        {
            float spread = Ease(t, 0, .042f);
            float run = Ease(t, .026f, .229f);
            float flash = 1-Ease(t, .018f, .078f);
            float fade = 1-Ease(t, .069f, .245f);
            var tangent = new Vector3(.137f, .529f, .837f).normalized;
            var q = Arc(tangent, new Vector3(0, -.837f, .529f));
            // A held impact can repeat Sample(0) for several frames. Show
            // the line of action on that frame, then drive it along the cut.
            var p = tangent * (.25f*run - .025f*(1-spread));
            float length = 1.97f + .49f*spread;
            float width = .54f + 1.19f*flash;
            float contact = .364f * (1-Ease(t, .051f, .152f));
            Place(edge, p, q, new Vector3(length, width, width), t, fade, .48f*flash, .44f*run,
                depthBias: contact);
            Place(bevel, p, q, new Vector3(length, 2.85f, .486f), t, .81f*fade, .26f*flash, .38f*run,
                depthBias: contact*.91f);
            Place(glint, Vector3.zero, Ray(new Vector3(.24f,.81f,-.531f)),
                new Vector3(.71f+.21f*spread, .79f, .74f), t, flash*.86f, .46f*flash, depthBias: contact);
        }

        void Lift(float t)
        {
            float slash = Ease(t, 0, .153f);
            float follow = Ease(t, .131f, .362f);
            float flash = 1-Ease(t, .041f, .137f);
            float fade = 1-Ease(t, .195f, .39f);
            // Unroll the bevel from the planted heel to the point; the receding
            // boundary follows the same order as the initial draw.
            var along = new Vector3(-.204f, 1, .192f-.36f*slash);
            var q = Arc(along, Vector3.forward);
            float length = .72f + 2.11f * slash + .49f*follow;
            var p = new Vector3(0, .499f*length+.042f+.55f*follow, .10f+.32f*slash);
            float low = -.1f + 1.12f*follow;
            float high = .408f + .676f*Ease(t, 0, .158f);
            float depth = .72f + 2.21f*slash + .52f*follow;
            Place(bevel, p, q, new Vector3(length, 5.17f, depth), t, fade, .35f*flash, low, high);
            Place(edge, p, q, new Vector3(length, 2.83f, depth), t, fade, .62f*flash, low, high);
            Place(wake, p - q*Vector3.forward*.09f, q, new Vector3(length, 3.11f, depth), t, .63f*fade, .2f*flash, low, high);
            var heel = new Vector3(0, .048f, -.21f);
            Place(glint, heel, Ray(Vector3.forward), new Vector3(1.71f, .79f, 1.89f), t, flash*.81f, flash);
        }

        void Crescent(float t)
        {
            float open = Ease(t, 0, .118f);
            float draw = Ease(t, 0, .228f);
            float pulse = 1-Ease(t,.023f,.14f);
            // The flight driver holds the apex on the target once it reaches
            // the chest at 0.40 s. Retract both horns into the thrust there.
            float pinch = Ease(t, .36f, .482f);
            float span = (.49f + 3.11f*open) * (1-.82f*pinch);
            float depth = span * (1.02f + .096f*draw);
            float fade = 1-Ease(t,.387f,.49f);
            // Drop the near point away from the raised side camera. A
            // positive roll aligned the chord with the viewing direction.
            var q = Quaternion.AngleAxis(-5 - 9*draw - 1.7f*Mathf.Sin(t*10), Vector3.forward);
            float low = -.1f + .539f*pinch;
            float high = .64f + .429f*open - .508f*pinch;
            Place(edge, Vector3.zero, q, new Vector3(span, span*.64f, depth), t, fade, pulse*.35f, low, high);
            Place(bevel, Vector3.zero, q, new Vector3(span, span*.834f, depth), t, fade, pulse*.29f, low, high);
            Place(wake, Vector3.back*(.024f*span), q, new Vector3(span*.986f, span*.72f, depth*1.018f),
                t, fade*.57f, pulse*.25f, low, high);
            Place(counter, Vector3.back*(.061f*span), q, new Vector3(span*.948f, span*.31f, depth*.854f),
                t, fade*.43f, 0, low, high);
        }

        void Pierce(float t)
        {
            float extension = Ease(t,0,.046f);
            float flash = 1-Ease(t,.022f,.095f);
            float run = Ease(t,.06f,.302f);
            float fade = 1-Ease(t,.112f,.31f);
            float reach = (2.69f + .91f*extension) * (1-.71f*run);
            float endpoint = .41f + .22f*extension + .141f*run;
            var p = Vector3.forward * (endpoint - .5f*reach);
            var q = Ray(Vector3.forward);
            float width = .55f+.84f*flash;
            float contact = .32f * (1-Ease(t, .039f, .145f));
            Place(edge, p, q, new Vector3(reach,width,width), t, fade, .52f*flash, depthBias: contact);
            Place(bevel, p, q, new Vector3(reach, width*3.37f, width*3.37f), t, fade*.78f, .33f*flash);
            Place(glint, Vector3.zero, Ray(new Vector3(.065f, 1, -.07f)),
                new Vector3(.87f+.26f*extension, .91f, .79f), t, flash, .48f*flash, depthBias: contact);
            // A compressed wavefront at the puncture, in the plane normal to flight.
            float radius = .19f+.631f*Ease(t,0,.139f);
            Place(rim, Vector3.forward*(.12f*run), Quaternion.identity,
                new Vector3(radius,radius,.18f), t, .69f*(1-Ease(t,.038f,.153f)), .12f*flash);
        }

        void Catch(float t)
        {
            float press = Ease(t, 0, .034f);
            float release = Ease(t, .062f, .274f);
            float flash = 1-Ease(t, .039f, .106f);
            float fade = 1-Ease(t, .166f, .449f);
            float split = .088f*(1-press) + .49f*release;
            float span = .97f + .54f*press + .19f*release;
            float depth = 1.22f-.68f*press+1.07f*release;
            var size = new Vector3(span, 2.03f, depth);
            var tilt = new Vector3(-.11f, 1, .312f-.47f*release);
            var p = new Vector3(0, .156f*release, -split);
            float trim = .27f*Ease(t,.227f,.439f);
            Place(bevel, p, Arc(tilt, Vector3.forward), size, t, fade, flash*.34f, trim, 1-trim);
            tilt.z = -tilt.z;
            Place(counter, -p, Arc(tilt, Vector3.back), size, t, fade, flash*.34f, trim, 1-trim);
            float stamp = 1-Ease(t,.058f,.212f);
            var scale = new Vector3(.83f+1.16f*press, 1.49f*stamp+.04f, 1.46f*stamp+.05f);
            Place(edge, Vector3.zero, Ray(new Vector3(.16f,.74f,.68f)), scale, t, stamp, flash);
            Place(glint, Vector3.zero, Ray(new Vector3(-.25f,.63f,-.74f)), scale*.805f, t, stamp, flash);
            float diameter = .42f + 1.08f*Ease(t,0,.160f);
            Place(rim, Vector3.zero, Quaternion.Euler(0,88,9), new Vector3(.26f*diameter,diameter,.231f),
                t, (1-Ease(t,.071f,.25f))*.73f, flash*.37f);
        }
    }
}
