using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    public class PlayerFeedbackTests
    {
        const string Sword = "10201_SwordLam";
        PlayerProfile _previous;
        bool _saving;

        [SetUp]
        public void Setup()
        {
            DB.Load();
            _previous = Outgame.P;
            _saving = Outgame.SaveEnabled;
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.P.AccountLevel = 10;
        }

        [TearDown]
        public void Restore()
        {
            Outgame.UseProfile(_previous ?? Outgame.NewProfile());
            Outgame.SaveEnabled = _saving;
        }

        [Test]
        public void Merge_TwelveCopiesReachFourAndFullBoardReachesFive()
        {
            var board = new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), 3).Board;
            var merges = new List<MergeInfo>();
            for (int i = 0; i < 12; i++) board.Summon(board.Create(Sword, 1), merges, out _);
            Assert.AreEqual(4, board.All().Single().Star);
            while (board.FirstEmpty() >= 0) board.Summon(board.Create("10102_BowLam", 5), merges, out _);
            Assert.AreEqual(SummonOutcome.Merged, board.Summon(board.Create(Sword, 4), merges, out int slot));
            Assert.AreEqual(5, board.Slots[slot].Star);
            Assert.AreEqual(board.SlotCount, board.Count);
            Assert.AreEqual(SummonOutcome.Overflow, board.Summon(board.Create(Sword, 5), merges, out _));
        }

        [Test]
        public void Workshop_PromotesSameLamToFive_WithoutChargingForEmptyBoard()
        {
            var s = new RunState(DB.Stages["S_03"], Outgame.BuildLoadout(), 19) { Day = 2, Coin = 1200 };
            var save = RunSave.Capture(new RunController(s));
            save.Started = true;
            var rc = new RunController(save.CreateState(), true);
            rc.Resume(save);
            rc.OpenWorkshop();
            var index = rc.Shop.Offers.FindIndex(o => o.Effect.EffectType == "MinionStarUp");
            Assert.IsFalse(rc.CanBuy(rc.Shop.Offers[index]));
            rc.SkipShop();
            rc.DebugSummon(Sword, 1);
            for (int star = 1; star <= 4; star++)
            {
                rc.OpenWorkshop();
                Assert.AreEqual(80 << (star - 1), rc.Shop.Offers[index].Price);
                rc.BuyShop(index);
                Assert.AreEqual(star + 1, rc.S.Board.All().Single().Star);
                Assert.IsFalse(rc.CanOpenWorkshop);
                Assert.AreEqual(0, rc.S.WorkshopTraining);
                save = RunSave.Capture(rc);
                save.Day++;
                rc = new RunController(save.CreateState(), true);
                rc.Resume(save);
            }
            Assert.AreEqual(0, rc.S.Coin);
            Assert.AreEqual(5, rc.S.Board.All().Single().Star);
        }

        [TestCase(2, 3)]
        [TestCase(3, 4)]
        [TestCase(4, 4)]
        public void DayTwelve_AssistsOnlyBelowFourStars(int star, int expected)
        {
            var s = new RunState(DB.Stages["S_03"], Outgame.BuildLoadout(), 7) { Day = 12 };
            var rc = new RunController(s, true);
            rc.DebugSummon(Sword, star);
            rc.NextDay();
            rc.Judge.Result = JudgeResult.Fail;
            for (int i = 0; i < 20 && !rc.AwaitingBattleStart; i++) AutoPlayer.Step(rc);
            Assert.IsTrue(rc.AwaitingBattleStart);
            Assert.AreEqual(expected, s.Board.All().Max(m => m.Star));
            var save = RunSave.Capture(rc, RunSaveMode.BattleStart);
            var restored = new RunController(save.CreateState(), true);
            restored.Resume(save);
            Assert.AreEqual(expected, restored.S.Board.All().Max(m => m.Star));
        }

        [Test]
        public void LuckRing_EveryLevelLowersDailyFailureUntilZero()
        {
            var ring = Outgame.AddEquip("EQ_R01_M");
            Outgame.Equip(ring);
            float previous = 1f;
            for (int level = 1; level <= 60; level++)
            {
                ring.Level = level;
                var state = new RunState(DB.Stages["S_03"], Outgame.BuildLoadout(), 2) { Day = 3 };
                var judge = new RunController(state).MakeJudge(false);
                if (previous > 0f) Assert.Less(judge.Fail, previous, $"Lv.{level}");
                Assert.GreaterOrEqual(judge.Fail, 0f);
                Assert.AreEqual(1f, judge.Fail + judge.Normal + judge.Great, 1e-5f);
                previous = judge.Fail;
            }
            Assert.AreEqual(0f, previous);
        }

        [TestCase("Common", 30)]
        [TestCase("Rare", 27)]
        public void ExcessCards_LevelPastFifteenAndKeepBattleBonus(string grade, int max)
        {
            var unit = DB.MinionTypes.First(m => m.Grade == grade);
            var key = unit.MinionKey;
            var card = Outgame.MinionCardKey(key);
            if (!Outgame.MinionOwned(key)) Outgame.Grant(card, 1);
            PlayerProfile.Set(Outgame.P.MinionLevels, key, 15);
            long cost = DB.MinionLevels[grade].Values.Where(r => r.Level > 15).Sum(r => r.NeedCount);
            Outgame.Grant(card, cost);
            Outgame.Grant("Gold", 100000);
            for (int i = 16; i <= max; i++) Assert.IsTrue(Outgame.LevelUpMinion(key));
            Assert.IsFalse(Outgame.LevelUpMinion(key));
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(Outgame.P)));
            Assert.AreEqual(max, Outgame.MinionLevel(key));
            Assert.AreEqual(0, Outgame.Count(card));
            var loadout = Outgame.BuildLoadout();
            Assert.AreEqual(max / 3, loadout.MinionSkillTier[unit.SkillTag]);
            Assert.AreEqual((max - 1) * .06f, loadout.MinionLevelBonus[unit.SkillTag], .0001f);
        }

        [TestCase("S_01", 10)]
        [TestCase("S_02", 14)]
        [TestCase("S_120", 15)]
        public void ClosingGreat_HelpsImmediatelyEvenIfFull(string stage, int day)
        {
            for (int seed = 0; seed < 32; seed++)
            {
                var s = new RunState(DB.Stages[stage], Outgame.BuildLoadout(), seed) { Day = day };
                var rc = new RunController(s, true);
                rc.DebugSummon(Sword, 3);
                rc.DebugSummon("10102_BowLam", 1);
                if (seed > 0) while (s.Board.FirstEmpty() >= 0) rc.DebugSummon(Sword, 5);
                int count = s.Board.Count;
                rc.NextDay();
                rc.Judge.Result = JudgeResult.Great;
                rc.ConfirmJudge();
                Assert.IsTrue(rc.AwaitingBattleStart);
                Assert.IsTrue(s.Board.Count > count || s.Board.All().Any(m => m.Star == 4));
                Assert.AreEqual(0, s.Coin);
            }
        }

        [Test]
        public void ClosingGreat_AllMaxedStillGainsAttack()
        {
            var s = new RunState(DB.Stages["S_02"], Outgame.BuildLoadout(), 6) { Day = 15 };
            var rc = new RunController(s, true);
            while (s.Board.FirstEmpty() >= 0) rc.DebugSummon(Sword, 5);
            rc.NextDay();
            rc.Judge.Result = JudgeResult.Great;
            rc.ConfirmJudge();
            Assert.IsTrue(s.Mods.Any(m => m.SourceKey == "RE_MinionAtk_25"));
        }

        [Test]
        public void Salvage_ProtectsGearAndPaysOnlyOnceWithoutGold()
        {
            var worn = Outgame.AddEquip("EQ_R01_M");
            Outgame.Equip(worn);
            var spare = Outgame.AddEquip("EQ_R01_M");
            var leveled = Outgame.AddEquip("EQ_W01_U");
            leveled.Level = 2;
            var best = Outgame.AddEquip("EQ_W01_R");
            var lower = Outgame.AddEquip("EQ_W01_C");
            Outgame.P.Gold = 0;
            var plan = Outgame.PreviewSalvage(new[] { EquipGrade.Mythic, EquipGrade.Common, EquipGrade.Rare, EquipGrade.Uncommon });
            Assert.AreEqual(2, plan.Count);
            Assert.AreSame(spare, Outgame.EquipByUid(spare.Uid));
            Assert.IsTrue(Outgame.TrySalvage(plan, out string error), error);
            Assert.IsFalse(Outgame.TrySalvage(plan, out _));
            Assert.IsNull(Outgame.EquipByUid(spare.Uid));
            Assert.IsNull(Outgame.EquipByUid(lower.Uid));
            Assert.IsTrue(Outgame.IsEquipped(worn));
            Assert.Contains(leveled, Outgame.P.Equips);
            Assert.Contains(best, Outgame.P.Equips);
            Assert.AreEqual(180, Outgame.Count("EquipScroll_Ring"));
            Assert.AreEqual(2, Outgame.Count("EquipScroll_Weapon"));
            Assert.AreEqual(0, Outgame.P.Gold);
        }

        [Test]
        public void Salvage_RejectsChangedGearAndFullInventory()
        {
            Outgame.AddEquip("EQ_W01_M");
            var lower = Outgame.AddEquip("EQ_W01_C");
            var plan = Outgame.PreviewSalvage(new[] { EquipGrade.Common });
            Outgame.Equip(lower);
            Assert.IsFalse(Outgame.TrySalvage(plan, out _));
            Outgame.Unequip(EquipSlot.Weapon);
            Outgame.Grant("EquipScroll_Weapon", DB.Items["EquipScroll_Weapon"].MaxStack - 1);
            Assert.IsFalse(Outgame.TrySalvage(plan, out _));
            Assert.Contains(lower, Outgame.P.Equips);
        }

        [Test]
        public void FirstClear_GuaranteesAllSlotsAndExtraDraw()
        {
            foreach (var stage in DB.StageList)
            {
                var fixedRows = DB.RewardGroup(stage.FirstClearReward);
                foreach (var slot in Outgame.SlotOrder)
                    Assert.AreEqual(3, fixedRows.Single(r => r.ContentKey == "EquipScroll_" + slot && r.GrantType == "All").Amount);
                var extra = DB.RewardGroup(stage.ClearReward).Where(r => r.GrantType == "Random").ToList();
                Assert.AreEqual(10000, extra.Sum(r => r.Weight));
                Assert.IsTrue(extra.All(r => r.Amount >= 4));
            }
        }

        [Test]
        public void ExistingTenDayRun_UsesFinalFightAndPreservesSchedule()
        {
            var save = new RunSave { StageKey = "S_03", ScheduleDays = 10, Day = 10,
                Loadout = SavedLoadout.From(Outgame.BuildLoadout()), HeroHp = 100 };
            var s = save.CreateState();
            Assert.AreEqual(10, s.TotalDays);
            Assert.AreEqual("WR_FinalBoss", s.Today.WaveRuleKey);
            Assert.IsTrue(s.IsBossDay(10));
            Assert.AreEqual(10, RunSave.Capture(new RunController(s)).ScheduleDays);
            Assert.AreEqual(15, DB.Stages["S_03"].TotalDays);
            Assert.AreEqual("WR_Elite", DB.StageDay("S_03", 10).WaveRuleKey);
        }
    }
}
