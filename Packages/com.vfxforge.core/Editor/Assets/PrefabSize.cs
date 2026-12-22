using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 산 프리팹의 원래 크기(대본 size 1일 때) 재기(`vfx prefab-size`).
    /// 시험 02(12-10): 원래 지름 14~21 m인 빛 마법진을 0.85배로 띄워 카메라 앞이 덮였고, 실행자는 프리팹이 나쁘다고 보고 꾸러미를 버렸다.
    /// 대본이 띄울 때처럼 입자계 비례를 계층(Hierarchy)으로 두고, 몇 때에 걸쳐 돌려 본 렌더러 경계를 합친다.
    public static class PrefabSize
    {
        /// 돌려 볼 때(초). 늦게 커지는 겹(번짐·기둥)도 잡도록 2초까지.
        static readonly float[] Times = { 0.2f, 0.5f, 1f, 2f };
        const int MaxParts = 6;

        public class Part { public string name; public float width, height; }

        public class Result
        {
            public string prefab;
            /// 가로(x·z 중 큰 쪽)·높이, m. 원점(띄우는 자리) 기준 경계가 아니라 경계 상자 자체의 크기.
            public float width, height;
            /// want를 주었을 때 그 가로가 되는 대본 size.
            public float? size;
            /// 큰 겹부터(가로 순) 몇 개. 한 겹만 유난히 크면 그 겹이 화면을 덮는다.
            public List<Part> parts = new List<Part>();
            /// 한 번 내는 길이(초): 입자계마다 지연 + 내기 + 최대 수명 중 가장 긴 것. 입자계가 없으면 0.
            public float duration;
            /// 도는(loop) 입자계가 있다: 대본에서 life로 끊어야 한다.
            public bool looping;
            /// VFX Graph가 들었다(tint·alpha가 먹지 않는다).
            public bool vfxGraph;
            /// 입자계 시작 색 × 재질 색 중 짙은 것부터 셋까지("#RRGGBB"). 텍스처 색은 셈하지 않는다.
            public List<string> colors = new List<string>();
            public string error;
        }

        public static Result Of(string path, float want = 0f)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) return new Result { prefab = path, error = $"'{path}' 프리팹이 없다(catalog.py take로 꺼내고 vfx assets-fix로 손본다)" };
            var r = Of(prefab, want);
            r.prefab = path;
            return r;
        }

        static readonly string[] TintProps = { "_TintColor", "_BaseColor", "_Color", "_MainColor" };

        static void Info(GameObject go, ParticleSystem[] systems, Result r)
        {
            r.vfxGraph = go.GetComponentsInChildren<UnityEngine.VFX.VisualEffect>(true).Length > 0;
            var cols = new List<Color>();
            foreach (var ps in systems)
            {
                var m = ps.main;
                r.looping |= m.loop;
                r.duration = Mathf.Max(r.duration, m.startDelay.constantMax + m.duration + m.startLifetime.constantMax);
                var sc = m.startColor;
                Color c = sc.mode == ParticleSystemGradientMode.Color ? sc.color
                    : sc.mode == ParticleSystemGradientMode.TwoColors ? sc.colorMax
                    : sc.mode == ParticleSystemGradientMode.TwoGradients ? sc.gradientMax.Evaluate(0f) : sc.gradient.Evaluate(0f);
                var mat = ps.GetComponent<ParticleSystemRenderer>()?.sharedMaterial;
                if (mat != null) foreach (var prop in TintProps) if (mat.HasProperty(prop)) { c *= mat.GetColor(prop); break; }
                cols.Add(c);
            }
            r.duration = Mathf.Round(r.duration * 100f) / 100f;
            r.colors = cols.OrderByDescending(c => { Color.RGBToHSV(c, out _, out var sat, out var v); return sat * v + v * 0.01f; })
                .Select(c => "#" + ColorUtility.ToHtmlStringRGB(c)).Distinct().Take(3).ToList();
        }

        public static Result Of(GameObject source, float want = 0f)
        {
            var r = new Result { prefab = source.name };
            var go = Object.Instantiate(source);
            go.name = source.name;   // 큰 겹 목록에 "(Clone)"이 붙지 않게
            go.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                go.transform.localScale = Vector3.one;   // 대본도 맨 위 크기를 size로 덮는다(VfxForgePlayer.Go)
                var systems = go.GetComponentsInChildren<ParticleSystem>(true);
                Info(go, systems, r);
                foreach (var ps in systems) { var m = ps.main; m.scalingMode = ParticleSystemScalingMode.Hierarchy; }
                var roots = systems.Where(ps => ps.transform == go.transform || ps.transform.parent.GetComponentInParent<ParticleSystem>(true) == null).ToList();
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                var each = new Dictionary<Renderer, Bounds>();
                Bounds? all = null;

                void Take()
                {
                    foreach (var rd in renderers)
                    {
                        if (!rd.enabled || !rd.gameObject.activeInHierarchy) continue;
                        var ps = rd as ParticleSystemRenderer != null ? rd.GetComponent<ParticleSystem>() : null;
                        if (ps != null && ps.particleCount == 0) continue;
                        var b = rd.bounds;
                        if (b.size == Vector3.zero) continue;
                        if (each.TryGetValue(rd, out var had)) { had.Encapsulate(b); each[rd] = had; } else each[rd] = b;
                        if (all is Bounds a) { a.Encapsulate(b); all = a; } else all = b;
                    }
                }

                if (roots.Count == 0) Take();
                else
                    foreach (var t in Times)
                    {
                        foreach (var ps in roots) ps.Simulate(t, true, true, true);
                        Take();
                    }

                if (all is Bounds total)
                {
                    r.width = Mathf.Max(total.size.x, total.size.z);
                    r.height = total.size.y;
                }
                r.parts = each.Select(kv => new Part { name = kv.Key.name, width = Mathf.Max(kv.Value.size.x, kv.Value.size.z), height = kv.Value.size.y })
                    .OrderByDescending(p => p.width).Take(MaxParts).ToList();
                if (want > 0f && r.width > 1e-4f) r.size = Mathf.Round(want / r.width * 100f) / 100f;
                if (all == null) r.error = "보이는 렌더러가 없다(입자가 2초 안에 안 나오거나 렌더러가 꺼져 있다)";
            }
            finally { Object.DestroyImmediate(go); }
            return r;
        }
    }
}
