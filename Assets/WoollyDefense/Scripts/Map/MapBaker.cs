using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Tilemaps;
using WoollyDefense.Data;

namespace WoollyDefense.Maps
{
    /// <summary>
    /// 전투 맵 프리팹(Grid + Tilemap)을 읽어 BattleMapInfo 에 길 · 배치 칸 · 스폰 · 바리케이드 · 영웅 자리를 채운다.
    /// 레이어(자식 Tilemap 이름)로 역할을 정한다:
    ///   Ground  바닥 (아무 타일)            Path    늑대가 걷는 길 (한 줄로 이어져야 함)
    ///   Slots   미니언 배치 칸               Deco    장식 (게임 판정 없음)
    ///   Markers 이름에 Spawn / Barricade / Hero 가 들어간 타일 — 길 시작 · 바리케이드 · 길 끝 (게임에서는 숨김)
    /// 기본 배치 칸 뒤에 이동용 ExtraSlots를 붙여 기존 저장의 칸 번호를 유지한다.
    /// </summary>
    public static class MapBaker
    {
        public const string Ground = "Ground", PathLayer = "Path", SlotsLayer = "Slots", Deco = "Deco", Markers = "Markers";
        public const string ExtraSlotsLayer = "ExtraSlots";
        public const string AlternatePathLayer = "AlternatePath";
        public const string PortalLayer = "Portal";
        public const string FastGroundLayer = "FastGround";
        public const string SlowGroundLayer = "SlowGround";
        // 제안값. 바닥 구간 내부에서만 늑대의 이동 속도에 곱한다.
        const float FastGroundMultiplier = 1.30f, SlowGroundMultiplier = 0.75f;
        /// <summary>캐릭터 발이 칸 가운데보다 조금 아래에 오도록 (칸 안에 서 있게 보이도록).</summary>
        public const float FootOffset = -0.2f;

        static readonly Vector3Int[] Dirs = { Vector3Int.up, Vector3Int.right, Vector3Int.down, Vector3Int.left };

        /// <summary>info.PrefabPath 의 프리팹이 있으면 읽어서 덮어쓴다. 실패하면 경고를 남기고 테이블 값을 그대로 둔다.</summary>
        public static bool TryBake(BattleMapInfo info)
        {
            if (string.IsNullOrEmpty(info.PrefabPath)) return false;
            var prefab = Resources.Load<GameObject>(info.PrefabPath);
            if (prefab == null) return false;
            if (Bake(prefab, info, out var error)) return true;
            Debug.LogWarning($"[맵] {info.Key} ({info.PrefabPath}) 타일맵을 읽지 못해 테이블 좌표로 진행합니다: {error}");
            return false;
        }

        public static Tilemap Layer(GameObject root, string name)
        {
            var t = root.transform.Find(name);
            return t != null ? t.GetComponent<Tilemap>() : null;
        }

        static List<Vector3Int> Cells(Tilemap tm)
        {
            var list = new List<Vector3Int>();
            if (tm == null) return list;
            var b = tm.cellBounds;
            foreach (var p in b.allPositionsWithin)
                if (tm.HasTile(p)) list.Add(p);
            return list;
        }

        public static bool Bake(GameObject root, BattleMapInfo info, out string error)
        {
            error = null;
            var grid = root.GetComponent<Grid>();
            if (grid == null) { error = "루트에 Grid 가 없음"; return false; }
            var pathTm = Layer(root, PathLayer);
            var slotTm = Layer(root, SlotsLayer);
            var markTm = Layer(root, Markers);
            if (pathTm == null || slotTm == null || markTm == null) { error = "Path · Slots · Markers 레이어 중 없는 것이 있음"; return false; }

            var cs = grid.cellSize;
            Vector2 origin = root.transform.position;
            Vector2 Center(Vector3Int c) => origin + new Vector2((c.x + 0.5f) * cs.x, (c.y + 0.5f) * cs.y);

            var path = new HashSet<Vector3Int>(Cells(pathTm));
            if (path.Count < 2) { error = "Path 레이어에 길이 없음"; return false; }
            Vector3Int? spawn = null, hero = null, bar = null;
            foreach (var c in Cells(markTm))
            {
                var n = markTm.GetTile(c).name;
                if (n.Contains("Spawn")) spawn = c;
                else if (n.Contains("Barricade")) bar = c;
                else if (n.Contains("Hero")) hero = c;
            }
            if (spawn == null || hero == null || bar == null) { error = "Markers 에 Spawn · Barricade · Hero 마커가 모두 있어야 함"; return false; }
            if (!path.Contains(spawn.Value) || !path.Contains(hero.Value) || !path.Contains(bar.Value))
            { error = "Spawn · Barricade · Hero 마커는 길(Path) 칸 위에 있어야 함"; return false; }

            // 스폰부터 한 칸씩 따라가며 길 순서를 만든다 (갈림길 · 끊김 검사)
            var order = new List<Vector3Int> { spawn.Value };
            var prev = new Vector3Int(int.MinValue, 0, 0);
            var cur = spawn.Value;
            while (cur != hero.Value)
            {
                var next = Dirs.Select(d => cur + d).Where(p => path.Contains(p) && p != prev).ToList();
                if (next.Count == 0) { error = $"길이 ({cur.x}, {cur.y}) 에서 끊김"; return false; }
                if (next.Count > 1) { error = $"길이 ({cur.x}, {cur.y}) 에서 갈라짐 — 길 칸끼리는 앞뒤 칸 말고는 붙어 있으면 안 됨"; return false; }
                prev = cur;
                cur = next[0];
                order.Add(cur);
                if (order.Count > path.Count) { error = "길이 고리 모양으로 이어짐"; return false; }
            }
            if (order.Count != path.Count) { error = $"스폰 → 영웅 길에 이어지지 않은 길 칸이 {path.Count - order.Count}개 있음"; return false; }

            var foot = new Vector2(0f, FootOffset);
            var pts = order.Select(c => Center(c) + foot).ToList();
            int bi = order.IndexOf(bar.Value);
            float barDist = 0f;
            for (int i = 1; i <= bi; i++) barDist += Vector2.Distance(pts[i - 1], pts[i]);

            var alternate = new HashSet<Vector3Int>(Cells(Layer(root, AlternatePathLayer)));
            List<Vector3Int> branch = null;
            int mergeIndex = 0;
            if (alternate.Count > 0)
            {
                var intersections = alternate.Where(path.Contains).ToList();
                if (intersections.Count != 1)
                { error = "보조 경로는 본길의 합류 칸 하나만 공유해야 함"; return false; }
                var merge = intersections[0];
                mergeIndex = order.IndexOf(merge);
                if (mergeIndex <= 0 || mergeIndex >= bi)
                { error = "합류 칸은 굴과 울타리 사이에 있어야 함"; return false; }

                branch = new List<Vector3Int> { merge };
                var seen = new HashSet<Vector3Int> { merge };
                while (true)
                {
                    var next = Dirs.Select(d => branch[branch.Count - 1] + d)
                        .Where(c => alternate.Contains(c) && !seen.Contains(c)).ToList();
                    if (next.Count == 0) break;
                    if (next.Count > 1) { error = "보조 경로가 갈라짐"; return false; }
                    branch.Add(next[0]);
                    seen.Add(next[0]);
                }
                if (branch.Count != alternate.Count || branch.Count != mergeIndex + 1 ||
                    Dirs.Count(d => alternate.Contains(branch[branch.Count - 1] + d)) != 1)
                { error = "보조 경로가 연결되지 않았거나 합류 전 길이가 본길과 다름"; return false; }
                branch.Reverse();
                branch.AddRange(order.Skip(mergeIndex + 1));
            }

            var portals = Cells(Layer(root, PortalLayer));
            var stops = portals.Select(cell => order.IndexOf(cell)).OrderBy(i => i).ToArray();
            if (stops.Length != 0 &&
                (stops.Length != 2 || stops[0] <= 0 || stops[1] - stops[0] < 2 || stops[1] >= bi || branch != null))
            { error = "수정문 두 칸은 단일 경로의 스폰과 울타리 사이에 있어야 함"; return false; }

            var fast = Cells(Layer(root, FastGroundLayer));
            var slow = Cells(Layer(root, SlowGroundLayer));
            var speedCells = fast.Concat(slow).Select(cell => order.IndexOf(cell)).OrderBy(i => i).ToArray();
            if (speedCells.Length > 0 &&
                ((fast.Count > 0 && slow.Count > 0) || branch != null || stops.Length != 0 ||
                    speedCells[0] <= 0 || speedCells[speedCells.Length - 1] >= bi ||
                    speedCells[speedCells.Length - 1] - speedCells[0] + 1 != speedCells.Length))
            { error = "속도 구간은 단일 경로의 스폰과 울타리 사이에 연속된 칸이어야 함"; return false; }

            var heroPos = Center(hero.Value) + foot;
            IEnumerable<Vector3Int> NearHero(Tilemap tiles) => Cells(tiles)
                .OrderBy(c => (Center(c) - Center(hero.Value)).sqrMagnitude)
                .ThenBy(c => c.x).ThenBy(c => c.y);
            var slots = NearHero(slotTm).ToList();
            if (slots.Count == 0) { error = "Slots 레이어에 배치 칸이 없음"; return false; }
            slots.AddRange(NearHero(Layer(root, ExtraSlotsLayer)));
            if (slots.Distinct().Count() != slots.Count) { error = "배치 칸이 서로 겹침"; return false; }
            foreach (var s in slots)
                if (path.Contains(s) || alternate.Contains(s)) { error = $"배치 칸 ({s.x}, {s.y}) 이 길 위에 있음"; return false; }

            info.CellSize = cs.x;
            info.SetPath(pts, barDist);
            if (stops.Length == 2) info.SetPortal(stops[0], stops[1]);
            if (speedCells.Length > 0)
                info.SetSpeedZone(speedCells[0], speedCells[speedCells.Length - 1],
                    fast.Count > 0 ? FastGroundMultiplier : SlowGroundMultiplier);
            if (branch != null)
                info.SetAlternatePath(branch.Select(c => Center(c) + foot).ToList(), info.PathAt[mergeIndex]);
            info.PathCells = order.ToArray();
            info.Slots = slots.Select(c => Center(c) + foot).ToArray();
            info.SlotCells = slots.ToArray();
            info.SlotOrder = Enumerable.Range(0, slots.Count).ToArray();
            info.FromTilemap = true;

            var gtm = Layer(root, Ground);
            var gb = gtm != null && Cells(gtm).Count > 0 ? gtm.cellBounds : pathTm.cellBounds;
            var min = origin + new Vector2(gb.xMin * cs.x, gb.yMin * cs.y);
            var max = origin + new Vector2(gb.xMax * cs.x, gb.yMax * cs.y);
            info.Bounds = Rect.MinMaxRect(min.x - 1f, min.y - 1f, max.x + 1f, max.y + 1f);
            return true;
        }
    }
}
