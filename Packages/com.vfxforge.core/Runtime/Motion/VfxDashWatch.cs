using UnityEngine;

namespace VfxForge
{
    /// 몸 뿌리가 게임에서 빠르게 옮겨지는 것(제자리 동작을 게임이 옮김, 뿌리 움직임)을 본다. 수평 속력이 speed를 minTime 넘게 넘으면 한 번 알린다.
    /// 시퀀서의 옮기기 돌진과 같은 기준(4 m/s, 0.1초). 위아래(점프)와 한 장 순간이동은 돌진이 아니다.
    public sealed class VfxDashWatch
    {
        public float speed = 4f, minTime = 0.1f;

        bool has, running, fired;
        float lastTime, runStart;
        Vector3 lastPos, runFrom;

        public void Reset() { has = running = fired = false; }

        /// start·from: 돌진이 시작된 시각·자리(세계), velocity: 그때부터 지금까지 평균 수평 속도.
        public bool Step(float time, Vector3 pos, out float start, out Vector3 from, out Vector3 velocity)
        {
            start = 0f; from = velocity = Vector3.zero;
            if (!has || time <= lastTime) { has = true; lastTime = time; lastPos = pos; return false; }
            var d = pos - lastPos; d.y = 0f;
            bool fast = d.magnitude / (time - lastTime) > speed;
            if (fast && !running) { running = true; fired = false; runStart = lastTime; runFrom = lastPos; }
            else if (!fast) running = false;
            lastTime = time; lastPos = pos;
            if (!running || fired || time - runStart < minTime - 1e-5f) return false;
            fired = true;
            start = runStart; from = runFrom;
            velocity = pos - runFrom; velocity.y = 0f; velocity /= time - runStart;
            return true;
        }
    }
}
