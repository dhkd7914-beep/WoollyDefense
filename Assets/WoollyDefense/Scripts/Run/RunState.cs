using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    public struct PendingBuff
    {
        public string BuffKey;
        public float Time;
    }

    /// <summary>만남 이벤트에서 고른 결과 한 줄 (RunState.SceneLocks · 런 저장).</summary>
    [System.Serializable]
    public class SceneLockEntry
    {
        public int Day;
        public string SceneKey;
        public int Option;
        public int Box = -1;
        public string OutcomeKey;
    }

    public class RunMinion
    {
        public int Uid;
        public string UnitKey;
        public UnitDataRow Def;
        public MinionTypeRow Type;
        public int Star = 1;
        /// <summary>전투 밖에서 걸린 버프(머지 직후 방울 목걸이 등) — 다음 웨이브 시작 시 적용.</summary>
        public readonly List<PendingBuff> PendingBuffs = new List<PendingBuff>();
        public string Name => DB.UnitName(UnitKey);
    }

    /// <summary>런 효과(RunEffect StatMod)로 붙은 스탯 변화. DaysLeft 0 = 런 끝까지.</summary>
    public class RunMod
    {
        public string Target;       // Hero / Minion / Barricade / Run / 미니언 타입 태그
        public StatKind Stat;
        public bool IsRate;
        public float Value;
        public int DaysLeft;
        public string SourceKey;
    }

    public class ExtraBarricade
    {
        public float Hp, Max;
    }

    /// <summary>
    /// 런 시작 시 아웃게임 성장에서 가져오는 값 (영웅 레벨 · 각성 · 훈련 · 장비 · 특성 · 미니언 레벨).
    /// </summary>
    public class RunLoadout
    {
        public string HeroKey = "10001_Captain";
        public int HeroLevel = 1;
        public int AwakenStep;
        public readonly StatSheet Meta = new StatSheet();
        /// <summary>미니언 타입 태그 → 아웃게임 레벨 공격력 보너스 (0.03 = +3%).</summary>
        public readonly Dictionary<string, float> MinionLevelBonus = new Dictionary<string, float>();
        /// <summary>미니언 타입 태그 → 램 레벨 고유 기술 강화 단계 (v0.8, Lv3 · 6 · 9 · 12 · 15).</summary>
        public readonly Dictionary<string, int> MinionSkillTier = new Dictionary<string, int>();
        public readonly List<string> EquipSkills = new List<string>();
        /// <summary>이번 런에서 쓰는 램 = 편성 5마리 (v0.8). 출정 · 소환 카드 · 무작위 소환은 이 안에서만.</summary>
        public readonly List<string> UnlockedMinions = new List<string>();
        public bool SpeedUnlocked = true;
        public int AccountLevel = 1;

        public UnitDataRow HeroDef => DB.Units[HeroKey];
        public int AbilityLevel => Mathf.Clamp(1 + AwakenStep, 1, 4);

        /// <summary>성장 없는 기본 로드아웃 (테스트 · 첫 플레이).</summary>
        public static RunLoadout CreateDefault(string heroKey = "10001_Captain", bool includeMage = false)
        {
            var l = new RunLoadout { HeroKey = heroKey };
            // 새 계정 기본 편성 (v0.8) — 기술 트리가 있는 일반 램 5종
            foreach (var k in DB.DefaultDeck)
                if (DB.MinionTypeOf(k) != null) l.UnlockedMinions.Add(k);
            return l;
        }

        /// <summary>램 고유 기술 위력 배율 — 강화 1단계당 GameRule LamSkillTierPower (기본 +10%).</summary>
        public float SkillPower(string tag) =>
            tag != null && MinionSkillTier.TryGetValue(tag, out var t) && t > 0 ? 1f + t * DB.RuleInt("LamSkillTierPower", 1000) / 10000f : 1f;
    }

    /// <summary>한 판(런) 동안 유지되는 상태. 런이 끝나면 사라진다.</summary>
    public class RunState
    {
        public StageRow Stage;
        public BattleMapInfo Map;
        public RunLoadout Loadout;
        public Rng Rng;
        /// <summary>런 시드 — 날마다 (시드, 일차)로 난수를 다시 정한다.</summary>
        public int Seed;
        public string RunId = System.Guid.NewGuid().ToString("N");
        public float RetryBossHealth = 1f;
        public string WaveSummary;

        public int Day;
        public int TotalDays => Stage.TotalDays;

        public float HeroHp;
        public float HeroMaxHp;
        public int Coin;
        public int WorkshopTraining, WorkshopRepairs;
        public int WorkshopDay;  // 마지막 구매가 적용된 준비 일차 (0 = 미사용)
        public MinionBoard Board;

        public float BarricadeHp;
        public readonly List<ExtraBarricade> Extras = new List<ExtraBarricade>();

        public readonly List<string> RunSkills = new List<string>();
        public readonly List<string> AcquiredChoices = new List<string>();
        public readonly Dictionary<string, int> ChoicePicks = new Dictionary<string, int>();
        public readonly Dictionary<string, int> EventPicks = new Dictionary<string, int>();
        public readonly List<RunMod> Mods = new List<RunMod>();

        public int NoFailDays;
        public int FailStreak;
        public bool ReviveUsed;
        public int FreeRerolls;
        public int Kills;
        public bool PendingRepairPulse; // 수리한 뒤 적이 범위에 들어올 때까지 최대 한 번 저장
        public SkillEffectRow RepairPulse { get; private set; }
        public string RepairPulseKey { get; private set; }
        public float FenceDamageReduce { get; private set; }
        public int FenceGuards; // 구름 갑옷으로 충전한 남은 차단 횟수. 다음 날에도 유지.
        /// <summary>이번 런 처치 지휘관 경험치 (v0.8) — 일반 · 정예 · 보스 처치 합.</summary>
        public int KillExp;
        public int CoinEarned;
        /// <summary>
        /// 만남 이벤트에서 이미 고른 결과 (그날 · 장면 · 버튼 · 결과). 앱을 껐다 이어 해 같은 날 같은 장면이 다시 열리면
        /// 이 결과를 그대로 다시 보여 준다 — 나쁜 결과를 보고 앱을 꺼서 다른 버튼을 고르는 것을 막는다.
        /// </summary>
        public readonly List<SceneLockEntry> SceneLocks = new List<SceneLockEntry>();
        /// <summary>이어 하기로 불러온 결과 중 아직 다시 보여 주지 않은 것 (한 번 쓰면 빠진다 — 진행 중인 판에서는 매번 새로 뽑는다).</summary>
        public readonly List<SceneLockEntry> ReplaySceneLocks = new List<SceneLockEntry>();

        public readonly StatSheet Player = new StatSheet();
        public readonly Dictionary<string, StatSheet> TypeSheets = new Dictionary<string, StatSheet>();

        public UnitDataRow HeroDef => Loadout.HeroDef;

        public RunState(StageRow stage, RunLoadout loadout, int seed)
        {
            Stage = stage;
            Loadout = loadout;
            Map = DB.Maps[stage.BattleMapKey];
            Seed = seed;
            Rng = new Rng(seed);
            Board = new MinionBoard(Map);
            foreach (var mt in DB.MinionTypes) TypeSheets[mt.SkillTag] = new StatSheet();
            Coin = stage.StartRunCoin + Mathf.RoundToInt(loadout.Meta.A(StatKind.StartRunCoin));
            FreeRerolls = Mathf.RoundToInt(loadout.Meta.A(StatKind.FreeChoiceReroll));
            Recompute(true);
            HeroHp = HeroMaxHp;
            BarricadeHp = BarricadeMax;
        }

        // 구버전 10일 판의 마지막 날도 같은 지역의 최종 보스 편성을 사용한다.
        StageDayRow Schedule(int day) => DB.StageDay(Stage.Key, day == TotalDays ? DB.Stages[Stage.Key].TotalDays : day);
        public StageDayRow Today => Schedule(Mathf.Max(1, Day));
        public WaveRuleRow TodayRule => DB.WaveRules[Today.WaveRuleKey];

        public string WaveUnitKey(WaveGroupRow row)
        {
            var variants = row.UnitVariants;
            if (variants == null || variants.Length == 0) return row.UnitKey;
            // Keep the preview and resumed battle in sync without consuming the combat RNG.
            uint hash = unchecked((uint)Seed);
            foreach (char c in row.Key)
                hash = unchecked((hash ^ c) * 16777619u);
            int index = (int)((hash ^ (hash >> 16)) % (uint)(variants.Length + 1));
            return index < variants.Length ? variants[index] : row.UnitKey;
        }

        /// <summary>영웅 기본 패시브 + 장비 스킬 + 런 기술.</summary>
        public IEnumerable<string> AllSkills
        {
            get
            {
                foreach (var s in HeroDef.PassiveSkillList) yield return s;
                foreach (var s in Loadout.EquipSkills) yield return s;
                foreach (var s in RunSkills) yield return s;
            }
        }

        public bool HasSkill(string key) => RunSkills.Contains(key);

        // ------------------------------------------------------------------ 스탯

        /// <summary>
        /// 아웃게임 + 런 효과 + 상시(Always) 스킬 스탯을 합쳐 Player / 타입별 시트를 다시 만든다.
        /// 최대 체력 · 최대 내구도가 오르면 늘어난 만큼 현재 값도 올린다.
        /// </summary>
        public void Recompute(bool initial = false)
        {
            float oldHeroMax = HeroMaxHp;
            float oldBarMax = initial ? 0f : BarricadeMax;

            RepairPulse = null;
            RepairPulseKey = null;
            FenceDamageReduce = 0f;
            Player.CopyFrom(Loadout.Meta);
            foreach (var s in TypeSheets.Values) s.Clear();

            foreach (var m in Mods)
            {
                if (TypeSheets.TryGetValue(m.Target, out var ts)) ts.Apply(m.Stat, m.IsRate, m.Value);
                else Player.Apply(m.Stat, m.IsRate, m.Value);
            }

            foreach (var key in AllSkills)
            {
                if (!DB.Skills.TryGetValue(key, out var sk) || sk.TriggerType != "Always") continue;
                foreach (var fxKey in sk.EffectKeys)
                {
                    if (!DB.SkillEffects.TryGetValue(fxKey, out var fx)) continue;
                    if (fx.SkillEffectType == "RepairPulse") { RepairPulse = fx; RepairPulseKey = key; }
                    if (fx.SkillEffectType == "FenceDamageReduce") FenceDamageReduce = Mathf.Clamp01(fx.Value / 10000f);
                    if (fx.SkillEffectType != "ApplyBuff") continue;
                    if (!DB.Buffs.TryGetValue(fx.BuffKey, out var b)) continue;
                    if (b.BuffEffectType != "StatUp" && b.BuffEffectType != "StatDown") continue;
                    if (!StatKindUtil.TryParse(b.BuffStatType, out var k)) continue;
                    bool rate = b.StatModifierType == "Rate";
                    if (sk.TargetType == "OwnerMinion" && TypeSheets.TryGetValue(sk.Owner, out var tsh)) tsh.Apply(k, rate, b.Value);
                    else Player.Apply(k, rate, b.Value);
                }
            }

            HeroMaxHp = Mathf.Max(1f, Player.Final(StatKind.MaxHP, HeroDef.MaxHP));
            if (!initial)
            {
                if (HeroMaxHp > oldHeroMax) HeroHp += HeroMaxHp - oldHeroMax;
                HeroHp = Mathf.Clamp(HeroHp, 0f, HeroMaxHp);
                float newBar = BarricadeMax;
                if (newBar > oldBarMax && BarricadeHp > 0f) BarricadeHp += newBar - oldBarMax;
                BarricadeHp = Mathf.Clamp(BarricadeHp, 0f, newBar);
            }
        }

        public float BarricadeBaseMax => DB.Units["90001_Barricade"].MaxHP * Stage.BarricadeHpMag / 10000f;
        public float BarricadeMax => Mathf.Max(1f, Player.Final(StatKind.BarricadeMaxHP, BarricadeBaseMax));
        public float RepairMul => 1f + Player.R(StatKind.BarricadeRepair);

        public string StatPreview(RunEffectRow effect)
        {
            if (effect.EffectType != "StatMod" || !StatKindUtil.TryParse(effect.StatType, out var kind)) return null;
            var change = new StatSheet();
            change.Apply(kind, effect.ApplyType == "Rate", effect.Value);
            float before, after;
            string name, units = "";
            if (kind == StatKind.MinionAttack || kind == StatKind.MinionAttackSpeed || kind == StatKind.MinionCriticalChance)
            {
                var unit = Board.All().FirstOrDefault(m => (effect.Target == "Minion" || m.Type.SkillTag == effect.Target)
                    && (m.Def.TargetPriority != "Barricade" || kind == StatKind.MinionAttackSpeed));
                if (unit == null) return null;
                if (kind == StatKind.MinionAttack) { name = "공격력"; before = MinionAttack(unit); after = MinionAttack(unit, change); }
                else if (kind == StatKind.MinionAttackSpeed) { name = "공속"; before = MinionAttackSpeed(unit); after = MinionAttackSpeed(unit, change); units = "회/초"; }
                else { name = "치명타"; before = 100f * MinionCrit(unit); after = 100f * MinionCrit(unit, change); units = "%"; }
                name = $"{unit.Name} ★{unit.Star} {name}";
            }
            else
            {
                var sheet = new StatSheet();
                sheet.CopyFrom(Player);
                sheet.AddFrom(change);
                switch (kind)
                {
                    case StatKind.MaxHP: name = "영웅 최대 체력"; before = HeroMaxHp; after = Mathf.Max(1, sheet.Final(kind, HeroDef.MaxHP)); break;
                    case StatKind.Attack: name = "영웅 공격력"; before = HeroAttack; after = sheet.Final(kind, HeroDef.Attack); break;
                    case StatKind.Luck: name = "행운"; before = Luck / 100f; after = Mathf.Clamp(HeroDef.Luck + sheet.A(kind), 0f, 5000f) / 100f; units = "%"; break;
                    case StatKind.AttackSpeed: name = "영웅 공속"; before = HeroAttackSpeed; after = HeroDef.AttackSpeed / 10000f * Mathf.Max(0.1f, 1 + sheet.R(kind)); units = "회/초"; break;
                    case StatKind.BarricadeMaxHP: name = "울타리 내구도"; before = BarricadeMax; after = Mathf.Max(1f, sheet.Final(kind, BarricadeBaseMax)); break;
                    default: return null;
                }
            }
            return $"{name} {before:0.##} → {after:0.##}{units}";
        }

        public float HeroAttack => Player.Final(StatKind.Attack, HeroDef.Attack);
        public float HeroDefence => Player.Final(StatKind.Defence, HeroDef.Defence);
        public float HeroAttackSpeed => HeroDef.AttackSpeed / 10000f * Mathf.Max(0.1f, 1f + Player.R(StatKind.AttackSpeed));
        public float HeroCritChance => Mathf.Clamp01((HeroDef.CriticalChance + Player.A(StatKind.CriticalChance)) / 10000f);
        public float HeroCritDamage => (HeroDef.CriticalDamage + Player.A(StatKind.CriticalDamage)) / 10000f;
        public float Luck => Mathf.Clamp(HeroDef.Luck + Player.A(StatKind.Luck), 0f, 5000f);
        public float CoinGainMul => Mathf.Max(0f, 1f + Player.R(StatKind.RunCoinGain));

        /// <summary>미니언 최종 공격력 = 타입 기본 × 성급 배율 × (1 + 미니언 레벨 + 미니언 공격력%) (전투 기획서 p.19).</summary>
        public float MinionAttack(RunMinion m, StatSheet extra = null)
        {
            float bonus = MinionAtkBonus(m, extra);
            return m.Def.Attack * StarMul(m.Star) * Mathf.Max(0f, 1f + bonus);
        }

        public float MinionAtkBonus(RunMinion m, StatSheet extra = null)
        {
            Loadout.MinionLevelBonus.TryGetValue(m.Type.SkillTag, out var lv);
            float r = lv + Player.R(StatKind.MinionAttack) + TypeSheets[m.Type.SkillTag].R(StatKind.MinionAttack);
            if (extra != null) r += extra.R(StatKind.MinionAttack);
            return r;
        }

        public float MinionAttackSpeed(RunMinion m, StatSheet extra = null)
        {
            float r = Player.R(StatKind.MinionAttackSpeed) + TypeSheets[m.Type.SkillTag].R(StatKind.MinionAttackSpeed);
            if (extra != null) r += extra.R(StatKind.MinionAttackSpeed);
            return m.Def.AttackSpeed / 10000f * StarAspd(m.Star) * Mathf.Max(0.1f, 1f + r);
        }

        public float MinionCrit(RunMinion m, StatSheet extra = null)
        {
            float c = m.Def.CriticalChance + Player.A(StatKind.MinionCriticalChance)
                      + TypeSheets[m.Type.SkillTag].A(StatKind.CriticalChance) + TypeSheets[m.Type.SkillTag].A(StatKind.MinionCriticalChance);
            if (extra != null) c += extra.A(StatKind.MinionCriticalChance);
            return Mathf.Clamp01(c / 10000f);
        }

        public float MinionCritDamage(RunMinion m, StatSheet extra = null)
        {
            float c = m.Def.CriticalDamage + Player.A(StatKind.MinionCriticalDamage) + TypeSheets[m.Type.SkillTag].A(StatKind.MinionCriticalDamage);
            if (extra != null) c += extra.A(StatKind.MinionCriticalDamage);
            return c / 10000f;
        }

        public static float StarMul(int star) => DB.MinionStars.TryGetValue(star, out var s) ? s.AttackMul / 10000f : 1f;
        public static float StarAspd(int star) => DB.MinionStars.TryGetValue(star, out var s) ? s.AttackSpeedMul / 10000f : 1f;

        public bool HasMinionTag(string tag) => Board.All().Any(m => m.Type.SkillTag == tag);

        // ------------------------------------------------------------------ 체력 · 내구도 · 재화

        /// <summary>'지금 / 최대' 글자 — 값에 소수가 있어도 지금 값이 최대보다 크게 보이지 않게 (556 / 555).</summary>
        public static string Gauge(float now, float max)
        {
            int shownMax = Mathf.RoundToInt(max);
            return $"{Mathf.Min(Mathf.CeilToInt(now), shownMax)} / {shownMax}";
        }

        public void HealHero(float amount) => HeroHp = Mathf.Min(HeroMaxHp, HeroHp + Mathf.Max(0f, amount));

        public void DamageHero(float amount, bool cannotKill = false)
        {
            HeroHp -= Mathf.Max(0f, amount);
            if (cannotKill) HeroHp = Mathf.Max(1f, HeroHp);
            HeroHp = Mathf.Max(0f, HeroHp);
        }

        public void ChargeRepairPulse(float restored)
        {
            if (restored > 0f && RepairPulse != null) PendingRepairPulse = true;
        }

        public void RepairBarricade(float amount)
        {
            float before = BarricadeHp;
            BarricadeHp = Mathf.Min(BarricadeMax, BarricadeHp + Mathf.Max(0f, amount));
            ChargeRepairPulse(BarricadeHp - before);
        }

        public void GainCoin(int amount)
        {
            Coin = Mathf.Max(0, Coin + amount);
            if (amount > 0) CoinEarned += amount;
        }

        // 오늘 보스전은 0일. 전투가 끝난 뒤에는 다음날을 누르기 전에도 다음 보스를 찾는다.
        public int DaysToNextBoss(bool skipToday = false)
        {
            for (int d = Mathf.Max(1, Day + (skipToday ? 1 : 0)); d <= TotalDays; d++)
                if (IsBossDay(d)) return d - Day;
            return Mathf.Max(0, TotalDays - Day);
        }

        public bool IsBossDay(int day)
        {
            var sd = Schedule(day);
            return sd != null && (sd.WaveRuleKey == "WR_Boss" || sd.WaveRuleKey == "WR_FinalBoss");
        }
    }
}
