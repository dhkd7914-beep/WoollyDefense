using System;
using System.Collections.Generic;
using System.Linq;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    /// <summary>로비 UI 전용 보조 함수 — 빨간 점 판정 · 미리보기 계산 · 개발용 치트.</summary>
    public static partial class Outgame
    {
        // ------------------------------------------------------------------ 조회

        public static StageRow LobbyStage =>
            P != null && DB.Stages.TryGetValue(P.SelectedStage, out var s) ? s : DB.StageList[0];

        public static string LobbyStageTheme(StageRow s)
        {
            if (s == null || string.IsNullOrEmpty(s.BgPath)) return "Meadow";
            int i = s.BgPath.LastIndexOf('/');
            return i >= 0 ? s.BgPath.Substring(i + 1) : s.BgPath;
        }

        public static List<RewardLine> LobbyRewardPreview(string groupKey) =>
            DB.RewardGroup(groupKey).Select(r => new RewardLine { Key = r.ContentKey, Amount = r.Amount, Type = r.ContentType }).ToList();

        /// <summary>장비 행 + 레벨로 메인 옵션 값 계산 (다음 등급 미리보기용).</summary>
        public static float LobbyMainValue(EquipRow r, int level, int i = 0)
        {
            if (r == null || i >= r.MainOptionValues.Length) return 0f;
            float bonus = DB.EquipLevels.TryGetValue(r.GradeType + "|" + level, out var lv) ? lv.MainBonus / 10000f : 0f;
            return r.MainOptionValues[i] * (1f + bonus);
        }

        /// <summary>영웅 레벨을 잠시 바꿔 전투력을 계산 (레벨업 미리보기).</summary>
        public static int LobbyPowerIfLevel(HeroSave h, int level)
        {
            int old = h.Level;
            h.Level = level;
            int p = Power();
            h.Level = old;
            return p;
        }

        /// <summary>장비를 모두 뺐을 때의 전투력 (장비 기여도 표시용).</summary>
        public static int LobbyPowerWithoutEquips()
        {
            var old = P.Equipped;
            P.Equipped = new int[4];
            int p = Power();
            P.Equipped = old;
            return p;
        }

        public static int LobbyMergeNeed(EquipSave e)
        {
            var rule = MergeRule(e);
            return rule != null ? rule.NeedSameCount : 0;
        }

        /// <summary>장착하지 않은 같은 장비가 머지 개수만큼 있고 골드도 충분한 장비 키.</summary>
        public static List<string> LobbyMergeableKeys()
        {
            var list = new List<string>();
            foreach (var g in P.Equips.Where(e => !IsEquipped(e)).GroupBy(e => e.Key))
            {
                var first = g.First();
                var rule = MergeRule(first);
                if (rule == null || g.Count() < rule.NeedSameCount || P.Gold < rule.GoldCost) continue;
                if (!DB.EquipByFamilyGrade.ContainsKey(Row(first).FamilyKey + "|" + rule.ToGrade)) continue;
                list.Add(g.Key);
            }
            return list;
        }

        public static bool LobbySlotFillable(EquipSlot s) =>
            SlotUnlocked(s) && Equipped(s) == null && P.Equips.Any(e => SlotOf(Row(e)) == s);

        // ------------------------------------------------------------------ 빨간 점

        public static bool LobbyChestDot => DB.StageList.Any(s => StageUnlocked(s) && ChestReady(s));
        /// <summary>모험 탭 빨간 점 — 생존 상자 또는 받을 수 있는 미션.</summary>
        public static bool LobbyAdventureDot => LobbyChestDot || AnyMissionClaimable();

        public static bool LobbyGrowthDot
        {
            get
            {
                var h = CurrentHero;
                if (h != null && (CanLevelUpHero(h) || CanAwaken(h))) return true;
                return DB.Heroes.Any(x => CanUnlockHero(x.Key, out _));
            }
        }

        public static bool LobbyEquipDot => LobbyMergeableKeys().Count > 0 || SlotOrder.Any(LobbySlotFillable);
        public static bool LobbyHeroDot => LobbyGrowthDot || LobbyEquipDot;
        public static bool LobbyMinionDot => DB.MinionTypes.Any(m => CanLevelUpMinion(m.MinionKey));
        public static bool LobbyTalentOpen => DB.Talents.Any(TalentOpen);
        public static int LobbyTalentFirstLevel => DB.Talents.Count > 0 ? DB.Talents.Min(t => t.RequireAccountLevel) : 1;
        public static bool LobbyTalentDot => DB.Talents.Any(CanTalent);
        public static bool LobbyShopDot => DB.ShopProducts.Any(p => p.CostType == "Free" && CanBuy(p, out _));

        // ------------------------------------------------------------------ 개발용 치트 (메뉴 → 개발용)

        /// <summary>메뉴에 개발용 치트를 보일지 — 스토어용 빌드(WOOLLY_STORE 정의, AndroidSetup.BuildAab)에서는 숨긴다.
        /// 에디터 · 테스트 APK · Windows QA 빌드에서는 보인다 (QA 봇이 쓴다).</summary>
#if WOOLLY_STORE
        public static bool LobbyDevCheats => false;
#else
        public static bool LobbyDevCheats => true;
#endif

        public static void LobbyCheatGrant(string key, long amount)
        {
            Grant(key, amount);
            Commit();
        }

        public static void LobbyCheatMaterials()
        {
            Grant("HeroScroll", 200);
            foreach (var s in SlotOrder) Grant(DB.EquipSlots.TryGetValue(s.ToString(), out var info) ? info.LevelUpMaterial : "EquipScroll_" + s, 50);
            foreach (var h in DB.Heroes) Grant(HeroShardKey(h.Key), 50);
            foreach (var m in DB.MinionTypes) Grant(MinionCardKey(m.MinionKey), 50);
            Grant("ChestKey_Normal", 10);
            Grant("ChestKey_Premium", 10);
            Commit();
        }

        public static void LobbyCheatEquips()
        {
            foreach (var fam in DB.EquipFamilies)
            {
                if (DB.EquipByFamilyGrade.TryGetValue(fam + "|Common", out var c))
                    for (int i = 0; i < 3; i++) AddEquip(c.Key);
                if (DB.EquipByFamilyGrade.TryGetValue(fam + "|Rare", out var r)) AddEquip(r.Key);
            }
            if (DB.EquipByFamilyGrade.TryGetValue("F_W01|Epic", out var ep)) AddEquip(ep.Key);
            if (DB.EquipByFamilyGrade.TryGetValue("F_A01|Legendary", out var lg)) AddEquip(lg.Key);
            Commit();
        }

        public static void LobbyCheatAccountExp(int exp)
        {
            AddAccountExp(exp);
            Commit();
        }

        public static void LobbyCheatClearStages()
        {
            foreach (var s in DB.StageList)
            {
                var ss = StageSave(s.Key);
                ss.Cleared = true;
                ss.ClearCount = Math.Max(1, ss.ClearCount);
                ss.BestDay = Math.Max(ss.BestDay, s.TotalDays);
            }
            Commit();
        }
    }
}
