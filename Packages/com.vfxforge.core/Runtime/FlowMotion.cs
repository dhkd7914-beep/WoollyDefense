using System;
using UnityEngine;
using Object=UnityEngine.Object;

namespace VfxForge
{
    [DisallowMultipleComponent]
    public sealed class FlowMotion : VfxArticulated, IVfxBladePose
    {
        public FlowScore score=new FlowScore();
        public FlowTrace recording=new FlowTrace();
        public MeshFilter skin;
        public MeshRenderer surface;
        public override float DefaultLife=>score.end;
        public override float LifeFor(in VfxPlayback p)=>DefaultLife+(p.ContactTime??score.impact)-score.impact;
        static readonly int Age=Shader.PropertyToID("_Age");
        static readonly int Flash=Shader.PropertyToID("_Flash");
        float contactWall=float.NaN;
        public float FlashLevel {get;private set;}
        FlowPath path;
        FlowSurface sheet;
        Mesh generated, poster;
        MaterialPropertyBlock block;
        VfxBladeBinding? sockets;
        public FlowSurface Geometry=>sheet;
        public FlowPath Path=>path;
        public float LastTime { get; private set; }
        public bool Bound=>sockets.HasValue;

        public override void BindForPlayback(in VfxPlayback p,in VfxFlight f)
        {
            contactWall=float.NaN;
            sockets=p.Blade;
            sockets?.Validate();
            path=new FlowPath(recording,score,p.ContactTime,p.AxisDegrees,sockets.HasValue);
            if (sockets.HasValue) RetrackBlade(0);
        }
        public void RetrackBlade(float localSeconds)
        {
            if(!sockets.HasValue) return;
            var b=sockets.Value;
            if(!b.Weapon || !b.Grip || !b.Pivot || !b.Weapon.IsChildOf(b.Grip))
            {
                if(surface)surface.enabled=false;
                return;
            }
            path.Push(localSeconds,FlowPose.Read(transform,b));
            Draw(localSeconds);
        }
        public override void Sample(float seconds)
        {
            // With live sockets the actor is posed after the previous step. Rendering here
            // would bake the previous hand into this frame, including at detachment.
            if (sockets.HasValue) return;
            if(path==null)path=new FlowPath(recording,score);
            Draw(seconds);
        }
        void Draw(float seconds)
        {
            LastTime=seconds;
            if (sheet==null) sheet=new FlowSurface();
            if (generated==null)
            {
                poster=skin.sharedMesh;
                generated=new Mesh {name="Flow live",hideFlags=HideFlags.DontSave};
                generated.MarkDynamic();
                skin.sharedMesh=generated;
            }
            if (block==null) block=new MaterialPropertyBlock();
            sheet.Draw(path,score,seconds);
            sheet.Upload(generated);
            surface.enabled=seconds<path.Life;
            surface.GetPropertyBlock(block);
            block.SetFloat(Age,path.ToAuthored(seconds));
            FlashLevel=score.Flash(path.ToAuthored(seconds));
            block.SetFloat(Flash,FlashLevel);
            surface.SetPropertyBlock(block);
        }
        // A held contact freezes only the blade and geometry. Light still dies on the
        // presentation clock. The host can supply this explicitly after Retrack.
        public void Expose(float wall)
        {
            if(path==null || block==null)return;
            if(LastTime<path.Hit-.00001f){contactWall=float.NaN;return;}
            if(float.IsNaN(contactWall) || wall<contactWall)contactWall=wall;
            FlashLevel=score.Flash(score.impact+Mathf.Max(LastTime-path.Hit,wall-contactWall));
            block.SetFloat(Flash,FlashLevel);
            surface.SetPropertyBlock(block);
        }
        public override void ReleasePlayback()
        {
            path=null;
            sockets=null;
            LastTime=FlashLevel=0;
            contactWall=float.NaN;
            if(surface) {surface.SetPropertyBlock(null); surface.enabled=false;}
        }
        void OnDestroy()
        {
            if (!generated) return;
            if(skin && skin.sharedMesh==generated)skin.sharedMesh=poster;
            if(Application.isPlaying) Object.Destroy(generated); else Object.DestroyImmediate(generated);
        }
    }
}
