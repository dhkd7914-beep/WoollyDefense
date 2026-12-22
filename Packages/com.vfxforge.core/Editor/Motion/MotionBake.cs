using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VfxForge.Editor
{
    public class MotionResult
    {
        public string name, asset, png;
        public VfxMotionTrack track;
        public double ms;
    }

    /// 동작 → 사건 기록 에셋(Motions/&lt;rig&gt;/&lt;동작&gt;.asset)과 확인 그림.
    public static class MotionBake
    {
        public const int PicW = 960, PicH = 540;

        /// 에셋 없이 기록만(시험용, 장면 안에서 바로 쓰기).
        public static VfxMotionTrack Analyze(RigSpec r, AnimationClip clip, string rigName, Dictionary<string, List<(float t, string kind)>> manual = null)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                using (var inst = RigInstance.Create(r, scene, null))
                    return Track(inst, r, clip, rigName, manual, out _);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        public static List<MotionResult> Bake(string rig, string clipPath, Profile p, List<string> warnings = null) =>
            Bake(RigLoader.Load(rig, p), clipPath, p, warnings ?? new List<string>());

        /// clipPath: FBX(동작 여럿이면 전부) 또는 .anim. 같은 동작을 다시 구우면 같은 에셋을 덮어쓴다(GUID 유지).
        public static List<MotionResult> Bake(RigSpec r, string clipPath, Profile p, List<string> warnings)
        {
            var clips = Clips(clipPath);
            var outList = new List<MotionResult>();
            string folder = $"{p.motions.TrimEnd('/')}/{r.name}";
            TextureCache.EnsureFolder(folder);
            var manual = ManualEvents.Load(folder);
            using (var stage = new PreviewStage(p, null, PicW, PicH, warnings))
            {
                foreach (var clip in clips)
                {
                    var sw = Stopwatch.StartNew();
                    string name = Safe(clips.Count == 1 ? Path.GetFileNameWithoutExtension(clipPath) : clip.name);
                    VfxMotionTrack track; string png;
                    using (var inst = RigInstance.Create(r, stage.Scene, null))
                    {
                        track = Track(inst, r, clip, r.name, manual, out var s);
                        track.clip = name;
                        png = Picture(stage, inst, clip, s, track, $"{r.name} {name}");
                    }
                    string asset = $"{folder}/{name}.asset";
                    var old = AssetDatabase.LoadAssetAtPath<VfxMotionTrack>(asset);
                    if (old != null)
                    {
                        EditorUtility.CopySerialized(track, old);
                        EditorUtility.SetDirty(old);
                        Object.DestroyImmediate(track);
                        track = old;
                    }
                    else AssetDatabase.CreateAsset(track, asset);
                    outList.Add(new MotionResult { name = name, asset = asset, png = png, track = track, ms = System.Math.Round(sw.Elapsed.TotalMilliseconds) });
                }
            }
            AssetDatabase.SaveAssets();
            return outList;
        }

        /// 기록이 이 캐릭터 설정·이 클립(가져오기 설정 포함)으로 구운 그대로인지. 아니면 다시 굽는다.
        /// manual: 그 rig 폴더의 손으로 적은 사건(null이면 보지 않는다).
        public static bool Fresh(VfxMotionTrack t, RigSpec r, AnimationClip clip, Dictionary<string, List<(float t, string kind)>> manual = null) =>
            t != null && t.source == clip && t.rigHash == r.hash && t.clipHash == ClipHash(clip)
            && (manual == null || (t.manualHash ?? "") == ManualEvents.Hash(manual, ManualEvents.Key(manual, clip)));

        /// 폴더의 기록 중 이 클립의 것: 구운 클립이 같은 것, 없으면(옛 기록) 이름이 같은 것.
        public static VfxMotionTrack Find(IEnumerable<VfxMotionTrack> tracks, AnimationClip clip)
        {
            VfxMotionTrack byName = null;
            foreach (var t in tracks)
            {
                if (t == null) continue;
                if (t.source == clip) return t;
                if (byName == null && t.source == null && t.clipName == clip.name) byName = t;
            }
            return byName;
        }

        static string ClipHash(AnimationClip clip)
        {
            var path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path)) return "";
            var h = AssetDatabase.GetAssetDependencyHash(path).ToString();
            return Seq.ClipHeight.LosesHeight(clip) ? "h1:" + h : h; // 높이 살린 사본으로 구운 기록(12-10 전 기록은 다시 굽는다)
        }

        public static List<AnimationClip> Clips(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new RecipeError("clip", "동작 FBX나 .anim 경로가 필요하다");
            var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();
            if (clips.Count == 0) throw new RecipeError("clip", $"'{path}'에 동작이 없다");
            return clips;
        }

        static string Safe(string s)
        {
            foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '|', ' ' })) s = s.Replace(c, '_');
            return s;
        }

        static VfxMotionTrack Track(RigInstance inst, RigSpec r, AnimationClip clip, string rigName, Dictionary<string, List<(float t, string kind)>> manual, out MotionSamples s)
        {
            s = MotionSampler.Sample(inst, clip);
            var t = ScriptableObject.CreateInstance<VfxMotionTrack>();
            t.rig = rigName;
            t.clip = clip.name;
            t.clipName = clip.name;
            t.source = clip;
            t.rigHash = r.hash;
            t.clipHash = ClipHash(clip);
            t.length = clip.length;
            t.loop = clip.isLooping;
            string key = ManualEvents.Key(manual, clip);
            t.events = ManualEvents.Merge(MotionDetect.Run(s, r.detect), manual, key, s).ToArray();
            t.manualHash = ManualEvents.Hash(manual, key);
            return t;
        }

        // ---------- 그림 ----------

        /// 몸 5장을 밝은 쪽으로 겹치고, 칼끝 길(속력 색)과 사건 이름·시각을 그린다.
        static string Picture(PreviewStage stage, RigInstance inst, AnimationClip clip, MotionSamples s, VfxMotionTrack track, string title)
        {
            var root = inst.Root;
            var pts = new List<Vector3>();
            for (int b = 0; b < s.tip.Length; b++) { pts.AddRange(s.tip[b]); pts.AddRange(s.hilt[b]); }
            foreach (var f in s.feet) pts.AddRange(f);
            pts.AddRange(s.hips);
            var world = pts.Select(root.TransformPoint).ToList();
            var c = world.Aggregate(Vector3.zero, (a, x) => a + x) / Mathf.Max(1, world.Count);
            var dists = world.Select(x => (x - c).magnitude).OrderBy(x => x).ToList();
            float R = Mathf.Max(0.8f, dists[Mathf.Clamp((int)(dists.Count * 0.95f), 0, dists.Count - 1)]);
            var cam = stage.Camera;
            var rot = Quaternion.Euler(18f, 205f, 0f);
            float dist = R / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.95f;
            cam.transform.SetPositionAndRotation(c - rot * Vector3.forward * dist, rot);

            int W = stage.Width, H = stage.Height;
            var acc = new Color32[W * H];
            using (var poser = new Poser(inst, clip))
                for (int k = 0; k < 5; k++)
                {
                    poser.Set(clip.length * k / 4f);
                    var frame = stage.Render();
                    var px = frame.GetPixels32();
                    for (int i = 0; i < acc.Length; i++)
                    {
                        var a = acc[i]; var q = px[i];
                        acc[i] = new Color32((byte)Mathf.Max(a.r, q.r), (byte)Mathf.Max(a.g, q.g), (byte)Mathf.Max(a.b, q.b), 255);
                    }
                    Object.DestroyImmediate(frame);
                }

            float top = 0f;
            var speeds = new float[s.tip.Length][];
            for (int b = 0; b < s.tip.Length; b++)
            {
                speeds[b] = MotionDetect.Speed(s.tip[b], s.dt);
                top = Mathf.Max(top, MotionDetect.Top(speeds[b], 4f, 0.9f));
            }
            for (int b = 0; b < s.tip.Length; b++)
                for (int i = 1; i < s.count; i++)
                {
                    var a = cam.WorldToScreenPoint(root.TransformPoint(s.tip[b][i - 1]));
                    var z = cam.WorldToScreenPoint(root.TransformPoint(s.tip[b][i]));
                    if (a.z <= 0f || z.z <= 0f) continue;
                    Line(acc, W, H, a, z, Ramp(top > 0f ? speeds[b][i] / top : 0f), 2);
                }

            var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
            var labels = new List<RectInt>();
            foreach (var e in track.events)
            {
                Vector3 local = e.position;
                bool bladeEvent = e.kind == "swing" || e.kind == "thrust" || e.kind == "hit" || e.kind == "charge";
                if (bladeEvent && e.blade < s.tip.Length) local = s.tip[e.blade][Mathf.Clamp(Mathf.RoundToInt(e.time / s.dt), 0, s.count - 1)];
                var sp = cam.WorldToScreenPoint(root.TransformPoint(local));
                if (sp.z <= 0f) continue;
                var col = KindColor(e.kind);
                Square(acc, W, H, (int)sp.x, (int)sp.y, 4, col);
            }
            tex.SetPixels32(acc);
            foreach (var e in track.events)
            {
                Vector3 local = e.position;
                bool bladeEvent = e.kind == "swing" || e.kind == "thrust" || e.kind == "hit" || e.kind == "charge";
                if (bladeEvent && e.blade < s.tip.Length) local = s.tip[e.blade][Mathf.Clamp(Mathf.RoundToInt(e.time / s.dt), 0, s.count - 1)];
                var sp = cam.WorldToScreenPoint(root.TransformPoint(local));
                if (sp.z <= 0f) continue;
                string text = $"{e.kind}{e.index} {e.time:0.00}";
                int w = PixelFont.Width(text, 2), x = Mathf.Clamp((int)sp.x + 8, 0, W - w - 2), y = Mathf.Clamp(H - 1 - (int)sp.y - 7, 2, H - 18);
                var rect = new RectInt(x, y, w, 16);
                for (int guard = 0; guard < 20 && labels.Any(l => l.Overlaps(rect)); guard++) { rect.y += 16; if (rect.y > H - 18) rect.y = 2; }
                labels.Add(rect);
                PixelFont.Draw(tex, rect.x, rect.y, text, 2, KindColor(e.kind));
            }
            PixelFont.Draw(tex, 8, 8, $"{title} {clip.length:0.00}s", 2, new Color32(255, 255, 255, 255));
            tex.Apply(false);
            var path = Forge.SheetPath("motion_" + title.Split(' ')[0]);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return path;
        }

        static Color32 Ramp(float k)
        {
            k = Mathf.Clamp01(k);
            var c = k < 0.5f ? Color.Lerp(new Color(0.15f, 0.35f, 1f), new Color(1f, 0.9f, 0.2f), k * 2f)
                             : Color.Lerp(new Color(1f, 0.9f, 0.2f), new Color(1f, 0.2f, 0.15f), (k - 0.5f) * 2f);
            return c;
        }

        static Color32 KindColor(string kind)
        {
            switch (kind)
            {
                case "swing": return new Color32(255, 230, 80, 255);
                case "thrust": return new Color32(255, 150, 60, 255);
                case "hit": return new Color32(255, 80, 80, 255);
                case "charge": return new Color32(180, 120, 255, 255);
                case "plant": case "land": return new Color32(120, 255, 140, 255);
                case "spin": return new Color32(90, 220, 255, 255);
                case "dash": return new Color32(255, 255, 255, 255);
                default: return new Color32(200, 200, 200, 255);
            }
        }

        static void Line(Color32[] px, int W, int H, Vector3 a, Vector3 b, Color32 c, int r)
        {
            float len = Vector2.Distance(a, b);
            int steps = Mathf.Max(1, Mathf.CeilToInt(len));
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)steps);
                Square(px, W, H, (int)p.x, (int)p.y, r, c);
            }
        }

        static void Square(Color32[] px, int W, int H, int cx, int cy, int r, Color32 c)
        {
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                    if (x >= 0 && y >= 0 && x < W && y < H) px[y * W + x] = c;
        }
    }
}
