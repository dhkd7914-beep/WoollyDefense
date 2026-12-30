using System;
using System.Linq;
using NUnit.Framework;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>
    /// v0.6 BM — 인앱 없음 · 광고로 보석 · 미션 · 보석 수입. 광고 하루 제한 · 쿨타임 · 실패 처리, 미션 집계 · 받기 · 초기화.
    /// </summary>
    public class BmTests
    {
        [SetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.CheckDaily();
            Outgame.CheckWeekly();
            Ads.ResetForTests();
        }

        [TearDown]
        public void TearDown() => Ads.ResetForTests();

        static readonly DateTimeOffset Relief = new DateTimeOffset(2026, 12, 24, 8, 4, 0, TimeSpan.FromHours(9));

        [Test]
        public void PublicAndroidRequestsAllPlacementsEvenDuringRelief()
        {
            var ad = new InstantAdProvider();
            Ads.ResetForTests(ad);
            Ads.SetRewardTimeForTests(Relief, publicLevelPlay: true);
            Assert.False(Ads.FreeRewards);
            Assert.True(Ads.BannerWanted(false));
            Assert.True(Ads.BannerWanted(true));
            int rewards = 0;
            foreach (var r in DB.AdPlacements.Values.Where(r => r.AdType == "Rewarded"))
                Ads.ShowRewarded(r.Key, () => ++rewards, msg => Assert.Fail(msg));
            Assert.AreEqual(9, ad.Shown);
            Assert.AreEqual(ad.Shown, rewards);
        }

        [Test]
        public void PublicReliefOnlyCoversLoadFailureAndKeepsLimits()
        {
            var ad = new InstantAdProvider { Result = AdResult.Closed };
            Ads.ResetForTests(ad);
            Ads.SetRewardTimeForTests(Relief.AddDays(29).AddSeconds(-1), 100, true);
            int n = 0;
            Ads.ShowRewarded("AD_Wheel", () => ++n, msg => Assert.AreEqual(Ads.ClosedText, msg));
            ad.Result = AdResult.Unavailable;
            Ads.ShowRewarded("AD_Wheel", () => ++n);
            Assert.AreEqual(0, Ads.ShownToday("AD_Wheel"));
            ad.Result = AdResult.LoadFailed;
            PlayerProfile.Set(Outgame.P.DailyCounts, "AD:AD_Wheel", 4);
            Ads.ShowRewarded("AD_Wheel", () => ++n);
            Ads.ShowRewarded("AD_Wheel", () => ++n);
            Assert.AreEqual(0, LuckyWheel.AdLeft);
            Ads.ShowRewarded("AD_GemBig", () => ++n);
            Ads.ShowRewarded("AD_GemBig", () => ++n);
            Assert.AreEqual(4, ad.Shown);
            Assert.AreEqual(2, n);
            Assert.False(Ads.UpdateRewardPeriod(101), "공개판 배너와 화면은 전환하지 않는다");
            Ads.ShowRewarded("AD_GemSmall", () => ++n);
            Ads.SetRewardTimeForTests(Relief, publicLevelPlay: true);
            Ads.ShowRewarded("AD_GemSmall", () => ++n);
            Assert.AreEqual(2, n);
            Assert.AreEqual(6, ad.Shown);
        }

        [Test]
        public void ReliefWindowKeepsExistingLimitsAndExpiresInAnOpenSession()
        {
            var ad = new InstantAdProvider { Result = AdResult.Unavailable };
            Ads.ResetForTests(ad);
            Ads.SetRewardTimeForTests(Relief.AddSeconds(-1));
            Assert.False(Ads.FreeRewards);
            int n = 0;
            Ads.ShowRewarded("AD_GemSmall", () => n++);
            Assert.AreEqual(0, n);
            Assert.AreEqual(1, ad.Shown);
            Ads.SetRewardTimeForTests(Relief);
            Assert.True(Ads.FreeRewards);
            Assert.False(Ads.BannerWanted(false));
            Assert.False(Ads.BannerWanted(true));
            Assert.False(Ads.CanShow(Ads.BannerKey, out _));
            PlayerProfile.Set(Outgame.P.AdLast, "AD_GemBig", Outgame.Now() - 15);
            Ads.ShowRewarded("AD_GemBig", () => n++);
            Assert.AreEqual(0, n);
            PlayerProfile.Set(Outgame.P.DailyCounts, "AD:AD_Wheel", 4);
            Ads.ShowRewarded("AD_Wheel", () => n++);
            Ads.ShowRewarded("AD_Wheel", () => n++);
            Assert.AreEqual(1, n);
            Assert.AreEqual(0, LuckyWheel.AdLeft);
            Assert.AreEqual(1, ad.Shown);
            Assert.AreEqual(1, Outgame.DailyCount("C:WatchAd"));
            Ads.SetRewardTimeForTests(Relief.AddDays(29).AddSeconds(-1), 100);
            Assert.False(Ads.UpdateRewardPeriod(100.99));
            Assert.True(Ads.UpdateRewardPeriod(101));
            Assert.False(Ads.FreeRewards);
            Assert.True(Ads.BannerWanted(true));
            Assert.AreEqual(0, LuckyWheel.AdLeft);
            Assert.Greater(Ads.CooldownLeft("AD_GemBig"), 0);
            Ads.ShowRewarded("AD_GemSmall", () => n++);
            Assert.AreEqual(2, ad.Shown);
            Assert.AreEqual(1, n);
            Assert.AreEqual(1, Outgame.DailyCount("C:WatchAd"));
            Ads.SetRewardTimeForTests(Relief.AddDays(1));
            Assert.False(Ads.FreeRewards, "종료 후 시계를 되돌려도 재개되지 않는다");
        }

        [Test]
        public void ReliefCoversAllRewardedPlacementsWithoutInvokingAds()
        {
            var ad = new InstantAdProvider { Result = AdResult.Unavailable };
            Ads.ResetForTests(ad);
            Ads.SetRewardTimeForTests(Relief.AddDays(1));
            int n = 0;
            foreach (var r in DB.AdPlacements.Values.Where(r => r.AdType == "Rewarded"))
            {
                Ads.ShowRewarded(r.Key, () => n++, msg => Assert.Fail(r.Key + msg));
                Assert.AreEqual(1, Ads.ShownToday(r.Key));
                Assert.False(Ads.Busy);
            }
            Assert.AreEqual(9, n);
            Assert.AreEqual(0, ad.Shown);
            Assert.AreEqual(n, Outgame.DailyCount("C:WatchAd"));
            Ads.ShowRewarded("AD_GemBig", () => Assert.Fail("쿨타임 중 지급"));
            Assert.Greater(Ads.CooldownLeft("AD_GemBig"), 0);
        }

        [Test]
        public void ReliefKeepsAdShopAndEquipmentCountsAfterReload()
        {
            var ad = new InstantAdProvider { Result = AdResult.Unavailable };
            Ads.ResetForTests(ad);
            Ads.SetRewardTimeForTests(Relief.AddDays(1));
            foreach (var p in DB.ShopProducts.Where(x => x.CostType == "AD"))
            {
                for (int i = 0; i < p.LimitCount; ++i)
                {
                    if (i > 0) PlayerProfile.Set(Outgame.P.AdLast, p.AdPlacementKey, Outgame.Now() - 1900);
                    Assert.True(Outgame.CanBuy(p, out _));
                    Ads.ShowRewarded(p.AdPlacementKey, () => Assert.True(Outgame.Buy(p)), msg => Assert.Fail(msg));
                }
                Assert.False(Outgame.CanBuy(p, out _));
                Assert.AreEqual(p.LimitCount, Ads.ShownToday(p.AdPlacementKey));
            }
            var box = DB.GachaProducts.Single(x => x.CostType == "AD");
            long gems = Outgame.P.Gem;
            for (int i = 0; i < 3; ++i)
                Ads.ShowRewarded(box.AdPlacementKey, () => Assert.AreEqual(1, Outgame.Pull(box).Count));
            var saved = UnityEngine.JsonUtility.ToJson(Outgame.P);
            Outgame.UseProfile(UnityEngine.JsonUtility.FromJson<PlayerProfile>(saved));
            Ads.SetRewardTimeForTests(Relief.AddDays(29));
            Assert.False(Ads.FreeRewards);
            Assert.False(Outgame.CanPull(box, out _));
            Assert.AreEqual(gems, Outgame.P.Gem);
            Assert.AreEqual(3, Outgame.DailyCount(box.Key));
            Assert.AreEqual(0, ad.Shown);
            foreach (var p in DB.ShopProducts.Where(x => x.CostType == "AD"))
                Assert.False(Outgame.CanBuy(p, out _));
        }

        [Test]
        public void DailyCompletionDoesNotRequireRewardedAds()
        {
            Outgame.TrackLogin();
            Outgame.Track("PlayStage", 2);
            Outgame.Track("KillWolf", 200);
            Outgame.Track("PickChoice", 10);
            Outgame.Track("Growth", 3);
            Outgame.ClaimAllMissions(Outgame.Daily);
            Assert.IsTrue(Outgame.MissionClaimed(M("MS_D_All")));
            Assert.IsFalse(Outgame.MissionClaimed(M("MS_D_Ad")));
        }

        [TestCase("SP_S_GemStamina", 969, true)]
        [TestCase("SP_S_GemStamina", 970, false)]
        [TestCase("SP_S_GemStamina", 998, false)]
        [TestCase("SP_S_GemStamina", 999, false)]
        [TestCase("SP_S_AdStamina", 969, true)]
        [TestCase("SP_S_AdStamina", 970, true)]
        [TestCase("SP_S_AdStamina", 998, false)]
        [TestCase("SP_S_AdStamina", 999, false)]
        public void StaminaShopHonoursAvailableCapacity(string key, int stamina, bool allowed)
        {
            var offer = DB.ShopProducts.First(s => s.Key == key);
            Outgame.P.Stamina = stamina;
            long gems = Outgame.P.Gem, bought = Outgame.DailyCount(key), price = Outgame.ShopPrice(offer);
            Assert.AreEqual(allowed, Outgame.CanBuy(offer, out _));
            Assert.AreEqual(allowed, Outgame.Buy(offer));
            Assert.AreEqual(stamina + (allowed ? offer.RewardValue : 0), Outgame.P.Stamina);
            if (!allowed)
            {
                Assert.AreEqual(gems, Outgame.P.Gem);
                Assert.AreEqual(bought, Outgame.DailyCount(key));
                Assert.AreEqual(price, Outgame.ShopPrice(offer));
            }
        }

        sealed class DeferredAd : IAdProvider, IFixedBannerSlot
        {
            public Action<AdResult> Complete;
            public void ShowRewarded(string placementKey, Action<AdResult> done) => Complete = done;
            public float FixedBannerHeightPx { get; set; }
            public bool BannerShown;
            public void SetBanner(bool visible) => BannerShown = visible;
            public float BannerHeightPx { get; set; }
            public bool DrawsBanner { get; set; }
        }

        [Test]
        public void PendingFixedBannerSurvivesBattleEntryAndRetry()
        {
            var ad = new DeferredAd { DrawsBanner = true, FixedBannerHeightPx = 100 };
            Ads.ResetForTests(ad);
            Ads.UpdateBanner(false);
            Assert.True(ad.BannerShown);
            Ads.UpdateBanner(true);
            Assert.True(ad.BannerShown && Ads.BannerReserved, "로딩 중 전투 진입 시 표시 요청 유지");
            ad.BannerHeightPx = 100;
            Ads.UpdateBanner(true);
            Assert.True(ad.BannerShown);
            ad.BannerHeightPx = 0;
            Ads.UpdateBanner(true);
            Assert.True(ad.BannerShown, "재시도 중에도 예약 유지");
            Ads.SetRewardTimeForTests(Relief);
            Ads.UpdateBanner(true);
            Assert.False(ad.BannerShown);
        }

        [Test]
        public void NoLateBannerWithoutPriorRequestOrFixedSlot()
        {
            var ad = new DeferredAd { DrawsBanner = true, FixedBannerHeightPx = 100 };
            Ads.ResetForTests(ad);
            Ads.UpdateBanner(true);
            Assert.False(ad.BannerShown);
            Ads.UpdateBanner(false);
            ad.FixedBannerHeightPx = 0;
            Ads.UpdateBanner(true);
            Assert.False(ad.BannerShown);
        }

        [Test]
        public void ReliefReservesLobbyAndBattleBannerWithoutShowingAds()
        {
            var ad = new DeferredAd { DrawsBanner = true };
            Ads.ResetForTests(ad);
            Ads.SetRewardTimeForTests(Relief);
            foreach (bool battle in new[] { false, true })
            {
                Ads.UpdateBanner(battle);
                Assert.True(Ads.BannerReserved);
                Assert.False(Ads.BannerVisible);
                Assert.False(ad.BannerShown);
            }
            Ads.SetRewardTimeForTests(Relief.AddDays(29));
            Ads.UpdateBanner(true);
            Assert.True(Ads.BannerReserved);
            Assert.False(ad.BannerShown, "전투 중 새 배너가 뒤늦게 뜨지 않는다");
            Ads.UpdateBanner(false);
            Assert.True(ad.BannerShown && Ads.BannerReserved);
            ad.BannerHeightPx = 50;
            Ads.UpdateBanner(true);
            Assert.True(ad.BannerShown && Ads.BannerReserved);
        }

        [Test]
        public void RewardedCallbackAfterMidnight_CountsOnceOnRewardDay()
        {
            var ad = new DeferredAd();
            Ads.ResetForTests(ad);
            int rewards = 0;
            Ads.ShowRewarded("AD_Wheel", () => rewards++);
            Outgame.P.DailyDate = Outgame.DayKeyOf(DateTime.Now.AddDays(-1));
            ad.Complete(AdResult.Rewarded);
            ad.Complete(AdResult.Rewarded);
            Assert.AreEqual(1, rewards);
            Assert.AreEqual(1, Ads.ShownToday("AD_Wheel"));
            Assert.AreEqual(1, Outgame.DailyCount("C:WatchAd"));
            Assert.IsFalse(Ads.Busy);
        }

        [Test]
        public void DoubleReward_LimitsCombinedCurrencyAndReportsAmountPaid()
        {
            var result = new RunSettlement();
            result.Rewards.Add(new RewardLine { Key = "Gold", Amount = 5 });
            result.Rewards.Add(new RewardLine { Key = "Gold", Amount = 8 });
            result.Rewards.Add(new RewardLine { Key = "Gem", Amount = 20 });
            Outgame.P.Gold = Outgame.P.Gem = Outgame.CurrencyCap;
            Assert.IsFalse(Outgame.CanDoubleRunRewards(result));
            Assert.IsFalse(Outgame.DoubleRunRewards(result));
            Outgame.P.Gold -= 7;
            Assert.AreEqual(7, Outgame.RunBonusAmount(Outgame.TotalRewards(result.Rewards).First(r => r.Key == "Gold")));
            Assert.IsTrue(Outgame.DoubleRunRewards(result));
            Assert.AreEqual(7, result.BonusPaid["Gold"]);
            Assert.IsFalse(result.BonusPaid.ContainsKey("Gem"));
            Assert.AreEqual(Outgame.CurrencyCap, Outgame.P.Gold);
            Assert.IsFalse(Outgame.DoubleRunRewards(result));
        }

        static MissionRow M(string key) => DB.Missions.First(m => m.Key == key);

        [Test]
        public void Shop_HasNoCashProducts_AndEveryAdHasPlacement()
        {
            foreach (var p in DB.ShopProducts)
            {
                CollectionAssert.Contains(new[] { "Free", "AD", "Fund" }, p.CostType, p.Key + " — 인앱 상품이 남아 있음");
                if (p.CostType == "AD") Assert.IsNotNull(Ads.Row(p.AdPlacementKey), p.Key + " 광고 위치 없음");
            }
            foreach (var g in DB.GachaProducts.Where(x => x.CostType == "AD")) Assert.IsNotNull(Ads.Row(g.AdPlacementKey), g.Key + " 광고 위치 없음");
            Assert.IsTrue(DB.ShopProducts.Any(p => p.Tab == "Gem" && p.CostType == "AD" && p.RewardKey == "Gem"), "광고 보석 상품 없음");
            Assert.IsTrue(Ads.BannerWanted(false) && Ads.BannerWanted(true), "상단 배너 (BN_Top) 가 로비 · 인게임에서 켜져 있어야 함");
        }

        [Test]
        public void AdMob_TablesHaveIds_AndAssemblyCompilesWithPlugin()
        {
            StringAssert.StartsWith("ca-app-pub-", DB.RuleStr("AdMobAppIdAndroid"));
            StringAssert.StartsWith("ca-app-pub-", DB.RuleStr("AdMobAppIdIos"));
            foreach (var r in DB.AdPlacements.Values)
            {
                StringAssert.StartsWith("ca-app-pub-", r.AdUnitAndroid, r.Key);
                StringAssert.StartsWith("ca-app-pub-", r.AdUnitIos, r.Key);
            }
            // 플러그인(com.google.ads.mobile)이 있으면 AdMob 연결부 어셈블리도 함께 컴파일되어야 함
            var asms = AppDomain.CurrentDomain.GetAssemblies();
            bool plugin = asms.Any(a => a.GetType("GoogleMobileAds.Api.MobileAds") != null);
            var provider = asms.Select(a => a.GetType("WoollyDefense.AdMob.AdMobProvider")).FirstOrDefault(t => t != null);
            UnityEngine.Debug.Log($"[BM] AdMob 플러그인 {(plugin ? "있음" : "없음")} · 연결부 {(provider != null ? "컴파일됨" : "없음")} · 테스트 모드 {DB.RuleInt("AdMobTestMode", 1)}");
            if (plugin)
            {
                Assert.IsNotNull(provider, "플러그인이 있는데 WoollyDefense.AdMob 이 컴파일되지 않음");
                Assert.IsTrue(typeof(IAdProvider).IsAssignableFrom(provider) && typeof(IAdPrivacy).IsAssignableFrom(provider));
                Assert.IsTrue(typeof(IAdTestDevice).IsAssignableFrom(provider), "AdMob 연결부가 테스트 기기 ID 를 알려 줘야 함");
            }
        }

        [Test]
        public void AdMob_TestDeviceIds_RuleExists_AndParses()
        {
            Assert.IsTrue(DB.Rules.ContainsKey(Ads.TestDeviceRule), "GameRule AdMobTestDeviceIds 없음 (Common.xlsx)");
            CollectionAssert.AreEqual(new[] { "33BE2250B43518CCDA7DE426D04EE231", "ABC" },
                Ads.ParseDeviceIds(" \"33be2250b43518ccda7de426d04ee231\", abc;ABC\n"), "대문자 · 따옴표 떼기 · 중복 없음");
            Assert.AreEqual(0, Ads.ParseDeviceIds("").Count);
            Assert.IsFalse(Ads.IsTestDevice(null));
            // 표가 비어 있으면 어떤 기기도 테스트 기기가 아니다 (출시 전 내 폰 ID 를 넣을 칸)
            if (Ads.TestDeviceIds().Count == 0) Assert.IsFalse(Ads.IsTestDevice("33BE2250B43518CCDA7DE426D04EE231"));
        }

        [Test]
        public void FortnightAdBudgetFundsGrowthAndEveryDrawGroup()
        {
            var big = DB.ShopProducts.Single(p => p.Key == "SP_G_AdBig");
            var small = DB.ShopProducts.Single(p => p.Key == "SP_G_AdSmall");
            var crate = DB.ShopProducts.Single(p => p.Key == "SP_D_GoldCrate");
            var shards = DB.ShopProducts.Single(p => p.Key == "SP_D_Shard_Captain");
            var scrolls = DB.ShopProducts.Single(p => p.Key == "SP_D_HeroScroll");
            Outgame.P.Gem = Outgame.P.Gold = 0;

            for (int day = 1; day <= 14; day++)
            {
                // 다음 접속은 쿨타임 이후. 자정 초기화와 구매 횟수는 실제 서비스 경로를 사용한다.
                Outgame.P.DailyDate = "2000-01-01";
                Outgame.TrackLogin();
                foreach (var product in new[] { big, small, big })
                {
                    PlayerProfile.Set(Outgame.P.AdLast, product.AdPlacementKey, Outgame.Now() - 5 * 3600);
                    Assert.IsTrue(Outgame.CanBuy(product, out _), product.Key);
                    Ads.ShowRewarded(product.AdPlacementKey, () => Assert.IsTrue(Outgame.Buy(product)),
                        reason => Assert.Fail(reason));
                }
                Assert.IsFalse(Outgame.CanBuy(big, out _));
                Assert.IsFalse(Outgame.CanBuy(small, out _));
                Assert.IsTrue(Outgame.Buy(crate));
                Assert.IsTrue(Outgame.Buy(shards));
                Assert.IsTrue(Outgame.Buy(scrolls));
                Assert.IsTrue(Outgame.Buy(scrolls));
            }

            // 장비 40회는 전설 이상 확정 구간. 통합 모집도 30회 이용한다.
            foreach (var key in new[] { "Premium_10", "Premium_10", "Premium_10", "Premium_10",
                                        "Lam_10", "Lam_10", "Lam_10" })
            {
                var product = DB.GachaProducts.Single(p => p.Key == key);
                Assert.IsTrue(Outgame.CanPull(product, out string pay), key);
                Assert.AreEqual("Gem", pay);
                Assert.AreEqual(10, Outgame.Pull(product).Count);
            }
            Assert.AreEqual(42, ((InstantAdProvider)Ads.Provider).Shown);
            Assert.IsTrue(Outgame.ClaimMission(M("MS_A_Login10")));
            Assert.IsFalse(Outgame.ClaimMission(M("MS_A_Login10")));
        }

        [Test]
        public void StaminaAdCanFundRepeatEntryAfterDailyShopLimits()
        {
            var product = DB.ShopProducts.Single(p => p.Key == "SP_S_AdStamina");
            int cost = DB.StageList.Max(s => s.StaminaCost);
            Outgame.P.Stamina = 0;
            for (int view = 1; view <= 4; view++)
            {
                Assert.IsTrue(Outgame.CanBuy(product, out _));
                Ads.ShowRewarded(product.AdPlacementKey, () => Assert.IsTrue(Outgame.Buy(product)),
                    reason => Assert.Fail(reason));
                Assert.GreaterOrEqual(Outgame.P.Stamina, 2 * cost);
                Outgame.P.Stamina = 0;
            }
        }

        [TestCase("SP_G_AdSmall", 600)]
        [TestCase("SP_G_AdBig", 1200)]
        public void RewardedAd_GrantsOnce_RecordsCount_AndFeedsMission(string key, int amount)
        {
            var p = DB.ShopProducts.Single(x => x.Key == key);
            long gem0 = Outgame.P.Gem;
            int rewarded = 0;
            Ads.ShowRewarded(p.AdPlacementKey, () => { rewarded++; Outgame.Buy(p); });
            Assert.AreEqual(1, rewarded);
            Assert.AreEqual(1, ((InstantAdProvider)Ads.Provider).Shown);
            Assert.AreEqual(gem0 + amount, Outgame.P.Gem);
            Assert.AreEqual(1, Ads.ShownToday(p.AdPlacementKey));
            Assert.AreEqual(1, Outgame.MissionProgress(M("MS_D_Ad")), "광고 미션 (WatchAd)");
        }

        [Test]
        public void RewardedAd_ClosedEarly_GivesNothing()
        {
            Ads.ResetForTests(new InstantAdProvider { Succeed = false });
            bool rewarded = false;
            string why = null;
            Ads.ShowRewarded("AD_GemSmall", () => rewarded = true, m => why = m);
            Assert.IsFalse(rewarded);
            Assert.AreEqual(Ads.ClosedText, why);
            Assert.AreEqual(0, Ads.ShownToday("AD_GemSmall"));
            Assert.AreEqual(0, Outgame.MissionProgress(M("MS_D_Ad")));
            Assert.IsFalse(Ads.Busy, "실패 뒤에도 Busy 가 풀려야 함");
        }

        [Test]
        public void RewardedAd_Unavailable_SaysLoadFailed()
        {
            Ads.ResetForTests(new InstantAdProvider { Result = AdResult.Unavailable });
            bool rewarded = false;
            string why = null;
            Ads.ShowRewarded("AD_GemSmall", () => rewarded = true, m => why = m);
            Assert.IsFalse(rewarded);
            Assert.AreEqual(Ads.UnavailableText, why, "못 불러온 광고는 '끝까지 보면' 이 아니라 '불러오지 못했습니다' 로 안내");
            Assert.AreEqual(0, Ads.ShownToday("AD_GemSmall"), "못 본 광고는 횟수에 안 셈");
            Assert.AreEqual(0, Ads.CooldownLeft("AD_GemSmall"));
            Assert.IsFalse(Ads.Busy);
        }

        [Test]
        public void RewardedAd_Cooldown_BlocksUntilItPasses()
        {
            int n = 0;
            Ads.ShowRewarded("AD_GemBig", () => n++);
            Assert.AreEqual(1, n);
            Assert.Greater(Ads.CooldownLeft("AD_GemBig"), 0, "보석 주머니는 30분 쿨타임");
            string why = null;
            Ads.ShowRewarded("AD_GemBig", () => n++, m => why = m);
            Assert.AreEqual(1, n, "쿨타임 중에는 보상 없음");
            StringAssert.Contains("뒤에 다시", why);
            PlayerProfile.Set(Outgame.P.AdLast, "AD_GemBig", Outgame.Now() - 3600);
            Ads.ShowRewarded("AD_GemBig", () => n++);
            Assert.AreEqual(2, n, "쿨타임이 지나면 다시 볼 수 있음");
        }

        [Test]
        public void Missions_TrackClaimAndDailyAllClear()
        {
            var play = M("MS_D_Play");
            Assert.IsFalse(Outgame.CanClaimMission(play));
            Outgame.Track("PlayStage", 2);
            Assert.IsTrue(Outgame.CanClaimMission(play));
            long gem0 = Outgame.P.Gem;
            Assert.IsTrue(Outgame.ClaimMission(play));
            Assert.AreEqual(gem0 + play.RewardValue, Outgame.P.Gem);
            Assert.IsFalse(Outgame.ClaimMission(play), "두 번 받으면 안 됨");

            // 나머지 일일 미션을 채우고 모두 받기 → '일일 미션 모두 완료'까지 한 번에
            Outgame.TrackLogin();
            Outgame.Track("KillWolf", 200);
            Outgame.Track("PickChoice", 10);
            Outgame.Track("WatchAd", 3);
            Outgame.Track("Growth", 3);
            var got = Outgame.ClaimAllMissions(Outgame.Daily);
            Assert.IsTrue(Outgame.MissionClaimed(M("MS_D_All")), "모두 완료 보너스까지 받아야 함");
            Assert.AreEqual(Outgame.MissionsOf(Outgame.Daily).Where(m => m.Key != "MS_D_Play").Sum(m => (long)m.RewardValue), got["Gem"]);
            Assert.AreEqual(1, Outgame.MissionProgress(M("MS_W_DailyAll")), "주간 '일일 미션 모두 완료 5일' 1일 진행");
            Assert.IsFalse(Outgame.AnyMissionClaimable(Outgame.Daily));
        }

        [Test]
        public void Missions_DailyResetKeepsAchievements()
        {
            Outgame.Track("KillWolf", 1200);
            Assert.IsTrue(Outgame.ClaimMission(M("MS_A_Kill1000")));
            Outgame.Track("PlayStage", 2);
            Assert.IsTrue(Outgame.ClaimMission(M("MS_D_Play")));
            Outgame.P.DailyDate = "2000-01-01";   // 다음 날이 된 셈
            Assert.IsFalse(Outgame.MissionClaimed(M("MS_D_Play")), "일일 미션은 다시 받을 수 있어야 함");
            Assert.AreEqual(0, Outgame.MissionProgress(M("MS_D_Play")));
            Assert.IsTrue(Outgame.MissionClaimed(M("MS_A_Kill1000")), "업적은 초기화되지 않음");
            Assert.AreEqual(1200, Outgame.MissionProgress(M("MS_A_Kill1000")));
        }

        [Test]
        public void Missions_WeekStartsOnMonday()
        {
            Assert.AreEqual("2026-11-23", Outgame.WeekKeyOf(new DateTime(2026, 11, 27)));   // 금
            Assert.AreEqual("2026-11-23", Outgame.WeekKeyOf(new DateTime(2026, 11, 29)));   // 일
            Assert.AreEqual("2026-11-30", Outgame.WeekKeyOf(new DateTime(2026, 11, 30)));   // 월
            Outgame.Track("ClearStage", 3);
            Outgame.P.WeekKey = "2000-01-03";
            Assert.AreEqual(0, Outgame.MissionProgress(M("MS_W_Clear")), "새 주가 되면 주간 미션 초기화");
        }

        [Test]
        public void Settle_FeedsRunMissions()
        {
            var r = new RunResult { Victory = true, SurvivedDays = 10, Kills = 140, ChoicesPicked = 8, Tier3Picked = 1, FusionPicked = 1 };
            Outgame.Settle(DB.Stages["S_01"], r);
            Assert.AreEqual(140, Outgame.MissionProgress(M("MS_D_Kill")));
            Assert.AreEqual(8, Outgame.MissionProgress(M("MS_D_Choice")));
            Assert.AreEqual(1, Outgame.MissionProgress(M("MS_W_Clear")));
            Assert.AreEqual(10, Outgame.MissionProgress(M("MS_W_Survive")));
            Assert.IsTrue(Outgame.CanClaimMission(M("MS_A_Tier3")));
            Assert.IsTrue(Outgame.CanClaimMission(M("MS_A_Fusion")));
            Assert.IsTrue(Outgame.CanClaimMission(M("MS_D_Choice")));
        }

        [Test]
        public void RunResult_CountsChoiceTreePicks()
        {
            var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault(), 3);
            s.ChoicePicks["CH_K_Sword_1"] = 1;
            s.ChoicePicks["CH_K_Sword_3"] = 1;
            s.ChoicePicks["CH_K_Sword_F"] = 1;
            s.ChoicePicks["CH_N_ST_Atk_10"] = 2;
            var rc = new RunController(s);
            rc.Begin();
            rc.GiveUp();
            Assert.AreEqual(5, rc.Result.ChoicesPicked);
            Assert.AreEqual(1, rc.Result.Tier3Picked);
            Assert.AreEqual(1, rc.Result.FusionPicked);
        }
    }
}
