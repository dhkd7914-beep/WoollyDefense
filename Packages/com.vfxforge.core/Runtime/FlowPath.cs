using System;
using UnityEngine;

namespace VfxForge
{
    [Serializable]
    public struct FlowPose
    {
        public Vector3 hilt, tip, pivot;
        public FlowPose(Vector3 h, Vector3 t, Vector3 p) { hilt=h; tip=t; pivot=p; }

        public static FlowPose Mix(FlowPose a, FlowPose b, float u)
        {
            // A straight interpolation of the two tips shortens the sword at fast turns.
            if(u<=0)return a;
            if(u>=1)return b;
            Vector3 h=Vector3.Lerp(a.hilt,b.hilt,u);
            return new FlowPose(h,h+Vector3.Slerp(a.tip-a.hilt,b.tip-b.hilt,u),Vector3.Lerp(a.pivot,b.pivot,u));
        }

        public static FlowPose Read(Transform local, in VfxBladeBinding b)
        {
            return new FlowPose(local.InverseTransformPoint(b.Weapon.TransformPoint(b.Hilt)),
                local.InverseTransformPoint(b.Weapon.TransformPoint(b.Tip)),
                local.InverseTransformPoint(b.Pivot.position));
        }
    }

    [Serializable]
    public sealed class FlowTrace
    {
        public float hz=60;
        public FlowPose[] poses=Array.Empty<FlowPose>();
        public float End => (poses.Length-1)/hz;
        public void Validate()
        {
            if (!(hz>=1 && hz<=960) || poses==null || poses.Length<2)
                throw new ArgumentException("Empty weapon recording.");
            foreach(var p in poses)
                if (!((p.hilt-p.tip).sqrMagnitude>1e-6f) ||
                    !(p.hilt.sqrMagnitude+p.tip.sqrMagnitude+p.pivot.sqrMagnitude<1e10f))
                    throw new ArgumentException("Invalid weapon sample.");
        }
        public FlowPose At(float seconds)
        {
            float i=Mathf.Clamp(seconds*hz,0,poses.Length-1);
            int j=(int)i;
            if (j==poses.Length-1) return poses[j];
            return FlowPose.Mix(poses[j],poses[j+1],i-j);
        }
    }

    public enum FlowPhase { Contact, Follow, Release, Free, Return, Strike, Dissolve }

    [Serializable]
    public sealed class FlowScore
    {
        public float touch=.18f, release=.49f, rejoin=1.32f, impact=1.6f, end=2.35f;
        public float radius=1.28f, altitude=1f, width=.28f, memory=.27f, angle, lean=1;
        public float strikeFraction=.87f, freeWake=1, impactLight=1;
        public int wakeSheets=4;
        public float Flash(float t)=>t<impact-.00001f?0:impactLight*(1-FlowPath.Ramp(0,.083f,t-impact));
        public FlowLoft[] layers=Array.Empty<FlowLoft>();
        public Vector3[] runoff=Array.Empty<Vector3>();
        public float runoffDuration=.48f, runoffSize=.49f;
        // Local coordinates at release. X is across the actor, Y is relative to the hips,
        // Z is forwards. The first knot is supplied by the real blade.
        public Vector3[] orbit = {
            new Vector3(-.93f,.42f,.12f), new Vector3(-1.06f,-.45f,.38f),
            new Vector3(-.84f,-.64f,-.37f), new Vector3(-.28f,.27f,-.98f),
            new Vector3(.48f,1.13f,-.84f), new Vector3(1.03f,1.27f,-.18f),
            new Vector3(1.14f,.7f,.42f), new Vector3(.86f,-.15f,.82f),
            new Vector3(.49f,-.54f,.89f)
        };
        public void Validate()
        {
            if (!(0<=touch && touch<release && release<rejoin && rejoin<impact && impact<end && end<=60))
                throw new ArgumentException("Expected 0 ≤ touch < release < rejoin < impact < end ≤ 60.");
            if (!(radius>.01f && radius<50 && altitude>.01f && altitude<50 && width>.001f && width<8 &&
                memory>=.025f && memory<3 && Mathf.Abs(angle)<=3600 && Mathf.Abs(lean)<=4 && freeWake>=0 && freeWake<=1 &&
                impactLight>=0 && impactLight<=1 && wakeSheets>=1 && wakeSheets<=4))
                throw new ArgumentException("Invalid water dimensions or history length.");
            if (orbit==null || orbit.Length<2 || orbit.Length>96)
                throw new ArgumentException("A free path needs 2 to 96 local points.");
            foreach (var v in orbit) if (!(v.sqrMagnitude<10000)) throw new ArgumentException("Invalid local path point.");
            if(layers==null || layers.Length>8)throw new ArgumentException("At most eight sweeps per prefab.");
            if(runoff==null || runoff.Length==1 || runoff.Length>96 || !(runoffSize>0 && runoffSize<10 &&
                runoffDuration>.035f && runoffDuration<=60) || (runoff.Length!=0 && runoffDuration>end-impact+.0001f))
                throw new ArgumentException("Invalid post-contact path.");
            foreach(var v in runoff)if(!(v.sqrMagnitude<10000))throw new ArgumentException("Invalid runoff point.");
            foreach(var layer in layers)
            {
                if(layer==null) throw new ArgumentException("Missing sweep.");
                layer.Validate();
            }
        }
        public FlowPhase Phase(float t)
        {
            if (t<touch) return FlowPhase.Contact;
            if (t<release) return FlowPhase.Follow;
            float u=(t-release)/(rejoin-release);
            if (u<.14f) return FlowPhase.Release;
            if (u<FlowPath.Recall) return FlowPhase.Free;
            if (t<rejoin) return FlowPhase.Return;
            return t<impact ? FlowPhase.Strike : FlowPhase.Dissolve;
        }
    }

    /// Query by absolute local seconds. The leading edge detaches from its release pose.
    /// Short-lived live samples are interpolated separately from the immutable baked take.
    public sealed class FlowPath
    {
        public const float Recall=.79f;
        readonly FlowTrace trace;
        readonly FlowScore score;
        readonly Quaternion frame;
        readonly float[] times;
        readonly FlowPose[] live;
        int count;
        bool locked;
        FlowPose released;
        public readonly float Hit, Yaw;
        public float Life => score.end+Hit-score.impact;

        public FlowPath(FlowTrace poses,FlowScore s,float? impact=null,float? yaw=null,bool bind=false)
        {
            s.Validate(); poses.Validate();
            score=s; trace=poses; Hit=impact??s.impact; Yaw=yaw??s.angle;
            if (!(Hit>0 && Hit<=60 && Mathf.Abs(Yaw)<=3600)) throw new ArgumentException("Invalid flow time or axis.");
            frame=Quaternion.Euler(0,Yaw,0);
            if(bind)
            {
                int cap=Mathf.CeilToInt(Life*300)+8;
                times=new float[cap]; live=new FlowPose[cap];
            }
        }
        public float ToAuthored(float t)
        {
            // The sequence clock accumulates 1/60 s. Keep its rounding residue from
            // extending the pre-contact phase through a whole hit stop.
            if(Mathf.Abs(t-Hit)<.00001f) return score.impact;
            return t<Hit ? t*score.impact/Hit : score.impact+(t-Hit);
        }
        public float ToLocal(float t) => t<score.impact ? t*Hit/score.impact : t+Hit-score.impact;
        public void Push(float t, FlowPose pose)
        {
            if(live==null)throw new InvalidOperationException("Blade input is not enabled.");
            if(count>0 && t<times[count-1]-.00001f)
                throw new ArgumentException("Rebind the weapon before rewinding a live capture.");
            if(count>0 && (t-times[count-1])<.00001f) count--;
            if(count>=live.Length)
            {
                // Retain the latest half at exceptionally high sampling rates.
                int keep=count/2;
                Array.Copy(times,count-keep,times,0,keep);
                Array.Copy(live,count-keep,live,0,keep);
                count=keep;
            }
            times[count]=t; live[count++]=pose;
            if(!locked && t>=ToLocal(score.release))
            {
                released=Pose(ToLocal(score.release)); locked=true;
            }
        }
        public FlowPose Pose(float t)
        {
            if(count==0) return trace.At(ToAuthored(t));
            if(t<=times[0]) return live[0];
            if(t>=times[count-1]) return live[count-1];
            int a=0,b=count-1;
            while(b-a>1)
            {
                int m=(a+b)>>1;
                if(times[m]<=t) a=m; else b=m;
            }
            return FlowPose.Mix(live[a],live[b],(t-times[a])/(times[b]-times[a]));
        }

        public static float Ramp(float a,float b,float value)
        {
            float u=Mathf.Clamp01((value-a)/(b-a));
            return u*u*(3-2*u);
        }
        public static Vector3 Cubic(Vector3 a,Vector3 b,Vector3 c,Vector3 d,float u)
            => b+(.5f*u)*((c-a)+u*((2*a-5*b+4*c-d)+u*(3*(b-c)+d-a)));

        public Vector3 After(Vector3 contact,float progress)
        {
            var p=score.runoff;
            if(p.Length==0)return contact;
            Vector3 Get(int j)=>j<1 ? Vector3.zero : p[Mathf.Min(j,p.Length)-1];
            float q=Mathf.Clamp01(progress)*p.Length;
            int i=(int)q;
            return contact+frame*Cubic(Get(i-1),Get(i),Get(i+1),Get(i+2),q-i);
        }

        Vector3 Knot(int i,FlowPose origin)
        {
            if(i<=0) return origin.tip;
            Vector3 p=score.orbit[Mathf.Min(i,score.orbit.Length)-1];
            p=new Vector3(score.lean*p.x*score.radius,p.y*score.altitude,p.z*score.radius);
            return origin.pivot+frame*p;
        }
        public Vector3 Head(float t)
        {
            float beat=ToAuthored(t);
            FlowPose now=Pose(t);
            if(beat<=score.touch) return Vector3.Lerp(now.hilt,now.tip,Ramp(0,score.touch,beat));
            if(beat<=score.release || beat>=score.rejoin) return now.tip;
            FlowPose origin=locked?released:Pose(ToLocal(score.release));
            float u=(beat-score.release)/(score.rejoin-score.release);
            float k=u*score.orbit.Length;
            int i=Mathf.FloorToInt(k);
            Vector3 detached=Cubic(Knot(i-1,origin),Knot(i,origin),Knot(i+1,origin),Knot(i+2,origin),k-i);
            return Vector3.Lerp(detached,now.tip,Ramp(Recall,1,u));
        }
    }
}
