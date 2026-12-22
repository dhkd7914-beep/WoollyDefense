using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 경고 한 줄: 어디(path), 무엇(message), 어떻게 고치나(hint). check는 규칙 이름.
    public struct Hinted
    {
        public string check, path, message, hint;
        public override string ToString() => $"{path}: {message} → {hint}";
    }

    /// 겹 역할(role)을 보고 거는 경고. 기준은 모두 [추정] 출발값(kb/rules.md 출처).
    /// peak: 섬광·심은 일찍 정점(조립표 길이의 25% 안, 겹 수명의 25% 안). white: 순백은 섬광 겹만.
    /// brightest: 가장 밝은 겹이 가장 짧다. additive: 더하기 겹이 동시에 넷 이상이면 하얗게 탄다.
    /// linear: 힘이 하나도 없는 조각은 기계적으로 난다. jitter: 짧은 조각이 모두 같으면 복제처럼 보인다. roles: 역할을 적으라.
    public static class RoleRules
    {
        public const float PeakShare = 0.25f, WhiteMin = 0.9f, ShortLife = 0.15f;
        public const int AdditiveMax = 3;
        static readonly string[] Early = { "flash", "core" };
        static readonly string[] Lit = { "flash", "core", "body", "secondary" };

        public static List<Hinted> Check(RecipeDoc doc, Profile p)
        {
            var w = new List<Hinted>();
            var reg = KindRegistry.Load();
            var L = doc.layers;
            if (L.Count == 0) return w;
            float total = L.Max(l => End(l, reg));

            // peak
            for (int i = 0; i < L.Count; i++)
            {
                var l = L[i];
                if (!Early.Contains(l.role)) continue;
                float peakAt = l.time.start + PeakOffset(l, reg);
                if (total > 1e-4f && peakAt > PeakShare * total + 1e-4f)
                    w.Add(H("peak", $"layers[{i}].time.start", $"'{l.name}'({l.role}) 정점이 {peakAt:0.###}초 — 전체 {total:0.###}초의 {PeakShare:P0} 뒤다",
                        $"start를 {PeakShare * total:0.###}초 안으로 당기거나, 앞에 오는 겹을 줄인다(타격은 앞에 몰고 꼬리로 끈다)"));
                float T = Shape(l);
                if (T > 1e-4f && l.time.appear / T > PeakShare + 1e-4f)
                    w.Add(H("peak", $"layers[{i}].time.appear", $"'{l.name}'({l.role}) 나타나기가 수명의 {l.time.appear / T:P0}다",
                        $"appear를 {PeakShare * T:0.###}초 아래로(또는 fade를 늘려) 빨리 터지고 천천히 사라지게 한다"));
            }

            // white
            for (int i = 0; i < L.Count; i++)
            {
                var l = L[i];
                // 왜곡(distort) 재질은 흰색이어야 색 테두리가 없다
                if (l.role == "flash" || l.kind == "light" || l.material == "distort" || l.color == null || l.color.Type == JTokenType.Null) continue;
                var cs = ProRules.Colors(l.color, p);
                if (cs.Count == 0 || Num(l, "intensity", reg) < 1f) continue;
                if (cs.Any(c => Mathf.Min(c.r, Mathf.Min(c.g, c.b)) >= WhiteMin))
                    w.Add(H("white", $"layers[{i}].color", $"'{l.name}'({l.role ?? "역할 없음"})에 순백이 있다",
                        "순백은 섬광(flash) 겹에만 둔다. 몸통·꼬리는 모습 색(hot·body 등)이나 채도 있는 색으로"));
            }

            // brightest
            var lit = Enumerable.Range(0, L.Count).Where(i => Lit.Contains(L[i].role) && L[i].kind != "light") // 광원 세기는 겹 밝기와 잣대가 다르다

                .Select(i => (i, b: Brightness(L[i], p, reg), life: End(L[i], reg) - L[i].time.start)).ToList();
            if (lit.Count >= 2)
            {
                float bMax = lit.Max(x => x.b), bMin = lit.Min(x => x.b), lifeMin = lit.Min(x => x.life);
                var top = lit.Where(x => x.b >= bMax - 1e-3f).ToList();
                if (bMax > bMin + 1e-3f && top.All(x => x.life > lifeMin + 0.01f))
                {
                    var t = top[0]; var s = lit.First(x => x.life <= lifeMin + 1e-4f);
                    w.Add(H("brightest", $"layers[{t.i}]", $"가장 밝은 '{L[t.i].name}'(밝기 {t.b:0.##})이 {t.life:0.###}초로 '{L[s.i].name}'({s.life:0.###}초)보다 오래 산다",
                        $"'{L[t.i].name}'을 가장 짧게(fade를 줄임) 하거나 밝기를 '{L[s.i].name}'에 넘긴다"));
                }
            }

            // additive
            var adds = Enumerable.Range(0, L.Count).Where(i => MaterialFactory.IsAdditive(L[i].material ?? MaterialFactory.DefaultPreset(L[i].kind, L[i].@params), p)).ToList();
            if (adds.Count > AdditiveMax)
            {
                int worst = 0; float worstAt = 0f;
                for (float t = 0f; t <= total + 1e-4f; t += 1f / 60f)
                {
                    int n = adds.Count(i => L[i].time.start <= t + 1e-5f && t < End(L[i], reg) - 1e-5f);
                    if (n > worst) { worst = n; worstAt = t; }
                }
                if (worst > AdditiveMax)
                    w.Add(H("additive", "layers", $"더하기 겹 {worst}장이 {worstAt:0.###}초에 함께 산다(더하기는 {AdditiveMax}장까지)",
                        "한 장을 alpha로 바꾸거나 어두운 밑겹(under)으로 받치거나 시각을 엇갈린다 — 더하기만 겹치면 하얗게 탄다"));
            }

            for (int i = 0; i < L.Count; i++)
            {
                var l = L[i];
                if (l.kind != "burst") continue;
                bool keys = l.@params?["speedKeys"] != null;
                // linear
                if (Num(l, "drag", reg) == 0f && Num(l, "gravity", reg) == 0f && Num(l, "turbulence", reg) == 0f && !keys)
                    w.Add(H("linear", $"layers[{i}].params", $"'{l.name}' 조각에 끌림·중력·소용돌이·속력 곡선이 하나도 없다(등속 직선)",
                        "drag(멎음)나 speedKeys(겨눴다 튀기)를 넣는다 — 같은 속도로 곧게 나는 조각은 기계처럼 보인다"));
                // jitter
                if (Num(l, "life", reg) <= ShortLife + 1e-5f && Num(l, "sizeJitter", reg) == 0f && !Flag(l, "randomRot"))
                    w.Add(H("jitter", $"layers[{i}].params", $"'{l.name}'은 {Num(l, "life", reg):0.###}초 짧은 조각인데 크기 흔들림·무작위 돌림이 없다",
                        "sizeJitter 0.3이나 randomRot true — 같은 조각이 줄지어 나오면 복제처럼 보인다"));
            }

            int none = L.Count(l => l.role == null);
            if (none * 2 >= L.Count && none > 0)
                w.Add(H("roles", "layers", $"겹 {L.Count}장 중 {none}장에 역할(role)이 없다",
                    $"겹마다 role을 적는다({string.Join(", ", RecipeLoader.Roles)}) — 역할을 알아야 이 검사가 정확해진다"));
            return w;
        }

        static Hinted H(string check, string path, string message, string hint) => new Hinted { check = check, path = path, message = message, hint = hint };

        /// 겹 한 번의 알파 모양 길이(나타나기~사라지기).
        static float Shape(LayerSpec l) => l.time.appear + l.time.peak + (l.time.sustainFlight ? 0f : l.time.sustain) + l.time.fade;

        /// 겹이 끝나는 조립표 시각. burst는 마지막 조각이 나온 뒤 수명까지.
        static float End(LayerSpec l, KindRegistry reg) =>
            l.kind == "burst" ? l.time.start + Num(l, "over", reg) + Num(l, "life", reg) : l.time.start + Shape(l);

        /// start 뒤 정점까지. burst는 조각 수명 안 비율.
        static float PeakOffset(LayerSpec l, KindRegistry reg)
        {
            if (l.kind != "burst") return l.time.appear;
            float T = Shape(l);
            return T > 1e-4f ? l.time.appear / T * Num(l, "life", reg) : 0f;
        }

        static float Brightness(LayerSpec l, Profile p, KindRegistry reg)
        {
            var cs = ProRules.Colors(l.color, p);
            float c = cs.Count == 0 ? 1f : cs.Max(x => Mathf.Max(x.r, Mathf.Max(x.g, x.b)));
            return Num(l, "intensity", reg) * c;
        }

        /// params 값, 없으면 종류의 기본값, 그것도 없으면 0(intensity는 1).
        static float Num(LayerSpec l, string key, KindRegistry reg)
        {
            var t = l.@params?[key];
            if (t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer)) return (float)t;
            if (reg.TryGet(l.kind, out var k))
            {
                var d = k.Params.FirstOrDefault(x => x.name == key);
                if (d?.def is float f) return f;
                if (d?.def is int n) return n;
            }
            return key == "intensity" ? 1f : 0f;
        }

        static bool Flag(LayerSpec l, string key) => l.@params?[key] != null && l.@params[key].Type == JTokenType.Boolean && (bool)l.@params[key];
    }
}
