using System.Collections.Generic;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 한 메시에 따로 떨어진 덩어리(섬)가 여럿이면 하나씩 떼어 낸다. 돌 여러 개를 한 파일에 묶은 에셋이 흔하다
    /// (stone2.FBX는 돌 8개). 파편 하나에 한 덩어리만 그려야 따로따로 날고 구른다.
    public static class MeshIslands
    {
        /// 섬이 하나면 빈 목록. 여럿이면 섬마다 새 메시(제 가운데가 원점, 크기는 그대로).
        public static List<Mesh> Split(Mesh src) => Split(src, null);

        /// centers가 있으면 섬마다 뺀 가운데(원본 메시 좌표)를 차례로 담는다.
        public static List<Mesh> Split(Mesh src, List<Vector3> centers)
        {
            var v = src.vertices;
            var t = src.triangles;
            int n = v.Length;
            // UV·법선 이음매로 갈린 같은 자리 정점을 한 점으로 본다.
            var at = new Dictionary<Vector3Int, int>();
            var parent = new int[n];
            for (int i = 0; i < n; i++)
            {
                var k = Vector3Int.RoundToInt(v[i] * 100000f);
                if (!at.TryGetValue(k, out var first)) { first = i; at[k] = i; }
                parent[i] = first;
            }
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = Find(parent, t[i]);
                Union(parent, a, t[i + 1]);
                Union(parent, a, t[i + 2]);
            }
            var islandOf = new Dictionary<int, List<int>>();   // 뿌리 → 삼각형 시작 번호들
            for (int i = 0; i < t.Length; i += 3)
            {
                int root = Find(parent, t[i]);
                if (!islandOf.TryGetValue(root, out var tris)) islandOf[root] = tris = new List<int>();
                tris.Add(i);
            }
            var result = new List<Mesh>();
            if (islandOf.Count < 2) return result;

            var nrm = src.normals; var uv = src.uv; var tan = src.tangents; var col = src.colors;
            foreach (var tris in islandOf.Values)
            {
                var map = new Dictionary<int, int>();
                var idx = new List<int>();
                foreach (var start in tris)
                    for (int j = 0; j < 3; j++)
                    {
                        int old = t[start + j];
                        if (!map.TryGetValue(old, out var nu)) { nu = map.Count; map[old] = nu; }
                        idx.Add(nu);
                    }
                var verts = new Vector3[map.Count];
                foreach (var kv in map) verts[kv.Value] = v[kv.Key];
                var b = GeometryUtility.CalculateBounds(verts, Matrix4x4.identity);
                for (int i = 0; i < verts.Length; i++) verts[i] -= b.center;
                centers?.Add(b.center);
                var m = new Mesh { name = src.name + "_" + result.Count, vertices = verts };
                if (nrm.Length == n) m.normals = Pick(nrm, map);
                if (uv.Length == n) m.uv = Pick(uv, map);
                if (tan.Length == n) m.tangents = Pick(tan, map);
                if (col.Length == n) m.colors = Pick(col, map);
                m.SetTriangles(idx, 0);
                m.RecalculateBounds();
                result.Add(m);
            }
            return result;
        }

        static T[] Pick<T>(T[] src, Dictionary<int, int> map)
        {
            var o = new T[map.Count];
            foreach (var kv in map) o[kv.Value] = src[kv.Key];
            return o;
        }

        static int Find(int[] p, int x)
        {
            while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; }
            return x;
        }

        static void Union(int[] p, int a, int b)
        {
            int ra = Find(p, a), rb = Find(p, b);
            if (ra != rb) p[rb] = ra;
        }
    }
}
