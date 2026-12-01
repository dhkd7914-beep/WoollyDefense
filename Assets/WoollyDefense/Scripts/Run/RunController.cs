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

    public class ChoicePrompt
    {
        public ChoiceGroupRow Group;
        public ChoiceSource Source;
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
        public List<ShopOffer> Offers = new List<ShopOffer>();
    }

    public class OverflowPrompt
    {
        public RunMinion NewMinion;
        public bool ReplaceMode;
    }

    public class RunResult
    {
        public bool Victory;
        public bool GaveUp;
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
        public readonly RunState S;
        public readonly RunLog Log = new RunLog();
        public RunPhase Phase { get; private set; } = RunPhase.Ready;

        public JudgePrompt Judge { get; private set; }
        public ChoicePrompt Choice { get; private set; }
        public ShopPrompt Shop { get; private set; }
        public OverflowPrompt Overflow { get; private set; }
        public BattleWorld Battle { get; private set; }
        public RunResult Result { get; private set; }

        public bool AwaitingRevive { get; private set; }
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
        LogCard _lastCard;

        public RunController(RunState s)
        {
            S = s;
        }

        /// <summary>1일차를 시작했는지 (아니면 아직 시작 화면).</summary>
        public bool Started => _started;

        /// <summary>저장한 런을 이어서 — '다음날'을 기다리던 그 시점으로 돌아간다.</summary>
        public void Resume(RunSave sv)
        {
            _started = sv.Started;
            sv.RestoreLog(Log);
            Log.Add(LogStyle.Normal, LogBadge.None, $"이어서 진행합니다. {Rt.Reward(S.Day + "일차")}까지 버텼습니다!");
            Phase = RunPhase.Ready;
            Raise();
        }

        public void Begin()
        {
            S.Day = 1;
            Log.NewDay(1, S.IsBossDay(1));
            var sname = DB.Text(S.Stage.NameKey, S.Stage.Key);
            Log.Add(LogStyle.Normal, LogBadge.None, $"어서 오세요, {Rt.Ally("대장")}! {Josa.EuRo(sname)} {Rt.Threat("늑대 무리")}가 몰려온다는 소식입니다.");
            Log.Add(LogStyle.Normal, LogBadge.None, $"{Rt.Reward(S.TotalDays + "일")}만 버티면 왕국의 지원군이 도착합니다. 울타리를 지켜 주세요!");
            Phase = RunPhase.Ready;
            Raise();
        }

        void Raise() => Changed?.Invoke();

        // ------------------------------------------------------------------ 다음날 · 판정

        public bool CanNextDay => Phase == RunPhase.Ready && !HasPrompt && Result == null;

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
            // 날마다 시드 고정 — 앱이 꺼졌다 이어 해도 같은 날 판정 · 이벤트가 같다
            S.Rng.Reseed(unchecked(S.Seed * 486187739 + S.Day * 7919));
            Judge = MakeJudge();
            Phase = RunPhase.Judging;
            Raise();
        }

        public JudgePrompt MakeJudge(bool roll = true)
        {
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
            if (Phase != RunPhase.Judging || Judge == null) return;
            var res = Judge.Result;
            Judge = null;
            Phase = RunPhase.Resolving;
            if (S.NoFailDays > 0) S.NoFailDays--;
            S.FailStreak = res == JudgeResult.Fail ? S.FailStreak + 1 : 0;
            if (res == JudgeResult.Fail) Flash?.Invoke("fail");
            if (res == JudgeResult.Great) { Flash?.Invoke("great"); FireJudgeGreat(); }

            var ev = PickEvent(res);
            _afterSteps = StartWave;
            if (ev != null) ApplyEvent(ev, res);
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
            if (cands.Count == 0) return null;
            var pick = S.Rng.Weighted(cands, r => r.Weight);
            S.EventPicks[pick.EventKey] = S.EventPicks.TryGetValue(pick.EventKey, out var c) ? c + 1 : 1;
            return DB.Events[pick.EventKey];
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
            _lastCard = card;
            if (_pendingJudgeChip.HasValue)
            {
                card.Chip("gold", "Clover", $"네잎클로버 양털 +{_pendingJudgeChip.Value}");
                _pendingJudgeChip = null;
            }
            bool fromFail = res == JudgeResult.Fail;
            var steps = ev.EffectKeys.Select(k => (Action)(() => ApplyEffect(k, card, fromFail))).ToList();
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
        {
            if (!DB.RunEffects.TryGetValue(key, out var e)) return;
            string chipText = DB.Text(e.ChipTextKey, null);
            string color = e.ChipColor ?? "";
            switch (e.EffectType)
            {
                case "HeroHeal":
                {
                    float amt = S.HeroMaxHp * e.Value / 10000f;
                    S.HealHero(amt);
                    card?.Chip("red", "Heart", chipText ?? $"체력 +{Mathf.RoundToInt(amt)}");
                    StatPing?.Invoke("hp+");
                    break;
                }
                case "HeroDamage":
                {
                    float amt = S.HeroMaxHp * e.Value / 10000f;
                    S.DamageHero(amt, (fromFail && DB.EventRuleInt("FailMinHeroHp", 1) > 0) || _sceneNoDeath);
                    card?.Chip("red", "Heart", (chipText ?? "체력") + $" (-{Mathf.RoundToInt(amt)})");
                    StatPing?.Invoke("hp-");
                    break;
                }
                case "BarricadeRepair":
                    S.RepairBarricade(S.BarricadeMax * e.Value / 10000f);
                    card?.Chip(color, "Fence", chipText ?? "내구도 수리");
                    break;
                case "BarricadeDamage":
                    S.BarricadeHp = Mathf.Max(0f, S.BarricadeHp - S.BarricadeMax * e.Value / 10000f);
                    card?.Chip("red", "Fence", chipText ?? "내구도 감소");
                    break;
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
                    S.Mods.Add(new RunMod { Target = e.Target, Stat = k, IsRate = e.ApplyType == "Rate", Value = e.Value, DaysLeft = e.DurationDays, SourceKey = e.Key });
                    S.Recompute();
                    card?.Chip(string.IsNullOrEmpty(color) ? "blue" : color, StatIcon(k), chipText ?? e.Key);
                    StatPing?.Invoke(e.Value >= 0 ? "atk+" : "atk-");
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
                        var up = S.Board.StarUpLowest(merges);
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
                    OpenChoice(e.RefKey);
                    break;
                case "OpenShop":
                    OpenShop(e.RefKey);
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
                card.Chip("green", "Sheep:" + unitKey, $"{m.Name} {star}성 소환");
            }
            var merges = new List<MergeInfo>();
            var res = S.Board.Summon(m, merges, out int slot);
            if (res == SummonOutcome.Overflow)
            {
                Overflow = new OverflowPrompt { NewMinion = m };
                Raise();
                return;
            }
            if (res == SummonOutcome.Placed) Summoned?.Invoke(m, slot);
            HandleMerges(merges);
            StatPing?.Invoke("minion");
        }

        void HandleMerges(List<MergeInfo> merges)
        {
            foreach (var mi in merges)
            {
                // OnMerge (방울 목걸이) — 머지된 미니언 버프는 다음 웨이브 시작 때 적용
                foreach (var key in S.AllSkills)
                {
                    if (!DB.Skills.TryGetValue(key, out var sk) || sk.TriggerType != "OnMerge") continue;
                    foreach (var fk in sk.EffectKeys)
                        if (DB.SkillEffects.TryGetValue(fk, out var fx) && fx.SkillEffectType == "ApplyBuff")
                            mi.Result.PendingBuffs.Add(new PendingBuff { BuffKey = fx.BuffKey, Time = fx.BuffTime });
                }
                Log.Add(LogStyle.Buff, LogBadge.None, $"MERGE! {Josa.IGa(Rt.Ally(mi.Result.Name))} {Rt.Reward(mi.Result.Star + "성")}이 되었습니다.")
                   .Chip("blue", "Star", $"{mi.Result.Name} {mi.Result.Star}성");
                Merged?.Invoke(mi);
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
            if (merges.Count == 0) Summoned?.Invoke(Overflow.NewMinion, slot);
            Overflow = null;
            HandleMerges(merges);
            Proceed();
        }

        // ------------------------------------------------------------------ 선택지

        void OpenChoice(string groupKey, ChoiceSource source = ChoiceSource.Event)
        {
            if (!DB.ChoiceGroups.TryGetValue(groupKey, out var g)) return;
            var cp = new ChoicePrompt { Group = g, Source = source, AdRerollsLeft = g.RerollType == "AD" ? g.RerollLimit : 0 };
            cp.Cards = RollChoices(g);
            if (cp.Cards.Count == 0) return;
            Choice = cp;
            Raise();
        }

        /// <summary>
        /// 선택지 카드 뽑기 (선택지 트리 v0.5) — ChoiceGroup.PoolKeys 를 합친 풀에서, 단계 범위(MinTier ~ MaxTier)와
        /// 선행 조건(ChoiceTree.Eligible)을 통과한 카드만. 먼저 '이어지는 카드'를 FollowUpSlots 장 뽑고 나머지를 채운 뒤 섞는다.
        /// 선행 선택지를 채운 후속 카드는 가중치 × EventRule.FollowUpWeightMul.
        /// </summary>
        List<ChoiceRow> RollChoices(ChoiceGroupRow g)
        {
            var cands = new List<ChoiceRow>();
            foreach (var pk in g.PoolKeys ?? new string[0])
                if (DB.ChoicesByPool.TryGetValue(pk, out var pool))
                    foreach (var c in pool) if (!cands.Contains(c) && ChoiceOk(c, g)) cands.Add(c);
            int n = g.CardCount > 0 ? g.CardCount : DB.EventRuleInt("ChoiceCardCount", 3);
            float mul = DB.EventRuleInt("FollowUpWeightMul", 10000) / 10000f;
            Func<ChoiceRow, float> weight = c => c.Weight * (ChoiceTree.HasChoicePrereq(c) ? mul : 1f);
            var picks = new List<ChoiceRow>();
            int slots = Mathf.Clamp(g.FollowUpSlots, 0, n);
            if (slots > 0) picks.AddRange(S.Rng.WeightedDistinct(cands.Where(ChoiceTree.IsFollowUp).ToList(), weight, slots));
            picks.AddRange(S.Rng.WeightedDistinct(cands.Where(c => !picks.Contains(c)).ToList(), weight, n - picks.Count));
            S.Rng.Shuffle(picks);
            return picks;
        }

        bool ChoiceOk(ChoiceRow c, ChoiceGroupRow g)
        {
            // 기술 카드(Tier 1 이상)는 선택지 등급의 단계 범위 안에서만 (MaxTier 0 = 범위 없음)
            if (c.Tier >= 1 && g.MaxTier > 0 && (c.Tier < g.MinTier || c.Tier > g.MaxTier)) return false;
            return ChoiceTree.Eligible(S, c, out _);
        }

        public bool CanReroll => Choice != null && (S.FreeRerolls > 0 || Choice.AdRerollsLeft > 0);
        public bool NextRerollFree => S.FreeRerolls > 0;

        /// <summary>리롤 — 특성 '현명한 선택' 무료 리롤을 먼저 쓰고, 없으면 광고(프로토타입: 즉시 지급).</summary>
        public void RerollChoice()
        {
            if (!CanReroll) return;
            if (S.FreeRerolls > 0) S.FreeRerolls--;
            else Choice.AdRerollsLeft--;
            var cards = RollChoices(Choice.Group);
            if (cards.Count > 0) Choice.Cards = cards;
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

        void OpenShop(string groupKey)
        {
            if (!DB.EventShopGroups.TryGetValue(groupKey, out var g) || !DB.EventShops.TryGetValue(groupKey, out var rows)) return;
            var sp = new ShopPrompt { Group = g };
            foreach (var r in S.Rng.WeightedDistinct(rows, x => x.Weight, g.ProductCount))
            {
                int price = r.BaseCost + r.CostPerDay * (S.Day - 1);
                var o = new ShopOffer { Row = r, Effect = DB.RunEffects.TryGetValue(r.EffectKey, out var re) ? re : null, Price = price, OriginalPrice = price };
                if (S.Rng.Chance(g.DiscountChance))
                {
                    o.Discounted = true;
                    o.Price = Mathf.RoundToInt(price * (1f - g.DiscountRate / 10000f));
                }
                sp.Offers.Add(o);
            }
            Shop = sp;
            Raise();
        }

        public bool CanBuy(ShopOffer o) => o.PayWithHp ? S.HeroHp - o.Price >= 1f : S.Coin >= o.Price;

        public void BuyShop(int index)
        {
            if (Shop == null || index < 0 || index >= Shop.Offers.Count) return;
            var o = Shop.Offers[index];
            if (!CanBuy(o)) return;
            Shop = null;
            if (o.PayWithHp) { S.DamageHero(o.Price); StatPing?.Invoke("hp-"); }
            else { S.GainCoin(-o.Price); StatPing?.Invoke("coin-"); }
            var name = DB.Text(o.Effect?.Key + "_Name", o.Row.EffectKey);
            var card = Log.Add(LogStyle.Buff, LogBadge.None, $"상인에게서 {Josa.EulReul(Rt.Reward(name))} 샀습니다.");
            card.Chip("red", o.PayWithHp ? "Heart" : "Coin", o.PayWithHp ? $"체력 -{o.Price}" : $"양털 -{o.Price}");
            _steps.Insert(0, () => ApplyEffect(o.Row.EffectKey, card));
            Proceed();
        }

        public void SkipShop()
        {
            if (Shop == null) return;
            Shop = null;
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

        void StartWave()
        {
            Battle = new BattleWorld(S);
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
                Log.Add(LogStyle.Plain, LogBadge.None, $"{Rt.Threat("붉은 늑대")}가 섞인 무리가 쳐들어옵니다! 울타리를 지키세요.");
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
            Phase = RunPhase.Resolving;
            bool finalBoss = rule.WaveType == "FinalBoss";
            bool defeat = false, noRevive = false;

            switch (w.Outcome)
            {
                case BattleOutcome.Cleared:
                    var clearCard = Log.Add(LogStyle.Normal, LogBadge.Clear, w.IsBossWave ? $"{Josa.EulReul(Rt.Threat(TodayBoss()?.Name ?? "보스"))} 쓰러뜨렸습니다!" : "늑대 무리를 막아냈습니다!");
                    if (w.Boss != null && DB.Loc.TryGetValue(w.Boss.Def.Key + "_ClearStory", out var farewell))
                        Log.Add(LogStyle.Plain, LogBadge.Boss, farewell);
                    if (w.BestMinionHitCount >= 2)
                        clearCard.Chip("blue", "Sword", $"{w.BestMinionName} · 한 공격으로 {w.BestMinionHitCount}마리 명중");
                    break;
                case BattleOutcome.Timeout:
                {
                    int remain = w.RemainingAliveCount();
                    float dmg = Mathf.Round(w.RemainingTimeoutDamage() * Mathf.Max(0f, 1f - S.Player.R(StatKind.TimeoutDamageReduce)));
                    S.DamageHero(dmg);
                    Log.Add(LogStyle.Fail, LogBadge.TimeOver, $"시간 초과! 남은 {Rt.Threat("늑대 " + remain + "마리")}가 영웅을 공격하고 물러났습니다.")
                       .Chip("red", "Heart", $"체력 -{dmg}");
                    StatPing?.Invoke("hp-");
                    Flash?.Invoke("hurt");
                    break;
                }
                case BattleOutcome.BossEscaped:
                {
                    if (rule.BossFailRule == "Defeat")
                    {
                        // 최종 보스를 놓치면 즉시 패배 — 부활 없음 (전투 기획서 p.07)
                        Log.Add(LogStyle.Fail, LogBadge.Fail, $"{Josa.EulReul(Rt.Threat(TodayBoss()?.Name ?? "보스"))} 막지 못했습니다…");
                        defeat = true;
                        noRevive = true;
                        break;
                    }
                    float big = S.HeroMaxHp * rule.BossFailDamageRate / 10000f;
                    float escort = w.RemainingTimeoutDamage() * Mathf.Max(0f, 1f - S.Player.R(StatKind.TimeoutDamageReduce));
                    float dmg = Mathf.Round(big + escort);
                    S.DamageHero(dmg);
                    Log.Add(LogStyle.Fail, LogBadge.Fail, $"{Josa.IGa(Rt.Threat(TodayBoss()?.Name ?? "보스"))} 마을을 휩쓸고 물러났습니다.")
                       .Chip("red", "Heart", $"체력 -{dmg}");
                    StatPing?.Invoke("hp-");
                    Flash?.Invoke("hurt");
                    break;
                }
                case BattleOutcome.HeroDead:
                    defeat = true;
                    break;
            }

            if (S.HeroHp <= 0f) defeat = true;
            if (defeat)
            {
                S.HeroHp = 0f;
                Battle = null;
                AwaitingRevive = !noRevive && !S.ReviveUsed && DB.RuleInt("ReviveCount", 1) > 0;
                if (!AwaitingRevive) Finish(false, false);
                Raise();
                return;
            }

            w.FireWaveEnd();
            bool rewarded = w.Outcome == BattleOutcome.Cleared || rule.GiveRewardOnFail;
            if (rewarded)
            {
                int coin = Mathf.RoundToInt(S.Today.RunCoinReward * S.CoinGainMul);
                S.GainCoin(coin);
                _lastCard = Log.Cards.Count > 0 ? Log.Cards[Log.Cards.Count - 1] : null;
                _lastCard?.Chip("", "Coin", $"양털 +{coin}");
                StatPing?.Invoke("coin+");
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
            bool bossReward = !string.IsNullOrEmpty(rule.RewardChoiceGroup);
            string rewardGroup = bossReward ? rule.RewardChoiceGroup : S.Today.ClearChoiceGroup;
            if (!string.IsNullOrEmpty(rewardGroup) && (w.Outcome == BattleOutcome.Cleared || rule.GiveRewardOnFail))
            {
                _afterSteps = null;
                OpenChoice(rewardGroup, bossReward ? ChoiceSource.Boss : ChoiceSource.WaveClear);
            }
            Raise();
        }

        // ------------------------------------------------------------------ 부활 · 종료

        /// <summary>광고 부활 (런당 1회) — 체력 100% · 울타리 30% 회복 · 그날 웨이브 다시 시작.</summary>
        public float ReviveHealthFraction => DB.RuleInt("ReviveHpRate", 10000) / 10000f;
        public float ReviveWallFraction => (DB.RuleInt("ReviveBarricadeRate", 3000) + S.Loadout.Meta.A(StatKind.ReviveBarricadeRate)) / 10000f;

        public void Revive()
        {
            if (!AwaitingRevive) return;
            AwaitingRevive = false;
            S.ReviveUsed = true;
            S.HeroHp = S.HeroMaxHp * ReviveHealthFraction;
            float barRate = ReviveWallFraction;
            S.RepairBarricade(S.BarricadeMax * barRate);
            Log.Add(LogStyle.Buff, LogBadge.None, "다시 일어섰습니다! 오늘의 늑대 무리를 다시 막아 냅시다.")
               .Chip("red", "Heart", "체력 100%").Chip("blue", "Fence", $"내구도 +{Mathf.RoundToInt(barRate * 100)}%");
            StartWave();
        }

        public void GiveUp()
        {
            if (Result != null) return;
            AwaitingRevive = false;
            Choice = null; Shop = null; Overflow = null; Judge = null;
            Battle = null;
            _steps.Clear();
            Finish(false, true);
            Raise();
        }

        public void DeclineRevive()
        {
            if (!AwaitingRevive) return;
            AwaitingRevive = false;
            Finish(false, false);
            Raise();
        }

        void Finish(bool victory, bool gaveUp)
        {
            Phase = RunPhase.Finished;
            Result = new RunResult
            {
                Victory = victory,
                GaveUp = gaveUp,
                SurvivedDays = victory ? S.TotalDays : Mathf.Max(0, S.Day - 1),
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
