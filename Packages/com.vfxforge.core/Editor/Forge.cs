using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// 명령(`unity command vfx …`)과 시험이 부르는 진입점. 모두 JSON으로 바꿀 수 있는 익명 객체를 돌려준다.
    /// 오류는 던지지 않고 { error, path }로 돌려준다(에이전트가 고칠 곳을 바로 알게).
    public static class Forge
    {
        public const int VariantCap = 12;

        /// 시험용: 설정 파일 대신 이 설정을 쓴다.
        public static Profile ProfileOverride;

        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        // ---------- 지키기 ----------

        public static string GuardReason(bool playing, bool compiling, bool updating)
        {
            if (playing) return "Play Mode 중이라 굽거나 찍지 않는다. 멈춘 뒤 다시 부르라";
            if (compiling) return "스크립트 컴파일 중이다. 끝난 뒤 다시 부르라";
            if (updating) return "에셋 가져오기 중이다. 끝난 뒤 다시 부르라";
            return null;
        }

        static string Guard() => GuardReason(EditorApplication.isPlayingOrWillChangePlaymode, EditorApplication.isCompiling, EditorApplication.isUpdating);

        // ---------- 명령 ----------

        /// 굽고(_Work), 찍고, 잰다. 기본은 첫 시나리오, scenario "all"이면 전부.
        /// look을 주면 그 모습으로 칸 색·결·밝기를 풀어 굽는다(원형처럼 칸 이름을 쓰는 조립표를 하나만 볼 때).
        public static object Try(string name, string times = null, string camera = null, string scenario = null, string variant = null, string look = null) =>
            Safe(() => Run(name, times, camera, scenario, variant, true, true, look));

        public static object Snap(string name, string times = null, string camera = null, string scenario = null, string variant = null, string look = null) =>
            Safe(() => Run(name, times, camera, scenario, variant, true, false, look));

        public static object Measure(string name, string scenario = null, string variant = null) =>
            Safe(() => Run(name, null, null, scenario, variant, false, true));

        /// 고른 조립표를 설정의 출력 폴더에 굽는다. variants가 남아 있으면 거절.
        public static object Build(string name) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            var sw = Stopwatch.StartNew();
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            var (doc, err) = LoadChecked(name, p, warnings);
            if (err != null) return err;
            var vars = Variants.Expand(doc.raw, VariantCap, out _);
            if (vars.Count != 1 || vars[0].id != "base")
                return new { error = "variants가 남아 있다. 고른 값을 조립표에 적고 variants를 지운 뒤 build 하라", path = "variants" };
            var r = Baker.Bake(doc, vars[0], p, p.output, false);
            // 만들 때 프로파일링(12-11): 구운 프리팹을 Profiles/_made.json에 적는다
            try { AssetProfile.RecordMade(r.prefabPath); }
            catch (Exception e) { warnings.Add($"프로파일 기록 못 함: {e.Message}"); }
            return new { prefab = r.prefabPath, parts = r.partsPath, r.skipped, r.hash, ms = Ms(sw), warnings };
        });

        /// 폴더의 조립표를 모두 굽는다(게임이 쓸 프리팹 한 벌). 먼저 모두 검사하고, 하나라도 틀리면 아무것도 굽지 않고 틀린 곳을 전부 돌려준다.
        /// recipes·output·prefix를 비우면 설정값. 게임 쪽 Editor 코드에서 바로 불러도 된다.
        public static object BuildAll(string recipes = null, string output = null, string prefix = null) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            var sw = Stopwatch.StartNew();
            var warnings = new List<string>();
            var p = LoadProfile(warnings).Clone();
            if (!string.IsNullOrEmpty(recipes)) p.recipes = recipes.Replace('\\', '/').TrimEnd('/');
            if (!string.IsNullOrEmpty(output)) p.output = output.Replace('\\', '/').TrimEnd('/');
            if (prefix != null && prefix.Length > 0) p.outputPrefix = prefix;
            if (!p.output.StartsWith("Assets/") && p.output != "Assets") return new { error = $"'{p.output}'에는 구울 수 없다. 프로젝트의 Assets/ 아래 폴더를 준다", path = "output" };
            if (!Directory.Exists(Path.Combine(ProjectRoot, p.recipes))) return new { error = $"조립표 폴더가 없다: {p.recipes}", path = "recipes" };
            var names = RecipeNames(p);
            if (names.Count == 0) return new { error = $"조립표(*.json)가 하나도 없다: {p.recipes}", path = "recipes" };

            var problems = new List<string>();
            var docs = new List<(string name, RecipeDoc doc, VariantDoc v)>();
            var reg = KindRegistry.Load();
            foreach (var n in names)
            {
                try
                {
                    var doc = RecipeLoader.FromJObject(RecipeFiles.Read(p, n, warnings));
                    var bad = RecipeCheck.Run(doc, p, reg);
                    problems.AddRange(bad.Select(x => $"{n}: {x}"));
                    if (bad.Count > 0) continue;
                    var vars = Variants.Expand(doc.raw, VariantCap, out _);
                    if (vars.Count != 1 || vars[0].id != "base") problems.Add($"{n}: variants가 남아 있다. 고른 값을 적고 variants를 지운다");
                    else docs.Add((n, doc, vars[0]));
                }
                catch (RecipeError e) { problems.Add($"{n}: {e.Message}"); }
            }
            if (problems.Count > 0) return new { error = $"조립표 {names.Count}개 중 고칠 곳 {problems.Count}군데. 아무것도 굽지 않았다: {problems[0]}", path = "recipes", problems, warnings };

            var baked = new List<object>();
            foreach (var (n, doc, v) in docs)
            {
                // params 값의 잘못은 구우면서 드러난다: 멈추지 않고 나머지도 구워 한 번에 알린다
                try
                {
                    var r = Baker.Bake(doc, v, p, p.output, false);
                    baked.Add(new { name = n, prefab = r.prefabPath, r.skipped });
                    try { AssetProfile.RecordMade(r.prefabPath); }
                    catch (Exception e) { warnings.Add($"{n}: 프로파일 기록 못 함: {e.Message}"); }
                }
                catch (RecipeError e) { problems.Add($"{n}: {e.Message}"); }
            }
            if (problems.Count > 0) return new { error = $"조립표 {names.Count}개 중 {problems.Count}개를 못 구웠다: {problems[0]}", path = "recipes", problems, baked, warnings };
            return new { baked, p.output, ms = Ms(sw), warnings };
        });

        public static object Check(string name = null, string set = null, string look = null) => Safe(() =>
        {
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            if (!string.IsNullOrEmpty(set))
            {
                var s = SetLoader.Load(set, p);
                var problems = SetLoader.Check(s, p);
                string ln = string.IsNullOrEmpty(look) ? s.look : look;
                if (string.IsNullOrEmpty(ln)) throw new RecipeError(s.Prefix + ".look", "모습이 없다. 묶음에 look을 적거나 --look을 준다");
                var L = LookLoader.Load(ln, p);
                var pro = problems.Count > 0 ? new List<string>() : ProRules.CheckSet(s, L, n =>
                    RecipeFiles.Exists(p, n) ? RecipeFiles.Read(p, n) : null, p);
                return new { set, look = ln, style = L.style, ok = problems.Count == 0 && pro.Count == 0, problems, pro, warnings };
            }
            var names = string.IsNullOrEmpty(name) ? RecipeNames(p) : new List<string> { name };
            var reg = KindRegistry.Load();
            var list = new List<object>();
            // --look: 칸 이름 색(core …)을 그 모습으로 풀어 검사한다(원형은 칸 이름으로 색을 적는다)
            var LK = string.IsNullOrEmpty(look) ? null : LookLoader.Load(look, p);
            foreach (var n in names)
            {
                try
                {
                    var raw = RecipeFiles.Read(p, n);
                    var doc = RecipeLoader.FromJObject(LK != null ? LookApply.Apply(raw, LK) : raw);
                    var problems = RecipeCheck.Run(doc, p, reg);
                    int count = 0; bool capped = false;
                    if (problems.Count == 0) count = Variants.Expand(doc.raw, VariantCap, out capped).Count;
                    var rules = problems.Count == 0 ? RoleRules.Check(doc, p).Select(h => h.ToString()).ToList() : new List<string>();
                    list.Add(new { name = n, ok = problems.Count == 0, problems, rules, variants = count, capped });
                }
                catch (RecipeError e) { list.Add(new { name = n, ok = false, problems = new[] { e.Message } }); }
            }
            return new { recipes = list, look = LK != null ? look : null, warnings };
        });

        public static object List() => Safe(() =>
        {
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            return new
            {
                kinds = KindRegistry.Load().Ids.OrderBy(x => x).ToList(),
                recipes = RecipeNames(p),
                materials = MaterialFactory.Names.Concat(p.materials.Keys).Distinct().ToList(),
                palette = p.palette.Keys.ToList(),
                cameras = p.cameras.Keys.ToList(),
                profile = ProfileOverride != null ? "(시험 설정)" : ProfileLoader.RelPath,
                profileExists = ProfileOverride != null || File.Exists(Path.Combine(ProjectRoot, ProfileLoader.RelPath)),
                folders = new { p.recipes, p.work, p.output, p.textures, p.refs, p.rules },
                warnings,
            };
        });

        /// 겹 종류의 params 설명. kind를 비우면 전부.
        public static object Layer(string kind = null) => Safe(() =>
        {
            var reg = KindRegistry.Load();
            var ids = string.IsNullOrEmpty(kind) ? reg.Ids.OrderBy(x => x).ToList() : new List<string> { kind };
            var list = new List<object>();
            foreach (var id in ids)
            {
                if (!reg.TryGet(id, out var k)) return new { error = $"'{id}'은 모르는 종류({string.Join(", ", reg.Ids)})", path = "kind" };
                list.Add(new { kind = id, @params = k.Params.Select(d => new { d.name, d.type, @default = d.def, d.meaning }).ToList() });
            }
            return new { kinds = list };
        });

        /// 두 그림 비교(게임 화면 대 미리보기 등). 나란히 붙인 그림을 Logs/VfxForge/compare/에 둔다.
        public static object Compare(string a, string b) => Safe(() =>
        {
            string pa = Abs(a), pb = Abs(b);
            var outPng = SheetPath("compare");
            var r = VfxForge.Editor.Compare.Run(pa, pb, outPng);
            return new { image = outPng, meanDiff = R(r.meanDiff), regionDiff = r.regionDiff.Select(R).ToArray(), lumaA = R(r.lumaA), lumaB = R(r.lumaB) };
        });

        /// 동작(FBX·.anim·폴더)을 틀어 사건 기록 에셋과 확인 그림을 만든다.
        public static object Motion(string rig, string clip) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            if (string.IsNullOrEmpty(clip)) return new { error = "clip: 동작 FBX·.anim 경로나 폴더가 필요하다", path = "clip" };
            var r = RigLoader.Load(rig, p);
            var folder = clip.TrimEnd('/');
            var items = AssetDatabase.IsValidFolder(folder)
                ? AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(x => x).ToList()
                : new List<string> { clip };
            if (items.Count == 0) return new { error = $"'{clip}' 폴더에 동작이 없다", path = "clip" };
            var motions = new List<object>();
            foreach (var item in items)
                foreach (var m in MotionBake.Bake(r, item, p, warnings))
                    motions.Add(new
                    {
                        clip = m.name, source = item, asset = m.asset, length = R(m.track.length),
                        events = m.track.events.Select(e => new
                        {
                            e.kind, e.index, e.blade, time = R(e.time), start = R(e.start), end = R(e.end),
                            speed = R(e.speed), strength = R(e.strength), angle = R(e.angle), radius = R(e.radius),
                        }),
                        png = m.png, m.ms,
                    });
            return new { motions, warnings };
        });

        public static object MotionList(string rig, string folder) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            var r = VfxForge.Editor.MotionList.Run(RigLoader.Load(rig, p), folder, p, warnings);
            return new { r.file, r.baked, count = r.items.Count, items = r.items.Select(i => $"{i.clip} {i.length:0.##}s {(i.inPlace ? "제자리" : $"뿌리 ({i.rootMove[0]:0.##},{i.rootMove[1]:0.##})m {i.rootTurn:0}°")}: {string.Join(", ", i.events.Select(e => $"{e.kind}{(e.dir != null && e.dir != e.kind ? "/" + e.dir : "")}@{e.contact:0.##}{(e.recovery ? "(회수)" : "")}"))}{(i.lie != null ? $" · 바닥에 누움 {i.lie[0]:0.#}~{i.lie[1]:0.#}초(맞고 쓰러지는 동작일 수 있다)" : "")}").ToList(), warnings };
        });

        /// 대본 배우 0번에 대본 clips를 하나씩 입혀 몸 뿌리가 처음·가운데·끝에 어디 있는지와 뿌리 길(루트 모션)을 줄마다 낸다.
        public static object Roots(string file) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            return new { roots = VfxForge.Editor.Seq.Seq.Roots(file).Split('\n') };
        });

        /// 묶음·모습·그 레시피를 Styles/<name>/에 복사하고 요약을 남긴다.
        public static object StyleSave(string name, string set, string look, string note) => Safe(() =>
        {
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            if (string.IsNullOrEmpty(set)) throw new RecipeError("--set", "묶음 이름이 필요하다");
            return new { style = StyleRecord.Save(name, set, look, note, p), folder = $"{p.styles}/{name}", warnings };
        });

        public static object StyleList() => Safe(() =>
        {
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            return new { styles = StyleRecord.List(p), warnings };
        });

        /// 기록을 새 이름의 묶음·모습·레시피로 풀어 놓는다. mix: "<다른 스타일>:<0~1>".
        public static object StyleUse(string name, string asName, string mix) => Safe(() =>
        {
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            string other = null; float k = 0f;
            if (!string.IsNullOrEmpty(mix))
            {
                int c = mix.LastIndexOf(':');
                if (c <= 0 || !float.TryParse(mix.Substring(c + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out k))
                    throw new RecipeError("--mix", "<다른 스타일>:<0~1> 꼴이어야 한다(예: ink:0.3)");
                other = mix.Substring(0, c);
            }
            var r = StyleRecord.Use(name, asName, other, k, p);
            AssetDatabase.Refresh();
            return new { used = r, warnings };
        });

        // sfx.py writes .json and .png alongside its WAV. Keep them in the frame folder so
        // e.g. scene.mp4 beside scene.json never replaces the input scene or scene.png.
        static string SeqOutputs(string file, string outDir, string sheet, string mp4)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(Abs(file)) };
            void Check(string path, string field, string ext)
            {
                string full = Path.GetFullPath(Abs(path));
                if (!full.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || !paths.Add(full) || Directory.Exists(full) || File.Exists(full))
                    throw new RecipeError(field, $"다른 파일과 겹치지 않는 새 {ext} 경로가 필요하다. {path}");
            }
            if (!string.IsNullOrEmpty(sheet))
            {
                Check(sheet, "sheet", ".png");
                if (!string.IsNullOrEmpty(outDir) && string.Equals(Path.GetDirectoryName(Path.GetFullPath(Abs(sheet))),
                    Path.GetFullPath(Abs(outDir)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                    && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(sheet), @"^[fF][0-9]{4,}\."))
                    throw new RecipeError("sheet", "장 PNG와 같은 파일명은 쓸 수 없다");
            }
            if (mp4 == null) return null;
            Check(mp4, "video", ".mp4");
            string wav = Path.Combine(Abs(outDir), "audio.wav");
            foreach (string ext in new[] { ".wav", ".json", ".png", ".cues.json", ".keys.json" })
                Check(Path.ChangeExtension(wav, ext), "out", ext);
            return wav;
        }

        /// 대본(JSON)으로 싸움 한 편을 찍는다. sheet가 있으면 step초마다 한 칸, outDir가 있으면 매 장 PNG,
        /// video가 있으면 장들을 소리(큐)와 함께 mp4로(outDir가 비면 영상 옆 <이름>_frames).
        public static object Seq(string file, float from, float to, string outDir, string sheet, float step, string video = "",
            bool wallClock = false, string solo = null, string hide = null) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            if (string.IsNullOrEmpty(file)) return new { error = "file: 대본 경로가 필요하다", path = "file" };
            string mp4 = string.IsNullOrEmpty(video) ? null : Abs(video);
            bool wantVideo = mp4 != null;
            if (mp4 != null && string.IsNullOrEmpty(outDir)) outDir = Path.Combine(Path.GetDirectoryName(mp4), Path.GetFileNameWithoutExtension(mp4) + "_frames");
            if (string.IsNullOrEmpty(outDir) && string.IsNullOrEmpty(sheet)) sheet = SheetPath("seq_" + Path.GetFileNameWithoutExtension(file));
            string audioPath = SeqOutputs(file, outDir, sheet, mp4);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // 대본 fx를 vfx shot과 같은 자리(조립표@모습, 변이)에 굽는다(바뀐 것만). 틀리면 찍지 않는다.
            var J = VfxForge.Editor.Seq.Seq.Load(file);
            var bakeWarnings = new List<string>();
            var p = LoadProfile(bakeWarnings);
            var bake = VfxForge.Editor.Shot.ShotRunner.BakeScene(J, p, bakeWarnings);
            if (bake.error != null) return new { error = bake.error, path = bake.path, bake.problems };
            var r = VfxForge.Editor.Seq.Seq.Render(J, Path.GetFileNameWithoutExtension(file), new VfxForge.Editor.Seq.SeqOptions
            {
                from = from, to = to, wallClock = wallClock, solo = solo, hide = hide,
                outDir = string.IsNullOrEmpty(outDir) ? null : Abs(outDir),
                sheet = string.IsNullOrEmpty(sheet) ? null : Abs(sheet),
                sheetStep = step > 0f ? step : 0.1f,
            });
            r.warnings.InsertRange(0, bakeWarnings);
            (int begin, int end)? window = wallClock ? (VfxForge.Editor.Seq.Seq.OutputFrame(from), r.frames) : null;
            if (mp4 != null && r.rendered > 0)
            {
                string wav = null;
                try { wav = VfxForge.Editor.Bind.Media.Sound(VfxForge.Editor.Bind.Media.ShiftCues(r.cues, r.wallFrom, window),
                    r.wall - r.wallFrom, audioPath, null, p, VfxForge.Editor.Bind.Media.KeyRows(r.keys, r.wallFrom, window)); }
                catch (RecipeError e) { r.warnings.Add($"소리 못 만듦: {e.Message}"); }
                try { VfxForge.Editor.Bind.Media.Encode(r.outDir, 60, wav, mp4, p); }
                catch (RecipeError e) { r.warnings.Add($"영상 못 만듦: {e.Message}"); mp4 = null; }
            }
            else mp4 = null;
            var cues = r.cues.Where(c => !window.HasValue || VfxForge.Editor.Seq.Seq.InWindow(c.wall, window.Value)).Select(c =>
                new { wall = R(c.wall), c.kind, c.recipe, c.cueId, c.sound, strength = R(c.strength) });
            double ms = Math.Round(sw.Elapsed.TotalMilliseconds);
            // 영상을 달라고 했는데 못 만들었으면 실패로 끝낸다(찍은 결과는 그대로 싣는다). 경고로만 두면 부르는 쪽이 mp4가 있다고 믿고 넘어간다.
            if (wantVideo && mp4 == null)
                return new
                {
                    error = "video: 영상을 만들지 못했다 → warnings를 본다", path = "video",
                    sheet = r.sheet, outDir = r.outDir, video = mp4, r.frames, r.rendered, cues, r.resolved, r.warnings, r.probe, ms,
                };
            if (r.rendered == 0) return new { error = "지정 구간에 출력할 장이 없다", path = "from" };
            return new { sheet = r.sheet, outDir = r.outDir, video = mp4, r.frames, r.rendered, r.wallFrom, r.wall, cues, r.resolved, r.warnings, r.probe, ms };
        });

        /// 똑같은 대본에서 전 구간과 벽시계 0.5초만 그린 결과를 비교한다. 승인용 촬영 기록은 쓰지 않는다.
        public static object SeqBench(string file, float from) => Safe(() =>
        {
            var guard = Guard(); if (guard != null) return new { error = guard };
            var j = VfxForge.Editor.Seq.Seq.Load(file);
            var warnings = new List<string>();
            var bake = VfxForge.Editor.Shot.ShotRunner.BakeScene(j, LoadProfile(warnings), warnings);
            if (bake.error != null) return new { error = bake.error, path = bake.path, bake.problems };
            return VfxForge.Editor.Seq.SeqBench.Run(j, Path.GetFileNameWithoutExtension(file), from, warnings);
        });

        /// 대본 한 바퀴: 쓰는 조립표를 굽고 찍고 키 시각마다 재서 번호 붙은 판 폴더에 남긴다. files는 쉼표로 여럿(나란히 견줌).
        public static object Shot(string files, bool video, bool full) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            if (string.IsNullOrEmpty(files)) return new { error = "file: 대본 경로가 필요하다", path = "file" };
            var r = VfxForge.Editor.Shot.ShotRunner.Run(files.Split(','), video, full);
            AssetDatabase.Refresh();
            return r;
        });

        public static object Compose(string file, string pick = null, bool plan = false, bool shoot = false, bool video = false, bool full = false) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            if (string.IsNullOrWhiteSpace(file)) return new { error = "연출 기획서 파일이 필요하다", path = "file" };
            var r = VfxForge.Editor.Shot.Compose.Run(file, LoadProfile(new List<string>()), pick, plan, shoot, video, full);
            if (!plan) AssetDatabase.Refresh();
            return r;
        });

        /// 사용자가 좋다고 한 판을 남긴다: 대본·평평한 조립표·묶음·모습·가장 최근 판의 잰 값·사용자 말.
        public static object Approve(string file, string note, string accept = null) => Safe(() =>
        {
            var warnings = new List<string>();
            var r = VfxForge.Editor.Shot.Approve.Run(file, note, LoadProfile(warnings), null, accept);
            AssetDatabase.Refresh();
            return r;
        });

        /// 원형·장면 틀 목록: "이름 — 한 줄 요약 [상태]".
        public static object Archetypes() => Safe(() =>
        {
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            var l = VfxForge.Editor.Shot.Templates.List(p);
            return new { items = l.Select(x => $"{x.name} — {(x.summary.Length > 0 ? x.summary : "(about 없음)")} [{(x.status.Length > 0 ? x.status : "?")}]").ToList(), archetypes = p.archetypes, scenes = p.scenes, warnings };
        });

        /// 원형이면 about과 이어받는 조립표 틀, 장면 틀이면 대본.
        public static object Template(string name) => Safe(() =>
        {
            var warnings = new List<string>();
            return VfxForge.Editor.Shot.Templates.Get(LoadProfile(warnings), name);
        });

        /// 캐릭터 하나가 동작을 무대대로 틀고 묶음·모습대로 이펙트를 띄워 그림판·영상(소리)·잰 값을 낸다.
        public static object Bind(string rig, string clip, string set, string look, string stage, string camera, string outDir) => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            return VfxForge.Editor.Bind.Bind.Run(rig, clip, set, look, stage, camera, outDir);
        });

        /// _Work를 지우고, 출력 폴더가 쓰지 않는 텍스처를 지운다.
        public static object Clean() => Safe(() =>
        {
            var g = Guard(); if (g != null) return new { error = g };
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            var removed = new List<string>();
            if (AssetDatabase.IsValidFolder(p.work.TrimEnd('/'))) { AssetDatabase.DeleteAsset(p.work.TrimEnd('/')); removed.Add(p.work.TrimEnd('/')); }
            var used = new HashSet<string>();
            if (AssetDatabase.IsValidFolder(p.output.TrimEnd('/')))
            {
                var assets = AssetDatabase.FindAssets("", new[] { p.output.TrimEnd('/') }).Select(AssetDatabase.GUIDToAssetPath).ToArray();
                foreach (var d in AssetDatabase.GetDependencies(assets, true)) used.Add(d);
            }
            int kept = 0;
            var texFolder = p.textures.TrimEnd('/');
            if (AssetDatabase.IsValidFolder(texFolder))
                foreach (var path in AssetDatabase.FindAssets("t:Texture2D", new[] { texFolder }).Select(AssetDatabase.GUIDToAssetPath).ToList())
                {
                    if (!Path.GetFileName(path).StartsWith("tex_")) continue;
                    if (used.Contains(path)) { kept++; continue; }
                    AssetDatabase.DeleteAsset(path);
                    removed.Add(path);
                }
            return new { removed, kept, warnings };
        });

        // ---------- 안쪽 ----------

        static object Run(string name, string times, string camera, string scenario, string variant, bool snap, bool measure, string look = null)
        {
            var g = Guard(); if (g != null) return new { error = g };
            var total = Stopwatch.StartNew();
            var warnings = new List<string>();
            var p = LoadProfile(warnings);
            var (doc, err) = LoadChecked(name, p, warnings, look);
            if (err != null) return err;
            warnings.AddRange(RoleRules.Check(doc, p).Select(h => h.ToString()));
            if (doc.layers.Any(l => l.kind == "light") && string.IsNullOrEmpty(p.ground.material))
                warnings.Add("light: 기본 미리보기 바닥은 빛을 받지 않는 색판이라 빛 겹이 안 보인다. 설정 ground.material에 URP Lit 재질을 주거나 배경이 있는 대본으로 vfx shot을 찍어 본다");
            var vars = Variants.Expand(doc.raw, VariantCap, out bool capped);
            if (capped) warnings.Add($"variants: 조합이 {VariantCap}개를 넘어 앞 {VariantCap}개만 굽는다");
            if (!string.IsNullOrEmpty(variant))
            {
                vars = vars.Where(v => v.id == variant).ToList();
                if (vars.Count == 0) return new { error = $"'{variant}' 안이 없다", path = "variant" };
            }
            List<ScenarioSpec> scs;
            if (string.IsNullOrEmpty(scenario)) scs = new List<ScenarioSpec> { doc.scenarios[0] };
            else if (scenario == "all") scs = doc.scenarios;
            else
            {
                scs = doc.scenarios.Where(s => s.name == scenario).ToList();
                if (scs.Count == 0) return new { error = $"'{scenario}' 시나리오가 없다({string.Join(", ", doc.scenarios.Select(s => s.name))})", path = "scenarios" };
            }
            var ts = ParseTimes(times) ?? p.times;
            p.Camera(camera);

            var sw = Stopwatch.StartNew();
            var baked = new List<(VariantDoc v, BakeResult r, GameObject prefab)>();
            foreach (var v in vars)
            {
                var r = Baker.Bake(doc, v, p, $"{p.work.TrimEnd('/')}/{name}", false);
                baked.Add((v, r, AssetDatabase.LoadAssetAtPath<GameObject>(r.prefabPath)));
            }
            double bakeMs = sw.Elapsed.TotalMilliseconds;

            string sheetPath = null;
            sw.Restart();
            if (snap)
            {
                var rows = new List<SheetRow>();
                var frames = new List<Texture2D>();
                try
                {
                    using (var stage = new PreviewStage(p, camera, p.cellW, p.cellH, warnings))
                        foreach (var b in baked)
                            foreach (var sc in scs)
                            {
                                var res = Simulation.Run(b.prefab, sc, ts, p, stage, false);
                                frames.AddRange(res.frames);
                                var row = new SheetRow { label = scs.Count > 1 ? $"{b.v.id} {sc.name}" : b.v.id };
                                for (int i = 0; i < res.frames.Count; i++) row.cells.Add((res.times[i], res.frames[i]));
                                rows.Add(row);
                            }
                    var sheet = Sheet.Compose(rows, p.cellW, p.cellH, p.perLine);
                    try
                    {
                        sheetPath = SheetPath(name);
                        File.WriteAllBytes(sheetPath, sheet.EncodeToPNG());
                    }
                    finally { Object.DestroyImmediate(sheet); }
                }
                finally { foreach (var f in frames) if (f != null) Object.DestroyImmediate(f); }
            }
            double snapMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var outVars = new List<object>();
            foreach (var b in baked)
            {
                List<object> reports = null;
                if (measure)
                {
                    reports = new List<object>();
                    foreach (var sc in scs) reports.Add(Report(sc.name, Simulation.Run(b.prefab, sc, new[] { 0f }, p, null, true).report));
                }
                outVars.Add(new { id = b.v.id, label = b.v.label, prefab = b.r.prefabPath, skipped = b.r.skipped, measure = reports });
            }
            double measureMs = sw.Elapsed.TotalMilliseconds;

            return new
            {
                sheet = sheetPath,
                variants = outVars,
                capped,
                warnings,
                ms = new { bake = Math.Round(bakeMs), snap = Math.Round(snapMs), measure = Math.Round(measureMs), total = Ms(total) },
            };
        }

        static object Report(string scenario, MeasureReport m) => new
        {
            scenario,
            judgeEnd = R(m.judgeEnd), lastVisible = R(m.lastVisible), lateSeconds = R(m.lateSeconds), earlySeconds = R(m.earlySeconds),
            sizeDiffMeanPct = R(m.sizeDiffMeanPct), sizeDiffMaxPct = R(m.sizeDiffMaxPct),
            m.belowGroundMax, m.particlesMax, m.drawCallsMax, overdrawMax = R(m.overdrawMax),
            layers = m.layers.Select(l => new { l.name, firstVisible = R(l.firstVisible), lastVisible = R(l.lastVisible), maxReach = R(l.maxReach) }).ToList(),
        };

        internal static Profile LoadProfile(List<string> warnings) => ProfileOverride ?? ProfileLoader.Load(ProjectRoot, warnings);

        static (RecipeDoc doc, object error) LoadChecked(string name, Profile p, List<string> warnings, string look = null)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '/', '\\', '.' }) >= 0)
                return (null, new { error = "name은 조립표 파일 이름(확장자 없이)이다", path = "name" });
            RecipeDoc doc;
            try
            {
                var raw = RecipeFiles.Read(p, name, warnings);
                if (!string.IsNullOrEmpty(look))
                {
                    // 모습을 입혀도 굽는 자리와 이름은 그대로 둔다(LookApply는 이름에 @모습을 붙인다)
                    raw = LookApply.Apply(raw, LookLoader.Load(look, p));
                    raw["name"] = name;
                }
                doc = RecipeLoader.FromJObject(raw);
            }
            catch (RecipeError e)
            {
                bool slot = string.IsNullOrEmpty(look) && e.Path != null && e.Path.EndsWith("params.intensity") && e.Message.Contains("숫자여야");
                return (null, new { error = slot ? e.Message + " → 모습의 밝기 이름이다. --look <모습>을 준다" : e.Message, path = e.Path });
            }
            var problems = RecipeCheck.Run(doc, p, KindRegistry.Load());
            if (problems.Count > 0) return (null, new { error = problems[0], path = PathOf(problems[0]), problems });
            return (doc, null);
        }

        static string PathOf(string problem)
        {
            int i = problem.IndexOf(": ", StringComparison.Ordinal);
            return i > 0 ? problem.Substring(0, i) : "";
        }

        public static object AssetsFix(string folder) => Safe(() =>
        {
            UnityEditor.AssetDatabase.Refresh();   // catalog.py take가 방금 쓴 파일을 먼저 들인다
            var r = AssetFix.Fix(folder);
            UnityEditor.AssetDatabase.Refresh();
            // 더할 때 프로파일링(12-11): 손본 폴더를 유니티로 잰다
            var prof = AssetProfile.Folder(folder);
            return new { r.materials, r.models, r.audio, r.notes, profile = prof.file, profiled = new { fx = prof.fx.Count, clips = prof.clips.Count, sounds = prof.sounds.Count, textures = prof.textures.Count } };
        });

        /// 폴더를 유니티로 재 Profiles/<폴더>.json에 남긴다(`vfx profile`). 이펙트 프리팹 크기·길이·VFX Graph, 클립 길이·뿌리 이동, 소리·텍스처.
        public static object Profile(string folder) => Safe(() =>
        {
            UnityEditor.AssetDatabase.Refresh();
            var r = AssetProfile.Folder(folder);
            return new
            {
                r.file,
                fx = r.fx.Select(f => f.error ?? $"{f.prefab} {f.width:0.##}x{f.height:0.##}m {f.duration:0.##}s{(f.looping ? " looping" : "")}{(f.vfxGraph ? " vfxgraph" : "")} {string.Join(",", f.colors)}").ToList(),
                clips = r.clips.Select(c => $"{c.path}#{c.name} {c.length:0.##}s{(c.loop ? " looping" : "")}{(c.humanoid ? " humanoid" : "")} {(c.inPlace ? "inplace" : $"root ({c.rootMove[0]:0.##},{c.rootMove[1]:0.##})m {c.rootTurn:0}°")}").ToList(),
                sounds = r.sounds.Count,
                textures = r.textures.Count,
            };
        });

        /// 산 프리팹 원래 크기(`vfx prefab-size`): 쉼표로 여럿. want(m)를 주면 그 가로가 되는 size를 셈한다.
        public static object PrefabSize(string prefabs, float want) => Safe(() => new
        {
            prefabs = (prefabs ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0)
                .Select(s => VfxForge.Editor.PrefabSize.Of(s, want)).ToList()
        });

        /// 예외를 약속한 결과 꼴({error, path})로 바꾼다. 명령 입구는 모두 이것을 거친다.
        public static object Safe(Func<object> f)
        {
            try { return f(); }
            catch (RecipeError e) { return new { error = e.Message, path = e.Path }; }
            catch (Exception e) { UnityEngine.Debug.LogException(e); return new { error = $"{e.GetType().Name}: {e.Message}" }; }
        }


        static List<string> RecipeNames(Profile p)
        {
            var dir = Path.Combine(ProjectRoot, p.recipes);
            return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).ToList() : new List<string>();
        }

        static float[] ParseTimes(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            try { return s.Split(',').Select(x => float.Parse(x.Trim(), CultureInfo.InvariantCulture)).ToArray(); }
            catch (FormatException) { throw new RecipeError("times", $"쉼표로 나눈 초 목록이어야 한다(지금: {s})"); }
        }

        internal static string SheetPath(string name)
        {
            var dir = Path.Combine(ProjectRoot, "Logs", "VfxForge", name);
            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var path = Path.Combine(dir, stamp + ".png");
            for (int i = 1; File.Exists(path); i++) path = Path.Combine(dir, $"{stamp}-{i}.png");
            return path.Replace('\\', '/');
        }

        static string Abs(string path) => Path.IsPathRooted(path) ? path : Path.Combine(ProjectRoot, path);
        static string Rel(string abs) => abs.StartsWith(ProjectRoot) ? abs.Substring(ProjectRoot.Length + 1).Replace('\\', '/') : abs;
        static float R(float x) => (float)Math.Round(x, 3);
        static double Ms(Stopwatch sw) => Math.Round(sw.Elapsed.TotalMilliseconds);
    }
}
