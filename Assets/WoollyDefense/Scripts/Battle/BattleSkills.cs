using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;

namespace WoollyDefense.Battle
{
    /// <summary>
    /// 스킬 구조 (전투 기획서 p.24~28): PassiveSkill(발동 조건 · 대상 · 투사체) → SkillEffect → BuffEffect.
    /// 상시(Always) 스탯 효과는 RunState.Recompute 에서 시트로 합산하고, 여기서는 발동형 스킬과 투사체를 처리한다.
    /// </summary>
    public partial class BattleWorld
    {
        static readonly HashSet<string> PerMinionTriggers = new HashSet<string> { "Periodic", "OnAttack", "OnHit", "OnCrit", "AttackCount" };
        static readonly HashSet<string> EnemyTargets = new HashSet<string> { "FrontEnemy", "RandomEnemy", "AllEnemy", "NearEnemy", "HitTarget" };
        int _critDepth;
        sealed class BossCast
        {
            public float Warning;
            public Enemy Caster;
            public System.Action Apply;
        }
        readonly List<BossCast> _bossCasts = new List<BossCast>();

        void QueueBossCast(Enemy caster, Vector2 target, int slot, System.Action apply)
        {
            const float warning = 1.4f;
            Emit(FxKind.CastWarning, caster.Pos, warning, caster.Id, slot >= 0 ? "봉쇄 준비" : "포효 준비");
            Emit(FxKind.CastWarning, target, warning, slot, slot >= 0 ? "봉쇄 예고" : "아군 전체 경계");
            _bossCasts.Add(new BossCast { Caster = caster, Warning = warning, Apply = apply });
        }

        void TickBossCasts(float dt)
        {
            for (int i = _bossCasts.Count - 1; i >= 0; i--)
            {
                var cast = _bossCasts[i];
                cast.Warning -= dt;
                if (!cast.Caster.Dead && cast.Warning > 0f) continue;
                _bossCasts.RemoveAt(i);
                if (!cast.Caster.Dead) cast.Apply();
            }
        }

        void BuildSkills()
        {
            var seen = new HashSet<string>();
            foreach (var key in Run.AllSkills)
            {
                if (!seen.Add(key) || !DB.Skills.TryGetValue(key, out var s)) continue;
                if (s.TriggerType == "Always") { AlwaysNonStat(s); continue; }
                bool typeOwned = s.OwnerType == "Run" && s.Owner != "Hero";
                if (typeOwned && PerMinionTriggers.Contains(s.TriggerType))
                {
                    foreach (var m in Minions)
                        if (m.Tag == s.Owner) m.Skills.Add(NewInst(s, minion: m));
                }
                else
                {
                    var si = NewInst(s);
                    si.HeroOwned = !typeOwned;
                    si.OwnerTag = typeOwned ? s.Owner : null;
                    PlayerSkills.Add(si);
                }
            }
        }

        /// <summary>상시 스킬 중 스탯이 아닌 버프 (가시 울타리의 반사).</summary>
        void AlwaysNonStat(PassiveSkillRow s)
        {
            foreach (var k in s.EffectKeys)
            {
                if (!DB.SkillEffects.TryGetValue(k, out var fx) || fx.SkillEffectType != "ApplyBuff") continue;
                if (DB.Buffs.TryGetValue(fx.BuffKey, out var b) && b.BuffEffectType == "Thorns")
                    ThornsRate = Mathf.Max(ThornsRate, b.Value / 10000f);
            }
        }

        SkillInst NewInst(PassiveSkillRow s, MinionUnit minion = null, Enemy enemy = null)
        {
            var si = new SkillInst
            {
                S = s, Trigger = s.TriggerType, TargetType = s.TargetType, Minion = minion, Enemy = enemy,
                OwnerTag = minion?.Tag,
                Power = minion != null ? Run.Loadout.SkillPower(minion.Tag) : 1f,
            };
            if (minion != null && s.OwnerType == "Minion" && LamPower.BoostsControl(minion.Data.Def)) si.Control = si.Power;
            si.Fx = s.EffectKeys.Where(DB.SkillEffects.ContainsKey).Select(k => DB.SkillEffects[k]).ToArray();
            if (!string.IsNullOrEmpty(s.ProjectileKey)) DB.Projectiles.TryGetValue(s.ProjectileKey, out si.Pj);
            // 시작 쿨타임은 발동 조건과 상관없이 적용 (예: 활램 넉백 PS_BowLam1 은 웨이브 시작 5초 뒤부터)
            si.Timer = Mathf.Max(0f, s.StartCooltime);
            return si;
        }

        bool TagPresent(SkillInst si)
        {
            if (si.OwnerTag == null || si.Minion != null) return true;
            foreach (var m in Minions) if (m.Tag == si.OwnerTag) return true;
            return false;
        }

        SkillEffectRow _minionCritEcho;
        string _minionCritEchoKey;

        void TryRepairPulse()
        {
            var fx = Run.RepairPulse;
            if (fx == null || !Run.PendingRepairPulse) return;
            var center = FrontBarricadeCenter();
            float radius = fx.Radius / 10000f;
            if (!HasFrontTarget(center, radius, false)) return;
            Run.PendingRepairPulse = false;
            var owner = HeroAttacker();
            Emit(FxKind.Shockwave, center, 0f, 0, "PJ_Shockwave", radius);
            Events.Add(new BattleEvent { Kind = FxKind.SkillProc, Pos = center, Key = Run.RepairPulseKey,
                Source = BattleEvent.SourceOf(owner), SrcPos = owner.Pos });
            foreach (var enemy in EnemiesInRadius(center, radius))
                DealDamage(enemy, RefValue(fx, owner), owner, false, false, Run.RepairPulseKey);
        }

        void UpdatePlayerSkills(float dt)
        {
            if (Run.PendingRepairPulse) TryRepairPulse();
            float hpRatio = Run.HeroHp / Mathf.Max(1f, Run.HeroMaxHp);
            foreach (var si in PlayerSkills)
            {
                switch (si.Trigger)
                {
                    case "Periodic":
                        si.Timer -= dt;
                        if (si.Timer > 0f) break;
                        if ((EnemyTargets.Contains(si.TargetType) && !AnyTargetable()) || !TagPresent(si)) { si.Timer = 0f; break; }
                        // 서리 고리와 뿔 방패는 효과를 받을 적이 없으면 대기한다.
                        if (si.TargetType == "NearEnemy" && si.S.OwnerType == "Equip" &&
                            !HasFrontTarget(FrontBarricadeCenter(), MaxRadius(si), si.Fx.Any(f => f.SkillEffectType == "Knockback")))
                        {
                            si.Timer = 0f;
                            break;
                        }
                        Fire(si, null);
                        si.Timer = si.S.Cooltime;
                        break;
                    case "HpBelow":
                    {
                        bool cond = Run.HeroHp > 0f && hpRatio <= si.S.TriggerValue / 10000f && TagPresent(si);
                        if (si.S.Cooltime > 0f)
                        {
                            si.Timer -= dt;
                            if (cond && si.Timer <= 0f) { Fire(si, null); si.Timer = si.S.Cooltime; }
                        }
                        else if (cond != si.CondActive)
                        {
                            si.CondActive = cond;
                            if (cond) Fire(si, null);
                            else PlayerBuffs.RemoveAll(b => b.SourceKey == si.S.Key);
                        }
                        break;
                    }
                }
            }
        }

        public void FireTrigger(string trigger, Enemy hit)
        {
            foreach (var si in PlayerSkills.ToList())
                if (si.Trigger == trigger && TagPresent(si)) Fire(si, hit);
        }

        /// <summary>웨이브 종료 트리거 (손재주 · 양털 재생 등). 런 컨트롤러가 종료 판정 뒤 부른다.</summary>
        public void FireWaveEnd()
        {
            FireTrigger("WaveEnd", null);
            SyncToRun();
        }

        void FireMinionEvent(string trigger, Enemy hit)
        {
            foreach (var minion in Minions)
                if (SlotBlock[minion.Slot] <= 0f)
                    foreach (var skill in minion.Skills)
                        if (skill.Trigger == trigger) Fire(skill, hit);
        }

        void OnBasicImpact(Projectile p, Enemy target)
        {
            if (p.NoTriggers || target == null) return;
            if (p.Src.IsHero)
            {
                foreach (var si in PlayerSkills.ToList())
                    if (si.HeroOwned && (si.Trigger == "OnAttack" || si.Trigger == "OnHit")) Fire(si, target);
            }
            else if (p.Src.Minion != null)
            {
                foreach (var si in p.Src.Minion.Skills.ToList())
                    if ((si.Trigger == "OnAttack" || si.Trigger == "OnHit") && si.Timer <= 0f)
                    {
                        Fire(si, target);
                        si.Timer = si.S.Cooltime;
                    }
            }
        }

        void OnCritHit(Attacker a, Enemy target)
        {
            if (_critDepth > 0) return;
            _critDepth++;
            if (a.IsHero)
            {
                foreach (var si in PlayerSkills.ToList())
                    if (si.HeroOwned && si.Trigger == "OnCrit" && (!target.Dead || si.TargetType == "BounceEnemy"))
                        Fire(si, target);
            }
            else if (a.Minion != null)
            {
                foreach (var si in a.Minion.Skills.ToList())
                    if (si.Trigger == "OnCrit") Fire(si, target);
                if (_minionCritEcho != null && !target.Dead)
                {
                    Emit(FxKind.Hit, target.Pos, 0f, target.Id, "PJ_MagicOrb");
                    DealDamage(target, RefValue(_minionCritEcho, a), a, false, false, _minionCritEchoKey);
                }
            }
            _critDepth--;
        }

        Attacker AttackerFor(SkillInst si)
        {
            if (si.Enemy != null) return new Attacker { EnemyOwner = si.Enemy, Atk = EnemyAttackNow(si.Enemy), Pos = si.Enemy.Pos };
            if (si.Minion != null) return MinionAttacker(si.Minion);
            return HeroAttacker();
        }

        Vector2 FrontBarricadeCenter()
        {
            // 가장 바깥(스폰 쪽) 살아 있는 바리케이드 바로 앞
            BarricadeUnit outer = null;
            foreach (var b in Barricades) if (b.Alive && (outer == null || b.Dist < outer.Dist)) outer = b;
            return outer != null ? Map.Eval(outer.Dist - 0.3f) : Hero.Pos + new Vector2(0f, 0.8f);
        }

        bool HasFrontTarget(Vector2 center, float radius, bool knock)
        {
            foreach (var enemy in Enemies)
                if (Targetable(enemy) && !(knock && enemy.IsBoss && _knockBossImmune)
                    && (enemy.Pos - center).sqrMagnitude <= radius * radius) return true;
            return false;
        }

        float MaxRadius(SkillInst si)
        {
            float r = 0f;
            foreach (var fx in si.Fx) r = Mathf.Max(r, fx.Radius / 10000f);
            return r;
        }

        /// <summary>스킬 발동 — 확률 · 웨이브당 횟수 확인 후 대상 타입별로 투사체 / 효과를 낸다.</summary>
        public void Fire(SkillInst si, Enemy hit)
        {
            if (si.S.TriggerChance < 10000 && !Rng.Chance(si.S.TriggerChance)) return;
            if (si.S.MaxActivateCount > 0 && si.Activations >= si.S.MaxActivateCount) return;
            si.Activations++;
            var a = AttackerFor(si);
            int n = Mathf.Max(1, si.S.TargetCount);
            Vector2 aim = a.Pos;
            switch (si.TargetType)
            {
                case "FrontEnemy":
                {
                    var list = FrontEnemies(n, a.Pos, SkillRange(si));
                    if (list.Count == 0) return;
                    aim = list[0].Pos;
                    for (int i = 0; i < n; i++) LaunchSkill(si, a, list[i % list.Count], i);
                    break;
                }
                case "RandomEnemy":
                {
                    var cand = Enemies.Where(Targetable).ToList();
                    Rng.Shuffle(cand);
                    if (cand.Count == 0) return;
                    aim = cand[0].Pos;
                    for (int i = 0; i < Mathf.Min(n, cand.Count); i++) LaunchSkill(si, a, cand[i], i);
                    break;
                }
                case "SecondEnemy":
                case "BounceEnemy":
                {
                    if (hit == null) return;
                    bool bounce = si.TargetType == "BounceEnemy";
                    var origin = bounce ? hit.Pos : a.Pos;
                    if (bounce && n > 1)
                    {
                        // 전이 대상마다 한 번씩만 적중한다. 추가 피해는 치명타를 다시 발생시키지 않는다.
                        var others = Enemies.Where(e => e != hit && Targetable(e) && (e.Pos - origin).sqrMagnitude <= 9f)
                            .OrderBy(e => (e.Pos - origin).sqrMagnitude).Take(n);
                        a.Pos = origin;
                        int index = 0;
                        foreach (var next in others)
                        {
                            if (index == 0) aim = next.Pos;
                            LaunchSkill(si, a, next, index++);
                        }
                        if (index == 0) return;
                        break;
                    }
                    float range = bounce ? 3f : MinionRange(si.Minion);
                    Enemy other = null;
                    float nearest = range * range;
                    foreach (var candidate in Enemies)
                    {
                        float distance = (candidate.Pos - origin).sqrMagnitude;
                        if (candidate != hit && Targetable(candidate) && distance <= nearest)
                        {
                            other = candidate;
                            nearest = distance;
                        }
                    }
                    if (other == null) return;
                    aim = other.Pos;
                    a.Pos = origin;
                    LaunchSkill(si, a, other, 0);
                    break;
                }
                case "HitTarget":
                {
                    if (hit == null) return;
                    aim = hit.Pos;
                    LaunchSkill(si, a, hit, 0);
                    if (si.Pj != null && si.Pj.ProjectileMoveType == "Fixed" && n > 1)
                    {
                        // 연쇄 폭발 — 첫 폭발은 맞은 늑대, 나머지는 가까운 늑대로 퍼짐
                        var near = Enemies.Where(e => Targetable(e) && e != hit && (e.Pos - hit.Pos).sqrMagnitude < 9f)
                                          .OrderBy(e => (e.Pos - hit.Pos).sqrMagnitude).Take(n - 1).ToList();
                        for (int k = 0; k < near.Count; k++) LaunchSkill(si, a, near[k], k + 1);
                    }
                    break;
                }
                case "NearEnemy":
                {
                    var c = hit != null ? hit.Pos : FrontBarricadeCenter();
                    aim = c;
                    Emit(FxKind.Shockwave, c, 0f, 0, si.Pj != null ? si.Pj.Key : "PJ_Shockwave", MaxRadius(si));
                    ApplyEffects(si, a, c, null);
                    break;
                }
                case "AllEnemy":
                    ApplyEffects(si, a, Hero.Pos, null);
                    break;
                default: // Self · Hero · Barricade · AllMinion · OwnerMinion · MergedMinion · NearSlot
                    ApplyEffects(si, a, si.Enemy != null ? si.Enemy.Pos : Hero.Pos, si.Enemy);
                    break;
            }
            if (si.Minion != null)
            {
                if (si.Minion.SkillAnim <= 0f)
                    Events.Add(new BattleEvent { Kind = FxKind.MinionSkill, Pos = si.Minion.Pos, SrcPos = aim, EntityId = si.Minion.Slot, Key = si.Minion.Tag });
                si.Minion.SkillAnim = 0.45f;
            }
            else if (si.HeroOwned) Hero.AbilityAnim = 0.45f;
            // 플레이어 기술이 실제로 발동 — 뷰가 이름 · 주인을 띄운다 (효과 · 피해는 위에서 이미 처리됨)
            if (si.Enemy == null && (si.Minion != null || si.HeroOwned || !string.IsNullOrEmpty(si.OwnerTag)))
                Events.Add(new BattleEvent { Kind = FxKind.SkillProc, Pos = aim, Key = si.S.Key, Source = BattleEvent.SourceOf(a), SrcPos = a.Pos });
        }

        void LaunchSkill(SkillInst si, Attacker a, Enemy target, int index)
        {
            if (si.Pj == null) { ApplyEffects(si, a, target.Pos, target); return; }
            if (si.Pj.Key == "PJ_PrismBeam")
            {
                Vector2 dir = (target.Pos - a.Pos).normalized;
                float length = si.Pj.MaxDistance / 10000f;
                foreach (var enemy in Enemies)
                {
                    Vector2 offset = enemy.Pos - a.Pos;
                    float along = Vector2.Dot(offset, dir);
                    if (Targetable(enemy) && along >= 0f && along <= length &&
                        (offset - along * dir).sqrMagnitude <= 0.25f)
                        ApplyEffects(si, a, enemy.Pos, enemy);
                }
                Events.Add(new BattleEvent { Kind = FxKind.Hit, Key = si.Pj.Key, SrcPos = a.Pos,
                    Pos = a.Pos + dir * length, Source = BattleEvent.SourceOf(a) });
                return;
            }
            var p = NewProjectile(si.Pj, a, target, si);
            // 관통은 발사할 때 적용한다. 명중마다 효과를 다시 걸면 관통 횟수가 초기화된다.
            foreach (var fx in si.Fx)
                if (fx.SkillEffectType == "Pierce" && fx.Value > 1)
                {
                    p.Move = "Direction";
                    p.Pierce = true;
                    p.PierceLeft = fx.Value;
                }
            if (p.Move == "Fixed")
            {
                p.Pos = target.Pos;
                p.Delay = 0.1f + 0.07f * index;
            }
            else if (index > 0)
            {
                // 여러 발 — 살짝 퍼뜨려 쏨
                p.Pos += new Vector2((index % 2 == 0 ? 1 : -1) * 0.25f * ((index + 1) / 2), 0f);
                p.Origin = p.Pos;
            }
        }

        float RefValue(SkillEffectRow fx, Attacker a)
        {
            float v = fx.Value / 10000f;
            switch (fx.ValueRefType)
            {
                case "OwnerAttack": return a.Atk * v;
                case "HeroMaxHp": return Run.HeroMaxHp * v;
                case "BarricadeMaxHp": return Barricades[0].Max * v;
                default: return fx.Value;
            }
        }

        public void ApplyEffects(SkillInst si, Attacker a, Vector2 center, Enemy target)
        {
            foreach (var fx in si.Fx)
            {
                float r = fx.Radius / 10000f;
                switch (fx.SkillEffectType)
                {
                    case "Damage":
                    case "AdditionalDamage":
                    {
                        if (r <= 0f && si.Pj != null && si.Pj.ProjectileHitType == "Area") r = si.Pj.Radius / 10000f;
                        float raw = RefValue(fx, a) * si.Power;
                        bool canCrit = fx.SkillEffectType == "Damage";
                        if (r > 0f)
                        {
                            int hits = 0;
                            foreach (var e in EnemiesInRadius(center, r)) if (DealDamage(e, raw, a, canCrit, false, si.S.Key) > 0f) hits++;
                            Emit(FxKind.Explosion, center, 0f, 0, si.Pj != null ? si.Pj.Key : "PJ_Explosion", r);
                            EmitMultiHit(center, hits, r, si.S.Key, a);
                        }
                        else if (target != null && !target.Dead) DealDamage(target, raw, a, canCrit, false, si.S.Key);
                        break;
                    }
                    case "GainAttack":
                        if (a.Minion != null) a.Minion.KillAttackBonus += fx.Value / 10000f * si.Control;
                        break;
                    case "TrueDamage":
                        DealDamage(target, fx.Value * si.Power, a, false, true, si.S.Key);
                        break;
                    case "Pull":
                        if (target == null || target.Dead || target.IsBoss || target.InQueue) break;
                        target.KnockFromDist = target.Dist;
                        target.KnockToDist = Mathf.Max(target.Dist, Mathf.Min(FrontDist(FindBlock(target)), target.Dist + fx.Value / 10000f));
                        target.KnockTime = 0f;
                        target.KnockDur = 0.25f;
                        Emit(FxKind.Pull,target.Pos,0f,target.Id,si.S.Key);
                        break;
                    case "Heal":
                    {
                        if (Run.HeroHp <= 0f) break;   // 이미 쓰러진 영웅은 전투 중 회복으로 되살아나지 않는다 (부활은 따로)
                        float amt = (fx.ValueRefType == "Flat" ? fx.Value : Run.HeroMaxHp * fx.Value / 10000f) * si.Power;
                        float before = Run.HeroHp;
                        Run.HealHero(amt);
                        float restored = Run.HeroHp - before;
                        if (restored > 0f)
                            Events.Add(new BattleEvent { Kind = FxKind.Heal, Pos = Hero.Pos + Vector2.up * 1.4f,
                                Value = restored, Key = "hero", Source = BattleEvent.SourceOf(a), SrcPos = a.Pos });
                        break;
                    }
                    case "FenceGuard":
                        Run.FenceGuards = Mathf.Max(Run.FenceGuards, fx.Value);
                        break;
                    case "Repair":
                    {
                        float amt = (fx.ValueRefType == "Flat" ? fx.Value : Barricades[0].Max * fx.Value / 10000f) * si.Power;
                        RepairMain(amt * Run.RepairMul, si.HeroOwned && si.Trigger != "OnRepair", a);
                        break;
                    }
                    case "ApplyBuff":
                        ApplyBuffFx(si, fx, a, center, target, r);
                        break;
                    case "Summon":
                    {
                        if (!DB.Units.TryGetValue(fx.SummonUnitKey, out var def)) break;
                        // 소환한 늑대 바로 뒤(길을 거슬러)에 무리가 나타난다
                        var from = si.Enemy != null ? si.Enemy.Pos : Map.Spawn;
                        float baseDist = si.Enemy != null ? si.Enemy.Dist : 0f;
                        for (int i = 0; i < Mathf.Max(1, fx.SummonCount); i++)
                        {
                            SpawnEnemy(def, 1f, 1f, baseDist - Rng.Range(0.3f, 0.9f), si.Enemy?.AlternateRoute ?? false);
                            TotalEnemies++;
                        }
                        Emit(FxKind.Summon, from, fx.SummonCount);
                        break;
                    }
                    case "GrantRunCoin":
                        Run.GainCoin(fx.Value);
                        Emit(FxKind.Coin, Hero.Pos + new Vector2(0f, 1.6f), fx.Value);
                        break;
                    case "MinionCritEcho":
                        _minionCritEcho = fx;
                        _minionCritEchoKey = si.S.Key;
                        break;
                    case "Knockback":
                    {
                        float dist = fx.Value / 10000f * si.Control;
                        var hit = System.Array.Find(si.Fx, effect => effect.SkillEffectType == "KnockDamage");
                        void Push(Enemy enemy)
                        {
                            if (Knockback(enemy, dist) && hit != null)
                                DealDamage(enemy, RefValue(hit, a), a, false, false, si.S.Key);
                        }
                        if (r > 0f) foreach (var e in EnemiesInRadius(center, r)) Push(e);
                        else if (target != null) Push(target);
                        break;
                    }
                }
            }
        }

        void ApplyBuffFx(SkillInst si, SkillEffectRow fx, Attacker a, Vector2 center, Enemy target, float r)
        {
            if (!DB.Buffs.TryGetValue(fx.BuffKey, out var bd)) return;
            var kind = Buff.ParseKind(bd.BuffEffectType);
            switch (si.TargetType)
            {
                case "NearSlot":
                {
                    var from = si.Enemy != null ? si.Enemy.Pos : center;
                    MinionUnit best = null;
                    foreach (var m in Minions)
                        if (best == null || (m.Pos - from).sqrMagnitude < (best.Pos - from).sqrMagnitude) best = m;
                    if (best == null) return;
                    float duration = fx.BuffTime > 0f ? fx.BuffTime : 6f;
                    // 노린 양을 막는다 — 예고 중에 칸을 옮겨도 옮긴 칸에서 막힌다
                    void Apply()
                    {
                        SlotBlock[best.Slot] = Mathf.Max(SlotBlock[best.Slot], duration);
                        Emit(FxKind.SlotBlocked, best.Pos, SlotBlock[best.Slot], best.Slot);
                    }
                    if (si.Enemy != null) QueueBossCast(si.Enemy, best.Pos, best.Slot, Apply);
                    else Apply();
                    return;
                }
                case "Self" when si.Enemy != null:
                    AddEnemyBuff(si.Enemy, bd, fx.BuffTime, a.Atk, si.S.Key);
                    return;
                case "AllMinion":
                case "OwnerMinion":
                case "MergedMinion":
                case "Hero":
                case "Self":
                case "Barricade":
                    if (kind == BuffKind.Thorns) { ThornsRate = Mathf.Max(ThornsRate, bd.Value / 10000f); return; }
                    if (si.Enemy != null && si.TargetType == "AllMinion")
                        QueueBossCast(si.Enemy, Hero.Pos, -1, () =>
                        {
                            AddPlayerBuff(bd, fx.BuffTime, si.S.Key);
                            Emit(FxKind.Roar, si.Enemy.Pos, fx.BuffTime, si.Enemy.Id, bd.Key);
                        });
                    else AddPlayerBuff(bd, fx.BuffTime, si.S.Key);
                    return;
            }
            // 적 대상
            float time = Buff.IsCcKind(kind) ? fx.BuffTime * si.Control : fx.BuffTime;
            if (r > 0f)
            {
                foreach (var e in EnemiesInRadius(center, r)) AddEnemyBuff(e, bd, time, a.Atk, si.S.Key);
            }
            else if (target != null) AddEnemyBuff(target, bd, time, a.Atk, si.S.Key);
        }

        public void AddPlayerBuff(BuffEffectRow bd, float time, string srcKey)
        {
            var ex = PlayerBuffs.Find(b => b.Def.Key == bd.Key && b.SourceKey == srcKey);
            if (ex != null)
            {
                ex.Remaining = time > 0f ? Mathf.Max(ex.Remaining, time) : float.PositiveInfinity;
                return;
            }
            PlayerBuffs.Add(MakeBuff(bd, time, 0f, srcKey));
        }

        // ------------------------------------------------------------------ projectiles

        Projectile NewProjectile(ProjectileRow def, Attacker a, Enemy target, SkillInst si)
        {
            var p = new Projectile
            {
                Id = ++_nextId,
                Def = def,
                Move = def.ProjectileMoveType,
                Src = a,
                Skill = si,
                Target = target,
                Origin = a.Pos,
                Pos = a.Pos,
                Speed = Mathf.Max(1f, def.Speed / 10000f),
                MaxDist = def.MaxDistance > 0 ? def.MaxDistance / 10000f : 14f,
                Area = def.ProjectileHitType == "Area" ? def.Radius / 10000f : 0f,
                Pierce = def.ProjectileHitType == "Penetration",
                PierceLeft = def.ProjectileHitType == "Penetration" ? Mathf.Max(1, def.PenetrationCount) : 1,
            };
            if (target != null)
            {
                p.TargetPos = target.Pos;
                var d = target.Pos + new Vector2(0f, 0.35f) - p.Pos;
                p.Dir = d.sqrMagnitude > 0.0001f ? d.normalized : Vector2.up;
            }
            else p.Dir = Vector2.up;
            Projectiles.Add(p);
            return p;
        }

        Projectile FireBasic(Attacker a, Enemy t, string pjKey, int pen)
        {
            if (string.IsNullOrEmpty(pjKey) || !DB.Projectiles.TryGetValue(pjKey, out var def)) def = DB.Projectiles["PJ_Arrow"];
            var p = NewProjectile(def, a, t, null);
            if (pen > 0 && def.ProjectileHitType == "Single")
            {
                p.Pierce = true;
                p.PierceLeft = 1 + pen;
                if (p.Move == "Instant" || p.Move == "Fixed")
                {
                    // 날아가지 않는 근접 · 즉발 공격 (방패 강타 · 피의 단검) — 속도 0 투사체로 바꾸면 기어가며 사거리 밖 대열까지 맞히므로,
                    // 즉발 그대로 두고 주인 사거리 안 직선 위 늑대를 1 + 관통 수만큼 바로 맞힌다 (ImpactLine)
                    p.Move = "Instant";
                    p.LineRange = a.IsHero ? HeroRange : a.Minion != null ? MinionRange(a.Minion) : 4f;
                }
                else
                {
                    // 관통 공격 (런 기술) — 직선으로 날아가며 1 + 관통 수만큼 맞힘
                    p.Move = "Direction";
                    p.MaxDist = Mathf.Max(p.MaxDist, 12f);
                }
            }
            if (p.Move == "Fixed") { p.Pos = t.Pos; p.Delay = 0.05f; }
            if (!p.Pierce && p.Area <= 0f)
            {
                float exp = Mathf.Max(_minDamage, a.Atk - t.Defence);
                t.Pending += exp;
                p.Reserved = exp;
            }
            return p;
        }

        /// <summary>노린 늑대가 없어도 효과가 있는 기술 투사체인지 — 범위 피해 · 회복 · 수리.</summary>
        static bool LandsWithoutTarget(Projectile p)
        {
            if (p.Skill == null || p.Src.EnemyOwner != null || (p.Target != null && p.Target.Retreating)) return false;
            if (p.Area > 0f) return true;
            foreach (var fx in p.Skill.Fx)
                if (fx.Radius > 0 || fx.SkillEffectType == "Heal" || fx.SkillEffectType == "Repair") return true;
            return false;
        }

        void Release(Projectile p)
        {
            if (p.Reserved > 0f && p.Target != null)
            {
                p.Target.Pending = Mathf.Max(0f, p.Target.Pending - p.Reserved);
                p.Reserved = 0f;
            }
        }

        void UpdateProjectiles(float dt)
        {
            const float hitR2 = 0.45f * 0.45f;
            for (int i = Projectiles.Count - 1; i >= 0; i--)
            {
                if (i >= Projectiles.Count) continue;
                var p = Projectiles[i];
                if (!p.Done)
                {
                    p.Life += dt;
                    switch (p.Move)
                    {
                        case "Instant":
                            if (p.LineRange > 0f) ImpactLine(p);
                            else Impact(p, p.Target, p.Target != null ? p.Target.Pos : p.Pos);
                            p.Done = true;
                            break;
                        case "Fixed":
                            p.Delay -= dt;
                            if (p.Delay <= 0f)
                            {
                                if (p.Target != null && !p.Target.Dead) p.Pos = p.Target.Pos;
                                Impact(p, p.Target, p.Pos);
                                p.Done = true;
                            }
                            break;
                        case "GroundArc":
                        {
                            // 조준한 지점에 착지한다. 원래 적이 이동하거나 쓰러져도 투척은 계속된다.
                            if (p.AllyTarget != null) p.TargetPos = p.AllyTarget.Pos + CheerLanding;   // 옮긴 양을 따라간다
                            var offset = p.TargetPos - p.Pos;
                            p.Dir = offset.normalized;
                            float distance = Mathf.Min(offset.magnitude, p.Speed * dt);
                            p.Pos += p.Dir * distance;
                            p.Traveled += distance;
                            if (distance >= offset.magnitude)
                            {
                                LandMushroom(p);
                                p.Done = true;
                            }
                            break;
                        }
                        case "Homing":
                        case "Arc":
                        {
                            bool lost = p.Target == null || p.Target.Dead || p.Target.Retreating;
                            if (lost)
                            {
                                Release(p);
                                // 범위 · 회복 기술(운석 · 지원기 · 성창)은 노린 늑대가 먼저 쓰러져도 그 자리까지 날아가 터진다
                                if (!LandsWithoutTarget(p)) { p.Done = true; break; }
                            }
                            var aim = lost ? p.TargetPos : p.Target.Pos + new Vector2(0f, 0.35f);
                            p.TargetPos = aim;
                            float step = p.Speed * dt;
                            var d = aim - p.Pos;
                            if (d.magnitude <= step + 0.05f)
                            {
                                p.Pos = aim;
                                Impact(p, lost ? null : p.Target, aim);
                                p.Done = true;
                            }
                            else
                            {
                                p.Dir = d.normalized;
                                p.Pos += p.Dir * step;
                                p.Traveled += step;
                                if (p.Traveled > p.MaxDist * 1.6f) { Release(p); p.Done = true; }
                            }
                            break;
                        }
                        default: // Direction
                        {
                            float step = p.Speed * dt;
                            p.Pos += p.Dir * step;
                            p.Traveled += step;
                            for (int k = 0; k < Enemies.Count && !p.Done; k++)
                            {
                                var e = Enemies[k];
                                if (!Targetable(e) || p.HitIds.Contains(e.Id)) continue;
                                if ((e.Pos + new Vector2(0f, 0.35f) - p.Pos).sqrMagnitude > hitR2) continue;
                                p.HitIds.Add(e.Id);
                                Impact(p, e, e.Pos);
                                if (!p.Pierce || --p.PierceLeft <= 0) p.Done = true;
                            }
                            if (!p.Done && (p.Traveled >= p.MaxDist || !Map.Bounds.Contains(p.Pos))) p.Done = true;
                            if (p.Done)
                            {
                                Release(p);
                                if (p.Pierce) EmitMultiHit(p.Pos, p.HitIds.Count, 0f, p.Skill?.S.Key, p.Src);
                            }
                            break;
                        }
                    }
                }
                if (p.Done && i < Projectiles.Count && Projectiles[i] == p) Projectiles.RemoveAt(i);
            }
        }

        /// <summary>이번 웨이브에서 미니언 한 번의 공격이 가장 많이 맞힌 수와 그 미니언 이름 (웨이브 결과 기록 칩).</summary>
        public int BestMinionHitCount { get; private set; }
        public string BestMinionName { get; private set; }

        /// <summary>한 번의 공격이 2마리 이상에 피해를 줬으면 알린다 (플레이어 쪽만, 실제 맞은 수 그대로).</summary>
        void EmitMultiHit(Vector2 pos, int hits, float radius, string skillKey, Attacker a)
        {
            if (hits < 2 || a.EnemyOwner != null) return;
            if (a.Minion != null && hits > BestMinionHitCount)
            {
                BestMinionHitCount = hits;
                BestMinionName = a.Minion.Data.Name;
            }
            Events.Add(new BattleEvent { Kind = FxKind.MultiHit, Pos = pos, Value = hits, Radius = radius, Key = skillKey, Source = BattleEvent.SourceOf(a), SrcPos = a.Pos });
        }

        /// <summary>
        /// 관통 즉발 공격 (FireBasic 이 즉발 · 고정 기본 공격에 관통을 붙인 경우) — 노린 늑대를 먼저 맞히고,
        /// 주인 사거리 안에서 대상 쪽 직선(폭 0.45m) 위 늑대를 가까운 순서로 더 맞혀 모두 1 + 관통 수만큼.
        /// </summary>
        void ImpactLine(Projectile p)
        {
            const float halfWidth2 = 0.45f * 0.45f;
            var lift = new Vector2(0f, 0.35f);
            Vector2 center = p.Src.IsHero ? Hero.Pos : p.Src.Minion != null ? p.Src.Minion.Pos : p.Origin;
            float range2 = p.LineRange * p.LineRange;
            var line = new List<Enemy>();
            foreach (var e in Enemies)
            {
                if (e == p.Target || !Targetable(e) || (e.Pos - center).sqrMagnitude > range2) continue;
                Vector2 offset = e.Pos + lift - p.Origin;
                float along = Vector2.Dot(offset, p.Dir);
                if (along >= 0f && (offset - along * p.Dir).sqrMagnitude <= halfWidth2) line.Add(e);
            }
            // 가까운 순서 (같으면 Id 순 — 정렬 결과가 매번 같도록)
            line.Sort((x, y) =>
            {
                int c = Vector2.Dot(x.Pos - p.Origin, p.Dir).CompareTo(Vector2.Dot(y.Pos - p.Origin, p.Dir));
                return c != 0 ? c : x.Id.CompareTo(y.Id);
            });
            if (p.Target != null && Targetable(p.Target)) line.Insert(0, p.Target);
            if (line.Count == 0)
            {
                // 노린 늑대가 그새 죽었고 직선 위에 다른 늑대도 없음 — 휘두르는 연출만 (피해 · 적중 기술 없음)
                Impact(p, p.Target, p.Target != null ? p.Target.Pos : p.Pos);
                return;
            }
            Vector2 last = p.Pos;
            foreach (var e in line)
            {
                if (p.PierceLeft <= 0) break;
                if (e.Dead) continue; // 앞선 타격의 연쇄 기술로 이미 쓰러짐
                p.HitIds.Add(e.Id);
                Impact(p, e, e.Pos);
                p.PierceLeft--;
                last = e.Pos;
            }
            EmitMultiHit(last, p.HitIds.Count, 0f, null, p.Src);
        }

        void Impact(Projectile p, Enemy enemy, Vector2 pos)
        {
            Release(p);
            // 맞기 직전에 살아 있었는지 — 같은 프레임에 먼저 쓰러진 늑대를 친 단일 공격은 적중 · 공격 기술을 발동하지 않는다
            bool wasAlive = enemy != null && !enemy.Dead;
            Events.Add(new BattleEvent { Kind = FxKind.Hit, Pos = pos, Key = p.Def.Key, Radius = p.Area, Value = p.Scale, EntityId = enemy != null ? enemy.Id : 0,
                                         Source = BattleEvent.SourceOf(p.Src), SrcPos = p.Origin });
            if (p.Skill != null)
            {
                ApplyEffects(p.Skill, p.Src, pos, enemy);
                return;
            }
            float raw = p.Src.Atk * p.Mul;
            if (p.Area > 0f)
            {
                int hits = 0;
                foreach (var e in EnemiesInRadius(pos, p.Area)) if (DealDamage(e, raw, p.Src, true, false) > 0f) hits++;
                EmitMultiHit(pos, hits, p.Area, null, p.Src);
            }
            else if (wasAlive)
            {
                float before = enemy.Hp;
                DealDamage(enemy, raw, p.Src, true, false);
                if (p.Src.IsHero && p.Def.Key == "PJ_BloodDagger" && Run.HeroHp > 0f)
                {
                    float hp = Run.HeroHp;
                    Run.HealHero((before - enemy.Hp) * Hero.AbilityLevel.Value / 10000f);
                    if (Run.HeroHp > hp && Hero.AbilityAnim <= 0f) Hero.AbilityAnim = 0.45f;
                    if (Run.HeroHp > hp)
                        Events.Add(new BattleEvent { Kind = FxKind.Heal, Pos = Hero.Pos, SrcPos = enemy.Pos,
                            Source = 1, Key = "hero", Value = Run.HeroHp - hp });
                }
            }
            // 범위 공격은 주변 늑대를 맞혔을 수 있으니 그대로, 단일 공격은 산 늑대를 맞혔을 때만
            if (p.Area > 0f || wasAlive) OnBasicImpact(p, enemy);
        }
    }
}
