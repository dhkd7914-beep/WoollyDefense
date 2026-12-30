using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    public enum RunPhase { Ready, Judging, Resolving, Battle, Finished }

    public class JudgePrompt
    {
        public JudgeResult Result;
        public float Fail, Normal, Great;   // 0~1 (행운 · 그날 판정 그룹 반영)
        public bool FailLocked;             // 연속 실패 방지 · 네잎클로버
    }

    /// <summary>선택지가 열린 까닭 — 제목 문구용.</summary>
    public enum ChoiceSource { Event, WaveClear, Boss }

    [Serializable]
    public class PromptReceipt
    {
        public string RunId, Prompt, Outcome;
        public int Day, Rolls, Free, Ads, Option = -1, Box = -1;
        public List<string> Cards = new List<string>();
    }

    public class ChoicePrompt
    {
        public ChoiceGroupRow Group;
        public ChoiceSource Source;
        public string OriginEventKey;
        public List<ChoiceRow> Cards = new List<ChoiceRow>();
        public int AdRerollsLeft;
        public bool Upper => Group.RibbonStyle == "Gold" || Group.Grade == "Upper";
    }

    public class ShopOffer
    {
        public EventShopRow Row;
        public RunEffectRow Effect;
        public int Price, OriginalPrice;
        public bool Discounted;
        public bool PayWithHp => Row.CostType == "HeroHP";
    }

    public class ShopPrompt
    {
        public EventShopGroupRow Group;
        public bool IsWorkshop => Group.ShopGroupKey == "SH_Camp";
        public List<ShopOffer> Offers = new List<ShopOffer>();
    }

    public class OverflowPrompt
    {
        public RunMinion NewMinion;
        public bool ReplaceMode;
    }

    [Serializable] public class RunResult
    {
        public bool Victory;
        public bool GaveUp;
        public BattleOutcome Cause;
        public int BossHealthPercent = -1;
        public int SurvivedDays;
        public int Kills;
        /// <summary>처치 지휘관 경험치 (v0.8).</summary>
        public int KillExp;
        public int CoinEarned;
        /// <summary>미션용 — 이번 런에서 고른 선택지 수 · 3단계(완성) · 4단계(조합) 카드 수.</summary>
        public int ChoicesPicked, Tier3Picked, FusionPicked;
    }

    /// <summary>
    /// 하루 진행 (컨셉 기획서 p.17): 다음날 → 판정 → 이벤트 적용(선택지 · 상인 · 소환) → 웨이브 → 정산.
    /// UI 와 무관한 상태 기계이며, 사용자 입력이 필요한 지점은 Judge / Choice / Shop / Overflow 프롬프트로 노출한다.
    /// </summary>
    public partial class RunController
    {
        public RunState S { get; private set; }
        public readonly RunLog Log = new RunLog();
        public RunPhase Phase { get; private set; } = RunPhase.Ready;

        public JudgePrompt Judge { get; private set; }
        public ChoicePrompt Choice { get; private set; }
        public ShopPrompt Shop { get; private set; }
        public OverflowPrompt Overflow { get; private set; }
        public BattleWorld Battle { get; private set; }
        public RunResult Result { get; private set; }

        public bool AwaitingRevive { get; private set; }
        public bool VisitDay { get; private set; }
        /// <summary>마지막으로 끝난 웨이브 결과 (보스 보상 선택지 제목 등).</summary>
        public BattleOutcome LastOutcome { get; private set; } = BattleOutcome.None;
        public bool HasPrompt => Choice != null || Shop != null || Overflow != null || Scene != null;

        /// <summary>상태가 바뀔 때마다 (UI 갱신용).</summary>
        public event Action Changed;
        public event Action<MergeInfo> Merged;
        public event Action<int, RunMinion> Promoted;
        public event Action<RunMinion, int> Summoned;
        public event Action<string> Flash;        // "fail" / "great" / "boss" / "hurt"
        public event Action<string> StatPing;     // "hp-" "hp+" "atk+" "coin-" "coin+" "minion"

        readonly List<Action> _steps = new List<Action>();
        Action _afterSteps;
        bool _started;
        float _battleAcc, _endDelay;

        readonly bool _manualBattleStart;
        public bool AwaitingBattleStart { get; private set; }

        public RunController(RunState s, bool manualBattleStart = false)
        {
            S = s;
            _manualBattleStart = manualBattleStart;
        }

        /// <summary>1일차를 시작했는지 (아니면 아직 시작 화면).</summary>
        public bool Started => _started;

        /// <summary>
        /// 저장한 런을 이어서 — 저장 시점(RunSaveMode)으로 돌아간다: '다음날'을 기다리던 때 · 웨이브 시작 직전 · 패배 후 부활 선택.
        /// </summary>
        public void Resume(RunSave sv)
        {
            _started = sv.Started;
            VisitDay = sv.VisitDay;
            sv.RestoreLog(Log);
            LastOutcome = sv.Outcome;
            _lastBossPercent = sv.BossPercent;
            if (sv.IsFinished && sv.Finished != null)
            {
                Result = sv.Finished;
                Phase = RunPhase.Finished;
                Raise();
                return;
            }
            if (!sv.Started && sv.SaveMode == RunSaveMode.Ready) { Begin(); return; }
            switch (sv.SaveMode)
            {
                case RunSaveMode.BattleStart:
                    if (sv.ReviveUsed && RestoreStoppedBattle(sv, true)) break;
                    // 그날 판정 · 이벤트 · 선택지는 이미 끝났다 — 그 웨이브를 처음부터
                    _started = true;
                    _todayCleared = false;
                    S.Rng.Reseed(unchecked(S.Seed * 486187739 + S.Day * 7919 + 1));
                    Log.Add(LogStyle.Normal, LogBadge.None, $"이어서 진행합니다. {Rt.Reward(S.Day + "일차")} 늑대 무리를 다시 막아 냅시다!");
                    Phase = RunPhase.Resolving;
                    _afterSteps = null;
                    PrepareWave(checkpoint: false);
                    break;
                case RunSaveMode.Revive:
                    // 패배해 부활을 고르던 중에 꺼졌다 — 그 창으로 바로 (앱을 꺼서 패배를 무르지 못하게)
                    _started = true;
                    _todayCleared = false;
                    S.Rng.Reseed(unchecked(S.Seed * 486187739 + S.Day * 7919 + 1));
                    _waveStartKills = sv.WaveStartKnown ? sv.WaveKills : sv.Kills;
                    _waveStartRepairPulse = sv.WaveStartKnown ? sv.WaveRepairPulse : sv.PendingRepairPulse;
                    _waveStartGuards = sv.WaveStartKnown ? sv.WaveFenceGuards : sv.FenceGuards;
                    _waveStartKillExp = sv.WaveStartKnown ? sv.WaveExp : sv.KillExp;
                    foreach (var row in sv.WaveBuffs ?? new List<SavedMinion>())
                    {
                        var minion = S.Board.All().FirstOrDefault(m => m.Uid == row.Uid);
                        if (minion != null) _waveStartBuffs.Add((minion, row.Buffs.Select(b => new PendingBuff { BuffKey = b.Key, Time = b.Time }).ToList()));
                    }
                    RestoreStoppedBattle(sv, false);
                    S.HeroHp = 0f;
                    Phase = RunPhase.Resolving;
                    AwaitingRevive = !S.ReviveUsed && DB.RuleInt("ReviveCount", 1) > 0;
                    if (!AwaitingRevive) Finish(false, false);
                    break;
                case RunSaveMode.WaveReward:
                    // 웨이브를 막고 보상 카드를 고르던 중에 꺼졌다 — 다시 싸우지 않고 그 카드부터
                    _started = true;
                    _todayCleared = true;
                    Phase = RunPhase.Ready;
                    Log.Add(LogStyle.Normal, LogBadge.None, $"이어서 진행합니다. {Rt.Reward(S.Day + "일차")} 보상을 고르세요!");
                    OpenWaveReward(checkpoint: false, pendingGroup: sv.PendingRewardGroup);
                    break;
                default:
                    _todayCleared = sv.Started;
                    Log.Add(LogStyle.Normal, LogBadge.None, $"이어서 진행합니다. {Rt.Reward(S.Day + "일차")}까지 버텼습니다!");
                    Phase = RunPhase.Ready;
                    break;
            }
            Raise();
        }

        /// <summary>
        /// 런을 저장해야 하는 시점 (웨이브 시작 직전 · 패배 후 부활 선택). '다음날'을 기다리는 시점은 UI 가 직접 저장한다.
        /// 테스트 · 자동 진행은 구독하지 않으므로 파일을 쓰지 않는다.
        /// </summary>
        public event Action<RunSaveMode> Checkpoint;

        /// <summary>오늘 웨이브를 막았는지 (포기 정산 때 오늘까지 버틴 것으로 칠지).</summary>
        bool _todayCleared;
        // 처치 요약과 이전 버전 저장 파일 호환용 시작값
        bool _waveStartRepairPulse;
        int _waveStartKills, _waveStartKillExp, _waveStartGuards;
        float _waveStartingHp;
        int _lastBossPercent = -1;
        public int LastBossPercent => _lastBossPercent;

        internal void CaptureWaveStart(RunSave save)
        {
            save.WaveStartKnown = true;
            save.WaveKills = _waveStartKills;
            save.WaveRepairPulse = _waveStartRepairPulse;
            save.WaveFenceGuards = _waveStartGuards;
            save.WaveExp = _waveStartKillExp;
            save.BossPercent = _lastBossPercent;
            if (_origin != null && Battle != null && (save.SaveMode == RunSaveMode.Revive ||
                (save.SaveMode == RunSaveMode.BattleStart && S.ReviveUsed)))
            {
                save.WaveOrigin = JsonUtility.ToJson(_origin);
                save.WaveFrame = _waveFrame;
                save.Moves = _moves.ToList();
            }
            foreach (var pair in _waveStartBuffs)
                save.WaveBuffs.Add(new SavedMinion { Uid = pair.minion.Uid,
                    Buffs = pair.buffs.Select(b => new SavedBuff { Key = b.BuffKey, Time = b.Time }).ToList() });
        }
        readonly List<(RunMinion minion, List<PendingBuff> buffs)> _waveStartBuffs = new List<(RunMinion, List<PendingBuff>)>();

        public void Begin()
        {
            S.Day = 1;
            TraceRun("entry");
            Log.NewDay(1, S.IsBossDay(1));
            var sname = DB.Text(S.Stage.NameKey, S.Stage.Key);
            Log.Add(LogStyle.Normal, LogBadge.None, $"어서 오세요, {Rt.Ally("대장")}! {Josa.EuRo(sname)} {Rt.Threat("늑대 무리")}가 몰려온다는 소식입니다.");
            Log.Add(LogStyle.Normal, LogBadge.None, $"{Rt.Reward(S.TotalDays + "일")}만 버티면 왕국의 지원군이 도착합니다. 울타리를 지켜 주세요!");
            Phase = RunPhase.Ready;
            Raise();
        }

        public float PresentationSpeed = 1f;
        internal void TraceRun(string action, string detail = "", string occurrence = "")
        {
            if (_manualBattleStart) RunTelemetry.Track(this, action, detail, occurrence, PresentationSpeed);
        }

        void Raise() => Changed?.Invoke();

        // ------------------------------------------------------------------ 다음날 · 판정

        public bool CanNextDay => Phase == RunPhase.Ready && !HasPrompt && Result == null;
        public bool CanReposition => !HasPrompt && Result == null &&
            (Phase == RunPhase.Ready || AwaitingBattleStart || (Phase == RunPhase.Battle && Battle != null && !Battle.Ended));

        public bool TryReposition(int from, int to, RunMinion minion)
        {
            if (!CanReposition || minion == null || from == to || !S.Board.IsUsable(from) ||
                !S.Board.IsUsable(to) || S.Board.Slots[from] != minion) return false;

            if (Phase == RunPhase.Battle && !Battle.TryRepositionMinions(from, to)) return false;

            if (Phase == RunPhase.Battle && _origin != null)
                _moves.Add(new SavedMove { Frame = _waveFrame, From = from, To = to });
            S.Board.Slots[from] = S.Board.Slots[to];
            S.Board.Slots[to] = minion;
            // 진행 중인 웨이브는 기존 시작 체크포인트를 유지한다.
            if (Phase != RunPhase.Battle)
                Checkpoint?.Invoke(AwaitingBattleStart ? RunSaveMode.BattleStart : RunSaveMode.Ready);
            return true;
        }

        public void NextDay()
        {
            if (!CanNextDay) return;
            if (_started)
            {
                S.Day++;
                // 일수 제한 효과 만료
                foreach (var m in S.Mods.ToList())
                    if (m.DaysLeft > 0 && --m.DaysLeft <= 0) S.Mods.Remove(m);
                S.Recompute();
                Log.NewDay(S.Day, S.IsBossDay(S.Day));
            }
            _started = true;
            _todayCleared = false;
            TraceRun("day");
            Journey?.Day(S.Day);
            // 날마다 시드 고정 — 앱이 꺼졌다 이어 해도 같은 날 판정 · 이벤트가 같다
            S.Rng.Reseed(unchecked(S.Seed * 486187739 + S.Day * 7919));
            VisitDay = StarterVisit;
            Judge = MakeJudge();
            Phase = RunPhase.Judging;
            Raise();
        }

        public JudgePrompt MakeJudge(bool roll = true)
        {
            if (StarterVisit) return new JudgePrompt { Normal = 1f, Result = JudgeResult.Normal };
            var pool = DB.EventPools[S.Today.EventPoolKey];
            float luck = S.Luck;
            float fail = 0, great = 0;
            foreach (var r in DB.EventJudges[pool.JudgeGroupKey])
            {
                if (r.IsRemainder) continue;
                float v = Mathf.Max(0f, r.BaseRate + luck * r.LuckMul / 10000f);
                if (r.Result == "Fail") fail = v; else if (r.Result == "Great") great = v;
            }
            bool locked = false;
            if (string.IsNullOrEmpty(pool.FailGroup)) fail = 0f;
            if (fail > 0f && (S.NoFailDays > 0 || S.FailStreak >= DB.EventRuleInt("StreakFailGuard", 2))) { fail = 0f; locked = true; }
            great = Mathf.Min(great, 10000f);
            fail = Mathf.Min(fail, 10000f - great);
            float normal = 10000f - fail - great;
            var jp = new JudgePrompt { Fail = fail / 10000f, Normal = normal / 10000f, Great = great / 10000f, FailLocked = locked };
            if (roll)
            {
                float x = S.Rng.Value * 10000f;
                jp.Result = x < fail ? JudgeResult.Fail : x < fail + great ? JudgeResult.Great : JudgeResult.Normal;
            }
            return jp;
        }

        /// <summary>판정 연출이 끝나면 UI 가 부른다 → 결과 적용 후 이벤트 진행.</summary>
        public void ConfirmJudge()
        {
            if (RevealJudgeEvent()) ResolveJudgeEvent();
        }

        bool _eventRevealed;

        public bool RevealJudgeEvent()
        {
            if (Phase != RunPhase.Judging || Judge == null) return false;
            var res = Judge.Result;
            Judge = null;
            Phase = RunPhase.Resolving;
            if (S.NoFailDays > 0) S.NoFailDays--;
            S.FailStreak = res == JudgeResult.Fail ? S.FailStreak + 1 : 0;
            if (res == JudgeResult.Fail) Flash?.Invoke("fail");
            if (res == JudgeResult.Great) { Flash?.Invoke("great"); FireJudgeGreat(); }

            var ev = PickEvent(res);
            VisitDay = IsVisit(ev) && !S.IsBossDay(S.Day);
            _afterSteps = () =>
            {
                // 판정과 만남의 모든 선택을 마친 뒤, 전투 저장 전에 한 번만 승급한다.
                if (S.Day == 12 && S.Board.CanStarUp && !S.Board.All().Any(m => m.Star >= 4))
                {
                    var bonus = Log.Add(LogStyle.Buff, LogBadge.None, "지원군이 도착했습니다! 램 한 마리가 승급합니다.");
                    ApplyEffect("RE_StarUp_1", bonus);
                    Log.Touch(bonus);
                }
                if (VisitDay) CompleteDay(true);
                else PrepareWave();
            };
            if (ev == null) { Proceed(); return false; }
            ApplyEvent(ev, res);
            _eventRevealed = true;
            Raise();
            return true;
        }

        public void ResolveJudgeEvent()
        {
            if (!_eventRevealed || Phase != RunPhase.Resolving || Result != null) return;
            _eventRevealed = false;
            Proceed();
        }

        void FireJudgeGreat()
        {
            foreach (var key in S.AllSkills)
            {
                if (!DB.Skills.TryGetValue(key, out var sk) || sk.TriggerType != "OnJudgeGreat") continue;
                foreach (var fk in sk.EffectKeys)
                    if (DB.SkillEffects.TryGetValue(fk, out var fx) && fx.SkillEffectType == "GrantRunCoin")
                    {
                        S.GainCoin(fx.Value);
                        _pendingJudgeChip = (_pendingJudgeChip ?? 0) + fx.Value;
                    }
            }
        }
        int? _pendingJudgeChip;

        EventRow PickEvent(JudgeResult res)
        {
            var pool = DB.EventPools[S.Today.EventPoolKey];
            string g = res == JudgeResult.Fail ? pool.FailGroup : res == JudgeResult.Great ? pool.GreatGroup : pool.NormalGroup;
            if (string.IsNullOrEmpty(g) || !DB.EventGroups.TryGetValue(g, out var rows)) return null;
            var cands = rows.Where(r => EventOk(r)).ToList();
            if (StarterVisit)
            {
                string other = S.Day == 4 ? "EV_N_Merchant" : "EV_N_Wheel";
                var key = S.Rng.Chance(5000) ? other : "EV_N_Weaver";
                S.EventPicks[key] = S.EventPicks.TryGetValue(key, out int times) ? times + 1 : 1;
                return DB.Events[key];
            }
            // 1스테이지에는 4·9일차 두 번만 휴식. 보스전에는 전투 생략 이벤트가 뜨지 않는다.
            if (S.Stage.Key == "S_01" || S.IsBossDay(S.Day))
                cands.RemoveAll(r => IsVisit(DB.Events[r.EventKey]));
            // 마지막 이틀 대성공은 즉시 전투에 보탬이 되는 보상만. 장비의 추가 양털은 별도로 유지한다.
            bool closingGreat = res == JudgeResult.Great && S.Day >= S.TotalDays - 1;
            if (closingGreat)
                cands.RemoveAll(r => r.EventKey != "EV_G_Promotion" && r.EventKey != "EV_G_Feast" &&
                    (r.EventKey != "EV_G_Hero" || S.Board.FirstEmpty() < 0));
            if (!S.Board.CanStarUp) cands.RemoveAll(r => r.EventKey == "EV_G_Promotion");
            // 체력 · 울타리가 가득해 아무 효과가 없을 회복 이벤트(잔치 등)는 다른 이벤트가 있으면 뺀다
            var useful = cands.Where(r => !Wasted(r.EventKey)).ToList();
            if (closingGreat && useful.Count == 0)
                return DB.Events["EV_G_Rally"];
            if (useful.Count > 0) cands = useful;
            if (cands.Count == 0) return null;
            var pick = S.Rng.Weighted(cands, r => r.Weight);
            S.EventPicks[pick.EventKey] = S.EventPicks.TryGetValue(pick.EventKey, out var c) ? c + 1 : 1;
            return DB.Events[pick.EventKey];
        }

        /// <summary>회복 · 수리뿐인데 지금은 모두 가득 차서 아무 일도 안 일어나는 이벤트.</summary>
        bool Wasted(string eventKey) => DB.Events.TryGetValue(eventKey, out var ev) && RestoresNothing(ev.EffectKeys);

        /// <summary>효과가 모두 회복 · 수리이고 이미 가득 차 있어 바뀌는 것이 없는지.</summary>
        bool RestoresNothing(IEnumerable<string> effectKeys)
        {
            bool any = false;
            foreach (var key in effectKeys ?? new string[0])
            {
                if (!DB.RunEffects.TryGetValue(key, out var e)) continue;
                any = true;
                if (e.EffectType == "HeroHeal" && S.HeroHp >= S.HeroMaxHp) continue;
                if (e.EffectType == "BarricadeRepair" && S.BarricadeHp >= S.BarricadeMax) continue;
                return false;
            }
            return any;
        }

        bool EventOk(EventGroupRow r)
        {
            if (S.Day < r.MinDay || S.Day > r.MaxDay) return false;
            if (r.MaxPerRun > 0 && S.EventPicks.TryGetValue(r.EventKey, out var n) && n >= r.MaxPerRun) return false;
            switch (r.Condition)
            {
                case "HeroHpBelow": return S.HeroHp < S.HeroMaxHp * r.ConditionValue / 10000f;
                case "BarricadeHpBelow": return S.BarricadeHp < S.BarricadeMax * r.ConditionValue / 10000f;
                case "HasMinion": return S.Board.Count > 0;
                case "HasEmptySlot": return S.Board.FirstEmpty() >= 0;
            }
            return true;
        }

        void ApplyEvent(EventRow ev, JudgeResult res)
        {
            var style = Enum.TryParse(ev.CardStyle, out LogStyle st) ? st : LogStyle.Normal;
            var badge = res == JudgeResult.Fail ? LogBadge.Fail : res == JudgeResult.Great ? LogBadge.Great : LogBadge.Normal;
            var text = DB.Text(ev.LogTextKey, ev.Key);
            var card = Log.Add(style, badge, text);
            if (_pendingJudgeChip.HasValue)
            {
                card.Chip("gold", "Clover", $"네잎클로버 양털 +{_pendingJudgeChip.Value}");
                _pendingJudgeChip = null;
            }
            bool fromFail = res == JudgeResult.Fail;
            var steps = ev.EffectKeys.Select(k => (Action)(() => ApplyEffect(k, card, fromFail, ev.Key))).ToList();
            _steps.InsertRange(0, steps);
        }

        // ------------------------------------------------------------------ 효과 처리 큐

        void Proceed()
        {
            while (!HasPrompt && _steps.Count > 0)
            {
                var s = _steps[0];
                _steps.RemoveAt(0);
                s();
            }
            if (!HasPrompt && _steps.Count == 0 && _afterSteps != null)
            {
                var a = _afterSteps;
                _afterSteps = null;
                a();
            }
            Raise();
        }

        /// <summary>RunEffect 한 줄 적용 — Event · EventShop · Choice 가 함께 쓴다.</summary>
        public void ApplyEffect(string key, LogCard card, bool fromFail = false)
            => ApplyEffect(key, card, fromFail, null);

        void ApplyEffect(string key, LogCard card, bool fromFail, string originEventKey)
        {
            if (!DB.RunEffects.TryGetValue(key, out var e)) return;
            string chipText = DB.Text(e.ChipTextKey, null);
            string color = e.ChipColor ?? "";
            switch (e.EffectType)
            {
                case "HeroHeal":
                {
                    float amt = S.HeroMaxHp * e.Value / 10000f;
                    float before = S.HeroHp;
                    S.HealHero(amt);
                    card?.Chip("red", "Heart", $"체력 +{Mathf.CeilToInt(S.HeroHp) - Mathf.CeilToInt(before)}");
                    StatPing?.Invoke("hp+");
                    break;
                }
                case "HeroDamage":
                {
                    float before = S.HeroHp;
                    float amt = S.HeroMaxHp * e.Value / 10000f;
                    S.DamageHero(amt, (fromFail && DB.EventRuleInt("FailMinHeroHp", 1) > 0) || _sceneNoDeath);
                    card?.Chip("red", "Heart", $"체력 -{Mathf.CeilToInt(before) - Mathf.CeilToInt(S.HeroHp)}");
                    StatPing?.Invoke("hp-");
                    break;
                }
                case "BarricadeRepair":
                case "BarricadeDamage":
                {
                    float before = S.BarricadeHp;
                    bool repair = e.EffectType == "BarricadeRepair";
                    float amount = S.BarricadeMax * e.Value / 10000f;
                    if (repair) S.RepairBarricade(RepairCapacity(e));   // 상인 · 이벤트 · 만남의 즉시 수리에도 '수리량 +%' 가 붙는다
                    else S.BarricadeHp = Mathf.Max(0f, before - amount);
                    int change = Mathf.RoundToInt(S.BarricadeHp) - Mathf.RoundToInt(before);
                    card?.Chip(repair ? "green" : "red", "Fence", $"울타리 {change:+0;-0;0}");
                    StatPing?.Invoke(repair ? "wall+" : "wall-");
                    break;
                }
                case "RunCoin":
                {
                    float v = e.Value;
                    if (e.ScaleByDay) v *= S.Today.RunCoinReward / (float)Mathf.Max(1, DB.EventRuleInt("DayScaleBase", 40));
                    int amt = Mathf.RoundToInt(v * S.CoinGainMul);
                    S.GainCoin(amt);
                    card?.Chip("", "Coin", $"양털 +{amt}");
                    StatPing?.Invoke("coin+");
                    break;
                }
                case "RunCoinRate":
                {
                    int amt = Mathf.RoundToInt(S.Coin * e.Value / 10000f);
                    S.GainCoin(amt);
                    card?.Chip(amt < 0 ? "red" : "", "Coin", (chipText ?? "양털") + $" ({(amt >= 0 ? "+" : "")}{amt})");
                    StatPing?.Invoke(amt < 0 ? "coin-" : "coin+");
                    break;
                }
                case "StatMod":
                {
                    if (!StatKindUtil.TryParse(e.StatType, out var k)) break;
                    var preview = S.StatPreview(e);
                    S.Mods.Add(new RunMod { Target = e.Target, Stat = k, IsRate = e.ApplyType == "Rate", Value = e.Value, DaysLeft = e.DurationDays, SourceKey = e.Key });
                    S.Recompute();
                    card?.Chip(string.IsNullOrEmpty(color) ? "blue" : color, StatIcon(k),
                        preview != null ? preview + (e.DurationDays > 0 ? $" ({e.DurationDays}일)" : "") : chipText ?? e.Key);
                    string ping = k == StatKind.MaxHP ? (e.Value >= 0 ? "hp+" : "hp-") : k == StatKind.BarricadeMaxHP ? (e.Value >= 0 ? "wall+" : "wall-")
                        : k == StatKind.Luck ? "luck" : k == StatKind.AttackSpeed ? "speed" : k.ToString().StartsWith("Minion") ? "minion"
                        : k == StatKind.RunCoinGain ? "coin+" : k == StatKind.Attack ? (e.Value >= 0 ? "atk+" : "atk-") : null;
                    if (ping != null) StatPing?.Invoke(ping);
                    break;
                }
                case "SummonMinion":
                {
                    int n = Mathf.Max(1, e.Count);
                    var list = new List<Action>();
                    for (int i = 0; i < n; i++)
                    {
                        string unit = e.RefKey == "Random" || string.IsNullOrEmpty(e.RefKey) ? RandomMinionKey() : e.RefKey;
                        int star = Mathf.Max(1, e.Star);
                        list.Add(() => SummonMinion(unit, star, card));
                    }
                    _steps.InsertRange(0, list);
                    break;
                }
                case "MinionStarUp":
                {
                    for (int i = 0; i < Mathf.Max(1, e.Count); i++)
                    {
                        var merges = new List<MergeInfo>();
                        var up = S.Board.StarUpHighest(merges);
                        if (up == null) break;
                        if (card != null)
                        {
                            card.Text = card.Text.Replace("{Minion}", Rt.Ally(up.Name));
                            card.Chip("blue", "Star", $"{up.Name} {up.Star}성 승급");
                        }
                        if (merges.Count == 0) Promoted?.Invoke(S.Board.SlotOf(up), up);
                        HandleMerges(merges);
                    }
                    break;
                }
                case "OpenChoice":
                    OpenChoice(e.RefKey, ChoiceSource.Event, originEventKey);
                    break;
                case "OpenShop":
                    OpenShop(StarterVisit && S.Day == 4 ? "SH_Starter" : e.RefKey);
                    break;
                case "OpenScene":   // 만남 이벤트 (v1.0, RunScenes.cs)
                    OpenScene(e.RefKey, card);
                    break;
                case "JudgeMod":
                    if (e.StatType == "FailRate" && e.Value < 0) S.NoFailDays = Mathf.Max(S.NoFailDays, Mathf.Max(1, e.DurationDays));
                    card?.Chip("blue", "Clover", chipText ?? "판정 보정");
                    break;
            }
            if (card != null) Log.Touch(card);
        }

        static string StatIcon(StatKind k)
        {
            switch (k)
            {
                case StatKind.MaxHP: return "Heart";
                case StatKind.Luck: return "Clover";
                case StatKind.AttackSpeed: case StatKind.MinionAttackSpeed: return "Hourglass";
                case StatKind.BarricadeMaxHP: return "Fence";
                case StatKind.RunCoinGain: return "Coin";
                case StatKind.CriticalChance:
                case StatKind.MinionCriticalChance: return "Star";
                default: return "Sword";
            }
        }

        string RandomMinionKey()
        {
            var types = DB.MinionTypes.Where(t => S.Loadout.UnlockedMinions.Contains(t.MinionKey)).ToList();
            if (types.Count == 0) types = DB.MinionTypes;
            return S.Rng.Weighted(types, t => t.SummonWeight).MinionKey;
        }

        // ------------------------------------------------------------------ 소환 · 머지 · 칸 초과

        void SummonMinion(string unitKey, int star, LogCard card)
        {
            var m = S.Board.Create(unitKey, star);
            if (card != null)
            {
                card.Text = card.Text.Replace("{Minion}", Rt.Ally(m.Name));
            }
            var merges = new List<MergeInfo>();
            var res = S.Board.Summon(m, merges, out int slot);
            if (card != null)
            {
                string hint = res == SummonOutcome.Overflow ? " · 자리 선택" : "";
                card.Chip("green", "Sheep:" + unitKey, $"{m.Name} {star}성{hint}");
            }
            if (res == SummonOutcome.Overflow)
            {
                if (card != null) Log.Touch(card);
                Overflow = new OverflowPrompt { NewMinion = m };
                Raise();
                return;
            }
            if (res == SummonOutcome.Placed) NotifySummoned(m, slot);
            HandleMerges(merges);
            StatPing?.Invoke("minion");
        }

        void NotifySummoned(RunMinion minion, int slot)
        {
            QueueMinionBuffs(minion, false);
            Summoned?.Invoke(minion, slot);
        }

        // 소환과 동시에 머지되면 결과 램만 한 번 받는다. 다음 웨이브 시작 때 소모한다.
        void QueueMinionBuffs(RunMinion minion, bool merged)
        {
            foreach (var key in S.AllSkills)
            {
                if (!DB.Skills.TryGetValue(key, out var sk)) continue;
                if (sk.TriggerType != "OnSummonOrMerge" && !(merged && sk.TriggerType == "OnMerge")) continue;
                foreach (var fk in sk.EffectKeys)
                    if (DB.SkillEffects.TryGetValue(fk, out var fx) && fx.SkillEffectType == "ApplyBuff")
                        minion.PendingBuffs.Add(new PendingBuff { BuffKey = fx.BuffKey, Time = fx.BuffTime });
            }
        }

        void HandleMerges(List<MergeInfo> merges)
        {
            foreach (var mi in merges)
            {
                QueueMinionBuffs(mi.Result, true);
                Log.Add(LogStyle.Buff, LogBadge.None, $"MERGE! {Josa.IGa(Rt.Ally(mi.Result.Name))} {Rt.Reward(mi.Result.Star + "성")}이 되었습니다.")
                   .Chip("blue", "Star", $"{mi.Result.Name} {mi.Result.Star}성");
                Merged?.Invoke(mi);
                Journey?.Merge(S.Day);
            }
        }

        /// <summary>QA · 개발용: 런 기술을 바로 얻는다 (연결 기술 포함).</summary>
        public void DebugAddSkill(string key)
        {
            AddSkill(key);
            S.Recompute();
            Raise();
        }

        /// <summary>QA · 개발용: 미니언을 바로 소환한다 (칸이 가득 차면 칸 초과 팝업까지 그대로 탄다).</summary>
        public void DebugSummon(string unitKey, int star)
        {
            if (Phase != RunPhase.Ready || HasPrompt) return;
            var card = Log.Add(LogStyle.Buff, LogBadge.None, $"[개발용] {Rt.Ally(DB.UnitName(unitKey))} {star}성 소환");
            SummonMinion(unitKey, star, card);
            Raise();
        }

        /// <summary>칸 초과 — 새 미니언 판매.</summary>
        public void OverflowSell()
        {
            if (Overflow == null) return;
            int v = DB.SellValue(Overflow.NewMinion.Star);
            S.GainCoin(v);
            Log.Add(LogStyle.Normal, LogBadge.None, $"자리가 없어 {Josa.EulReul(Rt.Ally(Overflow.NewMinion.Name))} 돌려보냈습니다.").Chip("", "Coin", $"양털 +{v}");
            Overflow = null;
            StatPing?.Invoke("coin+");
            Proceed();
        }

        public void OverflowBeginReplace(bool on)
        {
            if (Overflow == null) return;
            Overflow.ReplaceMode = on;
            Raise();
        }

        /// <summary>칸 초과 — 기존 미니언을 판매하고 그 칸에 새 미니언 배치.</summary>
        public void OverflowReplace(int slot)
        {
            if (Overflow == null || S.Board.Slots[slot] == null) return;
            var old = S.Board.Slots[slot];
            int v = S.Board.Sell(slot);
            S.GainCoin(v);
            var merges = new List<MergeInfo>();
            S.Board.Replace(slot, Overflow.NewMinion, merges);
            Log.Add(LogStyle.Normal, LogBadge.None, $"{Rt.Ally(old.Name)} {old.Star}성 대신 {Josa.IGa(Rt.Ally(Overflow.NewMinion.Name))} 자리를 지킵니다.").Chip("", "Coin", $"양털 +{v}");
            if (merges.Count == 0) NotifySummoned(Overflow.NewMinion, slot);
            Overflow = null;
            HandleMerges(merges);
            Proceed();
        }

        // ------------------------------------------------------------------ 선택지

        PromptReceipt Receipt(string key, bool create = false)
        {
            if (!_manualBattleStart || Meta.Outgame.P == null) return null;
            var profile = Meta.Outgame.P;
            if (profile.RunReceipts == null) profile.RunReceipts = new List<PromptReceipt>();
            var row = profile.RunReceipts.Find(x => x.RunId == S.RunId && x.Day == S.Day && x.Prompt == key);
            if (row != null || !create) return row;
            profile.RunReceipts.RemoveAll(x => x.RunId != S.RunId || x.Day < S.Day);
            row = new PromptReceipt { RunId = S.RunId, Day = S.Day, Prompt = key };
            profile.RunReceipts.Add(row);
            return row;
        }

        string ChoiceId(ChoicePrompt cp) => $"choice/{cp.Group.Key}/{cp.Source}/{cp.OriginEventKey}/{S.AcquiredChoices.Count}";

        void OpenChoice(string groupKey, ChoiceSource source, string originEventKey = null)
        {
            if (!DB.ChoiceGroups.TryGetValue(groupKey, out var g)) return;
            var cp = new ChoicePrompt { Group = g, Source = source, OriginEventKey = originEventKey, AdRerollsLeft = g.RerollType == "AD" ? g.RerollLimit : 0 };
            cp.Cards = RollChoices(g);
            if (cp.Cards.Count == 0) return;
            var receipt = Receipt(ChoiceId(cp));
            if (receipt != null && receipt.Rolls > 0)
            {
                for (int i = 0; i < receipt.Rolls; i++) RollChoices(g);
                var saved = receipt.Cards.Where(DB.Choices.ContainsKey).Select(k => DB.Choices[k]).Where(c => ChoiceOk(c, g)).ToList();
                if (saved.Count > 0) cp.Cards = saved;
                S.FreeRerolls = receipt.Free;
                cp.AdRerollsLeft = receipt.Ads;
            }
            Choice = cp;
            Raise();
        }

        /// <summary>
        /// 선택지 카드 뽑기 (선택지 트리 v0.5) — ChoiceGroup.PoolKeys 를 합친 풀에서, 단계 범위(MinTier ~ MaxTier)와
        /// 선행 조건(ChoiceTree.Eligible)을 통과한 카드만. 먼저 '이어지는 카드'를 FollowUpSlots 장 뽑고 나머지를 채운 뒤 섞는다.
        /// 선행 선택지를 채운 후속 카드는 가중치 × EventRule.FollowUpWeightMul.
        /// </summary>
        List<ChoiceRow> ChoiceCandidates(ChoiceGroupRow g)
        {
            var cands = new List<ChoiceRow>();
            foreach (var pk in g.PoolKeys ?? new string[0])
                if (DB.ChoicesByPool.TryGetValue(pk, out var pool))
                    foreach (var c in pool) if (!cands.Contains(c) && ChoiceOk(c, g)) cands.Add(c);
            return cands;
        }

        List<ChoiceRow> RollChoices(ChoiceGroupRow g, List<ChoiceRow> previous = null)
        {
            var cands = ChoiceCandidates(g);
            int n = g.CardCount > 0 ? g.CardCount : DB.EventRuleInt("ChoiceCardCount", 3);
            float mul = DB.EventRuleInt("FollowUpWeightMul", 10000) / 10000f;
            Func<ChoiceRow, float> weight = c => c.Weight * (ChoiceTree.HasChoicePrereq(c) ? mul : 1f);
            var picks = new List<ChoiceRow>();
            int slots = Mathf.Clamp(g.FollowUpSlots, 0, n);
            if (slots > 0) picks.AddRange(S.Rng.WeightedDistinct(cands.Where(ChoiceTree.IsFollowUp).ToList(), weight, slots));
            picks.AddRange(S.Rng.WeightedDistinct(cands.Where(c => !picks.Contains(c)).ToList(), weight, n - picks.Count));
            S.Rng.Shuffle(picks);
            if (previous == null || picks.Any(c => !previous.Contains(c))) return picks;

            int slot = picks.FindIndex(c => !ChoiceTree.IsFollowUp(c));
            bool mustBeFollowUp = slot < 0 && slots >= picks.Count;
            var fresh = cands.Where(c => !previous.Contains(c) && (!mustBeFollowUp || ChoiceTree.IsFollowUp(c))).ToList();
            if (fresh.Count > 0 && picks.Count > 0)
            {
                // 같은 손패만 보정한다. 이어 하기에서 재생하는 본 추첨의 난수 소비량은 그대로 둔다.
                int seed = unchecked(S.Seed * 397 + S.Day * 7919 + S.AcquiredChoices.Count * 31 + S.FreeRerolls + Choice.AdRerollsLeft);
                picks[Mathf.Max(0, slot)] = new Rng(seed).Weighted(fresh, weight);
            }
            return picks;
        }

        bool ChoiceOk(ChoiceRow c, ChoiceGroupRow g)
        {
            // 기술 카드(Tier 1 이상)는 선택지 등급의 단계 범위 안에서만 (MaxTier 0 = 범위 없음)
            if (c.Tier >= 1 && g.MaxTier > 0 && (c.Tier < g.MinTier || c.Tier > g.MaxTier)) return false;
            return ChoiceTree.Eligible(S, c, out _);
        }

        public bool CanReroll => Choice != null && (S.FreeRerolls > 0 || Choice.AdRerollsLeft > 0) && HasRerollAlternative();

        bool HasRerollAlternative()
        {
            var pool = ChoiceCandidates(Choice.Group);
            int n = Choice.Group.CardCount > 0 ? Choice.Group.CardCount : DB.EventRuleInt("ChoiceCardCount", 3);
            bool followOnly = Choice.Group.FollowUpSlots >= n && pool.Count(ChoiceTree.IsFollowUp) >= n;
            return pool.Any(c => !Choice.Cards.Contains(c) && (!followOnly || ChoiceTree.IsFollowUp(c)));
        }
        public bool NextRerollFree => S.FreeRerolls > 0;

        /// <summary>리롤 — 특성 '현명한 선택' 무료 리롤을 먼저 쓰고, 없으면 광고(프로토타입: 즉시 지급).</summary>
        public void RerollChoice()
        {
            if (!CanReroll) return;
            var cards = RollChoices(Choice.Group, Choice.Cards);
            if (!cards.Any(c => !Choice.Cards.Contains(c))) return;
            Choice.Cards = cards;
            if (S.FreeRerolls > 0) S.FreeRerolls--;
            else Choice.AdRerollsLeft--;
            var receipt = Receipt(ChoiceId(Choice), true);
            if (receipt != null)
            {
                receipt.Rolls++;
                receipt.Free = S.FreeRerolls;
                receipt.Ads = Choice.AdRerollsLeft;
                receipt.Cards = Choice.Cards.Select(c => c.Key).ToList();
                Meta.Outgame.Save();
            }
            Raise();
        }

        /// <summary>이 카드를 고르면 빠지는 (지금 가진) 기술 이름들 — 없으면 null.</summary>
        public string ReplaceTargetName(ChoiceRow c)
        {
            var names = (c.ReplaceSkills ?? new string[0]).Where(S.RunSkills.Contains)
                .Select(k => DB.Skills.TryGetValue(k, out var sk) ? DB.Text(sk.NameKey, sk.Key) : k).ToList();
            return names.Count > 0 ? string.Join(", ", names) : null;
        }

        public void PickChoice(int index)
        {
            if (Choice == null || index < 0 || index >= Choice.Cards.Count) return;
            var c = Choice.Cards[index];
            bool upper = Choice.Upper;
            Choice = null;
            S.ChoicePicks[c.Key] = S.ChoicePicks.TryGetValue(c.Key, out var n) ? n + 1 : 1;
            S.AcquiredChoices.Add(c.Key);
            TraceRun("pick", c.Key, S.AcquiredChoices.Count.ToString());
            var card = Log.Add(upper ? LogStyle.Great : LogStyle.Buff, LogBadge.None,
                $"{(upper ? "상위 선택지" : "선택지")} {Josa.EulReul(Rt.Reward(DB.Text(c.NameKey, c.Key)))} 얻었습니다.");
            if (!string.IsNullOrEmpty(c.SkillKey))
            {
                var replaced = (c.ReplaceSkills ?? new string[0]).Where(S.RunSkills.Contains).ToList();
                if (replaced.Count > 0)
                {
                    card.Chip("blue", "Refresh", "교체: " + ReplaceTargetName(c));
                    foreach (var r in replaced) RemoveSkill(r);
                }
                AddSkill(c.SkillKey);
                card.Chip("blue", "Star", DB.Text(DB.Skills[c.SkillKey].NameKey, c.SkillKey));
                S.Recompute();
            }
            var steps = c.EffectKeys.Select(k => (Action)(() => ApplyEffect(k, card))).ToList();
            _steps.InsertRange(0, steps);
            Proceed();
        }

        void AddSkill(string key)
        {
            if (!DB.Skills.TryGetValue(key, out var sk) || S.RunSkills.Contains(key)) return;
            S.RunSkills.Add(key);
            foreach (var l in sk.LinkedSkills) AddSkill(l);
        }

        void RemoveSkill(string key)
        {
            if (!S.RunSkills.Remove(key)) return;
            if (DB.Skills.TryGetValue(key, out var sk)) foreach (var l in sk.LinkedSkills) RemoveSkill(l);
        }

        // ------------------------------------------------------------------ 상인

        // 다음날을 누르기 전과 당일 전투 직전은 같은 준비 기회다. 판정이나 전투 난수는 쓰지 않는다.
        public int PreparationDay => S.Day + (Phase == RunPhase.Ready && Started ? 1 : 0);
        public bool CanOpenWorkshop => Started && !HasPrompt && Result == null && (CanNextDay || AwaitingBattleStart)
            && PreparationDay <= S.TotalDays && S.WorkshopDay < PreparationDay;

        public void OpenWorkshop()
        {
            if (CanOpenWorkshop) OpenShop("SH_Camp");
        }

        public float RepairCapacity(RunEffectRow effect) =>
            S.BarricadeMax * Mathf.Clamp01(effect.Value * S.RepairMul / 10000f);

        // 수리량 보너스 포함, 실제로 채울 수 있는 분량만 올림 결제. 가득 찼으면 표시 가격을 두고 잠근다.
        int RepairPrice(int price, RunEffectRow effect)
        {
            if (effect?.EffectType != "BarricadeRepair" || S.BarricadeHp >= S.BarricadeMax) return price;
            float portion = (S.BarricadeMax - S.BarricadeHp) / RepairCapacity(effect);
            return Mathf.Clamp(Mathf.CeilToInt(price * portion - 0.0001f), 1, price);
        }

        void OpenShop(string groupKey)
        {
            if (!DB.EventShopGroups.TryGetValue(groupKey, out var g) || !DB.EventShops.TryGetValue(groupKey, out var rows)) return;
            var sp = new ShopPrompt { Group = g };
            var stock = sp.IsWorkshop ? rows : S.Rng.WeightedDistinct(rows.Where(x => !OffDeckSummon(x)).ToList(), x => x.Weight, g.ProductCount);
            foreach (var r in stock)
            {
                int price = r.BaseCost + r.CostPerDay * (S.Day - 1);
                if (!DB.RunEffects.TryGetValue(r.EffectKey, out var effect)) continue;
                if (sp.IsWorkshop)
                {
                    if (effect.EffectType == "BarricadeRepair") price += S.WorkshopRepairs * DB.EventRuleInt("CampRepairStep", 20);
                    else if (effect.EffectType == "MinionStarUp") price *= 1 << ((S.Board.PromotionTarget?.Star ?? 1) - 1);
                    else if (effect.EffectType == "StatMod") price += S.WorkshopTraining * DB.EventRuleInt("CampTrainStep", 120);
                    else continue;
                }
                var o = new ShopOffer { Row = r, Effect = effect, Price = price, OriginalPrice = price };
                if (!sp.IsWorkshop && S.Rng.Chance(g.DiscountChance))
                {
                    o.Discounted = true;
                    o.Price = Mathf.RoundToInt(price * (1f - g.DiscountRate / 10000f));
                }
                if (!o.PayWithHp)
                {
                    o.Price = RepairPrice(o.Price, o.Effect);
                    o.OriginalPrice = RepairPrice(o.OriginalPrice, o.Effect);
                }
                sp.Offers.Add(o);
            }
            if (groupKey == "SH_Starter")
            {
                // 소드램이 덱에 없더라도 특가 3칸을 유지한다.
                if (sp.Offers.Count < 3)
                {
                    var entry = rows.First(r => r.EffectKey == "RE_Summon_Sword_1");
                    sp.Offers.Add(new ShopOffer { Row = entry, Effect = DB.RunEffects["RE_Summon_Random_1"], Price = entry.BaseCost, OriginalPrice = entry.BaseCost });
                }
                sp.Offers.Sort((a,b) => a.Price.CompareTo(b.Price));
            }
            Shop = sp;
            Raise();
        }

        /// <summary>편성에 없는 램을 소환하는 상품 — 소환은 편성 5마리 안에서만 (v0.8).</summary>
        bool OffDeckSummon(EventShopRow r) =>
            DB.RunEffects.TryGetValue(r.EffectKey ?? "", out var e) && e.EffectType == "SummonMinion" &&
            !string.IsNullOrEmpty(e.RefKey) && e.RefKey != "Random" && !S.Loadout.UnlockedMinions.Contains(e.RefKey);

        public string ShopLockReason(ShopOffer o)
        {
            if (o.Effect == null) return "상품 없음";
            if (o.Effect.EffectType == "MinionStarUp" && !S.Board.CanStarUp) return "대상 없음";
            if (o.Effect.EffectType == "HeroHeal" && S.HeroHp - (o.PayWithHp ? o.Price : 0) >= S.HeroMaxHp) return "체력 가득 참";
            if (o.Effect?.EffectType == "BarricadeRepair" && S.BarricadeHp >= S.BarricadeMax) return "수리 불필요";
            if (o.PayWithHp) return S.HeroHp - o.Price < 1f ? "체력 부족" : null;
            return S.Coin < o.Price ? "양털 부족" : null;
        }

        public bool CanBuy(ShopOffer o) => ShopLockReason(o) == null;

        public void BuyShop(int index)
        {
            if (Shop == null || index < 0 || index >= Shop.Offers.Count) return;
            var o = Shop.Offers[index];
            if (!CanBuy(o) || Result != null) return;
            bool workshop = Shop.IsWorkshop;
            if (workshop)
            {
                S.WorkshopDay = PreparationDay;
                if (o.Effect.EffectType == "BarricadeRepair") S.WorkshopRepairs++;
                else if (o.Effect.EffectType == "StatMod") S.WorkshopTraining++;
            }
            Shop = null;
            if (o.PayWithHp) { S.DamageHero(o.Price); StatPing?.Invoke("hp-"); }
            else { S.GainCoin(-o.Price); StatPing?.Invoke("coin-"); }
            var name = DB.Text(o.Effect?.Key + "_Name", o.Row.EffectKey);
            var card = Log.Add(LogStyle.Buff, LogBadge.None, workshop ? $"양털 공방 · {Rt.Reward(name)}" :
                $"상인에게서 {Josa.EulReul(Rt.Reward(name))} 샀습니다.");
            card.Chip("red", o.PayWithHp ? "Heart" : "Coin", o.PayWithHp ? $"체력 -{o.Price}" : $"양털 -{o.Price}");
            if (workshop)
            {
                ApplyEffect(o.Effect.Key, card);
                Checkpoint?.Invoke(AwaitingBattleStart ? RunSaveMode.BattleStart : RunSaveMode.Ready);
                Raise();
                return;
            }
            _steps.Insert(0, () => ApplyEffect(o.Effect.Key, card));
            Proceed();
        }

        public void SkipShop()
        {
            if (Shop == null) return;
            bool workshop = Shop.IsWorkshop;
            Shop = null;
            if (workshop) { Raise(); return; }
            Log.Add(LogStyle.Normal, LogBadge.None, "상인을 그냥 지나쳤습니다.");
            Proceed();
        }

        // ------------------------------------------------------------------ 웨이브

        public BossInfo TodayBoss()
        {
            if (!DB.WaveGroups.TryGetValue(S.Today.WaveGroupKey, out var rows)) return null;
            foreach (var r in rows)
                if (DB.Units.TryGetValue(S.WaveUnitKey(r), out var u) && u.UnitType == "Boss")
                    return new BossInfo { UnitKey = u.Key, Name = DB.Text(u.NameKey, u.Key) };
            return null;
        }

        public class BossInfo { public string UnitKey, Name; }

        void PrepareWave() => PrepareWave(checkpoint: true);

        void PrepareWave(bool checkpoint)
        {
            // 그날 판정 · 이벤트 · 선택지가 모두 끝난 상태를 저장 — 전투 중에 꺼져도 이 웨이브를 처음부터 다시 하고,
            // 판정 · 이벤트를 다시 굴리지는 못한다
            if (checkpoint) Checkpoint?.Invoke(RunSaveMode.BattleStart);
            if (_manualBattleStart) AwaitingBattleStart = true;
            else StartWave();
        }

        public void ConfirmBattleStart()
        {
            if (!AwaitingBattleStart || Result != null || HasPrompt) return;
            AwaitingBattleStart = false;
            StartWave();
        }

        void StartWave()
        {
            S.Rng.Reseed(unchecked(S.Seed * 486187739 + S.Day * 7919 + 1));
            _waveStartingHp = S.HeroHp;
            _waveStartKills = S.Kills;
            _waveStartRepairPulse = S.PendingRepairPulse;
            _waveStartGuards = S.FenceGuards;
            _waveStartKillExp = S.KillExp;
            _waveStartBuffs.Clear();
            foreach (var m in S.Board.All())
                if (m.PendingBuffs.Count > 0) _waveStartBuffs.Add((m, m.PendingBuffs.ToList()));
            _origin = null;
            _waveFrame = 0;
            _moves.Clear();
            if (!S.ReviveUsed) _origin = RunSave.Capture(this, RunSaveMode.BattleStart);
            Battle = new BattleWorld(S);
            TraceRun("wave_start", S.Today.WaveGroupKey);
            Journey?.Battle(S.Day);
            Phase = RunPhase.Battle;
            _battleAcc = 0f;
            _endDelay = 0f;
            var boss = TodayBoss();
            if (boss != null)
            {
                Log.Add(LogStyle.Fail, LogBadge.Boss, $"{Josa.IGa(Rt.Threat(boss.Name))} 나타났습니다! 시간 안에 처치하세요.");
                if (DB.Loc.TryGetValue(boss.UnitKey + "_ArrivalStory", out var arrival))
                    Log.Add(LogStyle.Plain, LogBadge.Boss, arrival);
                Flash?.Invoke("boss");
            }
            else if (S.TodayRule.WaveType == "Elite")
                    {
                        var elite = DB.WaveGroups[S.Today.WaveGroupKey].FirstOrDefault(a => DB.Units.TryGetValue(S.WaveUnitKey(a), out var u) && u.UnitType == "Elite");
                        Log.Add(LogStyle.Plain, LogBadge.None, $"{Rt.Threat(elite == null ? "정예 늑대" : DB.UnitName(S.WaveUnitKey(elite)))} 출현 · 울타리를 지키세요.");
                    }
            else
                Log.Add(LogStyle.Plain, LogBadge.None, $"{Rt.Threat("늑대 무리")}가 쳐들어옵니다! 울타리를 지키세요.");
            Raise();
        }

        /// <summary>뷰가 매 프레임 (실제 dt × 배속) 으로 부른다. 고정 간격으로 시뮬레이션을 진행한다.</summary>
        public void Tick(float scaledDt)
        {
            if (Phase != RunPhase.Battle || Battle == null) return;
            _battleAcc += Mathf.Min(scaledDt, 0.25f);
            while (_battleAcc >= BattleWorld.FixedDt)
            {
                _battleAcc -= BattleWorld.FixedDt;
                if (!Battle.Ended) _waveFrame++;
                Battle.Step(BattleWorld.FixedDt);
                if (Battle.Ended)
                {
                    _endDelay += BattleWorld.FixedDt;
                    if (_endDelay >= 0.9f) { OnWaveEnded(); return; }
                }
            }
        }

        /// <summary>시뮬레이션만 빠르게 끝까지 돌림 (테스트 · 자동 진행).</summary>
        public void RunBattleToEnd(float maxSeconds = 200f)
        {
            if (Phase != RunPhase.Battle) return;
            float t = 0f;
            while (Phase == RunPhase.Battle && t < maxSeconds)
            {
                Tick(0.1f);
                t += 0.1f;
                Battle?.Events.Clear();
            }
        }

        void OnWaveEnded()
        {
            var w = Battle;
            var rule = w.Rule;
            LastOutcome = w.Outcome;
            TraceRun("wave_end", w.Outcome.ToString());
            if (w.Outcome == BattleOutcome.HeroDead) TraceRun("death", w.Outcome.ToString());
            _lastBossPercent = w.Boss == null ? -1 : Mathf.CeilToInt(w.Boss.HpRatio * 100f);
            S.RetryBossHealth = 1f;
            Phase = RunPhase.Resolving;
            bool finalBoss = rule.WaveType == "FinalBoss";
            bool defeat = false, noRevive = false;
            string detail = null;

            switch (w.Outcome)
            {
                case BattleOutcome.Timeout:
                {
                    int remain = w.RemainingAliveCount();
                    float dmg = Mathf.Round(w.RemainingTimeoutDamage() * Mathf.Max(0f, 1f - S.Player.R(StatKind.TimeoutDamageReduce)));
                    S.DamageHero(dmg);
                    detail = $"남은 늑대 {remain}마리";
                    StatPing?.Invoke("hp-");
                    Flash?.Invoke("hurt");
                    break;
                }
                case BattleOutcome.BossEscaped:
                {
                    if (rule.BossFailRule == "Defeat")
                    {
                        // 최종 보스를 놓치면 즉시 패배 — 부활 없음 (전투 기획서 p.07)
                        detail = $"{TodayBoss()?.Name ?? "보스"} 이탈";
                        defeat = true;
                        noRevive = true;
                        break;
                    }
                    float big = S.HeroMaxHp * rule.BossFailDamageRate / 10000f;
                    float escort = w.RemainingTimeoutDamage() * Mathf.Max(0f, 1f - S.Player.R(StatKind.TimeoutDamageReduce));
                    float dmg = Mathf.Round(big + escort);
                    S.DamageHero(dmg);
                    detail = $"{TodayBoss()?.Name ?? "보스"} 이탈";
                    StatPing?.Invoke("hp-");
                    Flash?.Invoke("hurt");
                    break;
                }
                case BattleOutcome.HeroDead:
                    defeat = true;
                    break;
            }

            if (S.HeroHp <= 0f) defeat = true;
            int coin = 0;
            if (!defeat)
            {
                _todayCleared = true;
                w.FireWaveEnd();
                Journey?.Wave(S.Day, w.IsBossWave, w.Outcome == BattleOutcome.Cleared);
                if (w.Outcome == BattleOutcome.Cleared || rule.GiveRewardOnFail)
                {
                    coin = Mathf.RoundToInt(S.Today.RunCoinReward * S.CoinGainMul);
                    S.GainCoin(coin);
                    StatPing?.Invoke("coin+");
                }
            }
            else S.HeroHp = 0f;

            string outcome = w.Outcome == BattleOutcome.Cleared ? "방어 성공" : w.Outcome == BattleOutcome.HeroDead ? "영웅 쓰러짐"
                : w.Outcome == BattleOutcome.Timeout ? "시간 초과" : "보스 이탈";
            int health = Mathf.CeilToInt(100f * S.HeroHp / Mathf.Max(1f, S.HeroMaxHp));
            string healthText = Mathf.Approximately(S.HeroHp, _waveStartingHp) ? $"영웅 체력 {health}% 유지" : $"남은 영웅 체력 {health}%";
            string stats = $"{S.Kills - _waveStartKills}마리 처치 · {healthText}";
            S.WaveSummary = $"{S.Day}일차 {outcome} · {stats}" + (coin > 0 ? $" · 양털 +{coin}" : "");
            string title = $"{S.Day}일차 {outcome}";
            if (w.IsBossWave && w.Outcome == BattleOutcome.Cleared) title += $" · {TodayBoss()?.Name ?? "보스"} 격파";
            var card = Log.Add(w.Outcome == BattleOutcome.Cleared ? LogStyle.Normal : LogStyle.Fail, LogBadge.None,
                title + "\n" + stats + (detail == null ? "" : " · " + detail));
            if (coin > 0) card.Chip("gold", "Coin", $"양털 +{coin}");
            if (w.Outcome == BattleOutcome.Cleared && w.BestMinionHitCount >= 2)
                card.Chip("blue", "Sword", $"{w.BestMinionName} · 한 공격 {w.BestMinionHitCount}마리 명중");
            if (w.Outcome == BattleOutcome.Cleared && w.Boss != null && DB.Loc.TryGetValue(w.Boss.Def.Key + "_ClearStory", out var farewell))
                card.Text += "\n" + farewell;
            if (defeat)
            {
                AwaitingRevive = !noRevive && !S.ReviveUsed && DB.RuleInt("ReviveCount", 1) > 0;
                if (!AwaitingRevive || w.Outcome != BattleOutcome.HeroDead) Battle = null;
                if (!AwaitingRevive) Finish(false, false);
                else Checkpoint?.Invoke(RunSaveMode.Revive);
                Raise();
                return;
            }


            Battle = null;

            if (finalBoss && w.Outcome == BattleOutcome.Cleared)
            {
                Finish(true, false);
                Raise();
                return;
            }
            if (S.Day >= S.TotalDays)
            {
                Finish(true, false);
                Raise();
                return;
            }

            Phase = RunPhase.Ready;
            // 웨이브 보상 선택지 — 보스 날은 WaveRule.RewardChoiceGroup, 그 밖의 날은 StageDay.ClearChoiceGroup (선택지 트리 v0.5)
            if (w.Outcome == BattleOutcome.Cleared || rule.GiveRewardOnFail) OpenWaveReward(checkpoint: true);
            Raise();
        }

        /// <summary>
        /// 오늘 웨이브 보상 카드를 연다 (없는 날은 아무것도 안 함). 카드를 고르기 전에 앱이 꺼져도 이긴 전투를 다시 하지 않게
        /// 먼저 저장하고, 이어 하면 같은 카드가 나오도록 난수를 다시 정한다.
        /// </summary>
        void OpenWaveReward(bool checkpoint, string pendingGroup = null)
        {
            var rule = S.TodayRule;
            bool bossReward = !string.IsNullOrEmpty(rule.RewardChoiceGroup);
            string group = bossReward ? rule.RewardChoiceGroup : S.Today.ClearChoiceGroup;
            if (!string.IsNullOrEmpty(pendingGroup))
            {
                group = pendingGroup;
                bossReward = group == DB.WaveRules["WR_Boss"].RewardChoiceGroup;
            }
            if (string.IsNullOrEmpty(group)) return;
            _afterSteps = null;
            S.Rng.Reseed(unchecked(S.Seed * 486187739 + S.Day * 7919 + 2));
            if (checkpoint) Checkpoint?.Invoke(RunSaveMode.WaveReward);
            OpenChoice(group, bossReward ? ChoiceSource.Boss : ChoiceSource.WaveClear);
        }

        // ------------------------------------------------------------------ 부활 · 종료

        public int WaveStartKills => _waveStartKills;
        public float ReviveHealthFraction => DB.RuleInt("ReviveHpRate", 10000) / 10000f;

        public void Revive()
        {
            if (!AwaitingRevive || S.ReviveUsed) return;
            AwaitingRevive = false;
            S.ReviveUsed = true;
            TraceRun("revive", LastOutcome.ToString());
            S.HeroHp = S.HeroMaxHp * ReviveHealthFraction;
            Log.Add(LogStyle.Buff, LogBadge.None, "영웅이 다시 일어섰습니다!")
                .Chip("green", "Heart", "영웅 체력 100%");
            if (Battle != null)
            {
                Battle.Outcome = BattleOutcome.None;
                Phase = RunPhase.Battle;
                _battleAcc = _endDelay = 0f;
                Checkpoint?.Invoke(RunSaveMode.BattleStart);
            }
            else if (LastOutcome == BattleOutcome.Timeout || LastOutcome == BattleOutcome.BossEscaped)
            {
                // 제한 시간이 끝난 뒤 정산 피해로 쓰러진 경우, 이미 끝난 전투나 피해를 반복하지 않는다.
                CompleteDay(S.TodayRule.GiveRewardOnFail, timedOut: true);
            }
            else
            {
                // 구버전은 전투 프레임을 저장하지 않았다. 기존처럼 그날만 재시작한다.
                S.Kills = _waveStartKills;
                S.PendingRepairPulse = _waveStartRepairPulse;
                S.FenceGuards = _waveStartGuards;
                S.KillExp = _waveStartKillExp;
                if (_lastBossPercent >= 0) S.RetryBossHealth = Mathf.Max(.01f, _lastBossPercent / 100f);
                foreach (var (minion, buffs) in _waveStartBuffs)
                {
                    minion.PendingBuffs.Clear();
                    minion.PendingBuffs.AddRange(buffs);
                }
                Checkpoint?.Invoke(RunSaveMode.BattleStart);
                StartWave();
                return;
            }
            Raise();
        }

        public void GiveUp()
        {
            if (Result != null) return;
            AwaitingRevive = false;
            Choice = null; Shop = null; Overflow = null; Judge = null; Scene = null;
            Battle = null;
            _steps.Clear();
            _afterSteps = null;
            Finish(false, true);
            Raise();
        }

        public void DeclineRevive()
        {
            if (!AwaitingRevive) return;
            AwaitingRevive = false;
            Battle = null;
            Finish(false, false);
            Raise();
        }

        void Finish(bool victory, bool gaveUp)
        {
            AwaitingBattleStart = false;
            Phase = RunPhase.Finished;
            TraceRun("result", gaveUp ? "gave_up" : victory ? "victory" : LastOutcome.ToString());
            Journey?.Finish(S.Day, S.RunId, victory, gaveUp);
            Result = new RunResult
            {
                Cause = LastOutcome, BossHealthPercent = _lastBossPercent,
                Victory = victory,
                GaveUp = gaveUp,
                // 오늘 웨이브를 막고 '다음날'을 기다리다 포기했으면 오늘까지 버틴 것으로 친다 (로비 '이어하기' 문구와 같게)
                SurvivedDays = victory ? S.TotalDays : gaveUp && _todayCleared ? S.Day : Mathf.Max(0, S.Day - 1),
                Kills = S.Kills,
                KillExp = S.KillExp,
                CoinEarned = S.CoinEarned,
                ChoicesPicked = S.ChoicePicks.Values.Sum(),
                Tier3Picked = S.ChoicePicks.Where(kv => DB.Choices.TryGetValue(kv.Key, out var c) && c.Tier == 3).Sum(kv => kv.Value),
                FusionPicked = S.ChoicePicks.Where(kv => DB.Choices.TryGetValue(kv.Key, out var c) && c.Tier >= 4).Sum(kv => kv.Value),
            };
        }
    }
}
