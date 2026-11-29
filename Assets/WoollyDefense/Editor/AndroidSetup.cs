using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    /// <summary>
    /// 모바일(Android) 프로젝트 설정.
    ///  · 이 PC 에서 처음 스크립트를 읽을 때 한 번: Android 플레이어 설정 적용 + 빌드 대상 Android 로 전환 (Library 마커로 다시 하지 않음)
    ///  · 메뉴 WoollyDefense › Android › 설정 적용 · Android 로 전환 / APK 빌드 / AAB 빌드
    /// 세로 고정 · IL2CPP · ARM64 · 패키지 이름 · 노치(안전 영역) 밖에 그리지 않음.
    /// </summary>
    [InitializeOnLoad]
    public static class AndroidSetup
    {
        public const string PackageName = "com.kindhero.woollydefense";
        const string Marker = "Library/WoollyAndroidSetup.done";

        static AndroidSetup()
        {
            if (Application.isBatchMode || File.Exists(Marker)) return;
            EditorApplication.delayCall += AutoSwitchOnce;
        }

        static void AutoSwitchOnce()
        {
            if (File.Exists(Marker)) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += AutoSwitchOnce;
                return;
            }
            Debug.Log("[Android] 모바일 프로젝트 — Android 설정을 적용하고 빌드 대상을 Android 로 전환합니다 (이 PC 에서 한 번만).");
            ApplyAndSwitch();
        }

        [MenuItem("WoollyDefense/Android/설정 적용 · Android 로 전환")]
        public static void ApplyAndSwitch()
        {
            ApplySettings();
            File.WriteAllText(Marker, DateTime.Now.ToString("s"));
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                {
                    Debug.LogError("[Android] 이 Unity 에 Android Build Support 모듈이 없습니다. Unity Hub › 설치 › 6000.6.10f1 › 모듈 추가 에서 설치하세요.");
                    return;
                }
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            }
            var missing = MissingToolchain();
            if (missing.Length > 0)
                Debug.LogWarning("[Android] APK 빌드에 필요한 도구가 Unity 기본 경로에 없습니다: " + string.Join(", ", missing) +
                                 "\nUnity Hub › 설치 › 6000.6.10f1 › 모듈 추가 › Android Build Support 아래 OpenJDK · Android SDK & NDK Tools 를 설치하세요." +
                                 " (Preferences › External Tools 에 직접 경로를 지정했다면 무시해도 됩니다.)");
        }

        /// <summary>Android 플레이어 설정 — 이미 바꿔 둔 패키지 이름은 덮어쓰지 않는다.</summary>
        public static void ApplySettings()
        {
            var android = NamedBuildTarget.Android;
            if (PlayerSettings.companyName == "DefaultCompany") PlayerSettings.companyName = "KindHero";
            if (PlayerSettings.productName == "WollyDefence" || string.IsNullOrEmpty(PlayerSettings.productName)) PlayerSettings.productName = "Woolly Defense";
            // 아직 아무도 정하지 않은 패키지 이름(비어 있거나 Unity 가 회사 · 제품 이름으로 만든 기본값)만 바꾼다
            var id = PlayerSettings.GetApplicationIdentifier(android);
            string Clean(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray());
            var auto = $"com.{Clean(PlayerSettings.companyName)}.{Clean(PlayerSettings.productName)}";
            if (string.IsNullOrEmpty(id) || id.StartsWith("com.DefaultCompany") || id.StartsWith("com.Unity") ||
                string.Equals(id, auto, StringComparison.OrdinalIgnoreCase))
                PlayerSettings.SetApplicationIdentifier(android, PackageName);

            // 세로 고정 (UI 기획서 360 × 640)
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;

            // 스토어용 64비트
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // UI 가 노치(카메라 구멍) 영역을 따로 피하지 않으므로 안전 영역 안에만 그린다
            PlayerSettings.Android.renderOutsideSafeArea = false;
            PlayerSettings.Android.startInFullscreen = true;
            AssetDatabase.SaveAssets();
            Debug.Log($"[Android] 설정 적용: {PlayerSettings.GetApplicationIdentifier(android)} · 세로 고정 · IL2CPP · ARM64 · 최소 API {(int)PlayerSettings.Android.minSdkVersion}");
        }

        /// <summary>Unity 기본 경로(PlaybackEngines/AndroidPlayer) 에 없는 빌드 도구 이름.</summary>
        public static string[] MissingToolchain()
        {
            var root = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer");
            bool Has(string d) => Directory.Exists(Path.Combine(root, d)) && Directory.EnumerateFileSystemEntries(Path.Combine(root, d)).Any();
            return new[] { "OpenJDK", "SDK", "NDK" }.Where(d => !Has(d)).ToArray();
        }

        [MenuItem("WoollyDefense/Android/APK 빌드")]
        public static void BuildApkMenu() => BuildApk();

        [MenuItem("WoollyDefense/Android/AAB 빌드 (Google Play 업로드용)")]
        public static void BuildAabMenu() => BuildAab();

        /// <summary>Builds/Android/WoollyDefense.apk (디버그 키 서명). 배치: -buildTarget Android -executeMethod WoollyDefense.EditorTools.AndroidSetup.BuildApk</summary>
        public static void BuildApk() => Build(false);

        /// <summary>Builds/Android/WoollyDefense.aab (Google Play 업로드용 묶음).
        /// Player Settings › Publishing Settings 에 업로드 키스토어를 지정하지 않았으면 디버그 키로 서명되어 Play Console 에는 올릴 수 없다.
        /// 배치: -buildTarget Android -executeMethod WoollyDefense.EditorTools.AndroidSetup.BuildAab</summary>
        public static void BuildAab() => Build(true);

        static void Build(bool appBundle)
        {
            ApplySettings();
            if (!File.Exists(WoollyEditorTools.ScenePath)) WoollyEditorTools.CreateMainScene();
            if (appBundle && !PlayerSettings.Android.useCustomKeystore)
                Debug.LogWarning("[Android] 업로드 키스토어가 지정되지 않아 디버그 키로 서명합니다 — 이 AAB 는 테스트용이며 Play Console 에는 올릴 수 없습니다.");
            var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Android"));
            Directory.CreateDirectory(outDir);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { WoollyEditorTools.ScenePath },
                locationPathName = Path.Combine(outDir, appBundle ? "WoollyDefense.aab" : "WoollyDefense.apk"),
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            };
            UnityEditor.Build.Reporting.BuildReport report;
            EditorUserBuildSettings.buildAppBundle = appBundle;
            try { report = BuildPipeline.BuildPlayer(opts); }
            finally { EditorUserBuildSettings.buildAppBundle = false; }   // 빌드 설정 창의 기본값(APK)은 그대로 둔다
            Debug.Log("[Android] Build result: " + report.summary.result + " → " + opts.locationPathName +
                      $" (versionName {PlayerSettings.bundleVersion} · versionCode {PlayerSettings.Android.bundleVersionCode})");
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }

        /// <summary>배치 확인용: 설정만 적용하고 종료.</summary>
        public static void BatchApplySettings()
        {
            ApplySettings();
            Debug.Log("[Android] active target = " + EditorUserBuildSettings.activeBuildTarget + " · missing = " + string.Join(",", MissingToolchain()));
            EditorApplication.Exit(0);
        }
    }
}
