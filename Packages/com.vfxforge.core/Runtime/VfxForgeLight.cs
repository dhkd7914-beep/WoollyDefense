using UnityEngine;

namespace VfxForge
{
    /// light 겹의 점광원. 밝기·색은 재생기(VfxForgePlayer)가 겹의 때에 맞춰 넣는다. 혼자서는 꺼져 있다.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Light))]
    public class VfxForgeLight : MonoBehaviour
    {
        /// 가장 밝을 때의 세기와 닿는 거리(m, 이펙트 크기 1일 때).
        public float intensity = 1f, range = 3f;
        /// 일렁임 폭(0~1)과 빠르기(초당). 불·번개.
        public float flicker, flickerSpeed = 12f;
        public float seed;
        /// 수명 동안의 색과 알파(알파는 세기에 곱한다).
        public Gradient color = new Gradient();

        Light lamp;
        Light Lamp => lamp != null ? lamp : lamp = GetComponent<Light>();

        public bool Lit => Lamp.enabled;

        /// age: 겹이 시작한 뒤 초(시작 지연 전이면 음수).
        public void Set(LayerTiming t, float flightSeconds, float age)
        {
            float a = Envelope.Alpha(t, flightSeconds, age);
            var c = color.Evaluate(Mathf.Clamp01(age / Mathf.Max(0.001f, t.Life(flightSeconds))));
            float k = intensity * a * c.a;
            if (flicker > 0f) k *= 1f - flicker * Mathf.PerlinNoise(seed, Mathf.Max(0f, age) * flickerSpeed);
            if (k <= 1e-4f) { Off(); return; }
            Lamp.color = new Color(c.r, c.g, c.b, 1f);
            Lamp.intensity = k;
            Lamp.range = range * Mathf.Max(1e-4f, Mathf.Abs(transform.lossyScale.x));
            Lamp.enabled = true;
        }

        public void Off() => Lamp.enabled = false;
    }
}
