using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 몸 표본 한 장(사람형·보이는 배우, 장면 시간이 흐른 장마다). 뜬 몸·발 미끄럼 검사(Shot.BodyChecks)가 쓴다.
    /// low: 엉덩이·가슴·머리·양손·양발 뼈 높이의 최솟값(배우 바닥 기준, m). aired: 그 장에 moves up으로 떠 있다.
    /// clip·loop·speed: 그 장의 동작 구간. root: 배우 자리(월드). lfoot·rfoot: 발 뼈(월드).
    /// yaw: 몸(골반, 두 넓적다리)이 보는 방향(도). rigYaw: 배우 자리 방향(도, 대본 face가 돌린다).
    public class SeqBodySample
    {
        public string actor, clip;
        public float scene, wall, low, speed = 1f, yaw, rigYaw;
        public bool loop, aired, struck, forced;
        public Vector3 root, lfoot, rfoot;
    }

    /// 때리는 순간 하나(키의 by): 그때 배우가 하던 동작(별칭 clip, 원본 이름 name)과 그 동작이 바닥에 눕는 때(없으면 null).
    public class SeqStrike
    {
        public string actor, clip, name;
        public float scene;
        public Vector2? lie;
    }

    /// 묶음 이펙트를 띄운 베기 하나: 칼선이 가장 가까운 다른 배우의 몸통에 닿은 거리(m, 상대가 없으면 −1). 적이 여럿이면 target이 아닌 적을 베기도 한다.
    public class SeqSwing
    {
        public string actor, clip;
        public float scene, wall, gap = -1f;
    }
}
