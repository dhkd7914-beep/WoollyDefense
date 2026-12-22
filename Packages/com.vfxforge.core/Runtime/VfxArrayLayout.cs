using System;
using UnityEngine;

namespace VfxForge
{
    /// A row of parts. Endpoints describe the direction range, cells describe a continuous fabric.
    /// Side 0 of a mirrored row always maps to negative local X, matching legacy bow prefabs.
    public readonly struct VfxArrayLayout
    {
        public readonly int Count, Sides;
        public int Total => Count * Sides;

        public VfxArrayLayout(int count, bool mirror)
        {
            if (count < 1 || count > 64) throw new ArgumentOutOfRangeException(nameof(count));
            Count = count;
            Sides = mirror ? 2 : 1;
        }

        public int Sign(int side) => Sides == 2 && side == 0 ? -1 : 1;
        public int Index(int side, int slot) => side * Count + slot;
        public float U(int slot) => Count == 1 ? .5f : slot / (Count - 1f);
        public float Cell(int slot) => (slot + .5f) / Count;
        public float Offset(int slot, float duration) =>
            duration < 0 ? (U(slot) - 1) * duration : U(slot) * duration;

        public static float Ease(float t, float start, float end) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, t));

        // The last piece can begin and finish later by different amounts.
        public float Reveal(int slot, float t, float start, float end, float lagIn, float lagOut) =>
            Ease(t, start + Offset(slot, lagIn), end + Offset(slot, lagOut));
    }

    /// Stable layout for the existing flattened parts field. Derived from one count at author time
    /// or from the serialized array at playback, including legacy 25-renderer prefabs.
    public readonly struct NockLayout
    {
        public readonly VfxArrayLayout Wings;
        public const int FixedParts = 7;
        public NockLayout(int perSide)
        {
            if (perSide < 2) throw new ArgumentOutOfRangeException(nameof(perSide));
            Wings = new VfxArrayLayout(perSide, true);
        }
        public static NockLayout FromLength(int length)
        {
            if ((length - FixedParts) % 2 != 0) throw new ArgumentException("Unpaired bow feathers.");
            return new NockLayout((length - FixedParts) / 2);
        }
        public int Wing(int side, int slot) => 2 + Wings.Index(side, slot);
        public int Shaft => 2 + Wings.Total;
        public int Tip => Shaft + 2;
        public int Root(int side) => Tip + 1 + side;
        public int Total => Wings.Total + FixedParts;
    }
}
