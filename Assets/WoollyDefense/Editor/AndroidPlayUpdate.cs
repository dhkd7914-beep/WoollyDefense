using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Android;
using UnityEngine;

namespace WoollyDefense.EditorTools
{
    // 스토어 AAB에만 추가한다. Unity가 생성하는 Gradle 프로젝트가 다시 만들어져도 적용된다.
    public sealed class AndroidPlayUpdate : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 120;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            const string file = "PlayUpdateBridge.java";
            string folder = Path.Combine(path, "src/main/java/com/wkh/woollydefense");
            if (!EditorUserBuildSettings.buildAppBundle)
            {
                // 앞서 AAB를 만든 폴더에 남은 파일은 라이브러리가 없는 APK 빌드를 실패시킨다.
                string left = Path.Combine(folder, file);
                if (File.Exists(left)) File.Delete(left);
                return;
            }

            const string dependency = "com.google.android.play:app-update:2.1.0";
            string gradle = Path.Combine(path, "build.gradle");
            if (!File.ReadAllText(gradle).Contains(dependency))
                File.AppendAllText(gradle, "\ndependencies { implementation '" + dependency + "' }\n",
                    new UTF8Encoding(false));

            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(Application.dataPath, "..", "Tools", "Android", file),
                Path.Combine(folder, file), true);
        }
    }
}
