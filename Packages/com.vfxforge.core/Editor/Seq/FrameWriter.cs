using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace VfxForge.Editor.Seq
{
    /// 장 PNG를 다른 스레드에서 굳혀 쓴다.
    /// 본 스레드에서 장마다 EncodeToPNG를 하면 찍기 시간의 60%가 여기 들었다(1280×720 226장에 11.5초, 그리기는 2초).
    /// Add는 픽셀을 바로 베껴 두므로 부른 쪽은 곧바로 텍스처를 지워도 된다. Finish는 다 쓸 때까지 기다리고, 못 쓴 장이 있으면 RecipeError를 던진다.
    public sealed class FrameWriter : IDisposable
    {
        readonly SemaphoreSlim slots;
        readonly List<Task> tasks = new List<Task>();

        /// maxPending: 동시에 굳히는(=메모리에 들고 있는) 장 수. 넘으면 Add가 기다린다.
        public FrameWriter(int maxPending = 0)
        {
            int n = maxPending > 0 ? maxPending : Mathf.Max(2, Environment.ProcessorCount);
            slots = new SemaphoreSlim(n, n);
        }

        public void Add(string path, Texture2D tex)
        {
            byte[] raw = tex.GetRawTextureData();
            GraphicsFormat fmt = tex.graphicsFormat;
            uint w = (uint)tex.width, h = (uint)tex.height;
            slots.Wait();
            tasks.Add(Task.Run(() =>
            {
                try { File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(raw, fmt, w, h)); }
                catch (Exception e) { throw new IOException($"{path}: {e.Message}", e); }
                finally { slots.Release(); }
            }));
        }

        public void Finish()
        {
            try { Task.WaitAll(tasks.ToArray()); }
            catch (AggregateException ae)
            {
                var first = ae.Flatten().InnerExceptions[0];
                throw new RecipeError("outDir", $"장 PNG를 못 썼다: {first.Message}");
            }
            finally { tasks.Clear(); }
        }

        /// 오류 중에 빠져나갈 때도 쓰던 장이 끝나기를 기다린다(부른 쪽이 폴더를 지우기 전에).
        public void Dispose()
        {
            try { Task.WaitAll(tasks.ToArray()); } catch (AggregateException) { }
            tasks.Clear();
            slots.Dispose();
        }
    }
}
