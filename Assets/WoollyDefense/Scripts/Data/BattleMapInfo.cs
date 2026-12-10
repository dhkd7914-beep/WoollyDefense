using System.Collections.Generic;
using UnityEngine;

namespace WoollyDefense.Data
{
    /// <summary>
    /// 전투 맵을 월드 좌표(m)로 풀어 둔 값. 늑대는 스폰 → 영웅까지 이어진 길(Path)을 따라 걷고,
    /// 위치는 "길 위 거리(Dist)"로 다룬다. Resources/Map/&lt;Key&gt;.prefab (Tilemap)이 있으면 그 타일에서 읽고,
    /// 없으면 BattleMap 테이블의 좌표로 곧은 길을 만든다.
    /// </summary>
    public class BattleMapInfo
    {
        /// <summary>늑대가 스폰 칸보다 이만큼 뒤(굴 안)에서 나온다.</summary>
        public const float SpawnLead = 0.8f;
        /// <summary>코너에서 옆 간격(Lateral) 방향을 부드럽게 돌리는 거리.</summary>
        const float NormalBlend = 0.35f;

        public string Key;
        public string PrefabPath;
        public bool FromTilemap;
        public float CellSize = 1.25f;

        /// <summary>스폰 → 영웅 길 길이 (m).</summary>
        public float LaneLength;
        public Vector2 Spawn, Barricade, Hero;
        public Vector2[] Slots;
        public Vector3Int[] SlotCells;
        public int[] SlotOrder;

        public Vector2[] Path = new Vector2[0];
        public float[] PathAt = new float[0];
        public Vector3Int[] PathCells = new Vector3Int[0];
        public float BarricadeDist, HeroDist;
        /// <summary>투사체가 이 밖으로 나가면 사라진다.</summary>
        public Rect Bounds = new Rect(-10f, -5f, 20f, 30f);

        BattleMapInfo _alternate;
        public float SpeedZoneStart { get; private set; }
        public float SpeedZoneEnd { get; private set; }
        public float SpeedZoneMultiplier { get; private set; } = 1f;
        public float SpeedMultiplierAt(float distance) =>
            distance >= SpeedZoneStart && distance < SpeedZoneEnd ? SpeedZoneMultiplier : 1f;

        internal void SetSpeedZone(int first, int last, float multiplier)
        {
            SpeedZoneStart = (PathAt[first - 1] + PathAt[first]) * 0.5f;
            SpeedZoneEnd = (PathAt[last] + PathAt[last + 1]) * 0.5f;
            SpeedZoneMultiplier = multiplier;
        }

        // Consume movement time separately on each side of a terrain boundary.
        internal float MoveAlong(float distance, float target, float speed, ref float seconds)
        {
            if (distance == target || speed <= 0f) return distance;
            bool forward = target > distance;
            while (seconds > 0f && distance != target)
            {
                float factor = forward ? SpeedMultiplierAt(distance) :
                    (distance > SpeedZoneStart && distance <= SpeedZoneEnd ? SpeedZoneMultiplier : 1f);
                float next = target;
                if (SpeedZoneMultiplier != 1f)
                {
                    if (forward && distance < SpeedZoneEnd)
                        next = Mathf.Min(target, distance < SpeedZoneStart ? SpeedZoneStart : SpeedZoneEnd);
                    else if (!forward && distance > SpeedZoneStart)
                        next = Mathf.Max(target, distance > SpeedZoneEnd ? SpeedZoneEnd : SpeedZoneStart);
                }
                float rate = speed * factor;
                float duration = Mathf.Abs(next - distance) / rate;
                if (duration > seconds)
                {
                    distance = Mathf.MoveTowards(distance, next, rate * seconds);
                    seconds = 0f;
                }
                else
                {
                    distance = next;
                    seconds -= duration;
                }
            }
            return distance;
        }
        public float PortalEntryDist { get; private set; }
        public float PortalExitDist { get; private set; }
        public bool HasPortal => PortalExitDist > PortalEntryDist;

        internal void SetPortal(int entry, int exit)
        {
            PortalEntryDist = PathAt[entry];
            PortalExitDist = PathAt[exit];
        }

        // No enemy can stand on the section replaced by the portal.
        public float ClearPortalGap(float distance) =>
            HasPortal && distance >= PortalEntryDist && distance < PortalExitDist ? PortalExitDist : distance;
        public float SharedPathStartDist { get; private set; }
        public bool HasAlternatePath => _alternate != null;
        public BattleMapInfo Route(bool alternate) => alternate && _alternate != null ? _alternate : this;

        internal void SetAlternatePath(IList<Vector2> points, float mergeDist)
        {
            SharedPathStartDist = mergeDist;
            _alternate = new BattleMapInfo();
            _alternate.SetPath(points, BarricadeDist);
        }

        public void SetPath(IList<Vector2> pts, float barricadeDist)
        {
            _alternate = null;
            SharedPathStartDist = 0f;
            PortalEntryDist = PortalExitDist = 0f;
            SpeedZoneStart = SpeedZoneEnd = 0f;
            SpeedZoneMultiplier = 1f;
            Path = new Vector2[pts.Count];
            PathAt = new float[pts.Count];
            float acc = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0) acc += Vector2.Distance(pts[i - 1], pts[i]);
                Path[i] = pts[i];
                PathAt[i] = acc;
            }
            HeroDist = acc;
            LaneLength = acc;
            BarricadeDist = Mathf.Clamp(barricadeDist, 0f, acc);
            Spawn = Path.Length > 0 ? Path[0] : Vector2.zero;
            Hero = Path.Length > 0 ? Path[Path.Length - 1] : Vector2.zero;
            Barricade = Eval(BarricadeDist);
        }

        int Segment(float d)
        {
            int n = Path.Length;
            if (n < 2) return 0;
            if (d <= 0f) return 0;
            if (d >= HeroDist) return n - 2;
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (PathAt[mid] <= d) lo = mid; else hi = mid;
            }
            return lo;
        }

        /// <summary>길 위 거리 d 의 월드 위치. 0 보다 작거나 끝을 넘으면 첫 · 끝 구간 방향으로 늘린다.</summary>
        public Vector2 Eval(float d)
        {
            if (Path.Length == 0) return Vector2.zero;
            if (Path.Length == 1) return Path[0];
            int i = Segment(d);
            float len = PathAt[i + 1] - PathAt[i];
            if (len <= 1e-5f) return Path[i];
            return Path[i] + (Path[i + 1] - Path[i]) * ((d - PathAt[i]) / len);
        }

        /// <summary>d 에서 걷는 방향 (단위 벡터).</summary>
        public Vector2 Tangent(float d)
        {
            if (Path.Length < 2) return Vector2.down;
            int i = Segment(d);
            var t = Path[i + 1] - Path[i];
            return t.sqrMagnitude > 1e-8f ? t.normalized : Vector2.down;
        }

        /// <summary>옆 간격 방향 (걷는 방향의 왼쪽). 코너 근처에서는 앞뒤 방향을 섞어 부드럽게 돈다.</summary>
        public Vector2 Normal(float d)
        {
            var t = Tangent(d - NormalBlend) + Tangent(d + NormalBlend);
            if (t.sqrMagnitude < 1e-6f) t = Tangent(d);
            t.Normalize();
            return new Vector2(-t.y, t.x);
        }

        /// <summary>길 위 거리 + 옆 간격 → 월드 위치.</summary>
        public Vector2 At(float d, float lateral) => Eval(d) + Normal(d) * lateral;

        /// <summary>월드 위치에 가장 가까운 길 위 거리 (도구 · 테스트용).</summary>
        public float Project(Vector2 p)
        {
            if (Path.Length < 2) return 0f;
            float best = 0f, bestSq = float.MaxValue;
            for (int i = 0; i < Path.Length - 1; i++)
            {
                var a = Path[i];
                var ab = Path[i + 1] - a;
                float len2 = ab.sqrMagnitude;
                float k = len2 > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2) : 0f;
                float sq = (a + ab * k - p).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = PathAt[i] + Mathf.Sqrt(len2) * k; }
            }
            return best;
        }
    }
}
