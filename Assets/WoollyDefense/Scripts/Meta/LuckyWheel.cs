using System;
using System.Collections.Generic;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    /// <summary>돌림판을 한 번 돌린 결과 — 보상은 '받을 보상'으로 저장된 상태 (멈춘 뒤 LuckyWheel.ClaimPending 으로 지급).</summary>
    public sealed class WheelSpin
    {
        public LuckyWheelRow Slot;
        /// <summary>Slots() 안의 순서 (0 = 12시 칸).</summary>
        public int Index;
        public bool Free;
        /// <summary>이번 회전까지 오늘 돌린 횟수.</summary>
        public int SpunToday;
        public RewardLine Reward;
        /// <summary>이번 회전으로 채운 하루 누적 보상 (LuckyWheelBonus).</summary>
        public readonly List<RewardLine> Bonus = new List<RewardLine>();
    }

    /// <summary>
    /// 행운의 돌림판 (v0.9 · Shop.xlsx LuckyWheel · LuckyWheelBonus) — 하루 무료 (GameRule LuckyWheelFreePerDay) 를 쓰면
    /// 광고 (AdPlacement AD_Wheel 하루 제한) 로 더 돌린다. 칸은 Weight 비중으로 뽑고, 오늘 돌린 횟수가 SpinCount 에 닿으면 누적 보상도 준다.
    /// 횟수는 자정에 초기화되는 DailyCounts 에 둔다.
    /// 뽑힌 보상은 돌리는 순간 '받을 보상'(Counters WHEEL_PENDING:키) 으로 저장하고, 돌림판이 멈추면 ClaimPending 으로 지급한다
    /// (돌아가는 동안 위쪽 재화가 먼저 올라 결과가 보이지 않게). 도중에 앱이 꺼지면 다음 실행 때 Outgame.Load 가 지급한다.
    /// </summary>
    public static class LuckyWheel
    {
        public const string Daily = "LW_Daily";
        public const string AdKey = "AD_Wheel";

        /// <summary>칸 뽑기 난수 — 테스트에서 시드를 바꿔 끼울 수 있다. 시드는 Guid 로 (Outgame.Rnd 와 같은 ms 에 만들어져도 수열이 겹치지 않게).</summary>
        public static Rng Rnd = new Rng(Guid.NewGuid().GetHashCode());

        static readonly List<LuckyWheelRow> NoSlots = new List<LuckyWheelRow>();
        static readonly List<LuckyWheelBonusRow> NoBonus = new List<LuckyWheelBonusRow>();

        public static List<LuckyWheelRow> Slots(string wheel = Daily) =>
            DB.LuckyWheels != null && DB.LuckyWheels.TryGetValue(wheel, out var l) ? l : NoSlots;

        public static List<LuckyWheelBonusRow> Bonuses(string wheel = Daily) =>
            DB.LuckyWheelBonuses != null && DB.LuckyWheelBonuses.TryGetValue(wheel, out var l) ? l : NoBonus;

        public static bool Available(string wheel = Daily) => Slots(wheel).Count > 0;

        public static int FreePerDay => Math.Max(0, DB.RuleInt("LuckyWheelFreePerDay", 1));

        static string FreeKey(string wheel) => "WHEEL_FREE:" + wheel;
        static string SpinKey(string wheel) => "WHEEL_SPIN:" + wheel;
        const string PendingPrefix = "WHEEL_PENDING:";

        /// <summary>돌렸지만 아직 지급하지 않은 보상이 있는지.</summary>
        public static bool HasPending
        {
            get
            {
                if (Outgame.P == null) return false;
                foreach (var kv in Outgame.P.Counters) if (kv.K.StartsWith(PendingPrefix) && kv.V > 0) return true;
                return false;
            }
        }

        /// <summary>받을 보상을 모두 지급한다 (저장은 부르는 쪽). 지급한 것이 있으면 true.</summary>
        public static bool ClaimPending() => ClaimPending(out _);

        public static bool ClaimPending(out List<RewardLine> rewards)
        {
            rewards = new List<RewardLine>();
            if (Outgame.P == null) return false;
            var list = Outgame.P.Counters.FindAll(kv => kv.K.StartsWith(PendingPrefix));
            if (list.Count == 0) return false;
            Outgame.P.Counters.RemoveAll(kv => kv.K.StartsWith(PendingPrefix));
            foreach (var kv in list)
            {
                if (kv.V <= 0) continue;
                var reward = new RewardLine { Key = kv.K.Substring(PendingPrefix.Length), Amount = kv.V };
                Outgame.CreditReward(reward);
                rewards.Add(reward);
            }
            return true;
        }

        static void AddPending(string key, long amount) => PlayerProfile.Add(Outgame.P.Counters, PendingPrefix + key, amount);

        public static int FreeLeft(string wheel = Daily) => Math.Max(0, FreePerDay - (int)Outgame.DailyCount(FreeKey(wheel)));

        public static bool HasFree(string wheel = Daily) => Available(wheel) && FreeLeft(wheel) > 0;

        public static int SpunToday(string wheel = Daily) => (int)Outgame.DailyCount(SpinKey(wheel));

        /// <summary>광고 회전 하루 제한 (0 = 제한 없음).</summary>
        public static int AdLimit => Ads.Row(AdKey)?.DailyLimit ?? 0;

        public static int AdLeft => AdLimit <= 0 ? int.MaxValue : Math.Max(0, AdLimit - (int)Ads.ShownToday(AdKey));

        /// <summary>오늘 돌릴 수 있는 최대 횟수 (광고 제한이 없으면 무료 횟수만).</summary>
        public static int MaxSpinsToday => FreePerDay + Math.Max(0, AdLimit);

        /// <summary>이 칸이 나올 확률 (0 ~ 1).</summary>
        public static float Chance(LuckyWheelRow slot)
        {
            float total = 0f;
            foreach (var r in Slots(slot.WheelKey)) total += Math.Max(0, r.Weight);
            return total > 0f ? Math.Max(0, slot.Weight) / total : 0f;
        }

        /// <summary>무료로 돌린다. 무료가 없으면 null.</summary>
        public static WheelSpin SpinFree(string wheel = Daily)
        {
            if (!HasFree(wheel)) return null;
            PlayerProfile.Add(Outgame.P.DailyCounts, FreeKey(wheel), 1);
            var spin = Spin(wheel, true);
            Outgame.Commit();
            return spin;
        }

        /// <summary>광고를 끝까지 보면 돌린다 (Ads.ShowRewarded 가 하루 제한 · 쿨타임 · 저장을 맡는다).</summary>
        public static void SpinWithAd(Action<WheelSpin> done, Action<string> fail, string wheel = Daily)
        {
            if (!Available(wheel)) { fail?.Invoke("돌림판을 불러오지 못했습니다"); return; }
            Ads.ShowRewarded(AdKey, () => done?.Invoke(Spin(wheel, false)), fail);
        }

        static WheelSpin Spin(string wheel, bool free)
        {
            var slots = Slots(wheel);
            var pick = Rnd.Weighted(slots, r => r.Weight);
            var spin = new WheelSpin
            {
                Slot = pick,
                Index = slots.IndexOf(pick),
                Free = free,
                Reward = new RewardLine { Key = pick.RewardKey, Amount = pick.RewardValue, Type = pick.RewardType },
            };
            AddPending(pick.RewardKey, pick.RewardValue);
            PlayerProfile.Add(Outgame.P.DailyCounts, SpinKey(wheel), 1);
            spin.SpunToday = SpunToday(wheel);
            foreach (var b in Bonuses(wheel))
            {
                if (b.SpinCount != spin.SpunToday) continue;
                AddPending(b.RewardKey, b.RewardValue);
                spin.Bonus.Add(new RewardLine { Key = b.RewardKey, Amount = b.RewardValue, Type = b.RewardType });
            }
            return spin;
        }
    }
}
