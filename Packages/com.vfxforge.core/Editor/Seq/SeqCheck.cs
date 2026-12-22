using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Seq
{
    /// Seq 나눈 조각(12-12 검토 4단계, 동작은 그대로): 대본 검사: 목록·숫자·벡터·방향·fx 항목을 찍기 전에 본다.
    public static partial class Seq
    {
        static bool IsNum(JToken t) => t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer);

        static void NeedNum(JObject x, string key, string path, bool required)
        {
            var t = x[key];
            if (t == null || t.Type == JTokenType.Null) { if (required) throw new RecipeError($"{path}.{key}", "숫자가 필요하다"); return; }
            if (!IsNum(t)) throw new RecipeError($"{path}.{key}", $"'{t}' — 숫자여야 한다");
        }

        static void NeedVec(JObject x, string key, string path, int n)
        {
            var t = x[key];
            if (t == null || t.Type == JTokenType.Null) return;
            if (!(t is JArray a) || a.Count != n || a.Any(v => !IsNum(v))) throw new RecipeError($"{path}.{key}", $"숫자 {n}개 배열이어야 한다");
        }

        /// tracks: {배우: [{clip, at|hit, …}]}
        static void CheckTracks(JObject J, string S)
        {
            var t = J["tracks"];
            if (t == null || t.Type == JTokenType.Null) return;
            if (!(t is JObject tj)) throw new RecipeError(S + ".tracks", "{배우 이름: [구간…]} 객체여야 한다");
            foreach (var kv in tj)
            {
                if (!(kv.Value is JArray a) || a.Any(s => !(s is JObject))) throw new RecipeError($"{S}.tracks.{kv.Key}", "구간 객체의 배열이어야 한다");
                for (int i = 0; i < a.Count; i++)
                {
                    var s = (JObject)a[i]; string sp = $"{S}.tracks.{kv.Key}[{i}]";
                    if (s["clip"]?.Type != JTokenType.String) throw new RecipeError(sp + ".clip", "동작 별칭(글자)이 필요하다");
                    foreach (var k in new[] { "from", "to", "speed", "blend" }) NeedNum(s, k, sp, false);
                    // at·hit은 초(숫자)나 사건("hero:swing#1")이다. 사건은 뒤에서 SeqTimes가 푼다
                    foreach (var k in new[] { "at", "hit" })
                        if (s[k] != null && s[k].Type != JTokenType.Null && !IsNum(s[k]) && s[k].Type != JTokenType.String)
                            throw new RecipeError($"{sp}.{k}", $"'{s[k]}' — 초(숫자)나 사건(\"배우:동작\")이어야 한다");
                }
            }
        }

        static readonly string[] Lists = { "fx", "signal", "show", "hitstop", "slow", "shake", "cams", "moves", "dissolve", "body", "ghost" };

        /// 대본 목록의 꼴·숫자·벡터를 한 번에 본다(사건 시각을 푼 뒤). 틀리면 그 자리를 짚은 RecipeError(검토 12-12 4단계).
        public static void CheckScript(JObject J, IList<string> actors, string S)
        {
            CheckTracks(J, S);
            foreach (var name in Lists)
            {
                var t = J[name];
                if (t == null || t.Type == JTokenType.Null) continue;
                if (!(t is JArray a)) throw new RecipeError($"{S}.{name}", "객체의 배열이어야 한다");
                for (int i = 0; i < a.Count; i++)
                {
                    string p = $"{S}.{name}[{i}]";
                    if (!(a[i] is JObject x)) throw new RecipeError(p, "객체여야 한다");
                    if (name != "ghost") NeedNum(x, "at", p, true);
                    foreach (var k in new[] { "dur", "rate", "ramp", "up", "gap" }) NeedNum(x, k, p, false);
                    switch (name)
                    {
                        case "hitstop": NeedNum(x, "dur", p, true); break;
                        case "show":
                            if (x["actor"]?.Type != JTokenType.String || !actors.Contains((string)x["actor"])) throw new RecipeError(p + ".actor", $"'{x["actor"]}' — 배우 이름({string.Join(", ", actors)})");
                            if (x["visible"]?.Type != JTokenType.Boolean) throw new RecipeError(p + ".visible", "true/false가 필요하다");
                            break;
                        case "cams":
                            foreach (var k in new[] { "pitch", "yaw", "distance", "fov", "roll" }) NeedNum(x, k, p, false);
                            break;
                        case "shake": NeedNum(x, "amp", p, true); NeedNum(x, "dur", p, true); break;
                        case "moves":
                        case "dissolve":
                            if (x["actor"]?.Type != JTokenType.String) throw new RecipeError(p + ".actor", $"배우 이름(글자)이 필요하다({string.Join(", ", actors)})");
                            if (name == "dissolve") NeedVec(x, "edge", p, 4);
                            else
                            {
                                if (x["to"] != null && x["to"].Type != JTokenType.String) NeedVec(x, "to", p, 2);
                                NeedVec(x, "by", p, 2);
                                if (x["face"] != null && x["face"].Type != JTokenType.String) NeedNum(x, "face", p, true);
                            }
                            break;
                        case "fx":
                            if (x["where"] != null && x["where"].Type != JTokenType.String) NeedVec(x, "where", p, 3);
                            if (x["to"] != null && x["to"].Type == JTokenType.Array) NeedVec(x, "to", p, 3);
                            NeedVec(x, "offset", p, 3); NeedVec(x, "rot", p, 3);
                            CheckDir(x["dir"], actors, p + ".dir");
                            CheckCenter(x["center"], actors, p + ".center");
                            break;
                    }
                }
            }
        }

        /// fx center(바닥 문양의 의도): "fixed", "<배우>", "<배우>@land", "<배우>@hit", "<배우>@<초>".
        static void CheckCenter(JToken c, IList<string> actors, string path)
        {
            if (c == null || c.Type == JTokenType.Null) return;
            const string how = "\"fixed\", \"<배우>\", \"<배우>@land\", \"<배우>@hit\", \"<배우>@<초>\" 가운데 하나";
            if (c.Type != JTokenType.String) throw new RecipeError(path, $"'{c}' — {how}");
            var s = (string)c; if (s == "fixed") return;
            int i = s.IndexOf('@'); string who = i < 0 ? s : s.Substring(0, i), when = i < 0 ? null : s.Substring(i + 1);
            if (!actors.Contains(who)) throw new RecipeError(path, $"'{who}' 배우가 없다({string.Join(", ", actors)}) — {how}");
            if (when != null && when != "land" && when != "hit" && !float.TryParse(when, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                throw new RecipeError(path, $"'{s}' — {how}");
        }

        /// fx dir: "to:<자리>", "<배우>.fwd", 또는 도(숫자·숫자 글자).
        static void CheckDir(JToken d, IList<string> actors, string path)
        {
            if (d == null || d.Type == JTokenType.Null || IsNum(d)) return;
            if (d.Type != JTokenType.String) throw new RecipeError(path, "\"to:<자리>\", \"<배우>.fwd\", 또는 도(숫자)");
            var s = (string)d;
            if (s.StartsWith("to:")) return;
            if (s.EndsWith(".fwd"))
            {
                var who = s.Substring(0, s.Length - 4);
                if (!actors.Contains(who)) throw new RecipeError(path, $"'{who}' 배우가 없다({string.Join(", ", actors)})");
                return;
            }
            if (!float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                throw new RecipeError(path, $"'{s}' — \"to:<자리>\", \"<배우>.fwd\", 또는 도(숫자)");
        }

        // Cues run in the same stable order and clock as visual FX, without spawning a prefab.
        static readonly HashSet<string> CueFields = new HashSet<string>
        {
            "cue", "mixAs", "at", "group", "where", "contactGlow", "sound", "kind", "role", "strength", "pitch", "gain", "step"
        };

        internal static void CheckCues(JArray items, string path)
        {
            if (items == null) return;
            var names = new HashSet<string>();
            for (int i = 0; i < items.Count; ++i)
            {
                if (!(items[i] is JObject row) || row["cue"] == null) continue;
                string item = $"{path}[{i}]";
                CheckCue(row, item);
                if (!names.Add((string)row["cue"])) throw new RecipeError(item + ".cue", "같은 소리·조명 사건 이름이 둘이다");
            }
        }

        static void CheckCue(JObject e, string path)
        {
            foreach (var x in e.Properties())
                if (!CueFields.Contains(x.Name)) throw new RecipeError(path + "." + x.Name, "소리·조명 전용 사건에는 쓸 수 없는 값이다");
            foreach (var key in new[] { "cue", "mixAs", "group", "sound", "kind", "role" })
                if (e[key] != null && (e[key].Type != JTokenType.String || string.IsNullOrWhiteSpace((string)e[key])))
                    throw new RecipeError(path + "." + key, "빈 문자열은 쓸 수 없다");
            if (e["sound"] == null && e["contactGlow"] == null)
                throw new RecipeError(path + ".cue", "sound 또는 contactGlow가 필요하다");
            foreach (var key in new[] { "pitch", "gain", "strength" })
            {
                NeedNum(e, key, path, false);
                if (e[key] != null && (!IsNum(e[key]) || float.IsNaN((float)e[key]) || float.IsInfinity((float)e[key])))
                    throw new RecipeError(path + "." + key, "유한한 숫자가 필요하다");
            }
            if (e["step"] != null && e["step"].Type != JTokenType.Integer)
                throw new RecipeError(path + ".step", "정수여야 한다");
            if (e["contactGlow"] == null) return;
            if (e["where"] is JArray) NeedVec(e, "where", path, 3);
            else if (e["where"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)e["where"]))
                throw new RecipeError(path + ".where", "접촉광에 자리 이름 또는 위치 [x,y,z]가 필요하다");
            CheckGlow(e["contactGlow"], path + ".contactGlow");
        }

        static JArray CheckGlow(JToken token, string path)
        {
            if (!(token is JArray light) || light.Count != 5 ||
                light.Any(v => !IsNum(v) || float.IsNaN((float)v) || float.IsInfinity((float)v)) ||
                (float)light[3] <= 0 || (float)light[4] <= 0)
                throw new RecipeError(path, "[r,g,b,반경(m),지속시간(초)]이 필요하다");
            return light;
        }

        /// recipe, prefab, cue 중 하나. cue는 소리·조명 전용이며 발사체를 만들지 않는다.
        public static void CheckFx(JObject e, string path) => CheckFx(e, path, null);

        static void CheckFx(JObject e, string path, Dictionary<string, Actor> actors)
        {
            if (e == null) throw new RecipeError(path, "{at, recipe|prefab, where…} 꼴이어야 한다");
            if (e["cue"] != null) { CheckCue(e, path); return; }
            if (e["mixAs"] != null) throw new RecipeError(path + ".mixAs", "cue에만 지정한다");
            if (e["group"] != null && (e["group"].Type != JTokenType.String || string.IsNullOrWhiteSpace((string)e["group"])))
                throw new RecipeError(path + ".group", "미리보기 그룹 이름이 필요하다");
            bool r = e["recipe"] != null, pf = e["prefab"] != null;
            if (r == pf) throw new RecipeError(path, r ? "recipe와 prefab 중 하나만 쓴다" : "recipe(조립표 이름)나 prefab(띄울 프리팹 경로, 예: Assets/Bought/<꾸러미>/…/X.prefab)이 필요하다");
            CheckFxSource(e, path, actors);
            if (e["life"] != null && (e["life"].Type != JTokenType.Float && e["life"].Type != JTokenType.Integer || (float)e["life"] < 0f))
                throw new RecipeError(path + ".life", "0 이상의 초(프리팹이 내기를 멈출 때)");
            if (e["tail"] != null && (!pf || e["tail"].Type != JTokenType.Float && e["tail"].Type != JTokenType.Integer || (float)e["tail"] < 0f || (float)e["tail"] > 10f))
                throw new RecipeError(path + ".tail", "prefab fx에만, 0~10초(내기를 멈춘 뒤 남은 입자를 바래 거두는 시간, 기본 " + VfxForgePlayer.ForeignTail + ")");
            // 손잡이: tint(색 곱)·alpha(투명도 곱)는 recipe와 prefab 모두, rate(재생 빠르기)는 prefab 전용
            if (e["rate"] != null && !pf) throw new RecipeError(path + ".rate", "prefab fx에만 쓴다(조립표는 timing·speed로 바꾼다)");
            if (e["tint"] != null) PrefabTweak.ParseColor(e["tint"], path + ".tint");
            foreach (var k in new[] { "alpha", "rate" })
                if (e[k] != null && (e[k].Type != JTokenType.Float && e[k].Type != JTokenType.Integer || (float)e[k] <= 0f))
                    throw new RecipeError(path + "." + k, k == "alpha" ? "0보다 큰 곱(1 = 그대로, 0.5 = 반투명)" : "0보다 큰 빠르기(1 = 그대로, 2 = 두 배 빠름)");
            if (e["to"] != null)
            {
                if (e["to"].Type != JTokenType.String && e["to"].Type != JTokenType.Array) throw new RecipeError(path + ".to", "자리 이름(\"foe.chest\")이나 [x,y,z]");
                if (e["dur"] == null || e["dur"].Type != JTokenType.Float && e["dur"].Type != JTokenType.Integer || (float)e["dur"] <= 0f)
                    throw new RecipeError(path + ".dur", "to로 날리면 닿기까지 걸리는 초(dur > 0)가 필요하다");
                if (e["speed"] != null || e["seconds"] != null) throw new RecipeError(path + ".to", "to·dur와 speed·seconds는 함께 쓰지 않는다");
            }
            if (e["follow"] != null)
            {
                var ft = e["follow"].Type;
                if (ft == JTokenType.Float || ft == JTokenType.Integer)
                {
                    if ((float)e["follow"] <= 0f) throw new RecipeError(path + ".follow", "0보다 큰 초 또는 true/대상 자리");
                }
                else if (ft != JTokenType.Boolean && ft != JTokenType.String)
                    throw new RecipeError(path + ".follow", "true, 초(숫자), 또는 대상 자리(\"hero.rhand\")여야 한다");
            }
            if (e["followDur"] != null && (e["followDur"].Type != JTokenType.Float && e["followDur"].Type != JTokenType.Integer || (float)e["followDur"] <= 0f))
                throw new RecipeError(path + ".followDur", "0보다 큰 초여야 한다");
            if (e["align3D"] != null && e["align3D"].Type != JTokenType.Boolean)
                throw new RecipeError(path + ".align3D", "true 또는 false여야 한다");
            if (e["ease"] != null)
            {
                var ez = (string)e["ease"];
                if (ez != "linear" && ez != "in" && ez != "quad" && ez != "cubic" && ez != "out")
                    throw new RecipeError(path + ".ease", "linear, in, quad, cubic, out 중 하나여야 한다");
            }
            if (e["arcHeight"] != null && e["arcHeight"].Type != JTokenType.Float && e["arcHeight"].Type != JTokenType.Integer)
                throw new RecipeError(path + ".arcHeight", "포물선 최고 높이(m, 숫자)여야 한다");
            if (e["delayed"] != null && e["delayed"].Type != JTokenType.Boolean)
                throw new RecipeError(path + ".delayed", "true 또는 false여야 한다");
        }
    }
}
