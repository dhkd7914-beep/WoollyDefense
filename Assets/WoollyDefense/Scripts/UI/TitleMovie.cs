using UnityEngine;
using UnityEngine.UI;

namespace WoollyDefense.UI
{
    // 긴 폰에서는 잎사귀가 있는 위아래만 이어 그린다. 태블릿은 구도를 유지하도록
    // 위아래를 조금씩 자르고, 4:3보다 넓은 화면의 양옆은 짙은 배경으로 남긴다.
    internal sealed class TitleMovie : RawImage
    {
        internal static float Wide(float ratio) => Mathf.InverseLerp(9f / 16f, .75f, ratio);

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 0 || r.height <= 0) return;
            float w = Mathf.Min(r.width, r.height * .75f);
            float h = w * 16f / 9f;
            float left = r.center.x - w / 2;
            Color32 lit = Color.white;
            Color32 dim = new Color32(44, 44, 60, 255);
            if (h < r.height)
            {
                float pad = (r.height - h) / 2;
                float v = Mathf.Min(.14f, pad / h);
                Band(mesh, left, w, r.yMin, r.yMin + pad, v, 0f, dim, lit);
                Band(mesh, left, w, r.yMin + pad, r.yMax - pad, 0f, 1f, lit, lit);
                Band(mesh, left, w, r.yMax - pad, r.yMax, 1f, 1f - v, lit, dim);
                return;
            }

            // 위아래에 하늘과 풀밭이 걸쳐도 제목과 안내 문구가 선명하게 읽히도록 한다.
            float crop = .5f * (1f - r.height / h);
            Color32 edge = Color32.Lerp(lit, dim, Wide(w / r.height));
            float low = r.yMin + r.height * .2f;
            float high = r.yMax - r.height * .26f;
            float v0 = crop + (low - r.yMin) / h;
            float v1 = crop + (high - r.yMin) / h;
            Band(mesh, left, w, r.yMin, low, crop, v0, edge, lit);
            Band(mesh, left, w, low, high, v0, v1, lit, lit);
            Band(mesh, left, w, high, r.yMax, v1, 1f - crop, lit, edge);
        }

        static void Band(VertexHelper mesh, float x, float w, float y0, float y1, float v0, float v1,
            Color32 bottom, Color32 top)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x, y0), bottom, new Vector2(0, v0));
            mesh.AddVert(new Vector3(x, y1), top, new Vector2(0, v1));
            mesh.AddVert(new Vector3(x + w, y1), top, new Vector2(1, v1));
            mesh.AddVert(new Vector3(x + w, y0), bottom, new Vector2(1, v0));
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
