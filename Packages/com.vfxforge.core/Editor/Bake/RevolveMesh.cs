using UnityEngine;

namespace VfxForge.Editor
{
    /// 회전체 메시(shape 겹). u는 둘레(0 → 1, 이음매 꼭짓점을 겹쳐 둔다), v는 옆선(밑·안 0 → 위·바깥 1).
    /// 밑은 원점, 위는 +Y(구는 가운데가 원점). 원판은 땅에 눕는다(+Y를 본다).
    public static class RevolveMesh
    {
        public static readonly string[] Shapes = { "cylinder", "cone", "dome", "disc", "sphere", "quad" };

        /// radius·height·topRadius는 m(겹 size가 입자 크기로 다시 곱한다). topRadius는 cone 위 반지름 비(0~), inner는 disc 안 반지름 비(0~1).
        public static Mesh Build(string shape, float radius, float height, float topRadius, float inner, int segments, int rings)
        {
            segments = Mathf.Max(3, segments);
            rings = Mathf.Max(1, rings);
            if (shape == "quad") return BuildQuad(radius, segments, rings);
            int cols = segments + 1, rows = rings + 1;
            var pos = new Vector3[cols * rows];
            var nrm = new Vector3[cols * rows];
            var uv = new Vector2[cols * rows];
            for (int j = 0; j < rows; j++)
            {
                float v = (float)j / rings;
                Side(shape, v, radius, height, topRadius, inner, out float r, out float y, out float nr, out float ny);
                for (int i = 0; i < cols; i++)
                {
                    float u = (float)i / segments;
                    float a = u * Mathf.PI * 2f;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    int k = j * cols + i;
                    pos[k] = new Vector3(c * r, y, s * r);
                    nrm[k] = new Vector3(c * nr, ny, s * nr).normalized;
                    uv[k] = new Vector2(u, v);
                }
            }
            var tri = new int[segments * rings * 6];
            int t = 0;
            for (int j = 0; j < rings; j++)
                for (int i = 0; i < segments; i++)
                {
                    int a = j * cols + i, b = a + 1, c = a + cols, d = c + 1;
                    tri[t++] = a; tri[t++] = c; tri[t++] = b;
                    tri[t++] = b; tri[t++] = c; tri[t++] = d;
                }
            var m = new Mesh { name = shape };
            m.vertices = pos;
            m.normals = nrm;
            m.uv = uv;
            m.triangles = tri;
            m.RecalculateBounds();
            return m;
        }

        /// 직교 UV 평면 판(XZ, [-radius,+radius] x [-radius,+radius], +Y 법선). 극좌표 왜곡 없이 마법진·참격 텍스처를 3D 각도로 세울 때 쓴다.
        static Mesh BuildQuad(float radius, int segments, int rings)
        {
            int cols = segments + 1, rows = rings + 1;
            var pos = new Vector3[cols * rows];
            var nrm = new Vector3[cols * rows];
            var uv = new Vector2[cols * rows];
            for (int j = 0; j < rows; j++)
            {
                float v = (float)j / rings;
                float z = Mathf.Lerp(-radius, radius, v);
                for (int i = 0; i < cols; i++)
                {
                    float u = (float)i / segments;
                    int k = j * cols + i;
                    pos[k] = new Vector3(Mathf.Lerp(-radius, radius, u), 0f, z);
                    nrm[k] = Vector3.up;
                    uv[k] = new Vector2(u, v);
                }
            }
            var tri = new int[segments * rings * 6];
            int t = 0;
            for (int j = 0; j < rings; j++)
                for (int i = 0; i < segments; i++)
                {
                    int a = j * cols + i, b = a + 1, c = a + cols, d = c + 1;
                    tri[t++] = a; tri[t++] = c; tri[t++] = b;
                    tri[t++] = b; tri[t++] = c; tri[t++] = d;
                }
            var m = new Mesh { name = "quad" };
            m.vertices = pos;
            m.normals = nrm;
            m.uv = uv;
            m.triangles = tri;
            m.RecalculateBounds();
            return m;
        }

        /// v(0~1)에서 반지름 r, 높이 y, 바깥 법선(반지름 방향 nr, 위 ny).
        static void Side(string shape, float v, float radius, float height, float topRadius, float inner,
            out float r, out float y, out float nr, out float ny)
        {
            switch (shape)
            {
                case "cylinder":
                    r = radius; y = v * height; nr = 1f; ny = 0f; return;
                case "cone":
                {
                    float top = radius * topRadius;
                    r = Mathf.Lerp(radius, top, v); y = v * height;
                    // 옆선 (top - radius, height)에 수직인 바깥 방향
                    nr = height; ny = radius - top; return;
                }
                case "dome":
                {
                    float a = v * Mathf.PI * 0.5f;
                    r = radius * Mathf.Cos(a); y = radius * Mathf.Sin(a); nr = Mathf.Cos(a); ny = Mathf.Sin(a); return;
                }
                case "sphere":
                {
                    float a = (v - 0.5f) * Mathf.PI;
                    r = radius * Mathf.Cos(a); y = radius * Mathf.Sin(a); nr = Mathf.Cos(a); ny = Mathf.Sin(a); return;
                }
                case "disc":
                    r = Mathf.Lerp(radius * Mathf.Clamp01(inner), radius, v); y = 0f; nr = 0f; ny = 1f; return;
                default:
                    throw new RecipeError("params.shape", $"'{shape}'은 모르는 모양({string.Join(", ", Shapes)})");
            }
        }
    }
}
