using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    public static class LobbySalvage
    {
        public static void Show()
        {
            var selected = new HashSet<EquipGrade> { EquipGrade.Common, EquipGrade.Uncommon };
            var popup = LobbyPopup.Show("중복 장비 분해", 332f, 440f, p => Build(p, selected));
            popup.Live = false;
        }

        static void Build(LobbyPopup p, HashSet<EquipGrade> selected)
        {
            var plan = Outgame.PreviewSalvage(selected);
            var hint = LK.Txt(p.Body, "장착·강화한 장비와 종류별 최고 등급 1개는 남겨 둡니다.", 11, LK.Brown);
            hint.rectTransform.TopBand(29f, 21f, 8f, 8f);
            var all = Outgame.PreviewSalvage(Enum.GetValues(typeof(EquipGrade)).Cast<EquipGrade>());
            var counts = all.Groups.GroupBy(g => GradeUtil.Parse(DB.Equips[g.Key].GradeType))
                .ToDictionary(g => g.Key, g => g.Sum(row => row.Count()));
            foreach (EquipGrade grade in Enum.GetValues(typeof(EquipGrade)))
            {
                bool on = selected.Contains(grade);
                counts.TryGetValue(grade, out int count);
                var button = UIK.Button(p.Body, $"{GradeUtil.Ko(grade)} {count}", on ? Pal.Green : Pal.Gray,
                    on ? Pal.GreenDark : Pal.GrayDark, 12, () =>
                    {
                        if (!selected.Add(grade)) selected.Remove(grade);
                        p.Rebuild();
                    }, 8f);
                button.Rt.At(12f + (int)grade % 3 * 104f, 55f + (int)grade / 3 * 37f, 98f, 33f);
                button.SetEnabled(count > 0);
            }

            var bg = UIK.Panel(p.Body, Pal.Hex("f3e2c2"), Pal.Hex("d8bd8f"), 10f, 2f, "SalvageList");
            LK.Outer(bg).Fill(12f, 132f, 12f, 141f);
            var content = UIK.VScroll(bg.transform, out var sr, 2f, new RectOffset(8, 8, 6, 6));
            LK.RT(sr).Fill(2f, 2f, 2f, 2f);
            if (plan.Count == 0)
                LK.Txt(LK.Row(content, 40f), all.Count == 0 ? "분해할 중복 장비가 없습니다." : "분해할 등급을 선택하세요.", 12, LK.Brown)
                    .rectTransform.Fill();
            foreach (var group in plan.Groups.OrderByDescending(g => GradeUtil.Parse(DB.Equips[g.Key].GradeType)).ThenBy(g => g.Key))
            {
                var gear = DB.Equips[group.Key];
                var grade = GradeUtil.Parse(gear.GradeType);
                var line = LK.Row(content, 23f);
                LK.Txt(line, GradeUtil.Ko(grade), 11, LK.GradeInk(grade), TextAnchor.MiddleLeft)
                    .rectTransform.At(0f, 0f, 40f, 23f);
                LK.Txt(line, $"{DB.Text(gear.NameKey)} ×{group.Count()}", 11, LK.Brown, TextAnchor.MiddleLeft)
                    .rectTransform.At(40f, 0f, 144f, 23f);
                var key = Outgame.EquipScrollKey(gear);
                long amount = (long)group.Count() * DB.RuleInt("SalvageScroll_" + gear.GradeType);
                LK.Txt(line, $"{DB.ItemName(key)} +{LK.Num(amount)}", 10, LK.Brown, TextAnchor.MiddleRight)
                    .rectTransform.At(178f, 0f, 106f, 23f);
            }
            long total = plan.Scrolls.Values.Sum();
            var caption = LK.Txt(p.Body, $"장비 {plan.Count}개 분해 시 주문서 {LK.Num(total)}장 획득", 13, LK.Brown);
            caption.rectTransform.BottomBand(110f, 24f, 10f, 10f);
            var rewards = plan.Scrolls.OrderBy(x => x.Key).Select(x => $"{DB.ItemName(x.Key)} +{LK.Num(x.Value)}").ToList();
            var lines = string.Join("    ", rewards.Take(2));
            if (rewards.Count > 2) lines += "\n" + string.Join("    ", rewards.Skip(2));
            LK.Txt(p.Body, lines, 11, LK.BrownSoft).rectTransform.BottomBand(70f, 38f, 10f, 10f);
            var close = UIK.Button(p.Body, "취소", Pal.Gray, Pal.GrayDark, 16, p.Close);
            close.Rt.AtBottom(-77f, 12f, 142f, 46f);
            var ok = UIK.Button(p.Body, "분해하기", Pal.Gold, Pal.GoldDark, 16, () =>
            {
                LK.Confirm("분해 확인", $"선택한 장비 {plan.Count}개를 분해해\n주문서 {LK.Num(total)}장을 받습니다.\n분해한 장비는 복구할 수 없습니다.", "분해 확정",
                    Pal.Red, Pal.RedDark, () =>
                    {
                        if (!Outgame.TrySalvage(plan, out var error))
                        {
                            p.Rebuild();
                            GameRoot.I.Toast(error);
                            return;
                        }
                        p.Close();
                        LK.ShowGrowth("장비 분해", SpriteLib.Icon("Scroll"), $"주문서 {LK.Num(total)}장 획득", lines);
                    });
            });
            ok.Rt.AtBottom(77f, 12f, 142f, 46f);
            ok.SetEnabled(plan.Count > 0);
        }
    }
}
