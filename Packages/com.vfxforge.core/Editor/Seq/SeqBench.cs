using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// Compare exactly the same wall frames with identical captures. No encoding or approval artifacts.
    internal static class SeqBench
    {
        sealed class Pass
        {
            public double ms;
            public int rendered;
            public readonly List<Hash128> pixels = new List<Hash128>();
            public readonly List<float> scene = new List<float>();
            public readonly List<float> cues = new List<float>();
        }

        public static object Run(JObject script, string name, float start, List<string> warnings)
        {
            if (start < 0 || float.IsNaN(start) || float.IsInfinity(start))
                throw new RecipeError("from", "유효한 벽시계 시작 초가 필요하다");
            int begin = Seq.OutputFrame(start);
            int end = begin + 30;
            Pass Capture(bool window)
            {
                var p = new Pass();
                var opts = new SeqOptions
                {
                    wallClock = window, from = window ? begin / 60f : 0, to = window ? end / 60f : -1,
                    onFrame = f =>
                    {
                        int frame = Mathf.RoundToInt(f.wall * 60f);
                        if (frame < begin || frame >= end) return;
                        p.pixels.Add(Hash128.Compute<byte>(f.image.GetRawTextureData<byte>()));
                        p.scene.Add(f.scene);
                    }
                };
                var sw = Stopwatch.StartNew();
                var result = Seq.Render(script, name, opts);
                p.ms = sw.Elapsed.TotalMilliseconds;
                warnings.AddRange(result.warnings);
                p.rendered = result.rendered;
                p.cues.AddRange(result.cues.Where(c => Seq.InWindow(c.wall, (begin, end))).Select(c => c.wall));
                if (p.scene.Count != 30 || window && p.rendered != 30)
                    throw new RecipeError("from", "시작 시각 뒤로 벽시계 0.5초(30장)가 필요하다");
                return p;
            }

            var baseline = Capture(false);
            Capture(true);
            var full = new List<double>();
            var partial = new List<double>();
            var paired = new List<object>();
            int stable = 0, synced = 0;
            for (int i = 0; i < 5; ++i)
            {
                // Interleave expensive full runs with short ones to reduce ordering bias.
                bool shortFirst = i % 2 == 0;
                var one = Capture(shortFirst);
                var two = Capture(!shortFirst);
                var a = shortFirst ? two : one;
                var b = shortFirst ? one : two;
                full.Add(a.ms);
                partial.Add(b.ms);
                bool sameClock = a.scene.SequenceEqual(b.scene) && a.cues.SequenceEqual(b.cues);
                var different = Enumerable.Range(0, 30).Where(j => a.pixels[j] != b.pixels[j]).Select(j => j + begin).ToArray();
                if (sameClock) ++synced;
                if (different.Length == 0) ++stable;
                paired.Add(new { iteration = i + 1, shortFirst, fullMs = a.ms, windowMs = b.ms, sameClock, differentFrames = different });
            }
            double fullMedian = full.OrderBy(x => x).ElementAt(2);
            double windowMedian = partial.OrderBy(x => x).ElementAt(2);
            return new
            {
                scene = name, fromFrame = begin, endFrameExclusive = end, fps = 60, fullFrames = baseline.rendered,
                windowFrames = 30, warmed = true, encoding = false, iterations = paired, fullMedianMs = fullMedian,
                windowMedianMs = windowMedian, ratio = windowMedian / fullMedian, withinHalfTime = windowMedian <= .5 * fullMedian,
                identicalPixelPairs = stable, identicalClockPairs = synced,
                sampledCues = baseline.cues, warnings = warnings.Distinct().ToArray()
            };
        }
    }
}
