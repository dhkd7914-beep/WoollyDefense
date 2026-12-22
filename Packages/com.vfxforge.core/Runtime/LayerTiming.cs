using System;

namespace VfxForge
{
    /// 겹의 때(초). 나이는 겹의 시작(start) 뒤로 센다.
    /// 알파: 0→1(appear) · 1(peak) · sustainLevel(sustain) · →0(fade).
    [Serializable]
    public struct LayerTiming
    {
        public float start, appear, peak, sustain, fade, sustainLevel;
        /// 휩쓸기(Custom1.y 0→1)에 걸리는 시간(초). 0이면 appear를 쓴다. 동작 베기에 맞춰 띄울 때 베기 길이가 들어간다.
        public float sweep;
        /// 유지가 나는 시간만큼 늘어난다(날아가는 것에 붙은 겹).
        public bool sustainFlight;

        public float Sustain(float flightSeconds) => sustainFlight ? flightSeconds : sustain;
        public float Life(float flightSeconds) => appear + peak + Sustain(flightSeconds) + fade;
    }
}
