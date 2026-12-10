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
    /// <summary>영웅 탭 — ‘성장’ (레벨 · 각성 · 훈련) / ‘장비’ (4슬롯 · 보관함) 하위 탭 (UI 기획서 p.27).</summary>
    public class LobbyHeroPage : LobbyPage
    {
        bool _equipTab;
        EquipSlot? _guideSlot;
        public void SelectEquipment(EquipSlot slot)
        {
            _equipTab = true;
            _guideSlot = slot;
        }
        string _view;
        static int _powerBefore = -1;   // 레벨업 직전 전투력 — 다시 그린 숫자가 여기서부터 차오른다

        static readonly Color PanelDark = Pal.Hex("40404d");
        static readonly Color PanelDarkLine = Pal.Hex("302a34");

        public LobbyHeroPage(LobbyScreen l) : base(l) { }

        public override Color Bg => Pal.Hex("655746");

        public override void OnShow()
        {
            _view = Outgame.P.SelectedHero;
        }

        public override void Build(RectTransform root)
        {
            if (string.IsNullOrEmpty(_view) || Outgame.GetHero(_view) == null) _view = Outgame.P.SelectedHero;

            if (_equipTab)
            {
                var glow = UIK.Pic(root, SpriteLib.Fx("Glow"), "Glow");
                glow.color = new Color(1f, 0.82f, 0.58f, 0.09f);
                glow.rectTransform.AtTop(0f, -40f, 360f, 360f);
            }

            var col = LK.Column(root);
            SubTabs(col);
            var area = UIK.Node("Area", col);
            area.Fill(0f, 40f, 0f, 0f);
            if (_equipTab) BuildEquip(area);
            else BuildGrowth(area);
        }

        void SubTabs(RectTransform col)
        {
            var pill = UIK.Box(col, Pal.Hex("3a2e24"), 15f, "SubTabs");
            pill.rectTransform.AtTop(0f, 5f, 156f, 32f);
            for (int i = 0; i < 2; i++)
            {
                bool equip = i == 1;
                bool sel = equip == _equipTab;
                var seg = UIK.Box(pill.transform, sel ? Pal.Gold : new Color(0f, 0f, 0f, 0f), 12f, "Seg");
                seg.rectTransform.AtCenter(equip ? 38f : -38f, 0f, 72f, 25f);
                var t = LK.Txt(seg.transform, equip ? "장비" : "성장", 12, sel ? Pal.Hex("5a3a10") : LK.Lavender);
                t.rectTransform.Fill();
                bool dot = equip ? Outgame.LobbyEquipDot : Outgame.LobbyGrowthDot;
                if (dot && !sel) LK.Dot(seg.rectTransform, -2f, -1f);
                UIK.Hit(seg.rectTransform, () =>
                {
                    if (_equipTab == equip) return;
                    _equipTab = equip;
                    Scroll = null;
                    L.RebuildPage(false);
                });
            }
        }

        // ================================================================== 성장

        void BuildGrowth(RectTransform area)
        {
            var content = UIK.VScroll(area, out var sr, 8f, new RectOffset(10, 10, 2, 18));
            LK.RT(sr).Fill();
            Scroll = sr;

            HeroSwitcher(content);

            var h = Outgame.GetHero(_view);

            var titleRow = LK.Row(content, 26f);
            string title = h.Unlocked ? $"{DB.UnitName(h.Key)} · {Outgame.HeroTitle(h)}" : DB.UnitName(h.Key);
            LK.Txt(titleRow, title, 17, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();

            var picRow = LK.Row(content, 146f);
            var shadow = UIK.Pic(picRow, SpriteLib.Fx("Glow"), "ContactShadow");
            shadow.preserveAspect = false;
            shadow.color = new Color(0.18f, 0.12f, 0.15f, 0.32f);
            shadow.rectTransform.AtBottom(0f, 5f, 94f, 12f);
            var pic = UIK.Pic(picRow, SpriteLib.Portrait(h.Key), "Hero");
            pic.rectTransform.AtCenter(0f, 12f, 174f, 174f);
            bool leveled = UIFx.Is("HeroLevel:" + h.Key);
            if (leveled)
            {
                // 레벨업 — 초상화가 톡 튀고 뒤로 빛이 번지며 별 조각이 흩어진다
                UIFx.Burst(picRow, new Color(1f, 0.86f, 0.38f, 0.85f), 230f, 0.6f, 0f, 0f, 12f);
                UIK.Pop(pic.rectTransform, 0.84f, 0.32f);
                UIFx.Sparkle(pic.transform, 7, 92f, 0.05f);
            }
            if (!h.Unlocked)
            {
                pic.color = new Color(0.25f, 0.22f, 0.32f, 1f);
                UIK.Icon(picRow, "Lock", 44f).rectTransform.AtTop(0f, 46f, 44f, 44f);
                UnlockBox(content, h);
                return;
            }

            if (h.Key != Outgame.P.SelectedHero)
            {
                var deploy = UIK.Button(picRow, "출전하기", Pal.Green, Pal.GreenDark, 13, () =>
                {
                    Outgame.SelectHero(h.Key);
                    GameRoot.I.Toast($"{DB.UnitName(h.Key)} 출전", icon: SpriteLib.Portrait(h.Key));
                });
                deploy.Rt.AtBottom(100f, 4f, 84f, 36f);
            }

            // 전투력 + 레벨업 시 오르는 양
            int cap = Outgame.HeroLevelCap(h);
            bool hasNext = DB.HeroLevels.ContainsKey(h.Level + 1);
            var powRow = LK.Row(content, 38f);
            var pb = UIK.Box(powRow, new Color(0.08f, 0.06f, 0.12f, 0.85f), 10f, "Power");
            pb.rectTransform.AtTop(0f, 2f, 270f, 36f);
            var prow = LK.HRow(pb.transform, 6f);
            LK.RowIcon(prow, SpriteLib.Icon("Sword"), 22f);
            int power = Outgame.LobbyPowerIfLevel(h, h.Level);
            var powerText = LK.RowText(prow, LK.Num(power), 21, Color.white, true);
            if (leveled && _powerBefore >= 0 && _powerBefore < power)
            {
                UIFx.CountUp(powerText, _powerBefore, power, LK.Num, 0.45f, 0.05f);
                UIK.Pop(pb.transform, 1.1f, 0.3f, 0.05f);
            }
            if (hasNext && h.Level < cap)
            {
                int gain = Outgame.LobbyPowerIfLevel(h, h.Level + 1) - power;
                if (gain > 0) LK.RowText(prow, "▲ " + LK.Num(gain), 13, LK.GreenLight, true);
            }
            prow.AtAnchor(0.5f, 0.5f, 0f, 0f, 0f, 26f);

            // 레벨 바 (다음 각성 레벨)
            var na = Outgame.NextAwaken(h);
            var lvRow = LK.Row(content, 34f);
            LK.Bar(lvRow, (float)h.Level / Mathf.Max(1, cap), Pal.Gold, Pal.Hex("302a34"), 9f).AtTop(0f, 2f, 300f, 11f);
            var lvText = LK.Txt(lvRow, $"Lv.{h.Level} / {cap}", 11, Color.white, TextAnchor.MiddleLeft, true);
            lvText.rectTransform.At(20f, 15f, 150f, 16f);
            if (leveled) UIK.Pop(lvText.transform, 1.6f, 0.3f);
            string right = na != null ? $"Lv.{na.RequireLevel} · {na.Step}성 각성" : (h.Awaken > 0 ? $"{h.Awaken}성 각성 완료" : "");
            LK.Txt(lvRow, right, 10, LK.Lavender, TextAnchor.MiddleRight, true).rectTransform.At(170f, 15f, 150f, 16f);

            // 레벨업 / 각성 버튼
            var btnRow = LK.Row(content, 58f);
            string key = h.Key;
            if (hasNext && h.Level < cap)
            {
                var cost = Outgame.HeroLevelCost(h);
                var b = LK.CostButton(btnRow, "레벨업", cost, Pal.Green, Pal.GreenDark, () =>
                {
                    var hh = Outgame.GetHero(key);
                    if (hh == null || !Outgame.CanLevelUpHero(hh)) return;
                    bool ok = false;
                    _powerBefore = power;
                    UIFx.With("HeroLevel:" + key, () => ok = Outgame.LevelUpHero(hh));
                    _powerBefore = -1;
                    if (ok) GameRoot.I.Toast($"Lv.{hh.Level - 1} → {hh.Level} · 전투력 {LK.Num(power)} → {LK.Num(Outgame.LobbyPowerIfLevel(hh, hh.Level))}", icon: SpriteLib.Portrait(key));
                    else GameRoot.I.Toast("성장을 저장하지 못했습니다. 공간을 확인한 뒤 다시 시도해 주세요.");
                }, 15f, true, ShowMaterialSource);
                b.Rt.AtTop(0f, 2f, 210f, 54f);
                b.SetEnabled(Outgame.CanLevelUpHero(h));
                foreach (var material in cost)
                {
                    long missing = material.n - Outgame.Count(material.key);
                    if (missing <= 0) continue;
                    var row = LK.Row(content, 38f);
                    var source = UIK.Button(row, $"{DB.ItemName(material.key)} {missing:N0} 부족 · 획득처", Pal.Blue, Pal.BlueDark, 12,
                        () => ShowMaterialSource(material.key, missing));
                    source.Rt.AtTop(0f, 0f, 230f, 36f);
                    UIK.Pic(source.Face.transform, LK.ItemSprite(material.key)).rectTransform.At(8f, 5f, 22f, 22f);
                }
            }
            else if (na != null)
            {
                var cost = new List<(string key, long n)> { (Outgame.HeroShardKey(h.Key), na.MaterialsValue) };
                var b = LK.CostButton(btnRow, $"{na.Step}성 각성", cost, Pal.Orange, Pal.OrangeDark, () =>
                {
                    var hh = Outgame.GetHero(key);
                    if (hh != null && Outgame.Awaken(hh)) LK.ShowGrowth("영웅 각성", SpriteLib.Portrait(key), DB.UnitName(key), $"{hh.Awaken - 1}성 → {hh.Awaken}성 · 레벨 상한 {cap} → {Outgame.HeroLevelCap(hh)}", stars: hh.Awaken);
                }, 15f, true);
                b.Rt.AtTop(0f, 2f, 210f, 54f);
                b.SetEnabled(Outgame.CanAwaken(h));
            }
            else
            {
                var b = UIK.Button(btnRow, "최대 레벨", Pal.Gray, Pal.GrayDark, 16, null);
                b.Rt.AtTop(0f, 2f, 210f, 50f);
                b.SetEnabled(false);
            }

            // 고유 능력
            if (DB.HeroAbilityByHero.TryGetValue(h.Key, out var ab))
            {
                var abRow = LK.Row(content, 96f);
                var abp = UIK.Panel(abRow, Pal.CardCream, Pal.CardCreamLine, 12f, 2.5f, "Ability");
                LK.Outer(abp).AtTop(0f, 0f, 330f, 94f);
                // 각성 단계 = 능력 레벨 (Lv.1~4) — 지금 수치와 다음 각성 수치 (아웃게임 기획서 p.14~15)
                int abLv = Mathf.Clamp(1 + h.Awaken, 1, 4);
                var cur = DB.AbilityLevel(ab.Key, abLv);
                var nxt = abLv < 4 ? DB.AbilityLevel(ab.Key, abLv + 1) : null;
                string Val(HeroAbilityLevelRow r) => r == null ? "" : ab.ValueApplyType == "Rate" ? $"{r.Value / 100f:0.#}%" : $"{r.Value:N0}";
                string Line(HeroAbilityLevelRow r)
                {
                    if (r == null) return "";
                    switch (ab.AbilityType)
                    {
                        case "CheerMushroom": return $"응원 주기 {r.Cooltime:0.#}초 · 공격력·공속 +{Val(r)}";
                        case "SoulCall": return $"소환 지속 {r.Value}초 · 최대 {ab.MaxCount}마리";
                        case "BloodDaggers": return $"흡혈 {Val(r)} · 최대 {ab.MaxCount}타깃";
                        case "FrostShatter": return $"빙결 주기 {r.Cooltime:0.#}초 · 추가 피해 {Val(r)}";
                        default: return $"쿨타임 {r.Cooltime:0.#}초 · 효과 {Val(r)}";
                    }
                }
                var at = LK.Txt(abp.transform, $"고유 능력 · {DB.Text(ab.Key + "_Name", "능력")}  <color=#7a4fb8>Lv.{abLv}</color>", 11, LK.GradePurple, TextAnchor.MiddleLeft);
                at.rectTransform.TopBand(6f, 16f, 12f, 12f);
                var ad = UIK.BodyLabel(abp.transform, LK.CleanDesc(DB.Text(ab.DescKey)) + (abLv > 1 ? " (Lv.1 기준)" : ""), 11f, LK.Brown, TextAnchor.UpperLeft);
                ad.rectTransform.Fill(12f, 24f, 12f, 34f);
                var stat = LK.Txt(abp.transform, Line(cur) + (nxt != null ? $"\n<color=#8a6a4f>다음 각성 Lv.{abLv + 1}: {Line(nxt)}</color>" : "\n<color=#8a6a4f>최대 레벨</color>"), 9.5f, LK.Brown, TextAnchor.LowerLeft);
                stat.rectTransform.Fill(12f, 58f, 12f, 5f);
            }

            // 훈련 카드 3장
            var trRow = LK.Row(content, 156f);
            for (int i = 0; i < DB.HeroTrainings.Count && i < 3; i++)
                TrainCard(trRow, h, DB.HeroTrainings[i], (i - 1) * 110f);

            var note = LK.Row(content, 20f);
            LK.Txt(note, "레벨업 · 훈련으로 영웅 기본 스탯이 영구적으로 오릅니다", 10, LK.Lavender).rectTransform.Fill();
        }

        void ShowMaterialSource(string key, long missing)
        {
            LobbyPopup.Show("재료 획득처", 304f, 224f, p =>
            {
                LK.Txt(p.Body, $"{DB.ItemName(key)} · {missing:N0} 부족", 15, LK.Brown).rectTransform.TopBand(30f, 22f);
                var stage = DB.StageList.Where(Outgame.StageUnlocked)
                    .OrderByDescending(s => s.Key == Outgame.P.SelectedStage)
                    .FirstOrDefault(s => DB.RewardGroup(s.ClearReward).Any(r => r.ContentKey == key && r.GrantType != "Random"));
                if (stage != null)
                {
                    var amount = DB.RewardGroup(stage.ClearReward).Where(r => r.ContentKey == key && r.GrantType != "Random").Sum(r => r.Amount);
                    UIK.Button(p.Body, $"{DB.Text(stage.NameKey)} 클리어 · {amount:N0}개", Pal.Green, Pal.GreenDark, 13, () =>
                    {
                        Outgame.P.SelectedStage = stage.Key;
                        Outgame.Commit();
                        p.Close();
                        L.ShowTab(LobbyScreen.Tab.Adventure);
                    }).Rt.AtTop(0f, 63f, 260f, 40f);
                }
                var product = DB.ShopProducts.FirstOrDefault(s => s.RewardKey == key && Outgame.CanBuy(s, out _));
                if (product != null)
                    UIK.Button(p.Body, $"상점 · {DB.Text(product.ProductNameKey)}", Pal.Blue, Pal.BlueDark, 13, () =>
                    {
                        p.Close();
                        L.ShowTab(LobbyScreen.Tab.Shop);
                    }).Rt.AtTop(0f, 111f, 260f, 40f);
                UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 13, p.Close).Rt.AtBottom(0f, 12f, 110f, 36f);
            });
        }

        void HeroSwitcher(RectTransform content)
        {
            int n = DB.Heroes.Count;
            const int columns = 3;
            const float rowHeight = 66f;
            var row = LK.Row(content, rowHeight * Mathf.CeilToInt(n / (float)columns));
            for (int i = 0; i < n; i++)
            {
                var hr = DB.Heroes[i];
                var hs = Outgame.GetHero(hr.Key);
                if (hs == null) continue;
                bool sel = Outgame.P.SelectedHero == hr.Key;
                bool view = _view == hr.Key;
                var fill = UIK.Panel(row, view ? Pal.Hex("565566") : PanelDark, sel ? Pal.Gold : PanelDarkLine, 12f, sel ? 3f : 2.5f, "Hero");
                var rt = LK.Outer(fill);
                rt.AtTop((i % columns - (Mathf.Min(columns, n - i / columns * columns) - 1) * 0.5f) * 94f, 2f + rowHeight * (i / columns), 86f, 62f);
                var av = LK.Avatar(fill.transform, hr.Key, 38f, Pal.Hex("6a5944"), hs.Unlocked ? Pal.CardCream : Pal.Gray, out var face);
                av.AtTop(0f, 2f, 38f, 38f);
                if (!hs.Unlocked)
                {
                    face.color = new Color(0.4f, 0.4f, 0.45f, 1f);
                    UIK.Icon(av, "Lock", 18f).rectTransform.AtAnchor(1f, 0f, -4f, 6f, 18f, 18f);
                }
                var nm = UIK.BodyLabel(fill.transform, DB.UnitName(hr.Key), 11, hs.Unlocked ? Pal.Cream : LK.Lavender);
                nm.rectTransform.BottomBand(3f, 16f, 3f, 3f);
                nm.OneLine();
                if (sel)
                {
                    var tag = LK.Badge(rt, "출전", Pal.Gold, 30f, 15f);
                    tag.AtAnchor(0f, 1f, 12f, -4f, 30f, 15f);
                }
                string action = !hs.Unlocked && Outgame.CanUnlockHero(hr.Key, out _) ? "해금" : hs.Unlocked && Outgame.CanAwaken(hs) ? "각성" : hs.Unlocked && Outgame.CanLevelUpHero(hs) ? "성장" : "";
                if (action.Length > 0) LK.Badge(rt, action, Pal.GreenDark, 29f, 15f).AtAnchor(1f, 1f, -10f, -4f, 29f, 15f);
                string key = hr.Key;
                UIK.Hit(rt, () => OnHero(key));
            }
        }

        void OnHero(string key)
        {
            _view = key;
            L.RebuildPage();
        }

        void UnlockBox(RectTransform content, HeroSave h)
        {
            var row = LK.Row(content, 150f);
            var p = UIK.Panel(row, Pal.CardCream, Pal.CardCreamLine, 14f, 3f, "Unlock");
            LK.Outer(p).AtTop(0f, 0f, 320f, 146f);
            LK.Txt(p.transform, "해금 조건", 13, LK.Brown).rectTransform.TopBand(8f, 18f, 12f, 12f);
            if (!DB.HeroUnlocks.TryGetValue(h.Key, out var u)) return;

            float y = 30f;
            if (u.UnlockType == "StageClear" && DB.Stages.TryGetValue(u.ConditionKey, out var st))
            {
                bool cleared = Outgame.StageSave(u.ConditionKey).Cleared;
                var t = LK.Txt(p.transform, $"‘{DB.Text(st.NameKey)}’ 클리어  " + (cleared ? LK.C("완료", LK.GreenText) : LK.C("미달성", LK.RedText)),
                               11, LK.Brown, TextAnchor.MiddleLeft);
                t.rectTransform.At(18f, y, 280f, 18f);
                y += 22f;
            }
            if (!string.IsNullOrEmpty(u.MaterialKey) && u.MaterialValue > 0)
            {
                long have = Outgame.Count(u.MaterialKey);
                var t = LK.Txt(p.transform, $"{DB.ItemName(u.MaterialKey)}  {LK.C(have + " / " + u.MaterialValue, have >= u.MaterialValue ? LK.GreenText : LK.RedText)}",
                               11, LK.Brown, TextAnchor.MiddleLeft);
                t.rectTransform.At(18f, y, 280f, 18f);
                LK.Bar(p.transform, (float)have / u.MaterialValue, have >= u.MaterialValue ? Pal.Green : Pal.Blue, Pal.Hex("3a2f28"), 8f).At(18f, y + 20f, 278f, 10f);
                y += 34f;
            }
            string key = h.Key;
            bool can = Outgame.CanUnlockHero(key, out _);
            var b = UIK.Button(p.transform, "해금", Pal.Orange, Pal.OrangeDark, 17, () =>
            {
                if (Outgame.UnlockHero(key))
                {
                    LK.ShowGrowth("영웅 해금", SpriteLib.Portrait(key), DB.UnitName(key), "영웅 상세에서 출전할 수 있습니다.");
                }
            });
            b.Rt.AtBottom(0f, 8f, 150f, 44f);
            b.SetEnabled(can);
            var hint = LK.Row(content, 34f);
            LK.Txt(hint, ShardSourceText(u), 10, LK.Lavender).rectTransform.Fill(6f, 0f, 6f, 0f);
        }

        /// <summary>이 영웅 조각을 실제로 얻을 수 있는 곳 (뽑기 · 상점 · 생존 상자 · 첫 클리어 보상 표에서 찾는다).</summary>
        static string ShardSourceText(HeroUnlockRow u)
        {
            string shard = u.MaterialKey;
            var from = new List<string>();
            if (DB.Stages.TryGetValue(u.ConditionKey ?? "", out var stage) && !Outgame.StageSave(stage.Key).Cleared &&
                DB.RewardGroup(stage.FirstClearReward).Any(r => r.ContentKey == shard)) from.Add($"‘{DB.Text(stage.NameKey)}’ 첫 클리어");
            if (DB.GachaPool.Values.Any(rows => rows.Any(r => r.RewardKey == shard))) from.Add("상점의 영웅 모집");
            if (DB.ShopProducts.Any(p => p.RewardKey == shard)) from.Add("일일 상점");
            if (DB.SurviveRewards.Values.Any(rows => rows.Any(r => DB.RewardGroup(r.RewardKey).Any(x => x.ContentKey == shard)))) from.Add("생존 상자");
            return from.Count == 0 ? "" : "영웅 조각은 " + string.Join(" · ", from) + "에서 얻습니다";
        }

        static string TrainIcon(string stat)
        {
            switch (stat)
            {
                case "MaxHP": return "Heart";
                case "Attack": return "Sword";
                case "CriticalChance": return "Star";
                default: return "Bolt";
            }
        }

        void TrainCard(RectTransform row, HeroSave h, HeroTrainingRow t, float x)
        {
            int lv = Outgame.TrainLevel(h, t.Key);
            var cost = Outgame.TrainCost(h, t.Key);
            bool can = Outgame.CanTrain(h, t, out var reason);
            bool max = lv >= t.MaxLevel || cost == null;

            var card = UIK.Panel(row, Pal.CardCream, Pal.CardCreamLine, 12f, 3f, "Train");
            LK.Outer(card).AtTop(x, 2f, 102f, 152f);
            var chip = UIK.Box(card.transform, Pal.Hex("c7ad86"), 8f, "Lv");
            chip.rectTransform.AtTop(0f, 6f, 50f, 17f);
            LK.Txt(chip.transform, max ? "MAX" : "Lv." + lv, 10, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
            if (UIFx.Is("Train:" + t.Key))
            {
                // 훈련 — 그 카드가 눌렸다 튀고 레벨 칩이 찍힌다
                UIK.Pop(LK.Outer(card), 0.9f, 0.28f);
                UIFx.Stamp(chip.transform, 1.7f, 0.18f);
                UIFx.Sparkle(chip.transform, 5, 40f, 0.12f, size: 11f);
            }

            UIK.Icon(card.transform, TrainIcon(t.StatType), 34f).rectTransform.AtTop(0f, 26f, 34f, 34f);
            var val = LK.Txt(card.transform, Outgame.FormatStat(t.StatType, t.ApplyType, t.ValuePerLevel * lv), 16, LK.GreenText);
            val.rectTransform.AtTop(0f, 61f, 96f, 20f);
            val.OneLine();
            var nm = LK.Txt(card.transform, DB.Text(t.Key + "_Name", Outgame.StatLabel(t.StatType)), 10.5f, LK.Brown);
            nm.rectTransform.AtTop(0f, 81f, 96f, 15f);
            nm.OneLine();
            string per = "레벨당 " + Outgame.FormatStat(t.StatType, t.ApplyType, t.ValuePerLevel);
            var req = LK.Txt(card.transform, per, 8.5f, LK.BrownSoft);
            req.rectTransform.AtTop(0f, 96f, 96f, 12f);

            string key = h.Key;
            UIButton b;
            if (max)
            {
                b = UIK.Button(card.transform, "최대", Pal.Gray, Pal.GrayDark, 12, null, 9f);
                b.SetEnabled(false);
            }
            else if (h.Level < cost.RequireHeroLevel)
            {
                b = UIK.Button(card.transform, $"영웅 Lv.{cost.RequireHeroLevel}", Pal.Gray, Pal.GrayDark, 11, null, 9f);
                b.SetEnabled(false);
                req.text = LK.C($"영웅 Lv.{cost.RequireHeroLevel} 필요", LK.RedText);
            }
            else
            {
                b = LK.IconButton(card.transform, SpriteLib.Icon("Coin"), LK.Num(cost.GoldCost), LK.DarkBtn, LK.DarkBtnBand, () =>
                {
                    var hh = Outgame.GetHero(key);
                    bool trained = false;
                    if (hh != null) UIFx.With("Train:" + t.Key, () => trained = Outgame.Train(hh, t));
                    if (!trained) return;
                    int next = Outgame.TrainLevel(hh, t.Key);
                    string before = Outgame.FormatStat(t.StatType, t.ApplyType, t.ValuePerLevel * lv);
                    string after = Outgame.FormatStat(t.StatType, t.ApplyType, t.ValuePerLevel * next);
                    GameRoot.I.Toast($"{Outgame.StatLabel(t.StatType)} {before} → {after}", icon: SpriteLib.Icon(TrainIcon(t.StatType)));
                    Sound.Play("LevelUp", 0.6f, 0.25f);
                }, 12f);
                b.SetEnabled(can);
                if (!can && reason == "골드 부족") b.Label.color = LK.RedLight;
            }
            b.Rt.AtTop(0f, 112f, 88f, 32f);
        }

        // ================================================================== 장비

        void BuildEquip(RectTransform area)
        {
            var h = Outgame.CurrentHero;
            var pic = UIK.Pic(area, SpriteLib.Portrait(h.Key), "Hero");
            pic.rectTransform.AtTop(0f, 0f, 150f, 150f);

            Slot(area, EquipSlot.Weapon, 24f, 6f);
            Slot(area, EquipSlot.Armor, 24f, 92f);
            Slot(area, EquipSlot.Ring, 278f, 6f);
            Slot(area, EquipSlot.Necklace, 278f, 92f);

            int power = Outgame.Power();
            int equipGain = power - Outgame.LobbyPowerWithoutEquips();
            var pb = UIK.Box(area, new Color(0.08f, 0.06f, 0.12f, 0.85f), 10f, "Power");
            pb.rectTransform.AtTop(0f, 172f, 250f, 32f);
            var prow = LK.HRow(pb.transform, 6f);
            LK.RowIcon(prow, SpriteLib.Icon("Sword"), 20f);
            LK.RowText(prow, LK.Num(power), 19, Color.white, true);
            if (equipGain > 0) LK.RowText(prow, "장비 +" + LK.Num(equipGain), 12, LK.GreenLight, true);
            prow.AtAnchor(0.5f, 0.5f, 0f, 0f, 0f, 24f);

            var equips = Outgame.P.Equips;
            var inv = LK.Txt(area, $"보관함 {LK.C(equips.Count.ToString(), LK.Lavender)}", 14, Color.white, TextAnchor.MiddleLeft, true);
            inv.rectTransform.At(14f, 212f, 160f, 26f);
            var bulk = UIK.Button(area, "일괄 머지", Pal.Green, Pal.GreenDark, 12, LobbyEquipPopup.ShowBulk, 9f);
            bulk.Rt.At(258f, 210f, 92f, 30f);
            if (Outgame.LobbyMergeableKeys(includeEquipped: false).Count > 0) LK.Dot(bulk.Rt, -3f, -3f);

            var panel = UIK.Panel(area, Pal.Hex("433d4b"), PanelDarkLine, 12f, 2.5f, "Inventory");
            LK.Outer(panel).Fill(8f, 246f, 8f, 6f);
            var content = UIK.VScroll(panel.transform, out var sr, 0f, new RectOffset(8, 8, 8, 12));
            LK.RT(sr).Fill(2f, 2f, 2f, 2f);
            Scroll = sr;

            if (equips.Count == 0)
            {
                var empty = LK.Row(content, 80f);
                LK.Txt(empty, "보관함이 비어 있어요\n상점에서 장비 상자를 열어 보세요", 11, LK.Lavender).rectTransform.Fill();
                return;
            }

            var grid = LK.Grid(content, 5, new Vector2(56f, 56f), new Vector2(9.5f, 12f));
            grid.padding = new RectOffset(0, 0, 6, 0);
            var counts = equips.GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.Count());
            var sorted = equips.OrderByDescending(e => (int)GradeUtil.Parse(Outgame.Row(e).GradeType))
                               .ThenBy(e => (int)Outgame.SlotOf(Outgame.Row(e)))
                               .ThenBy(e => e.Key)
                               .ThenByDescending(e => Outgame.IsEquipped(e))
                               .ThenByDescending(e => e.Level)
                               .ToList();
            var shown = new HashSet<string>();
            foreach (var e in sorted)
            {
                int uid = e.Uid;
                var tile = LK.EquipTile(grid.transform, e, 56f, () => LobbyEquipPopup.Show(uid));
                if (shown.Add(e.Key))
                {
                    int n = counts[e.Key];
                    int need = Outgame.LobbyMergeNeed(e);
                    if (n >= 2 && need > 0)
                    {
                        var badge = LK.Badge(tile, $"{Mathf.Min(n, need)}/{need}", n >= need ? Pal.Green : Pal.Hex("5a5470"), 30f, 16f);
                        badge.AtAnchor(1f, 1f, -6f, -1f, 30f, 16f);
                    }
                }
            }
        }

        void Slot(RectTransform area, EquipSlot s, float x, float y)
        {
            bool unlocked = Outgame.SlotUnlocked(s);
            var e = Outgame.Equipped(s);
            RectTransform rt;
            if (e != null && unlocked)
            {
                int uid = e.Uid;
                rt = LK.EquipTile(area, e, 58f, () => LobbyEquipPopup.Show(uid), false);
                rt.At(x, y, 58f, 58f);
                // 장착한 장비로 합성할 수 있으면 (일괄 머지는 장착 장비를 빼므로) 그 칸에 빨간 점 — 탭의 점이 어디를 가리키는지 보이게
                if (Outgame.LobbyMergeableKeys().Contains(e.Key)) LK.Dot(rt, -3f, -3f);
            }
            else
            {
                var f = UIK.Panel(area, PanelDark, PanelDarkLine, 11f, 2.5f, "Slot");
                rt = LK.Outer(f);
                rt.At(x, y, 58f, 58f);
                if (!unlocked)
                {
                    UIK.Icon(f.transform, "Lock", 22f).rectTransform.AtCenter(0f, 6f, 22f, 22f);
                    LK.Txt(f.transform, "Lv." + Outgame.SlotUnlockLevel(s), 10, LK.Lavender, TextAnchor.MiddleCenter, true).rectTransform.BottomBand(4f, 14f);
                    int lv = Outgame.SlotUnlockLevel(s);
                    UIK.Hit(rt, () => GameRoot.I.Toast($"{LK.SlotKo(s)} 칸은 계정 Lv.{lv}에 열립니다"));
                }
                else
                {
                    var ghost = UIK.Icon(f.transform, LK.SlotIconName(s), 30f);
                    ghost.rectTransform.AtCenter(0f, 0f, 30f, 30f);
                    ghost.color = new Color(1f, 1f, 1f, 0.22f);
                    if (Outgame.LobbySlotFillable(s)) LK.Dot(rt, -3f, -3f);
                    UIK.Hit(rt, () => LobbyEquipPopup.ShowPicker(s));
                }
            }
            if (_guideSlot == s)
            {
                UIK.Pop(rt, 0.72f, 0.42f);
                _guideSlot = null;
            }
            var lbl = LK.Txt(area, LK.SlotKo(s), 10.5f, LK.Lavender, TextAnchor.MiddleCenter, true);
            lbl.rectTransform.At(x - 6f, y + 60f, 70f, 15f);
        }
    }
}
