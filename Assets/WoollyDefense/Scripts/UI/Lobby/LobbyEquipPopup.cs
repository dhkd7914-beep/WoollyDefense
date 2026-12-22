using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>장비 상세 · 슬롯 장비 고르기 · 일괄 머지 팝업 (UI 기획서 p.08 · p.27).</summary>
    public static class LobbyEquipPopup
    {
        // ------------------------------------------------------------------ 장비 상세

        public static void Show(int uid)
        {
            if (Outgame.EquipByUid(uid) == null) return;
            LobbyPopup.Show(null, 316f, 376f, p => Build(p, uid));
        }

        static void Build(LobbyPopup p, int uid)
        {
            var e = Outgame.EquipByUid(uid);
            if (e == null) { p.Close(); return; }
            var r = Outgame.Row(e);
            var g = GradeUtil.Parse(r.GradeType);
            var gc = Pal.Grade(g);
            string name = DB.Text(r.NameKey);
            p.SetRibbon($"{GradeUtil.Ko(g)} · {name}", gc, Color.Lerp(gc, Color.black, 0.35f));
            var slot = Outgame.SlotOf(r);
            bool equipped = Outgame.IsEquipped(e);
            var current = Outgame.Equipped(slot);
            var changes = !equipped && current != null && Outgame.SlotUnlocked(slot) ? Compare(current, e) : null;
            float comparisonHeight = changes == null ? 0f : 22f + changes.Count * 17f;
            p.Resize(382f + comparisonHeight);
            if (changes != null)
            {
                var comparison = UIK.Box(p.Body, Pal.Hex("efe2c4"), 8f, "Comparison");
                comparison.rectTransform.AtBottom(0f, 52f, 282f, comparisonHeight);
                LK.Txt(comparison.transform, "현재 장비 → 교체 후", 11, LK.BrownSoft, TextAnchor.MiddleLeft).rectTransform.TopBand(2f, 16f, 8f, 8f);
                LK.Txt(comparison.transform, string.Join("\n", changes), 11, LK.Brown, TextAnchor.MiddleLeft).rectTransform.Fill(8f, 18f, 8f, 2f);
            }
            var content = UIK.VScroll(p.Body, out var scroll, 0f);
            LK.RT(scroll).Fill(0f, 0f, 0f, 55f + comparisonHeight);
            var b = UIK.Node("EquipmentDetails", content);
            UIK.Layout(b, 322f);

            // 아이콘 + 등급 (색약 대응: 등급 이름 항상 표시)
            var tile = LK.EquipTile(b, e, 78f, null, false);
            tile.At(18f, 30f, 78f, 78f);
            var gchip = UIK.Box(b, gc, 7f, "Grade");
            gchip.rectTransform.At(18f, 112f, 78f, 17f);
            LK.Txt(gchip.transform, GradeUtil.Ko(g) + " 등급", 10, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();

            string stat = r.MainOptions.Length > 0 ? r.MainOptions[0] : "";
            string apply = r.MainOptionApplyTypes.Length > 0 ? r.MainOptionApplyTypes[0] : "Add";
            float v = Outgame.EquipMainValue(e);
            bool maxLv = e.Level >= r.MaxLevel;

            LK.Txt(b, LK.SlotKo(slot) + (equipped ? " · 장착 중" : ""), 10.5f, LK.BrownSoft, TextAnchor.MiddleLeft).rectTransform.At(110f, 32f, 190f, 16f);
            var main = LK.Txt(b, $"{Outgame.StatLabel(stat)} {Outgame.FormatStat(stat, apply, v)}", 19, LK.Brown, TextAnchor.MiddleLeft);
            main.rectTransform.At(110f, 50f, 192f, 28f);
            main.OneLine();
            if (UIFx.Is("Enhance:" + uid))
            {
                // 강화 — 장비 칸 뒤로 빛이 번지고, 오른 능력치가 톡 커진다
                UIFx.Burst(tile, new Color(0.55f, 1f, 0.55f, 0.8f), 130f, 0.5f);
                UIK.Pop(tile, 0.86f, 0.28f);
                ForgeUi.Play(tile, UiCue.Temper, 106f, delay: .04f);
                UIFx.Sparkle(tile, 6, 52f, 0.04f);
                UIK.Pop(main.transform, 1.25f, 0.3f, 0.06f);
            }
            string next = maxLv ? "최대 레벨" : "다음 레벨 " + Outgame.FormatStat(stat, apply, Outgame.LobbyMainValue(r, e.Level + 1) - Outgame.LobbyMainValue(r, e.Level));
            LK.Txt(b, $"Lv.{e.Level} / {r.MaxLevel} · {next}", 10.5f, LK.BrownSoft, TextAnchor.MiddleLeft).rectTransform.At(110f, 80f, 192f, 16f);
            if (r.MainOptions.Length > 1)
            {
                var sub = new List<string>();
                for (int i = 1; i < r.MainOptions.Length; i++)
                    sub.Add($"{Outgame.StatLabel(r.MainOptions[i])} {Outgame.FormatStat(r.MainOptions[i], i < r.MainOptionApplyTypes.Length ? r.MainOptionApplyTypes[i] : "Add", Outgame.EquipMainValue(e, i))}");
                LK.Txt(b, string.Join(" · ", sub), 10, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(110f, 97f, 192f, 14f);
            }

            // 장비 스킬 (영웅 등급부터)
            bool hasSkill = !string.IsNullOrEmpty(r.EquipSkill);
            var box = UIK.Panel(b, Pal.Hex("f3e2c2"), Pal.Hex("d8bd8f"), 10f, 2f, "Skill");
            LK.Outer(box).At(14f, 136f, 282f, 58f);
            var sk = LK.Txt(box.transform, hasSkill ? "장비 스킬 · " + GradeUtil.Ko(g) : "장비 스킬", 10, hasSkill ? LK.GradeInk(g) : LK.BrownSoft, TextAnchor.MiddleLeft);
            sk.rectTransform.TopBand(4f, 14f, 10f, 10f);
            var sd = LK.Txt(box.transform, hasSkill ? LK.StripTag(DB.Text(r.DescKey)) : "영웅 등급부터 장비 스킬이 열립니다", 11, hasSkill ? LK.Brown : LK.BrownSoft, TextAnchor.UpperLeft);
            sd.rectTransform.Fill(10f, 20f, 10f, 2f);

            // 다음 등급 미리보기
            var rule = Outgame.MergeRule(e);
            EquipRow nextRow = null;
            if (rule != null) DB.EquipByFamilyGrade.TryGetValue(r.FamilyKey + "|" + rule.ToGrade, out nextRow);
            string preview;
            if (nextRow != null)
            {
                var ng = GradeUtil.Parse(nextRow.GradeType);
                int keepLv = Outgame.MergeLevel(e, Outgame.MergeMaterials(e), nextRow);
                preview = $"다음 등급 {LK.C(GradeUtil.Ko(ng), LK.GradeInk(ng))}: {Outgame.StatLabel(stat)} {Outgame.FormatStat(stat, apply, Outgame.LobbyMainValue(nextRow, keepLv))}";
                if (!string.IsNullOrEmpty(nextRow.EquipSkill)) preview += " · " + LK.StripTag(DB.Text(nextRow.DescKey));
                preview += $"\n같은 장비 {rule.NeedSameCount}개를 모으면 다음 등급으로 머지됩니다";
            }
            else preview = "최고 등급 장비입니다";
            var pv = LK.Txt(b, preview, 10, LK.BrownSoft, TextAnchor.UpperLeft);
            pv.rectTransform.At(16f, 198f, 280f, 42f);

            // 필요 재료
            LK.Txt(b, "필요 재료", 11, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(16f, 244f, 90f, 20f);
            var cost = Outgame.EnhanceCost(e);
            if (!maxLv && cost.Count > 0)
            {
                var cr = LK.CostRow(b, cost, 11, LK.Brown, LK.RedText, false, true);
                cr.AtRight(16f, 254f, 0f, 20f);
            }
            else LK.Txt(b, "—", 11, LK.BrownSoft, TextAnchor.MiddleRight).rectTransform.At(150f, 244f, 146f, 20f);

            // 강화 / 머지
            var en = UIK.Button(b, maxLv ? "최대 레벨" : "강화", Pal.Green, Pal.GreenDark, 17, () =>
            {
                var ee = Outgame.EquipByUid(uid);
                bool enhanced = false;
                if (ee != null) UIFx.With("Enhance:" + uid, () => enhanced = Outgame.Enhance(ee));
                if (enhanced) GameRoot.I.Toast($"{Outgame.StatLabel(stat)} {Outgame.FormatStat(stat, apply, v)} → {Outgame.FormatStat(stat, apply, Outgame.EquipMainValue(ee))}", icon: LK.ItemSprite(r.Key));
            });
            en.Rt.At(14f, 272f, 136f, 48f);
            en.SetEnabled(!maxLv && Outgame.CanEnhance(e));

            UIButton mg;
            if (rule != null && nextRow != null)
            {
                int have = Mathf.Min(rule.NeedSameCount, 1 + Outgame.MergeMaterials(e).Count);
                var mcost = new List<(string key, long n)> { ("Gold", rule.GoldCost) };
                string mergeLabel = have == rule.NeedSameCount ? $"{GradeUtil.Ko(nextRow.GradeType)} Lv.{Outgame.MergeLevel(e, Outgame.MergeMaterials(e), nextRow)} 획득" : $"머지 {have}/{rule.NeedSameCount}";
                mg = LK.CostButton(b, mergeLabel, mcost, Pal.Orange, Pal.OrangeDark, () =>
                {
                    var ee = Outgame.EquipByUid(uid);
                    if (ee == null) return;
                    string from = GradeUtil.Ko(Outgame.Row(ee).GradeType);
                    var res = Outgame.Merge(ee);
                    if (res != null)
                    {
                        var result = Outgame.Row(res);
                        LK.ShowGrowth("장비 머지", LK.ItemSprite(result.Key), DB.Text(result.NameKey), $"{from} → {GradeUtil.Ko(result.GradeType)} Lv.{res.Level}",
                            absorb: rule.NeedSameCount, absorbSprite: LK.ItemSprite(r.Key), grade: GradeUtil.Parse(result.GradeType));
                    }
                }, 14f);
                mg.SetEnabled(Outgame.CanMerge(e));
            }
            else
            {
                mg = UIK.Button(b, "최고 등급", Pal.Gray, Pal.GrayDark, 15, null);
                mg.SetEnabled(false);
            }
            mg.Rt.At(160f, 272f, 136f, 48f);

            // 장착 · 해제
            if (equipped)
            {
                var un = UIK.Button(p.Body, "장착 해제", Pal.Gray, Pal.GrayDark, 13, () =>
                {
                    Outgame.Unequip(slot);
                    p.Close();
                    GameRoot.I.Toast($"{name} 장착 해제", icon: LK.ItemSprite(r.Key));
                }, 10f);
                un.Rt.AtBottom(0f, 10f, 150f, 36f);
            }
            else if (!Outgame.SlotUnlocked(slot))
            {
                var lk = UIK.Button(p.Body, $"계정 Lv.{Outgame.SlotUnlockLevel(slot)}에 열림", Pal.Gray, Pal.GrayDark, 13, null, 10f);
                lk.Rt.AtBottom(0f, 10f, 200f, 36f);
                lk.SetEnabled(false);
            }
            else
            {
                bool swap = Outgame.Equipped(slot) != null;
                var eq = UIK.Button(p.Body, swap ? "교체" : "장착", Pal.Blue, Pal.BlueDark, 15, () =>
                {
                    var ee = Outgame.EquipByUid(uid);
                    if (ee == null) return;
                    Outgame.Equip(ee);
                    p.Close();
                    GameRoot.I.Toast($"{DB.Text(Outgame.Row(ee).NameKey)} 장착", icon: LK.ItemSprite(r.Key));
                }, 10f);
                eq.Rt.AtBottom(0f, 10f, 180f, 38f);
            }
        }

        static List<string> Compare(EquipSave current, EquipSave next)
        {
            var lines = new List<string>();
            Dictionary<(string stat, string apply), float> Values(EquipSave item)
            {
                var row = Outgame.Row(item);
                var result = new Dictionary<(string, string), float>();
                for (int i = 0; i < row.MainOptions.Length; i++)
                {
                    var key = (row.MainOptions[i], i < row.MainOptionApplyTypes.Length ? row.MainOptionApplyTypes[i] : "Add");
                    result.TryGetValue(key, out float value);
                    result[key] = value + Outgame.EquipMainValue(item, i);
                }
                return result;
            }
            int power = Outgame.Power(), nextPower = Outgame.PowerWithEquip(next);
            if (power != nextPower) lines.Add($"전투력  {LK.Num(power)} → {LK.Num(nextPower)}");
            var before = Values(current);
            var after = Values(next);
            foreach (var key in before.Keys.Union(after.Keys))
            {
                before.TryGetValue(key, out float oldValue);
                after.TryGetValue(key, out float newValue);
                if (!Mathf.Approximately(oldValue, newValue))
                    lines.Add($"{Outgame.StatLabel(key.stat)}  {Outgame.FormatStat(key.stat, key.apply, oldValue)} → {Outgame.FormatStat(key.stat, key.apply, newValue)}");
            }
            string oldSkill = Outgame.Row(current).EquipSkill, newSkill = Outgame.Row(next).EquipSkill;
            if (oldSkill != newSkill)
            {
                if (!string.IsNullOrEmpty(oldSkill) && DB.Skills.TryGetValue(oldSkill, out var removed)) lines.Add($"기술 해제 · {DB.Text(removed.NameKey)}");
                if (!string.IsNullOrEmpty(newSkill) && DB.Skills.TryGetValue(newSkill, out var added)) lines.Add($"기술 획득 · {DB.Text(added.NameKey)}");
            }
            if (lines.Count == 0) lines.Add("능력치와 장비 기술 동일");
            return lines;
        }

        // ------------------------------------------------------------------ 빈 슬롯 → 보관함에서 고르기

        public static void ShowPicker(EquipSlot s)
        {
            var items = Outgame.P.Equips.Where(e => Outgame.SlotOf(Outgame.Row(e)) == s).ToList();
            if (items.Count == 0)
            {
                GameRoot.I.Toast($"보관함에 {LK.SlotKo(s)}가 없습니다 — 상점에서 장비 상자를 열어 보세요");
                return;
            }
            int rows = (items.Count + 4) / 5;
            LobbyPopup.Show($"{LK.SlotKo(s)} 선택", 330f, 150f + rows * 66f, p =>
            {
                var list = Outgame.P.Equips.Where(e => Outgame.SlotOf(Outgame.Row(e)) == s)
                                  .OrderByDescending(e => (int)GradeUtil.Parse(Outgame.Row(e).GradeType))
                                  .ThenByDescending(e => e.Level).ToList();
                var cap = LK.Txt(p.Body, "장착할 장비를 고르세요", 11, LK.BrownSoft);
                cap.rectTransform.TopBand(30f, 16f, 10f, 10f);
                var content = UIK.VScroll(p.Body, out var sr, 0f, new RectOffset(6, 6, 6, 6));
                LK.RT(sr).Fill(8f, 50f, 8f, 66f);
                var grid = LK.Grid(content, 5, new Vector2(54f, 54f), new Vector2(8f, 12f));
                foreach (var e in list)
                {
                    int uid = e.Uid;
                    LK.EquipTile(grid.transform, e, 54f, () =>
                    {
                        p.Close();
                        Show(uid);
                    });
                }
                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 15, p.Close);
                close.Rt.AtBottom(0f, 12f, 140f, 44f);
            });
        }

        // ------------------------------------------------------------------ 일괄 머지 (미리보기 1회 → 실행)

        public static void ShowBulk()
        {
            var log = Outgame.BulkMerge(true, out long gold);
            if (log.Count == 0)
            {
                GameRoot.I.Toast("머지할 수 있는 장비가 없습니다 (장착 중인 장비 제외)");
                return;
            }
            float h = 214f + Mathf.Min(log.Count, 10) * 22f;
            var popup = LobbyPopup.Show("일괄 머지", 304f, h, p =>
            {
                var cap = LK.Txt(p.Body, "장착 중인 장비는 빼고, 낮은 등급부터 모두 머지합니다", 10, LK.BrownSoft);
                cap.rectTransform.TopBand(30f, 28f, 12f, 12f);

                var listBg = UIK.Panel(p.Body, Pal.Hex("f3e2c2"), Pal.Hex("d8bd8f"), 10f, 2f, "List");
                LK.Outer(listBg).Fill(12f, 60f, 12f, 112f);
                var content = UIK.VScroll(listBg.transform, out var sr, 2f, new RectOffset(10, 10, 6, 6));
                LK.RT(sr).Fill(2f, 2f, 2f, 2f);
                foreach (var line in log)
                {
                    var row = LK.Row(content, 20f);
                    LK.Txt(row, ColorizeMergeLine(line), 11, LK.Brown, TextAnchor.MiddleLeft).rectTransform.Fill();
                }

                bool enough = Outgame.P.Gold >= gold;
                var gr = LK.HRow(p.Body, 4f);
                LK.RowText(gr, $"{log.Count}회 머지 · 필요 골드", 11, LK.Brown);
                LK.RowIcon(gr, SpriteLib.Icon("Coin"), 15f);
                LK.RowText(gr, LK.Num(gold), 12, enough ? LK.Brown : LK.RedText);
                gr.AtAnchor(0.5f, 0f, 0f, 92f, 0f, 20f);
                if (!enough)
                {
                    var warn = LK.Txt(p.Body, "골드가 부족하면 가능한 만큼만 머지됩니다", 9.5f, LK.RedText);
                    warn.rectTransform.BottomBand(66f, 14f, 10f, 10f);
                }

                var no = UIK.Button(p.Body, "취소", Pal.Gray, Pal.GrayDark, 16, p.Close);
                no.Rt.AtBottom(-70f, 12f, 124f, 46f);
                var ok = UIK.Button(p.Body, "머지", Pal.Green, Pal.GreenDark, 17, () =>
                {
                    p.Close();
                    var done = Outgame.BulkMerge(false, out _);
                    if (done.Count > 0) LK.ShowGrowth("일괄 머지", SpriteLib.Icon("Hammer"), $"{done.Count}회 머지 완료", ColorizeMergeLine(done[done.Count - 1]), absorb: Mathf.Clamp(done.Count + 2, 3, 6), absorbSprite: SpriteLib.Icon("Hammer"));
                    else GameRoot.I.Toast("골드가 부족해 머지하지 못했습니다");
                });
                ok.Rt.AtBottom(70f, 12f, 124f, 46f);
            });
            popup.Live = false;
        }

        /// <summary>"나무 검 일반 → 고급" 의 등급 이름에 등급 색을 입힌다.</summary>
        static string ColorizeMergeLine(string line)
        {
            var parts = line.Split(' ');
            for (int i = 0; i < parts.Length; i++)
                if (LK.TryGradeFromKo(parts[i], out var g)) parts[i] = LK.C(parts[i], LK.GradeInk(g));
            return string.Join(" ", parts);
        }
    }
}
