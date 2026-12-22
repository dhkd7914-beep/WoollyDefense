using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 고칠 제안 한 줄: file의 path 값을 from → to로. path는 읽기 쉬운 꼴("fx[0].at", "layers.core.params.intensity" = 이름이 core인 겹).
    public class Patch
    {
        public string file, path, why;
        public JToken from, to;
    }

    public class PatchContext
    {
        /// script: 파일 그대로의 대본, resolved: 사건 시각을 푼 대본(같은 순서).
        public JObject script, resolved;
        /// 재질 프리셋의 섞기를 볼 설정. 없으면 기본 프리셋만 안다.
        public Profile profile;
        public string scenePath;
        /// 조립표 이름 → extends를 푼 조립표 / 고칠 파일 경로.
        public Func<string, JObject> recipeOf;
        public Func<string, string> recipeFile;
        /// 멈춤 장면 시각들: 이와 0.03초 안 fx.at은 옮기지 않는다(멈춤 중 흐름이 깨진다).
        public List<float> stops = new List<float>();
        /// 키(히트스톱) 순서대로 때린 배우·맞는 배우(by·on). 모르면 null.
        public List<(string by, string on)> keyActors;
    }

    /// 점검 결과(ShotFinding)마다 바로 고쳐 볼 값. 한 번에 한 축, 20~30% 안(작업 규칙).
    public static class ShotPatches
    {
        public const float MaxShift = 0.05f, Fps = 60f;
        /// 정점이 이보다 많이(장) 늦으면 시각을 옮기지 않고 밝기 균형을 고친다.
        public const int ShiftFrames = 6;
        /// 헛침 문턱(ShotRunner가 쓰는 기본 ShotLimits와 같다).
        static readonly ShotLimits Lim = new ShotLimits();

        public static List<Patch> For(ShotFinding f, PatchContext c)
        {
            var o = new List<Patch>();
            var fx = FxAt(f, c);
            switch (f.check)
            {
                case "contact" when f.value > ShiftFrames || fx.Any(i => Locked(c, i)):
                {
                    // 한참 늦은 정점(또는 멈춤에 맞물린 fx)은 시각이 아니라 밝기 순서 문제: 뒤에 오는 큰 겹이 맞는 순간보다 밝다.
                    var ls = Layers(fx, c).ToList();
                    foreach (var (name, l) in ls.Where(x => x.l["role"]?.ToString() == "flash" || x.l["role"]?.ToString() == "core"))
                        o.Add(Scale(c, name, l, "params.intensity", 1f, 1.25f, $"맞는 장 섬광이 약함(가장 밝은 장 {f.value:0}장 어긋남) — 맞는 순간(섬광·심)을 1.25배 밝게"));
                    var longest = ls.Where(x => x.l["role"]?.ToString() != "flash" && x.l["role"]?.ToString() != "core").OrderByDescending(x => Shape(x.l)).FirstOrDefault();
                    if (longest.l != null) o.Add(Scale(c, longest.name, longest.l, "params.intensity", 1f, 0.8f, $"정점이 {f.value:0}장 늦음 — 뒤에 오래 사는 '{longest.l["name"]}'을 0.8배로"));
                    break;
                }
                case "contact":
                {
                    float shift = Mathf.Min(MaxShift, Mathf.Abs(f.value) / Fps) * Mathf.Sign(f.value); // 늦으면(+) 앞당긴다
                    foreach (var i in fx)
                    {
                        var at = c.script["fx"][i]["at"];
                        o.Add(new Patch { file = c.scenePath, path = $"fx[{i}].at", from = at.DeepClone(), to = ShiftAt(at, -shift),
                            why = $"정점이 {Mathf.Abs(f.value):0}장 {(f.value > 0 ? "늦어" : "일러")} {Mathf.Abs(shift):0.###}초 {(f.value > 0 ? "앞당김" : "늦춤")}(한 번에 {MaxShift}초까지)" });
                    }
                    break;
                }
                case "flash":
                    foreach (var (name, l) in Layers(fx, c).Where(x => x.l["role"]?.ToString() == "flash" || x.l["role"]?.ToString() == "core"))
                        o.Add(Scale(c, name, l, "time.fade", 0f, 0.7f, $"가장 밝은 순간이 {f.value:0}장 — 섬광·심 fade를 0.7배"));
                    break;
                case "blowout":
                    foreach (var (name, l) in Layers(fx, c).Where(x => MaterialFactory.IsAdditive(Text(x.l["material"]) ?? MaterialFactory.DefaultPreset(Text(x.l["kind"]), x.l["params"] as JObject), c.profile)))
                        o.Add(Scale(c, name, l, "params.intensity", 1f, 0.8f, $"정점 밖 {f.value:P0}가 하얗게 탐 — 더하기 겹 밝기 0.8배"));
                    break;
                case "exit":
                {
                    var longest = Layers(fx, c).OrderByDescending(x => Shape(x.l)).FirstOrDefault();
                    if (longest.l != null) o.Add(Scale(c, longest.name, longest.l, "time.fade", 0f, 0.7f, "끝 장에 남음 — 가장 긴 겹 fade를 0.7배"));
                    float len = (float?)c.script["length"] ?? 0f;
                    if (len > 0f) o.Add(new Patch { file = c.scenePath, path = "length", from = len, to = (float)Math.Round(len + 0.3f, 3), why = "또는 장면을 0.3초 늘려 끝까지 보여 준다" });
                    break;
                }
                case "whiff":
                {
                    // 칼은 맞는데(칼선 거리를 쟀고 한계 안) 맞음 fx만 몸에서 멀 때: fx 자리를 칼이 맞는 몸에 가장 가까운 점으로.
                    // 칼이 빗나갔거나(칼선 헛침) 칼이 없으면(맨손·원거리) 자리를 옮겨도 고쳐지지 않는다 → 글 조언만(검토 12-12 2단계)
                    var ka = c.keyActors != null && f.keyIndex >= 0 && f.keyIndex < c.keyActors.Count ? c.keyActors[f.keyIndex] : default;
                    if (string.IsNullOrEmpty(ka.by) || string.IsNullOrEmpty(ka.on)) break;
                    if (f.bladeGap < 0f || f.bladeGap > Lim.whiffBlade || f.fxGap <= Lim.whiffFx) break;
                    string want = $"contact.{ka.by}.{ka.on}";
                    var arr = c.resolved?["fx"] as JArray;
                    foreach (var i in fx)
                    {
                        // 키 ±0.1초 안에 뜬 맞음 fx만(멀리 떨어진 fx로 돌아가지 않는다). 바닥·따라붙기·날아가는 fx는 자리를 바꾸지 않는다
                        float at = (float?)arr?[i]?["at"] ?? float.NaN;
                        if (float.IsNaN(at) || Mathf.Abs(at - f.scene) > 0.1f + 1e-4f) continue;
                        var fj = c.script["fx"][i];
                        bool follows = fj["follow"] != null && (fj["follow"].Type != JTokenType.Boolean || (bool)fj["follow"]);
                        if (follows || fj["ground"]?.Type == JTokenType.Boolean && (bool)fj["ground"] || fj["to"] != null) continue;
                        var where = fj["where"];
                        if (where?.Type == JTokenType.String && (string)where == want) continue;
                        o.Add(new Patch { file = c.scenePath, path = $"fx[{i}].where", from = where?.DeepClone() ?? JValue.CreateNull(), to = want,
                            why = $"키 {f.keyIndex} 헛침({f.value:0.00} m) — 맞음 fx를 '{ka.by}' 칼이 '{ka.on}' 몸에 가장 가까운 점에" });
                    }
                    break;
                }
                // edge·occlusion: 크기를 줄이라고 하지 않는다(볼거리를 깎는다). 숫자만 알린다.
                case "underwhelming":
                    foreach (var i in fx)
                    {
                        float size = (float?)c.script["fx"][i]["size"] ?? 1f;
                        o.Add(new Patch { file = c.scenePath, path = $"fx[{i}].size", from = size, to = (float)Math.Round(size * 1.25f, 3),
                            why = $"키 면적 {f.value:P1} < {f.limit:P0} — 크기 1.25배(겹·파편을 더해도 된다)" });
                    }
                    break;
            }
            return o;
        }

        /// 이 점검이 가리키는 대본 fx 번호들: 키 시각 ±0.1초 안, 없으면 그 전 가장 가까운 것. 화면 전체 점검(exit 등)은 가장 늦은 fx.
        static List<int> FxAt(ShotFinding f, PatchContext c)
        {
            var arr = c.resolved?["fx"] as JArray;
            if (arr == null || arr.Count == 0) return new List<int>();
            var ats = arr.Select((x, i) => (i, at: (float?)x["at"] ?? 0f)).ToList();
            if (f.keyIndex < 0 && f.check == "exit") return new List<int> { ats.OrderByDescending(x => x.at).First().i };
            var near = ats.Where(x => Mathf.Abs(x.at - f.scene) <= 0.1f + 1e-4f).Select(x => x.i).ToList();
            if (near.Count > 0) return near;
            // 그 전 가장 늦게 뜬 fx들(같은 시각에 뜬 것은 모두)
            var prior = ats.Where(x => x.at <= f.scene + 1e-4f).ToList();
            var before = prior.Count == 0 ? new List<int>() : prior.Where(x => x.at >= prior.Max(y => y.at) - 1e-3f).Select(x => x.i).ToList();
            return before.Count > 0 ? before : new List<int> { ats.OrderBy(x => Mathf.Abs(x.at - f.scene)).First().i };
        }

        /// 이 fx의 at(푼 값)이 멈춤 시작과 0.03초 안이면 옮기지 않는다.
        static bool Locked(PatchContext c, int i)
        {
            float at = (float?)c.resolved?["fx"]?[i]?["at"] ?? float.NaN;
            return !float.IsNaN(at) && c.stops != null && c.stops.Any(s => Mathf.Abs(s - at) <= 0.03f + 1e-4f);
        }

        static IEnumerable<(string name, JObject l)> Layers(List<int> fx, PatchContext c)
        {
            foreach (var name in fx.Select(i => (string)c.script["fx"][i]["recipe"]).Where(n => n != null).Distinct())
            {
                var r = c.recipeOf?.Invoke(name);
                if (r?["layers"] is JArray ls) foreach (var l in ls.OfType<JObject>()) yield return (name, l);
            }
        }

        static string Text(JToken t) => t?.Type == JTokenType.String ? (string)t : null;

        static Patch Scale(PatchContext c, string recipe, JObject layer, string rel, float def, float k, string why)
        {
            var parts = rel.Split('.');
            JToken t = layer;
            foreach (var p in parts) t = t?[p];
            float v = t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) ? (float)t : def;
            return new Patch { file = c.recipeFile?.Invoke(recipe) ?? recipe, path = $"layers.{layer["name"]}.{rel}", from = v, to = (float)Math.Round(v * k, 4), why = why };
        }

        static float Shape(JObject l)
        {
            var t = l["time"] as JObject;
            float F(string k) => t?[k] != null && (t[k].Type == JTokenType.Float || t[k].Type == JTokenType.Integer) ? (float)t[k] : 0f;
            return F("appear") + F("peak") + F("sustain") + F("fade");
        }

        /// 숫자 at은 초를 더하고, 사건 참조는 끝의 +-초를 고친다.
        static JToken ShiftAt(JToken at, float delta)
        {
            if (at.Type != JTokenType.String) return (float)Math.Round((float)at + delta, 4);
            // "<id>:arrive(+-초)"는 사건 꼴이 아니라 글자에서 끝 초만 고친다(검토 I2)
            var m = System.Text.RegularExpressions.Regex.Match((string)at, @"^(.+:arrive)([+-][0-9.]+)?$");
            if (m.Success)
            {
                float o = (float)Math.Round((m.Groups[2].Success ? float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0f) + delta, 3);
                return Math.Abs(o) < 1e-4f ? m.Groups[1].Value : m.Groups[1].Value + (o > 0 ? "+" : "") + o.ToString("0.###", CultureInfo.InvariantCulture);
            }
            var r = SeqTimes.Parse((string)at, "at");
            float off = (float)Math.Round(r.offset + delta, 3);
            string head = $"{r.actor}:{r.kind}{(r.nth > 1 ? "#" + r.nth : "")}{(r.point != "contact" ? "@" + r.point : "")}";
            return Math.Abs(off) < 1e-4f ? head : head + (off > 0 ? "+" : "") + off.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
