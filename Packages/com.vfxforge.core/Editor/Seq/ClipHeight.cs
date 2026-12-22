using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 사람형 동작의 위아래 움직임 살리기. Seq는 applyRootMotion=false라서 "높이를 자세에 굽기"(Bake Into Pose Y)가 꺼진 동작은
    /// 몸통 높이가 뿌리 움직임으로 빠져 사라진다(쓰러진 몸이 서 있던 높이에 뜬다). 그런 동작은 굽기를 켠 사본으로 튼다.
    /// 기준(Original·Feet)은 원본 그대로. 원본 에셋은 건드리지 않는다. 대본 재생과 동작 기록(사건 찾기)이 같은 사본을 쓴다.
    /// Authored는 몸 돌림·걸음까지 굽은 사본: 뿌리가 그 자리에 선 채 몸이 원본대로 돌고 나아간다. Seq는 이것과 Grounded의 차이로 뿌리 길을 잰다.
    public static class ClipHeight
    {
        /// 이 동작을 그대로 틀면 높이를 잃는가.
        public static bool LosesHeight(AnimationClip c) =>
            c != null && c.humanMotion && !AnimationUtility.GetAnimationClipSettings(c).loopBlendPositionY;

        /// 이 동작을 그대로 틀면(뿌리 움직임 끔) 높이·몸 돌림·걸음 중 하나라도 잃는가.
        public static bool LosesRoot(AnimationClip c)
        {
            if (c == null || !c.humanMotion) return false;
            var s = AnimationUtility.GetAnimationClipSettings(c);
            return !s.loopBlendPositionY || !s.loopBlendOrientation || !s.loopBlendPositionXZ;
        }

        /// 찍기 하나(또는 동작 기록 하나) 동안만 사는 사본 묶음. 끝나면 사본을 지운다.
        /// 오래 두면 원본을 다시 가져와도(ID가 같아) 옛 사본이 남는다.
        public sealed class Cache : System.IDisposable
        {
            readonly Dictionary<AnimationClip, AnimationClip> made = new Dictionary<AnimationClip, AnimationClip>();
            readonly Dictionary<AnimationClip, AnimationClip> authored = new Dictionary<AnimationClip, AnimationClip>();

            public AnimationClip Grounded(AnimationClip c) =>
                LosesHeight(c) ? Copy(made, c, s => s.loopBlendPositionY = true) : c;

            public AnimationClip Authored(AnimationClip c) =>
                LosesRoot(c) ? Copy(authored, c, s => { s.loopBlendPositionY = true; s.loopBlendOrientation = true; s.loopBlendPositionXZ = true; }) : c;

            static AnimationClip Copy(Dictionary<AnimationClip, AnimationClip> into, AnimationClip c, System.Action<AnimationClipSettings> bake)
            {
                if (into.TryGetValue(c, out var g) && g != null) return g;
                var s = AnimationUtility.GetAnimationClipSettings(c);
                g = Object.Instantiate(c);
                g.name = c.name;
                g.hideFlags = HideFlags.HideAndDontSave;
                bake(s);
                AnimationUtility.SetAnimationClipSettings(g, s);
                return into[c] = g;
            }

            public void Dispose()
            {
                foreach (var g in made.Values) if (g != null) Object.DestroyImmediate(g);
                foreach (var g in authored.Values) if (g != null) Object.DestroyImmediate(g);
                made.Clear(); authored.Clear();
            }
        }
    }
}
