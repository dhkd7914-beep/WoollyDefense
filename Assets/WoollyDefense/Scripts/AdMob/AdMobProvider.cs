#if WOOLLY_ADMOB
using System;
using System.Collections.Generic;
using GoogleMobileAds.Api;
using GoogleMobileAds.Common;
using GoogleMobileAds.Ump.Api;
using UnityEngine;
using UnityEngine.Scripting;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.UI;
using WoollyDefense.View;

[assembly: AlwaysLinkAssembly]

namespace WoollyDefense.AdMob
{
    /// <summary>기기(Android · iOS) 빌드에서 시작할 때 AdMob 연결부를 등록한다. 에디터 · PC 는 가짜 광고 그대로.</summary>
    [Preserve]
    public static class AdMobBootstrap
    {
        [Preserve]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
#if !UNITY_EDITOR
            Ads.NativeFactory = () => new AdMobProvider();
#endif
        }
    }

    /// <summary>
    /// AdMob (Google Mobile Ads Unity 플러그인 11.7.0) 광고 연결부 — 2026-11-27 결정.
    /// 시작: 광고 동의(UMP) 갱신 → 필요하면 동의 창 → 광고 요청 가능해지면 초기화 (아동 대상 표시 · 광고 등급은 GameRule).
    ///   첫 실행이 오프라인 등으로 실패하면, 광고를 누를 때 · 화면을 옮길 때(1분에 한 번까지) 다시 시도한다.
    /// 보상형: 광고 위치(AdPlacement)마다 광고 단위를 미리 불러 두고, 없으면 GameRule AdLoadTimeoutSec 까지 기다림.
    ///   불러 둔 지 50분이 넘은 광고는 만료됐을 수 있어 버리고 새로 불러온다.
    /// 배너: 화면 위 고정 적응형 배너. 높이가 정해지면 Ads.NotifyBannerResized → GameRoot 가 그만큼 화면을 내림.
    /// GameRule AdMobTestMode = 1 이면 표의 광고 단위 대신 Google 공개 테스트 광고 단위를 쓴다.
    /// GameRule AdMobTestDeviceIds 에 넣은 폰은 실제 광고 단위여도 테스트 광고만 받는다 (내 폰에서 실제 광고를 누르지 않게).
    /// </summary>
    public sealed class AdMobProvider : IAdProvider, IAdPrivacy, IAdTestDevice, IFixedBannerSlot
    {
#if UNITY_IOS
        const string TestRewarded = "ca-app-pub-3940256099942544/1712485313", TestBanner = "ca-app-pub-3940256099942544/2435281174";
#else
        const string TestRewarded = "ca-app-pub-3940256099942544/5224354917", TestBanner = "ca-app-pub-3940256099942544/9214589741";
#endif
        bool _initStarted, _ready, _consentBusy;
        float _lastConsentTry = -999f;
        Action _onReady;
        readonly Dictionary<string, RewardedAd> _loaded = new Dictionary<string, RewardedAd>();
        readonly Dictionary<string, DateTime> _loadedAt = new Dictionary<string, DateTime>();
        /// <summary>보상형 광고는 불러온 뒤 약 1시간이면 만료된다 — 그 전에 새로 불러온다.</summary>
        static readonly TimeSpan MaxAdAge = TimeSpan.FromMinutes(50);
        readonly Dictionary<string, List<Action<bool>>> _loading = new Dictionary<string, List<Action<bool>>>();
        BannerView _banner;
        bool _bannerWanted, _bannerLoaded, _bannerNeedsRetry;
        float _bannerPx;
        RectTransform _overlay;

        // LevelPlayAndroid 설정이 활성화되고 동의가 확인된 경우에만 광고 제공자를 교체한다.
        // 등록된 테스트 폰은 항상 Google 데모 단위만 사용한다.
        public interface IMediation : IAdProvider, IDisposable { }
        public static Func<IMediation> MediationFactory;
        IMediation _mediation;

        public AdMobProvider()
        {
            SetAnalytics(false);
            RequestConsentThenInit();
        }

        // 광고 허용 여부와 분석 동의는 별개다. 별도 분석 동의가 없는 지역 판정에만 수집을 허용한다.
        // 광고 노출과 보상은 Google Mobile Ads SDK에서 자동 기록하므로 수동 전송하지 않는다.
        void SetAnalytics(bool consentChecked)
        {
            WoollyDefense.Run.ProgressAnalytics.SetCollection(false);
#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_STORE && !WOOLLY_INTERNAL_AAB
            try
            {
                bool collect = consentChecked && ConsentInformation.ConsentStatus == ConsentStatus.NotRequired &&
                    !TestMode && DB.RuleInt("AdMobChildDirected", 0) == 0;
                AndroidOfferwall.SetAccess(collect && ConsentInformation.CanRequestAds());
                using (var sdk = new AndroidJavaClass("com.google.firebase.analytics.FirebaseAnalytics"))
                using (var analytics = sdk.CallStatic<AndroidJavaObject>("getInstance", UnityEngine.Android.AndroidApplication.currentContext))
                    analytics.Call("setAnalyticsCollectionEnabled", collect);
                WoollyDefense.Run.ProgressAnalytics.SetCollection(collect);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Firebase] 분석 설정 실패 · " + e.GetType().Name);
            }
#endif
        }

        public bool DrawsBanner => true;
        // 동의가 끝나기 전에는 단말 식별자를 읽지 않고 공개판의 표준 슬롯만 예약한다.
        public static float StandardBannerPx => 50f * (Screen.dpi > 1f ? Screen.dpi / 160f : Screen.width / 360f);
        public float FixedBannerHeightPx => _mediation != null || (!_ready && Ads.PublicLevelPlay)
            ? StandardBannerPx : 0f;
        /// <summary>배너가 아직 안 불러졌으면 0 — GameRoot 가 지난번 높이(없으면 어림값)로 자리를 잡아 두어 화면이 밀리지 않는다.</summary>
        public float BannerHeightPx => _mediation?.BannerHeightPx ?? (_bannerWanted && _bannerLoaded ? _bannerPx : 0f);

#if UNITY_ANDROID
        bool TestMode => Ads.TestUnits || Ads.UseAndroidTestAds(ThisDeviceTestId);
#else
        bool TestMode => Ads.TestUnits || Ads.IsTestDevice(ThisDeviceTestId);
#endif
#if WOOLLY_AD_CHECK
        public bool CanCheckIntegration => !_consentBusy && !Ads.Busy && ConsentInformation.CanRequestAds()
            && DB.RuleInt("AdMobChildDirected", 0) == 0;
#endif

        /// <summary>SDK 콜백은 다른 스레드에서 올 수 있어 Unity 메인 스레드로 넘긴다.</summary>
        static void Main(Action a) => MobileAdsEventExecutor.ExecuteInUpdate(a);

        string Unit(string placementKey, bool banner)
        {
            if (TestMode) return banner ? TestBanner : TestRewarded;
            var r = Ads.Row(placementKey);
            if (r == null) return null;
#if UNITY_IOS
            return r.AdUnitIos;
#else
            return r.AdUnitAndroid;
#endif
        }

        // ------------------------------------------------------------------ 동의 → 초기화

        void RequestConsentThenInit()
        {
            if (_initStarted || _consentBusy) return;
            // 아래 콜백들은 Main() = MobileAdsEventExecutor 큐로 넘어간다. 큐를 비우는 실행기 오브젝트는
            // MobileAds.* 를 처음 부를 때에야 생기는데, 첫 MobileAds 호출(InitSdk)이 바로 그 콜백 안에 있어서
            // 먼저 만들어 두지 않으면 동의 콜백이 영영 실행되지 않는다 (광고 전부 '불러오지 못함').
            MobileAdsEventExecutor.Initialize();
            _consentBusy = true;
            _lastConsentTry = Time.realtimeSinceStartup;
            var req = new ConsentRequestParameters { TagForUnderAgeOfConsent = DB.RuleInt("AdMobChildDirected", 0) != 0 };
            ConsentInformation.Update(req, err => Main(() =>
            {
                if (err != null) Debug.LogWarning("[AdMob] 광고 동의 정보 갱신 실패: " + err.Message);
                if (err != null)
                {
                    _consentBusy = false;
                    if (ConsentInformation.CanRequestAds()) InitSdk();
                    return;
                }
                ConsentForm.LoadAndShowConsentFormIfRequired(formErr => Main(() =>
                {
                    _consentBusy = false;
                    if (formErr != null) Debug.LogWarning("[AdMob] 광고 동의 창 실패: " + formErr.Message);
                    SetAnalytics(formErr == null);
                    if (ConsentInformation.CanRequestAds()) InitSdk();
                    else if (!_initStarted) Debug.LogWarning("[AdMob] 광고 동의를 확인하지 못해 아직 광고를 준비하지 않았습니다 — 광고를 누르거나 화면을 옮길 때 다시 시도");
                }));
            }));
        }

        /// <summary>
        /// 아직 초기화 전이면 동의 확인 · 초기화를 다시 시도한다 (첫 실행이 오프라인이었던 경우).
        /// force = 사용자가 광고를 누름 → 바로, 아니면 1분에 한 번까지.
        /// </summary>
        void RetryInit(bool force)
        {
            if (_initStarted || _consentBusy) return;
            if (!force && Time.realtimeSinceStartup - _lastConsentTry < 60f) return;
            RequestConsentThenInit();
        }

        /// <summary>SDK 가 준비되면 a 를 부른다 (준비 전이면 초기화를 다시 시도하고 기다림).</summary>
        void WhenReady(Action a)
        {
            if (_ready) { a(); return; }
            _onReady = a;
            RetryInit(true);
        }

        void InitSdk()
        {
            // 동의 화면과 분석 동의 처리는 유지하되, 무료 지급 중에는 광고 초기화·선로딩을 보류한다.
            if (Ads.FreeRewards || _initStarted) return;
            _initStarted = true;
            if (!TestMode && (Ads.PublicLevelPlay || MediationFactory != null))
            {
                // 공개판은 설정 누락·초기화 실패 시에도 AdMob 운영 광고로 전환하지 않는다.
                if (MediationFactory == null) { _initStarted = false; return; }
                // 아동 대상 설정에서는 일반 이용자용 입찰을 시작하지 않는다.
                if (DB.RuleInt("AdMobChildDirected", 0) != 0) { _initStarted = false; return; }
                try { _mediation = MediationFactory(); }
                catch (Exception e) { Debug.LogWarning("[Ads] 미디에이션 초기화 실패 · " + e.GetType().Name); }
                if (_mediation == null) { _initStarted = false; return; }
                Ready();
                return;
            }
            var testDevices = Ads.TestDeviceIds();
            MobileAds.SetRequestConfiguration(new RequestConfiguration
            {
                // 대상 연령 13세 이상 일반 (2026-11-27 결정) — GameRule AdMobChildDirected = 1 이면 아동 대상 표시
                AgeRestrictedTreatment = DB.RuleInt("AdMobChildDirected", 0) != 0 ? AgeRestrictedTreatment.Child : AgeRestrictedTreatment.Unspecified,
                MaxAdContentRating = Rating(DB.RuleStr("AdMobMaxRating", "T")),
                // 광고 테스트 기기 (GameRule AdMobTestDeviceIds) — 이 폰들에는 실제 광고 단위여도 테스트 광고만
                TestDeviceIds = testDevices,
            });
            Debug.Log("[AdMob] " + (TestMode ? "테스트 광고 단위 사용" : "일반 광고 단위 사용"));
            MobileAds.Initialize(status => Main(Ready));
        }

        void Ready()
        {
            _ready = true;
            // 뒤늦게 테스트용 적응형 배너로 결정되면 전투 중에는 기존처럼 숨긴다.
            if (_mediation == null && Ads.PublicLevelPlay && Ads.InBattleBannerContext &&
                ReferenceEquals(Ads.Provider, this)) Ads.UpdateBanner(true);
            Debug.Log("[Ads] 초기화 완료" + (TestMode ? " — 테스트 광고 단위" : ""));
            PrepareAds();
            var pending = _onReady;
            _onReady = null;
            pending?.Invoke();
        }

        bool CanLoad => !Ads.FreeRewards && _ready && !_consentBusy && ConsentInformation.CanRequestAds();

        void PrepareAds()
        {
            if (!CanLoad) return;
            if (_mediation != null) { _mediation.SetBanner(_bannerWanted); return; }
            if (_bannerWanted) EnsureBanner();
            var units = new HashSet<string>();
            foreach (var row in DB.AdPlacements.Values)
            {
                if (row.AdType != "Rewarded") continue;
                var unit = Unit(row.Key, false);
                if (!string.IsNullOrEmpty(unit) && units.Add(unit)) Load(unit, null);
            }
        }

        static MaxAdContentRating Rating(string s)
        {
            switch ((s ?? "").Trim().ToUpperInvariant())
            {
                case "G": return MaxAdContentRating.G;
                case "PG": return MaxAdContentRating.PG;
                case "MA": return MaxAdContentRating.MA;
                default: return MaxAdContentRating.T;
            }
        }

        // ------------------------------------------------------------------ 보상형

        public void ShowRewarded(string placementKey, Action<AdResult> done)
        {
            if (Ads.FreeRewards) { done?.Invoke(AdResult.Unavailable); return; }
            if (_mediation != null)
            {
                if (CanLoad) _mediation.ShowRewarded(placementKey, done);
                else done?.Invoke(AdResult.Unavailable);
                return;
            }
            bool waitingForLevelPlay = Ads.PublicLevelPlay && !TestMode;
            string unit = waitingForLevelPlay ? null : Unit(placementKey, false);
            if ((!waitingForLevelPlay && string.IsNullOrEmpty(unit)) || (_ready && (!CanLoad || waitingForLevelPlay)))
            { done?.Invoke(AdResult.Unavailable); return; }
            if (_ready && TakeLoaded(unit, out var ready))
            {
                Show(unit, ready, done);
                return;
            }
            // 아직 준비 전(첫 실행이 오프라인 등)이거나 불러 둔 광고가 없으면 잠깐 기다린다
            bool waiting = true;
            Loading(true);
            UIK.After(Mathf.Max(1f, DB.RuleFloat("AdLoadTimeoutSec", 8f)), () =>
            {
                if (!waiting) return;
                waiting = false;
                _onReady = null;
                Loading(false);
                done?.Invoke(waitingForLevelPlay ? AdResult.LoadFailed : AdResult.Unavailable);
            });
            WhenReady(() =>
            {
                if (!waiting) return;
                if (_mediation != null || waitingForLevelPlay)
                {
                    waiting = false;
                    Loading(false);
                    ShowRewarded(placementKey, done);
                    return;
                }
                Load(unit, ok =>
                {
                    if (!waiting) return;
                    waiting = false;
                    Loading(false);
                    if (ok && TakeLoaded(unit, out var ad)) Show(unit, ad, done);
                    else done?.Invoke(AdResult.Unavailable);
                });
            });
        }

        /// <summary>불러 둔 광고를 꺼낸다 — 띄울 수 없거나 너무 오래된(만료됐을 수 있는) 광고는 버리고 false.</summary>
        bool TakeLoaded(string unit, out RewardedAd ad)
        {
            ad = null;
            if (!_loaded.TryGetValue(unit, out var a)) return false;
            bool stale = _loadedAt.TryGetValue(unit, out var at) && DateTime.UtcNow - at > MaxAdAge;
            _loaded.Remove(unit);
            _loadedAt.Remove(unit);
            if (a == null || stale || !a.CanShowAd())
            {
                if (stale) Debug.Log("[AdMob] 오래된 보상형 광고를 버리고 새로 불러옵니다");
                a?.Destroy();
                return false;
            }
            ad = a;
            return true;
        }

        void Load(string unit, Action<bool> cb)
        {
            if (!CanLoad) { cb?.Invoke(false); return; }
            if (_loaded.ContainsKey(unit)) { cb?.Invoke(true); return; }
            if (_loading.TryGetValue(unit, out var waiters)) { if (cb != null) waiters.Add(cb); return; }
            waiters = new List<Action<bool>>();
            if (cb != null) waiters.Add(cb);
            _loading[unit] = waiters;
            void Loaded(RewardedAd ad, string error)
            {
                if (!_loading.TryGetValue(unit, out var current) || current != waiters)
                { ad?.Destroy(); return; }
                _loading.Remove(unit);
                bool ok = ad != null && error == null && CanLoad;
                if (ok)
                {
                    _loaded[unit] = ad;
                    _loadedAt[unit] = DateTime.UtcNow;
                }
                else
                {
                    ad?.Destroy();
                    Debug.LogWarning("[AdMob] 보상형 광고 불러오기 실패 · " + error);
                }
                foreach (var waiter in waiters) waiter(ok);
            }
            UIK.After(Mathf.Max(30f, DB.RuleFloat("AdLoadTimeoutSec", 8f)), () =>
            {
                if (_loading.TryGetValue(unit, out var current) && current == waiters) Loaded(null, "시간 초과");
            });
            try { RewardedAd.Load(unit, new AdRequest(), (ad, err) => Main(() => Loaded(ad, err?.GetMessage()))); }
            catch (Exception e) { Loaded(null, e.Message); }
        }

        void Show(string unit, RewardedAd ad, Action<AdResult> done)
        {
            bool previousAudioPause = AudioListener.pause;
            var display = new RewardedAdSession(result =>
            {
                AudioListener.pause = previousAudioPause;
                try { ad.Destroy(); }
                catch (Exception e) { Debug.LogWarning("[AdMob] 광고 정리 실패 " + e.GetType().Name); }
                done?.Invoke(result);
                Load(unit, null);
            });
            try
            {
                ad.OnAdFullScreenContentOpened += () => Main(display.Displayed);
                ad.OnAdFullScreenContentClosed += () => Main(display.Closed);
                ad.OnAdFullScreenContentFailed += e => Main(() =>
                {
                    Debug.LogWarning("[AdMob] 보상형 광고 표시 실패: " + e?.GetMessage());
                    display.Failed();
                });
                AudioListener.pause = true;
                ad.Show(reward => Main(display.Rewarded));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AdMob] 광고 표시 실패 · " + e.Message);
                display.Failed();
            }
        }

        /// <summary>광고를 불러오는 동안 화면을 덮는 '불러오는 중' 표시.</summary>
        void Loading(bool on)
        {
            if (!on)
            {
                if (_overlay != null) UnityEngine.Object.Destroy(_overlay.gameObject);
                _overlay = null;
                return;
            }
            if (_overlay != null || GameRoot.I == null) return;
            _overlay = UIK.Node("AdLoading", GameRoot.I.AdLayer);
            _overlay.Fill();
            UIK.Dim(_overlay, 0.6f);
            var t = UIK.Label(_overlay, "광고를 불러오는 중…", 15, Color.white);
            t.rectTransform.AtCenter(0f, 0f, 280f, 30f);
        }

        // ------------------------------------------------------------------ 배너

        public void SetBanner(bool visible)
        {
            _bannerWanted = visible;
            if (!_ready)
            {
                if (visible) RetryInit(false);   // 첫 실행이 오프라인이었으면 화면을 옮길 때 다시 시도 (1분에 한 번까지)
                return;
            }
            if (_mediation != null) { _mediation.SetBanner(visible && CanLoad); return; }
            if (visible && CanLoad)
            {
                EnsureBanner();
                if (_bannerLoaded) _banner.Show();
            }
            else _banner?.Hide();
            Ads.NotifyBannerResized();
        }

        void EnsureBanner()
        {
            if (!CanLoad) return;
            if (_banner != null)
            {
                if (_bannerNeedsRetry)
                {
                    _bannerNeedsRetry = false;
                    _banner.LoadAd(new AdRequest());
                }
                return;
            }
            var size = AdSize.GetCurrentOrientationAnchoredAdaptiveBannerAdSizeWithWidth(MobileAds.Utils.GetDeviceSafeWidth());
            var banner = _banner = new BannerView(Unit(Ads.BannerKey, true), size, AdPosition.Top);
            _banner.Hide();
            _banner.OnBannerAdLoaded += () => Main(() =>
            {
                if (_banner != banner) return;
                _bannerLoaded = true;
                _bannerNeedsRetry = false;
                _bannerPx = _banner.GetHeightInPixels();
                if (_bannerWanted) _banner.Show(); else _banner.Hide();
                Ads.NotifyBannerResized();
            });
            _banner.OnBannerAdLoadFailed += e => Main(() =>
            {
                if (_banner != banner) return;
                _bannerLoaded = false;
                _bannerPx = 0f;
                _banner?.Hide();
                Ads.NotifyBannerResized();
                Debug.LogWarning("[AdMob] 배너 불러오기 실패: " + e?.GetMessage());
                UIK.After(30f, () =>
                {
                    if (_banner != banner || _bannerLoaded || !CanLoad) return;
                    _bannerNeedsRetry = true;
                    if (_bannerWanted) EnsureBanner();
                });
            });
            _banner.LoadAd(new AdRequest());
        }

        // ------------------------------------------------------------------ 테스트 기기

        string _deviceTestId;
        bool _deviceTestIdRead;

        /// <summary>AdMob 이 이 기기를 부르는 테스트 ID — SDK 가 logcat 에 'setTestDeviceIds(...)' 로 찍는 값과 같다.</summary>
        public string ThisDeviceTestId
        {
            get
            {
                if (!_deviceTestIdRead) { _deviceTestIdRead = true; _deviceTestId = ReadDeviceTestId(); }
                return _deviceTestId;
            }
        }

        /// <summary>
        /// Android: ANDROID_ID 의 MD5 (대문자 32자리). ANDROID_ID 는 앱 서명 키마다 달라서
        /// 개발용 APK 와 Play 로 설치한 게임의 ID 가 다르다 — Play 로 설치한 게임에서 읽은 ID 를 넣을 것.
        /// iOS 는 SDK 가 Xcode 콘솔에 찍는 ID 를 쓴다 (앱에서 같은 값을 만들 수 없음).
        /// </summary>
        static string ReadDeviceTestId()
        {
#if UNITY_ANDROID
            try
            {
                using (var resolver = UnityEngine.Android.AndroidApplication.currentContext.Call<AndroidJavaObject>("getContentResolver"))
                using (var secure = new AndroidJavaClass("android.provider.Settings$Secure"))
                {
                    string androidId = secure.CallStatic<string>("getString", resolver, "android_id");
                    if (string.IsNullOrEmpty(androidId)) return null;
                    using (var md5 = new System.Security.Cryptography.MD5CryptoServiceProvider())
                    {
                        var hash = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(androidId));
                        var sb = new System.Text.StringBuilder(32);
                        foreach (var b in hash) sb.Append(b.ToString("X2"));
                        return sb.ToString();
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AdMob] 테스트 기기 ID 를 읽지 못했습니다: " + e.Message);
                return null;
            }
#else
            return null;
#endif
        }

        // ------------------------------------------------------------------ 개인정보 옵션 (UMP)

        public bool PrivacyOptionsRequired => ConsentInformation.PrivacyOptionsRequirementStatus == PrivacyOptionsRequirementStatus.Required;

        public void ShowPrivacyOptions(Action done)
        {
            if (_consentBusy || Ads.Busy) { done?.Invoke(); return; }
            _consentBusy = true;
            _banner?.Hide();
            _mediation?.SetBanner(false);
            WoollyDefense.Run.ProgressAnalytics.SetCollection(false);
            Offerwall.Configure(null);
            ConsentForm.ShowPrivacyOptionsForm(err => Main(() =>
            {
                _consentBusy = false;
                if (err != null) Debug.LogWarning("[AdMob] 개인정보 옵션 창 실패 · " + err.Message);
                SetAnalytics(err == null);
                if (_mediation != null)
                {
                    _mediation.Dispose();
                    _mediation = null;
                    _initStarted = _ready = false;
                }
                foreach (var ad in _loaded.Values) ad.Destroy();
                _loaded.Clear();
                _loadedAt.Clear();
                _loading.Clear();
                var oldBanner = _banner;
                _banner = null;
                oldBanner?.Destroy();
                _bannerLoaded = _bannerNeedsRetry = false;
                _bannerPx = 0f;
                Ads.NotifyBannerResized();
                if (ConsentInformation.CanRequestAds())
                {
                    if (_ready) PrepareAds(); else InitSdk();
                }
                done?.Invoke();
            }));
        }
    }
}
#endif
