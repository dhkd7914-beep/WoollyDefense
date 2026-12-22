using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VfxForge.Editor.Seq;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Bind
{
    /// vfx bind: 캐릭터 하나가 동작 하나(또는 폴더의 동작마다)를 무대 파일대로 틀고, 묶음·모습대로 이펙트를 띄워
    /// 그림판·영상(소리)·잰 값을 낸다. 모습·묶음을 쉼표로 여럿 주면(조합 최대 4) 칸으로 나눠 한 번에 찍는다.
    public static class Bind
    {
        public const int W = 1280, H = 720, Fps = 60;
        /// 빛 스타일 날아감, 먹 스타일 뭉개짐 한도(바뀐 픽셀 중 비율).
        public const float BlowoutLimit = 0.05f, CrushLimit = 0.05f;

        public static object Run(string rig, string clip, string set, string look, string stage, string camera, string outDir)
        {
            var total = Stopwatch.StartNew();
            var warnings = new List<string>();
            var p = Forge.LoadProfile(warnings);
            if (string.IsNullOrEmpty(rig)) throw new RecipeError("--rig", "캐릭터 설정 이름이 필요하다");
            if (string.IsNullOrEmpty(clip)) throw new RecipeError("--clip", "동작 경로(FBX·.anim)나 폴더가 필요하다");
            if (string.IsNullOrEmpty(set)) throw new RecipeError("--set", "묶음 이름이 필요하다");
            var spec = RigLoader.Load(rig, p);
            var sets = Split(set);
            var looks = string.IsNullOrEmpty(look) ? new List<string> { null } : Split(look);
            var combos = sets.SelectMany(s => looks.Select(l => (set: s, look: l))).ToList();
            Grid.Cells(combos.Count, W, H); // 5개 이상이면 여기서 오류
            var stageClips = string.IsNullOrEmpty(stage) ? new Dictionary<string, StageClip>() : StageLoader.Load(stage, p);

            // 조합마다 묶음을 미리 굽고 스타일을 안다(시퀀서 안에서 다시 부르면 해시가 같아 건너뛴다).
            var styles = new List<string>();
            var pro = new List<List<string>>();
            foreach (var c in combos)
            {
                var baked = SetBaker.Bake(c.set, c.look, p, warnings).set;
                styles.Add(baked.style);
                pro.Add(ProRules.CheckSet(SetLoader.Load(c.set, p), LookLoader.Load(baked.look, p), n =>
                {
                    return RecipeFiles.Exists(p, n) ? RecipeFiles.Read(p, n) : null;
                }, p));
            }

            string folder = clip.TrimEnd('/');
            var items = AssetDatabase.IsValidFolder(folder)
                ? AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(x => x).ToList()
                : new List<string> { clip };
            if (items.Count == 0) throw new RecipeError("--clip", $"'{clip}' 폴더에 동작이 없다");
            string root = string.IsNullOrEmpty(outDir)
                ? Path.Combine(Forge.ProjectRoot, "Logs", "VfxForge", "bind_" + rig, DateTime.Now.ToString("yyyyMMdd-HHmmss"))
                : (Path.IsPathRooted(outDir) ? outDir : Path.Combine(Forge.ProjectRoot, outDir));
            Directory.CreateDirectory(root);

            var height = BodyHeight(spec);
            var results = new List<Dictionary<string, object>>();
            foreach (var item in items)
            {
                string dir = items.Count == 1 ? root : Path.Combine(root, Safe(Path.GetFileNameWithoutExtension(item)));
                results.Add(One(rig, item, combos, styles, pro, stageClips, camera, height, dir, p, warnings));
            }
            if (items.Count == 1)
            {
                var r = results[0];
                r["warnings"] = warnings;
                r["ms"] = Math.Round(total.Elapsed.TotalMilliseconds);
                return r;
            }
            var summary = Path.Combine(root, "summary.json");
            File.WriteAllText(summary, JsonConvert.SerializeObject(results, Formatting.Indented));
            var table = results.Select(r => $"{r["clip"]}: " + string.Join(" | ", ((List<Dictionary<string, object>>)r["measure"]).Select(m =>
                $"{m["label"]} off {m["offMaxM"] ?? "-"}m lag {m["lagMax"] ?? "-"}s lead {m["leadMax"] ?? "-"}s blow {m["blowout"]} crush {m["crush"]}"))).ToList();
            return new { summary = Rel(summary), table, clips = results, warnings, ms = Math.Round(total.Elapsed.TotalMilliseconds) };
        }

        static Dictionary<string, object> One(string rig, string clipPath, List<(string set, string look)> combos, List<string> styles, List<List<string>> pro,
            Dictionary<string, StageClip> stageClips, string camera, float height, string dir, Profile p, List<string> warnings)
        {
            var sw = Stopwatch.StartNew();
            var clip = ClipRef.Load(clipPath, "--clip");
            var sc = stageClips.TryGetValue(clip.name, out var a) ? a
                   : stageClips.TryGetValue(Path.GetFileNameWithoutExtension(clipPath), out var b) ? b
                   : stageClips.TryGetValue("*", out var d) ? d : new StageClip();
            var cells = Grid.Cells(combos.Count, W, H);
            Directory.CreateDirectory(dir);
            var runs = new List<SeqResult>();
            var labels = new List<string>();
            float length = 0f;
            for (int k = 0; k < combos.Count; k++)
            {
                var (J, len) = Script(rig, clipPath, clip, combos[k].set, combos[k].look, sc, camera, height, cells[k].width, cells[k].height);
                // 모습이 미리보기 무대를 정하면 그 무대에서 찍는다(먹은 밝은 바닥)
                var lookName = combos[k].look ?? SetLoader.Load(combos[k].set, p).look;
                if (!string.IsNullOrEmpty(lookName)) { var lk = LookLoader.Load(lookName, p); if (lk.stage != null) J["stage"] = lk.stage.DeepClone(); }
                length = len;
                string fd = Path.Combine(dir, combos.Count == 1 ? "frames" : $"frames_{(char)('a' + k)}");
                string sheet = Path.Combine(dir, combos.Count == 1 ? "sheet.png" : $"sheet_{(char)('a' + k)}.png");
                float step = Mathf.Max(0.05f, Mathf.Round(len / 30f / 0.05f) * 0.05f);
                var res = Seq.Seq.Render(J, Path.GetFileNameWithoutExtension(clipPath), new SeqOptions { to = len, outDir = fd, sheet = sheet, sheetStep = step, measure = true });
                warnings.AddRange(res.warnings.Select(w => $"{(char)('A' + k)}: {w}"));
                runs.Add(res);
                labels.Add($"{(char)('A' + k)} {combos[k].look ?? combos[k].set}" + (combos.Count > 1 && combos.Select(c => c.set).Distinct().Count() > 1 ? $" {combos[k].set}" : ""));
            }

            string frames = runs[0].outDir, sheetOut = runs[0].sheet;
            if (combos.Count > 1)
            {
                frames = Path.Combine(dir, "frames");
                Directory.CreateDirectory(frames);
                foreach (var f in Directory.GetFiles(frames, "f*.png")) File.Delete(f);
                int n = runs.Min(r => r.rendered);
                for (int i = 0; i < n; i++)
                {
                    var texs = runs.Select(r => Load(Path.Combine(r.outDir, $"f{i:D4}.png"))).ToList();
                    var g = Grid.Compose(texs, labels, W, H);
                    File.WriteAllBytes(Path.Combine(frames, $"f{i:D4}.png"), g.EncodeToPNG());
                    Object.DestroyImmediate(g); foreach (var t in texs) Object.DestroyImmediate(t);
                }
                var sheets = runs.Select(r => Load(r.sheet)).ToList();
                var sg = Grid.Compose(sheets, labels, sheets.Max(s => s.width) * (combos.Count > 1 ? 2 : 1), sheets.Max(s => s.height) * (combos.Count > 2 ? 2 : 1));
                sheetOut = Path.Combine(dir, "sheet.png");
                File.WriteAllBytes(sheetOut, sg.EncodeToPNG());
                Object.DestroyImmediate(sg); foreach (var t in sheets) Object.DestroyImmediate(t);
            }

            string wav = null, video = null, videoError = null;
            try { wav = Media.Sound(runs[0].cues, runs[0].wall, Path.Combine(dir, "sound.wav"), null, p); }
            catch (RecipeError e) { warnings.Add($"소리 못 만듦: {e.Message}"); }
            try { video = Media.Encode(frames, Fps, wav, Path.Combine(dir, "bind.mp4"), p); }
            catch (RecipeError e) { videoError = e.Message; warnings.Add($"영상 못 만듦: {e.Message}"); }
            // 영상이 있으면 장 PNG는 지운다(동작 폴더 하나에 수 GB가 쌓이고, 같은 --out으로 다시 돌리면 남은 장 때문에 실패한다)
            if (video != null)
                foreach (var fd in runs.Select(r => r.outDir).Append(frames).Distinct())
                    try { if (Directory.Exists(fd)) Directory.Delete(fd, true); }
                    catch (IOException e) { warnings.Add($"장 폴더를 못 지움({fd}): {e.Message}"); }

            var measure = new List<Dictionary<string, object>>();
            for (int k = 0; k < runs.Count; k++)
            {
                measure.Add(Row(labels[k], styles[k], runs[k].measure ?? new SeqMeasureReport(), runs[k].cues.Any(c => c.kind == "swing"), pro[k], warnings));
            }
            File.WriteAllText(Path.Combine(dir, "measure.json"), JsonConvert.SerializeObject(measure, Formatting.Indented));
            var o = new Dictionary<string, object>
            {
                ["clip"] = clip.name, ["source"] = clipPath, ["length"] = R(length),
                ["sheet"] = sheetOut, ["video"] = video, ["sound"] = wav,
                ["measure"] = measure,
                ["cues"] = runs[0].cues.Select(c => new { wall = R(c.wall), c.kind, c.recipe, c.sound }).ToList(),
                ["ms"] = Math.Round(sw.Elapsed.TotalMilliseconds),
            };
            // 영상이 이 명령의 결과물이다: 못 만들었으면 실패로 끝낸다(그림판·잰 값은 그대로 싣는다)
            if (video == null) { o["error"] = $"video: 영상을 만들지 못했다: {videoError}"; o["path"] = "video"; }
            return o;
        }

        /// 대본 한 편: 배우 하나(rig, set, look, 모든 타격), 무대 구간 되풀이와 옮기기, 카메라(없으면 몸 키에 맞춘 앞옆 45°).
        public static (JObject script, float length) Script(string rig, string clipPath, AnimationClip clip, string set, string look, StageClip sc,
            string camera, float height, int w, int h)
        {
            float to = sc.to >= 0f ? Mathf.Min(sc.to, clip.length) : clip.length;
            float span = Mathf.Max(0.01f, (to - sc.from) / sc.speed);
            var segs = new JArray();
            var moves = new JArray();
            var travel = Vector3.zero;
            for (int r = 0; r < sc.repeat; r++)
            {
                float at = r * span;
                segs.Add(new JObject { ["at"] = at, ["clip"] = "c", ["from"] = sc.from, ["to"] = to, ["speed"] = sc.speed, ["blend"] = r == 0 ? 0.08f : 0.04f });
                foreach (var (s, e, by) in sc.moves)
                {
                    moves.Add(new JObject { ["actor"] = "hero", ["at"] = at + s, ["dur"] = e - s, ["by"] = new JArray(by.x, by.z), ["ease"] = "linear" });
                    travel += new Vector3(by.x, 0f, by.z);
                }
            }
            float length = sc.repeat * span + 0.4f;
            var actor = new JObject
            {
                ["name"] = "hero", ["rig"] = rig, ["set"] = set, ["pos"] = new JArray(0, 0), ["yaw"] = 0, ["hits"] = "all", ["trailMin"] = 1e9f,
            };
            if (!string.IsNullOrEmpty(look)) actor["look"] = look;
            var J = new JObject
            {
                ["size"] = new JArray(w, h),
                ["clips"] = new JObject { ["c"] = clipPath },
                ["actors"] = new JArray(actor),
                ["tracks"] = new JObject { ["hero"] = segs },
                ["moves"] = moves,
            };
            if (!string.IsNullOrEmpty(camera)) J["camera"] = camera;
            else
            {
                // 첫 장의 몸 방향 기준 앞오른쪽 45°(칼 든 손 쪽), 옮기는 거리의 가운데를 본다
                var target = travel * 0.5f + new Vector3(0f, height * 0.55f, 0f);
                float aspect = w / (float)Mathf.Max(1, h);
                float dist = (height * 1.5f + travel.magnitude * 0.6f) / Mathf.Max(0.5f, Mathf.Min(1f, aspect)) + 1.5f;
                J["cams"] = new JArray(new JObject
                {
                    ["at"] = -1f, ["dur"] = 0.001f, ["around"] = "hero", ["pitch"] = 12f, ["yaw"] = 225f, ["distance"] = dist, ["fov"] = 38f,
                    ["target"] = new JArray(target.x, target.y, target.z),
                });
            }
            return (J, length);
        }

        /// 몸 렌더러 높이(미터). 못 재면 1.8.
        static float BodyHeight(RigSpec spec)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                using (var inst = RigInstance.Create(spec, scene, null))
                {
                    var rs = inst.Body.GetComponentsInChildren<Renderer>();
                    if (rs.Length == 0) return 1.8f;
                    var b = rs[0].bounds;
                    foreach (var r in rs) b.Encapsulate(r.bounds);
                    return b.size.y > 0.3f ? b.size.y : 1.8f;
                }
            }
            catch (Exception) { return 1.8f; }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        static Texture2D Load(string path)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.LoadImage(File.ReadAllBytes(path));
            return t;
        }

        static List<string> Split(string s) => s.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        static float R(float x) => (float)Math.Round(x, 3);

        /// 재기 한 줄(measure.json). 한도를 넘거나 재지 못한 것은 warnings에.
        public static Dictionary<string, object> Row(string label, string style, SeqMeasureReport m, bool hadSwing, List<string> pro, List<string> warnings)
        {
            bool off = m.offSamples > 0;
            object O(float x) => off ? (object)R(x) : null;
            var row = new Dictionary<string, object>
            {
                ["label"] = label, ["style"] = style,
                ["offMaxM"] = O(m.offMaxM), ["offMeanM"] = O(m.offMeanM), ["offMaxPx"] = O(m.offMaxPx), ["offMeanPx"] = O(m.offMeanPx), ["offSamples"] = m.offSamples,
                ["edgeM"] = O(m.edgeM), ["lagMax"] = O(m.lagMax), ["leadMax"] = O(m.leadMax), ["blowout"] = R(m.blowout), ["blowoutAt"] = R(m.blowoutAt), ["crush"] = R(m.crush), ["crushAt"] = R(m.crushAt),
                ["layers"] = m.layers, ["particlesMax"] = m.particlesMax, ["drawCalls"] = m.drawCalls,
                ["pro"] = pro,
            };
            if (!off && hadSwing) warnings.Add($"{label}: 베기가 있었는데 칼 맞춤(off·lag)을 못 쟀다 — 묶음 베기 규칙의 이펙트에 mesh \"swing\" 호 겹이 있는지 본다");
            if (style == "light" && m.blowout > BlowoutLimit) warnings.Add($"{label}: 날아감 {m.blowout:P0}({m.blowoutAt:0.00}초) — 빛 스타일 한도 {BlowoutLimit:P0} 넘음. 밝기를 심에만 두거나 넓은 겹 세기를 낮춘다");
            if (style == "ink" && m.crush > CrushLimit) warnings.Add($"{label}: 뭉개짐 {m.crush:P0}({m.crushAt:0.00}초) — 먹 스타일 한도 {CrushLimit:P0} 넘음. 가장 짙은 값을 심에만 둔다");
            return row;
        }
        static string Rel(string abs) => abs.StartsWith(Forge.ProjectRoot) ? abs.Substring(Forge.ProjectRoot.Length + 1).Replace('\\', '/') : abs;
    }
}
