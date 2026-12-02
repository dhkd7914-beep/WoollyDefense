using UnityEngine;
using UnityEngine.UI;

namespace WoollyDefense.UI
{
    internal sealed class LoadingScreen
    {
        public readonly CanvasGroup Group;
        readonly RectTransform _column, _fill;
        readonly Text _status;

        public LoadingScreen(RectTransform parent, RectTransform safe, Rect viewport, string title)
        {
            var backdrop = UIK.Box(parent, Pal.Hex("23242d"), name: "Loading");
            backdrop.rectTransform.Fill();
            backdrop.raycastTarget = true;
            Group = UIK.Group(backdrop);
            // 기존 배너와 광고 창은 각자의 자리와 입력 순서를 유지한다.
            backdrop.transform.SetSiblingIndex(safe.GetSiblingIndex() + 1);

            _column = UIK.Node("Camp", backdrop.transform);
            Fit(viewport);
            var artwork = UIK.Node("BannerArt", _column);
            artwork.Fill();
            artwork.gameObject.AddComponent<LoadingIllustration>()
                .SetBanner(Resources.Load<Texture2D>("Sprites/UI/Loading_Banner"));

            var heading = UIK.Label(_column, title, 40f, Pal.Hex("ffe9b8"));
            var titleFont = Resources.Load<Font>("Fonts/NanumSquareRoundEB");
            if (titleFont != null) { heading.font = titleFont; heading.fontStyle = FontStyle.Normal; }
            heading.OneLine().rectTransform.AtAnchor(0.5f, 0.85f, 0f, 0f, 300f, 60f);
            var shadow = heading.gameObject.AddComponent<Shadow>();
            shadow.effectColor = Pal.Hex("674a40");
            shadow.effectDistance = new Vector2(0f, -2.3f);

            var caption = UIK.Node("Caption", _column);
            caption.AtAnchor(0.5f, 0.13f, 0f, 0f, 280f, 60f);
            _status = UIK.BodyLabel(caption, "", 14, Pal.Hex("f3e5cc"));
            _status.OneLine().rectTransform.Fill(0f, 0f, 0f, 30f);
            var rail = UIK.Box(caption, Pal.Hex("594f4d"), 2f, "Progress");
            rail.rectTransform.AtBottom(0f, 15f, 156f, 4f);
            _fill = UIK.Box(rail.transform, Pal.Hex("edbc6f"), 2f, "Fill").rectTransform;
            _fill.Fill();
            SetProgress(0f);
        }

        public void Fit(Rect viewport)
        {
            _column.anchorMin = viewport.min;
            _column.anchorMax = viewport.max;
            _column.offsetMin = _column.offsetMax = Vector2.zero;
        }

        public void SetStep(string text, float fraction)
        {
            _status.text = text;
            SetProgress(fraction);
        }

        public void SetProgress(float fraction) => _fill.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
    }
}
