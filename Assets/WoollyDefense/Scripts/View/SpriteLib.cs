using System.Collections.Generic;
using UnityEngine;

namespace WoollyDefense.View
{
    /// <summary>
    /// Resources/Sprites 아래 PNG 를 런타임에 스프라이트로 만들어 캐시한다 (임포트 설정에 의존하지 않도록).
    /// UI 용 둥근 사각형 · 원도 코드로 만든다 (9-slice 테두리 포함).
    /// </summary>
    public static class SpriteLib
    {
        static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        /// <summary>유닛 시안 520px 프레임 = 1.6m (발 밑 기준 피벗).</summary>
        public const float UnitFrameMeters = 1.6f;

        static Sprite Load(string path, Vector2 pivot, float ppu, Vector4 border = default)
        {
            var key = path + "|" + ppu + "|" + pivot;
            // 플레이 모드가 끝나면 런타임에 만든 스프라이트는 파괴된다 — 파괴된 캐시는 다시 만든다 (없는 텍스처의 null 은 그대로)
            if (Cache.TryGetValue(key, out var s) && (s != null || ReferenceEquals(s, null))) return s;
            var tex = Resources.Load<Texture2D>(path);
            if (tex == null)
            {
                Cache[key] = null;
                return null;
            }
            tex.wrapMode = TextureWrapMode.Clamp;
            s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, ppu, 0, SpriteMeshType.FullRect, border);
            s.name = path;
            Cache[key] = s;
            return s;
        }

        internal enum Pose { Idle, Attack, Skill, Summon, Victory, Defeat }
        const int FrameCount = 4;
        static readonly Dictionary<string, Sprite[]> UnitSheets = new Dictionary<string, Sprite[]>();

        internal static Sprite UnitPose(string unitKey, Pose pose, int frame)
        {
            if (!UnitSheets.TryGetValue(unitKey, out var sprites))
            {
                var sheet = Resources.Load<Texture2D>("Sprites/UnitMotion/" + unitKey);
                int frameSize = sheet != null ? sheet.width / FrameCount : 0;
                int rows = frameSize > 0 ? sheet.height / frameSize : 0;
                if (sheet != null && sheet.width % FrameCount == 0 && (rows == 6 || rows == 3) &&
                    sheet.height == frameSize * rows)
                {
                    int size = sheet.width / FrameCount;
                    sprites = new Sprite[FrameCount * rows];
                    for (int index = 0; index < sprites.Length; index++)
                    {
                        var rect = new Rect(index % FrameCount * size, (rows - 1 - index / FrameCount) * size, size, size);
                        sprites[index] = Sprite.Create(sheet, rect, new Vector2(0.5f, 0.01f),
                            size / UnitFrameMeters, 0, SpriteMeshType.FullRect);
                    }
                }
                UnitSheets[unitKey] = sprites;
            }
            if (sprites == null) return Unit(unitKey);
            // Wolves use three rows: movement, attack and defeat.
            int row = sprites.Length == FrameCount * 3
                ? (pose == Pose.Defeat ? 2 : pose == Pose.Attack ? 1 : 0)
                : (int)pose;
            return sprites[row * FrameCount + Mathf.Clamp(frame, 0, FrameCount - 1)];
        }

        public static Sprite Unit(string unitKey)
        {
            // 바리케이드 · 금 간 겹침 그림(_Crack1 · _Crack3)은 같은 크기 · 피벗
            if (unitKey.StartsWith("90001_Barricade")) return Load("Sprites/Units/" + unitKey, new Vector2(0.5f, 0.25f), 520f / 2.7f);
            return Load("Sprites/Units/" + unitKey, new Vector2(0.5f, 0.01f), 520f / UnitFrameMeters);
        }

        /// <summary>UI 초상화용 (가운데 피벗).</summary>
        public static Sprite Portrait(string unitKey) => Load("Sprites/Units/" + unitKey, new Vector2(0.5f, 0.5f), 100f);

        public static Sprite Icon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.StartsWith("Sheep:")) return Portrait(name.Substring(6));
            return Load("Sprites/UI/Icon_" + name, new Vector2(0.5f, 0.5f), 100f) ?? Load("Sprites/UI/Icon_Star", new Vector2(0.5f, 0.5f), 100f);
        }

        static readonly Dictionary<string, Sprite[]> CastSheets = new Dictionary<string, Sprite[]>();

        internal static Sprite[] CastFrames(string key)
        {
            if (CastSheets.TryGetValue(key, out var frames)) return frames;
            var texture = Resources.Load<Texture2D>("Sprites/FX/Cast_" + key);
            if (texture != null && texture.width == texture.height * FrameCount)
            {
                int size = texture.height;
                frames = new Sprite[FrameCount];
                for (int i = 0; i < frames.Length; i++)
                    frames[i] = Sprite.Create(texture, new Rect(i * size, 0, size, size),
                        new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
            }
            CastSheets[key] = frames;
            return frames;
        }

        public static Sprite Fx(string key) => Load("Sprites/FX/" + key, new Vector2(0.5f, 0.5f), 100f);

        public static Sprite Battle(string name, Vector2 pivot, float ppu) => Load("Sprites/Battle/" + name, pivot, ppu);

        public static Sprite Background(string theme) => Load("Sprites/Battle/Bg_" + theme, Vector2.zero, 50f);

        public static Sprite RegionRoute(string theme) => Load("Routes/" + theme, new Vector2(0.5f, 0.5f), 32f);

        public static Sprite RegionArt(string theme) => Load("Camp/" + theme, new Vector2(0.5f, 0.5f), 100f);

        public static Sprite LobbyCamp(string theme) => RegionArt(theme) ?? Background(theme);

        static Sprite _white;
        public static Sprite White
        {
            get
            {
                if (_white != null) return _white;
                var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                var px = new Color32[16];
                for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
                t.SetPixels32(px);
                t.Apply();
                _white = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
                return _white;
            }
        }

        /// <summary>둥근 사각형 (흰색, 9-slice). radius 는 텍스처 픽셀 = UI 단위 × 2 (선명도용).</summary>
        public static Sprite Round(int radius)
        {
            radius = Mathf.Clamp(radius, 2, 10);
            var key = "round|" + radius;
            if (Cache.TryGetValue(key, out var s) && s != null) return s;
            int r = Mathf.Max(2, radius);
            int size = r * 2 + 4;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int insetX = Mathf.Min(x, size - 1 - x) / 2;
                    int insetY = Mathf.Min(y, size - 1 - y) / 2;
                    byte alpha = (byte)(insetX + insetY >= (r + 1) / 3 ? 255 : 0);
                    px[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            t.SetPixels32(px);
            t.Apply();
            float b = r + 1;
            // PPU 200 (캔버스 기준 100) → 텍스처 2px = UI 1단위
            s = Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 200f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            Cache[key] = s;
            return s;
        }

        public static Sprite Circle(int radius = 64)
        {
            radius = Mathf.Clamp(radius, 2, 12);
            var key = "circle|" + radius;
            if (Cache.TryGetValue(key, out var s) && s != null) return s;
            int size = radius * 2;
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(radius, radius));
                    float a = d <= radius ? 1f : 0f;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            t.SetPixels32(px);
            t.Apply();
            s = Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            Cache[key] = s;
            return s;
        }
    }
}
