using System;
using UnityEngine;
namespace VfxForge
{
    public sealed class CombustionMotion : ElementFrames
    {
        public MeshRenderer volume,floor;
        public override float DefaultLife=>base.DefaultLife+.3f;
        public bool plume;
        public int width=172,height=230,depth=172;
        public float[] energy;
        [Range(.1f,3f)] public float heat=1;
        [Range(.2f,2f)] public float smoke=1;
        Texture3D field;
        MaterialPropertyBlock props;

        public override void Sample(float t)
        {
            if(!volume || frames==null || frames.Length==0)return;
            // Fire_01 starts with a spherical emitter. Let it develop off camera,
            // then reveal the turbulent front from the ground up over 170 ms.
            float progress=Mathf.Clamp01((t-delay)*fps/frames.Length);
            int frame=plume ? Frame(t+(1-progress)*.36f) : Frame(t);
            if(!field)
            {
                field=new Texture3D(width,height,depth,UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                    UnityEngine.Experimental.Rendering.TextureCreationFlags.None)
                    {name="Combustion · local volume",hideFlags=HideFlags.DontSave,
                     filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                current=-1;
            }
            if(current!=frame)
            {
                int bytes=Unpack(frames[frame].bytes,ref decoded);
                if(bytes!=width*height*depth*4)throw new InvalidOperationException("Inconsistent volume");
                field.SetPixelData(decoded,0);
                field.Apply(false,false);
                current=frame;
            }
            props??=new MaterialPropertyBlock();
            props.SetTexture("_Grid",field);
            float fade=plume ? Mathf.Clamp01((t-delay)/.17f) :
                1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.84f,1f,frame/(frames.Length-1f)));
            float e=energy!=null && frame<energy.Length?energy[frame]:0;
            props.SetVector("_Phase",new Vector4(t,heat,smoke,fade));
            props.SetFloat("_Ignition",plume?fade:1);
            props.SetFloat("_Energy",e*fade);
            volume.enabled=t>=delay && t<DefaultLife;
            volume.SetPropertyBlock(props);
            if(floor) floor.SetPropertyBlock(props);
        }
        void OnDestroy()=>DisposeObject(field);
    }
}
