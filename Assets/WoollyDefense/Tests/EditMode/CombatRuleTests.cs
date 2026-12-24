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
    /// <summary>데이터 테이블 v0.4 참조 무결성 + 전투 기획서 v0.2 의 예시 수치를 그대로 검증한다.</summary>
    public class CombatRuleTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        static RunState NewRun(string stage = "S_01", int day = 1, string hero = "10001_Captain", int seed = 7)
        {
            var s = new RunState(DB.Stages[stage], RunLoadout.CreateDefault(hero), seed) { Day = day };
            return s;
        }

        // ------------------------------------------------------------------ 데이터

        [Test]
        public void Tables_RowCountsMatchGuide()
        {
            // 2026-11-28 늑대 16종 (정예 · 보스 변종, Tools/WolfRoster.json) 추가 35 → 51
            Assert.AreEqual(52, DB.T.UnitData.Length); // 버섯지기 램 포함
            Assert.AreEqual(100, DB.StageList.Count);
            Assert.AreEqual(1000, DB.T.StageDay.Length);
            CollectionAssert.AreEquivalent(DB.T.StageDay.Select(d => d.WaveGroupKey).Distinct(), DB.WaveGroups.Keys);
            // 선택지 트리 v0.5 — 미니언 계열 강화 · 보조 · 완성 · 조합 기술 15종, 기술 트리 카드 · 타입 소환 카드 추가
            // + 새 늑대 기술 (WolfRoster.json) 107 → 123 · 효과 131 → 143
            // 장비 6종 × 스킬 3단계와 복합 효과 5개 추가
            Assert.AreEqual(141, DB.T.PassiveSkill.Length);
            Assert.AreEqual(178, DB.T.SkillEffect.Length);
            Assert.AreEqual(176, DB.T.Choice.Length); // 21개 램 모두 조합 단계까지 지원
            Assert.AreEqual(96, DB.T.Equip.Length);
        }

        [Test]
        public void Campaign_HasTenDaysAndAllChestAndBossEncounters()
        {
            foreach (var stage in DB.StageList)
            {
                var days = DB.T.StageDay.Where(d => d.StageKey == stage.Key).OrderBy(d => d.Day).ToList();
                bool meadow = (stage.StageIndex - 1) % 10 == 0;
                Assert.AreEqual(10, stage.TotalDays, stage.Key);
                CollectionAssert.AreEqual(Enumerable.Range(1, 10), days.Select(d => d.Day), stage.Key);
                CollectionAssert.AreEqual(new[] { 10 }, days.Where(d => d.WaveRuleKey == "WR_FinalBoss").Select(d => d.Day), stage.Key);
                CollectionAssert.AreEqual(meadow ? System.Array.Empty<int>() : new[] { 7 },
                    days.Where(d => d.WaveRuleKey == "WR_Boss").Select(d => d.Day), stage.Key);
                Assert.AreEqual("WR_Elite", days[4].WaveRuleKey, stage.Key);
                var rewards = DB.SurviveRewards[stage.Key];
                CollectionAssert.AreEqual(meadow ? new[] { 5, 10 } : new[] { 3, 6, 10 }, rewards.Select(r => r.Day), stage.Key);
                foreach (var r in rewards) Assert.IsTrue(DB.RewardGroup(r.RewardKey).Any(), r.Key);
            }
            var bosses = DB.T.UnitData.Where(u => u.UnitType == "Boss").Select(u => u.Key);
            var present = DB.T.WaveGroup.SelectMany(g => new[] { g.UnitKey }.Concat(g.UnitVariants ?? System.Array.Empty<string>()));
            CollectionAssert.IsSubsetOf(bosses, present.Distinct());
        }

        [Test]
        public void Campaign_BossHealthRisesBetweenMidBossAndFinalAndAcrossRegions()
        {
            float previousFinalMax = 0f, previousFinalDps = 0f;
            int previousSet = -1;
            foreach (var stage in DB.StageList.OrderBy(s => s.StageIndex))
            {
                int stageSet = (stage.StageIndex - 1) / 10;
                if (stageSet != previousSet)
                {
                    previousFinalMax = previousFinalDps = 0f;
                    previousSet = stageSet;
                }
                float previousBossMax = 0f;
                foreach (var day in DB.T.StageDay.Where(d => d.StageKey == stage.Key).OrderBy(d => d.Day))
                {
                    var waveType = DB.WaveRules[day.WaveRuleKey].WaveType;
                    if (waveType != "Boss" && waveType != "FinalBoss") continue;

                    var boss = DB.WaveGroups[day.WaveGroupKey].Single(r => DB.Units[r.UnitKey].UnitType == "Boss");
                    var world = new BattleWorld(NewRun(stage.Key, day.Day));
                    var variants = new[] { boss.UnitKey }.Concat(boss.UnitVariants ?? System.Array.Empty<string>());
                    var enemies = variants.Select(key => world.SpawnEnemy(DB.Units[key],
                        boss.HpMag / 10000f, boss.AtkMag / 10000f, null)).ToArray();
                    var health = enemies.Select(e => e.MaxHp).ToArray();
                    Assert.Greater(health.Min(), previousBossMax, stage.Key + " " + day.Day + "일차 보스 체력 역전");
                    previousBossMax = health.Max();
                    if (waveType == "FinalBoss")
                    {
                        Assert.Greater(health.Min(), previousFinalMax, stage.Key + " 이전 지역보다 낮은 최종 보스 체력");
                        previousFinalMax = previousBossMax;
                        var dps = enemies.Select(e => e.Atk / e.AtkInterval).ToArray();
                        Assert.Greater(dps.Min(), previousFinalDps, stage.Key + " 이전 지역보다 낮은 최종 보스 초당 피해");
                        previousFinalDps = dps.Max();
                    }
                }
            }
        }

        [Test]
        public void Tables_AllReferencesResolve()
        {
            var errors = new List<string>();
            foreach (var d in DB.T.StageDay)
            {
                if (!DB.WaveRules.ContainsKey(d.WaveRuleKey)) errors.Add("WaveRule " + d.WaveRuleKey);
                if (!DB.WaveGroups.ContainsKey(d.WaveGroupKey)) errors.Add("WaveGroup " + d.WaveGroupKey);
                if (!DB.EventPools.ContainsKey(d.EventPoolKey)) errors.Add("EventPool " + d.EventPoolKey);
            }
            foreach (var g in DB.T.WaveGroup) if (!DB.Units.ContainsKey(g.UnitKey)) errors.Add("Unit " + g.UnitKey);
            foreach (var e in DB.T.Event) foreach (var k in e.EffectKeys) if (!DB.RunEffects.ContainsKey(k)) errors.Add("RunEffect " + k);
            foreach (var g in DB.T.EventGroup) if (!DB.Events.ContainsKey(g.EventKey)) errors.Add("Event " + g.EventKey);
            foreach (var c in DB.T.Choice)
            {
                if (!string.IsNullOrEmpty(c.SkillKey) && !DB.Skills.ContainsKey(c.SkillKey)) errors.Add("Skill " + c.SkillKey);
                foreach (var k in c.ReplaceSkills) if (!DB.Skills.ContainsKey(k)) errors.Add("Replace " + k);
                foreach (var k in c.RequireChoices.Concat(c.RequireAnyChoices).Concat(c.ExcludeChoices)) if (!DB.Choices.ContainsKey(k)) errors.Add("Choice " + c.Key + " → " + k);
                foreach (var k in c.EffectKeys) if (!DB.RunEffects.ContainsKey(k)) errors.Add("RunEffect " + k);
            }
            foreach (var s in DB.T.PassiveSkill)
            {
                foreach (var k in s.EffectKeys) if (!DB.SkillEffects.ContainsKey(k)) errors.Add("SkillEffect " + k);
                foreach (var k in s.LinkedSkills) if (!DB.Skills.ContainsKey(k)) errors.Add("Linked " + k);
                if (!string.IsNullOrEmpty(s.ProjectileKey) && !DB.Projectiles.ContainsKey(s.ProjectileKey)) errors.Add("Projectile " + s.ProjectileKey);
            }
            foreach (var fx in DB.T.SkillEffect)
                if (fx.SkillEffectType == "ApplyBuff" && !DB.Buffs.ContainsKey(fx.BuffKey)) errors.Add("Buff " + fx.BuffKey);
            foreach (var u in DB.T.UnitData)
            {
                if (!string.IsNullOrEmpty(u.ProjectileKey) && !DB.Projectiles.ContainsKey(u.ProjectileKey)) errors.Add("Projectile " + u.ProjectileKey);
                foreach (var k in u.PassiveSkillList) if (!DB.Skills.ContainsKey(k)) errors.Add("Passive " + k);
                Assert.IsNotNull(Resources.Load<Texture2D>("Sprites/Units/" + u.Key), "유닛 스프라이트 없음 " + u.Key);
            }
            foreach (var map in DB.T.BattleMap)
                Assert.AreEqual(map.MaxSlot * 2, map.SlotPositions.Length, map.Key); // 칸마다 x, y 좌표 두 값
            Assert.IsEmpty(errors, string.Join(", ", errors.Distinct()));
        }

        // ------------------------------------------------------------------ 피해 공식 (p.19 · p.20)

        [Test]
        public void Damage_CaptainLv10PowerAttackCritOnArmorWolf_Is204()
        {
            var s = NewRun();
            var w = new BattleWorld(s);
            var armor = w.SpawnEnemy(DB.Units["70003_ArmorWolf"], 1f, 1f, 5f);
            armor.Hp = armor.MaxHp = 9999f;
            var a = new Attacker { IsHero = true, Atk = 32f * 1.45f, CritChance = 1f, CritDamage = 1.5f };
            float dmg = w.DealDamage(armor, a.Atk * 3f, a, true, false);
            Assert.AreEqual(204f, dmg);
        }

        [Test]
        public void NewChampionCombatRules()
        {
            var wolf = DB.Units["70001_Wolf"];
            var necro = new BattleWorld(NewRun(hero: "10004_MeeNecro"));
            for (int i = 0; i < 4; i++)
            {
                var enemy = necro.SpawnEnemy(wolf, 1f, 1f, 2f);
                necro.DealDamage(enemy, enemy.Hp + 10f, necro.HeroAttacker(), false, true);
            }
            Assert.AreEqual(3, necro.SoulSummons.Count);
            Assert.AreEqual("10101_MeeLam", necro.SoulSummons[0].Unit.Data.UnitKey);
            Assert.AreEqual(0, necro.Run.Board.Count);
            var nearby = necro.SpawnEnemy(wolf, 100f, 1f, 2f);
            foreach (var summon in necro.SoulSummons) summon.Unit.Pos = nearby.Pos;
            for (int i = 0; i < 30; i++) necro.Step(BattleWorld.FixedDt);
            Assert.Less(nearby.Hp, nearby.MaxHp);
            foreach (var summon in necro.SoulSummons) summon.Remaining = 0.001f;
            necro.Step(BattleWorld.FixedDt);
            Assert.AreEqual(0, necro.SoulSummons.Count);

            var shade = new BattleWorld(NewRun(hero: "10005_BlackMeadow"));
            var pack = new List<Enemy>();
            for (int i = 0; i < 4; i++)
            {
                var enemy = shade.SpawnEnemy(wolf, 100f, 1f, shade.Map.HeroDist - 1f);
                enemy.Pos = shade.Hero.Pos + Vector2.up;
                pack.Add(enemy);
            }
            shade.Run.HeroHp = 500f;
            shade.Hero.AtkTimer = 0f;
            shade.Step(BattleWorld.FixedDt);
            Assert.AreEqual(0, shade.Hero.AttackCount);
            for (int frame = 0; frame < 12 && shade.Hero.AttackCount == 0; frame++)
                shade.Step(BattleWorld.FixedDt);
            Assert.AreEqual(1, shade.Hero.AttackCount);
            Assert.AreEqual(3, pack.Count(e => e.Hp < e.MaxHp));
            float lost = pack.Sum(e => e.MaxHp - e.Hp);
            Assert.AreEqual(500f + lost * 0.15f, shade.Run.HeroHp, 0.01f);

            var snow = new BattleWorld(NewRun(hero: "10006_MeeSnow"));
            var victim = snow.SpawnEnemy(wolf, 100f, 1f, snow.Map.HeroDist - 1f);
            victim.Pos = snow.Hero.Pos + Vector2.up;
            var source = snow.HeroAttacker();
            Assert.AreEqual(20f, snow.DealDamage(victim, 20f, source, false, true));
            snow.Hero.AbilityTimer = 0f;
            snow.Step(BattleWorld.FixedDt);
            Assert.IsTrue(victim.Buffs.Any(b => b.Kind == BuffKind.Freeze));
            Assert.AreEqual(30f, snow.DealDamage(victim, 20f, source, false, true));
        }

        [Test]
        public void PoisonMushroom_LandsOnGroundAndExpiresAfter180Steps()
        {
            var world = new BattleWorld(NewRun(hero: "10007_SporeKeeper"));
            var wolf = DB.Units["70001_Wolf"];
            float distance = world.Map.HeroDist - 2.5f;
            var original = world.SpawnEnemy(wolf, 100f, 1f, distance);
            for (int i = 0; i < 90 && world.Hero.AttackCount == 0; i++) world.Step(BattleWorld.FixedDt);
            var shot = world.Projectiles.Single(p => p.Def.Key == "PJ_PoisonMushroom");
            var center = shot.TargetPos;
            world.Hero.AtkTimer = 100f;
            world.DealDamage(original, original.Hp + 100f, default, false, true);
            for (int i = 0; i < 90 && world.SporeZones.Count == 0; i++) world.Step(BattleWorld.FixedDt);
            Assert.AreEqual(center, world.SporeZones.Single().Center);

            var entrant = world.SpawnEnemy(wolf, 100f, 1f, distance);
            entrant.BaseMove = 0f;
            entrant.Lateral = entrant.LaneX = 0f;
            var outside = world.SpawnEnemy(wolf, 100f, 1f, 0f);
            outside.BaseMove = 0f;
            for (int i = 0; i < 179; i++) world.Step(BattleWorld.FixedDt);
            Assert.AreEqual(1, world.SporeZones.Count);
            int pulses = world.Events.Count(e => e.Key == "spore" && e.EntityId == entrant.Id);
            Assert.AreEqual(5, pulses, "착지 후 진입한 적은 0.5~2.5초의 다섯 번만 피격");
            Assert.AreEqual(outside.MaxHp, outside.Hp);
            world.Step(BattleWorld.FixedDt);
            Assert.IsEmpty(world.SporeZones);
            float hp = entrant.Hp;
            for (int i = 0; i < 36; i++) world.Step(BattleWorld.FixedDt);
            Assert.AreEqual(hp, entrant.Hp);
        }

        [Test]
        public void CheerMushroom_BuffsEachAllyOnArrivalAndWearsOff()
        {
            var run = NewRun(hero: "10007_SporeKeeper");
            foreach (var key in new[] { "10101_MeeLam", "10102_BowLam" })
                run.Board.Summon(run.Board.Create(key, 1), new List<MergeInfo>(), out _);
            var world = new BattleWorld(run);
            world.Hero.AbilityTimer = 0f;
            world.Step(BattleWorld.FixedDt);
            Assert.AreEqual(2, world.Projectiles.Count(p => p.AllyTarget != null));
            Assert.IsTrue(world.Minions.All(m => m.CheerRemaining == 0f));
            for (int i = 0; i < 90 && world.Minions.Any(m => m.CheerRemaining == 0f); i++)
                world.Step(BattleWorld.FixedDt);
            foreach (var ally in world.Minions)
            {
                Assert.Greater(ally.CheerRemaining, 0f);
                Assert.AreEqual(run.MinionAttack(ally.Data) * 1.2f, world.MinionAttacker(ally).Atk, 0.001f);
                Assert.AreEqual(run.MinionAttackSpeed(ally.Data) * 1.2f, world.MinionAttackSpeedNow(ally), 0.001f);
            }
            for (int i = 0; i < 242; i++) world.Step(BattleWorld.FixedDt);
            foreach (var ally in world.Minions)
            {
                Assert.AreEqual(0f, ally.CheerRemaining);
                Assert.AreEqual(run.MinionAttack(ally.Data), world.MinionAttacker(ally).Atk);
                Assert.AreEqual(run.MinionAttackSpeed(ally.Data), world.MinionAttackSpeedNow(ally));
            }
        }

        [Test]
        public void SporeKeeper_RemainsRecruitmentOnlyAfterStageThree()
        {
            const string key = "10007_SporeKeeper";
            Outgame.UseProfile(Outgame.NewProfile());
            Assert.IsFalse(Outgame.CanUnlockHero(key, out _));
            Outgame.Settle(DB.Stages["S_03"], new RunResult { Victory = true, SurvivedDays = 10 });
            Assert.AreEqual(0, Outgame.Count(Outgame.HeroShardKey(key)));
            Outgame.Grant(Outgame.HeroShardKey(key), 50);
            Assert.IsFalse(Outgame.UnlockHero(key));
            Assert.IsFalse(Outgame.GetHero(key).Unlocked);
        }

        [Test]
        public void Damage_Defense_MinimumIsOne()
        {
            var s = NewRun();
            var w = new BattleWorld(s);
            var boss = w.SpawnEnemy(DB.Units["80001_WolfChief"], 1f, 1f, 5f);
            var gun = new Attacker { Atk = 7f, CritChance = 0f, CritDamage = 1.5f };
            Assert.AreEqual(1f, w.DealDamage(boss, 7f, gun, false, false));
            // 화상 · 가시는 방어 무시
            Assert.AreEqual(7f, w.DealDamage(boss, 7f, gun, false, true));
        }

        [Test]
        public void Timeout_Day7_RemainingDamageMatchesSpec()
        {
            // 7일차 · 늑대 2 + 붉은 늑대 1 → (30 + 30 + 90) × 그날 AtkMag (기획서 예시: 1.3401 → 201, 2026-12-08 1지역 배율 1.13 뒤에는 약 227)
            var s = NewRun(day: 7);
            var w = new BattleWorld(s);
            float sum = 0f;
            sum += w.SpawnEnemy(DB.Units["70001_Wolf"], 1, 1, 0f).TimeoutDamage;
            sum += w.SpawnEnemy(DB.Units["70001_Wolf"], 1, 1, 0f).TimeoutDamage;
            sum += w.SpawnEnemy(DB.Units["71001_RedWolf"], 1, 1, 0f).TimeoutDamage;
            Assert.AreEqual(Mathf.Round(150f * DB.StageDay("S_01", 7).AtkMag / 10000f), Mathf.Round(sum));
        }

        [Test]
        public void Boss_CcDiminishes_100_50_25_ThenImmune()
        {
            var s = NewRun();
            var w = new BattleWorld(s);
            var boss = w.SpawnEnemy(DB.Units["80001_WolfChief"], 1, 1, 6f);
            var para = DB.Buffs["BE_Paralyze"];
            var got = new List<float>();
            for (int i = 0; i < 4; i++)
            {
                boss.Buffs.Clear();
                w.AddEnemyBuff(boss, para, 0.5f, 10f, "t");
                got.Add(boss.Buffs.Count > 0 ? boss.Buffs[0].Remaining : 0f);
            }
            Assert.AreEqual(0.5f, got[0], 1e-4);
            Assert.AreEqual(0.25f, got[1], 1e-4);
            Assert.AreEqual(0.125f, got[2], 1e-4);
            Assert.AreEqual(0f, got[3], "3번째 뒤에는 면역");
        }

        [Test]
        public void Knockback_BossImmune_NormalPushed()
        {
            var s = NewRun();
            var w = new BattleWorld(s);
            var boss = w.SpawnEnemy(DB.Units["80001_WolfChief"], 1, 1, 5f);
            var wolf = w.SpawnEnemy(DB.Units["70001_Wolf"], 1, 1, 5f);
            w.Knockback(boss, 1.5f);
            w.Knockback(wolf, 1.5f);
            Assert.AreEqual(0f, boss.KnockDur);
            Assert.Greater(wolf.KnockDur, 0f);
            Assert.AreEqual(3.5f, wolf.KnockToDist, 1e-4, "길을 거슬러 1.5m 밀림");
        }

        [Test]
        public void HeroAbilityLevel_Lv4()
        {
            var lv = DB.AbilityLevel("AB_Captain_Slash", 4);
            Assert.AreEqual(5.6f, lv.Cooltime, 1e-4);
            Assert.AreEqual(48000, lv.Value);
        }

        // ------------------------------------------------------------------ 미니언 칸 · 머지 (p.11)

        [Test]
        public void Merge_ThreeSameStar_ResultAtClosestSlot_AndChains()
        {
            var s = NewRun("S_02");
            var b = s.Board;
            var merges = new List<MergeInfo>();
            for (int i = 0; i < 3; i++) b.Summon(b.Create("10201_SwordLam", 1), merges, out _);
            Assert.AreEqual(1, b.Count);
            Assert.AreEqual(2, b.Slots[b.Order[0]].Star);
            for (int i = 0; i < 6; i++) b.Summon(b.Create("10201_SwordLam", 1), merges, out _);
            Assert.AreEqual(1, b.Count, "1성 9개 → 3성 1개 (연쇄 머지)");
            Assert.AreEqual(3, b.Slots[b.Order[0]].Star);
        }

        [Test]
        public void Overflow_WhenFullAndNoMerge()
        {
            var s = NewRun("S_01");   // 양떼 마을 12칸
            var b = s.Board;
            var merges = new List<MergeInfo>();
            string[] keys = { "10201_SwordLam", "10102_BowLam", "20003_GunSheep", "10104_MedicLam" };
            for (int i = 0; i < 6; i++) b.Summon(b.Create(keys[i % 4], 1), merges, out _);
            for (int i = 6; i < b.SlotCount; i++) b.Summon(b.Create(keys[i % 4], 5), merges, out _);
            Assert.AreEqual(12, b.Count);
            // 검사 · 궁수는 2마리씩 → 3번째가 오면 칸이 없어도 바로 머지
            var r1 = b.Summon(b.Create("10201_SwordLam", 1), merges, out _);
            Assert.AreEqual(SummonOutcome.Merged, r1);
            var r2 = b.Summon(b.Create("10103_WizLam", 1), merges, out _);
            Assert.AreEqual(SummonOutcome.Placed, r2);
            var r3 = b.Summon(b.Create("10103_WizLam", 2), merges, out _);
            Assert.AreEqual(SummonOutcome.Overflow, r3);
            Assert.AreEqual(20, DB.SellValue(1));
            Assert.AreEqual(70, DB.SellValue(2));
        }

        // ------------------------------------------------------------------ 판정 (Event.xlsx __판정_검증)

        [Test]
        public void Judge_LuckShiftsRates()
        {
            var s = NewRun(day: 3);
            var rc = new RunController(s);
            var j0 = rc.MakeJudge(false);
            Assert.AreEqual(0.15f, j0.Fail, 1e-4);
            Assert.AreEqual(0.10f, j0.Great, 1e-4);
            s.Mods.Add(new RunMod { Target = "Hero", Stat = StatKind.Luck, Value = 1000 });
            s.Recompute();
            var j1 = rc.MakeJudge(false);
            Assert.AreEqual(0.10f, j1.Fail, 1e-4);
            Assert.AreEqual(0.70f, j1.Normal, 1e-4);
            Assert.AreEqual(0.20f, j1.Great, 1e-4);
            s.FailStreak = 2;
            var j2 = rc.MakeJudge(false);
            Assert.AreEqual(0f, j2.Fail);
            Assert.IsTrue(j2.FailLocked);
        }

        [Test]
        public void Judge_StartDayAlwaysNormal()
        {
            var s = NewRun(day: 1);
            var rc = new RunController(s);
            for (int i = 0; i < 20; i++) Assert.AreEqual(JudgeResult.Normal, rc.MakeJudge().Result);
        }

        // ------------------------------------------------------------------ 런 전체 (자동 진행)

        static RunResult AutoRun(string stage, RunLoadout lo, int seed, out int reachedDay, out int timeouts)
        {
            var s = new RunState(DB.Stages[stage], lo, seed);
            var rc = new RunController(s);
            rc.Begin();
            timeouts = 0;
            int guard = 0;
            while (rc.Result == null && guard++ < 5000)
            {
                if (rc.AwaitingRevive) { rc.Revive(); continue; }
                if (rc.Phase == RunPhase.Judging) { rc.ConfirmJudge(); continue; }
                if (rc.Choice != null) { rc.PickChoice(0); continue; }
                if (rc.Overflow != null) { rc.OverflowSell(); continue; }
                if (rc.Shop != null)
                {
                    int idx = rc.Shop.Offers.FindIndex(o => rc.CanBuy(o) && !o.PayWithHp);
                    if (idx >= 0) rc.BuyShop(idx); else rc.SkipShop();
                    continue;
                }
                if (rc.Scene != null) { AutoPlayer.SceneStep(rc); continue; }   // 만남 이벤트 (v1.0)
                if (rc.Phase == RunPhase.Battle)
                {
                    rc.RunBattleToEnd();
                    if (rc.LastOutcome == BattleOutcome.Timeout) timeouts++;
                    continue;
                }
                if (rc.CanNextDay) { AutoPlayer.PrepareDay(rc); rc.NextDay(); continue; }
                Assert.Fail("진행 불가 상태: " + rc.Phase);
            }
            reachedDay = s.Day;
            Assert.IsNotNull(rc.Result, "런이 끝나지 않음");
            return rc.Result;
        }

        [Test]
        public void FullRun_AllStagesAndHeroes_FinishWithoutErrors()
        {
            foreach (var st in DB.StageList)
                foreach (var hero in DB.Heroes)
                {
                    var lo = RunLoadout.CreateDefault(hero.Key, true);
                    var r = AutoRun(st.Key, lo, 11, out int day, out int to);
                    Debug.Log($"[Sim] {st.Key} {hero.Key}: {(r.Victory ? "WIN" : "LOSE")} day {day} survived {r.SurvivedDays} kills {r.Kills} timeouts {to}");
                    Assert.GreaterOrEqual(day, 1);
                }
        }

        [Test]
        public void FullRun_Stage1_GrownCaptainUsuallyClears()
        {
            int wins = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                var lo = RunLoadout.CreateDefault("10001_Captain");
                // 아웃게임 성장 가정: 영웅 Lv10 (+45%) · 공격력 훈련 10 · 미니언 Lv5 (+12%)
                lo.Meta.Apply(StatKind.Attack, true, 4500);
                lo.Meta.Apply(StatKind.MaxHP, true, 4500);
                lo.Meta.Apply(StatKind.Attack, false, 20);
                foreach (var mt in DB.MinionTypes) lo.MinionLevelBonus[mt.SkillTag] = 0.12f;
                if (AutoRun("S_01", lo, seed, out _, out _).Victory) wins++;
            }
            Debug.Log($"[Sim] S_01 성장 대장 양 승리 {wins}/6");
            Assert.Greater(wins, 0, "성장한 영웅이 양떼 마을을 한 번도 못 깸 — 밸런스 확인 필요");
        }

        // ------------------------------------------------------------------ 상인 · 아웃게임

        [Test]
        public void ShopPrice_GrowsPerDay()
        {
            var r = DB.EventShops["SH_Normal"].First(x => x.Key == "SH_Normal_01");
            Assert.AreEqual(192, r.BaseCost + r.CostPerDay * (10 - 1));
        }

        [Test]
        public void Outgame_SettleExpAndFirstClearRewards()
        {
            Outgame.UseProfile(Outgame.NewProfile());
            // v0.8 지휘관 경험치 = 처치 경험치 + 클리어 보너스 (생존 일수 경험치 없음)
            var st = Outgame.Settle(DB.Stages["S_01"], new RunResult { Victory = true, SurvivedDays = 10, KillExp = 57 });
            Assert.AreEqual(57 + 20, st.AccountExp);
            Assert.IsTrue(st.FirstClear);
            Assert.AreEqual(0, Outgame.Count("HeroShard_10002_Shield"));
            Assert.AreEqual("10002_Shield", st.NewHero);
            Assert.IsTrue(Outgame.GetHero(st.NewHero).Unlocked);
            Assert.IsTrue(Outgame.ChestReady(DB.Stages["S_01"]));
            var lose = Outgame.Settle(DB.Stages["S_02"], new RunResult { Victory = false, SurvivedDays = 4, KillExp = 12 });
            Assert.AreEqual(12, lose.AccountExp);
        }

        [Test]
        public void Outgame_HeroLevelAndEquipMerge()
        {
            var p = Outgame.NewProfile();
            p.Gold = 100000;
            Outgame.UseProfile(p);
            Outgame.Grant("HeroScroll", 100);
            var h = Outgame.CurrentHero;
            Assert.IsTrue(Outgame.LevelUpHero(h));
            Assert.AreEqual(2, h.Level);
            for (int i = 0; i < 3; i++) Outgame.AddEquip("EQ_W01_C");
            var main = Outgame.P.Equips[0];
            Assert.IsTrue(Outgame.CanMerge(main));
            Outgame.Merge(main);
            Assert.AreEqual("EQ_W01_U", main.Key);
            Assert.AreEqual(1, Outgame.P.Equips.Count);
            Outgame.Equip(main);
            var lo = Outgame.BuildLoadout();
            Assert.AreEqual(14f, lo.Meta.A(StatKind.Attack), 1e-3, "고급 나무 검 공격력 +14");
        }

        [Test]
        public void ManualMergeInheritsHighestConsumedLevelAndKeepsEquippedUid()
        {
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.P.Gold = 100000;
            var main = Outgame.AddEquip("EQ_W01_C");
            Outgame.Equip(main);
            Outgame.AddEquip(main.Key);
            Outgame.AddEquip(main.Key).Level = 5;
            var preview = Outgame.MergeLevel(main, Outgame.MergeMaterials(main), DB.Equips["EQ_W01_U"]);
            var result = Outgame.Merge(main);
            Assert.AreEqual(5, preview);
            Assert.AreEqual(preview, result.Level);
            Assert.AreEqual(main.Uid, Outgame.Equipped(EquipSlot.Weapon).Uid);
            Assert.AreEqual(1, Outgame.P.Equips.Count);
        }

        [Test]
        public void Outgame_GachaPityGivesLegendaryWithin40()
        {
            var p = Outgame.NewProfile();
            p.Gem = 1_000_000;
            Outgame.UseProfile(p);
            var prod = DB.GachaProducts.First(x => x.Key == "Premium_10");
            bool legend = false;
            for (int i = 0; i < 4 && !legend; i++)
                legend = Outgame.Pull(prod).Any(r => r.Grade == "Legendary");
            Assert.IsTrue(legend, "고급 상자 40회 안에 전설 확정");
        }

        [Test]
        public void FinalBoss_Escaped_IsImmediateDefeat_NoRevive()
        {
            // 공격력 -500% (아무도 못 잡음) · 체력은 넉넉히 → 최종 보스가 시간 안에 안 죽고 빠져나감
            var s = NewRun("S_01", 1);
            s.Mods.Add(new RunMod { Target = "Hero", Stat = StatKind.Attack, IsRate = true, Value = -50000 });
            s.Mods.Add(new RunMod { Target = "Hero", Stat = StatKind.MaxHP, IsRate = false, Value = 1000000 });
            s.Recompute();
            var rc = new RunController(s);
            rc.Begin();
            s.Day = s.TotalDays;   // 첫 '다음날' 은 일차를 올리지 않음
            rc.NextDay();
            Assert.IsTrue(s.IsBossDay(s.Day) && s.TodayRule.BossFailRule == "Defeat", "마지막 날이 최종 보스가 아님");
            int guard = 0;
            while (rc.Result == null && !rc.AwaitingRevive && guard++ < 1000) if (!AutoPlayer.Step(rc, useRevive: false)) break;
            Assert.IsFalse(rc.AwaitingRevive, "최종 보스를 놓쳤는데 부활을 묻는다");
            Assert.IsNotNull(rc.Result);
            Assert.IsFalse(rc.Result.Victory);
            Assert.IsFalse(s.ReviveUsed);
        }
    }
}
