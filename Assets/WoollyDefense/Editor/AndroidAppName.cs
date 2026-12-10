using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor.Android;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    /// <summary>
    /// 휴대폰 홈 화면에 보이는 앱 이름 — 한국어 폰은 '양털 수비대', 그 밖의 언어는 'WollyDefense' (스토어에 올린 이름과 같게).
    /// Product Name('Woolly Defense')은 PC 저장 폴더(LocalLow/WKH/Woolly Defense)에 쓰이므로 그대로 두고,
    /// Android 프로젝트를 만든 뒤 launcher 의 app_name 만 바꾼다. 2026-12-10.
    /// </summary>
    public class AndroidAppName : IPostGenerateGradleAndroidProject
    {
        public const string DefaultName = "WollyDefense";
        public const string KoreanName = "양털 수비대";

        public int callbackOrder => 100;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            // path 는 unityLibrary — 앱 이름(app_name)은 옆의 launcher 모듈에 있다
            var res = Path.GetFullPath(Path.Combine(path, "..", "launcher", "src", "main", "res"));
            if (!Directory.Exists(res)) { Debug.LogWarning("[AppName] launcher res 폴더가 없음: " + res); return; }
            var utf8 = new UTF8Encoding(false);
            var main = Path.Combine(res, "values", "strings.xml");
            if (File.Exists(main))
            {
                var xml = File.ReadAllText(main);
                var changed = Regex.Replace(xml, "<string name=\"app_name\">[^<]*</string>", $"<string name=\"app_name\">{DefaultName}</string>");
                File.WriteAllText(main, changed, utf8);
            }
            else Write(Path.Combine(res, "values"), DefaultName, utf8);
            Write(Path.Combine(res, "values-ko"), KoreanName, utf8);
            Debug.Log($"[AppName] app_name = {DefaultName} · ko = {KoreanName}");
        }

        static void Write(string folder, string name, Encoding enc)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "strings.xml"),
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<resources>\n  <string name=\"app_name\">" + name + "</string>\n</resources>\n", enc);
        }
    }
}
