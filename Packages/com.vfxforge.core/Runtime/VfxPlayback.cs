using System;
using UnityEngine;

namespace VfxForge
{
    /// Per-launch overrides shared by pool, manual previews and sequence shots.
    /// Null numbers preserve the prefab's settings. These references are never saved to the prefab.
    public struct VfxPlayback
    {
        public float? Life, Tail, Rate, AfterArrival;
        // Local pose seconds after applying Rate. Individual launches never modify the asset.
        public float? ContactTime, AxisDegrees;
        public Transform Follow;
        public float? FollowSeconds;
        public VfxBowBinding? Bow;
        public VfxBladeBinding? Blade;
        internal Transform FollowTarget => Follow ? Follow : (FollowSeconds.HasValue ? Bow?.Grip : null);

        public void Validate(in VfxFlight flight)
        {
            static void Nonnegative(float? value, string field)
            {
                if (value.HasValue && (float.IsNaN(value.Value) || float.IsInfinity(value.Value) || value.Value < 0f))
                    throw new ArgumentOutOfRangeException(field, "A finite, non-negative value is required.");
            }
            Nonnegative(Life, nameof(Life));
            Nonnegative(Tail, nameof(Tail));
            Nonnegative(Rate, nameof(Rate));
            Nonnegative(FollowSeconds, nameof(FollowSeconds));
            Nonnegative(AfterArrival, nameof(AfterArrival));
            Nonnegative(ContactTime,nameof(ContactTime));
            if(ContactTime<=0f || (AxisDegrees.HasValue && (float.IsNaN(AxisDegrees.Value)||float.IsInfinity(AxisDegrees.Value))))
                throw new ArgumentException("Invalid contact time or axis.");
            if (Rate == 0f) throw new ArgumentOutOfRangeException(nameof(Rate), "Use the playback clock to pause.");
            if (AfterArrival > 0f && !(flight.seconds > 0f))
                throw new ArgumentException("AfterArrival requires a flight.", nameof(AfterArrival));
            Bow?.Validate();
            Blade?.Validate();
            if (FollowSeconds.HasValue && !FollowTarget)
                throw new ArgumentException("FollowSeconds requires a target or bow grip.", nameof(Follow));
        }
    }

    /// Local points on the equipped object. A socket cannot silently switch owners.
    public struct VfxBladeBinding
    {
        public Transform Grip, Weapon, Pivot;
        public Vector3 Hilt, Tip;
        public void Validate()
        {
            if (!Grip || !Weapon || !Pivot || (Weapon != Grip && !Weapon.IsChildOf(Grip)))
                throw new ArgumentException("The selected hand must hold this blade.");
            float length = (Tip-Hilt).sqrMagnitude;
            if (!(length > 1e-8f) || float.IsInfinity(length))
                throw new ArgumentException("Invalid local blade endpoints.");
        }
    }

    public interface IVfxBladePose
    {
        void RetrackBlade(float localSeconds);
    }

    /// Explicit hand and weapon sockets. Omitting the entire binding allows a neutral fixture.
    /// A partial binding is an error, never a request to find a nearby actor.
    public struct VfxBowBinding
    {
        public Transform Grip, StringHand, Bow, Target;

        public void Validate()
        {
            if (!Grip) throw new ArgumentException("Missing grip.", nameof(Grip));
            if (!StringHand || StringHand == Grip)
                throw new ArgumentException("A different hand must pull the string.", nameof(StringHand));
            if (!Bow) throw new ArgumentException("Missing bow.", nameof(Bow));
            if (!Target) throw new ArgumentException("Missing aim target.", nameof(Target));
        }
    }
}
