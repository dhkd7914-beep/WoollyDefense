using System;
using UnityEngine;

namespace VfxForge
{
    // One clock drives the incident source, water, radiance and spray. No integrated
    // state: reverse scrubbing and repeated visits to the impact frame are identical.
    public sealed class QuenchMotion : VfxArticulated
    {
        public const float Contact=1.6f;
        public override float DefaultLife=>6.1f;
        public MeshRenderer flight,burst,sea,lip,sky;
        public QuenchSpray ejecta;
        public TextAsset[] plume,blast,liquid;
        public MeshFilter surface;
        Texture3D fuel,gas;
        int prevFuel=-1,prevGas=-1,prevLiquid=-1;
        MaterialPropertyBlock props;
        Mesh shape,original;
        byte[] packed;
        Vector3[] v,n;
        int[] tris;
        Vector3[] dropPoints,dropNormals;
        int[] dropIndices;
        int[] parents;

        public static int WaterFrame(float t) =>
            Mathf.Clamp(Mathf.RoundToInt(21+(t-Contact)*36.8f),21,132);
        public static Vector3 Head(float t)
        {
            float left=Contact-t;
            return new Vector3(-left*6.38f,.145f+left*(2.85f-.48f*left),1.78f*left);
        }

        void Set(MeshRenderer part) => part.SetPropertyBlock(props);
        void Grid(MeshRenderer part,TextAsset[] frames,int index,ref Texture3D field,ref int prev)
        {
            index=Mathf.Clamp(index,0,frames.Length-1);
            if(!field)
            {
                field=new Texture3D(172,230,172,UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                    UnityEngine.Experimental.Rendering.TextureCreationFlags.None)
                    {name=part.name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontSave};
                prev=-1;
            }
            if(index!=prev)
            {
                int count=ElementFrames.Unpack(frames[index].bytes,ref packed);
                if(count!=172*230*172*4)throw new FormatException("Unexpected combustion grid");
                field.SetPixelData(packed,0);
                field.Apply(false,false);
                prev=index;
            }
            props.SetTexture("_Grid",field);
            Set(part);
        }
        // The FLIP export has a flat border for stitching to the ocean. Its
        // fastest isolated drop reaches that border while still airborne.
        // Preserve its last uncompressed shape and continue its measured flight.
        void CaptureLeadingDrop()
        {
            var bytes=ElementFrames.Unpack(liquid[88].bytes,ref packed);
            WaterImpactMotion.Read(packed,bytes,ref v,ref n,ref tris,out int count,out int size);
            var remap=new int[count];
            int used=0;
            for(int k=0;k<count;k++)
                if(v[k].x < -2.34f && v[k].y>2.1f)remap[k]=++used;
            dropPoints=new Vector3[used];dropNormals=new Vector3[used];
            for(int k=0;k<count;k++)
            {
                int id=remap[k]-1;
                if(id<0)continue;
                dropPoints[id]=v[k];dropNormals[id]=n[k];
            }
            var faces=new System.Collections.Generic.List<int>();
            for(int k=0;k<size;k+=3)
            {
                if(remap[tris[k]]==0||remap[tris[k+1]]==0||remap[tris[k+2]]==0)continue;
                for(int j=0;j<3;j++)faces.Add(remap[tris[k+j]]-1);
            }
            dropIndices=faces.ToArray();
        }
        public static Vector3 DropOffset(int frame)
        {
            // Source cache rate is 44 Hz. The shot clock retimes the whole sequence.
            float step=frame-88;
            float sec=step/44f;
            return new Vector3(-.051f*step,-.068f*step-4.905f*sec*sec,.0305f*step);
        }
        // Find the island rather than deleting by bounds, which can cut holes
        // in the crest directly below a falling drop.
        int Island(int vertex)
        {
            while(parents[vertex]!=vertex)
            {
                parents[vertex]=parents[parents[vertex]];
                vertex=parents[vertex];
            }
            return vertex;
        }
        void ContinueDrop(int frame,ref int nv,ref int ni)
        {
            var offset=DropOffset(frame);
            if(frame<=97)
            {
                if(parents==null||parents.Length<nv)parents=new int[v.Length];
                int peak=-1;
                for(int k=0;k<nv;k++)
                {
                    parents[k]=k;
                    if(Mathf.Abs(v[k].x+2.482f-offset.x)<.122f &&
                       Mathf.Abs(v[k].z-1.491f-offset.z)<.13f && (peak<0||v[k].y>v[peak].y))peak=k;
                }
                for(int k=0;k<ni;k+=3)
                {
                    int a=Island(tris[k]);
                    parents[Island(tris[k+1])]=a;
                    parents[Island(tris[k+2])]=a;
                }
                if(peak<0)throw new FormatException("Missing Rainfall drop");
                int island=Island(peak),end=0;
                for(int k=0;k<ni;k+=3)
                {
                    if(Island(tris[k])==island)continue;
                    for(int j=0;j<3;j++)tris[end++]=tris[k+j];
                }
                if(ni-end>1536)throw new FormatException("Unexpected Rainfall topology");
                ni=end;
            }
            int total=nv+dropPoints.Length;
            if(v.Length<total) { Array.Resize(ref v,total);Array.Resize(ref n,total); }
            if(tris.Length<ni+dropIndices.Length)Array.Resize(ref tris,ni+dropIndices.Length);
            foreach(int index in dropIndices)tris[ni++]=nv+index;
            for(int k=0;k<dropPoints.Length;k++)
            {
                v[nv]=dropPoints[k]+offset;n[nv]=dropNormals[k];nv++;
            }
        }
        void PosePool(float t)
        {
            if(!shape)
            {
                original=surface.sharedMesh;
                shape=new Mesh{name="Sea impact",hideFlags=HideFlags.DontSave};
                shape.MarkDynamic();surface.sharedMesh=shape;prevLiquid=-1;
            }
            int frame=WaterFrame(t);
            if(frame==prevLiquid)return;
            bool airborne=frame>=89&&frame<=108;
            if(airborne && dropPoints==null)CaptureLeadingDrop();
            int bytes=ElementFrames.Unpack(liquid[frame].bytes,ref packed);
            WaterImpactMotion.Read(packed,bytes,ref v,ref n,ref tris,out int nv,out int ni);
            if(airborne)ContinueDrop(frame,ref nv,ref ni);
            shape.Clear();shape.SetVertices(v,0,nv);shape.SetNormals(n,0,nv);
            shape.SetTriangles(tris,0,ni,0,true);
            prevLiquid=frame;
        }

        public override void Sample(float t)
        {
            if(!surface||!flight||!burst)return;
            float dt=t-Contact;
            Vector3 head=Head(t);
            props??=new MaterialPropertyBlock();props.Clear();
            props.SetFloat("_TimeFx",t);
            props.SetVector("_Head",head);
            PosePool(t);
            Set(sea);Set(lip);Set(sky);
            flight.enabled=t<1.94f;
            if(flight.enabled)
            {
                // The source grid's vertical axis is the wake behind the moving head.
                var axis=new Vector3(-6.38f,2.85f+.96f*dt,1.78f).normalized;
                var rotation=Quaternion.LookRotation(Vector3.Cross(Vector3.forward,axis),axis);
                flight.transform.localRotation=rotation*Quaternion.Euler(0,88,0);
                flight.transform.localPosition=head-axis*.34f;
                flight.transform.localScale=new Vector3(.87f,3.48f,.87f);
                Grid(flight,plume,28+Mathf.FloorToInt(t*36),ref fuel,ref prevFuel);
            }
            burst.enabled=dt>=-.0001f&&dt<3.48f;
            if(burst.enabled)
            {
                float age=Mathf.Max(dt,0);
                float swell=Mathf.SmoothStep(.52f,1,Mathf.Clamp01(age/.235f));
                float radius=swell*(2.68f+.52f*age);
                float drift=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.21f,2.66f,age));
                burst.transform.localScale=new Vector3(radius,swell*(2.32f+.26f*drift),radius*.84f);
                burst.transform.localPosition=new Vector3(.33f*age+drift*1.15f,-.027f,.075f+.41f*age);
                int frame=Mathf.RoundToInt(3+Mathf.Min(.67f,age)*71+Mathf.Max(0,age-.67f)*27);
                Grid(burst,blast,frame,ref gas,ref prevGas);
            }
            if(ejecta)ejecta.Pose(t,new Vector3(0,2,-9));
        }
        void Drop(UnityEngine.Object obj)
        {
            if(!obj)return;
            if(Application.isPlaying)Destroy(obj);else DestroyImmediate(obj);
        }
        void OnDestroy()
        {
            if(surface && shape && surface.sharedMesh==shape)surface.sharedMesh=original;
            Drop(shape);Drop(fuel);Drop(gas);
        }
    }
}
