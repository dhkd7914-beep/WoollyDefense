namespace VfxForge
{
    /// Animator 한 층을 따라가며 이번 갱신에 사건을 볼 동작 시간 구간 (from, to]를 정한다. Animator 없이 시험할 수 있게 관측값만 받는다.
    /// 처음 보는 상태(중간부터 틀기·부품을 중간에 켬)와 시간이 뒤로 간 상태(같은 상태 다시 틀기)는 이번 갱신 몫만 본다.
    /// 넘어가는 중이면 지금·다음 상태를 따로 세고 무거운 쪽 하나만 돌려준다(가벼웠던 동안의 사건은 몰아 띄우지 않는다).
    public sealed class VfxStateFollow
    {
        public struct View
        {
            /// 상태 fullPathHash, 클립 식별(GetHashCode: 같은 클립이면 같다).
            public int state, clip;
            /// normalizedTime × 클립 길이(바퀴를 넘어도 계속 는다), 이번 갱신에 흐른 동작 초(deltaTime × 모든 속도).
            public float time, delta;
        }

        struct Slot { public bool on; public int state, clip; public float last; }

        Slot cur, nxt;

        public void Reset() { cur = default; nxt = default; }

        /// c: 지금 상태, n: 넘어가는 중이면 다음 상태, nextWeight: 다음 상태 무게(0~1). 볼 구간이 있으면 참.
        public bool Step(View c, View? n, float nextWeight, out float from, out float to, out bool fromNext)
        {
            if (n == null && nxt.on) { cur = nxt; nxt = default; }
            Advance(ref cur, c, out float cf, out float ct);
            float nf = 0f, nt = 0f;
            if (n != null) Advance(ref nxt, n.Value, out nf, out nt);
            else nxt = default;
            fromNext = n != null && nextWeight >= 0.5f;
            from = fromNext ? nf : cf;
            to = fromNext ? nt : ct;
            return to > from;
        }

        static void Advance(ref Slot s, View v, out float from, out float to)
        {
            bool same = s.on && s.state == v.state && s.clip == v.clip;
            if (same && v.time >= s.last - 1e-4f) from = s.last;
            else
            {
                from = v.time - v.delta;
                if (from <= 1e-3f) from = -1e-4f;
            }
            to = v.time;
            s = new Slot { on = true, state = v.state, clip = v.clip, last = v.time };
        }
    }
}
