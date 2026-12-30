using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;

namespace WoollyDefense.Run
{
    [Serializable] public class SavedMove { public int Frame, From, To; }
    [Serializable] public class SavedBuff { public string Key; public float Time; }
    [Serializable] public class SavedMinion { public int Slot, Uid, Star; public string Unit; public List<SavedBuff> Buffs = new List<SavedBuff>(); }
    [Serializable] public class SavedMod { public string Target, Stat, Source; public bool IsRate; public float Value; public int DaysLeft; }
    [Serializable] public class SavedCount { public string Key; public int Value; }
    [Serializable] public class SavedChip { public string Color, Icon, Text; }
    [Serializable] public class SavedCard { public int Style, Badge; public string Text; public List<SavedChip> Chips = new List<SavedChip>(); }

    [Serializable]
    public class SavedLoadout
    {
        public string HeroKey;
        public int HeroLevel, AwakenStep, AccountLevel;
        public bool SpeedUnlocked;
        public float[] MetaAdd, MetaRate;
        public List<string> BonusTags = new List<string>();
        public List<float> BonusValues = new List<float>();
        public List<string> EquipSkills = new List<string>();
        public List<string> UnlockedMinions = new List<string>();
        public List<string> TierTags = new List<string>();
        public List<int> TierValues = new List<int>();

        public static SavedLoadout From(RunLoadout l) => new SavedLoadout
        {
            HeroKey = l.HeroKey, HeroLevel = l.HeroLevel, AwakenStep = l.AwakenStep, AccountLevel = l.AccountLevel, SpeedUnlocked = l.SpeedUnlocked,
            MetaAdd = (float[])l.Meta.Add.Clone(), MetaRate = (float[])l.Meta.Rate.Clone(),
            BonusTags = l.MinionLevelBonus.Keys.ToList(), BonusValues = l.MinionLevelBonus.Values.ToList(),
            EquipSkills = l.EquipSkills.ToList(), UnlockedMinions = l.UnlockedMinions.ToList(),
            TierTags = l.MinionSkillTier.Keys.ToList(), TierValues = l.MinionSkillTier.Values.ToList(),
        };

        public RunLoadout ToLoadout()
        {
            var l = new RunLoadout { HeroKey = HeroKey, HeroLevel = HeroLevel, AwakenStep = AwakenStep, AccountLevel = AccountLevel, SpeedUnlocked = SpeedUnlocked };
            if (MetaAdd != null) Array.Copy(MetaAdd, l.Meta.Add, Mathf.Min(MetaAdd.Length, l.Meta.Add.Length));
            if (MetaRate != null) Array.Copy(MetaRate, l.Meta.Rate, Mathf.Min(MetaRate.Length, l.Meta.Rate.Length));
            for (int i = 0; i < BonusTags.Count && i < BonusValues.Count; i++)
            {
                string tag = DB.CurrentMinionTag(BonusTags[i]);
                l.MinionLevelBonus.TryGetValue(tag, out var existing);
                l.MinionLevelBonus[tag] = Mathf.Max(existing, BonusValues[i]);
            }
            if (TierTags != null && TierValues != null)
                for (int i = 0; i < TierTags.Count && i < TierValues.Count; i++) l.MinionSkillTier[DB.CurrentMinionTag(TierTags[i])] = TierValues[i];
            l.EquipSkills.AddRange(EquipSkills);
            l.UnlockedMinions.AddRange(UnlockedMinions.Select(DB.CurrentMinionKey).Distinct());
            return l;
        }
    }

    /// <summary>런 저장 시점 — 그 시점으로 이어 간다.</summary>
    public enum RunSaveMode
    {
        /// <summary>하루가 끝나 '다음날'을 기다리는 중.</summary>
        Ready = 0,
        /// <summary>그날 판정 · 이벤트 · 선택지를 마치고 웨이브 시작 직전 (이어 하면 그 웨이브를 처음부터).</summary>
        BattleStart = 1,
        /// <summary>패배해서 부활 / 포기를 고르는 중 (이어 하면 바로 그 창).</summary>
        Revive = 2,
        /// <summary>웨이브를 막고 보상 카드를 고르는 중 (이어 하면 그 카드부터).</summary>
        WaveReward = 3,
    }

    /// <summary>
    /// 진행 중인 런 저장 (모바일에서 앱이 꺼져도 이어서 하기). 하루가 끝나 '다음날'을 기다릴 때, 웨이브 시작 직전,
    /// 패배해 부활을 고를 때 저장하고, 런이 끝나면 지운다. 판정 · 선택지 도중에 꺼지면 마지막 저장 시점부터 이어 가는데,
    /// 날마다 시드가 고정이고 만남 이벤트 결과는 바로 적어 두므로 같은 날을 다시 해도 판정 · 이벤트 · 장면 결과가 같다.
    /// </summary>
    [Serializable]
    public class RunSave
    {
        public const int CurrentVersion = 1;
        public int Version = CurrentVersion;
        public string StageKey, RunId, WaveSummary;
        public Battle.BattleOutcome Outcome;
        public bool IsFinished;
        public RunResult Finished;
        public float RetryBossHealth;
        public bool WaveStartKnown;
        public string WaveOrigin;
        public int WaveFrame;
        public List<SavedMove> Moves;
        public bool PendingRepairPulse, WaveRepairPulse;
        public int WaveKills, WaveFenceGuards, WaveExp, BossPercent = -1;
        public List<SavedMinion> WaveBuffs = new List<SavedMinion>();
        public int Seed, Day;
        public int ScheduleDays;
        public string PendingRewardGroup;
        public bool Started, VisitDay;
        /// <summary>RunSaveMode (예전 저장은 0 = Ready).</summary>
        public int Mode;
        public List<SceneLockEntry> SceneLocks = new List<SceneLockEntry>();
        public float HeroHp, BarricadeHp;
        public int WorkshopTraining, WorkshopRepairs;
        public int Coin, WorkshopDay, NoFailDays, FailStreak, FreeRerolls, Kills, FenceGuards, KillExp, CoinEarned;
        public bool ReviveUsed;
        public List<float> ExtraHp = new List<float>(), ExtraMax = new List<float>();
        public List<string> RunSkills = new List<string>(), AcquiredChoices = new List<string>();
        public List<SavedCount> ChoicePicks = new List<SavedCount>(), EventPicks = new List<SavedCount>();
        public List<SavedMod> Mods = new List<SavedMod>();
        public List<SavedMinion> Minions = new List<SavedMinion>();
        public SavedLoadout Loadout;
        public int LogDay;
        public bool LogBoss;
        public List<SavedCard> Log = new List<SavedCard>();
        public string SavedAt;

        public static string FilePath => Path.Combine(Application.persistentDataPath, "woolly_run.json");
        public static bool Exists => Outgame.SaveEnabled && (File.Exists(FilePath) || File.Exists(SafeFile.BackupPath(FilePath)) || !string.IsNullOrEmpty(Outgame.P?.EntryCheckpoint?.RunId));

        // 저장 중이던 10일 판은 최종전과 패배 보상 분모까지 그대로 이어 간다. 공유 테이블은 변경하지 않는다.
        [NonSerialized] StageRow _shortStage;
        public StageRow Stage
        {
            get
            {
                if (!DB.Stages.TryGetValue(StageKey ?? "", out var s)) return null;
                if (ScheduleDays != 10 || s.TotalDays <= 10) return s;
                if (_shortStage == null || _shortStage.Key != s.Key)
                {
                    _shortStage = JsonUtility.FromJson<StageRow>(JsonUtility.ToJson(s));
                    _shortStage.TotalDays = 10;
                }
                return _shortStage;
            }
        }
        // 업데이트 전의 재도전 저장은 전투로 복귀시키지 않는다. 이미 끝난 판의 미지급 정산은 유지한다.
        public bool CanResume => Stage != null && ((IsFinished && Finished != null) || Outgame.StagePlayable(Stage));

        public RunSaveMode SaveMode => (RunSaveMode)Mathf.Clamp(Mode, 0, 3);

        /// <summary>
        /// 지금까지 다 버틴 날 수 — '다음날'을 기다리던 저장이면 그날까지, 웨이브 직전 · 부활 대기 저장이면 전날까지.
        /// (로비의 '이어하기 / 포기하기' 문구와 포기 정산이 같은 값을 쓴다.)
        /// </summary>
        public int ClearedDays => SaveMode == RunSaveMode.Ready ? (Started ? Day : 0)
            : SaveMode == RunSaveMode.WaveReward ? Day : Mathf.Max(0, Day - 1);

        // ------------------------------------------------------------------ 저장 · 읽기

        public static RunSave Capture(RunController rc, RunSaveMode mode = RunSaveMode.Ready)
        {
            var s = rc.S;
            var sv = new RunSave
            {
                RunId = s.RunId, WaveSummary = s.WaveSummary, Outcome = rc.LastOutcome, IsFinished = rc.Result != null, Finished = rc.Result, RetryBossHealth = s.RetryBossHealth,
                StageKey = s.Stage.Key, ScheduleDays = s.Stage.TotalDays, Seed = s.Seed, Day = s.Day, Started = rc.Started, VisitDay = rc.VisitDay, Mode = (int)mode,
                HeroHp = s.HeroHp, BarricadeHp = s.BarricadeHp, Coin = s.Coin, WorkshopDay = s.WorkshopDay,
                WorkshopTraining = s.WorkshopTraining, WorkshopRepairs = s.WorkshopRepairs,
                PendingRepairPulse = s.PendingRepairPulse,
                NoFailDays = s.NoFailDays, FailStreak = s.FailStreak, FreeRerolls = s.FreeRerolls, Kills = s.Kills, FenceGuards = s.FenceGuards, KillExp = s.KillExp, CoinEarned = s.CoinEarned,
                ReviveUsed = s.ReviveUsed,
                SceneLocks = s.SceneLocks.Select(l => new SceneLockEntry { Day = l.Day, SceneKey = l.SceneKey, Option = l.Option, Box = l.Box, OutcomeKey = l.OutcomeKey }).ToList(),
                ExtraHp = s.Extras.Select(e => e.Hp).ToList(), ExtraMax = s.Extras.Select(e => e.Max).ToList(),
                RunSkills = s.RunSkills.ToList(), AcquiredChoices = s.AcquiredChoices.ToList(),
                ChoicePicks = s.ChoicePicks.Select(kv => new SavedCount { Key = kv.Key, Value = kv.Value }).ToList(),
                EventPicks = s.EventPicks.Select(kv => new SavedCount { Key = kv.Key, Value = kv.Value }).ToList(),
                Mods = s.Mods.Select(m => new SavedMod { Target = m.Target, Stat = m.Stat.ToString(), Source = m.SourceKey, IsRate = m.IsRate, Value = m.Value, DaysLeft = m.DaysLeft }).ToList(),
                Loadout = SavedLoadout.From(s.Loadout),
                LogDay = rc.Log.Day, LogBoss = rc.Log.BossDay,
                Log = rc.Log.Cards.Select(c => new SavedCard
                {
                    Style = (int)c.Style, Badge = (int)c.Badge, Text = c.Text,
                    Chips = c.Chips.Select(ch => new SavedChip { Color = ch.Color, Icon = ch.Icon, Text = ch.Text }).ToList(),
                }).ToList(),
                SavedAt = DateTime.Now.ToString("s"),
            };
            for (int i = 0; i < s.Board.Slots.Length; i++)
            {
                var m = s.Board.Slots[i];
                if (m == null) continue;
                sv.Minions.Add(new SavedMinion
                {
                    Slot = i, Uid = m.Uid, Star = m.Star, Unit = m.UnitKey,
                    Buffs = m.PendingBuffs.Select(b => new SavedBuff { Key = b.BuffKey, Time = b.Time }).ToList(),
                });
            }
            rc.CaptureWaveStart(sv);
            return sv;
        }

        /// <summary>지금 런을 저장한다 (Outgame.SaveEnabled 가 꺼져 있으면 아무것도 안 함).</summary>
        public static bool Write(RunController rc, RunSaveMode mode = RunSaveMode.Ready)
        {
            if (!Outgame.SaveEnabled) return true;
            try { SafeFile.WriteAtomic(FilePath, JsonUtility.ToJson(Capture(rc, mode))); return true; }
            catch (Exception e) { Debug.LogWarning("[런 저장] 실패: " + e.Message); return false; }
        }

        /// <summary>
        /// 만남 이벤트 결과를 정한 즉시 — 지금 있는 런 저장에 그 결과만 덧붙인다 (나머지 상태는 마지막 저장 시점 그대로).
        /// 앱을 껐다 이어 해 같은 날 같은 장면이 열리면 이 결과를 그대로 다시 보여 준다.
        /// </summary>
        public static void AddSceneLock(SceneLockEntry entry)
        {
            if (!Outgame.SaveEnabled || entry == null) return;
            var sv = Load() ?? Outgame.P?.EntryCheckpoint;
            if (sv == null) return;
            sv.SceneLocks.RemoveAll(l => l.Day == entry.Day && l.SceneKey == entry.SceneKey);
            sv.SceneLocks.Add(entry);
            try { SafeFile.WriteAtomic(FilePath, JsonUtility.ToJson(sv)); }
            catch (Exception e) { Debug.LogWarning("[런 저장] 장면 결과 저장 실패: " + e.Message); }
        }

        static RunSave Read(out string error)
        {
            var sv = SafeFile.Read(FilePath, t => JsonUtility.FromJson<RunSave>(t), out bool fromBackup, out error);
            if (sv != null && fromBackup) Debug.LogWarning("[런 저장] 원본을 읽지 못해 바로 전 저장(.bak)으로 이어 갑니다: " + error);
            return sv;
        }

        // 10개 지역을 반복하던 이전 버전의 일수. 새 저장은 실제 목표 일수를 기록한다.
        internal static int LegacyDays(StageRow stage)
        {
            int region = (stage.StageIndex - 1) % 10 + 1;
            return region == 1 ? 10 : region == 2 ? 15 : 30;
        }

        public void MigrateSchedule()
        {
            var stage = Stage;
            if (Version != CurrentVersion || stage == null || ScheduleDays != 0) return;
            int oldDays = LegacyDays(stage);
            const int last = 10;
            if (Day < 0 || Day > oldDays) return;
            ScheduleDays = last;
            if (oldDays <= last) return;
            // 다른 편성의 처치·이동 기록으로 부활 전투를 재생할 수 없다.
            if (WaveFrame > 0 && SaveMode == RunSaveMode.BattleStart && ReviveUsed && WaveStartKnown)
            {
                // 부활 직후 종료한 경우 첫 프레임부터 다시 시작하므로 그 전투의 처치는 되돌린다.
                Kills = WaveKills;
                FenceGuards = WaveFenceGuards;
                PendingRepairPulse = WaveRepairPulse;
                KillExp = WaveExp;
            }
            WaveOrigin = null;
            WaveFrame = 0;
            Moves = null;
            if (Day < last) return;
            if (IsFinished && Finished != null)
            {
                Day = last;
                Finished.SurvivedDays = Finished.Victory ? last : Mathf.Min(last - 1, Finished.SurvivedDays);
                return;
            }

            // 양털과 성장, 선택 기록은 유지한다. 보상 선택 중이면 종전 카드부터 보여 준다.
            if (SaveMode == RunSaveMode.WaveReward)
                PendingRewardGroup = Day % 5 == 0 ? DB.WaveRules["WR_Boss"].RewardChoiceGroup : "CG_Normal";
            bool cleared = SaveMode == RunSaveMode.Ready || SaveMode == RunSaveMode.WaveReward;
            Day = cleared ? last - 1 : last;
            LogDay = Day;
            LogBoss = !cleared;
            Log?.Clear();
            WaveSummary = null;
            SceneLocks?.Clear();
            VisitDay = false;
            // 이전 중간 보스의 잔여 체력이나 시간 초과 판정으로 최종전을 넘기지 않는다.
            if (!cleared)
            {
                if (SaveMode == RunSaveMode.Revive) Outcome = Battle.BattleOutcome.HeroDead;
                RetryBossHealth = 1f;
                BossPercent = -1;
            }
        }

        public static RunSave Load()
        {
            if (!Exists) return null;
            var sv = Read(out var error);
            var entry = Outgame.P?.EntryCheckpoint;
            if (!string.IsNullOrEmpty(entry?.RunId) && (sv == null || sv.RunId != entry.RunId)) sv = entry;
            if (sv != null && !string.IsNullOrEmpty(sv.RunId) && sv.RunId == Outgame.P?.LastSettledRun)
            {
                Delete();
                return null;
            }
            sv?.MigrateSchedule();
            if (sv == null || sv.Version != CurrentVersion || sv.Stage == null || sv.Loadout == null || !DB.Units.ContainsKey(sv.Loadout.HeroKey ?? "") ||
                sv.Day < 0 || sv.Day > sv.Stage.TotalDays)
            {
                if (error != null) Debug.LogWarning("[런 저장] 읽기 실패, 지웁니다: " + error);
                Delete();
                return null;
            }
            if (!sv.CanResume) return null;
            if (sv.SceneLocks == null) sv.SceneLocks = new List<SceneLockEntry>();
            return sv;
        }

        public static void Delete()
        {
            if (!Outgame.SaveEnabled) return;
            SafeFile.DeleteWithBackup(FilePath);
        }

        // ------------------------------------------------------------------ 되살리기

        /// <summary>저장한 값으로 RunState 를 다시 만든다 (로드아웃도 저장 당시 그대로).</summary>
        public RunState CreateState()
        {
            var s = new RunState(Stage, Loadout.ToLoadout(), Seed) { Day = Day,
                RunId = string.IsNullOrEmpty(RunId) ? StageKey + "-" + Seed.ToString() : RunId,
                WaveSummary = WaveSummary, RetryBossHealth = RetryBossHealth > 0f ? RetryBossHealth : 1f };
            // 테이블이 바뀌어 없어진 기술 · 선택지는 버린다 (선택지 트리 v0.5 에서 키가 바뀐 예전 런 저장 대비)
            s.RunSkills.AddRange(RunSkills.Where(DB.Skills.ContainsKey));
            s.AcquiredChoices.AddRange(AcquiredChoices.Where(DB.Choices.ContainsKey));
            foreach (var c in ChoicePicks) s.ChoicePicks[c.Key] = c.Value;
            foreach (var c in EventPicks) s.EventPicks[c.Key] = c.Value;
            foreach (var m in Mods)
                if (StatKindUtil.TryParse(m.Stat, out var k))
                    s.Mods.Add(new RunMod { Target = DB.CurrentMinionTag(m.Target), Stat = k, IsRate = m.IsRate, Value = m.Value, DaysLeft = m.DaysLeft, SourceKey = m.Source });
            foreach (var m in Minions)
            {
                var key = DB.CurrentMinionKey(m.Unit);
                if (!DB.Units.ContainsKey(key ?? "") || m.Slot < 0 || m.Slot >= s.Board.Slots.Length) continue;
                var rm = s.Board.Create(key, m.Star);
                rm.Uid = m.Uid;
                foreach (var b in m.Buffs) rm.PendingBuffs.Add(new PendingBuff { BuffKey = b.Key, Time = b.Time });
                s.Board.Restore(m.Slot, rm);
            }
            s.Recompute(true);
            s.HeroHp = Mathf.Clamp(HeroHp, 1f, s.HeroMaxHp);
            s.BarricadeHp = Mathf.Clamp(BarricadeHp, 0f, s.BarricadeMax);
            for (int i = 0; i < ExtraHp.Count && i < ExtraMax.Count; i++) s.Extras.Add(new ExtraBarricade { Hp = ExtraHp[i], Max = ExtraMax[i] });
            s.Coin = Coin;
            s.WorkshopDay = WorkshopDay;
            s.WorkshopTraining = WorkshopTraining;
            s.WorkshopRepairs = WorkshopRepairs;
            s.NoFailDays = NoFailDays;
            s.FailStreak = FailStreak;
            s.FreeRerolls = FreeRerolls;
            s.Kills = Kills;
            s.FenceGuards = FenceGuards;
            s.PendingRepairPulse = PendingRepairPulse;
            s.KillExp = KillExp;
            s.CoinEarned = CoinEarned;
            s.ReviveUsed = ReviveUsed;
            if (SceneLocks != null)
            {
                // 오늘 이후 다시 열릴 수 있는 장면만 (지난 날 기록은 버린다)
                var keep = SceneLocks.Where(l => l != null && l.Day >= Day && DB.EventScenes.ContainsKey(l.SceneKey ?? "")).ToList();
                s.SceneLocks.AddRange(keep);
                s.ReplaySceneLocks.AddRange(keep);
            }
            return s;
        }

        public void RestoreLog(RunLog log)
        {
            log.NewDay(Mathf.Max(1, LogDay), LogBoss);
            foreach (var c in Log)
            {
                var card = log.Add((LogStyle)c.Style, (LogBadge)c.Badge, c.Text);
                foreach (var ch in c.Chips) card.Chip(ch.Color, ch.Icon, ch.Text);
            }
        }
    }
}
