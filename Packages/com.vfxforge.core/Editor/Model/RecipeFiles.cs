using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor
{
    /// 조립표 파일 읽기의 한 곳. 조립표 폴더(recipes) → 원형 폴더(archetypes) 순으로 찾고, extends를 풀어 평평한 조립표를 낸다.
    /// extends 풀기: 위 키는 자식이 덮고(객체는 깊게 합침), 겹은 이름으로 합친다(같은 이름이면 깊게 합침, "remove": true면 뺌, 새 이름은 뒤에 붙임).
    public static class RecipeFiles
    {
        /// 찾을 파일 경로(조립표 폴더 먼저). 없으면 null.
        public static string PathOf(Profile p, string name)
        {
            foreach (var dir in Folders(p))
            {
                var f = Path.Combine(Forge.ProjectRoot, dir, name + ".json");
                if (File.Exists(f)) return f;
            }
            return null;
        }

        public static bool Exists(Profile p, string name) => PathOf(p, name) != null;

        /// 파일을 읽고 extends를 풀어 낸다. name은 파일 이름(확장자 없이)이고 결과의 name이 된다.
        public static JObject Read(Profile p, string name, List<string> warnings = null)
        {
            var raw = ReadRaw(p, name, "name");
            if (raw["name"] != null && (string)raw["name"] != name) warnings?.Add($"name: 조립표 안 이름 '{raw["name"]}' 대신 파일 이름 '{name}'을 쓴다");
            raw["name"] = name;
            return Flatten(raw, n => ReadRaw(p, n, "extends"), "extends");
        }

        static IEnumerable<string> Folders(Profile p) => new[] { p.recipes, p.archetypes }.Where(d => !string.IsNullOrEmpty(d)).Distinct();

        static JObject ReadRaw(Profile p, string name, string errPath)
        {
            var f = PathOf(p, name) ?? throw new RecipeError(errPath, $"'{name}' 조립표가 없다({string.Join(", ", Folders(p).Select(d => d + "/" + name + ".json"))}) → 이름을 고치거나 파일을 만든다");
            try
            {
                var raw = JObject.Parse(File.ReadAllText(f));
                if (raw["name"] == null) raw["name"] = name;
                return raw;
            }
            catch (JsonReaderException e) { throw new RecipeError($"json(line {e.LineNumber})", $"{Path.GetFileName(f)}: {e.Message}"); }
        }

        /// extends를 푼다. find(이름)는 부모의 날 조립표(풀지 않은 것)를 주거나, 없으면 null.
        public static JObject Flatten(JObject raw, Func<string, JObject> find, string path)
        {
            var chain = new List<string> { (string)raw["name"] ?? "?" };
            return Flatten(raw, find, path, chain);
        }

        static JObject Flatten(JObject raw, Func<string, JObject> find, string path, List<string> chain)
        {
            var child = (JObject)raw.DeepClone();
            var ext = child["extends"];
            if (ext == null) return child;
            if (ext.Type != JTokenType.String || string.IsNullOrEmpty((string)ext)) throw new RecipeError(path, "부모 이름(문자열)이어야 한다");
            string pn = (string)ext;
            if (chain.Contains(pn)) throw new RecipeError(path, $"서로를 부모로 삼는다({string.Join(" → ", chain.Append(pn))}) → 한쪽의 extends를 지운다");
            var parentRaw = find(pn) ?? throw new RecipeError(path, $"부모 '{pn}'이 없다 → 원형 이름을 확인한다(vfx archetypes)");
            if (parentRaw["variants"] != null) throw new RecipeError(path, $"부모 '{pn}'에 variants가 있다 → 부모는 변형 없이 두고 자식에서 variants를 쓴다");
            parentRaw["name"] = pn;
            var parent = Flatten(parentRaw, find, path, new List<string>(chain) { pn });

            child.Remove("extends");
            var result = (JObject)parent.DeepClone();
            foreach (var prop in child.Properties())
            {
                if (prop.Name == "layers") continue;
                if (prop.Value is JObject co && result[prop.Name] is JObject po) result[prop.Name] = Merge(po, co);
                else result[prop.Name] = prop.Value.DeepClone();
            }
            if (child["layers"] is JArray cl) result["layers"] = MergeLayers(result["layers"] as JArray ?? new JArray(), cl);
            return result;
        }

        static JArray MergeLayers(JArray parent, JArray child)
        {
            var list = parent.Select(x => x.DeepClone()).ToList();
            for (int i = 0; i < child.Count; i++)
            {
                var c = child[i] as JObject ?? throw new RecipeError($"layers[{i}]", "객체가 아니다");
                string n = (string)c["name"] ?? throw new RecipeError($"layers[{i}].name", "이름이 없다(부모 겹과 이름으로 맞춘다)");
                int at = list.FindIndex(x => (string)x["name"] == n);
                bool remove = c["remove"] != null && c["remove"].Type == JTokenType.Boolean && (bool)c["remove"];
                if (remove)
                {
                    if (at < 0) throw new RecipeError($"layers[{i}].remove", $"부모에 '{n}' 겹이 없다({string.Join(", ", list.Select(x => (string)x["name"]))})");
                    list.RemoveAt(at);
                    continue;
                }
                if (at >= 0) list[at] = Merge((JObject)list[at], c);
                else list.Add(c.DeepClone());
            }
            return new JArray(list);
        }

        /// 객체는 깊게 합치고, 배열·값은 자식 것으로 바꾼다.
        static JObject Merge(JObject a, JObject b)
        {
            var r = (JObject)a.DeepClone();
            foreach (var prop in b.Properties())
                r[prop.Name] = prop.Value is JObject bo && r[prop.Name] is JObject ao ? Merge(ao, bo) : prop.Value.DeepClone();
            return r;
        }
    }
}
