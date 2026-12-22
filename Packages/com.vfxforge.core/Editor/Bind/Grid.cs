using System.Collections.Generic;
using UnityEngine;

namespace VfxForge.Editor.Bind
{
    /// 여러 안(모습·묶음 조합)을 한 장에: 1 전체, 2 좌우, 3~4 2×2. 칸 순서 A 왼쪽 위, B 오른쪽 위, C 왼쪽 아래, D 오른쪽 아래.
    public static class Grid
    {
        public static RectInt[] Cells(int n, int w, int h)
        {
            if (n < 1) n = 1;
            if (n > 4) throw new RecipeError("--look", $"조합은 최대 4개다(지금 {n}개)");
            if (n == 1) return new[] { new RectInt(0, 0, w, h) };
            if (n == 2) return new[] { new RectInt(0, 0, w / 2, h), new RectInt(w / 2, 0, w - w / 2, h) };
            int hw = w / 2, hh = h / 2;
            var all = new[] { new RectInt(0, h - hh, hw, hh), new RectInt(hw, h - hh, w - hw, hh), new RectInt(0, 0, hw, h - hh), new RectInt(hw, 0, w - hw, h - hh) };
            return all; // 3개여도 2×2(D 칸은 빈다)
        }

        /// frames[i]를 i번째 칸에 넣고 왼쪽 위에 labels[i]를 쓴다. 칸과 크기가 다르면 늘이거나 줄인다.
        public static Texture2D Compose(IList<Texture2D> frames, IList<string> labels, int w, int h)
        {
            var cells = Cells(frames.Count, w, h);
            var o = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(16, 16, 16, 255);
            for (int c = 0; c < frames.Count && c < cells.Length; c++)
            {
                var f = frames[c]; var r = cells[c];
                if (f == null) continue;
                bool same = f.width == r.width && f.height == r.height;
                var src = same ? f.GetPixels32() : null;
                for (int y = 0; y < r.height; y++)
                    for (int x = 0; x < r.width; x++)
                    {
                        Color32 v = same ? src[y * f.width + x] : (Color32)f.GetPixelBilinear((x + 0.5f) / r.width, (y + 0.5f) / r.height);
                        px[(r.y + y) * w + r.x + x] = v;
                    }
            }
            o.SetPixels32(px);
            for (int c = 0; c < frames.Count && c < cells.Length; c++)
            {
                if (labels == null || c >= labels.Count || string.IsNullOrEmpty(labels[c])) continue;
                var r = cells[c];
                int scale = r.height >= 300 ? 2 : 1;
                PixelFont.Draw(o, r.x + 6, h - (r.y + r.height) + 6, labels[c], scale, new Color32(255, 255, 255, 255));
            }
            o.Apply();
            return o;
        }
    }
}
