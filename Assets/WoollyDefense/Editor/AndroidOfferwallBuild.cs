#if UNITY_ANDROID
using System;
using System.IO;
using System.Text;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    // 설정하지 않은 빌드에 SDK나 이전 빌드의 자바 소스가 들어가지 않게 한다.
    public sealed class AndroidOfferwallBuild : IPostGenerateGradleAndroidProject
    {
        [Serializable] sealed class Config
        {
            public bool enabled = false;
            public string sdkKey = "", placement = "", currency = "";
        }
        public int callbackOrder => 130;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var json = Path.Combine(Application.dataPath, "WoollyDefense/Resources/TapjoyAndroid.json");
            var config = File.Exists(json) ? JsonUtility.FromJson<Config>(File.ReadAllText(json)) : null;
            bool enabled = config?.enabled == true;
            if (enabled && (string.IsNullOrWhiteSpace(config.sdkKey) || string.IsNullOrWhiteSpace(config.placement)
                || string.IsNullOrWhiteSpace(config.currency)))
                throw new BuildFailedException("탭조이 SDK 키, 게재 위치와 관리형 재화 이름을 확인하세요.");

            string target = Path.Combine(path, "src/main/java/com/wkh/woollydefense/TapjoyBridge.java");
            string settings = Path.Combine(Directory.GetParent(path).FullName, "settings.gradle");
            Patch(settings, "dependencyResolutionManagement { repositories { maven { url 'https://sdk.tapjoy.com/'\n" +
                "content { includeGroup 'com.tapjoy' } } } }", enabled);
            Patch(Path.Combine(path, "build.gradle"),
                "dependencies { implementation 'com.tapjoy:tapjoy-android-sdk:14.9.0' }", enabled);
            if (enabled)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(Path.Combine(Application.dataPath, "../Tools/Android/TapjoyBridge.java"), target, true);
            }
            else if (File.Exists(target)) File.Delete(target);
        }

        static void Patch(string path, string block, bool enabled)
        {
            string source = File.ReadAllText(path);
            string patch = "\n// WKH Tapjoy\n" + block + "\n";
            string updated = source.Replace(patch, "") + (enabled ? patch : "");
            if (updated != source) File.WriteAllText(path, updated, new UTF8Encoding(false));
        }
    }
}
#endif
