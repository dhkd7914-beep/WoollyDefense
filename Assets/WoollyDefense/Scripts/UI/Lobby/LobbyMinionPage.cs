using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 램 탭 (v0.8) — 위: 편성 (영웅 1 + 램 5), 아래: 등급별 램 도감 (일반 · 희귀 · 영웅 · 전설 · 신화).
    /// 램을 누르면 램 정보 팝업 (레벨업 · 레벨별 강화 · 편성하기). '편성하기' 뒤 편성 칸을 누르면 그 칸과 바뀐다.
    /// 램은 상점의 램 모집에서 얻고, 같은 램을 다시 얻으면 레벨업 재료가 된다.
    /// </summary>
    public class LobbyMinionPage : LobbyPage
    {
        static readonly Color CardFill = Pal.Hex("f7ead2");
        static readonly Color CardLine = Pal.Hex("6b4a2f");
        public static readonly Color EnoughGreen = Pal.Hex("b7ff3a");

        /// <summary>편성 교체 중인 램 (null = 아님).</summary>
        string _swapKey;

        public LobbyMinionPage(LobbyScreen l) : base(l) { }

        public override Color Bg => Pal.Hex("526e48");

        public static Color GradeColor(string unitKey) => Pal.Grade(GradeUtil.Parse(DB.LamGrade(unitKey)));
        public static string GradeKo(string unitKey) => GradeUtil.Ko(DB.LamGrade(unitKey));

        public override void Build(RectTransform root)
        {
            if (_swapKey != null && !Outgame.MinionOwned(_swapKey)) _swapKey = null;
            var col = LK.Column(root);
            var content = UIK.VScroll(col, out var sr, 10f, new RectOffset(12, 12, 4, 18));
            LK.RT(sr).Fill();
            Scroll = sr;

            var title = LK.Row(content, 36f);
            LK.Txt(title, "램", 21, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
            int owned = Outgame.OwnedLamCount;
            var cnt = LK.Txt(title, $"보유 {owned} / {DB.MinionTypes.Count}", 10.5f, Pal.Hex("d6f0c8"), TextAnchor.MiddleRight);
            cnt.rectTransform.AtRight(4f, 18f, 110f, 18f);

            DeckPanel(content);

            foreach (var grade in DB.LamGrades)
            {
                var list = DB.MinionTypes.Where(m => DB.LamGrade(m.MinionKey) == grade).ToList();
                if (list.Count == 0) continue;
                var eg = GradeUtil.Parse(grade);
                var head = LK.Row(content, 24f, "Grade_" + grade);
                var chip = UIK.Box(head, Pal.Grade(eg), 7f, "Chip");
                chip.rectTransform.At(2f, 2f, 52f, 20f);
                LK.Txt(chip.transform, GradeUtil.Ko(eg), 11f, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
                int have = list.Count(m => Outgame.MinionOwned(m.MinionKey));
                LK.Txt(head, $"{have} / {list.Count}", 10.5f, Pal.Hex("d6f0c8"), TextAnchor.MiddleLeft).rectTransform.At(62f, 3f, 80f, 18f);

                var g = LK.Grid(content, 4, new Vector2(78f, 112f), new Vector2(7f, 8f), TextAnchor.UpperLeft);
                foreach (var m in list.OrderByDescending(m => Outgame.MinionOwned(m.MinionKey)))
                    Card(g.transform, m.MinionKey);
            }

            var note = LK.Row(content, 34f);
            var nt = LK.Txt(note, "램은 상점의 '램 모집'에서 얻어요. 같은 램을 다시 얻으면 레벨업 재료가 됩니다.", 10, Pal.Hex("d6f0c8"));
            nt.rectTransform.Fill(6f, 0f, 6f, 0f);
        }

        // ------------------------------------------------------------------ 편성

        void DeckPanel(RectTransform content)
        {
            var row = LK.Row(content, 150f, "Deck");
            var fill = UIK.Panel(row, CardFill, CardLine, 14f, 3f, "DeckPanel");
            LK.Outer(fill).Fill();
            var f = fill.transform;

            bool swapping = _swapKey != null;
            LK.Txt(f, "<b>편성</b>", 15, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(12f, 6f, 60f, 22f);
            var hint = LK.Txt(f, swapping ? $"{DB.UnitName(_swapKey)}와(과) 바꿀 칸을 누르세요" : "영웅 1 + 램 5 · 런에서는 편성한 램만 소환됩니다",
                10, swapping ? Pal.Hex("c0392b") : LK.BrownSoft, TextAnchor.MiddleLeft);
            hint.rectTransform.TopBand(8f, 18f, 54f, swapping ? 66f : 10f);
            hint.OneLine();
            if (swapping)
            {
                var cancel = UIK.Button(f, "취소", Pal.Gray, Pal.GrayDark, 11, () => { _swapKey = null; L.RebuildPage(); }, 8f);
                cancel.Rt.AtAnchor(1f, 1f, -34f, -17f, 52f, 26f);
            }

            // 영웅
            var hero = Outgame.CurrentHero;
            var hav = LK.Avatar(f, hero.Key, 56f, Pal.Hex("e9dcff"), Pal.Outline);
            hav.At(10f, 40f, 56f, 56f);
            UIK.Hit(hav, () => L.ShowTab(LobbyScreen.Tab.Hero));
            LK.Txt(f, "영웅", 10, LK.BrownSoft, TextAnchor.MiddleCenter).rectTransform.At(10f, 98f, 56f, 14f);
            var div = UIK.Box(f, new Color(0f, 0f, 0f, 0.15f), 0f, "Div");
            div.rectTransform.At(70f, 40f, 2f, 92f);

            var deck = Outgame.Deck;
            var slots = UIK.Node("DeckSlots", f).TopBand(36f, 100f, 76f, 8f);
            for (int i = 0; i < Outgame.DeckSize; i++)
            {
                var slot = UIK.Node("Slot" + i, slots);
                slot.anchorMin = new Vector2((float)i / Outgame.DeckSize, 0f);
                slot.anchorMax = new Vector2((i + 1f) / Outgame.DeckSize, 1f);
                slot.offsetMin = slot.offsetMax = Vector2.zero;
                int idx = i;
                string key = i < deck.Count ? deck[i] : null;
                var ring = UIK.Box(slot, key != null ? GradeColor(key) : Pal.Hex("bfae95"), 24f, "Ring");
                ring.rectTransform.AtTop(0f, 4f, 44f, 44f);
                if (key != null)
                {
                    var av = LK.CircleAvatar(ring.transform, key, 38f, Pal.Hex("93d07e"), out _);
                    av.AtCenter(0f, 0f, 38f, 38f);
                    LK.Txt(slot, "Lv." + Outgame.MinionLevel(key), 10.5f, LK.Brown, TextAnchor.MiddleCenter).rectTransform.TopBand(51f, 14f);
                    var nm = LK.Txt(slot, DB.UnitName(key), 9, LK.BrownSoft, TextAnchor.MiddleCenter);
                    nm.rectTransform.TopBand(65f, 13f, 1f, 1f);
                    nm.OneLine();
                }
                if (swapping)
                {
                    UIK.Pop(ring.rectTransform, 0.85f, 0.35f);
                    var arrow = UIK.Icon(slot, "ArrowDown", 14f);
                    arrow.rectTransform.AtTop(0f, 84f, 14f, 14f);
                }
                UIK.Hit(slot, () =>
                {
                    if (_swapKey != null)
                    {
                        string k = _swapKey;
                        _swapKey = null;
                        if (Outgame.SetDeckSlot(idx, k)) { Sound.Play("Coin"); GameRoot.I.Toast($"{DB.UnitName(k)} 편성!"); }
                        else L.RebuildPage();
                        return;
                    }
                    if (key != null) LobbyLamPopup.Show(key, BeginSwap);
                });
                slot.gameObject.AddComponent<PressScale>();
            }
        }

        /// <summary>램 정보 팝업의 '편성하기' — 편성 칸을 고르는 상태로.</summary>
        void BeginSwap(string unitKey)
        {
            _swapKey = unitKey;
            L.RebuildPage(false);
        }

        // ------------------------------------------------------------------ 도감 카드

        void Card(Transform parent, string key)
        {
            bool owned = Outgame.MinionOwned(key);
            int lv = Outgame.MinionLevel(key);
            var root = UIK.Node("Lam_" + key, parent);
            var frame = LK.GradeFrame(root, owned ? GradeColor(key) : Pal.Hex("8d8378"), 10f);
            frame.Fill();

            var av = LK.Avatar(frame, key, 56f, owned ? Pal.Hex("e8f5dc") : Pal.Hex("6d6660"), Pal.Outline, out var pic);
            av.AtTop(0f, 6f, 56f, 56f);
            if (!owned) pic.color = new Color(0.18f, 0.16f, 0.17f, 1f);

            var nm = LK.Txt(frame, DB.UnitName(key), 10, Color.white, TextAnchor.MiddleCenter, true);
            nm.rectTransform.AtTop(0f, 64f, 74f, 15f);
            nm.OneLine();

            if (owned)
            {
                LK.Badge(frame, "Lv." + lv, Pal.Hex("3a2f28"), 34f, 15f).AtAnchor(0f, 1f, 19f, -9f, 34f, 15f);
                if (Outgame.InDeck(key)) LK.Badge(frame, "편성", Pal.GreenDark, 30f, 15f).AtAnchor(1f, 1f, -27f, -9f, 30f, 15f);
                bool max = Outgame.MinionMaxed(key);
                long have = Outgame.Count(Outgame.MinionCardKey(key));
                long need = Outgame.MinionLevelCost(key).Where(c => c.key == Outgame.MinionCardKey(key)).Select(c => c.n).FirstOrDefault();
                bool enough = !max && need > 0 && have >= need;
                LK.Bar(frame, max ? 1f : need > 0 ? (float)have / need : 1f, enough || max ? Pal.Green : Pal.Blue, Pal.Hex("3a2f28"), 9f)
                  .AtTop(0f, 82f, 66f, 11f);
                var t = LK.Txt(frame, max ? "MAX" : $"{have}/{need}", 9, enough ? EnoughGreen : Color.white, TextAnchor.MiddleCenter, true);
                t.rectTransform.AtTop(0f, 93f, 70f, 13f);
                if (Outgame.CanLevelUpMinion(key)) LK.Dot(frame, -4f, -4f);
            }
            else
            {
                UIK.Icon(frame, "Lock", 18f).rectTransform.AtTop(0f, 25f, 18f, 18f);
                LK.Txt(frame, "미보유", 9.5f, Pal.Hex("e7dccd"), TextAnchor.MiddleCenter).rectTransform.AtTop(0f, 86f, 70f, 14f);
            }
            UIK.Hit(root, () => LobbyLamPopup.Show(key, BeginSwap));
            root.gameObject.AddComponent<PressScale>();
        }
    }
}
