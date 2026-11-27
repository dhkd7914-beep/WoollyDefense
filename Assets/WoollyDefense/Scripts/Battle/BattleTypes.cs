using System.Collections.Generic;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.Battle
{
    public enum BattleOutcome { None, Cleared, Timeout, BossEscaped, HeroDead }

    public enum FxKind
    {
        Damage, Heal, Repair, Hit, Death, Spawn, Ability, BarricadeBuilt, BarricadeBroken,
        SlotBlocked, Roar, Summon, Knockback, Cc, BossAppear, Shockwave, Explosion, Lightning, Ice, Coin, Text, MinionSkill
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

        public bool IsCc => Kind == BuffKind.Paralyze || Kind == BuffKind.Freeze || Kind == BuffKind.Stun;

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
        public float AttackAnim;        // 뷰용
        public bool Retreating;         // 시간 초과 · 보스 처치로 후퇴
        public float RetreatT;          // 후퇴한 시간 (뷰 페이드용)
        public bool Counted;            // 처치 수 집계 여부

        public bool InQueue => BlockIndex != -99 && QueueIndex >= 0;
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
        public float AttackAnim;        // 뷰용
        public float SkillAnim;
        public string Tag => Data.Type.SkillTag;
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
        public float AttackAnim, AbilityAnim, HurtFlash;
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
    }
}
