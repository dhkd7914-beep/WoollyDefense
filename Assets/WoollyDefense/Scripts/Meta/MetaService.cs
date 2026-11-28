using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.Meta
{
    public class GachaItem
    {
        public string Grade;          // Common ~ Mythic (미니언 카드는 "Card")
        public string RewardType;     // Equip / Item
        public string Key;
        public int Amount;
        public bool IsNew;
        public bool IsCard => Grade == "Card";
    }

    public class RewardLine
    {
        public string Key;
        public long Amount;
        public string Type;           // Fund / Item / Equip
    }

    public class RunSettlement
    {
        public RunResult Result;
        public string StageKey;
        public int AccountExp;
        public bool FirstClear;
        public bool NewBest;
        public int PrevBest;
        public readonly List<RewardLine> Rewards = new List<RewardLine>();
        public readonly List<int> NewChests = new List<int>();
        public bool LevelUp;
        /// <summary>'보상 2배'를 받았는지.</summary>
        public bool Doubled;
    }

    /// <summary>
    /// 아웃게임 성장 (아웃게임 기획서 v0.2) — 재화 · 스태미나 · 계정 레벨 · 영웅 레벨/각성/훈련 · 장비 · 미니언 · 특성 · 뽑기 · 상점 · 스테이지 정산.
    /// </summary>
    public static partial class Outgame
    {
        public static PlayerProfile P { get; private set; }
        public static event Action Changed;
        public static string SavePath => Path.Combine(Application.persistentDataPath, "woolly_profile.json");
        static readonly Rng Rnd = new Rng(Environment.TickCount);
        public static readonly EquipSlot[] SlotOrder = { EquipSlot.Weapon, EquipSlot.Armor, EquipSlot.Ring, EquipSlot.Necklace };

        public static void Load()
        {
            DB.Load();
            try
            {
                if (File.Exists(SavePath)) P = JsonUtility.FromJson<PlayerProfile>(File.ReadAllText(SavePath));
            }
            catch (Exception e) { Debug.LogWarning("저장 데이터를 읽지 못해 새로 시작합니다: " + e.Message); P = null; }
            if (P == null) P = NewProfile();
            Normalize();
            UpdateStamina();
            CheckDaily();
        }

        public static void UseProfile(PlayerProfile p) { DB.Load(); P = p; Normalize(); }

        public static PlayerProfile NewProfile()
        {
            var p = new PlayerProfile { Gold = 1500, Gem = 300, Stamina = 30, StaminaTick = Now() };
            return p;
        }

        static void Normalize()
        {
            foreach (var entry in DB.RetiredMinions)
            {
                var level = PlayerProfile.Get(P.MinionLevels, entry.oldUnit);
                if (level > 0)
                    PlayerProfile.Set(P.MinionLevels, entry.unit, Math.Max(level, PlayerProfile.Get(P.MinionLevels, entry.unit)));
                P.MinionLevels.RemoveAll(kv => kv.K == entry.oldUnit);

                string oldCard = MinionCardKey(entry.oldUnit);
                long amount = PlayerProfile.Get(P.Items, oldCard);
                if (amount > 0) PlayerProfile.Add(P.Items, MinionCardKey(entry.unit), amount);
                P.Items.RemoveAll(kv => kv.K == oldCard);
            }
            foreach (var h in DB.Heroes)
                if (!P.Heroes.Any(x => x.Key == h.Key))
                    P.Heroes.Add(new HeroSave { Key = h.Key, Unlocked = DB.HeroUnlocks.TryGetValue(h.Key, out var u) && u.UnlockType == "Default" });
            foreach (var mt in DB.MinionTypes)
                if (PlayerProfile.Get(P.MinionLevels, mt.MinionKey) <= 0) PlayerProfile.Set(P.MinionLevels, mt.MinionKey, 1);
            foreach (var s in DB.StageList)
                if (!P.Stages.Any(x => x.Key == s.Key)) P.Stages.Add(new StageSave { Key = s.Key });
            if (P.Equipped == null || P.Equipped.Length != 4) P.Equipped = new int[4];
            // 예전 저장 파일에는 없는 목록 (v0.6 미션 · 광고)
            if (P.WeeklyCounts == null) P.WeeklyCounts = new List<KV>();
            if (P.Counters == null) P.Counters = new List<KV>();
            if (P.AdLast == null) P.AdLast = new List<KV>();
            if (P.WeekKey == null) P.WeekKey = "";
            if (!GetHero(P.SelectedHero)?.Unlocked ?? true) P.SelectedHero = DB.Heroes[0].Key;
            if (!DB.Stages.ContainsKey(P.SelectedStage)) P.SelectedStage = DB.StageList[0].Key;
        }

        /// <summary>테스트에서 실제 저장 파일을 건드리지 않도록 끌 수 있다.</summary>
        public static bool SaveEnabled = true;

        public static void Save()
        {
            if (!SaveEnabled) return;
            try { File.WriteAllText(SavePath, JsonUtility.ToJson(P, true)); }
            catch (Exception e) { Debug.LogWarning("저장 실패: " + e.Message); }
        }

        public static void Commit()
        {
            Save();
            Changed?.Invoke();
        }

        public static void ResetProfile()
        {
            // 진행 중이던 런도 함께 버린다
            WoollyDefense.Run.RunSave.Delete();
            P = NewProfile();
            Normalize();
            Commit();
        }

        public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // ------------------------------------------------------------------ 재화 · 아이템

        public static long Count(string key)
        {
            switch (key)
            {
                case "Gold": return P.Gold;
                case "Gem": return P.Gem;
                case "Stamina": return P.Stamina;
            }
            return PlayerProfile.Get(P.Items, key);
        }

        public const long CurrencyCap = 900_000_000;

        /// <summary>결과 화면 '보상 2배' (컨셉 기획서 p.36) — 이번 런의 재화(골드 · 보석) 보상을 한 번 더 준다. 프로토타입: 광고 없이 즉시.</summary>
        public static bool DoubleRunRewards(RunSettlement st)
        {
            if (st == null || st.Doubled) return false;
            bool any = false;
            foreach (var r in st.Rewards)
                if (r.Key == "Gold" || r.Key == "Gem") { Grant(r.Key, r.Amount); any = true; }
            if (!any) return false;
            st.Doubled = true;
            Commit();
            return true;
        }

        public static bool CanDoubleRunRewards(RunSettlement st) => st != null && !st.Doubled && st.Rewards.Any(r => r.Key == "Gold" || r.Key == "Gem");

        public static void Grant(string key, long amount)
        {
            switch (key)
            {
                // 보유 상한 (아웃게임 기획서 p.05) — 골드 · 보석 9억, 스태미나 999
                case "Gold": P.Gold = Math.Min(CurrencyCap, P.Gold + amount); return;
                case "Gem": P.Gem = Math.Min(CurrencyCap, P.Gem + amount); return;
                case "Stamina": P.Stamina = (int)Math.Min(999, P.Stamina + amount); return;
            }
            if (DB.Equips.ContainsKey(key)) { for (int i = 0; i < amount; i++) AddEquip(key); return; }
            // 재료 · 열쇠는 Item.MaxStack 까지 (열쇠 9,999)
            if (amount > 0 && DB.Items.TryGetValue(key, out var item) && item.MaxStack > 0)
                amount = Math.Max(0, Math.Min(amount, item.MaxStack - Count(key)));
            if (amount != 0) PlayerProfile.Add(P.Items, key, amount);
        }

        public static bool Has(IList<(string key, long n)> cost) => cost.All(c => Count(c.key) >= c.n);

        public static bool Spend(IList<(string key, long n)> cost)
        {
            if (!Has(cost)) return false;
            foreach (var c in cost)
            {
                switch (c.key)
                {
                    case "Gold": P.Gold -= c.n; break;
                    case "Gem": P.Gem -= c.n; break;
                    case "Stamina": P.Stamina -= (int)c.n; break;
                    default: PlayerProfile.Add(P.Items, c.key, -c.n); break;
                }
            }
            return true;
        }

        public static List<RewardLine> GrantReward(string groupKey)
        {
            var lines = new List<RewardLine>();
            var rows = DB.RewardGroup(groupKey);
            var all = rows.Where(r => r.GrantType != "Random").ToList();
            var rnd = rows.Where(r => r.GrantType == "Random").ToList();
            foreach (var r in all) lines.Add(new RewardLine { Key = r.ContentKey, Amount = r.Amount, Type = r.ContentType });
            if (rnd.Count > 0)
            {
                var pick = Rnd.Weighted(rnd, r => r.Weight);
                lines.Add(new RewardLine { Key = pick.ContentKey, Amount = pick.Amount, Type = pick.ContentType });
            }
            foreach (var l in lines) Grant(l.Key, l.Amount);
            return lines;
        }

        // ------------------------------------------------------------------ 스태미나

        public static int StaminaInterval => (DB.Items.TryGetValue("Stamina", out var it) && it.RechargeTime > 0 ? it.RechargeTime : 6) * 60;
        public static int StaminaNaturalMax => DB.Items.TryGetValue("Stamina", out var it) && it.RechargeMaxCount > 0 ? it.RechargeMaxCount : 30;

        public static void UpdateStamina()
        {
            long now = Now();
            if (P.Stamina >= StaminaNaturalMax) { P.StaminaTick = now; return; }
            long n = (now - P.StaminaTick) / StaminaInterval;
            if (n <= 0) return;
            int add = (int)Math.Min(n, StaminaNaturalMax - P.Stamina);
            P.Stamina += add;
            P.StaminaTick += n * StaminaInterval;
            if (P.Stamina >= StaminaNaturalMax) P.StaminaTick = now;
        }

        public static int StaminaNextSeconds()
        {
            if (P.Stamina >= StaminaNaturalMax) return 0;
            return (int)Math.Max(0, StaminaInterval - (Now() - P.StaminaTick));
        }

        // ------------------------------------------------------------------ 일일 초기화

        public static void CheckDaily()
        {
            var today = DateTime.Now.ToString("yyyy-MM-dd");
            if (P.DailyDate == today) return;
            P.DailyDate = today;
            P.DailyCounts.Clear();
            Save();
        }

        public static long DailyCount(string key) { CheckDaily(); return PlayerProfile.Get(P.DailyCounts, key); }
        static void AddDaily(string key) => PlayerProfile.Add(P.DailyCounts, key, 1);

        // ------------------------------------------------------------------ 계정 레벨

        public static int MaxAccountLevel => DB.AccountLevels.Keys.Max();

        public static int AccountExpForLevel(int lv) => DB.AccountLevels.TryGetValue(lv, out var r) ? r.TotalExp : int.MaxValue;

        public static bool AddAccountExp(int exp)
        {
            int before = P.AccountLevel;
            P.AccountExp += Math.Max(0, exp);
            while (P.AccountLevel < MaxAccountLevel && P.AccountExp >= AccountExpForLevel(P.AccountLevel + 1)) P.AccountLevel++;
            return P.AccountLevel > before;
        }

        public static bool SpeedUnlocked => P.AccountLevel >= DB.RuleInt("SpeedUnlockAccountLevel", 3);

        // ------------------------------------------------------------------ 영웅

        public static HeroSave GetHero(string key) => P.Heroes.FirstOrDefault(h => h.Key == key);
        public static HeroSave CurrentHero => GetHero(P.SelectedHero);

        public static string HeroShardKey(string heroKey) => "HeroShard_" + heroKey;

        public static bool CanUnlockHero(string key, out string reason)
        {
            reason = "";
            var h = GetHero(key);
            if (h == null || h.Unlocked) return false;
            if (!DB.HeroUnlocks.TryGetValue(key, out var u)) return false;
            if (u.UnlockType == "StageClear" && !StageSave(u.ConditionKey).Cleared)
            {
                reason = $"'{DB.Text(DB.Stages[u.ConditionKey].NameKey)}' 클리어 + 조각 {u.MaterialValue}";
                return false;
            }
            if (Count(u.MaterialKey) < u.MaterialValue) { reason = $"조각 {Count(u.MaterialKey)} / {u.MaterialValue}"; return false; }
            return true;
        }

        public static bool UnlockHero(string key)
        {
            if (!CanUnlockHero(key, out _)) return false;
            var u = DB.HeroUnlocks[key];
            Spend(new[] { (u.MaterialKey, (long)u.MaterialValue) });
            GetHero(key).Unlocked = true;
            Commit();
            return true;
        }

        public static void SelectHero(string key)
        {
            var h = GetHero(key);
            if (h == null || !h.Unlocked) return;
            P.SelectedHero = key;
            Commit();
        }

        public static int HeroLevelCap(HeroSave h)
        {
            int cap = 1;
            foreach (var r in DB.HeroLevels.Values) if (r.RequireAwaken <= h.Awaken) cap = Math.Max(cap, r.Level);
            return cap;
        }

        public static List<(string key, long n)> HeroLevelCost(HeroSave h)
        {
            var list = new List<(string, long)>();
            if (!DB.HeroLevels.TryGetValue(h.Level + 1, out var r)) return list;
            for (int i = 0; i < r.MaterialsKey.Length && i < r.MaterialsValue.Length; i++) list.Add((r.MaterialsKey[i], r.MaterialsValue[i]));
            return list;
        }

        public static bool CanLevelUpHero(HeroSave h) =>
            h.Unlocked && DB.HeroLevels.TryGetValue(h.Level + 1, out var r) && r.RequireAwaken <= h.Awaken && Has(HeroLevelCost(h));

        public static bool LevelUpHero(HeroSave h)
        {
            if (!CanLevelUpHero(h)) return false;
            Spend(HeroLevelCost(h));
            h.Level++;
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static HeroAwakenRow NextAwaken(HeroSave h) => DB.HeroAwakens.TryGetValue(h.Awaken + 1, out var a) ? a : null;

        public static bool CanAwaken(HeroSave h)
        {
            var a = NextAwaken(h);
            return h.Unlocked && a != null && h.Level >= a.RequireLevel && Count(HeroShardKey(h.Key)) >= a.MaterialsValue;
        }

        public static bool Awaken(HeroSave h)
        {
            if (!CanAwaken(h)) return false;
            var a = NextAwaken(h);
            Spend(new[] { (HeroShardKey(h.Key), (long)a.MaterialsValue) });
            h.Awaken++;
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static int TrainLevel(HeroSave h, string trainKey) =>
            trainKey == "TR_MaxHP" ? h.TrainHp : trainKey == "TR_Attack" ? h.TrainAtk : h.TrainCrit;

        static void SetTrain(HeroSave h, string trainKey, int v)
        {
            if (trainKey == "TR_MaxHP") h.TrainHp = v;
            else if (trainKey == "TR_Attack") h.TrainAtk = v;
            else h.TrainCrit = v;
        }

        public static HeroTrainingCostRow TrainCost(HeroSave h, string trainKey) =>
            DB.HeroTrainingCosts.TryGetValue(TrainLevel(h, trainKey) + 1, out var c) ? c : null;

        public static bool CanTrain(HeroSave h, HeroTrainingRow t, out string reason)
        {
            reason = "";
            int lv = TrainLevel(h, t.Key);
            if (lv >= t.MaxLevel) { reason = "최대"; return false; }
            var c = TrainCost(h, t.Key);
            if (c == null) { reason = "최대"; return false; }
            if (h.Level < c.RequireHeroLevel) { reason = $"영웅 Lv.{c.RequireHeroLevel}"; return false; }
            if (Count(t.CostKey) < c.GoldCost) { reason = "골드 부족"; return false; }
            return true;
        }

        public static bool Train(HeroSave h, HeroTrainingRow t)
        {
            if (!CanTrain(h, t, out _)) return false;
            var c = TrainCost(h, t.Key);
            Spend(new[] { (t.CostKey, (long)c.GoldCost) });
            SetTrain(h, t.Key, TrainLevel(h, t.Key) + 1);
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static string HeroTitle(HeroSave h)
        {
            string[] ranks = { "목동", "기사", "용사", "영웅" };
            return $"{ranks[Mathf.Clamp(h.Awaken, 0, 3)]}-{1 + (h.Level - 1) % 20 / 5}급";
        }

        // ------------------------------------------------------------------ 장비

        public static EquipSave AddEquip(string key)
        {
            var e = new EquipSave { Uid = P.NextEquipUid++, Key = key, Level = 1 };
            P.Equips.Add(e);
            return e;
        }

        public static EquipSave EquipByUid(int uid) => P.Equips.FirstOrDefault(e => e.Uid == uid);
        public static EquipRow Row(EquipSave e) => DB.Equips[e.Key];
        public static EquipSlot SlotOf(EquipRow r) => (EquipSlot)Enum.Parse(typeof(EquipSlot), r.EquipSlot);
        public static bool IsEquipped(EquipSave e) => P.Equipped.Contains(e.Uid);
        public static EquipSave Equipped(EquipSlot s) => EquipByUid(P.Equipped[(int)s]);

        public static bool SlotUnlocked(EquipSlot s) =>
            !DB.EquipSlots.TryGetValue(s.ToString(), out var info) || P.AccountLevel >= info.UnlockAccountLevel;

        public static int SlotUnlockLevel(EquipSlot s) => DB.EquipSlots.TryGetValue(s.ToString(), out var info) ? info.UnlockAccountLevel : 1;

        public static void Equip(EquipSave e)
        {
            var s = SlotOf(Row(e));
            if (!SlotUnlocked(s)) return;
            P.Equipped[(int)s] = e.Uid;
            Commit();
        }

        public static void Unequip(EquipSlot s)
        {
            P.Equipped[(int)s] = 0;
            Commit();
        }

        public static float EquipMainBonus(EquipSave e) =>
            DB.EquipLevels.TryGetValue(Row(e).GradeType + "|" + e.Level, out var r) ? r.MainBonus / 10000f : 0f;

        /// <summary>메인 옵션 값 (테이블 단위). 강화 레벨마다 +8% 누적 (EquipLevel.MainBonus).</summary>
        public static float EquipMainValue(EquipSave e, int i = 0)
        {
            var r = Row(e);
            if (i >= r.MainOptionValues.Length) return 0f;
            return r.MainOptionValues[i] * (1f + EquipMainBonus(e));
        }

        public static string StatLabel(string stat)
        {
            switch (stat)
            {
                case "Attack": return "공격력";
                case "MaxHP": return "체력";
                case "Defence": return "방어력";
                case "Luck": return "행운";
                case "CriticalChance": return "치명타 확률";
                case "MinionAttack": return "미니언 공격력";
                case "MinionAttackSpeed": return "미니언 공격 속도";
                case "MinionCriticalChance": return "미니언 치명타";
                default: return stat;
            }
        }

        public static string FormatStat(string stat, string applyType, float value)
        {
            bool pct = applyType == "Rate" || stat == "Luck" || stat.Contains("Critical");
            return pct ? $"+{value / 100f:0.#}%" : $"+{Mathf.RoundToInt(value)}";
        }

        public static string EquipScrollKey(EquipRow r) =>
            DB.EquipSlots.TryGetValue(r.EquipSlot, out var s) ? s.LevelUpMaterial : "EquipScroll_" + r.EquipSlot;

        public static List<(string key, long n)> EnhanceCost(EquipSave e)
        {
            var r = Row(e);
            var list = new List<(string, long)>();
            if (!DB.EquipLevels.TryGetValue(r.GradeType + "|" + (e.Level + 1), out var lv)) return list;
            for (int i = 0; i < lv.MaterialsKey.Length && i < lv.MaterialsValue.Length; i++)
                list.Add((lv.MaterialsKey[i] == "EquipScroll" ? EquipScrollKey(r) : lv.MaterialsKey[i], lv.MaterialsValue[i]));
            return list;
        }

        public static bool CanEnhance(EquipSave e) => e.Level < Row(e).MaxLevel && EnhanceCost(e).Count > 0 && Has(EnhanceCost(e));

        public static bool Enhance(EquipSave e)
        {
            if (!CanEnhance(e)) return false;
            Spend(EnhanceCost(e));
            e.Level++;
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static EquipMergeRow MergeRule(EquipSave e) => DB.EquipMerges.TryGetValue(Row(e).GradeType, out var m) ? m : null;

        public static List<EquipSave> MergeMaterials(EquipSave main)
        {
            var rule = MergeRule(main);
            if (rule == null) return new List<EquipSave>();
            return P.Equips.Where(x => x.Uid != main.Uid && x.Key == main.Key && !IsEquipped(x))
                           .OrderBy(x => x.Level).Take(rule.NeedSameCount - 1).ToList();
        }

        public static bool CanMerge(EquipSave main)
        {
            var rule = MergeRule(main);
            return rule != null && MergeMaterials(main).Count >= rule.NeedSameCount - 1 && P.Gold >= rule.GoldCost
                   && DB.EquipByFamilyGrade.ContainsKey(Row(main).FamilyKey + "|" + rule.ToGrade);
        }

        public static EquipSave Merge(EquipSave main, bool commit = true)
        {
            if (!CanMerge(main)) return null;
            var rule = MergeRule(main);
            foreach (var m in MergeMaterials(main)) P.Equips.Remove(m);
            P.Gold -= rule.GoldCost;
            main.Key = DB.EquipByFamilyGrade[Row(main).FamilyKey + "|" + rule.ToGrade].Key;
            if (!rule.KeepLevel) main.Level = 1;
            main.Level = Mathf.Min(main.Level, Row(main).MaxLevel);
            if (commit) Commit();
            return main;
        }

        /// <summary>일괄 머지 — 장착 장비 제외, 낮은 등급부터 (GameRule BulkMerge*). preview = true 면 결과만 계산.</summary>
        public static List<string> BulkMerge(bool preview, out long goldNeeded)
        {
            var backup = preview ? JsonUtility.ToJson(P) : null;
            var log = new List<string>();
            long goldBefore = P.Gold;
            P.Gold = preview ? long.MaxValue / 4 : P.Gold;
            long startGold = P.Gold;
            bool merged = true;
            while (merged)
            {
                merged = false;
                foreach (var grade in Enum.GetValues(typeof(EquipGrade)).Cast<EquipGrade>())
                {
                    var main = P.Equips.Where(x => !IsEquipped(x) && GradeUtil.Parse(Row(x).GradeType) == grade)
                                       .GroupBy(x => x.Key).Where(g => g.Count() >= 3)
                                       .Select(g => g.OrderByDescending(x => x.Level).First()).FirstOrDefault();
                    if (main == null) continue;
                    if (!CanMerge(main)) continue;
                    var name = DB.Text(Row(main).NameKey);
                    var from = GradeUtil.Ko(Row(main).GradeType);
                    Merge(main, false);
                    log.Add($"{name} {from} → {GradeUtil.Ko(Row(main).GradeType)}");
                    merged = true;
                    break;
                }
            }
            goldNeeded = startGold - P.Gold;
            if (preview) P = JsonUtility.FromJson<PlayerProfile>(backup);
            else Commit();
            return log;
        }

        // ------------------------------------------------------------------ 미니언

        public static int MinionLevel(string unitKey) => (int)Math.Max(1, PlayerProfile.Get(P.MinionLevels, unitKey));
        public static int MaxMinionLevel => DB.MinionLevels.Keys.Max();
        public static string MinionCardKey(string unitKey) => "MinionCard_" + unitKey;

        public static bool MinionUnlocked(string unitKey)
        {
            return DB.MinionTypeOf(unitKey) != null;
        }

        public static List<(string key, long n)> MinionLevelCost(string unitKey)
        {
            var list = new List<(string, long)>();
            if (!DB.MinionLevels.TryGetValue(MinionLevel(unitKey) + 1, out var r)) return list;
            for (int i = 0; i < r.MaterialsKey.Length && i < r.MaterialsValue.Length; i++)
                list.Add((r.MaterialsKey[i] == "MinionCard" ? MinionCardKey(unitKey) : r.MaterialsKey[i], r.MaterialsValue[i]));
            return list;
        }

        public static bool CanLevelUpMinion(string unitKey) =>
            MinionUnlocked(unitKey) && MinionLevel(unitKey) < MaxMinionLevel && Has(MinionLevelCost(unitKey));

        public static bool LevelUpMinion(string unitKey)
        {
            if (!CanLevelUpMinion(unitKey)) return false;
            Spend(MinionLevelCost(unitKey));
            PlayerProfile.Set(P.MinionLevels, unitKey, MinionLevel(unitKey) + 1);
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static float MinionLevelBonus(string unitKey) =>
            DB.MinionLevels.TryGetValue(MinionLevel(unitKey), out var r) ? r.AttackBonus / 10000f : 0f;

        // ------------------------------------------------------------------ 특성

        public static int TalentLevel(string key) => (int)PlayerProfile.Get(P.Talents, key);
        public static bool TalentOpen(TalentRow t) => P.AccountLevel >= t.RequireAccountLevel;

        public static long TalentCost(TalentRow t) =>
            (long)Math.Round(t.CostBase * Math.Pow(1 + t.CostGrowth / 10000.0, TalentLevel(t.Key)));

        public static bool CanTalent(TalentRow t) => TalentOpen(t) && TalentLevel(t.Key) < t.MaxLevel && Count(t.CostKey) >= TalentCost(t);

        public static bool UpgradeTalent(TalentRow t)
        {
            if (!CanTalent(t)) return false;
            Spend(new[] { (t.CostKey, TalentCost(t)) });
            PlayerProfile.Set(P.Talents, t.Key, TalentLevel(t.Key) + 1);
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static string TalentEffectText(TalentRow t, int level)
        {
            float v = t.ValuePerLevel * level;
            switch (t.StatType)
            {
                case "StartRunCoin": return $"시작 양털 +{v}";
                case "Luck": return $"대성공 확률 +{v / 100f:0.#}%";
                case "BarricadeMaxHP": return $"울타리 최대 내구도 +{v / 100f:0.#}%";
                case "MaxHP": return $"영웅 체력 +{v / 100f:0.#}%";
                case "MinionAttack": return $"미니언 공격력 +{v / 100f:0.#}%";
                case "RunCoinGain": return $"웨이브 양털 +{v / 100f:0.#}%";
                case "TimeoutDamageReduce": return $"시간 초과 피해 -{v / 100f:0.#}%";
                case "ReviveBarricadeRate": return $"부활 시 울타리 +{v / 100f:0.#}%p";
                case "FreeChoiceReroll": return $"무료 리롤 +{v}";
            }
            return $"{t.StatType} +{v}";
        }

        // ------------------------------------------------------------------ 스테이지

        public static StageSave StageSave(string key) => P.Stages.First(s => s.Key == key);

        public static bool StageUnlocked(StageRow s) => string.IsNullOrEmpty(s.UnlockStageKey) || StageSave(s.UnlockStageKey).Cleared;

        public static bool CanStart(StageRow s) { UpdateStamina(); return StageUnlocked(s) && P.Stamina >= s.StaminaCost; }

        /// <summary>입장 — 스태미나 소모 (패배해도 환불 없음) 후 런 로드아웃을 만든다.</summary>
        public static RunLoadout StartRun(StageRow s)
        {
            if (!CanStart(s)) return null;
            P.Stamina -= s.StaminaCost;
            Track("PlayStage");
            if (P.Stamina < StaminaNaturalMax && P.StaminaTick == 0) P.StaminaTick = Now();
            Commit();
            return BuildLoadout();
        }

        public static RunLoadout BuildLoadout()
        {
            var h = CurrentHero;
            var l = new RunLoadout { HeroKey = h.Key, HeroLevel = h.Level, AwakenStep = h.Awaken, AccountLevel = P.AccountLevel, SpeedUnlocked = SpeedUnlocked };
            var m = l.Meta;
            if (DB.HeroLevels.TryGetValue(h.Level, out var hl))
            {
                m.Apply(StatKind.Attack, true, hl.ATKBonus);
                m.Apply(StatKind.MaxHP, true, hl.MHPBonus);
            }
            float awaken = 0;
            for (int i = 1; i <= h.Awaken; i++) if (DB.HeroAwakens.TryGetValue(i, out var a)) awaken += a.StatBonusRate;
            if (awaken > 0)
            {
                m.Apply(StatKind.Attack, true, awaken);
                m.Apply(StatKind.MaxHP, true, awaken);
                m.Apply(StatKind.Defence, true, awaken);
            }
            foreach (var t in DB.HeroTrainings) m.Apply(t.StatType, t.ApplyType, t.ValuePerLevel * TrainLevel(h, t.Key));
            foreach (var s in SlotOrder)
            {
                var e = Equipped(s);
                if (e == null || !SlotUnlocked(s)) continue;
                var r = Row(e);
                for (int i = 0; i < r.MainOptions.Length; i++)
                    m.Apply(r.MainOptions[i], i < r.MainOptionApplyTypes.Length ? r.MainOptionApplyTypes[i] : "Add", EquipMainValue(e, i));
                if (!string.IsNullOrEmpty(r.EquipSkill)) l.EquipSkills.Add(r.EquipSkill);
            }
            foreach (var t in DB.Talents)
            {
                int lv = TalentLevel(t.Key);
                if (lv > 0) m.Apply(t.StatType, t.ApplyType, t.ValuePerLevel * lv);
            }
            foreach (var mt in DB.MinionTypes)
            {
                l.MinionLevelBonus[mt.SkillTag] = MinionLevelBonus(mt.MinionKey);
                if (MinionUnlocked(mt.MinionKey)) l.UnlockedMinions.Add(mt.MinionKey);
            }
            return l;
        }

        /// <summary>전투력 — 기획서에 공식이 없어 임시 산식 (공격력 × 60 + 체력 × 3 + 방어 × 40 + 치명타% × 50).</summary>
        public static int Power(RunLoadout l = null)
        {
            l = l ?? BuildLoadout();
            var d = l.HeroDef;
            float atk = l.Meta.Final(StatKind.Attack, d.Attack);
            float hp = l.Meta.Final(StatKind.MaxHP, d.MaxHP);
            float def = l.Meta.Final(StatKind.Defence, d.Defence);
            float crit = (d.CriticalChance + l.Meta.A(StatKind.CriticalChance)) / 100f;
            float minion = l.Meta.R(StatKind.MinionAttack) * 2000f + l.MinionLevelBonus.Values.Sum() * 400f;
            return Mathf.RoundToInt(atk * 60f + hp * 3f + def * 40f + crit * 50f + minion);
        }

        /// <summary>런 종료 정산 — 계정 경험치(생존 일수 × 2 + 클리어 보너스) · 최고 기록 · 클리어 보상 · 생존 상자.</summary>
        public static RunSettlement Settle(StageRow stage, RunResult r)
        {
            var st = new RunSettlement { Result = r, StageKey = stage.Key };
            var ss = StageSave(stage.Key);
            st.PrevBest = ss.BestDay;
            int exp = r.SurvivedDays * DB.RuleInt("AccountExpPerDay", 2) + (r.Victory ? stage.ClearAccountExp : 0);
            st.AccountExp = exp;
            st.LevelUp = AddAccountExp(exp);
            if (r.SurvivedDays > ss.BestDay) { ss.BestDay = r.SurvivedDays; st.NewBest = true; }
            // 미션 (v0.6) — 생존 일수 · 처치 · 클리어 · 선택지 트리
            Track("SurviveDays", r.SurvivedDays);
            Track("KillWolf", r.Kills);
            Track("PickChoice", r.ChoicesPicked);
            Track("Tier3Skill", r.Tier3Picked);
            Track("FusionSkill", r.FusionPicked);
            if (r.Victory) Track("ClearStage");
            if (r.Victory)
            {
                ss.ClearCount++;
                if (!ss.Cleared)
                {
                    ss.Cleared = true;
                    st.FirstClear = true;
                    st.Rewards.AddRange(GrantReward(stage.FirstClearReward));
                }
                st.Rewards.AddRange(GrantReward(stage.ClearReward));
            }
            if (DB.SurviveRewards.TryGetValue(stage.Key, out var chests))
                foreach (var c in chests)
                    if (ss.BestDay >= c.Day && st.PrevBest < c.Day) st.NewChests.Add(c.Day);
            Commit();
            return st;
        }

        public static SurviveRewardRow NextChest(StageRow s)
        {
            if (!DB.SurviveRewards.TryGetValue(s.Key, out var list)) return null;
            var ss = StageSave(s.Key);
            return list.FirstOrDefault(c => !ss.ClaimedChests.Contains(c.Day));
        }

        public static bool ChestReady(StageRow s)
        {
            var c = NextChest(s);
            return c != null && StageSave(s.Key).BestDay >= c.Day;
        }

        public static List<RewardLine> ClaimChest(StageRow s)
        {
            if (!ChestReady(s)) return null;
            var c = NextChest(s);
            StageSave(s.Key).ClaimedChests.Add(c.Day);
            var lines = GrantReward(c.RewardKey);
            Commit();
            return lines;
        }

        // ------------------------------------------------------------------ 뽑기

        public static int Pity(string group) => (int)PlayerProfile.Get(P.Pity, group);

        public static bool CanPull(GachaProductRow p, out string payWith)
        {
            payWith = null;
            if (p.CostType == "AD")
            {
                payWith = "AD";
                return p.LimitCount <= 0 || DailyCount(p.Key) < p.LimitCount;
            }
            if (!string.IsNullOrEmpty(p.SubCostKey) && Count(p.SubCostKey) >= p.SubCostValue) { payWith = p.SubCostKey; return true; }
            payWith = p.CostKey;
            return Count(p.CostKey) >= p.CostValue;
        }

        public static List<GachaItem> Pull(GachaProductRow p)
        {
            if (!CanPull(p, out var pay)) return null;
            if (pay == "AD") AddDaily(p.Key);
            else if (pay == p.SubCostKey) Spend(new[] { (p.SubCostKey, (long)p.SubCostValue) });
            else Spend(new[] { (p.CostKey, (long)p.CostValue) });
            Track("GachaPull", p.PullCount);

            var g = DB.GachaGroups[p.GachaGroup];
            var res = new List<GachaItem>();
            var owned = new HashSet<string>(P.Equips.Select(e => e.Key));
            for (int i = 0; i < p.PullCount; i++)
            {
                bool tenLast = p.PullCount >= 10 && i == p.PullCount - 1 && !string.IsNullOrEmpty(g.TenPullMinGrade);
                var item = PullOne(g, tenLast);
                if (item.RewardType == "Equip") { item.IsNew = !owned.Contains(item.Key); owned.Add(item.Key); }
                Grant(item.Key, item.RewardType == "Equip" ? 1 : item.Amount);
                res.Add(item);
            }
            Commit();
            return res;
        }

        static GachaItem PullOne(GachaGroupRow g, bool tenLast)
        {
            int pity = Pity(g.GroupKey) + 1;
            bool forcePity = g.PityCount > 0 && pity >= g.PityCount;
            var grades = DB.GachaGrades[g.GradeGroupKey];
            GachaItem item;
            if (!forcePity && !tenLast && g.CardRate > 0 && Rnd.Chance(g.CardRate))
            {
                var rows = DB.RewardGroup(g.CardReward);
                var pick = Rnd.Weighted(rows, r => r.Weight);
                item = new GachaItem { Grade = "Card", RewardType = "Item", Key = pick.ContentKey, Amount = (int)pick.Amount };
                PlayerProfile.Set(P.Pity, g.GroupKey, DB.RuleInt("GachaCardCountsPity", 1) != 0 ? pity : pity - 1);
                return item;
            }
            GachaGradeRow gr;
            if (forcePity) gr = Rnd.Weighted(grades.Where(x => x.PityRate > 0).ToList(), x => x.PityRate);
            else if (tenLast) gr = Rnd.Weighted(grades.Where(x => x.BonusRate > 0).ToList(), x => x.BonusRate);
            else gr = Rnd.Weighted(grades, x => x.GradeRate);
            var pool = DB.GachaPool.TryGetValue(g.GroupKey + "|" + gr.GachaGrade, out var pl) ? pl : new List<EquipGachaRow>();
            var row = Rnd.Weighted(pool, x => x.RewardRate);
            item = new GachaItem { Grade = gr.GachaGrade, RewardType = row?.RewardType ?? "Item", Key = row?.RewardKey ?? "Gold", Amount = row?.RewardValue ?? 1 };
            bool hitPity = g.PityCount > 0 && !string.IsNullOrEmpty(g.PityGrade) && GradeUtil.Parse(gr.GachaGrade) >= GradeUtil.Parse(g.PityGrade);
            PlayerProfile.Set(P.Pity, g.GroupKey, hitPity ? 0 : pity);
            return item;
        }

        // ------------------------------------------------------------------ 상점

        public static long ShopPrice(ShopProductRow p) => p.CostValue + p.CostStep * DailyCount(p.Key);

        public static bool CanBuy(ShopProductRow p, out string reason)
        {
            reason = "";
            if (p.LimitCount > 0 && DailyCount(p.Key) >= p.LimitCount) { reason = "매진"; return false; }
            if (p.CostType == "Fund" && Count(p.CostKey) < ShopPrice(p)) { reason = "부족"; return false; }
            return true;
        }

        /// <summary>상점 구매 (인앱 없음 — Free / Fund / AD). AD 상품은 광고를 끝까지 본 뒤(Ads.ShowRewarded) 부른다.</summary>
        public static bool Buy(ShopProductRow p)
        {
            if (!CanBuy(p, out _)) return false;
            if (p.CostType == "Fund") Spend(new[] { (p.CostKey, ShopPrice(p)) });
            long amount = p.RewardValue;
            PlayerProfile.Add(P.Bought, p.Key, 1);
            if (p.LimitCount > 0 || p.CostStep > 0) AddDaily(p.Key);
            Grant(p.RewardKey, amount);
            Commit();
            return true;
        }
    }
}
