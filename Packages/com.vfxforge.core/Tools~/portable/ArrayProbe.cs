using UnityEngine;
using VfxForge;
using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;

public sealed class ArrayProbe : MonoBehaviour
{
    public GameObject source;
    [Serializable] public class Sample
    {
        public int copies, frameCount, availableGpuFrames;
        public float frameMedianMs, frameP95Ms, gpuMedianMs, gpuP95Ms, drawCallsMedian;
    }
    [Serializable] public class Proof
    {
        public string unity, device, result;
        public int width, height;
        public bool cancelled, reused, finished;
        public int litPixels=-1;
        public List<Sample> samples=new List<Sample>();
    }
    static float Percentile(List<float> values,float p)
    {
        if(values.Count==0) return -1;
        values.Sort();
        return values[Mathf.CeilToInt(p*values.Count)-1];
    }
    IEnumerator Start()
    {
        QualitySettings.vSyncCount=0;
        Application.targetFrameRate=-1;
        var path=Environment.GetCommandLineArgs();
        int pos=Array.IndexOf(path,"-proofOut");
        if(!Application.isBatchMode && pos<0)
        {
            while(true)
            {
                VfxForgePool.Play(source,Vector3.zero,Vector3.forward);
                yield return new WaitForSeconds(3.6f);
            }
        }
        Application.runInBackground=true;
        if(pos<0 || pos+1>=path.Length) { Application.Quit(3); yield break; }
        var folder=path[pos+1];
        var cam=FindFirstObjectByType<Camera>();
        var rt=new RenderTexture(960,540,24,RenderTextureFormat.ARGB32);
        if(Application.isBatchMode) { cam.enabled=false; cam.targetTexture=rt; }
        var proof=new Proof{unity=Application.unityVersion,device=SystemInfo.graphicsDeviceName,width=Screen.width,height=Screen.height};
        var first=VfxForgePool.Play(source,Vector3.zero,Vector3.forward);
        first.Manual=true;
        first.Step(.7f);
        VfxForgePool.Stop(first);
        proof.cancelled=VfxForgePool.Idle(source)==1;
        var again=VfxForgePool.Play(source,Vector3.zero,Vector3.forward);
        proof.reused=first==again && !again.Done && again.Elapsed==0f;
        again.Manual=true;
        again.Step(again.JudgeEnd+.05f);
        proof.finished=again.Done && VfxForgePool.Idle(source)==1;
        var draw=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        var frames=new FrameTiming[1];
        foreach(var count in new[]{0,1,4})
        {
            var playing=new List<VfxForgePlayer>();
            for(int i=0;i<count;++i)
            {
                var p=VfxForgePool.Play(source,new Vector3((i-(count-1)*.5f)*.31f,0,.02f*i),Vector3.forward);
                p.Manual=true;
                p.Step(.96f);
                playing.Add(p);
            }
            var ms=new List<float>(); var gpu=new List<float>(); var dc=new List<float>();
            double previous=-1;
            for(int i=-32;i<120;++i)
            {
                if(Application.isBatchMode) cam.Render();
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                if(i<0)continue;
                ms.Add(Time.unscaledDeltaTime*1000f);
                if(draw.Valid && draw.LastValue>0) dc.Add(draw.LastValue);
                if(FrameTimingManager.GetLatestTimings(1,frames)>0 && frames[0].gpuFrameTime>0 &&
                   frames[0].frameStartTimestamp!=previous)
                {
                    gpu.Add((float)frames[0].gpuFrameTime);previous=frames[0].frameStartTimestamp;
                }
                if(i==50 && count==1)
                {
                    var imagePath=Path.Combine(folder,"standalone.png");
                    if(!Application.isBatchMode) ScreenCapture.CaptureScreenshot(imagePath);
                    else
                    {
                        var prior=RenderTexture.active;
                        RenderTexture.active=rt;
                        var capture=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                        capture.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                        capture.Apply();
                        proof.litPixels=capture.GetPixels32().Count(px=>px.g>120);
                        File.WriteAllBytes(imagePath,capture.EncodeToPNG());
                        RenderTexture.active=prior;
                        Destroy(capture);
                    }
                }
            }
            proof.samples.Add(new Sample{copies=count,frameCount=ms.Count,frameMedianMs=Percentile(ms,.5f),
                frameP95Ms=Percentile(ms,.95f),gpuMedianMs=Percentile(gpu,.5f),gpuP95Ms=Percentile(gpu,.95f),
                availableGpuFrames=gpu.Count,drawCallsMedian=Percentile(dc,.5f)});
            foreach(var p in playing) VfxForgePool.Stop(p);
        }
        draw.Dispose();
        rt.Release();
        proof.result=proof.reused && proof.finished && proof.cancelled &&
            (!Application.isBatchMode || proof.litPixels>200) ? "passed" : "failed";
        File.WriteAllText(Path.Combine(folder,"player.json"),JsonUtility.ToJson(proof,true));
        Application.Quit(proof.result=="passed"?0:2);
    }
}
