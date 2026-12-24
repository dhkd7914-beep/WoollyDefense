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
    /// <summary>
    /// 램 정보 팝업 (v0.8 — 이전 프로젝트 '캐릭터 정보 팝업' 명세).
    /// 이름 · 레벨 · 등급 · 고유 기술 요약 (i = 상세) · 능력치 · 레벨 성장 목록 (활성 / 잠김, 마지막 활성 칸이 가운데)
    /// · 레벨업 재화 (보유 중복 / 필요, 골드 — 충족 초록 #b7ff3a · 부족 흰색) · 레벨업 버튼 (부족하면 회색 + 토스트) · 편성하기.
    /// 아직 없는 램은 재화 · 버튼 대신 '아직 획득하지 않은 램입니다.'
    /// </summary>
    public static class LobbyLamPopup
    {
        const float RowH = 30f, RowGap = 4f;

        class State { public int ShownLevel; public int PopLevel; }

        public static LobbyPopup Show(string unitKey, Action<string> onDeck)
        {
            var st = new State { ShownLevel = Outgame.MinionLevel(unitKey) };
            LobbyPopup pop = null;
            pop = LobbyPopup.Show(DB.UnitName(unitKey), 336f, 600f, p => Build(p, unitKey, onDeck, st));
            return pop;
        }

        static void Build(LobbyPopup p, string key, Action<string> onDeck, State st)
        {
            var body = p.Body;
            var def = DB.Units[key];
            bool owned = Outgame.MinionOwned(key);
            int lv = Outgame.MinionLevel(key);
            int max = DB.LamMaxLevel(key);
            if (lv > st.ShownLevel) { st.PopLevel = lv; st.ShownLevel = lv; } else st.PopLevel = 0;

            // ---- 머리: 초상 · 등급 · 레벨 · 고유 기술 요약
            var av = LK.Avatar(body, key, 86f, owned ? Pal.Hex("e8f5dc") : Pal.Hex("6d6660"), LobbyMinionPage.GradeColor(key), out var pic);
            av.At(14f, 30f, 86f, 86f);
            if (!owned) pic.color = new Color(0.25f, 0.23f, 0.24f, 1f);

            var chip = UIK.Box(body, LobbyMinionPage.GradeColor(key), 7f, "Grade");
            chip.rectTransform.At(110f, 32f, 50f, 20f);
            LK.Txt(chip.transform, LobbyMinionPage.GradeKo(key), 11f, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
            var lvBox = UIK.Box(body, Pal.Hex("ffd84a"), 7f, "Lv");
            lvBox.rectTransform.At(166f, 32f, 74f, 20f);
            LK.Txt(lvBox.transform, owned ? $"<b>Lv.{lv}</b> / {max}" : "미보유", 11.5f, LK.Brown, TextAnchor.MiddleCenter).rectTransform.Fill();
            if (owned && Outgame.InDeck(key)) LK.Badge(body, "편성 중", Pal.GreenDark, 46f, 18f).At(246f, 33f, 46f, 18f);

            var skill = def.PassiveSkillList.Length > 0 && DB.Skills.TryGetValue(def.PassiveSkillList[0], out var ps) ? ps : null;
            string sName = skill != null ? DB.Text(skill.NameKey, "") : "";
            string sDesc = skill != null ? DB.Text(skill.DescKey, "") : DB.Text(def.DescKey, "기본 공격만 합니다.");
            int tier = owned ? Outgame.MinionSkillTier(key) : 0;
            string tierText = tier > 0 ? LK.C($"  (강화 {tier}단계 · 위력 +{(Outgame.SkillTierPower(tier) - 1f) * 100f:0}%)", LK.GreenText) : "";
            var desc = LK.Txt(body, (string.IsNullOrEmpty(sName) ? "" : $"<b>{sName}</b>{tierText}\n") + LK.CleanDesc(sDesc), 10.5f, LK.Brown, TextAnchor.UpperLeft);
            desc.rectTransform.At(110f, 56f, 184f, 62f);
            desc.resizeTextForBestFit = true;
            desc.resizeTextMinSize = 8;
            desc.resizeTextMaxSize = 11;
            var info = UIK.Box(body, Pal.Hex("8a6a4e"), 11f, "Info");
            info.rectTransform.At(298f, 56f, 22f, 22f);
            LK.Txt(info.transform, "i", 13f, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
            UIK.Hit(info.rectTransform, () => ShowSkillDetail(key));

            // ---- 능력치 (현재 레벨 · 1성 기준)
            var stats = UIK.Panel(body, Pal.Hex("efe0c4"), Pal.Hex("c9b28c"), 10f, 2f, "Stats");
            LK.Outer(stats).At(12f, 124f, 312f, 44f);
            float atk = def.Attack * (1f + (owned ? Outgame.MinionLevelBonus(key) : 0f));
            bool repair = def.TargetPriority == "Barricade";
            Stat(stats.transform, 0, repair ? "Hammer" : "Sword", repair ? "수리량" : "공격력", atk.ToString("0.#"));
            Stat(stats.transform, 1, "Speed", "공격 속도", (def.AttackSpeed / 10000f).ToString("0.##") + "/초");
            Stat(stats.transform, 2, "Battle", "사거리", (def.AttackRange / 10000f).ToString("0.#") + "m");
            Stat(stats.transform, 3, "Star", "치명타", (def.CriticalChance / 100f).ToString("0.#") + "%");

            // ---- 레벨 성장 목록
            float bottomH = owned ? 118f : 92f;
            var holder = UIK.Node("Levels", body);
            holder.Fill(12f, 176f, 12f, bottomH);
            var listBg = UIK.Box(holder, Pal.Hex("5a4130"), 10f, "Bg");
            listBg.rectTransform.Fill();
            var content = UIK.VScroll(holder, out var sr, RowGap, new RectOffset(6, 6, 6, 6));
            LK.RT(sr).Fill();
            RectTransform popRow = null;
            for (int L = 2; L <= max; L++)
            {
                bool active = owned && L <= lv;
                var row = LK.Row(content, RowH, "Lv" + L);
                var face = UIK.Box(row, active ? Pal.Hex("ffd84a") : Pal.Hex("9a7a5c"), 7f, "Face");
                face.rectTransform.Fill();
                var lb = UIK.Box(row, active ? Pal.Hex("fff3b0") : Pal.Hex("6e5440"), 6f, "LvBox");
                lb.rectTransform.At(3f, 3f, 46f, RowH - 6f);
                LK.Txt(lb.transform, "Lv." + L, 10.5f, active ? LK.Brown : Color.white, TextAnchor.MiddleCenter, !active).rectTransform.Fill();
                var t = LK.Txt(row, Outgame.LamLevelText(key, L), 10f, active ? LK.Brown : Pal.Hex("f2e6d6"), TextAnchor.MiddleRight, !active);
                t.rectTransform.Fill(54f, 0f, active ? 8f : 26f, 0f);
                t.OneLine();
                if (!active) UIK.Icon(row, "Lock", 14f).rectTransform.AtAnchor(1f, 0.5f, -13f, 0f, 14f, 14f);
                if (st.PopLevel == L) popRow = row;
            }
            // 스크롤: 마지막 활성 칸이 가운데 · 1개 이하면 맨 위 · 전부 활성이면 맨 아래
            int activeCount = owned ? Mathf.Max(0, lv - 1) : 0;
            int total = Mathf.Max(1, max - 1);
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float contentH = content.rect.height, viewH = holder.rect.height;
            float pos = 1f;
            if (activeCount >= total) pos = 0f;
            else if (activeCount > 1 && contentH > viewH)
            {
                float center = 6f + (activeCount - 1) * (RowH + RowGap) + RowH * 0.5f;
                pos = 1f - Mathf.Clamp01((center - viewH * 0.5f) / (contentH - viewH));
            }
            sr.verticalNormalizedPosition = pos;
            if (popRow != null)
            {
                UIK.Pop(popRow, 0.8f, 0.3f);
                GrowthFx.Lam(pic, av, lvBox.transform, popRow);
                // 줄 바탕(Face)을 깜빡이면 Flash 가 끝에 꺼 버려 바탕이 사라진다 — 위에 덮는 깜빡임 전용 이미지를 따로 둔다
                var flash = UIK.Box(popRow, Color.white, 7f, "Flash");
                flash.rectTransform.Fill();
                UIK.Flash(flash, Color.white, 0.35f);
            }

            // ---- 아래: 재화 · 버튼
            var close = UIK.Button(body, "닫기", Pal.Gray, Pal.GrayDark, 14, p.Close);
            if (!owned)
            {
                var none = LK.Txt(body, "<b>아직 획득하지 않은 램입니다.</b>", 14, LK.Brown, TextAnchor.MiddleCenter);
                none.rectTransform.AtBottom(0f, 58f, 300f, 24f);
                var sub = LK.Txt(body, "상점의 '수비대 모집'에서 얻을 수 있어요", 10, LK.BrownSoft, TextAnchor.MiddleCenter);
                sub.rectTransform.AtBottom(0f, 40f, 300f, 16f);
                close.Rt.AtBottom(0f, 2f, 120f, 36f);
                return;
            }

            bool maxed = lv >= max;
            string cardKey = Outgame.MinionCardKey(key);
            long have = Outgame.Count(cardKey);
            var cost = Outgame.MinionLevelCost(key);
            long need = cost.Where(c => c.key == cardKey).Select(c => c.n).FirstOrDefault();
            long gold = cost.Where(c => c.key == "Gold").Select(c => c.n).FirstOrDefault();
            var pill = UIK.Box(body, Pal.Hex("3a2f28"), 12f, "Cost");
            pill.rectTransform.AtBottom(0f, 60f, 250f, 28f);
            var cr = LK.HRow(pill.transform, 4f);
            LK.RowIcon(cr, SpriteLib.Portrait(key), 22f);
            LK.RowText(cr, maxed ? $"보유 {have}" : $"{have}/{need}", 13f, !maxed && have >= need ? LobbyMinionPage.EnoughGreen : Color.white, true);
            if (!maxed)
            {
                LK.RowGap(cr, 14f);
                LK.RowIcon(cr, SpriteLib.Icon("Coin"), 18f);
                LK.RowText(cr, LK.Num(gold), 13f, Outgame.P.Gold >= gold ? LobbyMinionPage.EnoughGreen : Color.white, true);
            }
            else
            {
                LK.RowGap(cr, 10f);
                LK.RowText(cr, "최대 레벨", 12f, Pal.Hex("ffd84a"), true);
            }
            cr.AtCenter(0f, 0f, 0f, 22f);

            close.Rt.AtBottom(-112f, 6f, 76f, 46f);
            bool inDeck = Outgame.InDeck(key);
            var deckBtn = UIK.Button(body, inDeck ? "편성 중" : "편성하기", inDeck ? Pal.Gray : Pal.Blue, inDeck ? Pal.GrayDark : Pal.BlueDark, 15, () =>
            {
                if (inDeck) { GameRoot.I.Toast("이미 편성한 램입니다"); return; }
                p.Close();
                onDeck?.Invoke(key);
            });
            deckBtn.Rt.AtBottom(-16f, 6f, 100f, 46f);

            bool can = Outgame.CanLevelUpMinion(key);
            var up = UIK.Button(body, maxed ? "최대 레벨" : "레벨 업", can ? Pal.Green : Pal.Gray, can ? Pal.GreenDark : Pal.GrayDark, 16, () =>
            {
                if (maxed) { GameRoot.I.Toast("최대 레벨입니다"); return; }
                if (have < need) { GameRoot.I.Toast($"같은 램이 {need - have}마리 더 필요합니다 (수비대 모집)"); return; }
                if (Outgame.P.Gold < gold) { GameRoot.I.Toast("골드가 부족합니다"); return; }
                if (Outgame.LevelUpMinion(key))
                {
                    int nextLevel = Outgame.MinionLevel(key);
                    string change = $"Lv.{lv} → {nextLevel} · {Outgame.LamLevelText(key, nextLevel)}";
                    if (Outgame.MinionSkillTier(key) > tier)
                        LK.ShowGrowth("램 기술 강화", SpriteLib.Portrait(key), DB.UnitName(key), change);
                    else
                    {
                        Sound.Play("LevelUp", 0.65f, 0.25f);
                        GrowthFx.LamNotice(p.Body, change);
                    }
                }
            });
            up.Rt.AtBottom(96f, 6f, 108f, 46f);
        }

        static void Stat(Transform parent, int i, string icon, string label, string value)
        {
            var cell = UIK.Node("Stat" + i, parent);
            cell.anchorMin = new Vector2(i / 4f, 0f);
            cell.anchorMax = new Vector2((i + 1) / 4f, 1f);
            cell.offsetMin = new Vector2(2f, 1f);
            cell.offsetMax = new Vector2(-2f, -1f);
            UIK.Icon(cell, icon, 15f).rectTransform.At(3f, 4f, 15f, 15f);
            LK.Txt(cell, label, 9f, LK.BrownSoft, TextAnchor.MiddleLeft).rectTransform.TopBand(3f, 16f, 20f, 1f);
            LK.Txt(cell, "<b>" + value + "</b>", 13.5f, LK.Brown, TextAnchor.MiddleLeft).rectTransform.TopBand(19f, 18f, 4f, 1f);
        }

        /// <summary>(i) 상세 정보 — 고유 기술 전체 설명 · 강화 단계.</summary>
        static void ShowSkillDetail(string key)
        {
            var def = DB.Units[key];
            int tier = Outgame.MinionOwned(key) ? Outgame.MinionSkillTier(key) : 0;
            var p = LobbyPopup.Show("상세 정보", 300f, 320f, pp =>
            {
                var sb = new System.Text.StringBuilder();
                foreach (var sk in def.PassiveSkillList.Distinct())
                {
                    if (!DB.Skills.TryGetValue(sk, out var s)) continue;
                    string n = DB.Text(s.NameKey, ""), d = LK.CleanDesc(DB.Text(s.DescKey, ""));
                    if (sb.ToString().Contains(d)) continue;
                    sb.Append($"<b>{n}</b>\n{d}\n\n");
                }
                if (sb.Length == 0) sb.Append(LK.CleanDesc(DB.Text(def.DescKey, "고유 기술이 없는 기본 램입니다.")) + "\n\n");
                sb.Append($"강화: Lv3 · 6 · 9 · 12 · 15 마다 {(Battle.LamPower.HasInnate(def) ? "고유 기술 위력" : "카드 기술 위력")} +{(Outgame.SkillTierPower(1) - 1f) * 100f:0}% ({Battle.LamPower.Target(def)})\n");
                sb.Append(tier > 0 ? $"지금 {tier}단계 · 위력 +{(Outgame.SkillTierPower(tier) - 1f) * 100f:0}%" : "아직 강화 전");
                var box = UIK.Panel(pp.Body, Pal.Hex("efe0c4"), Pal.Hex("c9b28c"), 10f, 2f, "Box");
                LK.Outer(box).At(14f, 32f, 272f, 210f);
                var t = LK.Txt(box.transform, sb.ToString(), 11f, LK.Brown, TextAnchor.UpperLeft);
                t.rectTransform.Fill(10f, 8f, 10f, 8f);
                t.resizeTextForBestFit = true;
                t.resizeTextMinSize = 8;
                t.resizeTextMaxSize = 11;
                var close = UIK.Button(pp.Body, "닫기", Pal.Gray, Pal.GrayDark, 14, pp.Close);
                close.Rt.AtBottom(0f, 10f, 120f, 40f);
            });
            p.Live = false;
        }
    }
}
