using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor
{
    public class VariantDoc
    {
        public string id, label;
        public JObject doc;
    }

    /// 조립표의 "variants"를 펼쳐 안 목록을 만든다.
    /// 경로는 "<겹이름>.<키>": 겹 공통 필드(size, pos, time.peak …)면 그 필드, 아니면 params.<키>.
    /// 첫 마디가 겹 이름이 아니면 맨 위 필드(seed, judge.*).
    public static class Variants
    {
        static readonly string[] Common = { "size", "pos", "rot", "order", "material", "color", "anchor", "time", "texture", "kind" };
        static readonly string[] Top = { "seed", "judge" };

        public static List<VariantDoc> Expand(JObject raw, int cap, out bool capped)
        {
            capped = false;
            var v = raw["variants"];
            if (v == null || v.Type == JTokenType.Null || (v is JObject vo0 && !vo0.HasValues))
                return new List<VariantDoc> { new VariantDoc { id = "base", label = "base", doc = Strip(raw) } };

            var combos = new List<List<(string path, JToken value)>>();
            if (v is JArray arr)
            {
                foreach (var item in arr)
                {
                    if (!(item is JObject io)) throw new RecipeError("variants", "배열이면 항목마다 {경로: 값} 객체여야 한다");
                    combos.Add(io.Properties().Select(p => (p.Name, p.Value)).ToList());
                }
            }
            else if (v is JObject vo)
            {
                var axes = vo.Properties().Select(p =>
                {
                    if (!(p.Value is JArray vals) || vals.Count == 0) throw new RecipeError("variants." + p.Name, "값 배열이어야 한다");
                    return (p.Name, vals.ToList());
                }).ToList();
                combos.Add(new List<(string, JToken)>());
                foreach (var (name, vals) in axes)   // 마지막 변수가 가장 빨리 바뀐다
                {
                    var next = new List<List<(string, JToken)>>();
                    foreach (var c in combos)
                        foreach (var val in vals)
                            next.Add(new List<(string, JToken)>(c) { (name, val) });
                    combos = next;
                }
            }
            else throw new RecipeError("variants", "객체나 배열이어야 한다");

            if (combos.Count > cap) { combos = combos.Take(cap).ToList(); capped = true; }

            var result = new List<VariantDoc>();
            for (int i = 0; i < combos.Count; i++)
            {
                var doc = Strip(raw);
                foreach (var (path, value) in combos[i]) Set(doc, path, value);
                result.Add(new VariantDoc
                {
                    id = $"v{i + 1:00}",
                    label = string.Join(" ", combos[i].Select(c => $"{c.path.Split('.').Last()}={RecipeLoader.Format(c.value)}")),
                    doc = doc,
                });
            }
            return result;
        }

        static JObject Strip(JObject raw)
        {
            var d = (JObject)raw.DeepClone();
            d.Remove("variants");
            return d;
        }

        static void Set(JObject doc, string path, JToken value)
        {
            var seg = path.Split('.');
            JObject target;
            int k;
            var layer = (doc["layers"] as JArray)?.OfType<JObject>().FirstOrDefault(l => (string)l["name"] == seg[0]);
            if (layer != null && seg.Length > 1)
            {
                if (System.Array.IndexOf(Common, seg[1]) >= 0) { target = layer; k = 1; }
                else
                {
                    if (!(layer["params"] is JObject p)) { p = new JObject(); layer["params"] = p; }
                    target = p; k = 1;
                }
            }
            else if (System.Array.IndexOf(Top, seg[0]) >= 0) { target = doc; k = 0; }
            else throw new RecipeError("variants." + path, $"'{seg[0]}'이라는 겹이 없다");

            for (; k < seg.Length - 1; k++)
            {
                if (!(target[seg[k]] is JObject child)) { child = new JObject(); target[seg[k]] = child; }
                target = child;
            }
            target[seg[seg.Length - 1]] = value.DeepClone();
        }
    }
}
