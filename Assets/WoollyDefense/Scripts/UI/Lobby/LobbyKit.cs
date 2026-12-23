using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>로비(아웃게임) 공용 도우미 — 색 · 글자 · 아이콘 · 등급 틀 · 막대 · 빨간 점 · 비용 줄.</summary>
    public static class LobbyKit
    {
        public static readonly Color Brown = Pal.Hex("482934");
        public static readonly Color BrownSoft = Pal.Hex("765044");
        public static readonly Color TopBarColor = Pal.Hex("784330");
        public static readonly Color PillColor = Pal.Hex("492823");
        public static readonly Color TabBarColor = Pal.Hex("975339");
        public static readonly Color TabFace = Pal.Hex("98603c");
        public static readonly Color TabLine = Pal.Outline;
        public static readonly Color GoldText = Pal.Hex("ffdc7b");
        public static readonly Color GreenText = Pal.Hex("398024");
        public static readonly Color GreenLight = Pal.Hex("b8e36d");
        public static readonly Color RedText = Pal.Hex("c33932");
        public static readonly Color RedLight = Pal.Hex("ffaaa0");
        public static readonly Color SkyText = Pal.Hex("c6f3ff");
        public static readonly Color Lavender = Pal.Hex("ffefd0");
        public static readonly Color DarkBtn = Pal.Hex("795245");
        public static readonly Color DarkBtnBand = Pal.Hex("2c221d");
        public static readonly Color GradePurple = Pal.Hex("8a4fc8");

        // ------------------------------------------------------------------ 문자열

        public static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        public static string C(string s, Color c) => "<color=#" + Hex(c) + ">" + s + "</color>";
        public static string Num(long v) => v.ToString("N0");

        /// <summary>상단 재화 표기 — 10만 이상은 K, 100만 이상은 M.</summary>
        public static string Short(long v)
        {
            if (v >= 1_000_000) return (v / 1_000_000.0).ToString("0.##") + "M";
            if (v >= 100_000) return (v / 1000.0).ToString("0.#") + "K";
            return v.ToString("N0");
        }

        public static string Pct(float frac) => "+" + (frac * 100f).ToString("0.#") + "%";

        /// <summary>"[영웅] 3번째 공격마다 …" 처럼 앞에 붙은 등급 태그를 뗀다.</summary>
        public static string StripTag(string s)
        {
            s = CleanDesc(s);
            if (s.StartsWith("["))
            {
                int i = s.IndexOf(']');
                if (i > 0 && i + 1 < s.Length) return s.Substring(i + 1).TrimStart();
            }
            return s;
        }

        /// <summary>설명 문구에 섞인 기획 메모 "(GameRule …)" · "(결정 4)" 를 화면에서는 뺀다.</summary>
        public static string CleanDesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\([^()]*(GameRule|결정\s*\d)[^()]*\)", "");
            return s.Trim();
        }

        public static string SlotKo(EquipSlot s)
        {
            switch (s)
            {
                case EquipSlot.Weapon: return "무기";
                case EquipSlot.Armor: return "방어구";
                case EquipSlot.Ring: return "반지";
                default: return "목걸이";
            }
        }

        public static bool TryGradeFromKo(string ko, out EquipGrade g)
        {
            foreach (EquipGrade x in Enum.GetValues(typeof(EquipGrade)))
                if (GradeUtil.Ko(x) == ko) { g = x; return true; }
            g = EquipGrade.Common;
            return false;
        }

        /// <summary>크림 패널 위에서도 읽히도록 등급 색을 조금 어둡게.</summary>
        public static Color GradeInk(EquipGrade g) => Color.Lerp(Pal.Grade(g), Color.black, 0.18f);

        // ------------------------------------------------------------------ 노드

        public static RectTransform RT(Component c) => (RectTransform)c.transform;
        public static RectTransform Outer(Image panelFill) => (RectTransform)panelFill.transform.parent;

        /// <summary>가운데 정렬된 세로 기둥 (태블릿처럼 넓은 화면에서도 360dp 폭 유지).</summary>
        public static RectTransform Column(Transform parent, float w = 360f)
        {
            var rt = UIK.Node("Col", parent);
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, 0f);
            rt.anchoredPosition = Vector2.zero;
            return rt;
        }

        /// <summary>임의 앵커 (ax, ay) 기준, 가운데 피벗.</summary>
        public static RectTransform AtAnchor(this RectTransform rt, float ax, float ay, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>부모 오른쪽 위 기준 — 오른쪽 끝에서 right 만큼 안쪽, 위에서 y (세로 가운데).</summary>
        public static RectTransform AtRight(this RectTransform rt, float right, float yCenter, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = new Vector2(-right, -yCenter);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>세로 스크롤 content 안에 고정 높이 줄 하나.</summary>
        public static RectTransform Row(Transform content, float h, string name = "Row")
        {
            var rt = UIK.Node(name, content);
            UIK.Layout(rt, h);
            return rt;
        }

        public static void Kill(Component c)
        {
            if (c == null) return;
            c.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(c.gameObject);
        }

        public static void ClearChildren(Transform t)
        {
            if (t == null) return;
            for (int i = t.childCount - 1; i >= 0; i--) Kill(t.GetChild(i));
        }

        public static GridLayoutGroup Grid(Transform parent, int cols, Vector2 cell, Vector2 spacing, TextAnchor align = TextAnchor.UpperCenter)
        {
            var rt = UIK.Node("Grid", parent);
            var g = rt.gameObject.AddComponent<GridLayoutGroup>();
            g.cellSize = cell;
            g.spacing = spacing;
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = Mathf.Max(1, cols);
            g.childAlignment = align;
            return g;
        }

        // ------------------------------------------------------------------ 글자

        public static Text Txt(Transform parent, string s, float size, Color color, TextAnchor a = TextAnchor.MiddleCenter, bool outline = false)
        {
            Color? o = null;
            if (outline) o = Pal.Outline;
            return UIK.Label(parent, s, size, color, a, true, o, size >= 16f ? 1.6f : 1.2f);
        }

        // ------------------------------------------------------------------ 아이콘

        public static string EquipIconName(EquipRow r)
        {
            switch (r.FamilyKey)
            {
                case "F_W01": return "Sword";
                case "F_W02": return "Hammer";
                case "F_W03": return "Hammer";
                case "F_A01": return "Shield";
                case "F_A02": return "Shield";
                case "F_A03": return "Shield";
                case "F_R01": return "Clover";
                case "F_R02": return "Star";
                case "F_N01": return "Bolt";
                case "F_N02": return "Star";
            }
            switch (r.EquipSlot)
            {
                case "Weapon": return "Sword";
                case "Armor": return "Shield";
                case "Ring": return "Clover";
                default: return "Star";
            }
        }

        public static string SlotIconName(EquipSlot s)
        {
            switch (s)
            {
                case EquipSlot.Weapon: return "Sword";
                case EquipSlot.Armor: return "Shield";
                case EquipSlot.Ring: return "Clover";
                default: return "Star";
            }
        }

        public static bool IsPortraitKey(string key) =>
            !string.IsNullOrEmpty(key) && (key.StartsWith("HeroShard_") || key.StartsWith("MinionCard_"));

        public static string PortraitUnit(string key)
        {
            if (key.StartsWith("HeroShard_")) return key.Substring("HeroShard_".Length);
            if (key.StartsWith("MinionCard_")) return key.Substring("MinionCard_".Length);
            return key;
        }

        /// <summary>재화 · 재료 · 장비 키 → 아이콘 스프라이트.</summary>
        public static Sprite ItemSprite(string key)
        {
            if (string.IsNullOrEmpty(key)) return SpriteLib.Icon("Star");
            switch (key)
            {
                case "Gold": return SpriteLib.Icon("Coin");
                case "Gem": return SpriteLib.Icon("Gem");
                case "Stamina": return SpriteLib.Icon("Bolt");
                case "HeroScroll": return SpriteLib.Icon("Scroll");
                case "RunCoin": return SpriteLib.Icon("Coin");
            }
            if (key.StartsWith("EquipScroll")) return SpriteLib.Icon("Scroll");
            if (key.StartsWith("ChestKey")) return SpriteLib.Icon("Key");
            if (IsPortraitKey(key))
            {
                var s = SpriteLib.Portrait(PortraitUnit(key));
                if (s != null) return s;
            }
            if (DB.Equips != null && DB.Equips.TryGetValue(key, out var er)) return SpriteLib.Icon(EquipIconName(er));
            return SpriteLib.Icon("Star");
        }

        public static string ItemName(string key)
        {
            if (DB.Equips != null && DB.Equips.TryGetValue(key, out var er)) return DB.Text(er.NameKey);
            return DB.ItemName(key);
        }

        // ------------------------------------------------------------------ 위젯

        public static void Shortcut(UIButton button, string board, string icon, string text)
        {
            button.SetBoard(board);
            UIK.Icon(button.Rt, icon, 31f).rectTransform.AtCenter(0f, 9f, 34f, 30f);
            Txt(button.Rt, text, 11, Pal.Ink).OneLine().rectTransform.BottomBand(6f, 15f);
        }

        // 고정 크기의 가장자리만 남겨 세로가 긴 화면에서도 띠의 두께를 유지한다.
        public static void Rail(RectTransform parent, bool top)
        {
            var bg = UIK.Box(parent, top ? TopBarColor : TabBarColor, 0f, "Bg");
            bg.rectTransform.Fill();
            bg.raycastTarget = true;
            void Trim(float edge, float height, string color)
            {
                var strip = UIK.Box(bg.transform, Pal.Hex(color), 0f, "Trim").rectTransform;
                if (top) strip.BottomBand(edge, height);
                else strip.TopBand(edge, height);
            }
            Trim(0f, 2f, "492422");
            Trim(2f, 2f, "f5b960");
            Trim(4f, 1f, "9c552a");
        }

        /// <summary>빨간 점 (오른쪽 위 모서리 기준).</summary>
        public static RectTransform Dot(Transform parent, float x = -3f, float y = -3f)
        {
            var o = UIK.Box(parent, Pal.Hex("fff6d7"), 7f, "Dot");
            var rt = o.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(13f, 13f);
            var i = UIK.Box(o.transform, Pal.Red, 5f, "In");
            i.rectTransform.Fill(1.5f, 1.5f, 1.5f, 1.5f);
            UIK.Box(i.transform, Color.white.A(0.83f), 1.5f, "Shine").rectTransform.At(2f, 1.5f, 3f, 2.5f);
            UIK.Breathe(rt, 0.2f, 0.55f);
            return rt;
        }

        /// <summary>둥근 진행 막대. 반환값은 바깥 틀 (호출 쪽에서 위치 지정).</summary>
        public static RectTransform Bar(Transform parent, float frac, Color fill, Color back, float h)
        {
            var outer = UIK.Box(parent, Pal.Outline, Mathf.Round(h * 0.5f + 1.5f), "Bar");
            var bk = UIK.Box(outer.transform, back, Mathf.Round(h * 0.5f), "Back");
            bk.rectTransform.Fill(1.5f, 1.5f, 1.5f, 1.5f);
            frac = Mathf.Clamp01(frac);
            if (frac > 0.001f)
            {
                var f = UIK.Box(bk.transform, fill, Mathf.Round(h * 0.5f), "Fill");
                var rt = f.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(frac, 1f);
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                var sh = UIK.Box(f.transform, new Color(1f, 1f, 1f, 0.25f), 0f, "Shine");
                sh.rectTransform.TopBand(1f, Mathf.Max(1f, h * 0.22f), 3f, 3f);
            }
            return outer.rectTransform;
        }

        /// <summary>등급색 장비 틀 (외곽선 · 아래쪽 어두운 띠 · 윗면 하이라이트). 반환값은 바깥 틀.</summary>
        public static RectTransform GradeFrame(Transform parent, Color face, float radius = 9f)
        {
            var outer = UIK.Box(parent, Pal.Outline, radius, "Frame");
            var band = UIK.Box(outer.transform, Color.Lerp(face, Color.black, 0.32f), Mathf.Max(2f, radius - 2f), "Band");
            band.rectTransform.Fill(2.5f, 2.5f, 2.5f, 2.5f);
            var f = UIK.Box(outer.transform, face, Mathf.Max(2f, radius - 2f), "Face");
            UIK.Surface(f);
            f.rectTransform.Fill(2.5f, 2.5f, 2.5f, 5.5f);
            return outer.rectTransform;
        }

        public static RectTransform LamPortrait(Transform parent, string unitKey, out Image portrait, Color? frameColor = null)
        {
            Color grade = frameColor ?? Pal.Grade(GradeUtil.Parse(DB.LamGrade(unitKey)));
            var frame = UIK.Box(parent, grade, 7f, "GradeFrame").rectTransform;
            var inset = UIK.Box(frame, Color.Lerp(grade, Pal.Cream, 0.83f), 4f, "PortraitInset");
            inset.rectTransform.Fill(3.5f, 3.5f, 3.5f, 3.5f);
            portrait = UIK.Pic(inset.transform, SpriteLib.Portrait(unitKey), "Portrait");
            portrait.rectTransform.Fill(1f, 1f, 1f, 1f);
            return frame;
        }

        /// <summary>얼굴이 보이게 잘라 낸 유닛 초상 (둥근 사각 테두리).</summary>
        public static RectTransform Avatar(Transform parent, string unitKey, float size, Color bg, Color border, out Image pic)
        {
            float r = Mathf.Round(size * 0.2f);
            var outer = UIK.Box(parent, border, r, "Avatar");
            var rt = outer.rectTransform;
            rt.sizeDelta = new Vector2(size, size);
            var inner = UIK.Box(outer.transform, bg, Mathf.Max(2f, r - 2f), "In");
            inner.rectTransform.Fill(2.5f, 2.5f, 2.5f, 2.5f);
            inner.gameObject.AddComponent<RectMask2D>();
            pic = UIK.Pic(inner.transform, SpriteLib.Portrait(unitKey), "Face");
            float s = size * 1.55f;
            float headY = DB.Units.TryGetValue(unitKey, out var unit) && unit.UnitType == "Hero" ? 0.40f : 0.52f;
            pic.rectTransform.AtCenter(0f, -(0.5f - headY) * s, s, s);
            return rt;
        }

        public static RectTransform Avatar(Transform parent, string unitKey, float size, Color bg, Color border) =>
            Avatar(parent, unitKey, size, bg, border, out _);

        /// <summary>동그란 초상 (Mask 로 원형 자르기).</summary>
        public static RectTransform CircleAvatar(Transform parent, string unitKey, float size, Color bg, out Image pic)
        {
            var outer = UIK.Box(parent, Pal.Outline, Mathf.Round(size * 0.5f), "CircleAvatar");
            var rt = outer.rectTransform;
            rt.sizeDelta = new Vector2(size, size);
            var inner = UIK.Box(outer.transform, bg, Mathf.Round(size * 0.5f - 3f), "In");
            inner.rectTransform.Fill(3f, 3f, 3f, 3f);
            inner.gameObject.AddComponent<Mask>();
            pic = UIK.Pic(inner.transform, SpriteLib.Portrait(unitKey), "Face");
            float s = size * 1.25f;
            float headY = DB.Units.TryGetValue(unitKey, out var unit) && unit.UnitType == "Hero" ? 0.45f : 0.55f;
            pic.rectTransform.AtCenter(0f, -(0.5f - headY) * s, s, s);
            return rt;
        }

        /// <summary>장비 칸 (등급 틀 + 아이콘 + Lv). 키 · 레벨만으로 그린다.</summary>
        public static RectTransform EquipTileRaw(Transform parent, EquipRow r, int level, float size, bool equipped, Action onClick)
        {
            var g = GradeUtil.Parse(r.GradeType);
            var fr = GradeFrame(parent, Pal.Grade(g), Mathf.Round(size * 0.17f));
            fr.sizeDelta = new Vector2(size, size);
            float isz = size * 0.6f;
            var ic = UIK.Icon(fr, EquipIconName(r), isz);
            ic.rectTransform.AtCenter(0f, 2f, isz, isz);
            if (level > 0)
            {
                var lv = Txt(fr, "Lv." + level, Mathf.Max(8f, Mathf.Round(size * 0.17f)), Color.white, TextAnchor.LowerRight, true);
                lv.rectTransform.Fill(3f, 3f, 5f, 6f);
            }
            if (equipped)
            {
                var eb = UIK.Box(fr, Pal.Hex("2b2733"), 5f, "E");
                eb.rectTransform.At(3f, 3f, 16f, 15f);
                var et = Txt(eb.transform, "E", 10, GoldText);
                et.rectTransform.Fill();
            }
            if (onClick != null)
            {
                UIK.Hit(fr, onClick);
            }
            return fr;
        }

        public static RectTransform EquipTile(Transform parent, EquipSave e, float size, Action onClick, bool showEquipped = true) =>
            EquipTileRaw(parent, Outgame.Row(e), e.Level, size, showEquipped && Outgame.IsEquipped(e), onClick);

        /// <summary>작은 알약 배지 (예: 2/3, NEW).</summary>
        public static RectTransform Badge(Transform parent, string text, Color face, float w, float h = 16f)
        {
            var o = UIK.Box(parent, Pal.Outline, Mathf.Round(h * 0.5f), "Badge");
            var rt = o.rectTransform;
            rt.sizeDelta = new Vector2(w, h);
            var f = UIK.Box(o.transform, face, Mathf.Round(h * 0.5f - 1.5f), "Face");
            f.rectTransform.Fill(1.5f, 1.5f, 1.5f, 1.5f);
            var t = Txt(o.transform, text, Mathf.Round(h * 0.6f), Color.white, TextAnchor.MiddleCenter, true);
            t.rectTransform.Fill(2f, 0f, 2f, 1f);
            t.OneLine();
            return rt;
        }

        // ------------------------------------------------------------------ 아이콘 + 글자 줄

        /// <summary>가로로 아이콘 · 글자를 이어 붙이는 줄 (폭은 내용에 맞춤).</summary>
        public static RectTransform HRow(Transform parent, float spacing = 3f)
        {
            var rt = UIK.Node("Row", parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.childAlignment = TextAnchor.MiddleCenter;
            h.spacing = spacing;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            var f = rt.gameObject.AddComponent<ContentSizeFitter>();
            f.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            return rt;
        }

        public static Image RowIcon(Transform row, Sprite s, float size)
        {
            var img = UIK.Pic(row, s, "Icon");
            UIK.Layout(img, size, size);
            return img;
        }

        public static Text RowText(Transform row, string s, float size, Color c, bool outline = false)
        {
            var t = Txt(row, s, size, c, TextAnchor.MiddleLeft, outline);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            return t;
        }

        public static void RowGap(Transform row, float w)
        {
            var g = UIK.Node("Gap", row);
            UIK.Layout(g, 1f, w);
        }

        /// <summary>비용 줄 — 모자라는 항목은 lack 색. showOwned 면 재료는 "보유/필요".</summary>
        public static RectTransform CostRow(Transform parent, IList<(string key, long n)> cost, float size, Color ok, Color lack, bool outline, bool showOwned = false, Action<string, long> onMissing = null)
        {
            var row = HRow(parent, 2f);
            for (int i = 0; i < cost.Count; i++)
            {
                var c = cost[i];
                if (i > 0) RowGap(row, 5f);
                var icon = RowIcon(row, ItemSprite(c.key), Mathf.Round(size * 1.4f));
                long have = Outgame.Count(c.key);
                if (have < c.n && onMissing != null) UIK.Hit(icon.rectTransform, () => onMissing(c.key, c.n - have));
                bool enough = have >= c.n;
                bool fund = c.key == "Gold" || c.key == "Gem";
                string s = showOwned && !fund ? Short(have) + "/" + Short(c.n) : Num(c.n);
                RowText(row, s, size, enough ? ok : lack, outline);
            }
            return row;
        }

        /// <summary>2줄 버튼 — 위: 이름, 아래: 아이콘 + 비용 (UI 기획서 p.06 비용 표시).</summary>
        public static UIButton CostButton(Transform parent, string title, IList<(string key, long n)> cost, Color face, Color band, Action onClick,
                                          float titleSize = 13f, bool showOwned = false, Action<string, long> onMissing = null)
        {
            var b = UIK.Button(parent, "", face, band, titleSize, onClick, 11f);
            if (cost == null || cost.Count == 0)
            {
                b.Label = Txt(b.Rt, title, titleSize + 2f, Color.white, TextAnchor.MiddleCenter, true);
                b.Label.rectTransform.Fill(4f, 2f, 4f, 6f);
                b.Label.OneLine();
                return b;
            }
            var t = Txt(b.Rt, title, titleSize, Color.white, TextAnchor.MiddleCenter, true);
            var trt = t.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.5f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(5f, -1f);
            trt.offsetMax = new Vector2(-5f, -3f);
            t.OneLine();
            b.Label = t;
            var row = CostRow(b.Rt, cost, Mathf.Round(titleSize * 0.85f), Color.white, RedLight, true, showOwned, onMissing);
            row.AtAnchor(0.5f, 0.3f, 0f, 1f, 0f, titleSize + 4f);
            return b;
        }

        /// <summary>2줄 버튼 — 위: 이름, 아래: 아이콘(선택) + 글자.</summary>
        public static UIButton TwoLineButton(Transform parent, string title, Sprite icon, string sub, Color face, Color band, Action onClick, float titleSize = 13f)
        {
            var b = UIK.Button(parent, "", face, band, titleSize, onClick, 11f);
            var t = Txt(b.Rt, title, titleSize, Color.white, TextAnchor.MiddleCenter, true);
            var trt = t.rectTransform;
            trt.anchorMin = new Vector2(0f, 0.5f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.offsetMin = new Vector2(5f, -1f);
            trt.offsetMax = new Vector2(-5f, -3f);
            t.OneLine();
            b.Label = t;
            var row = HRow(b.Rt, 3f);
            if (icon != null) RowIcon(row, icon, Mathf.Round(titleSize * 1.15f));
            b.SubLabel = RowText(row, sub, Mathf.Round(titleSize * 0.85f), Color.white, true);
            row.AtAnchor(0.5f, 0.3f, 0f, 1f, 0f, titleSize + 4f);
            b.SetColors(face, band);
            return b;
        }

        /// <summary>한 줄 아이콘 + 글자 버튼 (예: 💎 50).</summary>
        public static UIButton IconButton(Transform parent, Sprite icon, string text, Color face, Color band, Action onClick, float size = 12f)
        {
            var b = UIK.Button(parent, "", face, band, size, onClick, 10f);
            var row = HRow(b.Rt, 3f);
            if (icon != null) RowIcon(row, icon, Mathf.Round(size * 1.3f));
            b.Label = RowText(row, text, size, Color.white, true);
            row.AtAnchor(0.5f, 0.5f, 0f, 2f, 0f, size + 6f);
            return b;
        }

        /// <summary>보상 칸 (아이콘 틀 + 수량 + 이름).</summary>
        public static RectTransform RewardTile(Transform parent, string key, long amount, bool darkText = true)
        {
            var root = UIK.Node("Reward", parent);
            RectTransform fr;
            if (DB.Equips != null && DB.Equips.TryGetValue(key, out var er))
            {
                fr = EquipTileRaw(root, er, 0, 60f, false, null);
            }
            else
            {
                fr = GradeFrame(root, Pal.Hex("e9d6b4"), 10f);
                if (IsPortraitKey(key))
                {
                    var av = Avatar(fr, PortraitUnit(key), 46f, key.StartsWith("MinionCard_") ? Pal.Hex("8fd07a") : Pal.Hex("b9a6e6"), Pal.Outline);
                    av.AtCenter(0f, 2f, 46f, 46f);
                }
                else
                {
                    var ic = UIK.Pic(fr, ItemSprite(key), "Icon");
                    ic.rectTransform.AtCenter(0f, 3f, 38f, 38f);
                }
            }
            fr.AtTop(0f, 0f, 60f, 60f);
            var amt = Txt(fr, "x" + Short(amount), 11, Color.white, TextAnchor.LowerRight, true);
            amt.rectTransform.Fill(3f, 3f, 5f, 6f);
            var nm = Txt(root, ItemName(key), 9.5f, darkText ? Brown : Color.white, TextAnchor.UpperCenter, !darkText);
            nm.rectTransform.TopBand(62f, 24f, -4f, -4f);
            return root;
        }

        // ------------------------------------------------------------------ 공용 팝업

        public static LobbyPopup Confirm(string title, string msg, string okText, Color face, Color band, Action onOk)
        {
            var p = LobbyPopup.Show(title, 292f, 200f, pp =>
            {
                var t = Txt(pp.Body, msg, 12, Brown);
                t.rectTransform.Fill(16f, 32f, 16f, 66f);
                var no = UIK.Button(pp.Body, "취소", Pal.Gray, Pal.GrayDark, 16, pp.Close);
                no.Rt.AtBottom(-68f, 12f, 122f, 46f);
                var ok = UIK.Button(pp.Body, okText, face, band, 16, () =>
                {
                    pp.Close();
                    onOk?.Invoke();
                });
                ok.Rt.AtBottom(68f, 12f, 122f, 46f);
            });
            p.Live = false;
            return p;
        }

        /// <param name="stars">각성 — 지금 별 수. 앞의 별은 차례로 튀고 새 별은 찍히듯 내려앉는다.</param>
        /// <param name="absorb">머지 — 재료 수. 재료가 가운데로 빨려 들어간 뒤 결과가 튀어나온다.</param>
        public static void ShowGrowth(string title, Sprite sprite, string name, string change, int stars = 0, int absorb = 0, Sprite absorbSprite = null, EquipGrade? grade = null)
        {
            var popup = LobbyPopup.Show(title, 294f, 248f, p =>
            {
                // 결과 뒤로 빛살이 돌고, 나오는 순간 빛이 터지며 별 조각이 흩어진다
                var stage = UIK.Node("GrowthStage", p.Body);
                stage.AtTop(0f, 32f, 72f, 72f);
                UIFx.Rays(stage, new Color(1f, 0.84f, 0.4f, 0.5f), 168f);
                float appear = absorb > 0 ? UIFx.Absorb(stage, absorbSprite ?? sprite, absorb, 78f, 30f) : 0.06f;
                var icon = UIK.Pic(p.Body, sprite, "GrowthIcon");
                icon.rectTransform.AtTop(0f, 32f, 72f, 72f);
                UIK.Pop(icon.rectTransform, absorb > 0 ? 0f : 0.62f, 0.28f, appear);
                UIFx.Burst(stage, new Color(1f, 0.92f, 0.6f, 0.9f), 150f, 0.5f, appear);
                UIFx.Sparkle(stage, 8, 74f, appear + 0.04f);
                if (absorb > 0)
                {
                    var tint = grade.HasValue ? Color.Lerp(Pal.Grade(grade.Value), Color.white, .35f) : Color.white;
                    ForgeUi.Play(stage, UiCue.Merge, 195f, delay: Mathf.Max(0f, appear - .25f), color: tint);
                    ForgeUi.Play(stage, grade >= EquipGrade.Legendary ? UiCue.Legend : UiCue.Unveil,
                        160f, delay: appear, color: tint);
                }
                else if (stars == 0) ForgeUi.Play(stage, UiCue.Level, 159f, delay: appear);
                if (stars > 0)
                {
                    var row = UIK.Node("Stars", p.Body);
                    row.AtTop(0f, 94f, stars * 17f, 17f);
                    for (int i = 0; i < stars; i++)
                    {
                        var st = UIK.Icon(row, "Star", 16f);
                        st.rectTransform.AtAnchor(0f, 0.5f, 8.5f + i * 17f, 0f, 16f, 16f);
                        bool fresh = i == stars - 1;
                        if (fresh)
                        {
                            var at = st.transform;
                            ForgeUi.Play(at, UiCue.Awaken, 92f, delay: .61f);
                            UIFx.Stamp(at, 2.6f, 0.22f, 0.42f, () => UIFx.Sparkle(at, 6, 30f, 0f, size: 9f));
                        }
                        else UIK.Pop(st.transform, 0f, 0.22f, 0.2f + i * 0.05f);
                    }
                }
                var caption = Txt(p.Body, name, 18, Brown);
                caption.rectTransform.TopBand(110f, 26f, 12f, 12f);
                var detail = Txt(p.Body, change, 13, BrownSoft);
                detail.rectTransform.TopBand(139f, 41f, 12f, 12f);
                UIK.FadeUp(detail.rectTransform, 12f, 0.23f, 0.24f);
                var ok = UIK.Button(p.Body, "확인", Pal.Gold, Pal.GoldDark, 16, p.Close);
                ok.Rt.AtBottom(0f, 12f, 138f, 44f);
                UIK.RevealActionAfter(ok.Rt, 0.5f);
            }, Pal.Gold, Pal.GoldDark, dimClose: false);
            popup.Live = false;
            popup.OnBack = popup.Close;   // 뒤로 가기 = 확인 (이미 성장한 뒤라 닫기만)
            Sound.Play("Great", 0.75f);
            Haptics.Medium();
        }

        public static LobbyPopup Message(string title, string msg)
        {
            var p = LobbyPopup.Show(title, 280f, 180f, pp =>
            {
                var t = Txt(pp.Body, msg, 12, Brown);
                t.rectTransform.Fill(16f, 32f, 16f, 66f);
                var ok = UIK.Button(pp.Body, "확인", Pal.Green, Pal.GreenDark, 16, pp.Close);
                ok.Rt.AtBottom(0f, 12f, 140f, 46f);
            });
            p.Live = false;
            return p;
        }

        /// <summary>보상 목록 팝업 (생존 상자 등).</summary>
        public static LobbyPopup ShowRewards(string title, IList<RewardLine> lines, string caption = null, bool preview = false, bool chest = false)
        {
            int n = Mathf.Max(1, lines.Count);
            int cols = Mathf.Min(4, n);
            int rows = (n + cols - 1) / cols;
            float capH = string.IsNullOrEmpty(caption) ? 0f : 22f;
            float h = 32f + capH + rows * 94f + 74f;
            var p = LobbyPopup.Show(title, 300f, h, pp =>
            {
                float y = 34f;
                if (capH > 0f)
                {
                    var c = Txt(pp.Body, caption, 11, BrownSoft);
                    c.rectTransform.TopBand(y, 18f, 10f, 10f);
                    y += capH;
                }
                var content = UIK.VScroll(pp.Body, out var scroll, 0f);
                RT(scroll).Fill(8f, y, 8f, 64f);
                var g = Grid(content, cols, new Vector2(64f, 88f), new Vector2(6f, 6f));
                UIK.Layout(g, rows * 94f);
                for (int i = 0; i < lines.Count; i++)
                {
                    var l = lines[i];
                    var tile = RewardTile(g.transform, l.Key, l.Amount);
                    if (!preview && i < 8)
                        ForgeUi.Play(tile, UiCue.Unveil, 71f, delay: .22f + Mathf.Min(i, 6) * .075f, y: 13f);
                    if (!preview) UIK.FadeUp(tile, 12f, 0.22f, 0.14f + Mathf.Min(i, 6) * 0.075f);
                }
                var ok = UIK.Button(pp.Body, "확인", Pal.Green, Pal.GreenDark, 17, pp.Close);
                ok.Rt.AtBottom(0f, 12f, 150f, 48f);
                if (!preview) UIK.RevealActionAfter(ok.Rt, 0.42f + Mathf.Min(n - 1, 6) * 0.075f);
            }, Pal.Gold, Pal.GoldDark, dimClose: preview);
            p.Live = false;
            p.OnBack = p.Close;   // 뒤로 가기 = 확인 (보상은 이미 지급됨)
            if (chest && !preview) ForgeUi.Play(p.Panel, UiCue.Chest, 195f, 121f, anchor: new Vector2(.5f, 1f), y: -33f);
            return p;
        }
    }

    /// <summary>
    /// 로비 팝업 — 74% 어둡게 덮고 크림 패널 + 상단 리본 (UI 기획서 p.08).
    /// Live 팝업은 Outgame.Changed 때 내용을 다시 만든다.
    /// </summary>
    public class LobbyPopup
    {
        public static readonly List<LobbyPopup> Opened = new List<LobbyPopup>();

        public RectTransform Root, Panel, Body;
        public bool Live = true;
        public Action OnClosed;
        /// <summary>바깥(어두운 곳)을 누르거나 뒤로 가기로 닫히는 팝업인지 (Show 의 dimClose).</summary>
        public bool Dismissable;
        /// <summary>뒤로 가기 때 할 일 — 없으면 Dismissable 일 때만 닫고, 아니면 무시 (꼭 골라야 하는 팝업).</summary>
        public Action OnBack;
        /// <summary>로비에서 1초마다 (남은 시간 같은 글자 갱신용).</summary>
        public Action OnTick;
        public float W, H;
        float _requestedHeight, _heightMargin;
        RectTransform _ribbon;
        readonly Action<LobbyPopup> _build;
        bool _closed;

        LobbyPopup(Action<LobbyPopup> build) { _build = build; }

        public static LobbyPopup Show(string title, float w, float h, Action<LobbyPopup> build, Color? ribbon = null, Color? ribbonDark = null, bool dimClose = true, float heightMargin = 70f)
        {
            var p = new LobbyPopup(build) { Dismissable = dimClose, _heightMargin = heightMargin };
            p.Root = UIK.Node("LobbyPopup", GameRoot.I.PopupLayer);
            p.Root.Fill();
            var shade = UIK.Group(UIK.Dim(p.Root, 0.74f, dimClose ? (Action)p.Close : null));
            shade.alpha = 0f;
            UIK.Run(UIK.Fade(shade, 1f, 0.16f));
            var fill = UIK.Panel(p.Root, Pal.Cream, Pal.CardCreamLine, 16f, 3f, "Panel");
            fill.raycastTarget = true;
            p.Panel = LobbyKit.Outer(fill);
            p.Body = fill.rectTransform;
            p.W = w;
            p.Panel.AtCenter(0f, -8f, w, 0f);
            p.Resize(h);
            if (title != null) p.SetRibbon(title, ribbon ?? Pal.Orange, ribbonDark ?? Pal.OrangeDark);
            Opened.Add(p);
            p.Rebuild();
            UIK.SlideIn(p.Panel, Vector2.down * 14f, 0.2f);
            UIK.Pop(p.Panel, 0.9f, 0.24f);   // 살짝 작게 시작해 튕기며 열린다
            return p;
        }

        public void Resize(float h)
        {
            _requestedHeight = h;
            FitHeight(GameRoot.I != null ? GameRoot.I.CanvasHeight : 640f);
        }

        internal void FitHeight(float viewportHeight)
        {
            H = Mathf.Min(_requestedHeight, Mathf.Max(200f, viewportHeight - _heightMargin));
            Panel.sizeDelta = new Vector2(W, H);
        }

        public void SetRibbon(string title, Color face, Color dark)
        {
            if (_ribbon != null) LobbyKit.Kill(_ribbon);
            _ribbon = UIK.Ribbon(Panel, title, face, dark, Mathf.Min(W - 40f, 236f), 40f);
            _ribbon.anchorMin = _ribbon.anchorMax = new Vector2(0.5f, 1f);
            _ribbon.pivot = new Vector2(0.5f, 0.5f);
            _ribbon.anchoredPosition = new Vector2(0f, -2f);
        }

        public void Rebuild()
        {
            if (_closed || Body == null) return;
            LobbyKit.ClearChildren(Body);
            _build?.Invoke(this);
        }

        public void Close()
        {
            if (_closed) return;
            _closed = true;
            Opened.Remove(this);
            if (Root != null)
            {
                var group = UIK.Group(Root);
                group.interactable = false;
                if (Panel != null) PrimeTween.Tween.Scale(Panel, 0.94f, 0.12f, PrimeTween.Ease.InQuad, useUnscaledTime: true);
                UIK.Run(CloseVisual(group));
            }
            OnClosed?.Invoke();
        }

        static System.Collections.IEnumerator CloseVisual(CanvasGroup group)
        {
            yield return UIK.Fade(group, 0f, 0.12f);
            if (group != null) LobbyKit.Kill(group);
        }

        public bool IsOpen => !_closed && Root != null;

        public static void RefreshAll()
        {
            foreach (var p in Opened.ToArray())
            {
                if (!p.IsOpen) { Opened.Remove(p); continue; }
                if (p.Live) p.Rebuild();
            }
        }

        public static void CloseAll()
        {
            foreach (var p in Opened.ToArray()) p.Close();
            Opened.Clear();
        }

        /// <summary>맨 위에 열린 팝업 (없으면 null).</summary>
        public static LobbyPopup Top
        {
            get
            {
                for (int i = Opened.Count - 1; i >= 0; i--)
                    if (Opened[i].IsOpen) return Opened[i];
                return null;
            }
        }

        /// <summary>뒤로 가기 (Android back · ESC) — OnBack 이 있으면 그것, 없으면 Dismissable 일 때만 닫는다.</summary>
        public void Back()
        {
            if (!IsOpen) return;
            if (OnBack != null) OnBack();
            else if (Dismissable) Close();
        }

        /// <summary>1초마다 (로비 Tick) — 열린 팝업의 OnTick.</summary>
        public static void TickAll()
        {
            foreach (var p in Opened.ToArray())
                if (p.IsOpen) p.OnTick?.Invoke();
        }
    }
}
