using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    public sealed class FlowObservation
    {
        public float scene,wall,gap,clockError,tipError,crest,flash;
        public string phase,id;
        public static FlowObservation Read(FlowMotion motion,float scene,float wall)
        {
            var path=motion.Path;
            var geom=motion.Geometry;
            var pose=path.Pose(motion.LastTime);
            // First row of the rendered wake. Its centre is the leading vertex.
            Vector3 p=geom.vertices[5];
            var closest=Seq.SegSeg(p,p,pose.hilt,pose.tip);
            return new FlowObservation{scene=scene,wall=wall,id=motion.name,
                flash=motion.FlashLevel,gap=(p-closest.b).magnitude,tipError=(p-pose.tip).magnitude,
                clockError=motion.LastTime-scene,crest=p.y,
                phase=motion.score.Phase(path.ToAuthored(motion.LastTime)).ToString()};
        }
    }

    [Serializable]
    public sealed class FlowRecorder
    {
        public FlowTrace trace;
        public float nearest, gap, fraction, speed;
        public static FlowRecorder Record(JObject scene,string actor,string hand,int index,string target,float from,float to)
        {
            if (actor==target || string.IsNullOrWhiteSpace(actor) || string.IsNullOrWhiteSpace(target) ||
                (hand!="right" && hand!="left") || !(from>=0 && to>from) || index<0)
                throw new RecipeError("flow","다른 두 배우, 무기를 쥔 손과 유효한 타격 구간을 지정한다");
            var clean=(JObject)scene.DeepClone();
            foreach(string k in new[]{"stage","cams","fx","review","shake","hitstop","slow","signal","castHands","ghost","body","flowCheck"})
                clean.Remove(k);
            foreach(JObject a in clean["actors"])
            {
                foreach(string k in new[]{"mat","bladeMat","bladeLight","set"})a.Remove(k);
                a["trailMin"]=1e8;
            }
            clean["size"]=new JArray(96,54);
            var motion=new List<FlowPose>();
            var torsos=new List<(Vector3 hips,Vector3 chest)>();
            Seq.Render(clean,"flow-probe",new SeqOptions {onFlowPose=(t,id,rig,hips,chest)=>
            {
                if(id==target) torsos.Add((hips,chest));
                if(id!=actor) return;
                if(!rig.IsHuman || index>=rig.Blades.Length)
                    throw new RecipeError("flow.index","해당 무기를 찾을 수 없다");
                var grip=rig.Animator.GetBoneTransform(hand=="left"?HumanBodyBones.LeftHand:HumanBodyBones.RightHand);
                var b=rig.Blades[index];
                if(!grip || !b.t || !b.t.IsChildOf(grip))throw new RecipeError("flow.hand","선택한 손과 실제 무기가 다르다");
                if(Mathf.Abs(motion.Count/60f-t)>.001f)throw new RecipeError("flow.probe","일정한 시각 표본이 필요하다");
                motion.Add(new FlowPose(b.t.TransformPoint(b.hilt),b.t.TransformPoint(b.tip),hips));
            }});
            if (motion.Count<2 || motion.Count!=torsos.Count)
                throw new RecipeError("flow.target","배우나 표적의 자세 기록이 부족하다");
            var result=Pick(motion.ToArray(),torsos,from,to);
            result.trace=new FlowTrace {poses=motion.ToArray()};
            return result;
        }

        public static FlowRecorder Pick(FlowPose[] motion,IList<(Vector3 hips,Vector3 chest)> torsos,float from,float to)
        {
            if(motion.Length!=torsos.Count) throw new ArgumentException("Different pose and torso sample counts.");
            float best=float.MaxValue;
            var result=new FlowRecorder();
            for(int i=1;i<motion.Length;i++)
            {
                var prev=motion[i-1]; var next=motion[i];
                float speed=(next.tip-prev.tip).magnitude*60;
                for(int j=1;j<=8;j++)
                {
                    float u=j/8f, t=(i-1+u)/60;
                    if(t<from || t>to)continue;
                    var p=FlowPose.Mix(prev,next,u);
                    var hip=Vector3.Lerp(torsos[i-1].hips,torsos[i].hips,u);
                    var chest=Vector3.Lerp(torsos[i-1].chest,torsos[i].chest,u);
                    var (a,b)=Seq.SegSeg(p.hilt,p.tip,hip,chest);
                    float frac=Vector3.Dot(a-p.hilt,p.tip-p.hilt)/Mathf.Max(.000001f,(p.tip-p.hilt).sqrMagnitude);
                    if(frac<.16f || speed<.25f) continue;
                    float d=(a-b).magnitude;
                    if(d>=best)continue;
                    result.nearest=t; result.gap=best=d; result.speed=speed; result.fraction=frac;
                }
            }
            if(best==float.MaxValue)throw new RecipeError("flow.window","지정한 구간에 움직이는 검격이 없다");
            return result;
        }
    }
}
