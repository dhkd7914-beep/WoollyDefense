using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    public class ReleaseFeedbackTests
    {
        bool saving;
        PlayerProfile previous;

        [SetUp]
        public void Start()
        {
            saving = Outgame.SaveEnabled;
            previous = Outgame.P;
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
        }

        [TearDown]
        public void End()
        {
            Outgame.UseProfile(previous ?? Outgame.NewProfile());
            Outgame.SaveEnabled = saving;
        }

        static T Reload<T>(T source) => JsonUtility.FromJson<T>(JsonUtility.ToJson(source));

        [Test]
        public void MailAndBothTenPulls_WorkOncePerProfile()
        {
            Assert.AreEqual(1, Outgame.P.Heroes.Count(h => h.Unlocked));
            Assert.AreEqual(2, DB.HeroUnlocks.Values.Count(u => u.UnlockType == "StageClear"));
            Assert.AreEqual(4, DB.HeroUnlocks.Values.Count(u => u.UnlockType == "Gacha"));
            Assert.IsTrue(Outgame.ClaimWelcome());
            Assert.AreEqual(2100, Outgame.P.Gem);
            var results = Outgame.Pull(DB.GachaProducts.Single(x => x.Key == "Hero_10"));
            Assert.AreEqual(10, results.Count);
            Assert.IsTrue(results.Any(x => x.IsNew && x.RewardType == "Hero"));
            foreach (var item in results.Where(x => x.RewardType == "Hero"))
            {
                string hero = item.Key.Substring(10);
                Assert.AreEqual("Gacha", DB.HeroUnlocks[hero].UnlockType);
                Assert.IsTrue(Outgame.GetHero(hero).Unlocked);
            }
            Assert.AreEqual(10, Outgame.Pull(DB.GachaProducts.Single(x => x.Key == "Lam_10")).Count);
            Outgame.UseProfile(Reload(Outgame.P));
            Assert.IsFalse(Outgame.HeroGuarantee);
            Assert.IsFalse(Outgame.ClaimWelcome());
            Assert.AreEqual(120, Outgame.P.Gem);
            Assert.AreEqual(3000, DB.ShopProducts.Where(x => x.AdPlacementKey == "AD_GemSmall" ||
                x.AdPlacementKey == "AD_GemBig").Sum(x => x.LimitCount * x.RewardValue));
        }

        [Test]
        public void ClearedStage_BlocksStartAndOldSave_ButKeepsChestAndNextStage()
        {
            var first = DB.Stages["S_01"];
            var second = DB.Stages["S_02"];
            Assert.IsFalse(Outgame.CanStart(second));
            Assert.IsNotNull(Outgame.StartRun(first, 101));
            var oldRun = Outgame.P.EntryCheckpoint;
            Assert.IsTrue(oldRun.CanResume);
            Outgame.Settle(first, new RunResult { Victory = true, SurvivedDays = first.TotalDays }, oldRun.RunId);
            Assert.AreEqual(second.Key, Outgame.P.SelectedStage);
            var oldProfile = Reload(Outgame.P);
            oldProfile.SelectedStage = first.Key;
            oldProfile.EntryCheckpoint = oldRun;
            Outgame.UseProfile(oldProfile);
            Assert.AreEqual(second.Key, Outgame.LobbyStage.Key);
            Assert.IsNull(Outgame.P.EntryCheckpoint);
            Assert.IsFalse(oldRun.CanResume);
            int stamina = Outgame.P.Stamina;
            long plays = PlayerProfile.Get(Outgame.P.Counters, "C:PlayStage");
            Assert.IsFalse(Outgame.CanStart(first));
            Assert.IsNull(Outgame.StartRun(first, 102));
            Assert.IsNull(Outgame.P.EntryCheckpoint);
            Assert.AreEqual(stamina, Outgame.P.Stamina);
            Assert.AreEqual(plays, PlayerProfile.Get(Outgame.P.Counters, "C:PlayStage"));
            Assert.IsTrue(Outgame.ChestReady(first));
            Assert.IsNotEmpty(Outgame.ClaimReadyChests(first));
            Assert.IsEmpty(Outgame.ClaimReadyChests(first));
            Assert.IsNotNull(Outgame.StartRun(second, 103));
        }

        [Test]
        public void DefeatAllowsRetry_AndFinalClearLeavesNoPlayableStage()
        {
            var first = DB.StageList.First();
            Outgame.Settle(first, new RunResult { SurvivedDays = 2 });
            Assert.IsNotNull(Outgame.StartRun(first));
            var last = DB.StageList.Last();
            foreach (var stage in DB.StageList)
            {
                Assert.IsTrue(Outgame.StagePlayable(stage), stage.Key);
                Assert.AreEqual(stage == last, Outgame.StagePlayable(last));
                Outgame.StageSave(stage.Key).Cleared = true;
                Assert.IsFalse(Outgame.StagePlayable(stage));
            }
            Outgame.StageSave(last.Key).Cleared = false;
            Outgame.UseProfile(Reload(Outgame.P));
            Assert.AreEqual(last.Key, Outgame.P.SelectedStage);
            Outgame.Settle(last, new RunResult { Victory = true, SurvivedDays = last.TotalDays });
            Outgame.UseProfile(Reload(Outgame.P));
            Assert.AreEqual(last.Key, Outgame.LobbyStage.Key);
            Assert.IsFalse(DB.StageList.Any(Outgame.StagePlayable));
            Assert.IsNull(Outgame.StartRun(last));
        }

        [Test]
        public void Training_KeepsHighestAndRefundsOnce()
        {
            var p = Outgame.NewProfile();
            p.Heroes.Add(new HeroSave { Key = "10001_Captain", Unlocked = true, Level = 3, TrainHp = 1, TrainCrit = 1 });
            p.Heroes.Add(new HeroSave { Key = "10007_SporeKeeper", Unlocked = true, Level = 2, TrainHp = 2, TrainAtk = 2 });
            PlayerProfile.Set(p.Talents, "TL_ReviveBarricade", 2);
            Outgame.UseProfile(Reload(p));
            Outgame.UseProfile(Reload(Outgame.P));
            Assert.AreEqual(1540, Outgame.P.Gold);
            Assert.AreEqual(425, Outgame.P.Gem);
            Assert.AreEqual(2, Outgame.P.SharedHp);
            Assert.AreEqual(2, Outgame.P.SharedAtk);
            Assert.AreEqual(1, Outgame.P.SharedCrit);
            var spore = Outgame.GetHero("10007_SporeKeeper");
            Assert.IsTrue(spore.Unlocked);
            Assert.AreEqual(2, spore.Level);
            Assert.IsTrue(Outgame.Train(spore, DB.HeroTrainings.First(t => t.Key == "TR_MaxHP")));
            Assert.AreEqual(3, Outgame.TrainLevel(Outgame.CurrentHero, "TR_MaxHP"));
        }

        [Test]
        public void EveryMap_AllVisiblePositionsCanBeUsed()
        {
            foreach (var stage in DB.StageList)
            {
                var s = new RunState(stage, Outgame.BuildLoadout(), 3);
                Assert.AreEqual(12, s.Board.Order.Distinct().Count(), stage.Key);
                Assert.AreEqual(s.Board.Order.Length, s.Board.SlotCount, stage.Key);
                Assert.AreEqual(s.Map.Slots.Length, s.Board.SlotCount, stage.Key);
            }
        }

        [TestCase(4)]
        [TestCase(9)]
        public void Visit_PaysOnceWithoutFight(int day)
        {
            bool merchant = false, weaver = false, wheel = false;
            for (int seed = 1; seed <= 24; seed++)
            {
                var s = new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), seed);
                var rc = new RunController(s);
                rc.Begin();
                s.Day = day;
                rc.NextDay();
                rc.ConfirmJudge();
                Assert.IsTrue(rc.VisitDay);
                int wool = s.Coin, gain = Mathf.RoundToInt(s.Today.RunCoinReward * s.CoinGainMul);
                if (rc.Shop != null)
                {
                    merchant = true;
                    CollectionAssert.AreEqual(new[] { 60, 90, 120 }, rc.Shop.Offers.Select(o => o.Price));
                    rc.SkipShop();
                }
                else
                {
                    Assert.IsNotNull(rc.Scene);
                    if (s.EventPicks.ContainsKey("EV_N_Weaver"))
                    {
                        weaver = true;
                        CollectionAssert.AreEqual(new[] { 80, 100, 120 }, rc.Scene.Options.Select(o => o.Cost));
                    }
                    else wheel |= s.EventPicks.ContainsKey("EV_N_Wheel");
                    rc.CloseScene();
                }
                Assert.IsNull(rc.Battle);
                Assert.IsFalse(rc.AwaitingBattleStart);
                Assert.AreEqual(wool + gain, s.Coin);
                if (day == 4)
                {
                    Assert.IsNotNull(rc.Choice);
                    var sv = Reload(RunSave.Capture(rc, RunSaveMode.WaveReward));
                    rc = new RunController(sv.CreateState());
                    rc.Resume(sv);
                    Assert.IsTrue(rc.VisitDay);
                    Assert.IsNotNull(rc.Choice);
                    rc.PickChoice(0);
                    Assert.IsNull(rc.Battle);
                }
                Assert.IsTrue(rc.CanNextDay);
                Assert.AreEqual(day, RunSave.Capture(rc).ClearedDays);
                rc.NextDay();
                Assert.AreEqual(day + 1, rc.S.Day);
                Assert.IsFalse(rc.VisitDay);
                Assert.AreEqual(day == 9 ? "FinalBoss" : "Elite", rc.S.TodayRule.WaveType);
            }
            Assert.IsTrue(weaver && (day == 4 ? merchant : wheel));
        }

        [Test]
        public void BossRevive_RetainsEnemiesAndClockAcrossBothCheckpoints()
        {
            var s = new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), 1007);
            var initial = new RunController(s);
            initial.Begin();
            s.Day = 10;
            s.BarricadeHp = 0;
            s.HeroHp = 12;
            s.Board.Summon(s.Board.Create("10201_SwordLam", 1), new System.Collections.Generic.List<MergeInfo>(), out int from);
            var begin = RunSave.Capture(initial, RunSaveMode.BattleStart);
            begin.Started = true;
            var rc = new RunController(begin.CreateState());
            rc.Resume(begin);
            rc.Tick(.1f);
            int to = rc.S.Board.Order.Last();
            Assert.IsTrue(rc.TryReposition(from, to, rc.S.Board.Slots[from]));
            rc.RunBattleToEnd();
            Assert.IsTrue(rc.AwaitingRevive);
            var w = rc.Battle;
            Assert.IsNotNull(w.Boss);
            float time = w.TimeLeft, hp = w.Boss.Hp, dist = w.Boss.Dist;
            var pending = Reload(RunSave.Capture(rc, RunSaveMode.Revive));
            var restored = new RunController(pending.CreateState());
            restored.Resume(pending);
            Assert.IsNotNull(restored.Battle);
            restored.Revive();
            var accepted = Reload(RunSave.Capture(restored, RunSaveMode.BattleStart));
            var resumed = new RunController(accepted.CreateState());
            resumed.Resume(accepted);
            rc.Revive();
            Assert.AreSame(w, rc.Battle);
            foreach (var run in new[] { rc, restored, resumed })
            {
                Assert.IsTrue(run.S.ReviveUsed);
                Assert.AreEqual(RunPhase.Battle, run.Phase);
                Assert.AreEqual(time, run.Battle.TimeLeft);
                Assert.AreEqual(hp, run.Battle.Boss.Hp);
                Assert.AreEqual(dist, run.Battle.Boss.Dist);
                Assert.AreEqual(0, run.S.BarricadeHp);
                Assert.AreEqual(run.S.HeroMaxHp, run.S.HeroHp);
                Assert.AreEqual(w.Enemies.Count, run.Battle.Enemies.Count);
                Assert.IsNotNull(run.S.Board.Slots[to]);
                run.Tick(.1f);
                Assert.Less(run.Battle.TimeLeft, time);
            }
        }
    }
}
