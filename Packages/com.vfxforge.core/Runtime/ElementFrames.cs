using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace VfxForge
{
    // A lossless frame is one independent raw DEFLATE stream prefixed by its decoded byte count.
    public abstract class ElementFrames : VfxArticulated
    {
        public TextAsset[] frames;
        public float fps=60;
        public float delay=.18f;
        public override float DefaultLife=>delay+(frames?.Length??0)/Mathf.Max(1,fps);
        protected int current=-1;
        protected byte[] decoded;

        public static int Unpack(byte[] data,ref byte[] dst)
        {
            if(data==null||data.Length<6)throw new InvalidDataException("Missing packed frame");
            int size=BitConverter.ToInt32(data,0);
            if(size<8 || size>64000000)throw new InvalidDataException("Invalid frame size");
            if(dst==null||dst.Length<size)dst=new byte[size];
            using var source=new MemoryStream(data,4,data.Length-4,false);
            using var stream=new DeflateStream(source,CompressionMode.Decompress);
            int at=0;
            while(at<size)
            {
                int read=stream.Read(dst,at,size-at);
                if(read==0)throw new EndOfStreamException("Truncated compressed frame");
                at+=read;
            }
            if(stream.ReadByte()!=-1)throw new InvalidDataException("Overlong packed frame");
            return size;
        }
        protected int Frame(float t)=>Mathf.Clamp(Mathf.FloorToInt((t-delay)*fps+.0001f),0,frames.Length-1);
        protected static void DisposeObject(UnityEngine.Object o)
        {
            if(!o)return;
            if(Application.isPlaying) Destroy(o);else DestroyImmediate(o);
        }
    }
}
