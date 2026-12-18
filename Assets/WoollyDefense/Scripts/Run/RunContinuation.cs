using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    public partial class RunController
    {
        bool StarterVisit => S.Stage.Key == "S_01" && (S.Day == 4 || S.Day == 9);

        static bool IsVisit(EventRow ev) => ev != null && ev.EffectKeys.Any(key =>
            DB.RunEffects.TryGetValue(key, out var effect) &&
            (effect.EffectType == "OpenShop" || effect.EffectType == "OpenScene"));

        // 상점, 만남과 그 하위 선택을 모두 끝낸 뒤에만 하루를 정산한다.
        void CompleteDay(bool reward, bool timedOut = false)
        {
            if (_todayCleared || Result != null) return;
            _todayCleared = true;
            AwaitingBattleStart = false;
            Phase = RunPhase.Ready;
            int wool = reward ? Mathf.RoundToInt(S.Today.RunCoinReward * S.CoinGainMul) : 0;
            S.GainCoin(wool);
            string summary = timedOut ? "남은 전투 없이 방어 종료" : "전투 없이 하루를 마쳤습니다";
            S.WaveSummary = $"{S.Day}일차 {summary} · 양털 +{wool}";
            var card = Log.Add(LogStyle.Normal, LogBadge.None, summary + ".");
            if (wool > 0)
            {
                card.Chip("gold", "Coin", $"양털 +{wool}");
                StatPing?.Invoke("coin+");
            }
            TraceRun("day_end", "without_battle");
            if (S.Day >= S.TotalDays) Finish(true, false);
            else if (reward) OpenWaveReward(checkpoint: true);
            if (Result == null && !HasPrompt) Checkpoint?.Invoke(RunSaveMode.Ready);
        }

        // 실제 부활은 같은 BattleWorld를 그대로 쓴다. 앱이 종료된 경우에만 시작 상태와
        // 성공한 배치 이동을 고정 틱으로 재생한다. 전투 중 발생한 보상과 효과는 재지급하지 않는다.
        RunSave _origin;
        int _waveFrame;
        readonly List<SavedMove> _moves = new List<SavedMove>();

        bool RestoreStoppedBattle(RunSave sv, bool accepted)
        {
            if (string.IsNullOrEmpty(sv.WaveOrigin) || sv.WaveFrame <= 0 ||
                sv.WaveFrame > Mathf.CeilToInt(S.TodayRule.Duration / BattleWorld.FixedDt) + 2) return false;
            try
            {
                var origin = JsonUtility.FromJson<RunSave>(sv.WaveOrigin);
                if (origin.StageKey != sv.StageKey || origin.Seed != sv.Seed || origin.Day != sv.Day || origin.RunId != sv.RunId) return false;
                var state = origin.CreateState();
                state.Rng.Reseed(unchecked(state.Seed * 486187739 + state.Day * 7919 + 1));
                var world = new BattleWorld(state);
                var moves = sv.Moves ?? new List<SavedMove>();
                int next = 0;
                for (int frame = 0; frame < sv.WaveFrame; frame++)
                {
                    if (world.Ended) return false;
                    while (next < moves.Count && moves[next].Frame == frame)
                    {
                        var m = moves[next++];
                        if (!state.Board.IsUsable(m.From) || !state.Board.IsUsable(m.To) ||
                            !world.TryRepositionMinions(m.From, m.To)) return false;
                        var slots = state.Board.Slots;
                        (slots[m.From], slots[m.To]) = (slots[m.To], slots[m.From]);
                    }
                    world.Step(BattleWorld.FixedDt);
                    world.Events.Clear();
                }
                if (next != moves.Count || state.Kills != sv.Kills || state.KillExp != sv.KillExp ||
                    (world.Ended && world.Outcome != BattleOutcome.HeroDead)) return false;
                world.SyncToRun();
                state.HeroHp = accepted ? sv.HeroHp : 0f;
                state.ReviveUsed = accepted;
                state.WaveSummary = sv.WaveSummary;
                world.Outcome = accepted ? BattleOutcome.None : BattleOutcome.HeroDead;
                _origin = origin;
                _waveFrame = sv.WaveFrame;
                _moves.Clear();
                _moves.AddRange(moves);
                _waveStartKills = origin.Kills;
                _waveStartKillExp = origin.KillExp;
                _waveStartingHp = origin.HeroHp;
                _todayCleared = false;
                S = state;
                Battle = world;
                Phase = accepted ? RunPhase.Battle : RunPhase.Resolving;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("전투 복원 실패: " + e.Message);
                return false;
            }
        }
    }
}
