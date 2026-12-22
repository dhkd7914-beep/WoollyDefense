using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Profiling;
using UnityEngine;
using VfxForge;

public sealed class ArtProbe : MonoBehaviour
{
    [Serializable] public class Entry
    {
        public string id,prefab,revision;
        public bool flow;
        public float life,poster;
        public GameObject source;
    }
    public Entry[] effects;
    public Camera view;
    [Serializable] public class Run
    {
        public int copies, frameCount, availableGpuFrames;
        public bool animated;
        public float frameMedianMs,frameP95Ms,gpuMedianMs,gpuP95Ms,drawCallsMedian;
    }
    [Serializable] public class Result
    {
        public string id,screen,result;
        public float poster,life;
        public bool cancelled,reused,finished;
        public bool testedSockets,boundOK,wrongHandRejected,hiddenOnLoss,liveRecovery,cleanRestart;
        public int attachedSamples;
        public float worstBladeMm,contactSkewFrames;
        public int litPixels,magentaPixels;
        public List<Run> samples=new List<Run>();
    }
    [Serializable] public class Report
    {
        public string unity,device,result,api;
        public bool timingEnabled;
        public string timing="Static poster or 120 evenly spaced poses over one life, after 32 warmup frames. Full frame times. -1 unavailable.";
        public int width=960,height=540;
        public List<Result> effects=new List<Result>();
    }

    int index;
    VfxForgePlayer active;
    bool verify;
    float next;
    static VfxForgePlayer Play(Entry e,float offset=0)
    {
        return VfxForgePool.Play(e.source,new Vector3(offset,0,0),Vector3.forward,
            new VfxPlayback{Life=e.life,Rate=1,Tail=0});
    }
    void SetView(Entry e)
    {
        if(e.flow)
        {
            var q=Quaternion.Euler(10,104,0);
            view.transform.SetPositionAndRotation(new Vector3(0,1.27f,.12f)-q*Vector3.forward*7.48f,q);
        }
        else view.transform.SetPositionAndRotation(new Vector3(0,0,-8.35f),Quaternion.identity);
    }
    void Show(int n)
    {
        if(active && !active.Done) VfxForgePool.Stop(active);
        index=(n+effects.Length)%effects.Length;
        SetView(effects[index]);
        active=Play(effects[index]);
        next=Time.time+effects[index].life+.28f;
    }
    void OnGUI()
    {
        if(verify || effects==null || effects.Length==0) return;
        GUI.Label(new Rect(14,10,Screen.width-20,26),$"{index+1} / {effects.Length}    {effects[index].id}");
        int y=Screen.height-42;
        if(GUI.Button(new Rect(14,y,75,30),"< Prev")) Show(index-1);
        if(GUI.Button(new Rect(94,y,75,30),"Replay")) Show(index);
        if(GUI.Button(new Rect(174,y,75,30),"Next >")) Show(index+1);
    }
    void Update()
    {
        if(!verify && active && Time.time>=next) Show(index);
    }
    static float Quantile(List<float> data,float fraction)
    {
        if(data.Count==0) return -1;
        data.Sort();
        return data[Mathf.CeilToInt(fraction*data.Count)-1];
    }

    static Color32[] Read(RenderTexture rt,string file)
    {
        var old=RenderTexture.active;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        try
        {
            RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
            tex.Apply();
            if(file!=null) File.WriteAllBytes(file,tex.EncodeToPNG());
            return tex.GetPixels32();
        }
        finally {RenderTexture.active=old;Destroy(tex);}
    }
    // Run checks through the same pool and lifetime rules as the interactive preview.
    IEnumerator Start()
    {
        var args=Environment.GetCommandLineArgs();
        int i=Array.IndexOf(args,"-proofOut");
        verify=Application.isBatchMode || i>=0;
        if(!verify) {Show(0);yield break;}
        if(i<0 || i+1>=args.Length) {Application.Quit(3);yield break;}
        string folder=Path.GetFullPath(args[i+1]);
        Directory.CreateDirectory(folder);
        Application.runInBackground=true;
        QualitySettings.vSyncCount=0;
        Application.targetFrameRate=-1;
        var report=new Report{unity=Application.unityVersion,device=SystemInfo.graphicsDeviceName,
            timingEnabled=FrameTimingManager.IsFeatureEnabled(),api=SystemInfo.graphicsDeviceType.ToString()};
        var rt=new RenderTexture(report.width,report.height,24,RenderTextureFormat.ARGB32);
        view.enabled=false;
        view.targetTexture=rt;
        var draw=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        var timings=new FrameTiming[1];
        foreach(var e in effects)
        {
            var result=new Result{id=e.id,screen=e.id+".png",life=e.life,poster=e.poster};
            SetView(e);
            var first=Play(e);
            first.Manual=true;
            first.Step(e.poster);
            VfxForgePool.Stop(first);
            result.cancelled=VfxForgePool.Idle(e.source)==1;
            var again=Play(e);
            result.reused=first==again && !again.Done && again.Elapsed==0;
            again.Manual=true;
            again.Step(again.JudgeEnd+.05f);
            result.finished=again.Done && VfxForgePool.Idle(e.source)==1;
            if(!again.Done) VfxForgePool.Stop(again);
#if VFXFORGE_FLOW_PROOF
            if(e.flow)
            {
                result.testedSockets=true;
                FlowProof.Check(e,result);
            }
#endif
            Color32[] blank=null;
            foreach(var trial in new[]{(0,false),(1,false),(4,false),(1,true),(4,true)})
            {
                var (count,animated)=trial;
                var players=new List<VfxForgePlayer>();
                for(int j=0;j<count;j++)
                {
                    var p=Play(e,(j-(count-1)*.5f)*.31f);
                    p.Manual=true;
                    if(!animated) p.Step(e.poster);
                    players.Add(p);
                }
                var ms=new List<float>();var dc=new List<float>();var gpu=new List<float>();
                ulong previous=0;
                for(int f=-32;f<120;f++)
                {
                    // Advance once per measured frame, up to the final visible pose.
                    if(animated && f>=0)
                        foreach(var p in players) p.Step(e.life/121f);
                    view.Render();
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                    if(f<0)continue;
                    ms.Add(Time.unscaledDeltaTime*1000f);
                    if(draw.Valid && draw.LastValue>0) dc.Add(draw.LastValue);
                    if(FrameTimingManager.GetLatestTimings(1,timings)>0 && timings[0].gpuFrameTime>0 &&
                       timings[0].frameStartTimestamp!=previous)
                    {
                        gpu.Add((float)timings[0].gpuFrameTime);
                        previous=timings[0].frameStartTimestamp;
                    }
                }
                result.samples.Add(new Run{copies=count,animated=animated,frameCount=ms.Count,frameMedianMs=Quantile(ms,.5f),
                    frameP95Ms=Quantile(ms,.95f),drawCallsMedian=Quantile(dc,.5f),gpuMedianMs=Quantile(gpu,.5f),
                    gpuP95Ms=Quantile(gpu,.95f),availableGpuFrames=gpu.Count});
                if(count==0) blank=Read(rt,null);
                if(count==1 && !animated)
                {
                    var image=Read(rt,Path.Combine(folder,result.screen));
                    for(int j=0;j<image.Length;j++)
                    {
                        var a=image[j];var b=blank[j];
                        if(Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)>22)result.litPixels++;
                        if(a.r>245 && a.b>245 && a.g<12)result.magentaPixels++;
                    }
                }
                foreach(var p in players) VfxForgePool.Stop(p);
            }
            result.result=(!e.flow || (result.testedSockets && result.boundOK)) && result.cancelled && result.reused && result.finished && result.litPixels>200 &&
                result.magentaPixels<Math.Max(200,result.litPixels/4) ? "passed":"failed";
            report.effects.Add(result);
            File.WriteAllText(Path.Combine(folder,"player.json"),JsonUtility.ToJson(report,true));
        }
        draw.Dispose();
        // Optional clean-player replay. Keep readbacks out of the timing loop.
        int frames=Array.IndexOf(args,"-proofReplay");
        if(frames>=0 && frames+1<args.Length)
        {
            var ids=args[frames+1].Split(',');
            foreach(var e in effects.Where(x=>ids.Contains(x.id)))
            {
                SetView(e);
                var dir=Path.Combine(folder,"replay",e.id);
                Directory.CreateDirectory(dir);
                var player=Play(e);
                player.Manual=true;
                for(int f=0;f<Mathf.CeilToInt(e.life*60);f++)
                {
                    if(f>0)player.Step(1f/60f);
                    view.Render();
                    Read(rt,Path.Combine(dir,f.ToString("D4")+".png"));
                    yield return null;
                }
                if(!player.Done)VfxForgePool.Stop(player);
            }
        }
        view.targetTexture=null;rt.Release();Destroy(rt);
        bool ok=report.effects.Count>0 && report.effects.All(e=>e.result=="passed");
        report.result=ok?"passed":"failed";
        File.WriteAllText(Path.Combine(folder,"player.json"),JsonUtility.ToJson(report,true));
        Application.Quit(ok?0:2);
    }
}
