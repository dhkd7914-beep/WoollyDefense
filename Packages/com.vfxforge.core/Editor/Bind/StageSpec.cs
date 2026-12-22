using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Bind
{
    /// 무대 파일 한 줄: 게임이 이 동작을 트는 방식. 동작 시각 from~to(-1 = 끝)를 repeat번, speed 빠르기로.
    /// moves: 한 번 틀 때마다 (시작 초, 끝 초, 몸 앞 기준 옮김[x,y,z]) — 시각은 그 회차 시작부터 장면 초.
    public class StageClip
    {
        public float from, to = -1f;
        public int repeat = 1;
        public float speed = 1f;
        public List<(float s, float e, Vector3 by)> moves = new List<(float, float, Vector3)>();
    }

    /// Assets/VfxForge/Stages/&lt;이름&gt;.json: { "&lt;동작 이름&gt;": {...}, "*": 기본 }.
    public static class StageLoader
    {
        static readonly string[] Keys = { "from", "to", "repeat", "speed", "moves", "note" };

        public static Dictionary<string, StageClip> Load(string name, Profile p)
        {
            var path = Path.Combine(Forge.ProjectRoot, p.stages, name + ".json");
            if (!File.Exists(path)) throw new RecipeError("--stage", $"무대 파일이 없다: {p.stages}/{name}.json");
            return Parse(File.ReadAllText(path), name);
        }

        public static Dictionary<string, StageClip> Parse(string json, string name)
        {
            string P = "stages/" + name;
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException e) { throw new RecipeError(P, e.Message); }
            var d = new Dictionary<string, StageClip>();
            foreach (var prop in o.Properties())
            {
                if (prop.Name == "note") continue;
                string cp = $"{P}.{prop.Name}";
                var c = prop.Value as JObject ?? throw new RecipeError(cp, "객체여야 한다");
                foreach (var k in c.Properties())
                    if (!Keys.Contains(k.Name)) throw new RecipeError($"{cp}.{k.Name}", $"모르는 키다({string.Join(", ", Keys)})");
                var s = new StageClip
                {
                    from = RecipeLoader.Num(c["from"], cp + ".from", 0f),
                    to = RecipeLoader.Num(c["to"], cp + ".to", -1f),
                    repeat = Mathf.Max(1, Mathf.RoundToInt(RecipeLoader.Num(c["repeat"], cp + ".repeat", 1f))),
                    speed = RecipeLoader.Num(c["speed"], cp + ".speed", 1f),
                };
                if (s.speed <= 0f) throw new RecipeError(cp + ".speed", "0보다 커야 한다");
                if (s.to >= 0f && s.to <= s.from) throw new RecipeError(cp + ".to", "from보다 커야 한다");
                if (c["moves"] != null)
                {
                    var arr = c["moves"] as JArray ?? throw new RecipeError(cp + ".moves", "[[시작, 끝, [x,y,z]], ...] 목록이어야 한다");
                    for (int i = 0; i < arr.Count; i++)
                    {
                        string mp = $"{cp}.moves[{i}]";
                        if (!(arr[i] is JArray m) || m.Count != 3) throw new RecipeError(mp, "[시작 초, 끝 초, [x,y,z]]여야 한다");
                        float a = RecipeLoader.Num(m[0], mp, 0f), b = RecipeLoader.Num(m[1], mp, 0f);
                        if (b <= a) throw new RecipeError(mp, "끝이 시작보다 커야 한다");
                        s.moves.Add((a, b, RecipeLoader.Vec(m[2], mp)));
                    }
                }
                d[prop.Name] = s;
            }
            return d;
        }
    }
}
