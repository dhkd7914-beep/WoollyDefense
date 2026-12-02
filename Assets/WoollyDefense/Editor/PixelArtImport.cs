using System;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    internal static class PixelArtImport
    {
        // The ramps echo the heroes' ink, brass, fleece, leather and blue cloth.
        static readonly int[] Palette =
        {
            0x302a34, 0x51434a, 0x716067, 0xa39091, 0xd0bfba,
            0x504035, 0x775640, 0xa47852, 0xcba57a, 0xe2c9a4, 0xf1e5ce,
            0x493b34, 0x856233, 0xb38b4e, 0xdbb56a, 0xedcf89,
            0x403c4b, 0x485a70, 0x687e94, 0x91aab7, 0xc2d1d4,
            0x414c42, 0x526552, 0x73866a, 0x91a783, 0xb4c4a2,
            0x663c48, 0x914e58, 0xb56b70, 0xd49389, 0xeab9a6,
            0x51435f, 0x776282, 0x99869f, 0xc2adbd, 0xf9efda
        };

        internal static bool IsCharacterArt(string path) =>
            path.Contains("/UnitMotion/") ||
            (path.Contains("/Units/") && !path.Contains("/90001_Barricade"));

        internal static void Apply(Texture2D texture, string path)
        {
            // Character ink and authored FX are complete before the Unity import.
            if (IsCharacterArt(path) || path.Contains("/FX/") || path.Contains("/UI/Icon_Tab") ||
                path.EndsWith("/White.png", StringComparison.Ordinal)) return;

            int width = texture.width, height = texture.height;
            bool terrain = path.Contains("/Art/Tiles/") || path.Contains("/Bg_");
            bool effect = path.Contains("/Battle/Slot") ||
                          path.EndsWith("/Shadow.png", StringComparison.Ordinal);
            int block = path.EndsWith("/PathEdges.png", StringComparison.Ordinal) ? 1 : path.Contains("/Units/") ? 8 : 4;
            block = Math.Min(block, Math.Max(1, Math.Min(width, height) / 12));
            var pixels = texture.GetPixels32();
            for (int y = 0; y < height; y += block)
            for (int x = 0; x < width; x += block)
            {
                int right = Math.Min(x + block, width), top = Math.Min(y + block, height);
                int alpha = 0, red = 0, green = 0, blue = 0;
                for (int j = y; j < top; j++)
                for (int i = x; i < right; i++)
                {
                    var p = pixels[j * width + i];
                    alpha += p.a;
                    red += p.r * p.a;
                    green += p.g * p.a;
                    blue += p.b * p.a;
                }
                Color32 color = default;
                if (alpha > 0)
                {
                    int a = alpha / ((right - x) * (top - y));
                    int r = red / alpha, g = green / alpha, b = blue / alpha;
                    if (terrain)
                    {
                        // Softer ground contrast keeps units legible in all three biomes.
                        r = (r * 4 + 133) / 5;
                        g = (g * 4 + 132) / 5;
                        b = (b * 4 + 120) / 5;
                    }
                    color = Nearest(r, g, b);
                    color.a = (byte)(effect ? Math.Min(255, (a + 16) / 32 * 32) :
                        a < 48 ? 0 : a > 215 ? 255 : (a + 16) / 32 * 32);
                }
                for (int j = y; j < top; j++)
                for (int i = x; i < right; i++)
                    pixels[j * width + i] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
        }

        static Color32 Nearest(int r, int g, int b)
        {
            int best = int.MaxValue, rgb = 0;
            foreach (int entry in Palette)
            {
                int dr = r - (entry >> 16), dg = g - ((entry >> 8) & 255), db = b - (entry & 255);
                int distance = 2 * dr * dr + 3 * dg * dg + db * db;
                if (distance >= best) continue;
                best = distance;
                rgb = entry;
            }
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }
    }
}
