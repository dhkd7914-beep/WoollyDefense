using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>런 이어 하기 — 저장 → JSON → 되살리기가 같은 상태를 만들고, 같은 날은 같은 판정이 나오며, 끝까지 진행되는지.</summary>
    public class RunSaveTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        static string Board(RunState s) => string.Join(",", s.Board.Slots.Select(m => m == null ? "-" : $"{m.UnitKey}*{m.Star}#{m.Uid}"));

        [Test]
        public void RoundTrip_SameState_SameNextDay_AndFinishes()
        {
            var rc = new RunController(new RunState(DB.Stages["S_02"], RunLoadout.CreateDefault("10002_Shield"), 11));
            rc.Begin();
            int guard = 0;
            while (!(rc.CanNextDay && rc.S.Day >= 4) && rc.Result == null && guard++ < 5000) AutoPlayer.Step(rc);
            Assert.IsNull(rc.Result, "4일차 전에 런이 끝남");
            Assert.IsTrue(rc.CanNextDay);

            var json = JsonUtility.ToJson(RunSave.Capture(rc));
            var sv = JsonUtility.FromJson<RunSave>(json);
            var s2 = sv.CreateState();
            var rc2 = new RunController(s2);
            rc2.Resume(sv);

            var s = rc.S;
            Assert.AreEqual(s.Day, s2.Day);
            Assert.AreEqual(rc.Started, rc2.Started);
            Assert.AreEqual(s.HeroHp, s2.HeroHp, 0.01f);
            Assert.AreEqual(s.HeroMaxHp, s2.HeroMaxHp, 0.01f);
            Assert.AreEqual(s.BarricadeHp, s2.BarricadeHp, 0.01f);
            Assert.AreEqual(s.BarricadeMax, s2.BarricadeMax, 0.01f);
            Assert.AreEqual(s.Coin, s2.Coin);
            Assert.AreEqual(s.Extras.Count, s2.Extras.Count);
            CollectionAssert.AreEqual(s.RunSkills, s2.RunSkills);
            CollectionAssert.AreEqual(s.AcquiredChoices, s2.AcquiredChoices);
            Assert.AreEqual(s.Mods.Count, s2.Mods.Count);
            Assert.AreEqual(Board(s), Board(s2), "미니언 칸");
            CollectionAssert.AreEqual(s.Player.Add, s2.Player.Add, "스탯 (Add)");
            CollectionAssert.AreEqual(s.Player.Rate, s2.Player.Rate, "스탯 (Rate)");
            Assert.AreEqual(s.FailStreak, s2.FailStreak);
            Assert.AreEqual(s.Kills, s2.Kills);
            Assert.AreEqual(rc.Log.Cards.Count + 1, rc2.Log.Cards.Count, "로그 + '이어서 진행' 한 줄");
            Assert.IsTrue(rc2.CanNextDay);

            // 날마다 시드가 고정이라 같은 날은 같은 판정
            rc.NextDay();
            rc2.NextDay();
            Assert.AreEqual(rc.Judge.Result, rc2.Judge.Result, "같은 날 판정");

            guard = 0;
            while (rc2.Result == null && guard++ < 20000) if (!AutoPlayer.Step(rc2)) break;
            Assert.IsNotNull(rc2.Result, "이어 한 런이 끝까지 진행되지 않음");
        }

        [Test]
        public void TenDays_MigratesBestAndClaimedChestsOnlyOnce()
        {
            var original = Outgame.P;
            try
            {
                var p = new PlayerProfile();
                p.Stages.Add(new StageSave { Key = "S_11", BestDay = 5, ClaimedChests = { 5 } });
                p.Stages.Add(new StageSave { Key = "S_02", BestDay = 10, ClaimedChests = { 5, 10 } });
                p.Stages.Add(new StageSave { Key = "S_03", BestDay = 30, Cleared = true, ClaimedChests = { 10, 20, 30 } });
                p.Stages.Add(new StageSave { Key = "S_93", BestDay = 19, ClaimedChests = { 10 } });
                Outgame.UseProfile(p);
                Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(p)));
                CollectionAssert.AreEqual(new[] { 5 }, Outgame.StageSave("S_11").ClaimedChests);
                CollectionAssert.AreEqual(new[] { 3, 6 }, Outgame.StageSave("S_02").ClaimedChests);
                Assert.AreEqual(6, Outgame.StageSave("S_02").BestDay);
                CollectionAssert.AreEqual(new[] { 3, 6, 10 }, Outgame.StageSave("S_03").ClaimedChests);
                Assert.AreEqual(10, Outgame.StageSave("S_03").BestDay);
                Assert.IsTrue(Outgame.StageSave("S_03").Cleared);
                Assert.IsFalse(Outgame.ChestReady(DB.Stages["S_03"]));
                Assert.AreEqual(5, Outgame.StageSave("S_93").BestDay);
                Assert.IsFalse(Outgame.ChestReady(DB.Stages["S_93"]));
            }
            finally { Outgame.UseProfile(original ?? new PlayerProfile()); }
        }

        [TestCase("S_02", 10, RunSaveMode.Ready, null)]
        [TestCase("S_03", 29, RunSaveMode.Ready, null)]
        [TestCase("S_12", 10, RunSaveMode.WaveReward, "CG_Boss")]
        [TestCase("S_93", 28, RunSaveMode.WaveReward, "CG_Normal")]
        [TestCase("S_02", 15, RunSaveMode.BattleStart, null)]
        [TestCase("S_100", 25, RunSaveMode.Revive, null)]
        public void TenDays_LegacyProgressStillRequiresFinalBattle(string stage, int day, RunSaveMode mode, string reward)
        {
            var sv = new RunSave { StageKey = stage, Day = day, Started = true, Mode = (int)mode,
                Loadout = SavedLoadout.From(RunLoadout.CreateDefault()), RunId = "legacy", Coin = 321,
                HeroHp = 500, Kills = 73, WaveFrame = 135, WaveOrigin = "legacy",
                Outcome = Battle.BattleOutcome.BossEscaped, BossPercent = 5 };
            sv = JsonUtility.FromJson<RunSave>(JsonUtility.ToJson(sv));
            sv.MigrateSchedule();
            sv.MigrateSchedule();
            Assert.AreEqual(9, sv.ClearedDays);
            Assert.AreEqual(0, sv.WaveFrame);
            var rc = new RunController(sv.CreateState());
            rc.Resume(sv);
            Assert.AreEqual("legacy", rc.S.RunId);
            Assert.AreEqual(321, rc.S.Coin);
            Assert.AreEqual(73, rc.S.Kills);
            if (mode == RunSaveMode.Ready) rc.NextDay();
            if (mode == RunSaveMode.WaveReward)
            {
                Assert.AreEqual(reward, rc.Choice?.Group.Key);
                return;
            }
            if (mode == RunSaveMode.Revive)
            {
                Assert.IsTrue(rc.AwaitingRevive);
                rc.Revive();
                Assert.IsNotNull(rc.Battle);
            }
            Assert.IsNull(rc.Result);
            Assert.AreEqual(10, rc.S.Day);
            Assert.AreEqual("WR_FinalBoss", rc.S.Today.WaveRuleKey);
        }

        [Test]
        public void TenDays_ReplayedLegacyBattleDoesNotCountTheSameKillsTwice()
        {
            var sv = new RunSave { StageKey = "S_02", Day = 7, Started = true, WaveFrame = 444,
                WaveStartKnown = true, ReviveUsed = true, Mode = (int)RunSaveMode.BattleStart,
                WaveKills = 50, WaveExp = 65, Kills = 55, KillExp = 72 };
            sv.MigrateSchedule();
            Assert.AreEqual(7, sv.Day);
            Assert.AreEqual(50, sv.Kills);
            Assert.AreEqual(65, sv.KillExp);
            Assert.IsTrue(sv.ReviveUsed);
        }

        [Test]
        public void TenDays_FinishedSaveKeepsSettlementAndNewReviveIsUntouched()
        {
            var sv = new RunSave { StageKey = "S_13", Day = 30, IsFinished = true,
                Finished = new RunResult { Victory = true, SurvivedDays = 30, KillExp = 432 } };
            sv.MigrateSchedule();
            Assert.AreEqual(10, sv.Day);
            Assert.AreEqual(10, sv.Finished.SurvivedDays);
            Assert.AreEqual(432, sv.Finished.KillExp);
            var rc = new RunController(new RunState(DB.Stages["S_13"], RunLoadout.CreateDefault(), 42) { Day = 10 });
            var fresh = RunSave.Capture(rc, RunSaveMode.Revive);
            fresh.WaveFrame = 66;
            fresh.MigrateSchedule();
            Assert.AreEqual(66, fresh.WaveFrame);
            Assert.AreEqual(10, fresh.Day);
        }

        [Test]
        public void RetiredMinionsRestoreProgressAndBoard()
        {
            var original = Outgame.P;
            var profile = new PlayerProfile();
            var save = new RunSave { StageKey = "S_01", Day = 1, Loadout = SavedLoadout.From(RunLoadout.CreateDefault()) };
            for (int i = 0; i < DB.RetiredMinions.Length; i++)
            {
                var entry = DB.RetiredMinions[i];
                PlayerProfile.Set(profile.MinionLevels, entry.oldUnit, 8);
                PlayerProfile.Set(profile.MinionLevels, entry.unit, 3);
                PlayerProfile.Set(profile.Items, Outgame.MinionCardKey(entry.oldUnit), 13);
                PlayerProfile.Set(profile.Items, Outgame.MinionCardKey(entry.unit), 7);
                save.Minions.Add(new SavedMinion { Slot = i, Uid = 42 + i, Star = 3, Unit = entry.oldUnit });
                save.Loadout.UnlockedMinions.Add(entry.oldUnit);
                save.Loadout.BonusTags.Add(entry.oldTag);
                save.Loadout.BonusValues.Add(0.18f);
            }
            try
            {
                Outgame.UseProfile(profile);
                Outgame.UseProfile(profile);
                var state = save.CreateState();
                for (int i = 0; i < DB.RetiredMinions.Length; i++)
                {
                    var entry = DB.RetiredMinions[i];
                    Assert.AreEqual(8, Outgame.MinionLevel(entry.unit));
                    Assert.AreEqual(20L, PlayerProfile.Get(profile.Items, Outgame.MinionCardKey(entry.unit)));
                    Assert.AreEqual(entry.unit, state.Board.Slots[i].UnitKey);
                    Assert.AreEqual(3, state.Board.Slots[i].Star);
                    Assert.AreEqual(42 + i, state.Board.Slots[i].Uid);
                    Assert.AreEqual(1, state.Loadout.UnlockedMinions.Count(k => k == entry.unit));
                    Assert.AreEqual(0.18f, state.Loadout.MinionLevelBonus[entry.tag]);
                }
            }
            finally { Outgame.UseProfile(original ?? new PlayerProfile()); }
        }

        [Test]
        public void ReviveAfterJsonPreservesCurrentWaveCounters()
        {
            Outgame.UseProfile(Outgame.NewProfile());
            var state = new RunState(DB.Stages["S_02"], Outgame.BuildLoadout(), 1002);
            var rc = new RunController(state, true);
            rc.Begin();
            // 승급이나 공방 밸런스와 무관하게 피해를 받으면 쓰러지는 조건으로 시작한다.
            for (int guard = 0; !rc.AwaitingRevive && guard < 5000 && rc.Result == null; guard++)
            {
                if (rc.AwaitingBattleStart)
                {
                    state.HeroHp = 1f;
                    state.BarricadeHp = 0f;
                }
                AutoPlayer.Step(rc, false);
            }
            Assert.IsTrue(rc.AwaitingRevive);
            var saved = JsonUtility.FromJson<RunSave>(JsonUtility.ToJson(RunSave.Capture(rc, RunSaveMode.Revive)));
            var restored = new RunController(saved.CreateState());
            restored.Resume(saved);
            Assert.IsTrue(restored.AwaitingRevive);
            int kills = rc.S.Kills, exp = rc.S.KillExp;
            rc.Revive();
            restored.Revive();
            Assert.AreEqual(kills, rc.S.Kills);
            Assert.AreEqual(exp, rc.S.KillExp);
            Assert.Greater(rc.S.Kills, 0);
            Assert.AreEqual(rc.S.Kills, restored.S.Kills);
            Assert.AreEqual(rc.S.KillExp, restored.S.KillExp);
            Assert.AreEqual(rc.S.RetryBossHealth, restored.S.RetryBossHealth);
        }

        [Test]
        public void PaidRerollRestoresCardsAndAllowance()
        {
            Outgame.UseProfile(Outgame.NewProfile());
            var stage = DB.Stages["S_01"];
            var rc = new RunController(new RunState(stage, Outgame.BuildLoadout(), 123), true);
            rc.Begin();
            var entry = RunSave.Capture(rc);
            void ReachPaidHand(RunController game)
            {
                for (int guard = 0; guard < 500 && (game.Choice == null || game.Choice.AdRerollsLeft == 0); guard++)
                {
                    if (game.AwaitingBattleStart) game.ConfirmBattleStart();
                    else if (!AutoPlayer.Step(game)) break;
                }
            }
            ReachPaidHand(rc);
            Assert.IsNotNull(rc.Choice);
            Assert.IsTrue(rc.CanReroll);
            var previous = rc.Choice.Cards.Select(c => c.Key).ToArray();
            rc.RerollChoice();
            var cards = rc.Choice.Cards.Select(c => c.Key).ToArray();
            Assert.IsNotEmpty(cards.Except(previous).ToList());
            var restarted = new RunController(entry.CreateState(), true);
            restarted.Resume(entry);
            for (int guard = 0; guard < 500 && (restarted.Choice == null || restarted.Choice.Group.Key != rc.Choice.Group.Key || restarted.S.Day != rc.S.Day); guard++)
            {
                if (restarted.AwaitingBattleStart) restarted.ConfirmBattleStart();
                else if (!AutoPlayer.Step(restarted)) break;
            }
            Assert.IsNotNull(restarted.Choice);
            CollectionAssert.AreEqual(cards, restarted.Choice.Cards.Select(c => c.Key));
            Assert.AreEqual(rc.Choice.AdRerollsLeft, restarted.Choice.AdRerollsLeft);
        }

        [Test]
        public void StageChestBatchAndSettlementAreIdempotent()
        {
            Outgame.UseProfile(Outgame.NewProfile());
            var stage = DB.Stages["S_01"];
            var result = new RunResult { Victory = true, SurvivedDays = 10, Kills = 75, KillExp = 75 };
            Outgame.Settle(stage, result, "same-run");
            long gold = Outgame.Count("Gold");
            Outgame.Settle(stage, result, "same-run");
            Assert.AreEqual(gold, Outgame.Count("Gold"));
            Assert.AreEqual(1, Outgame.StageSave(stage.Key).ClearCount);
            Assert.IsNotEmpty(Outgame.ClaimReadyChests(stage));
            Assert.IsEmpty(Outgame.ClaimReadyChests(stage));
        }

        [Test]
        public void Load_RejectsUnknownStage()
        {
            var sv = new RunSave { StageKey = "S_NOPE", Loadout = SavedLoadout.From(RunLoadout.CreateDefault()) };
            Assert.IsNull(sv.Stage);
        }
    }
}
