using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor
{
    /// 묶음: 어떤 사건에 어떤 레시피를 띄울지. Assets/VfxForge/Sets/&lt;이름&gt;.json.
    public class SetSpec
    {
        public string name, look;
        /// 사건 종류 → 규칙 목록(위에서부터 when이 맞는 첫 규칙).
        public Dictionary<string, List<JObject>> on = new Dictionary<string, List<JObject>>();
        /// 동작 이름 → "종류#순번" → 규칙 목록.
        public Dictionary<string, Dictionary<string, List<JObject>>> clips = new Dictionary<string, Dictionary<string, List<JObject>>>();
        public string Prefix => "sets/" + name;
    }

    public static class SetLoader
    {
        static readonly string[] Keys = { "base", "look", "on", "clips", "note" };
        static readonly string[] RuleKeys = { "recipe", "when", "size", "stop", "shake", "sound", "role", "note" };
        public static readonly string[] Fields = { "speed", "angle", "radius", "strength", "length", "recovery" };
        static readonly Regex Clause = new Regex(@"^\s*([A-Za-z]+)\s*(>=|<=|==|>|<)\s*(-?\d+(?:\.\d+)?)\s*$");

        public static SetSpec Load(string name, Profile p) =>
            Parse(Read(name, p) ?? throw new RecipeError("set", $"묶음 파일이 없다: {p.sets}/{name}.json"), name, n => Read(n, p));

        static string Read(string name, Profile p)
        {
            var path = Path.Combine(Forge.ProjectRoot, p.sets, name + ".json");
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        /// readOther(이름) → base 묶음 원문(없으면 null).
        public static SetSpec Parse(string json, string name, Func<string, string> readOther) => Parse(json, name, readOther, new List<string>());

        static SetSpec Parse(string json, string name, Func<string, string> readOther, List<string> seen)
        {
            if (seen.Contains(name)) throw new RecipeError($"sets/{seen[seen.Count - 1]}.base", $"이어받기가 돌고 돈다: {string.Join(" → ", seen)} → {name}");
            seen.Add(name);
            var s = new SetSpec { name = name };
            string P = s.Prefix;
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException e) { throw new RecipeError(P, e.Message); }
            foreach (var prop in o.Properties())
                if (!Keys.Contains(prop.Name)) throw new RecipeError($"{P}.{prop.Name}", $"모르는 키다({string.Join(", ", Keys)})");

            if (o["base"] != null)
            {
                var bn = o["base"].Type == JTokenType.String ? (string)o["base"] : throw new RecipeError(P + ".base", "묶음 이름 글자여야 한다");
                var bj = readOther?.Invoke(bn) ?? throw new RecipeError(P + ".base", $"'{bn}' 묶음 파일이 없다");
                var b = Parse(bj, bn, readOther, seen);
                s.look = b.look;
                foreach (var kv in b.on) s.on[kv.Key] = kv.Value;
                foreach (var kv in b.clips) s.clips[kv.Key] = kv.Value;
            }
            if (o["look"] != null) s.look = o["look"].Type == JTokenType.String ? (string)o["look"] : throw new RecipeError(P + ".look", "모습 이름 글자여야 한다");
            if (o["on"] != null)
                foreach (var prop in Obj(o["on"], P + ".on").Properties())
                    s.on[prop.Name] = Rules(prop.Value, $"{P}.on.{prop.Name}");
            if (o["clips"] != null)
                foreach (var clip in Obj(o["clips"], P + ".clips").Properties())
                {
                    var d = s.clips.TryGetValue(clip.Name, out var ex) ? new Dictionary<string, List<JObject>>(ex) : new Dictionary<string, List<JObject>>();
                    foreach (var key in Obj(clip.Value, $"{P}.clips.{clip.Name}").Properties())
                        d[key.Name] = Rules(key.Value, $"{P}.clips.{clip.Name}.{key.Name}");
                    s.clips[clip.Name] = d;
                }
            return s;
        }

        static List<JObject> Rules(JToken t, string path)
        {
            var a = t as JArray ?? throw new RecipeError(path, "규칙 목록이어야 한다");
            var list = new List<JObject>();
            for (int i = 0; i < a.Count; i++)
            {
                string rp = $"{path}[{i}]";
                var r = a[i] as JObject ?? throw new RecipeError(rp, "객체여야 한다");
                foreach (var prop in r.Properties())
                    if (!RuleKeys.Contains(prop.Name)) throw new RecipeError($"{rp}.{prop.Name}", $"모르는 키다({string.Join(", ", RuleKeys)})");
                if (r["recipe"] == null || r["recipe"].Type != JTokenType.String) throw new RecipeError(rp + ".recipe", "레시피 이름 글자가 필요하다");
                if (r["when"] != null) ParseWhen(r["when"].Type == JTokenType.String ? (string)r["when"] : null, rp + ".when");
                RecipeLoader.Num(r["size"], rp + ".size", 1f);
                RecipeLoader.Num(r["stop"], rp + ".stop", 0f);
                Shake(r["shake"], rp + ".shake");
                if (r["sound"] != null && r["sound"].Type != JTokenType.String) throw new RecipeError(rp + ".sound", "소리 이름 글자여야 한다");
                list.Add(r);
            }
            return list;
        }

        /// "angle >= 60 and speed < 9". 필드: speed, angle, radius, strength, length.
        public static VfxCond[] ParseWhen(string expr, string path)
        {
            if (string.IsNullOrWhiteSpace(expr)) throw new RecipeError(path, "'<필드> <비교> <숫자>'를 and로 이은 글자여야 한다");
            var parts = Regex.Split(expr, @"\s+and\s+", RegexOptions.IgnoreCase);
            var list = new List<VfxCond>();
            foreach (var part in parts)
            {
                var m = Clause.Match(part);
                if (!m.Success) throw new RecipeError(path, $"'{part.Trim()}'을 못 읽는다. '<필드> <비교> <숫자>'(비교: >= <= > < ==)를 and로 잇는다");
                var f = m.Groups[1].Value;
                if (!Fields.Contains(f)) throw new RecipeError(path, $"'{f}'은 모르는 필드다({string.Join(", ", Fields)})");
                list.Add(new VfxCond { field = f, op = m.Groups[2].Value, value = float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) });
            }
            return list.ToArray();
        }

        public static UnityEngine.Vector2 Shake(JToken t, string path)
        {
            if (t == null || t.Type == JTokenType.Null) return UnityEngine.Vector2.zero;
            if (t is JArray a && a.Count == 2) return new UnityEngine.Vector2(RecipeLoader.Num(a[0], path, 0f), RecipeLoader.Num(a[1], path, 0f));
            throw new RecipeError(path, "[세기, 초]여야 한다");
        }

        /// 없는 레시피, 모르는 사건 종류, 틀린 "종류#순번" 키.
        public static List<string> Check(SetSpec s, Profile p)
        {
            var problems = new List<string>();
            string P = s.Prefix;
            void Recipes(List<JObject> rules, string path)
            {
                for (int i = 0; i < rules.Count; i++)
                {
                    var name = (string)rules[i]["recipe"];
                    if (!RecipeFiles.Exists(p, name))
                        problems.Add($"{path}[{i}].recipe: '{name}' 레시피가 없다({p.recipes}, {p.archetypes})");
                }
            }
            foreach (var kv in s.on)
            {
                if (!VfxMotionEvent.Kinds.Contains(kv.Key)) { problems.Add($"{P}.on.{kv.Key}: 모르는 사건 종류({string.Join(", ", VfxMotionEvent.Kinds)})"); continue; }
                Recipes(kv.Value, $"{P}.on.{kv.Key}");
            }
            foreach (var clip in s.clips)
                foreach (var kv in clip.Value)
                {
                    string kp = $"{P}.clips.{clip.Key}.{kv.Key}";
                    if (!TryKey(kv.Key, out var kind, out _) || !VfxMotionEvent.Kinds.Contains(kind)) { problems.Add($"{kp}: '종류#순번'이어야 한다(예: swing#2)"); continue; }
                    Recipes(kv.Value, kp);
                }
            return problems;
        }

        public static bool TryKey(string key, out string kind, out int index)
        {
            kind = null; index = -1;
            var parts = key.Split('#');
            if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out index) || index < 0) return false;
            kind = parts[0];
            return true;
        }

        static JObject Obj(JToken t, string path) => t as JObject ?? throw new RecipeError(path, "객체여야 한다");
    }
}
