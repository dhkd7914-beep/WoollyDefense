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

        /// <summary>
        /// 만남 이벤트 버튼 고르기 (v1.0) — 잠기지 않았고 '부담 없는' 버튼 가운데 (좋은 확률 − 0.8 × 나쁜 확률) 이 가장 높은 것.
        /// 부담 없음 = 양털은 가진 것의 절반 이하 · 체력 / 울타리는 내고도 60% 이상 남음. 점수가 0 이하면 지나간다 (-1).
        /// </summary>
        public static int PickScene(RunController rc)
        {
            var sp = rc.Scene;
            if (sp == null) return -1;
            var s = rc.S;
            int best = -1;
            float top = 0f;
            for (int i = 0; i < sp.Options.Count; i++)
            {
                var o = sp.Options[i];
                if (o.Locked && sp.Tries == 0) continue;
                bool easy = sp.Tries > 0 || o.Cost <= 0;
                if (!easy)
                    switch (o.Row.CostType)
                    {
                        case "RunCoin": easy = o.Cost <= s.Coin * 0.5f; break;
                        case "HeroHpRate": easy = s.HeroHp - o.Cost >= s.HeroMaxHp * 0.6f; break;
                        case "BarricadeRate": easy = s.BarricadeHp - o.Cost >= s.BarricadeMax * 0.6f; break;
                    }
                if (!easy) continue;
                float sc = o.GoodChance - 0.8f * o.BadChance;
                if (sc > top) { top = sc; best = i; }
            }
            return best;
        }

        /// <summary>만남 이벤트 한 걸음 — 고르기 (상자는 아직 안 연 첫 상자) · 결과 확인 · 광고 다시 하기는 하지 않고 닫기.</summary>
        public static void SceneStep(RunController rc)
        {
            var sp = rc.Scene;
            switch (sp.Stage)
            {
                case SceneStage.Choosing:
                    int i = PickScene(rc);
                    int box = sp.IsBlind ? System.Array.IndexOf(sp.Opened, false) : -1;
                    if (i < 0 || !rc.PickScene(i, box)) rc.CloseScene();
                    break;
                case SceneStage.Revealed: rc.ConfirmScene(); break;
                default: rc.CloseScene(); break;
            }
        }

        // 공방에서는 내구도가 절반 이하일 때 수리 우선, 평소에는 미니언 훈련 비용을 모은다.
        public static int WorkshopPick(RunController rc)
        {
            var shop = rc.Shop;
            if (shop == null || !shop.IsWorkshop) return -1;
            var s = rc.S;
            if (s.BarricadeHp <= s.BarricadeMax * .5f)
            {
                int fix = shop.Offers.FindIndex(o => o.Effect.EffectType == "BarricadeRepair" && rc.CanBuy(o));
                if (fix >= 0) return fix;
            }
            // 긴 원정에서는 4성까지 공방 승급을 노린다. 울타리 수리는 여전히 우선한다.
            if (s.TotalDays > 10 && s.Board.PromotionTarget != null && !s.Board.All().Any(m => m.Star >= 4))
            {
                int up = shop.Offers.FindIndex(o => o.Effect.EffectType == "MinionStarUp" && rc.CanBuy(o));
                if (up >= 0 || rc.PreparationDay < s.TotalDays) return up;
            }
            int train = shop.Offers.FindIndex(o => o.Effect.StatType == "MinionAttack" && rc.CanBuy(o));
            return train >= 0 || rc.PreparationDay < s.TotalDays ? train :
                shop.Offers.FindIndex(o => o.Effect.StatType == "Attack" && rc.CanBuy(o));
        }

        public static void PrepareDay(RunController rc)
        {
            if (!rc.CanOpenWorkshop) return;
            rc.OpenWorkshop();
            int i = WorkshopPick(rc);
            if (i >= 0) rc.BuyShop(i);
            else rc.SkipShop();
        }

        /// <summary>자동 진행 한 걸음 (판정 확인 · 선택 · 상인 · 만남 이벤트 · 칸 초과 · 전투 · 다음날 중 하나). 할 일이 없으면 false.</summary>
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
            if (rc.Scene != null) { SceneStep(rc); return true; }
            if (rc.Phase == RunPhase.Battle)
            {
                var w = rc.Battle;
                float start = w?.Time ?? 0f;
                rc.RunBattleToEnd();
                if (rep != null && w != null)
                {
                    if (w.IsBossWave) { rep.BossWaveSec += w.Time - start; if (start == 0f) rep.BossWaves++; }
                    else { rep.NormalWaveSec += w.Time - start; if (start == 0f) rep.NormalWaves++; }
                }
                if (rep != null && rc.LastOutcome == Battle.BattleOutcome.Timeout) rep.Timeouts++;
                return true;
            }
            if (rc.AwaitingBattleStart) { rc.ConfirmBattleStart(); return true; }
            if (rc.CanNextDay) { PrepareDay(rc); rc.NextDay(); return true; }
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
