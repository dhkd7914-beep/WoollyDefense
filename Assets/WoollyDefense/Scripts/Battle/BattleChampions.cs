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

    public partial class BattleWorld
    {
        public readonly List<SoulSummon> SoulSummons = new List<SoulSummon>();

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
                unit.AttackAnim = Mathf.Max(0f, unit.AttackAnim - dt);
                unit.SkillAnim = Mathf.Max(0f, unit.SkillAnim - dt);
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
                if (nearest == null) continue;
                spirit.FacingLeft = nearest.Pos.x < unit.Pos.x;
                if (best > 0.85f * 0.85f)
                {
                    unit.Pos = Vector2.MoveTowards(unit.Pos, nearest.Pos, 2.8f * dt);
                    continue;
                }
                if (unit.AtkTimer > 0f) continue;
                FireBasic(MinionAttacker(unit), nearest, unit.Data.Def.ProjectileKey, 0);
                unit.AtkTimer = 1f / Mathf.Max(0.05f, MinionAttackSpeedNow(unit));
                unit.AttackAnim = 0.2f;
            }
        }
    }
}
