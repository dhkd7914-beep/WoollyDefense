using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 스타일 요약(style.json). "그때 그 느낌으로"를 받으면 Claude가 이것을 읽고 고른다.
    public class StyleSummary
    {
        public string name, note, style, set, look;
        /// 사건 종류 → 겹 줄("arc arc-light size1 body sweep"), 덮는 넓이 큰 순.
        public Dictionary<string, List<string>> layers = new Dictionary<string, List<string>>();
        /// 사건 종류 → [나타나기, 머무름(peak+sustain), 흩어지기] 비율(합 1, 겹 평균).
        public Dictionary<string, float[]> timing = new Dictionary<string, float[]>();
        /// 심−몸통, 몸통−테두리의 밝기 차와 색상 차(도), 색표 평균 채도. 칸이 없으면 0.
        public float coreBodyLuma, coreBodyHue, bodyRimLuma, bodyRimHue, saturation;
        public Dictionary<string, float> intensity = new Dictionary<string, float>();
    }

    /// Styles/&lt;이름&gt;/ 에 묶음·모습·레시피 복사본과 요약을 두고, 새 이름으로 풀어 놓는다(다른 스타일과 섞기 가능).
    public static class StyleRecord
    {
        static readonly string[] TimeKeys = { "appear", "peak", "sustain", "fade" };

        static string Dir(Profile p, string name) => Path.Combine(Forge.ProjectRoot, p.styles, name);

        public static StyleSummary Save(string name, string set, string look, string note, Profile p)
        {
            Name(name, "--name");
            var s = SetLoader.Load(set, p);
            var problems = SetLoader.Check(s, p);
            if (problems.Count > 0) throw new RecipeError("--set", problems[0]);
            string ln = string.IsNullOrEmpty(look) ? s.look : look;
            if (string.IsNullOrEmpty(ln)) throw new RecipeError(s.Prefix + ".look", "모습이 없다. 묶음에 look을 적거나 --look을 준다");
            var L = LookLoader.Load(ln, p);

            var dir = Dir(p, name);
            var rules = SetBaker.Rules(s);
            var recipes = new Dictionary<string, JObject>();
            // extends를 푼 평평한 조립표로 남긴다(원형이 나중에 바뀌어도 기록은 그대로).
            // 읽기를 모두 끝낸 뒤에 옛 기록을 지운다(조립표 하나가 깨져 있어도 옛 기록이 남게).
            foreach (var r in rules.Select(r => r.recipe).Distinct()) recipes[r] = RecipeFiles.Read(p, r);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(Path.Combine(dir, "recipes"));
            foreach (var kv in recipes) File.WriteAllText(Path.Combine(dir, "recipes", kv.Key + ".json"), kv.Value.ToString());
            File.WriteAllText(Path.Combine(dir, "set.json"), SetJson(s, ln).ToString(Formatting.Indented));
            File.WriteAllText(Path.Combine(dir, "look.json"), JObject.Parse(L.json).ToString(Formatting.Indented));

            var sum = Summarize(name, note, set, L, rules, recipes);
            File.WriteAllText(Path.Combine(dir, "style.json"), JsonConvert.SerializeObject(sum, Formatting.Indented));
            return sum;
        }

        public static List<StyleSummary> List(Profile p)
        {
            var root = Path.Combine(Forge.ProjectRoot, p.styles);
            if (!Directory.Exists(root)) return new List<StyleSummary>();
            return Directory.GetDirectories(root).OrderBy(d => d)
                .Select(d => Path.Combine(d, "style.json")).Where(File.Exists)
                .Select(f => JsonConvert.DeserializeObject<StyleSummary>(File.ReadAllText(f))).ToList();
        }

        /// 기록을 Sets/&lt;as&gt;.json, Looks/&lt;as&gt;.json, Recipes/&lt;as&gt;_&lt;원래&gt;.json으로. mixWith가 있으면 그 스타일과 mix(0~1)만큼 섞는다.
        public static object Use(string name, string asName, string mixWith, float mix, Profile p)
        {
            Name(asName, "--as");
            var (set, look, recipes) = Load(name, p);
            if (!string.IsNullOrEmpty(mixWith))
            {
                if (mix < 0f || mix > 1f) throw new RecipeError("--mix", "섞는 비율은 0~1이다");
                var (oset, olook, orecipes) = Load(mixWith, p);
                look = MixLook(look, olook, mix);
                foreach (var r in recipes.Keys.ToList())
                {
                    var other = Partner(r, set, oset, orecipes);
                    if (other != null) recipes[r] = MixRecipe(recipes[r], other, mix);
                }
            }
            var targets = new List<string> { Path.Combine(p.sets, asName + ".json"), Path.Combine(p.looks, asName + ".json") };
            targets.AddRange(recipes.Keys.Select(r => Path.Combine(p.recipes, $"{asName}_{r}.json")));
            var taken = targets.Where(t => File.Exists(Path.Combine(Forge.ProjectRoot, t))).ToList();
            if (taken.Count > 0) throw new RecipeError("--as", $"이미 있다: {string.Join(", ", taken.Select(t => t.Replace('\\', '/')))}. 다른 이름을 준다");

            foreach (var kv in recipes)
            {
                var o = (JObject)kv.Value.DeepClone();
                o["name"] = $"{asName}_{kv.Key}";
                WriteRel(Path.Combine(p.recipes, $"{asName}_{kv.Key}.json"), o.ToString(Formatting.Indented));
            }
            var lk = (JObject)look.DeepClone(); lk.Remove("base");
            WriteRel(Path.Combine(p.looks, asName + ".json"), lk.ToString(Formatting.Indented));
            var sj = (JObject)set.DeepClone();
            sj["look"] = asName;
            foreach (var rule in Rules(sj)) rule["recipe"] = $"{asName}_{(string)rule["recipe"]}";
            WriteRel(Path.Combine(p.sets, asName + ".json"), sj.ToString(Formatting.Indented));
            return new
            {
                set = asName, look = asName,
                recipes = recipes.Keys.Select(r => $"{asName}_{r}").ToList(),
                mixed = string.IsNullOrEmpty(mixWith) ? null : $"{mixWith}:{mix:0.##}",
            };
        }

        /// 모습 섞기: 둘 다 있는 색표 색과 밝기를 k만큼 b 쪽으로. 나머지(스타일·결)는 a.
        public static JObject MixLook(JObject a, JObject b, float k)
        {
            var o = (JObject)a.DeepClone();
            if (o["palette"] is JObject pa && b["palette"] is JObject pb)
                foreach (var prop in pa.Properties().ToList())
                    if (pb[prop.Name] is JArray cb && prop.Value is JArray ca)
                    {
                        var r = new JArray();
                        for (int i = 0; i < Math.Max(ca.Count, cb.Count); i++)
                        {
                            float x = i < ca.Count ? (float)ca[i] : 1f, y = i < cb.Count ? (float)cb[i] : 1f;
                            r.Add(Mathf.LerpUnclamped(x, y, k));
                        }
                        pa[prop.Name] = r;
                    }
            if (o["intensity"] is JObject ia && b["intensity"] is JObject ib)
                foreach (var prop in ia.Properties().ToList())
                    if (Num(prop.Value) && Num(ib[prop.Name]))
                        ia[prop.Name] = Mathf.LerpUnclamped((float)prop.Value, (float)ib[prop.Name], k);
            return o;
        }

        /// 레시피 섞기: 이름 같은 겹끼리 time의 appear·peak·sustain·fade를 k만큼 b 쪽으로. 겹 구성은 a.
        public static JObject MixRecipe(JObject a, JObject b, float k)
        {
            var o = (JObject)a.DeepClone();
            if (!(o["layers"] is JArray la) || !(b["layers"] is JArray lb)) return o;
            foreach (var l in la.OfType<JObject>())
            {
                var other = lb.OfType<JObject>().FirstOrDefault(x => (string)x["name"] == (string)l["name"]);
                if (!(l["time"] is JObject ta) || !(other?["time"] is JObject tb)) continue;
                foreach (var key in TimeKeys)
                    if (Num(ta[key]) && Num(tb[key])) ta[key] = Mathf.LerpUnclamped((float)ta[key], (float)tb[key], k);
            }
            return o;
        }

        /// 이름만 바꿔도 같은 결과인지 보는 굽기 해시(레시피·모습 이름은 빼고).
        public static string BakeHash(JObject recipe, Look look, Profile p)
        {
            var applied = LookApply.Apply(recipe, look);
            applied["name"] = "x";
            return Baker.Hash(Variants.Expand(applied, Forge.VariantCap, out _)[0].doc, p);
        }

        static StyleSummary Summarize(string name, string note, string set, Look L, List<VfxMotionRule> rules, Dictionary<string, JObject> recipes)
        {
            var sum = new StyleSummary { name = name, note = note, style = L.style, set = set, look = L.name, intensity = new Dictionary<string, float>(L.intensity) };
            foreach (var kind in rules.Select(r => r.kind).Distinct())
            {
                var rname = rules.First(r => r.kind == kind).recipe;
                var raw = (JObject)recipes[rname].DeepClone();
                raw["name"] = rname;
                var doc = RecipeLoader.FromJObject(LookApply.Apply(raw, L));
                var rawLayers = (raw["layers"] as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();
                sum.layers[kind] = doc.layers.Select((l, i) => (l, i)).OrderByDescending(x => ProRules.Footprint(x.l)).Select(x =>
                {
                    var c = x.i < rawLayers.Count ? rawLayers[x.i]["color"] : null;
                    string slot = c == null ? "white" : c.Type == JTokenType.String ? (string)c : "custom";
                    bool sweep = x.l.kind == "arc" && !(x.l.@params?["sweep"]?.Type == JTokenType.Boolean && !(bool)x.l.@params["sweep"]);
                    return $"{x.l.kind} {x.l.material ?? "-"} size{x.l.size:0.##} {slot}{(sweep ? " sweep" : "")}";
                }).ToList();
                var ratios = doc.layers.Select(l => (a: l.time.appear, h: l.time.peak + l.time.sustain, f: l.time.fade)).Where(t => t.a + t.h + t.f > 1e-6f)
                    .Select(t => { float tot = t.a + t.h + t.f; return new[] { t.a / tot, t.h / tot, t.f / tot }; }).ToList();
                sum.timing[kind] = ratios.Count == 0 ? new[] { 0f, 0f, 0f } : Enumerable.Range(0, 3).Select(i => ratios.Average(r => r[i])).ToArray();
            }
            bool core = L.palette.TryGetValue("core", out var cc), body = L.palette.TryGetValue("body", out var cb), rim = L.palette.TryGetValue("rim", out var cr);
            if (core && body) { sum.coreBodyLuma = Luma(cc) - Luma(cb); sum.coreBodyHue = HueGap(cc, cb); }
            if (body && rim) { sum.bodyRimLuma = Luma(cb) - Luma(cr); sum.bodyRimHue = HueGap(cb, cr); }
            if (L.palette.Count > 0) sum.saturation = L.palette.Values.Average(c => { Color.RGBToHSV(c, out _, out var s, out _); return s; });
            return sum;
        }

        static (JObject set, JObject look, Dictionary<string, JObject> recipes) Load(string name, Profile p)
        {
            var dir = Dir(p, name);
            if (!File.Exists(Path.Combine(dir, "set.json"))) throw new RecipeError("--name", $"스타일 기록이 없다: {p.styles}/{name}");
            var recipes = new Dictionary<string, JObject>();
            foreach (var f in Directory.GetFiles(Path.Combine(dir, "recipes"), "*.json"))
                recipes[Path.GetFileNameWithoutExtension(f)] = JObject.Parse(File.ReadAllText(f));
            return (JObject.Parse(File.ReadAllText(Path.Combine(dir, "set.json"))), JObject.Parse(File.ReadAllText(Path.Combine(dir, "look.json"))), recipes);
        }

        /// 섞을 짝: 다른 스타일에서 같은 이름의 레시피, 없으면 이 레시피를 쓰는 첫 사건 종류에 그 스타일이 쓰는 레시피.
        static JObject Partner(string recipe, JObject set, JObject otherSet, Dictionary<string, JObject> other)
        {
            if (other.TryGetValue(recipe, out var same)) return same;
            foreach (var (kind, rule) in KindRules(set))
                if ((string)rule["recipe"] == recipe)
                {
                    var o = KindRules(otherSet).FirstOrDefault(x => x.kind == kind).rule;
                    if (o != null && other.TryGetValue((string)o["recipe"], out var r)) return r;
                }
            return null;
        }

        /// 이어받기를 푼 묶음 JSON(look, on, clips).
        static JObject SetJson(SetSpec s, string look)
        {
            var on = new JObject();
            foreach (var kv in s.on) on[kv.Key] = new JArray(kv.Value.Select(x => x.DeepClone()));
            var o = new JObject { ["look"] = look, ["on"] = on };
            if (s.clips.Count > 0)
            {
                var clips = new JObject();
                foreach (var c in s.clips)
                {
                    var co = new JObject();
                    foreach (var kv in c.Value) co[kv.Key] = new JArray(kv.Value.Select(x => x.DeepClone()));
                    clips[c.Key] = co;
                }
                o["clips"] = clips;
            }
            return o;
        }

        static IEnumerable<JObject> Rules(JObject set) => KindRules(set).Select(x => x.rule);

        static IEnumerable<(string kind, JObject rule)> KindRules(JObject set)
        {
            if (set["clips"] is JObject clips)
                foreach (var c in clips.Properties())
                    foreach (var k in ((JObject)c.Value).Properties())
                        foreach (var r in ((JArray)k.Value).OfType<JObject>()) yield return (k.Name.Split('#')[0], r);
            if (set["on"] is JObject on)
                foreach (var k in on.Properties())
                    foreach (var r in ((JArray)k.Value).OfType<JObject>()) yield return (k.Name, r);
        }

        static void WriteRel(string rel, string text)
        {
            var path = Path.Combine(Forge.ProjectRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        static void Name(string n, string path)
        {
            if (string.IsNullOrEmpty(n) || n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || n.IndexOfAny(new[] { '.', '@', '/', '\\' }) >= 0)
                throw new RecipeError(path, "이름은 파일 이름으로 쓸 수 있는 글자여야 한다(. @ / 없이)");
        }

        static bool Num(JToken t) => t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer);
        static float Luma(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        static float HueGap(Color a, Color b)
        {
            Color.RGBToHSV(a, out var ha, out var sa, out _); Color.RGBToHSV(b, out var hb, out var sb, out _);
            if (sa < 1e-3f || sb < 1e-3f) return 0f;   // 회색은 색상이 없다
            return Mathf.Abs(Mathf.DeltaAngle(ha * 360f, hb * 360f));
        }
    }
}
