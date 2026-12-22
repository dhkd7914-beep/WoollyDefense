using UnityEngine;

namespace VfxForge
{
    /// The exported tapered leaf keeps its two edges on the corresponding ribs.
    /// All pose channels are absolute so rewind, single frame stepping and cuts agree.
    public sealed class PleatMotion : VfxArticulated
    {
        public enum Gesture { Vermilion, Moon, Upstroke, Backstroke, Verdict, Imprint }
        public const int Leaves = 28;
        public const float MaxSpread = 158f;
        public Gesture gesture;
        public Transform hinge;
        public Transform[] leaves, ribs;
        public Transform brush, gilt;
        const float Rest = MaxSpread * Mathf.Deg2Rad / (2 * Leaves);
        static float Ramp(float t, float a, float b) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(a, b, t));
        static Quaternion Dial(float angle) => Quaternion.AngleAxis(-angle, Vector3.forward);

        void Open(float centre, float span)
        {
            // Each edge of a valley/vault pair meets at x=sin(h), y=cos(h),
            // z=+/-sqrt(sin(rest)^2-sin(h)^2) per unit radius.
            float step = span / Leaves, h = step * Mathf.Deg2Rad * .5f;
            float fold = Mathf.Acos(Mathf.Clamp01(Mathf.Sin(h) / Mathf.Sin(Rest)));
            float tilt = Mathf.Atan(Mathf.Sin(fold) * Mathf.Sin(Rest)) * Mathf.Rad2Deg;
            float width = Mathf.Lerp(.23f, 1, Mathf.InverseLerp(0, 66, span));
            for (int i = 0; i <= Leaves; ++i)
            {
                float angle = centre - span * .5f + step * i;
                float side = (i & 1) == 0 ? 1 : -1;
                var rib = ribs[i];
                rib.localRotation = Dial(angle) * Quaternion.AngleAxis(tilt * side, Vector3.right);
                bool outside = i == 0 || i == Leaves;
                float w = outside ? Mathf.Max(.72f, width) : width;
                rib.localScale = new Vector3(i == 0 ? -w : w, outside ? 1.028f : .56f, 1);
                if (i == Leaves) continue;
                var leaf = leaves[i];
                leaf.localRotation = Dial(angle + step * .5f) * Quaternion.AngleAxis(side * fold * Mathf.Rad2Deg, Vector3.up);
                leaf.localScale = new Vector3(1, Mathf.Cos(h), 1);
            }
        }

        public override void Sample(float seconds)
        {
            bool second = gesture == Gesture.Moon;
            if (!second && gesture != Gesture.Vermilion) { Strike(seconds); return; }

            // The first pivot travels from the actual katana point. The second opens back
            // against the first. Both end up face up on the ground, sharing one crease.
            // The folded tip rides the sword for the first 18ms of scene time.
            float tip = Ramp(seconds, 0, .018f);
            if (!second) seconds = Mathf.Max(0, seconds - .018f);
            float t = seconds + (second ? 1.74f : .66f);
            float sign = second ? -1 : 1;
            float sling = Ramp(seconds, 0, .355f);
            float draw = Ramp(seconds, .11f, second ? .748f : .639f);
            float recoil = Ramp(seconds, .66f, .94f);
            float meet = Ramp(t, 2.43f, 3.10f);
            float turn = Ramp(t, 3.14f, 3.84f);
            float low = Ramp(t, 3.09f, 3.602f);
            float glide = Ramp(t, 3.463f, 3.881f);
            float cock = Ramp(t, 3.86f, 4.27f);
            float shut = Ramp(t, 4.25f, 4.56f);
            float exit = Ramp(t, 4.65f, 4.97f);
            float z = second ? 3.54f : -1.18f;
            var pin = new Vector3(second ? -.42f : -.71f, .23f, z - sign * .31f * recoil);
            pin.y += second ? .093f * (1 - recoil) : .174f * (1 - recoil);
            if (!second) pin.x -= .46f * Ramp(t, 2.39f, 2.871f);
            pin.z += sign * (second ? 1.32f : .60f) * meet;
            pin = Vector3.Lerp(transform.position, pin, sling);
            // Dip the screens away from the actors before the red hinge slides
            // towards the camera. The folds stay below knee level as they pass.
            float arc = second ? Mathf.Sin(turn * Mathf.PI * .5f) : glide;
            pin.x = Mathf.Lerp(pin.x, sign * (2.79f + .32f * shut), arc);
            if (second) pin.x -= .58f * Mathf.Sin(turn * Mathf.PI);
            else pin.x += .322f * cock * (1 - shut);
            pin.y = Mathf.Lerp(pin.y, .168f, low);
            pin.z = Mathf.Lerp(pin.z, .62f - sign * 1.31f, turn);
            pin.z += sign * 1.31f * shut;
            pin.z -= sign * Mathf.Sin(turn * Mathf.PI) * .937f;
            if (!second) pin.z += .621f * cock * (1 - shut);
            pin.y += .839f * shut;
            pin.x += sign * exit * 1.84f;
            float pitch = second ? -4 * draw + 6 * meet - 92 * turn : 4 * draw - 2 * meet + 88 * low;
            // Roll the leading guard from behind the actors into the target plane.
            float bite = Ramp(seconds, .315f, .554f) * (1 - Ramp(seconds, .57f, .805f));
            hinge.SetPositionAndRotation(pin, Quaternion.Euler(0, -90 + sign * 16.6f * bite, 0) * Quaternion.Euler(pitch, 0, 0));
            float length = Mathf.Lerp(second ? .012f : .513f, second ? 2.91f : 3.08f, Ramp(seconds, 0, .427f));
            length += .17f * draw - .18f * recoil + .43f * meet - .48f * turn + .37f * shut;
            hinge.localScale = Vector3.one * length * (1 - exit);
            float span = 4.8f + 147 * draw - 12 * recoil + 10 * meet + 7 * cock;
            span -= 36 * Mathf.Sin(turn * Mathf.PI);
            float centre = -46f + 50 * draw - 6 * recoil + 5 * meet - 3 * turn;
            centre += 13 * Mathf.Sin(sling * Mathf.PI) - 5 * cock;
            if (!second) centre += (96 + 11 * tip) * (1 - Ramp(seconds, 0, .221f));
            Open(sign * centre * (1 - shut), Mathf.Lerp(span, 3.7f, shut));
        }

        void Strike(float t)
        {
            bool score = gesture == Gesture.Imprint;
            bool seal = gesture == Gesture.Verdict;
            bool back = gesture == Gesture.Backstroke;
            bool crease = score && transform.position.y < .015f;
            float scale = Mathf.Max(.001f, transform.lossyScale.y);
            bool stamp = score && scale < .5f;
            if (stamp) t *= 5.1f;
            float ink = Ramp(t, 0, crease ? .612f : seal ? .034f : .03f);
            float fade = crease ? Ramp(t, .84f, 1.103f) : score ? Ramp(t, 1.24f, 1.61f) : Ramp(t, .053f, seal ? .248f : .174f);
            float reach = (seal || score ? 14.5f : 2.32f) * ((crease ? 0 : .32f) + (crease ? 1 : .68f) * ink);
            float thick = (seal ? 4.26f : crease ? .62f : score ? 1.51f : 1.72f) * (1 - fade);
            var axis = seal || score ? Quaternion.Euler(0, 0, -90) :
                       Quaternion.Euler(0, -90, 0) * Dial(back ? -52 : 62);
            if (score) axis *= Quaternion.Euler(0, 90, 0);
            var origin = transform.position;
            if (seal) origin.y += .24f * fade;
            Vector3 p = origin - axis * Vector3.up * (scale * reach * (.5f - .09f * (score || seal ? 0 : fade)));
            brush.SetPositionAndRotation(p, axis);
            brush.localScale = new Vector3(thick, reach, thick * .6f);
            gilt.SetPositionAndRotation(p + axis * Vector3.right * (.035f * thick * scale), axis);
            gilt.localScale = new Vector3(.29f * thick, reach * .998f, .217f * thick);
        }
    }
}
