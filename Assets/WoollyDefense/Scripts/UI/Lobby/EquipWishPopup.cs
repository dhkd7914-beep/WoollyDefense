using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>왼쪽부터 무기, 방어구, 반지, 목걸이. 그림을 눌러 비교하고 버튼으로 저장한다.</summary>
    public static class EquipWishPopup
    {
        static readonly EquipGrade[] Grades = { EquipGrade.Epic, EquipGrade.Legendary, EquipGrade.Mythic };

        static EquipRow Gear(string family, EquipGrade grade = EquipGrade.Epic) =>
            DB.EquipByFamilyGrade[family + "|" + grade];

        public static void ShopEntry(Transform parent)
        {
            int count = Outgame.SlotOrder.Count(s => !string.IsNullOrEmpty(Outgame.EquipWish(s)));
            var button = UIK.Button(parent, $"희망 장비  {count}/4", Pal.Green, Pal.GreenDark, 13, Show, 10f);
            button.Rt.name = "EquipWishes";
            button.Rt.At(130f, 101f, 173f, 38f);
            for (int i = 0; i < Outgame.SlotOrder.Length; i++)
            {
                var slot = Outgame.SlotOrder[i];
                string wish = Outgame.EquipWish(slot);
                bool empty = string.IsNullOrEmpty(wish);
                var chip = UIK.Box(parent, Pal.Hex(empty ? "e6c995" : "794727"), 7f, "WishSlot");
                chip.rectTransform.At(134f + i * 44f, 62f, 33f, 33f);
                var art = UIK.Icon(chip.transform, empty ? LK.SlotIconName(slot) : Gear(wish).IconPath, 25f);
                art.rectTransform.AtCenter(0, 0, 25f, 25f);
                if (empty) art.color = new Color(1f, 1f, 1f, .45f);
                UIK.Hit(chip.rectTransform, () => ShowSlot(slot));
            }
        }

        public static void Show() => ShowSlot(EquipSlot.Weapon);

        static void ShowSlot(EquipSlot first)
        {
            LobbyPopup.Show("희망 장비", 336f, 474f, Picker(first)).Live = false;
        }

        static Action<LobbyPopup> Picker(EquipSlot slot)
        {
            string focus = Outgame.EquipWish(slot);
            return p =>
            {
                // 작은 화면에서만 본문을 스크롤하고 저장과 닫기 버튼은 항상 보이게 한다.
                var list = UIK.VScroll(p.Body, out var scroll, 0f);
                LK.RT(scroll).Fill(0f, 28f, 0f, 62f);
                var body = LK.Row(list, 370f, "WishPicker");
                var gear = DB.T.Equip.Where(e => e.GradeType == "Epic" && Outgame.SlotOf(e) == slot)
                    .OrderBy(e => e.FamilyKey, StringComparer.Ordinal).ToList();
                if (string.IsNullOrEmpty(focus)) focus = gear[0].FamilyKey;
                string saved = Outgame.EquipWish(slot);
                bool current = focus == saved;
                for (int i = 0; i < Outgame.SlotOrder.Length; i++)
                {
                    var part = Outgame.SlotOrder[i];
                    bool active = part == slot;
                    var tab = UIK.Button(body, LK.SlotKo(part), active ? Pal.Blue : Pal.Gray,
                        active ? Pal.BlueDark : Pal.GrayDark, 12, () =>
                        {
                            if (part == slot) return;
                            slot = part;
                            focus = Outgame.EquipWish(slot);
                            p.Rebuild();
                        }, 9f);
                    tab.Rt.name = "WishTab_" + part;
                    tab.Rt.At(12f + i * 78f, 3f, 72f, 36f);
                    if (!string.IsNullOrEmpty(Outgame.EquipWish(part)))
                        UIK.Icon(tab.Rt, "Check", 13f).rectTransform.AtRight(4f, 8f, 13f, 13f);
                }

                LK.Txt(body, "부위마다 1종을 고르세요. 언제든 무료로 바꿀 수 있어요.", 11, LK.BrownSoft)
                    .rectTransform.At(6f, 43f, 318f, 21f);
                for (int i = 0; i < gear.Count; i++)
                {
                    var item = gear[i];
                    bool chosen = item.FamilyKey == saved;
                    bool selected = item.FamilyKey == focus;
                    var card = UIK.Panel(body, selected ? Pal.Hex("fff2af") : Pal.Hex("fff9e9"),
                        selected ? Pal.Hex("dc811a") : Pal.Hex("bf9871"), 10f, selected ? 3f : 1.5f, "WishCard");
                    var hit = LK.Outer(card);
                    hit.name = "Wish_" + item.FamilyKey;
                    hit.At(12f + i * 78f, 68f, 72f, 98f);
                    UIK.Icon(card.transform, item.IconPath, 44f).rectTransform.AtTop(0, 6f, 44f, 44f);
                    var title = LK.Txt(card.transform, DB.Text(item.NameKey), 10, LK.Brown);
                    title.rectTransform.AtTop(0, 50f, 64f, 24f);
                    string chance = FamilyRate(item);
                    LK.Txt(card.transform, (chosen ? "희망 " : "") + chance, 10, chosen ? LK.GreenText : LK.BrownSoft)
                        .rectTransform.AtBottom(0, 3f, 65f, 16f);
                    if (chosen) UIK.Icon(card.transform, "Check", 16f).rectTransform.AtRight(1f, 9f, 16f, 16f);
                    UIK.Hit(hit, () =>
                    {
                        if (focus == item.FamilyKey) return;
                        focus = item.FamilyKey;
                        p.Rebuild();
                    });
                }
                LK.Txt(body, "같은 등급에서 희망 10% · 나머지 각 5% · 미지정 부위 각 6.25%", 10, LK.BrownSoft)
                    .rectTransform.At(4f, 169f, 322f, 19f);
                var info = UIK.Box(body, Pal.Hex("f3d9ac"), 11f, "Details");
                info.rectTransform.At(12f, 192f, 306f, 175f);
                var main = Gear(focus);
                LK.Txt(info.transform, DB.Text(main.NameKey) + "  ·  " + string.Join(" · ", main.MainOptions.Select(Outgame.StatLabel)), 13, LK.Brown)
                    .rectTransform.At(5f, 5f, 296f, 25f);
                for (int i = 0; i < Grades.Length; i++)
                {
                    var rank = Grades[i];
                    var row = Gear(focus, rank);
                    var badge = LK.Badge(info.rectTransform, GradeUtil.Ko(rank), Pal.Grade(rank), 49f, 23f);
                    badge.At(10f, 41f + 45f * i, 49f, 23f);
                    LK.Txt(info.transform, LK.StripTag(DB.Text(row.DescKey)), 11f, LK.Brown, TextAnchor.MiddleLeft)
                        .rectTransform.At(67f, 31f + 45f * i, 233f, 43f);
                }
                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 14f, p.Close, 10f);
                close.Rt.AtBottom(-98f, 12f, 108f, 42f);
                var apply = UIK.Button(p.Body, current ? "희망 해제" : string.IsNullOrEmpty(saved) ? "희망 지정" : "희망 변경",
                    current ? Pal.Orange : Pal.Green, current ? Pal.OrangeDark : Pal.GreenDark, 15f, () =>
                    {
                        if (!p.IsOpen) return;
                        if (!Outgame.SetEquipWish(slot, current ? null : focus))
                        {
                            GameRoot.I.Toast("저장하지 못했습니다. 다시 시도해 주세요.");
                            return;
                        }
                        p.Rebuild();
                        GameRoot.I.Toast(DB.Text(main.NameKey) + (current ? " 희망 해제" : " 희망 지정"), icon: LK.ItemSprite(main.Key));
                    }, 10f);
                apply.Rt.name = "ApplyWish";
                apply.Rt.AtBottom(59f, 12f, 185f, 42f);
            };
        }

        public static void ShowRates()
        {
            var group = DB.GachaGroups[Outgame.EquipmentGroup];
            LobbyPopup.Show("장비별 획득 확률", 336f, 548f, Rates(group)).Live = false;
        }

        static Action<LobbyPopup> Rates(GachaGroupRow group)
        {
            int mode = 0;
            var grades = DB.GachaGrades[group.GradeGroupKey];
            var labels = new[] { "일반 추첨", "10회 마지막", group.PityCount + "회 보장" };
            return p =>
            {
                for (int i = 0; i < labels.Length; i++)
                {
                    int index = i;
                    bool active = mode == i;
                    var btn = UIK.Button(p.Body, labels[i], active ? Pal.Blue : Pal.Gray,
                        active ? Pal.BlueDark : Pal.GrayDark, 12, () =>
                        {
                            if (mode == index) return;
                            mode = index;
                            p.Rebuild();
                        }, 8f);
                    btn.Rt.At(10f + 105f * i, 28f, 100f, 33f);
                }
                LK.Txt(p.Body, "초록색은 희망 장비입니다. 표의 단위는 %입니다.", 10, LK.BrownSoft)
                    .rectTransform.TopBand(63f, 19f, 5f, 5f);
                LK.Txt(p.Body, "장비", 11, LK.Brown).rectTransform.At(10, 85, 94, 20);
                LK.Txt(p.Body, "등급 합계", 10, LK.BrownSoft).rectTransform.At(10, 106, 94, 18);
                var list = UIK.VScroll(p.Body, out var scroll, 0f);
                LK.RT(scroll).Fill(0f, 126f, 0f, 69f);
                var families = DB.T.Equip.Where(x => x.GradeType == "Epic").OrderBy(x => Outgame.SlotOf(x))
                    .ThenBy(x => x.FamilyKey, StringComparer.Ordinal).ToList();
                var body = LK.Row(list, families.Count * 21f, "EquipRates");
                for (int j = 0; j < families.Count; j++)
                {
                    var item = families[j];
                    bool wish = Outgame.EquipWish(Outgame.SlotOf(item)) == item.FamilyKey;
                    var line = UIK.Box(body, Pal.Hex(wish ? "c9ecab" : j / 4 % 2 == 0 ? "fffae6" : "f6e3c1"), 3f, "Rate");
                    line.rectTransform.At(8f, j * 21f, 314f, 21f);
                    UIK.Icon(line.transform, item.IconPath, 18f).rectTransform.At(3f, 1f, 18f, 18f);
                    LK.Txt(line.transform, DB.Text(item.NameKey), 9.5f, wish ? LK.GreenText : LK.Brown, TextAnchor.MiddleLeft)
                        .rectTransform.At(24f, 0f, 74f, 21f);
                }
                int col = 0;
                foreach (var grade in grades)
                {
                    var pool = DB.GachaPool[group.GroupKey + "|" + grade.GachaGrade];
                    var weights = pool.ToDictionary(x => x.RewardKey, Outgame.DrawWeight);
                    decimal total = weights.Values.Sum();
                    decimal pct = (mode == 2 ? grade.PityRate : mode == 1 ? grade.BonusRate : grade.GradeRate) / 100m;
                    float x = 106f + 54f * col++;
                    var rank = GradeUtil.Parse(grade.GachaGrade);
                    LK.Badge(p.Body, GradeUtil.Ko(rank), Pal.Grade(rank), 50f, 20f).At(x + 2, 85, 50, 20);
                    LK.Txt(p.Body, pct.ToString("0.##"), 11, LK.Brown).rectTransform.At(x, 106, 54, 18);
                    for (int j = 0; j < families.Count; j++)
                    {
                        var gear = Gear(families[j].FamilyKey, rank);
                        decimal chance = pct * weights[gear.Key] / total;
                        LK.Txt(body, chance == 0 ? "—" : chance.ToString("0.######"), 9.5f, LK.Brown)
                            .rectTransform.At(x, j * 21f, 54f, 21f);
                    }
                }
                LK.Txt(p.Body, $"10회 상품의 마지막은 희귀 이상 · {group.PityCount}회 이내 전설 보장이 우선해요.", 10, LK.BrownSoft)
                    .rectTransform.AtBottom(0f, 49f, 320f, 18f);
                UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 14, p.Close).Rt.AtBottom(0f, 9f, 132f, 37f);
            };
        }


        // 모든 등급에서 같은 장비별 비중을 쓴다.
        static string FamilyRate(EquipRow item)
        {
            var pool = DB.GachaPool[Outgame.EquipmentGroup + "|" + item.GradeType];
            var row = pool.First(x => x.RewardKey == item.Key);
            return (100m * Outgame.DrawWeight(row) / pool.Sum(Outgame.DrawWeight)).ToString("0.##") + "%";
        }
    }
}
