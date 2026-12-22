using System;
using UnityEngine;

namespace WoollyDefense.Run
{
    public partial class RunController
    {
        ProgressAnalytics Journey => _manualBattleStart && Meta.Outgame.SaveEnabled ? ProgressAnalytics.Live : null;
    }

    /// <summary>수집 허용 이후 로컬 설치에서 관찰한 최초 행동. 허용 전 행동을 보관하거나 소급 전송하지 않는다.</summary>
    public sealed class ProgressAnalytics
    {
        const string Prefix = "wd.progress.v1.";
        readonly Func<string, string> _read;
        readonly Action<string, string> _write;
        readonly Action<string, int> _log;
        bool _enabled;

        public ProgressAnalytics(Func<string, string> read, Action<string, string> write, Action<string, int> log)
        {
            _read = read;
            _write = write;
            _log = log;
        }

        internal static ProgressAnalytics Live { get; } = new ProgressAnalytics(
            key => PlayerPrefs.GetString(key, ""),
            (key, value) => { PlayerPrefs.SetString(key, value); PlayerPrefs.Save(); },
            LogFirebase);

        public static void SetCollection(bool enabled)
        {
#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_STORE && !WOOLLY_INTERNAL_AAB
            Live.Allow(enabled);
#endif
        }

        public void Allow(bool enabled) => _enabled = enabled;
        public void Battle(int day) => Record("wd_first_battle", day);
        public void Merge(int day) => Record("wd_first_merge", day);

        public void Day(int day)
        {
            if (day == 3) Record("wd_day3_reached", day);
        }

        public void Wave(int day, bool boss, bool cleared)
        {
            if (day == 10 && boss && cleared) Record("wd_day10_boss_win", day);
        }

        public void Finish(int day, string runId, bool victory, bool gaveUp)
        {
            // 부활 대기 중에는 Finish가 호출되지 않는다. 포기와 승리는 패배에 포함하지 않는다.
            if (!victory && !gaveUp && !string.IsNullOrEmpty(runId)) Record("wd_defeat", day, runId);
        }

        void Record(string name, int day, string marker = "1")
        {
            if (!_enabled || day < 1) return;
            try
            {
                string key = Prefix + name;
                if (_read(key) == marker) return;
                _log(name, day);
                // RunId는 마지막 패배 중복 방지용으로 기기에만 남긴다.
                _write(key, marker);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Firebase] 행동 기록 실패 · " + e.GetType().Name);
            }
        }

        static void LogFirebase(string name, int day)
        {
#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_STORE && !WOOLLY_INTERNAL_AAB
            using (var sdk = new AndroidJavaClass("com.google.firebase.analytics.FirebaseAnalytics"))
            using (var analytics = sdk.CallStatic<AndroidJavaObject>("getInstance", UnityEngine.Android.AndroidApplication.currentContext))
            using (var data = new AndroidJavaObject("android.os.Bundle"))
            {
                data.Call("putString", "run_day", day.ToString(System.Globalization.CultureInfo.InvariantCulture));
                analytics.Call("logEvent", name, data);
            }
#endif
        }
    }
}
