using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>
    /// 선택지 트리 (선행 → 후행, Choice.xlsx v0.5) — 표 무결성, 선행 없이는 후속 카드가 안 나오는지, 단계 범위,
    /// 교체, 갈래, 이어지는 카드 보장, 미니언이 빠질 때 경고, 웨이브 보상 선택지.
    /// </summary>
    public class ChoiceTreeTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        static RunState NewRun(int seed = 7, string hero = "10001_Captain")
        {
            var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault(hero, true), seed) { Day = 3 };
            return s;
        }

        static void Summon(RunState s, string unit, int star = 1)
        {
            var merges = new List<MergeInfo>();
            s.Board.Summon(s.Board.Create(unit, star), merges, out _);
        }

        static void Pick(RunState s, string choiceKey)
        {
            s.ChoicePicks[choiceKey] = 1;
            var sk = DB.Choices[choiceKey].SkillKey;
            if (!string.IsNullOrEmpty(sk) && !s.RunSkills.Contains(sk)) s.RunSkills.Add(sk);
        }

        /// <summary>그룹 선택지를 열고 무료 리롤로 여러 번 다시 뽑으며 나온 카드 키를 모은다.</summary>
        static HashSet<string> Seen(RunState s, string effectKey, int rolls, List<List<ChoiceRow>> hands = null)
        {
            var rc = new RunController(s);
            s.FreeRerolls = rolls + 5;
            rc.ApplyEffect(effectKey, null);
            var seen = new HashSet<string>();
            if (rc.Choice == null) return seen;
            for (int i = 0; i < rolls; i++)
            {
                foreach (var c in rc.Choice.Cards) seen.Add(c.Key);
                hands?.Add(rc.Choice.Cards.ToList());
                rc.RerollChoice();
            }
            return seen;
        }

        [Test]
        public void RerollRequiresAnAlternativeBeforeSpending()
        {
            var s = NewRun();
            var rc = new RunController(s);
            rc.ApplyEffect("RE_Choice_Normal", null);
            s.FreeRerolls = 2;
            var prompt = rc.Choice;
            const string testPool = "Test_CurrentHandOnly";
            DB.ChoicesByPool.Add(testPool, prompt.Cards.ToList());
            try
            {
                prompt.Group = new ChoiceGroupRow { PoolKeys = new[] { testPool }, CardCount = prompt.Cards.Count };
                prompt.AdRerollsLeft = 1;
                var hand = prompt.Cards.ToArray();
                Assert.IsFalse(rc.CanReroll);
                rc.RerollChoice();
                Assert.AreEqual(2, s.FreeRerolls);
                s.FreeRerolls = 0;
                rc.RerollChoice();
                Assert.AreEqual(1, prompt.AdRerollsLeft);
                CollectionAssert.AreEqual(hand, prompt.Cards);
            }
            finally { DB.ChoicesByPool.Remove(testPool); }
        }

        [Test]
        public void Table_TreeIsConsistent()
        {
            var errors = new List<string>();
            foreach (var c in DB.T.Choice)
            {
                if (c.PoolKey == "PL_Skill" && (string.IsNullOrEmpty(c.Family) || c.Tier < 1)) errors.Add($"{c.Key}: 기술 트리 카드인데 Family / Tier 없음");
                if (c.Tier >= 2 && c.RequireChoices.Length + c.RequireAnyChoices.Length == 0) errors.Add($"{c.Key}: {c.Tier}단계인데 선행 없음");
                foreach (var r in c.RequireChoices.Concat(c.RequireAnyChoices))
                    if (DB.Choices.TryGetValue(r, out var rq) && rq.Tier >= c.Tier) errors.Add($"{c.Key}: 선행 {r} 단계가 같거나 높음");
                // 교체하는 기술은 선행 사슬에서 얻은 기술
                var chain = new HashSet<string>();
                var stack = new Stack<string>(c.RequireChoices.Concat(c.RequireAnyChoices));
                while (stack.Count > 0)
                {
                    var k = stack.Pop();
                    if (!chain.Add(k) || !DB.Choices.TryGetValue(k, out var p)) continue;
                    foreach (var r in p.RequireChoices.Concat(p.RequireAnyChoices)) stack.Push(r);
                }
                var granted = new HashSet<string>(chain.Where(DB.Choices.ContainsKey).Select(k => DB.Choices[k].SkillKey));
                foreach (var rs in c.ReplaceSkills) if (!granted.Contains(rs)) errors.Add($"{c.Key}: 선행에서 얻지 않은 기술 {rs} 교체");
            }
            foreach (var g in DB.T.ChoiceGroup)
                foreach (var pk in g.PoolKeys) if (!DB.ChoicesByPool.ContainsKey(pk)) errors.Add($"{g.Key}: 없는 풀 {pk}");
            foreach (var d in DB.T.StageDay)
                if (!string.IsNullOrEmpty(d.ClearChoiceGroup) && !DB.ChoiceGroups.ContainsKey(d.ClearChoiceGroup)) errors.Add($"{d.Key}: 없는 선택지 {d.ClearChoiceGroup}");
            // 선택지 기술 트리가 있는 미니언 계열은 4단계(조합)까지 이어짐.
            // Lam 로스터(2026-11-28)부터 트리가 없는 계열(MeeLam 등)은 유닛 고유 기술(UnitData.PassiveSkillList)이 그 역할을 하므로,
            // 트리도 고유 기술도 없는 미니언만 오류로 본다.
            foreach (var mt in DB.MinionTypes)
            {
                if (DB.ChoicesByFamily.TryGetValue(mt.SkillTag, out var family))
                {
                    for (int t = 1; t <= 4; t++)
                        if (!family.Any(c => c.Tier == t)) errors.Add($"{mt.SkillTag}: {t}단계 카드 없음");
                }
                else if (!DB.Units.TryGetValue(mt.MinionKey, out var unit) || unit.PassiveSkillList.Length == 0)
                    errors.Add($"{mt.SkillTag}: 기술 트리도 고유 기술도 없음");
                else
                    foreach (var key in unit.PassiveSkillList)
                        if (!DB.Skills.ContainsKey(key)) errors.Add($"{mt.SkillTag}: 고유 기술 {key} 가 PassiveSkill 표에 없음");
            }
            if (!DB.MinionTypes.Any(mt => DB.ChoicesByFamily.ContainsKey(mt.SkillTag))) errors.Add("기술 트리가 있는 미니언 계열이 하나도 없음");
            Assert.IsEmpty(errors, string.Join("\n", errors));
        }

        [Test]
        public void FollowUp_NeverAppearsWithoutPrerequisite()
        {
            var s = NewRun();
            Summon(s, "10201_SwordLam");
            var normal = Seen(s, "RE_Choice_Normal", 300);
            var upper = Seen(NewRunWithSword(), "RE_Choice_Upper", 300);
            Assert.IsTrue(normal.Contains("CH_K_Sword_1"), "소드램이 있으면 1단계 '검기 발사'는 나와야 함");
            foreach (var k in new[] { "CH_K_Sword_2", "CH_K_Sword_2S", "CH_K_Sword_3", "CH_K_Sword_F" })
            {
                Assert.IsFalse(normal.Contains(k), $"선행 없이 일반 선택지에 {k}");
                Assert.IsFalse(upper.Contains(k), $"선행 없이 상위 선택지에 {k}");
            }
            // 영웅 기술도 1단계 없이 2단계는 없음
            Assert.IsFalse(upper.Any(k => k.StartsWith("CH_K_") && k.EndsWith("_2")), "1단계 없이 영웅 2단계: " + string.Join(",", upper.Where(k => k.EndsWith("_2"))));

            // 검기 발사를 고르면 → 강화 · 보조가 열리고, 완성(3단계)은 2성 + 강화가 있어야 함
            var s2 = NewRunWithSword();
            Pick(s2, "CH_K_Sword_1");
            var after = Seen(s2, "RE_Choice_Normal", 300);
            Assert.IsTrue(after.Contains("CH_K_Sword_2"), "검기 발사 후 '검기 강화'");
            Assert.IsTrue(after.Contains("CH_K_Sword_2S"), "검기 발사 후 '검술 수련'");
            Assert.IsFalse(after.Contains("CH_K_Sword_3"), "강화 없이 '검기 난무'");
        }

        static RunState NewRunWithSword(int star = 1)
        {
            var s = NewRun();
            Summon(s, "10201_SwordLam", star);
            return s;
        }

        [Test]
        public void TierWindow_NormalUpTo3_UpperFrom2()
        {
            var s = NewRunWithSword(2);
            Pick(s, "CH_K_Sword_1"); Pick(s, "CH_K_Sword_2"); Pick(s, "CH_K_Lightning_1");
            s.RunSkills.Remove("PS_Run_SwordWave_1");
            var normal = Seen(s, "RE_Choice_Normal", 300);
            Assert.IsTrue(normal.Contains("CH_K_Sword_3"), "2성 소드램 + 검기 강화면 일반 선택지에 '검기 난무'");
            Assert.IsFalse(normal.Any(k => DB.Choices[k].Tier >= 4), "일반 선택지에 조합 기술");
            var upper = Seen(s, "RE_Choice_Upper", 300);
            Assert.IsTrue(upper.Contains("CH_K_Sword_F"), "검기 강화 + 휴대용 번개면 상위 선택지에 조합 '뇌전 검사'");
            Assert.IsFalse(upper.Any(k => DB.Choices[k].Tier == 1), "상위 선택지에 1단계 기술");
        }

        [Test]
        public void MinStar_GatesTier3()
        {
            var s = NewRunWithSword(1);
            Pick(s, "CH_K_Sword_1"); Pick(s, "CH_K_Sword_2");
            Assert.IsFalse(ChoiceTree.Eligible(s, DB.Choices["CH_K_Sword_3"], out var why), "1성뿐인데 3단계");
            StringAssert.Contains("2성", why);
            Summon(s, "10201_SwordLam", 2);
            Assert.IsTrue(ChoiceTree.Eligible(s, DB.Choices["CH_K_Sword_3"], out _), "2성 소드램이 있으면 3단계");
        }

        [Test]
        public void PickingTier3_ReplacesLowerSkills()
        {
            var s = NewRunWithSword(2);
            Pick(s, "CH_K_Sword_1"); Pick(s, "CH_K_Sword_2"); Pick(s, "CH_K_Sword_2S");
            s.RunSkills.Remove("PS_Run_SwordWave_1");   // 강화가 1단계를 교체한 상태
            var rc = new RunController(s);
            s.FreeRerolls = 400;
            rc.ApplyEffect("RE_Choice_Normal", null);
            int guard = 0;
            while (rc.Choice != null && !rc.Choice.Cards.Any(c => c.Key == "CH_K_Sword_3") && guard++ < 400) rc.RerollChoice();
            Assert.IsNotNull(rc.Choice);
            int idx = rc.Choice.Cards.FindIndex(c => c.Key == "CH_K_Sword_3");
            Assert.GreaterOrEqual(idx, 0, "'검기 난무'가 리롤 400번 안에 안 나옴");
            StringAssert.Contains("검기 강화", rc.ReplaceTargetName(rc.Choice.Cards[idx]));
            rc.PickChoice(idx);
            CollectionAssert.Contains(s.RunSkills, "PS_Run_SwordWave_3");
            CollectionAssert.DoesNotContain(s.RunSkills, "PS_Run_SwordWave_2");
            CollectionAssert.DoesNotContain(s.RunSkills, "PS_Run_SwordWave_1");
            CollectionAssert.Contains(s.RunSkills, "PS_Run_SwordTrain", "보조 기술은 교체되지 않음");
        }

        [Test]
        public void Exclude_BlocksBothWays()
        {
            var side = DB.Choices["CH_K_Sword_2S"];
            var keep = side.ExcludeChoices;
            try
            {
                side.ExcludeChoices = new[] { "CH_K_Sword_2" };   // 한쪽에만 적음
                var a = NewRunWithSword();
                Pick(a, "CH_K_Sword_1"); Pick(a, "CH_K_Sword_2");
                Assert.IsFalse(ChoiceTree.Eligible(a, side, out var why), "강화를 고르면 보조가 막혀야 함");
                StringAssert.Contains("갈래", why);
                var b = NewRunWithSword();
                Pick(b, "CH_K_Sword_1"); Pick(b, "CH_K_Sword_2S");
                Assert.IsFalse(ChoiceTree.Eligible(b, DB.Choices["CH_K_Sword_2"], out _), "보조를 고르면 강화도 막혀야 함 (반대쪽)");
            }
            finally { side.ExcludeChoices = keep; }
        }

        [Test]
        public void FollowUpSlot_AlwaysOffersAChainCard()
        {
            var s = NewRunWithSword();
            Pick(s, "CH_K_Sword_1");
            var hands = new List<List<ChoiceRow>>();
            Seen(s, "RE_Choice_Normal", 200, hands);
            Assert.AreEqual(200, hands.Count);
            foreach (var h in hands)
                Assert.IsTrue(h.Any(ChoiceTree.IsFollowUp), "이어지는 카드가 없는 손: " + string.Join(",", h.Select(c => c.Key)));
        }

        [Test]
        public void RemovingLastMinion_WarnsAndSkillGoesDormant()
        {
            var s = NewRunWithSword();
            Pick(s, "CH_K_Sword_1");
            var sword = s.Board.All().First();
            CollectionAssert.Contains(ChoiceTree.SkillsLostIfRemoved(s, sword), "검기 발사");
            Summon(s, "10102_BowLam");
            Assert.IsFalse(ChoiceTree.Dormant(s, "PS_Run_SwordWave_1"));
            Summon(s, "10201_SwordLam");
            Assert.IsEmpty(ChoiceTree.SkillsLostIfRemoved(s, sword), "소드램이 2마리면 경고 없음");
            var s2 = NewRun();
            Summon(s2, "10102_BowLam");
            s2.RunSkills.Add("PS_Run_SwordWave_1");
            Assert.IsTrue(ChoiceTree.Dormant(s2, "PS_Run_SwordWave_1"), "소드램이 없으면 검기 기술은 멈춤");
        }

        [Test]
        public void EvenDayWaveClear_OpensChoice()
        {
            var lo = RunLoadout.CreateDefault("10001_Captain", true);
            lo.Meta.Apply(StatKind.Attack, true, 50000);   // 웨이브를 확실히 넘기도록
            lo.Meta.Apply(StatKind.MaxHP, true, 50000);
            var s = new RunState(DB.Stages["S_01"], lo, 11);
            var rc = new RunController(s);
            rc.Begin();
            bool sawWaveClear = false;
            int guard = 0;
            while (rc.Result == null && s.Day <= 4 && guard++ < 2000)
            {
                if (rc.Choice != null && rc.Choice.Source == ChoiceSource.WaveClear)
                {
                    Assert.AreEqual(0, s.Day % 2, $"{s.Day}일차(홀수)에 웨이브 보상 선택지");
                    Assert.IsTrue(rc.Choice.Cards.Count > 0);
                    sawWaveClear = true;
                }
                if (!AutoPlayer.Step(rc)) break;
            }
            Assert.IsTrue(sawWaveClear, "2 · 4일차 웨이브 뒤 보상 선택지가 열리지 않음");
        }
    }
}
