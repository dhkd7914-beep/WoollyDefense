using UnityEngine;
using UnityEngine.UI;

namespace WoollyDefense.UI
{
    internal sealed class LoadingIllustration : MaskableGraphic
    {
        Texture2D _banner;
        public override Texture mainTexture => _banner != null ? _banner : Texture2D.whiteTexture;

        public void SetBanner(Texture2D banner)
        {
            _banner = banner;
            raycastTarget = false;
            SetAllDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_banner == null) return;
            var r = GetPixelAdjustedRect();
            if (r.height <= 0f || r.width <= 0f) return;
            // 좁은 폰은 궁수와 늑대를 가까이, 펼친 화면은 뒤의 동료까지 담는다.
            float crop = Mathf.Lerp(0.44f, 0.713f, Mathf.InverseLerp(0.56f, 0.86f, r.width / r.height));
            float left = 1f - crop;
            float width = Mathf.Min(r.width, r.height * 1.02f);
            float h = width * _banner.height / (crop * _banner.width);
            float bottom = r.yMin + r.height * 0.50f - h * 0.5f;
            var scene = new Rect(r.center.x - width * 0.5f, bottom, width, h);
            // 수관과 발밑의 잎도 같은 배너에서 가져온다. 가운데 그림의 가로세로비는 그대로 유지한다.
            var canopy = new Rect(r.xMin, r.yMax - r.height * 0.23f, r.width, r.height * 0.23f);
            Strip(mesh, canopy, 0f, 1f, 0f, 0.28f, 0.69f, 1f, 0, 110);
            var leaves = new Rect(r.xMin, r.yMin, r.width, r.height * 0.21f);
            Strip(mesh, leaves, 0f, 1f, 0f, 0.21f, 0f, 0.27f, 110, 0);
            Strip(mesh, scene, 0f, 0.16f, left, 1f, 0f, 0.16f, 0, 255);
            Strip(mesh, scene, 0.16f, 0.84f, left, 1f, 0.16f, 0.84f, 255, 255);
            Strip(mesh, scene, 0.84f, 1f, left, 1f, 0.84f, 1f, 255, 0);
        }

        static void Strip(VertexHelper mesh, Rect rect, float from, float to, float u0, float u1,
            float v0, float v1, byte bottomAlpha, byte topAlpha)
        {
            int i = mesh.currentVertCount;
            float y0 = rect.yMin + rect.height * from, y1 = rect.yMin + rect.height * to;
            var low = new Color32(255, 255, 255, bottomAlpha);
            var high = new Color32(255, 255, 255, topAlpha);
            mesh.AddVert(new Vector3(rect.xMin, y0), low, new Vector2(u0, v0));
            mesh.AddVert(new Vector3(rect.xMin, y1), high, new Vector2(u0, v1));
            mesh.AddVert(new Vector3(rect.xMax, y1), high, new Vector2(u1, v1));
            mesh.AddVert(new Vector3(rect.xMax, y0), low, new Vector2(u1, v0));
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
