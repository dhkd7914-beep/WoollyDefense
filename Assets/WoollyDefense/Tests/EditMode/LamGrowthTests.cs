using System.Linq;
using NUnit.Framework;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>v0.8 램 등급 · 보유 · 편성 · 레벨 · 램 모집 · 지휘관 레벨 규칙.</summary>
    public class LamGrowthTests
    {
        PlayerProfile _original;

        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        [SetUp]
        public void Fresh()
        {
            _original = Outgame.P;
            Outgame.UseProfile(Outgame.NewProfile());
        }

        [TearDown]
        public void Restore() => Outgame.UseProfile(_original ?? Outgame.NewProfile());

        [Test]
        public void Table_GradesLevelsAndBoxPool()
        {
            foreach (var mt in DB.MinionTypes)
                Assert.Contains(mt.Grade, DB.LamGrades, mt.MinionKey + " 등급");
            int prevTotal = int.MaxValue;
            foreach (var g in DB.LamGrades)
            {
                var lv = DB.MinionLevels[g];
                Assert.AreEqual(g == "Common" ? 30 : g == "Rare" ? 27 : 15, lv.Keys.Max(), g + " 최대 레벨");
                for (int L = 2; L <= lv.Keys.Max(); L++)
                {
                    Assert.Greater(lv[L].AttackBonus, lv[L - 1].AttackBonus, $"{g} Lv{L} 공격력");
                    Assert.Greater(lv[L].NeedCount, 0, $"{g} Lv{L} 중복 수");
                    Assert.AreEqual(L / 3, lv[L].SkillTier, $"{g} Lv{L} 강화 단계");
                }
                int total = lv.Values.Sum(r => r.NeedCount);
                Assert.Less(total, prevTotal, g + " — 높은 등급일수록 필요 중복 수가 적다");
                prevTotal = total;
            }
            var pool = DB.T.EquipGacha.Where(r => r.GroupKey == Outgame.RecruitGroup && Outgame.CardUnit(r.RewardKey) != null).ToList();
            Assert.AreEqual(DB.MinionTypes.Count, pool.Count, "램 모집 풀 = 램 전부");
            foreach (var mt in DB.MinionTypes)
            {
                var row = pool.Single(r => r.RewardKey == Outgame.MinionCardKey(mt.MinionKey));
                Assert.AreEqual(mt.Grade, row.GachaGrade, mt.MinionKey);
            }
            Assert.AreEqual(10000, DB.GachaGrades["Grade_Lam"].Sum(r => r.GradeRate));
            Assert.AreEqual(0, DB.GachaGroups[Outgame.EquipmentGroup].CardRate, "장비 상자에서 램 카드가 나오지 않음");
        }

        [Test]
        public void NewAccount_OwnsCommons_DefaultDeckIsUsedInRun()
        {
            foreach (var mt in DB.MinionTypes)
                Assert.AreEqual(mt.Grade == "Common", Outgame.MinionOwned(mt.MinionKey), mt.MinionKey);
            CollectionAssert.AreEqual(DB.DefaultDeck, Outgame.Deck.ToArray());
            var lo = Outgame.BuildLoadout();
            CollectionAssert.AreEqual(DB.DefaultDeck, lo.UnlockedMinions.ToArray());

            // 편성에 없는 램의 소환 카드는 나오지 않는다 · 편성한 램 카드는 나온다
            var s = new RunState(DB.Stages["S_01"], lo, 1);
            Assert.IsFalse(ChoiceTree.Eligible(s, DB.Choices["CH_N_SU_L_DancerLam"], out var why));
            Assert.AreEqual("편성에 없는 램", why);
            Assert.IsTrue(ChoiceTree.Eligible(s, DB.Choices["CH_N_SU_Sword"], out _));
            Assert.AreEqual(DB.DefaultDeck.Length, DB.T.Choice.Count(c => c.PoolKey == "PL_Start" && ChoiceTree.Eligible(s, c, out _)),
                "출정 카드는 편성한 램만");
        }

        [Test]
        public void FirstCardOwns_ThenCopiesLevelUp()
        {
            const string lam = "10202_DancerLam";   // 희귀
            string card = Outgame.MinionCardKey(lam);
            Outgame.Grant(card, 1);
            Assert.IsTrue(Outgame.MinionOwned(lam), "처음 얻으면 보유");
            Assert.AreEqual(0L, Outgame.Count(card), "첫 장은 재료로 쌓이지 않음");
            Assert.IsFalse(Outgame.CanLevelUpMinion(lam));

            Outgame.Grant(card, 1);
            Outgame.Grant("Gold", 100000);
            Assert.IsTrue(Outgame.CanLevelUpMinion(lam));
            float before = Outgame.MinionLevelBonus(lam);
            Assert.IsTrue(Outgame.LevelUpMinion(lam));
            Assert.AreEqual(2, Outgame.MinionLevel(lam));
            Assert.AreEqual(0L, Outgame.Count(card));
            Assert.Greater(Outgame.MinionLevelBonus(lam), before);

            Outgame.Grant(card, 1);
            Assert.IsTrue(Outgame.LevelUpMinion(lam));
            Assert.AreEqual(1, Outgame.MinionSkillTier(lam), "Lv3 = 고유 기술 강화 1단계");
            var lo = Outgame.BuildLoadout();
            Assert.AreEqual(1, lo.MinionSkillTier["DancerLam"]);
            Assert.AreEqual(1.1f, lo.SkillPower("DancerLam"), 1e-4f, "강화 1단계 = 위력 +10%");
            Assert.AreEqual(1f, lo.SkillPower("BowLam"), 1e-4f);
        }

        [Test]
        public void DeckSlot_ReplacesOrSwaps()
        {
            const string lam = "10101_MeeLam";   // 일반 · 기본 편성 밖
            Assert.IsFalse(Outgame.InDeck(lam));
            Assert.IsTrue(Outgame.SetDeckSlot(4, lam));
            Assert.AreEqual(lam, Outgame.Deck[4]);
            Assert.IsFalse(Outgame.InDeck("20003_GunSheep"));
            string first = Outgame.Deck[0];
            Assert.IsTrue(Outgame.SetDeckSlot(0, lam), "편성 안 램은 자리 바꿈");
            Assert.AreEqual(lam, Outgame.Deck[0]);
            Assert.AreEqual(first, Outgame.Deck[4]);
            Assert.AreEqual(Outgame.DeckSize, Outgame.Deck.Distinct().Count());
            Assert.IsFalse(Outgame.SetDeckSlot(1, "10602_PaladinLam"), "보유하지 않은 램은 편성 못 함");
        }

        [Test]
        public void Commander_KillExpLevelsAndRewards()
        {
            var st = Outgame.Settle(DB.Stages["S_01"], new RunResult { SurvivedDays = 5, KillExp = 300 });
            Assert.AreEqual(300, st.AccountExp, "처치 경험치만 (생존 일수 경험치 없음)");
            Assert.IsTrue(st.LevelUp);
            Assert.AreEqual(3, Outgame.P.AccountLevel, "누적 260 = Lv3");
            Assert.AreEqual(1, Outgame.P.CommanderLevelShownFrom, "로비 레벨업 연출 대기");
            var lo = Outgame.BuildLoadout();
            Assert.AreEqual(0.005f, lo.Meta.R(StatKind.MinionAttack), 1e-4f, "Lv2 램 공격력 +0.5%");
            Assert.AreEqual("램 공격력 +0.5%", Outgame.AccountRewardText(Outgame.AccountRow(2)));
            Assert.AreEqual("영웅 치명타 +0.25%", Outgame.AccountRewardText(Outgame.AccountRow(6)));
            Assert.AreEqual(100, Outgame.MaxAccountLevel);
        }
    }
}
