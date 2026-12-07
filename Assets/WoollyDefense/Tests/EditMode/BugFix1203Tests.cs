using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>2026-12-03 버그 사냥에서 고친 것 — 다시 생기지 않는지 확인.</summary>
    public class BugFix1203Tests
    {
        [SetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
        }

        static RunState NewRun(string stage = "S_01", int day = 1, string hero = "10001_Captain", int seed = 7) =>
            new RunState(DB.Stages[stage], RunLoadout.CreateDefault(hero), seed) { Day = day };

        // ------------------------------------------------------------------ 전투

        [Test]
        public void EveryHero_HitsWolvesQueuedAtTheBarricade_OnEveryMap()
        {
            foreach (var stage in DB.StageList)
                foreach (var hero in DB.Heroes)
                {
                    var s = NewRun(stage.Key, 1, hero.Key);
                    s.Loadout.UnlockedMinions.Clear();
                    s.BarricadeHp = s.BarricadeMax;
                    var w = new BattleWorld(s);
                    var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, w.Map.BarricadeDist - 1f);
                    for (int i = 0; i < 60 * 8 && !w.Ended; i++) w.Step(BattleWorld.FixedDt);
                    Assert.IsTrue(w.Barricades[0].Alive, $"{stage.Key} {hero.Key}: 울타리가 서 있어야 하는 시험");
                    Assert.Less(wolf.Hp, wolf.MaxHp, $"{stage.Key} {hero.Key}: 울타리 앞 늑대를 한 번도 못 때림 (사거리 {w.HeroRange:0.00}m)");
                }
        }

        [Test]
        public void ShortRangeHero_ReachesTheBossSpot()
        {
            foreach (var stage in DB.StageList)
                foreach (var hero in new[] { "10002_Shield", "10005_BlackMeadow" })
                {
                    var w = new BattleWorld(NewRun(stage.Key, 1, hero));
                    var boss = w.Map.Eval(w.Map.BarricadeDist - 0.5f - 0.25f);
                    Assert.GreaterOrEqual(w.HeroRange, (boss - w.Map.Hero).magnitude, $"{stage.Key} {hero} 보스 자리까지 닿음");
                }
        }

        [Test]
        public void AreaAndHealSkillShots_LandEvenIfTheirTargetDiesFirst()
        {
            foreach (var (unit, skill) in new[] { ("ArcLam", "PS_ArcLam1"), ("PaladinLam", "PS_PaladinLam1") })
            {
                var type = DB.MinionTypes.First(m => m.MinionKey.EndsWith(unit));
                var s = NewRun();
                s.Board.Summon(s.Board.Create(type.MinionKey, 1), new List<MergeInfo>(), out _);
                var w = new BattleWorld(s);
                var target = w.SpawnEnemy(DB.Units["70001_Wolf"], 1f, 0f, 6f);
                var beside = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, 5.6f);
                s.HeroHp = s.HeroMaxHp * 0.5f;
                w.Fire(w.Minions[0].Skills.First(x => x.S.Key == skill), null);
                var shot = w.Projectiles.Single(p => p.Skill != null);
                Assert.AreEqual(target, shot.Target, "가장 앞 늑대를 노림");
                w.DealDamage(target, 1e6f, default, false, true);
                Assert.IsTrue(target.Dead);
                float hp = beside.Hp, hero = s.HeroHp;
                for (int i = 0; i < 240 && w.Projectiles.Contains(shot); i++) w.Step(BattleWorld.FixedDt);
                Assert.Less(beside.Hp, hp, unit + ": 노린 늑대가 먼저 쓰러져도 그 자리의 늑대가 피해를 받음");
                if (unit == "PaladinLam") Assert.Greater(s.HeroHp, hero, "성창의 영웅 회복도 남음");
            }
        }

        [Test]
        public void SwordWave_WaitsUntilAWolfIsInReach()
        {
            var s = NewRun();
            s.RunSkills.Add("PS_Run_SwordWave_1");
            s.Recompute();
            s.Board.Summon(s.Board.Create("10201_SwordLam", 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            var sword = w.Minions.Single();
            var wave = sword.Skills.Concat(w.PlayerSkills).First(x => x.S.Key == "PS_Run_SwordWave_1");
            float reach = wave.Pj.MaxDistance / 10000f;
            float far = 0f;
            for (float d = 0f; d < w.Map.BarricadeDist; d += 0.25f)
                if ((w.Map.Eval(d) - sword.Pos).magnitude > reach + 1f) { far = d; break; }
            Assert.Greater((w.Map.Eval(far) - sword.Pos).magnitude, reach, "시험 자리는 닿지 않는 곳");
            w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, far);
            int before = wave.Activations;
            w.Fire(wave, null);
            Assert.IsFalse(w.Projectiles.Any(p => p.Skill == wave), "닿지 않는 늑대에게는 검기를 쏘지 않음");
            w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, w.Map.Project(sword.Pos));
            w.Fire(wave, null);
            Assert.IsTrue(w.Projectiles.Any(p => p.Skill == wave), "닿으면 쏨");
        }

        [Test]
        public void FallenHero_IsNotHealedInBattle()
        {
            var s = NewRun();
            s.Board.Summon(s.Board.Create(DB.MinionTypes.First(m => m.MinionKey.EndsWith("PaladinLam")).MinionKey, 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            var enemy = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, 6f);
            var skill = w.Minions[0].Skills.First(x => x.S.Key == "PS_PaladinLam1");
            s.HeroHp = 0f;
            w.ApplyEffects(skill, w.MinionAttacker(w.Minions[0]), enemy.Pos, enemy);
            Assert.AreEqual(0f, s.HeroHp, "쓰러진 순간의 회복으로 되살아나지 않음");
        }

        [Test]
        public void PierceCards_OnlyForHeroesWhoseAttackCanPierce()
        {
            var pierce = DB.Choices["CH_K_Pierce_1"];
            Assert.IsTrue(ChoiceTree.Eligible(NewRun(hero: "10001_Captain"), pierce, out _));
            Assert.IsFalse(ChoiceTree.Eligible(NewRun(hero: "10007_SporeKeeper"), pierce, out var why), "독버섯은 범위 공격이라 관통이 붙지 않음");
            Assert.IsNotEmpty(why);
        }

        // ------------------------------------------------------------------ 2026-12-04 규칙을 바꾼 6건

        static (RunState s, BattleWorld w, MinionUnit m) WithLam(string lam, int tier)
        {
            var type = DB.MinionTypes.First(t => t.MinionKey.EndsWith(lam));
            var s = NewRun();
            s.Loadout.MinionSkillTier[type.SkillTag] = tier;
            s.Board.Summon(s.Board.Create(type.MinionKey, 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            return (s, w, w.Minions.Single());
        }

        static float StunTime(string lam, int tier, int skillIndex)
        {
            var (_, w, m) = WithLam(lam, tier);
            var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, 6f);
            w.ApplyEffects(m.Skills[skillIndex], w.MinionAttacker(m), wolf.Pos, wolf);
            return wolf.Buffs.Single(b => b.Kind == BuffKind.Stun).Remaining;
        }

        [Test]
        public void SkillPower_LengthensTheStunOnlyForLamsWithoutDamageSkills()
        {
            Assert.AreEqual(1f, StunTime("MeeLam", 0, 0), 1e-3f);
            Assert.AreEqual(1.5f, StunTime("MeeLam", 5, 0), 1e-3f, "메에램 — 기절 시간에 위력");
            Assert.AreEqual(1f, StunTime("WitchLam", 5, 0), 1e-3f, "위치램은 피해에 이미 붙으므로 기절 시간은 그대로");
            Assert.AreEqual(1f, StunTime("AngelLam", 5, 1), 1e-3f, "천사램도 그대로");
        }

        [Test]
        public void SkillPower_PushesFurtherAndGainsMoreAttack()
        {
            foreach (var (tier, push) in new[] { (0, 1f), (5, 1.5f) })
            {
                var (_, w, m) = WithLam("BowLam", tier);
                var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, 6f);
                w.ApplyEffects(m.Skills[0], w.MinionAttacker(m), wolf.Pos, wolf);
                Assert.AreEqual(push, wolf.KnockFromDist - wolf.KnockToDist, 1e-3f, "보우램 밀어내기 " + tier);
            }
            foreach (var (tier, gain) in new[] { (0, 0.05f), (5, 0.075f) })
            {
                var (_, w, m) = WithLam("DarkLam", tier);
                var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1f, 0f, 6f);
                w.DealDamage(wolf, 1e6f, w.MinionAttacker(m), false, true);
                Assert.AreEqual(gain, m.KillAttackBonus, 1e-4f, "다크램 처치 공격력 " + tier);
            }
        }

        [Test]
        public void GunSheep_PowerIsTheCardSkills_AndTheTextSaysSo()
        {
            StringAssert.Contains("카드 기술 위력 +10%", Outgame.LamLevelText("20003_GunSheep", 3));
            Assert.IsFalse(Outgame.LamLevelText("10201_SwordLam", 3).Contains("카드"));
            Assert.AreEqual("기절 시간", LamPower.Target(DB.Units["10101_MeeLam"]));
            Assert.AreEqual("밀어내는 거리", LamPower.Target(DB.Units["10102_BowLam"]));
            Assert.AreEqual("처치할 때 오르는 공격력", LamPower.Target(DB.Units["10401_DarkLam"]));
            Assert.AreEqual("피해 · 회복 · 수리량", LamPower.Target(DB.Units["10304_WitchLam"]));
            StringAssert.Contains("카드 기술", LamPower.Target(DB.Units["20003_GunSheep"]));
            var s = NewRun();
            s.Loadout.MinionSkillTier["Gun"] = 5;
            s.RunSkills.Add("PS_Run_BlastShot_1");
            s.Recompute();
            s.Board.Summon(s.Board.Create("20003_GunSheep", 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            Assert.AreEqual(1.5f, w.Minions.Single().Skills.Single(x => x.S.Key == "PS_Run_BlastShot_1").Power, 1e-4f, "폭발탄 카드에 실제로 붙음");
        }

        [Test]
        public void Spores_CanCrit_ButCritSkillsFireOnlyOnLanding()
        {
            var s = NewRun(hero: "10007_SporeKeeper");
            s.Loadout.Meta.Apply(StatKind.CriticalChance, false, 10000);
            s.Loadout.EquipSkills.Add("PS_EQ_R02_3");
            s.Recompute();
            var w = new BattleWorld(s);
            Assert.AreEqual(1f, w.HeroCrit, 1e-4f);
            var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, w.Map.BarricadeDist - 1f);
            var hits = new List<BattleEvent>();
            int extra = 0;
            for (int i = 0; i < 60 * 20 && !w.Ended; i++)
            {
                w.Step(BattleWorld.FixedDt);
                hits.AddRange(w.Events.Where(e => e.Kind == FxKind.Damage && e.Key == "spore"));
                extra += w.Events.Count(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_R02_3");
                w.Events.Clear();
            }
            Assert.Greater(hits.Count, 10);
            Assert.IsTrue(hits.All(h => h.Crit), "치명타 100% 면 포자 피해도 모두 치명타");
            Assert.AreEqual(Mathf.Round(w.HeroAtk * 0.3f * w.HeroCritDmg), hits[0].Value, 1f, "방어 무시 + 치명타 배율");
            Assert.Greater(extra, 0, "치명타 반지도 발동");
            Assert.Less(extra, hits.Count / 2, "반지는 버섯이 떨어질 때만 (포자 틱마다 아님)");
        }

        [Test]
        public void InstantRepairs_UseTheRepairBonus()
        {
            foreach (var (bonus, want) in new[] { (0, 0.3f), (5000, 0.45f) })
            {
                var s = NewRun(day: 2);
                if (bonus > 0) s.Loadout.Meta.Apply(StatKind.BarricadeRepair, true, bonus);
                s.Recompute();
                s.BarricadeHp = s.BarricadeMax * 0.2f;
                var rc = new RunController(s);
                var card = rc.Log.Add(LogStyle.Normal, LogBadge.Normal, "테스트");
                rc.ApplyEffect("RE_Repair_30", card);
                Assert.AreEqual(s.BarricadeMax * (0.2f + want), s.BarricadeHp, 0.5f, "수리량 +" + bonus);
                StringAssert.Contains(Mathf.RoundToInt(s.BarricadeMax * want).ToString(), card.Chips.Last().Text, "기록에도 실제 수리량");
            }
        }

        [Test]
        public void ShieldHero_HitsWolvesAtHisOwnExtraFences_OnEveryMap()
        {
            foreach (var stage in DB.StageList)
            {
                var s = NewRun(stage.Key, 1, "10002_Shield");
                s.Loadout.UnlockedMinions.Clear();
                s.Extras.Add(new ExtraBarricade { Hp = 1e6f, Max = 1e6f });
                s.Extras.Add(new ExtraBarricade { Hp = 1e6f, Max = 1e6f });
                var w = new BattleWorld(s);
                float outer = w.Barricades.Min(b => b.Dist);
                Assert.AreEqual(w.HeroRange, Mathf.Max(s.HeroDef.AttackRange / 10000f, BattleWorld.HeroReach(s)), 1e-3f, "전투 밖 사거리 표시와 같음");
                var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, outer - 1f);
                for (int i = 0; i < 60 * 8 && !w.Ended; i++) w.Step(BattleWorld.FixedDt);
                Assert.AreEqual(outer, w.Barricades[wolf.BlockIndex].Dist, 1e-3f, stage.Key + ": 바깥 추가 울타리 앞에 멈춘 늑대로 하는 시험");
                Assert.Less(wolf.Hp, wolf.MaxHp, $"{stage.Key}: 추가 울타리 앞 늑대를 못 때림 (사거리 {w.HeroRange:0.00}m)");
                foreach (var b in w.Barricades.Where(b => !b.IsMain)) b.Hp = 0f;
                w.Step(BattleWorld.FixedDt);
                Assert.AreEqual(Mathf.Max(s.HeroDef.AttackRange / 10000f, BattleWorld.HeroReach(s.Map, s.Map.BarricadeDist)), w.HeroRange, 1e-3f, "추가 울타리가 무너지면 사거리도 돌아옴");
            }
        }

        static bool Move(BattleWorld w, RunState s, int from, int to)
        {
            bool ok = (bool)typeof(BattleWorld).GetMethod("TryRepositionMinions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .Invoke(w, new object[] { from, to });
            if (ok) (s.Board.Slots[from], s.Board.Slots[to]) = (s.Board.Slots[to], s.Board.Slots[from]);
            return ok;
        }

        [Test]
        public void SlotBlock_FollowsTheMovedLam()
        {
            var s = NewRun("S_02", 15);
            s.Board.Summon(s.Board.Create("10102_BowLam", 1), new List<MergeInfo>(), out _);
            s.Board.Summon(s.Board.Create("20003_GunSheep", 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            var bow = w.Minions.Single(m => m.Data.UnitKey == "10102_BowLam");
            var gun = w.Minions.Single(m => m.Data.UnitKey == "20003_GunSheep");
            w.SlotBlock[bow.Slot] = 6f;
            int bowFrom = bow.Slot, gunFrom = gun.Slot;
            Assert.IsTrue(Move(w, s, bowFrom, gunFrom));
            Assert.IsTrue(w.IsSlotBlocked(bow.Slot), "막힌 양은 옮겨도 막혀 있음");
            Assert.IsFalse(w.IsSlotBlocked(gun.Slot), "자리를 바꾼 양은 막히지 않음");
            int empty = Enumerable.Range(0, s.Board.Slots.Length).First(i => s.Board.IsUsable(i) && s.Board.Slots[i] == null);
            int before = bow.Slot;
            Assert.IsTrue(Move(w, s, before, empty));
            Assert.IsTrue(w.IsSlotBlocked(empty));
            Assert.IsFalse(w.IsSlotBlocked(before), "빈칸에 막힘이 남지 않음");
            Assert.AreEqual(6f, w.SlotBlock[empty], 1e-3f, "남은 시간도 그대로");
        }

        [Test]
        public void SlotBlock_WarningCannotBeDodgedByMoving()
        {
            var s = NewRun("S_02", 15);
            s.Board.Summon(s.Board.Create("10102_BowLam", 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            var bow = w.Minions.Single();
            var boss = w.SpawnEnemy(DB.Units["80002_GreyWolfKing"], 1000f, 0f, 3f);
            var block = boss.Skills.First(k => k.TargetType == "NearSlot");
            w.Fire(block, null);
            Assert.IsFalse(w.IsSlotBlocked(bow.Slot), "예고 중");
            int from = bow.Slot;
            int empty = Enumerable.Range(0, s.Board.Slots.Length).First(i => s.Board.IsUsable(i) && s.Board.Slots[i] == null);
            Assert.IsTrue(Move(w, s, from, empty));
            for (int i = 0; i < 100; i++) w.Step(BattleWorld.FixedDt);
            Assert.IsTrue(w.IsSlotBlocked(empty), "옮긴 칸에서 막힘");
            Assert.IsFalse(w.IsSlotBlocked(from));
        }

        [Test]
        public void CheerMushroom_FollowsTheMovedLam()
        {
            var s = NewRun("S_02", 15, "10007_SporeKeeper");
            s.Board.Summon(s.Board.Create("10102_BowLam", 1), new List<MergeInfo>(), out _);
            var w = new BattleWorld(s);
            var lam = w.Minions.Single();
            w.SpawnEnemy(DB.Units["70001_Wolf"], 100000f, 0f, 1f);
            for (int i = 0; i < 60 * 20 && !w.Projectiles.Any(p => p.AllyTarget == lam); i++) { s.HeroHp = s.HeroMaxHp; w.Step(BattleWorld.FixedDt); }
            var shot = w.Projectiles.FirstOrDefault(p => p.AllyTarget == lam);
            Assert.IsNotNull(shot, "응원 버섯을 던져야 하는 시험");
            int to = Enumerable.Range(0, s.Board.Slots.Length).First(i => s.Board.IsUsable(i) && s.Board.Slots[i] == null);
            Assert.IsTrue(Move(w, s, lam.Slot, to));
            for (int i = 0; i < 300 && !shot.Done; i++) w.Step(BattleWorld.FixedDt);
            Assert.Less((shot.TargetPos - (w.Map.Slots[to] + new Vector2(0f, 0.45f))).magnitude, 0.01f, "옮긴 칸에 떨어짐");
            Assert.Greater(lam.CheerRemaining, 0f);
        }

        [Test]
        public void SporeKeeper_CanStillReachTheFusionCards()
        {
            foreach (var key in new[] { "CH_Path_SlingLam_4", "CH_Path_WindLam_4" })
            {
                var card = DB.Choices[key];
                CollectionAssert.Contains(card.RequireChoices, "CH_K_Pierce_1", "관통 카드를 선행으로 요구하는 시험");
                foreach (var hero in new[] { "10007_SporeKeeper", "10001_Captain" })
                {
                    var s = NewRun(hero: hero);
                    var unit = DB.MinionTypes.First(m => m.SkillTag == card.Family).MinionKey;
                    s.Loadout.UnlockedMinions[0] = unit;
                    s.Board.Summon(s.Board.Create(unit, 5), new List<MergeInfo>(), out _);
                    foreach (var k in (card.RequireChoices ?? new string[0]).Concat(card.RequireAnyChoices ?? new string[0]))
                        if (DB.Choices[k].Family != "Pierce") s.ChoicePicks[k] = 1;
                    bool ok = ChoiceTree.Eligible(s, card, out var reason);
                    Assert.AreEqual(hero == "10007_SporeKeeper", ok, $"{hero} {key}: {reason}");
                }
            }
        }

        [Test]
        public void RepairText_ShowsTheBonus()
        {
            var rc = new RunController(NewRun());
            var row = DB.RunEffects["RE_Repair_50"];
            Assert.IsNull(rc.RepairText(row), "보너스가 없으면 표의 글자 그대로");
            rc.S.Mods.Add(new RunMod { Target = "Hero", Stat = StatKind.BarricadeRepair, IsRate = true, Value = 5500, DaysLeft = 0, SourceKey = "T" });
            rc.S.Recompute();
            Assert.AreEqual("내구도 77.5% 수리", rc.RepairText(row));
            Assert.IsNull(rc.RepairText(DB.RunEffects.Values.First(e => e.EffectType == "HeroHeal")));
        }

        [Test]
        public void Gauge_NeverShowsMoreThanTheMaximum()
        {
            Assert.AreEqual("555 / 555", RunState.Gauge(555.3f, 555.3f));
            Assert.AreEqual("1 / 555", RunState.Gauge(0.2f, 555.3f));
            Assert.AreEqual("556 / 556", RunState.Gauge(555.7f, 555.7f));
        }

        [Test]
        public void BulkMergePreview_KeepsTheSameProfileObject()
        {
            var p = Outgame.P;
            var hero = Outgame.CurrentHero;
            foreach (var key in Enumerable.Repeat(DB.Equips.Values.First(e => e.GradeType == "Common").Key, 3)) Outgame.AddEquip(key);
            long gold = p.Gold;
            var preview = Outgame.BulkMerge(true, out long need);
            Assert.AreEqual(1, preview.Count, "합성 미리 보기");
            Assert.AreSame(p, Outgame.P, "미리 보기 뒤에도 같은 프로필 객체 — 화면이 들고 있는 영웅 · 장비가 옛것이 되지 않게");
            Assert.AreSame(hero, Outgame.CurrentHero);
            Assert.AreEqual(gold, Outgame.P.Gold);
            Assert.AreEqual(3, Outgame.P.Equips.Count, "미리 보기는 장비를 바꾸지 않음");
        }

        [Test]
        public void UnknownEquipInASave_DoesNotBreakTheHeroTab()
        {
            var keep = Outgame.AddEquip(DB.Equips.Keys.First());
            var gone = Outgame.AddEquip("EQ_REMOVED_FROM_TABLE");
            Outgame.P.Equipped[0] = gone.Uid;
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(Outgame.P)));
            Assert.AreEqual(1, Outgame.P.Equips.Count);
            Assert.AreEqual(keep.Uid, Outgame.P.Equips[0].Uid);
            Assert.AreEqual(0, Outgame.P.Equipped[0]);
            Assert.Greater(Outgame.Power(), 0);
        }

        [Test]
        public void BannerSpace_IsGuessedFromThePhoneSize()
        {
            float Dp(float dpW, float dpH, float density) => Ads.ExpectedBannerPx(dpW * density, dpH * density, 160f * density) / density;
            Assert.AreEqual(50f, Dp(320f, 640f, 2f), 0.01f);
            Assert.AreEqual(56f, Dp(360f, 800f, 3f), 0.01f);
            Assert.AreEqual(64f, Dp(412f, 915f, 2.625f), 0.01f);
            Assert.AreEqual(90f, Dp(800f, 1280f, 2f), 0.01f);
            Assert.AreEqual(50f, Dp(360f, 300f, 2f), 0.01f, "아주 낮은 화면도 50dp");
            Assert.Greater(Ads.ExpectedBannerPx(1080f, 2400f, 0f), 0f, "화면 밀도를 몰라도");
        }

        // ------------------------------------------------------------------ 모험

        [Test]
        public void Merchant_NeverSellsALamOutsideTheDeck()
        {
            var deck = DB.MinionTypes.Select(m => m.MinionKey).Where(k => k != "10201_SwordLam").Take(5).ToList();
            for (int seed = 1; seed <= 200; seed++)
            {
                var s = NewRun(day: 3, seed: seed);
                s.Loadout.UnlockedMinions.Clear();
                s.Loadout.UnlockedMinions.AddRange(deck);
                var rc = new RunController(s);
                rc.ApplyEffect(DB.RunEffects.Values.First(e => e.EffectType == "OpenShop").Key, null);
                Assert.IsNotNull(rc.Shop);
                foreach (var o in rc.Shop.Offers)
                    Assert.IsFalse(o.Effect?.EffectType == "SummonMinion" && o.Effect.RefKey != "Random" && !deck.Contains(o.Effect.RefKey), "편성 밖 " + o.Row.Key);
            }
        }

        [Test]
        public void Smith_DoesNotChargeForAFullFence()
        {
            var s = NewRun("S_03", 5);
            s.Coin = 5000;
            s.BarricadeHp = s.BarricadeMax;
            var rc = new RunController(s);
            rc.ApplyEffect("RE_Scene_Smith", rc.Log.Add(LogStyle.Normal, LogBadge.Normal, "테스트"));
            Assert.AreEqual("수리 불필요", rc.Scene.Options[0].LockReason);
            Assert.IsFalse(rc.PickScene(0));
            Assert.AreEqual(5000, s.Coin);
            Assert.IsNull(rc.Scene.Options[1].LockReason, "최대 내구도 강화는 가득 차 있어도 됨");
        }

        [Test]
        public void ClearedWave_KeepsItsRewardChoiceAfterRestart()
        {
            RunController rc = null;
            RunSave saved = null;
            for (int seed = 11; seed < 40 && saved == null; seed++)
            {
                var lo = RunLoadout.CreateDefault("10001_Captain");
                lo.Meta.Apply(StatKind.Attack, true, 20000);
                lo.Meta.Apply(StatKind.MaxHP, true, 20000);
                rc = new RunController(new RunState(DB.Stages["S_01"], lo, seed));
                var run = rc;
                rc.Checkpoint += mode => { if (mode == RunSaveMode.WaveReward) saved = JsonUtility.FromJson<RunSave>(JsonUtility.ToJson(RunSave.Capture(run, mode))); };
                rc.Begin();
                int guard = 0;
                while (rc.Result == null && guard++ < 3000 && !(saved != null && rc.Choice != null && rc.Choice.Source != ChoiceSource.Event)) AutoPlayer.Step(rc);
            }
            Assert.IsNotNull(saved, "보상 카드가 있는 날의 저장");
            Assert.AreEqual(RunSaveMode.WaveReward, saved.SaveMode);
            Assert.AreEqual(rc.S.Day, saved.ClearedDays, "막아 낸 날로 침");
            var rc2 = new RunController(saved.CreateState());
            rc2.Resume(saved);
            Assert.IsNotNull(rc2.Choice, "다시 싸우지 않고 보상 카드부터");
            CollectionAssert.AreEqual(rc.Choice.Cards.Select(c => c.Key).ToList(), rc2.Choice.Cards.Select(c => c.Key).ToList(), "같은 카드");
            Assert.AreEqual(rc.S.Coin, rc2.S.Coin);
            rc2.PickChoice(0);
            Assert.AreEqual(RunPhase.Ready, rc2.Phase);
        }

        [Test]
        public void GreatFeast_IsSkippedWhenNothingToRestore()
        {
            for (int seed = 1; seed <= 400; seed++)
            {
                var s = NewRun(day: 4, seed: seed);
                var rc = new RunController(s);
                int picks = s.EventPicks.TryGetValue("EV_G_Feast", out var n) ? n : 0;
                s.Day = 3;
                typeof(RunController).GetField("_started", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(rc, true);
                rc.NextDay();
                rc.Judge.Result = JudgeResult.Great;
                rc.RevealJudgeEvent();
                Assert.IsFalse(s.EventPicks.ContainsKey("EV_G_Feast"), "체력 · 울타리가 가득하면 잔치 대신 다른 대성공 이벤트");
            }
        }

        // ------------------------------------------------------------------ 계정

        [Test]
        public void AccountThatClearedTheStageEarlier_GetsTheHeroShardsOnce()
        {
            var p = Outgame.NewProfile();
            p.Stages.Add(new StageSave { Key = "S_03", Cleared = true, BestDay = 30 });
            Outgame.UseProfile(p);
            string shard = Outgame.HeroShardKey("10007_SporeKeeper");
            Assert.AreEqual(30, Outgame.Count(shard));
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(Outgame.P)));
            Assert.AreEqual(30, Outgame.Count(shard), "다시 켜도 두 번 주지 않음");
            Assert.IsTrue(Outgame.UnlockHero("10007_SporeKeeper"));
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(Outgame.P)));
            Assert.AreEqual(0, Outgame.Count(shard));
        }

        [Test]
        public void FirstClear_DoesNotGrantTheShardsAgainOnReload()
        {
            string shard = Outgame.HeroShardKey("10007_SporeKeeper");
            Outgame.Settle(DB.Stages["S_03"], new RunResult { Victory = true, SurvivedDays = 30 });
            Outgame.UnlockHero("10007_SporeKeeper");
            Outgame.GetHero("10007_SporeKeeper").Unlocked = false;   // 조각만 쓴 상황을 만들어도
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(Outgame.P)));
            Assert.AreEqual(0, Outgame.Count(shard));
        }

        [Test]
        public void ResetProfile_CountsTodaysLogin()
        {
            Outgame.ResetProfile();
            var login = DB.Missions.First(m => m.Type == Outgame.Daily && m.Counter == "Login");
            Assert.AreEqual(1, Outgame.MissionProgress(login));
        }

        // ------------------------------------------------------------------ 화면 글자

        [Test]
        public void ChoiceTree_OnlyExtraCardsAreCalledSide()
        {
            Assert.IsTrue(ChoiceTree.IsSide(DB.Choices["CH_K_Sword_2S"]), "교체 카드가 따로 있는 단계의 덤 카드만 보조");
            foreach (var key in new[] { "CH_Path_MeeLam_2", "CH_Path_MeeLam_3", "CH_Path_PaladinLam_3", "CH_Path_PaladinLam_3_Precision" })
                Assert.IsFalse(ChoiceTree.IsSide(DB.Choices[key]), key + " 는 본줄기");
        }

        [Test]
        public void LamLevelText_ShowsTheIncreaseOfThatLevel()
        {
            StringAssert.Contains("기술 위력 +10%", Outgame.LamLevelText("10201_SwordLam", 3));
            StringAssert.Contains("기술 위력 +10%", Outgame.LamLevelText("10201_SwordLam", 6), "누적 20%가 아니라 이번에 오르는 10%");
        }

        [Test]
        public void FormatStat_KeepsSmallGainsVisible()
        {
            Assert.AreEqual("+2.16", Outgame.FormatStat("Defence", "Add", 2.16f));
            Assert.AreEqual("+14", Outgame.FormatStat("Attack", "Add", 14f));
            Assert.AreEqual("+123", Outgame.FormatStat("MaxHP", "Add", 123.4f));
        }

        [Test]
        public void LimitedDayEffects_ShowHowLongTheyLast()
        {
            var rc = new RunController(NewRun(day: 2));
            var card = rc.Log.Add(LogStyle.Normal, LogBadge.Normal, "테스트");
            rc.ApplyEffect("RE_AtkDown_10_2d", card);
            StringAssert.Contains("(2일)", card.Chips.Last().Text);
        }

        // ------------------------------------------------------------------ 진 판 진행 보상 (2026-12-04)

        [Test]
        public void Defeat_GivesClearRewardForTheDaysSurvived()
        {
            var stage = DB.Stages["S_03"];
            int rate = DB.RuleInt("DefeatRewardRate", 10000);
            var fixedRows = DB.RewardGroup(stage.ClearReward).Where(x => x.GrantType != "Random").ToList();
            Assert.IsTrue(fixedRows.Any(x => x.ContentKey == "Gold"), "반복 클리어 보상에 골드가 있어야 하는 시험");
            var before = fixedRows.Select(x => x.ContentKey).Distinct().ToDictionary(k => k, k => Outgame.Count(k));
            long equipBefore = DB.RewardGroup(stage.ClearReward).Where(x => x.GrantType == "Random").Sum(x => Outgame.Count(x.ContentKey));

            var st = Outgame.Settle(stage, new RunResult { Victory = false, SurvivedDays = 15, KillExp = 10 }, "lost-run");
            foreach (var key in before.Keys)
            {
                long expected = fixedRows.Where(x => x.ContentKey == key).Sum(x => x.Amount * rate * 15L / (10000L * stage.TotalDays));
                Assert.AreEqual(expected, Outgame.Count(key) - before[key], key);
                long full = fixedRows.Where(x => x.ContentKey == key).Sum(x => x.Amount);
                Assert.Less(Outgame.Count(key) - before[key], full, key + " — 이긴 판보다 적게");
            }
            Assert.AreEqual(equipBefore, DB.RewardGroup(stage.ClearReward).Where(x => x.GrantType == "Random").Sum(x => Outgame.Count(x.ContentKey)), "무작위 장비 주문서는 이긴 판만");
            Assert.IsFalse(st.FirstClear);
            Assert.IsFalse(Outgame.StageSave(stage.Key).Cleared);
            Assert.IsTrue(Outgame.CanDoubleRunRewards(st), "진 판 보상도 광고 2배");

            long gold = Outgame.P.Gold;
            Outgame.Settle(stage, new RunResult { Victory = false, SurvivedDays = 15 }, "lost-run");
            Assert.AreEqual(gold, Outgame.P.Gold, "같은 판은 한 번만");
            Assert.AreEqual(0, Outgame.Settle(stage, new RunResult { Victory = false, SurvivedDays = 0 }, "day0-run").Rewards.Count, "버틴 날이 없으면 없음");
            Assert.AreEqual(Outgame.DefeatReward(stage, stage.TotalDays).Sum(x => x.Amount),
                Outgame.DefeatReward(stage, stage.TotalDays + 9).Sum(x => x.Amount), "전체 날보다 많이 셀 수 없음");
        }
    }
}
