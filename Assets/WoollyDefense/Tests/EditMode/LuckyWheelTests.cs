using System.Linq;
using NUnit.Framework;
using WoollyDefense.Data;
using WoollyDefense.Meta;

namespace WoollyDefense.Tests
{
    /// <summary>
    /// 행운의 돌림판 (v0.9 · Shop.xlsx LuckyWheel) — 데이터 · 하루 무료 · 광고 회전 제한 · 보상 지급 · 누적 보상 · 자정 초기화 · 확률.
    /// </summary>
    public class LuckyWheelTests
    {
        InstantAdProvider _ads;

        [SetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.CheckDaily();
            _ads = new InstantAdProvider();
            Ads.ResetForTests(_ads);
            LuckyWheel.Rnd = new Rng(1234);
        }

        [TearDown]
        public void TearDown()
        {
            Ads.ResetForTests();
            LuckyWheel.Rnd = new Rng(System.Environment.TickCount);
        }

        static long Owned(string key) => Outgame.Count(key);

        [Test]
        public void Data_SlotsAreValid_AndAdPlacementExists()
        {
            var slots = LuckyWheel.Slots();
            Assert.GreaterOrEqual(slots.Count, 2, "돌림판 칸이 없음");
            CollectionAssert.AreEqual(Enumerable.Range(1, slots.Count).ToList(), slots.Select(s => s.Slot).ToList(), "칸 번호는 1부터 빈 번호 없이");
            foreach (var s in slots)
            {
                Assert.Greater(s.Weight, 0, s.Key);
                Assert.Greater(s.RewardValue, 0, s.Key);
                Assert.IsTrue(s.RewardKey == "Gold" || s.RewardKey == "Gem" || s.RewardKey == "Stamina" || DB.Items.ContainsKey(s.RewardKey), s.Key + " 보상 키");
            }
            Assert.AreEqual(1f, slots.Sum(LuckyWheel.Chance), 1e-4f, "확률 합");
            Assert.IsNotNull(Ads.Row(LuckyWheel.AdKey), "AdPlacement AD_Wheel 없음");
            Assert.AreEqual("Rewarded", Ads.Row(LuckyWheel.AdKey).AdType);
            Assert.Greater(LuckyWheel.FreePerDay, 0, "GameRule LuckyWheelFreePerDay");
            foreach (var b in LuckyWheel.Bonuses()) Assert.LessOrEqual(b.SpinCount, LuckyWheel.MaxSpinsToday, b.Key + " — 하루에 닿을 수 없는 누적 횟수");
        }

        [Test]
        public void FreeSpin_OncePerDay_GrantsTheLandedSlot()
        {
            Assert.IsTrue(LuckyWheel.HasFree());
            long gold = Owned("Gold"), gem = Owned("Gem"), stamina = Owned("Stamina");
            var s = LuckyWheel.SpinFree();
            Assert.IsNotNull(s);
            Assert.IsTrue(s.Free);
            Assert.AreEqual(1, s.SpunToday);
            Assert.AreSame(LuckyWheel.Slots()[s.Index], s.Slot, "Index 가 뽑힌 칸을 가리켜야 함 (바늘 연출)");
            long before = s.Slot.RewardKey == "Gold" ? gold : s.Slot.RewardKey == "Gem" ? gem : s.Slot.RewardKey == "Stamina" ? stamina : 0;
            Assert.AreEqual(before, Owned(s.Slot.RewardKey), "돌아가는 동안은 아직 지급하지 않음 (위쪽 재화로 결과가 보이지 않게)");
            Assert.IsTrue(LuckyWheel.HasPending);
            Assert.IsTrue(LuckyWheel.ClaimPending());
            Assert.AreEqual(before + s.Slot.RewardValue, Owned(s.Slot.RewardKey), "멈춘 뒤 뽑힌 칸 보상 지급");
            Assert.IsFalse(LuckyWheel.HasPending);
            Assert.IsFalse(LuckyWheel.ClaimPending(), "두 번 받지 않음");
            Assert.AreEqual(before + s.Slot.RewardValue, Owned(s.Slot.RewardKey));
            Assert.IsFalse(LuckyWheel.HasFree(), "무료는 하루 1번");
            Assert.IsNull(LuckyWheel.SpinFree(), "무료를 다 쓰면 null");
            Assert.AreEqual(0, _ads.Shown, "무료 회전은 광고를 띄우지 않음");
        }

        [Test]
        public void AdSpins_LimitedByAdPlacement_AndCountTowardMissions()
        {
            LuckyWheel.SpinFree();
            int limit = LuckyWheel.AdLimit;
            Assert.Greater(limit, 0, "AD_Wheel DailyLimit");
            int got = 0;
            for (int i = 0; i < limit; i++)
                LuckyWheel.SpinWithAd(s => { got++; Assert.IsFalse(s.Free); }, msg => Assert.Fail("광고 회전 실패: " + msg));
            Assert.AreEqual(limit, got);
            Assert.AreEqual(0, LuckyWheel.AdLeft);
            Assert.AreEqual(1 + limit, LuckyWheel.SpunToday());
            Assert.AreEqual(limit, Outgame.DailyCount("C:WatchAd"), "광고 회전도 '광고 보기' 미션에 들어감");

            string why = null;
            LuckyWheel.SpinWithAd(s => Assert.Fail("하루 제한을 넘김"), msg => why = msg);
            Assert.AreEqual("오늘은 더 볼 수 없습니다", why);
        }

        [Test]
        public void AdClosedEarly_NoSpin_NoReward()
        {
            LuckyWheel.SpinFree();
            _ads.Result = AdResult.Closed;
            long gold = Owned("Gold"), gem = Owned("Gem");
            string why = null;
            LuckyWheel.SpinWithAd(s => Assert.Fail("광고를 끝까지 안 봤는데 돌아감"), msg => why = msg);
            Assert.AreEqual(Ads.ClosedText, why);
            Assert.AreEqual(1, LuckyWheel.SpunToday());
            Assert.AreEqual(gold, Owned("Gold"));
            Assert.AreEqual(gem, Owned("Gem"));
        }

        [Test]
        public void Bonus_GrantedOnceWhenSpinCountReached()
        {
            var bonuses = LuckyWheel.Bonuses();
            Assume.That(bonuses.Count, Is.GreaterThan(0), "누적 보상 데이터 없음");
            var spins = new System.Collections.Generic.List<WheelSpin> { LuckyWheel.SpinFree() };
            for (int i = 0; i < LuckyWheel.AdLimit; i++) LuckyWheel.SpinWithAd(s => spins.Add(s), msg => Assert.Fail(msg));
            foreach (var b in bonuses)
            {
                var at = spins.Where(s => s.Bonus.Any()).Select(s => s.SpunToday).ToList();
                Assert.Contains(b.SpinCount, at, b.Key + " 누적 보상이 그 회전에 붙어야 함");
            }
            Assert.AreEqual(bonuses.Count, spins.Sum(s => s.Bonus.Count), "누적 보상은 하루 한 번씩");

            // 받을 보상 = 칸 보상 + 누적 보상 합 (멈추기 전에 꺼져도 다음 실행 때 이만큼 지급)
            var expect = spins.SelectMany(s => new[] { s.Reward }.Concat(s.Bonus)).GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.Sum(l => l.Amount));
            var owned = expect.Keys.ToDictionary(k => k, Owned);
            Assert.IsTrue(LuckyWheel.ClaimPending());
            foreach (var kv in expect)
                Assert.AreEqual(System.Math.Min(owned[kv.Key] + kv.Value, kv.Key == "Stamina" ? 999 : long.MaxValue), Owned(kv.Key), kv.Key);
        }

        [Test]
        public void NewDay_ResetsFreeSpinAndCount()
        {
            LuckyWheel.SpinFree();
            LuckyWheel.SpinWithAd(s => { }, msg => Assert.Fail(msg));
            Assert.IsFalse(LuckyWheel.HasFree());
            Outgame.P.DailyDate = "2000-01-01";   // 어제 저장한 것처럼
            Assert.IsTrue(LuckyWheel.HasFree(), "자정이 지나면 무료 회전 다시");
            Assert.AreEqual(0, LuckyWheel.SpunToday());
            Assert.AreEqual(LuckyWheel.AdLimit, LuckyWheel.AdLeft);
        }

        [Test]
        public void Picks_FollowWeights()
        {
            var slots = LuckyWheel.Slots();
            var hits = new int[slots.Count];
            const int n = 20000;
            for (int i = 0; i < n; i++)
            {
                Outgame.P.DailyCounts.Clear();
                hits[LuckyWheel.SpinFree().Index]++;
            }
            for (int i = 0; i < slots.Count; i++)
            {
                float expect = LuckyWheel.Chance(slots[i]);
                Assert.AreEqual(expect, hits[i] / (float)n, 0.012f, $"{slots[i].Key} 확률 {expect:P1}");
            }
        }
    }
}
