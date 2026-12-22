using System;
using UnityEngine;

namespace VfxForge
{
    /// when 조건 하나: 사건 숫자 field를 op(>= <= > < ==)로 value와 비교.
    [Serializable]
    public struct VfxCond
    {
        public string field, op;
        public float value;
    }

    /// 묶음 규칙 하나. clip이 비면 모든 동작의 kind 사건에, 있으면 그 동작의 kind#index 사건에만.
    [Serializable]
    public class VfxMotionRule
    {
        public string kind, clip, sound, recipe;
        /// 멈춤 키 역할: light|heavy|finisher(없으면 null = light). 검사 기준·소리·박자 재기가 쓴다.
        public string role;
        public int index = -1;
        public VfxCond[] when = new VfxCond[0];
        public GameObject prefab;
        public float size = 1f, stop;
        /// 흔들림 [세기, 초]. 0이면 없음.
        public Vector2 shake;
    }

    /// 묶음을 모습 하나로 구운 것. 게임 부품(VfxMotionBinder)과 시퀀서가 읽는다.
    public class VfxMotionSet : ScriptableObject
    {
        public string set, look, style;
        /// 동작 덮어쓰기 규칙이 앞, 같은 kind 안에서는 적힌 순서.
        public VfxMotionRule[] rules = new VfxMotionRule[0];

        /// 그 동작의 kind#index 규칙 중 when이 맞는 첫 규칙, 없으면 kind 규칙 중 when이 맞는 첫 규칙, 없으면 null.
        public VfxMotionRule Pick(string clip, VfxMotionEvent e) => Pick(clip, null, e);

        /// clip: 기록 이름(동작이 하나뿐인 FBX는 파일 이름), clipName: AnimationClip 이름. 덮어쓰기는 둘 중 하나와 맞으면 먹는다.
        public VfxMotionRule Pick(string clip, string clipName, VfxMotionEvent e)
        {
            foreach (var r in rules)
                if (!string.IsNullOrEmpty(r.clip) && (r.clip == clip || (!string.IsNullOrEmpty(clipName) && r.clip == clipName))
                    && r.kind == e.kind && r.index == e.index && Test(r.when, e)) return r;
            foreach (var r in rules)
                if (string.IsNullOrEmpty(r.clip) && r.kind == e.kind && Test(r.when, e)) return r;
            return null;
        }

        /// 모두 맞아야 참. 모르는 필드(NaN)는 거짓.
        public static bool Test(VfxCond[] when, VfxMotionEvent e)
        {
            if (when == null) return true;
            foreach (var c in when)
            {
                float v = e.Field(c.field);
                if (float.IsNaN(v)) return false;
                bool ok;
                switch (c.op)
                {
                    case ">=": ok = v >= c.value; break;
                    case "<=": ok = v <= c.value; break;
                    case ">": ok = v > c.value; break;
                    case "<": ok = v < c.value; break;
                    case "==": ok = Mathf.Abs(v - c.value) < 1e-4f; break;
                    default: ok = false; break;
                }
                if (!ok) return false;
            }
            return true;
        }
    }
}
