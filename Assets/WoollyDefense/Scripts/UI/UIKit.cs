using System;
using System.Collections;
using PrimeTween;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>UI 기획서 p.05 색 역할 — 같은 역할에는 항상 같은 색.</summary>
    public static class Pal
    {
        public static Color HeroHealth(float fraction) => fraction <= 0.25f ? Red : HealthLeaf;
        static readonly Color HealthLeaf = Hex("97c547");
        public static readonly Color Outline = Hex("432535");
        public static readonly Color Ink = Hex("482931");
        public static readonly Color InkSoft = Hex("74504a");
        public static readonly Color White = Color.white;

        public static readonly Color Green = Hex("74a438"), GreenDark = Hex("42632d");
        public static readonly Color Red = Hex("e95152"), RedDark = Hex("93323d");
        public static readonly Color Orange = Hex("e88741"), OrangeDark = Hex("985029");
        public static readonly Color Gold = Hex("ffc453"), GoldDark = Hex("ab602c");
        public static readonly Color Blue = Hex("429fcd"), BlueDark = Hex("2f6185");
        public static readonly Color Gray = Hex("a88d83"), GrayDark = Hex("735150");
        public static readonly Color Purple = Hex("ac72cd"), PurpleDark = Hex("6e468b");

        public static readonly Color CardCream = Hex("ffedc9"), CardCreamLine = Hex("b87843");
        public static readonly Color CardSky = Hex("d7f1fa"), CardSkyLine = Hex("6597b6");
        public static readonly Color CardPink = Hex("ffddd0"), CardPinkLine = Hex("cf7965");
        public static readonly Color CardGold = Hex("ffdf99"), CardGoldLine = Hex("bd7e31");
        public static readonly Color CardPlain = Hex("f4e6d5"), CardPlainLine = Hex("b29380");

        public static readonly Color PanelDark = Hex("492b27");
        public static readonly Color PanelDark2 = Hex("754232");
        public static readonly Color Cream = Hex("fff0cf");
        public static readonly Color Dim = new Color(0f, 0f, 0f, 0.74f);

        // 장비 등급 색 (일반 회색 · 고급 초록 · 희귀 파랑 · 영웅 보라 · 전설 주황 · 신화 빨강)
        public static Color Grade(EquipGrade g)
        {
            switch (g)
            {
                case EquipGrade.Common: return Hex("9aa1a8");
                case EquipGrade.Uncommon: return Hex("67946e");
                case EquipGrade.Rare: return Hex("678ab1");
                case EquipGrade.Epic: return Hex("90759d");
                case EquipGrade.Legendary: return Hex("bd9352");
                default: return Hex("b45d63");
            }
        }

        public static Color Chip(string color)
        {
            switch (color)
            {
                case "red": return Hex("b8352d");
                case "blue": return Hex("2f6fbf");
                case "green": return Hex("465949");
                case "gold": return Hex("c48a12");
                default: return Hex("3b3644");
            }
        }

        public static Color Hex(string h)
        {
            ColorUtility.TryParseHtmlString("#" + h, out var c);
            return c;
        }

        public static Color A(this Color c, float a) => new Color(c.r, c.g, c.b, a);
    }

    public class UIButton
    {
        public RectTransform Rt;
        public Image Outer, Band, Face;
        public Text Label, Sub;
        public Image Icon;
        public Button Btn;
        Color _face, _band;
        bool _enabled = true;

        public void SetColors(Color face, Color band)
        {
            _face = face;
            _band = band;
            Apply();
        }

        // 상시 사용하는 로비 단축키에는 탭별로 다른 바탕을 씌운다.
        public void SetBoard(string name)
        {
            _board = InterfaceArt.Board(name);
            Apply();
        }

        Sprite _board;
        bool _painted;
        static readonly Color DisabledTint = Pal.Hex("aaa39f");

        public void SetEnabled(bool on)
        {
            _enabled = on;
            // 팝업이 닫혀 버튼이 이미 지워졌으면 (늦게 온 광고 콜백 등) 아무것도 하지 않는다
            if (Btn == null) return;
            // 꺼지면 숨쉬기를 멈춘다 (돌림판이 도는 중 · 이미 받은 보상)
            if (!on && Breath.isAlive) { Breath.Stop(); if (Rt != null) Rt.localScale = Vector3.one; }
            Btn.interactable = on;
            Apply();
        }

        public bool Enabled => _enabled;

        /// <summary>받을 수 있는 버튼 — 숨 쉬듯 커졌다 작아진다 (SetEnabled(false) 면 멈춤).</summary>
        public Tween Breath;
        public void Breathe(float amount = 0.05f) { if (_enabled) Breath = UIK.Breathe(Rt, amount); }

        void Apply()
        {
            if (Face == null || Band == null) return;
            var art = _board != null ? _board : UIK.ActionArt(_face);
            if (art != null)
            {
                if (!_painted)
                {
                    // 터치 판정과 PressScale은 원래 루트에 둔다. 눌리는 중에는 위치를 다시 잡지 않는다.
                    Outer.color = Color.clear;
                    Band.enabled = false;
                    Face.rectTransform.Fill();
                    _painted = true;
                }
                if (Face.sprite != art) UIK.Paint(Face, art, art.name == "Start" ? 4.8f : 6.8f);
                Face.color = _enabled ? Color.white : DisabledTint;
            }
            else
            {
                if (_painted)
                {
                    Outer.color = Pal.Outline;
                    Band.enabled = true;
                    UIK.Surface(Face);
                    Face.pixelsPerUnitMultiplier = 1f;
                    Face.rectTransform.Fill(2f, 2f, 2f, 4f);
                    _painted = false;
                }
                Face.color = _enabled ? _face : Color.Lerp(_face, Pal.Gray, 0.75f);
                Band.color = _enabled ? _band : Color.Lerp(_band, Pal.GrayDark, 0.75f);
            }
            // 꿀색·크림색 바탕에서는 흰 글자가 묻힌다.
            bool dark = _board == null && (_face == Pal.Gold || _face == Pal.Cream);
            if (Label != null) Ink(Label, dark, _enabled ? 1f : 0.6f);
            if (SubLabel != null) Ink(SubLabel, dark, 1f);
        }

        /// <summary>두 줄 버튼의 아랫줄 (없으면 null).</summary>
        public Text SubLabel;

        static void Ink(Text text, bool dark, float alpha)
        {
            var color = dark ? Pal.Hex("482934") : Color.white;
            color.a = alpha;
            text.color = color;
            var outline = text.GetComponent<Outline>();
            if (outline != null) outline.enabled = !dark;
        }

        public void SetText(string s) { if (Label != null) Label.text = s; }
        public void Show(bool on) { if (Rt != null) Rt.gameObject.SetActive(on); }
    }

    /// <summary>누르면 0.92배로 눌렸다가 살짝 튕기며 돌아옴 (UI 기획서 p.06, PrimeTween).</summary>
    public class PressScale : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        float _depth;
        bool _pressed;
        Sequence _motion;
        public RectTransform Visual;
        RectTransform _movingFace;
        Vector2 _rest;

        public void MoveFace(RectTransform face)
        {
            _movingFace = face;
            _rest = face.anchoredPosition;
        }

        void OnDisable()
        {
            _motion.Stop();
            if (_depth != 0f) ApplyDepth(0f);
            _pressed = false;
        }
        public void OnPointerDown(PointerEventData e)
        {
            var s = GetComponent<Selectable>();
            if (e.button != PointerEventData.InputButton.Left || _pressed || (s != null && !s.IsInteractable())) return;
            _pressed = true;
            _motion.Stop();
            _motion = Sequence.Create(useUnscaledTime: true)
                .Group(Tween.Custom(this, _depth, 1f, Mathf.Max(0.01f, 0.07f * (1f - _depth)), (p, v) => p.ApplyDepth(v), Ease.OutQuad));
            Sound.Play("Click", 0.55f);
            Haptics.Light();
        }
        public void OnPointerUp(PointerEventData e) => Release();
        public void OnPointerExit(PointerEventData e) => Release();

        // 손을 떼면 살짝 부풀었다가 제자리로 (Overshoot). 아주 짧게 톡 친 경우에도 눌림이 보이게 끝까지 눌렀다가 놓는다.
        void Release()
        {
            if (!_pressed) return;
            _pressed = false;
            _motion.Stop();
            var seq = Sequence.Create(useUnscaledTime: true);
            float from = _depth;
            if (from < 0.7f)
            {
                seq.Chain(Tween.Custom(this, from, 1f, 0.05f, (p, v) => p.ApplyDepth(v), Ease.OutQuad));
                from = 1f;
            }
            seq.Chain(Tween.Custom(this, from, 0f, 0.22f, (p, v) => p.ApplyDepth(v), Easing.Overshoot(3f)));
            _motion = seq;
        }

        void ApplyDepth(float value)
        {
            _depth = value;
            if (_movingFace != null)
            {
                _movingFace.anchoredPosition = _rest + Vector2.down * (3f * value);
                return;
            }
            (Visual != null ? (Transform)Visual : transform).localScale = Vector3.one * (1f - 0.075f * value);
        }
    }

    // 데이터가 연속 변경되면 현재 표시값에서 새 목표값으로 이어 간다.
    public sealed class UICounter
    {
        readonly Text _label;
        readonly Func<long, string> _format;
        long _from, _shown, _goal;
        bool _initialized;
        float _elapsed;

        public UICounter(Text label, Func<long, string> format)
        {
            _label = label;
            _format = format;
        }

        long? _incoming;
        int _delivery;

        // 지급 자체는 완료됐다. 첫 아이콘이 도착할 때 표시만 시작한다.
        // 새 거래·소비가 끼어들면 이전 도착 콜백이 잔액을 되돌리지 못한다.
        public Action OnArrival(long value, Action flash)
        {
            int ticket = ++_delivery;
            _incoming = value;
            return () =>
            {
                if (ticket != _delivery || !_label) return;
                _delivery++;
                _incoming = null;
                Set(value);
                flash?.Invoke();
            };
        }

        public void Set(long value)
        {
            if (_incoming == value) return;
            if (_incoming.HasValue) { ++_delivery; _incoming = null; }
            if (!_initialized)
            {
                _initialized = true;
                _shown = _goal = value;
                _label.text = _format(value);
                return;
            }
            if (_goal == value) return;
            // 늘어날 때만 숫자가 톡 커졌다 돌아온다 (쓸 때는 조용히 줄어든다)
            if (value > _goal && _label != null) UIK.Pop(_label.transform, 1.28f, 0.26f);
            _from = _shown;
            _goal = value;
            _elapsed = 0f;
        }

        public void Tick(float dt)
        {
            if (_shown == _goal) return;
            _elapsed += dt;
            float left = 1f - Mathf.Clamp01(_elapsed / 0.36f);
            long next = left <= 0f ? _goal : (long)decimal.Round(_goal + ((decimal)_from - _goal) * (decimal)(left * left));
            if (_shown == next) return;
            _shown = next;
            _label.text = _format(next);
        }
    }

    /// <summary>코드로 uGUI 를 만드는 도우미. 좌표는 360 × 640 dp 기준.</summary>
    public static class UIK
    {
        public static Font Font, FontBold;
        public static MonoBehaviour Runner;

        public static void Init(MonoBehaviour runner)
        {
            Runner = runner;
            // UI 연출은 PrimeTween. 화면 하나에 수십 개가 동시에 돌아서 처음부터 넉넉히 잡고,
            // 꺼진 UI·이미 같은 값인 대상에 거는 일이 흔해 그 경고는 끈다.
            PrimeTweenConfig.SetTweensCapacity(256);
            PrimeTweenConfig.warnTweenOnDisabledTarget = false;
            PrimeTweenConfig.warnEndValueEqualsCurrent = false;
            PrimeTweenConfig.warnZeroDuration = false;
            Font = Resources.Load<Font>("Fonts/NanumSquareRoundB") ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            FontBold = Resources.Load<Font>("Fonts/NanumSquareRoundEB") ?? Font;
        }

        // ------------------------------------------------------------------ 노드 · 배치

        public static RectTransform Node(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>부모 왼쪽 위 기준 (x, y) 에 w × h.</summary>
        public static RectTransform At(this RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>부모 가운데 위 기준 — x 는 가운데에서의 오프셋.</summary>
        public static RectTransform AtTop(this RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>부모 가운데 기준.</summary>
        public static RectTransform AtCenter(this RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>부모 가운데 아래 기준 — y 는 아래에서 위로.</summary>
        public static RectTransform AtBottom(this RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static RectTransform Fill(this RectTransform rt, float l = 0, float t = 0, float r = 0, float b = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(l, b);
            rt.offsetMax = new Vector2(-r, -t);
            return rt;
        }

        /// <summary>위쪽에 붙은 가로 전체 띠.</summary>
        public static RectTransform TopBand(this RectTransform rt, float y, float h, float l = 0, float r = 0)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(l, -y - h);
            rt.offsetMax = new Vector2(-r, -y);
            return rt;
        }

        /// <summary>아래쪽에 붙은 가로 전체 띠.</summary>
        public static RectTransform BottomBand(this RectTransform rt, float y, float h, float l = 0, float r = 0)
        {
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.offsetMin = new Vector2(l, y);
            rt.offsetMax = new Vector2(-r, y + h);
            return rt;
        }

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--)
            {
                var child = t.GetChild(i).gameObject;
                child.SetActive(false);
                UnityEngine.Object.Destroy(child);
            }
        }

        // ------------------------------------------------------------------ 그래픽

        public static Image Box(Transform parent, Color c, float radius = 0f, string name = "Box")
        {
            var rt = Node(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = c;
            if (radius > 0f)
            {
                img.sprite = SpriteLib.Round(Mathf.RoundToInt(radius * 2f));
                img.type = Image.Type.Sliced;
            }
            else img.sprite = SpriteLib.White;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>외곽선 있는 둥근 패널 (외곽 → 안쪽 채움). 반환값은 안쪽 이미지.</summary>
        public static Image Panel(Transform parent, Color fill, Color line, float radius, float lineW = 2.5f, string name = "Panel")
        {
            var outer = Box(parent, line, radius, name);
            var inner = Box(outer.transform, fill, Mathf.Max(1f, radius - lineW), "Fill");
            if (radius >= 6f) Surface(inner, true);
            inner.rectTransform.Fill(lineW, lineW, lineW, lineW);
            if (fill == Pal.Cream && line == Pal.CardCreamLine && lineW >= 3f)
                Frame(inner, "Cream", 5.8f);
            return inner;
        }

        internal static Sprite ActionArt(Color face)
        {
            if (face == Pal.Green) return InterfaceArt.Board("Green");
            if (face == Pal.Red) return InterfaceArt.Board("Red");
            if (face == Pal.Blue) return InterfaceArt.Board("Blue");
            if (face == Pal.Orange) return InterfaceArt.Board("Orange");
            if (face == Pal.Purple) return InterfaceArt.Board("Purple");
            if (face == Pal.Gray) return InterfaceArt.Board("Gray");
            if (face == Pal.Gold) return InterfaceArt.Board("Honey");
            if (face == Pal.Cream) return InterfaceArt.Board("Cream");
            return null;
        }

        internal static void Paint(Image image, Sprite art, float scale)
        {
            image.sprite = art;
            image.color = Color.white;
            image.preserveAspect = false;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = scale;
        }

        // 원래의 루트와 안쪽 여백을 유지해 동적 높이, 마스크, 터치 영역은 바뀌지 않는다.
        internal static void Frame(Image fill, string board, float scale)
        {
            Paint(fill.transform.parent.GetComponent<Image>(), InterfaceArt.Board(board), scale);
            fill.color = Color.clear;
        }

        public static void Surface(Image image, bool paper = false)
        {
            image.sprite = SpriteLib.PanelSurface(paper);
            image.type = Image.Type.Sliced;
        }

        public static Image Icon(Transform parent, string icon, float size = 24f)
        {
            var img = Box(parent, Color.white, 0f, "Icon");
            img.sprite = SpriteLib.Icon(icon);
            img.preserveAspect = true;
            img.rectTransform.sizeDelta = new Vector2(size, size);
            return img;
        }

        public static Image Pic(Transform parent, Sprite s, string name = "Pic")
        {
            var img = Box(parent, Color.white, 0f, name);
            img.sprite = s;
            img.preserveAspect = true;
            return img;
        }

        public static Text Label(Transform parent, string text, float size, Color color, TextAnchor anchor = TextAnchor.MiddleCenter,
                                 bool bold = true, Color? outline = null, float outlineW = 1.2f)
        {
            var rt = Node("Text", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = bold ? FontBold : Font;
            t.fontStyle = FontStyle.Normal;
            t.fontSize = Mathf.Max(6, Mathf.RoundToInt(size));
            t.color = color;
            t.alignment = anchor;
            t.text = text;
            t.supportRichText = true;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.lineSpacing = 1.05f;
            if (outline.HasValue)
            {
                var o = rt.gameObject.AddComponent<Outline>();
                o.effectColor = outline.Value;
                float stroke = Mathf.Min(outlineW, size < 15f ? 0.8f : 1.15f);
                o.effectDistance = new Vector2(stroke, -stroke);
            }
            return t;
        }

        public static Text BodyLabel(Transform parent, string text, float size, Color color,
                                     TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            return Label(parent, text, size, color, anchor, false);
        }

        /// <summary>한 줄 유지 + 자동 축소 (최소 80%, GameRule TextAutoShrinkMin).</summary>
        public static Text OneLine(this Text t)
        {
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;
            t.resizeTextMaxSize = t.fontSize;
            t.resizeTextMinSize = Mathf.Max(6, Mathf.RoundToInt(t.fontSize * 0.8f));
            return t;
        }

        /// <summary>입체 버튼 — 둥근 모서리 · 아래쪽 어두운 띠 · 외곽선 (UI 기획서 p.06).</summary>
        public static UIButton Button(Transform parent, string text, Color face, Color band, float fontSize, Action onClick, float radius = 12f)
        {
            radius = Mathf.Min(radius, 8f);
            var b = new UIButton();
            var outer = Box(parent, Pal.Outline, radius, "Button");
            outer.raycastTarget = true;
            b.Outer = outer;
            b.Rt = outer.rectTransform;
            b.Band = Box(outer.transform, band, radius - 2f, "Band");
            b.Band.rectTransform.Fill(2.5f, 2.5f, 2.5f, 2.5f);
            b.Face = Box(outer.transform, face, radius - 2f, "Face");
            Surface(b.Face);
            b.Face.rectTransform.Fill(2f, 2f, 2f, 4f);
            if (!string.IsNullOrEmpty(text))
            {
                b.Label = Label(outer.transform, text, fontSize, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline, 1.5f);
                b.Label.rectTransform.Fill(4f, 2f, 4f, 6f);
                b.Label.OneLine();
            }
            b.Btn = outer.gameObject.AddComponent<Button>();
            b.Btn.transition = Selectable.Transition.None;
            b.Btn.targetGraphic = outer;
            if (onClick != null) b.Btn.onClick.AddListener(() => { if (b.Btn != null && b.Btn.isActiveAndEnabled && b.Btn.IsInteractable()) onClick(); });
            outer.gameObject.AddComponent<PressScale>();
            b.SetColors(face, band);
            return b;
        }

        /// <summary>투명한 클릭 영역.</summary>
        public static Button Hit(RectTransform rt, Action onClick, bool feedback = true, RectTransform visual = null)
        {
            var img = rt.GetComponent<Image>();
            if (img == null) { img = rt.gameObject.AddComponent<Image>(); img.color = new Color(0, 0, 0, 0); }
            img.raycastTarget = true;
            var b = rt.gameObject.GetComponent<Button>();
            if (b == null) b = rt.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.RemoveAllListeners();
            if (onClick != null) b.onClick.AddListener(() => { if (b != null && b.isActiveAndEnabled && b.IsInteractable()) onClick(); });
            if (feedback && onClick != null)
            {
                var press = rt.GetComponent<PressScale>();
                if (press == null) press = rt.gameObject.AddComponent<PressScale>();
                press.Visual = visual;
            }
            return b;
        }

        /// <summary>세로 스크롤 영역. 반환된 content 에 VerticalLayoutGroup 이 붙어 있다.</summary>
        public static RectTransform VScroll(Transform parent, out ScrollRect sr, float spacing = 6f, RectOffset padding = null)
        {
            var view = Node("Scroll", parent);
            var img = view.gameObject.AddComponent<Image>();
            img.color = new Color(0, 0, 0, 0.003f);
            view.gameObject.AddComponent<RectMask2D>();
            sr = view.gameObject.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 30f;
            var content = Node("Content", view);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.spacing = spacing;
            vl.padding = padding ?? new RectOffset(0, 0, 0, 0);
            vl.childControlHeight = true;
            vl.childControlWidth = true;
            vl.childForceExpandHeight = false;
            vl.childForceExpandWidth = true;
            var fit = content.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.content = content;
            sr.viewport = view;
            return content;
        }

        public static LayoutElement Layout(Component c, float prefH = -1, float prefW = -1, float minH = -1)
        {
            var le = c.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            if (prefH >= 0) le.preferredHeight = prefH;
            if (prefW >= 0) le.preferredWidth = prefW;
            if (minH >= 0) le.minHeight = minH;
            return le;
        }

        public static CanvasGroup Group(Component c)
        {
            var g = c.GetComponent<CanvasGroup>();
            return g != null ? g : c.gameObject.AddComponent<CanvasGroup>();
        }

        /// <summary>화면을 74% 어둡게 덮는 팝업 바탕 (클릭 막기).</summary>
        public static RectTransform Dim(Transform parent, float alpha = 0.74f, Action onClick = null)
        {
            var d = Box(parent, new Color(0, 0, 0, alpha), 0f, "Dim");
            d.raycastTarget = true;
            d.rectTransform.Fill();
            if (onClick != null) Hit(d.rectTransform, onClick, false);
            return d.rectTransform;
        }

        /// <summary>리본 제목 (일반 = 주황 · 대성공/보스 = 금색 · 실패/패배 = 회색).</summary>
        public static RectTransform Ribbon(Transform parent, string text, Color face, Color dark, float w = 250f, float h = 44f)
        {
            var root = Node("Ribbon", parent);
            root.sizeDelta = new Vector2(w, h);
            var body = Panel(root, face, Pal.Outline, 8f, 2.5f, "Body");
            body.transform.parent.GetComponent<RectTransform>().Fill();
            var ribbon = ActionArt(face);
            if (ribbon != null) Frame(body, ribbon.name, 7f);
            for (int side = 0; side < 2; side++)
            {
                var fold = Box(root, dark, 3f, "Fold");
                fold.rectTransform.anchorMin = fold.rectTransform.anchorMax = new Vector2(side, 0.5f);
                fold.rectTransform.sizeDelta = new Vector2(16f, h - 9f);
                fold.rectTransform.anchoredPosition = new Vector2(side == 0 ? -2f : 2f, -4f);
                fold.transform.SetAsFirstSibling();
            }
            var lbl = Label(root, text, 19, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline, 1.6f);
            lbl.rectTransform.Fill(10, 0, 10, 2);
            lbl.OneLine();
            return root;
        }

        // ------------------------------------------------------------------ 애니메이션

        public static Coroutine Run(IEnumerator e) => Runner != null ? Runner.StartCoroutine(e) : null;

        // 레이아웃 그룹이 위치를 관리하지 않는 화면·패널에만 사용한다.
        public static void SlideIn(RectTransform rt, Vector2 offset, float duration)
        {
            if (rt == null) return;
            var group = Group(rt);
            var end = rt.anchoredPosition;
            if (duration <= 0f) { group.alpha = 1f; return; }
            Tween.UIAnchoredPosition(rt, end + offset, end, duration, Ease.OutCubic, useUnscaledTime: true);
            Tween.Alpha(group, 0f, 1f, duration, Ease.OutQuad, useUnscaledTime: true);
        }

        /// <summary>코루틴 안에서 기다릴 수 있는 알파 전환 (PrimeTween).</summary>
        public static IEnumerator Fade(CanvasGroup group, float target, float duration)
        {
            if (group == null) yield break;
            if (duration <= 0f) { group.alpha = target; yield break; }
            yield return Tween.Alpha(group, target, duration, Ease.Linear, useUnscaledTime: true).ToYieldInstruction();
            if (group != null) group.alpha = target;
        }

        public static void RevealActionAfter(RectTransform rt, float seconds)
        {
            var group = Group(rt);
            group.interactable = false;
            group.alpha = 0f;
            Run(RevealAction(group, seconds));
        }

        static IEnumerator RevealAction(CanvasGroup group, float seconds)
        {
            const float fadeTime = 0.14f;
            if (seconds > fadeTime) yield return new WaitForSecondsRealtime(seconds - fadeTime);
            if (group == null) yield break;
            yield return Fade(group, 1f, Mathf.Min(fadeTime, seconds));
            if (group != null) group.interactable = true;
        }

        /// <summary>작게 시작해 살짝 넘쳤다가 제자리로 튕겨 들어온다 (OutBack).</summary>
        public static void Pop(Transform t, float from = 0.6f, float dur = 0.25f, float delay = 0f)
        {
            if (t == null) return;
            t.localScale = Vector3.one * from;
            if (dur <= 0f) { t.localScale = Vector3.one; return; }
            Tween.Scale(t, from, 1f, dur, Ease.OutBack, startDelay: delay, useUnscaledTime: true);
        }

        /// <summary>아래에서 위로 올라오며 페이드 (로그 카드 등장 — 14dp, 0.35초).</summary>
        public static void FadeUp(RectTransform rt, float dist = 14f, float dur = 0.35f, float delay = 0f)
        {
            // 레이아웃 그룹이 위치를 잡는 요소라 위치 대신 알파 + 스케일로 '올라오는' 느낌을 낸다
            if (rt == null) return;
            var cg = Group(rt);
            cg.alpha = 0f;
            float from = 1f - 0.06f * Mathf.Clamp01(dist / 14f);
            rt.localScale = new Vector3(from, from, 1f);
            if (dur <= 0f) { cg.alpha = 1f; rt.localScale = Vector3.one; return; }
            Tween.Alpha(cg, 0f, 1f, dur, Ease.Linear, startDelay: delay, useUnscaledTime: true);
            Tween.Scale(rt, new Vector3(from, from, 1f), Vector3.one, dur, Ease.OutQuad, startDelay: delay, useUnscaledTime: true);
        }

        public static void Shake(RectTransform rt, float amp = 6f, float dur = 0.3f)
        {
            if ((View.GameRoot.I?.Current is InGameScreen) && Meta.Outgame.P?.ReduceBattleEffects == true) return;
            if (rt == null || dur <= 0f) return;
            // 흔들리는 동안 배치가 바뀌어도(전투가 끝나 아래 띠 높이가 바뀌는 등) 새 자리를 되돌리지 않게, 더한 만큼만 빼면서 흔든다.
            // 같은 프레임에 이어지는 배치(전투 끝 → 아래 띠 높이)가 끝난 뒤부터 흔들도록 한 프레임 늦게 시작한다.
            float shift = 0f;
            Tween.Custom(rt, 0f, dur, dur, (r, e) =>
            {
                float next = e >= dur ? 0f : Mathf.Sin(e * 70f) * amp * Mathf.Max(0f, 1f - e / dur);
                r.anchoredPosition += new Vector2(next - shift, 0f);
                shift = next;
            }, Ease.Linear, startDelay: 0.0001f, useUnscaledTime: true);
        }

        public static void Flash(Image img, Color c, float dur = 0.5f)
        {
            if ((View.GameRoot.I?.Current is InGameScreen) && Meta.Outgame.P?.ReduceBattleEffects == true) return;
            if (img == null) return;
            Tween.StopAll(onTarget: img);   // 앞선 번쩍임이 끝나며 새 번쩍임을 꺼 버리지 않게
            img.gameObject.SetActive(true);
            img.color = c;
            if (dur <= 0f) { img.gameObject.SetActive(false); return; }
            Tween.Alpha(img, c.a, 0f, dur, Ease.Linear, useUnscaledTime: true)
                .OnComplete(img, i => i.gameObject.SetActive(false), warnIfTargetDestroyed: false);
        }

        /// <summary>
        /// 아이콘이 from(월드 좌표)에서 튀어나와 활 모양으로 target 까지 날아가 꽂힌다 (재화 획득).
        /// 도착하면 target 이 톡 커지고 arrive 를 부른다. 연출용이라 누를 수 없다.
        /// </summary>
        public static void FlyIcon(Transform layer, string icon, Vector3 from, RectTransform target, float size = 22f, float delay = 0f, Action arrive = null, bool bounce = true)
        {
            if (layer == null || target == null) return;
            var img = Icon(layer, icon, size);
            img.name = "FlyIcon";
            if (delay == 0f) ForgeUi.Play(img.transform, UiCue.Quill, 28f, delay: .19f, x: -5f, y: -4f);
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            // 터진 자리 둘레로 조금 흩어진 뒤 날아간다
            float scale = rt.lossyScale.x > 0f ? rt.lossyScale.x : 1f;
            Vector3 burst = from + (Vector3)(UnityEngine.Random.insideUnitCircle * 26f * scale);
            rt.position = from;
            rt.localScale = Vector3.zero;
            var seq = Sequence.Create(useUnscaledTime: true)
                .Group(Tween.Scale(rt, 0f, 1.15f, 0.16f, Ease.OutBack, startDelay: delay))
                .Group(Tween.Position(rt, from, burst, 0.16f, Ease.OutQuad, startDelay: delay))
                .Chain(Tween.Custom(rt, 0f, 1f, 0.42f, (r, k) =>
                {
                    if (target == null) return;
                    Vector3 to = target.TransformPoint(target.rect.center);
                    Vector3 mid = Vector3.Lerp(burst, to, 0.5f) + Vector3.up * (Vector3.Distance(burst, to) * 0.25f);
                    float u = 1f - k;
                    r.position = u * u * burst + 2f * u * k * mid + k * k * to;
                    r.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.7f, k);
                }, Ease.InQuad));
            seq.OnComplete(rt, r =>
            {
                UnityEngine.Object.Destroy(r.gameObject);
                if (target != null && bounce) Pop(target, 1.14f, 0.2f);
                arrive?.Invoke();
            }, warnIfTargetDestroyed: false);
        }

        /// <summary>
        /// 숨 쉬듯 천천히 커졌다 작아지기를 되풀이한다 (받을 수 있는 보상 버튼 · 알림 점).
        /// 버튼은 눌림(PressScale)이 안쪽 테두리 크기를 바꾸므로 바깥 Rt 에 건다. 오브젝트가 지워지면 저절로 멈춘다.
        /// </summary>
        public static Tween Breathe(Transform t, float amount = 0.05f, float period = 0.85f)
        {
            if (t == null) return default;
            t.localScale = Vector3.one;
            return Tween.Scale(t, 1f, 1f + amount, period, Ease.InOutSine, cycles: -1, cycleMode: CycleMode.Yoyo, useUnscaledTime: true);
        }

        /// <summary>FlyIcon 여러 개를 조금씩 늦게 날린다 (count 는 1~8).</summary>
        public static void FlyIcons(Transform layer, string icon, Vector3 from, RectTransform target, int count, float size = 22f, Action firstArrive = null)
        {
            count = Mathf.Clamp(count, 1, 8);
            for (int i = 0; i < count; i++)
                FlyIcon(layer, icon, from, target, size, i * 0.05f, i == 0 ? firstArrive : null, i == 0);
        }

        public static void After(float seconds, Action a) => Run(AfterCo(seconds, a));

        static IEnumerator AfterCo(float s, Action a)
        {
            yield return new WaitForSecondsRealtime(s);
            a?.Invoke();
        }

        public static string Num(long v) => v.ToString("N0");
    }
}
