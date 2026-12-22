using System.Collections.Generic;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.Battle
{
    public enum BattleOutcome { None, Cleared, Timeout, BossEscaped, HeroDead }

    public struct BasicAttackMotion
    {
        public const float MaxWindup = 0.14f;
        const float Contact = 4f / 12f;
        bool _aiming;
        float _windup, _recovery, _remaining;

        public void Tick(float dt) => _remaining = Mathf.Max(0f, _remaining - dt);
        public bool HasStruck => _remaining > 0f;
        public void CancelAim() => _aiming = false;

        public bool Ready(ref float cooldown, float interval, float dt)
        {
            if (!_aiming)
            {
                _windup = Mathf.Min(MaxWindup, interval * 0.33f);
                if (cooldown > _windup) return false;
                // A newly acquired target still gets an anticipation cel before contact.
                cooldown = Mathf.Max(cooldown, _windup - dt);
                _aiming = true;
            }
            return cooldown <= 0f;
        }

        public void Strike(float interval)
        {
            _aiming = false;
            _remaining = _recovery = Mathf.Min(0.28f, interval * 0.64f);
        }

        public float Phase(float cooldown)
        {
            if (_aiming) return Contact * (1f - Mathf.Clamp01(cooldown / _windup));
            if (_remaining > 0f) return Mathf.Lerp(Contact, 1f, 1f - _remaining / _recovery);
            return -1f;
        }
    }

    public enum FxKind
    {
        Damage, Heal, Repair, Hit, Death, Spawn, Ability, BarricadeBuilt, BarricadeBroken,
        CastWarning, SlotReleased, SlotBlocked, Roar, Summon, Knockback, Cc, BossAppear, Shockwave, Explosion, Lightning, Ice, Coin, Text, MinionSkill,
        /// <summary>플레이어 기술이 실제로 발동함 (Key = PassiveSkill.Key, Source = 주인).</summary>
        SkillProc,
        /// <summary>한 번의 광역 · 관통 공격이 여러 마리에 피해를 줌 (Value = 맞은 수, Radius &gt; 0 = 광역 · 0 = 관통).</summary>
        MultiHit,
        /// <summary>웨이브를 끝내는 마지막 처치 (모든 늑대 · 보스). Death 다음에 온다.</summary>
        FinalKill, Portal, WallImpact, EnemyBoost, Pull, SporeLand,
    }

    /// <summary>시뮬레이션이 뷰에 알리는 연출 이벤트 (숫자 · 이펙트 · 상태 변화).</summary>
    public struct BattleEvent
    {
        public FxKind Kind;
        public Vector2 Pos;
        public float Value;
        public bool Crit;
        public int EntityId;
        public string Key;
        public float Radius;
        /// <summary>누가 했는지 — 0 없음 · 1 영웅 · 2 + 칸 = 그 칸의 미니언 (SourceOf).</summary>
        public int Source;
        /// <summary>주인 위치 (궤적 · 연결선 시작점).</summary>
        public Vector2 SrcPos;

        public bool FromHero => Source == 1;
        public int SourceSlot => Source >= 2 ? Source - 2 : -1;
        public static int SourceOf(Attacker a) => a.Minion != null ? 2 + a.Minion.Slot : a.IsHero ? 1 : 0;
    }

    public enum BuffKind { StatUp, StatDown, Slow, Paralyze, Freeze, Stun, Burn, Thorns, SlotBlock }

    public class Buff
    {
        public BuffEffectRow Def;
        public BuffKind Kind;
        public StatKind Stat = StatKind.Count;
        public bool IsRate;
        public float Value;
        /// <summary>남은 시간(초). float.PositiveInfinity = 웨이브 끝까지 / 조건 유지.</summary>
        public float Remaining;
        public int Stacks = 1;
        public float TickTimer;
        public float SourceAttack;
        public string SourceKey;

        public bool IsCc => IsCcKind(Kind);
        public static bool IsCcKind(BuffKind k) => k == BuffKind.Paralyze || k == BuffKind.Freeze || k == BuffKind.Stun;

        public static BuffKind ParseKind(string s)
        {
            return System.Enum.TryParse(s, out BuffKind k) ? k : BuffKind.StatUp;
        }
    }

    public struct Attacker
    {
        public bool IsHero;
        public MinionUnit Minion;
        public Enemy EnemyOwner;
        public float Atk;
        public float CritChance;   // 0~1
        public float CritDamage;   // 1.5 = 150%
        public float BossBonus;    // 미니언 → 보스 추가 피해 (0.15 = +15%)
        public Vector2 Pos;
    }

    public class Enemy
    {
        public bool AlternateRoute;
        public int Id;
        public UnitDataRow Def;
        public bool IsBoss, IsElite;
        public Vector2 Pos;
        /// <summary>길 위 거리 (m) — 스폰 칸 0, 영웅 칸 BattleMapInfo.HeroDist. 굴에서 나오는 중이면 음수.</summary>
        public float Dist;
        /// <summary>길 가운데에서 옆으로 벗어난 정도 (m, 걷는 방향 왼쪽이 +). LaneX 는 걸을 때 맞춰 가는 목표 값.</summary>
        public float Lateral, LaneX;
        public float Hp, MaxHp, Atk, Defence, BaseMove, AtkInterval, AtkRange, TimeoutDamage;
        public float AtkTimer;
        public bool Dead;
        public float Pending;           // 날아가는 투사체로 예약된 피해 (오버킬 방지)
        public readonly List<Buff> Buffs = new List<Buff>();
        public readonly List<SkillInst> Skills = new List<SkillInst>();

        // 대열 (바리케이드 / 영웅 앞)
        public int BlockIndex = -99;    // >=0 바리케이드 인덱스, -1 영웅, -99 대열 아님
        public int QueueIndex = -1;
        // 밀어내기
        public float KnockTime, KnockDur;
        public float KnockFromDist, KnockToDist;
        // 보스 행동 정지 점감
        public int BossCcStage;
        public float BossCcImmune, BossCcReset;

        public float AuraSlow;          // 서리 오라 (틱마다 갱신)
        public float HitFlash;          // 뷰용
        public BasicAttackMotion BasicMotion;
        public bool Retreating;         // 시간 초과 · 보스 처치로 후퇴
        public float RetreatT;          // 후퇴한 시간 (뷰 페이드용)
        public bool Counted;            // 처치 수 집계 여부
        /// <summary>등장 돌진 — 굴에서 나와 길 위 이 거리까지는 EnemyRushSpeed 로 달린다 (WaveGroup.RushDist, 0 = 없음).</summary>
        public float RushTo;

        public bool InQueue => BlockIndex != -99 && QueueIndex >= 0;
        public bool Rushing => RushTo > 0f && Dist < RushTo && !InQueue;
        public bool Stopped
        {
            get
            {
                foreach (var b in Buffs) if (b.IsCc) return true;
                return false;
            }
        }
        public float HpRatio => MaxHp > 0 ? Hp / MaxHp : 0f;
    }

    public class MinionUnit
    {
        public RunMinion Data;
        public int Slot;
        public Vector2 Pos;
        public float AtkTimer;
        public int AttackCount;
        public readonly List<Buff> Buffs = new List<Buff>();
        public readonly List<SkillInst> Skills = new List<SkillInst>();
        public BasicAttackMotion BasicMotion;
        public float SkillAnim;
        public Vector2 BasicAim;
        public float KillAttackBonus;
        public float CheerRemaining;
        public string Tag => Data.Type.SkillTag;

        // 조준할 대상이 있을 때만 준비 자세를 보여 주고, 원래 공격 시각에 발사한다.
        public bool AimBasicAttack(Vector2? target, float interval, float dt)
        {
            if (!target.HasValue)
            {
                BasicMotion.CancelAim();
                AtkTimer = Mathf.Max(0f, AtkTimer);
                return false;
            }
            BasicAim = target.Value;
            return BasicMotion.Ready(ref AtkTimer, interval, dt);
        }
    }

    public class HeroUnit
    {
        public UnitDataRow Def;
        public Vector2 Pos;
        public float AtkTimer;
        public int AttackCount;
        public float AbilityTimer;
        public HeroAbilityRow Ability;
        public HeroAbilityLevelRow AbilityLevel;
        public readonly List<SkillInst> Skills = new List<SkillInst>();
        public BasicAttackMotion BasicMotion;
        public Vector2 BasicAim;
        public float AbilityAnim, HurtFlash;
    }

    public class BarricadeUnit
    {
        public bool IsMain;
        /// <summary>길 위 거리 (m). 늑대는 Dist - 0.5 에서 막힌다.</summary>
        public float Dist;
        public Vector2 Pos;
        public float Hp, Max;
        public readonly List<Enemy> Queue = new List<Enemy>();
        public float HitFlash;
        public bool Alive => Hp > 0.001f;
        public float Ratio => Max > 0 ? Hp / Max : 0f;
    }

    public class Projectile
    {
        public int Id;
        public ProjectileRow Def;
        public string Move;             // Homing / Direction / Arc / Fixed / Instant
        public Vector2 Pos, Origin, Dir;
        public float Speed;
        public float Traveled, MaxDist;
        public Enemy Target;
        public MinionUnit AllyTarget;
        public Vector2 TargetPos;
        public Attacker Src;
        public SkillInst Skill;         // null = 기본 공격
        public float Mul = 1f;          // 기본 공격 배율
        public int PierceLeft;
        public readonly HashSet<int> HitIds = new HashSet<int>();
        public float Area;              // 범위 피해 반경 (m)
        public float Delay;
        public bool Done;
        public float Reserved;
        public float Life;
        public float Scale = 1f;
        public bool Pierce;
        /// <summary>관통 즉발 공격 (방패 강타 · 피의 단검 + 관통 기술) — 날아가지 않고 이 사거리(m) 안 직선 위 늑대를 바로 맞힘. 0 = 아님.</summary>
        public float LineRange;
        public bool NoTriggers;         // 영웅 고유 능력(강타) 등 — 기본 공격 트리거를 발동하지 않음
        public bool IsBasic => Skill == null;
    }

    /// <summary>전투 안 스킬 인스턴스 (PassiveSkill 1행 × 소유자).</summary>
    public class SkillInst
    {
        public PassiveSkillRow S;
        public ProjectileRow Pj;
        public SkillEffectRow[] Fx;
        public string Trigger;
        public string TargetType;
        public float Timer;
        public int Activations;
        public bool CondActive;
        public string OwnerTag;         // 미니언 타입 기술의 타입 태그
        public MinionUnit Minion;       // 미니언별 인스턴스
        public Enemy Enemy;             // 적 스킬
        public bool HeroOwned;
        /// <summary>위력 배율 — 램 고유 기술은 램 레벨 강화 단계만큼 (v0.8). 피해 · 회복 · 수리량에 곱한다.</summary>
        public float Power = 1f;
        /// <summary>기절 시간 · 밀어내기 거리 · 처치 공격력 배율 — 고유 기술에 피해 · 회복 · 수리가 없는 램은 위력이 여기에 붙는다 (LamPower).</summary>
        public float Control = 1f;
    }

    /// <summary>램 기술 위력이 무엇에 붙는지 — 전투 계산과 로비 설명이 같은 규칙을 쓴다.</summary>
    public static class LamPower
    {
        /// <summary>고유 기술에 피해 · 회복 · 수리가 하나도 없으면(메에램 · 보우램 · 다크램) 기절 · 밀어내기 · 처치 공격력에 붙는다.</summary>
        public static bool BoostsControl(UnitDataRow def)
        {
            Read(def, out bool any, out bool amount, out _, out _, out _);
            return any && !amount;
        }

        /// <summary>고유 기술이 있는지 — 없으면(뱅뱅 양) 위력은 모험에서 고른 카드 기술에만 붙는다.</summary>
        public static bool HasInnate(UnitDataRow def)
        {
            Read(def, out bool any, out _, out _, out _, out _);
            return any;
        }

        /// <summary>위력이 붙는 것 — 로비 상세 정보 문구.</summary>
        public static string Target(UnitDataRow def)
        {
            Read(def, out bool any, out bool amount, out bool stun, out bool push, out bool kill);
            if (!any) return "모험에서 고른 카드 기술의 피해";
            if (amount) return "피해 · 회복 · 수리량";
            var parts = new List<string>();
            if (stun) parts.Add("기절 시간");
            if (push) parts.Add("밀어내는 거리");
            if (kill) parts.Add("처치할 때 오르는 공격력");
            return string.Join(" · ", parts);
        }

        static void Read(UnitDataRow def, out bool any, out bool amount, out bool stun, out bool push, out bool kill)
        {
            any = amount = stun = push = kill = false;
            if (def == null) return;
            foreach (var key in def.PassiveSkillList)
            {
                if (!DB.Skills.TryGetValue(key, out var s) || s.OwnerType != "Minion") continue;
                foreach (var k in s.EffectKeys)
                {
                    if (!DB.SkillEffects.TryGetValue(k, out var fx)) continue;
                    any = true;
                    switch (fx.SkillEffectType)
                    {
                        case "Damage":
                        case "AdditionalDamage":
                        case "TrueDamage":
                        case "Heal":
                        case "Repair": amount = true; break;
                        case "Knockback": push = true; break;
                        case "GainAttack": kill = true; break;
                        case "ApplyBuff":
                            if (DB.Buffs.TryGetValue(fx.BuffKey, out var b) && Buff.IsCcKind(Buff.ParseKind(b.BuffEffectType))) stun = true;
                            break;
                    }
                }
            }
        }
    }
}
