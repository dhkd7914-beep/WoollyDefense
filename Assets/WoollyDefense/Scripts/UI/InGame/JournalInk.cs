using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    // 원문과 레이아웃은 완성된 상태로 유지한다. 색 태그나 줄바꿈을 자르지 않고 실제 글자 메시만 드러낸다.
    [DisallowMultipleComponent]
    public sealed class JournalInk : BaseMeshEffect
    {
        int glyphs, shown;
        float progress;
        Vector2 nib;
        Vector2[] ends;
        RectTransform pen;
        bool lightText;
        public bool Finished => progress >= 1f;

        public static JournalInk Begin(Text text, bool onDark)
        {
            if (!text || !ForgeUi.Enabled) return null;
            var ink = text.GetComponent<JournalInk>();
            if (!ink) ink = text.gameObject.AddComponent<JournalInk>();
            ink.progress = 0f;
            ink.glyphs = ink.shown = 0;
            ink.lightText = onDark;
            if (!ink.pen)
            {
                var tip = UIK.Box(text.transform, onDark ? Pal.Hex("ffe67b") : Pal.Hex("c5791c"), 1.2f, "Nib");
                tip.raycastTarget = false;
                ink.pen = tip.rectTransform.AtCenter(0f, 0f, 2.1f, 12f);
                ink.pen.anchorMin = ink.pen.anchorMax = text.rectTransform.pivot;
                var glow = UIK.Pic(ink.pen, SpriteLib.Fx("Glow"));
                glow.raycastTarget = false;
                glow.color = new Color(1f, .73f, .19f, .68f);
                glow.rectTransform.AtCenter(0, 0, 19f, 19f);
            }
            ink.pen.gameObject.SetActive(false);
            text.SetVerticesDirty();
            return ink;
        }

        public void Write(float t)
        {
            if (Finished) return;
            progress = Mathf.Clamp01(t);
            int next = Mathf.CeilToInt(glyphs * progress);
            if (next > shown && !Finished && gameObject.activeInHierarchy)
                Sound.Play("JournalTap", lightText ? .33f : .38f, .055f, .038f);
            shown = next;
            if (pen)
            {
                pen.gameObject.SetActive(!Finished && shown > 0);
                if (shown > 0 && ends != null && shown <= ends.Length)
                    pen.anchoredPosition = nib = ends[shown - 1];
            }
            graphic.SetVerticesDirty();
        }

        public void Finish(bool glint)
        {
            if (Finished) return;
            if (glint && shown > 0)
                ForgeUi.Play(transform, UiCue.Quill, 29f, x: nib.x, y: nib.y, anchor: ((RectTransform)transform).pivot);
            Write(1f);
            if (pen) Destroy(pen.gameObject);
            Destroy(this);
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || Finished) return;
            glyphs = vh.currentVertCount / 4;
            int count = Mathf.CeilToInt(glyphs * progress);
            var v = new UIVertex();
            if (ends == null || ends.Length != glyphs) ends = new Vector2[glyphs];
            for (int j = 0; j < glyphs; j++)
            {
                float x = float.NegativeInfinity, minX = float.PositiveInfinity, y = 0f;
                float pulse = Mathf.Clamp01(1f - (glyphs * progress - j) / 3f);
                for (int k = 0; k < 4; k++)
                {
                    int i = j * 4 + k;
                    vh.PopulateUIVertex(ref v, i);
                    minX = Mathf.Min(minX, v.position.x);
                    x = Mathf.Max(x, v.position.x);
                    y += v.position.y;
                    if (j >= count) v.color.a = 0;
                    else if (j >= count - 3)
                    {
                        v.position.y += 2.2f * pulse;
                        var pigment = lightText ? new Color(1f,.84f,.33f) : new Color(.75f,.32f,.04f);
                        pigment.a = v.color.a / 255f;
                        v.color = Color.Lerp(v.color, pigment, pulse * .74f);
                    }
                    vh.SetUIVertex(v, i);
                }
                ends[j] = x > minX || j == 0 ? new Vector2(x + 2.3f, y * .25f) : ends[j - 1];
            }
        }
    }
}
