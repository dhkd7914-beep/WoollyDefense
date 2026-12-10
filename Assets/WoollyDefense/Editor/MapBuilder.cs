using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;
using WoollyDefense.Data;
using WoollyDefense.Maps;

namespace WoollyDefense.EditorTools
{
    /// <summary>
    /// 전투 맵(타일맵) 도구.
    ///  1) 타일 에셋 · 팔레트 갱신 — Tools/make_tiles.py 가 만든 PNG(Art/Tiles)로 Tile 에셋과 테마별 Tile Palette 를 만든다.
    ///  2) 기본 맵 프리팹 만들기 — Tools/make_maps.py 의 map_layouts.json 으로 Resources/Map/&lt;Key&gt;.prefab 을 새로 만든다 (덮어씀).
    ///  3) 맵 검사 — 모든 맵 프리팹의 길 · 칸 · 마커를 읽어 보고, 테이블(칸 수)과 맞는지 확인한다.
    /// 맵을 고칠 때는 프리팹을 열고 Window › 2D › Tile Palette 에서 테마 팔레트로 칠하면 된다.
    /// </summary>
    public static class MapBuilder
    {
        public const string TileRoot = "Assets/WoollyDefense/Art/Tiles";
        public const string PaletteDir = TileRoot + "/Palettes";
        public const string MapDir = "Assets/WoollyDefense/Resources/Map";
        const string Manifest = TileRoot + "/tiles_manifest.json";
        const string Layouts = TileRoot + "/map_layouts.json";

        // 레이어 정렬 — 장식까지 전부 유닛(SortingOrder ≈ -y×100) 아래
        static readonly (string name, int order, bool individual)[] LayerDefs =
        {
            (MapBaker.Ground, -32000, false),
            (MapBaker.PathLayer, -31900, false),
            (MapBaker.SlotsLayer, -31800, false),
            (MapBaker.ExtraSlotsLayer, -31800, false),
            (MapBaker.Deco, -25000, true),
            (MapBaker.Markers, -24000, false),
        };

        // ------------------------------------------------------------------ json

        [Serializable] internal class TileEntry { public string theme, name, file, kind; public float[] pivot; public float ppu; }
        [Serializable] class TileManifest { public float cell; public float ppu; public TileEntry[] tiles; }
        [Serializable] class XY { public int x, y; }
        [Serializable] class DecoXY { public int x, y; public string n; }
        [Serializable]
        class Layout
        {
            public string key, theme;
            public float cell;
            public XY groundMin, groundMax, spawn, barricade, hero;
            public XY[] path, alternatePath, portal, fastGround, slowGround, slots, extraSlots;
            public DecoXY[] deco;
        }
        [Serializable] class LayoutFile { public Layout[] maps; }

        internal static TileEntry FindEntry(string assetPath)
        {
            var m = LoadManifest();
            if (m == null) return null;
            var rel = assetPath.Replace('\\', '/');
            return m.tiles.FirstOrDefault(t => rel.EndsWith("/" + t.file));
        }

        static TileManifest _manifest;
        static DateTime _manifestTime;

        static TileManifest LoadManifest()
        {
            if (!File.Exists(Manifest)) return null;
            var t = File.GetLastWriteTimeUtc(Manifest);
            if (_manifest == null || t != _manifestTime)
            {
                _manifest = JsonUtility.FromJson<TileManifest>(File.ReadAllText(Manifest));
                _manifestTime = t;
            }
            return _manifest;
        }

        // ------------------------------------------------------------------ 1) tiles · palettes

        static string TilePath(string theme, string name) => $"{TileRoot}/{theme}/Tiles/{name}.asset";

        static Sprite LoadSprite(string theme, string name) =>
            AssetDatabase.LoadAllAssetsAtPath($"{TileRoot}/{theme}/{name}.png").OfType<Sprite>().FirstOrDefault();

        static T SaveTile<T>(string path, Action<T> fill) where T : TileBase
        {
            var t = AssetDatabase.LoadAssetAtPath<T>(path);
            bool create = t == null;
            if (create) t = ScriptableObject.CreateInstance<T>();
            fill(t);
            if (create)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                AssetDatabase.CreateAsset(t, path);
            }
            else EditorUtility.SetDirty(t);
            return t;
        }

        [MenuItem("WoollyDefense/맵/타일 에셋 · 팔레트 갱신")]
        public static void RefreshTiles()
        {
            var m = LoadManifest();
            if (m == null) { Debug.LogError("타일 매니페스트 없음 — python Tools/make_tiles.py 를 먼저 실행하세요: " + Manifest); return; }
            AssetDatabase.Refresh();
            // 임포트 설정(PPU · 피벗)을 매니페스트대로 다시 적용
            foreach (var e in m.tiles) AssetDatabase.ImportAsset($"{TileRoot}/{e.file}", ImportAssetOptions.ForceUpdate);

            foreach (var theme in m.tiles.Select(t => t.theme).Distinct())
            {
                var names = m.tiles.Where(t => t.theme == theme).Select(t => t.name).ToList();
                if (names.Contains("Ground_A"))
                {
                    SaveTile<CheckerTile>(TilePath(theme, "Ground"), c =>
                    {
                        c.Even = new[] { LoadSprite(theme, "Ground_A"), LoadSprite(theme, "Ground_A2") };
                        c.Odd = new[] { LoadSprite(theme, "Ground_B"), LoadSprite(theme, "Ground_B2") };
                        c.VariantEvery = 4;
                    });
                    SaveTile<CheckerTile>(TilePath(theme, "Path"), c =>
                    {
                        c.Even = new[] { LoadSprite(theme, "Path_A"), LoadSprite(theme, "Path_A2") };
                        c.Odd = new[] { LoadSprite(theme, "Path_B"), LoadSprite(theme, "Path_B2") };
                        c.PathEdges = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TileRoot}/{theme}/PathEdges.png");
                        c.VariantEvery = 3;
                    });
                }
                foreach (var e in m.tiles.Where(t => t.theme == theme && t.kind != "ground" && t.kind != "path"))
                {
                    var sp = LoadSprite(theme, e.name);
                    SaveTile<Tile>(TilePath(theme, e.name), t =>
                    {
                        t.sprite = sp;
                        t.colliderType = Tile.ColliderType.None;
                        t.color = Color.white;
                    });
                }
            }
            AssetDatabase.SaveAssets();

            foreach (var theme in m.tiles.Select(t => t.theme).Distinct().Where(t => t != "Common"))
                BuildPalette(theme, m.cell);
            AssetDatabase.SaveAssets();
            Debug.Log($"[맵] 타일 에셋 · 팔레트 갱신 완료 ({m.tiles.Length} 스프라이트)");
        }

        static void BuildPalette(string theme, float cell)
        {
            Directory.CreateDirectory(PaletteDir);
            var path = $"{PaletteDir}/{theme}.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                GridPaletteUtility.CreateNewPalette(PaletteDir, theme, GridLayout.CellLayout.Rectangle, GridPalette.CellSizing.Manual,
                    new Vector3(cell, cell, 0f), GridLayout.CellSwizzle.XYZ);
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var tm = root.GetComponentInChildren<Tilemap>();
                tm.ClearAllTiles();
                // 첫 줄: 바닥 · 길 · 칸 · 마커, 아래 줄: 장식 (큰 소품은 한 칸씩 띄움)
                var first = new[] { "Ground", "Path", "Slot" };
                int x = 0;
                foreach (var n in first) tm.SetTile(new Vector3Int(x++, 0, 0), AssetDatabase.LoadAssetAtPath<TileBase>(TilePath(theme, n)));
                foreach (var n in new[] { "Mark_Spawn", "Mark_Barricade", "Mark_Hero" })
                    tm.SetTile(new Vector3Int(x++, 0, 0), AssetDatabase.LoadAssetAtPath<TileBase>(TilePath("Common", n)));
                var props = Directory.GetFiles($"{TileRoot}/{theme}/Tiles", "*.asset").Select(Path.GetFileNameWithoutExtension)
                    .Where(n => !first.Contains(n)).OrderBy(n => n).ToList();
                int px = 0, py = -2;
                foreach (var n in props)
                {
                    tm.SetTile(new Vector3Int(px, py, 0), AssetDatabase.LoadAssetAtPath<TileBase>(TilePath(theme, n)));
                    px += 2;
                    if (px >= 10) { px = 0; py -= 3; }
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // ------------------------------------------------------------------ 2) default maps

        [MenuItem("WoollyDefense/맵/기본 맵 프리팹 만들기 (덮어쓰기)")]
        public static void BuildDefaultMapsMenu()
        {
            if (!Application.isBatchMode && !EditorUtility.DisplayDialog("기본 맵 프리팹 만들기",
                    "Resources/Map 의 Map_Meadow · Map_FrostHill · Map_ShadowForest 프리팹을 map_layouts.json 으로 새로 만듭니다.\n직접 칠해서 고친 내용은 사라집니다.", "만들기", "취소"))
                return;
            BuildDefaultMaps();
        }

        public static void BuildDefaultMaps()
        {
            if (!File.Exists(Layouts)) { Debug.LogError("맵 배치 파일 없음 — python Tools/make_maps.py 를 먼저 실행하세요: " + Layouts); return; }
            var file = JsonUtility.FromJson<LayoutFile>(File.ReadAllText(Layouts));
            Directory.CreateDirectory(MapDir);
            foreach (var l in file.maps) BuildMap(l);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            ReloadDb();
        }

        static void BuildMap(Layout l)
        {
            float cs = l.cell;
            int x0 = l.groundMin.x, y0 = l.groundMin.y;
            // 칸 번호를 0 이상으로 두어(청크 하나) 장식 정렬이 청크 경계에서 꼬이지 않게 하고, 영웅 칸 (0,0) 가운데가 월드 (0,0) 이 되게 옮긴다
            var go = new GameObject(l.key);
            go.transform.position = new Vector3(x0 * cs - cs * 0.5f, y0 * cs - cs * 0.5f, 0f);
            var grid = go.AddComponent<Grid>();
            grid.cellSize = new Vector3(cs, cs, 0f);
            var layers = new Dictionary<string, Tilemap>();
            var layerDefs = LayerDefs.AsEnumerable();
            if (l.alternatePath?.Length > 0) layerDefs = layerDefs.Append((MapBaker.AlternatePathLayer, -31900, false));
            if (l.portal?.Length > 0) layerDefs = layerDefs.Append((MapBaker.PortalLayer, -31900, false));
            if (l.fastGround?.Length > 0) layerDefs = layerDefs.Append((MapBaker.FastGroundLayer, -31900, false));
            if (l.slowGround?.Length > 0) layerDefs = layerDefs.Append((MapBaker.SlowGroundLayer, -31900, false));
            foreach (var (name, order, individual) in layerDefs)
            {
                var child = new GameObject(name);
                child.transform.SetParent(go.transform, false);
                var tm = child.AddComponent<Tilemap>();
                var r = child.AddComponent<TilemapRenderer>();
                r.sortingOrder = order;
                r.mode = individual ? TilemapRenderer.Mode.Individual : TilemapRenderer.Mode.Chunk;
                r.sortOrder = TilemapRenderer.SortOrder.TopLeft;
                r.detectChunkCullingBounds = TilemapRenderer.DetectChunkCullingBounds.Auto;
                layers[name] = tm;
            }
            Vector3Int C(int x, int y) => new Vector3Int(x - x0, y - y0, 0);
            TileBase T(string theme, string n)
            {
                var t = AssetDatabase.LoadAssetAtPath<TileBase>(TilePath(theme, n));
                if (t == null) Debug.LogError($"[맵] 타일 없음: {TilePath(theme, n)} — 먼저 '타일 에셋 · 팔레트 갱신'");
                return t;
            }

            var ground = T(l.theme, "Ground");
            for (int y = l.groundMin.y; y <= l.groundMax.y; y++)
                for (int x = l.groundMin.x; x <= l.groundMax.x; x++)
                    layers[MapBaker.Ground].SetTile(C(x, y), ground);
            var path = T(l.theme, "Path");
            foreach (var p in l.path) layers[MapBaker.PathLayer].SetTile(C(p.x, p.y), path);
            foreach (var p in l.alternatePath ?? Array.Empty<XY>())
                layers[MapBaker.AlternatePathLayer].SetTile(C(p.x, p.y), path);
            var markers = new[] { (MapBaker.PortalLayer, l.portal), (MapBaker.FastGroundLayer, l.fastGround),
                (MapBaker.SlowGroundLayer, l.slowGround) };
            foreach (var (layer, cells) in markers)
            {
                if (cells == null || cells.Length == 0) continue;
                layers[layer].GetComponent<TilemapRenderer>().enabled = false;
                foreach (var p in cells) layers[layer].SetTile(C(p.x, p.y), path);
            }
            var slot = T(l.theme, "Slot");
            foreach (var p in l.slots) layers[MapBaker.SlotsLayer].SetTile(C(p.x, p.y), slot);
            foreach (var p in l.extraSlots ?? Array.Empty<XY>())
                layers[MapBaker.ExtraSlotsLayer].SetTile(C(p.x, p.y), slot);
            foreach (var d in l.deco) layers[MapBaker.Deco].SetTile(C(d.x, d.y), T(l.theme, d.n));
            layers[MapBaker.Markers].SetTile(C(l.spawn.x, l.spawn.y), T("Common", "Mark_Spawn"));
            layers[MapBaker.Markers].SetTile(C(l.barricade.x, l.barricade.y), T("Common", "Mark_Barricade"));
            layers[MapBaker.Markers].SetTile(C(l.hero.x, l.hero.y), T("Common", "Mark_Hero"));
            foreach (var tm in layers.Values) tm.CompressBounds();

            var path2 = $"{MapDir}/{l.key}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path2);
            UnityEngine.Object.DestroyImmediate(go);
            Debug.Log($"[맵] {path2} 생성");
        }

        // ------------------------------------------------------------------ 3) validate

        static void ReloadDb() => DB.Reload();

        [MenuItem("WoollyDefense/맵/맵 검사")]
        public static void ValidateMenu()
        {
            var report = Validate(out bool ok);
            if (ok) Debug.Log(report); else Debug.LogError(report);
            if (!Application.isBatchMode) EditorUtility.DisplayDialog("맵 검사", report, "확인");
        }

        /// <summary>모든 BattleMap 행의 프리팹을 읽어 요약을 돌려준다.</summary>
        public static string Validate(out bool ok)
        {
            ok = true;
            ReloadDb();
            var sb = new StringBuilder("[맵 검사]\n");
            foreach (var row in DB.T.BattleMap)
            {
                var prefab = Resources.Load<GameObject>(row.BgPrefab);
                if (prefab == null) { sb.AppendLine($"· {row.Key}: 프리팹 없음 ({row.BgPrefab}) — 테이블 좌표의 곧은 길 사용"); continue; }
                var info = new BattleMapInfo { Key = row.Key, PrefabPath = row.BgPrefab };
                if (!MapBaker.Bake(prefab, info, out var err)) { ok = false; sb.AppendLine($"✕ {row.Key}: {err}"); continue; }
                var stages = DB.StageList.Where(s => s.BattleMapKey == row.Key).ToList();
                int need = stages.Count > 0 ? stages.Max(s => s.SlotCount) : 0;
                string warn = info.Slots.Length < need ? $"  ✕ 칸 {info.Slots.Length}개 < 스테이지 칸 수 {need}" : "";
                if (warn.Length > 0) ok = false;
                var baseSlots = MapBaker.Layer(prefab, MapBaker.SlotsLayer);
                int baseCount = 0;
                foreach (var cell in baseSlots.cellBounds.allPositionsWithin)
                    if (baseSlots.HasTile(cell)) baseCount++;
                if (baseCount != row.MaxSlot) warn += $"  (기본 칸 {baseCount}개, 테이블 MaxSlot {row.MaxSlot})";
                sb.AppendLine($"· {row.Key}: 길 {info.HeroDist:0.0}m (스폰→바리케이드 {info.BarricadeDist:0.0}m) · 칸 {info.Slots.Length}개 · 스테이지 {string.Join("/", stages.Select(s => s.Key))}{warn}");
            }
            return sb.ToString();
        }

        /// <summary>배치 모드 진입점: 타일 → 기본 맵 → 검사. 실패하면 종료 코드 1.</summary>
        public static void BatchBuildAll()
        {
            int code = 0;
            try
            {
                RefreshTiles();
                BuildDefaultMaps();
                var r = Validate(out bool ok);
                Debug.Log(r);
                if (!ok) code = 1;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                code = 1;
            }
            EditorApplication.Exit(code);
        }
    }

    /// <summary>Art/Tiles PNG 임포트 설정 — 매니페스트의 PPU · 피벗으로 스프라이트를 만든다.</summary>
    public class WoollyTilePostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 3;

        void OnPostprocessTexture(Texture2D texture)
        {
            if (assetPath.StartsWith("Assets/WoollyDefense/Art/Tiles/") && assetPath.EndsWith(".png") &&
                !assetPath.EndsWith("/Slot.png", StringComparison.Ordinal))
                PixelArtImport.Apply(texture, assetPath);
        }

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(MapBuilder.TileRoot + "/") || !assetPath.EndsWith(".png")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.filterMode = assetPath.EndsWith("/Slot.png", StringComparison.Ordinal)
                ? FilterMode.Bilinear : FilterMode.Point;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.maxTextureSize = 1024;
            var e = MapBuilder.FindEntry(assetPath);
            var st = new TextureImporterSettings();
            ti.ReadTextureSettings(st);
            st.spriteMeshType = SpriteMeshType.FullRect;
            st.spriteExtrude = 0;
            st.spritePixelsPerUnit = e != null ? e.ppu : 128f;
            st.spriteAlignment = (int)SpriteAlignment.Custom;
            st.spritePivot = e != null && e.pivot != null && e.pivot.Length == 2 ? new Vector2(e.pivot[0], e.pivot[1]) : new Vector2(0.5f, 0.5f);
            ti.SetTextureSettings(st);
        }
    }
}
