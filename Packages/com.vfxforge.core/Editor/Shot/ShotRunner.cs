using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VfxForge.Editor.Seq;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Shot
{
    /// vfx shot: 대본 하나로 한 바퀴. 쓰는 조립표를 굽고(바뀐 것만) 찍으며 키 시각마다 재고, 번호 붙은 판 폴더에 남긴다.
    /// 판 폴더: sheet.png(0.1초 칸), hit_<k>.png(키 −4장 ~ +8장과 +15·+27장, 이펙트 둘레만), metrics.json(점검·축 axes), receipt.json, (--video) shot.mp4.
    public static class ShotRunner
    {
        const float Dt = 1f / 60f;
        public const int SampleEvery = 6, HitBefore = 4, HitAfter = 8;
        /// 맞음 그림에 더 붙이는 늦은 칸(폭발 본체·둘째 박자, 장).
        public static readonly int[] HitExtra = { 15, 27 };
        public const float TailSeconds = 3f / 60f;

        public static object Run(IList<string> files, bool video, bool full, string root = null)=>Run(files,video,full,root,null);
        internal static object Run(IList<string> files,bool video,bool full,string root,string reuseWav)
        {
            files = files.Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
            if (files.Count == 0) return new { error = "file: 대본 경로가 필요하다(쉼표로 여럿)", path = "file" };
            root = string.IsNullOrEmpty(root) ? Abs(ShotStore.DefaultRoot) : Abs(root);
            var shots = new List<Dictionary<string, object>>();
            foreach (var f in files)
            {
                var one = One(f, video, full, root, files.Count==1?reuseWav:null);
                if (one.ContainsKey("error"))
                {
                    // 어느 대본이 틀렸는지, 앞서 찍은 판은 무엇인지 함께 돌려준다
                    one["file"] = f;
                    if (shots.Count > 0) one["shots"] = shots;
                    return one;
                }
                shots.Add(one);
            }
            var all = shots.Count == 1 ? shots[0] : new Dictionary<string, object>
            {
                ["shots"] = shots,
                ["compare"] = Rel(Compare(shots.Select(s => Abs((string)s["sheet"])).ToList(), Path.Combine(Abs((string)shots[0]["dir"]), "compare.png"))),
            };
            // 영상을 달라고 했는데 못 만든 판이 있으면 실패로 끝낸다(찍은 결과는 그대로 싣는다). 경고로만 두면 부르는 쪽이 mp4가 있다고 믿고 넘어간다.
            var noVideo = video ? shots.Where(s => s["video"] == null).Select(s => (string)s["dir"]).ToList() : new List<string>();
            if (noVideo.Count > 0)
            {
                all["error"] = $"video: 영상을 만들지 못했다({string.Join(", ", noVideo)}) → warnings를 본다";
                all["path"] = "video";
            }
            return all;
        }

        static Dictionary<string, object> One(string file, bool video, bool full, string root,string reuseWav)
        {
            var total = Stopwatch.StartNew();
            var steps = new Dictionary<string, double>();
            var warnings = new List<string>();
            var p = Forge.LoadProfile(warnings);
            string abs = Abs(file);
            if (!File.Exists(abs)) return Err($"대본이 없다: {file}", "file");
            string scene = Path.GetFileNameWithoutExtension(abs);
            string text = File.ReadAllText(abs);
            JObject J;
            try { J = JObject.Parse(text); }
            catch (JsonReaderException e) { return Err($"{scene}: {e.Message}", $"json(line {e.LineNumber})"); }
            ReviewCapture review;
            try { review = ReviewCapture.Prepare(J, abs); }
            catch (RecipeError e) { return Err(e.Message, e.Path); }

            // 1. 쓰는 조립표 굽기(바뀐 것만). 하나라도 틀리면 찍지 않는다.
            var sw = Stopwatch.StartNew();
            var bake = BakeScene(J, p, warnings);
            if (bake.error != null) return Err(bake.error, bake.path, bake.problems);
            var hashes = bake.hashes; var rules = bake.rules;
            if (review?.SourceHash is string refHash) bake.sources[ReviewCapture.RefKey] = refHash;
            steps["bake"] = Math.Round(sw.Elapsed.TotalMilliseconds);
            sw.Restart();
            var dependencies = ShotDependencies.Capture(J,p);
            var inputHash = ShotDependencies.SceneHash(J);
            steps["dependencies"] = Math.Round(sw.Elapsed.TotalMilliseconds);

            // 2. 찍으며 재기
            string dir = ShotStore.Next(root, scene);
            string framesDir = video ? Path.Combine(dir, "frames") : null;
            var measured = new List<Task<FrameStat>>();
            var hits = new Dictionary<int, List<(float dt, Texture2D tex)>>();
            var boxes = new Dictionary<int, RectInt>();
            var cams = new List<CamSample>();
            int W = 0, H = 0;
            sw.Restart();
            SeqResult res;
            try
            {
                res = Seq.Seq.Render(J, scene, new SeqOptions
                {
                    sheet = Path.Combine(dir, "sheet.png"), sheetStep = 0.1f, outDir = framesDir,
                    onResolved = script => review?.Resolve(script),
                    onFrame = f =>
                    {
                        var ct = f.stage.Camera.transform;
                        cams.Add(new CamSample { wall = f.wall, pos = ct.position, rot = ct.rotation, fov = f.stage.Camera.fieldOfView });
                        OnFrame(f, measured, hits, boxes, ref W, ref H, review?.Capture(f, dir) == true ? review : null);
                    },
                });
            }
            catch (Exception e) { return Abandon(e); }
            // 무슨 예외든 키 그림·재는 일·반쯤 찍은 폴더를 치운다(검토 12-12 4단계: 전에는 렌더의 RecipeError만 치웠다)
            Dictionary<string, object> Abandon(Exception e)
            {
                foreach (var l in hits.Values) foreach (var c in l) if (c.tex != null) Object.DestroyImmediate(c.tex);
                try { Task.WaitAll(measured.ToArray()); } catch (AggregateException) { }
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return e is RecipeError re ? Err(re.Message, re.Path) : Err($"찍다 멈춤({e.GetType().Name}): {e.Message}", "shot");
            }
            List<FrameStat> stats;
            List<FrameStat> sampled;
            var hitFiles = new List<string>();
            List<List<float>> hitCells;
            try
            {
                sampled = Gather(measured);
                // 검수 지점을 바꿔도 기존 검사·축에 들어가는 표본은 바뀌지 않는다.
                stats = review == null ? sampled : sampled.Where(s => !review.extraSamples.Contains(s.wall)).ToList();
                steps["render"] = Math.Round(sw.Elapsed.TotalMilliseconds);
                warnings.AddRange(res.warnings);

                // 3. 키 둘레 확대 그림
                // 칸 시각(키 기준 벽 초): 그림을 읽을 때 어느 칸이 +15·+27장인지
                hitCells = hits.Keys.OrderBy(x => x).Select(k => hits[k].Select(c => c.dt).OrderBy(d => d).ToList()).ToList();
                foreach (var k in hits.Keys.OrderBy(x => x))
                {
                    var path = Path.Combine(dir, $"hit_{k}.png");
                    Hit(hits[k], boxes.TryGetValue(k, out var b) ? b : new RectInt(0, 0, W, H), W, H, path, k);
                    hitFiles.Add(Rel(path));
                }
            }
            catch (Exception e) { return Abandon(e); }

            // 4. 점검과 고칠 제안
            // 키: 멈춤(역할·길이·헛침 거리·화면 접촉점). 멈춤이 없으면 첫 대본 fx 시각(light).
            var keys = res.keys.Count > 0
                ? res.keys.Select((h, i) => new ShotKey { wall = h.wall, stop = h.dur, role = h.role ?? "light",
                    bladeGap = i < res.keyHits.Count ? res.keyHits[i].bladeGap : -1f, fxGap = i < res.keyHits.Count ? res.keyHits[i].fxGap : -1f,
                    contact = i < res.keyHits.Count ? res.keyHits[i].contact : new Vector2(-1f, -1f) }).ToList()
                : res.keyWalls.Select(w => new ShotKey { wall = w }).ToList();
            var lim = new ShotLimits();
            var findings = ShotChecks.Run(stats, keys, lim);
            foreach (var cast in res.castHands)
            {
                bool wrongEvent = cast.eventHand != null && cast.eventHand != "both" && cast.hand != cast.eventHand;
                if (!cast.whereMatches || wrongEvent || !cast.originGap.HasValue || cast.originGap > SeqCastHand.Tolerance + 1e-5f)
                    findings.Add(new ShotFinding { check = "cast_hand", scene = cast.scene ?? cast.at, wall = cast.wall ?? 0,
                        value = cast.originGap ?? -1, limit = SeqCastHand.Tolerance, message = string.Join(" / ", cast.warnings) });
            }
            findings.AddRange(BodyChecks.Run(res.bodies, lim)); // 뜬 몸·발 미끄럼·튀는 돌기·대본 이동 끌림(장면 전체, 키와 무관)
            findings.AddRange(ShotChecks.AirSwings(res.swings, lim)); // 허공 베기
            var notes = new List<string>(); // 틀림도 의견도 아닌 안내: 의도를 안 적은 바닥 문양과 몸의 거리, 동작 쓰임
            findings.AddRange(CenterChecks.Run(res.grounds, res.keys.Select(h => (h.scene, h.by)).ToList(), notes));
            notes.AddRange(ActingNotes.Backward(res.bodies)); // 뒷걸음질
            notes.AddRange(ActingNotes.Strikes(res.strikes)); // 맞는 동작으로 때림
            var axes = ShotAxes.Compute(stats, keys, ShotChecks.Peaks(stats, keys, lim), res.cues, res.shakes, cams, H > 0 ? W / (float)H : 16f / 9f, lim);
            var ctx = new PatchContext
            {
                script = J, resolved = res.script, profile = p, scenePath = Rel(abs), stops = res.keys.Select(h => h.scene).ToList(),
                keyActors = res.keys.Select(h => (h.by, h.on)).ToList(),
                recipeOf = n => { try { return RecipeFiles.Read(p, n); } catch (RecipeError) { return null; } },
                recipeFile = n => { var f = RecipeFiles.PathOf(p, n); return f == null ? n : Rel(f); },
            };

            // 5. 영상
            string mp4 = null;
            bool soundReused=false;
            JObject sound = null;
            if (video && res.rendered > 0)
            {
                sw.Restart();
                mp4 = Path.Combine(dir, "shot.mp4");
                string wav = null;
                try
                {
                    var cues=Bind.Media.ShiftCues(res.cues,res.wallFrom);
                    var cueKeys=Bind.Media.KeyRows(res.keys,res.wallFrom);
                    float seconds=res.wall-res.wallFrom;
                    string output=Path.Combine(dir,"shot.wav");
                    if(reuseWav!=null)soundReused=FlowRemix.TryReuseAudio(reuseWav,dir,cues,cueKeys,seconds);
                    wav=soundReused?output:Bind.Media.Sound(cues,seconds,output,null,p,cueKeys);
                }
                catch (RecipeError e)
                {
                    // 소리를 못 만든 판(모든 소리 파일이 없을 때 등)은 소리 없는 영상이 된다: 틀림으로 내서 승인을 막는다(검토 12-12 2단계)
                    warnings.Add($"소리 못 만듦: {e.Message}");
                    findings.Add(new ShotFinding { check = "sound_failed", value = 1f, limit = 0f, message = $"소리를 만들지 못해 소리 없는 영상이다: {e.Message} → 대본·묶음의 sound(파일 경로·조립표 이름)를 고친다" });
                }
                // 소리 재기(sfx.py가 shot.json·shot.png를 남긴다): metrics.sound, 키 셋 이상이면 sound_margin·sound_gap
                var sj = wav != null ? Path.ChangeExtension(wav, ".json") : null;
                if (sj != null && File.Exists(sj))
                {
                    try { sound = JObject.Parse(File.ReadAllText(sj)); findings.AddRange(ShotChecks.Sound(sound, res.keys.Count, lim)); }
                    catch (JsonException e) { warnings.Add($"소리 재기를 못 읽음: {e.Message}"); }
                }
                try { Bind.Media.Encode(framesDir,60,wav,mp4,p,res.flow.Count>0?res.rendered:0); }
                catch (RecipeError e) { warnings.Add($"영상 못 만듦: {e.Message}"); mp4 = null; }
                if (mp4 != null && Directory.Exists(framesDir)) Directory.Delete(framesDir, true); // 영상이 있으면 장 PNG는 지운다(수백 MB)
                steps["video"] = Math.Round(sw.Elapsed.TotalMilliseconds);
            }

            // 소리 검사(빠진 소리 파일·sound_gap·sound_margin)까지 넣어 나누고 고칠 제안을 만든다
            var split = Split(findings, full);
            var patches = split.shown.SelectMany(fd => ShotPatches.For(fd, ctx).Select(pt => new { fd.check, pt.file, pt.path, pt.from, pt.to, pt.why })).ToList();
            var metrics = new
            {
                keys = res.keyWalls.Select(R).ToList(),
                findings = findings.Select(fd => new { fd.check, fd.error, fd.keyIndex, value = R(fd.value), limit = R(fd.limit), wall = R(fd.wall), scene = R(fd.scene), fd.message }).ToList(),
                notes,
                axes,
                sound,
                hitCells,
                frames = stats.Select(Frame).ToList(),
            };
            JObject reviewInfo = null;
            var report = JObject.FromObject(metrics);
            if (res.castHands.Count > 0) report["castHands"] = JArray.FromObject(res.castHands);
            if (res.flow.Count > 0)
            {
                report["flow"] = JArray.FromObject(res.flow);
                report["audioLength"] = res.wall - res.wallFrom;
                report["renderedFrames"]=res.rendered;
            }
            if (review != null)
            {
                try { reviewInfo = review.Write(dir, scene, mp4 != null, sampled, cams, findings); }
                catch (Exception e) { return Abandon(e); }
                report["review"] = reviewInfo;
            }
            File.WriteAllText(Path.Combine(dir, "metrics.json"), report.ToString(Formatting.Indented));
            double ms = Math.Round(total.Elapsed.TotalMilliseconds);
            ShotStore.WriteReceipt(dir, new ShotReceipt
            {
                version = ShotDependencies.Version, dependencies = dependencies, inputHash = inputHash,
                products = ShotDependencies.Outputs(dir), width = W, height = H, fps = 60,
                scene = Rel(abs), sceneHash = ShotStore.Hash(text), recipeHashes = hashes, sources = bake.sources, stepsMs = steps, ms = ms,
                metrics = reviewInfo == null ? (object)new { metrics.keys, metrics.findings } : new { metrics.keys, metrics.findings, review = reviewInfo },
            });

            var o = new Dictionary<string, object>
            {
                ["dir"] = Rel(dir), ["sheet"] = res.sheet != null ? Rel(res.sheet) : null, ["hits"] = hitFiles,
                ["video"] = mp4 != null ? Rel(mp4) : null,
                ["keys"] = metrics.keys, ["resolved"] = res.resolved,
                ["findings"] = split.findings, ["notes"] = notes, ["opinions"] = full ? (object)split.opinions : split.opinionNote, ["axes"] = axes.summary,
                ["sound"] = sound == null ? null : SoundLine(sound),
                ["patches"] = patches, ["rules"] = rules, ["warnings"] = warnings, ["ms"] = ms, ["steps"] = steps,
            };
            if (reuseWav!=null)o["soundReused"]=soundReused;
            if (full) o["frames"] = metrics.frames;
            if (res.castHands.Count > 0) o["castHands"] = res.castHands;
            if (res.signals.Count > 0) o["signals"] = res.signals;
            if (reviewInfo != null)
            {
                var links = (JObject)reviewInfo.DeepClone();
                links.Remove("files");
                foreach (string field in new[] { "viewer", "manifest" }) links[field] = Rel(Path.Combine(dir, (string)links[field]));
                o["review"] = links;
            }
            return o;
        }

        public class FindingSplit
        {
            /// 틀림("검사: 말"). 늘 보인다.
            public List<string> findings = new List<string>();
            /// 취향 의견("검사: 말"). full일 때만 채운다.
            public List<string> opinions = new List<string>();
            /// full이 아닐 때 숨긴 취향 의견 개수 한 줄(없으면 null).
            public string opinionNote;
            /// 고칠 제안을 낼 대상: full이면 전부, 아니면 틀림만.
            public List<ShotFinding> shown = new List<ShotFinding>();
        }

        /// 촬영 결과의 소리 한 줄. sfx.py가 출처를 세었으면 합성음·녹음 개수와 합성음 이름을 붙인다(시험 03·06: 합성음이 점수를 깎음).
        public static string SoundLine(JObject sound)
        {
            var line = $"소리 {sound["lufs"]} LUFS · TP {sound["truePeak"]} dB · 마무리 여유 {sound["finisherMarginLU"]} LU · 마무리 앞 쉼 {sound["preFinisherGapDb"]} dB · 깨짐 {sound["clipped"]}";
            if (sound["sources"] is JObject src)
            {
                int syn = (int?)src["synth"] ?? 0, rec = (int?)src["recorded"] ?? 0;
                var names = (src["synthNames"] as JArray)?.Select(x => (string)x).ToList() ?? new List<string>();
                line += $" · 녹음 {rec}개 · 합성음 {syn}개" + (names.Count > 0 ? $"({string.Join(", ", names)})" : "");
            }
            return line;
        }

        /// 틀림과 취향 의견을 나눈다. 취향 숫자는 장면 의도에 따라 어긋나는 것이 정상이라 full에서만 목록으로 낸다.
        public static FindingSplit Split(IEnumerable<ShotFinding> all, bool full)
        {
            var o = new FindingSplit();
            int hidden = 0; var names = new List<string>();
            foreach (var fd in all)
            {
                if (fd.error) { o.findings.Add($"{fd.check}: {fd.message}"); o.shown.Add(fd); }
                else if (full) { o.opinions.Add($"{fd.check}: {fd.message}"); o.shown.Add(fd); }
                else { hidden++; if (!names.Contains(fd.check)) names.Add(fd.check); }
            }
            if (!full && hidden > 0) o.opinionNote = $"취향 의견 {hidden}개({string.Join(", ", names)}). 장면 의도에 따라 무시해도 된다. --full로 본다";
            return o;
        }

        /// 대본 fx를 굽은 결과. error가 있으면 찍지 않는다.
        public class SceneBake
        {
            public string error, path;
            public List<string> problems;
            /// 구운 자리(조립표@모습, 변이가 여럿이면 __id) → 굽기 해시
            public Dictionary<string, string> hashes = new Dictionary<string, string>();
            /// "recipe:<이름>"(펼친 조립표)·"look:<이름>"(모습 파일) → 내용 해시. 승인이 찍은 판과 파일이 같은지 본다.
            public Dictionary<string, string> sources = new Dictionary<string, string>();
            public List<string> rules = new List<string>();
        }

        /// 대본이 쓰는 fx를 (조립표, 모습)마다 굽는다(바뀐 것만). vfx shot과 vfx seq가 함께 쓴다.
        /// 다 구운 뒤 fx마다 띄울 프리팹(Seq.FxPrefab)이 이번에 구운 것인지 본다: 없는 변이·변이 안 고름은 찍기 전에 오류.
        public static SceneBake BakeScene(JObject J, Profile p, List<string> warnings)
        {
            var o = new SceneBake();
            var reg = KindRegistry.Load();
            var fxs = (J["fx"] as JArray ?? new JArray()).OfType<JObject>().ToList();
            var looks = new Dictionary<string, Look>();
            var ids = new Dictionary<string, List<string>>();   // 구운 자리 → 변이 id들(기본판은 null)
            var prefabs = new HashSet<string>();
            SceneBake Fail(string error, string path, List<string> problems = null) => new SceneBake { error = error, path = path, problems = problems };
            for (int i = 0; i < fxs.Count; i++)
            {
                string name = (string)fxs[i]["recipe"];
                // prefab fx(산 꾸러미 이펙트)는 굽지 않는다. 파일이 바뀌면 다시 찍도록 내용만 적어 둔다
                if (fxs[i]["prefab"]?.Type == JTokenType.String)
                {
                    string pf = Path.Combine(Forge.ProjectRoot, (string)fxs[i]["prefab"]);
                    if (File.Exists(pf)) o.sources["prefab:" + (string)fxs[i]["prefab"]] = ShotStore.Hash(File.ReadAllText(pf));
                }
                if (string.IsNullOrEmpty(name)) continue;
                string look = Seq.Seq.FxLook(J, fxs[i]), key = Seq.Seq.FxKey(name, look);
                if (ids.ContainsKey(key)) continue;
                RecipeDoc doc;
                try
                {
                    var raw = RecipeFiles.Read(p, name, warnings);
                    o.sources["recipe:" + name] = ShotStore.SourceHash(raw);
                    if (look != null)
                    {
                        if (!looks.TryGetValue(look, out var L))
                        {
                            try { L = looks[look] = LookLoader.Load(look, p); }
                            catch (RecipeError e) { return Fail($"{name}: {e.Message}", fxs[i]["look"] != null ? $"fx[{i}].look" : "look"); }
                            var lf = Path.Combine(Forge.ProjectRoot, p.looks, look + ".json");
                            if (File.Exists(lf)) o.sources["look:" + look] = ShotStore.Hash(File.ReadAllText(lf));
                        }
                        raw = LookApply.Apply(raw, L);
                    }
                    doc = RecipeLoader.FromJObject(raw);
                }
                catch (RecipeError e) { return Fail($"{name}: {e.Message}", e.Path); }
                var problems = RecipeCheck.Run(doc, p, reg);
                if (problems.Count > 0) return Fail($"{name}: {problems[0]}", "recipe", problems);
                o.rules.AddRange(RoleRules.Check(doc, p).Select(h => $"{name}.{h}"));
                var vars = Variants.Expand(doc.raw, Forge.VariantCap, out _);
                ids[key] = new List<string>();
                foreach (var v in vars)
                {
                    var r = Baker.Bake(doc, v, p, $"{p.work.TrimEnd('/')}/{key}", false);
                    o.hashes[vars.Count == 1 ? key : key + "__" + v.id] = r.hash;
                    string vid = v.id == "base" ? null : v.id;
                    ids[key].Add(vid);
                    prefabs.Add(Seq.Seq.FxPrefab(p, name, look, vid));
                }
            }
            for (int i = 0; i < fxs.Count; i++)
            {
                string name = (string)fxs[i]["recipe"];
                if (string.IsNullOrEmpty(name)) continue;
                string look = Seq.Seq.FxLook(J, fxs[i]), vid = (string)fxs[i]["variant"];
                if (prefabs.Contains(Seq.Seq.FxPrefab(p, name, look, vid))) continue;
                var have = ids[Seq.Seq.FxKey(name, look)];
                string list = string.Join(", ", have.Select(x => x ?? "(variant 없이)"));
                return Fail(vid == null ? $"{name}은 변이가 있어 variant를 고른다: {list}" : $"'{vid}' 변이가 {name}에 없다. 있는 것: {list}", $"fx[{i}].variant");
            }
            SetSources(J, p, o.sources);
            return o;
        }

        /// 배우 묶음(set)과 그 묶음이 고르는 조립표·모습도 찍힌 그림을 바꾼다: 승인이 찍은 판과 견줄 수 있게 내용을 적어 둔다.
        /// 없는 파일·틀린 글은 여기서 따지지 않는다(찍는 쪽이 알린다).
        static void SetSources(JObject J, Profile p, Dictionary<string, string> sources)
        {
            string Str(JToken t) => t != null && t.Type == JTokenType.String ? (string)t : null;
            void AddLook(string look)
            {
                if (string.IsNullOrEmpty(look) || sources.ContainsKey("look:" + look)) return;
                string lf = Path.Combine(Forge.ProjectRoot, p.looks, look + ".json");
                if (File.Exists(lf)) sources["look:" + look] = ShotStore.Hash(File.ReadAllText(lf));
            }
            foreach (var a in (J["actors"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string set = Str(a["set"]);
                if (string.IsNullOrEmpty(set)) continue;
                AddLook(Str(a["look"]));
                if (sources.ContainsKey("set:" + set)) continue;
                string sf = Path.Combine(Forge.ProjectRoot, p.sets, set + ".json");
                if (!File.Exists(sf)) continue;
                string text = File.ReadAllText(sf);
                sources["set:" + set] = ShotStore.Hash(text);
                JObject sj;
                try { sj = JObject.Parse(text); }
                catch (JsonReaderException) { continue; }
                AddLook(Str(sj["look"]));
                var names = sj.Descendants().OfType<JProperty>().Where(x => x.Name == "recipe").Select(x => Str(x.Value)).Where(n => !string.IsNullOrEmpty(n)).Distinct();
                foreach (var name in names)
                {
                    if (sources.ContainsKey("recipe:" + name)) continue;
                    try { sources["recipe:" + name] = ShotStore.SourceHash(RecipeFiles.Read(p, name, new List<string>())); }
                    catch (RecipeError) { }
                }
            }
        }

        /// 잰 값은 장 순서대로. 재는 계산은 다른 스레드에서 돌았다.
        static List<FrameStat> Gather(List<Task<FrameStat>> measured)
        {
            try { Task.WaitAll(measured.ToArray()); }
            catch (AggregateException ae) { throw ae.Flatten().InnerExceptions[0]; }
            return measured.Select(t => t.Result).ToList();
        }

        /// 픽셀 재기(장마다 45ms 남짓)는 배열만 쓰므로 다른 스레드에서 돈다. 앞선 것이 너무 밀리면(코어 수 넘게) 기다려 메모리를 묶는다.
        static void Measure(List<Task<FrameStat>> measured, Func<FrameStat> job)
        {
            var open = measured.Where(t => !t.IsCompleted).ToArray();
            if (open.Length >= Math.Max(2, Environment.ProcessorCount)) Task.WaitAny(open);
            measured.Add(Task.Run(job));
        }

        static void OnFrame(SeqFrame f, List<Task<FrameStat>> measured, Dictionary<int, List<(float, Texture2D)>> hits, Dictionary<int, RectInt> boxes, ref int W, ref int H, ReviewCapture selected)
        {
            var keys = f.keyWalls ?? new List<float>();
            bool inKey = keys.Any(K => f.wall >= K - 0.3f - 1e-4f && f.wall <= K + 0.6f + 1e-4f);
            bool tail = f.scene >= f.end - TailSeconds;
            if (!inKey && !tail && f.index % SampleEvery != 0)
            {
                if (selected == null) return;
                selected.extraSamples.Add(f.wall);
            }
            W = f.image.width; H = f.image.height;
            var on = f.image.GetPixels32();
            int w = W, h = H; float scene = f.scene, wall = f.wall; bool stopped = f.stopped;
            var fx = f.live.Where(pl => pl != null).SelectMany(pl => pl.GetComponentsInChildren<Renderer>()).Where(r => r.enabled && CountsAsFx(r)).ToList();
            var off = on;
            if (fx.Count > 0)
            {
                foreach (var r in fx) r.enabled = false;
                var t = f.stage.Render(); off = t.GetPixels32(); Object.DestroyImmediate(t);
                Color32[] bp = null;
                if (inKey && f.actorRenderers != null && f.actorRenderers.Count > 0)
                {
                    var actors = f.actorRenderers.Where(r => r != null && r.enabled).ToList();
                    foreach (var r in actors) r.enabled = false;
                    var bg = f.stage.Render(); bp = bg.GetPixels32(); Object.DestroyImmediate(bg);
                    foreach (var r in actors) r.enabled = true;
                }
                foreach (var r in fx) r.enabled = true;
                var offPx = off;
                Measure(measured, () =>
                {
                    bool[] sil = null;
                    if (bp != null)
                    {
                        sil = new bool[offPx.Length];
                        for (int i = 0; i < offPx.Length && i < bp.Length; i++)
                            sil[i] = Mathf.Abs(offPx[i].r - bp[i].r) + Mathf.Abs(offPx[i].g - bp[i].g) + Mathf.Abs(offPx[i].b - bp[i].b) > 15;
                    }
                    var s = ShotStats.Measure(on, offPx, sil, w, h);
                    s.scene = scene; s.wall = wall; s.stopped = stopped;
                    return s;
                });
            }
            else Measure(measured, () => new FrameStat { scene = scene, wall = wall, stopped = stopped, screenLuma = ShotStats.Measure(on, on, null, w, h).screenLuma });

            for (int k = 0; k < keys.Count; k++)
            {
                float d = f.wall - keys[k];
                bool extra = HitExtra.Any(e => Mathf.Abs(d - e * Dt) < 0.5f * Dt);
                if (!extra && (d < -HitBefore * Dt - 1e-4f || d > HitAfter * Dt + 1e-4f)) continue;
                var copy = new Texture2D(W, H, TextureFormat.RGB24, false);
                copy.SetPixels32(on); copy.Apply();
                if (!hits.TryGetValue(k, out var list)) hits[k] = list = new List<(float, Texture2D)>();
                list.Add(((float)Math.Round(d, 3), copy));
                // 자를 상자는 맞는 순간 ±2장의 이펙트만 본다(뒤에 커지는 큰 겹이 상자를 화면 전체로 키우지 않게).
                if (Mathf.Abs(d) <= 2.5f * Dt)
                {
                    var b = Changed(on, off, W, H);
                    if (b.width > 0) boxes[k] = boxes.TryGetValue(k, out var old) ? Union(old, b) : b;
                }
            }
        }

        /// 이펙트가 또렷하게 바꾼 픽셀(채널 합 60 넘게)의 둘레. 옅은 빛 번짐은 상자를 키우지 않는다.
        /// 재는 이펙트인가: 화면 겹(VfxForge/Screen)은 화면 전체를 덮으니 끈 장에도 켜 두어 이펙트 빛·면적·자리에서 뺀다.
        public static bool CountsAsFx(Renderer r) =>
            !(r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == "VfxForge/Screen");

        static RectInt Changed(Color32[] on, Color32[] off, int w, int h)
        {
            int x0 = w, y0 = h, x1 = -1, y1 = -1;
            for (int i = 0; i < on.Length && i < off.Length; i++)
            {
                if (Mathf.Abs(on[i].r - off[i].r) + Mathf.Abs(on[i].g - off[i].g) + Mathf.Abs(on[i].b - off[i].b) <= 60) continue;
                int x = i % w, y = i / w;
                if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
            }
            return x1 < 0 ? new RectInt(0, 0, 0, 0) : new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }

        static RectInt Union(RectInt a, RectInt b)
        {
            int x0 = Mathf.Min(a.xMin, b.xMin), y0 = Mathf.Min(a.yMin, b.yMin), x1 = Mathf.Max(a.xMax, b.xMax), y1 = Mathf.Max(a.yMax, b.yMax);
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }

        /// 키 둘레 장들을 이펙트 둘레(20% 여백, 화면의 1/4 이상, 화면 비율)로 잘라 한 장에.
        static void Hit(List<(float dt, Texture2D tex)> cells, RectInt box, int W, int H, string path, int k)
        {
            float aspect = W / (float)H;
            float cw = Mathf.Max(box.width * 1.4f, W / 4f), ch = Mathf.Max(box.height * 1.4f, H / 4f);
            if (cw / ch > aspect) ch = cw / aspect; else cw = ch * aspect;
            int w = Mathf.Min(W, Mathf.RoundToInt(cw)), h = Mathf.Min(H, Mathf.RoundToInt(ch));
            int x = Mathf.Clamp(Mathf.RoundToInt(box.center.x - w / 2f), 0, W - w), y = Mathf.Clamp(Mathf.RoundToInt(box.center.y - h / 2f), 0, H - h);
            var crops = new List<Texture2D>();
            try
            {
                var row = new SheetRow { label = $"k{k}" };
                foreach (var c in cells.OrderBy(c => c.dt))
                {
                    var t = new Texture2D(w, h, TextureFormat.RGB24, false);
                    t.SetPixels(c.tex.GetPixels(x, y, w, h)); t.Apply();
                    crops.Add(t);
                    row.cells.Add((c.dt, t));
                }
                int cellW = 228, cellH = Mathf.Max(1, Mathf.RoundToInt(cellW * h / (float)w));
                var sheet = Sheet.Compose(new List<SheetRow> { row }, cellW, cellH, 8);
                File.WriteAllBytes(path, sheet.EncodeToPNG());
                Object.DestroyImmediate(sheet);
            }
            finally
            {
                foreach (var t in crops) Object.DestroyImmediate(t);
                foreach (var c in cells) Object.DestroyImmediate(c.tex);
            }
        }

        /// 여러 장면의 그림판을 위아래로 붙인다.
        static string Compare(List<string> sheets, string outPath)
        {
            var texs = new List<Texture2D>();
            try
            {
                foreach (var s in sheets.Where(File.Exists))
                {
                    var t = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    t.LoadImage(File.ReadAllBytes(s));
                    texs.Add(t);
                }
                int w = texs.Max(t => t.width), h = texs.Sum(t => t.height) + 6 * (texs.Count - 1);
                var o = new Texture2D(w, h, TextureFormat.RGB24, false);
                var fill = Enumerable.Repeat(new Color32(60, 60, 60, 255), w * h).ToArray();
                o.SetPixels32(fill);
                int y = h;
                foreach (var t in texs) { y -= t.height; o.SetPixels(0, y, t.width, t.height, t.GetPixels()); y -= 6; }
                o.Apply();
                File.WriteAllBytes(outPath, o.EncodeToPNG());
                Object.DestroyImmediate(o);
                return outPath;
            }
            finally { foreach (var t in texs) Object.DestroyImmediate(t); }
        }

        static object Frame(FrameStat s) => new
        {
            wall = R(s.wall), scene = R(s.scene), s.stopped, fxLuma = R(s.fxLuma), fxArea = R(s.fxArea), blowout = R(s.blowout),
            edgeCut = R(s.edgeCut), occlusion = R(s.occlusion), screenLuma = R(s.screenLuma), cx = R(s.cx), cy = R(s.cy), s.hues,
        };

        static Dictionary<string, object> Err(string error, string path, List<string> problems = null)
        {
            var d = new Dictionary<string, object> { ["error"] = error, ["path"] = path };
            if (problems != null) d["problems"] = problems;
            return d;
        }

        static float R(float x) => (float)Math.Round(x, 4);
        static string Abs(string path) => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Forge.ProjectRoot, path));
        static string Rel(string abs)
        {
            var full = Path.GetFullPath(abs); var root = Path.GetFullPath(Forge.ProjectRoot);
            return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length + 1).Replace('\\', '/') : full;
        }
    }
}
