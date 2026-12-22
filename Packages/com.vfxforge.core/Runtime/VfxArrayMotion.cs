using System;
using UnityEngine;

namespace VfxForge
{
    /// A baked radial array. Each layer owns its stream of vertices and its own envelope.
    /// Positions are local to the spawn transform. Angles are measured from +Y towards +X.
    public sealed class VfxArrayMotion : VfxArticulated
    {
        [Serializable]
        public struct Pose
        {
            public float time, x, y, heading, span, radius, tilt, yaw;
            public static Pose At(Pose[] poses, float t)
            {
                if (t <= poses[0].time) return poses[0];
                for (int i=1;i<poses.Length;i++)
                {
                    var b=poses[i];
                    if (t>b.time) continue;
                    var a=poses[i-1];
                    float f=VfxArrayLayout.Ease(t,a.time,b.time);
                    return new Pose {
                        time=t, x=Mathf.Lerp(a.x,b.x,f), y=Mathf.Lerp(a.y,b.y,f),
                        heading=Mathf.Lerp(a.heading,b.heading,f), span=Mathf.Lerp(a.span,b.span,f),
                        radius=Mathf.Lerp(a.radius,b.radius,f), tilt=Mathf.Lerp(a.tilt,b.tilt,f),
                        yaw=Mathf.Lerp(a.yaw,b.yaw,f)
                    };
                }
                return poses[poses.Length-1];
            }
        }

        [Serializable]
        public sealed class Row
        {
            public bool mirror;
            public int count;
            public float start, rise, fall, end, stagger, pulse;
            public float front, width, length, taper, arch, twist, style;
            public Pose[] keys;
            public MeshRenderer[] parts;
        }
        public float life;
        public Row[] rows;
        public override float DefaultLife => life;
        static readonly int Property = Shader.PropertyToID("_Pinion");
        static readonly int SampleId = Shader.PropertyToID("_ArrayCell");
        MaterialPropertyBlock block;

        public override void Sample(float seconds)
        {
            if (block==null) block=new MaterialPropertyBlock();
            foreach (var row in rows)
            {
                var layout=new VfxArrayLayout(row.count,row.mirror);
                for (int i=0; i<layout.Count; i++)
                {
                    float u=layout.U(i), local=seconds-layout.Offset(i,row.stagger);
                    float a=layout.Reveal(i,seconds,row.start,row.rise,row.stagger,row.stagger)
                        * (1-VfxArrayLayout.Ease(local,row.fall,row.end));
                    var k=Pose.At(row.keys,local);
                    bool visible=a>.002f && k.radius>.001f;
                    float pulse=1-VfxArrayLayout.Ease(Mathf.Abs(local-row.pulse),0,.105f);
                    float angle=k.heading+k.span*(layout.Cell(i)-.5f);
                    float stretch=row.length + row.taper*(u-.5f) + row.arch*(4*u*(1-u));
                    // Chord fit keeps adjacent pleats joined when the angle changes.
                    float reach=k.radius*Mathf.Max(.01f,stretch);
                    float width=reach*row.width*Mathf.Tan(.5f*Mathf.Deg2Rad*k.span/layout.Count);
                    for (int side=0;side<layout.Sides;side++)
                    {
                        var r=row.parts[layout.Index(side,i)];
                        r.enabled=visible;
                        if (!visible) continue;
                        int sign=layout.Sign(side);
                        var tr=r.transform;
                        tr.localPosition=new Vector3(sign*k.x,k.y,row.front-.0015f*i);
                        tr.localRotation=Quaternion.Euler(k.tilt,sign*k.yaw,0) *
                            Quaternion.AngleAxis(-sign*angle,Vector3.forward) *
                            Quaternion.AngleAxis(sign*row.twist*(u-.5f),Vector3.up);
                        tr.localScale=new Vector3(width,reach,Mathf.Min(width,reach*.08f));
                        block.SetVector(Property,new Vector4(seconds,a,pulse,row.style));
                        block.SetVector(SampleId,new Vector4(i,1f/layout.Count,sign,u));
                        r.SetPropertyBlock(block);
                    }
                }
            }
        }
    }
}
