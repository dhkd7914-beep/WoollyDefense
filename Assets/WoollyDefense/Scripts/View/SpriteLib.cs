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
        public const float IdleSeconds = 2.8f;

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
            bool icon = path.StartsWith("Sprites/UI/Icon_", System.StringComparison.Ordinal);
            bool portrait = path.StartsWith("Sprites/Units/", System.StringComparison.Ordinal);
            if ((icon || portrait) && tex.mipmapCount > 1)
                tex.filterMode = FilterMode.Trilinear;
            else if (icon || path.StartsWith("Sprites/FX/", System.StringComparison.Ordinal) ||
                     path.StartsWith("Camp/", System.StringComparison.Ordinal) ||
                     path.StartsWith("LobbyCamp/", System.StringComparison.Ordinal) ||
                     path.StartsWith("Routes/", System.StringComparison.Ordinal))
                tex.filterMode = FilterMode.Bilinear;
            // 로비 원화의 위쪽 30%와 아래쪽 28%에만 주요 풍경이 있다.
            if (path.StartsWith("LobbyCamp/", System.StringComparison.Ordinal))
                border = new Vector4(0f, tex.height * 0.28f, 0f, tex.height * 0.30f);
            s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot, ppu, 0, SpriteMeshType.FullRect, border);
            s.name = path;
            Cache[key] = s;
            return s;
        }

        internal enum Pose { Idle, Attack, Skill, Summon, Victory, Defeat }
        const int AllyPoseRows = 6, EnemyPoseRows = 3;
        static readonly Dictionary<string, MotionSheet> UnitSheets = new Dictionary<string, MotionSheet>();

#if UNITY_EDITOR
        // 도메인 재시작 없이 다시 플레이하면 텍스처는 남아도 이전 실행에서 만든 프레임은 파괴된다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetMotionSheets() => UnitSheets.Clear();
#endif

        sealed class MotionSheet
        {
            public readonly Texture2D Texture;
            readonly Sprite[][] _rows;
            readonly int _size;

            public MotionSheet(Texture2D texture, int rows)
            {
                Texture = texture;
                _size = texture.height / rows;
                _rows = new Sprite[rows][];
            }

            public Sprite[] Row(int row)
            {
                if (row >= _rows.Length) return null;
                if (_rows[row] != null) return _rows[row];
                var frames = new Sprite[Texture.width / _size];
                int y = (_rows.Length - 1 - row) * _size;
                for (int i = 0; i < frames.Length; i++)
                    frames[i] = Sprite.Create(Texture, new Rect(i * _size, y, _size, _size),
                        new Vector2(0.5f, 0.01f), _size / UnitFrameMeters, 0, SpriteMeshType.FullRect);
                return _rows[row] = frames;
            }
        }

        static Sprite[] PoseFrames(string key, int rows, int row)
        {
            if (!UnitSheets.TryGetValue(key, out var sheet) || (sheet != null && sheet.Texture == null))
            {
                var texture = Resources.Load<Texture2D>("Sprites/UnitMotion/" + key);
                // Four-row enemy sheets append twelve walking cels after the defeat row.
                if (rows == EnemyPoseRows && texture != null && texture.width * 4 == texture.height * 12)
                    rows = 4;
                int size = texture != null ? texture.height / rows : 0;
                sheet = size > 0 && texture.height % rows == 0 && texture.width % size == 0
                    ? new MotionSheet(texture, rows) : null;
                UnitSheets[key] = sheet;
            }
            return sheet?.Row(row);
        }

        internal static Sprite SamplePose(Sprite[] frames, float phase) =>
            frames[Mathf.Clamp((int)(phase * frames.Length), 0, frames.Length - 1)];

        internal static Sprite UnitPose(string key, Pose pose, float phase)
        {
            var frames = PoseFrames(key, AllyPoseRows, (int)pose);
            return frames != null ? SamplePose(frames, phase) : Unit(key);
        }

        internal static Sprite EnemyPose(string key, Pose pose, float phase)
        {
            int row = pose == Pose.Defeat ? 2 : pose == Pose.Attack ? 1 : 0;
            var frames = PoseFrames(key, EnemyPoseRows, row);
            return frames != null ? SamplePose(frames, phase) : Unit(key);
        }

        internal static Sprite[] HitFrames(string key) => PoseFrames("Hit/" + key, 1, 0);

        internal static Sprite[] EnemyWalkFrames(string key) => PoseFrames(key, EnemyPoseRows, 3);

        internal static Sprite[] CampIdleFrames(string key, bool hero) =>
            PoseFrames(hero ? "Camp/" + key : key, hero ? 1 : AllyPoseRows, 0) ?? new[] { Portrait(key) };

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
            return InterfaceArt.Badge(name) ?? FieldIcon(name);
        }

        /// <summary>월드 효과는 기존 픽셀 크기로 재생한다. 버튼 원화의 해상도가 이펙트 크기를 바꾸지 않도록 분리한다.</summary>
        public static Sprite FieldIcon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.StartsWith("Sheep:")) return Portrait(name.Substring(6));
            return Load("Sprites/UI/Icon_" + name, new Vector2(0.5f, 0.5f), 100f) ?? Load("Sprites/UI/Icon_Star", new Vector2(0.5f, 0.5f), 100f);
        }

        static readonly Dictionary<string, Sprite[]> CastSheets = new Dictionary<string, Sprite[]>();
        const int CastFrameCount = 4;

        internal static Sprite[] CastFrames(string key)
        {
            if (CastSheets.TryGetValue(key, out var frames)) return frames;
            var texture = Resources.Load<Texture2D>("Sprites/FX/Cast_" + key);
            if (texture != null && texture.width == texture.height * CastFrameCount)
            {
                texture.filterMode = FilterMode.Bilinear;
                int size = texture.height;
                frames = new Sprite[CastFrameCount];
                for (int i = 0; i < frames.Length; i++)
                    frames[i] = Sprite.Create(texture, new Rect(i * size, 0, size, size),
                        new Vector2(0.5f, 0.5f), size, 0, SpriteMeshType.FullRect);
            }
            CastSheets[key] = frames;
            return frames;
        }

        internal static Sprite ForgeShot(string key) => Load("ForgeShots/" + key, Vector2.one*.5f, 200f);
        public static Sprite Fx(string key) => Load("Sprites/FX/" + key, new Vector2(0.5f, 0.5f), 100f);

        public static Sprite Battle(string name, Vector2 pivot, float ppu) => Load("Sprites/Battle/" + name, pivot, ppu);

        public static Sprite Background(string theme) => Load("Sprites/Battle/Bg_" + theme, Vector2.zero, 50f);

        public static Sprite RegionRoute(string theme) => Load("Routes/" + theme, new Vector2(0.5f, 0.5f), 64f);

        public static Sprite RegionArt(string theme) => Load("Camp/" + theme, new Vector2(0.5f, 0.5f), 100f);

        public static Sprite LobbyCamp(string theme) =>
            Load("LobbyCamp/" + theme, new Vector2(0.5f, 0.5f), 100f) ?? RegionArt(theme) ?? Background(theme);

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
            const int scale = 3;
            int r = radius * scale;
            int size = r * 2 + 4 * scale;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float insetX = Mathf.Min(x, size - 1 - x) + .5f;
                float insetY = Mathf.Min(y, size - 1 - y) + .5f;
                float distance = CornerDistance(insetX, insetY, r);
                pixels[y * size + x] = new Color32(255, 255, 255, Coverage(distance));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            float border = (radius + 1) * scale;
            s = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f,
                200f * scale, 0, SpriteMeshType.FullRect, Vector4.one * border);
            Cache[key] = s;
            return s;
        }

        // The sliced edges carry the outline and highlight. The centre stays flat when stretched.
        public static Sprite PanelSurface(bool paper)
        {
            string key = paper ? "surface-paper" : "surface-paint";
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
            const int scale = 4, edge = 8 * scale, size = 18 * scale;
            const float radius = 6 * scale;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = key, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = Mathf.Min(x, size - 1 - x) + .5f;
                float v = Mathf.Min(y, size - 1 - y) + .5f;
                float distance = CornerDistance(u, v, radius);
                float depth = -distance / scale;
                float light = Mathf.Lerp(221f, y >= size / 2 ? 253f : 194f, Mathf.Clamp01(1f - v / radius));
                float tone = Mathf.Lerp(145f, light, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, 1.65f, depth)));
                float face = paper ? 251f : 235f;
                tone = Mathf.Lerp(tone, face, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.65f, 4f, depth)));
                byte level = (byte)Mathf.RoundToInt(tone);
                pixels[y * size + x] = new Color32(level, level, level, Coverage(distance));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f,
                100f * scale, 0, SpriteMeshType.FullRect, Vector4.one * edge);
            Cache[key] = sprite;
            return sprite;
        }

        static float CornerDistance(float insetX, float insetY, float radius)
        {
            float x = radius - insetX, y = radius - insetY;
            return new Vector2(Mathf.Max(0f, x), Mathf.Max(0f, y)).magnitude
                + Mathf.Min(0f, Mathf.Max(x, y)) - radius;
        }

        static byte Coverage(float distance) =>
            (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(.5f - distance));

        public static Sprite Circle(int radius = 64)
        {
            radius = Mathf.Clamp(radius, 2, 12);
            var key = "circle|" + radius;
            if (Cache.TryGetValue(key, out var s) && s != null) return s;
            const int scale = 4;
            int r = radius * scale;
            int size = r * 2;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            var center = new Vector2(r, r);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x + .5f, y + .5f), center) - r;
                pixels[y * size + x] = new Color32(255, 255, 255, Coverage(distance));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            s = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, size);
            Cache[key] = s;
            return s;
        }
    }
}
