using System.Collections.Generic;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 동작이 바닥에 눕는 때. 맞고 쓰러지는 동작도 손에 쥔 칼이 크게 흔들려 사건 찾기가 "내려베기"로 적는다
    /// (시험 08: 실행자가 Fatal_Hit_1을 마무리 공격으로 썼고 사용자가 "사망모션쓴거같고"라 했다, 12-13). 자세는 그런 헷갈림이 없다.
    public static class MotionPose
    {
        /// 골반과 가슴이 모두 이 높이(m, 사람 크기 1 기준) 아래면 누운 것. 앉기·무릎 꿇기는 가슴이 더 높다.
        public const float LieHeight = 0.45f;
        /// 이보다 짧게 낮아지는 것(구르기)은 세지 않는다(초).
        public const float LieTime = 0.4f;
        const float Hz = 20f;

        static readonly Dictionary<(string, EntityId, long), Vector2?> cache = new Dictionary<(string, EntityId, long), Vector2?>();

        /// 가장 길게 누워 있는 동안(동작 초) 또는 null. 사람 몸이 아니면 null.
        public static Vector2? Lie(RigSpec r, AnimationClip clip)
        {
            var path = UnityEditor.AssetDatabase.GetAssetPath(clip);
            long h = string.IsNullOrEmpty(path) ? 0 : UnityEditor.AssetDatabase.GetAssetDependencyHash(path).GetHashCode();
            var key = (r.hash ?? r.name, clip.GetEntityId(), h);
            if (cache.TryGetValue(key, out var got)) return got;
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                using (var inst = RigInstance.Create(r, scene, null))
                    return cache[key] = inst.IsHuman ? Longest(MotionSampler.Sample(inst, clip, Hz), inst.Animator.humanScale) : null;
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        public static Vector2? Longest(MotionSamples s, float scale)
        {
            if (s.chest == null || s.chest.Length != s.count) return null;
            float lim = LieHeight * Mathf.Max(0.01f, scale); Vector2? best = null;
            for (int i = 0; i < s.count; i++)
            {
                if (s.hips[i].y > lim || s.chest[i].y > lim) continue;
                int j = i;
                while (j + 1 < s.count && s.hips[j + 1].y <= lim && s.chest[j + 1].y <= lim) j++;
                float a = i * s.dt, b = j * s.dt;
                if (b - a >= LieTime - 1e-4f && (best == null || b - a > best.Value.y - best.Value.x)) best = new Vector2(a, b);
                i = j;
            }
            return best;
        }
    }
}
