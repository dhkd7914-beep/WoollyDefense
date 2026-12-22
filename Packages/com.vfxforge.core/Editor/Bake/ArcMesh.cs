using UnityEngine;

namespace VfxForge.Editor
{
    /// 칼날 호 메시. XZ 평면, 가운데가 +Z.
    /// UV.x = 호를 따라 0(-X 쪽 끝)→1(+X 쪽 끝), UV.y = 안 0 → 밖 1. 양 끝은 taper만큼 두께가 준다.
    public static class ArcMesh
    {
        public static Mesh Build(float radius, float angleDeg, float thickness, int segments, float taper)
        {
            segments = Mathf.Max(2, segments);
            taper = Mathf.Clamp01(taper);
            int n = segments + 1;
            var v = new Vector3[n * 2];
            var uv = new Vector2[n * 2];
            var nor = new Vector3[n * 2];
            var col = new Color32[n * 2];
            var tri = new int[segments * 6];
            float half = angleDeg * 0.5f * Mathf.Deg2Rad;
            for (int i = 0; i < n; i++)
            {
                float u = (float)i / segments;
                float th = Mathf.Lerp(-half, half, u);
                float e = Mathf.Abs(u * 2f - 1f);
                float ht = thickness * 0.5f * (1f - taper * e * e);
                var dir = new Vector3(Mathf.Sin(th), 0f, Mathf.Cos(th));
                v[i * 2] = dir * (radius - ht);
                v[i * 2 + 1] = dir * (radius + ht);
                uv[i * 2] = new Vector2(u, 0f);
                uv[i * 2 + 1] = new Vector2(u, 1f);
                nor[i * 2] = nor[i * 2 + 1] = Vector3.up;
                col[i * 2] = col[i * 2 + 1] = new Color32(255, 255, 255, 255);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = i * 2, t = i * 6;
                tri[t] = a; tri[t + 1] = a + 1; tri[t + 2] = a + 2;
                tri[t + 3] = a + 2; tri[t + 4] = a + 1; tri[t + 5] = a + 3;
            }
            var m = new Mesh { name = $"Arc_r{radius}_a{angleDeg}_t{thickness}" };
            m.vertices = v; m.uv = uv; m.normals = nor; m.colors32 = col; m.triangles = tri;
            m.RecalculateBounds();
            return m;
        }
    }
}
