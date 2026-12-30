using System;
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
    /// <summary>
    /// 상점 탭 (UI 기획서 p.29 · 아웃게임 기획서 05장) — 일일 상점 · 스태미나 · 장비 상자 · 수비대 모집 · 광고 보석.
    /// v0.6 BM: 인앱 없음 — 보석은 광고 · 미션 · 스테이지 보상으로 얻는다. 광고 상품은 Ads.ShowRewarded 를 끝까지 본 뒤 지급.
    /// </summary>
    public class LobbyShopPage : LobbyPage
    {
        public LobbyShopPage(LobbyScreen l) : base(l) { }

        public override Color Bg => Pal.Hex("674d38");

        /// <summary>쿨타임이 도는 광고 상품 버튼 — 1초마다 남은 시간을 고친다.</summary>
        static readonly List<(UIButton b, ShopProductRow p)> Cooldowns = new List<(UIButton, ShopProductRow)>();
        float _cdAcc;

        public override void Tick(float dt)
        {
            if (Cooldowns.Count == 0) return;
            _cdAcc += dt;
            if (_cdAcc < 1f) return;
            _cdAcc = 0f;
            bool ended = false;
            foreach (var (b, p) in Cooldowns)
            {
                if (b == null) continue;
                int cd = Ads.CooldownLeft(p.AdPlacementKey);
                if (cd <= 0) ended = true;
                else b.SetText($"{cd / 60:00}:{cd % 60:00}");
            }
            if (ended) L.RebuildPage();
        }

        public override void Build(RectTransform root)
        {
            Cooldowns.Clear();
            var col = LK.Column(root);
            var content = UIK.VScroll(col, out var sr, 10f, new RectOffset(12, 12, 4, 24));
            LK.RT(sr).Fill();
            Scroll = sr;

            var title = LK.Row(content, 36f);
            LK.Txt(title, "상점", 21, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();

            Header(content, "일일 상점", "매일 자정 초기화");
            ProductGrid(content, "Daily");
            Header(content, "스태미나", $"{Outgame.StaminaInterval / 60}분마다 1 회복 · 자연 회복 {Outgame.StaminaNaturalMax}까지");
            ProductGrid(content, "Stamina");
            Header(content, "뽑기", "영웅과 미니언은 같은 상자에서 만나요");
            BoxCard(content, Outgame.RecruitGroup);
            BoxCard(content, Outgame.EquipmentGroup);
            if (Offerwall.Available) Header(content, "보석 받기", "영상은 즉시 · 특별 의뢰는 우편함으로");
            else if (Ads.FreeRewards) Header(content, "무료 보석", "광고 없이 받기 · 매일 자정 초기화");
            else Header(content, "광고 보석", "광고를 끝까지 보면 보석 · 매일 자정 초기화");
            ProductGrid(content, "Gem");
            var note = LK.Row(content, 30f, "GemNote");
            var nt = LK.Txt(note, "보석은 미션 · 스테이지 클리어 · 생존 상자에서도 받을 수 있어요", 10, Pal.Hex("e3c9a8"));
            nt.rectTransform.Fill(4f, 0f, 4f, 0f);
            nt.OneLine();
        }

        static void Header(RectTransform content, string text, string sub)
        {
            var row = LK.Row(content, 30f, "Header");
            LK.Txt(row, text, 15, Color.white, TextAnchor.MiddleLeft, true).rectTransform.At(4f, 2f, 140f, 24f);
            if (!string.IsNullOrEmpty(sub))
            {
                var s = LK.Txt(row, sub, 9.5f, Pal.Hex("e3c9a8"), TextAnchor.MiddleRight);
                s.rectTransform.AtRight(4f, 14f, 196f, 16f);
                s.OneLine();
            }
            var line = UIK.Box(row, new Color(1f, 1f, 1f, 0.15f), 0f, "Line");
            line.rectTransform.BottomBand(0f, 1.5f, 2f, 2f);
        }

        static void ProductGrid(RectTransform content, string tab)
        {
            var items = DB.ShopProducts.Where(p => p.Tab == tab).ToList();
            if (items.Count == 0) return;
            var g = LK.Grid(content, 3, new Vector2(104f, 140f), new Vector2(8f, 8f));
            foreach (var p in items) ProductCard(g.transform, p);
            if (tab == "Gem" && Offerwall.Available) LobbyOfferwall.ShopCard(g.transform);
        }

        // ------------------------------------------------------------------ 상품 카드

        public static void ProductCard(Transform parent, ShopProductRow p)
        {
            var root = UIK.Node("Product_" + p.Key, parent);
            var fill = UIK.Panel(root, Pal.CardCream, Pal.CardCreamLine, 12f, 2.5f, "Card");
            LK.Outer(fill).Fill();
            var f = fill.transform;

            long amount = p.RewardValue;
            long rem = p.LimitCount > 0 ? Math.Max(0, p.LimitCount - Outgame.DailyCount(p.Key)) : -1;
            bool soldOut = p.LimitCount > 0 && rem <= 0;

            string name = DB.Text(p.ProductNameKey, LK.ItemName(p.RewardKey));
            if (Ads.FreeRewards && p.CostType == "AD") name = name.Replace("광고 ", "무료 ");
            var nm = LK.Txt(f, name, 10.5f, LK.Brown);
            nm.rectTransform.TopBand(5f, 15f, 4f, 4f);
            nm.OneLine();
            if (LK.IsPortraitKey(p.RewardKey))
                LK.Avatar(f, LK.PortraitUnit(p.RewardKey), 40f, Pal.Hex("b9a6e6"), Pal.Outline).AtTop(0f, 21f, 40f, 40f);
            else
                UIK.Pic(f, LK.ItemSprite(p.RewardKey), "Icon").rectTransform.AtTop(0f, 21f, 40f, 40f);
            LK.Txt(f, "x" + LK.Num(amount), 13, Color.white, TextAnchor.MiddleCenter, true).rectTransform.AtTop(0f, 61f, 96f, 17f);

            var it = LK.Txt(f, rem >= 0 ? $"오늘 남은 {rem}/{p.LimitCount}" : "", 9, LK.BrownSoft);
            it.rectTransform.AtTop(0f, 78f, 96f, 13f);
            it.OneLine();

            UIButton b;
            int cd = p.CostType == "AD" ? Ads.CooldownLeft(p.AdPlacementKey) : 0;
            if (!Outgame.CanBuy(p, out var capacity) && capacity.StartsWith("보유 한도"))
            {
                b = UIK.Button(f, "보유 한도", Pal.Gray, Pal.GrayDark, 12, () => GameRoot.I.Toast(capacity), 10f);
            }
            else if (soldOut)
            {
                b = UIK.Button(f, "매진", Pal.Gray, Pal.GrayDark, 13, null, 10f);
                b.SetEnabled(false);
            }
            else if (cd > 0)
            {
                // 광고 쿨타임 (AdPlacement.CooldownSec) — 남은 시간은 Tick 에서 1초마다
                b = UIK.Button(f, $"{cd / 60:00}:{cd % 60:00}", Pal.Gray, Pal.GrayDark, 13, () => GameRoot.I.Toast($"{Ads.FormatWait(Ads.CooldownLeft(p.AdPlacementKey))} 뒤에 다시 볼 수 있습니다"), 10f);
                Cooldowns.Add((b, p));
            }
            else
            {
                switch (p.CostType)
                {
                    case "Free":
                        b = UIK.Button(f, "무료", Pal.Green, Pal.GreenDark, 14, () => Buy(p), 10f);
                        break;
                    case "AD":
                        b = Ads.FreeRewards
                            ? UIK.Button(f, "무료 받기", Pal.Green, Pal.GreenDark, 13, () => Buy(p), 10f)
                            : LK.IconButton(f, SpriteLib.Icon("Play"), "광고", Pal.Blue, Pal.BlueDark, () => Buy(p), 13f);
                        break;
                    default:
                        bool gem = p.CostKey == "Gem";
                        b = LK.IconButton(f, LK.ItemSprite(p.CostKey), LK.Num(Outgame.ShopPrice(p)), gem ? Pal.Blue : Pal.Green, gem ? Pal.BlueDark : Pal.GreenDark, () => Buy(p), 12f);
                        b.SetEnabled(Outgame.CanBuy(p, out _) || gem && capacity == "부족" && Offerwall.Available);
                        break;
                }
            }
            b.Rt.name = "Buy_" + p.Key;
            b.Rt.AtBottom(0f, 5f, 92f, 32f);
            if (UIFx.Is("Buy:" + p.Key))
            {
                // 구매 — 카드가 눌렸다 튀고 상품 뒤로 빛이 번진다. 오늘 몫을 다 사면 '매진'이 도장처럼 찍힌다
                UIK.Pop(LK.Outer(fill), 0.88f, 0.3f);
                UIFx.Burst(f, new Color(1f, 0.9f, 0.5f, 0.85f), 120f, 0.5f, 0f, 0f, 10f);
                UIFx.Sparkle(f, 6, 46f, 0.03f);
                if (soldOut) UIFx.Stamp(b.Rt, 1.9f, 0.2f, 0.18f);
            }
        }

        /// <summary>상점 구매 — 광고 상품은 광고를 끝까지 본 뒤 지급 (인앱 없음).</summary>
        internal static void Buy(ShopProductRow p)
        {
            if (!Outgame.CanBuy(p, out var reason))
            {
                if (reason == "부족" && p.CostKey == "Gem" && LobbyOfferwall.Shortage(Outgame.ShopPrice(p))) return;
                GameRoot.I.Toast(reason == "매진" ? "오늘은 더 구매할 수 없습니다" : reason == "부족" ? "재화가 부족합니다" : reason);
                return;
            }
            if (p.CostType == "AD")
            {
                Ads.ShowRewarded(p.AdPlacementKey, () => DoBuy(p), msg => GameRoot.I.Toast(msg));
                return;
            }
            DoBuy(p);
        }

        static void DoBuy(ShopProductRow p)
        {
            bool bought = false;
            UIFx.With("Buy:" + p.Key, () => bought = Outgame.Buy(p));
            if (bought)
            {
                if (p.RewardKey != "Gold" && p.RewardKey != "Gem") Sound.Play("Coin");
                GameRoot.I.Toast($"{LK.ItemName(p.RewardKey)} +{LK.Num(p.RewardValue)} 획득!", icon: LK.ItemSprite(p.RewardKey));
            }
        }

        // ------------------------------------------------------------------ 수비대 모집 · 장비 상자
        static string Subtitle(GachaGroupRow g)
        {
            if (g.GroupKey == Outgame.RecruitGroup)
            {
                string tip = Outgame.HeroGuarantee ? "첫 10회 상품 · 미보유 모집 영웅 1명 확정" : "10회 상품 · 마지막은 희귀 이상 확정";
                return $"미니언 {DB.MinionTypes.Count}종 · 영웅 {DB.Heroes.Count()}종 및 초월 조각\n{tip}";
            }
            return "장비 16종  |  10회 시 희귀 이상\n일반·고급 열쇠를 합쳐 보석보다 먼저 사용해요";
        }

        void BoxCard(RectTransform content, string group)
        {
            if (!DB.GachaGroups.TryGetValue(group, out var g)) return;
            var prods = DB.GachaProducts.Where(x => x.GachaGroup == group).ToList();
            if (prods.Count == 0) return;
            bool recruits = group == Outgame.RecruitGroup;
            bool premium = !recruits;
            bool pity = g.PityCount > 0;

            float h = pity ? 252f : 218f;
            var row = LK.Row(content, h, "Box_" + group);
            var fill = UIK.Panel(row, premium ? Pal.Hex("fff1bf") : Pal.Hex("f6ead4"), premium ? Pal.Hex("8a5a12") : Pal.Hex("3a2a1f"), 16f, 3f, "Box");
            LK.Outer(fill).Fill();
            var f = fill.transform;

            LK.Txt(f, DB.Text(group + "_Name", group), 17, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(16f, 10f, 200f, 24f);
            var sub = LK.Txt(f, Subtitle(g), 9.5f, LK.BrownSoft, TextAnchor.UpperLeft);
            sub.rectTransform.At(16f, 35f, 220f, 28f);

            string keyItem = prods.Select(x => x.SubCostKey).FirstOrDefault(k => !string.IsNullOrEmpty(k));
            if (keyItem != null)
            {
                var kr = LK.HRow(f, 3f);
                LK.RowIcon(kr, SpriteLib.Icon("Key"), 16f);
                LK.RowText(kr, $"일반 {Outgame.Count(Outgame.NormalKey)} · 고급 {Outgame.Count(Outgame.PremiumKey)}", 10.5f, LK.Brown);
                kr.AtRight(14f, 22f, 0f, 18f);
            }
            var ratesHit = UIK.Node("Rates", f);
            ratesHit.AtRight(10f, 44f, 86f, 22f);
            LK.Txt(ratesHit, "확률 보기", 10, LK.BrownSoft, TextAnchor.MiddleRight).rectTransform.Fill(0f, 0f, 17f, 0f);
            var arrow = UIK.Icon(ratesHit, "ArrowDown", 10f);
            arrow.rectTransform.AtRight(3f, 11f, 10f, 10f);
            arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            UIK.Hit(ratesHit, () => ShowRates(group));

            if (recruits)
            {
                var heroes = DB.Heroes.Where(u => DB.HeroUnlocks.TryGetValue(u.Key, out var unlock) && unlock.UnlockType == "Gacha").ToList();
                for (int i = 0; i < heroes.Count; i++)
                    LK.Avatar(f, heroes[i].Key, 46f, Pal.Hex("e4d6ff"), Pal.Outline).AtTop((i - 1.5f) * 56f, 65f, 46f, 46f);
                string[] show = { "Epic", "Mythic", "Legendary" };
                for (int i = 0; i < show.Length; i++)
                {
                    var mt = DB.MinionTypes.First(m => DB.LamGrade(m.MinionKey) == show[i]);
                    LK.Avatar(f, mt.MinionKey, 41f, Pal.Hex("e8f5dc"), Pal.Grade(GradeUtil.Parse(show[i])))
                        .AtTop((i - 1) * 56f, 100f, 41f, 41f);
                }
            }
            else
            {
                var ch = UIK.Icon(f, "Chest", 78f);
                ch.rectTransform.AtTop(-94f, 63f, 78f, 78f);
                EquipWishPopup.ShopEntry(f);
                if (premium) ch.color = new Color(1f, 0.88f, 0.45f, 1f);
            }

            float by = 154f;
            if (pity)
            {
                int cur = Outgame.Pity(group);
                LK.Txt(f, cur >= g.PityCount ? "다음 뽑기 전설 이상 확정" : $"{GradeUtil.Ko(g.PityGrade)} 이상 확정까지", 11, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(18f, 146f, 160f, 18f);
                LK.Txt(f, $"{cur} / {g.PityCount}", 11, LK.Brown, TextAnchor.MiddleRight).rectTransform.AtRight(18f, 155f, 100f, 18f);
                LK.Bar(f, Mathf.Clamp01((float)cur / g.PityCount), Pal.Gold, Pal.Hex("3a2f28"), 9f).TopBand(166f, 11f, 18f, 18f);
                by = 186f;
            }

            int n = prods.Count;
            float total = 300f;
            float w = (total - (n - 1) * 8f) / n;
            Color face = premium ? Pal.Gold : Pal.Blue, band = premium ? Pal.GoldDark : Pal.BlueDark;
            for (int i = 0; i < n; i++)
            {
                var b = GachaButton(f, prods[i], face, band);
                b.Rt.name = "Pull_" + prods[i].Key;
                b.Rt.At(15f + i * (w + 8f), by, w, 50f);
            }
        }

        static UIButton GachaButton(Transform parent, GachaProductRow p, Color face, Color band)
        {
            bool can = Outgame.CanPull(p, out var pay);
            UIButton b;
            if (p.CostType == "AD")
            {
                long rem = p.LimitCount > 0 ? Math.Max(0, p.LimitCount - Outgame.DailyCount(p.Key)) : 1;
                string t = Ads.FreeRewards ? "무료" : "광고";
                if (p.LimitCount > 0) t += $" (남은 {rem}/{p.LimitCount})";
                b = LK.TwoLineButton(parent, t, SpriteLib.Icon(Ads.FreeRewards ? "Chest" : "Play"),
                    Ads.FreeRewards ? "1회 뽑기" : "광고 보고 뽑기", Pal.Blue, Pal.BlueDark, () => DoPull(p), 12f);
            }
            else
            {
                bool useKey = !string.IsNullOrEmpty(p.SubCostKey) && pay == p.SubCostKey;
                var icon = useKey ? SpriteLib.Icon("Key") : LK.ItemSprite(p.CostKey);
                string cost = useKey ? "x" + p.SubCostValue : LK.Num(p.CostValue);
                b = LK.TwoLineButton(parent, $"{p.PullCount}회", icon, cost, face, band, () => DoPull(p), 13f);
            }
            b.SetEnabled(can || pay == "Gem" && Offerwall.Available);
            return b;
        }

        public static void DoPull(GachaProductRow p)
        {
            if (p.CostType == "AD")
            {
                if (!Outgame.CanPull(p, out _)) { GameRoot.I.Toast(Ads.FreeRewards ? "오늘 무료 횟수를 모두 썼습니다" : "오늘 광고 횟수를 모두 썼습니다"); return; }
                Ads.ShowRewarded(p.AdPlacementKey, () => PullNow(p), msg => GameRoot.I.Toast(msg));
                return;
            }
            PullNow(p);
        }

        static void PullNow(GachaProductRow p)
        {
            if (!Outgame.CanPull(p, out var pay) && pay == "Gem" && LobbyOfferwall.Shortage(p.CostValue)) return;
            var res = Outgame.Pull(p);
            if (res == null)
            {
                GameRoot.I.Toast(p.CostType == "AD" ? Ads.FreeRewards ? "오늘 무료 횟수를 모두 썼습니다" : "오늘 광고 횟수를 모두 썼습니다" : "보석이 부족합니다");
                return;
            }
            LobbyGachaResult.Show(p, res);
        }

        // ------------------------------------------------------------------ 확률 보기

        static IEnumerable<string> ShardHeroes(GachaGroupRow g, List<GachaGradeRow> grades) =>
            grades.SelectMany(gr => DB.GachaPool.TryGetValue(g.GroupKey + "|" + gr.GachaGrade, out var pool)
                ? pool.Select(p => p.RewardKey) : Enumerable.Empty<string>())
                .Where(k => k.StartsWith("HeroShard_")).Select(k => k.Substring(10)).Distinct();

        static string Rate(int v) => (v / 100f).ToString("0.##") + "%";

        public static void ShowRates(string group)
        {
            if (group == Outgame.EquipmentGroup) { EquipWishPopup.ShowRates(); return; }
            if (!DB.GachaGroups.TryGetValue(group, out var g)) return;
            var grades = DB.GachaGrades.TryGetValue(g.GradeGroupKey, out var gl) ? gl : new List<GachaGradeRow>();
            bool recruits = group == Outgame.RecruitGroup;
            float h = 250f + grades.Count * 26f + (recruits ? 82f : 0f);
            // 일반 추첨과 10회 보정, 천장을 구분하고 중복 조각도 영웅 비중에 포함한다.
            float equipShare = 1f - Mathf.Clamp01(g.CardRate / 10000f);
            string Pct(float v) => (v * 100f).ToString(v * 100f < 1f ? "0.00" : "0.##") + "%";
            var popup = LobbyPopup.Show("확률 보기", 336f, h, p =>
            {
                LK.Txt(p.Body, DB.Text(group + "_Name", group), 14, LK.Brown).rectTransform.TopBand(30f, 20f, 10f, 10f);
                float heroTotal = 0f;
                float y = 56f;
                LK.Txt(p.Body, "등급", 9.5f, LK.BrownSoft).rectTransform.At(12f, y, 62f, 16f);
                LK.Txt(p.Body, recruits ? "미니언" : "장비", 9.5f, LK.BrownSoft).rectTransform.At(78f, y, 58f, 16f);
                LK.Txt(p.Body, recruits ? "영웅·조각" : "1종당", 9.5f, LK.BrownSoft).rectTransform.At(136f, y, 58f, 16f);
                LK.Txt(p.Body, "10회 마지막", 9.5f, LK.BrownSoft).rectTransform.At(194f, y, 66f, 16f);
                LK.Txt(p.Body, "천장", 9.5f, LK.BrownSoft).rectTransform.At(262f, y, 60f, 16f);
                y += 20f;
                foreach (var gr in grades)
                {
                    var eg = GradeUtil.Parse(gr.GachaGrade);
                    var chip = UIK.Box(p.Body, Pal.Grade(eg), 6f, "Grade");
                    chip.rectTransform.At(12f, y, 60f, 20f);
                    LK.Txt(chip.transform, GradeUtil.Ko(eg), 10f, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();
                    float real = gr.GradeRate / 10000f * equipShare;
                    var pool = DB.GachaPool[g.GroupKey + "|" + gr.GachaGrade];
                    float hero = pool.Where(r => r.RewardKey.StartsWith("HeroShard_")).Sum(r => r.RewardRate) / (float)pool.Sum(r => r.RewardRate);
                    heroTotal += real * hero;
                    LK.Txt(p.Body, Pct(real * (1 - hero)), 11.5f, LK.Brown).rectTransform.At(78f, y, 58f, 20f);
                    LK.Txt(p.Body, Pct(recruits ? real * hero : real / pool.Count), 11.5f, LK.Brown).rectTransform.At(136f, y, 58f, 20f);
                    LK.Txt(p.Body, gr.BonusRate > 0 ? Rate(gr.BonusRate) : "—", 11.5f, LK.Brown).rectTransform.At(194f, y, 66f, 20f);
                    LK.Txt(p.Body, gr.PityRate > 0 ? Rate(gr.PityRate) : "—", 11.5f, LK.Brown).rectTransform.At(262f, y, 60f, 20f);
                    y += 26f;
                }
                var notes = new List<string>();
                if (recruits)
                {
                    notes.Add($"· 일반 1회는 미니언 {Pct(1f - heroTotal)}, 영웅·조각 {Pct(heroTotal)}입니다. 같은 등급과 종류 안에서는 각 캐릭터의 확률이 같습니다.");
                    notes.Add("· 영웅·조각 대상  " + string.Join(" · ", ShardHeroes(g, grades).Select(k => DB.UnitName(k))));
                    notes.Add("· 모집 전용 영웅은 영웅 등급 이상으로 처음 나오면 합류합니다. 그 외에는 희귀 5개, 영웅 15개, 전설 40개의 조각을 받습니다.");
                    if (Outgame.HeroGuarantee) notes.Add("· 첫 10회 상품에서 9번째까지 새 영웅이 없으면 마지막에 미보유 모집 영웅이 합류합니다. 천장과 겹치면 전설입니다.");
                }
                if (g.CardRate > 0) notes.Add($"· {Rate(g.CardRate)} 확률로 장비 대신 미니언 카드가 나옵니다 (등급 확률은 장비가 나올 때의 비율)");
                if (!string.IsNullOrEmpty(g.TenPullMinGrade)) notes.Add($"· 10회 뽑기의 마지막 1회는 {GradeUtil.Ko(g.TenPullMinGrade)} 이상");
                if (g.PityCount > 0) notes.Add($"· {g.PityCount}회 안에 {GradeUtil.Ko(g.PityGrade)} 이상 확정 (천장)");
                var nt = LK.Txt(p.Body, string.Join("\n", notes), 9.5f, LK.BrownSoft, TextAnchor.UpperLeft);
                nt.rectTransform.At(16f, y + 6f, 300f, recruits ? 172f : 80f);
                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 15, p.Close);
                close.Rt.AtBottom(0f, 12f, 140f, 44f);
            });
            popup.Live = false;
        }

        // ------------------------------------------------------------------ 스태미나 충전 팝업

        public static void ShowStaminaPopup()
        {
            var items = DB.ShopProducts.Where(x => x.Tab == "Stamina").ToList();
            LobbyPopup.Show("스태미나 충전", 310f, 300f, p =>
            {
                Outgame.UpdateStamina();
                var cap = LK.Txt(p.Body, StaminaCaption(), 12, LK.Brown);
                cap.rectTransform.TopBand(30f, 18f, 10f, 10f);
                // 열어 둔 동안 1초마다 '다음 회복' 갱신 (회복으로 값이 바뀌면 로비가 Commit → 이 팝업도 다시 만든다)
                p.OnTick = () => { if (cap != null) cap.text = StaminaCaption(); };
                LK.Txt(p.Body, $"{Outgame.StaminaInterval / 60}분마다 1씩 자연 회복됩니다", 9.5f, LK.BrownSoft).rectTransform.TopBand(50f, 14f, 10f, 10f);
                var g = LK.Grid(p.Body, Mathf.Max(1, items.Count), new Vector2(104f, 140f), new Vector2(12f, 8f));
                LK.RT(g).TopBand(72f, 140f, 8f, 8f);
                foreach (var it in items) ProductCard(g.transform, it);
                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 15, p.Close);
                close.Rt.AtBottom(0f, 12f, 140f, 44f);
            });
        }

        static string StaminaCaption()
        {
            int sec = Outgame.StaminaNextSeconds();
            return $"보유 {Outgame.P.Stamina} / {Outgame.StaminaNaturalMax}" + (sec > 0 ? $" · 다음 회복 {sec / 60:00}:{sec % 60:00}" : " · 가득 참");
        }
    }
}
