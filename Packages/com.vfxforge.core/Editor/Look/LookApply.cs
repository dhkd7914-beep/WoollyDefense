using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 레시피 JSON에 모습을 입힌 새 JSON. 굽기 전 순수 변환이라 레시피 파일은 그대로다.
    public static class LookApply
    {
        public static JObject Apply(JObject recipe, Look look)
        {
            var o = (JObject)recipe.DeepClone();
            o["name"] = $"{(string)recipe["name"]}@{look.name}";
            if (o["layers"] is JArray layers)
                for (int i = 0; i < layers.Count; i++)
                    if (layers[i] is JObject l) Layer(l, look, $"layers[{i}]");
            if (o["variants"] != null) Variants(o["variants"], look);
            return o;
        }

        static void Layer(JObject l, Look look, string lp)
        {
            if (l["color"] != null) l["color"] = Color(l["color"], look);
            if (l["texture"] is JObject tex && tex["look"] != null) l["texture"] = Slot(tex, look, lp + ".texture");
            if (l["params"] is JObject pr)
            {
                if (pr["erodeTexture"] is JObject et && et["look"] != null) pr["erodeTexture"] = Slot(et, look, lp + ".params.erodeTexture");
                if (pr["intensity"] != null && pr["intensity"].Type == JTokenType.String)
                {
                    var n = (string)pr["intensity"];
                    pr["intensity"] = look.intensity.TryGetValue(n, out var v) ? v
                        : throw new RecipeError(lp + ".params.intensity", $"'{n}' 밝기가 모습 '{look.name}'에 없다({string.Join(", ", look.intensity.Keys)})");
                }
            }
            var mat = l["material"];
            if (mat != null && mat.Type == JTokenType.String)
            {
                var m = (string)mat;
                if (m.EndsWith("-light")) l["material"] = m.Substring(0, m.Length - 6) + "-" + look.style;
                else if (m.EndsWith("-ink")) l["material"] = m.Substring(0, m.Length - 4) + "-" + look.style;
            }
            else if (mat == null && (string)l["kind"] == "arc") l["material"] = "arc-" + look.style;
        }

        /// 색 이름(또는 그라디언트 keys 안의 이름)이 모습 palette에 있으면 [r,g,b,a]로. 없으면 그대로(설정 색표가 찾는다).
        static JToken Color(JToken c, Look look)
        {
            if (c.Type == JTokenType.String) return look.palette.TryGetValue((string)c, out var col) ? Arr(col) : c;
            if (c is JObject g && g["keys"] is JArray keys)
                foreach (var k in keys)
                    if (k is JArray pair && pair.Count == 2 && pair[1].Type == JTokenType.String && look.palette.TryGetValue((string)pair[1], out var kc))
                        pair[1] = Arr(kc);
            return c;
        }

        static JArray Arr(Color c) => new JArray(c.r, c.g, c.b, c.a);

        /// {"look": 칸, "else": spec?} → 모습의 파일, 없으면 else, 그것도 없으면 오류.
        static JObject Slot(JObject spec, Look look, string path)
        {
            var n = (string)spec["look"];
            if (look.textures.TryGetValue(n ?? "", out var file)) return new JObject { ["file"] = file };
            // 칸이 없으면 else 텍스처 spec(모습마다 끼울 수도 있는 결: 기본은 절차 결)
            if (spec["else"] is JObject alt) return (JObject)alt.DeepClone();
            throw new RecipeError(path, $"'{n}' 텍스처 칸이 모습 '{look.name}'에 없다({string.Join(", ", look.textures.Keys)})");
        }

        /// variants 안의 "<겹>.color" 값도 이름이면 바꾼다.
        static void Variants(JToken v, Look look)
        {
            if (v is JArray list) { foreach (var x in list) Variants(x, look); return; }
            if (!(v is JObject o)) return;
            foreach (var prop in o.Properties())
            {
                if (!prop.Name.EndsWith(".color")) continue;
                if (prop.Value is JArray arr && arr.Count > 0 && !(arr[0].Type == JTokenType.Integer || arr[0].Type == JTokenType.Float))
                    for (int i = 0; i < arr.Count; i++) arr[i] = Color(arr[i], look);
                else prop.Value = Color(prop.Value, look);
            }
        }
    }
}
