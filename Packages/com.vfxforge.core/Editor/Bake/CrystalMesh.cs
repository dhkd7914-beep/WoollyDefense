using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 얼음 결정 한 자루(밑 원점, 위로 length)와 그 깨진 조각. 삼각형마다 꼭짓점을 따로 둬 면이 각져 보인다.
    /// 단면은 sides각형(반지름 흔들기·한쪽 누르기), 위는 살짝 좁아진 뒤 어긋난 꼭지로 모인다. 위쪽 모서리를 bevels장 깎는다.
    /// UV: u = 둘레(0~1), v = 높이 / length. 셰이더가 금·서리 그림을 이 좌표로 읽는다.
    public static class CrystalMesh
    {
        const float Eps = 1e-6f;

        public static Mesh Build(int sides, float radius, float length, float jitter, float tipRatio, int bevels, float blade, int seed)
        {
            sides = Mathf.Clamp(sides, 3, 12);
            radius = Mathf.Max(1e-4f, radius);
            length = Mathf.Max(radius, length);
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            float tip = Mathf.Clamp(tipRatio, 0.05f, 0.9f);
            float bodyH = length * (1f - tip);
            // 칼날처럼: 단면을 x로 누른다(0이면 둥근 단면)
            float squash = 1f - Mathf.Clamp(blade, 0f, 0.8f) * (0.5f + 0.5f * R());
            var bottom = new Vector3[sides];
            var top = new Vector3[sides];
            float a0 = R() * Mathf.PI * 2f, step = Mathf.PI * 2f / sides;
            for (int j = 0; j < sides; j++)
            {
                float a = a0 + j * step + (R() - 0.5f) * 0.35f * step;
                float rr = radius * (1f + (R() * 2f - 1f) * Mathf.Clamp01(jitter));
                float rt = rr * (0.78f + 0.12f * R());
                bottom[j] = new Vector3(Mathf.Cos(a) * rr * squash, 0f, Mathf.Sin(a) * rr);
                top[j] = new Vector3(Mathf.Cos(a) * rt * squash, bodyH, Mathf.Sin(a) * rt);
            }
            var apex = new Vector3((R() - 0.5f) * 0.3f * radius, length, (R() - 0.5f) * 0.3f * radius);
            var tris = new List<Vector3>();
            for (int j = 0; j < sides; j++)
            {
                int k = (j + 1) % sides;
                tris.AddRange(new[] { bottom[j], bottom[k], top[k] });
                tris.AddRange(new[] { bottom[j], top[k], top[j] });
                tris.AddRange(new[] { top[j], top[k], apex });
                tris.AddRange(new[] { Vector3.zero, bottom[k], bottom[j] });
            }
            Orient(tris);
            // 깎인 면: 꼭지와 몸이 만나는 모서리 하나를 바깥·조금 위를 보는 평면으로 깎는다. 꼭지(apex)는 남는다
            // (가늘고 긴 결정이라 평면이 tan θ < 모서리 반지름 / 끝 길이여야 꼭지를 건드리지 않는다).
            for (int c = 0; c < Mathf.Clamp(bevels, 0, 6); c++)
            {
                var corner = top[(int)(R() * sides) % sides];
                var dir = new Vector3(corner.x, 0f, corner.z);
                if (dir.sqrMagnitude < 1e-10f) continue;
                dir.Normalize();
                float rt = new Vector2(corner.x, corner.z).magnitude;
                float tMax = Mathf.Atan2(rt, Mathf.Max(1e-5f, length - bodyH));
                float th = Mathf.Lerp(0.25f, 0.75f, R()) * Mathf.Min(tMax, 50f * Mathf.Deg2Rad);
                var n = dir * Mathf.Cos(th) + Vector3.up * Mathf.Sin(th);
                float dTop = Vector3.Dot(n, corner), dApex = Vector3.Dot(n, apex);
                if (dTop <= dApex) continue;
                tris = Clip(tris, n, Mathf.Lerp(dApex, dTop, Mathf.Lerp(0.55f, 0.8f, R())));
            }
            var m = ToMesh(tris, length, Vector3.zero);
            m.name = "crystal";
            return m;
        }

        /// 결정을 비스듬한 평면 count−1장으로 잘라 조각 count개. 평면끼리 결정 안에서 만나지 않게 기울기를 줄인다.
        /// 조각은 제 부피 가운데가 원점이라 입자로 돌릴 때 제자리에서 돈다.
        public static Mesh[] Shards(Mesh crystal, int count, int seed)
        {
            count = Mathf.Clamp(count, 1, 12);
            var v = crystal.vertices; var t = crystal.triangles;
            var tris = t.Select(i => v[i]).ToList();
            if (count == 1) return new[] { ToMesh(tris, crystal.bounds.max.y, Center(tris)) };
            var rng = new System.Random(seed);
            float R() => (float)rng.NextDouble();
            float L = crystal.bounds.max.y, Rad = v.Max(p => new Vector2(p.x, p.z).magnitude);
            var h = new float[count - 1];
            var g = new Vector2[count - 1];
            for (int k = 0; k < count - 1; k++)
            {
                // 굵은 밑은 조각이 크고 끝은 작다: 높이를 위로 조금 몰아 부피를 고르게
                float f = Mathf.Pow((k + 1f) / count, 0.85f);
                h[k] = L * Mathf.Clamp(f + (R() - 0.5f) * 0.4f / count, 0.06f, 0.94f);
                float ang = R() * Mathf.PI * 2f, slope = Mathf.Tan(Mathf.Lerp(0.15f, 0.35f, R()));
                g[k] = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * slope;
            }
            System.Array.Sort(h);
            // 이웃 평면이 반지름 안에서 엇갈리지 않게(위 평면이 늘 위): 어긋나면 기울기를 반씩 줄인다
            for (int k = 0; k < count - 2; k++)
                for (int tries = 0; tries < 20 && (h[k + 1] - h[k]) - Rad * (g[k + 1] - g[k]).magnitude < 0.02f * L; tries++)
                {
                    g[k] *= 0.5f; g[k + 1] *= 0.5f;
                }
            var outMeshes = new Mesh[count];
            for (int k = 0; k < count; k++)
            {
                var piece = tris;
                if (k < count - 1) piece = Clip(piece, Plane(g[k], h[k], out float d1), d1);
                if (k > 0)
                {
                    var n = Plane(g[k - 1], h[k - 1], out float d0);
                    piece = Clip(piece, -n, -d0);
                }
                outMeshes[k] = ToMesh(piece, L, Center(piece));
                outMeshes[k].name = "shard_" + k;
            }
            return outMeshes;
        }

        /// y − g·(x, z) = h 평면의 위쪽 노멀(단위)과 거리.
        static Vector3 Plane(Vector2 g, float h, out float d)
        {
            var nn = new Vector3(-g.x, 1f, -g.y);
            float len = nn.magnitude;
            d = h / len;
            return nn / len;
        }

        /// 닫힌 삼각형 묶음의 부피 가운데.
        static Vector3 Center(List<Vector3> tris)
        {
            float vol = 0f; Vector3 c = Vector3.zero;
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                float tv = Vector3.Dot(tris[i], Vector3.Cross(tris[i + 1], tris[i + 2])) / 6f;
                vol += tv; c += tv * (tris[i] + tris[i + 1] + tris[i + 2]) / 4f;
            }
            return Mathf.Abs(vol) > 1e-12f ? c / vol : Vector3.zero;
        }

        /// 삼각형마다 바깥(cross(b−a, c−a))이 결정 가운데에서 멀어지게 감는다.
        static void Orient(List<Vector3> tris)
        {
            var mid = Vector3.zero;
            foreach (var p in tris) mid += p;
            mid /= Mathf.Max(1, tris.Count);
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                var n = Vector3.Cross(tris[i + 1] - tris[i], tris[i + 2] - tris[i]);
                var c = (tris[i] + tris[i + 1] + tris[i + 2]) / 3f;
                if (Vector3.Dot(n, c - mid) < 0f) { var tmp = tris[i + 1]; tris[i + 1] = tris[i + 2]; tris[i + 2] = tmp; }
            }
        }

        /// dot(n, p) ≤ d 쪽만 남기고 자른 면을 막는다(볼록 단면).
        static List<Vector3> Clip(List<Vector3> tris, Vector3 n, float d)
        {
            var outTris = new List<Vector3>();
            var cut = new List<Vector3>();
            var poly = new List<Vector3>(4);
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                poly.Clear();
                for (int e = 0; e < 3; e++)
                {
                    Vector3 p = tris[i + e], q = tris[i + (e + 1) % 3];
                    float dp = Vector3.Dot(n, p) - d, dq = Vector3.Dot(n, q) - d;
                    if (dp <= Eps) poly.Add(p);
                    if (Mathf.Abs(dp) <= Eps) cut.Add(p);
                    if ((dp < -Eps && dq > Eps) || (dp > Eps && dq < -Eps))
                    {
                        var x = p + (q - p) * (dp / (dp - dq));
                        poly.Add(x); cut.Add(x);
                    }
                }
                for (int k = 1; k + 1 < poly.Count; k++) outTris.AddRange(new[] { poly[0], poly[k], poly[k + 1] });
            }
            // 막기: 자른 자리의 점을 평면 위 각도 순으로 부채꼴
            var pts = new List<Vector3>();
            foreach (var p in cut) if (!pts.Any(o => (o - p).sqrMagnitude < 1e-10f)) pts.Add(p);
            if (pts.Count >= 3)
            {
                var c = Vector3.zero;
                foreach (var p in pts) c += p;
                c /= pts.Count;
                var u = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                var w = Vector3.Cross(n, u);
                pts = pts.OrderBy(p => Mathf.Atan2(Vector3.Dot(p - c, w), Vector3.Dot(p - c, u))).ToList();
                for (int k = 0; k < pts.Count; k++)
                {
                    Vector3 a = pts[k], b = pts[(k + 1) % pts.Count];
                    if (Vector3.Dot(Vector3.Cross(a - c, b - c), n) >= 0f) outTris.AddRange(new[] { c, a, b });
                    else outTris.AddRange(new[] { c, b, a });
                }
            }
            return outTris;
        }

        /// 삼각형 묶음 → 메시. 꼭짓점을 나눠 면 노멀을 그대로 쓴다. offset을 빼 원점을 옮긴다.
        static Mesh ToMesh(List<Vector3> tris, float length, Vector3 offset)
        {
            var verts = new List<Vector3>(tris.Count);
            var norms = new List<Vector3>(tris.Count);
            var uvs = new List<Vector2>(tris.Count);
            float invL = 1f / Mathf.Max(1e-5f, length);
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                Vector3 a = tris[i], b = tris[i + 1], c = tris[i + 2];
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-16f) continue;
                n.Normalize();
                var mid = (a + b + c) / 3f;
                float um = U(mid, 0.5f);
                foreach (var p in new[] { a, b, c })
                {
                    float u = U(p, um);
                    // 이음매를 건너는 삼각형은 한쪽으로 모은다
                    if (u - um > 0.5f) u -= 1f; else if (um - u > 0.5f) u += 1f;
                    verts.Add(p - offset); norms.Add(n); uvs.Add(new Vector2(u, p.y * invL));
                }
            }
            var m = new Mesh();
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(Enumerable.Range(0, verts.Count).ToArray(), 0);
            m.RecalculateBounds();
            return m;
        }

        /// 둘레 좌표 0~1. 축 위(반지름 0) 점은 fallback(삼각형 가운데 값).
        static float U(Vector3 p, float fallback)
        {
            var r = new Vector2(p.x, p.z);
            return r.sqrMagnitude < 1e-10f ? fallback : Mathf.Atan2(p.z, p.x) / (Mathf.PI * 2f) + 0.5f;
        }
    }
}
