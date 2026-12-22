using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace VfxForge.Editor
{
    /// 동작 하나를 몸에 입히는 Playable(시퀀서와 같다: 뿌리 움직임 끔, 발 IK 켬, 손으로 시간 지정).
    public sealed class Poser : IDisposable
    {
        PlayableGraph graph;
        AnimationClipPlayable cp;
        readonly AnimationClip clip;
        readonly Seq.ClipHeight.Cache heights = new Seq.ClipHeight.Cache(); // 대본 재생과 같은 높이로 사건을 찾는다

        public Poser(RigInstance r, AnimationClip clip)
        {
            this.clip = clip;
            graph = PlayableGraph.Create("VfxForgePose");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            cp = AnimationClipPlayable.Create(graph, heights.Grounded(clip));
            cp.SetApplyFootIK(true);
            cp.SetSpeed(0);
            AnimationPlayableOutput.Create(graph, "out", r.Animator).SetSourcePlayable(cp);
        }

        public void Set(float t)
        {
            cp.SetTime(Mathf.Clamp(t, 0f, clip.length));
            graph.Evaluate(0f);
        }

        public void Dispose() { if (graph.IsValid()) graph.Destroy(); heights.Dispose(); }
    }

    /// 동작을 고르게 틀어 칼날 선·발·엉덩이를 몸 뿌리 공간으로 모은다.
    public static class MotionSampler
    {
        public static MotionSamples Sample(RigInstance r, AnimationClip clip, float hz = 240f)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(clip.length * hz - 1e-3f) + 1);
            var s = new MotionSamples
            {
                dt = 1f / hz, count = n,
                hilt = new Vector3[r.Blades.Length][], tip = new Vector3[r.Blades.Length][],
                feet = new Vector3[r.Feet.Length][], hips = new Vector3[n], hipsYaw = new float[n],
            };
            // 손·가슴(시전 찾기): 사람 몸일 때만
            Transform[] hands = new Transform[0]; Transform chest = null;
            if (r.IsHuman)
            {
                var an = r.Animator;
                hands = new[] { an.GetBoneTransform(HumanBodyBones.LeftHand), an.GetBoneTransform(HumanBodyBones.RightHand) };
                if (hands.Any(x => x == null)) hands = new Transform[0];
                chest = an.GetBoneTransform(HumanBodyBones.UpperChest) ?? an.GetBoneTransform(HumanBodyBones.Chest) ?? an.GetBoneTransform(HumanBodyBones.Spine);
            }
            s.hands = new Vector3[hands.Length][];
            for (int h = 0; h < hands.Length; h++) s.hands[h] = new Vector3[n];
            s.chest = chest != null ? new Vector3[n] : new Vector3[0];
            for (int b = 0; b < r.Blades.Length; b++) { s.hilt[b] = new Vector3[n]; s.tip[b] = new Vector3[n]; }
            for (int f = 0; f < r.Feet.Length; f++) s.feet[f] = new Vector3[n];

            using (var poser = new Poser(r, clip))
            {
                Quaternion q0 = Quaternion.identity;
                for (int i = 0; i < n; i++)
                {
                    poser.Set(i / hz);
                    var root = r.Root;
                    for (int b = 0; b < r.Blades.Length; b++)
                    {
                        var (h, t) = r.BladeWorld(b);
                        s.hilt[b][i] = root.InverseTransformPoint(h);
                        s.tip[b][i] = root.InverseTransformPoint(t);
                    }
                    for (int f = 0; f < r.Feet.Length; f++) s.feet[f][i] = root.InverseTransformPoint(r.Feet[f].position);
                    s.hips[i] = root.InverseTransformPoint(r.Hips.position);
                    for (int h = 0; h < hands.Length; h++) s.hands[h][i] = root.InverseTransformPoint(hands[h].position);
                    if (chest != null) s.chest[i] = root.InverseTransformPoint(chest.position);
                    var q = Quaternion.Inverse(root.rotation) * r.Hips.rotation;
                    if (i == 0) q0 = q;
                    var d = q * Quaternion.Inverse(q0) * Vector3.forward;
                    s.hipsYaw[i] = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                }
            }
            return s;
        }
    }
}
