using System;
using System.Collections.Generic;

namespace WoollyDefense.Meta
{
    [Serializable] public class KV { public string K; public long V; }

    [Serializable]
    public class HeroSave
    {
        public string Key;
        public bool Unlocked;
        public int Level = 1;
        public int Awaken;
        public int TrainHp, TrainAtk, TrainCrit;
    }

    [Serializable]
    public class EquipSave
    {
        public int Uid;
        public string Key;
        public int Level = 1;
    }

    [Serializable]
    public class StageSave
    {
        public string Key;
        public bool Cleared;
        public int BestDay;
        public int ClearCount;
        public List<int> ClaimedChests = new List<int>();
    }

    /// <summary>아웃게임 저장 데이터 (JSON, persistentDataPath).</summary>
    [Serializable]
    public class PlayerProfile
    {
        public int Version = 1;
        public bool TenDayCampaignMigrated;
        public List<Run.PromptReceipt> RunReceipts = new List<Run.PromptReceipt>();
        public string LastSettledRun;
        public WoollyDefense.Run.RunSave EntryCheckpoint;
        public bool ReduceBattleEffects;
        public long Gold, Gem;
        public string OfferwallUser, OfferwallReceipt;
        public long OfferwallMail;
        public int Stamina;
        public long StaminaTick;
        public List<KV> Items = new List<KV>();
        public List<KV> DeferredRewards = new List<KV>(); // 보유 한도로 받지 못한 수량만 키별로 합산

        public bool ChoiceCoachSeen, HoldHintSeen, NextDayCoachSeen;
        public int GuideBaselineLevel;
        public int AccountLevel = 1;
        public int AccountExp;

        public string SelectedHero = "10001_Captain";
        public string SelectedStage = "S_01";
        public List<HeroSave> Heroes = new List<HeroSave>();
        public int SharedHp, SharedAtk, SharedCrit;
        public bool SharedTrainingMigrated, WelcomeClaimed, FirstHeroTenUsed;
        public long PendingTrainingGold, PendingTalentGems;

        public List<EquipSave> Equips = new List<EquipSave>();
        public string[] EquipWishes = new string[4]; // 부위별 FamilyKey. 미지정은 균등 추첨
        public int NextEquipUid = 1;
        public int[] Equipped = new int[4];   // Weapon, Armor, Ring, Necklace → Uid (0 = 비어 있음)

        public List<KV> MinionLevels = new List<KV>();
        /// <summary>보유한 램 (v0.8) — 램 모집에서 처음 얻으면 보유, 다시 얻으면 MinionCard_{키} 가 레벨업 재료.</summary>
        public List<string> OwnedMinions = new List<string>();
        /// <summary>편성한 램 5마리 (v0.8) — 런의 출정 · 소환 카드 · 무작위 소환은 이 안에서만.</summary>
        public List<string> Deck = new List<string>();
        /// <summary>성장 체계 판 (8 = v0.8 램 보유 · 편성 · 지휘관 레벨).</summary>
        public int GrowthVer;
        /// <summary>로비에서 보여 줄 지휘관 레벨업 연출 — 정산 전 레벨 (0 = 없음).</summary>
        public int CommanderLevelShownFrom;
        public List<KV> Talents = new List<KV>();
        public List<StageSave> Stages = new List<StageSave>();
        public List<KV> Pity = new List<KV>();
        public List<KV> DailyCounts = new List<KV>();
        public string DailyDate = "";
        public List<KV> Bought = new List<KV>();
        // v0.6 BM — 미션 (DailyCounts · WeeklyCounts · Counters 에 "C:세는값" · "MC:미션키"), 광고 마지막 시청 시각 (유닉스 초)
        public List<KV> WeeklyCounts = new List<KV>();
        public string WeekKey = "";
        /// <summary>
        /// DailyDate · WeekKey 형식 판 (1 = 고정 형식 yyyy-MM-dd, Outgame.DateKeyVersion). 0 = 예전 저장 — 기기 언어의 달력으로
        /// 썼을 수 있어 (예: 태국 불기 2569) 한 번 다시 맞춘다. 예전 파일이 0 으로 읽히도록 초기값을 두지 않는다.
        /// </summary>
        public int DateKeyVer;
        public List<KV> Counters = new List<KV>();
        public List<KV> AdLast = new List<KV>();
        public bool SpeedX2;
        // 설정 (기본은 모두 켜짐 — 예전 저장 파일에 없어도 false 가 '켜짐'이 되도록 '끄기'로 저장)
        public bool BgmOff, SfxOff, VibrationOff;

        public static long Get(List<KV> list, string key)
        {
            foreach (var kv in list) if (kv.K == key) return kv.V;
            return 0;
        }

        public static void Set(List<KV> list, string key, long v)
        {
            foreach (var kv in list) if (kv.K == key) { kv.V = v; return; }
            list.Add(new KV { K = key, V = v });
        }

        public static void Add(List<KV> list, string key, long d) => Set(list, key, Get(list, key) + d);
    }
}
