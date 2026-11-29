using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;

namespace WoollyDefense.Run
{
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

    /// <summary>
    /// 진행 중인 런 저장 (모바일에서 앱이 꺼져도 이어서 하기). 하루가 끝나 '다음날'을 기다리는 시점마다 저장하고,
    /// 런이 끝나면 지운다. 전투 · 선택지 도중에 꺼지면 마지막으로 끝난 날 다음부터 이어 간다
    /// (날마다 시드가 고정이라 같은 날을 다시 해도 판정 · 이벤트는 같다).
    /// </summary>
    [Serializable]
    public class RunSave
    {
        public const int CurrentVersion = 1;
        public int Version = CurrentVersion;
        public string StageKey;
        public int Seed, Day;
        public bool Started;
        public float HeroHp, BarricadeHp;
        public int Coin, NoFailDays, FailStreak, FreeRerolls, Kills, KillExp, CoinEarned;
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
        public static bool Exists => Outgame.SaveEnabled && File.Exists(FilePath);

        public StageRow Stage => DB.Stages.TryGetValue(StageKey ?? "", out var s) ? s : null;

        // ------------------------------------------------------------------ 저장 · 읽기

        public static RunSave Capture(RunController rc)
        {
            var s = rc.S;
            var sv = new RunSave
            {
                StageKey = s.Stage.Key, Seed = s.Seed, Day = s.Day, Started = rc.Started,
                HeroHp = s.HeroHp, BarricadeHp = s.BarricadeHp, Coin = s.Coin,
                NoFailDays = s.NoFailDays, FailStreak = s.FailStreak, FreeRerolls = s.FreeRerolls, Kills = s.Kills, CoinEarned = s.CoinEarned,
                ReviveUsed = s.ReviveUsed,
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
            return sv;
        }

        /// <summary>지금 런을 저장한다 (Outgame.SaveEnabled 가 꺼져 있으면 아무것도 안 함).</summary>
        public static void Write(RunController rc)
        {
            if (!Outgame.SaveEnabled) return;
            try { File.WriteAllText(FilePath, JsonUtility.ToJson(Capture(rc))); }
            catch (Exception e) { Debug.LogWarning("[런 저장] 실패: " + e.Message); }
        }

        public static RunSave Load()
        {
            if (!Exists) return null;
            try
            {
                var sv = JsonUtility.FromJson<RunSave>(File.ReadAllText(FilePath));
                if (sv == null || sv.Version != CurrentVersion || sv.Stage == null || sv.Loadout == null || !DB.Units.ContainsKey(sv.Loadout.HeroKey ?? ""))
                {
                    Delete();
                    return null;
                }
                return sv;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[런 저장] 읽기 실패, 지웁니다: " + e.Message);
                Delete();
                return null;
            }
        }

        public static void Delete()
        {
            if (!Outgame.SaveEnabled) return;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { /* 무시 */ }
        }

        // ------------------------------------------------------------------ 되살리기

        /// <summary>저장한 값으로 RunState 를 다시 만든다 (로드아웃도 저장 당시 그대로).</summary>
        public RunState CreateState()
        {
            var s = new RunState(Stage, Loadout.ToLoadout(), Seed) { Day = Day };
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
            s.NoFailDays = NoFailDays;
            s.FailStreak = FailStreak;
            s.FreeRerolls = FreeRerolls;
            s.Kills = Kills;
            s.KillExp = KillExp;
            s.CoinEarned = CoinEarned;
            s.ReviveUsed = ReviveUsed;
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
