using System;
using System.Collections.Generic;
using System.Linq;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    public static partial class Outgame
    {
        public sealed class SalvagePlan
        {
            internal readonly List<(int uid, string key)> Targets = new List<(int, string)>();
            internal readonly Dictionary<string, long> Totals = new Dictionary<string, long>();
            internal readonly HashSet<EquipGrade> Grades;
            internal SalvagePlan(IEnumerable<EquipGrade> grades) { Grades = new HashSet<EquipGrade>(grades); }

            public int Count => Targets.Count;
            public IReadOnlyDictionary<string, long> Scrolls => Totals;
            public IEnumerable<IGrouping<string, int>> Groups => Targets.GroupBy(t => t.key, t => t.uid);
        }

        // 등급을 고르기 전에 전체 보관함에서 종류별 최고 장비를 정한다.
        // 같은 등급이면 장착·강화한 장비를 먼저 남기고, 어느 경우든 사용 중인 장비는 소모하지 않는다.
        public static SalvagePlan PreviewSalvage(IEnumerable<EquipGrade> grades)
        {
            var plan = new SalvagePlan(grades);
            foreach (var family in P.Equips.GroupBy(e => Row(e).FamilyKey))
            {
                var keep = family.OrderByDescending(e => GradeUtil.Parse(Row(e).GradeType))
                    .ThenByDescending(IsEquipped).ThenByDescending(e => e.Level).ThenBy(e => e.Uid).First();
                foreach (var e in family)
                {
                    if (e == keep || e.Level != 1 || IsEquipped(e)) continue;
                    var row = Row(e);
                    if (!plan.Grades.Contains(GradeUtil.Parse(row.GradeType))) continue;
                    int amount = DB.RuleInt("SalvageScroll_" + row.GradeType);
                    string key = EquipScrollKey(row);
                    if (amount <= 0 || !DB.Items.ContainsKey(key)) continue;
                    plan.Targets.Add((e.Uid, e.Key));
                    plan.Totals.TryGetValue(key, out long current);
                    plan.Totals[key] = current + amount;
                }
            }
            return plan;
        }

        public static bool TrySalvage(SalvagePlan preview, out string error)
        {
            error = "장비가 바뀌었습니다. 분해 목록을 다시 확인하세요.";
            if (preview == null || preview.Count == 0) return false;
            var plan = PreviewSalvage(preview.Grades);
            if (!plan.Targets.SequenceEqual(preview.Targets) || !plan.Totals.OrderBy(x => x.Key)
                    .SequenceEqual(preview.Totals.OrderBy(x => x.Key))) return false;
            var ids = new HashSet<int>(plan.Targets.Select(t => t.uid));
            if (ids.Count != plan.Count || P.Equips.Count(e => ids.Contains(e.Uid)) != plan.Count) return false;
            foreach (var pair in plan.Totals)
            {
                long cap = HoldingLimit(pair.Key);
                if (cap <= 0 || pair.Value <= cap - Count(pair.Key)) continue;
                error = DB.ItemName(pair.Key) + " 보관 한도를 초과합니다.";
                return false;
            }

            // 보관함과 재료를 한 번에 저장한다. 실패 시 화면이 참조하는 기존 객체까지 그대로 보존한다.
            var equips = P.Equips;
            var items = P.Items;
            P.Equips = equips.Where(e => !ids.Contains(e.Uid)).ToList();
            P.Items = items.Select(x => new KV { K = x.K, V = x.V }).ToList();
            foreach (var pair in plan.Totals) Grant(pair.Key, pair.Value);
            if (!TrySave())
            {
                P.Equips = equips;
                P.Items = items;
                error = "저장하지 못해 장비와 주문서를 원래대로 돌렸습니다.";
                return false;
            }
            error = null;
            Changed?.Invoke();
            return true;
        }
    }
}
