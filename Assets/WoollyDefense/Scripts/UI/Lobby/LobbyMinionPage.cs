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
    /// 램은 상점의 수비대 모집에서 얻고, 같은 램을 다시 얻으면 레벨업 재료가 된다.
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

        /// <summary>다른 탭에 다녀오면 '편성하기' 교체 상태(안내 문구 · 취소 버튼)는 풀어 둔다.</summary>
        public override void OnShow() => _swapKey = null;

        public override bool Back()
        {
            if (_swapKey == null) return false;
            _swapKey = null;
            L.RebuildPage();
            return true;
        }

        public static Color GradeColor(string unitKey) => Pal.Grade(GradeUtil.Parse(DB.LamGrade(unitKey)));
        public static string GradeKo(string unitKey) => GradeUtil.Ko(DB.LamGrade(unitKey));

        public override void Build(RectTransform root)
        {
            if (_swapKey != null && !Outgame.MinionOwned(_swapKey)) _swapKey = null;
            var col = LK.Column(root);
            if (_swapKey != null)
            {
                BuildSwapLayout(col);
                return;
            }

            var content = UIK.VScroll(col, out var sr, 10f, new RectOffset(12, 12, 4, 18));
            LK.RT(sr).Fill();
            Scroll = sr;

            Header(LK.Row(content, 36f));
            DeckPanel(LK.Row(content, 160f, "Deck"));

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

                var g = LK.Grid(content, 4, new Vector2(76f, 112f), new Vector2(8f, 8f), TextAnchor.UpperCenter);
                foreach (var m in list.OrderByDescending(m => Outgame.MinionOwned(m.MinionKey)))
                    Card(g.transform, m.MinionKey);
            }

            var note = LK.Row(content, 34f);
            var nt = UIK.BodyLabel(note, "램은 상점의 '수비대 모집'에서 얻어요. 같은 램을 다시 얻으면 레벨업 재료가 됩니다.", 11, Pal.Cream);
            nt.rectTransform.Fill(6f, 0f, 6f, 0f);
        }

        // ------------------------------------------------------------------ 편성

        static void Header(RectTransform title)
        {
            LK.Txt(title, "램", 21, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
            var count = LK.Txt(title, $"보유 {Outgame.OwnedLamCount} / {DB.MinionTypes.Count}", 10.5f,
                Pal.Hex("d6f0c8"), TextAnchor.MiddleRight);
            count.rectTransform.AtRight(4f, 18f, 110f, 18f);
        }

        void BuildSwapLayout(RectTransform col)
        {
            Header(UIK.Node("Title", col).TopBand(4f, 36f, 12f, 12f));
            DeckPanel(UIK.Node("Deck", col).TopBand(50f, 160f, 12f, 12f));

            var body = UIK.Node("SwapBody", col).Fill(12f, 214f, 12f, 12f);
            var preview = UIK.Node("SelectedLam", body).AtCenter(0f, 0f, 276f, 160f);
            string key = _swapKey;
            var avatar = LK.Avatar(preview, key, 100f, Pal.Hex("93d07e"), GradeColor(key));
            avatar.AtTop(0f, 0f, 100f, 100f);
            var name = LK.Txt(preview, $"{DB.UnitName(key)}  Lv.{Outgame.MinionLevel(key)}", 13f,
                Pal.Cream, TextAnchor.MiddleCenter, true);
            name.rectTransform.TopBand(102f, 22f);
            name.OneLine();
            var hint = LK.Txt(preview, "교체할 칸을 선택하세요", 17f, Pal.Cream, TextAnchor.MiddleCenter, true);
            hint.rectTransform.TopBand(133f, 27f);
        }

        void DeckPanel(RectTransform row)
        {
            var fill = UIK.Panel(row, CardFill, CardLine, 14f, 3f, "DeckPanel");
            LK.Outer(fill).Fill();
            var f = fill.transform;

            bool swapping = _swapKey != null;
            LK.Txt(f, "<b>편성</b>", 15, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(56f, 4f, 64f, 20f);
            if (swapping)
            {
                var cancel = UIK.Button(f, "취소", Pal.Gray, Pal.GrayDark, 11, () => { _swapKey = null; L.RebuildPage(); }, 8f);
                cancel.Rt.AtAnchor(1f, 1f, -34f, -17f, 52f, 26f);
            }
            else
            {
                var hint = UIK.BodyLabel(f, "모험에서는 편성한 램 5종을 소환합니다", 11, LK.Brown, TextAnchor.MiddleLeft);
                hint.rectTransform.TopBand(24f, 18f, 56f, 10f);
                hint.OneLine();
            }

            // 영웅
            var hero = Outgame.CurrentHero;
            var hav = LK.Avatar(f, hero.Key, 34f, Pal.Hex("e9dcff"), Pal.Outline);
            hav.At(12f, 5f, 34f, 34f);
            UIK.Hit(hav, () => L.ShowTab(LobbyScreen.Tab.Hero));
            LK.Txt(f, "영웅", 10, LK.BrownSoft, TextAnchor.MiddleCenter).rectTransform.At(6f, 39f, 46f, 14f);
            var div = UIK.Box(f, new Color(0f, 0f, 0f, 0.15f), 0f, "Div");
            div.rectTransform.TopBand(55f, 1f, 10f, 10f);

            var deck = Outgame.Deck;
            var slots = UIK.Node("DeckSlots", f).TopBand(58f, 94f, 6f, 6f);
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
                    var av = LK.CircleAvatar(ring.transform, key, 38f, Color.Lerp(GradeColor(key), Pal.Cream, 0.75f), out _);
                    av.AtCenter(0f, 0f, 38f, 38f);
                    LK.Txt(slot, "Lv." + Outgame.MinionLevel(key), 10.5f, LK.Brown, TextAnchor.MiddleCenter).rectTransform.TopBand(51f, 14f);
                    var nm = LK.Txt(slot, DB.UnitName(key), 9, LK.BrownSoft, TextAnchor.MiddleCenter);
                    nm.rectTransform.TopBand(65f, 16f, 2f, 2f);
                    nm.OneLine();
                }
                if (key != null && UIFx.Is("Deck:" + i))
                {
                    // 편성 — 새 램이 위에서 찍히듯 내려앉고 빛이 번진다 (빠진 램은 DropGhost 로 아래로 떨어진다)
                    UIFx.Burst(ring.transform, new Color(0.7f, 1f, 0.55f, 0.85f), 96f, 0.5f, 0.16f);
                ForgeUi.Play(ring.transform, UiCue.Deck, 87f, delay: .16f);
                    UIFx.Stamp(ring.transform, 1.9f, 0.2f, 0f, () => UIFx.Sparkle(ring.transform, 6, 36f, 0f, size: 11f));
                }
                if (swapping)
                {
                    UIK.Pop(ring.rectTransform, 0.85f, 0.35f);
                    var arrow = UIK.Icon(slot, "ArrowDown", 14f);
                    arrow.rectTransform.AtTop(0f, 80f, 12f, 12f);
                }
                UIK.Hit(slot, () =>
                {
                    if (_swapKey != null)
                    {
                        string k = _swapKey;
                        _swapKey = null;
                        string old = key;
                        Vector3 at = ring.rectTransform.TransformPoint(ring.rectTransform.rect.center);
                        bool set = false;
                        UIFx.With("Deck:" + idx, () => set = Outgame.SetDeckSlot(idx, k));
                        if (set && old != null && old != k) UIFx.DropGhost(GameRoot.I.ToastLayer, SpriteLib.Portrait(old), at, 38f);
                        if (set) { Sound.Play("Coin"); GameRoot.I.Toast($"{DB.UnitName(k)} 편성!", icon: SpriteLib.Portrait(k)); }
                        else L.RebuildPage();
                        return;
                    }
                    if (key != null) LobbyLamPopup.Show(key, BeginSwap);
                });
            }
        }

        /// <summary>램 정보 팝업의 '편성하기' — 편성 칸을 고르는 상태로.</summary>
        internal void BeginSwap(string unitKey)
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
            var panel = UIK.Panel(root, owned ? Pal.CardCream : Pal.CardPlain,
                owned ? GradeColor(key) : Pal.CardCreamLine, 8f, 1.5f, "Card");
            LK.Outer(panel).Fill();
            var frame = panel.rectTransform;
            LK.LamPortrait(frame, key, out var pic).TopBand(3f, 59f, 5f, 5f);
            if (!owned) pic.color = Pal.Hex("877c79");

            var nm = UIK.Label(frame, DB.UnitName(key), 11, Pal.Ink);
            nm.rectTransform.TopBand(65f, 16f, 2f, 2f);
            nm.OneLine();

            if (owned)
            {
                if (Outgame.InDeck(key))
                    LK.Badge(frame, "편성", Pal.GreenDark, 28f, 14f).AtAnchor(1f, 1f, -15f, -8f, 28f, 14f);
                bool max = Outgame.MinionMaxed(key);
                long have = Outgame.Count(Outgame.MinionCardKey(key));
                long need = Outgame.MinionLevelCost(key).Where(c => c.key == Outgame.MinionCardKey(key)).Select(c => c.n).FirstOrDefault();
                bool ready = Outgame.CanLevelUpMinion(key);
                var level = UIK.BodyLabel(frame, $"Lv.{lv}", 10, Pal.Ink, TextAnchor.MiddleLeft);
                level.rectTransform.At(4f, 82f, 30f, 15f);
                string progress = max ? "MAX" : (ready ? "▲ " : "") + $"{have}/{need}";
                var count = UIK.BodyLabel(frame, progress, 10, ready ? Pal.GreenDark : LK.BrownSoft, TextAnchor.MiddleRight);
                count.rectTransform.TopBand(82f, 15f, 33f, 4f);
                count.OneLine();
                LK.Bar(frame, max ? 1f : need > 0 ? (float)have / need : 1f, ready || max ? Pal.Green : Pal.Blue, Pal.PanelDark, 5f)
                  .TopBand(98f, 6f, 5f, 5f);
            }
            else
            {
                UIK.Icon(frame, "Lock", 13f).rectTransform.At(8f, 86f, 13f, 13f);
                UIK.BodyLabel(frame, "미보유", 11f, LK.BrownSoft).rectTransform.At(21f, 83f, 42f, 18f);
            }
            UIK.Hit(root, () => LobbyLamPopup.Show(key, BeginSwap));
        }
    }
}
