using System;
using VfxForge;
using UnityEngine;
using Object=UnityEngine.Object;

// Present only when the verified package contains FlowMotion. No character or source animation.
public static class FlowProof
{
    static Transform Point(string name,Transform parent)
    {
        var t=new GameObject(name).transform;
        t.SetParent(parent,false);
        return t;
    }
    public static void Check(ArtProbe.Entry entry,ArtProbe.Result result)
    {
        var input=entry.source.GetComponent<FlowMotion>();
        if(!input)throw new Exception("Missing flow on "+entry.id);
        var s=input.score;
        var root=Point("Moving weapon proof",null);
        root.SetPositionAndRotation(new Vector3(.38f,.14f,-.51f),Quaternion.Euler(0,27,0));
        Transform hand=Point("Right",root), other=Point("Left",root), pivot=Point("Pivot",root);
        var blade=Point("Blade",hand);
        VfxForgePlayer player=null;
        float rate=.82f,impact=s.impact*.91f;
        try
        {
            var sockets=new VfxBladeBinding{Grip=hand,Weapon=blade,Pivot=pivot,Hilt=Vector3.zero,Tip=Vector3.forward};
            void SetPose(float t)
            {
                var pose=input.recording.At(t);
                var delta=new Vector3(.153f*Mathf.Sin(3.1f*t),.048f*Mathf.Cos(2.7f*t),.091f*Mathf.Sin(5*t));
                pivot.localPosition=pose.pivot+delta;
                hand.localPosition=pose.hilt+delta;
                var dir=pose.tip-pose.hilt;
                blade.localRotation=Quaternion.FromToRotation(Vector3.forward,dir.normalized);
                blade.localScale=new Vector3(1,1,dir.magnitude);
            }
            SetPose(0);
            var wrong=sockets;
            wrong.Grip=other;
            try {wrong.Validate();}
            catch(ArgumentException){result.wrongHandRejected=true;}
            player=VfxForgePool.PlayAt(entry.source,root.position,root.rotation,
                new VfxPlayback{Rate=rate,ContactTime=impact,Blade=sockets,Tail=0});
            player.Manual=true;
            var flow=player.GetComponent<FlowMotion>();
            if(!flow || !flow.Bound)throw new InvalidOperationException("No live weapon");
            const int n=120;
            for(int frame=0;frame<=n;frame++)
            {
                float time=s.impact*frame/n;
                SetPose(time);
                if(frame>0)player.Step(impact/(n*rate));
                player.Retrack();
                if(time<s.touch || (time>s.release && time<s.rejoin))continue;
                Vector3 actual=flow.transform.TransformPoint(flow.Geometry.Edge);
                float gap=Vector3.Distance(actual,blade.TransformPoint(Vector3.forward));
                result.worstBladeMm=Mathf.Max(result.worstBladeMm,gap*1000f);
                result.attachedSamples++;
            }
            result.contactSkewFrames=Mathf.Abs(flow.LastTime-impact)*60f;
            blade.SetParent(other,true);
            player.Retrack();
            result.hiddenOnLoss=!flow.surface.enabled;
            blade.SetParent(hand,true);
            player.Retrack();
            result.liveRecovery=flow.surface.enabled;
            VfxForgePool.Stop(player);
            bool cleared=!flow.Bound && flow.Path==null && !flow.surface.enabled;
            var prev=player;
            player=VfxForgePool.Play(entry.source,Vector3.zero,Vector3.forward);
            player.Manual=true;
            player.Step(s.touch);
            flow=player.GetComponent<FlowMotion>();
            result.cleanRestart=cleared && player==prev && !flow.Bound && flow.surface.enabled &&
                Mathf.Abs(flow.Path.Hit-s.impact)<1e-5f &&
                Vector3.Distance(flow.Geometry.Edge,input.recording.At(s.touch).tip)<.0001f;
            result.boundOK=result.wrongHandRejected && result.attachedSamples>0 && result.worstBladeMm<1f &&
                result.contactSkewFrames<.01f && result.hiddenOnLoss && result.liveRecovery && result.cleanRestart;
        }
        finally
        {
            if(player && !player.Done)VfxForgePool.Stop(player);
            Object.Destroy(root.gameObject);
        }
    }
}
