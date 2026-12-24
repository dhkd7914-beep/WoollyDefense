using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    public static partial class Outgame
    {
        static bool ValidWish(EquipSlot slot, string family) =>
            !string.IsNullOrEmpty(family) &&
            DB.EquipByFamilyGrade.TryGetValue(family + "|Epic", out var row) && SlotOf(row) == slot;

        static void NormalizeEquipWishes()
        {
            if (P.EquipWishes == null || P.EquipWishes.Length != SlotOrder.Length)
                System.Array.Resize(ref P.EquipWishes, SlotOrder.Length);
            foreach (var slot in SlotOrder)
                if (!ValidWish(slot, P.EquipWishes[(int)slot])) P.EquipWishes[(int)slot] = null;
        }

        public static string EquipWish(EquipSlot slot) => P.EquipWishes[(int)slot];

        // 같은 부위에서 하나만 선택한다. 적용에 실패하면 추첨도 직전 설정을 그대로 사용한다.
        public static bool SetEquipWish(EquipSlot slot, string family)
        {
            if ((uint)slot >= SlotOrder.Length || (!string.IsNullOrEmpty(family) && !ValidWish(slot, family))) return false;
            string previous = EquipWish(slot);
            if (string.IsNullOrEmpty(family)) family = null;
            if (previous == family) return true;
            P.EquipWishes[(int)slot] = family;
            if (!TrySave())
            {
                P.EquipWishes[(int)slot] = previous;
                return false;
            }
            Changed?.Invoke();
            return true;
        }

        // 등급 결정 후에만 적용. 네 장비의 합 2500을 유지한다 (625×4 → 1000 + 500×3).
        // 일반, 10회 마지막, 전설 보장, 확률 안내가 같은 함수를 쓴다.
        public static int DrawWeight(EquipGachaRow row)
        {
            if (row.GroupKey != EquipmentGroup || row.RewardType != "Equip" ||
                !DB.Equips.TryGetValue(row.RewardKey, out var gear)) return row.RewardRate;
            string wish = EquipWish(SlotOf(gear));
            if (string.IsNullOrEmpty(wish)) return row.RewardRate;
            return row.RewardRate * (gear.FamilyKey == wish ? 8 : 4) / 5;
        }
    }
}
