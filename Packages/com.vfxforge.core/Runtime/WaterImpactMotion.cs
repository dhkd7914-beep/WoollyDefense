using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace VfxForge
{
    public sealed class WaterImpactMotion : ElementFrames
    {
        public MeshFilter surface;
        public MeshRenderer pool,extension,backdrop;
        public override float DefaultLife=>base.DefaultLife+.32f;
        Mesh mesh,original;
        Vector3[] positions,normals;
        int[] triangles;
        MaterialPropertyBlock props;
        public static void Read(byte[] src,int size,ref Vector3[] vertices,ref Vector3[] normal,
            ref int[] indices,out int nv,out int ni)
        {
            if(size<8||src==null||size>src.Length)throw new InvalidDataException("Missing FLIP data");
            nv=BitConverter.ToInt32(src,0);
            ni=BitConverter.ToInt32(src,4);
            if(nv<3||nv>65534||ni<=0||ni%3!=0||size!=8+nv*24+4L*ni) throw new InvalidDataException("FLIP frame size");
            if(vertices==null || vertices.Length<nv)
            {
                int length=Mathf.NextPowerOfTwo(nv);
                vertices=new Vector3[length];normal=new Vector3[length];
            }
            if(indices==null||indices.Length<ni)indices=new int[Mathf.NextPowerOfTwo(ni)];
            MemoryMarshal.Cast<byte,Vector3>(new ReadOnlySpan<byte>(src,8,12*nv)).CopyTo(vertices);
            MemoryMarshal.Cast<byte,Vector3>(new ReadOnlySpan<byte>(src,8+12*nv,12*nv)).CopyTo(normal);
            Buffer.BlockCopy(src,8+24*nv,indices,0,4*ni);
        }
        public void Upload(int frame,Mesh dst)
        {
            int size=Unpack(frames[frame].bytes,ref decoded);
            Read(decoded,size,ref positions,ref normals,ref triangles,out int n,out int f);
            dst.Clear();
            dst.SetVertices(positions,0,n);
            dst.SetNormals(normals,0,n);
            dst.SetTriangles(triangles,0,f,0,true);
        }
        public override void Sample(float seconds)
        {
            if(!surface||frames==null||frames.Length==0)return;
            if(!mesh)
            {
                original=surface.sharedMesh;
                mesh=new Mesh{name="FLIP · dynamic free surface",hideFlags=HideFlags.DontSave};
                mesh.MarkDynamic();surface.sharedMesh=mesh;current=-1;
            }
            int frame=Frame(seconds);
            if(current!=frame){Upload(frame,mesh);current=frame;}
            props??=new MaterialPropertyBlock();
            props.SetFloat("_Seconds",seconds);
            pool.SetPropertyBlock(props);
            extension.SetPropertyBlock(props);
            backdrop.SetPropertyBlock(props);
        }
        void OnDestroy()
        {
            if(surface && mesh && surface.sharedMesh==mesh)surface.sharedMesh=original;
            DisposeObject(mesh);
        }
    }
}
