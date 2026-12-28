using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    public class DeferredRewardTests
    {
        [SetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.P.WelcomeClaimed = true;
            Outgame.CheckDaily();
            Outgame.CheckWeekly();
        }

        static long Held(string key) => PlayerProfile.Get(Outgame.P.DeferredRewards, key);

        [Test]
        public void MissionBatch_PreservesRemainderAcrossReloadAndPartialClaims()
        {
            Outgame.TrackLogin();
            Outgame.P.Gem = Outgame.CurrencyCap - 2;
            Assert.AreEqual(2, Outgame.ClaimAllMissions(Outgame.Daily)["Gem"]);
            Assert.AreEqual(8, Held("Gem"));
            Assert.IsTrue(Outgame.HasMail);
            Assert.IsEmpty(Outgame.ClaimAllMissions(Outgame.Daily));
            Assert.IsEmpty(Outgame.ClaimDeferredRewards());
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(Outgame.P)));
            Outgame.P.Gem -= 3;
            var first = Outgame.ClaimDeferredRewards().Single();
            Assert.AreEqual(3, first.Amount);
            Assert.AreEqual(5, first.Deferred);
            Assert.AreEqual(5, Held("Gem"));
            Outgame.P.Gem -= 20;
            Assert.AreEqual(5, Outgame.ClaimDeferredRewards().Single().Amount);
            Assert.AreEqual(Outgame.CurrencyCap - 15, Outgame.P.Gem);
            Assert.IsFalse(Outgame.HasMail);
            Assert.IsEmpty(Outgame.ClaimDeferredRewards());
        }

        [Test]
        public void SingleMission_FullWalletKeepsEntireRewardOnce()
        {
            Outgame.P.Gem = Outgame.CurrencyCap;
            Outgame.TrackLogin();
            var mission = DB.Missions.First(m => m.Type == Outgame.Daily && m.Counter == "Login");
            Assert.IsTrue(Outgame.ClaimMission(mission, out var line));
            Assert.AreEqual(0, line.Amount);
            Assert.AreEqual(mission.RewardValue, line.Deferred);
            Assert.IsFalse(Outgame.ClaimMission(mission));
            Assert.AreEqual(mission.RewardValue, Held(mission.RewardKey));
        }

        [Test]
        public void Wheel_TransfersOnlyUnpaidStaminaAndDoesNotReplay()
        {
            Outgame.P.Stamina = 998;
            PlayerProfile.Add(Outgame.P.Counters, "WHEEL_PENDING:Stamina", 5);
            Assert.IsTrue(LuckyWheel.ClaimPending(out var lines));
            Assert.AreEqual(1, lines.Single().Amount);
            Assert.AreEqual(4, lines.Single().Deferred);
            Assert.AreEqual(999, Outgame.P.Stamina);
            Assert.IsFalse(LuckyWheel.ClaimPending());
            Assert.AreEqual(4, Held("Stamina"));
            Outgame.P.Stamina -= 5;
            Assert.AreEqual(4, Outgame.ClaimDeferredRewards().Single().Amount);
            Assert.AreEqual(998, Outgame.P.Stamina);
        }

        [Test]
        public void FirstClear_CombinesScrollOverflowAndCannotSettleTwice()
        {
            var stage = DB.StageList[0];
            var result = new RunResult { Victory = true, SurvivedDays = 10 };
            PlayerProfile.Set(Outgame.P.Items, "HeroScroll", 999998);
            var st = Outgame.Settle(stage, result, "deferred-first");
            var line = Outgame.TotalRewards(st.Rewards).Single(r => r.Key == "HeroScroll");
            Assert.AreEqual(1, line.Amount);
            Assert.AreEqual(4, line.Deferred);
            Assert.AreEqual(999999, Outgame.Count("HeroScroll"));
            Assert.IsEmpty(Outgame.Settle(stage, result, "deferred-first").Rewards);
            Assert.AreEqual(4, Held("HeroScroll"));
            PlayerProfile.Add(Outgame.P.Items, "HeroScroll", -4);
            Assert.AreEqual(4, Outgame.ClaimDeferredRewards().Single().Amount);
            Assert.AreEqual(999999, Outgame.Count("HeroScroll"));
        }

        [Test]
        public void Defeat_FullCurrencyDoesNotCreateBonusOrDuplicateMail()
        {
            var stage = DB.StageList[0];
            Outgame.P.Gold = Outgame.P.Gem = Outgame.CurrencyCap;
            var st = Outgame.Settle(stage, new RunResult { SurvivedDays = 9 }, "deferred-loss");
            var gold = Outgame.DefeatReward(stage, 9).Where(r => r.Key == "Gold").Sum(r => r.Amount);
            Assert.Greater(gold, 0);
            Assert.IsFalse(Outgame.DoubleRunRewards(st));
            Assert.AreEqual(gold, Held("Gold"));
            Outgame.P.Gold -= gold;
            Assert.AreEqual(gold, Outgame.ClaimDeferredRewards().Single().Amount);
            Assert.AreEqual(Outgame.CurrencyCap, Outgame.P.Gold);
        }

        [Test]
        public void OldSave_InitializesMailboxAndKeepsOtherRefundsSeparate()
        {
            Outgame.P.DeferredRewards = null;
            Outgame.P.PendingTrainingGold = 25;
            Outgame.UseProfile(Outgame.P);
            Assert.IsEmpty(Outgame.ClaimDeferredRewards());
            Assert.AreEqual(25, Outgame.P.PendingTrainingGold);
            Assert.IsTrue(Outgame.HasMail);
        }
    }
}
