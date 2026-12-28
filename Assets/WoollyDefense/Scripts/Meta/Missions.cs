using System;
using System.Collections.Generic;
using System.Linq;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    /// <summary>
    /// 미션 (v0.6 BM — Shop.xlsx Mission) — 일일 (자정 초기화) · 주간 (월요일 초기화) · 업적 (한 번만).
    /// 게임 곳곳에서 <see cref="Track"/> 로 '세는 값'을 올리면 세 저장소(오늘 · 이번 주 · 누적)에 함께 쌓인다.
    /// </summary>
    public static partial class Outgame
    {
        public const string Daily = "Daily", Weekly = "Weekly", Achievement = "Achievement";

        static List<KV> Store(string type) => type == Daily ? P.DailyCounts : type == Weekly ? P.WeeklyCounts : P.Counters;

        /// <summary>이번 주 월요일 0시.</summary>
        static DateTime WeekStartOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

        /// <summary>이번 주 월요일 (yyyy-MM-dd, 고정 형식 — DayKeyOf) — 주간 미션 초기화 기준.</summary>
        public static string WeekKeyOf(DateTime d) => DayKeyOf(WeekStartOf(d));

        /// <summary>새 주가 되었으면 주간 값을 비운다 — 저장된 주보다 '뒤의 주' 일 때만 (시계를 되돌려도 다시 초기화되지 않게). 비웠으면 true.</summary>
        static bool RollWeekly()
        {
            MigrateDateKeys();
            var wk = WeekKeyOf(DateTime.Now);
            if (!IsLaterDayKey(wk, P.WeekKey)) return false;
            P.WeekKey = wk;
            P.WeeklyCounts.Clear();
            _rolledOver = true;
            Save();
            return true;
        }

        public static void CheckWeekly() => RollWeekly();

        /// <summary>세는 값 올리기 — Login · PlayStage · ClearStage · SurviveDays · KillWolf · PickChoice · Tier3Skill · FusionSkill · WatchAd · GachaPull · Growth.</summary>
        public static void Track(string counter, long n = 1)
        {
            if (P == null || n <= 0 || string.IsNullOrEmpty(counter)) return;
            CheckDaily();
            CheckWeekly();
            PlayerProfile.Add(P.DailyCounts, "C:" + counter, n);
            PlayerProfile.Add(P.WeeklyCounts, "C:" + counter, n);
            PlayerProfile.Add(P.Counters, "C:" + counter, n);
        }

        /// <summary>로비에 들어올 때 — 하루 1번만 출석.</summary>
        public static void TrackLogin()
        {
            if (DailyCount("C:Login") > 0) return;
            Track("Login");
            Save();
        }

        public static long MissionProgress(MissionRow m)
        {
            if (m.Counter == "AccountLevel") return P.AccountLevel;
            CheckDaily();
            CheckWeekly();
            return PlayerProfile.Get(Store(m.Type), "C:" + m.Counter);
        }

        public static bool MissionClaimed(MissionRow m)
        {
            CheckDaily();
            CheckWeekly();
            return PlayerProfile.Get(Store(m.Type), "MC:" + m.Key) > 0;
        }

        public static bool CanClaimMission(MissionRow m) => !MissionClaimed(m) && MissionProgress(m) >= m.Target;

        /// <summary>보상 받기. 일일 미션을 받으면 '일일 미션 모두 완료'(DailyMissionClear)가, 그걸 받으면 주간 'DailyAllClear'가 오른다.</summary>
        public static bool ClaimMission(MissionRow m, bool commit = true) => ClaimMission(m, out _, commit);

        public static bool ClaimMission(MissionRow m, out RewardLine reward, bool commit = true)
        {
            reward = null;
            if (m == null || !CanClaimMission(m)) return false;
            PlayerProfile.Set(Store(m.Type), "MC:" + m.Key, 1);
            reward = new RewardLine { Key = m.RewardKey, Amount = m.RewardValue };
            CreditReward(reward);
            if (m.Type == Daily) Track(m.Counter == "DailyMissionClear" ? "DailyAllClear" : "DailyMissionClear");
            if (commit) Commit();
            return true;
        }

        /// <summary>받을 수 있는 미션을 모두 받는다 (받은 보상 합계).</summary>
        public static Dictionary<string, long> ClaimAllMissions(string type) =>
            ClaimMissionRewards(type).ToDictionary(line => line.Key, line => line.Amount);

        public static List<RewardLine> ClaimMissionRewards(string type)
        {
            var got = new List<RewardLine>();
            // '모두 완료' 미션은 앞의 미션을 받은 뒤에 열리므로 받을 게 없어질 때까지 반복
            bool any = true;
            while (any)
            {
                any = false;
                foreach (var m in MissionsOf(type))
                    if (ClaimMission(m, out var reward, false))
                    {
                        any = true;
                        got.Add(reward);
                    }
            }
            if (got.Count > 0) Commit();
            return TotalRewards(got);
        }

        public static List<MissionRow> MissionsOf(string type) =>
            DB.Missions == null ? new List<MissionRow>() : DB.Missions.Where(m => m.Type == type).OrderBy(m => m.Order).ToList();

        public static bool AnyMissionClaimable(string type = null) =>
            DB.Missions != null && DB.Missions.Any(m => (type == null || m.Type == type) && CanClaimMission(m));

        /// <summary>
        /// 다음 초기화까지 남은 시간 (일일 = 자정, 주간 = 다음 월요일 0시). 시계를 되돌려 저장된 날 · 주가 아직 오지 않았으면
        /// 그 날 · 주가 끝날 때까지 (그 전에는 초기화되지 않으므로).
        /// </summary>
        public static TimeSpan MissionResetIn(string type)
        {
            var now = DateTime.Now;
            if (type == Daily) return NextReset(now.Date.AddDays(1), P?.DailyDate, 1) - now;
            if (type == Weekly) return NextReset(WeekStartOf(now).AddDays(7), P?.WeekKey, 7) - now;
            return TimeSpan.Zero;
        }

        static DateTime NextReset(DateTime byClock, string storedKey, int days) =>
            P != null && P.DateKeyVer >= DateKeyVersion && TryParseDayKey(storedKey, out var d) && d.AddDays(days) > byClock
                ? d.AddDays(days) : byClock;
    }
}
