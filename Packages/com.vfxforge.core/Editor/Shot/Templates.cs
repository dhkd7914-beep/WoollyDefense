using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor.Shot
{
    /// 원형(p.archetypes의 a_*.json, 검증된 출발점)과 장면 틀(p.scenes의 t_*.json)을 꺼낸다.
    /// 원형의 about: { summary, beat{anticipation,peak,dissipate}, knobs[{path,range,note}], sources, status }.
    public static class Templates
    {
        public static List<(string name, string summary, string status)> List(Profile p)
        {
            var o = new List<(string, string, string)>();
            foreach (var f in Files(p.archetypes))
            {
                var about = Parse(f)?["about"] as JObject;
                o.Add((Path.GetFileNameWithoutExtension(f), (string)about?["summary"] ?? "", (string)about?["status"] ?? ""));
            }
            foreach (var f in Files(p.scenes)) o.Add((Path.GetFileNameWithoutExtension(f), Parse(f)?["about"]?.ToString() ?? "", "장면 틀"));
            return o;
        }

        /// 원형을 이어받는 조립표 틀: knob이 있는 겹만, knob 값만 지금 값으로. 나머지는 부모에서 온다.
        public static JObject For(JObject archetype, string name)
        {
            var layers = new JArray();
            var top = new JObject { ["name"] = "fx_new", ["extends"] = name };
            var src = (archetype["layers"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            var knobs = (archetype["about"]?["knobs"] as JArray ?? new JArray()).OfType<JObject>().Select(k => (string)k["path"]).Where(k => !string.IsNullOrEmpty(k)).ToList();
            foreach (var path in knobs)
            {
                var parts = path.Split('.');
                if (parts.Length >= 3 && parts[0] == "layers")
                {
                    var from = src.FirstOrDefault(l => (string)l["name"] == parts[1]);
                    if (from == null) continue;
                    var to = layers.OfType<JObject>().FirstOrDefault(l => (string)l["name"] == parts[1]);
                    if (to == null) layers.Add(to = new JObject { ["name"] = parts[1] });
                    Copy(from, to, parts.Skip(2).ToArray());
                }
                else Copy(archetype, top, parts);
            }
            // 겹 순서는 원형 순서대로
            top["layers"] = new JArray(src.Select(l => layers.OfType<JObject>().FirstOrDefault(x => (string)x["name"] == (string)l["name"])).Where(x => x != null));
            return top;
        }

        /// 이름 하나: 원형이면 about과 틀, 장면 틀이면 대본, 없으면 있는 이름 목록과 함께 오류.
        public static object Get(Profile p, string name)
        {
            var a = Files(p.archetypes).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == name);
            if (a != null)
            {
                var j = Parse(a);
                if (j == null) return new { error = $"{name}: JSON을 읽을 수 없다", path = Rel(p.archetypes, name) };
                return new { kind = "archetype", name, file = Rel(p.archetypes, name), about = j["about"], template = For(j, name) };
            }
            var s = Files(p.scenes).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == name);
            if (s != null) return new { kind = "scene", name, file = Rel(p.scenes, name), script = Parse(s) };
            var names = List(p).Select(x => x.name).ToList();
            return new { error = $"'{name}' 원형·장면 틀이 없다. 있는 것: {(names.Count == 0 ? "(없음)" : string.Join(", ", names))}", path = "name" };
        }

        static void Copy(JObject from, JObject to, string[] parts)
        {
            JToken v = from;
            foreach (var k in parts) { v = (v as JObject)?[k]; if (v == null) return; }
            var o = to;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (!(o[parts[i]] is JObject next)) o[parts[i]] = next = new JObject();
                o = next;
            }
            o[parts[parts.Length - 1]] = v.DeepClone();
        }

        static IEnumerable<string> Files(string dir)
        {
            var abs = Path.Combine(Forge.ProjectRoot, dir ?? "");
            return string.IsNullOrEmpty(dir) || !Directory.Exists(abs) ? Enumerable.Empty<string>() : Directory.GetFiles(abs, "*.json").OrderBy(f => f);
        }

        static JObject Parse(string f)
        {
            try { return JObject.Parse(File.ReadAllText(f)); }
            catch (JsonReaderException) { return null; }
        }

        static string Rel(string dir, string name) => $"{dir.TrimEnd('/')}/{name}.json";
    }
}
