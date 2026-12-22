using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 조각 하나. mesh 정점은 center를 뺀 값(제 가운데가 원점), center는 원본 메시 좌표.
    public struct FracturePiece
    {
        public Mesh mesh;
        public Vector3 center;
    }

    /// 굽기 때 메시를 조각낸다(부서짐 겹). 메시 안에 씨앗 점을 뿌리고, 씨앗마다 다른 씨앗과의 가운데 평면으로 잘라
    /// 그 칸만 남긴다(보로노이). 잘린 면은 고리로 이어 귀 자르기로 막는다. 원본은 닫힌 입체여야 한다.
    public static class MeshFracture
    {
        struct V
        {
            public Vector3 p, n;
            public Vector2 uv;
        }

        /// 상자 메시. 바닥 가운데가 원점, 면마다 정점을 따로 둔다(각진 노멀), UV 0~1.
        public static Mesh Box(Vector3 size)
        {
            float hx = size.x * 0.5f, hz = size.z * 0.5f, h = size.y;
            // 모서리 여덟 개를 한 번만 계산한다: 면끼리 같은 모서리가 비트까지 같아야 자를 때 이음매가 맞는다.
            Vector3 Corner(Vector3 s) => new Vector3(s.x > 0f ? hx : -hx, s.y > 0f ? h : 0f, s.z > 0f ? hz : -hz);
            var faces = new[]
            {
                (Vector3.right, Vector3.up, Vector3.forward), (Vector3.left, Vector3.forward, Vector3.up),
                (Vector3.up, Vector3.forward, Vector3.right), (Vector3.down, Vector3.right, Vector3.forward),
                (Vector3.forward, Vector3.right, Vector3.up), (Vector3.back, Vector3.up, Vector3.right),
            };
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            foreach (var (nrm, u, w) in faces)
            {
                // Cross(u, w) = nrm 이므로 (−u−w, +u−w, +u+w, −u+w) 차례면 Cross(b−a, c−a)가 바깥을 본다.
                int o = v.Count;
                v.Add(Corner(nrm - u - w)); v.Add(Corner(nrm + u - w)); v.Add(Corner(nrm + u + w)); v.Add(Corner(nrm - u + w));
                for (int k = 0; k < 4; k++) n.Add(nrm);
                uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(1f, 0f)); uv.Add(new Vector2(1f, 1f)); uv.Add(new Vector2(0f, 1f));
                t.Add(o); t.Add(o + 1); t.Add(o + 2); t.Add(o); t.Add(o + 2); t.Add(o + 3);
            }
            var m = new Mesh { name = "box", vertices = v.ToArray(), normals = n.ToArray(), uv = uv.ToArray() };
            m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        /// 덩어리가 둘 이상이면 자르지 않고 덩어리를 돌려준다. 아니면 보로노이 count칸(빈 칸은 버림).
        /// focus(0~1)만큼의 씨앗은 hit 둘레(경계 대각선 × 0.3)에 뿌려 맞은 점 가까이 조각이 잘다. 같은 인자면 같은 결과.
        /// 조각을 못 만들면(열린 메시 등) 빈 목록.
        public static List<FracturePiece> Pieces(Mesh src, int count, Vector3 hit, float focus, int seed)
        {
            var result = new List<FracturePiece>();
            var centers = new List<Vector3>();
            var islands = MeshIslands.Split(src, centers);
            if (islands.Count >= 2)
            {
                for (int i = 0; i < islands.Count; i++) result.Add(new FracturePiece { mesh = islands[i], center = centers[i] });
                return result;
            }

            var tris = Read(src);
            if (tris.Count < 12) return result;
            var bounds = new Bounds(tris[0].p, Vector3.zero);
            foreach (var x in tris) bounds.Encapsulate(x.p);
            float diag = bounds.size.magnitude;
            if (diag < 1e-6f) return result;

            var seeds = Seeds(tris, bounds, Mathf.Max(2, count), hit, Mathf.Clamp01(focus), seed);
            if (seeds.Count < 2) return result;
            for (int i = 0; i < seeds.Count; i++)
            {
                var cell = tris;
                var si = seeds[i];
                // 가까운 씨앗부터 자르면 칸이 빨리 작아져 다음 평면이 싸다.
                foreach (int j in Enumerable.Range(0, seeds.Count).Where(j => j != i).OrderBy(j => (seeds[j] - si).sqrMagnitude))
                {
                    var nrm = (seeds[j] - si).normalized;
                    cell = Clip(cell, nrm, Vector3.Dot(nrm, (si + seeds[j]) * 0.5f), diag);
                    if (cell.Count == 0) break;
                }
                if (cell.Count == 0) continue;
                result.Add(ToPiece(cell, bounds, "piece_" + result.Count));
            }
            return result;
        }

        static List<V> Read(Mesh m)
        {
            var v = m.vertices; var t = m.triangles; var n = m.normals; var uv = m.uv;
            var o = new List<V>(t.Length);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                var face = Vector3.Cross(b - a, c - a).normalized;
                for (int k = 0; k < 3; k++)
                {
                    int q = t[i + k];
                    o.Add(new V { p = v[q], n = n.Length == v.Length ? n[q] : face, uv = uv.Length == v.Length ? uv[q] : Vector2.zero });
                }
            }
            return o;
        }

        static List<Vector3> Seeds(List<V> tris, Bounds b, int count, Vector3 hit, float focus, int seed)
        {
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            float radius = b.size.magnitude * 0.3f, minGap = b.size.magnitude * 1e-4f;
            var seeds = new List<Vector3>();
            for (int tries = count * 30; seeds.Count < count && tries > 0; tries--)
            {
                Vector3 p;
                if (R() < focus)
                {
                    Vector3 d;
                    do d = new Vector3(R() * 2f - 1f, R() * 2f - 1f, R() * 2f - 1f); while (d.sqrMagnitude > 1f);
                    p = hit + d * radius;
                }
                else p = new Vector3(Mathf.Lerp(b.min.x, b.max.x, R()), Mathf.Lerp(b.min.y, b.max.y, R()), Mathf.Lerp(b.min.z, b.max.z, R()));
                if (!b.Contains(p) || !Inside(tris, p)) continue;
                if (seeds.Any(s => (s - p).sqrMagnitude < minGap * minGap)) continue;
                seeds.Add(p);
            }
            return seeds;
        }

        /// +x 반직선이 겉면을 홀수 번 지나면 안.
        static bool Inside(List<V> tris, Vector3 p)
        {
            int hits = 0;
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 a = tris[i].p, e1 = tris[i + 1].p - a, e2 = tris[i + 2].p - a;
                // 방향 (1,0,0)과의 묄러-트럼보어
                var h = new Vector3(0f, -e2.z, e2.y);                // Cross(dir, e2)
                float det = Vector3.Dot(e1, h);
                if (Mathf.Abs(det) < 1e-12f) continue;
                float inv = 1f / det;
                var s = p - a;
                float u = Vector3.Dot(s, h) * inv;
                if (u < 0f || u > 1f) continue;
                var q = Vector3.Cross(s, e1);
                float w = q.x * inv;                                  // Dot(dir, q)
                if (w < 0f || u + w > 1f) continue;
                if (Vector3.Dot(e2, q) * inv > 0f) hits++;
            }
            return (hits & 1) == 1;
        }

        /// n·p ≤ d 쪽만 남기고 잘린 단면을 막는다. 모두 안쪽이면 그대로 돌려준다.
        static List<V> Clip(List<V> tris, Vector3 n, float d, float diag)
        {
            var o = new List<V>(tris.Count);
            var segs = new List<(Vector3, Vector3)>();
            bool anyOut = false;
            var poly = new List<V>(4);
            var cuts = new List<Vector3>(2);
            for (int i = 0; i < tris.Count; i += 3)
            {
                float s0 = Vector3.Dot(n, tris[i].p) - d, s1 = Vector3.Dot(n, tris[i + 1].p) - d, s2 = Vector3.Dot(n, tris[i + 2].p) - d;
                bool i0 = s0 <= 0f, i1 = s1 <= 0f, i2 = s2 <= 0f;
                if (i0 && i1 && i2) { o.Add(tris[i]); o.Add(tris[i + 1]); o.Add(tris[i + 2]); continue; }
                anyOut = true;
                if (!i0 && !i1 && !i2) continue;
                poly.Clear(); cuts.Clear();
                for (int k = 0; k < 3; k++)
                {
                    var cur = tris[i + k]; var nxt = tris[i + (k + 1) % 3];
                    float sc = k == 0 ? s0 : k == 1 ? s1 : s2, sn = k == 0 ? s1 : k == 1 ? s2 : s0;
                    if (sc <= 0f) poly.Add(cur);
                    if ((sc <= 0f) != (sn <= 0f))
                    {
                        var x = Cut(cur, nxt, sc, sn);
                        poly.Add(x); cuts.Add(x.p);
                    }
                }
                for (int k = 1; k + 1 < poly.Count; k++) { o.Add(poly[0]); o.Add(poly[k]); o.Add(poly[k + 1]); }
                if (cuts.Count == 2) segs.Add((cuts[0], cuts[1]));
            }
            if (!anyOut) return tris;
            if (o.Count > 0) Cap(o, segs, n, diag);
            return o;
        }

        /// 모서리 교점: 두 끝점을 정해진 순서(사전순)로 놓고 계산해 이웃 삼각형과 비트까지 같은 점이 나온다.
        static V Cut(V a, V b, float sa, float sb)
        {
            if (Less(b.p, a.p)) { var x = a; a = b; b = x; var y = sa; sa = sb; sb = y; }
            float t = sa / (sa - sb);
            return new V
            {
                p = a.p + (b.p - a.p) * t,
                n = Vector3.Lerp(a.n, b.n, t).normalized,
                uv = Vector2.Lerp(a.uv, b.uv, t),
            };
        }

        static bool Less(Vector3 a, Vector3 b) => a.x != b.x ? a.x < b.x : a.y != b.y ? a.y < b.y : a.z < b.z;

        /// 잘린 선분을 고리로 이어 평면 위 2D로 옮겨 귀 자르기로 메운다(바깥 = +n). 닫히지 않는 고리는 버린다.
        static void Cap(List<V> o, List<(Vector3 a, Vector3 b)> segs, Vector3 n, float diag)
        {
            if (segs.Count < 3) return;
            float tol = 1e-5f;
            var pts = new List<Vector3>();
            var grid = new Dictionary<Vector3Int, List<int>>();
            int Id(Vector3 p)
            {
                var k = Vector3Int.FloorToInt(p / tol);
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                    if (grid.TryGetValue(k + new Vector3Int(x, y, z), out var ids))
                        foreach (var id in ids) if ((pts[id] - p).sqrMagnitude <= tol * tol) return id;
                pts.Add(p);
                if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<int>();
                list.Add(pts.Count - 1);
                return pts.Count - 1;
            }
            var adj = new Dictionary<int, List<int>>();
            foreach (var (a, b) in segs)
            {
                int ia = Id(a), ib = Id(b);
                if (ia == ib) continue;
                if (!adj.TryGetValue(ia, out var la)) adj[ia] = la = new List<int>();
                if (!adj.TryGetValue(ib, out var lb)) adj[ib] = lb = new List<int>();
                la.Add(ib); lb.Add(ia);
            }
            var u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var w = Vector3.Cross(n, u);   // Cross(u, w) = n: 2D 반시계 = 바깥 +n
            var seen = new HashSet<int>();
            foreach (int start in adj.Keys.ToList())
            {
                if (seen.Contains(start)) continue;
                var loop = new List<int>();
                int prev = -1, cur = start;
                bool ok = true;
                while (true)
                {
                    if (!adj.TryGetValue(cur, out var nb) || nb.Count != 2) { ok = false; break; }
                    seen.Add(cur);
                    loop.Add(cur);
                    int next = nb[0] != prev ? nb[0] : nb[1];
                    if (nb[0] == nb[1]) { ok = false; break; }
                    prev = cur; cur = next;
                    if (cur == start) break;
                    if (seen.Contains(cur)) { ok = false; break; }
                }
                if (!ok || loop.Count < 3) continue;
                var p2 = loop.Select(id => new Vector2(Vector3.Dot(pts[id], u), Vector3.Dot(pts[id], w))).ToList();
                float area = 0f;
                for (int k = 0; k < p2.Count; k++) { var a = p2[k]; var b = p2[(k + 1) % p2.Count]; area += a.x * b.y - b.x * a.y; }
                if (area < 0f) { loop.Reverse(); p2.Reverse(); }
                foreach (var (a, b, c) in EarClip(p2))
                    foreach (int k in new[] { a, b, c })
                        o.Add(new V { p = pts[loop[k]], n = n, uv = p2[k] / diag });
            }
        }

        /// 반시계 단순 다각형을 삼각형(반시계)으로. 한 줄에 선 꼭짓점도 버리지 않는다(이웃 면과 이음매가 맞게).
        static IEnumerable<(int, int, int)> EarClip(List<Vector2> p)
        {
            var idx = Enumerable.Range(0, p.Count).ToList();
            float scale = 0f;
            foreach (var q in p) scale = Mathf.Max(scale, Mathf.Abs(q.x), Mathf.Abs(q.y));
            float eps = 1e-10f * Mathf.Max(1f, scale * scale);
            float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            int guard = p.Count * p.Count + 8;
            while (idx.Count > 3 && guard-- > 0)
            {
                int c = idx.Count, pick = -1;
                for (int k = 0; k < c && pick < 0; k++)
                {
                    int ia = idx[(k + c - 1) % c], ib = idx[k], ic = idx[(k + 1) % c];
                    float cr = Cross(p[ia], p[ib], p[ic]);
                    if (cr < -eps) continue;
                    if (cr <= eps)
                    {
                        // 한 줄: 되돌아가는 뾰족 끝이 아니면 납작한 삼각형으로 떼어 낸다.
                        if (Vector2.Dot(p[ib] - p[ia], p[ic] - p[ib]) > 0f) pick = k;
                        continue;
                    }
                    bool empty = true;
                    foreach (int j in idx)
                    {
                        if (j == ia || j == ib || j == ic) continue;
                        var q = p[j];
                        if ((q - p[ia]).sqrMagnitude < 1e-14f || (q - p[ib]).sqrMagnitude < 1e-14f || (q - p[ic]).sqrMagnitude < 1e-14f) continue;
                        if (Cross(p[ia], p[ib], q) >= -eps && Cross(p[ib], p[ic], q) >= -eps && Cross(p[ic], p[ia], q) >= -eps) { empty = false; break; }
                    }
                    if (empty) pick = k;
                }
                if (pick < 0) pick = 0;   // 막힘: 그래도 끝낸다(고리가 단순하지 않을 때)
                int cc = idx.Count;
                yield return (idx[(pick + cc - 1) % cc], idx[pick], idx[(pick + 1) % cc]);
                idx.RemoveAt(pick);
            }
            if (idx.Count == 3) yield return (idx[0], idx[1], idx[2]);
        }

        static FracturePiece ToPiece(List<V> tris, Bounds whole, string name)
        {
            float vol = 0f; Vector3 c = Vector3.zero;
            var b = new Bounds(tris[0].p, Vector3.zero);
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 a = tris[i].p, e = tris[i + 1].p, f = tris[i + 2].p;
                float tv = Vector3.Dot(a, Vector3.Cross(e, f)) / 6f;
                vol += tv; c += tv * (a + e + f) / 4f;
                b.Encapsulate(a); b.Encapsulate(e); b.Encapsulate(f);
            }
            var center = Mathf.Abs(vol) > 1e-9f * Mathf.Max(1e-6f, whole.size.x * whole.size.y * whole.size.z) ? c / vol : b.center;
            var m = new Mesh { name = name };
            if (tris.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices = tris.Select(x => x.p - center).ToArray();
            m.normals = tris.Select(x => x.n).ToArray();
            m.uv = tris.Select(x => x.uv).ToArray();
            m.SetTriangles(Enumerable.Range(0, tris.Count).ToArray(), 0);
            m.RecalculateBounds();
            return new FracturePiece { mesh = m, center = center };
        }
    }
}
