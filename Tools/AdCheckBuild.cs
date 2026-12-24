// 임시 사본의 Editor 폴더로 복사한 뒤 Android 배치 모드에서만 실행한다.
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    public sealed class AdCheckBuild : UnityEditor.Android.IPostGenerateGradleAndroidProject
    {
        // 프로젝트의 언어별 이름 적용 후 검사 APK만 홈 화면에서 구분한다.
        public int callbackOrder => 110;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            if (PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) != AndroidSetup.PackageName + ".adcheck") return;
            void SetLabel(string language, string original, string label)
            {
                var file = Path.Combine(path, "..", "launcher", "src", "main", "res", language, "strings.xml");
                var xml = File.ReadAllText(file);
                var name = $"<string name=\"app_name\">{original}</string>";
                if (!xml.Contains(name)) throw new BuildFailedException("앱 이름을 확인할 수 없습니다.");
                File.WriteAllText(file, xml.Replace(name, $"<string name=\"app_name\">{label}</string>"), new System.Text.UTF8Encoding(false));
            }
            SetLabel("values", AndroidAppName.DefaultName, "WollyDefense Ad Check");
            SetLabel("values-ko", AndroidAppName.KoreanName, "양털 수비대 광고 검사");
        }

        public static void Run()
        {
            if (!Application.isBatchMode || EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android ||
                !File.Exists(".wkh-ad-check") || File.Exists("Tools/google-services.json"))
                throw new BuildFailedException("광고 검사 전용 사본에서만 실행할 수 있습니다.");
            var config = JsonUtility.FromJson<Config>(File.ReadAllText("Assets/WoollyDefense/Resources/LevelPlayAndroid.json"));
            if (config == null || config.enabled || string.IsNullOrWhiteSpace(config.appKey))
                throw new BuildFailedException("광고가 중지된 LevelPlay 설정이 필요합니다.");
            AndroidSetup.ApplySettings();
            var target = NamedBuildTarget.Android;
            PlayerSettings.SetApplicationIdentifier(target, AndroidSetup.PackageName + ".adcheck");
            PlayerSettings.productName = "양털 수비대 광고 검사";
            PlayerSettings.Android.useCustomKeystore = false;
            EditorUserBuildSettings.buildAppBundle = false;
            if (!File.Exists(WoollyEditorTools.ScenePath)) WoollyEditorTools.CreateMainScene();
            Directory.CreateDirectory("Builds/Android");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { WoollyEditorTools.ScenePath },
                targetGroup = BuildTargetGroup.Android, target = BuildTarget.Android,
                locationPathName = "Builds/Android/WollyDefense-AdCheck.apk",
                extraScriptingDefines = new[] { "WOOLLY_STORE", "WOOLLY_INTERNAL_AAB", "WOOLLY_AD_CHECK" }
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("광고 검사 APK 빌드 실패");
            Debug.Log("[AdCheck] APK 빌드 완료");
        }

        [Serializable] sealed class Config { public string appKey = ""; public bool enabled = false; }
    }
}
