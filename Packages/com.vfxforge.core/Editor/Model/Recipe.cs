using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 조립표의 어느 필드가 틀렸는지 경로("layers[1].time.sustain")와 함께 알린다.
    public class RecipeError : Exception
    {
        public string Path { get; }
        public RecipeError(string path, string message) : base($"{path}: {message}") { Path = path; }
    }

    public class TimingSpec
    {
        public float start, appear, peak, sustain, fade, sustainLevel = 1f, sweep;
        public bool sustainFlight;
    }

    public class JudgeSpec
    {
        public static readonly string[] Shapes = { "circle", "sector", "box", "band", "none" };
        public string shape = "none";
        public float start, end, angle, length;
        public bool flies;
    }

    public class LayerSpec
    {
        public string name, kind, material;
        /// 겹이 맡은 일(RecipeLoader.Roles). 없으면 null. 역할 검사(RoleRules)가 쓴다.
        public string role;
        /// 신호(VfxForgePlayer.Signal): on이면 그 신호 때 시작(start는 신호부터), until이면 그 신호 때 지운다. 없으면 null.
        public string on, until;
        public Anchor anchor = Anchor.Origin;
        public TimingSpec time = new TimingSpec();
        public JToken color;
        public float size = 1f;
        public Vector3 pos, rot;
        public int order;
        public JObject texture;
        public JObject @params = new JObject();
    }

    public class ScenarioSpec
    {
        public string name = "one";
        public float size = 1f, speed, seconds, endScale = 1f, stepDeg;
        public int count = 1;
    }

    public class RefItem
    {
        public string element;
        public List<string> layers = new List<string>();
    }

    public class RecipeDoc
    {
        public string name;
        public int seed;
        public JudgeSpec judge = new JudgeSpec();
        public List<LayerSpec> layers = new List<LayerSpec>();
        public List<ScenarioSpec> scenarios = new List<ScenarioSpec>();
        public List<RefItem> refs = new List<RefItem>();
        public JObject raw;
    }

    public static class RecipeLoader
    {
        public static readonly string[] LayerKeys = { "name", "kind", "role", "anchor", "time", "color", "size", "pos", "rot", "order", "material", "texture", "params", "on", "until" };
        public static readonly string[] TopKeys = { "name", "seed", "judge", "layers", "scenarios", "refs", "variants", "note", "extends", "about" };
        /// 겹 역할: 섬광(flash)·심(core)·몸통(body)·어두운 밑겹(under)·곁가지(secondary)·잔여(residue)·땅(ground)·화면(screen).
        public static readonly string[] Roles = { "flash", "core", "body", "under", "secondary", "residue", "ground", "screen" };

        public static RecipeDoc Parse(string json)
        {
            JObject raw;
            try { raw = JObject.Parse(json); }
            catch (JsonReaderException e) { throw new RecipeError($"json(line {e.LineNumber})", e.Message); }
            return FromJObject(raw);
        }

        public static RecipeDoc FromJObject(JObject raw)
        {
            var doc = new RecipeDoc { raw = raw };
            doc.name = Str(raw["name"], "name", "");
            doc.seed = (int)Num(raw["seed"], "seed", 1);
            if (raw["judge"] is JObject j)
            {
                doc.judge.shape = Str(j["shape"], "judge.shape", "none");
                if (Array.IndexOf(JudgeSpec.Shapes, doc.judge.shape) < 0)
                    throw new RecipeError("judge.shape", $"'{doc.judge.shape}'은 모르는 모양 ({string.Join(", ", JudgeSpec.Shapes)})");
                doc.judge.start = Num(j["start"], "judge.start", 0);
                doc.judge.end = Num(j["end"], "judge.end", 0);
                doc.judge.angle = Num(j["angle"], "judge.angle", 90);
                doc.judge.length = Num(j["length"], "judge.length", 1);
                doc.judge.flies = Bool(j["flies"], "judge.flies", false);
            }
            if (raw["layers"] is JArray layers)
                for (int i = 0; i < layers.Count; i++) doc.layers.Add(Layer(layers[i], $"layers[{i}]"));
            else throw new RecipeError("layers", "겹 목록(배열)이 없다");
            if (raw["scenarios"] is JArray sc)
                for (int i = 0; i < sc.Count; i++) doc.scenarios.Add(Scenario(sc[i], $"scenarios[{i}]"));
            if (doc.scenarios.Count == 0) doc.scenarios.Add(new ScenarioSpec());
            if (raw["refs"] is JArray refs)
                for (int i = 0; i < refs.Count; i++)
                {
                    var r = refs[i] as JObject ?? throw new RecipeError($"refs[{i}]", "객체가 아니다");
                    var item = new RefItem { element = Str(r["element"], $"refs[{i}].element", "") };
                    if (r["layers"] is JArray rl) foreach (var n in rl) item.layers.Add((string)n);
                    doc.refs.Add(item);
                }
            return doc;
        }

        static LayerSpec Layer(JToken t, string path)
        {
            var o = t as JObject ?? throw new RecipeError(path, "객체가 아니다");
            var l = new LayerSpec
            {
                name = Str(o["name"], path + ".name", null) ?? throw new RecipeError(path + ".name", "이름이 없다"),
                kind = Str(o["kind"], path + ".kind", null) ?? throw new RecipeError(path + ".kind", "종류가 없다"),
                material = Str(o["material"], path + ".material", null),
                role = Str(o["role"], path + ".role", null),
                on = Str(o["on"], path + ".on", null),
                until = Str(o["until"], path + ".until", null),
                anchor = AnchorOf(o["anchor"], path + ".anchor"),
                color = o["color"],
                size = Num(o["size"], path + ".size", 1),
                pos = Vec(o["pos"], path + ".pos"),
                rot = Vec(o["rot"], path + ".rot"),
                order = (int)Num(o["order"], path + ".order", 0),
                texture = o["texture"] as JObject,
                @params = o["params"] as JObject ?? new JObject(),
            };
            if (o["time"] is JObject tm)
            {
                string tp = path + ".time";
                l.time.start = Num(tm["start"], tp + ".start", 0);
                l.time.appear = Num(tm["appear"], tp + ".appear", 0);
                l.time.peak = Num(tm["peak"], tp + ".peak", 0);
                l.time.fade = Num(tm["fade"], tp + ".fade", 0);
                l.time.sustainLevel = Num(tm["sustainLevel"], tp + ".sustainLevel", 1);
                l.time.sweep = Num(tm["sweep"], tp + ".sweep", 0);
                var s = tm["sustain"];
                if (s != null && s.Type == JTokenType.String)
                {
                    if ((string)s != "flight") throw new RecipeError(tp + ".sustain", "숫자(초)나 \"flight\"여야 한다");
                    l.time.sustainFlight = true;
                }
                else l.time.sustain = Num(s, tp + ".sustain", 0);
            }
            return l;
        }

        static ScenarioSpec Scenario(JToken t, string path)
        {
            var o = t as JObject ?? throw new RecipeError(path, "객체가 아니다");
            return new ScenarioSpec
            {
                name = Str(o["name"], path + ".name", "one"),
                size = Num(o["size"], path + ".size", 1),
                speed = Num(o["speed"], path + ".speed", 0),
                seconds = Num(o["seconds"], path + ".seconds", 0),
                endScale = Num(o["endScale"], path + ".endScale", 1),
                stepDeg = Num(o["stepDeg"], path + ".stepDeg", 0),
                count = (int)Num(o["count"], path + ".count", 1),
            };
        }

        public static Anchor AnchorOf(JToken t, string path)
        {
            switch (Str(t, path, "origin"))
            {
                case "origin": return Anchor.Origin;
                case "projectile": return Anchor.Projectile;
                case "landing": return Anchor.Landing;
                default: throw new RecipeError(path, "origin, projectile, landing 중 하나여야 한다");
            }
        }

        public static float Num(JToken t, string path, float def)
        {
            if (t == null || t.Type == JTokenType.Null) return def;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (float)t;
            throw new RecipeError(path, $"숫자여야 한다(지금: {t.ToString(Formatting.None)})");
        }

        static string Str(JToken t, string path, string def)
        {
            if (t == null || t.Type == JTokenType.Null) return def;
            if (t.Type == JTokenType.String) return (string)t;
            throw new RecipeError(path, "글자여야 한다");
        }

        static bool Bool(JToken t, string path, bool def)
        {
            if (t == null || t.Type == JTokenType.Null) return def;
            if (t.Type == JTokenType.Boolean) return (bool)t;
            throw new RecipeError(path, "true나 false여야 한다");
        }

        public static Vector3 Vec(JToken t, string path)
        {
            if (t == null || t.Type == JTokenType.Null) return Vector3.zero;
            if (t is JArray a && a.Count == 3)
                return new Vector3(Num(a[0], path + "[0]", 0), Num(a[1], path + "[1]", 0), Num(a[2], path + "[2]", 0));
            throw new RecipeError(path, "[x, y, z]여야 한다");
        }

        public static string Format(JToken v) =>
            v.Type == JTokenType.Float ? ((double)v).ToString("0.###", CultureInfo.InvariantCulture)
            : v.Type == JTokenType.String ? (string)v
            : v.ToString(Formatting.None);
    }
}
