using System;
using System.Collections.Generic;
using System.Linq;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    /// <summary>트리에서 한 카드(노드)의 상태 — 기술 트리 화면 · 선택지 카드 표시용.</summary>
    public enum NodeState { Owned, Available, Locked }

    /// <summary>
    /// 선택지 트리 (선행 → 후행). Choice.xlsx 의 Family · Tier · RequireChoices · RequireAnyChoices · ExcludeChoices ·
    /// RequireOnField · RequireMinStar · ReplaceSkills 로 판정한다.
    /// '고른 기록'(RunState.ChoicePicks)이 선행 조건이므로, 교체로 기술이 사라져도 다음 단계는 계속 열린다.
    /// </summary>
    public static class ChoiceTree
    {
        static readonly string[] None = new string[0];
        static string[] L(string[] a) => a ?? None;

        public static bool Picked(RunState s, string key) => s.ChoicePicks.TryGetValue(key, out var n) && n > 0;

        /// <summary>선행 선택지가 있는 카드 — 고른 계열을 이어 가는 진짜 후속 카드.</summary>
        public static bool HasChoicePrereq(ChoiceRow c) => L(c.RequireChoices).Length > 0 || L(c.RequireAnyChoices).Length > 0;

        /// <summary>'이어지는 카드' 보장 슬롯 후보 — 선행 선택지 또는 특정 미니언을 요구하는 카드.</summary>
        public static bool IsFollowUp(ChoiceRow c) =>
            HasChoicePrereq(c) || (!string.IsNullOrEmpty(c.RequireOnField) && c.RequireOnField != "Any");

        public static int MaxStar(RunState s, string tag)
        {
            int best = 0;
            foreach (var m in s.Board.All())
                if (string.IsNullOrEmpty(tag) || tag == "Any" || m.Type.SkillTag == tag) best = Math.Max(best, m.Star);
            return best;
        }

        /// <summary>갈래로 막혔는지 — 이 카드가 막는 카드를 골랐거나, 고른 카드가 이 카드를 막음 (한쪽에만 적어도 서로 막힘).</summary>
        public static bool Excluded(RunState s, ChoiceRow c, out string by)
        {
            by = null;
            foreach (var k in L(c.ExcludeChoices))
                if (Picked(s, k)) { by = k; return true; }
            foreach (var kv in s.ChoicePicks)
                if (kv.Value > 0 && DB.Choices.TryGetValue(kv.Key, out var p) && Array.IndexOf(L(p.ExcludeChoices), c.Key) >= 0) { by = p.Key; return true; }
            return false;
        }

        /// <summary>
        /// 지금 이 카드가 나올 수 있는지 (선택지 단계 범위 제외). 안 되면 reason 에 한 줄 이유
        /// (선행 조건 · 필드 미니언 · 성급 · 영웅 타입 · 갈래 · 이미 고름).
        /// </summary>
        public static bool Eligible(RunState s, ChoiceRow c, out string reason)
        {
            reason = null;
            if (c.MaxPick > 0 && s.ChoicePicks.TryGetValue(c.Key, out var n) && n >= c.MaxPick) { reason = "이미 고름"; return false; }
            if (!string.IsNullOrEmpty(c.SkillKey) && s.RunSkills.Contains(c.SkillKey)) { reason = "이미 가짐"; return false; }
            if (!string.IsNullOrEmpty(c.RequireHeroClass) && c.RequireHeroClass != s.HeroDef.UnitClass) { reason = ClassName(c.RequireHeroClass) + " 영웅 전용"; return false; }
            if (c.Family == "Pierce" && !HeroCanPierce(s)) { reason = "관통할 수 없는 공격"; return false; }
            if (c.Category == "Summon" && DB.MinionTypeByTag.TryGetValue(c.TagTarget ?? "", out var mt) && !s.Loadout.UnlockedMinions.Contains(mt.MinionKey))
            { reason = "편성에 없는 램"; return false; }

            var missing = Required(s, c).Where(k => !Picked(s, k)).ToList();
            if (missing.Count > 0) { reason = "선행: " + string.Join(" + ", missing.Select(ChoiceName)); return false; }
            var any = L(c.RequireAnyChoices);
            if (any.Length > 0 && !any.Any(k => Picked(s, k))) { reason = "선행: " + string.Join(" 또는 ", any.Select(ChoiceName)); return false; }
            if (Excluded(s, c, out var by)) { reason = "다른 갈래를 고름: " + ChoiceName(by); return false; }

            if (!string.IsNullOrEmpty(c.RequireOnField))
            {
                if (c.RequireOnField == "Any") { if (s.Board.Count == 0) { reason = "미니언 필요"; return false; } }
                else if (!s.HasMinionTag(c.RequireOnField)) { reason = TagName(c.RequireOnField) + " 필요"; return false; }
            }
            if (c.RequireMinStar > 0 && MaxStar(s, c.RequireOnField) < c.RequireMinStar)
            { reason = (string.IsNullOrEmpty(c.RequireOnField) || c.RequireOnField == "Any" ? "미니언" : TagName(c.RequireOnField)) + $" {c.RequireMinStar}성 필요"; return false; }
            if (L(c.EffectKeys).Any(k => DB.RunEffects.TryGetValue(k, out var e) && e.EffectType == "MinionStarUp") && !s.Board.CanStarUp)
            { reason = "승급할 미니언 없음"; return false; }
            return true;
        }

        /// <summary>모두 필요한 선행 카드 — 이 영웅에게는 나오지 않는 관통 카드는 뺀다 (버섯지기 램도 새총램 · 바람램의 조합까지 갈 수 있게).</summary>
        public static IEnumerable<string> Required(RunState s, ChoiceRow c) =>
            HeroCanPierce(s) ? L(c.RequireChoices) : L(c.RequireChoices).Where(k => !DB.Choices.TryGetValue(k, out var r) || r.Family != "Pierce");

        /// <summary>관통 카드는 한 마리를 맞히는 기본 공격에만 붙는다 (버섯지기 램의 독버섯은 범위 공격이라 효과가 없음).</summary>
        static bool HeroCanPierce(RunState s) =>
            !DB.Projectiles.TryGetValue(s.HeroDef.ProjectileKey ?? "", out var pj) || pj.ProjectileHitType == "Single";

        /// <summary>기술 트리 화면용 상태 — 고름 / 지금 나올 수 있음 / 잠김 (+ 이유).</summary>
        public static NodeState State(RunState s, ChoiceRow c, out string reason)
        {
            reason = null;
            if (Picked(s, c.Key)) return NodeState.Owned;
            return Eligible(s, c, out reason) ? NodeState.Available : NodeState.Locked;
        }

        /// <summary>이 카드를 선행으로 요구하는 카드들 (다음 단계 미리보기).</summary>
        public static List<ChoiceRow> FollowUpsOf(string key) =>
            DB.ChoiceFollowUps.TryGetValue(key, out var l) ? l : new List<ChoiceRow>();

        /// <summary>계열의 본줄기 단계 수 (조합 4단계 제외) — 카드의 ●●○ 표시.</summary>
        public static int MainTiers(string family) =>
            DB.ChoicesByFamily.TryGetValue(family ?? "", out var l) ? l.Where(c => c.Tier >= 1 && c.Tier <= 3).Select(c => c.Tier).DefaultIfEmpty(0).Max() : 0;

        /// <summary>보조(곁가지) 카드 — 같은 단계의 기술을 교체하지 않고 더하는 카드.</summary>
        public static bool IsSide(ChoiceRow c) => c.Tier >= 2 && c.Tier <= 3 && L(c.ReplaceSkills).Length == 0 && c.Category != "Fusion" &&
            // 같은 계열 · 같은 단계에 '교체하는' 본줄기 카드가 따로 있을 때만 곁가지 (교체 없이 이어지는 램 계열은 모두 본줄기)
            DB.ChoicesByFamily.TryGetValue(c.Family ?? "", out var family) && family.Any(o => o != c && o.Tier == c.Tier && L(o.ReplaceSkills).Length > 0);

        /// <summary>미니언 기술인데 그 미니언이 필드에 없어 멈춘 기술.</summary>
        public static bool Dormant(RunState s, string skillKey) =>
            DB.Skills.TryGetValue(skillKey, out var sk) && sk.OwnerType == "Run" && DB.MinionTypeByTag.ContainsKey(sk.Owner ?? "") && !s.HasMinionTag(sk.Owner);

        /// <summary>그 타입 미니언이 이 1마리뿐일 때, 사라지면 멈추는 런 기술 이름들 (교체 · 판매 경고).</summary>
        public static List<string> SkillsLostIfRemoved(RunState s, RunMinion m)
        {
            var list = new List<string>();
            if (m == null) return list;
            string tag = m.Type.SkillTag;
            if (s.Board.All().Count(x => x != m && x.Type.SkillTag == tag) > 0) return list;
            var linked = LinkedKeys();
            foreach (var k in s.RunSkills)
                if (!linked.Contains(k) && DB.Skills.TryGetValue(k, out var sk) && sk.Owner == tag) list.Add(DB.Text(sk.NameKey, k));
            return list;
        }

        /// <summary>다른 기술에 딸려 오는 연결 기술 (목록에서 숨김).</summary>
        public static HashSet<string> LinkedKeys()
        {
            var set = new HashSet<string>();
            foreach (var sk in DB.T.PassiveSkill) foreach (var l in sk.LinkedSkills ?? None) set.Add(l);
            return set;
        }

        public static string ChoiceName(string key) => DB.Choices.TryGetValue(key ?? "", out var c) ? DB.Text(c.NameKey, c.Key) : key;
        public static string TagName(string tag) => DB.MinionTypeByTag.TryGetValue(tag ?? "", out var mt) ? DB.UnitName(mt.MinionKey) : tag;
        public static string ClassName(string cls) => cls == "Attack" ? "공격형" : cls == "Guard" ? "방어형" : cls == "Repair" ? "수복형" : cls;

        /// <summary>계열 이름 — 미니언 타입이면 미니언 이름, 영웅 기술이면 1단계 카드 이름.</summary>
        public static string FamilyName(string family)
        {
            if (DB.MinionTypeByTag.ContainsKey(family ?? "")) return TagName(family);
            if (DB.ChoicesByFamily.TryGetValue(family ?? "", out var l))
            {
                var first = l.FirstOrDefault(c => c.Tier == 1);
                if (first != null) return DB.Text(first.NameKey, first.Key);
            }
            return family;
        }
    }
}
