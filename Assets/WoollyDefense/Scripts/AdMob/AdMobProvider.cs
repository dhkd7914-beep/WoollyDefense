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
    /// </summary>
    public sealed class AdMobProvider : IAdProvider, IAdPrivacy
    {
#if UNITY_IOS
        const string TestRewarded = "ca-app-pub-3940256099942544/1712485313", TestBanner = "ca-app-pub-3940256099942544/2435281174";
#else
        const string TestRewarded = "ca-app-pub-3940256099942544/5224354917", TestBanner = "ca-app-pub-3940256099942544/9214589741";
#endif
        bool _initStarted, _ready, _consentBusy;
        float _lastConsentTry = -999f;
        readonly List<Action> _onReady = new List<Action>();
        readonly Dictionary<string, RewardedAd> _loaded = new Dictionary<string, RewardedAd>();
        readonly Dictionary<string, DateTime> _loadedAt = new Dictionary<string, DateTime>();
        /// <summary>보상형 광고는 불러온 뒤 약 1시간이면 만료된다 — 그 전에 새로 불러온다.</summary>
        static readonly TimeSpan MaxAdAge = TimeSpan.FromMinutes(50);
        readonly Dictionary<string, List<Action<bool>>> _loading = new Dictionary<string, List<Action<bool>>>();
        BannerView _banner;
        bool _bannerWanted, _bannerLoaded;
        float _bannerPx;
        RectTransform _overlay;

        public AdMobProvider() => RequestConsentThenInit();

        public bool DrawsBanner => true;
        /// <summary>배너가 아직 안 불러졌으면 0 — GameRoot 가 GameRule BannerSimHeightDp 로 자리를 잡아 두어 화면이 덜 흔들린다.</summary>
        public float BannerHeightPx => _bannerWanted && _bannerLoaded ? _bannerPx : 0f;

        static bool TestMode => DB.RuleInt("AdMobTestMode", 1) != 0;

        /// <summary>SDK 콜백은 다른 스레드에서 올 수 있어 Unity 메인 스레드로 넘긴다.</summary>
        static void Main(Action a) => MobileAdsEventExecutor.ExecuteInUpdate(a);

        static string Unit(string placementKey, bool banner)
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
            _consentBusy = true;
            _lastConsentTry = Time.realtimeSinceStartup;
            var req = new ConsentRequestParameters { TagForUnderAgeOfConsent = DB.RuleInt("AdMobChildDirected", 0) != 0 };
            ConsentInformation.Update(req, err => Main(() =>
            {
                if (err != null) Debug.LogWarning("[AdMob] 광고 동의 정보 갱신 실패: " + err.Message);
                if (ConsentInformation.CanRequestAds()) InitSdk();   // 지난 실행에서 받은 동의
                ConsentForm.LoadAndShowConsentFormIfRequired(formErr => Main(() =>
                {
                    _consentBusy = false;
                    if (formErr != null) Debug.LogWarning("[AdMob] 광고 동의 창 실패: " + formErr.Message);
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
            _onReady.Add(a);
            RetryInit(true);
        }

        void InitSdk()
        {
            if (_initStarted) return;
            _initStarted = true;
            MobileAds.SetRequestConfiguration(new RequestConfiguration
            {
                // 대상 연령 13세 이상 일반 (2026-11-27 결정) — GameRule AdMobChildDirected = 1 이면 아동 대상 표시
                TagForChildDirectedTreatment = DB.RuleInt("AdMobChildDirected", 0) != 0 ? TagForChildDirectedTreatment.True : TagForChildDirectedTreatment.Unspecified,
                MaxAdContentRating = Rating(DB.RuleStr("AdMobMaxRating", "T")),
            });
            MobileAds.Initialize(status => Main(() =>
            {
                _ready = true;
                Debug.Log("[AdMob] 초기화 완료" + (TestMode ? " — 테스트 광고 단위 (GameRule AdMobTestMode)" : ""));
                if (_bannerWanted) EnsureBanner();
                // 보상형 광고 미리 불러 두기 (테스트 모드면 단위가 하나)
                var units = new HashSet<string>();
                foreach (var r in DB.AdPlacements.Values)
                    if (r.AdType == "Rewarded") { var u = Unit(r.Key, false); if (!string.IsNullOrEmpty(u) && units.Add(u)) Load(u, null); }
                // 준비되기를 기다리던 광고 요청 (첫 실행이 오프라인이었다가 다시 시도한 경우)
                var pending = _onReady.ToArray();
                _onReady.Clear();
                foreach (var a in pending) a();
            }));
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
            string unit = Unit(placementKey, false);
            if (string.IsNullOrEmpty(unit)) { done?.Invoke(AdResult.Unavailable); return; }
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
                Loading(false);
                done?.Invoke(AdResult.Unavailable);
            });
            WhenReady(() => Load(unit, ok =>
            {
                if (!waiting) return;
                waiting = false;
                Loading(false);
                if (ok && TakeLoaded(unit, out var ad)) Show(unit, ad, done);
                else done?.Invoke(AdResult.Unavailable);
            }));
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
            if (_loaded.ContainsKey(unit)) { cb?.Invoke(true); return; }
            if (_loading.TryGetValue(unit, out var waiters)) { if (cb != null) waiters.Add(cb); return; }
            waiters = new List<Action<bool>>();
            if (cb != null) waiters.Add(cb);
            _loading[unit] = waiters;
            RewardedAd.Load(unit, new AdRequest(), (RewardedAd ad, LoadAdError err) => Main(() =>
            {
                _loading.Remove(unit);
                bool ok = err == null && ad != null;
                if (ok)
                {
                    _loaded[unit] = ad;
                    _loadedAt[unit] = DateTime.UtcNow;
                }
                else Debug.LogWarning("[AdMob] 보상형 광고 불러오기 실패: " + err?.GetMessage());
                foreach (var w in waiters) w(ok);
            }));
        }

        void Show(string unit, RewardedAd ad, Action<AdResult> done)
        {
            bool earned = false, failed = false, finished = false;
            void Finish()
            {
                if (finished) return;
                finished = true;
                AudioListener.pause = false;
                ad.Destroy();
                done?.Invoke(earned ? AdResult.Rewarded : failed ? AdResult.Unavailable : AdResult.Closed);
                Load(unit, null);   // 다음 광고 미리
            }
            // 보상 콜백이 닫힘보다 늦게 오는 기기가 있어 한 프레임 더 기다린 뒤 끝낸다
            ad.OnAdFullScreenContentClosed += () => Main(() => Main(Finish));
            ad.OnAdFullScreenContentFailed += e => Main(() =>
            {
                Debug.LogWarning("[AdMob] 보상형 광고 표시 실패: " + e?.GetMessage());
                failed = true;
                Finish();
            });
            AudioListener.pause = true;   // 광고 소리와 겹치지 않게
            ad.Show(reward => Main(() => earned = true));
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
            if (visible)
            {
                EnsureBanner();
                if (_bannerLoaded) _banner.Show();
            }
            else _banner?.Hide();
            Ads.NotifyBannerResized();
        }

        void EnsureBanner()
        {
            if (_banner != null) return;
            var size = AdSize.GetCurrentOrientationAnchoredAdaptiveBannerAdSizeWithWidth(MobileAds.Utils.GetDeviceSafeWidth());
            _banner = new BannerView(Unit(Ads.BannerKey, true), size, AdPosition.Top);
            _banner.OnBannerAdLoaded += () => Main(() =>
            {
                if (_banner == null) return;
                _bannerLoaded = true;
                _bannerPx = _banner.GetHeightInPixels();
                if (_bannerWanted) _banner.Show(); else _banner.Hide();
                Ads.NotifyBannerResized();
            });
            _banner.OnBannerAdLoadFailed += e => Main(() =>
            {
                // 띠는 그대로 두고 (레이아웃이 흔들리지 않게) 30초 뒤 다시
                Debug.LogWarning("[AdMob] 배너 불러오기 실패: " + e?.GetMessage());
                UIK.After(30f, () => { if (_banner != null) _banner.LoadAd(new AdRequest()); });
            });
            _banner.LoadAd(new AdRequest());
        }

        // ------------------------------------------------------------------ 개인정보 옵션 (UMP)

        public bool PrivacyOptionsRequired => ConsentInformation.PrivacyOptionsRequirementStatus == PrivacyOptionsRequirementStatus.Required;

        public void ShowPrivacyOptions(Action done) => ConsentForm.ShowPrivacyOptionsForm(err => Main(() =>
        {
            if (err != null) Debug.LogWarning("[AdMob] 개인정보 옵션 창 실패: " + err.Message);
            done?.Invoke();
        }));
    }
}
#endif
