using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.Meta
{
    public class GachaItem
    {
        public string Grade;          // Common ~ Mythic (미니언 카드는 "Card")
        public string RewardType;     // Equip / Item / Hero
        public string Key;
        public int Amount;
        public bool IsNew;
        public int Deferred;
        public bool IsCard => Grade == "Card";
    }

    public class RewardLine
    {
        public string Key;
        public long Amount;
        public long Deferred;       // 즉시 지급한 Amount와 별개로 우편함에 보관한 수량
        public string Type;           // Fund / Item / Equip
    }

    public class RunSettlement
    {
        public RunResult Result;
        public string StageKey;
        public int AccountExp;
        public bool FirstClear;
        public string NewHero;
        public bool NewBest;
        public int PrevBest;
        public readonly List<RewardLine> Rewards = new List<RewardLine>();
        public readonly List<int> NewChests = new List<int>();
        public bool LevelUp;
        /// <summary>정산 전 지휘관 레벨.</summary>
        public int PrevLevel;
        /// <summary>'보상 2배'를 받았는지.</summary>
        public bool Doubled;
        public readonly Dictionary<string, long> BonusPaid = new Dictionary<string, long>();
    }

    /// <summary>
    /// 아웃게임 성장 (아웃게임 기획서 v0.2) — 재화 · 스태미나 · 계정 레벨 · 영웅 레벨/초월/훈련 · 장비 · 미니언 · 특성 · 뽑기 · 상점 · 스테이지 정산.
    /// </summary>
    public static partial class Outgame
    {
        public static PlayerProfile P { get; private set; }
        public static event Action Changed;
        public static string SavePath => Path.Combine(Application.persistentDataPath, "woolly_profile.json");
        // 시드는 Guid 로 — Environment.TickCount 로 같은 ms 에 만든 다른 난수 (LuckyWheel.Rnd 등) 와 같은 수열이 되지 않게
        static readonly Rng Rnd = new Rng(Guid.NewGuid().GetHashCode());
        public static readonly EquipSlot[] SlotOrder = { EquipSlot.Weapon, EquipSlot.Armor, EquipSlot.Ring, EquipSlot.Necklace };

        /// <summary>저장 파일을 읽었지만 깨진 원본을 옮기지도 못했을 때 — 이번 실행 동안 저장을 막아 새 계정으로 원본을 덮어쓰지 않는다.</summary>
        static bool _saveBlocked;

        public static void Load()
        {
            DB.Load();
            _saveBlocked = false;
            // 원본 → .bak 순서로 읽는다 (SafeFile) — 쓰다가 꺼져 비었거나 잘린 원본이면 직전 저장(.bak)으로 되살린다
            string bak = SafeFile.BackupPath(SavePath);
            bool hadFile = File.Exists(SavePath) || File.Exists(bak);
            var loaded = SafeFile.Read<PlayerProfile>(SavePath, ParseProfile, out bool fromBackup, out string error);
            if (loaded != null)
            {
                P = loaded;
                if (fromBackup)
                {
                    Debug.LogWarning("저장 파일이 손상되어 직전 저장(.bak)에서 되살렸습니다: " + error);
                    // 깨진 원본은 옆에 보관한다 — 다음 저장이 깨진 원본을 .bak 으로 밀어 넣어 좋은 백업을 덮지 않게
                    if (SaveEnabled) SafeFile.Quarantine(SavePath);
                }
            }
            else if (hadFile)
            {
                // 원본 · .bak 모두 읽지 못함 — 지우지 않고 .broken-시각 으로 보관한 뒤 새 계정으로 시작한다
                Debug.LogError("저장 파일과 백업(.bak)을 모두 읽지 못해 새 계정으로 시작합니다 (원본은 " + Path.GetFileName(SavePath) + ".broken-* 로 보관): " + error);
                if (SaveEnabled)
                {
                    SafeFile.Quarantine(SavePath);
                    SafeFile.Quarantine(bak);
                }
                if (SaveEnabled && File.Exists(SavePath))
                {
                    // 옮기지도 못함 (잠금 · 권한) — 이번 실행에서는 저장하지 않는다 (다음 실행에서 다시 읽어 본다)
                    _saveBlocked = true;
                    Debug.LogError("깨진 저장 파일을 옮기지 못해 이번 실행에서는 저장하지 않습니다: " + SavePath);
                }
                P = null;
            }
            if (P == null) P = NewProfile();
            bool migrated = !P.SharedTrainingMigrated || !P.TenDayCampaignMigrated;
            Normalize();
            UpdateStamina();
            CheckDaily();
            // 돌림판이 멈추기 전에 꺼졌으면 그때 뽑힌 보상을 지금 준다. .bak 에서 되살렸으면 원본을 다시 쓴다
            if (LuckyWheel.ClaimPending() || fromBackup || migrated) Save();
            _rolledOver = false;
        }

        /// <summary>
        /// 저장 파일 내용 → 프로필. '{' 로 시작해 '}' 로 끝나지 않으면 (끝까지 쓰이지 않은 파일 · 0 으로 채워진 파일) null,
        /// JSON 이 깨졌으면 JsonUtility 가 예외 — 둘 다 SafeFile.Read 가 '읽지 못함' 으로 처리한다.
        /// </summary>
        static PlayerProfile ParseProfile(string json)
        {
            string t = json.Trim();
            if (t.Length < 2 || t[0] != '{' || t[t.Length - 1] != '}') return null;
            return JsonUtility.FromJson<PlayerProfile>(t);
        }

        public static void UseProfile(PlayerProfile p) { DB.Load(); P = p; Normalize(); }

        public static PlayerProfile NewProfile()
        {
            var p = new PlayerProfile { Gold = 1500, Gem = 300, Stamina = 30, StaminaTick = Now(), DateKeyVer = DateKeyVersion };
            return p;
        }

        // 이전 일정의 상자는 1/3, 2/3, 마지막 날에 지급했다. 새 상자 일자는 테이블에서 읽는다.
        static void MigrateCampaignDays()
        {
            if (P.TenDayCampaignMigrated) return;
            // 이전 버전의 최고 기록과 수령일은 당시 10일 기준으로만 옮긴다. 기존 상자 일자는 유지된다.
            const int migratedDays = 10;
            foreach (var record in P.Stages)
            {
                if (!DB.Stages.TryGetValue(record.Key ?? "", out var stage)) continue;
                int oldDays = RunSave.LegacyDays(stage);
                if (oldDays <= migratedDays) continue;
                var chests = DB.SurviveRewards[stage.Key];
                int interval = oldDays / chests.Count;
                var claimed = record.ClaimedChests ?? new List<int>();
                record.ClaimedChests = chests.Where((c, i) => claimed.Contains((i + 1) * interval))
                    .Select(c => c.Day).ToList();
                // 내림한 3·6일차에 한 발 일찍 도달해 미달성 상자가 열리지 않도록 한다.
                int best = Mathf.Clamp(record.BestDay, 0, oldDays);
                int unlocked = best / interval;
                record.BestDay = record.Cleared || unlocked == chests.Count ? migratedDays
                    : Math.Min(best * migratedDays / oldDays, chests[unlocked].Day - 1);
            }
            P.TenDayCampaignMigrated = true;
        }

        static void Normalize()
        {
            P.DeferredRewards ??= new List<KV>();
            if (string.IsNullOrEmpty(P.EntryCheckpoint?.RunId)) P.EntryCheckpoint = null;
            foreach (var entry in DB.RetiredMinions)
            {
                var level = PlayerProfile.Get(P.MinionLevels, entry.oldUnit);
                if (level > 0)
                    PlayerProfile.Set(P.MinionLevels, entry.unit, Math.Max(level, PlayerProfile.Get(P.MinionLevels, entry.unit)));
                P.MinionLevels.RemoveAll(kv => kv.K == entry.oldUnit);

                string oldCard = MinionCardKey(entry.oldUnit);
                long amount = PlayerProfile.Get(P.Items, oldCard);
                if (amount > 0) PlayerProfile.Add(P.Items, MinionCardKey(entry.unit), amount);
                P.Items.RemoveAll(kv => kv.K == oldCard);
            }
            foreach (var h in DB.Heroes)
                if (!P.Heroes.Any(x => x.Key == h.Key))
                    P.Heroes.Add(new HeroSave { Key = h.Key, Unlocked = DB.HeroUnlocks.TryGetValue(h.Key, out var u) && u.UnlockType == "Default" });
            foreach (var mt in DB.MinionTypes)
                if (PlayerProfile.Get(P.MinionLevels, mt.MinionKey) <= 0) PlayerProfile.Set(P.MinionLevels, mt.MinionKey, 1);
            foreach (var s in DB.StageList)
                if (!P.Stages.Any(x => x.Key == s.Key)) P.Stages.Add(new StageSave { Key = s.Key });
            MigrateCampaignDays();
            if (P.Equipped == null || P.Equipped.Length != 4) P.Equipped = new int[4];
            NormalizeEquipWishes();
            // 표에서 사라진 장비가 저장에 남아 있으면 영웅 탭 · 합성 · 출정이 열리지 않는다 — 목록과 장착 칸에서 뺀다
            P.Equips.RemoveAll(e => e == null || !DB.Equips.ContainsKey(e.Key ?? ""));
            for (int i = 0; i < P.Equipped.Length; i++)
                if (P.Equipped[i] != 0 && EquipByUid(P.Equipped[i]) == null) P.Equipped[i] = 0;
            // 예전 저장 파일에는 없는 목록 (v0.6 미션 · 광고)
            if (P.WeeklyCounts == null) P.WeeklyCounts = new List<KV>();
            if (P.Counters == null) P.Counters = new List<KV>();
            if (P.AdLast == null) P.AdLast = new List<KV>();
            if (P.WeekKey == null) P.WeekKey = "";
            if (P.GuideBaselineLevel == 0)
            {
                P.GuideBaselineLevel = Math.Max(1, P.AccountLevel);
                P.NextDayCoachSeen = P.ChoiceCoachSeen || P.Stages.Any(s => s.BestDay > 0);
            }
            // 구 모집 2종의 전설 진행도를 합산한다. 기준을 넘긴 분량은 다음 추첨에서 이월 정산.
            P.Pity ??= new List<KV>();
            long previous = PlayerProfile.Get(P.Pity, "Hero_Shard");
            if (previous > 0) PlayerProfile.Add(P.Pity, RecruitGroup, previous);
            P.Pity.RemoveAll(kv => kv.K == "Hero_Shard");
            NormalizeLams();
            GrantMissedHeroShards();
            foreach (var u in DB.HeroUnlocks.Values)
                if (u.UnlockType == "StageClear" && StageSave(u.ConditionKey).Cleared) RecruitStageHero(u.ConditionKey);
            MigrateTraining();
            if (!GetHero(P.SelectedHero)?.Unlocked ?? true) P.SelectedHero = DB.Heroes[0].Key;
            SelectPlayableStage();
            // 이전 버전에서 이미 깬 지역에 재입장한 뒤 종료한 경우다.
            if (P.EntryCheckpoint?.Stage != null && StageSave(P.EntryCheckpoint.StageKey).Cleared)
                P.EntryCheckpoint = null;
        }

        static string ShardBackfillKey(string heroKey) => "ShardBackfill:" + heroKey;

        /// <summary>
        /// 첫 클리어 보상에 영웅 조각이 나중에 추가된 지역을 이미 깬 계정 — 첫 클리어는 다시 받을 수 없으므로 그 조각을 한 번만 준다.
        /// (새로 깨는 계정은 정산 때 받고, 그때 MarkHeroShards 로 표시해 두 번 받지 않는다.)
        /// </summary>
        static void GrantMissedHeroShards()
        {
            foreach (var u in DB.HeroUnlocks.Values)
            {
                if (u.UnlockType != "StageClear" || string.IsNullOrEmpty(u.MaterialKey) || !DB.Stages.TryGetValue(u.ConditionKey ?? "", out var stage)) continue;
                var hero = GetHero(u.HeroKey);
                if (hero == null || PlayerProfile.Get(P.Counters, ShardBackfillKey(u.HeroKey)) > 0 || !StageSave(stage.Key).Cleared) continue;
                PlayerProfile.Set(P.Counters, ShardBackfillKey(u.HeroKey), 1);
                if (hero.Unlocked || Count(u.MaterialKey) >= u.MaterialValue) continue;
                long amount = DB.RewardGroup(stage.FirstClearReward).Where(r => r.ContentKey == u.MaterialKey).Sum(r => (long)r.Amount);
                // 예전 첫 클리어에서 이미 받아 쓰다 남은 조각은 빼고 모자란 만큼만
                amount = Math.Min(amount, u.MaterialValue - Count(u.MaterialKey));
                if (amount > 0) Grant(u.MaterialKey, amount);
            }
        }

        /// <summary>첫 클리어 보상으로 조각을 막 받았다 — 나중에 다시 채워 주지 않게 표시.</summary>
        static void MarkHeroShards(string stageKey)
        {
            foreach (var u in DB.HeroUnlocks.Values)
                if (u.UnlockType == "StageClear" && u.ConditionKey == stageKey) PlayerProfile.Set(P.Counters, ShardBackfillKey(u.HeroKey), 1);
        }

        /// <summary>테스트에서 실제 저장 파일을 건드리지 않도록 끌 수 있다.</summary>
        public static bool SaveEnabled = true;

        public static void Save() => TrySave();

        public static bool TrySave()
        {
            if (!SaveEnabled) return true;
            if (_saveBlocked || P == null) return false;
            // 임시 파일에 끝까지 쓴 뒤 바꿔 끼운다 (직전 저장은 .bak) — 쓰는 도중 꺼지거나 공간이 모자라도 원본이 반쯤 지워지지 않는다
            try { SafeFile.WriteAtomic(SavePath, JsonUtility.ToJson(P, true)); return true; }
            catch (Exception e) { Debug.LogWarning("저장 실패: " + e.Message); return false; }
        }

        public static void Commit()
        {
            Save();
            Changed?.Invoke();
        }

        public static void ResetProfile()
        {
            // 진행 중이던 런도 함께 버린다
            WoollyDefense.Run.RunSave.Delete();
            // 원본 · .bak · .tmp 를 모두 지운다 — 나중에 원본을 못 읽어도 지운 계정이 .bak 에서 되살아나지 않게
            if (SaveEnabled) SafeFile.DeleteWithBackup(SavePath);
            _saveBlocked = false;
            // 탭 빨간 점 '본 것' 기록 (LobbyScreen.MarkSeen) 도 새 계정에 남지 않게
            foreach (var tab in new[] { "Hero", "Minion", "Talent" }) UnityEngine.PlayerPrefs.DeleteKey("wd.dotSeen." + tab);
            P = NewProfile();
            Normalize();
            TrackLogin();   // 로비에 있는 채로 초기화했으므로 오늘 출석을 바로 센다
            Commit();
        }

        public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // ------------------------------------------------------------------ 재화 · 아이템

        public static long Count(string key)
        {
            switch (key)
            {
                case "Gold": return P.Gold;
                case "Gem": return P.Gem;
                case "Stamina": return P.Stamina;
            }
            return PlayerProfile.Get(P.Items, key);
        }

        public const long CurrencyCap = 900_000_000;

        static bool IsRunCurrency(string key) => key == "Gold" || key == "Gem";

        public static long RunBonusAmount(RewardLine line) => IsRunCurrency(line.Key)
            ? Math.Max(0, Math.Min(line.Amount, CurrencyCap - Count(line.Key))) : 0;

        public static bool CanDoubleRunRewards(RunSettlement st) =>
            st != null && !st.Doubled && st.Rewards.Any(r => RunBonusAmount(r) > 0);

        public static bool DoubleRunRewards(RunSettlement st)
        {
            if (!CanDoubleRunRewards(st)) return false;
            foreach (var line in TotalRewards(st.Rewards))
            {
                long amount = RunBonusAmount(line);
                if (amount <= 0) continue;
                Grant(line.Key, amount);
                st.BonusPaid[line.Key] = amount;
            }
            st.Doubled = true;
            Commit();
            return true;
        }

        static long HoldingLimit(string key) => IsRunCurrency(key) ? CurrencyCap :
            key == "Stamina" ? 999 : DB.Items.TryGetValue(key, out var item) ? item.MaxStack : 0;

        public static void Grant(string key, long amount) => GrantAvailable(key, amount);

        static long GrantAvailable(string key, long amount)
        {
            if (DB.Equips.ContainsKey(key)) { for (int i = 0; i < amount; i++) AddEquip(key); return amount; }
            // 램을 처음 얻을 때 보유로 소모한 카드 한 장도 지급량에 포함한다.
            long recruited = GrantLamCard(key, ref amount) ? 1 : 0;
            long limit = HoldingLimit(key);
            if (amount > 0 && limit > 0) amount = Math.Min(amount, Math.Max(0, limit - Count(key)));
            if (amount == 0) return recruited;
            switch (key)
            {
                case "Gold": P.Gold += amount; break;
                case "Gem": P.Gem += amount; break;
                case "Stamina": P.Stamina += (int)amount; break;
                default: PlayerProfile.Add(P.Items, key, amount); break;
            }
            return amount + recruited;
        }

        // 수령 처리와 보관은 같은 프로필에서 변경하고 호출자가 한 번에 저장한다.
        internal static void CreditReward(RewardLine line)
        {
            long paid = GrantAvailable(line.Key, line.Amount);
            line.Deferred = line.Amount - paid;
            line.Amount = paid;
            if (line.Deferred > 0) PlayerProfile.Add(P.DeferredRewards, line.Key, line.Deferred);
        }

        public static bool Has(IList<(string key, long n)> cost) => cost.All(c => Count(c.key) >= c.n);

        public static bool Spend(IList<(string key, long n)> cost)
        {
            if (!Has(cost)) return false;
            foreach (var c in cost)
            {
                switch (c.key)
                {
                    case "Gold": P.Gold -= c.n; break;
                    case "Gem": P.Gem -= c.n; break;
                    case "Stamina": P.Stamina -= (int)c.n; break;
                    default: PlayerProfile.Add(P.Items, c.key, -c.n); break;
                }
            }
            return true;
        }

        public static List<RewardLine> GrantReward(string groupKey)
        {
            var lines = new List<RewardLine>();
            var rows = DB.RewardGroup(groupKey);
            var all = rows.Where(r => r.GrantType != "Random").ToList();
            var rnd = rows.Where(r => r.GrantType == "Random").ToList();
            foreach (var r in all) lines.Add(new RewardLine { Key = r.ContentKey, Amount = r.Amount, Type = r.ContentType });
            if (rnd.Count > 0)
            {
                var pick = Rnd.Weighted(rnd, r => r.Weight);
                lines.Add(new RewardLine { Key = pick.ContentKey, Amount = pick.Amount, Type = pick.ContentType });
            }
            foreach (var line in lines) CreditReward(line);
            return lines;
        }

        // ------------------------------------------------------------------ 스태미나

        public static int StaminaInterval => (DB.Items.TryGetValue("Stamina", out var it) && it.RechargeTime > 0 ? it.RechargeTime : 6) * 60;
        public static int StaminaNaturalMax => DB.Items.TryGetValue("Stamina", out var it) && it.RechargeMaxCount > 0 ? it.RechargeMaxCount : 30;

        public static void UpdateStamina()
        {
            long now = Now();
            if (P.Stamina >= StaminaNaturalMax) { P.StaminaTick = now; return; }
            ClampStaminaTick(now);
            long n = (now - P.StaminaTick) / StaminaInterval;
            if (n <= 0) return;
            int add = (int)Math.Min(n, StaminaNaturalMax - P.Stamina);
            P.Stamina += add;
            P.StaminaTick += n * StaminaInterval;
            if (P.Stamina >= StaminaNaturalMax) P.StaminaTick = now;
        }

        public static int StaminaNextSeconds()
        {
            if (P.Stamina >= StaminaNaturalMax) return 0;
            long now = Now();
            ClampStaminaTick(now);
            return (int)Math.Max(0, StaminaInterval - (now - P.StaminaTick));
        }

        /// <summary>
        /// 저장된 충전 기준 시각이 지금보다 뒤면 (기기 시계가 앞서 있을 때 저장된 뒤 시계가 돌아옴) 지금으로 고치고 저장한다 —
        /// 그대로 두면 그 시각이 올 때까지 충전이 멈춘다.
        /// </summary>
        static void ClampStaminaTick(long now)
        {
            if (P.StaminaTick <= now) return;
            P.StaminaTick = now;
            Save();
        }

        // ------------------------------------------------------------------ 일일 초기화

        /// <summary>DailyDate · WeekKey 형식 판 (PlayerProfile.DateKeyVer) — 1 = 고정 형식 (CultureInfo.InvariantCulture) yyyy-MM-dd.</summary>
        public const int DateKeyVersion = 1;
        const string DateKeyFormat = "yyyy-MM-dd";

        /// <summary>지난 CheckDayRollover 뒤로 일일 · 주간 초기화가 있었는지 (다른 곳에서 먼저 초기화했어도 로비가 알 수 있게).</summary>
        static bool _rolledOver;

        /// <summary>날짜 키 yyyy-MM-dd — 기기 언어 · 달력과 상관없는 고정 형식이라 문자열 순서 = 날짜 순서.</summary>
        public static string DayKeyOf(DateTime d) => d.ToString(DateKeyFormat, CultureInfo.InvariantCulture);

        static bool TryParseDayKey(string key, out DateTime d) =>
            DateTime.TryParseExact(key, DateKeyFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

        /// <summary>
        /// 지금 키가 저장된 키보다 '뒤의 날' 일 때만 true — 시계를 내일로 돌려 초기화 · 수령한 뒤 오늘로 되돌려도 다시 초기화되지 않는다
        /// (저장된 날이 지나야 다음 초기화). 비었거나 읽을 수 없는 키는 첫 실행처럼 true.
        /// </summary>
        static bool IsLaterDayKey(string nowKey, string storedKey) =>
            !TryParseDayKey(storedKey, out _) || string.CompareOrdinal(nowKey, storedKey) > 0;

        /// <summary>
        /// 예전 저장 (DateKeyVer 0) 의 키는 기기 언어의 달력으로 썼을 수 있어 (태국 불기 2569 등) 순서 비교를 믿을 수 없다 —
        /// 예전처럼 '오늘 · 이번 주와 다르면' 한 번만 초기화되도록 비워 둔다.
        /// </summary>
        static void MigrateDateKeys()
        {
            if (P.DateKeyVer >= DateKeyVersion) return;
            var now = DateTime.Now;
            if (P.DailyDate != DayKeyOf(now)) P.DailyDate = "";
            if (P.WeekKey != WeekKeyOf(now)) P.WeekKey = "";
            P.DateKeyVer = DateKeyVersion;
        }

        /// <summary>하루가 지났으면 일일 값 (일일 미션 · 상점 · 광고 횟수 · 돌림판) 을 비운다. 비웠으면 true.</summary>
        static bool RollDaily()
        {
            MigrateDateKeys();
            var today = DayKeyOf(DateTime.Now);
            if (!IsLaterDayKey(today, P.DailyDate)) return false;
            P.DailyDate = today;
            P.DailyCounts.Clear();
            _rolledOver = true;
            Save();
            return true;
        }

        public static void CheckDaily() => RollDaily();

        /// <summary>
        /// 날짜가 바뀌었는지 확인한다 — 로비에서 1초마다 불러도 가볍다 (바뀌었을 때만 저장).
        /// 일일 · 주간 초기화를 하고 오늘 출석 (미션 Login) 을 센다.
        /// 지난 호출 뒤로 일일 · 주간 초기화가 한 번이라도 있었으면 (다른 곳에서 먼저 초기화했어도) true — 화면을 다시 그릴 때.
        /// Changed 이벤트는 부르지 않는다 (부르는 쪽이 true 일 때 다시 그린다).
        /// </summary>
        public static bool CheckDayRollover()
        {
            if (P == null) return false;
            RollDaily();
            RollWeekly();
            TrackLogin();
            bool rolled = _rolledOver;
            _rolledOver = false;
            return rolled;
        }

        public static long DailyCount(string key) { CheckDaily(); return PlayerProfile.Get(P.DailyCounts, key); }
        static void AddDaily(string key) => PlayerProfile.Add(P.DailyCounts, key, 1);

        // ------------------------------------------------------------------ 계정 레벨

        public static int MaxAccountLevel => DB.AccountLevels.Keys.Max();

        public static int AccountExpForLevel(int lv) => DB.AccountLevels.TryGetValue(lv, out var r) ? r.TotalExp : int.MaxValue;

        public static bool AddAccountExp(int exp)
        {
            int before = P.AccountLevel;
            P.AccountExp += Math.Max(0, exp);
            while (P.AccountLevel < MaxAccountLevel && P.AccountExp >= AccountExpForLevel(P.AccountLevel + 1)) P.AccountLevel++;
            return P.AccountLevel > before;
        }

        public static bool SpeedUnlocked => P.AccountLevel >= DB.RuleInt("SpeedUnlockAccountLevel", 3);

        // ------------------------------------------------------------------ 영웅

        public static HeroSave GetHero(string key) => P.Heroes.FirstOrDefault(h => h.Key == key);
        public static HeroSave CurrentHero => GetHero(P.SelectedHero);

        public static string HeroShardKey(string heroKey) => "HeroShard_" + heroKey;

        public static bool CanUnlockHero(string key, out string reason)
        {
            reason = "";
            var h = GetHero(key);
            if (h == null || h.Unlocked) return false;
            if (!DB.HeroUnlocks.TryGetValue(key, out var u)) return false;
            if (u.UnlockType == "Gacha") { reason = "수비대 모집에서 획득"; return false; }
            if (u.UnlockType == "StageClear" && !StageSave(u.ConditionKey).Cleared)
            {
                reason = $"'{DB.Text(DB.Stages[u.ConditionKey].NameKey)}' 첫 클리어 시 합류";
                return false;
            }
            if (Count(u.MaterialKey) < u.MaterialValue) { reason = $"조각 {Count(u.MaterialKey)} / {u.MaterialValue}"; return false; }
            return true;
        }

        public static bool UnlockHero(string key)
        {
            if (!CanUnlockHero(key, out _)) return false;
            var u = DB.HeroUnlocks[key];
            Spend(new[] { (u.MaterialKey, (long)u.MaterialValue) });
            GetHero(key).Unlocked = true;
            Commit();
            return true;
        }

        public static void SelectHero(string key)
        {
            var h = GetHero(key);
            if (h == null || !h.Unlocked) return;
            P.SelectedHero = key;
            Commit();
        }

        public static int HeroLevelCap(HeroSave h)
        {
            int cap = 1;
            foreach (var r in DB.HeroLevels.Values) if (r.RequireAwaken <= h.Awaken) cap = Math.Max(cap, r.Level);
            return cap;
        }

        public static List<(string key, long n)> HeroLevelCost(HeroSave h)
        {
            var list = new List<(string, long)>();
            if (!DB.HeroLevels.TryGetValue(h.Level + 1, out var r)) return list;
            for (int i = 0; i < r.MaterialsKey.Length && i < r.MaterialsValue.Length; i++) list.Add((r.MaterialsKey[i], r.MaterialsValue[i]));
            return list;
        }

        public static bool CanLevelUpHero(HeroSave h) =>
            h.Unlocked && DB.HeroLevels.TryGetValue(h.Level + 1, out var r) && r.RequireAwaken <= h.Awaken && Has(HeroLevelCost(h));

        public static bool LevelUpHero(HeroSave h)
        {
            h = h == null ? null : GetHero(h.Key);
            if (h == null || !CanLevelUpHero(h)) return false;
            CheckDaily();
            CheckWeekly();
            string before = JsonUtility.ToJson(P);
            Spend(HeroLevelCost(h));
            h.Level++;
            Track("Growth");
            if (!TrySave())
            {
                h.Level--;
                JsonUtility.FromJsonOverwrite(before, P);
                return false;
            }
            Changed?.Invoke();
            return true;
        }

        // 저장 파일의 Awaken과 HeroAwaken 표를 그대로 사용해 이전 각성 단계가 초월로 이어진다.
        public static HeroAwakenRow NextAwaken(HeroSave h) => h != null && DB.HeroAwakens.TryGetValue(h.Awaken + 1, out var a) ? a : null;

        public static bool CanAwaken(HeroSave h)
        {
            var a = NextAwaken(h);
            return a != null && h.Unlocked && a.MaterialsValue > 0 && Count(HeroShardKey(h.Key)) >= a.MaterialsValue;
        }

        public static bool Awaken(HeroSave h)
        {
            if (h == null || h != GetHero(h.Key) || !CanAwaken(h)) return false;
            CheckDaily();
            CheckWeekly();
            var a = NextAwaken(h);
            string before = JsonUtility.ToJson(P);
            if (!Spend(new[] { (HeroShardKey(h.Key), (long)a.MaterialsValue) })) return false;
            h.Awaken++;
            Track("Growth");
            if (!TrySave())
            {
                h.Awaken--;
                JsonUtility.FromJsonOverwrite(before, P);
                return false;
            }
            Changed?.Invoke();
            return true;
        }

        public static int TrainLevel(HeroSave h, string trainKey) =>
            trainKey == "TR_MaxHP" ? P.SharedHp : trainKey == "TR_Attack" ? P.SharedAtk : P.SharedCrit;

        static void SetTrainLevel(string trainKey, int v)
        {
            if (trainKey == "TR_MaxHP") P.SharedHp = v;
            else if (trainKey == "TR_Attack") P.SharedAtk = v;
            else P.SharedCrit = v;
        }

        public static int TrainingGate => P.Heroes.Where(h => h.Unlocked).Max(h => h.Level);

        public static HeroTrainingCostRow TrainCost(HeroSave h, string trainKey) =>
            DB.HeroTrainingCosts.TryGetValue(TrainLevel(h, trainKey) + 1, out var c) ? c : null;

        public static bool CanTrain(HeroSave h, HeroTrainingRow t, out string reason)
        {
            reason = "";
            int lv = TrainLevel(h, t.Key);
            if (lv >= t.MaxLevel) { reason = "최대"; return false; }
            var c = TrainCost(h, t.Key);
            if (c == null) { reason = "최대"; return false; }
            if (TrainingGate < c.RequireHeroLevel) { reason = $"영웅 Lv.{c.RequireHeroLevel}"; return false; }
            if (Count(t.CostKey) < c.GoldCost) { reason = "골드 부족"; return false; }
            return true;
        }

        public static bool Train(HeroSave h, HeroTrainingRow t)
        {
            if (!CanTrain(h, t, out _)) return false;
            var c = TrainCost(h, t.Key);
            Spend(new[] { (t.CostKey, (long)c.GoldCost) });
            SetTrainLevel(t.Key, TrainLevel(h, t.Key) + 1);
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static string HeroTitle(HeroSave h)
        {
            string[] ranks = { "목동", "기사", "용사", "영웅" };
            return $"{ranks[Mathf.Clamp(h.Awaken, 0, 3)]}-{1 + (h.Level - 1) % 20 / 5}급";
        }

        // ------------------------------------------------------------------ 장비

        public static EquipSave AddEquip(string key)
        {
            var e = new EquipSave { Uid = P.NextEquipUid++, Key = key, Level = 1 };
            P.Equips.Add(e);
            return e;
        }

        public static EquipSave EquipByUid(int uid) => P.Equips.FirstOrDefault(e => e.Uid == uid);
        public static EquipRow Row(EquipSave e) => DB.Equips[e.Key];
        public static EquipSlot SlotOf(EquipRow r) => (EquipSlot)Enum.Parse(typeof(EquipSlot), r.EquipSlot);
        public static bool IsEquipped(EquipSave e) => P.Equipped.Contains(e.Uid);
        public static EquipSave Equipped(EquipSlot s) => EquipByUid(P.Equipped[(int)s]);

        public static bool SlotUnlocked(EquipSlot s) =>
            !DB.EquipSlots.TryGetValue(s.ToString(), out var info) || P.AccountLevel >= info.UnlockAccountLevel;

        public static int SlotUnlockLevel(EquipSlot s) => DB.EquipSlots.TryGetValue(s.ToString(), out var info) ? info.UnlockAccountLevel : 1;

        public static void Equip(EquipSave e)
        {
            var s = SlotOf(Row(e));
            if (!SlotUnlocked(s)) return;
            P.Equipped[(int)s] = e.Uid;
            Commit();
        }

        public static void Unequip(EquipSlot s)
        {
            P.Equipped[(int)s] = 0;
            Commit();
        }

        public static float EquipMainBonus(EquipSave e) =>
            DB.EquipLevels.TryGetValue(Row(e).GradeType + "|" + e.Level, out var r) ? r.MainBonus / 10000f : 0f;

        /// <summary>메인 옵션 값 (테이블 단위). 강화 구간별 누적 보너스는 EquipLevel.MainBonus를 따른다.</summary>
        public static float EquipMainValue(EquipSave e, int i = 0)
        {
            var r = Row(e);
            if (i >= r.MainOptionValues.Length) return 0f;
            return r.MainOptionValues[i] * (1f + EquipMainBonus(e));
        }

        public static string StatLabel(string stat)
        {
            switch (stat)
            {
                case "Attack": return "공격력";
                case "MaxHP": return "체력";
                case "Defence": return "방어력";
                case "Luck": return "행운";
                case "CriticalChance": return "치명타 확률";
                case "MinionAttack": return "미니언 공격력";
                case "MinionAttackSpeed": return "미니언 공격 속도";
                case "MinionCriticalChance": return "미니언 치명타";
                default: return stat;
            }
        }

        public static string FormatStat(string stat, string applyType, float value)
        {
            bool pct = applyType == "Rate" || stat.Contains("Critical");
            if (stat == "Luck") return $"+{value / 100f:0.####}%";
            if (pct) return $"+{value / 100f:0.#}%";
            // 작은 값은 소수까지 — '방어력 +2 → +2' 처럼 올라도 그대로로 보이지 않게
            float size = Mathf.Abs(value);
            return size < 10f ? $"+{value:0.##}" : size < 100f ? $"+{value:0.#}" : $"+{Mathf.RoundToInt(value)}";
        }

        public static string EquipScrollKey(EquipRow r) =>
            DB.EquipSlots.TryGetValue(r.EquipSlot, out var s) ? s.LevelUpMaterial : "EquipScroll_" + r.EquipSlot;

        public static List<(string key, long n)> EnhanceCost(EquipSave e)
        {
            var r = Row(e);
            var list = new List<(string, long)>();
            if (!DB.EquipLevels.TryGetValue(r.GradeType + "|" + (e.Level + 1), out var lv)) return list;
            for (int i = 0; i < lv.MaterialsKey.Length && i < lv.MaterialsValue.Length; i++)
                list.Add((lv.MaterialsKey[i] == "EquipScroll" ? EquipScrollKey(r) : lv.MaterialsKey[i], lv.MaterialsValue[i]));
            return list;
        }

        public static bool CanEnhance(EquipSave e) => e.Level < Row(e).MaxLevel && EnhanceCost(e).Count > 0 && Has(EnhanceCost(e));

        public static bool Enhance(EquipSave e)
        {
            if (!CanEnhance(e)) return false;
            Spend(EnhanceCost(e));
            e.Level++;
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static EquipMergeRow MergeRule(EquipSave e) => DB.EquipMerges.TryGetValue(Row(e).GradeType, out var m) ? m : null;

        public static List<EquipSave> MergeMaterials(EquipSave main)
        {
            var rule = MergeRule(main);
            if (rule == null) return new List<EquipSave>();
            return P.Equips.Where(x => x.Uid != main.Uid && x.Key == main.Key && !IsEquipped(x))
                           .OrderBy(x => x.Level).Take(rule.NeedSameCount - 1).ToList();
        }

        public static int MergeLevel(EquipSave main, List<EquipSave> materials, EquipRow result)
        {
            if (!MergeRule(main).KeepLevel) return 1;
            int level = main.Level;
            foreach (var material in materials) level = Mathf.Max(level, material.Level);
            return Mathf.Min(level, result.MaxLevel);
        }

        public static bool CanMerge(EquipSave main)
        {
            var rule = MergeRule(main);
            return rule != null && MergeMaterials(main).Count >= rule.NeedSameCount - 1 && P.Gold >= rule.GoldCost
                   && DB.EquipByFamilyGrade.ContainsKey(Row(main).FamilyKey + "|" + rule.ToGrade);
        }

        public static EquipSave Merge(EquipSave main, bool commit = true)
        {
            if (!CanMerge(main)) return null;
            var rule = MergeRule(main);
            var materials = MergeMaterials(main);
            var result = DB.EquipByFamilyGrade[Row(main).FamilyKey + "|" + rule.ToGrade];
            main.Level = MergeLevel(main, materials, result);
            foreach (var m in materials) P.Equips.Remove(m);
            P.Gold -= rule.GoldCost;
            main.Key = result.Key;
            if (commit) Commit();
            return main;
        }

        /// <summary>일괄 머지 — 장착 장비 제외, 낮은 등급부터 (GameRule BulkMerge*). preview = true 면 결과만 계산.</summary>
        public static List<string> BulkMerge(bool preview, out long goldNeeded)
        {
            // preview: 복사본에 골드를 넉넉히 준 채 돌려 보고 finally 에서 진짜 프로필 객체로 되돌린다 (도중에 예외가 나도 반드시).
            // 예전에는 저장 문자열로 새 프로필을 만들어 끼워서, 화면이 들고 있던 영웅 · 장비 객체가 옛것이 되어 그 뒤의 성장이 저장되지 않을 수 있었다.
            var real = P;
            var log = new List<string>();
            goldNeeded = 0;
            try
            {
                if (preview)
                {
                    P = JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(real));
                    P.Gold = long.MaxValue / 4;
                }
                long startGold = P.Gold;
                bool merged = true;
                while (merged)
                {
                    merged = false;
                    foreach (var grade in Enum.GetValues(typeof(EquipGrade)).Cast<EquipGrade>())
                    {
                        var main = P.Equips.Where(x => !IsEquipped(x) && GradeUtil.Parse(Row(x).GradeType) == grade)
                                           .GroupBy(x => x.Key).Where(g => g.Count() >= 3)
                                           .Select(g => g.OrderByDescending(x => x.Level).First()).FirstOrDefault();
                        if (main == null) continue;
                        if (!CanMerge(main)) continue;
                        var name = DB.Text(Row(main).NameKey);
                        var from = GradeUtil.Ko(Row(main).GradeType);
                        Merge(main, false);
                        log.Add($"{name} {from} → {GradeUtil.Ko(Row(main).GradeType)}");
                        merged = true;
                        break;
                    }
                }
                goldNeeded = startGold - P.Gold;
            }
            finally
            {
                if (preview) P = real;
            }
            if (!preview) Commit();
            return log;
        }

        // ------------------------------------------------------------------ 미니언 → LamGrowth.cs (v0.8 램 보유 · 편성 · 레벨)

        // ------------------------------------------------------------------ 특성

        public static int TalentLevel(string key) => (int)PlayerProfile.Get(P.Talents, key);
        public static bool TalentOpen(TalentRow t) => P.AccountLevel >= t.RequireAccountLevel;

        public static long TalentCost(TalentRow t) =>
            (long)Math.Round(t.CostBase * Math.Pow(1 + t.CostGrowth / 10000.0, TalentLevel(t.Key)));

        public static bool CanTalent(TalentRow t) => TalentOpen(t) && TalentLevel(t.Key) < t.MaxLevel && Count(t.CostKey) >= TalentCost(t);

        public static bool UpgradeTalent(TalentRow t)
        {
            if (!CanTalent(t)) return false;
            Spend(new[] { (t.CostKey, TalentCost(t)) });
            PlayerProfile.Set(P.Talents, t.Key, TalentLevel(t.Key) + 1);
            Track("Growth");   // 일일 미션 · 성장
            Commit();
            return true;
        }

        public static string TalentEffectText(TalentRow t, int level)
        {
            float v = t.ValuePerLevel * level;
            switch (t.StatType)
            {
                case "StartRunCoin": return $"시작 양털 +{v}";
                case "Luck": return $"대성공 확률 +{v / 100f:0.#}%";
                case "BarricadeMaxHP": return $"울타리 최대 내구도 +{v / 100f:0.#}%";
                case "MaxHP": return $"영웅 체력 +{v / 100f:0.#}%";
                case "MinionAttack": return $"미니언 공격력 +{v / 100f:0.#}%";
                case "RunCoinGain": return $"웨이브 양털 +{v / 100f:0.#}%";
                case "TimeoutDamageReduce": return $"시간 초과 피해 -{v / 100f:0.#}%";
                case "ReviveBarricadeRate": return $"부활 시 울타리 +{v / 100f:0.#}%p";
                case "FreeChoiceReroll": return $"무료 리롤 +{v}";
            }
            return $"{t.StatType} +{v}";
        }

        // ------------------------------------------------------------------ 스테이지

        public static StageSave StageSave(string key) => P.Stages.First(s => s.Key == key);

        public static bool StageUnlocked(StageRow s) => string.IsNullOrEmpty(s.UnlockStageKey) || StageSave(s.UnlockStageKey).Cleared;

        // 클리어 후에도 기록과 생존 상자는 열어 두되 전투는 다시 시작할 수 없다.
        public static bool StagePlayable(StageRow s) => s != null && StageUnlocked(s) && !StageSave(s.Key).Cleared;

        static void SelectPlayableStage()
        {
            if (DB.Stages.TryGetValue(P.SelectedStage ?? "", out var selected) && StagePlayable(selected)) return;
            P.SelectedStage = (DB.StageList.FirstOrDefault(StagePlayable) ?? DB.StageList.Last()).Key;
        }

        public static bool CanStart(StageRow s)
        {
            if (!StagePlayable(s)) return false;
            UpdateStamina();
            return P.Stamina >= s.StaminaCost;
        }

        /// <summary>입장 — 스태미나 소모 (패배해도 환불 없음) 후 런 로드아웃을 만든다.</summary>
        public static RunLoadout StartRun(StageRow s) => StartRun(s, null);

        public static RunLoadout StartRun(StageRow s, int? entrySeed)
        {
            if (!CanStart(s)) return null;
            var loadout = BuildLoadout();
            CheckDaily();
            CheckWeekly();
            string before = entrySeed.HasValue ? JsonUtility.ToJson(P) : null;
            if (entrySeed.HasValue)
            {
                var entry = new RunController(new RunState(s, loadout, entrySeed.Value));
                entry.Begin();
                P.EntryCheckpoint = RunSave.Capture(entry);
            }
            P.Stamina -= s.StaminaCost;
            Track("PlayStage");
            if (P.Stamina < StaminaNaturalMax && P.StaminaTick == 0) P.StaminaTick = Now();
            if (!TrySave() && before != null)
            {
                P = JsonUtility.FromJson<PlayerProfile>(before);
                Normalize();
                return null;
            }
            Changed?.Invoke();
            return loadout;
        }

        public static RunLoadout BuildLoadout() => BuildLoadout(CurrentHero, CurrentHero.Level);

        public static int PowerWithEquip(EquipSave item) => Power(BuildLoadout(CurrentHero, CurrentHero.Level, item));

        static RunLoadout BuildLoadout(HeroSave h, int level, EquipSave previewEquip = null)
        {
            var l = new RunLoadout { HeroKey = h.Key, HeroLevel = level, AwakenStep = h.Awaken, AccountLevel = P.AccountLevel, SpeedUnlocked = SpeedUnlocked };
            var m = l.Meta;
            if (DB.HeroLevels.TryGetValue(level, out var hl))
            {
                m.Apply(StatKind.Attack, true, hl.ATKBonus);
                m.Apply(StatKind.MaxHP, true, hl.MHPBonus);
            }
            float awaken = 0;
            for (int i = 1; i <= h.Awaken; i++) if (DB.HeroAwakens.TryGetValue(i, out var a)) awaken += a.StatBonusRate;
            if (awaken > 0)
            {
                m.Apply(StatKind.Attack, true, awaken);
                m.Apply(StatKind.MaxHP, true, awaken);
                m.Apply(StatKind.Defence, true, awaken);
            }
            foreach (var t in DB.HeroTrainings) m.Apply(t.StatType, t.ApplyType, t.ValuePerLevel * TrainLevel(h, t.Key));
            foreach (var s in SlotOrder)
            {
                var e = previewEquip != null && SlotOf(Row(previewEquip)) == s ? previewEquip : Equipped(s);
                if (e == null || !SlotUnlocked(s)) continue;
                var r = Row(e);
                for (int i = 0; i < r.MainOptions.Length; i++)
                    m.Apply(r.MainOptions[i], i < r.MainOptionApplyTypes.Length ? r.MainOptionApplyTypes[i] : "Add", EquipMainValue(e, i));
                if (!string.IsNullOrEmpty(r.EquipSkill)) l.EquipSkills.Add(r.EquipSkill);
            }
            foreach (var t in DB.Talents)
            {
                int lv = TalentLevel(t.Key);
                if (lv > 0) m.Apply(t.StatType, t.ApplyType, t.ValuePerLevel * lv);
            }
            // 지휘관 레벨 효과 (v0.8) — 레벨 2 ~ 현재 레벨 보상 합
            ApplyAccountRewards(m, P.AccountLevel);
            foreach (var mt in DB.MinionTypes)
            {
                l.MinionLevelBonus[mt.SkillTag] = MinionLevelBonus(mt.MinionKey);
                l.MinionSkillTier[mt.SkillTag] = MinionSkillTier(mt.MinionKey);
            }
            // 런에서 쓰는 램 = 편성 5마리 (v0.8)
            NormalizeDeck();
            l.UnlockedMinions.AddRange(P.Deck);
            return l;
        }

        /// <summary>전투력 — 기획서에 공식이 없어 임시 산식 (공격력 × 60 + 체력 × 3 + 방어 × 40 + 치명타% × 50).</summary>
        public static int Power(RunLoadout l = null)
        {
            l = l ?? BuildLoadout();
            var d = l.HeroDef;
            float atk = l.Meta.Final(StatKind.Attack, d.Attack);
            float hp = l.Meta.Final(StatKind.MaxHP, d.MaxHP);
            float def = l.Meta.Final(StatKind.Defence, d.Defence);
            float crit = (d.CriticalChance + l.Meta.A(StatKind.CriticalChance)) / 100f;
            float lamLv = 0f;
            foreach (var k in l.UnlockedMinions)
                if (DB.MinionTypeOf(k) is MinionTypeRow mt && l.MinionLevelBonus.TryGetValue(mt.SkillTag, out var b)) lamLv += b;
            float baseDps = 0f, withGearDps = 0f;
            float speed = Mathf.Max(0.1f, 1f + l.Meta.R(StatKind.MinionAttackSpeed));
            foreach (var key in l.UnlockedMinions)
            {
                if (!DB.Units.TryGetValue(key, out var unit)) continue;
                float dps = unit.Attack * unit.AttackSpeed / 10000f;
                float critBonus = unit.TargetPriority == "Barricade" ? 0f : Mathf.Max(0f, unit.CriticalDamage / 10000f - 1f);
                float baseChance = Mathf.Clamp01(unit.CriticalChance / 10000f);
                float gearChance = Mathf.Clamp01((unit.CriticalChance + l.Meta.A(StatKind.MinionCriticalChance)) / 10000f);
                baseDps += dps * (1f + baseChance * critBonus);
                withGearDps += dps * speed * (1f + gearChance * critBonus);
            }
            float tempoBonus = baseDps > 0f ? withGearDps / baseDps - 1f : 0f;
            float minion = (l.Meta.R(StatKind.MinionAttack) + tempoBonus) * 2000f + lamLv * 400f;
            float attackTempo = Mathf.Max(0.1f, 1f + l.Meta.R(StatKind.AttackSpeed));
            float lamSkill = l.UnlockedMinions.Sum(key => DB.MinionTypeOf(key) is MinionTypeRow type &&
                l.MinionSkillTier.TryGetValue(type.SkillTag, out int tier) ? tier * 36f : 0f);
            return Mathf.RoundToInt(atk * 60f * attackTempo + hp * 3f + def * 40f + crit * 50f + minion + lamSkill);
        }

        /// <summary>런 종료 정산 — 지휘관 경험치(늑대 처치 + 클리어 보너스, v0.8) · 최고 기록 · 클리어 보상 · 생존 상자.</summary>
        public static bool TrySettle(StageRow stage, RunResult result, string runId, out RunSettlement settlement)
        {
            string before = JsonUtility.ToJson(P);
            settlement = Settle(stage, result, runId);
            if (TrySave())
            {
                Changed?.Invoke();
                return true;
            }
            P = JsonUtility.FromJson<PlayerProfile>(before);
            Normalize();
            settlement = null;
            return false;
        }

        public static RunSettlement Settle(StageRow stage, RunResult r, string runId = null)
        {
            CheckDaily();
            CheckWeekly();
            var st = new RunSettlement { Result = r, StageKey = stage.Key };
            if (runId != null && P.LastSettledRun == runId) return st;
            var ss = StageSave(stage.Key);
            st.PrevBest = ss.BestDay;
            int exp = r.KillExp + r.SurvivedDays * DB.RuleInt("AccountExpPerDay", 0) + (r.Victory ? stage.ClearAccountExp : 0);
            st.AccountExp = exp;
            st.PrevLevel = P.AccountLevel;
            st.LevelUp = AddAccountExp(exp);
            // 로비로 돌아가면 지휘관 레벨업 연출 (아직 못 본 연출이 있으면 그 레벨부터)
            if (st.LevelUp && P.CommanderLevelShownFrom <= 0) P.CommanderLevelShownFrom = st.PrevLevel;
            if (r.SurvivedDays > ss.BestDay) { ss.BestDay = r.SurvivedDays; st.NewBest = true; }
            // 미션 (v0.6) — 생존 일수 · 처치 · 클리어 · 선택지 트리
            Track("SurviveDays", r.SurvivedDays);
            Track("KillWolf", r.Kills);
            Track("PickChoice", r.ChoicesPicked);
            Track("Tier3Skill", r.Tier3Picked);
            Track("FusionSkill", r.FusionPicked);
            if (r.Victory) Track("ClearStage");
            if (r.Victory)
            {
                ss.ClearCount++;
                if (!ss.Cleared)
                {
                    ss.Cleared = true;
                    SelectPlayableStage();
                    st.FirstClear = true;
                    st.Rewards.AddRange(GrantReward(stage.FirstClearReward));
                    MarkHeroShards(stage.Key);
                    st.NewHero = RecruitStageHero(stage.Key);
                    if (st.NewHero != null) st.Rewards.RemoveAll(x => x.Key == HeroShardKey(st.NewHero));
                }
                st.Rewards.AddRange(GrantReward(stage.ClearReward));
            }
            else
            {
                // 진 판 · 포기한 판도 버틴 날만큼, 반복 클리어 보상의 50% 비율로 (2026-12-04 사용자 결정)
                foreach (var line in DefeatReward(stage, r.SurvivedDays))
                {
                    CreditReward(line);
                    st.Rewards.Add(line);
                }
            }
            if (DB.SurviveRewards.TryGetValue(stage.Key, out var chests))
                foreach (var c in chests)
                    if (ss.BestDay >= c.Day && st.PrevBest < c.Day) st.NewChests.Add(c.Day);
            if (runId != null)
            {
                P.LastSettledRun = runId;
                P.EntryCheckpoint = null;
            }
            if (runId == null) Commit();
            return st;
        }

        /// <summary>
        /// 진 판 진행 보상 (지급 전 목록) — 반복 클리어 보상의 고정 줄(골드 · 보석 · 주문서) × 버틴 날 / 전체 날 × GameRule DefeatRewardRate(만분율).
        /// 무작위 장비 주문서 줄은 이긴 판만. 버틴 날이 0이면 없음.
        /// </summary>
        public static List<RewardLine> DefeatReward(StageRow stage, int survivedDays)
        {
            var lines = new List<RewardLine>();
            if (stage == null || stage.TotalDays <= 0 || survivedDays <= 0 || string.IsNullOrEmpty(stage.ClearReward)) return lines;
            long days = Math.Min(survivedDays, stage.TotalDays);
            long rate = Math.Max(0, DB.RuleInt("DefeatRewardRate", 5000));
            foreach (var row in DB.RewardGroup(stage.ClearReward).Where(x => x.GrantType != "Random"))
            {
                long amount = row.Amount * rate * days / (10000L * stage.TotalDays);
                if (amount > 0) lines.Add(new RewardLine { Key = row.ContentKey, Amount = amount, Type = row.ContentType });
            }
            return lines;
        }

        public static SurviveRewardRow NextChest(StageRow s)
        {
            if (!DB.SurviveRewards.TryGetValue(s.Key, out var list)) return null;
            var ss = StageSave(s.Key);
            return list.FirstOrDefault(c => !ss.ClaimedChests.Contains(c.Day));
        }

        public static bool ChestReady(StageRow s)
        {
            var c = NextChest(s);
            return c != null && StageSave(s.Key).BestDay >= c.Day;
        }

        public static List<RewardLine> TotalRewards(IEnumerable<RewardLine> lines) =>
            lines.GroupBy(x => (x.Key, x.Type)).Select(g => new RewardLine {
                Key = g.Key.Key, Type = g.Key.Type, Amount = g.Sum(x => x.Amount), Deferred = g.Sum(x => x.Deferred)
            }).ToList();

        public static List<RewardLine> ClaimReadyChests(StageRow s)
        {
            var rewards = new List<RewardLine>();
            if (!ChestReady(s)) return rewards;
            while (ChestReady(s))
            {
                var chest = NextChest(s);
                StageSave(s.Key).ClaimedChests.Add(chest.Day);
                rewards.AddRange(GrantReward(chest.RewardKey));
            }
            Commit();
            return TotalRewards(rewards);
        }

        public static List<RewardLine> ClaimChest(StageRow s)
        {
            if (!ChestReady(s)) return null;
            var c = NextChest(s);
            StageSave(s.Key).ClaimedChests.Add(c.Day);
            var lines = GrantReward(c.RewardKey);
            Commit();
            return lines;
        }

        // ------------------------------------------------------------------ 뽑기

        public const string RecruitGroup = "Lam_Box", EquipmentGroup = "Equip_Premium";
        public const string NormalKey = "ChestKey_Normal", PremiumKey = "ChestKey_Premium";
        public static long EquipmentKeys => Count(NormalKey) + Count(PremiumKey);

        public static int Pity(string group) => (int)PlayerProfile.Get(P.Pity, group);

        public static bool CanPull(GachaProductRow p, out string payWith)
        {
            payWith = null;
            if (p == null || !DB.GachaProducts.Contains(p)) return false;
            if (p.CostType == "AD")
            {
                payWith = "AD";
                return p.LimitCount <= 0 || DailyCount(p.Key) < p.LimitCount;
            }
            if (!string.IsNullOrEmpty(p.SubCostKey) &&
                (p.GachaGroup == EquipmentGroup ? EquipmentKeys : Count(p.SubCostKey)) >= p.SubCostValue) { payWith = p.SubCostKey; return true; }
            payWith = p.CostKey;
            return Count(p.CostKey) >= p.CostValue;
        }

        public static List<GachaItem> Pull(GachaProductRow p)
        {
            if (!CanPull(p, out var pay)) return null;
            if (pay == "AD") AddDaily(p.Key);
            else if (pay == p.SubCostKey && p.GachaGroup == EquipmentGroup)
            {
                long normal = Math.Min(Count(NormalKey), p.SubCostValue);
                if (!Spend(new[] { (NormalKey, normal), (PremiumKey, p.SubCostValue - normal) })) return null;
            }
            else if (!Spend(new[] { (pay, pay == p.SubCostKey ? (long)p.SubCostValue : p.CostValue) })) return null;
            Track("GachaPull", p.PullCount);

            var g = DB.GachaGroups[p.GachaGroup];
            var res = new List<GachaItem>();
            bool firstTen = p.GachaGroup == RecruitGroup && p.PullCount == 10 && !P.FirstHeroTenUsed;
            var owned = new HashSet<string>(P.Equips.Select(e => e.Key));
            for (int i = 0; i < p.PullCount; i++)
            {
                bool tenLast = p.PullCount >= 10 && i == p.PullCount - 1 && !string.IsNullOrEmpty(g.TenPullMinGrade);
                var item = PullOne(g, tenLast, firstTen && tenLast && HeroGuarantee && !res.Any(r => r.RewardType == "Hero"));
                if (p.GachaGroup == RecruitGroup && RecruitFromDraw(item))
                {
                    res.Add(item);
                    continue;
                }
                if (item.RewardType == "Equip") { item.IsNew = !owned.Contains(item.Key); owned.Add(item.Key); }
                else if (CardUnit(item.Key) is string lam) item.IsNew = !MinionOwned(lam);
                var line = new RewardLine { Key = item.Key, Amount = item.RewardType == "Equip" ? 1 : item.Amount };
                CreditReward(line);
                item.Amount = (int)line.Amount;
                item.Deferred = (int)line.Deferred;
                res.Add(item);
            }
            if (firstTen) P.FirstHeroTenUsed = true;
            Commit();
            return res;
        }

        static GachaItem PullOne(GachaGroupRow g, bool tenLast, bool guaranteeNew)
        {
            int pity = Pity(g.GroupKey) + 1;
            bool forcePity = g.PityCount > 0 && pity >= g.PityCount;
            var grades = DB.GachaGrades[g.GradeGroupKey];
            GachaItem item;
            if (!forcePity && !tenLast && g.CardRate > 0 && Rnd.Chance(g.CardRate))
            {
                var rows = DB.RewardGroup(g.CardReward);
                var pick = Rnd.Weighted(rows, r => r.Weight);
                item = new GachaItem { Grade = "Card", RewardType = "Item", Key = pick.ContentKey, Amount = (int)pick.Amount };
                PlayerProfile.Set(P.Pity, g.GroupKey, DB.RuleInt("GachaCardCountsPity", 1) != 0 ? pity : pity - 1);
                return item;
            }
            GachaGradeRow gr;
            // 첫 10회 보장과 전설 보장이 겹치면 전설 영웅을 지급한다. 신화는 미니언 전용이다.
            if (guaranteeNew)
            {
                var eligible = grades.Where(x => (x.GachaGrade == "Epic" || x.GachaGrade == "Legendary")
                    && (forcePity ? x.PityRate : x.BonusRate) > 0).ToList();
                gr = Rnd.Weighted(eligible, x => forcePity ? x.PityRate : x.BonusRate);
            }
            else if (forcePity) gr = Rnd.Weighted(grades.Where(x => x.PityRate > 0).ToList(), x => x.PityRate);
            else if (tenLast) gr = Rnd.Weighted(grades.Where(x => x.BonusRate > 0).ToList(), x => x.BonusRate);
            else gr = Rnd.Weighted(grades, x => x.GradeRate);
            var pool = DB.GachaPool.TryGetValue(g.GroupKey + "|" + gr.GachaGrade, out var pl) ? pl : new List<EquipGachaRow>();
            if (guaranteeNew)
            {
                var missing = pool.Where(x => MissingRecruit(x.RewardKey)).ToList();
                if (missing.Count > 0) pool = missing;
            }
            var row = Rnd.Weighted(pool, x => DrawWeight(x));
            item = new GachaItem { Grade = gr.GachaGrade, RewardType = row?.RewardType ?? "Item", Key = row?.RewardKey ?? "Gold", Amount = row?.RewardValue ?? 1 };
            bool hitPity = g.PityCount > 0 && !string.IsNullOrEmpty(g.PityGrade) && GradeUtil.Parse(gr.GachaGrade) >= GradeUtil.Parse(g.PityGrade);
            PlayerProfile.Set(P.Pity, g.GroupKey, hitPity ? Math.Max(0, pity - g.PityCount) : pity);
            return item;
        }

        // ------------------------------------------------------------------ 상점

        public static long ShopPrice(ShopProductRow p) => p.CostValue + p.CostStep * DailyCount(p.Key);

        public static bool CanBuy(ShopProductRow p, out string reason)
        {
            reason = "";
            long limit = HoldingLimit(p.RewardKey);
            if (limit > 0 && Count(p.RewardKey) > limit - p.RewardValue)
            {
                reason = "보유 한도까지 " + Math.Max(0, limit - Count(p.RewardKey)) + "개 남았습니다";
                return false;
            }
            if (p.LimitCount > 0 && DailyCount(p.Key) >= p.LimitCount) { reason = "매진"; return false; }
            if (p.CostType == "Fund" && Count(p.CostKey) < ShopPrice(p)) { reason = "부족"; return false; }
            return true;
        }

        /// <summary>상점 구매 (인앱 없음 — Free / Fund / AD). AD 상품은 광고를 끝까지 본 뒤(Ads.ShowRewarded) 부른다.</summary>
        public static bool Buy(ShopProductRow p)
        {
            if (!CanBuy(p, out _)) return false;
            if (p.CostType == "Fund") Spend(new[] { (p.CostKey, ShopPrice(p)) });
            long amount = p.RewardValue;
            PlayerProfile.Add(P.Bought, p.Key, 1);
            if (p.LimitCount > 0 || p.CostStep > 0) AddDaily(p.Key);
            Grant(p.RewardKey, amount);
            Commit();
            return true;
        }
    }
}
