using System;
using System.Collections.Generic;
using WoollyDefense.Data;

namespace WoollyDefense.Meta
{
    /// <summary>보상형 광고 결과 — 실패 이유에 따라 안내 문구가 다르다.</summary>
    public enum AdResult
    {
        /// <summary>끝까지 봄 → 보상.</summary>
        Rewarded,
        /// <summary>중간에 닫음 → 보상 없음.</summary>
        Closed,
        /// <summary>광고를 불러오거나 띄우지 못함 (오프라인 · 광고 없음 · 시간 초과 · SDK 준비 전).</summary>
        Unavailable,
        /// <summary>재생 전 미디에이션 로드 실패. 한시적 대체 지급은 이 경우에만 허용한다.</summary>
        LoadFailed,
    }

    // 로드 전에도 크기가 확정된 배너만 전투 중 예약 공간을 그대로 쓸 수 있다.
    public interface IFixedBannerSlot
    {
        float FixedBannerHeightPx { get; }
    }

    /// <summary>
    /// 광고 SDK 연결부. 기기(Android · iOS)는 <c>Scripts/AdMob/AdMobProvider</c>, 에디터 · PC 는 <c>View/SimulatedAds</c> (가짜 광고 화면),
    /// 테스트 · QA 는 <see cref="InstantAdProvider"/>.
    /// </summary>
    public interface IAdProvider
    {
        /// <summary>보상형 광고를 띄운다. 끝나면 done(결과) 를 한 번 부른다.</summary>
        void ShowRewarded(string placementKey, Action<AdResult> done);
        /// <summary>상단 배너를 보이거나 숨긴다.</summary>
        void SetBanner(bool visible);
        /// <summary>SDK가 그리는 배너 높이 (화면 픽셀). 0 이면 GameRule BannerSimHeightDp 로 자리만 잡는다.</summary>
        float BannerHeightPx { get; }
        /// <summary>배너를 SDK가 직접 그리는지 (아니면 게임이 '배너 자리' 를 그림).</summary>
        bool DrawsBanner { get; }
    }

    /// <summary>광고 동의 · 개인정보 옵션 (UMP) — 지역 규정상 필요하면 메뉴에 '광고 · 개인정보 설정' 버튼을 띄운다.</summary>
    public interface IAdPrivacy
    {
        bool PrivacyOptionsRequired { get; }
        void ShowPrivacyOptions(Action done);
    }

    /// <summary>
    /// 광고 테스트 기기 — GameRule AdMobTestDeviceIds 에 넣은 폰은 실제 광고 단위여도 테스트 광고만 받는다
    /// (내 폰에서 실제 광고를 보거나 누르면 AdMob 이 부정 트래픽으로 보고 계정을 막을 수 있음).
    /// 이 기기의 ID 는 메뉴의 '광고 테스트 기기' 줄에서 보고 복사한다 (UI/Lobby/LobbyAdTestDevice).
    /// </summary>
    public interface IAdTestDevice
    {
        /// <summary>이 기기의 AdMob 테스트 기기 ID (Android: ANDROID_ID 의 MD5, 대문자 32자리). 알 수 없으면 null.</summary>
        string ThisDeviceTestId { get; }
    }

    public sealed class UnavailableAdProvider : IAdProvider
    {
        public void ShowRewarded(string placementKey, Action<AdResult> done) => done?.Invoke(AdResult.Unavailable);
        public void SetBanner(bool visible) { }
        public float BannerHeightPx => 0f;
        public bool DrawsBanner => true;
    }

    /// <summary>바로 보상을 주는 광고 (EditMode 테스트 · QA 봇 · 자동 진행).</summary>
    public sealed class InstantAdProvider : IAdProvider
    {
        public AdResult Result = AdResult.Rewarded;
        /// <summary>false = 중간에 닫음 (예전 테스트 호환).</summary>
        public bool Succeed { get => Result == AdResult.Rewarded; set => Result = value ? AdResult.Rewarded : AdResult.Closed; }
        public int Shown;
        public void ShowRewarded(string placementKey, Action<AdResult> done) { Shown++; done?.Invoke(Result); }
        public void SetBanner(bool visible) { }
        public float BannerHeightPx => 0f;
        public bool DrawsBanner => false;
    }

    /// <summary>
    /// 광고 (v0.6 BM — 인앱 없음 · 광고로 보석) — Shop.xlsx AdPlacement 의 하루 제한 · 쿨타임을 지키고,
    /// 끝까지 본 광고를 세어 미션(WatchAd)에 반영한다. 상품 · 부활 등 '무엇을 주는지'는 부르는 쪽이 정한다.
    /// </summary>
    public static class Ads
    {
        public static IAdProvider Provider = new InstantAdProvider();
        public const string BannerKey = "BN_Top";
#if WOOLLY_AD_CHECK
        public static Action OpenIntegrationCheck;
#endif
        // Android 공개판은 LevelPlay에서만 운영 광고를 받는다. 광고사 선택은 관리자에서 한다.
#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_STORE && !WOOLLY_INTERNAL_AAB && !WOOLLY_AD_CHECK
        public static bool PublicLevelPlay => true;
#else
        public static bool PublicLevelPlay => false;
#endif
        // 29일간 공개판은 재생 전 로딩 실패에 한해 대체 지급한다. 기존 무료 모드와 종료 시각은 같다.
        static readonly long ReliefStart = new DateTimeOffset(2026, 12, 24, 8, 4, 0, TimeSpan.FromHours(9)).ToUnixTimeSeconds();
        static readonly long ReliefEnd = ReliefStart + 29L * 86400;
        const string ReliefEndedKey = "AdReliefEnded_20270122";
        static double _reliefDeadline;
        static bool _reliefOnLoadFailure;
        public static bool FreeRewards { get; private set; }

        // Android 13 이상에서는 사용자 시계 설정과 독립적인 OS 네트워크 시간을 우선한다.
        static long RewardTime()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var version = new UnityEngine.AndroidJavaClass("android.os.Build$VERSION");
                if (version.GetStatic<int>("SDK_INT") >= 33)
                {
                    using var system = new UnityEngine.AndroidJavaClass("android.os.SystemClock");
                    using var clock = system.CallStatic<UnityEngine.AndroidJavaObject>("currentNetworkTimeClock");
                    return clock.Call<long>("millis") / 1000;
                }
            }
            catch (UnityEngine.AndroidJavaException) { } // 부팅 후 아직 동기화되지 않은 기기
#endif
            return Outgame.Now();
        }

        public static void BeginRewardPeriod()
        {
            SetRewardPeriod(RewardTime(), UnityEngine.Time.realtimeSinceStartupAsDouble, PublicLevelPlay);
        }

        static void SetRewardPeriod(long utc, double elapsed, bool publicLevelPlay)
        {
            FreeRewards = _reliefOnLoadFailure = false;
            if (Outgame.P == null || PlayerProfile.Get(Outgame.P.Counters, ReliefEndedKey) != 0) return;
            if (utc >= ReliefEnd) { EndRelief(); return; }
            if (utc < ReliefStart) return;
            FreeRewards = !publicLevelPlay;
            _reliefOnLoadFailure = publicLevelPlay;
            _reliefDeadline = elapsed + (ReliefEnd - utc);
        }

        // 앱을 켜 둔 채 종료 시각을 넘어도 전환한다. 한 번 끝난 프로필은 시계를 되돌려도 다시 열지 않는다.
        public static bool UpdateRewardPeriod(double elapsed)
        {
            if ((!FreeRewards && !_reliefOnLoadFailure) || elapsed < _reliefDeadline) return false;
            bool refresh = FreeRewards;
            EndRelief();
            return refresh;
        }

        static void EndRelief()
        {
            FreeRewards = _reliefOnLoadFailure = false;
            PlayerProfile.Set(Outgame.P.Counters, ReliefEndedKey, 1);
            Outgame.Save();
        }

        public static bool TestUnits
        {
            get
            {
#if WOOLLY_INTERNAL_AAB || WOOLLY_AD_CHECK || (UNITY_ANDROID && !UNITY_EDITOR && !WOOLLY_STORE)
                return true;
#else
                return DB.RuleInt("AdMobTestMode", 1) != 0;
#endif
            }
        }

        /// <summary>
        /// 실제 광고 SDK 연결부를 만드는 함수. SDK 어셈블리(Scripts/AdMob, 패키지 com.google.ads.mobile 이 있을 때만 컴파일)가
        /// 기기(Android · iOS)에서 시작할 때 등록한다. null 이면 GameRoot 가 가짜 광고(SimulatedAdProvider)를 쓴다.
        /// </summary>
        public static Func<IAdProvider> NativeFactory;

        public static IAdProvider CreateMobileProvider()
        {
            try
            {
                var provider = NativeFactory?.Invoke();
                if (provider != null) return provider;
                UnityEngine.Debug.LogError("[Ads] 모바일 광고 SDK가 등록되지 않았습니다.");
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError("[Ads] 모바일 광고 SDK를 시작하지 못했습니다 · " + e.Message);
            }
            return new UnavailableAdProvider();
        }

        /// <summary>광고 화면이 떠 있는 동안 (같은 버튼을 두 번 눌러 두 번 받지 않게).</summary>
        public static bool Busy { get; private set; }
        // 화면 상단 여백과 실제 배너 송출을 분리한다. 광고가 중단되어도 게임의 터치 위치는 같다.
        public static bool BannerReserved { get; private set; }
        public static bool BannerVisible { get; private set; }
        /// <summary>배너가 보이거나 숨거나 SDK 배너 높이가 바뀔 때 (레이아웃 갱신).</summary>
        public static event Action BannerChanged;

        public static AdPlacementRow Row(string key) =>
            key != null && DB.AdPlacements != null && DB.AdPlacements.TryGetValue(key, out var r) ? r : null;

        public static long ShownToday(string key) => Outgame.DailyCount("AD:" + key);

        /// <summary>다시 볼 수 있을 때까지 남은 초 (0 = 지금 가능).</summary>
        public static int CooldownLeft(string key)
        {
            var r = Row(key);
            if (r == null || r.CooldownSec <= 0 || Outgame.P == null) return 0;
            long last = PlayerProfile.Get(Outgame.P.AdLast, key);
            if (last <= 0) return 0;
            long now = Outgame.Now();
            if (last > now)
            {
                // 시계가 앞서 있을 때 본 광고 — 시계가 돌아온 뒤 몇 시간씩 막히지 않게 '지금 봤다' 로 고친다 (쿨타임은 지금부터 그대로)
                last = now;
                PlayerProfile.Set(Outgame.P.AdLast, key, now);
                Outgame.Save();
            }
            return (int)Math.Max(0, last + r.CooldownSec - now);
        }

        /// <summary>이 위치의 광고를 지금 볼 수 있는지 (하루 제한 · 쿨타임). 안 되면 사용자에게 보일 이유.</summary>
        public static bool CanShow(string key, out string reason)
        {
            reason = null;
            var r = Row(key);
            if (r == null || r.AdType != "Rewarded") { reason = "광고를 불러오지 못했습니다"; return false; }
            if (Busy) { reason = "광고를 보는 중입니다"; return false; }
            if (r.DailyLimit > 0 && ShownToday(key) >= r.DailyLimit) { reason = "오늘은 더 볼 수 없습니다"; return false; }
            int cd = CooldownLeft(key);
            if (cd > 0) { reason = $"{FormatWait(cd)} 뒤에 다시 볼 수 있습니다"; return false; }
            return true;
        }

        public static string FormatWait(int sec) => sec >= 3600 ? $"{sec / 3600}시간 {sec % 3600 / 60}분" : sec >= 60 ? $"{sec / 60}분" : $"{sec}초";

        public const string ClosedText = "광고를 끝까지 보면 보상을 받을 수 있습니다";
        public const string UnavailableText = "광고를 불러오지 못했습니다. 잠시 뒤 다시 시도해 주세요";

        /// <summary>
        /// 보상형 광고 — 끝까지 보면 횟수 · 쿨타임을 기록하고 미션 WatchAd 를 올린 뒤 onReward.
        /// 볼 수 없거나 중간에 닫거나 못 불러오면 onFail(이유).
        /// </summary>
        public static void ShowRewarded(string key, Action onReward, Action<string> onFail = null)
        {
            if (!CanShow(key, out var why)) { onFail?.Invoke(why); return; }
            Busy = true;
            bool completed = false;
            void Complete(AdResult result)
            {
                if (completed) return;
                completed = true;
                Busy = false;
                bool relief = _reliefOnLoadFailure && result == AdResult.LoadFailed;
                if (result != AdResult.Rewarded && !relief)
                {
                    onFail?.Invoke(result == AdResult.Closed ? ClosedText : UnavailableText);
                    return;
                }
                Record(key);
                onReward?.Invoke();
                Outgame.Commit();
            }
            // 같은 제한 검사와 미션·쿨타임·보상 경로를 쓰되, 시청/노출 이벤트는 SDK에 보내지 않는다.
            if (FreeRewards) { Complete(AdResult.Rewarded); return; }
            try { Provider.ShowRewarded(key, Complete); }
            catch (Exception e)
            {
                if (completed) throw;
                UnityEngine.Debug.LogWarning("[Ads] 광고 표시 실패 · " + e.Message);
                Complete(AdResult.Unavailable);
            }
        }

        static void Record(string key)
        {
            Outgame.Track("WatchAd");
            PlayerProfile.Add(Outgame.P.DailyCounts, "AD:" + key, 1);
            PlayerProfile.Set(Outgame.P.AdLast, key, Outgame.Now());
        }

        // ------------------------------------------------------------------ 배너

        static bool ReserveBanner(bool inBattle)
        {
            var r = Row(BannerKey);
            return r != null && r.AdType == "Banner" && (inBattle ? r.ShowInBattle : r.ShowInLobby);
        }

        public static bool BannerWanted(bool inBattle) => !FreeRewards && ReserveBanner(inBattle);

        // 표시 요청과 실제 로드 완료를 구분한다. 동의 확인 후 광고 제공자가 확정되면 한 번 더 판단한다.
        public static bool InBattleBannerContext { get; private set; }

        public static void UpdateBanner(bool inBattle)
        {
            bool reserve = ReserveBanner(inBattle);
            InBattleBannerContext = inBattle;
            // 로비에서 이미 확보한 고정 크기 배너는 로딩/재시도 중에도 요청을 취소하지 않는다.
            // 적응형 배너나 로비 요청 없이 시작한 전투에는 늦게 새 광고를 넣지 않는다.
            bool continuing = BannerReserved && BannerVisible &&
                Provider is IFixedBannerSlot slot && slot.FixedBannerHeightPx > 0f;
            bool visible = reserve && !FreeRewards &&
                (!inBattle || !Provider.DrawsBanner || Provider.BannerHeightPx > 0f || continuing);
            Provider.SetBanner(visible);
            if (reserve == BannerReserved && visible == BannerVisible) return;
            BannerReserved = reserve;
            BannerVisible = visible;
            BannerChanged?.Invoke();
        }

        /// <summary>
        /// 아직 안 불러온 배너의 높이 어림 (화면 픽셀) — 고정 적응형 배너 크기 규칙: 폭 320dp 에 50dp 비율, 50 ~ 90dp, 화면 높이의 15% 까지.
        /// 한 번이라도 배너가 뜨면 실제 높이를 기억해 쓰므로(GameRoot) 첫 실행에서만 쓴다.
        /// </summary>
        public static float ExpectedBannerPx(float widthPx, float heightPx, float dpi)
        {
            float density = dpi > 1f ? dpi / 160f : widthPx / 360f;
            if (density <= 0f) return 0f;
            float w = widthPx / density;
            float h = w > 655f ? w / 728f * 90f : w > 632f ? 81f : w > 526f ? w / 468f * 60f : w > 432f ? 68f : w / 320f * 50f;
            h = Math.Min(Math.Max(h, 50f), Math.Max(50f, Math.Min(90f, heightPx / density * 0.15f)));
            return (float)Math.Round(h) * density;
        }

        /// <summary>SDK 배너 높이가 바뀌었을 때 (적응형 배너 로드 등) SDK 연결부가 부른다.</summary>
        public static void NotifyBannerResized() => BannerChanged?.Invoke();

        // ------------------------------------------------------------------ 테스트 기기

        public const string TestDeviceRule = "AdMobTestDeviceIds";

        /// <summary>GameRule AdMobTestDeviceIds 에 넣은 테스트 기기 ID (대문자, 중복 없음).</summary>
        public static List<string> TestDeviceIds() => ParseDeviceIds(DB.RuleStr(TestDeviceRule, ""));

        /// <summary>쉼표 · 세미콜론 · 공백 · 줄바꿈으로 나눈 ID 목록 — 따옴표는 떼고 대문자로 맞춘다.</summary>
        public static List<string> ParseDeviceIds(string s)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(s)) return list;
            foreach (var part in s.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string id = part.Trim().Trim('"', '\'').ToUpperInvariant();
                if (id.Length > 0 && !list.Contains(id)) list.Add(id);
            }
            return list;
        }

        public static bool IsTestDevice(string id) => !string.IsNullOrEmpty(id) && TestDeviceIds().Contains(id.Trim().ToUpperInvariant());

        // 기기 식별 실패 시 등록된 테스트 폰을 일반 이용자로 오인하지 않는다.
        public static bool UseAndroidTestAds(string id)
        {
            if (TestUnits || id == null || id.Length != 32) return true;
            foreach (char c in id) if (!Uri.IsHexDigit(c)) return true;
            return IsTestDevice(id);
        }

#if UNITY_EDITOR
        public static void SetRewardTimeForTests(DateTimeOffset now, double elapsed = 0, bool publicLevelPlay = false) =>
            SetRewardPeriod(now.ToUnixTimeSeconds(), elapsed, publicLevelPlay);
#endif

        /// <summary>테스트 · 디버그용 — 상태 초기화.</summary>
        public static void ResetForTests(IAdProvider provider = null)
        {
            FreeRewards = _reliefOnLoadFailure = false;
            Provider = provider ?? new InstantAdProvider();
            Busy = false;
            InBattleBannerContext = BannerReserved = BannerVisible = false;
        }
    }
}
