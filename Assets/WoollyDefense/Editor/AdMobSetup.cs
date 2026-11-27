#if WOOLLY_ADMOB
using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using WoollyDefense.Data;

namespace WoollyDefense.EditorTools
{
    /// <summary>
    /// AdMob 앱 ID (Common.xlsx GameRule AdMobAppIdAndroid · AdMobAppIdIos) 를 플러그인 설정
    /// Assets/GoogleMobileAds/Resources/GoogleMobileAdsSettings.asset 에 넣는다 — 에디터를 열 때 · Android/iOS 빌드 직전 · 메뉴.
    /// 앱 ID가 비어 있으면 플러그인이 빌드를 막으므로, 기획 표가 한 곳의 원본이 되게 한다.
    /// </summary>
    [InitializeOnLoad]
    public class AdMobSetup : IPreprocessBuildWithReport
    {
        const string SettingsPath = "Assets/GoogleMobileAds/Resources/GoogleMobileAdsSettings.asset";

        static AdMobSetup() => EditorApplication.delayCall += () => Apply(false);

        // 플러그인의 빌드 전처리(-1)보다 먼저
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            var t = report.summary.platform;
            if (t == BuildTarget.Android || t == BuildTarget.iOS) Apply(true);
        }

        [MenuItem("WoollyDefense/광고/AdMob 앱 ID 적용 (GameRule)")]
        static void Menu() => Apply(true);

        public static bool Apply(bool log)
        {
            DB.Load();
            string android = DB.RuleStr("AdMobAppIdAndroid"), ios = DB.RuleStr("AdMobAppIdIos");
            if (string.IsNullOrEmpty(android) && string.IsNullOrEmpty(ios)) return false;
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(SettingsPath);
            if (asset == null)
            {
                // 플러그인 설정 클래스가 internal 이라 플러그인이 만드는 방식(LoadInstance) 그대로 리플렉션으로 부른다
                var type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("GoogleMobileAds.Editor.GoogleMobileAdsSettings")).FirstOrDefault(x => x != null);
                var load = type?.GetMethod("LoadInstance", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                asset = load?.Invoke(null, null) as ScriptableObject;
                if (asset == null)
                {
                    Debug.LogWarning("[AdMob] GoogleMobileAdsSettings 를 만들지 못했습니다 — Assets › Google Mobile Ads › Settings 에서 앱 ID를 직접 넣어 주세요");
                    return false;
                }
            }
            var so = new SerializedObject(asset);
            bool changed = Set(so, "adMobAndroidAppId", android) | Set(so, "adMobIOSAppId", ios);
            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssets();
            }
            if (log || changed) Debug.Log($"[AdMob] 앱 ID — Android {android} · iOS {ios}{(changed ? " (설정에 적용)" : "")}" +
                                          (DB.RuleInt("AdMobTestMode", 1) != 0 ? " · 테스트 광고 단위 사용 중 (GameRule AdMobTestMode)" : ""));
            return true;
        }

        static bool Set(SerializedObject so, string prop, string value)
        {
            var p = so.FindProperty(prop);
            if (p == null || string.IsNullOrEmpty(value) || p.stringValue == value) return false;
            p.stringValue = value;
            return true;
        }
    }
}
#endif
