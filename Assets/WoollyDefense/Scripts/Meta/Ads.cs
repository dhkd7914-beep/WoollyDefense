using System;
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

        /// <summary>
        /// 실제 광고 SDK 연결부를 만드는 함수. SDK 어셈블리(Scripts/AdMob, 패키지 com.google.ads.mobile 이 있을 때만 컴파일)가
        /// 기기(Android · iOS)에서 시작할 때 등록한다. null 이면 GameRoot 가 가짜 광고(SimulatedAdProvider)를 쓴다.
        /// </summary>
        public static Func<IAdProvider> NativeFactory;

        /// <summary>광고 화면이 떠 있는 동안 (같은 버튼을 두 번 눌러 두 번 받지 않게).</summary>
        public static bool Busy { get; private set; }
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
            return (int)Math.Max(0, last + r.CooldownSec - Outgame.Now());
        }

        /// <summary>이 위치의 광고를 지금 볼 수 있는지 (하루 제한 · 쿨타임). 안 되면 사용자에게 보일 이유.</summary>
        public static bool CanShow(string key, out string reason)
        {
            reason = null;
            var r = Row(key);
            if (r == null) { reason = "광고를 불러오지 못했습니다"; return false; }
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
            Provider.ShowRewarded(key, result =>
            {
                Busy = false;
                if (result != AdResult.Rewarded)
                {
                    onFail?.Invoke(result == AdResult.Unavailable ? UnavailableText : ClosedText);
                    return;
                }
                Record(key);
                onReward?.Invoke();
                Outgame.Commit();
            });
        }

        static void Record(string key)
        {
            PlayerProfile.Add(Outgame.P.DailyCounts, "AD:" + key, 1);
            PlayerProfile.Set(Outgame.P.AdLast, key, Outgame.Now());
            Outgame.Track("WatchAd");
        }

        // ------------------------------------------------------------------ 배너

        /// <summary>지금 화면(로비 / 인게임)에서 상단 배너를 보여야 하는지 — AdPlacement BN_Top.</summary>
        public static bool BannerWanted(bool inBattle)
        {
            var r = Row(BannerKey);
            return r != null && r.AdType == "Banner" && (inBattle ? r.ShowInBattle : r.ShowInLobby);
        }

        public static void UpdateBanner(bool inBattle)
        {
            bool want = BannerWanted(inBattle);
            Provider.SetBanner(want);
            if (want == BannerVisible) return;
            BannerVisible = want;
            BannerChanged?.Invoke();
        }

        /// <summary>SDK 배너 높이가 바뀌었을 때 (적응형 배너 로드 등) SDK 연결부가 부른다.</summary>
        public static void NotifyBannerResized() => BannerChanged?.Invoke();

        /// <summary>테스트 · 디버그용 — 상태 초기화.</summary>
        public static void ResetForTests(IAdProvider provider = null)
        {
            Provider = provider ?? new InstantAdProvider();
            Busy = false;
            BannerVisible = false;
        }
    }
}
