using System;
using UnityEngine;
using UnityEngine.Scripting;
using Unity.Services.LevelPlay;
using WoollyDefense.AdMob;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.UI;
using MediationSdk = Unity.Services.LevelPlay.LevelPlay;

[assembly: AlwaysLinkAssembly]

namespace WoollyDefense.Mediation
{
    // 연동은 빌드에 포함한다. 계정 승인과 개인정보 설정 검증 전에는 enabled를 끄고 식별자를 비워 둔다.
    [Preserve]
    public sealed class LevelPlayProvider : AdMobProvider.IMediation
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            var config = Resources.Load<TextAsset>("LevelPlayAndroid");
            var ids = config == null ? null : JsonUtility.FromJson<Units>(config.text);
            // 비활성 상태에서는 무료 기간 종료 후에도 기존 AdMob만 사용한다.
            if (ids == null || !ids.enabled) return;
            AdMobProvider.MediationFactory = () =>
            {
                if (Ads.FreeRewards || Ads.TestUnits || !ids.CanStart)
                {
                    Debug.LogWarning("[LevelPlay] 활성화 조건 미충족. 광고 요청을 보류합니다.");
                    return null;
                }
                return new LevelPlayProvider(ids);
            };
        }
#endif
        [Serializable]
        sealed class Units
        {
            public bool enabled = false;
            public string appKey = "", rewarded = "", banner = "";
            public bool CanStart => enabled && !string.IsNullOrWhiteSpace(appKey)
                && !string.IsNullOrWhiteSpace(rewarded) && !string.IsNullOrWhiteSpace(banner)
                && rewarded != banner;
        }

        readonly Units _ids;
        static bool _initialized;
        bool _starting, _disposed, _showing, _earned, _closed;
        bool _bannerWanted, _bannerLoaded;
        LevelPlayBannerAd _banner;
        LevelPlayRewardedAd _rewarded;
        Action<AdResult> _pending;
        string _placement;
        int _attempt;

        LevelPlayProvider(Units ids)
        {
            _ids = ids;
            StartSdk();
        }

        public bool DrawsBanner => true;
        public float BannerHeightPx => _bannerWanted && _bannerLoaded
            ? 50f * (Screen.dpi > 1f ? Screen.dpi / 160f : Screen.width / 360f) : 0f;

        void StartSdk()
        {
            if (_starting || _initialized || _disposed || Ads.FreeRewards) return;
            _starting = true;
            MediationSdk.OnInitSuccess += OnInitialized;
            MediationSdk.OnInitFailed += OnInitFailed;
            try { MediationSdk.Init(_ids.appKey); }
            catch (Exception e) { Detach(); Debug.LogWarning("[LevelPlay] 초기화 실패 " + e.GetType().Name); }
        }

        void Detach()
        {
            _starting = false;
            MediationSdk.OnInitSuccess -= OnInitialized;
            MediationSdk.OnInitFailed -= OnInitFailed;
        }

        void OnInitialized(LevelPlayConfiguration config)
        {
            Detach();
            _initialized = true;
            SetBanner(_bannerWanted);
            if (_pending != null) LoadRewarded();
        }

        void OnInitFailed(LevelPlayInitError error)
        {
            Detach();
            Finish(AdResult.Unavailable);
        }

        // 게임의 광고 위치 키를 LevelPlay 대시보드의 placement 이름으로 사용한다.
        // 보상 수량, 횟수, 쿨타임, 미션은 기존 Ads.ShowRewarded 한 곳에서만 관리한다.
        public void ShowRewarded(string key, Action<AdResult> done)
        {
            if (_disposed || Ads.FreeRewards || _pending != null || Ads.Row(key)?.AdType != "Rewarded")
            {
                done?.Invoke(AdResult.Unavailable);
                return;
            }
            _placement = key;
            _pending = done;
            int request = ++_attempt;
            UIK.After(Mathf.Max(1f, DB.RuleFloat("AdLoadTimeoutSec", 8f)), () =>
            {
                if (request == _attempt && !_showing) Finish(AdResult.Unavailable);
            });
            if (_initialized) LoadRewarded();
            else StartSdk();
        }

        void LoadRewarded()
        {
            if (_disposed || Ads.FreeRewards || _rewarded != null || _pending == null) return;
            try
            {
                if (LevelPlayRewardedAd.IsPlacementCapped(_placement)) { Finish(AdResult.Unavailable); return; }
                var ad = _rewarded = new LevelPlayRewardedAd(_ids.rewarded);
                ad.OnAdLoaded += _ =>
                {
                    if (ad != _rewarded || _showing) return;
                    try
                    {
                        if (!ad.IsAdReady() || Ads.FreeRewards) { Finish(AdResult.Unavailable); return; }
                        _showing = true;
                        ad.ShowAd(_placement);
                    }
                    catch (Exception) { Finish(AdResult.Unavailable); }
                };
                ad.OnAdLoadFailed += _ => { if (ad == _rewarded) Finish(AdResult.Unavailable); };
                ad.OnAdDisplayFailed += (_, __) => { if (ad == _rewarded) Finish(AdResult.Unavailable); };
                ad.OnAdRewarded += (_, __) =>
                {
                    if (ad != _rewarded || !_showing) return;
                    _earned = true;
                    if (_closed) Finish(AdResult.Rewarded);
                };
                ad.OnAdClosed += _ =>
                {
                    if (ad != _rewarded || _closed) return;
                    _closed = true;
                    if (_earned) Finish(AdResult.Rewarded);
                    else UIK.After(1f, () => { if (ad == _rewarded) Finish(AdResult.Closed); });
                };
                ad.LoadAd();
            }
            catch (Exception) { Finish(AdResult.Unavailable); }
        }

        void Finish(AdResult result)
        {
            var done = _pending;
            _pending = null;
            ++_attempt;
            _showing = _earned = _closed = false;
            var ad = _rewarded;
            _rewarded = null;
            try { ad?.DestroyAd(); }
            finally { done?.Invoke(result); }
        }

        public void SetBanner(bool visible)
        {
            _bannerWanted = visible && !_disposed && !Ads.FreeRewards;
            if (!_bannerWanted) { _banner?.HideAd(); return; }
            if (!_initialized) { StartSdk(); return; }
            if (_banner != null) { if (_bannerLoaded) _banner.ShowAd(); return; }
            try
            {
                var cfg = new LevelPlayBannerAd.Config.Builder().SetSize(LevelPlayAdSize.BANNER)
                    .SetPosition(LevelPlayBannerPosition.TopCenter).SetDisplayOnLoad(false).Build();
                var ad = _banner = new LevelPlayBannerAd(_ids.banner, cfg);
                ad.OnAdLoaded += _ =>
                {
                    if (ad != _banner) return;
                    _bannerLoaded = true;
                    if (_bannerWanted && !Ads.FreeRewards) ad.ShowAd();
                    Ads.NotifyBannerResized();
                };
                ad.OnAdLoadFailed += _ => { if (ad == _banner) DropBanner(); };
                ad.OnAdDisplayFailed += (_, __) => { if (ad == _banner) DropBanner(); };
                ad.LoadAd();
            }
            catch (Exception) { DropBanner(); }
        }

        void DropBanner()
        {
            var banner = _banner;
            _banner = null;
            _bannerLoaded = false;
            banner?.DestroyAd();
            Ads.NotifyBannerResized();
        }

        public void Dispose()
        {
            _disposed = true;
            Detach();
            DropBanner();
            Finish(AdResult.Unavailable);
        }
    }
}
