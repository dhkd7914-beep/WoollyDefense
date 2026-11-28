using System;

namespace WoollyDefense
{
    /// <summary>Common.xlsx StatType 키 + Talent 특수 키. 값은 모두 만분율(10000 = 100%) 기준으로 다룬다.</summary>
    public enum StatKind
    {
        Attack, MaxHP, Defence, AttackSpeed, AttackRange, CriticalChance, CriticalDamage, Luck,
        MinionAttack, MinionAttackSpeed, MinionCriticalChance, MinionCriticalDamage, HealPower,
        BarricadeMaxHP, BarricadeRepair, RunCoinGain, TimeoutDamageReduce, MoveSpeed,
        AbilityCooltimeReduce, AbilityTargetCount, DamageTakenReduce, MinionBossDamage, PenetrationCount,
        // Talent 특수 효과 키
        StartRunCoin, ReviveBarricadeRate, FreeChoiceReroll,
        Count
    }

    public static class StatKindUtil
    {
        public static bool TryParse(string s, out StatKind k)
        {
            if (!string.IsNullOrEmpty(s) && Enum.TryParse(s, out k) && k != StatKind.Count) return true;
            k = StatKind.Count;
            return false;
        }

        /// <summary>표기 방식이 Percent(만분율 가산)인 스탯 — Add / Rate 모두 수치를 그대로 더한다.</summary>
        public static bool IsPercentPoint(StatKind k)
        {
            switch (k)
            {
                case StatKind.CriticalChance:
                case StatKind.CriticalDamage:
                case StatKind.Luck:
                case StatKind.MinionCriticalChance:
                case StatKind.MinionCriticalDamage:
                case StatKind.AbilityTargetCount:
                case StatKind.PenetrationCount:
                case StatKind.StartRunCoin:
                case StatKind.ReviveBarricadeRate:
                case StatKind.FreeChoiceReroll:
                    return true;
            }
            return false;
        }
    }

    public enum JudgeResult { Fail, Normal, Great }

    public enum EquipGrade { Common, Uncommon, Rare, Epic, Legendary, Mythic }

    public enum EquipSlot { Weapon, Armor, Ring, Necklace }

    public enum LogStyle { Normal, Buff, Fail, Great, Plain }

    public enum LogBadge { None, Normal, Fail, Great, Boss, TimeOver, Clear }

    public static class GradeUtil
    {
        public static EquipGrade Parse(string s) => s == "Unique" ? EquipGrade.Epic : Enum.TryParse(s, out EquipGrade g) ? g : EquipGrade.Common;
        public static string Ko(EquipGrade g)
        {
            switch (g)
            {
                case EquipGrade.Common: return "일반";
                case EquipGrade.Uncommon: return "고급";
                case EquipGrade.Rare: return "희귀";
                case EquipGrade.Epic: return "영웅";
                case EquipGrade.Legendary: return "전설";
                default: return "신화";
            }
        }
        public static string Ko(string s) => s == "Unique" ? "유니크" : Ko(Parse(s));
    }
}
