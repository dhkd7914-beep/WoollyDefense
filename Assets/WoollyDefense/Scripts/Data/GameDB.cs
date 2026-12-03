using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using WoollyDefense.Maps;

namespace WoollyDefense.Data
{
    /// <summary>
    /// 데이터 테이블 전역 접근점. Resources/Data/*.json (Tools/xlsx2json.py 출력)을 읽어 키별 사전을 만든다.
    /// </summary>
    public static class DB
    {
        public static GameTables T { get; private set; }
        public static bool Loaded => T != null;

        public static Dictionary<string, UnitDataRow> Units;
        public static Dictionary<string, HeroAbilityRow> HeroAbilityByHero;
        public static List<MinionTypeRow> MinionTypes;
        public static Dictionary<string, MinionTypeRow> MinionTypeByUnit, MinionTypeByTag;
        public static Dictionary<int, MinionStarRow> MinionStars;
        public static Dictionary<string, HeroUnlockRow> HeroUnlocks;
        public static List<UnitDataRow> Heroes;

        public static Dictionary<string, StageRow> Stages;
        public static List<StageRow> StageList;
        public static Dictionary<string, BattleMapInfo> Maps;
        public static Dictionary<string, List<SurviveRewardRow>> SurviveRewards;

        public static Dictionary<string, WaveRuleRow> WaveRules;
        public static Dictionary<string, StageDayRow> StageDays; // "S_01|3"
        public static Dictionary<string, List<WaveGroupRow>> WaveGroups;

        public static Dictionary<string, EventPoolRow> EventPools;
        public static Dictionary<string, List<EventJudgeRow>> EventJudges;
        public static Dictionary<string, EventRow> Events;
        public static Dictionary<string, List<EventGroupRow>> EventGroups;
        public static Dictionary<string, RunEffectRow> RunEffects;
        public static Dictionary<string, EventShopGroupRow> EventShopGroups;
        public static Dictionary<string, List<EventShopRow>> EventShops;
        public static Dictionary<string, EventRuleRow> EventRules;
        // 만남 이벤트 (v1.0) — 장면 · 버튼 (OptionNo 순) · 결과 묶음 (Slot 순)
        public static Dictionary<string, EventSceneRow> EventScenes;
        public static Dictionary<string, List<EventSceneOptionRow>> EventSceneOptions;
        public static Dictionary<string, List<EventSceneOutcomeRow>> EventSceneOutcomes;

        public static Dictionary<string, ChoiceGroupRow> ChoiceGroups;
        public static Dictionary<string, List<ChoiceRow>> ChoicesByPool;
        public static Dictionary<string, ChoiceRow> Choices;
        public static Dictionary<string, List<ChoiceRow>> ChoicesByFamily, ChoiceFollowUps;

        public static Dictionary<string, PassiveSkillRow> Skills;
        public static Dictionary<string, SkillEffectRow> SkillEffects;
        public static Dictionary<string, BuffEffectRow> Buffs;
        public static Dictionary<string, ProjectileRow> Projectiles;

        public static Dictionary<string, StatTypeRow> StatTypes;
        public static Dictionary<string, ItemRow> Items;
        public static Dictionary<string, List<RewardRow>> Rewards;
        public static Dictionary<string, GameRuleRow> Rules;

        public static Dictionary<string, EquipRow> Equips;
        public static Dictionary<string, EquipRow> EquipByFamilyGrade; // "F_W01|Common"
        public static Dictionary<string, EquipSlotInfoRow> EquipSlots;
        public static List<string> EquipFamilies;

        public static Dictionary<string, GachaGroupRow> GachaGroups;
        public static Dictionary<string, List<GachaGradeRow>> GachaGrades;
        public static Dictionary<string, List<EquipGachaRow>> GachaPool; // "group|grade"
        public static List<GachaProductRow> GachaProducts;

        public static Dictionary<int, AccountLevelExpRow> AccountLevels;
        public static Dictionary<int, HeroLevelRow> HeroLevels;
        public static Dictionary<int, HeroAwakenRow> HeroAwakens;
        public static List<HeroTrainingRow> HeroTrainings;
        public static Dictionary<int, HeroTrainingCostRow> HeroTrainingCosts;
        public static Dictionary<string, EquipLevelRow> EquipLevels; // "Common|3"
        public static Dictionary<string, EquipMergeRow> EquipMerges; // FromGrade
        /// <summary>램 등급 → 레벨 → 비용 · 효과 (v0.8, 최대 Lv15).</summary>
        public static Dictionary<string, Dictionary<int, MinionLevelRow>> MinionLevels;
        public static List<TalentRow> Talents;
        public static List<ShopProductRow> ShopProducts;
        public static Dictionary<string, AdPlacementRow> AdPlacements;
        public static List<MissionRow> Missions;
        /// <summary>행운의 돌림판 (v0.9 · Shop.xlsx LuckyWheel) — WheelKey → 칸 (Slot 순, 1 = 12시부터 시계 방향).</summary>
        public static Dictionary<string, List<LuckyWheelRow>> LuckyWheels;
        /// <summary>돌림판 하루 누적 회전 보상 — WheelKey → SpinCount 순.</summary>
        public static Dictionary<string, List<LuckyWheelBonusRow>> LuckyWheelBonuses;

        public static Dictionary<string, string> Loc;

        public static void Load()
        {
            if (T != null) return;
            var t = new GameTables();
            t.LoadAll(name =>
            {
                var ta = Resources.Load<TextAsset>("Data/" + name);
                if (ta == null) throw new Exception("데이터 테이블 없음: Resources/Data/" + name + ".json (Tools/xlsx2json.py 실행 필요)");
                return ta.text;
            });
            Build(t);
        }

        /// <summary>테이블 · 맵 프리팹을 다시 읽는다 (에디터 도구 · 테스트용).</summary>
        public static void Reload()
        {
            T = null;
            Load();
        }

        public static void Build(GameTables t)
        {
            T = t;
            Units = t.UnitData.ToDictionary(r => r.Key);
            HeroAbilityByHero = t.HeroAbility.ToDictionary(r => r.HeroKey);
            MinionTypes = t.MinionType.ToList();
            MinionTypeByUnit = t.MinionType.ToDictionary(r => r.MinionKey);
            MinionTypeByTag = t.MinionType.ToDictionary(r => r.SkillTag);
            MinionStars = t.MinionStar.ToDictionary(r => r.Star);
            HeroUnlocks = t.HeroUnlock.ToDictionary(r => r.HeroKey);
            Heroes = t.UnitData.Where(r => r.UnitType == "Hero").OrderBy(r => r.Key, StringComparer.Ordinal).ToList();

            Stages = t.Stage.ToDictionary(r => r.Key);
            StageList = t.Stage.OrderBy(r => r.StageIndex).ToList();
            Maps = new Dictionary<string, BattleMapInfo>();
            foreach (var m in t.BattleMap)
            {
                var info = new BattleMapInfo
                {
                    Key = m.Key,
                    PrefabPath = m.BgPrefab,
                    Spawn = ParseVec(m.SpawnPos),
                    Barricade = ParseVec(m.BarricadePos),
                    Hero = ParseVec(m.HeroPos),
                    Slots = ParseVecList(m.SlotPositions),
                    SlotOrder = m.SlotOrder,
                };
                // 테이블 좌표로 만든 곧은 길 (맵 프리팹이 없을 때)
                info.SetPath(new[] { info.Spawn, info.Hero }, Vector2.Distance(info.Spawn, info.Barricade));
                info.SlotCells = new Vector3Int[info.Slots.Length];
                // 타일맵 프리팹(BgPrefab)이 있으면 길 · 칸 · 스폰 · 바리케이드 · 영웅 자리를 거기서 읽는다
                MapBaker.TryBake(info);
                Maps[m.Key] = info;
            }
            SurviveRewards = Group(t.SurviveReward, r => r.StageKey);
            foreach (var l in SurviveRewards.Values) l.Sort((a, b) => a.Day.CompareTo(b.Day));

            WaveRules = t.WaveRule.ToDictionary(r => r.Key);
            StageDays = t.StageDay.ToDictionary(r => r.StageKey + "|" + r.Day);
            WaveGroups = Group(t.WaveGroup, r => r.GroupKey);

            EventPools = t.EventPool.ToDictionary(r => r.PoolKey);
            EventJudges = Group(t.EventJudge, r => r.JudgeGroup);
            Events = t.Event.ToDictionary(r => r.Key);
            EventGroups = Group(t.EventGroup, r => r.GroupKey);
            RunEffects = t.RunEffect.ToDictionary(r => r.Key);
            EventShopGroups = t.EventShopGroup.ToDictionary(r => r.ShopGroupKey);
            EventShops = Group(t.EventShop, r => r.ShopGroupKey);
            EventRules = t.EventRule.ToDictionary(r => r.Key);
            EventScenes = t.EventScene.ToDictionary(r => r.Key);
            EventSceneOptions = Group(t.EventSceneOption.OrderBy(r => r.OptionNo), r => r.SceneKey);
            EventSceneOutcomes = Group(t.EventSceneOutcome.OrderBy(r => r.Slot), r => r.OutcomeGroup);

            ChoiceGroups = t.ChoiceGroup.ToDictionary(r => r.Key);
            ChoicesByPool = Group(t.Choice, r => r.PoolKey);
            Choices = t.Choice.ToDictionary(r => r.Key);
            // 선택지 트리 — 계열별 (단계 순) · 선행 → 후행
            ChoicesByFamily = Group(t.Choice.Where(r => !string.IsNullOrEmpty(r.Family)).OrderBy(r => r.Tier), r => r.Family);
            ChoiceFollowUps = new Dictionary<string, List<ChoiceRow>>();
            foreach (var c in t.Choice.OrderBy(r => r.Tier))
                foreach (var req in (c.RequireChoices ?? new string[0]).Concat(c.RequireAnyChoices ?? new string[0]))
                {
                    if (!ChoiceFollowUps.TryGetValue(req, out var fl)) ChoiceFollowUps[req] = fl = new List<ChoiceRow>();
                    fl.Add(c);
                }

            Skills = t.PassiveSkill.ToDictionary(r => r.Key);
            SkillEffects = t.SkillEffect.ToDictionary(r => r.Key);
            Buffs = t.BuffEffect.ToDictionary(r => r.Key);
            Projectiles = t.Projectile.ToDictionary(r => r.Key);

            StatTypes = t.StatType.ToDictionary(r => r.Key);
            Items = t.Item.ToDictionary(r => r.Key);
            Rewards = Group(t.Reward, r => r.GroupKey);
            Rules = t.GameRule.ToDictionary(r => r.Key);

            Equips = t.Equip.ToDictionary(r => r.Key);
            EquipByFamilyGrade = t.Equip.ToDictionary(r => r.FamilyKey + "|" + r.GradeType);
            EquipSlots = t.EquipSlotInfo.ToDictionary(r => r.EquipSlot);
            EquipFamilies = t.Equip.Select(r => r.FamilyKey).Distinct().ToList();

            GachaGroups = t.GachaGroup.ToDictionary(r => r.GroupKey);
            GachaGrades = Group(t.GachaGrade, r => r.GradeGroupKey);
            GachaPool = Group(t.EquipGacha, r => r.GroupKey + "|" + r.GachaGrade);
            GachaProducts = t.GachaProduct.OrderBy(r => r.Order).ToList();

            AccountLevels = t.AccountLevelExp.ToDictionary(r => r.Level);
            HeroLevels = t.HeroLevel.ToDictionary(r => r.Level);
            HeroAwakens = t.HeroAwaken.ToDictionary(r => r.Step);
            HeroTrainings = t.HeroTraining.ToList();
            HeroTrainingCosts = t.HeroTrainingCost.ToDictionary(r => r.Level);
            EquipLevels = t.EquipLevel.ToDictionary(r => r.Grade + "|" + r.Level);
            EquipMerges = t.EquipMerge.ToDictionary(r => r.FromGrade);
            MinionLevels = t.MinionLevel.GroupBy(r => r.Grade).ToDictionary(g => g.Key, g => g.ToDictionary(r => r.Level));
            Talents = t.Talent.OrderBy(r => r.Order).ToList();
            ShopProducts = t.ShopProduct.OrderBy(r => r.Order).ToList();
            AdPlacements = t.AdPlacement.ToDictionary(r => r.Key);
            Missions = t.Mission.ToList();
            LuckyWheels = t.LuckyWheel.GroupBy(r => r.WheelKey).ToDictionary(g => g.Key, g => g.OrderBy(r => r.Slot).ToList());
            LuckyWheelBonuses = t.LuckyWheelBonus.GroupBy(r => r.WheelKey).ToDictionary(g => g.Key, g => g.OrderBy(r => r.SpinCount).ToList());

            Loc = new Dictionary<string, string>();
            foreach (var l in t.Localization) Loc[l.Key] = l.Ko;
        }

        // ------------------------------------------------------------------ helpers

        static Dictionary<string, List<TRow>> Group<TRow>(IEnumerable<TRow> rows, Func<TRow, string> key)
        {
            var d = new Dictionary<string, List<TRow>>();
            foreach (var r in rows)
            {
                var k = key(r);
                if (!d.TryGetValue(k, out var l)) d[k] = l = new List<TRow>();
                l.Add(r);
            }
            return d;
        }

        public static Vector2 ParseVec(string s)
        {
            if (string.IsNullOrEmpty(s)) return Vector2.zero;
            var p = s.Trim().Trim('(', ')').Split(',');
            return new Vector2(F(p[0]), p.Length > 1 ? F(p[1]) : 0f);
        }

        static Vector2[] ParseVecList(string[] parts)
        {
            // xlsx2json 이 "(-2.6, 1.4), (2.6, 1.4)" 를 쉼표로 나눠 "(-2.6" "1.4)" 처럼 쪼개 놓으므로 다시 짝짓는다.
            var nums = new List<float>();
            foreach (var p in parts) nums.Add(F(p.Trim().Trim('(', ')')));
            var v = new Vector2[nums.Count / 2];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector2(nums[i * 2], nums[i * 2 + 1]);
            return v;
        }

        static float F(string s) => float.Parse(s.Trim(), CultureInfo.InvariantCulture);

        public static string Text(string key, string fallback = null)
        {
            if (!string.IsNullOrEmpty(key) && Loc != null && Loc.TryGetValue(key, out var v)) return v;
            return fallback ?? key ?? "";
        }

        public static string UnitName(string unitKey) =>
            Units.TryGetValue(unitKey, out var u) ? Text(u.NameKey, unitKey) : unitKey;

        public static string ItemName(string itemKey)
        {
            switch (itemKey)
            {
                case "Gold": return "골드";
                case "Gem": return "보석";
                case "Stamina": return "스태미나";
                case "RunCoin": return "양털";
            }
            return Items.TryGetValue(itemKey, out var it) ? Text(it.NameKey, itemKey) : itemKey;
        }

        public static int RuleInt(string key, int def = 0) => Rules.TryGetValue(key, out var r) ? r.IntValue : def;
        public static float RuleFloat(string key, float def = 0f) => Rules.TryGetValue(key, out var r) ? r.FloatValue : def;
        public static string RuleStr(string key, string def = "") => Rules.TryGetValue(key, out var r) && !string.IsNullOrEmpty(r.StrValue) ? r.StrValue : def;

        public static float[] RuleFloatList(string key, float scale)
        {
            var s = RuleStr(key);
            if (string.IsNullOrEmpty(s)) return new float[0];
            return s.Split(',').Select(x => F(x) / scale).ToArray();
        }

        public static int EventRuleInt(string key, int def = 0) => EventRules.TryGetValue(key, out var r) ? r.IntValue : def;

        public static StageDayRow StageDay(string stageKey, int day) =>
            StageDays.TryGetValue(stageKey + "|" + day, out var r) ? r : null;

        public static HeroAbilityLevelRow AbilityLevel(string abilityKey, int level)
        {
            HeroAbilityLevelRow best = null;
            foreach (var r in T.HeroAbilityLevel)
                if (r.AbilityKey == abilityKey && r.Level <= level && (best == null || r.Level > best.Level)) best = r;
            return best;
        }

        // Only used at save boundaries. The retired IDs are absent from all live tables.
        public static readonly (string oldUnit, string unit, string oldTag, string tag)[] RetiredMinions =
        {
            ("20001_SwordSheep", "10201_SwordLam", "Sword", "SwordLam"),
            ("20002_BowSheep", "10102_BowLam", "Bow", "BowLam"),
            ("20004_MedicSheep", "10104_MedicLam", "Medic", "MedicLam"),
            ("20005_MageSheep", "10103_WizLam", "Mage", "WizLam"),
        };

        public static string CurrentMinionKey(string key)
        {
            foreach (var entry in RetiredMinions) if (entry.oldUnit == key) return entry.unit;
            return key;
        }

        public static string CurrentMinionTag(string tag)
        {
            foreach (var entry in RetiredMinions) if (entry.oldTag == tag) return entry.tag;
            return tag;
        }

        public static MinionTypeRow MinionTypeOf(string unitKey) =>
            MinionTypeByUnit.TryGetValue(unitKey, out var m) ? m : null;

        /// <summary>램 등급 순서 (v0.8) — 일반 · 희귀 · 영웅 · 전설 · 신화.</summary>
        public static readonly string[] LamGrades = { "Common", "Rare", "Epic", "Legendary", "Mythic" };

        /// <summary>새 계정 기본 편성 (v0.8) — 기술 트리가 있는 일반 램 5종.</summary>
        public static readonly string[] DefaultDeck = { "10201_SwordLam", "10102_BowLam", "10103_WizLam", "10104_MedicLam", "20003_GunSheep" };

        public static string LamGrade(string unitKey) =>
            MinionTypeOf(unitKey) is MinionTypeRow m && !string.IsNullOrEmpty(m.Grade) ? m.Grade : "Common";

        public static int LamGradeIndex(string unitKey) => Math.Max(0, Array.IndexOf(LamGrades, LamGrade(unitKey)));

        public static MinionLevelRow LamLevelRow(string unitKey, int level) =>
            MinionLevels.TryGetValue(LamGrade(unitKey), out var g) && g.TryGetValue(level, out var r) ? r : null;

        public static int LamMaxLevel(string unitKey) =>
            MinionLevels.TryGetValue(LamGrade(unitKey), out var g) && g.Count > 0 ? g.Keys.Max() : 1;

        public static int SellValue(int star) => MinionStars.TryGetValue(star, out var s) ? s.SellValue : 0;

        public static List<RewardRow> RewardGroup(string key) =>
            key != null && Rewards.TryGetValue(key, out var l) ? l : new List<RewardRow>();
    }
}
