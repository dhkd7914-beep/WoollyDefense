using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 모습: 색·결·밝기·섞기 방식. Assets/VfxForge/Looks/&lt;이름&gt;.json. 레시피는 그대로 두고 모습만 바꿔 다시 굽는다.
    public class Look
    {
        public string name, style = "light";
        public Dictionary<string, Color> palette = new Dictionary<string, Color>();
        public Dictionary<string, string> textures = new Dictionary<string, string>();
        public Dictionary<string, float> intensity = new Dictionary<string, float>();
        /// 미리보기 무대(bind·seq): ground·sky·backdrop·backdropHide·volume. 없으면 설정 파일 무대. 먹은 밝은 종이 위에서 본다.
        public JObject stage;
        /// 이어받은 모습들을 합친 원문(해시·기록용).
        public string json = "{}";
    }

    public static class LookLoader
    {
        public static readonly string[] Styles = { "light", "ink" };
        static readonly string[] Keys = { "base", "style", "palette", "textures", "intensity", "stage", "note" };

        public static Look Load(string name, Profile p) =>
            Resolve(name, n =>
            {
                var path = Path.Combine(Forge.ProjectRoot, p.looks, n + ".json");
                return File.Exists(path) ? File.ReadAllText(path) : null;
            });

        public static List<string> Names(Profile p)
        {
            var dir = Path.Combine(Forge.ProjectRoot, p.looks);
            return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).ToList() : new List<string>();
        }

        /// readJson(이름) → 원문(없으면 null). base를 거슬러 올라가 위에서부터 덮는다.
        public static Look Resolve(string name, Func<string, string> readJson)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '/', '\\', '.', '@' }) >= 0)
                throw new RecipeError("look", "look은 모습 파일 이름(확장자 없이)이다");
            var chain = new List<(string name, JObject o)>();
            var seen = new List<string>();
            string cur = name;
            while (cur != null)
            {
                if (seen.Contains(cur))
                    throw new RecipeError($"looks/{seen[seen.Count - 1]}.base", $"이어받기가 돌고 돈다: {string.Join(" → ", seen)} → {cur}");
                seen.Add(cur);
                var text = readJson(cur) ?? throw new RecipeError(chain.Count == 0 ? $"looks/{cur}" : $"looks/{chain[chain.Count - 1].name}.base", $"'{cur}' 모습 파일이 없다");
                JObject o;
                try { o = JObject.Parse(text); }
                catch (Newtonsoft.Json.JsonException e) { throw new RecipeError($"looks/{cur}", e.Message); }
                foreach (var prop in o.Properties())
                    if (!Keys.Contains(prop.Name)) throw new RecipeError($"looks/{cur}.{prop.Name}", $"모르는 키다({string.Join(", ", Keys)})");
                chain.Add((cur, o));
                var b = o["base"];
                cur = b == null || b.Type == JTokenType.Null ? null
                    : b.Type == JTokenType.String ? (string)b : throw new RecipeError($"looks/{cur}.base", "모습 이름 글자여야 한다");
            }

            var look = new Look { name = name };
            var merged = new JObject();
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var (n, o) = chain[i];
                string P = "looks/" + n;
                if (o["style"] != null)
                {
                    var s = o["style"].Type == JTokenType.String ? (string)o["style"] : null;
                    if (!Styles.Contains(s)) throw new RecipeError(P + ".style", $"{string.Join(", ", Styles)} 중 하나여야 한다");
                    look.style = s;
                }
                if (o["palette"] != null)
                    foreach (var prop in Obj(o["palette"], P + ".palette").Properties())
                        look.palette[prop.Name] = ProfileLoader.Col(prop.Value, $"{P}.palette.{prop.Name}");
                if (o["textures"] != null)
                    foreach (var prop in Obj(o["textures"], P + ".textures").Properties())
                        look.textures[prop.Name] = prop.Value.Type == JTokenType.String ? (string)prop.Value
                            : throw new RecipeError($"{P}.textures.{prop.Name}", "텍스처 에셋 경로 글자여야 한다");
                if (o["intensity"] != null)
                    foreach (var prop in Obj(o["intensity"], P + ".intensity").Properties())
                        look.intensity[prop.Name] = RecipeLoader.Num(prop.Value, $"{P}.intensity.{prop.Name}", 1f);
                if (o["stage"] != null)
                {
                    var st = Obj(o["stage"], P + ".stage");
                    if (look.stage == null) look.stage = (JObject)st.DeepClone();
                    else look.stage.Merge(st, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace, MergeNullValueHandling = MergeNullValueHandling.Merge });
                }
                merged.Merge(o, new JsonMergeSettings { MergeArrayHandling = MergeArrayHandling.Replace });
            }
            merged.Remove("base");
            look.json = merged.ToString(Newtonsoft.Json.Formatting.None);
            return look;
        }

        static JObject Obj(JToken t, string path) => t as JObject ?? throw new RecipeError(path, "객체여야 한다");
    }
}
