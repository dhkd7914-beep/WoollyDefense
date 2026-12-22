using UnityEngine;

namespace VfxForge
{
    /// One sword wave, two crossings, one afterimage on the bamboo.
    /// Geometry samples are local to launch. The wave starts on the moving blade.
    public sealed class RazorMotion : VfxArticulated
    {
        public enum Part { Wave, First, Second, Bamboo, Draw }
        public Part part;
        public MeshRenderer edge, body, wake, echo, reflection;
        MaterialPropertyBlock block;
        const float First = .457f, Second = .848f, Forest = 1.315f;
        static float Rise(float t, float from, float to) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, t));
        static float Pulse(float t, float strike) => Rise(t, strike-.037f, strike) * (1 - Rise(t, strike, strike+.054f));
        static Quaternion Slope(float degrees) => Quaternion.AngleAxis(degrees, Vector3.forward);

        void Pose(MeshRenderer r, Vector3 position, Quaternion q, float width, float height, float depth,
            float t, float alpha, float pulse = 0, float opening = 1)
        {
            r.transform.SetPositionAndRotation(position, q);
            r.transform.localScale = new Vector3(width, height, depth);
            if (block == null) block = new MaterialPropertyBlock();
            block.SetVector("_Sweep", new Vector4(t, alpha, pulse, opening));
            r.SetPropertyBlock(block);
        }

        public override void Sample(float seconds)
        {
            if (part == Part.Wave) Fly(seconds);
            else if (part == Part.Draw) Draw(seconds);
            else Mark(seconds);
        }

        // Build the initial footprint out of the same bowed cross-section as the blade.
        void Draw(float t)
        {
            float charge = Rise(t, .06f, .945f);
            float fade = (1 - Rise(t, .984f, 1.235f)) * charge;
            float size = 1.23f + 1.68f * charge;
            Pose(edge, transform.position, Quaternion.Euler(0, 164, 0), size, .59f, size*.57f, t, fade*.015f);
            Pose(body, transform.position, Quaternion.Euler(0, 164, 0), size, .55f, size*.56f, t, fade*.26f);
        }

        void Fly(float t)
        {
            float swing = Rise(t, .016f, .214f);
            float aim = Mathf.InverseLerp(.028f, First, t);
            float hit = Pulse(t, First) + Pulse(t, Second) + 1.2f*Pulse(t, Forest);
            float leave = Rise(t, Forest-.04f, Forest+.185f);
            var p = transform.position;
            if (t < First)
            {
                // Position stays on the actual katana until release. The wave then
                // straightens, arriving obliquely at the first shoulder.
                p.z = Mathf.Lerp(p.z, .306f, aim);
                p.x = Mathf.Lerp(p.x, -.06f, Rise(aim, 0, .72f));
                p.y = Mathf.Lerp(p.y, 1.239f, Rise(aim, 0, .9f));
            }
            else if (t < Second)
            {
                float k = (t - First) / (Second - First);
                p = Vector3.Lerp(new Vector3(-.06f, 1.239f, .306f), new Vector3(.09f, 1.181f, 3.423f), k);
            }
            else
            {
                float k = (t - Second) / (Forest - Second);
                p = Vector3.LerpUnclamped(new Vector3(.09f, 1.181f, 3.423f), new Vector3(0, 1.35f, 7.4f), k);
            }
            float tilt = 9.37f + 3.4f * Mathf.Sin(t * 3.82f)* (1 - Rise(t, .48f, Forest)) - 6 * (1-swing);
            float yaw = -13 * (1-swing) + 3 * Mathf.Sin(t * 5.3f) * (1 - Rise(t, .7f, Forest));
            var q = Quaternion.Euler(0, yaw, 0) * Slope(tilt);
            float length = .23f + 4.23f*swing + 2.4f*Rise(t, .12f, Forest) + .34f*hit;
            float depth = length * (1.137f - .31f*leave);
            float fade = 1 - leave;
            float spread = .543f + .457f*swing;
            Pose(edge, p, q, length, length*.526f, depth, t, fade, hit, spread);
            Pose(body, p, q, length, length*.68f, depth, t, fade, hit, spread);
            Pose(wake, p - q*Vector3.forward*(.026f*length), q, length*.986f, length*.526f, depth*1.018f, t, fade*.49f, hit, spread);
            Pose(echo, p - q*Vector3.forward*(.075f*length), q, length*.977f, length*.194f, depth*.912f, t, fade*.28f, hit, spread);
            var pool = new Vector3(p.x, .038f, p.z-.115f);
            Pose(reflection, pool, Quaternion.Euler(0, yaw, 0), length*.935f, .71f, depth*.923f, t, fade*.103f*swing, hit, spread);
        }

        void Mark(float t)
        {
            bool wall = part == Part.Bamboo;
            bool heavy = part == Part.Second;
            float open = Rise(t, 0, wall ? .058f : .045f);
            float flash = 1 - Rise(t, .044f, .135f);
            float fade = 1 - Rise(t, wall ? .356f : .09f, wall ? 1.035f : .281f);
            float span = (.21f + .79f*open) * (wall ? 7.25f : heavy ? 4.22f : 3.61f);
            var q = Slope(wall ? 9.37f : heavy ? 11 : 13);
            var p = transform.position;
            float width = .27f + 1.13f*flash;
            Pose(edge, p, q, span, width, width, t, fade, flash);
            Pose(body, p, q, span, width*3.25f, width*3.25f, t, fade*.76f, flash);
            if (wall) return;
            // Keep a single incandescent seam in the plane of the cut. Its point
            // facing the camera makes each pass legible even from a side view.
            var along = Quaternion.Euler(0, 90, 0) * Slope(heavy ? -13 : 11);
            Pose(echo, p, along, .68f * span, width*.61f, width*.61f, t, flash*.87f, flash);
        }
    }
}
