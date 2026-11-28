using System.Linq;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    /// <summary>
    /// 런 한 판을 화면 없이 끝까지 자동 진행 (밸런스 시뮬레이션 · 테스트용).
    /// 선택지는 Score 가 높은 카드 (조합 → 높은 단계 기술 → 소환 → 특수 → 스탯), 상인은 양털로 살 수 있는 첫 상품을 산다.
    /// </summary>
    public static class AutoPlayer
    {
        public class Report
        {
            public RunResult Result;
            public int ReachedDay;
            public int Timeouts;
            public int Revives;
            public float HeroHpEnd;
            /// <summary>웨이브 전투 시간 (1배속 게임 시간, 초) — 일반 · 정예 / 보스 · 최종 보스로 나눠 합산.</summary>
            public float NormalWaveSec, BossWaveSec;
            public int NormalWaves, BossWaves;
            public float BattleSec => NormalWaveSec + BossWaveSec;
        }

        /// <summary>
        /// 자동 선택 점수 (선택지 트리 v0.5) — 조합 기술 → 높은 단계 기술 (미니언 기술 먼저) → 소환 → 특수 → 스탯.
        /// 단계가 높을수록 먼저 골라 트리를 끝까지 밟아 본다.
        /// </summary>
        public static int Score(ChoiceRow c)
        {
            switch (c.Category)
            {
                case "Fusion": return 100;
                case "MinionSkill": return 55 + c.Tier * 10;
                case "HeroSkill": return 50 + c.Tier * 10;
                case "Summon": return 45;
                case "Special": return 30;
                default: return 20;
            }
        }

        public static int PickChoice(ChoicePrompt cp)
        {
            int best = 0, top = int.MinValue;
            for (int i = 0; i < cp.Cards.Count; i++)
            {
                int sc = Score(cp.Cards[i]);
                if (sc > top) { top = sc; best = i; }
            }
            return best;
        }

        /// <summary>자동 진행 한 걸음 (판정 확인 · 선택 · 상인 · 칸 초과 · 전투 · 다음날 중 하나). 할 일이 없으면 false.</summary>
        public static bool Step(RunController rc, bool useRevive = true, Report rep = null)
        {
            if (rc.Result != null) return false;
            if (rc.AwaitingRevive)
            {
                if (useRevive) { rc.Revive(); if (rep != null) rep.Revives++; } else rc.DeclineRevive();
                return true;
            }
            if (rc.Phase == RunPhase.Judging) { rc.ConfirmJudge(); return true; }
            if (rc.Choice != null) { rc.PickChoice(PickChoice(rc.Choice)); return true; }
            if (rc.Overflow != null) { rc.OverflowSell(); return true; }
            if (rc.Shop != null)
            {
                int idx = rc.Shop.Offers.FindIndex(o => rc.CanBuy(o) && !o.PayWithHp);
                if (idx >= 0) rc.BuyShop(idx); else rc.SkipShop();
                return true;
            }
            if (rc.Phase == RunPhase.Battle)
            {
                var w = rc.Battle;
                rc.RunBattleToEnd();
                if (rep != null && w != null)
                {
                    if (w.IsBossWave) { rep.BossWaveSec += w.Time; rep.BossWaves++; }
                    else { rep.NormalWaveSec += w.Time; rep.NormalWaves++; }
                }
                if (rep != null && rc.Log.Cards.Any(c => c.Badge == LogBadge.TimeOver)) rep.Timeouts++;
                return true;
            }
            if (rc.CanNextDay) { rc.NextDay(); return true; }
            return false;
        }

        public static Report Play(StageRow stage, RunLoadout loadout, int seed, bool useRevive = true)
        {
            var s = new RunState(stage, loadout, seed);
            var rc = new RunController(s);
            var rep = new Report();
            rc.Begin();
            int guard = 0;
            while (rc.Result == null && guard++ < 20000)
                if (!Step(rc, useRevive, rep)) break;
            rep.Result = rc.Result;
            rep.ReachedDay = s.Day;
            rep.HeroHpEnd = s.HeroHp;
            return rep;
        }
    }
}
