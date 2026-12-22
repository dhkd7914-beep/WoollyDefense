using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace VfxForge.Editor
{
    public class SheetRow
    {
        public string label;
        public IList<(float t, Texture2D frame)> cells = new List<(float, Texture2D)>();
    }

    /// 안(행) × 시각(칸) 그림 한 장. 한 줄 perLine칸, 넘치면 다음 줄. 가로 1600px를 넘으면 칸을 줄인다.
    public static class Sheet
    {
        public const int MaxWidth = 1600;

        public static Texture2D Compose(IList<SheetRow> rows, int cellW, int cellH, int perLine)
        {
            perLine = Mathf.Max(1, perLine);
            int cols = 1;
            foreach (var r in rows) cols = Mathf.Max(cols, Mathf.Min(perLine, r.cells.Count));
            if (cols * cellW > MaxWidth)
            {
                float s = (float)MaxWidth / (cols * cellW);
                cellW = Mathf.FloorToInt(cellW * s);
                cellH = Mathf.FloorToInt(cellH * s);
            }
            int lines = 0;
            foreach (var r in rows) lines += Mathf.Max(1, Mathf.CeilToInt(r.cells.Count / (float)perLine));
            int w = cols * cellW, h = Mathf.Max(1, lines) * cellH;
            var sheet = new Texture2D(w, h, TextureFormat.RGB24, false) { name = "VfxForgeSheet" };
            var fill = new Color32[w * h];
            for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(20, 20, 20, 255);
            sheet.SetPixels32(fill);

            int scale = cellW >= 300 ? 3 : cellW >= 160 ? 2 : 1;
            int line = 0;
            foreach (var r in rows)
            {
                for (int i = 0; i < r.cells.Count; i++)
                {
                    int cx = (i % perLine) * cellW, cyTop = (line + i / perLine) * cellH;
                    var (t, frame) = r.cells[i];
                    Blit(sheet, frame, cx, cyTop, cellW, cellH);
                    string text = $"{r.label} {t.ToString("0.###", CultureInfo.InvariantCulture)}s";
                    int sc = scale;
                    while (sc > 1 && PixelFont.Width(text, sc) > cellW - 8) sc--;
                    PixelFont.Draw(sheet, cx + 4 + sc, cyTop + 4 + sc, text, sc, new Color32(255, 255, 255, 255));
                }
                line += Mathf.Max(1, Mathf.CeilToInt(r.cells.Count / (float)perLine));
            }
            sheet.Apply(false);
            return sheet;
        }

        /// frame을 (x, 위에서 yTop) 칸에 맞춰 넣는다. 크기가 다르면 쌍선형으로 줄이거나 늘인다.
        static void Blit(Texture2D dst, Texture2D src, int x, int yTop, int w, int h)
        {
            if (src == null) return;
            int y0 = dst.height - yTop - h;
            if (src.width == w && src.height == h)
            {
                dst.SetPixels32(x, y0, w, h, src.GetPixels32());
                return;
            }
            var px = new Color32[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                    px[j * w + i] = src.GetPixelBilinear((i + 0.5f) / w, (j + 0.5f) / h);
            dst.SetPixels32(x, y0, w, h, px);
        }
    }
}
