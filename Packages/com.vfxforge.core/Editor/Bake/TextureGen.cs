using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 절차 텍스처. 같은 spec이면 같은 바이트(난수는 정수 해시라 실행마다 같다).
    /// 마스크류(dot·ring·streak·spark·crack·gradient)는 RGB=255, A=값. fbm·voronoi는 RGBA 모두 값.
    public static class TextureGen
    {
        public static readonly string[] Gens = { "dot", "ring", "streak", "spark", "crack", "fbm", "voronoi", "gradient" };

        public static bool Tiles(string gen) => gen == "fbm" || gen == "voronoi";

        public static Color32[] Generate(JObject spec, out int w, out int h)
        {
            var gen = spec["gen"]?.Type == JTokenType.String ? (string)spec["gen"] : null;
            if (gen == null || Array.IndexOf(Gens, gen) < 0)
                throw new RecipeError("texture.gen", $"'{gen}'은 모르는 텍스처({string.Join(", ", Gens)})");
            int size = Mathf.Clamp((int)N(spec, "size", 128), 4, 1024);
            w = size; h = gen == "gradient" ? 4 : size;
            var px = new Color32[w * h];
            int seed = (int)N(spec, "seed", 1);
            bool both = Tiles(gen);
            Func<float, float, float> f;
            switch (gen)
            {
                case "dot":
                {
                    float hard = Mathf.Clamp01(N(spec, "hard", 0f));
                    f = (x, y) => { float r = R(x, y); float a = 1f - Smooth(hard, 1f, r); return a * a; };
                    break;
                }
                case "ring":
                {
                    float inner = Mathf.Clamp01(N(spec, "inner", 0.7f)), soft = Mathf.Max(0.001f, N(spec, "soft", 0.1f));
                    f = (x, y) => { float r = R(x, y); return Smooth(inner - soft, inner, r) * (1f - Smooth(1f - soft, 1f, r)); };
                    break;
                }
                case "streak":
                {
                    float taper = Mathf.Clamp01(N(spec, "taper", 0.5f));
                    f = (x, y) =>
                    {
                        float v = y * 2f - 1f;
                        float across = Mathf.Exp(-v * v * 9f);
                        float ends = taper <= 0f ? 1f : Smooth(0f, taper * 0.5f, x) * Smooth(1f, 1f - taper * 0.5f, x);
                        float grain = 0.7f + 0.3f * Fbm(x, y, 2, 3, seed, 8);
                        return across * ends * grain;
                    };
                    break;
                }
                case "spark":
                    f = (x, y) =>
                    {
                        float dx = x * 2f - 1f, dy = (y * 2f - 1f) / 0.15f;
                        float a = 1f - Smooth(0f, 1f, Mathf.Sqrt(dx * dx + dy * dy));
                        return a * a;
                    };
                    break;
                case "crack":
                {
                    int cells = Mathf.Max(2, (int)N(spec, "cells", 6));
                    float width = Mathf.Max(0.005f, N(spec, "width", 0.12f));
                    f = (x, y) =>
                    {
                        Voronoi(x, y, cells, seed, false, out float f1, out float f2);
                        float wob = (Fbm(x, y, 4, 3, seed + 17, 1) - 0.5f) * width;
                        float line = 1f - Smooth(width * 0.4f, width, f2 - f1 + wob);
                        float breakUp = Smooth(0.25f, 0.45f, Fbm(x, y, 3, 3, seed + 31, 1));
                        float fade = 1f - Smooth(0.55f, 1f, R(x, y));
                        return line * breakUp * fade;
                    };
                    break;
                }
                case "fbm":
                {
                    int scale = Mathf.Max(1, (int)N(spec, "scale", 4)), oct = Mathf.Clamp((int)N(spec, "octaves", 4), 1, 8);
                    f = (x, y) => Fbm(x, y, scale, oct, seed, 1);
                    break;
                }
                case "voronoi":
                {
                    int cells = Mathf.Max(2, (int)N(spec, "cells", 6));
                    f = (x, y) => { Voronoi(x, y, cells, seed, true, out float f1, out _); return Mathf.Clamp01(f1 / 0.75f); };
                    break;
                }
                default: // gradient
                {
                    var stops = spec["stops"] as JArray ?? JArray.Parse("[[0,0],[1,1]]");
                    var ts = new float[stops.Count]; var vs = new float[stops.Count];
                    for (int i = 0; i < stops.Count; i++)
                    {
                        var s = stops[i] as JArray;
                        if (s == null || s.Count != 2) throw new RecipeError($"texture.stops[{i}]", "[t, a] 짝이어야 한다");
                        ts[i] = RecipeLoader.Num(s[0], $"texture.stops[{i}][0]", 0); vs[i] = RecipeLoader.Num(s[1], $"texture.stops[{i}][1]", 0);
                    }
                    f = (x, y) => Stops(ts, vs, x);
                    break;
                }
            }
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float x = (i + 0.5f) / w, y = (j + 0.5f) / h;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(f(x, y)) * 255f);
                    px[j * w + i] = both ? new Color32(a, a, a, a) : new Color32(255, 255, 255, a);
                }
            return px;
        }

        static float N(JObject s, string key, float def) => RecipeLoader.Num(s[key], "texture." + key, def);

        /// 가운데 0, 안쪽 원의 가장자리 1.
        static float R(float x, float y) { float dx = x * 2f - 1f, dy = y * 2f - 1f; return Mathf.Sqrt(dx * dx + dy * dy); }

        static float Smooth(float a, float b, float x)
        {
            if (Mathf.Approximately(a, b)) return x < a ? 0f : 1f;
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        static float Stops(float[] ts, float[] vs, float x)
        {
            if (ts.Length == 0) return x;
            if (x <= ts[0]) return vs[0];
            for (int i = 1; i < ts.Length; i++)
                if (x <= ts[i]) return Mathf.Lerp(vs[i - 1], vs[i], (x - ts[i - 1]) / Mathf.Max(1e-5f, ts[i] - ts[i - 1]));
            return vs[vs.Length - 1];
        }

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }

        static int Mod(int a, int n) { int m = a % n; return m < 0 ? m + n : m; }

        /// 이어 붙는 값 잡음. 주기 = period(격자 칸 수).
        static float VNoise(float x, float y, int px, int py, int seed)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            int x0 = Mod(xi, px), x1 = Mod(xi + 1, px), y0 = Mod(yi, py), y1 = Mod(yi + 1, py);
            float a = Hash(x0, y0, seed), b = Hash(x1, y0, seed), c = Hash(x0, y1, seed), d = Hash(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        /// x, y는 0..1. stretchY만큼 세로 격자를 촘촘히(가로 결).
        static float Fbm(float x, float y, int scale, int octaves, int seed, int stretchY)
        {
            float sum = 0f, amp = 0.5f, norm = 0f; int sx = scale, sy = scale * stretchY;
            for (int o = 0; o < octaves; o++)
            {
                sum += amp * VNoise(x * sx, y * sy, sx, sy, seed + o * 131);
                norm += amp; amp *= 0.5f; sx *= 2; sy *= 2;
            }
            return sum / norm;
        }

        /// 셀 단위 거리 F1(가장 가까운 점), F2(두 번째). wrap이면 이어 붙는다.
        static void Voronoi(float x, float y, int cells, int seed, bool wrap, out float f1, out float f2)
        {
            float gx = x * cells, gy = y * cells;
            int cx = Mathf.FloorToInt(gx), cy = Mathf.FloorToInt(gy);
            f1 = f2 = 9f;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int ix = cx + dx, iy = cy + dy;
                    int hx = wrap ? Mod(ix, cells) : ix, hy = wrap ? Mod(iy, cells) : iy;
                    float px = ix + 0.15f + 0.7f * Hash(hx, hy, seed), py = iy + 0.15f + 0.7f * Hash(hx, hy, seed + 7);
                    float d = Mathf.Sqrt((px - gx) * (px - gx) + (py - gy) * (py - gy));
                    if (d < f1) { f2 = f1; f1 = d; }
                    else if (d < f2) f2 = d;
                }
        }
    }
}
