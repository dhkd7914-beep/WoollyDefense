using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VfxForge;

public static class ArrayProof
{
    public static void Build()
    {
        string[] args=Environment.GetCommandLineArgs();
        int i=Array.IndexOf(args,"-proofOut");
        if(i<0) throw new ArgumentException("-proofOut");
        string dest=Path.GetFullPath(args[i+1]);
        var path=AssetDatabase.FindAssets("t:Prefab",new[]{"Assets/VfxForge/Art/Arrays"}).Single();
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(path));
        if(!prefab.GetComponent<VfxArrayMotion>())throw new InvalidDataException("Missing motion");
        if(prefab.GetComponentsInChildren<MeshRenderer>(true).Any(r=>!r.sharedMaterial || !r.sharedMaterial.shader ||
            !r.GetComponent<MeshFilter>().sharedMesh)) throw new InvalidDataException("Broken mesh or material reference");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Proof/Pipeline.asset");
        if(!pipeline)
        {
            var rd=ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(rd,"Assets/Proof/Renderer.asset");
            pipeline=UniversalRenderPipelineAsset.Create(rd);
            AssetDatabase.CreateAsset(pipeline,"Assets/Proof/Pipeline.asset");
        }
        GraphicsSettings.defaultRenderPipeline=pipeline;
        QualitySettings.renderPipeline=pipeline;
        var camera=new GameObject("Proof camera").AddComponent<Camera>();
        camera.transform.position=new Vector3(0,0,-8.35f);
        camera.fieldOfView=34;
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=new Color(.026f,.045f,.079f);
        camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
        var probe=new GameObject("Isolated playback").AddComponent<ArrayProbe>();
        probe.source=prefab;
        EditorSceneManager.SaveScene(scene,"Assets/Proof/Proof.unity");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene("Assets/Proof/Proof.unity",true)};
        AssetDatabase.SaveAssets();
        PlayerSettings.colorSpace=ColorSpace.Linear;
        PlayerSettings.enableFrameTimingStats=true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,new[]{GraphicsDeviceType.Direct3D11});
        var report=BuildPipeline.BuildPlayer(new[]{"Assets/Proof/Proof.unity"},Path.Combine(dest,"VfxProof.exe"),
            BuildTarget.StandaloneWindows64,BuildOptions.None);
        File.WriteAllText(Path.Combine(dest,"build.txt"),report.summary.result+" "+report.summary.totalSize+" bytes, errors="+report.summary.totalErrors);
        if(report.summary.result!=BuildResult.Succeeded) throw new Exception("Standalone build failed");
    }
}
