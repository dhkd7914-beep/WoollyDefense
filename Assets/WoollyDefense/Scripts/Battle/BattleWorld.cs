using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.Battle
{
    /// <summary>
    /// 하루 웨이브 전투 시뮬레이션 (전투 기획서 v0.2). Unity 오브젝트에 의존하지 않는 순수 로직이며,
    /// 뷰(BattleView)는 이 상태와 Events 목록을 읽어서 그리기만 한다. 고정 dt 로 Step 을 여러 번 불러 배속을 만든다.
    /// </summary>
    public partial class BattleWorld
    {
        public const float FixedDt = 1f / 60f;

        public readonly RunState Run;
        public readonly StageDayRow Day;
        public readonly WaveRuleRow Rule;
        public readonly HeroUnit Hero = new HeroUnit();
        public readonly List<MinionUnit> Minions = new List<MinionUnit>();
        public readonly List<Enemy> Enemies = new List<Enemy>();
        public readonly List<BarricadeUnit> Barricades = new List<BarricadeUnit>();
        public readonly List<Enemy> HeroQueue = new List<Enemy>();
        public readonly List<Projectile> Projectiles = new List<Projectile>();
        public readonly List<BattleEvent> Events = new List<BattleEvent>();
        public readonly List<SkillInst> PlayerSkills = new List<SkillInst>();
        public readonly List<Buff> PlayerBuffs = new List<Buff>();
        public readonly float[] SlotBlock;

        public float Time, Duration;
        public BattleOutcome Outcome = BattleOutcome.None;
        public bool Ended => Outcome != BattleOutcome.None;
        public int TotalEnemies, KilledEnemies;
        public Enemy Boss;
        public bool BossKilled;
        public float ThornsRate;
        /// <summary>전투 맵 — 늑대는 Map.Path 를 따라 걷는다 (위치 = 길 위 거리 + 옆 간격).</summary>
        public BattleMapInfo Map => Run.Map;

        public float TimeLeft => Mathf.Max(0f, Duration - Time);
        public int RemainingEnemies => TotalEnemies - KilledEnemies;
        public bool IsBossWave => Rule.WaveType == "Boss" || Rule.WaveType == "FinalBoss";

        struct SpawnEntry { public float T; public UnitDataRow Def; public float HpMul, AtkMul, Rush; }
        readonly List<SpawnEntry> _schedule = new List<SpawnEntry>();
        int _scheduleIdx;
        int _nextId;
        Rng Rng => Run.Rng;

        // 규칙 (Common.xlsx GameRule)
        readonly float _minDamage, _queueSpacing, _ccImmuneTime, _ccResetTime, _rushSpeed;
        /// <summary>울타리가 모두 무너져 늑대가 영웅을 직접 물 때 피해 배율 (GameRule FenceDownHeroDamageRate, 2026-12-08).</summary>
        public readonly float FenceDownHeroDamage;
        readonly int _queueRows;
        readonly bool _knockBossImmune;
        readonly float[] _ccDiminish;
        static readonly float[] QueueColX = { 0f, -0.48f, 0.48f };
        const float BarricadeFrontGap = 0.5f, HeroFrontGap = 0.85f, ExtraBarricadeGap = 1.15f, BossQueueBack = 0.25f;

        // 틱마다 다시 계산하는 값
        readonly StatSheet _temp = new StatSheet();
        readonly StatSheet _minionExtra = new StatSheet();
        public float HeroAtk, HeroAspd, HeroRange, HeroCrit, HeroCritDmg, HeroDef, HeroDtr, AbilityCdr;
        public int HeroPen, AbilityTargets;
        float _dayAtkMag, _dayHpMag;
        /// <summary>영웅이 본 울타리 앞 첫 줄(보스 자리 포함)까지 닿는 데 필요한 거리 — 사거리가 짧은 영웅도 이만큼은 닿는다.</summary>
        float _heroReach, _reachDist = float.NaN;

        public BattleWorld(RunState run)
        {
            Run = run;
            Day = run.Today;
            Rule = DB.WaveRules[Day.WaveRuleKey];
            Duration = Rule.Duration;
            _dayAtkMag = Day.AtkMag / 10000f;
            _dayHpMag = Day.HpMag / 10000f;
            // 추가 성장 5일을 거친 최종전에만 적용한다. 이어 하는 10일 판은 이전 배율을 유지한다.
            if (run.TotalDays == 15 && Rule.WaveType == "FinalBoss")
            {
                _dayHpMag *= DB.RuleInt("ExtendedFinalHp", 10000) / 10000f;
                _dayAtkMag *= DB.RuleInt("ExtendedFinalAtk", 10000) / 10000f;
            }
            SlotBlock = new float[run.Map.Slots.Length];

            _minDamage = Mathf.Max(0f, DB.RuleInt("MinDamage", 1));
            _queueRows = Mathf.Max(1, DB.RuleInt("EnemyQueueRows", 3));
            _queueSpacing = DB.RuleInt("EnemyQueueSpacing", 6000) / 10000f;
            _knockBossImmune = DB.RuleInt("KnockbackBossImmune", 1) != 0;
            _ccDiminish = DB.RuleFloatList("BossCCDiminish", 10000f);
            if (_ccDiminish.Length == 0) _ccDiminish = new[] { 1f, 0.5f, 0.25f };
            _ccImmuneTime = DB.RuleFloat("BossCCImmuneTime", 4f);
            _ccResetTime = DB.RuleFloat("BossCCResetTime", 8f);
            _rushSpeed = DB.RuleInt("EnemyRushSpeed", 80000) / 10000f;
            FenceDownHeroDamage = Mathf.Max(1f, DB.RuleInt("FenceDownHeroDamageRate", 10000) / 10000f);

            // 영웅
            Hero.Def = run.HeroDef;
            Hero.Pos = run.Map.Hero;
            if (DB.HeroAbilityByHero.TryGetValue(Hero.Def.Key, out var ab))
            {
                Hero.Ability = ab;
                Hero.AbilityLevel = DB.AbilityLevel(ab.Key, run.Loadout.AbilityLevel);
                Hero.AbilityTimer = ab.StartCooltime;
            }

            // 바리케이드 (본 바리케이드 + 방패 양 추가 설치분 이월)
            var main = new BarricadeUnit { IsMain = true, Dist = run.Map.BarricadeDist, Pos = run.Map.Barricade, Max = run.BarricadeMax };
            main.Hp = Mathf.Min(run.BarricadeHp, main.Max);
            Barricades.Add(main);
            foreach (var ex in run.Extras)
                if (ex.Hp > 0)
                {
                    float d = ExtraBarricadeDist();
                    Barricades.Add(new BarricadeUnit { Dist = d, Pos = run.Map.Eval(d), Hp = ex.Hp, Max = ex.Max });
                }

            // 미니언
            foreach (var slot in run.Board.Order)
            {
                var m = run.Board.Slots[slot];
                if (m == null) continue;
                var mu = new MinionUnit { Data = m, Slot = slot, Pos = run.Map.Slots[slot], AtkTimer = 0.2f + 0.1f * Minions.Count };
                foreach (var pb in m.PendingBuffs)
                    if (DB.Buffs.TryGetValue(pb.BuffKey, out var bd)) mu.Buffs.Add(MakeBuff(bd, pb.Time, 0f, "merge"));
                m.PendingBuffs.Clear();
                foreach (var key in m.Def.PassiveSkillList)
                    if (DB.Skills.TryGetValue(key, out var skill) && skill.OwnerType == "Minion")
                        mu.Skills.Add(NewInst(skill, minion: mu));
                Minions.Add(mu);
            }

            BuildSchedule();
            BuildSkills();
            RecalcStats();
            FireTrigger("WaveStart", null);
            FireMinionEvent("WaveStart", null);
            RecalcStats();
        }

        /// <summary>전투 밖 — 본 울타리와 이월된 추가 울타리 앞 늑대까지 닿는 데 필요한 거리.</summary>
        public static float HeroReach(RunState s)
        {
            float best = HeroReach(s.Map, s.Map.BarricadeDist), d = s.Map.BarricadeDist;
            foreach (var ex in s.Extras)
            {
                if (ex.Hp <= 0f) continue;
                d = NextBarricadeDist(s.Map, d);
                best = Mathf.Max(best, HeroReach(s.Map, d));
            }
            return best;
        }

        /// <summary>
        /// 영웅 자리에서 길 위 barricadeDist 에 선 울타리 앞 첫 줄 · 보스 자리 중 가장 먼 곳까지의 거리. 맵마다 울타리 칸이 달라
        /// 표의 사거리(방패 양 4.0m · 흑초원 3.9m)가 첫 줄(4.25m)에 못 미치면 울타리가 서 있는 동안 영웅이 한 번도 때리지 못했다.
        /// </summary>
        public static float HeroReach(BattleMapInfo map, float barricadeDist)
        {
            float d = barricadeDist - BarricadeFrontGap;
            float best = (map.Eval(d - BossQueueBack) - map.Hero).magnitude;
            foreach (float x in QueueColX)
                best = Mathf.Max(best, new Vector2((map.Eval(d) - map.Hero).magnitude, x).magnitude);
            return best + 0.05f;
        }

        /// <summary>살아 있는 바리케이드 중 가장 바깥(스폰 쪽) 것의 길 위 거리.</summary>
        float OuterBarricadeDist()
        {
            float d = Run.Map.BarricadeDist;
            foreach (var b in Barricades) if (b.Alive) d = Mathf.Min(d, b.Dist);
            return d;
        }

        /// <summary>방패 양이 새로 세우는 바리케이드 자리 — 가장 바깥 바리케이드보다 한 칸 앞 (스폰과는 1m 이상 떨어짐).</summary>
        float ExtraBarricadeDist() => NextBarricadeDist(Run.Map, OuterBarricadeDist());

        static float NextBarricadeDist(BattleMapInfo map, float outer) =>
            Mathf.Max(Mathf.Max(1f, Mathf.Max(map.SharedPathStartDist, map.PortalExitDist) +
                BarricadeFrontGap + BossQueueBack), outer - ExtraBarricadeGap);

        public Vector2 PosOf(Enemy e) => Run.Map.Route(e.AlternateRoute).At(e.Dist, e.Lateral);
        public Vector2 HeadingOf(Enemy e) => Run.Map.Route(e.AlternateRoute).Tangent(e.Dist);

        bool _nextSpawnOnAlternate;

        void BuildSchedule()
        {
            if (!DB.WaveGroups.TryGetValue(Day.WaveGroupKey, out var rows)) return;
            foreach (var r in rows)
            {
                if (!DB.Units.TryGetValue(Run.WaveUnitKey(r), out var def)) continue;
                for (int i = 0; i < r.SpawnCount; i++)
                    _schedule.Add(new SpawnEntry { T = r.SpawnTime + i * r.SpawnInterval, Def = def, HpMul = r.HpMag / 10000f, AtkMul = r.AtkMag / 10000f, Rush = r.RushDist });
            }
            _schedule.Sort((a, b) => a.T.CompareTo(b.T));
            TotalEnemies = _schedule.Count;
        }

        // ------------------------------------------------------------------ main loop

        public void Step(float dt)
        {
            if (Ended)
            {
                // 남은 늑대는 길을 거슬러 굴로 돌아간다
                foreach (var e in Enemies)
                    if (e.Retreating)
                    {
                        float previous = e.Dist;
                        e.Dist -= 3f * dt;
                        if (Map.HasPortal && previous >= Map.PortalExitDist && e.Dist < Map.PortalExitDist)
                            e.Dist -= Map.PortalExitDist - Map.PortalEntryDist;
                        e.RetreatT += dt;
                        e.Pos = PosOf(e);
                    }
                return;
            }
            Time += dt;
            SpawnDue();
            UpdateBuffs(dt);
            RecalcStats();
            UpdatePlayerSkills(dt);
            UpdateHeroAbility(dt);
            UpdateHeroAttack(dt);
            UpdateMinions(dt);
            UpdateSoulSummons(dt);
            UpdateEnemies(dt);
            UpdateSporeZones(dt);
            UpdateProjectiles(dt);
            Enemies.RemoveAll(e => e.Dead);
            CheckEnd();
        }

        void SpawnDue()
        {
            while (_scheduleIdx < _schedule.Count && _schedule[_scheduleIdx].T <= Time)
            {
                var s = _schedule[_scheduleIdx++];
                bool split = Run.Map.HasAlternatePath && s.Def.UnitType != "Boss";
                var e = SpawnEnemy(s.Def, s.HpMul, s.AtkMul, null, split && _nextSpawnOnAlternate);
                if (split) _nextSpawnOnAlternate = !_nextSpawnOnAlternate;
                // 등장 돌진 — 울타리 앞까지는 달리지 않는다 (대열 자리와 겹치지 않게)
                if (s.Rush > 0f) e.RushTo = Mathf.Min(s.Rush, Run.Map.BarricadeDist - 2f);
            }
        }

        /// <summary>늑대를 길 위 거리 dist 에 만든다 (null = 굴 입구, 스폰 칸보다 SpawnLead 만큼 뒤).</summary>
        public Enemy SpawnEnemy(UnitDataRow def, float hpMul, float atkMul, float? dist, bool alternateRoute = false)
        {
            var e = new Enemy
            {
                Id = ++_nextId,
                Def = def,
                AlternateRoute = alternateRoute && Run.Map.HasAlternatePath,
                IsBoss = def.UnitType == "Boss",
                IsElite = def.UnitType == "Elite",
                MaxHp = Mathf.Max(1f, def.MaxHP * _dayHpMag * hpMul),
                Atk = def.Attack * _dayAtkMag * atkMul,
                Defence = def.Defence,
                BaseMove = def.MoveSpeed / 10000f,
                AtkInterval = def.AttackSpeed > 0 ? 10000f / def.AttackSpeed : 1f,
                AtkRange = def.AttackRange / 10000f,
                TimeoutDamage = def.TimeoutDamage * _dayAtkMag,
                AtkTimer = 0.4f,
            };
            e.Hp = e.MaxHp;
            e.LaneX = e.IsBoss ? 0f : Rng.Range(-0.32f, 0.32f);
            e.Lateral = e.LaneX;
            e.Dist = Map.ClearPortalGap(dist ?? -BattleMapInfo.SpawnLead);
            e.Pos = PosOf(e);
            foreach (var key in def.PassiveSkillList)
                if (DB.Skills.TryGetValue(key, out var s)) e.Skills.Add(NewInst(s, enemy: e));
            Enemies.Add(e);
            if (e.IsBoss && Boss == null)
            {
                Boss = e;
                e.Hp = Mathf.Max(1f, e.MaxHp * Mathf.Clamp01(Run.RetryBossHealth));
                Emit(FxKind.BossAppear, e.Pos, 0, e.Id, def.Key);
            }
            else Emit(FxKind.Spawn, e.Pos, 0, e.Id, def.Key);
            return e;
        }

        void CheckEnd()
        {
            if (Run.HeroHp <= 0f) { End(BattleOutcome.HeroDead); return; }
            bool spawnsDone = _scheduleIdx >= _schedule.Count;
            if (Rule.VictoryCondition == "BossDead")
            {
                if (BossKilled) { End(BattleOutcome.Cleared); return; }
            }
            else if (spawnsDone && Enemies.Count == 0) { End(BattleOutcome.Cleared); return; }
            if (Time >= Duration)
                End(Rule.VictoryCondition == "BossDead" && !BossKilled ? BattleOutcome.BossEscaped : BattleOutcome.Timeout);
        }

        void End(BattleOutcome o)
        {
            Outcome = o;
            // 쓰러진 프레임의 대열, 탄환, 버프와 남은 출현 일정을 광고 선택 동안 동결한다.
            if (o == BattleOutcome.HeroDead && !Run.ReviveUsed && DB.RuleInt("ReviveCount", 1) > 0)
            {
                SyncToRun();
                return;
            }
            SporeZones.Clear();
            foreach (var e in Enemies) e.Retreating = true;
            foreach (var p in Projectiles) p.Done = true;
            Projectiles.Clear();
            SyncToRun();
        }

        /// <summary>바리케이드 내구도를 런 상태로 돌려준다 (다음날 이월 · 결정 1).</summary>
        public void SyncToRun()
        {
            Run.BarricadeHp = Barricades[0].Hp;
            Run.Extras.Clear();
            if (DB.RuleInt("ExtraBarricadeCarryOver", 1) != 0)
                for (int i = 1; i < Barricades.Count; i++)
                    if (Barricades[i].Alive) Run.Extras.Add(new ExtraBarricade { Hp = Barricades[i].Hp, Max = Barricades[i].Max });
        }

        /// <summary>시간 초과 시 남은 늑대(아직 안 나온 늑대 포함)의 TimeoutDamage 합 — 그날 AtkMag 반영.</summary>
        public float RemainingTimeoutDamage()
        {
            float sum = 0f;
            foreach (var e in Enemies) if (!e.Dead) sum += e.TimeoutDamage;
            for (int i = _scheduleIdx; i < _schedule.Count; i++) sum += _schedule[i].Def.TimeoutDamage * _dayAtkMag;
            return sum;
        }

        /// <summary>다음 늑대가 나올 때까지 남은 전투 시간 (없으면 무한대) — 출현 직전 경고용.</summary>
        public float NextSpawnIn => _scheduleIdx < _schedule.Count ? _schedule[_scheduleIdx].T - Time : float.MaxValue;

        public int RemainingAliveCount()
        {
            int n = 0;
            foreach (var e in Enemies) if (!e.Dead) n++;
            return n + (_schedule.Count - _scheduleIdx);
        }

        // ------------------------------------------------------------------ stats

        void RecalcStats()
        {
            _temp.Clear();
            foreach (var b in PlayerBuffs) ApplyStatBuff(_temp, b);
            var p = Run.Player;
            var def = Hero.Def;
            HeroAtk = (def.Attack + p.A(StatKind.Attack) + _temp.A(StatKind.Attack)) * Mathf.Max(0f, 1f + p.R(StatKind.Attack) + _temp.R(StatKind.Attack));
            HeroAspd = def.AttackSpeed / 10000f * Mathf.Max(0.1f, 1f + p.R(StatKind.AttackSpeed) + _temp.R(StatKind.AttackSpeed));
            // 방패 양이 세운 추가 울타리 앞까지 — 가장 바깥 울타리가 바뀌면 다시 잰다
            float outer = OuterBarricadeDist();
            if (outer != _reachDist)
            {
                _reachDist = outer;
                _heroReach = Mathf.Max(HeroReach(Run.Map, Run.Map.BarricadeDist), HeroReach(Run.Map, outer));
            }
            HeroRange = Mathf.Max((def.AttackRange + p.A(StatKind.AttackRange)) / 10000f, _heroReach);
            HeroCrit = Mathf.Clamp01((def.CriticalChance + p.A(StatKind.CriticalChance) + _temp.A(StatKind.CriticalChance)) / 10000f);
            HeroCritDmg = (def.CriticalDamage + p.A(StatKind.CriticalDamage) + _temp.A(StatKind.CriticalDamage)) / 10000f;
            HeroDef = (def.Defence + p.A(StatKind.Defence)) * Mathf.Max(0f, 1f + p.R(StatKind.Defence));
            HeroDtr = Mathf.Clamp(p.R(StatKind.DamageTakenReduce) + _temp.R(StatKind.DamageTakenReduce), 0f, 0.8f);
            HeroPen = Mathf.RoundToInt(p.A(StatKind.PenetrationCount) + _temp.A(StatKind.PenetrationCount));
            AbilityCdr = Mathf.Clamp(p.R(StatKind.AbilityCooltimeReduce) + _temp.R(StatKind.AbilityCooltimeReduce), 0f, 0.8f);
            AbilityTargets = 1 + Mathf.RoundToInt(p.A(StatKind.AbilityTargetCount) + _temp.A(StatKind.AbilityTargetCount));
            Barricades[0].Max = Run.BarricadeMax;
            if (Barricades[0].Hp > Barricades[0].Max) Barricades[0].Hp = Barricades[0].Max;
        }

        static void ApplyStatBuff(StatSheet s, Buff b)
        {
            if (b.Stat == StatKind.Count) return;
            if (b.Kind == BuffKind.StatUp || b.Kind == BuffKind.StatDown || b.Kind == BuffKind.Slow)
                s.Apply(b.Stat, b.IsRate, b.Value * b.Stacks);
        }

        StatSheet MinionExtra(MinionUnit m)
        {
            _minionExtra.CopyFrom(_temp);
            foreach (var b in m.Buffs) ApplyStatBuff(_minionExtra, b);
            if (m.CheerRemaining > 0f)
            {
                _minionExtra.Apply(StatKind.MinionAttack, true, Hero.AbilityLevel.Value);
                _minionExtra.Apply(StatKind.MinionAttackSpeed, true, Hero.AbilityLevel.Value);
            }
            return _minionExtra;
        }

        public Attacker HeroAttacker() => new Attacker
        {
            IsHero = true, Atk = HeroAtk, CritChance = HeroCrit, CritDamage = HeroCritDmg, Pos = Hero.Pos + new Vector2(0f, 0.8f)
        };

        public Attacker MinionAttacker(MinionUnit m)
        {
            var ex = MinionExtra(m);
            return new Attacker
            {
                Minion = m,
                Atk = Run.MinionAttack(m.Data, ex) * (1f + m.KillAttackBonus),
                CritChance = Run.MinionCrit(m.Data, ex),
                CritDamage = Run.MinionCritDamage(m.Data, ex),
                BossBonus = Run.Player.R(StatKind.MinionBossDamage) + ex.R(StatKind.MinionBossDamage),
                Pos = m.Pos + new Vector2(0f, 0.5f),
            };
        }

        public float MinionAttackSpeedNow(MinionUnit m) => Run.MinionAttackSpeed(m.Data, MinionExtra(m));

        public float MinionRange(MinionUnit m) => m.Data.Def.AttackRange / 10000f;

        // ------------------------------------------------------------------ hero

        void UpdateHeroAttack(float dt)
        {
            Hero.BasicMotion.Tick(dt);
            Hero.AbilityAnim = Mathf.Max(0f, Hero.AbilityAnim - dt);
            Hero.HurtFlash = Mathf.Max(0f, Hero.HurtFlash - dt);
            Hero.AtkTimer -= dt;
            if (Hero.AtkTimer > BasicAttackMotion.MaxWindup) return;
            var t = SelectTarget(Hero.Pos, HeroRange, Hero.Def.TargetPriority);
            if (t == null) { Hero.BasicMotion.CancelAim(); Hero.AtkTimer = Mathf.Max(0f, Hero.AtkTimer); return; }
            float interval = 1f / Mathf.Max(0.05f, HeroAspd);
            Hero.BasicAim = t.Pos;
            if (!Hero.BasicMotion.Ready(ref Hero.AtkTimer, interval, dt)) return;
            var a = HeroAttacker();
            if (Hero.Ability?.AbilityType == "BloodDaggers")
            {
                // 관통 기술도 단검마다 적용 (즉발 단검은 사거리 안 직선 위 늑대를 더 맞힘 — FireBasic · ImpactLine)
                FireBasic(a, t, Hero.Def.ProjectileKey, HeroPen);
                int count = 1;
                foreach (var enemy in FrontEnemies(Enemies.Count, Hero.Pos, HeroRange))
                {
                    if (count >= Hero.Ability.MaxCount) break;
                    if (enemy == t || (enemy.Pos - t.Pos).sqrMagnitude > 2.25f) continue;
                    FireBasic(a, enemy, Hero.Def.ProjectileKey, HeroPen);
                    count++;
                }
            }
            else FireBasic(a, t, Hero.Def.ProjectileKey, HeroPen);
            Hero.AtkTimer += interval;
            Hero.BasicMotion.Strike(interval);
            Hero.AttackCount++;
            foreach (var si in PlayerSkills)
                if (si.HeroOwned && si.Trigger == "AttackCount" && si.S.TriggerValue > 0 && Hero.AttackCount % si.S.TriggerValue == 0)
                    Fire(si, null);
        }

        void UpdateHeroAbility(float dt)
        {
            if (Hero.Ability == null || Hero.AbilityLevel == null) return;
            if (Hero.Ability.Cooltime <= 0f) return;
            Hero.AbilityTimer -= dt;
            if (Hero.AbilityTimer > 0f) return;
            var lv = Hero.AbilityLevel;
            float cd = lv.Cooltime * (1f - AbilityCdr);
            bool used = false;
            switch (Hero.Ability.AbilityType)
            {
                case "CheerMushroom":
                    used = ThrowCheerMushrooms();
                    break;
                case "FrostShatter":
                {
                    var target = SelectTarget(Hero.Pos, HeroRange, Hero.Def.TargetPriority);
                    if (target == null) break;
                    foreach (var enemy in EnemiesInRadius(target.Pos, 1.5f))
                        AddEnemyBuff(enemy, DB.Buffs["BE_Freeze"], 2f, HeroAtk, Hero.Ability.Key);
                    Emit(FxKind.Ice, target.Pos, 0f, target.Id, "PJ_Ice", 1.5f);
                    used = true;
                    break;
                }
                case "PowerAttack":
                {
                    var targets = FrontEnemies(AbilityTargets, Hero.Pos, HeroRange);
                    if (targets.Count == 0) break;
                    var a = HeroAttacker();
                    foreach (var t in targets)
                    {
                        var p = NewProjectile(DB.Projectiles["PJ_HeroSlash"], a, t, null);
                        p.Move = "Fixed";
                        p.Pos = t.Pos;
                        p.Delay = 0.12f;
                        p.Mul = lv.Value / 10000f;
                        p.Scale = 2.2f;
                        p.NoTriggers = true;
                    }
                    used = true;
                    break;
                }
                case "BarricadeBuild":
                {
                    int alive = Barricades.Count(b => !b.IsMain && b.Alive);
                    if (Hero.Ability.MaxCount > 0 && alive >= Hero.Ability.MaxCount) break;
                    // 늑대의 BlockIndex 가 목록 인덱스를 가리키므로 웨이브 중에는 목록에서 빼지 않고, 무너진 자리를 다시 쓴다
                    float d = ExtraBarricadeDist();
                    var nb = Barricades.FirstOrDefault(b => !b.IsMain && !b.Alive);
                    if (nb == null) { nb = new BarricadeUnit(); Barricades.Add(nb); }
                    nb.Queue.Clear();
                    nb.Dist = d;
                    nb.Pos = Run.Map.Eval(d);
                    nb.Hp = nb.Max = lv.Value;
                    RequeueBeforeBarricade(nb);
                    Emit(FxKind.BarricadeBuilt, nb.Pos, nb.Max);
                    used = true;
                    break;
                }
                case "BarricadeRepair":
                {
                    var main = Barricades[0];
                    if (main.Hp >= main.Max - 0.5f) break;
                    RepairMain(main.Max * lv.Value / 10000f * Run.RepairMul, true);
                    used = true;
                    break;
                }
            }
            if (used)
            {
                Hero.AbilityTimer = cd;
                Hero.AbilityAnim = 0.45f;
                Emit(FxKind.Ability, Hero.Pos, 0, 0, Hero.Ability.AbilityType);
            }
            else Hero.AbilityTimer = 0f;
        }

        public void RepairMain(float amount, bool heroSource, Attacker? owner = null)
        {
            var main = Barricades[0];
            if (amount <= 0f) return;
            bool wasDead = !main.Alive;
            float before = main.Hp;
            main.Hp = Mathf.Min(main.Max, main.Hp + amount);
            Run.ChargeRepairPulse(main.Hp - before);
            if (main.Hp > before)
                Events.Add(new BattleEvent { Kind = FxKind.Repair, Pos = main.Pos, Value = main.Hp - before,
                    Source = owner.HasValue ? BattleEvent.SourceOf(owner.Value) : heroSource ? 1 : 0,
                    SrcPos = owner?.Pos ?? (Hero.Pos + Vector2.up * 0.8f) });
            if (wasDead) ReleaseLowerQueues();
            if (heroSource) FireTrigger("OnRepair", null);
        }

        /// <summary>무너졌던 바리케이드가 복구되면 영웅 쪽으로 가던 늑대 중 아직 바리케이드 앞에 있는 늑대는 다시 막힌다.</summary>
        void ReleaseLowerQueues()
        {
            foreach (var e in HeroQueue.ToList())
                if (e.Dist < Barricades[0].Dist) LeaveQueue(e);
        }

        /// <summary>
        /// 방패 양이 새 바리케이드를 세우면, 안쪽 대열(뒷줄)에 서 있지만 새 바리케이드보다 바깥(스폰 쪽)에 있는 늑대는
        /// 대열을 떠나 다시 길을 찾는다 (FindBlock 과 같은 막힘 선) — 그대로 두면 대열에 묶인 채 새 바리케이드를 통과한다.
        /// </summary>
        void RequeueBeforeBarricade(BarricadeUnit nb)
        {
            float line = nb.Dist - BarricadeFrontGap + 0.05f;
            foreach (var b in Barricades)
            {
                if (b == nb) continue;
                foreach (var e in b.Queue.ToList())
                    if (e.Dist <= line) LeaveQueue(e);
            }
            foreach (var e in HeroQueue.ToList())
                if (e.Dist <= line) LeaveQueue(e);
        }

        // ------------------------------------------------------------------ minions

        /// <summary>
        /// 미니언(소환 영혼 포함) 기술 쿨타임 — 공격 · 적중 기술은 쿨타임만 돌리고 (발동은 OnBasicImpact),
        /// 주기 기술은 쿨타임이 돌면 발동한다 (칸이 막혀 있으면 기다림).
        /// </summary>
        void TickMinionSkills(MinionUnit m, float dt, bool blocked)
        {
            foreach (var si in m.Skills)
                if (si.Trigger == "OnHit" || si.Trigger == "OnAttack")
                    si.Timer = Mathf.Max(0f, si.Timer - dt);
                else if (si.Trigger == "Periodic")
                {
                    si.Timer -= dt;
                    if (si.Timer <= 0f && !blocked)
                    {
                        if (!EnemyTargets.Contains(si.TargetType) || HasSkillTarget(si, m)) { Fire(si, null); si.Timer = si.S.Cooltime; }
                        else si.Timer = 0f;
                    }
                }
        }

        void UpdateMinions(float dt)
        {
            for (int i = 0; i < SlotBlock.Length; i++)
            {
                if (SlotBlock[i] <= 0f) continue;
                SlotBlock[i] = Mathf.Max(0f, SlotBlock[i] - dt);
                if (SlotBlock[i] == 0f) Emit(FxKind.SlotReleased, Run.Map.Slots[i], 0f, i);
            }
            TickBossCasts(dt);
            foreach (var m in Minions)
            {
                m.BasicMotion.Tick(dt);
                m.SkillAnim = Mathf.Max(0f, m.SkillAnim - dt);
                TickMinionSkills(m, dt, SlotBlock[m.Slot] > 0f);

                m.AtkTimer -= dt;
                if (m.AtkTimer > BasicAttackMotion.MaxWindup) continue;
                if (SlotBlock[m.Slot] > 0f) { m.BasicMotion.CancelAim(); m.AtkTimer = Mathf.Max(0f, m.AtkTimer); continue; }

                var def = m.Data.Def;
                float interval = 1f / Mathf.Max(0.05f, MinionAttackSpeedNow(m));
                if (def.TargetPriority == "Barricade")
                {
                    // 메에딕램 — 가장 많이 부서진 바리케이드를 회복 (무너진 바리케이드는 살리지 못함)
                    BarricadeUnit tb = null;
                    foreach (var b in Barricades)
                        if (b.Alive && b.Hp < b.Max - 0.5f && (tb == null || b.Ratio < tb.Ratio)) tb = b;
                    if (!m.AimBasicAttack(tb?.Pos, interval, dt)) continue;
                    var ex = MinionExtra(m);
                    float lvBonus = Run.Loadout.MinionLevelBonus.TryGetValue(m.Tag, out var lvb) ? lvb : 0f;
                    float heal = def.Attack * RunState.StarMul(m.Data.Star) * (1f + lvBonus) * Run.RepairMul;
                    heal = Mathf.Min(heal, tb.Max - tb.Hp);
                    tb.Hp = Mathf.Min(tb.Max, tb.Hp + heal);
                    Run.ChargeRepairPulse(heal);
                    Events.Add(new BattleEvent { Kind = FxKind.Repair, Pos = tb.Pos, Value = heal, Key = "medic", Source = 2 + m.Slot, SrcPos = m.Pos });
                    Emit(FxKind.Heal, m.Pos, heal, 0, "PJ_Heal");
                    m.AtkTimer += interval;
                    m.BasicMotion.Strike(interval);
                    continue;
                }

                var t = SelectTarget(m.Pos, MinionRange(m), def.TargetPriority);
                if (!m.AimBasicAttack(t?.Pos, interval, dt)) continue;
                var a = MinionAttacker(m);
                var p = FireBasic(a, t, def.ProjectileKey, 0);
                if (p != null && m.Data.Type.SplashRadius > 0) p.Area = Mathf.Max(p.Area, m.Data.Type.SplashRadius / 10000f);
                m.AtkTimer += interval;
                m.BasicMotion.Strike(interval);
                m.AttackCount++;
                foreach (var si in m.Skills)
                    if (si.Trigger == "AttackCount" && si.S.TriggerValue > 0 && m.AttackCount % si.S.TriggerValue == 0)
                        Fire(si, null);
            }
        }

        // ------------------------------------------------------------------ targeting

        /// <summary>굴에서 나와 길(스폰 칸)에 들어선 늑대만 노린다.</summary>
        public bool Targetable(Enemy e) => !e.Dead && !e.Retreating && e.Dist >= -0.05f;

        bool AnyTargetable()
        {
            foreach (var e in Enemies) if (Targetable(e)) return true;
            return false;
        }

        /// <summary>직선으로만 날아가는 기술(검기)은 투사체가 닿는 거리 안에서만 노린다. 0 = 화면 전체.</summary>
        static float SkillRange(SkillInst si) =>
            si.Pj != null && si.Pj.ProjectileMoveType == "Direction" && si.Pj.MaxDistance > 0 ? si.Pj.MaxDistance / 10000f : 0f;

        bool HasSkillTarget(SkillInst si, MinionUnit m)
        {
            float range = si.TargetType == "FrontEnemy" ? SkillRange(si) : 0f;
            if (range <= 0f) return AnyTargetable();
            Vector2 from = MinionAttacker(m).Pos;
            foreach (var e in Enemies) if (Targetable(e) && (e.Pos - from).sqrMagnitude <= range * range) return true;
            return false;
        }

        /// <summary>쿨타임이 돌면 사거리 안 후보 중 우선순위가 가장 높은 늑대 (예약 피해가 남은 체력 이상이면 제외).</summary>
        public Enemy SelectTarget(Vector2 from, float range, string priority)
        {
            Enemy best = null;
            float bestScore = float.MaxValue;
            float r2 = range * range;
            foreach (var e in Enemies)
            {
                if (!Targetable(e)) continue;
                if ((e.Pos - from).sqrMagnitude > r2) continue;
                if (e.Pending >= e.Hp) continue;
                float score;
                // 길을 많이 걸어온(영웅에 가까운) 늑대일수록 앞쪽
                switch (priority)
                {
                    case "NearBarricade":
                        score = (e.InQueue && e.BlockIndex >= 0 ? 0f : 100f) - e.Dist;
                        break;
                    case "LowestHp":
                        score = e.HpRatio * 100f - e.Dist * 0.01f;
                        break;
                    default:
                        score = -e.Dist + (e.Pos - from).sqrMagnitude * 0.001f;
                        break;
                }
                if (score < bestScore) { bestScore = score; best = e; }
            }
            return best;
        }

        /// <summary>길을 가장 많이 걸어온(영웅에 가까운) 늑대 n마리. range &lt;= 0 이면 화면 전체.</summary>
        public List<Enemy> FrontEnemies(int n, Vector2 from, float range)
        {
            var list = new List<Enemy>();
            foreach (var e in Enemies)
                if (Targetable(e) && (range <= 0f || (e.Pos - from).sqrMagnitude <= range * range)) list.Add(e);
            list.Sort((a, b) => b.Dist.CompareTo(a.Dist));
            if (list.Count > n) list.RemoveRange(n, list.Count - n);
            return list;
        }

        List<Enemy> EnemiesInRadius(Vector2 c, float r)
        {
            var l = new List<Enemy>();
            float r2 = r * r;
            foreach (var e in Enemies) if (Targetable(e) && (e.Pos - c).sqrMagnitude <= r2) l.Add(e);
            return l;
        }

        // ------------------------------------------------------------------ enemies

        BarricadeUnit BlockOf(Enemy e) => e.BlockIndex >= 0 && e.BlockIndex < Barricades.Count ? Barricades[e.BlockIndex] : null;
        List<Enemy> QueueOf(int block) => block >= 0 ? Barricades[block].Queue : HeroQueue;
        /// <summary>대열 맨 앞 줄의 길 위 거리.</summary>
        float FrontDist(int block) => block >= 0 ? Barricades[block].Dist - BarricadeFrontGap : Run.Map.HeroDist - HeroFrontGap;

        /// <summary>늑대 앞에 있는 첫 번째(가장 바깥) 살아 있는 바리케이드. 없으면 -1 (영웅).</summary>
        int FindBlock(Enemy e)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int i = 0; i < Barricades.Count; i++)
            {
                var b = Barricades[i];
                if (!b.Alive) continue;
                if (b.Dist - BarricadeFrontGap + 0.05f >= e.Dist && b.Dist < bestD) { bestD = b.Dist; best = i; }
            }
            return best;
        }

        /// <summary>대열 idx 번째 자리 — 줄은 길을 거슬러 늘어서고, 한 줄 3마리는 길 폭 안에서 옆으로 선다.</summary>
        void QueueSlot(int block, int idx, Enemy e, out float dist, out float lateral)
        {
            int row = idx / QueueColX.Length;
            int col = idx % QueueColX.Length;
            dist = Map.ClearPortalGap(FrontDist(block) - row * _queueSpacing - (e.IsBoss ? BossQueueBack : 0f));
            lateral = QueueColX[col];
            // 대열은 EnemyQueueRows(3)줄까지 — 그 뒤는 줄을 맞추지 않고 제 자리 근처에서 기다린다 (전투 기획서 p.33)
            if (row >= _queueRows) lateral = Mathf.Lerp(lateral, e.LaneX, 0.6f);
        }

        void JoinQueue(Enemy e, int block)
        {
            var q = QueueOf(block);
            e.BlockIndex = block;
            e.QueueIndex = q.Count;
            q.Add(e);
            e.RushTo = 0f; // 등장 돌진은 한 번뿐 — 대열에 서면 끝 (나중에 대열을 떠나도 다시 달리지 않음)
        }

        void LeaveQueue(Enemy e)
        {
            if (e.BlockIndex == -99) return;
            var q = QueueOf(e.BlockIndex);
            q.Remove(e);
            for (int i = 0; i < q.Count; i++) q[i].QueueIndex = i;
            e.BlockIndex = -99;
            e.QueueIndex = -1;
        }

        float EnemyMoveRate(Enemy e)
        {
            float r = 0f;
            foreach (var b in e.Buffs)
                if (b.Stat == StatKind.MoveSpeed && (b.Kind == BuffKind.StatUp || b.Kind == BuffKind.StatDown || b.Kind == BuffKind.Slow))
                    r += b.Value * b.Stacks / 10000f;
            return r - e.AuraSlow;
        }

        public float EnemyAttackNow(Enemy e)
        {
            float r = 0f;
            foreach (var b in e.Buffs)
                if (b.Stat == StatKind.Attack && (b.Kind == BuffKind.StatUp || b.Kind == BuffKind.StatDown))
                    r += b.Value * b.Stacks / 10000f;
            return e.Atk * Mathf.Max(0f, 1f + r);
        }

        void UpdateEnemies(float dt)
        {
            // 서리 오라 (Aura) — 영웅 주변 늑대 둔화
            float auraR = 0f, auraSlow = 0f;
            foreach (var si in PlayerSkills)
                if (si.Trigger == "Aura")
                    foreach (var fx in si.Fx)
                        if (fx.SkillEffectType == "ApplyBuff" && DB.Buffs.TryGetValue(fx.BuffKey, out var bd))
                        {
                            auraR = Mathf.Max(auraR, fx.Radius / 10000f);
                            auraSlow = Mathf.Max(auraSlow, -bd.Value / 10000f);
                        }

            bool auraHit = false;
            foreach (var e in Enemies.ToList())
            {
                if (e.Dead) continue;
                e.HitFlash = Mathf.Max(0f, e.HitFlash - dt);
                e.BasicMotion.Tick(dt);
                e.AuraSlow = auraR > 0f && (e.Pos - Hero.Pos).sqrMagnitude <= auraR * auraR ? auraSlow : 0f;
                if (e.AuraSlow > 0f && !auraHit)
                {
                    auraHit = true;
                    foreach (var si in PlayerSkills) if (si.Trigger == "Aura" && si.Activations == 0) si.Activations = 1;
                }

                foreach (var si in e.Skills)
                {
                    if (si.Trigger == "Periodic")
                    {
                        si.Timer -= dt;
                        if (si.Timer <= 0f && e.Dist >= 0f && !e.Stopped) { Fire(si, null); si.Timer = si.S.Cooltime; }
                    }
                    else if (si.Trigger == "SelfHpBelow" && e.Hp <= e.MaxHp * si.S.TriggerValue / 10000f)
                        Fire(si, null);
                }
                if (e.Dead) continue;

                if (e.KnockDur > 0f)
                {
                    e.BasicMotion.CancelAim();
                    e.KnockTime += dt;
                    float k = Mathf.Clamp01(e.KnockTime / e.KnockDur);
                    e.Dist = Mathf.Lerp(e.KnockFromDist, e.KnockToDist, 1f - (1f - k) * (1f - k));
                    e.Pos = PosOf(e);
                    if (k >= 1f) e.KnockDur = 0f;
                    continue;
                }
                if (e.Stopped) { e.BasicMotion.CancelAim(); continue; }

                float moveRate = Mathf.Max(0.1f, 1f + EnemyMoveRate(e));
                float speed = e.BaseMove * moveRate;
                float movementTime = dt;
                if (e.InQueue)
                {
                    QueueSlot(e.BlockIndex, e.QueueIndex, e, out float td, out float tl);
                    if (Map.HasPortal && e.Dist >= Map.PortalExitDist) td = Mathf.Max(td, Map.PortalExitDist);
                    float previous = e.Dist;
                    e.Dist = Map.MoveAlong(e.Dist, td, speed, ref movementTime);
                    if (td >= Map.PortalExitDist) EnterPortal(e, previous);
                    e.Lateral = Mathf.MoveTowards(e.Lateral, tl,
                        Mathf.Max(0.8f, speed * Map.SpeedMultiplierAt(e.Dist)) * dt);
                    e.Pos = PosOf(e);
                    bool front = e.QueueIndex < QueueColX.Length && Mathf.Abs(e.Dist - td) < 0.2f && Mathf.Abs(e.Lateral - tl) < 0.2f;
                    if (!front) { e.BasicMotion.CancelAim(); continue; }
                    e.AtkTimer -= dt;
                    if (!e.BasicMotion.Ready(ref e.AtkTimer, e.AtkInterval, dt)) continue;
                    e.AtkTimer = e.AtkInterval;
                    e.BasicMotion.Strike(e.AtkInterval);
                    float atk = EnemyAttackNow(e);
                    int bi = e.BlockIndex;
                    var b = BlockOf(e);
                    if (b != null)
                    {
                        if (Run.FenceGuards > 0 && atk > 0f)
                        {
                            Run.FenceGuards--;
                            Emit(FxKind.Text, b.Pos, Run.FenceGuards, bi, "구름 방벽");
                            continue;
                        }
                        atk *= 1f - Run.FenceDamageReduce;
                        b.Hp = Mathf.Max(0f, b.Hp - atk);
                        b.HitFlash = 0.12f;
                        Events.Add(new BattleEvent { Kind=FxKind.WallImpact, Pos=b.Pos, SrcPos=e.Pos,
                            EntityId=bi, Value=atk, Key=e.Def.Key });
                        // 가시 반사로 늑대가 죽으면 대열에서 빠져 BlockIndex 가 초기화되므로 미리 잡아 둔 인덱스를 쓴다
                        if (ThornsRate > 0f) DealDamage(e, atk * ThornsRate, default, false, true, "thorns");
                        FireMinionEvent("WallHit", e);
                        if (!b.Alive)
                        {
                            FireMinionEvent("WallBreak", e);
                            BreakBarricade(bi);
                        }
                    }
                    else
                    {
                        // 막아 줄 울타리가 없어 영웅을 직접 문다 — 울타리를 지키는 의미가 있게 피해가 커진다
                        float dmg = Mathf.Max(_minDamage, (atk - HeroDef) * (1f - HeroDtr)) * FenceDownHeroDamage;
                        dmg = Mathf.Round(dmg);
                        Run.DamageHero(dmg);
                        Hero.HurtFlash = 0.15f;
                        Emit(FxKind.Damage, Hero.Pos + new Vector2(0f, 1.4f), dmg, 0, "hero");
                    }
                }
                else
                {
                    e.BasicMotion.CancelAim();
                    int block = FindBlock(e);
                    var q = QueueOf(block);
                    float tail = Map.ClearPortalGap(FrontDist(block) - (q.Count / QueueColX.Length) * _queueSpacing);
                    float previous = e.Dist;
                    // 등장 돌진 중이면 돌진 속도 (둔화가 걸려도 같은 비율로 느려짐), 돌진 끝을 넘지 않게
                    if (e.Rushing && _rushSpeed > speed)
                        e.Dist = Map.MoveAlong(e.Dist, e.RushTo, _rushSpeed * moveRate, ref movementTime);
                    e.Dist = Map.MoveAlong(e.Dist, float.PositiveInfinity, speed, ref movementTime);
                    if (tail >= Map.PortalExitDist) EnterPortal(e, previous);
                    if (Map.HasPortal && e.Dist >= Map.PortalExitDist) tail = Mathf.Max(tail, Map.PortalExitDist);
                    // 돌진 끝에 닿으면 돌진 종료 (밀려나 돌진 끝 아래로 돌아가도 다시 달리지 않게)
                    if (e.RushTo > 0f && e.Dist >= e.RushTo) e.RushTo = 0f;
                    e.Lateral = Mathf.MoveTowards(e.Lateral, e.LaneX, 0.6f * dt);
                    if (e.Dist >= tail)
                    {
                        e.Dist = Mathf.Min(e.Dist, tail + 0.05f);
                        JoinQueue(e, block);
                    }
                    e.Pos = PosOf(e);
                }
            }
        }

        void EnterPortal(Enemy e, float previous)
        {
            if (!Map.HasPortal || previous >= Map.PortalEntryDist || e.Dist < Map.PortalEntryDist) return;
            e.Dist += Map.PortalExitDist - Map.PortalEntryDist;
            e.RushTo = 0f;
            Emit(FxKind.Portal, Map.Eval(Map.PortalEntryDist), 0f, e.Id);
            Emit(FxKind.Portal, Map.Eval(Map.PortalExitDist), 1f, e.Id);
        }

        void BreakBarricade(int idx)
        {
            var b = Barricades[idx];
            Emit(FxKind.BarricadeBroken, b.Pos, 0, idx);
            foreach (var e in b.Queue.ToList())
            {
                e.BlockIndex = -99;
                e.QueueIndex = -1;
            }
            b.Queue.Clear();
        }

        public bool Knockback(Enemy e, float dist)
        {
            if (e.Dead || dist <= 0f || (e.IsBoss && _knockBossImmune)) return false;
            LeaveQueue(e);
            e.RushTo = 0f; // 돌진 중 밀려나면 돌진이 끊긴다 (8m/s 로 다시 달려 넉백을 지우지 않게)
            // 길을 거슬러 밀려난다 (스폰 칸보다 뒤로는 밀리지 않음)
            e.KnockFromDist = e.Dist;
            float floor = Map.HasPortal && e.Dist >= Map.PortalExitDist ? Map.PortalExitDist : Mathf.Min(e.Dist, 0f);
            e.KnockToDist = Mathf.Max(floor, e.Dist - dist);
            e.KnockTime = 0f;
            e.KnockDur = 0.25f;
            Emit(FxKind.Knockback, e.Pos, dist, e.Id);
            return e.KnockFromDist > e.KnockToDist;
        }

        // ------------------------------------------------------------------ damage

        /// <summary>
        /// 피해 공식 (전투 기획서 p.19) — 공격력 × 배율 × 치명타 × (보스 추가) − 방어력, 최소 1.
        /// 화상 · 가시처럼 ignoreDef 면 방어를 무시한다.
        /// </summary>
        public float DealDamage(Enemy e, float raw, Attacker a, bool canCrit, bool ignoreDef, string tag = null, bool critSkills = false)
        {
            if (e == null || e.Dead) return 0f;
            bool crit = canCrit && Rng.Value < a.CritChance;
            float dmg = raw;
            if (a.IsHero && Hero.Ability?.AbilityType == "FrostShatter" &&
                e.Buffs.Exists(buff => buff.Kind == BuffKind.Freeze))
                dmg *= 1f + Hero.AbilityLevel.Value / 10000f;
            if (crit) dmg *= a.CritDamage;
            if (a.Minion != null && e.IsBoss) dmg *= 1f + a.BossBonus;
            dmg = ignoreDef ? Mathf.Max(_minDamage, dmg) : Mathf.Max(_minDamage, dmg - e.Defence);
            dmg = Mathf.Round(dmg);
            e.Hp -= dmg;
            e.HitFlash = 0.1f;
            Events.Add(new BattleEvent { Kind = FxKind.Damage, Pos = e.Pos + new Vector2(0f, 1f), Value = dmg, Crit = crit, EntityId = e.Id, Key = tag,
                                         Source = BattleEvent.SourceOf(a), SrcPos = a.Pos });
            if (e.Hp <= 0f) Kill(e, a);
            // 처치 치명타도 주변 늑대에게 전이된다. 쓰러진 원래 대상에 대한 추가 효과는 OnCritHit에서 거른다.
            if (crit && (!ignoreDef || critSkills) && (!e.Dead || a.IsHero)) OnCritHit(a, e);
            return dmg;
        }

        void Kill(Enemy e, Attacker a = default)
        {
            if (e.Dead) return;
            e.Dead = true;
            e.Hp = 0f;
            LeaveQueue(e);
            if (!e.Counted)
            {
                e.Counted = true; KilledEnemies++; Run.Kills++;
                foreach (var skill in PlayerSkills)
                    if (skill.Trigger == "KillCount" && skill.S.TriggerValue > 0 && Run.Kills % skill.S.TriggerValue == 0)
                        Fire(skill, e);
                // 지휘관 경험치 (v0.8) — 일반 · 정예 · 보스 (GameRule AccountExpPer*Kill)
                Run.KillExp += e.IsBoss ? DB.RuleInt("AccountExpPerBossKill", 30)
                    : e.Def.UnitType == "Elite" ? DB.RuleInt("AccountExpPerEliteKill", 3) : DB.RuleInt("AccountExpPerKill", 1);
            }
            if (a.Minion != null)
                foreach (var skill in a.Minion.Skills)
                    if (skill.Trigger == "OwnerKill") Fire(skill, e);
            if (a.IsHero && Hero.Ability?.AbilityType == "SoulCall") RaiseMeeLam(e.Pos);
            if (e == Boss) BossKilled = true;
            Emit(FxKind.Death, e.Pos, 0, e.Id, e.Def.Key);
            // 이 처치로 웨이브가 끝나면 (CheckEnd 와 같은 조건) 마지막 처치 연출용 이벤트
            if (!Ended && IsWaveEndingKill(e))
                Events.Add(new BattleEvent { Kind = FxKind.FinalKill, Pos = e.Pos, EntityId = e.Id, Key = e.Def.Key, Source = BattleEvent.SourceOf(a), SrcPos = a.Pos });
        }

        bool IsWaveEndingKill(Enemy e)
        {
            if (Rule.VictoryCondition == "BossDead") return e == Boss;
            if (_scheduleIdx < _schedule.Count) return false;
            foreach (var o in Enemies) if (o != e && !o.Dead) return false;
            return true;
        }

        // ------------------------------------------------------------------ buffs

        public Buff MakeBuff(BuffEffectRow def, float time, float srcAtk, string srcKey)
        {
            var b = new Buff
            {
                Def = def,
                Kind = Buff.ParseKind(def.BuffEffectType),
                IsRate = def.StatModifierType == "Rate",
                Value = def.Value,
                Remaining = time > 0f ? time : float.PositiveInfinity,
                SourceAttack = srcAtk,
                SourceKey = srcKey,
            };
            if (StatKindUtil.TryParse(def.BuffStatType, out var k)) b.Stat = k;
            else if (b.Kind == BuffKind.Slow) b.Stat = StatKind.MoveSpeed;
            return b;
        }

        public void AddEnemyBuff(Enemy e, BuffEffectRow def, float time, float srcAtk, string srcKey)
        {
            if (e == null || e.Dead) return;
            var nb = MakeBuff(def, time, srcAtk, srcKey);
            if (nb.IsCc && e.IsBoss)
            {
                if (e.BossCcImmune > 0f) return;
                int stage = Mathf.Min(e.BossCcStage, _ccDiminish.Length - 1);
                if (e.BossCcStage >= _ccDiminish.Length) return;
                nb.Remaining *= _ccDiminish[stage];
                e.BossCcStage++;
                e.BossCcReset = 0f;
            }
            var ex = e.Buffs.Find(x => x.Def.Key == def.Key);
            if (ex != null)
            {
                if (def.BuffStackCount > 1) ex.Stacks = Mathf.Min(def.BuffStackCount, ex.Stacks + 1);
                ex.Remaining = Mathf.Max(ex.Remaining, nb.Remaining);
                ex.SourceAttack = Mathf.Max(ex.SourceAttack, srcAtk);
            }
            else e.Buffs.Add(nb);
            if (ex == null && nb.Kind == BuffKind.StatUp)
                Emit(FxKind.EnemyBoost, e.Pos, nb.Remaining, e.Id, srcKey);
            if (nb.IsCc)
            {
                LeaveQueueIfFront(e);
                Emit(FxKind.Cc, e.Pos, nb.Remaining, e.Id, def.BuffEffectType);
            }
        }

        void LeaveQueueIfFront(Enemy e) { /* 정지된 늑대도 대열 자리는 유지한다 */ }

        void UpdateBuffs(float dt)
        {
            TickList(PlayerBuffs, dt, null);
            foreach (var m in Minions)
            {
                TickList(m.Buffs, dt, null);
                m.CheerRemaining = Mathf.Max(0f, m.CheerRemaining - dt);
            }
            foreach (var e in Enemies)
            {
                if (e.Dead) continue;
                TickList(e.Buffs, dt, e);
                if (!e.IsBoss) continue;
                bool cc = e.Stopped;
                if (e.BossCcImmune > 0f)
                {
                    e.BossCcImmune -= dt;
                    if (e.BossCcImmune <= 0f) { e.BossCcImmune = 0f; e.BossCcStage = 0; }
                }
                else if (!cc && e.BossCcStage > 0)
                {
                    if (e.BossCcStage >= _ccDiminish.Length) { e.BossCcImmune = _ccImmuneTime; e.BossCcReset = 0f; }
                    else
                    {
                        e.BossCcReset += dt;
                        if (e.BossCcReset >= _ccResetTime) { e.BossCcStage = 0; e.BossCcReset = 0f; }
                    }
                }
            }
        }

        void TickList(List<Buff> list, float dt, Enemy owner)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var b = list[i];
                if (b.Kind == BuffKind.Burn && owner != null && b.Def.TickTime > 0f)
                {
                    b.TickTimer += dt;
                    while (b.TickTimer >= b.Def.TickTime && !owner.Dead)
                    {
                        b.TickTimer -= b.Def.TickTime;
                        DealDamage(owner, b.SourceAttack * b.Value / 10000f * b.Stacks, default, false, true, "burn");
                    }
                }
                if (!float.IsPositiveInfinity(b.Remaining))
                {
                    b.Remaining -= dt;
                    if (b.Remaining <= 0f) list.RemoveAt(i);
                }
            }
        }

        internal bool TryRepositionMinions(int from, int to)
        {
            var source = Minions.Find(m => m.Slot == from);
            var target = Minions.Find(m => m.Slot == to);
            if (source == null || source.Data != Run.Board.Slots[from] || target?.Data != Run.Board.Slots[to])
                return false;

            MoveMinion(source, to);
            if (target != null) MoveMinion(target, from);
            // 보스의 칸 봉쇄는 양을 따라간다 (옮겨서 피하거나, 옮겨 온 양이 대신 막히지 않게)
            (SlotBlock[from], SlotBlock[to]) = (SlotBlock[to], SlotBlock[from]);
            return true;
        }

        void MoveMinion(MinionUnit minion, int slot)
        {
            minion.Slot = slot;
            minion.Pos = Map.Slots[slot];
            minion.BasicMotion.CancelAim();
        }

        public bool IsSlotBlocked(int slot) => slot >= 0 && slot < SlotBlock.Length && SlotBlock[slot] > 0f;

        void Emit(FxKind k, Vector2 pos, float value, int id = 0, string key = null, float radius = 0f) =>
            Events.Add(new BattleEvent { Kind = k, Pos = pos, Value = value, EntityId = id, Key = key, Radius = radius });
    }
}
