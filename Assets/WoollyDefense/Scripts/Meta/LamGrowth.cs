using System;
using System.Collections.Generic;
using System.Linq;
using WoollyDefense.Battle;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    /// <summary>
    /// v0.8 램 성장 · 편성 · 지휘관 레벨 — 이전 프로젝트의 캐릭터 레벨업(CharacterLv) · 계정 레벨(CommandLv) 방식.
    /// · 램은 램 모집(상자)에서 얻는다. 처음 얻으면 보유(Lv1), 다시 얻을 때마다 MinionCard_{키} 1장 = 레벨업 재료.
    /// · 레벨업 = 같은 램 중복 수(MinionLevel.NeedCount) + 골드. 레벨마다 공격력, Lv3 · 6 · 9 · 12 · 15 에 고유 기술 위력.
    /// · 편성 = 영웅 1 + 램 5 (GameRule LamDeckSize). 런의 출정 · 소환 카드 · 무작위 소환은 편성 안에서만.
    /// · 지휘관(계정) 경험치는 늑대 처치로 얻고, 레벨마다 AccountLevelExp.Reward* 효과를 자동으로 받는다.
    /// </summary>
    public static partial class Outgame
    {
        public static int DeckSize => Math.Max(1, DB.RuleInt("LamDeckSize", 5));

        // ------------------------------------------------------------------ 저장 데이터 정리

        static void NormalizeLams()
        {
            if (P.OwnedMinions == null) P.OwnedMinions = new List<string>();
            if (P.Deck == null) P.Deck = new List<string>();
            P.OwnedMinions = P.OwnedMinions.Select(DB.CurrentMinionKey).Where(k => DB.MinionTypeOf(k) != null).Distinct().ToList();
            if (P.GrowthVer < 8)
            {
                // 예전 저장: 키워 둔 램(Lv2 이상)은 보유로 옮기고, 지휘관 표가 바뀌어도 레벨이 내려가지 않게 경험치를 맞춘다
                foreach (var mt in DB.MinionTypes)
                    if (PlayerProfile.Get(P.MinionLevels, mt.MinionKey) > 1) Own(mt.MinionKey);
                if (DB.AccountLevels.Count > 0)
                    P.AccountExp = Math.Max(P.AccountExp, AccountExpForLevel(Math.Min(P.AccountLevel, MaxAccountLevel)));
                P.GrowthVer = 8;
            }
            // 일반 램은 처음부터 보유
            foreach (var mt in DB.MinionTypes)
                if (DB.LamGrade(mt.MinionKey) == "Common") Own(mt.MinionKey);
            foreach (var mt in DB.MinionTypes)
            {
                int max = DB.LamMaxLevel(mt.MinionKey);
                if (PlayerProfile.Get(P.MinionLevels, mt.MinionKey) > max) PlayerProfile.Set(P.MinionLevels, mt.MinionKey, max);
            }
            NormalizeDeck();
        }

        /// <summary>편성 정리 — 보유하지 않은 · 중복 램을 빼고, 빈칸은 기본 편성 → 보유 순으로 채운다.</summary>
        static void NormalizeDeck()
        {
            var deck = new List<string>();
            foreach (var k in P.Deck.Select(DB.CurrentMinionKey))
                if (deck.Count < DeckSize && MinionOwned(k) && !deck.Contains(k)) deck.Add(k);
            foreach (var k in DB.DefaultDeck.Concat(P.OwnedMinions))
                if (deck.Count < DeckSize && MinionOwned(k) && !deck.Contains(k)) deck.Add(k);
            P.Deck = deck;
        }

        // ------------------------------------------------------------------ 보유

        public static bool MinionOwned(string unitKey) => P != null && unitKey != null && P.OwnedMinions.Contains(unitKey);

        /// <summary>예전 이름 — 로비 · 런 로드아웃에서 '쓸 수 있는 램' = 보유한 램.</summary>
        public static bool MinionUnlocked(string unitKey) => MinionOwned(unitKey);

        static void Own(string unitKey)
        {
            if (!P.OwnedMinions.Contains(unitKey)) P.OwnedMinions.Add(unitKey);
            if (PlayerProfile.Get(P.MinionLevels, unitKey) <= 0) PlayerProfile.Set(P.MinionLevels, unitKey, 1);
        }

        public static string CardUnit(string itemKey) =>
            itemKey != null && itemKey.StartsWith("MinionCard_") ? itemKey.Substring("MinionCard_".Length) : null;

        /// <summary>램 카드 지급 — 아직 없는 램이면 1장은 '보유'가 되고 나머지만 레벨업 재료로 쌓인다. 새로 보유하면 true.</summary>
        static bool GrantLamCard(string itemKey, ref long amount)
        {
            var unit = CardUnit(itemKey);
            if (unit == null || amount <= 0 || DB.MinionTypeOf(unit) == null || MinionOwned(unit)) return false;
            Own(unit);
            amount -= 1;
            NormalizeDeck();
            return true;
        }

        public static int OwnedLamCount => DB.MinionTypes.Count(m => MinionOwned(m.MinionKey));

        // ------------------------------------------------------------------ 편성

        public static IReadOnlyList<string> Deck => P.Deck;
        public static bool InDeck(string unitKey) => P.Deck.Contains(unitKey);

        /// <summary>slot 칸에 램을 넣는다. 이미 편성에 있는 램이면 두 칸을 맞바꾼다.</summary>
        public static bool SetDeckSlot(int slot, string unitKey)
        {
            if (!MinionOwned(unitKey) || slot < 0 || slot >= DeckSize) return false;
            NormalizeDeck();
            if (slot >= P.Deck.Count) { if (!P.Deck.Contains(unitKey)) P.Deck.Add(unitKey); Commit(); return true; }
            int cur = P.Deck.IndexOf(unitKey);
            if (cur == slot) return false;
            if (cur >= 0) P.Deck[cur] = P.Deck[slot];
            P.Deck[slot] = unitKey;
            Commit();
            return true;
        }

        // ------------------------------------------------------------------ 램 레벨

        public static int MinionLevel(string unitKey) => (int)Math.Max(1, PlayerProfile.Get(P.MinionLevels, unitKey));
        /// <summary>모든 등급 중 가장 높은 최대 레벨 (개발용 치트 · QA).</summary>
        public static int MaxMinionLevel => DB.MinionLevels.Count == 0 ? 1 : DB.MinionLevels.Values.Max(g => g.Keys.Max());
        public static string MinionCardKey(string unitKey) => "MinionCard_" + unitKey;

        public static List<(string key, long n)> MinionLevelCost(string unitKey)
        {
            var list = new List<(string, long)>();
            var r = DB.LamLevelRow(unitKey, MinionLevel(unitKey) + 1);
            if (r == null) return list;
            if (r.NeedCount > 0) list.Add((MinionCardKey(unitKey), r.NeedCount));
            if (r.NeedGold > 0) list.Add(("Gold", r.NeedGold));
            return list;
        }

        public static bool MinionMaxed(string unitKey) => MinionLevel(unitKey) >= DB.LamMaxLevel(unitKey);

        public static bool CanLevelUpMinion(string unitKey) =>
            MinionOwned(unitKey) && !MinionMaxed(unitKey) && Has(MinionLevelCost(unitKey));

        public static bool LevelUpMinion(string unitKey)
        {
            if (!CanLevelUpMinion(unitKey)) return false;
            Spend(MinionLevelCost(unitKey));
            PlayerProfile.Set(P.MinionLevels, unitKey, MinionLevel(unitKey) + 1);
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        /// <summary>레벨 공격력 증가 (0.06 = +6%).</summary>
        public static float MinionLevelBonus(string unitKey) => MinionLevelBonusAt(unitKey, MinionLevel(unitKey));
        public static float MinionLevelBonusAt(string unitKey, int level) => (DB.LamLevelRow(unitKey, level)?.AttackBonus ?? 0) / 10000f;

        /// <summary>고유 기술 강화 단계 (Lv3 · 6 · 9 · 12 · 15).</summary>
        public static int MinionSkillTier(string unitKey) => DB.LamLevelRow(unitKey, MinionLevel(unitKey))?.SkillTier ?? 0;

        /// <summary>강화 단계 → 고유 기술 위력 배율 (1단계 = 1.1).</summary>
        public static float SkillTierPower(int tier) => 1f + tier * DB.RuleInt("LamSkillTierPower", 1000) / 10000f;

        /// <summary>레벨 행 한 줄 — "공격력 +6%" 또는 "기술 위력 +10% · 공격력 +6%".</summary>
        public static string LamLevelText(string unitKey, int level)
        {
            var r = DB.LamLevelRow(unitKey, level);
            var prev = DB.LamLevelRow(unitKey, level - 1);
            if (r == null) return "";
            if (level == 1) return "획득 · 기본 능력치";
            float atk = (r.AttackBonus - (prev?.AttackBonus ?? 0)) / 100f;
            string a = $"공격력 +{atk:0.#}%";
            if (prev != null && r.SkillTier > prev.SkillTier)
                return $"{(LamPower.HasInnate(DB.Units.TryGetValue(unitKey, out var def) ? def : null) ? "기술 위력" : "카드 기술 위력")} +{(SkillTierPower(r.SkillTier) - SkillTierPower(prev.SkillTier)) * 100f:0}% · {a}";   // 공격력과 같이 이번에 오르는 만큼
            return a;
        }

        // ------------------------------------------------------------------ 지휘관 (계정) 레벨

        public static AccountLevelExpRow AccountRow(int level) => DB.AccountLevels.TryGetValue(level, out var r) ? r : null;

        static string StatKo(string stat)
        {
            switch (stat)
            {
                case "MinionAttack": return "램 공격력";
                case "Attack": return "영웅 공격력";
                case "MaxHP": return "영웅 체력";
                case "BarricadeMaxHP": return "울타리 내구도";
                case "CriticalChance": return "영웅 치명타";
                case "MinionCriticalChance": return "램 치명타";
                default: return stat;
            }
        }

        /// <summary>지휘관 레벨 효과 한 줄 — "램 공격력 +0.5%".</summary>
        public static string AccountRewardText(AccountLevelExpRow r)
        {
            if (r == null || string.IsNullOrEmpty(r.RewardStat)) return "";
            // Rate · 치명타(Add)는 만분율 → %
            bool pct = r.RewardApply == "Rate" || r.RewardStat.EndsWith("CriticalChance");
            string v = pct ? $"{r.RewardValue / 100f:0.##}%" : r.RewardValue.ToString();
            return $"{StatKo(r.RewardStat)} +{v}";
        }

        /// <summary>지휘관 레벨 2 ~ level 의 효과를 모두 더한다 (BuildLoadout).</summary>
        public static void ApplyAccountRewards(StatSheet m, int level)
        {
            for (int lv = 2; lv <= level; lv++)
            {
                var r = AccountRow(lv);
                if (r != null && !string.IsNullOrEmpty(r.RewardStat)) m.Apply(r.RewardStat, r.RewardApply, r.RewardValue);
            }
        }

        /// <summary>지휘관 효과 합계 — 지휘관 정보 팝업 위쪽 요약.</summary>
        public static List<(string stat, string apply, long value)> AccountRewardTotals(int level)
        {
            var sum = new Dictionary<(string, string), long>();
            for (int lv = 2; lv <= level; lv++)
            {
                var r = AccountRow(lv);
                if (r == null || string.IsNullOrEmpty(r.RewardStat)) continue;
                sum.TryGetValue((r.RewardStat, r.RewardApply), out var v);
                sum[(r.RewardStat, r.RewardApply)] = v + r.RewardValue;
            }
            return sum.Select(kv => (kv.Key.Item1, kv.Key.Item2, kv.Value)).ToList();
        }

        /// <summary>적 1마리 처치 경험치 — GameRule AccountExpPerKill · EliteKill · BossKill.</summary>
        public static int KillExp(string unitType) =>
            unitType == "Boss" ? DB.RuleInt("AccountExpPerBossKill", 30)
            : unitType == "Elite" ? DB.RuleInt("AccountExpPerEliteKill", 3)
            : DB.RuleInt("AccountExpPerKill", 1);
    }
}
