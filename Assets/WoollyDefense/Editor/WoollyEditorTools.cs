using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using WoollyDefense.View;

namespace WoollyDefense.EditorTools
{
    /// <summary>Resources/Sprites 아래 PNG 는 스프라이트 · 무압축 · 밉맵 없음으로 임포트.</summary>
    public class WoollyTexturePostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 3;

        void OnPostprocessTexture(Texture2D texture)
        {
            if (assetPath.StartsWith("Assets/WoollyDefense/Resources/Sprites/") && assetPath.EndsWith(".png"))
                PixelArtImport.Apply(texture, assetPath);
        }

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/WoollyDefense/Resources/Sprites")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.filterMode = FilterMode.Point;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.maxTextureSize = 2048;
        }
    }

    public static class WoollyEditorTools
    {
        public const string ScenePath = "Assets/WoollyDefense/Scenes/Main.unity";

        [MenuItem("WoollyDefense/Main 씬 만들기 · 빌드 목록 등록")]
        public static void CreateMainScene()
        {
            Directory.CreateDirectory("Assets/WoollyDefense/Scenes");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 6.4f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.11f, 0.1f, 0.14f);
            camGo.transform.position = new Vector3(0f, 5f, -10f);
            camGo.AddComponent<UniversalAdditionalCameraData>();

            var lightGo = new GameObject("Global Light 2D");
            var light = lightGo.AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Global;
            light.intensity = 1f;

            new GameObject("GameRoot").AddComponent<GameRoot>();

            EditorSceneManager.SaveScene(scene, ScenePath);
            var list = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[WoollyDefense] Main 씬 생성: " + ScenePath);
        }

        [MenuItem("WoollyDefense/저장 데이터 초기화")]
        public static void ResetSave()
        {
            var p = Path.Combine(Application.persistentDataPath, "woolly_profile.json");
            if (File.Exists(p)) File.Delete(p);
            Debug.Log("[WoollyDefense] 저장 데이터 삭제: " + p);
        }

        [MenuItem("WoollyDefense/저장 폴더 열기")]
        public static void OpenSaveFolder() => EditorUtility.RevealInFinder(Application.persistentDataPath);

        /// <summary>batchmode 빌드: Unity.exe -batchmode -quit -executeMethod WoollyDefense.EditorTools.WoollyEditorTools.BuildWindows</summary>
        public static void BuildWindows()
        {
            if (!File.Exists(ScenePath)) CreateMainScene();
            PlayerSettings.productName = "Woolly Defense";
            PlayerSettings.companyName = AndroidSetup.CompanyName;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 540;
            PlayerSettings.defaultScreenHeight = 960;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "Windows"));
            Directory.CreateDirectory(outDir);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(outDir, "WoollyDefense.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log("[WoollyDefense] Build result: " + report.summary.result + " → " + opts.locationPathName);
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }
    }
}
