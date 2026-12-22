using UnityEngine;

namespace VfxForge
{
    /// Deterministic mesh choreography in local effect time, including repeats and hit stops.
    /// The player supplies time since launch. Pose the children, leaving the launch transform to it.
    public abstract class VfxArticulated : MonoBehaviour
    {
        /// Authored local duration for a standalone pose with no explicit life or animation clip.
        public virtual float DefaultLife => -1f;
        public virtual float LifeFor(in VfxPlayback input) => DefaultLife;
        public virtual void BindForPlayback(in VfxPlayback playback, in VfxFlight flight) { }
        public virtual void ReleasePlayback() { }
        public abstract void Sample(float seconds);
    }
}
