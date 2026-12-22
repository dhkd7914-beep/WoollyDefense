using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 장면 대본에서 사람이 확인할 순간과 시점, 겹쳐 볼 기준 그림을 읽는다.
    /// 사건 시각은 동작을 읽은 뒤 풀 수 있도록 원래의 숫자 또는 문자열을 보존한다.
    public class ReviewPlan
    {
        public string intent, motif;
        public List<Beat> beats = new List<Beat>();
        public List<View> views = new List<View>();
        public Reference reference;

        public class Beat
        {
            public string name, expect;
            public JToken at;
            public int holdFrame;
        }

        public class View
        {
            public string name;
            public float yaw, pitch, distance, fov;
            public Vector3 target;
        }

        public class Reference
        {
            public string file, beat;
            public float[] anchor, target;
            public float scale, opacity;
        }

        public static ReviewPlan Parse(JObject scene)
        {
            if (scene?["review"] == null) return null;
            var r = Fields(scene["review"], "review", "intent", "motif", "beats", "views", "reference");
            var plan = new ReviewPlan
            {
                intent = Text(r["intent"], "review.intent"),
                motif = Text(r["motif"], "review.motif")
            };

            if (!(r["beats"] is JArray beats) || beats.Count < 1 || beats.Count > 24)
                throw new RecipeError("review.beats", "확인할 순간을 1~24개 배열로 적는다");
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < beats.Count; i++)
            {
                string p = $"review.beats[{i}]";
                var b = Fields(beats[i], p, "name", "at", "expect", "holdFrame");
                var offset = b["holdFrame"];
                if (offset != null && (offset.Type != JTokenType.Integer || (double)offset < 0 || (double)offset > int.MaxValue))
                    throw new RecipeError(p + ".holdFrame", "멈춤 안에서 몇 장 뒤인지 0 이상의 정수로 적는다");
                plan.beats.Add(new Beat
                {
                    name = Name(b, p, names),
                    at = Time(b["at"], p + ".at"),
                    holdFrame = (int?)offset ?? 0,
                    expect = Text(b["expect"], p + ".expect")
                });
            }

            if (r["views"] != null)
            {
                if (!(r["views"] is JArray views) || views.Count > 3)
                    throw new RecipeError("review.views", "추가 시점은 최대 3개까지 배열로 적는다");
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "main" };
                for (int i = 0; i < views.Count; i++)
                {
                    string p = $"review.views[{i}]";
                    var v = Fields(views[i], p, "name", "yaw", "pitch", "distance", "fov", "target");
                    var view = new View
                    {
                        name = Name(v, p, labels),
                        yaw = Number(v["yaw"], p + ".yaw"),
                        pitch = Number(v["pitch"], p + ".pitch", -90, 90),
                        distance = Number(v["distance"], p + ".distance"),
                        fov = Number(v["fov"], p + ".fov", 1, 179)
                    };
                    if (view.distance <= 0) throw new RecipeError(p + ".distance", "거리는 0보다 커야 한다");
                    if (view.name.Contains("=")) throw new RecipeError(p + ".name", "시점 이름에 =는 쓸 수 없다");
                    if (!(v["target"] is JArray a) || a.Count != 3)
                        throw new RecipeError(p + ".target", "[x, y, z]가 필요하다");
                    for (int k = 0; k < 3; k++) view.target[k] = Number(a[k], $"{p}.target[{k}]");
                    plan.views.Add(view);
                }
            }

            if (r["reference"] != null)
            {
                const string p = "review.reference";
                var f = Fields(r["reference"], p, "file", "anchor", "target", "scale", "opacity", "beat");
                var image = new Reference
                {
                    file = Text(f["file"], p + ".file"),
                    anchor = UV(f["anchor"], p + ".anchor"),
                    target = UV(f["target"], p + ".target"),
                    scale = f["scale"] == null ? 1f : Number(f["scale"], p + ".scale", 0.05f, 10f),
                    opacity = f["opacity"] == null ? 0.5f : Number(f["opacity"], p + ".opacity", 0, 1),
                    beat = f["beat"] == null ? plan.beats[0].name : Text(f["beat"], p + ".beat")
                };
                if (!names.Contains(image.beat)) throw new RecipeError(p + ".beat", $"'{image.beat}'은 review.beats에 없는 이름이다");
                try
                {
                    var ext = Path.GetExtension(image.file).ToLowerInvariant();
                    if ((ext != ".png" && ext != ".jpg" && ext != ".jpeg") || string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(image.file)))
                        throw new RecipeError(p + ".file", "png, jpg, jpeg 그림 경로가 필요하다");
                }
                catch (ArgumentException) { throw new RecipeError(p + ".file", "잘못된 그림 경로다"); }
                plan.reference = image;
            }
            return plan;
        }

        static JObject Fields(JToken t, string path, params string[] keys)
        {
            if (!(t is JObject o)) throw new RecipeError(path, "객체여야 한다");
            foreach (var f in o.Properties())
                if (Array.IndexOf(keys, f.Name) < 0) throw new RecipeError(path + "." + f.Name, $"모르는 항목이다. 쓸 수 있는 항목은 {string.Join(", ", keys)}");
            return o;
        }

        static string Text(JToken t, string path)
        {
            if (t?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)t))
                throw new RecipeError(path, "빈칸이 아닌 문자열이 필요하다");
            return ((string)t).Trim();
        }

        static string Name(JObject o, string path, HashSet<string> names)
        {
            var name = Text(o["name"], path + ".name");
            if (name == "__proto__" || !names.Add(name))
                throw new RecipeError(path + ".name", $"'{name}'은 이미 쓰거나 예약한 이름이다");
            return name;
        }

        static float Number(JToken t, string path, float min = float.MinValue, float max = float.MaxValue)
        {
            if (t?.Type != JTokenType.Integer && t?.Type != JTokenType.Float)
                throw new RecipeError(path, "숫자가 필요하다");
            float x;
            try { x = (float)t; }
            catch (OverflowException) { throw new RecipeError(path, "숫자가 너무 크다"); }
            if (float.IsNaN(x) || float.IsInfinity(x)) throw new RecipeError(path, "유한한 숫자가 필요하다");
            if (x < min || x > max) throw new RecipeError(path, $"{min}~{max} 사이여야 한다");
            return x;
        }

        static float[] UV(JToken t, string path)
        {
            if (t == null) return new[] { 0.5f, 0.5f };
            if (!(t is JArray a) || a.Count != 2) throw new RecipeError(path, "[u, v]가 필요하다");
            return new[] { Number(a[0], path + "[0]", 0, 1), Number(a[1], path + "[1]", 0, 1) };
        }

        // SeqTimes.Parse의 공개 함수는 배우 사건만 받는다. 발사체 도착도 허용한다.
        static readonly Regex Arrival = new Regex(@"\A[^:#@+\-\s]+:arrive(?<offset>[+-]\d*\.?\d+)?\z");

        static JToken Time(JToken t, string path)
        {
            if (t?.Type != JTokenType.String)
            {
                if (Number(t, path) < 0) throw new RecipeError(path, "장면 시각은 0초 이상이어야 한다");
                return t.DeepClone();
            }
            var s = (string)t;
            try
            {
                float offset = 0f;
                var m = Arrival.Match(s);
                if (!m.Success) offset = SeqTimes.Parse(s, path).offset;
                else if (m.Groups["offset"].Success) offset = float.Parse(m.Groups["offset"].Value, CultureInfo.InvariantCulture);
                if (float.IsInfinity(offset) || float.IsNaN(offset)) throw new RecipeError(path, "사건의 시간차가 너무 크다");
            }
            catch (Exception e) when (e is OverflowException || e is FormatException)
            { throw new RecipeError(path, "사건의 순번이나 시간차를 확인한다"); }
            return t.DeepClone();
        }
    }
}
