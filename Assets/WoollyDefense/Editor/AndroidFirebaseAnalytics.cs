using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;
using WoollyDefense.Data;

namespace WoollyDefense.EditorTools
{
    // Unity가 매번 생성하는 Android 앱 모듈에만 공식 Google Services 플러그인을 적용한다.
    // 구성 파일은 빌드 사본에도 동기화되는 Tools에 두고 버전 관리에서 제외한다.
    public sealed class AndroidFirebaseAnalytics : IPostGenerateGradleAndroidProject
    {
        const string Package = "com.wkh.woollydefense";
        const string Project = "wollydefense";
        const string AppId = "1:85406429782:android:7e3f0b5b7eafb50b1e41f7";
        const string Services = "com.google.gms.google-services";
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        public int callbackOrder => 110;

        [Serializable] class Config { public ProjectInfo project_info = null; public Client[] client = null; }
        [Serializable] class ProjectInfo { public string project_id = null; }
        [Serializable] class Client { public ClientInfo client_info = null; }
        [Serializable] class ClientInfo { public string mobilesdk_app_id = null; public AndroidInfo android_client_info = null; }
        [Serializable] class AndroidInfo { public string package_name = null; }

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var root = Directory.GetParent(path).FullName;
            var launcher = Path.Combine(root, "launcher");
            var source = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "google-services.json"));
            var target = Path.Combine(launcher, "google-services.json");
            var rules = JsonUtility.FromJson<GameRuleTable>(File.ReadAllText(
                Path.Combine(Application.dataPath, "WoollyDefense", "Resources", "Data", "GameRule.json")));
            bool production = EditorUserBuildSettings.buildAppBundle && !EditorUserBuildSettings.development &&
                rules.rows.SingleOrDefault(row => row.Key == "AdMobTestMode")?.IntValue == 0;
            if (!File.Exists(source))
            {
                if (production || File.Exists(target))
                    throw new BuildFailedException("양털 수비대 Firebase 설정이 필요합니다. Tools/google-services.json을 확인하세요.");
                Debug.LogWarning("[Firebase] 설정 파일이 없어 이번 개발 빌드에서 분석을 제외합니다.");
                return;
            }

            var config = JsonUtility.FromJson<Config>(File.ReadAllText(source));
            var info = config?.client?.Length == 1 ? config.client[0]?.client_info : null;
            if (config?.project_info?.project_id != Project || info?.mobilesdk_app_id != AppId ||
                info.android_client_info?.package_name != Package || PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) != Package)
                throw new BuildFailedException("Firebase 앱, 프로젝트 또는 Android 패키지가 양털 수비대와 일치하지 않습니다.");

            File.Copy(source, target, true);
            string rootGradle = Path.Combine(root, "build.gradle");
            var gradle = File.ReadAllText(rootGradle);
            if (!gradle.Contains(Services))
            {
                const string plugins = "plugins {";
                int index = gradle.IndexOf(plugins, StringComparison.Ordinal);
                if (index < 0) throw new BuildFailedException("Android Gradle plugins 블록을 찾지 못했습니다.");
                File.WriteAllText(rootGradle, gradle.Insert(index + plugins.Length,
                    "\n    id 'com.google.gms.google-services' version '4.6.0' apply false"), Utf8);
            }
            string appGradle = Path.Combine(launcher, "build.gradle");
            if (!File.ReadAllText(appGradle).Contains(Services))
                File.AppendAllText(appGradle, @"
apply plugin: 'com.google.gms.google-services'
dependencies {
    implementation platform('com.google.firebase:firebase-bom:35.3.0')
    implementation 'com.google.firebase:firebase-analytics'
}
", Utf8);

            // 첫 실행 시 UMP 결과가 나오기 전에는 수집하지 않는다. 개발 빌드는 수집 자체를 잠근다.
            string manifest = Path.Combine(launcher, "src", "main", "AndroidManifest.xml");
            var doc = XDocument.Load(manifest);
            var app = doc.Root.Element("application");
            XNamespace android = "http://schemas.android.com/apk/res/android";
            void Set(string key, bool enabled)
            {
                var item = app.Elements("meta-data").SingleOrDefault(x => (string)x.Attribute(android + "name") == key);
                if (item == null)
                {
                    item = new XElement("meta-data", new XAttribute(android + "name", key));
                    app.Add(item);
                }
                item.SetAttributeValue(android + "value", enabled ? "true" : "false");
            }
            Set("firebase_analytics_collection_deactivated", !production);
            Set("firebase_analytics_collection_enabled", false);
            Set("google_analytics_adid_collection_enabled", false);
            Set("google_analytics_default_allow_ad_storage", false);
            Set("google_analytics_default_allow_ad_user_data", false);
            Set("google_analytics_default_allow_ad_personalization_signals", false);
            doc.Save(manifest);
            Debug.Log("[Firebase] 양털 수비대 Android 분석 SDK 적용 · " + (production ? "동의 확인 후 수집" : "개발용 수집 차단"));
        }
    }
}
