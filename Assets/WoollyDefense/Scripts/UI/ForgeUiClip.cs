using System;
using UnityEngine;
using VfxForge;

namespace WoollyDefense.UI
{
    public enum UiCue
    {
        Claim, Arrival, Deck, Quill, Ink,
        Unveil, Gather, Epic, Legend, Recruit, Chest,
        Level, Temper, Merge, Awaken, Link,
        Fail, Normal, Great, Deal, Focus, Reroll,
        Wheel, Jackpot, Good, Bad, Victory, Unlock, Boss, Record
    }

    // VFXForge flash 겹의 그림판과 시간표. 실제로 보는 효과 단위로 불러온다.
    public sealed class ForgeUiClip : ScriptableObject
    {
        public Texture2D sheet;
        public LayerTiming timing;
        public int columns, rows;
        public float Duration => timing.Life(0f);
        public static string Key(UiCue cue) => "ForgeUi/" + cue;
        public Rect Frame(float elapsed)
        {
            int count = columns * rows;
            int frame = Mathf.Clamp((int)(elapsed / Duration * count), 0, count - 1);
            return new Rect((frame % columns) / (float)columns, 1f - (frame / columns + 1f) / rows,
                1f / columns, 1f / rows);
        }
    }
}
