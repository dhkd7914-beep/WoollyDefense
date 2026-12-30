#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_ADMOB
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.Scripting;
using WoollyDefense.Meta;

namespace WoollyDefense.AdMob
{
    internal sealed class AndroidOfferwall : IOfferwallClient
    {
        const string Bridge = "com.wkh.woollydefense.TapjoyBridge";
        [Serializable] sealed class Config
        {
            public bool enabled = false;
            public string sdkKey = "", placement = "", currency = "";
        }

        readonly Config _config;
        AndroidOfferwall(Config config) { _config = config; }

        internal static void SetAccess(bool allowed)
        {
            Offerwall.Configure(null);
            if (!allowed || !Ads.PublicLevelPlay) return;
            var asset = Resources.Load<TextAsset>("TapjoyAndroid");
            if (!asset) return;
            try
            {
                var config = JsonUtility.FromJson<Config>(asset.text);
                if (config?.enabled == true && !string.IsNullOrWhiteSpace(config.sdkKey) &&
                    !string.IsNullOrWhiteSpace(config.placement) && !string.IsNullOrWhiteSpace(config.currency))
                    Offerwall.Configure(new AndroidOfferwall(config));
            }
            catch (Exception) { Debug.LogWarning("[Tapjoy] 안드로이드 설정을 읽지 못했습니다."); }
        }

        [Preserve]
        sealed class Reply : AndroidJavaProxy
        {
            readonly SynchronizationContext _main = SynchronizationContext.Current;
            readonly Action<string, string, int> _callback;
            public Reply(Action<string, string, int> callback) : base(Bridge + "$Reply") { _callback = callback; }

            [Preserve]
            public void done(string state, string receipt, int gems) =>
                _main.Post(_ => _callback(state, receipt, gems), null);
        }

        public void Request(bool open, string user, string lastReceipt, Action<string, string, int> reply)
        {
            using var bridge = new AndroidJavaClass(Bridge);
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            bridge.CallStatic("request", activity, _config.sdkKey, _config.placement, _config.currency,
                open, user, lastReceipt, new Reply(reply));
        }

        public void Present()
        {
            using var bridge = new AndroidJavaClass(Bridge);
            bridge.CallStatic("present");
        }
    }
}
#endif
