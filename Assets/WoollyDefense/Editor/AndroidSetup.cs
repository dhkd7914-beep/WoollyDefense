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
        public const string PackageName = "com.wkh.woollydefense";
        public const string CompanyName = "WKH";
        // 2026-12-01 패키지 이름 · 회사 이름에서 kindhero 를 뺐다. 예전 Play Console 앱(com.kindhero.woollydefense)은 더 쓰지 않는다.
        const string OldPackageName = "com.kindhero.woollydefense";
        const string OldCompanyName = "KindHero";
        const string Marker = "Library/WoollyAndroidSetup.done";

        static AndroidSetup()
        {
            EditorApplication.delayCall += () => MigrateIdentity(true);
            if (Application.isBatchMode || File.Exists(Marker)) return;
            EditorApplication.delayCall += AutoSwitchOnce;
        }

        /// <summary>예전 패키지 · 회사 이름(KindHero)이 남아 있으면 새 이름으로 바꾼다.
        /// 켜 둔 에디터가 예전 값을 다시 저장해도 다음 스크립트 로드 · 빌드 때 바로잡힌다.</summary>
        static void MigrateIdentity(bool save)
        {
            bool changed = false;
            if (string.Equals(PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android), OldPackageName, StringComparison.OrdinalIgnoreCase))
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageName);
                changed = true;
            }
            if (PlayerSettings.companyName == OldCompanyName)
            {
                PlayerSettings.companyName = CompanyName;
                CopyEditorSaves();
                changed = true;
            }
            if (!changed) return;
            if (save) AssetDatabase.SaveAssets();
            Debug.Log($"[Android] 패키지 · 회사 이름 변경: {PackageName} · {CompanyName}");
        }

        /// <summary>PC · 에디터 저장 폴더는 회사 이름을 따른다 (AppData/LocalLow/회사/제품).
        /// 회사 이름을 바꿔도 진행 상황이 이어지도록 예전 폴더의 저장 파일을 새 폴더로 복사한다 (예전 파일은 그대로 둠).</summary>
        static void CopyEditorSaves()
        {
            if (Application.platform != RuntimePlatform.WindowsEditor) return;
            try
            {
                var lowRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
                var from = Path.Combine(lowRoot, OldCompanyName, PlayerSettings.productName);
                var to = Path.Combine(lowRoot, CompanyName, PlayerSettings.productName);
                foreach (var name in new[] { "woolly_profile.json", "woolly_run.json" })
                {
                    var src = Path.Combine(from, name);
                    var dst = Path.Combine(to, name);
                    if (!File.Exists(src) || File.Exists(dst)) continue;
                    Directory.CreateDirectory(to);
                    File.Copy(src, dst);
                    Debug.Log($"[Android] 저장 파일 복사: {src} → {dst}");
                }
            }
            catch (Exception e) { Debug.LogWarning("[Android] 예전 저장 파일을 새 폴더로 복사하지 못했습니다: " + e.Message); }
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
            MigrateIdentity(false);
            if (PlayerSettings.companyName == "DefaultCompany") PlayerSettings.companyName = CompanyName;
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
            // 시작할 때 Unity 로고 화면을 띄우지 않는다 (Unity 6 은 Personal 라이선스도 끌 수 있음)
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;
            ApplyIcons();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Android] 설정 적용: {PlayerSettings.GetApplicationIdentifier(android)} · 세로 고정 · IL2CPP · ARM64 · 최소 API {(int)PlayerSettings.Android.minSdkVersion}");
        }

        const string IconDir = "Assets/WoollyDefense/Art/AppIcon/";

        /// <summary>보우램 앱 아이콘으로 아직 비어 있는 칸을 채운다.
        /// 기본 아이콘 1장 + Android 적응형 아이콘(배경 · 전경 432px). Android 8.0(API 26) 이상은 모두 적응형 아이콘을 쓴다.</summary>
        static void ApplyIcons()
        {
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconDir + "AppIcon.png");
            if (icon == null) { Debug.LogWarning("[Android] 앱 아이콘을 읽지 못했습니다: " + IconDir + "AppIcon.png — Unity 기본 아이콘으로 빌드됩니다."); return; }
            var current = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Any);
            if (current == null || current.Length == 0 || current.All(t => t == null))
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
#if UNITY_ANDROID
            var bg = AssetDatabase.LoadAssetAtPath<Texture2D>(IconDir + "AppIcon_Background.png");
            var fg = AssetDatabase.LoadAssetAtPath<Texture2D>(IconDir + "AppIcon_Foreground.png");
            if (bg == null || fg == null) { Debug.LogWarning("[Android] 적응형 아이콘 배경 · 전경을 읽지 못했습니다: " + IconDir); return; }
            var kind = UnityEditor.Android.AndroidPlatformIconKind.Adaptive;
            var adaptive = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
            if (adaptive.Length > 0 && adaptive.All(i => i.GetTexture(0) == null && i.GetTexture(1) == null))
            {
                foreach (var i in adaptive) i.SetTextures(bg, fg);   // 층 0 = 배경, 1 = 전경
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, adaptive);
                Debug.Log("[Android] 앱 아이콘 적용: " + IconDir + " (기본 + 적응형)");
            }
            // 예전 · 둥근 아이콘 칸은 Unity 6 에서 쓰이지 않는다 (최소 API 26 = 모든 기기가 적응형 아이콘을 씀)
#endif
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

        [MenuItem("WoollyDefense/Android/AAB 빌드 (내부 테스트)")]
        public static void BuildAabMenu() => BuildAab();

        /// <summary>Builds/Android/WoollyDefense.apk (디버그 키 서명). 배치: -buildTarget Android -executeMethod WoollyDefense.EditorTools.AndroidSetup.BuildApk</summary>
        public static void BuildApk() => Build(false);

        /// <summary>Builds/Android/WoollyDefense.aab — Google Play 업로드용 스토어 빌드.
        ///  · 개발용 치트를 뺀다 (WOOLLY_STORE 정의)
        ///  · 네이티브 디버그 기호(심볼 테이블)를 AAB 안에 넣는다 (Play Console 충돌 보고서 해석용)
        ///  · versionCode 는 1, 2, 3 … 순서로 올린다 — 다음 번호는 _Release/next_version_code.txt (없으면 1),
        ///    빌드가 성공하면 +1 해 둔다. 환경 변수 WOOLLY_VERSION_CODE 로 직접 줄 수도 있다.
        ///    (2026-11-30 첫 Play 업로드 때 빌드 시각 번호 263341608 대신 1부터 쓰기로 함)
        ///  · 업로드 키(KeystorePath)가 있으면 그 키로 서명한다. 비밀번호는 환경 변수 WOOLLY_KEYSTORE_PASS,
        ///    에디터에서는 Player Settings › Publishing Settings 에 입력해 둔 값. 키가 없으면 디버그 키로 서명(Play 업로드 불가) —
        ///    WOOLLY_REQUIRE_UPLOAD_KEY=1 이면 그때는 빌드하지 않는다.
        /// 배치: -buildTarget Android -executeMethod WoollyDefense.EditorTools.AndroidSetup.BuildAab
        /// (Tools/스토어용_AAB_빌드.ps1 이 비밀번호를 묻고 이 명령을 부른다)</summary>
        public static void BuildAab() => Build(true);

        [Serializable]
        sealed class PublicAdConfig
        {
            public bool enabled = false;
            public string appKey = "", rewarded = "", banner = "";
        }

        static void ValidatePublicLevelPlay(string dataDir)
        {
            var config = JsonUtility.FromJson<PublicAdConfig>(File.ReadAllText(
                Path.Combine(dataDir, "..", "LevelPlayAndroid.json")));
            if (config == null || !config.enabled || config.appKey != "2aead34dd" ||
                config.rewarded != "m39gbxfxxx745stn" || config.banner != "zjp09x454b56loip")
                throw new InvalidDataException("양털 수비대의 LevelPlay 공개용 설정을 확인하세요. 스토어 빌드에 -PublicRelease가 필요합니다.");
            foreach (var name in new[] { "ISUnityAdsAdapterDependencies.xml", "ISFacebookAdapterDependencies.xml",
                "ISMintegralAdapterDependencies.xml", "ISVungleAdapterDependencies.xml" })
                if (!File.Exists(Path.Combine(Application.dataPath, "LevelPlay", "Editor", name)))
                    throw new InvalidDataException("LevelPlay 광고 어댑터 누락 · " + name);
            if (Type.GetType("WoollyDefense.Mediation.LevelPlayProvider, WoollyDefense.LevelPlay") == null)
                throw new InvalidDataException("LevelPlay 연동 패키지를 찾지 못했습니다.");
        }

        [MenuItem("WoollyDefense/Android/AAB 빌드 (공개 출시)")]
        public static void BuildPublicAab()
        {
            try
            {
                string dir = Path.Combine(Application.dataPath, "WoollyDefense", "Resources", "Data");
                ValidatePublicLevelPlay(dir);
                var rules = JsonUtility.FromJson<WoollyDefense.Data.GameRuleTable>(File.ReadAllText(Path.Combine(dir, "GameRule.json"))).rows;
                var units = JsonUtility.FromJson<WoollyDefense.Data.AdPlacementTable>(File.ReadAllText(Path.Combine(dir, "AdPlacement.json"))).rows;
                var mode = rules.FirstOrDefault(r => r.Key == "AdMobTestMode");
                string appId = rules.FirstOrDefault(r => r.Key == "AdMobAppIdAndroid")?.StrValue ?? "";
                string publisher = appId.Split('~')[0] + "/";
                bool valid = mode != null && mode.IntValue == 0 && System.Text.RegularExpressions.Regex.IsMatch(appId, @"^ca-app-pub-\d{16}~\d{10}$")
                    && !appId.StartsWith("ca-app-pub-3940256099942544~") && units != null && units.Length > 0
                    && units.All(row => System.Text.RegularExpressions.Regex.IsMatch(row.AdUnitAndroid ?? "", @"^ca-app-pub-\d{16}/\d{10}$")
                        && row.AdUnitAndroid.StartsWith(publisher, StringComparison.Ordinal));
                if (!valid) throw new InvalidDataException("AdMobTestMode 0과 운영 게시자의 Android 앱·광고 단위 ID가 필요합니다.");
            }
            catch (Exception e)
            {
                Debug.LogError("[Android] 공개 빌드 사전 점검 실패 · " + e.Message);
                Finish(false);
                return;
            }
            Build(true, true);
        }

        /// <summary>업로드 키 — 저장소 밖(프로젝트 상위 폴더의 _Release). 환경 변수 WOOLLY_KEYSTORE 로 바꿀 수 있다.</summary>
        public static string KeystorePath
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("WOOLLY_KEYSTORE");
                return !string.IsNullOrEmpty(env) ? env
                    : Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "_Release", "woollydefense-upload.jks"));
            }
        }
        public const string KeyAlias = "upload";

        /// <summary>다음 스토어 빌드의 versionCode — 업로드 키와 같은 _Release 폴더 (저장소 밖, 확인용 복사본에서 빌드해도 같은 파일).</summary>
        public static string VersionCodeFile =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "_Release", "next_version_code.txt"));

        static int NextVersionCode()
        {
            try { return File.Exists(VersionCodeFile) && int.TryParse(File.ReadAllText(VersionCodeFile).Trim(), out var n) && n > 0 ? n : 1; }
            catch (Exception) { return 1; }
        }

        /// <summary>
        /// 지금 빌드 대상이 Android 인지. 아래 #if UNITY_ANDROID 부분(네이티브 디버그 기호 · 적응형 아이콘)은 에디터의 빌드 대상이
        /// Android 일 때만 컴파일되므로, PC 대상으로 열어 둔 에디터에서 빌드하면 조용히 빠진다 — 그래서 빌드하지 않고 멈춘다.
        /// 에디터에서는 바로 전환할지 묻는다 (전환 = 스크립트 다시 컴파일, 끝나면 빌드 메뉴를 다시 눌러야 함).
        /// </summary>
        static bool EnsureAndroidTarget(string what)
        {
            var active = EditorUserBuildSettings.activeBuildTarget;
            if (active == BuildTarget.Android) return true;
            Debug.LogError($"[Android] {what} 빌드 중단 — 지금 빌드 대상이 {active} 입니다. 이대로 빌드하면 Android 전용 설정(네이티브 디버그 기호 · 적응형 아이콘)이 빠집니다.\n" +
                           "메뉴 WoollyDefense › Android › 설정 적용 · Android 로 전환 을 먼저 실행하고 (배치 빌드는 -buildTarget Android 를 붙여서), 전환이 끝난 뒤 다시 빌드하세요.");
            if (!Application.isBatchMode &&
                EditorUtility.DisplayDialog("빌드 대상이 Android 가 아님",
                    $"지금 빌드 대상은 {active} 입니다. 이 상태로는 Android 전용 설정이 빠져서 빌드하지 않았습니다.\n\n" +
                    $"지금 Android 로 전환할까요? 전환(스크립트 다시 컴파일)이 끝나면 {what} 빌드 메뉴를 다시 눌러 주세요.",
                    "Android 로 전환", "취소"))
                ApplyAndSwitch();
            return false;
        }

        const string TestAdsWarning = "[Android] 내부 테스트 AAB는 테스트 광고 단위를 사용합니다. 공개 출시용은 공개 출시 빌드 메뉴를 사용하세요.";

        static void Build(bool appBundle, bool production = false)
        {
            if (!EnsureAndroidTarget(appBundle ? "AAB" : "APK")) { Finish(false); return; }
            ApplySettings();
            if (!File.Exists(WoollyEditorTools.ScenePath)) WoollyEditorTools.CreateMainScene();

            // 빌드 동안만 바꾸고 끝나면 되돌리는 설정 (ProjectSettings 에 비밀번호 · 키 경로 · 빌드 번호가 남지 않게)
            var a = PlayerSettings.Android.useCustomKeystore;
            var ks = PlayerSettings.Android.keystoreName;
            var kp = PlayerSettings.Android.keystorePass;
            var al = PlayerSettings.Android.keyaliasName;
            var ap = PlayerSettings.Android.keyaliasPass;
            var vc = PlayerSettings.Android.bundleVersionCode;
#if UNITY_ANDROID
            var symLevel = UnityEditor.Android.UserBuildSettings.DebugSymbols.level;
            var symFormat = UnityEditor.Android.UserBuildSettings.DebugSymbols.format;
#endif
            bool signed = false, testAds = false;
            if (appBundle)
            {
                if (!PrepareUploadKey(out signed) || (production && !signed)) { Finish(false); return; }
                // 업로드 키로 서명한 스토어 AAB 인데 테스트 광고 모드 — 빌드는 막지 않는다 (지금은 내부 테스트에 일부러 테스트 광고로 올림)
                testAds = !production;
                if (testAds) Debug.LogWarning(TestAdsWarning);
                var vcEnv = Environment.GetEnvironmentVariable("WOOLLY_VERSION_CODE");
                PlayerSettings.Android.bundleVersionCode = int.TryParse(vcEnv, out var v) && v > 0 ? v : NextVersionCode();
#if UNITY_ANDROID
                UnityEditor.Android.UserBuildSettings.DebugSymbols.level = Unity.Android.Types.DebugSymbolLevel.SymbolTable;
                UnityEditor.Android.UserBuildSettings.DebugSymbols.format = Unity.Android.Types.DebugSymbolFormat.IncludeInBundle;
#endif
            }

            var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Android"));
            Directory.CreateDirectory(outDir);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { WoollyEditorTools.ScenePath },
                locationPathName = Path.Combine(outDir, production ? "WoollyDefense-Public.aab" : appBundle ? "WoollyDefense.aab" : "WoollyDefense.apk"),
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
                extraScriptingDefines = production ? new[] { "WOOLLY_STORE" } : appBundle ? new[] { "WOOLLY_STORE", "WOOLLY_INTERNAL_AAB" } : null,
            };
            UnityEditor.Build.Reporting.BuildReport report;
            int builtCode = PlayerSettings.Android.bundleVersionCode;
            EditorUserBuildSettings.buildAppBundle = appBundle;
            try { report = BuildPipeline.BuildPlayer(opts); }
            finally
            {
                EditorUserBuildSettings.buildAppBundle = false;   // 빌드 설정 창의 기본값(APK)은 그대로 둔다
                PlayerSettings.Android.useCustomKeystore = a;
                PlayerSettings.Android.keystoreName = ks;
                PlayerSettings.Android.keystorePass = kp;
                PlayerSettings.Android.keyaliasName = al;
                PlayerSettings.Android.keyaliasPass = ap;
                PlayerSettings.Android.bundleVersionCode = vc;
#if UNITY_ANDROID
                UnityEditor.Android.UserBuildSettings.DebugSymbols.level = symLevel;
                UnityEditor.Android.UserBuildSettings.DebugSymbols.format = symFormat;
#endif
            }
            bool ok = report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
            if (ok && appBundle && signed && builtCode + 1 > NextVersionCode())
            {
                try { File.WriteAllText(VersionCodeFile, (builtCode + 1).ToString()); }
                catch (Exception e) { Debug.LogWarning("[Android] 다음 versionCode 를 저장하지 못했습니다: " + e.Message); }
            }
            Debug.Log("[Android] Build result: " + report.summary.result + " → " + opts.locationPathName +
                      $" (versionName {PlayerSettings.bundleVersion} · versionCode {builtCode}" +
                      (appBundle ? (signed ? " · 업로드 키 서명 · 스토어용" : " · 디버그 키 서명 · Play 업로드 불가") : "") +
                      (testAds ? " · 테스트 광고 (AdMobTestMode)" : "") + ")");
            if (testAds) Debug.LogWarning(TestAdsWarning);   // 긴 빌드 로그 끝에서도 보이게 한 번 더
            Finish(ok);
        }

        /// <summary>업로드 키로 서명할 준비. 키가 없으면 디버그 서명으로 진행(false 반환은 빌드 중단).</summary>
        static bool PrepareUploadKey(out bool signed)
        {
            signed = false;
            var path = KeystorePath;
            bool require = Environment.GetEnvironmentVariable("WOOLLY_REQUIRE_UPLOAD_KEY") == "1";
            if (!File.Exists(path) && PlayerSettings.Android.useCustomKeystore && File.Exists(PlayerSettings.Android.keystoreName))
            {
                // Publishing Settings 에 직접 고른 다른 키스토어가 있으면 그대로 쓴다
                Debug.Log("[Android] Publishing Settings 의 키스토어로 서명합니다: " + PlayerSettings.Android.keystoreName);
                signed = true;
                return true;
            }
            if (!File.Exists(path))
            {
                if (require) { Debug.LogError("[Android] 업로드 키가 없습니다: " + path + " — Tools/업로드키_만들기.ps1 로 먼저 만드세요."); return false; }
                Debug.LogWarning("[Android] 업로드 키가 없어 디버그 키로 서명합니다 (" + path + ") — 이 AAB 는 테스트용이며 Play Console 에는 올릴 수 없습니다.");
                return true;
            }
            var pass = Environment.GetEnvironmentVariable("WOOLLY_KEYSTORE_PASS");
            if (string.IsNullOrEmpty(pass) && !Application.isBatchMode && PlayerSettings.Android.useCustomKeystore)
                pass = PlayerSettings.Android.keystorePass;   // 에디터 Publishing Settings 에 입력해 둔 값
            if (string.IsNullOrEmpty(pass))
            {
                Debug.LogError("[Android] 업로드 키 비밀번호가 없습니다 — Tools/스토어용_AAB_빌드.ps1 로 빌드하거나, 에디터 Player Settings › Publishing Settings 에서 " +
                               "Custom Keystore 로 " + path + " 를 고르고 비밀번호를 넣은 뒤 다시 빌드하세요.");
                return false;
            }
            var keyPass = Environment.GetEnvironmentVariable("WOOLLY_KEY_PASS");
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = path;
            PlayerSettings.Android.keystorePass = pass;
            PlayerSettings.Android.keyaliasName = KeyAlias;
            PlayerSettings.Android.keyaliasPass = string.IsNullOrEmpty(keyPass) ? pass : keyPass;   // PKCS12 키스토어는 두 비밀번호가 같다
            signed = true;
            return true;
        }

        static void Finish(bool ok)
        {
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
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
