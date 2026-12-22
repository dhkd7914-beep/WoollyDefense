using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    public static partial class Seq
    {
        // Retarget the end of a two-handed stroke. Each sub-frame starts from the sampled
        // clip, never from the previous solution. No bone translations or sword scaling.
        sealed class BladePlant
        {
            readonly Vector3 target;
            readonly float from, contact, release, fade, grip;
            readonly float restFrom, restAt;
            readonly Vector3 restTip;
            readonly bool settle;
            readonly Arm main, support;
            readonly Transform blade;
            readonly Transform restChest;
            readonly Vector3 tip, bladeAxis;

            // A fallen opponent has no planted attack. Use the wrist's outward direction,
            // so a change of landing position or facing never leaves a stale world target.
            public BladePlant(JToken config,string path,Animator actor,Transform sword,Vector3 tipLocal)
            {
                if (!(config is JObject j) || !actor || !actor.isHuman || !sword)
                    throw new RecipeError(path,"손에 검을 든 휴머노이드와 from, at이 필요하다");
                NeedNum(j,"from",path,true);
                NeedNum(j,"at",path,true);
                restFrom=(float)j["from"];
                restAt=(float)j["at"];
                if (!(restFrom>=0 && restAt>restFrom)) throw new RecipeError(path,"0 ≤ from < at 순으로 둔다");
                bool right=sword.IsChildOf(actor.GetBoneTransform(HumanBodyBones.RightHand));
                if (!right && !sword.IsChildOf(actor.GetBoneTransform(HumanBodyBones.LeftHand)))
                    throw new RecipeError(path,"한 손에 장착한 검이 필요하다");
                main=right?new Arm(actor,HumanBodyBones.RightUpperArm,HumanBodyBones.RightLowerArm,HumanBodyBones.RightHand)
                          :new Arm(actor,HumanBodyBones.LeftUpperArm,HumanBodyBones.LeftLowerArm,HumanBodyBones.LeftHand);
                restChest=actor.GetBoneTransform(HumanBodyBones.Chest) ?? actor.GetBoneTransform(HumanBodyBones.Hips);
                blade=sword;
                tip=tipLocal;
                settle=true;
            }

            public BladePlant(JToken config, string path, Animator actor, Transform sword, Vector3 hiltLocal, Vector3 tipLocal)
            {
                if (!(config is JObject j)) throw new RecipeError(path,"검끝을 고정할 from, at, tip이 필요하다");
                foreach(var name in new[]{"from","at"}) NeedNum(j,name,path,true);
                foreach(var name in new[]{"release","fade","grip"}) NeedNum(j,name,path,false);
                if (!(j["tip"] is JArray dest) || dest.Count!=3 || !IsNum(dest[0]) || !IsNum(dest[1]) || !IsNum(dest[2]))
                    throw new RecipeError(path+".tip","검끝 위치 [x,y,z]가 필요하다");
                from=(float)j["from"];
                contact=(float)j["at"];
                release=(float?)j["release"] ?? float.MaxValue;
                fade=(float?)j["fade"] ?? .2f;
                grip=(float?)j["grip"] ?? 0f;
                if (grip<0) throw new RecipeError(path+".grip","양손 간격은 0 이상이어야 한다");
                if (!(from>=0 && from<contact && contact<=release && fade>0))
                    throw new RecipeError(path,"0 ≤ from < at ≤ release, fade는 양수여야 한다");
                if (j["rest"] != null)
                {
                    if (!(j["rest"] is JObject rest) || !(rest["tip"] is JArray end)
                        || end.Count!=3 || !IsNum(end[0]) || !IsNum(end[1]) || !IsNum(end[2]))
                        throw new RecipeError(path+".rest","손목을 눕힐 from, at, tip [x,y,z]가 필요하다");
                    NeedNum(rest,"from",path+".rest",true);
                    NeedNum(rest,"at",path+".rest",true);
                    restFrom=(float)rest["from"];
                    restAt=(float)rest["at"];
                    if (!(restFrom>=release+fade && restAt>restFrom))
                        throw new RecipeError(path+".rest","칼을 뽑은 후 from < at 순으로 둔다");
                    restTip=ToV3(end);
                    settle=true;
                }
                if(!actor || !actor.isHuman || !sword) throw new RecipeError(path,"손에 검을 붙인 사람형 몸이 필요하다");
                target=new Vector3((float)dest[0],(float)dest[1],(float)dest[2]);
                blade=sword;
                tip=tipLocal;
                bladeAxis=tipLocal-hiltLocal;
                var right=new Arm(actor,HumanBodyBones.RightUpperArm,HumanBodyBones.RightLowerArm,HumanBodyBones.RightHand);
                var left=new Arm(actor,HumanBodyBones.LeftUpperArm,HumanBodyBones.LeftLowerArm,HumanBodyBones.LeftHand);
                main=blade.IsChildOf(right.hand) ? right : left;
                support=main==right ? left : right;
                if(!blade.IsChildOf(main.hand)) throw new RecipeError(path,"검은 손뼈의 자식이어야 한다");
                if (grip>0)
                {
                    main.BindFingers(actor,main==right?"Right":"Left");
                    support.BindFingers(actor,main==right?"Left":"Right");
                }
            }

            public void Apply(float t)
            {
                if(!restChest) Plant(t);
                if (settle && t>=restFrom)
                {
                    // Once the off-hand lets go, let the sword fall flat around the wrist.
                    var wrist=main.hand;
                    Vector3 ray=restTip-wrist.position;
                    if(restChest)
                    {
                        var arm=Vector3.ProjectOnPlane(wrist.position-restChest.position,Vector3.up).normalized;
                        var sword=blade.TransformPoint(tip)-wrist.position;
                        var side=Vector3.ProjectOnPlane(sword.normalized,Vector3.up);
                        var dir=(arm+.61f*side).normalized;
                        float dy=Mathf.Clamp(.052f-wrist.position.y,-.88f*sword.magnitude,.12f);
                        ray=dir*Mathf.Sqrt(Mathf.Max(.00001f,sword.sqrMagnitude-dy*dy))+Vector3.up*dy;
                    }
                    if(ray.sqrMagnitude<1e-6f) return;
                    var turnToFloor=Quaternion.FromToRotation(blade.TransformPoint(tip)-wrist.position,ray);
                    Vector3 flat=Vector3.ProjectOnPlane(turnToFloor*blade.right,ray);
                    var up=Vector3.ProjectOnPlane(Vector3.up,ray);
                    if (up.sqrMagnitude>1e-5f && flat.sqrMagnitude>1e-5f)
                        turnToFloor=Quaternion.FromToRotation(flat,Vector3.Dot(flat,up)<0 ? -up : up)*turnToFloor;
                    float fall=Mathf.SmoothStep(0,1,Mathf.InverseLerp(restFrom,restAt,t));
                    wrist.rotation=Quaternion.Slerp(Quaternion.identity,turnToFloor,fall)*wrist.rotation;
                    return;
                }
                if(grip<=0) return;
                // Grip distances are measured through the bent fingers, not the wrist pivots.
                var axis=blade.TransformVector(bladeAxis).normalized;
                var goal=main.Fist()-axis*grip;
                var offset=support.Fist()-support.hand.position;
                var turn=Quaternion.identity;
                if(offset.sqrMagnitude>1e-6f)
                {
                    var reachable=support.Reachable(goal,offset.magnitude);
                    turn=Quaternion.RotateTowards(turn,Quaternion.FromToRotation(offset,-reachable),35f);
                }
                support.Place(goal-turn*offset,turn);
            }

            void Plant(float t)
            {
                if (t<=from || t>=release+fade) return;
                float w=Mathf.SmoothStep(0,1,Mathf.InverseLerp(from,contact,t));
                if (t>release) w*=1-Mathf.SmoothStep(0,1,(t-release)/fade);
                Vector3 root=main.hand.position;
                Vector3 lever=blade.TransformPoint(tip)-root;
                if (lever.sqrMagnitude<1e-7f) return;
                // Find a wrist on the sword-length sphere about the desired point.
                // Limit its polar angle to the sphere reachable by the main arm.
                var wristRay=main.Reachable(target,lever.magnitude);
                var full=Quaternion.FromToRotation(lever,-wristRay);
                var turn=Quaternion.Slerp(Quaternion.identity,full,w);
                var wrist=Vector3.Lerp(root,target+wristRay,w);
                // Move both fists as a rigid pair, preserving the authored grip.
                var other=wrist+turn*(support.hand.position-root);
                main.Place(wrist,turn);
                support.Place(other,turn);
            }

            sealed class Arm
            {
                public readonly Transform hand;
                readonly Transform upper,lower;
                readonly Transform[] fingers=new Transform[8];
                int count;
                public void BindFingers(Animator actor, string side)
                {
                    foreach(var finger in new[]{"Index","Middle","Ring","Little"})
                    foreach(var joint in new[]{"Proximal","Intermediate"})
                    {
                        var jointBone=(HumanBodyBones)System.Enum.Parse(typeof(HumanBodyBones),side+finger+joint);
                        var bone=actor.GetBoneTransform(jointBone);
                        if (bone) fingers[count++]=bone;
                    }
                }
                public Vector3 Fist()
                {
                    if(count==0) return hand.position;
                    Vector3 p=Vector3.zero;
                    for(int i=0;i<count;i++) p+=fingers[i].position;
                    return p/count;
                }
                public Arm(Animator actor, HumanBodyBones u, HumanBodyBones l, HumanBodyBones h)
                {
                    upper=actor.GetBoneTransform(u);
                    lower=actor.GetBoneTransform(l);
                    hand=actor.GetBoneTransform(h);
                }
                float A => Vector3.Distance(upper.position,lower.position);
                float B => Vector3.Distance(lower.position,hand.position);
                public Vector3 Reachable(Vector3 center,float radius)
                {
                    var axis=upper.position-center;
                    float d=axis.magnitude;
                    var ray=(hand.position-center).normalized;
                    if (d<1e-5f || ray.sqrMagnitude<.5f) return (hand.position-upper.position).normalized*radius;
                    float max=A+B-.001f;
                    float angle=Mathf.Acos(Mathf.Clamp((d*d+radius*radius-max*max)/(2*d*radius),-1f,1f));
                    return radius*Vector3.RotateTowards(axis/d,ray,angle,0);
                }
                public void Place(Vector3 goal, Quaternion turn)
                {
                    var a=upper.position;
                    var b=lower.position;
                    var c=hand.position;
                    var finalRotation=turn*hand.rotation;
                    float u=A, v=B;
                    Vector3 axis=(goal-a).normalized;
                    if (u<1e-5f || v<1e-5f || axis.sqrMagnitude<.5f) return;
                    float span=Mathf.Clamp((goal-a).magnitude,Mathf.Abs(u-v)+.0001f,u+v-.0001f);
                    // Keep the current elbow plane instead of choosing a fixed world-up pole.
                    var bend=Vector3.ProjectOnPlane(b-a,c-a);
                    bend=Quaternion.FromToRotation(c-a,axis)*bend;
                    if (bend.sqrMagnitude<1e-8f) bend=Vector3.ProjectOnPlane(Vector3.down,axis);
                    if (bend.sqrMagnitude<1e-8f) bend=Vector3.ProjectOnPlane(Vector3.right,axis);
                    float reach=(u*u+span*span-v*v)/(2*span);
                    var elbow=axis*reach+bend.normalized*Mathf.Sqrt(Mathf.Max(0,u*u-reach*reach));
                    upper.rotation=Quaternion.FromToRotation(b-a,elbow)*upper.rotation;
                    lower.rotation=Quaternion.FromToRotation(hand.position-lower.position,axis*span-elbow)*lower.rotation;
                    hand.rotation=finalRotation;
                }
            }
        }
    }
}
