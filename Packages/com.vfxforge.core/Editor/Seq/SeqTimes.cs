using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 대본의 at을 동작 사건으로 적기: "배우:사건[#번째][@start|@end|@contact][+-초]".
    /// 예: "hero:thrust"(첫 찌르기가 닿는 순간), "hero:swing#2@end+0.03". 숫자 at은 그대로 둔다.
    /// 닿는 순간(contact): 찌르기는 칼끝이 가장 멀리 나간 때, 베기는 칼끝이 가장 빠른 때, 나머지는 사건 시각.
    public static class SeqTimes
    {
        public class Ref
        {
            public string actor, kind, point = "contact";
            public int nth = 1;
            public float offset;
        }

        /// at을 사건으로 풀 수 있는 대본 목록.
        public static readonly string[] Keys = { "fx", "hitstop", "shake", "cams", "show", "moves", "dissolve", "slow", "signal", "body" };

        static readonly Regex Rx = new Regex(@"^(?<a>[^:#@+\-\s]+):(?<k>[a-z]+)(#(?<n>\d+))?(@(?<p>start|end|contact))?(?<o>[+-]\d*\.?\d+)?$");
        const string Form = "형식은 \"배우:사건[#번째][@start|@end][+초]\" (예: \"hero:thrust\", \"hero:swing#2@end+0.03\")";

        public static Ref Parse(string s, string path) => Parse(s, path, true);

        static Ref Parse(string s, string path, bool motion)
        {
            var m = Rx.Match(s ?? "");
            if (!m.Success) throw new RecipeError(path, $"'{s}' — {Form}");
            var r = new Ref { actor = m.Groups["a"].Value, kind = m.Groups["k"].Value };
            if (motion && Array.IndexOf(VfxMotionEvent.Kinds, r.kind) < 0) throw new RecipeError(path, $"'{r.kind}'은 모르는 사건({string.Join(", ", VfxMotionEvent.Kinds)})");
            if (m.Groups["n"].Success) r.nth = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (r.nth < 1) throw new RecipeError(path, $"'{s}' — #번째는 1부터");
            if (m.Groups["p"].Success) r.point = m.Groups["p"].Value;
            if (m.Groups["o"].Success) r.offset = float.Parse(m.Groups["o"].Value, CultureInfo.InvariantCulture);
            return r;
        }

        /// 닿는 순간의 동작 시각(초). times는 사건 start에서 잰 칸 시각이다(MotionDetect).
        public static float Contact(VfxMotionEvent e)
        {
            bool arrays = e.tips != null && e.times != null && e.tips.Length >= 2 && e.times.Length == e.tips.Length;
            if (e.kind == "thrust")
            {
                if (!arrays) return e.end;
                var dir = e.direction.sqrMagnitude > 1e-8f ? e.direction.normalized : (e.tips[e.tips.Length - 1] - e.tips[0]).normalized;
                int best = 0; float far = float.MinValue;
                for (int i = 0; i < e.tips.Length; i++)
                {
                    float d = Vector3.Dot(e.tips[i] - e.tips[0], dir);
                    if (d > far + 1e-6f) { far = d; best = i; }
                }
                return e.start + e.times[best];
            }
            if (e.kind == "swing")
            {
                if (!arrays) return 0.5f * (e.start + e.end);
                int best = 0; float top = -1f;
                for (int i = 0; i + 1 < e.tips.Length; i++)
                {
                    float dt = Mathf.Max(1e-5f, e.times[i + 1] - e.times[i]);
                    float v = (e.tips[i + 1] - e.tips[i]).magnitude / dt;
                    if (v > top) { top = v; best = i; }
                }
                return e.start + 0.5f * (e.times[best] + e.times[best + 1]);
            }
            return e.time;
        }

        /// 사건의 한 점(start/end/contact)을 장면 시각으로. 구간 속도로 나눈다.
        public static float Scene(SeqEvent ev, string point)
        {
            float clip = point == "start" ? ev.e.start : point == "end" ? ev.e.end : Contact(ev.e);
            float speed = ev.speed > 1e-4f ? ev.speed : 1f;
            return ev.scene + (clip - ev.e.time) / speed;
        }

        /// 대본의 문자열 at을 숫자로 바꾼다(제자리). eventsOf(배우)는 그 배우의 사건(장면 시각 순). 푼 것마다 "경로: 참조 → 초".
        /// "<fx id>:arrive[+-초]"는 그 대본 fx가 to에 닿는 때(at + dur)다. 배우 사건을 다 푼 뒤에 풀고, 닿는 때끼리 이어 쓸 수 있다.
        public static List<string> ResolveAll(JObject script, IReadOnlyCollection<string> actors, Func<string, List<SeqEvent>> eventsOf, string path)
        {
            var cache = new Dictionary<string, List<SeqEvent>>();
            var done = new List<string>();
            var fxIds = new Dictionary<string, JObject>();
            if (script["fx"] is JArray fxa)
                foreach (var f in fxa.OfType<JObject>())
                    if (f["id"]?.Type == JTokenType.String && !actors.Contains((string)f["id"])) fxIds[(string)f["id"]] = f;
            var later = new List<(JObject o, string key, int i, Ref r, string p)>();
            foreach (var key in Keys.Append("review.beats"))
            {
                var items = key == "review.beats" ? (script["review"] as JObject)?["beats"] : script[key];
                if (!(items is JArray arr)) continue;
                for (int i = 0; i < arr.Count; i++)
                {
                    if (!(arr[i] is JObject o) || o["at"] == null || o["at"].Type != JTokenType.String) continue;
                    string p = $"{path}.{key}[{i}].at";
                    var head = Rx.Match((string)o["at"]);
                    if (head.Success && fxIds.ContainsKey(head.Groups["a"].Value))
                    {
                        var fr = Parse((string)o["at"], p, false);
                        if (fr.kind != "arrive") throw new RecipeError(p, $"'{o["at"]}' — 대본 fx '{fr.actor}'에는 arrive(to에 닿는 때)만 있다: \"{fr.actor}:arrive[+초]\"");
                        later.Add((o, key, i, fr, p));
                        continue;
                    }
                    var r = Parse((string)o["at"], p);
                    if (!actors.Contains(r.actor))
                        throw new RecipeError(p, $"'{r.actor}' 배우가 없다({string.Join(", ", actors)}){(fxIds.Count > 0 ? $" — 대본 fx id: {string.Join(", ", fxIds.Keys)}" : "")}");
                    if (!cache.TryGetValue(r.actor, out var evs)) cache[r.actor] = evs = eventsOf(r.actor) ?? new List<SeqEvent>();
                    float at = Resolve(r, evs, p);
                    done.Add($"{key}[{i}]: {o["at"]} → {at:0.###}");
                    o["at"] = at;
                }
            }
            // 닿는 때: 그 fx의 at이 숫자가 되면 풀린다. 한 바퀴에 하나도 못 풀면 서로를 부르는 것이다.
            while (later.Count > 0)
            {
                int before = later.Count;
                for (int k = later.Count - 1; k >= 0; k--)
                {
                    var (o, key, i, r, p) = later[k];
                    var f = fxIds[r.actor];
                    if (key == "review.beats" && (f["to"] == null || f["to"].Type == JTokenType.Null))
                        throw new RecipeError(p, $"'{r.actor}:arrive' — 도착점을 검수하려면 to와 dur가 있는 fx를 고른다");
                    if (f["dur"] == null || f["dur"].Type != JTokenType.Float && f["dur"].Type != JTokenType.Integer)
                        throw new RecipeError(p, $"'{r.actor}:arrive' — 그 fx에 dur(닿기까지 초)가 없다(to·dur로 날리는 fx만 닿는 때가 있다)");
                    if (f["at"] == null || f["at"].Type == JTokenType.String) continue;
                    float at = (float)Math.Round((float)f["at"] + (float)f["dur"] + r.offset, 4);
                    done.Add($"{key}[{i}]: {o["at"]} → {at:0.###}");
                    o["at"] = at;
                    later.RemoveAt(k);
                }
                if (later.Count == before) throw new RecipeError(later[0].p, $"'{later[0].o["at"]}' — 닿는 때가 서로를 부른다");
            }
            return done;
        }

        /// 참조 하나를 장면 초로(사건 목록은 그 배우 것, 장면 순).
        static float Resolve(Ref r, List<SeqEvent> evs, string p)
        {
            var same = evs.Where(x => x.e.kind == r.kind).OrderBy(x => x.scene).ToList();
            if (r.nth > same.Count)
            {
                var have = evs.GroupBy(x => x.e.kind).Select(g => $"{g.Key} ×{g.Count()}");
                throw new RecipeError(p, $"'{r.actor}'에 {r.kind}가 {same.Count}개뿐이다(#{r.nth}) — 이 배우의 사건: {(evs.Count == 0 ? "없음" : string.Join(", ", have))}");
            }
            return (float)Math.Round(Scene(same[r.nth - 1], r.point) + r.offset, 4);
        }

        /// tracks의 at·hit을 사건으로 적은 것을 푼다. 참조된 배우가 먼저 다 풀린 뒤에 그 배우 사건을 묻는다(eventsOf).
        /// 서로를 부르면(a→b→a) RecipeError.
        public static List<string> ResolveTracks(JObject tracks, IReadOnlyCollection<string> actors, Func<string, List<SeqEvent>> eventsOf, string path)
        {
            var done = new List<string>();
            if (tracks == null) return done;
            var deps = new Dictionary<string, HashSet<string>>();
            foreach (var kv in tracks)
            {
                var set = new HashSet<string>();
                if (kv.Value is JArray arr)
                    for (int i = 0; i < arr.Count; i++)
                        foreach (var f in new[] { "at", "hit" })
                            if (arr[i] is JObject o && o[f] != null && o[f].Type == JTokenType.String)
                            {
                                string p = $"{path}.{kv.Key}[{i}].{f}";
                                var r = Parse((string)o[f], p);
                                if (!actors.Contains(r.actor)) throw new RecipeError(p, $"'{r.actor}' 배우가 없다({string.Join(", ", actors)})");
                                set.Add(r.actor);
                            }
                deps[kv.Key] = set;
            }
            var ok = new HashSet<string>(deps.Where(x => x.Value.Count == 0).Select(x => x.Key));
            var cache = new Dictionary<string, List<SeqEvent>>();
            while (ok.Count < deps.Count)
            {
                var next = deps.Keys.FirstOrDefault(a => !ok.Contains(a) && deps[a].All(d => d != a && (ok.Contains(d) || !deps.ContainsKey(d))));
                if (next == null)
                {
                    var chain = new List<string>();
                    var cur = deps.Keys.First(a => !ok.Contains(a));
                    while (!chain.Contains(cur)) { chain.Add(cur); cur = deps[cur].FirstOrDefault(d => !ok.Contains(d) && deps.ContainsKey(d)) ?? cur; }
                    chain.Add(cur);
                    throw new RecipeError(path, $"트랙 사건이 서로를 부른다: {string.Join("→", chain.SkipWhile(x => x != cur))}");
                }
                var arr = (JArray)tracks[next];
                for (int i = 0; i < arr.Count; i++)
                    foreach (var f in new[] { "at", "hit" })
                    {
                        if (!(arr[i] is JObject o) || o[f] == null || o[f].Type != JTokenType.String) continue;
                        string p = $"{path}.{next}[{i}].{f}";
                        var r = Parse((string)o[f], p);
                        if (!cache.TryGetValue(r.actor, out var evs)) cache[r.actor] = evs = eventsOf(r.actor) ?? new List<SeqEvent>();
                        float at = Resolve(r, evs, p);
                        done.Add($"tracks.{next}[{i}].{f}: {o[f]} → {at:0.###}");
                        o[f] = at;
                    }
                ok.Add(next);
            }
            return done;
        }

        /// 맞는 시각으로 토막 놓기: 클립의 접촉(동작 초)이 hit(장면 초)에 오도록 at = hit − (접촉 − from)/speed.
        public static float AtFromHit(float hit, float contact, float from, float speed) => hit - (contact - from) / Mathf.Max(1e-4f, speed);

        /// 클립 사건 중 닿는 사건의 접촉(동작 초). on("swing#2")이 있으면 그것, 없으면 from~to 안 첫 swing·thrust·cast·release.
        public static float PickContact(IList<VfxMotionEvent> events, float from, float to, string on, string path)
        {
            var strikes = new[] { "swing", "thrust", "cast", "release" };
            var inside = (events ?? new List<VfxMotionEvent>()).Where(e => e.time >= from - 1e-4f && (to < 0f || e.time <= to + 1e-4f)).OrderBy(e => e.time).ToList();
            VfxMotionEvent pick;
            if (on != null)
            {
                var m = Regex.Match(on, @"^([a-z]+)(#(\d+))?$");
                if (!m.Success) throw new RecipeError(path, $"'{on}' — \"사건[#번째]\" (예: \"swing#2\")");
                int n = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 1;
                var same = (events ?? new List<VfxMotionEvent>()).Where(e => e.kind == m.Groups[1].Value).OrderBy(e => e.time).ToList();
                if (n < 1 || n > same.Count) throw new RecipeError(path, $"클립에 {m.Groups[1].Value}가 {same.Count}개뿐이다(#{n})");
                pick = same[n - 1];
            }
            else
            {
                pick = inside.FirstOrDefault(e => Array.IndexOf(strikes, e.kind) >= 0);
                if (pick == null) throw new RecipeError(path, $"from {from:0.###}~{(to < 0f ? "끝" : to.ToString("0.###"))} 안에 닿는 사건(swing·thrust·cast·release)이 없다 → on으로 고르거나 from·to를 넓힌다");
            }
            return Contact(pick);
        }
    }
}
