using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using WoollyDefense.View;

namespace WoollyDefense.EditorTools
{
    /// <summary>Resources/Sprites 아래 그림을 스프라이트로 임포트한다.</summary>
    public class WoollyTexturePostprocessor : AssetPostprocessor
    {
        public override uint GetVersion() => 7;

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
            bool character = PixelArtImport.IsCharacterArt(assetPath);
            bool scaledArtwork = assetPath.Contains("/UI/Icon_") || (character && assetPath.Contains("/Units/"));
            // 초상화와 아이콘은 작은 카드에서도 쓴다. 모션 시트는 프레임 경계가 섞이지 않도록 밉맵을 끈다.
            ti.mipmapEnabled = scaledArtwork;
            if (scaledArtwork) ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
            ti.alphaIsTransparency = true;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.filterMode = scaledArtwork ? FilterMode.Trilinear :
                PixelArtImport.UsesSmoothArt(assetPath) ? FilterMode.Bilinear : FilterMode.Point;
            if (character)
            {
                var android = ti.GetPlatformTextureSettings("Android");
                android.name = "Android";
                android.overridden = true;
                android.format = TextureImporterFormat.ASTC_6x6;
                android.maxTextureSize = 2048;
                ti.SetPlatformTextureSettings(android);
            }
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

        /// <summary>프로필 · 진행 중인 런 저장 파일 (+ 안전 저장의 .bak · .tmp) 을 모두 지운다.
        /// 플레이 중이면 메모리의 프로필도 새로 만들고 로비로 돌아간다 — 그렇지 않으면 다음 저장 때 예전 프로필 · 런이 다시 써진다.</summary>
        [MenuItem("WoollyDefense/저장 데이터 초기화")]
        public static void ResetSave()
        {
            if (EditorApplication.isPlaying && WoollyDefense.Meta.Outgame.P != null)
            {
                WoollyDefense.Meta.Outgame.ResetProfile();
                if (GameRoot.I != null) GameRoot.I.ShowLobby();
            }
            foreach (var name in new[] { "woolly_profile.json", "woolly_run.json" })
            {
                var p = Path.Combine(Application.persistentDataPath, name);
                foreach (var f in new[] { p, p + ".bak", p + ".tmp" })
                {
                    if (!File.Exists(f)) continue;
                    File.Delete(f);
                    Debug.Log("[WoollyDefense] 저장 데이터 삭제: " + f);
                }
            }
        }

        [MenuItem("WoollyDefense/저장 폴더 열기")]
        public static void OpenSaveFolder() => EditorUtility.RevealInFinder(Application.persistentDataPath);

        /// <summary>batchmode 빌드: Unity.exe -batchmode -quit -executeMethod WoollyDefense.EditorTools.WoollyEditorTools.BuildWindows</summary>
        public static void BuildWindows()
        {
            if (!File.Exists(ScenePath)) CreateMainScene();
            // 자동 검증 실행 파일은 개발 중인 에디터와 저장 폴더를 공유하지 않도록 분리할 수 있다.
            bool isolated = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-isolatedQA") >= 0;
            PlayerSettings.productName = isolated ? "Woolly Defense QA" : "Woolly Defense";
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
            UnityEditor.Build.Reporting.BuildReport report;
            try { report = BuildPipeline.BuildPlayer(opts); }
            finally { if (isolated) PlayerSettings.productName = "Woolly Defense"; }
            Debug.Log("[WoollyDefense] Build result: " + report.summary.result + " → " + opts.locationPathName);
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }
    }
}
