using UnityEngine;

namespace VfxForge
{
    /// 동작 사건 자리에 이펙트를 띄운다. 자리·회전은 몸 뿌리 기준 기록을 그 순간 몸 뿌리로 되돌린 것.
    public static class VfxMotionLaunch
    {
        /// instance: 구운 프리팹을 만든 것(VfxForgePlayer). size: 베기면 바깥 반지름에 곱하고, 그 밖에는 그대로 크기.
        /// late: 사건 시각을 이미 지난 만큼(동작 초). 그만큼 앞당겨 칼끝과 휩쓸기 앞머리가 맞게 한다.
        public static VfxForgePlayer Launch(VfxForgePlayer instance, VfxMotionEvent e, Transform bodyRoot, float size = 1f, float late = 0f)
        {
            var (pos, rot) = Pose(e, bodyRoot);
            bool swing = e.kind == "swing";
            if (swing) Retime(instance, e);
            instance.LaunchAt(pos, rot, swing ? e.radius * size : size, VfxFlight.None);
            if (swing) instance.Follow(bodyRoot, e.position, e.rotation, e.end - e.start);
            if (late > 0f) instance.CatchUp(late);
            return instance;
        }

        /// 디딤·착지: 땅 높이에서 위를 향하고 몸 앞을 본다. 돌진: 진행 방향. 회전: 엉덩이 높이에서 위를 향한다. 그 밖: 기록 그대로.
        public static (Vector3 pos, Quaternion rot) Pose(VfxMotionEvent e, Transform root)
        {
            var fwd = Vector3.ProjectOnPlane(root.forward, Vector3.up);
            var face = Quaternion.LookRotation(fwd.sqrMagnitude > 1e-8f ? fwd : Vector3.forward, Vector3.up);
            switch (e.kind)
            {
                case "plant":
                case "land":
                    return (root.TransformPoint(new Vector3(e.position.x, 0f, e.position.z)), face);
                case "dash":
                    var d = root.TransformDirection(e.direction);
                    d.y = 0f;
                    return (root.TransformPoint(new Vector3(e.position.x, 0f, e.position.z)), d.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(d, Vector3.up) : face);
                case "spin":
                    return (root.TransformPoint(e.position), face);
                default:
                    return (root.TransformPoint(e.position), root.rotation * e.rotation);
            }
        }

        /// 호 겹마다 휩쓸기 = 베기 길이(appear+peak가 짧으면 peak를 늘림). 늘 구운 시간표에서 다시 잰다(풀 재사용). swing 띠 겹은 메시를, 띠 가루 겹은 모양 메시를 이 베기의 띠로.
        static void Retime(VfxForgePlayer instance, VfxMotionEvent e)
        {
            var info = instance.GetComponent<VfxForgeInfo>();
            if (info == null) return;
            float len = Mathf.Max(0.001f, e.end - e.start);
            foreach (var l in info.layers)
            {
                if (!l.arc && !l.swingShape) continue;
                var g = instance.Group(l.anchor);
                var tr = g != null ? g.Find(l.name) : null;
                var ps = tr != null ? tr.GetComponent<ParticleSystem>() : null;
                if (ps == null) continue;
                if (l.swingShape)
                {
                    // 띠에서 떨어지는 가루: 모양 메시만 이 베기의 띠로(시간표는 그대로)
                    if (e.tips != null && e.tips.Length >= 2) { var sh = ps.shape; sh.mesh = SwingBand.Get(e, l.band.x, l.band.y, 0f, 0f); }
                    continue;
                }
                if (!l.retimed) { l.baked = l.timing; l.retimed = true; }
                var t = l.baked;
                t.sweep = len;
                if (t.appear + t.peak < len) t.peak = len - t.appear;
                l.timing = t;
                Envelope.Apply(ps, t, 0f, l.alpha);
                if (l.swingMesh && e.tips != null && e.tips.Length >= 2)
                    ps.GetComponent<ParticleSystemRenderer>().mesh = SwingBand.Get(e, l.band.x, l.band.y, l.taper, l.cup);
            }
        }
    }
}
