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

// Compiled in the isolated host, without the authoring package.
public static class ArtProof
{
    [Serializable] sealed class ListFile {public ArtProbe.Entry[] effects=null;}
    public static void Build()
    {
        var args=Environment.GetCommandLineArgs();
        int p=Array.IndexOf(args,"-proofOut");
        if(p<0 || p+1>=args.Length)throw new ArgumentException("-proofOut");
        string dest=Path.GetFullPath(args[p+1]);
        var config=JsonUtility.FromJson<ListFile>(File.ReadAllText(Path.Combine(Application.dataPath,"../export.json")));
        if(config.effects==null || config.effects.Length==0)throw new InvalidDataException("No effects");
        foreach(var e in config.effects)
        {
            var go=AssetDatabase.LoadAssetAtPath<GameObject>(e.prefab);
            if(!go || go.GetComponentsInChildren<VfxArticulated>(true).Length==0 ||
                go.GetComponentsInChildren<Transform>(true).Any(t=>GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)!=0))
                throw new InvalidDataException("Missing motion or script "+e.prefab);
            var skins=go.GetComponentsInChildren<MeshRenderer>(true);
            if(skins.Length==0 || skins.Any(r=>r.sharedMaterials.Length==0 ||
               r.sharedMaterials.Any(m=>!m || !m.shader || ShaderUtil.ShaderHasError(m.shader)) ||
               !r.GetComponent<MeshFilter>() || !r.GetComponent<MeshFilter>().sharedMesh))
                throw new InvalidDataException("Missing renderer dependency "+e.prefab);
            e.source=go;
        }
        const string path="Assets/Proof/Proof.unity";
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Proof/Pipeline.asset");
        if(!pipeline)
        {
            var rd=ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(rd,"Assets/Proof/Renderer.asset");
            pipeline=UniversalRenderPipelineAsset.Create(rd);
            AssetDatabase.CreateAsset(pipeline,"Assets/Proof/Pipeline.asset");
        }
        pipeline.supportsCameraOpaqueTexture=true;
        EditorUtility.SetDirty(pipeline);
        GraphicsSettings.defaultRenderPipeline=pipeline;
        QualitySettings.renderPipeline=pipeline;
        var cam=new GameObject("Front").AddComponent<Camera>();
        cam.transform.position=new Vector3(0,0,-8.35f);
        cam.fieldOfView=34;
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=new Color(.026f,.045f,.079f);
        cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
        var probe=new GameObject("Effects").AddComponent<ArtProbe>();
        probe.view=cam;
        probe.effects=config.effects;
        if(!EditorSceneManager.SaveScene(scene,path))throw new IOException(path);
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(path,true)};
        PlayerSettings.colorSpace=ColorSpace.Linear;
        PlayerSettings.defaultScreenWidth=960;
        PlayerSettings.defaultScreenHeight=540;
        PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        PlayerSettings.enableFrameTimingStats=true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64,false);
        var backend=config.effects.Any(x=>x.flow)
            ?new[]{GraphicsDeviceType.Direct3D11,GraphicsDeviceType.Direct3D12}:new[]{GraphicsDeviceType.Direct3D11};
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,backend);
        AssetDatabase.SaveAssets();
        Directory.CreateDirectory(dest);
        var report=BuildPipeline.BuildPlayer(new[]{path},Path.Combine(dest,"VfxProof.exe"),
            BuildTarget.StandaloneWindows64,BuildOptions.None);
        File.WriteAllText(Path.Combine(dest,"build.txt"),report.summary.result+" "+report.summary.totalSize+" bytes, errors="+report.summary.totalErrors);
        if(report.summary.result!=BuildResult.Succeeded)throw new Exception("Build failed");
    }
}
