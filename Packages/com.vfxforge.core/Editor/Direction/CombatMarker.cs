using UnityEngine;
using UnityEngine.Timeline;

namespace VfxForge.Editor.Direction
{
    // Editing the marker moves the beat on the next compose. Gameplay builds use the resulting
    // standard scene, never an editor marker or a running Timeline instance.
    public sealed class CombatMarker : Marker
    {
        [HideInInspector] public string owner, key;
        [HideInInspector] public double authoredTime;
        [HideInInspector] public bool synchronized;
        [HideInInspector] public double scriptBase,markerBase;
        [TextArea] public string intention;
        [Range(0,3)] public float cameraGain=1;
    }
}
