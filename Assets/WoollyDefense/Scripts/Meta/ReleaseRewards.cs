using System;
using System.Linq;
using System.Collections.Generic;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    public static partial class Outgame
    {
        public static int WelcomeGems => DB.RuleInt("WelcomeMailGems", 1800);
        public static bool HasMail => P.OfferwallMail > 0 || !P.WelcomeClaimed || P.PendingTrainingGold > 0 || P.PendingTalentGems > 0
            || P.DeferredRewards.Count > 0;

        public static List<RewardLine> ClaimDeferredRewards()
        {
            var paid = new List<RewardLine>();
            var pending = P.DeferredRewards;
            if (pending.Count == 0) return paid;
            string before = SaveEnabled ? UnityEngine.JsonUtility.ToJson(P) : null;
            P.DeferredRewards = new List<KV>();
            foreach (var entry in pending)
            {
                var line = new RewardLine { Key = entry.K, Amount = entry.V };
                CreditReward(line); // 남은 수량만 새 목록에 보관
                if (line.Amount > 0) paid.Add(line);
            }
            if (paid.Count == 0) return paid;
            if (!TrySave())
            {
                UnityEngine.JsonUtility.FromJsonOverwrite(before, P);
                paid.Clear();
                return paid;
            }
            Changed?.Invoke();
            return paid;
        }

        public static bool ClaimWelcome()
        {
            int amount = WelcomeGems;
            if (P.WelcomeClaimed || amount <= 0 || P.Gem > CurrencyCap - amount) return false;
            P.WelcomeClaimed = true;
            P.Gem += amount;
            if (!TrySave())
            {
                P.Gem -= amount;
                P.WelcomeClaimed = false;
                return false;
            }
            Changed?.Invoke();
            return true;
        }

        // 최고 단계 한 벌을 제외한 실제 누적 훈련비와 폐지된 재기 특성 투자분.
        // 보유 한도에 걸리는 잔액은 우편함에 남긴다.
        static void MigrateTraining()
        {
            if (P.SharedTrainingMigrated) return;
            long Merge(Func<HeroSave, int> read, out int shared)
            {
                var levels = P.Heroes.Select(read).OrderByDescending(v => v).ToArray();
                shared = levels.FirstOrDefault();
                long refund = 0;
                foreach (int level in levels.Skip(1))
                    foreach (var row in DB.HeroTrainingCosts.Values)
                        if (row.Level <= level) refund += row.GoldCost;
                return refund;
            }
            P.PendingTrainingGold = Merge(h => h.TrainHp, out P.SharedHp)
                + Merge(h => h.TrainAtk, out P.SharedAtk) + Merge(h => h.TrainCrit, out P.SharedCrit);
            foreach (var h in P.Heroes) h.TrainHp = h.TrainAtk = h.TrainCrit = 0;
            int retired = Math.Min(5, TalentLevel("TL_ReviveBarricade"));
            for (int i = 0; i < retired; i++) P.PendingTalentGems += (long)Math.Round(50 * Math.Pow(1.5, i));
            P.Talents.RemoveAll(v => v.K == "TL_ReviveBarricade");
            P.SharedTrainingMigrated = true;
            PayRefund(false);
        }

        public static bool ClaimRefund() => PayRefund(true);

        static bool PayRefund(bool save)
        {
            long gold = Math.Min(P.PendingTrainingGold, Math.Max(0, CurrencyCap - P.Gold));
            long gem = Math.Min(P.PendingTalentGems, Math.Max(0, CurrencyCap - P.Gem));
            if (gold + gem <= 0) return false;
            P.Gold += gold;
            P.Gem += gem;
            P.PendingTrainingGold -= gold;
            P.PendingTalentGems -= gem;
            if (!save) return true;
            if (!TrySave())
            {
                P.Gold -= gold;
                P.Gem -= gem;
                P.PendingTrainingGold += gold;
                P.PendingTalentGems += gem;
                return false;
            }
            Changed?.Invoke();
            return true;
        }

        // 정산 중에는 별도로 저장하지 않는다. 첫 클리어와 영웅 합류를 한 번에 저장한다.
        static string RecruitStageHero(string stage)
        {
            var u = DB.HeroUnlocks.Values.FirstOrDefault(r => r.UnlockType == "StageClear" && r.ConditionKey == stage);
            if (u == null || !CanUnlockHero(u.HeroKey, out _)) return null;
            if (!Spend(new[] { (u.MaterialKey, (long)u.MaterialValue) })) return null;
            GetHero(u.HeroKey).Unlocked = true;
            return u.HeroKey;
        }

        public static bool MissingRecruit(string shard)
        {
            if (string.IsNullOrEmpty(shard) || !shard.StartsWith("HeroShard_", StringComparison.Ordinal)) return false;
            string key = shard.Substring(10);
            return DB.HeroUnlocks.TryGetValue(key, out var u) && u.UnlockType == "Gacha" && GetHero(key)?.Unlocked == false;
        }

        public static bool HeroGuarantee => !P.FirstHeroTenUsed && DB.Heroes.Any(h => MissingRecruit(HeroShardKey(h.Key)));

        static bool RecruitFromDraw(GachaItem item)
        {
            if (!MissingRecruit(item.Key) || (item.Grade != "Epic" && item.Grade != "Legendary")) return false;
            GetHero(item.Key.Substring(10)).Unlocked = true;
            item.IsNew = true;
            item.RewardType = "Hero";
            item.Amount = 1;
            return true;
        }
    }
}
