using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;

namespace WoollyDefense.Run
{
    /// <summary>만남 이벤트 창의 단계 — 고르는 중 · 결과가 정해져 연출 중 · ‘광고 보고 한 번 더’ 제안.</summary>
    public enum SceneStage { Choosing, Revealed, Retry }

    /// <summary>만남 이벤트 버튼 한 개 — 오늘 값으로 계산한 비용 · 확률 · 잠김 이유.</summary>
    public class SceneOption
    {
        public EventSceneOptionRow Row;
        /// <summary>실제로 내는 양 (양털 · 체력 · 울타리 내구도). CostType None 이면 0.</summary>
        public int Cost;
        /// <summary>null 이면 고를 수 있음.</summary>
        public string LockReason;
        /// <summary>행운을 반영한 좋은 결과(Good · Jackpot) · 나쁜 결과(Bad) 확률 0~1. Blind 는 가짜 상자 비율.</summary>
        public float GoodChance, BadChance;
        public bool Locked => LockReason != null;
    }

    /// <summary>
    /// 만남 이벤트 (Event.xlsx EventScene · EventSceneOption · EventSceneOutcome, v1.0).
    /// 하루를 버틴 뒤 '수상한 동굴에 들어갈까요?' 처럼 플레이어가 비용을 내거나 확률에 걸고, 언제든 지나갈 수 있다.
    /// </summary>
    public class ScenePrompt
    {
        public EventSceneRow Scene;
        /// <summary>이벤트 로그 카드 (비용 태그가 붙는다).</summary>
        public LogCard Card;
        public List<SceneOption> Options = new List<SceneOption>();
        public SceneStage Stage;
        /// <summary>Wheel: 돌림판 칸 (Slot 순, 1 = 12시 · 시계 방향) · Blind: 상자 안 내용 (섞인 순서).</summary>
        public List<EventSceneOutcomeRow> Slots = new List<EventSceneOutcomeRow>();
        /// <summary>Blind: 이미 연 상자.</summary>
        public bool[] Opened = new bool[0];
        /// <summary>마지막 결과 · 그 칸 / 상자 번호 (Option 모드는 -1).</summary>
        public EventSceneOutcomeRow Outcome;
        public int OutcomeIndex = -1;
        public SceneOption Picked;
        public int AdRetriesLeft;
        /// <summary>결과를 본 횟수 (광고 다시 하기 포함).</summary>
        public int Tries;

        public bool IsWheel => Scene.PickMode == "Wheel";
        public bool IsBlind => Scene.PickMode == "Blind";
        public string Title => DB.Text(Scene.TitleKey, Scene.Key);
        public string Desc => DB.Text(Scene.DescKey, "");
        public bool CanRetry => AdRetriesLeft > 0 && (IsWheel || (IsBlind && Opened.Any(o => !o)));
        public static bool IsGood(EventSceneOutcomeRow o) => o.Tone == "Good" || o.Tone == "Jackpot";
    }

    public partial class RunController
    {
        public ScenePrompt Scene { get; private set; }
        bool _sceneNoDeath;

        /// <summary>‘광고 보고 한 번 더’ 광고 위치 (EventRule SceneAdKey).</summary>
        public static string SceneAdKey =>
            DB.EventRules.TryGetValue("SceneAdKey", out var r) && !string.IsNullOrEmpty(r.StrValue) ? r.StrValue : "AD_SceneRetry";

        void OpenScene(string sceneKey, LogCard card)
        {
            if (!DB.EventScenes.TryGetValue(sceneKey, out var sc) || !DB.EventSceneOptions.TryGetValue(sceneKey, out var opts) || opts.Count == 0) return;
            var sp = new ScenePrompt { Scene = sc, Card = card, Stage = SceneStage.Choosing, AdRetriesLeft = Mathf.Max(0, sc.AdRetry) };
            var outs = SceneOutcomes(opts[0]);
            if (sp.IsWheel) sp.Slots = outs.OrderBy(o => o.Slot).ToList();
            else if (sp.IsBlind)
            {
                // 가짜 상자 TrapCount 개 (Tone Bad 행에서) + 나머지는 진짜 상자 (그 밖의 행에서 비중대로, 되도록 겹치지 않게) → 섞기
                var traps = outs.Where(o => o.Tone == "Bad").ToList();
                var real = outs.Where(o => o.Tone != "Bad").ToList();
                int n = Mathf.Max(1, sc.BlindCount);
                int t = traps.Count == 0 || real.Count == 0 ? (real.Count == 0 ? n : 0) : Mathf.Clamp(sc.TrapCount, 0, n - 1);
                for (int i = 0; i < t; i++) sp.Slots.Add(S.Rng.Weighted(traps, SceneWeight));
                var picks = S.Rng.WeightedDistinct(real, SceneWeight, n - t);
                while (picks.Count < n - t && real.Count > 0) picks.Add(S.Rng.Weighted(real, SceneWeight));
                sp.Slots.AddRange(picks);
                S.Rng.Shuffle(sp.Slots);
                sp.Opened = new bool[sp.Slots.Count];
            }
            Scene = sp;
            RefreshSceneOptions();
            // 앱을 껐다 이어 한 날 — 그날 이 장면에서 이미 고른 결과가 있으면 같은 결과를 그대로 다시 보여 준다
            var locked = S.ReplaySceneLocks.FirstOrDefault(l => l.Day == S.Day && l.SceneKey == sceneKey);
            if (locked != null)
            {
                S.ReplaySceneLocks.Remove(locked);
                if (PickScene(locked.Option, locked.Box, locked.OutcomeKey)) return;
            }
            Raise();
        }

        /// <summary>만남 이벤트 결과를 정할 때마다 (UI 가 그날 런 저장에 바로 적어 둔다).</summary>
        public event System.Action<SceneLockEntry> SceneLockRecorded;

        static List<EventSceneOutcomeRow> SceneOutcomes(EventSceneOptionRow o) =>
            DB.EventSceneOutcomes.TryGetValue(o.OutcomeGroup ?? "", out var l) ? l : new List<EventSceneOutcomeRow>();

        /// <summary>결과 비중 — Weight + 행운 × LuckMul (0 아래는 0).</summary>
        float SceneWeight(EventSceneOutcomeRow o) => Mathf.Max(0f, o.Weight + S.Luck * o.LuckMul / 10000f);

        public int SceneCost(EventSceneOptionRow o)
        {
            switch (o.CostType)
            {
                case "RunCoin":
                    float v = o.CostValue;
                    if (o.CostScaleByDay) v *= S.Today.RunCoinReward / (float)Mathf.Max(1, DB.EventRuleInt("DayScaleBase", 40));
                    int cost = Mathf.Max(0, Mathf.RoundToInt(v));
                    var outcomes = SceneOutcomes(o);
                    if (outcomes.Count == 1 && outcomes[0].EffectKeys.Length == 1 &&
                        DB.RunEffects.TryGetValue(outcomes[0].EffectKeys[0], out var effect))
                        return RepairPrice(cost, effect);
                    return cost;
                case "HeroHpRate": return Mathf.CeilToInt(S.HeroMaxHp * o.CostValue / 10000f);
                case "BarricadeRate": return Mathf.CeilToInt(S.BarricadeMax * o.CostValue / 10000f);
                default: return 0;
            }
        }

        string SceneLock(EventSceneOptionRow o, int cost)
        {
            switch (o.CostType)
            {
                case "RunCoin": if (S.Coin < cost) return "양털 부족"; break;
                case "HeroHpRate": if (S.HeroHp - cost < 1f) return "체력 부족"; break;
                case "BarricadeRate": if (S.BarricadeHp - cost < 1f) return "울타리 부족"; break;
            }
            switch (o.Require)
            {
                case "HasMinion": if (S.Board.Count == 0) return "양이 없음"; break;
                case "CanStarUp": if (!S.Board.CanStarUp) return "올릴 양이 없음"; break;
                case "HasEmptySlot": if (S.Board.FirstEmpty() < 0) return "빈칸 없음"; break;
            }
            // 좋은 결과가 회복 · 수리뿐인데 이미 가득 차 있으면 비용만 나간다 (대장장이 수리 등) — 상인과 같은 이유로 잠근다
            if (cost > 0)
            {
                var good = SceneOutcomes(o).Where(ScenePrompt.IsGood).ToList();
                if (good.Count > 0 && good.All(g => RestoresNothing(g.EffectKeys)))
                    return good.Any(g => g.EffectKeys.Any(k => DB.RunEffects.TryGetValue(k, out var e) && e.EffectType == "BarricadeRepair"))
                        ? "수리 불필요" : "체력 가득 참";
            }
            return null;
        }

        void RefreshSceneOptions()
        {
            var sp = Scene;
            if (sp == null) return;
            sp.Options.Clear();
            foreach (var o in DB.EventSceneOptions[sp.Scene.Key])
            {
                int cost = SceneCost(o);
                var opt = new SceneOption { Row = o, Cost = cost, LockReason = SceneLock(o, cost) };
                if (sp.IsBlind)
                {
                    int left = sp.Opened.Count(x => !x);
                    int traps = sp.Slots.Where((s, i) => !sp.Opened[i] && s.Tone == "Bad").Count();
                    opt.BadChance = left > 0 ? traps / (float)left : 0f;
                    opt.GoodChance = 1f - opt.BadChance;
                }
                else
                {
                    var outs = SceneOutcomes(o);
                    float total = outs.Sum(SceneWeight);
                    if (total > 0f)
                    {
                        opt.GoodChance = outs.Where(ScenePrompt.IsGood).Sum(SceneWeight) / total;
                        opt.BadChance = outs.Where(x => x.Tone == "Bad").Sum(SceneWeight) / total;
                    }
                }
                sp.Options.Add(opt);
            }
        }

        /// <summary>
        /// 버튼을 고른다 — 비용을 내고 결과를 정한다 (효과는 아직). Blind 는 연 상자 번호를 함께 준다.
        /// 연출이 끝나면 UI 가 <see cref="ConfirmScene"/> 을 부른다.
        /// </summary>
        public bool PickScene(int option, int box = -1) => PickScene(option, box, null);

        /// <param name="forcedOutcomeKey">이어 하기로 같은 장면을 다시 열 때 — 전에 나온 결과를 그대로 쓴다.</param>
        bool PickScene(int option, int box, string forcedOutcomeKey)
        {
            var sp = Scene;
            if (sp == null || sp.Stage != SceneStage.Choosing || option < 0 || option >= sp.Options.Count) return false;
            var opt = sp.Options[option];
            bool retry = sp.Tries > 0;
            if (!retry && opt.Locked) return false;
            if (sp.IsBlind && (box < 0 || box >= sp.Slots.Count || sp.Opened[box])) return false;

            // 비용 (광고로 다시 하는 판은 광고가 비용)
            if (!retry && opt.Cost > 0)
            {
                switch (opt.Row.CostType)
                {
                    case "RunCoin":
                        S.GainCoin(-opt.Cost);
                        sp.Card?.Chip("red", "Coin", $"양털 -{opt.Cost}");
                        StatPing?.Invoke("coin-");
                        break;
                    case "HeroHpRate":
                        S.DamageHero(opt.Cost, true);
                        sp.Card?.Chip("red", "Heart", $"체력 -{opt.Cost}");
                        StatPing?.Invoke("hp-");
                        break;
                    case "BarricadeRate":
                        S.BarricadeHp = Mathf.Max(1f, S.BarricadeHp - opt.Cost);
                        sp.Card?.Chip("red", "Fence", $"울타리 -{opt.Cost}");
                        StatPing?.Invoke("wall-");
                        break;
                }
                if (sp.Card != null) Log.Touch(sp.Card);
            }

            sp.Picked = opt;
            if (sp.IsBlind)
            {
                sp.OutcomeIndex = box;
                sp.Opened[box] = true;
                sp.Outcome = SceneOutcomes(opt.Row).FirstOrDefault(o => o.Key == forcedOutcomeKey) ?? sp.Slots[box];
            }
            else
            {
                var pool = sp.IsWheel ? sp.Slots : SceneOutcomes(opt.Row);
                if (pool.Count == 0) { CloseScene(); return false; }
                sp.Outcome = S.Rng.Weighted(pool, SceneWeight);
                var forced = forcedOutcomeKey == null ? null : pool.FirstOrDefault(o => o.Key == forcedOutcomeKey);
                if (forced != null) sp.Outcome = forced;
                sp.OutcomeIndex = sp.IsWheel ? pool.IndexOf(sp.Outcome) : -1;
            }
            if (!retry && forcedOutcomeKey == null)
            {
                var entry = new SceneLockEntry { Day = S.Day, SceneKey = sp.Scene.Key, Option = option, Box = box, OutcomeKey = sp.Outcome.Key };
                S.SceneLocks.RemoveAll(l => l.Day == entry.Day && l.SceneKey == entry.SceneKey);
                S.SceneLocks.Add(entry);
                SceneLockRecorded?.Invoke(entry);
            }
            if (retry && forcedOutcomeKey == null)
            {
                var receipt = Receipt("scene/" + sp.Scene.Key, true);
                if (receipt != null)
                {
                    receipt.Option = option;
                    receipt.Box = box;
                    receipt.Outcome = sp.Outcome.Key;
                    Meta.Outgame.Save();
                }
            }
            sp.Tries++;
            sp.Stage = SceneStage.Revealed;
            Raise();
            return true;
        }

        /// <summary>결과 연출이 끝난 뒤 — 결과 로그 카드 + 효과 적용. 광고로 한 번 더 할 수 있으면 효과 뒤에 다시 연다.</summary>
        public void ConfirmScene()
        {
            var sp = Scene;
            if (sp == null || sp.Stage != SceneStage.Revealed || sp.Outcome == null) return;
            var o = sp.Outcome;
            var style = o.Tone == "Jackpot" ? LogStyle.Great : o.Tone == "Good" ? LogStyle.Buff : o.Tone == "Bad" ? LogStyle.Fail : LogStyle.Normal;
            var card = Log.Add(style, LogBadge.None, DB.Text(o.TextKey, o.Key));
            if ((o.EffectKeys == null || o.EffectKeys.Length == 0) && o.Tone == "Bad") card.Chip("red", "Skull", DB.Text(o.LabelKey, "꽝"));
            Scene = null;
            var steps = new List<System.Action>();
            foreach (var k in o.EffectKeys ?? new string[0])
            {
                string key = k;
                steps.Add(() =>
                {
                    _sceneNoDeath = DB.EventRuleInt("SceneNoDeath", 1) > 0;
                    ApplyEffect(key, card);
                    _sceneNoDeath = false;
                });
            }
            steps.Add(() =>
            {
                // 소환 · 승급이 없던 결과 문구의 {Minion} 은 그냥 '양'
                if (card.Text.Contains("{Minion}")) { card.Text = card.Text.Replace("{Minion}", "양"); Log.Touch(card); }
                if (sp.CanRetry)
                {
                    sp.Stage = SceneStage.Retry;
                    RefreshSceneOptionsFor(sp);
                    var paid = Receipt("scene/" + sp.Scene.Key);
                    if (paid != null)
                    {
                        OpenPaidRetry(sp);
                        if (paid.Option >= 0 && PickScene(paid.Option, paid.Box, paid.Outcome)) return;
                    }
                    Raise();
                }
            });
            _steps.InsertRange(0, steps);
            Proceed();
        }

        void RefreshSceneOptionsFor(ScenePrompt sp)
        {
            Scene = sp;
            RefreshSceneOptions();
        }

        /// <summary>광고를 끝까지 본 뒤 — 같은 장면을 한 번 더 (돌림판 다시 돌리기 · 남은 상자 하나 더 열기).</summary>
        public void RetrySceneWithAd()
        {
            var sp = Scene;
            if (sp == null || sp.Stage != SceneStage.Retry || !sp.CanRetry) return;
            if (Receipt("scene/" + sp.Scene.Key, true) != null) Meta.Outgame.Save();
            OpenPaidRetry(sp);
            Raise();
        }

        void OpenPaidRetry(ScenePrompt sp)
        {
            sp.AdRetriesLeft--;
            sp.Stage = SceneStage.Choosing;
            sp.Outcome = null;
            sp.OutcomeIndex = -1;
            RefreshSceneOptions();
        }

        /// <summary>결과 창에 미리 보여 줄 효과 한 줄 — 양털은 오늘 받을 실제 양.</summary>
        public string SceneEffectText(string effectKey)
        {
            if (!DB.RunEffects.TryGetValue(effectKey, out var e)) return effectKey;
            if (e.EffectType == "RunCoin")
            {
                float v = e.Value;
                if (e.ScaleByDay) v *= S.Today.RunCoinReward / (float)Mathf.Max(1, DB.EventRuleInt("DayScaleBase", 40));
                return $"양털 +{Mathf.RoundToInt(v * S.CoinGainMul)}";
            }
            return RepairText(e) ?? DB.Text(e.ChipTextKey, DB.Text(e.Key + "_Name", e.Key));
        }

        /// <summary>즉시 수리 글자 — '수리량 +%' 가 있으면 실제로 고칠 만큼 (없으면 null = 표의 글자 그대로).</summary>
        public string RepairText(RunEffectRow e) =>
            e != null && e.EffectType == "BarricadeRepair" && Mathf.Abs(S.RepairMul - 1f) > 0.001f
                ? $"내구도 {Mathf.Min(100f, e.Value / 100f * S.RepairMul):0.#}% 수리" : null;

        /// <summary>지나가기 (고르기 전) · 닫기 (결과를 본 뒤).</summary>
        public void CloseScene()
        {
            var sp = Scene;
            if (sp == null || sp.Stage == SceneStage.Revealed) return;
            if (sp.Tries == 0)
                Log.Add(LogStyle.Normal, LogBadge.None, $"{Josa.EulReul(sp.Title)} 그냥 지나쳤습니다.");
            Scene = null;
            Proceed();
        }
    }
}
