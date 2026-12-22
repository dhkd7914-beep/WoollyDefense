using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 전문가 기준 검사. 레시피(모습을 입힌 뒤)를 사건 종류·모습 style과 함께 보고 어긴 곳을 이유와 함께 낸다.
    /// 공통: 검기는 호 세 겹 이상, 나타나기 0.1초 안·흩어지기는 나타나기의 3배 이상, 베기에 호 겹·휩쓸기.
    /// 빛: 밝기 1을 넘는 겹은 덮는 넓이가 가장 작은 겹들뿐. 먹: 짙기가 가장 큰 겹은 덮는 넓이가 가장 작은 겹들뿐.
    public static class ProRules
    {
        public const float AppearMax = 0.1f, FadeOverAppear = 3f;
        /// 넓이 비교에 넣는 면 종류(불똥·꼬리처럼 가늘거나 흩어진 종류는 빼고 본다).
        static readonly string[] Surface = { "arc", "ring", "flash", "decal", "decal-strip" };

        public static List<string> Check(RecipeDoc doc, string eventKind, string style, Profile p = null)
        {
            var w = new List<string>();
            string R = doc.name ?? "recipe";
            var arcs = doc.layers.Where(l => l.kind == "arc").ToList();
            bool slash = eventKind == "swing";
            if (slash)
            {
                if (arcs.Count == 0) w.Add($"{R}: 베기 레시피에 호 겹이 없다. 검기는 칼 궤적을 따르는 호(arc, mesh \"swing\")로 만든다");
                else if (arcs.Count < 3) w.Add($"{R}: 검기 호가 {arcs.Count}겹이다. 세 겹 이상(몸통·심·테두리 또는 열기)이어야 깊이가 산다");
                foreach (var l in arcs)
                    if (l.@params?["sweep"] != null && l.@params["sweep"].Type == JTokenType.Boolean && !(bool)l.@params["sweep"])
                        w.Add($"{R}.{l.name}: 휩쓸기(sweep)가 꺼져 있다. 베기 호는 칼을 따라 펼쳐져야 한다");
            }
            if (eventKind != "charge")
                foreach (var l in doc.layers)
                {
                    var t = l.time;
                    if (t.appear > AppearMax + 1e-5f)
                        w.Add($"{R}.{l.name}: 나타나기 {t.appear:0.###}초 — {AppearMax}초 안이어야 타격이 날카롭다");
                    if (t.appear > 0f && t.fade < FadeOverAppear * t.appear - 1e-5f)
                        w.Add($"{R}.{l.name}: 흩어지기 {t.fade:0.###}초가 나타나기({t.appear:0.###}초)의 3배보다 짧다. 빨리 나타나 천천히 사라져야 잔상이 남는다");
                }

            var surf = doc.layers.Where(l => Surface.Contains(l.kind)).Select(l => (l, area: Footprint(l))).ToList();
            if (style == "light")
            {
                foreach (var (l, area) in surf)
                {
                    float b = Brightness(l, p);
                    if (b <= 1f + 1e-4f) continue;
                    var smaller = surf.Where(o => o.l != l && Brightness(o.l, p) <= 1f + 1e-4f && o.area < area - 1e-6f).Select(o => o.l.name).ToList();
                    if (smaller.Count > 0)
                        w.Add($"{R}.{l.name}: 밝기 {b:0.##}인데 덮는 넓이({area:0.###})가 밝지 않은 겹({string.Join(", ", smaller)})보다 크다. 밝기는 가장 작은 심에만 둬야 화면이 날아가지 않는다");
                }
            }
            else if (style == "ink")
            {
                var dark = surf.Select(x => (x.l, x.area, d: Darkness(x.l, p))).Where(x => !float.IsNaN(x.d)).ToList();
                if (dark.Count > 1)
                {
                    float max = dark.Max(x => x.d);
                    foreach (var x in dark.Where(x => x.d >= max - 1e-3f))
                    {
                        var smaller = dark.Where(o => o.d < max - 1e-3f && o.area < x.area - 1e-6f).Select(o => o.l.name).ToList();
                        if (smaller.Count > 0)
                            w.Add($"{R}.{x.l.name}: 가장 짙은 겹(짙기 {x.d:0.##})인데 덮는 넓이({x.area:0.###})가 덜 짙은 겹({string.Join(", ", smaller)})보다 크다. 가장 짙은 값은 심에만 둬야 뭉개지지 않는다");
                    }
                }
            }
            // 권장 가이드(의도한 연출이면 무시): 파편/불티 크기 편차 & 화면 집중선 길이 & 고주파 회오리 눈 피로
            int shapeCount = 0;
            foreach (var l in doc.layers)
            {
                // shatter는 보로노이 조각이라 크기가 저절로 다르고 count·sizeJitter가 없다. 빠진 값은 BurstKind 기본(count 12, sizeJitter 0.3)
                if (l.kind == "burst" && F(l.@params, "count", 12f) >= 8f && F(l.@params, "sizeJitter", 0.3f) < 0.2f)
                    w.Add($"{R}.{l.name}: 파편/불티 크기가 균일하다(sizeJitter < 0.2). 0.4 이상으로 크기를 흩뜨리면 난잡함이 준다(의도한 것이면 무시)");
                if (l.kind == "screen" && l.time.appear + l.time.peak + l.time.sustain + l.time.fade > 0.12f)
                    w.Add($"{R}.{l.name}: 화면 겹(집중선 등) 길이가 0.12초를 넘는다. 정점 1~3프레임(0.1초 안쪽)만 쓰는 편이 산만하지 않다(의도한 것이면 무시)");
                if (l.kind == "shape")
                {
                    shapeCount++;
                    float twist = Mathf.Abs(F(l.@params, "twist", 0f));
                    float maxTile = Mathf.Max(MaxAbsVec2(l.@params, "tiling"), MaxAbsVec2(l.@params, "tiling2"));
                    float maxFlow = Mathf.Max(MaxAbsVec2(l.@params, "flow"), MaxAbsVec2(l.@params, "flow2"));
                    if (twist >= 1.5f && (maxTile >= 5f || maxFlow >= 1.5f))
                        w.Add($"{R}.{l.name}: 고주파 회오리(twist {twist:0.#}, tiling {maxTile:0.#}, flow {maxFlow:0.#})는 눈 피로·최면감을 줄 수 있다. 줄기/속도를 낮추는 편이 좋다(의도한 것이면 무시)");
                }
                string lname = (l.name ?? "").ToLowerInvariant();
                if ((l.kind == "shape" || l.kind == "flash" || l.kind == "decal")
                    && (lname.Contains("smoke") || lname.Contains("steam") || lname.Contains("mist") || lname.Contains("fog")))
                {
                    float flowMag = Mathf.Max(Mathf.Max(MaxAbsVec2(l.@params, "flow"), MaxAbsVec2(l.@params, "flow2")), Mathf.Abs(F(l.@params, "scroll", 0f)));
                    // 실제 크기 키: shape·flash sizeKeys, flash sizeFrom→sizeTo(기본 0.6→1.4로 커진다)
                    bool hasGrow = l.@params?["sizeKeys"] != null && l.@params["sizeKeys"].Type != JTokenType.Null
                        || l.kind == "flash" && Mathf.Abs(F(l.@params, "sizeTo", 1.4f) - F(l.@params, "sizeFrom", 0.6f)) > 0.05f;
                    if (flowMag < 0.05f && !hasGrow)
                        w.Add($"{R}.{l.name}: 정적 연기/수증기 겹에 UV 흐름(flow)이나 크기 팽창이 없으면 스티커처럼 붙어 보일 수 있다(권장: flow 또는 burst 팽창 사용)");
                }
                if (l.kind == "decal-strip" && F(l.@params, "intensity", 1f) > 1.5f)
                    w.Add($"{R}.{l.name}: decal-strip intensity({F(l.@params, "intensity", 1f):0.##})가 높다. 흰 스키드마크처럼 보이지 않게 R채널 평균 0.26~0.35 텍스처와 headTaper/tailTaper를 유지하라(권장)");
            }
            if (shapeCount >= 3)
                w.Add($"{R}: shape 겹이 {shapeCount}개 중첩돼 있다. 2개 이하로 줄이면 줄무늬 겹침과 화면 피로를 줄인다(의도한 것이면 무시)");
            return w;
        }

        /// 묶음의 규칙마다(사건 종류, 레시피) 모습을 입힌 레시피를 검사한다. 줄마다 "종류 레시피: 경고".
        public static List<string> CheckSet(SetSpec s, Look look, System.Func<string, JObject> readRecipe, Profile p)
        {
            var w = new List<string>();
            var seen = new HashSet<string>();
            foreach (var r in SetBaker.Rules(s))
            {
                if (!seen.Add(r.kind + "\n" + r.recipe)) continue;
                var raw = readRecipe(r.recipe);
                if (raw == null) { w.Add($"{r.kind} {r.recipe}: 레시피가 없다"); continue; }
                raw = (JObject)raw.DeepClone();
                raw["name"] = r.recipe;
                RecipeDoc doc;
                try { doc = RecipeLoader.FromJObject(LookApply.Apply(raw, look)); }
                catch (RecipeError e) { w.Add($"{r.kind} {r.recipe}: {e.Message}"); continue; }
                foreach (var x in Check(doc, r.kind, look.style, p)) w.Add($"{r.kind} {r.recipe}: {x}");
            }
            return w;
        }

        /// 화면을 덮는 넓이 추정(겹끼리 비교용): size² × 종류별 값.
        /// arc: (swing 띠 폭 또는 thickness) × angle/360, burst: count, ring: radiusTo × width, flash·decal: 1, trail: 0.5.
        public static float Footprint(LayerSpec l)
        {
            var pr = l.@params ?? new JObject();
            float s2 = l.size * l.size, k;
            switch (l.kind)
            {
                case "arc":
                    float width = (string)pr["mesh"] == "swing" && pr["band"] is JArray b && b.Count == 2 ? (float)b[1] - (float)b[0] : F(pr, "thickness", 0.15f);
                    k = width * F(pr, "angle", 160f) / 360f; break;
                case "burst": k = F(pr, "count", 12f); break;
                case "ring": k = F(pr, "radiusTo", 1f) * F(pr, "width", 0.15f); break;
                case "trail": k = 0.5f; break;
                default: k = 1f; break;
            }
            return s2 * k;
        }

        /// params.intensity × (색의 가장 큰 값, 1 아래면 1). 색을 모르면 intensity만.
        static float Brightness(LayerSpec l, Profile p)
        {
            float i = F(l.@params, "intensity", 1f);
            var c = MaxColor(l.color, p);
            return i * Mathf.Max(1f, c.HasValue ? Mathf.Max(c.Value.r, Mathf.Max(c.Value.g, c.Value.b)) : 1f);
        }

        /// 짙기 = (1 − 밝기) × 알파. 색을 모르면 NaN.
        static float Darkness(LayerSpec l, Profile p)
        {
            var c = DarkestColor(l.color, p);
            if (!c.HasValue) return float.NaN;
            float lum = Mathf.Clamp01(0.2126f * c.Value.r + 0.7152f * c.Value.g + 0.0722f * c.Value.b);
            return (1f - lum) * Mathf.Clamp01(c.Value.a);
        }

        static Color? MaxColor(JToken color, Profile p)
        {
            var cs = Colors(color, p);
            if (cs.Count == 0) return null;
            return cs.OrderByDescending(c => Mathf.Max(c.r, Mathf.Max(c.g, c.b))).First();
        }

        static Color? DarkestColor(JToken color, Profile p)
        {
            var cs = Colors(color, p);
            if (cs.Count == 0) return null;
            return cs.OrderByDescending(c => (1f - Mathf.Clamp01(0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b)) * Mathf.Clamp01(c.a)).First();
        }

        /// 겹 색에서 읽을 수 있는 색들(하나, 또는 그라디언트 keys). 색표 이름은 프로필이 있을 때만.
        internal static List<Color> Colors(JToken color, Profile p)
        {
            var list = new List<Color>();
            if (color == null || color.Type == JTokenType.Null) { list.Add(Color.white); return list; }
            if (color is JObject g)
            {
                var alphas = g["alpha"] is JArray aa ? aa.OfType<JArray>().Select(k => (float)k[1]).ToList() : new List<float>();
                float a = alphas.Count > 0 ? alphas.Max() : 1f;
                if (g["keys"] is JArray ka)
                    foreach (var k in ka.OfType<JArray>())
                        if (k.Count == 2 && One(k[1], p) is Color c) { c.a = Mathf.Min(c.a, a); list.Add(c); }
                return list;
            }
            if (One(color, p) is Color one) list.Add(one);
            return list;
        }

        static Color? One(JToken t, Profile p)
        {
            if (t.Type == JTokenType.String) return p != null && p.palette.TryGetValue((string)t, out var c) ? c : (Color?)null;
            if (t is JArray a && (a.Count == 3 || a.Count == 4))
                return new Color((float)a[0], (float)a[1], (float)a[2], a.Count == 4 ? (float)a[3] : 1f);
            return null;
        }

        static float F(JObject pr, string key, float def) =>
            pr?[key] != null && (pr[key].Type == JTokenType.Float || pr[key].Type == JTokenType.Integer) ? (float)pr[key] : def;

        static float MaxAbsVec2(JObject pr, string key)
        {
            if (pr?[key] is JArray a && a.Count == 2)
                return Mathf.Max(Mathf.Abs(FVec(a[0])), Mathf.Abs(FVec(a[1])));
            return 0f;
        }

        static float FVec(JToken t) =>
            t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) ? (float)t : 0f;
    }
}
