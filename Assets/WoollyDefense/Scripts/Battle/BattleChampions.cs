using System.Collections.Generic;
using UnityEngine;
using WoollyDefense.Data;

namespace WoollyDefense.Battle
{
    public sealed class SoulSummon
    {
        public MinionUnit Unit;
        public float Remaining;
        public float Born;
        public bool FacingLeft;
    }

    public sealed class SporeZone
    {
        public Vector2 Center;
        public float Radius;
        internal Attacker Source;
        internal double Age, NextTick;
    }

    public partial class BattleWorld
    {
        public readonly List<SoulSummon> SoulSummons = new List<SoulSummon>();

        public readonly List<SporeZone> SporeZones = new List<SporeZone>();
        readonly float _sporeSeconds = DB.RuleFloat("SporeZoneSeconds", 3f);
        readonly float _sporeInterval = Mathf.Max(FixedDt, DB.RuleFloat("SporeTickSeconds", 0.5f));
        readonly float _sporeDamage = DB.RuleInt("SporeDamageRate", 3000) / 10000f;

        static readonly Vector2 CheerLanding = new Vector2(0f, 0.45f);

        bool ThrowCheerMushrooms()
        {
            if (Minions.Count == 0) return false;
            var def = DB.Projectiles["PJ_CheerMushroom"];
            foreach (var ally in Minions)
            {
                var shot = NewProjectile(def, HeroAttacker(), null, null);
                shot.AllyTarget = ally;
                shot.TargetPos = ally.Pos + CheerLanding;
            }
            return true;
        }

        void LandMushroom(Projectile shot)
        {
            if (shot.AllyTarget != null)
            {
                shot.AllyTarget.CheerRemaining = DB.RuleFloat("CheerMushroomSeconds", 4f);
                Emit(FxKind.Ability, shot.TargetPos, 0f, 0, "CheerLanded");
                return;
            }
            var zone = new SporeZone { Center = shot.TargetPos, Radius = shot.Area, Source = shot.Src,
                NextTick = _sporeInterval };
            SporeZones.Add(zone);
            Emit(FxKind.SporeLand,zone.Center,0f,0,"PJ_PoisonMushroom",zone.Radius);
            var hit = PulseSpores(zone, true);
            if (hit != null) OnBasicImpact(shot, hit);
        }

        /// <summary>포자 피해 — 방어는 무시하고 치명타는 난다. 치명타 기술(반지 등)은 버섯이 떨어질 때(landing)의 타격에서만 발동한다.</summary>
        Enemy PulseSpores(SporeZone zone, bool landing = false)
        {
            Enemy first = null;
            foreach (var enemy in EnemiesInRadius(zone.Center, zone.Radius))
            {
                if (first == null) first = enemy;
                DealDamage(enemy, zone.Source.Atk * _sporeDamage, zone.Source, true, true, "spore", landing);
            }
            return first;
        }

        void UpdateSporeZones(float dt)
        {
            for (int i = SporeZones.Count - 1; i >= 0; i--)
            {
                var zone = SporeZones[i];
                zone.Age += dt;
                while (zone.NextTick <= zone.Age && zone.NextTick < _sporeSeconds)
                {
                    PulseSpores(zone);
                    zone.NextTick += _sporeInterval;
                }
                if (zone.Age >= _sporeSeconds) SporeZones.RemoveAt(i);
            }
        }

        void RaiseMeeLam(Vector2 pos)
        {
            if (Hero.AbilityLevel == null || Hero.Ability.MaxCount < 1) return;
            if (SoulSummons.Count >= Hero.Ability.MaxCount) SoulSummons.RemoveAt(0);
            var data = Run.Board.Create(Hero.Ability.TargetUnitKey, 1);
            // Temporary allies have no board slot and do not participate in merges or saves.
            var unit = new MinionUnit { Data = data, Slot = -2, Pos = pos, AtkTimer = 0.25f };
            foreach (var key in data.Def.PassiveSkillList)
                unit.Skills.Add(NewInst(DB.Skills[key], minion: unit));
            SoulSummons.Add(new SoulSummon { Unit = unit, Remaining = Hero.AbilityLevel.Value, Born = Time });
            Hero.AbilityAnim = 0.45f;
            Emit(FxKind.Ability, pos, 0f, 0, "SoulCall");
        }

        void UpdateSoulSummons(float dt)
        {
            for (int i = SoulSummons.Count - 1; i >= 0; i--)
            {
                var spirit = SoulSummons[i];
                spirit.Remaining -= dt;
                if (spirit.Remaining <= 0f) { SoulSummons.RemoveAt(i); continue; }
                var unit = spirit.Unit;
                unit.BasicMotion.Tick(dt);
                unit.SkillAnim = Mathf.Max(0f, unit.SkillAnim - dt);
                // 영혼도 보드 미니언과 같이 기술 쿨타임을 돌린다 (칸이 없으니 칸 막힘은 받지 않음)
                TickMinionSkills(unit, dt, false);
                unit.AtkTimer -= dt;
                Enemy nearest = null;
                float best = float.MaxValue;
                foreach (var enemy in Enemies)
                {
                    float distance = (enemy.Pos - unit.Pos).sqrMagnitude;
                    if (!Targetable(enemy) || distance >= best) continue;
                    best = distance;
                    nearest = enemy;
                }
                if (nearest == null) { unit.BasicMotion.CancelAim(); continue; }
                spirit.FacingLeft = nearest.Pos.x < unit.Pos.x;
                if (best > 0.85f * 0.85f)
                {
                    unit.BasicMotion.CancelAim();
                    unit.Pos = Vector2.MoveTowards(unit.Pos, nearest.Pos, 2.8f * dt);
                    continue;
                }
                if (unit.AtkTimer > BasicAttackMotion.MaxWindup) continue;
                float interval = 1f / Mathf.Max(0.05f, MinionAttackSpeedNow(unit));
                if (!unit.AimBasicAttack(nearest.Pos, interval, dt)) continue;
                FireBasic(MinionAttacker(unit), nearest, unit.Data.Def.ProjectileKey, 0);
                unit.AtkTimer = interval;
                unit.BasicMotion.Strike(interval);
            }
        }
    }
}
