using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Shot
{
    /// 같은 시뮬레이션에서 선택한 순간만 추가 촬영한다. 시간 기준은 대본 초, 재생 위치는 출력 장 번호다.
    internal sealed class ReviewCapture
    {
        const string Token = "__VFX_REVIEW_JSON__";
        const string RefPath = "review.reference.file";
        internal const string RefKey = "review:reference";
        readonly ReviewPlan plan;
        readonly string template;
        readonly byte[] original;
        readonly float[] times;
        readonly JArray beats = new JArray();
        readonly List<float> walls = new List<float>();
        internal readonly HashSet<float> extraSamples = new HashSet<float>();
        float previousScene = -1f;
        int held;

        internal static ReviewCapture Prepare(JObject script, string file)
        {
            var plan = ReviewPlan.Parse(script);
            return plan == null ? null : new ReviewCapture(plan, file);
        }

        ReviewCapture(ReviewPlan plan, string file)
        {
            this.plan = plan;
            times = new float[plan.beats.Count];
            var tools = Bind.Media.ToolsDir();
            var html = tools == null ? null : Path.Combine(tools, "review.html");
            if (!File.Exists(html) || !(template = File.ReadAllText(html)).Contains(Token))
                throw new RecipeError("review", "패키지의 Tools~/review.html 검수 양식이 없거나 잘못되었다");
            if (plan.reference == null) return;
            original = ReadImage(file, plan.reference.file);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!tex.LoadImage(original, true)) throw new RecipeError(RefPath, "기준 그림을 읽지 못했다");
            }
            finally { Object.DestroyImmediate(tex); }
        }

        internal static byte[] ReadImage(string sceneFile, string relative)
        {
            try
            {
                var path = Path.GetDirectoryName(Path.GetFullPath(sceneFile));
                var parts = relative.Replace('\\', '/').Split('/');
                if (Path.IsPathRooted(relative) || relative.Contains(":") ||
                    parts.Any(s => s == ".." || s.Length == 0 || s.TrimEnd() != s))
                    throw new RecipeError(RefPath, "대본 폴더 안의 상대 경로가 필요하다");
                foreach (var part in parts)
                {
                    path = Path.Combine(path, part);
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new RecipeError(RefPath, "바로가기나 연결 경로는 쓸 수 없다");
                }
                var bytes = File.ReadAllBytes(path);
                bool png = Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);
                if (bytes.Length < 8 || (png ? !bytes.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                                            : bytes[0] != 255 || bytes[1] != 216 || bytes[2] != 255))
                    throw new RecipeError(RefPath, "확장자와 일치하는 PNG 또는 JPEG 그림이 필요하다");
                // APNG의 첫 장은 Unity에서 정지해도 브라우저에서 움직여 기준점이 달라진다.
                if (png)
                    for (long i = 8; i + 12 <= bytes.Length;)
                    {
                        string chunk = System.Text.Encoding.ASCII.GetString(bytes, (int)i + 4, 4);
                        if (chunk == "acTL") throw new RecipeError(RefPath, "움직이지 않는 PNG가 필요하다");
                        if (chunk == "IDAT") break;
                        i += 12L + ((long)bytes[i] << 24) + (bytes[i + 1] << 16) + (bytes[i + 2] << 8) + bytes[i + 3];
                    }
                return bytes;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            { throw new RecipeError(RefPath, $"기준 그림을 읽지 못했다({relative})"); }
        }

        internal static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(bytes).Select(x => x.ToString("x2")));
        }
        internal string SourceHash => original == null ? null : Hash(original);

        internal void Resolve(JObject script)
        {
            float end = (float)script["length"];
            for (int i = 0; i < times.Length; i++)
            {
                float t = (float)script["review"]["beats"][i]["at"];
                if (!(t >= 0 && t <= end)) throw new RecipeError($"review.beats[{i}].at", $"장면 안의 시각이어야 한다(0~{end}초)");
                if (i > 0 && (t < times[i - 1] || t == times[i - 1] && plan.beats[i].holdFrame <= plan.beats[i - 1].holdFrame))
                    throw new RecipeError($"review.beats[{i}].at", "앞 지점보다 늦어야 한다");
                times[i] = t;
            }
        }

        bool Due(int i, SeqFrame f)
        {
            if (i >= times.Length || (!f.last && f.scene + 1e-4f < times[i])) return false;
            int offset = plan.beats[i].holdFrame;
            if (offset == 0) return true;
            // 이전 멈춤 길이가 프레임의 정수 배가 아니면 장면 시계가 실제 정지 창보다
            // 한 장 먼저 접촉 시각에 닿는다. 실제 정지 장만 세고 끝을 넘기면 계속 거부한다.
            if (!f.stopped && !f.last && f.scene <= times[i] + Seq.Seq.Dt + 1e-4f) return false;
            if (!f.frozenAt.HasValue || Mathf.Abs(f.frozenAt.Value - times[i]) > 1e-4f)
                throw new RecipeError($"review.beats[{i}].holdFrame", "그 시각의 완전 정지 구간 안에서만 장을 고를 수 있다");
            return held >= offset;
        }

        internal bool Capture(SeqFrame f, string dir)
        {
            held = f.stopped && previousScene == f.scene ? held + 1 : 0;
            previousScene = f.scene;
            int i = beats.Count;
            if (!Due(i, f)) return false;
            var folder = Path.Combine(dir, "review");
            Directory.CreateDirectory(folder);
            var images = new JObject();
            void Save(string key, string prefix, Texture2D tex)
            {
                string name = $"{prefix}_{i + 1:D3}.png";
                File.WriteAllBytes(Path.Combine(folder, name), tex.EncodeToPNG());
                images[key] = name;
            }
            Save("main", "main", f.image);
            var cam = f.stage.Camera;
            var tr = cam.transform;
            var pos = tr.position;
            var rot = tr.rotation;
            float fov = cam.fieldOfView;
            try
            {
                for (int k = 0; k < plan.views.Count; k++)
                {
                    var v = plan.views[k];
                    var q = Quaternion.Euler(v.pitch, v.yaw, 0f);
                    tr.SetPositionAndRotation(v.target - q * Vector3.forward * v.distance, q);
                    cam.fieldOfView = v.fov;
                    var tex = f.stage.Render();
                    try { Save(v.name, $"view{k + 1}", tex); }
                    finally { Object.DestroyImmediate(tex); }
                }
            }
            finally
            {
                tr.SetPositionAndRotation(pos, rot);
                cam.fieldOfView = fov;
            }
            // 같은 장에 걸린 두 지점은 한 번만 렌더한다. 장면이 끝나는 두 장 사이의 시각은 마지막 장으로 보여 준다.
            while (Due(i, f))
            {
                var b = plan.beats[i];
                beats.Add(new JObject
                {
                    ["name"] = b.name, ["source"] = b.at, ["at"] = times[i], ["expect"] = b.expect,
                    ["frame"] = f.index, ["wall"] = f.index / 60.0, ["scene"] = Math.Round(f.scene, 5),
                    ["stopped"] = f.stopped, ["holdFrame"] = b.holdFrame, ["images"] = images
                });
                walls.Add(f.wall);
                i++;
            }
            return true;
        }

        // 영수증에 적힌 파일만 검증한다. 나중에 같은 폴더에 메모를 더해도 촬영 결과는 그대로다.
        internal static string FileHash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(stream).Select(x => x.ToString("x2")));
        }

        internal JObject Write(string dir, string scene, bool video, List<FrameStat> stats, List<CamSample> cams, IEnumerable<ShotFinding> findings)
        {
            if (beats.Count != times.Length) throw new RecipeError("review.beats", "요청한 장면을 전부 찍지 못했다");
            var folder = Path.Combine(dir, "review");
            var notes = new List<string>();
            var reference = plan.reference;
            JObject image = null;
            if (reference != null)
            {
                image = JObject.FromObject(reference);
                string name = "reference" + Path.GetExtension(reference.file).ToLowerInvariant();
                File.WriteAllBytes(Path.Combine(folder, name), original);
                image["file"] = name;
                var first = cams[0];
                if (cams.Any(c => Vector3.Distance(c.pos, first.pos) > .001f || Quaternion.Angle(c.rot, first.rot) > .05f || Mathf.Abs(c.fov - first.fov) > .01f))
                    notes.Add($"기본 카메라가 움직인다. '{reference.beat}'의 구도에서 기준 그림과 비교한다.");
            }
            for (int i = 0; i < beats.Count; i++)
            {
                var s = stats.First(x => x.wall == walls[i]);
                beats[i]["metrics"] = JObject.FromObject(new { s.fxArea, s.fxLuma, s.blowout, s.edgeCut, s.occlusion });
            }
            if (beats.Count != walls.Distinct().Count()) notes.Add("같은 출력 장에 걸린 지점이 있다. 장 번호를 확인한다.");
            notes.AddRange(findings.Where(x => x.error).Select(x => x.check + " · " + x.message).Distinct());
            var doc = new JObject
            {
                ["version"] = 1, ["scene"] = scene, ["fps"] = 60, ["intent"] = plan.intent, ["motif"] = plan.motif,
                ["beats"] = beats, ["video"] = video ? "../shot.mp4" : null, ["reference"] = image, ["notes"] = new JArray(notes)
            };
            File.WriteAllText(Path.Combine(folder, "review.json"), doc.ToString(Formatting.Indented));
            string json = doc.ToString(Formatting.None).Replace("<", "\\u003c");
            File.WriteAllText(Path.Combine(folder, "index.html"), template.Replace(Token, json));
            var files = new JObject();
            foreach (var path in Directory.EnumerateFiles(folder).OrderBy(p => p, StringComparer.Ordinal))
                files["review/" + Path.GetFileName(path)] = FileHash(path);
            if (video) files["shot.mp4"] = FileHash(Path.Combine(dir, "shot.mp4"));
            return new JObject
            {
                ["viewer"] = "review/index.html", ["manifest"] = "review/review.json",
                ["files"] = files,
                ["beats"] = new JArray(beats.Select(b => new JObject { ["name"] = b["name"], ["at"] = b["at"], ["frame"] = b["frame"], ["wall"] = b["wall"] }))
            };
        }
    }
}
