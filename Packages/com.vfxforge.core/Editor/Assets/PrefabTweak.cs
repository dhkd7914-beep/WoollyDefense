using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 대본 fx로 띄운 산 프리팹 사본을 손본다: 입자계 시작 색에 tint·alpha를 곱한다(원본 에셋은 건드리지 않는다).
    /// 텍스처 자체에 색이 있으면 곱만으로는 색이 덜 바뀐다(흰·회색 텍스처일수록 잘 먹는다). VFX Graph는 바꾸지 않는다.
    public static class PrefabTweak
    {
        /// 바꾼 입자계 개수.
        public static int Apply(GameObject go, Color tint, float alpha)
        {
            var mul = new Color(tint.r, tint.g, tint.b, tint.a * alpha);
            int n = 0;
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var m = ps.main;
                m.startColor = Mul(m.startColor, mul);
                n++;
            }
            // light 겹도 같은 색으로 비춘다
            foreach (var l in go.GetComponentsInChildren<VfxForgeLight>(true)) l.color = Mul(l.color, mul);
            return n;
        }

        static ParticleSystem.MinMaxGradient Mul(ParticleSystem.MinMaxGradient g, Color k)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color: return new ParticleSystem.MinMaxGradient(g.color * k);
                case ParticleSystemGradientMode.TwoColors: return new ParticleSystem.MinMaxGradient(g.colorMin * k, g.colorMax * k);
                case ParticleSystemGradientMode.Gradient: return new ParticleSystem.MinMaxGradient(Mul(g.gradient, k));
                case ParticleSystemGradientMode.TwoGradients: return new ParticleSystem.MinMaxGradient(Mul(g.gradientMin, k), Mul(g.gradientMax, k));
                default: // RandomColor: 그라디언트에서 무작위로 고른다
                    var r = new ParticleSystem.MinMaxGradient(Mul(g.gradient, k)) { mode = ParticleSystemGradientMode.RandomColor };
                    return r;
            }
        }

        static Gradient Mul(Gradient src, Color k)
        {
            var o = new Gradient { mode = src.mode };
            var ck = src.colorKeys; var ak = src.alphaKeys;
            for (int i = 0; i < ck.Length; i++) ck[i].color = new Color(ck[i].color.r * k.r, ck[i].color.g * k.g, ck[i].color.b * k.b);
            for (int i = 0; i < ak.Length; i++) ak[i].alpha *= k.a;
            o.SetKeys(ck, ak);
            return o;
        }

        /// [r,g,b(,a)](0~1) 또는 "#rrggbb(aa)".
        public static Color ParseColor(JToken t, string path)
        {
            if (t is JArray a && (a.Count == 3 || a.Count == 4))
                return new Color((float)a[0], (float)a[1], (float)a[2], a.Count == 4 ? (float)a[3] : 1f);
            if (t.Type == JTokenType.String && ColorUtility.TryParseHtmlString((string)t, out var c) && ((string)t).StartsWith("#")) return c;
            throw new RecipeError(path, "[r,g,b](0~1)나 \"#rrggbb\"여야 한다");
        }
    }
}
