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
    /// <summary>
    /// 스킬 전수 검증 — 런 기술 · 장비 스킬 · 영웅 기본 패시브 · 정예 / 보스 패턴을 한 전투에 모두 넣고
    /// 전투 안에서 발동하는 스킬이 각각 한 번 이상 발동했는지, 예외 없이 끝나는지 확인한다.
    /// </summary>
    public class SkillCoverageTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        static readonly HashSet<string> OutOfBattle = new HashSet<string> { "Always", "OnJudgeGreat", "OnMerge", "OnSummonOrMerge" };

        static RunState LoadedRun(string hero, string stage, int day, int seed)
        {
            var lo = RunLoadout.CreateDefault(hero, true);
            // 장비 스킬 (신화 = 3단계) 전부
            foreach (var eq in DB.T.PassiveSkill.Where(x => x.OwnerType == "Equip" && x.Level == 3)) lo.EquipSkills.Add(eq.Key);
            // 성장 — 끝까지 버티도록 넉넉하게
            lo.Meta.Apply(StatKind.Attack, true, 30000);
            lo.Meta.Apply(StatKind.MaxHP, true, 30000);
            foreach (var mt in DB.MinionTypes) lo.MinionLevelBonus[mt.SkillTag] = 3f;
            var s = new RunState(DB.Stages[stage], lo, seed) { Day = day };
            // 런 기술 전부 (일반 + 상위, 연결 기술 포함)
            foreach (var sk in DB.T.PassiveSkill.Where(x => x.OwnerType == "Run")) if (!s.RunSkills.Contains(sk.Key)) s.RunSkills.Add(sk.Key);
            s.Recompute();
            // 미니언 5타입 모두 배치 (머지되지 않게 성급을 섞어 8칸 채움)
            var merges = new List<MergeInfo>();
            foreach (var mt in DB.MinionTypes) s.Board.Summon(s.Board.Create(mt.MinionKey, 3), merges, out _);
            foreach (var mt in DB.MinionTypes)
                if (s.Board.FirstEmpty() >= 0) s.Board.Summon(s.Board.Create(mt.MinionKey, 2), merges, out _);
            return s;
        }

        static RunState StunRun()
        {
            var s = new RunState(DB.Stages["S_03"], RunLoadout.CreateDefault("10003_Carpenter", true), 5) { Day = 7 };
            s.RunSkills.Add("PS_Run_QuickFix_2");
            s.RunSkills.Add("PS_Run_QuickFix_2b");
            s.Recompute();
            return s;
        }

        /// <summary>영웅 '5번째 공격마다' 기술 — 성장을 다 넣은 판은 웨이브가 영웅 5타 전에 끝날 수 있어 성장 없는 대장 양으로 따로 본다.</summary>
        static RunState AttackCountRun()
        {
            var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault("10001_Captain"), 7) { Day = 5 };
            foreach (var sk in DB.T.PassiveSkill.Where(x => x.OwnerType == "Run" && x.Owner == "Hero" && x.TriggerType == "AttackCount"))
                s.RunSkills.Add(sk.Key);
            s.Recompute();
            return s;
        }

        /// <summary>확률이 낮은 미니언 기술 (뱅뱅 폭발탄 10% · 번개 등) — 성장을 다 넣은 판은 늑대가 몇 초 만에 쓰러져 그 램이 맞히는 횟수가 적으므로,
        /// 성장 없는 판에 그 램만 1 · 2 · 3성으로 놓고 그 램의 런 기술을 넣어 따로 본다.</summary>
        static IEnumerable<RunState> LowChanceMinionRuns()
        {
            var triggers = new HashSet<string> { "OnAttack", "OnHit", "OnCrit" };
            var tags = DB.T.PassiveSkill
                .Where(x => x.OwnerType == "Run" && x.Owner != "Hero" && x.TriggerChance < 10000 && triggers.Contains(x.TriggerType))
                .Select(x => x.Owner).Distinct().ToList();
            foreach (var tag in tags)
            {
                var mt = DB.MinionTypes.FirstOrDefault(m => m.SkillTag == tag);
                Assert.IsNotNull(mt, "기술 주인 램 없음: " + tag);
                var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault("10001_Captain"), 11) { Day = 5 };
                foreach (var sk in DB.T.PassiveSkill.Where(x => x.OwnerType == "Run" && x.Owner == tag)) s.RunSkills.Add(sk.Key);
                s.Recompute();
                var merges = new List<MergeInfo>();
                for (int star = 1; star <= 3; star++) s.Board.Summon(s.Board.Create(mt.MinionKey, star), merges, out _);
                yield return s;
            }
        }

        /// <summary>한 웨이브를 돌리며 발동한 스킬 키와 이벤트 종류를 모은다.</summary>
        static void RunWave(RunState s, HashSet<string> fired, HashSet<FxKind> events, HashSet<string> enemyBuffs, float lowHpAt = -1f, bool durableTarget = false)
        {
            var w = new BattleWorld(s);
            if (durableTarget)
            {
                // 출현 밀도가 바뀌어도 확률 스킬에 충분한 적중 기회를 준다.
                var target = w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0.01f, w.Map.HeroDist - w.Map.CellSize);
                target.Atk = 0f;
            }
            int guard = 0;
            while (!w.Ended && guard++ < 60 * 120)
            {
                if (lowHpAt >= 0f && w.Time >= lowHpAt && w.Time < lowHpAt + BattleWorld.FixedDt * 1.5f)
                    s.HeroHp = s.HeroMaxHp * 0.25f;   // HpBelow 계열 발동 확인
                w.Step(BattleWorld.FixedDt);
                foreach (var e in w.Events) events.Add(e.Kind);
                w.Events.Clear();
                foreach (var si in w.PlayerSkills) if (si.Activations > 0) fired.Add(si.S.Key);
                foreach (var m in w.Minions) foreach (var si in m.Skills) if (si.Activations > 0) fired.Add(si.S.Key);
                foreach (var en in w.Enemies)
                {
                    foreach (var si in en.Skills) if (si.Activations > 0) fired.Add(si.S.Key);
                    foreach (var b in en.Buffs) enemyBuffs.Add(b.Def.Key);
                }
            }
            w.FireWaveEnd();
            foreach (var si in w.PlayerSkills) if (si.Activations > 0) fired.Add(si.S.Key);
        }

        [Test]
        public void EveryInBattleSkill_Activates_AndNoExceptions()
        {
            var fired = new HashSet<string>();
            var events = new HashSet<FxKind>();
            var buffs = new HashSet<string>();
            // 공격형 · 수복형 영웅으로 보스 · 정예 · 최종 보스 날을 돈다
            foreach (var hero in new[] { "10001_Captain", "10003_Carpenter", "10002_Shield" })
                foreach (var day in new[] { 5, 7, 10 })
                    RunWave(LoadedRun(hero, "S_03", day, 3 + day), fired, events, buffs, lowHpAt: 1f, durableTarget: true);   // 성장을 넉넉히 줘서 웨이브가 3~5초에 끝난다 (2026-12-08 등장 시각 0.6배) — 오래 버티는 과녁을 둬서 쿨타임 기술도 돌게
            // 망치질 충격파의 기절은 수리할 때 바리케이드 앞 늑대에게만 걸린다 — 런 기술을 전부 넣으면
            // (선택지 트리 v0.5 의 조합 기술까지) 늑대가 바리케이드에 닿기 전에 쓰러지므로 성장 없는 목수 양으로 따로 확인
            RunWave(StunRun(), fired, events, buffs);
            var attackCoverage = AttackCountRun();
            attackCoverage.Loadout.EquipSkills.Add("PS_EQ_W01_3");
            attackCoverage.RunSkills.Add("PS_Run_Explosion_1");
            attackCoverage.RunSkills.Add("PS_Run_Explosion_2");
            var training = new BattleWorld(attackCoverage);
            training.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0.01f, training.Map.BarricadeDist);
            for (int frame = 0; frame < 3600 && !training.Ended; frame++)
                training.Step(BattleWorld.FixedDt);
            foreach (var skill in training.PlayerSkills)
                if (skill.Activations > 0) fired.Add(skill.S.Key);
            var guardRun = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault("10002_Shield"), 7);
            var guardWorld = new BattleWorld(guardRun);
            guardWorld.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0.01f, guardWorld.Map.BarricadeDist);
            for (int frame = 0; frame < 1800 && !guardWorld.Ended; frame++) guardWorld.Step(BattleWorld.FixedDt);
            foreach (var evt in guardWorld.Events) events.Add(evt.Kind);
            RunWave(AttackCountRun(), fired, events, buffs);
            foreach (var run in LowChanceMinionRuns()) RunWave(run, fired, events, buffs, durableTarget: true);

            foreach (var def in DB.Units.Values.Where(u => u.UnitType == "Boss" || u.UnitType == "Elite"))
            {
                var run = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault(), 0) { Day = 1 };
                run.Board.Summon(run.Board.Create("10104_MedicLam", 1), new List<MergeInfo>(), out _);
                var world = new BattleWorld(run);
                var enemy = world.SpawnEnemy(def, 100f, 0.01f, 0f);
                enemy.Hp = enemy.MaxHp * 0.4f;
                for (int frame = 0; frame < 600 && !world.Ended; frame++)
                    world.Step(BattleWorld.FixedDt);
                foreach (var skill in enemy.Skills)
                {
                    Assert.Greater(skill.Activations, 0, def.Key + " / " + skill.S.Key);
                    fired.Add(skill.S.Key);
                }
                foreach (var evt in world.Events) events.Add(evt.Kind);
                foreach (var buff in enemy.Buffs) buffs.Add(buff.Def.Key);
            }

            var expected = DB.T.PassiveSkill
                .Where(x => x.OwnerType != "Minion" && !OutOfBattle.Contains(x.TriggerType))
                .Select(x => x.Key)
                // 장비 스킬은 3단계만 넣었으므로 1 · 2단계는 제외
                .Where(k => !(DB.Skills[k].OwnerType == "Equip" && DB.Skills[k].Level != 3))
                .ToList();
            // 보스 포효는 전 스킬을 넣으면 보스가 계속 행동 정지 · 빨리 처치되어 BossPatterns 테스트에서 따로 확인
            var missing = expected.Where(k => !fired.Contains(k) && k != "PS_Boss_Roar" && k != "PS_Run_Frost_1").ToList();
            Debug.Log($"[Skill] 발동 {fired.Count} · 이벤트 {string.Join(",", events)} · 적 버프 {string.Join(",", buffs)}");
            Assert.IsEmpty(missing, "발동하지 않은 스킬: " + string.Join(", ", missing.Select(k => k + "(" + DB.Skills[k].TriggerType + ")")));
            foreach (var k in new[] { FxKind.SlotBlocked, FxKind.Summon, FxKind.Knockback, FxKind.Cc, FxKind.BarricadeBuilt, FxKind.Explosion, FxKind.Shockwave })
                Assert.IsTrue(events.Contains(k), "이벤트 없음: " + k);
            foreach (var b in new[] { "BE_Paralyze", "BE_Freeze", "BE_Stun", "BE_Slow_20", "BE_Burn_10", "BE_EliteRage_Atk" })
                Assert.IsTrue(buffs.Contains(b), "적에게 걸린 적 없는 버프: " + b);
        }

        [Test]
        public void InnateMinionSkills_ActivateFromCombatEvents()
        {
            foreach (var unit in DB.MinionTypes.Select(m => DB.Units[m.MinionKey])
                         .Where(u => u.PassiveSkillList.Length > 0))
            {
                var run = new RunState(DB.Stages["S_03"], RunLoadout.CreateDefault(), 41);
                run.Board.Summon(run.Board.Create(unit.Key, 1), new List<MergeInfo>(), out _);
                var world = new BattleWorld(run);
                var minion = world.Minions.Single();
                Assert.AreEqual(unit.PassiveSkillList.Length, minion.Skills.Count);
                minion.Pos = world.Barricades[0].Pos;
                world.Barricades[0].Hp = 1f;
                run.HeroHp = run.HeroMaxHp * 0.5f;
                var wolf = DB.Units["70001_Wolf"];
                // Keep targets in range long enough to exercise low-chance on-hit skills.
                for (int i = 0; i < 3; i++)
                {
                    var enemy = world.SpawnEnemy(wolf, 1000f, 0.01f, world.Map.BarricadeDist - 0.5f);
                    enemy.Atk = 2f;
                }
                if (minion.Skills.Any(skill => skill.Trigger == "OwnerKill"))
                {
                    var enemy = world.SpawnEnemy(wolf, 1f, 1f, world.Map.BarricadeDist);
                    world.DealDamage(enemy, enemy.MaxHp + 20f, world.MinionAttacker(minion), false, true);
                }
                for (int frame = 0; frame < 3600 && !world.Ended; frame++)
                {
                    minion.AtkTimer = 0f;
                    world.Step(BattleWorld.FixedDt);
                    world.Events.Clear();
                    if (minion.Skills.All(skill => skill.Activations > 0)) break;
                }
                foreach (var skill in minion.Skills)
                    Assert.Greater(skill.Activations, 0, skill.S.Key);
            }
        }

        [TestCase("S_01", 10, "80004_RedHoodRider")]
        [TestCase("S_03", 10, "80013_EclipseWolf")]       // 그림자 숲 최종 보스 = 일식의 늑대 황제 (Codex WolfRoster EncounterChanges)
        [TestCase("S_10", 10, "80014_BlackHoodRider")]    // 검은모자는 마지막 지역 '기계 요새' 최종 보스로 (chapter_maps REGIONS)
        public void StoryBossPreview_MatchesRestoredBattle(string stage, int day, string expected)
        {
            for (int seed = -12; seed <= 12; seed++)
            {
                var run = new RunState(DB.Stages[stage], RunLoadout.CreateDefault(), seed) { Day = day };
                var controller = new RunController(run);
                string preview = controller.TodayBoss().UnitKey;
                var restored = RunSave.Capture(controller).CreateState();
                var battle = new BattleWorld(restored);
                for (int i = 0; i < 180 && battle.Boss == null; i++)
                    battle.Step(BattleWorld.FixedDt);
                Assert.AreEqual(preview, battle.Boss?.Def.Key);
                Assert.AreEqual(expected, preview);
            }
        }

        [Test]
        public void BossPatterns_RoarSlotBlockSummon_Fire()
        {
            // 영웅 공격력을 0 으로 만들어 보스가 오래 살아 있게 한 뒤 패턴 발동을 본다
            foreach (var (stage, day, boss, kinds) in new[]
            {
                ("S_01", 10, "80004_RedHoodRider", new[] { FxKind.Summon }),
                ("S_02", 10, "80002_GreyWolfKing", new[] { FxKind.Roar, FxKind.SlotBlocked }),
                ("S_03", 10, "80013_EclipseWolf", new[] { FxKind.Roar, FxKind.Summon }),
                ("S_10", 10, "80014_BlackHoodRider", new[] { FxKind.SlotBlocked, FxKind.Summon }),
            })
            {
                var lo = RunLoadout.CreateDefault();
                lo.Meta.Apply(StatKind.Attack, true, -10000);
                lo.Meta.Apply(StatKind.MaxHP, true, 100000);
                var s = new RunState(DB.Stages[stage], lo, 0) { Day = day };
                var merges = new List<MergeInfo>();
                s.Board.Summon(s.Board.Create("10104_MedicLam", 1), merges, out _);
                var w = new BattleWorld(s);
                var seen = new HashSet<FxKind>();
                for (int i = 0; i < 60 * 30 && !w.Ended; i++)
                {
                    w.Step(BattleWorld.FixedDt);
                    foreach (var e in w.Events) seen.Add(e.Kind);
                    w.Events.Clear();
                }
                Assert.IsNotNull(w.Boss, boss + " 등장 안 함");
                Assert.AreEqual(boss, w.Boss.Def.Key);
                foreach (var k in kinds) Assert.IsTrue(seen.Contains(k), $"{boss} 패턴 {k} 발동 안 함");
            }
        }

        [Test]
        public void FrostAura_SlowsOnlyNearHero()
        {
            var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault(), 9) { Day = 2 };
            s.RunSkills.Add("PS_Run_Frost_1");
            var w = new BattleWorld(s);
            var near = w.SpawnEnemy(DB.Units["70001_Wolf"], 100f, 1f, w.Map.HeroDist - 2.0f);
            var far = w.SpawnEnemy(DB.Units["70001_Wolf"], 100f, 1f, 1.0f);
            w.Step(BattleWorld.FixedDt);
            Assert.AreEqual(0.2f, near.AuraSlow, 1e-4, "영웅 3m 안 늑대 이동 속도 -20%");
            Assert.AreEqual(0f, far.AuraSlow, "3m 밖은 영향 없음");
        }

        [Test]
        public void Josa_PicksCorrectParticle()
        {
            Assert.AreEqual("늑대 두목을", Josa.EulReul("늑대 두목"));
            Assert.AreEqual("그림자 늑대 군주가", Josa.IGa("그림자 늑대 군주"));
            Assert.AreEqual("<color=#f00>소드램</color>이", Josa.IGa("<color=#f00>소드램</color>"));
            Assert.AreEqual("양떼 마을로", Josa.EuRo("양떼 마을"));
            Assert.AreEqual("서리 언덕으로", Josa.EuRo("서리 언덕"));
            Assert.AreEqual("휴대용 번개를", Josa.EulReul("휴대용 번개"));
        }
    }
}
