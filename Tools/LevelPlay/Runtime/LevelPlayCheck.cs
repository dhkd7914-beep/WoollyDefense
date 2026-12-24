#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_AD_CHECK && WOOLLY_INTERNAL_AAB
using System;
using UnityEngine;
using Unity.Services.LevelPlay;
using WoollyDefense.AdMob;
using WoollyDefense.Meta;
using WoollyDefense.View;
using Sdk = Unity.Services.LevelPlay.LevelPlay;

namespace WoollyDefense.Mediation
{
    // 독립 검사 APK에만 포함한다. 광고 인스턴스를 만들지 않고 공식 진단 도구만 연다.
    internal static class LevelPlayCheck
    {
        [Serializable] sealed class Config { public string appKey = ""; public bool enabled = false; }
        static bool starting, ready;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => Ads.OpenIntegrationCheck = Open;

        static bool Allowed() => Application.identifier == "com.wkh.woollydefense.adcheck"
            && Ads.TestUnits && Ads.Provider is AdMobProvider ads && ads.CanCheckIntegration;

        static void Open()
        {
            if (!Allowed()) { Notify("광고 동의 상태와 인터넷 연결을 확인해 주세요"); return; }
            if (starting) { Notify("광고 모듈을 확인하고 있습니다"); return; }
            if (ready) { Launch(); return; }
            try
            {
                var config = JsonUtility.FromJson<Config>(Resources.Load<TextAsset>("LevelPlayAndroid").text);
                if (config.enabled || string.IsNullOrWhiteSpace(config.appKey)) { Notify("검사용 설정을 확인해 주세요"); return; }
                starting = true;
                Sdk.SetMetaData("is_test_suite", "enable");
                Sdk.OnInitSuccess += OnReady;
                Sdk.OnInitFailed += OnFailed;
                Sdk.Init(config.appKey);
            }
            catch (Exception) { OnFailed(null); }
        }

        static void Detach()
        {
            starting = false;
            Sdk.OnInitSuccess -= OnReady;
            Sdk.OnInitFailed -= OnFailed;
        }

        static void OnReady(LevelPlayConfiguration configuration)
        {
            Detach();
            ready = true;
            Launch();
        }

        static void Launch()
        {
            if (!Allowed()) { Notify("광고 동의 상태를 확인해 주세요"); return; }
            try { Sdk.ValidateIntegration(); Sdk.LaunchTestSuite(); }
            catch (Exception) { Notify("검사 도구 실행 실패 · 앱을 다시 시작해 주세요"); }
        }

        static void OnFailed(LevelPlayInitError error)
        {
            Detach();
            Notify("검사 초기화 실패 · 인터넷 연결을 확인해 주세요");
        }

        static void Notify(string text) { if (GameRoot.I != null) GameRoot.I.Toast(text); }
    }
}
#endif
