using System.Collections.Generic;
using System.Linq;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    public enum SummonOutcome { Placed, Merged, Overflow }

    public struct MergeInfo
    {
        public int ResultSlot;
        public RunMinion Result;
        public int[] FromSlots;
    }

    /// <summary>
    /// 미니언 배치판. 맵에 표시한 모든 배치 칸을 쓴다. 자동 배치는 기본 칸부터 채운다.
    /// 같은 타입 · 같은 성급 (1성 3마리, 2~4성 2마리) → 자동 머지 (연쇄 허용), 결과는 재료 중 영웅에 가장 가까운 칸.
    /// </summary>
    public class MinionBoard
    {
        public readonly RunMinion[] Slots;     // 맵 칸 인덱스 기준
        public readonly int[] Order;           // 기본 칸부터 추가 칸까지의 배치 순서
        public readonly int SlotCount;
        int _uid;

        public MinionBoard(BattleMapInfo map)
        {
            Slots = new RunMinion[map.Slots.Length];
            Order = map.SlotOrder;
            SlotCount = Order.Length;
        }

        public IEnumerable<RunMinion> All()
        {
            foreach (var i in Order) if (Slots[i] != null) yield return Slots[i];
        }

        public int Count => All().Count();
        public bool CanStarUp => All().Any(m => m.Star < 5);
        public bool IsUsable(int slot) => System.Array.IndexOf(Order, slot) >= 0;
        public int Rank(int slot) => System.Array.IndexOf(Order, slot);

        public int FirstEmpty()
        {
            if (Count >= SlotCount) return -1;
            foreach (var i in Order) if (Slots[i] == null) return i;
            return -1;
        }

        public int SlotOf(RunMinion m) => System.Array.IndexOf(Slots, m);

        public RunMinion Create(string unitKey, int star)
        {
            var def = DB.Units[unitKey];
            return new RunMinion { Uid = ++_uid, UnitKey = unitKey, Def = def, Type = DB.MinionTypeOf(unitKey), Star = UnityEngine.Mathf.Clamp(star, 1, 5) };
        }

        /// <summary>새 미니언을 배치한다. 편성 한도에 도달하면 필요한 수의 같은 성급 램과 바로 머지, 그것도 안 되면 Overflow.</summary>
        public SummonOutcome Summon(RunMinion m, List<MergeInfo> merges, out int slot)
        {
            int before = merges.Count;
            slot = FirstEmpty();
            if (slot >= 0)
            {
                Slots[slot] = m;
                ResolveMerges(merges);
                if (merges.Count > before) slot = merges[merges.Count - 1].ResultSlot;
                return merges.Count > before ? SummonOutcome.Merged : SummonOutcome.Placed;
            }
            if (m.Star < 5)
            {
                int need = MergeNeeded(m.Star) - 1;
                var same = Order.Where(i => Slots[i] != null && Slots[i].UnitKey == m.UnitKey && Slots[i].Star == m.Star).Take(need).ToArray();
                if (need > 0 && same.Length == need)
                {
                    var res = Create(m.UnitKey, m.Star + 1);
                    Slots[same[0]] = res;
                    for (int i = 1; i < same.Length; i++) Slots[same[i]] = null;
                    merges.Add(new MergeInfo { ResultSlot = same[0], Result = res, FromSlots = same });
                    ResolveMerges(merges);
                    slot = merges[merges.Count - 1].ResultSlot;
                    return SummonOutcome.Merged;
                }
            }
            return SummonOutcome.Overflow;
        }

        /// <summary>머지 가능한 조합을 모두 머지 (낮은 순서부터, 연쇄 허용).</summary>
        public void ResolveMerges(List<MergeInfo> merges)
        {
            bool changed = true;
            while (changed)
            {
                changed = false;
                var groups = Order.Where(i => Slots[i] != null && Slots[i].Star < 5)
                                  .GroupBy(i => Slots[i].UnitKey + "|" + Slots[i].Star);
                foreach (var g in groups)
                {
                    var slots = g.ToList();   // Order 순서 유지 → 앞이 영웅에 가까운 칸
                    int need = MergeNeeded(Slots[slots[0]].Star);
                    if (slots.Count < need) continue;
                    var mats = slots.Take(need).ToArray();
                    var src = Slots[mats[0]];
                    var res = Create(src.UnitKey, src.Star + 1);
                    foreach (var s in mats) Slots[s] = null;
                    Slots[mats[0]] = res;
                    merges.Add(new MergeInfo { ResultSlot = mats[0], Result = res, FromSlots = mats });
                    changed = true;
                    break;
                }
            }
        }

        /// <summary>런 이어하기 — 저장된 미니언을 그 칸에 그대로 놓는다 (머지 검사 없음).</summary>
        public void Restore(int slot, RunMinion m)
        {
            Slots[slot] = m;
            _uid = System.Math.Max(_uid, m.Uid);
        }

        /// <summary>칸의 미니언을 판매하고 양털 환산값을 돌려준다.</summary>
        public int Sell(int slot)
        {
            var m = Slots[slot];
            if (m == null) return 0;
            Slots[slot] = null;
            return DB.SellValue(m.Star);
        }

        public void Replace(int slot, RunMinion m, List<MergeInfo> merges)
        {
            Slots[slot] = m;
            ResolveMerges(merges);
        }

        // 같은 성급이면 배치 순서가 빠른 쪽이 먼저다. 공방의 예고와 실제 구매에서 같은 대상을 사용한다.
        public RunMinion PromotionTarget => All().Where(m => m.Star < 5).OrderByDescending(m => m.Star).FirstOrDefault();

        public RunMinion StarUpHighest(List<MergeInfo> merges)
        {
            var best = PromotionTarget;
            if (best == null) return null;
            int bestSlot = SlotOf(best);
            var up = Create(best.UnitKey, best.Star + 1);
            Slots[bestSlot] = up;
            ResolveMerges(merges);
            return up;
        }

        /// <summary>같은 성급 머지 진행 (보유 / 필요) — 미니언 정보 팝업용.</summary>
        public int SameCount(RunMinion m)
        {
            int count = 0;
            foreach (int slot in Order)
            {
                var other = Slots[slot];
                if (other != null && other.UnitKey == m.UnitKey && other.Star == m.Star) count++;
            }
            return count;
        }

        public static int MergeNeeded(int star) => star >= 5 ? 0 :
            DB.MinionStars.TryGetValue(star, out var row) && row.MergeNeed > 0 ? row.MergeNeed : 3;
    }
}
