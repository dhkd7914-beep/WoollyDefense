using System;
using UnityEngine;

namespace VfxForge
{
    /// 동작 하나에서 찾은 사건. 자리·회전은 몸 뿌리(Animator Transform) 공간.
    /// 베기(swing)의 회전은 약속 좌표(면 XZ, 법선 +Y, 가운데 +Z, 칼은 -X → +X, 바깥 반지름 1) → 몸 뿌리.
    [Serializable]
    public class VfxMotionEvent
    {
        public string kind;
        /// 같은 종류 안 시간 순번(0부터). blade: 칼 순번(발 사건이면 발 순번).
        public int index, blade;
        /// time = 띄우는 때(베기·찌르기는 start, 디딤은 디딘 때, hit은 가장 빠른 때). 초, 동작 시간.
        public float time, start, end;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        /// radius·inner: 바깥·안 반지름(m). angle: 휩쓴 각(도). speed: m/s(회전은 도/초). strength: speed / 그 동작 칼끝 최고 속력.
        public float radius, inner, angle, speed, strength;
        public Vector3 direction;
        /// 회수 동작으로 보임(공격 뒤 칼을 거둠: 칼끝이 가슴 쪽으로 크게 당겨지거나 동작 끝 자세로 돌아감). 정보일 뿐 hit은 그대로 있다.
        /// 묶음 규칙에서 `when: "recovery < 1"`로 거를 수 있다.
        public bool recovery;
        /// 베기 표본(약속 좌표). times는 start 기준 초.
        public Vector3[] hilts = new Vector3[0], tips = new Vector3[0];
        public float[] times = new float[0];

        public float Length => end - start;

        /// 묶음 규칙의 when이 읽는 값. 모르는 이름이면 NaN.
        public float Field(string name)
        {
            switch (name)
            {
                case "speed": return speed;
                case "angle": return angle;
                case "radius": return radius;
                case "strength": return strength;
                case "length": return Length;
                case "recovery": return recovery ? 1f : 0f;
                default: return float.NaN;
            }
        }

        public static readonly string[] Kinds = { "swing", "thrust", "hit", "plant", "dash", "spin", "land", "charge", "clash", "cast", "release" };
    }
}
