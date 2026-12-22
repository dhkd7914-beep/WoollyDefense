using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Seq
{
    public class SeqOptions
    {
        public float from, to = -1f;
        /// Preview-only. Wall time uses [from,to) on the output clock, including frozen poses.
        public bool wallClock;
        public string solo, hide;
        /// 매 장(60fps)을 PNG로 쓸 폴더. 비면 안 쓴다.
        public string outDir;
        /// sheetStep마다 한 칸씩 모은 그림판 PNG. 비면 안 쓴다.
        public string sheet;
        public float sheetStep = 0.1f;
        public bool measure;
        /// 동작과 발사체 사건을 장면 초로 풀고 자동 지정한 발사 손까지 적용한 대본 사본. 읽기 전용으로 쓴다.
        public Action<JObject> onResolved;
        /// 찍은 장마다(멈춘 장 포함). 이펙트를 끄고 다시 찍는 잰 값 계산용.
        public Action<SeqFrame> onFrame;
        // Optional unloaded combat rehearsal. Record the actual posed bones before camera work.
        internal Action<float,string,Vector3,Vector3,Vector3,Vector3,Vector3,Vector3,Vector3> onBladePose;
        internal Action<float,string,RigInstance,Vector3,Vector3> onFlowPose;

        /// 같은 설정에 onFrame만 바꾼 사본(부른 쪽 설정은 그대로 둔다).
        public SeqOptions With(Action<SeqFrame> frame) { var c = (SeqOptions)MemberwiseClone(); c.onFrame = frame; return c; }
    }

    /// 한 장을 찍을 때의 상태. image는 이 호출 동안만 살아 있다.
    /// 키 멈춤 첫 장: 칼선(칼 없으면 가슴~오른손)–맞는 몸통(골반~가슴) 거리, 그 키 ±0.05초에 뜬 땅 아닌 fx 원점–몸통 거리(m),
    /// 두 선분 가장 가까운 점의 가운데를 화면에 비춘 자리(0~1, 아래부터).
    public class SeqKeyHit
    {
        public float bladeGap = -1f, fxGap = -1f;
        public Vector2 contact = new Vector2(-1f, -1f);
    }

    public class SeqShake { public float wall, amp, dur; public string actor; }

    public class SeqFrame
    {
        public int index;
        public float scene, wall;
        public bool stopped;
        public bool last;
        public float? frozenAt;
        public Texture2D image;
        public PreviewStage stage;
        public List<VfxForgePlayer> live;
        public List<SeqLaunch> launches;
        /// 키 시각(히트스톱 시작 벽시간, 없으면 첫 대본 fx). 장면 끝 장면 시각(length).
        public IReadOnlyList<float> keyWalls;
        public float end;
        /// 배우(몸·칼) 렌더러: 이펙트가 캐릭터를 덮는지 잴 때 실루엣을 뽑는다.
        public List<Renderer> actorRenderers;
    }

    /// 소리 큐: 벽시간(히트스톱 포함) 기준.
    public struct SeqCue
    {
        public float wall;
        public string kind, recipe, sound, cueId;
        public float strength;
        /// 울린 장의 장면 빠르기(느려짐 피치용, 1 = 보통. 멈춤 안은 1), 키 역할(light|heavy|finisher, 없으면 null).
        public float rate;
        public string role;
        /// 큐 손잡이: 음높이(반음), 크기(dB), 연속기 몇째 타(타마다 sfx --step-semis 반음 올린다). 대본 fx의 pitch·gain·step.
        public float pitch, gain;
        public int step;
    }

    public class SeqResult
    {
        public int frames, rendered;
        public List<string> warnings = new List<string>(), probe = new List<string>();
        public List<SeqCue> cues = new List<SeqCue>();
        /// 사건으로 적은 at을 푼 결과("fx[0]: hero:thrust → 0.62").
        public List<string> resolved = new List<string>();
        /// 닿은 신호(대본 signal): "벽시간 fx-id 이름".
        public List<string> signals = new List<string>();
        /// 키 시각(벽시간): 히트스톱 시작들, 없으면 첫 대본 fx 시각.
        public List<float> keyWalls = new List<float>();
        /// 키(멈춤) 정보: 장면·벽 시각, 길이, 역할, 때린·맞은 배우.
        public List<SeqClock.Hold> keys = new List<SeqClock.Hold>();
        /// keys와 같은 순서: 멈춤 첫 장에 잰 헛침 거리·화면 접촉점(못 잰 것은 −1).
        public List<SeqKeyHit> keyHits = new List<SeqKeyHit>();
        /// 흔들림: 시작 벽시각·세기·길이·배우(null이면 카메라).
        public List<SeqShake> shakes = new List<SeqShake>();
        /// 몸 표본(사람형·보이는 배우, 장면 시간이 흐른 장마다). 뜬 몸·발 미끄럼 검사용.
        public List<SeqBodySample> bodies = new List<SeqBodySample>();
        /// 묶음 이펙트를 띄운 베기마다 칼선–상대 몸통 거리. 허공 베기(air_swing) 검사용.
        public List<SeqSwing> swings = new List<SeqSwing>();
        /// 바닥 이펙트(ground 또는 center를 적은 대본 fx)마다 중심·반지름·배우 자리. 문양과 몸의 어긋남(center_off)용.
        public List<SeqGround> grounds = new List<SeqGround>();
        /// 대본 castHands가 지정한 발사체마다 사건 손과 실제 양손 위치, 발사 원점 거리.
        public List<SeqCastHand> castHands = new List<SeqCastHand>();
        public List<FlowObservation> flow = new List<FlowObservation>();
        /// 키마다 때린 배우가 하던 동작(동작 쓰임 안내용).
        public List<SeqStrike> strikes = new List<SeqStrike>();
        /// at을 푼 대본(사본). 고칠 제안이 대본 fx를 찾을 때 쓴다.
        public JObject script;
        public string sheet, outDir;
        public SeqMeasureReport measure;
        /// 장면 끝까지의 벽시간(히트스톱 포함).
        public float wall;
        /// 처음 찍은 장의 벽시간(--from). 하나도 안 찍었으면 -1.
        public float wallFrom = -1f;
    }

    /// 싸움 한 편을 대본(JSON) 하나로 짜서 찍는다.
    /// 배우(캐릭터 설정의 몸+칼), 동작 구간(섞기), 옮기기·돌아보기, 숨기기, 녹아 사라지기, 잔상(분신), VfxForge 이펙트, 히트스톱, 흔들림, 카메라 키.
    /// 칼 궤적은 칼끝이 빠를 때 저절로 그린다. 시간은 모두 "장면 시간"이고 히트스톱 동안 장면 시간이 멈춘다(화면은 계속 찍힘).
    public static partial class Seq
    {
        public const float Dt = 1f / 60f;
        internal static int OutputFrame(float wall) => Mathf.CeilToInt(wall * 60f - 1e-4f);
        internal static bool InWindow(float wall, (int begin, int end) frames)
        {
            int index = OutputFrame(wall);
            return index >= frames.begin && index < frames.end;
        }

        class Seg { public float at, from, speed = 1f, blend = 0.08f, to = -1f; public bool loop; public string clip; }
        class Move { public float at, dur, up, lean, gap = 1.1f; public Vector3 to; public Vector3? orbit; public bool by, forced; public string ease = "out", toActor; }
        class Shake { public float at, amp, dur; public string actor, curve; public Vector3[] samples; }

        static Shake ReadShake(JObject x)
        {
            var s=new Shake { at=(float)x["at"],amp=(float)x["amp"],dur=(float)x["dur"],actor=(string)x["actor"],curve=(string)x["curve"] };
            if(x["samples"]==null) return s;
            if (s.actor!=null || !(x["samples"] is JArray a) || a.Count<2 || a.Count>512 ||
                a.Any(p=>!(p is JArray coords) || coords.Count!=3 || coords.Any(v=>
                    (v.Type!=JTokenType.Float && v.Type!=JTokenType.Integer) || float.IsInfinity((float)v) || float.IsNaN((float)v))))
                throw new RecipeError("shake.samples","카메라 변위 [x,y,z] 2~512개가 필요하다");
            s.samples=a.Select(v=>ToV3(v)).ToArray();
            return s;
        }
        /// 맞는 몸 덧칠 한 번(대본 body[]).
        class BodyFx
        {
            public string look; public float at, dur, flash, rimPow, tintAmt, patternAmt; public int pattern;
            public Color flashColor, rim, tint, patternColor; public Texture2D map;
        }
        static readonly string[] BodyLooks = { "flash", "frost", "scorch", "shock" };
        class Face { public float at, dur; public string target; public float yaw; }
        /// 구간 하나의 뿌리 길 출발점: 구간이 시작할 때 몸 뿌리(start, 배우 자리 기준)와 그때 동작의 뿌리(from). still이면 제자리(loop·뿌리 길 없음).
        class RootLeg { public int seg; public bool still; public Vector3 startP, fromP; public float startYaw, fromYaw; }
        class Actor
        {
            public string name; public Transform rig; public RigInstance body; public Animator anim; public Transform hips, chest;
            public Transform blade; public Vector3 hilt, tip; public List<Renderer> renderers = new List<Renderer>();
            public readonly ClipHeight.Cache heights = new ClipHeight.Cache(); // 높이 살린 사본(찍기가 끝나면 지운다)
            public PlayableGraph graph; public AnimationMixerPlayable mixer; public AnimationClipPlayable a, b; public bool hasA, hasB;
            public List<Seg> segs = new List<Seg>(); public int seg = -1; public float shiftStart; public Vector3 shift, carried, planned;
            public List<Move> moves = new List<Move>(); public List<Face> faces = new List<Face>();
            public Dictionary<string, Vector3[]> roots = new Dictionary<string, Vector3[]>();
            /// 동작마다 뿌리 길(30Hz, 몸 뿌리 기준 XZ·펼친 yaw). null이면 뿌리 움직임 없음(Generic·이미 모두 굽은 동작).
            public Dictionary<string, (float t, Vector3 p, float yaw)[]> paths = new Dictionary<string, (float t, Vector3 p, float yaw)[]>();
            /// 앞 구간(a)·지금 구간(b)의 뿌리 길 출발점과 지금 몸 뿌리(배우 자리 기준 로컬). 게임의 뿌리 움직임처럼 몸 뿌리를 옮기고 돌린다.
            public RootLeg legA, legB; public Vector3 rmP; public float rmYaw;
            public List<(float t, Vector3 h, Vector3 p)> pts = new List<(float, Vector3, Vector3)>(), samples = new List<(float, Vector3, Vector3)>();
            public Vector3 lastTip, lastHilt; public float lastT = -1f; public bool hasLast;
            public Mesh trail; public Material trailMat; public float trailMin = 9f, trailLife = 0.11f;
            public BladeLight bladeLight;
            public BladeLight[] strokes;
            public BladePlant bladePlant;
            public bool visible = true, blending; public List<bool> sampleBlend = new List<bool>();
            public float dissolveAt = -1f, dissolveDur; public Color dissolveEdge; public string dissolveNoise; public List<Material> dissolveMats;
            /// 덧칠 재질(녹기·맞는 몸이 함께 쓴다): 원래 재질 배열과 바꾼 배열(렌더러마다), 지금 바꿔 끼웠는가.
            public List<Material[]> origMats, overlayMats; public bool overlayOn; public List<BodyFx> bodies = new List<BodyFx>();
            public string rigName, target; public RigSpec spec; public VfxMotionSet set; public float size = 1f, lift;
            public Dictionary<string, VfxMotionTrack> trackCache = new Dictionary<string, VfxMotionTrack>();
            public Func<List<SeqEvent>> eventsOf; public List<SeqEvent> evCache;
            public bool restPosed;
            /// 마지막 몸 표본의 장면 시각(멈춘 장은 다시 넣지 않는다).
            public float bodyAt = -1f;
            /// 마지막으로 맞은 장면 시간(맞음 사건의 target). 몸 검사가 맞고 밀려나는 구간을 가린다.
            public float struckAt = -99f;
            /// 대본 moves에 forced=true가 켜진 강제 이동(몰이·넉백 등) 중인 장.
            public bool forcedMove;
            /// 앞 장의 마지막 칼 표본(멈춤 첫 장 헛침 재기에서 쓸림을 앞 장부터 잇는다).
            public (float, Vector3, Vector3)? prevSample;
            /// 둘째 칼부터의 쓸림 표본과 앞 장 마지막 표본(쌍검 헛침, SeqWhiff). 첫 칼은 samples·prevSample.
            public List<List<(float, Vector3, Vector3)>> moreSamples = new List<List<(float, Vector3, Vector3)>>();
            public List<(float, Vector3, Vector3)?> morePrev = new List<(float, Vector3, Vector3)?>();
            public Vector3 TipWorld => blade.TransformPoint(tip);
            public Vector3 HiltWorld => blade.TransformPoint(hilt);
            /// 사건이 난 칼의 끝(쌍검·두 앞발). 칼 궤적·칼 부딪힘은 첫 칼만 본다.
            public Vector3 TipOf(int b) => body.BladeWorld(SeqEvents.BladeIndex(b, body.Blades.Length)).tip;
        }

        /// 대본 파일을 읽어 찍는다(경로는 프로젝트 기준 또는 절대).
        public static SeqResult RenderFile(string path, float from, float to, string outDir, string sheet, float step) =>
            Render(Load(path), Path.GetFileNameWithoutExtension(path), new SeqOptions { from = from, to = to, outDir = outDir, sheet = sheet, sheetStep = step });

        public static JObject Load(string path)
        {
            var abs = Path.IsPathRooted(path) ? path : Path.Combine(Forge.ProjectRoot, path);
            if (!File.Exists(abs)) throw new RecipeError("file", $"대본이 없다: {path}");
            try { return JObject.Parse(File.ReadAllText(abs)); }
            catch (Newtonsoft.Json.JsonException e) { throw new RecipeError("file", e.Message); }
        }

        /// 대본 하나를 찍는다. 대본 탓으로 난 C# 예외(형 변환·빈 값 등)는 대본 자리를 짚은 RecipeError로 바꾼다. 부른 쪽 onFrame이 던진 것은 그대로 나간다(검토 12-12 4단계).
        public static SeqResult Render(JObject J, string scriptName, SeqOptions o)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo fromCaller = null;
            var user = o.onFrame;
            if (user != null) o = o.With(f => { try { user(f); } catch (Exception e) { fromCaller = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); throw; } });
            try { return RenderCore(J, scriptName, o); }
            catch (RecipeError) { throw; }
            catch (Exception e)
            {
                if (fromCaller != null) fromCaller.Throw();
                throw new RecipeError("seq/" + scriptName, $"대본을 찍다 멈춤({e.GetType().Name}): {e.Message}");
            }
        }

        static SeqResult RenderCore(JObject J, string scriptName, SeqOptions o)
        {
            J = (JObject)J.DeepClone(); // 사건 시각과 자동 발사 손은 이 사본에서만 바꾼다
            AuthorEvents.Resolve(J);
            var res = new SeqResult { sheet = o.sheet, outDir = o.outDir };
            var warnings = res.warnings;
            string S = "seq/" + scriptName;
            var p = Forge.LoadProfile(warnings);
            if (J["stage"] != null) p = ProfileLoader.WithStage(p, J["stage"] as JObject ?? throw new RecipeError(S + ".stage", "객체여야 한다"), S + ".stage");
            var size = J["size"]?.ToObject<int[]>() ?? new[] { 1280, 720 };
            float to = !o.wallClock && o.to >= 0f ? o.to : (float?)J["length"] ?? throw new RecipeError(S + ".length", "대본 length가 필요하다");
            // Later event references still have to resolve, even for a short output interval.
            float motionEnd = Mathf.Max(to, (float?)J["length"] ?? to);
            int firstFrame = OutputFrame(o.from);
            int endFrame = o.wallClock && o.to >= 0f ? OutputFrame(o.to) : int.MaxValue;
            var groups = string.IsNullOrEmpty(o.solo) && string.IsNullOrEmpty(o.hide) ? null : new PreviewGroups(o.solo, o.hide);
            var clips = new Dictionary<string, AnimationClip>();
            foreach (var kv in (JObject)J["clips"] ?? new JObject())
            {
                clips[kv.Key] = ClipRef.Load((string)kv.Value, $"{S}.clips.{kv.Key}");
            }
            if (o.outDir != null)
            {
                Directory.CreateDirectory(o.outDir);
                if (Directory.EnumerateFiles(o.outDir, "f*.png").Any())
                    throw new RecipeError("out", "기존 프레임이 있다. 새 출력 폴더를 지정한다.");
            }
            var actors = new Dictionary<string, Actor>();
            var cells = new List<(float, Texture2D)>();
            var fxLive = new List<VfxForgePlayer>();
            bool graphWarned = false;
            var launches = new List<SeqLaunch>();
            var measurer = o.measure ? new SeqMeasurer() : null;
            var pngs = o.outDir != null ? new FrameWriter() : null; // 장 PNG는 다른 스레드에서 굳힌다
            // 아래 목록은 배우·동작을 읽은 뒤(사건 시각을 푼 뒤) 채운다.
            List<JObject> fxEvents = null, shows = null, cams = null, signals = null;
            var clock = new SeqClock();
            List<Shake> shakes = null;
            using (var stage = new PreviewStage(p, (string)J["camera"], size[0], size[1], warnings))
            {
                stage.HideJudgeOutlines();
                // 배경 안에서 끌 것(예: 굳은 사람·칼). 바닥·빛만 남긴다.
                var hide = J["hideInBackdrop"]?.ToObject<string[]>() ?? p.backdropHide ?? new string[0];
                if (hide.Length > 0)
                    foreach (var g in stage.Scene.GetRootGameObjects())
                        foreach (var t in g.GetComponentsInChildren<Transform>(true).Where(t => hide.Contains(t.name)).ToList())
                            t.gameObject.SetActive(false);
                SeqGhosts ghosts = null;
                try
                {
                    var ja = J["actors"] as JArray ?? throw new RecipeError(S + ".actors", "배우 목록이 필요하다");
                    for (int i = 0; i < ja.Count; i++) { var A = MakeActor((JObject)ja[i], $"{S}.actors[{i}]", J, stage, p); actors[A.name] = A; }
                    // 동작 구간: at은 숫자·사건("foe:hit"), 또는 hit(맞는 시각)으로 놓는다. 사건을 참조하는 배우는 참조된 배우가 다 놓인 뒤에 푼다.
                    CheckTracks(J, S);
                    var tracksJ = J["tracks"] as JObject ?? new JObject();
                    foreach (var kv in tracksJ)
                    {
                        if (!actors.TryGetValue(kv.Key, out var A)) throw new RecipeError($"{S}.tracks.{kv.Key}", "그런 배우가 없다");
                        foreach (JObject s in (JArray)kv.Value)
                        {
                            var c = (string)s["clip"];
                            if (!clips.ContainsKey(c)) throw new RecipeError($"{S}.tracks.{A.name}", $"동작 별칭 '{c}'이 clips에 없다");
                            if (!A.roots.ContainsKey(c)) A.roots[c] = RootTable(A, clips[c]);
                            if (!A.paths.ContainsKey(c)) A.paths[c] = RootPath(A, clips[c]);
                        }
                    }
                    var built = new HashSet<string>();
                    void Build(string n)
                    {
                        if (!built.Add(n) || !tracksJ.ContainsKey(n)) return;
                        var A = actors[n]; var arr = (JArray)tracksJ[n];
                        for (int i = 0; i < arr.Count; i++)
                        {
                            var s = (JObject)arr[i]; string sp = $"{S}.tracks.{n}[{i}]";
                            var g = new Seg { clip = (string)s["clip"], from = (float?)s["from"] ?? 0f, speed = (float?)s["speed"] ?? 1f, blend = (float?)s["blend"] ?? 0.08f, to = (float?)s["to"] ?? -1f, loop = (bool?)s["loop"] ?? false };
                            if (s["hit"] != null)
                            {
                                var tr = TrackOf(A, g.clip, clips, p, warnings);
                                float c = SeqTimes.PickContact(tr?.events, g.from, g.to, (string)s["on"], sp + ".hit");
                                g.at = (float)Math.Round(SeqTimes.AtFromHit((float)s["hit"], c, g.from, g.speed), 4);
                                s["at"] = g.at;
                                res.resolved.Add($"tracks.{n}[{i}].hit {(float)s["hit"]:0.###} → at {g.at:0.###}");
                            }
                            else g.at = (float?)s["at"] ?? throw new RecipeError(sp + ".at", "at이나 hit이 필요하다");
                            A.segs.Add(g);
                        }
                        A.segs = A.segs.OrderBy(x => x.at).ToList();
                    }
                    res.resolved.AddRange(SeqTimes.ResolveTracks(tracksJ, actors.Keys.ToList(), n => { Build(n); return ActorEvents(actors[n], clips, p, motionEnd, warnings); }, S + ".tracks"));
                    foreach (var n in actors.Keys) Build(n);
                    foreach (var A in actors.Values) { var a = A; a.eventsOf = () => a.evCache ?? (a.evCache = ActorEvents(a, clips, p, motionEnd, warnings)); }
                    // at을 사건으로 적은 것("hero:thrust", "hero:swing#2@end+0.03")을 장면 초로 푼다.
                    res.resolved.AddRange(SeqTimes.ResolveAll(J, actors.Keys.ToList(), n => actors[n].eventsOf(), S));
                    CheckScript(J, actors.Keys.ToList(), S);
                    // 신호: {at, fx: 대본 fx id, name}. 그 fx(살아 있는)의 VfxForgePlayer.Signal(name)
                    var fxIds = new HashSet<string>();
                    var fxArr = Arr(J, "fx").ToList();
                    CheckCues(J["fx"] as JArray, S + ".fx");
                    for (int i = 0; i < fxArr.Count; i++)
                    {
                        CheckFx(fxArr[i] as JObject, $"{S}.fx[{i}]", actors);
                        var id = fxArr[i]["id"];
                        if (id == null) continue;
                        if (id.Type != JTokenType.String) throw new RecipeError($"{S}.fx[{i}].id", "글자여야 한다");
                        if (!fxIds.Add((string)id)) throw new RecipeError($"{S}.fx[{i}].id", $"'{id}' — 같은 id가 둘이다");
                    }
                    if (J["castHands"] != null)
                        res.castHands = SeqCastHand.Parse(J, actors.Keys, S, n => actors[n].body.IsHuman ? actors[n].eventsOf() : null);
                    o.onResolved?.Invoke(J);
                    fxEvents = fxArr.OrderBy(x => (float)x["at"]).ToList();
                    var sigArr = Arr(J, "signal").ToList();
                    for (int i = 0; i < sigArr.Count; i++)
                    {
                        var x = sigArr[i]; string sp = $"{S}.signal[{i}]";
                        if (x["at"] == null || x["at"].Type != JTokenType.Float && x["at"].Type != JTokenType.Integer) throw new RecipeError(sp + ".at", "때(초나 사건)가 필요하다");
                        if (x["fx"]?.Type != JTokenType.String || !fxIds.Contains((string)x["fx"]))
                            throw new RecipeError(sp + ".fx", $"'{x["fx"]}' — 대본 fx에 그 id가 없다(fx 항목에 \"id\"를 단다: {string.Join(", ", fxIds)})");
                        if (x["name"]?.Type != JTokenType.String) throw new RecipeError(sp + ".name", "신호 이름(글자)이 필요하다. 결정 겹 기본은 \"break\"");
                        if (x["flowInStop"] != null && x["flowInStop"].Type != JTokenType.Boolean)
                            throw new RecipeError(sp + ".flowInStop", "참이나 거짓이어야 한다");
                    }
                    signals = sigArr.OrderBy(x => (float)x["at"]).ToList();
                    shows = Arr(J, "show").OrderBy(x => (float)x["at"]).ToList();
                    // 히트스톱: {at, dur, rate?(0), role?, by?, on?}. by·on이 없으면 target을 가진 첫 배우와 그 target.
                    var striker = actors.Values.FirstOrDefault(a => a.target != null);
                    int hsi = 0;
                    foreach (var x in Arr(J, "hitstop"))
                    {
                        var role = (string)x["role"];
                        if (role != null && role != "light" && role != "heavy" && role != "finisher")
                            throw new RecipeError($"{S}.hitstop[{hsi}].role", $"'{role}' — light | heavy | finisher");
                        // by·on 오타는 헛침을 못 재고도 "헛침 0"으로 보이게 했다(검토 I1)
                        foreach (var k in new[] { "by", "on" })
                            if (x[k] != null && (x[k].Type != JTokenType.String || !actors.ContainsKey((string)x[k])))
                                throw new RecipeError($"{S}.hitstop[{hsi}].{k}", $"'{x[k]}' — 배우 이름이 아니다({string.Join(", ", actors.Keys)})");
                        hsi++;
                    }
                    foreach (var x in Arr(J, "hitstop"))
                        clock.AddStop((float)x["at"], (float)x["dur"], (float?)x["rate"] ?? 0f, (string)x["role"], true,
                            (string)x["by"] ?? striker?.name, (string)x["on"] ?? (x["by"] != null && actors.TryGetValue((string)x["by"], out var xb) ? xb.target : striker?.target));
                    // 느려짐: {at, dur(벽 초), rate 0.1~2.0, ramp?(0.06)}
                    int sli = 0;
                    foreach (var x in Arr(J, "slow"))
                    {
                        try { clock.AddSlow((float)x["at"], (float?)x["dur"] ?? 0f, (float?)x["rate"] ?? 1f, (float?)x["ramp"] ?? 0.06f); }
                        catch (RecipeError e) { throw new RecipeError($"{S}.slow[{sli}]", e.Message); }
                        sli++;
                    }
                    shakes = Arr(J, "shake").Select(x=>ReadShake((JObject)x)).ToList();
                    foreach (var sh in shakes) if (sh.actor != null && !actors.ContainsKey(sh.actor)) throw new RecipeError(S + ".shake", $"'{sh.actor}' 배우가 없다");
                    cams = Arr(J, "cams").OrderBy(x => (float)x["at"]).ToList();
                    foreach (var m in Arr(J, "moves"))
                    {
                        if (!actors.TryGetValue((string)m["actor"], out var A)) throw new RecipeError(S + ".moves", $"'{m["actor"]}' 배우가 없다");
                        if (m["orbit"] != null && (m["face"] != null || !(m["orbit"] is JArray orbit) || orbit.Count != 3 ||
                            !orbit.All(t => IsNum(t) && Mathf.Abs((float)t) <= 10000f) ||
                            (float)orbit[2] != Mathf.Round((float)orbit[2]) || Mathf.Abs((float)orbit[2]) > 8))
                            throw new RecipeError(S + ".moves.orbit", "중심과 추가 회전 수 [x,z,turns]를 적는다. 회전 수는 −8~8 정수");
                        if (m["face"] != null)
                        {
                            if (m["lean"] != null) throw new RecipeError(S + ".moves.lean", "회전과 기울기는 분리해 적는다");
                            bool named = m["face"].Type == JTokenType.String;
                            A.faces.Add(new Face { at = (float)m["at"], dur = (float?)m["dur"] ?? 0.1f, target = named ? (string)m["face"] : null, yaw = named ? 0f : (float)m["face"] });
                            continue;
                        }
                        var mv = new Move { at = (float)m["at"], dur = Mathf.Max(0.001f, (float?)m["dur"] ?? 0.2f), ease = (string)m["ease"] ?? "out", up = (float?)m["up"] ?? 0f, gap = (float?)m["gap"] ?? 1.1f, forced = (bool?)m["forced"] ?? false };
                        if (m["orbit"] != null) mv.orbit = ToV3(m["orbit"]);
                        if (m["lean"] != null)
                        {
                            if (!A.body.IsHuman || !IsNum(m["lean"]) || !((float)m["lean"] >= -35f && (float)m["lean"] <= 45f))
                                throw new RecipeError(S + ".moves.lean", "휴머노이드의 상체 기울기 −35~45도를 적는다");
                            mv.lean = (float)m["lean"];
                        }
                        if (m["to"] != null && m["to"].Type == JTokenType.String)
                        {
                            // 상대를 향한 이동: 시작 장에 그 배우 골반 앞 gap까지(아래는 MoveDashes용 근사 — 시작 자리끼리)
                            mv.toActor = (string)m["to"];
                            if (!actors.TryGetValue(mv.toActor, out var T)) throw new RecipeError(S + ".moves", $"'{mv.toActor}' 배우가 없다(to)");
                            var d = T.planned - A.planned; d.y = 0f;
                            mv.to = d.sqrMagnitude > 1e-6f ? A.planned + d.normalized * Mathf.Max(0f, d.magnitude - mv.gap) : A.planned;
                        }
                        else if (m["to"] != null || m["by"] != null)
                        {
                            var v = (m["to"] ?? m["by"]).ToObject<float[]>();
                            mv.to = new Vector3(v[0], 0, v[1]); mv.by = m["by"] != null;
                        }
                        else { mv.to = Vector3.zero; mv.by = true; }
                        A.moves.Add(mv);
                    }
                    foreach (var A in actors.Values) { A.moves = A.moves.OrderBy(x => x.at).ToList(); A.faces = A.faces.OrderBy(x => x.at).ToList(); }
                    // 녹아 사라지기: {at, actor, dur, edge:[r,g,b,세기], noise:<텍스처 경로>}
                    foreach (var d in Arr(J, "dissolve"))
                    {
                        if (!actors.TryGetValue((string)d["actor"], out var A)) throw new RecipeError(S + ".dissolve", $"'{d["actor"]}' 배우가 없다");
                        A.dissolveAt = (float)d["at"]; A.dissolveDur = Mathf.Max(0.05f, (float?)d["dur"] ?? 0.6f);
                        var ec = d["edge"]?.ToObject<float[]>() ?? new[] { 1f, 0.25f, 0.08f, 6f };
                        A.dissolveEdge = new Color(ec[0], ec[1], ec[2]) * ec[3];
                        A.dissolveNoise = (string)d["noise"];
                    }
                    // 맞는 몸 덧칠: {actor, at, dur, look: flash|frost|scorch|shock, flash: 초, rim: [r,g,b,세기], tint: [r,g,b], tintAmt, map: <텍스처>, mapAmt}
                    var bodyJ = Arr(J, "body").ToList();
                    for (int bi = 0; bi < bodyJ.Count; bi++)
                    {
                        var d = bodyJ[bi]; string bp = $"{S}.body[{bi}]";
                        if (!actors.TryGetValue((string)d["actor"] ?? "", out var A)) throw new RecipeError(bp + ".actor", $"'{d["actor"]}' 배우가 없다");
                        A.bodies.Add(BodyLook(d, bp, p));
                    }
                    foreach (var A in actors.Values) A.bodies = A.bodies.OrderBy(b => b.at).ToList();

                    // 묶음 사건: 대본을 읽을 때 장면 시각으로 미리 풀고 규칙의 멈춤·흔들림을 넣는다.
                    var pending = new List<Pending>();
                    var sets = new Dictionary<string, VfxMotionSet>();
                    for (int i = 0; i < ja.Count; i++)
                    {
                        var jo = (JObject)ja[i];
                        if (jo["set"] != null) pending.AddRange(SetEvents(actors[(string)jo["name"]], jo, $"{S}.actors[{i}]", clips, p, motionEnd, sets, warnings));
                    }
                    pending = pending.OrderBy(x => x.se.scene).ToList();
                    foreach (var x in pending)
                    {
                        if (x.rule.stop > 0f) clock.AddStop(x.se.scene, x.rule.stop, 0f, RuleRole(x.rule), true, x.se.actor, actors[x.se.actor].target);
                        if (x.rule.shake.x > 0f) shakes.Add(new Shake { at = x.se.scene, amp = x.rule.shake.x, dur = Mathf.Max(0.01f, x.rule.shake.y) });
                    }
                    // 잔상(분신): {actor, from, to, every?, life?, color?, intensity?, rim?, core?}
                    ghosts = new SeqGhosts(SeqGhosts.Parse(Arr(J, "ghost"), S + ".ghost"), stage.Scene);
                    foreach (var n in ghosts.Actors) if (!actors.ContainsKey(n)) throw new RecipeError(S + ".ghost", $"'{n}' 배우가 없다");
                    // 키 시각: 히트스톱 시작(벽시간), 없으면 첫 대본 fx.
                    res.keys = clock.Keys.ToList();
                    res.keyHits = res.keys.Select(_ => (SeqKeyHit)null).ToList();
                    var fxMeta = new Dictionary<VfxForgePlayer, (float scene, bool ground, bool step)>();
                    var groundOf = new Dictionary<VfxForgePlayer, SeqGround>(); var fxList = Arr(J, "fx").ToList();
                    // 소리만 먼저 울려도 첫 시각 효과의 검수 시점은 그대로 둔다.
                    var firstVisual = fxEvents.FirstOrDefault(e => e["cue"] == null || e["contactGlow"] != null);
                    float? firstFx = (float?)firstVisual?["at"];
                    res.keyWalls = new List<float>();
                    SyncKeyWalls(res, clock, firstFx);
                    res.script = J;
                    var actorRenderers = actors.Values.SelectMany(A => A.renderers).Where(r => r != null).ToList();
                    int pi = 0;
                    var speedOf = new Dictionary<VfxForgePlayer, float>();
                    var freeInStop = new HashSet<VfxForgePlayer>();
                    Vector4 contactPoint=Vector4.zero, contactGlow=Vector4.zero;
                    float contactWall=0, glowTime=0;
                    var signalled = new Dictionary<VfxForgePlayer, SeqClock.Hold>();
                    var lastClash = new Dictionary<string, float>();

                    var cam = stage.Camera; var pre = p.Camera((string)J["camera"]);
                    var cs = new CamState { pitch = pre.pitch, yaw = pre.yaw, distance = pre.distance, fov = pre.fov, target = pre.target };
                    CamState camFrom = cs; int camKey = -1, fxi = 0, showi = 0, sgi = 0;
                    var fxById = new Dictionary<string, VfxForgePlayer>();
                    float st = 0f, wall = 0f, camWall0 = 0f; Vector3? look = null;
                    var moveStart = new Dictionary<Move, Vector3>(); var faceStart = new Dictionary<Face, float>();
                    Texture2D DrawFrame() => groups != null ? groups.Render(stage, fxLive) : stage.Render();
                    while (st <= to + 1e-4f && res.frames < endFrame)
                    {
                        var stopNow = clock.StopAt(wall, st);
                        bool stopped = stopNow != null;
                        float rate = clock.FrameRate(wall, st), rateNow = clock.RateNow(wall, st);
                        // 소리 피치는 느려짐에서만 낮춘다(멈춤은 시간이 선 것이지 느린 것이 아니다)
                        float cueRate = clock.StopAt(wall, st) != null ? 1f : rateNow;
                        // 칼 궤적이 곡선을 따라가게 장 사이를 넷으로 나눠 실제 동작을 재생해 칼끝을 모은다(시간이 흐를 때만)
                        foreach (var A in actors.Values)
                        {
                            A.prevSample = A.samples.Count > 0 ? A.samples[A.samples.Count - 1] : ((float, Vector3, Vector3)?)null;
                            A.samples.Clear(); A.sampleBlend.Clear();
                            for (int mk = 0; mk < A.moreSamples.Count; mk++) { var ms = A.moreSamples[mk]; A.morePrev[mk] = ms.Count > 0 ? ms[ms.Count - 1] : ((float, Vector3, Vector3)?)null; ms.Clear(); }
                            if (A.hasLast && st - A.lastT > Dt * 0.5f)
                                foreach (float ts in SubSampleTimes(A.lastT, st))
                                {
                                    Pose(A, ts, clips, actors, moveStart, faceStart);
                                    if (A.blade != null) { A.samples.Add((ts, A.HiltWorld, A.TipWorld)); A.sampleBlend.Add(A.blending); SampleMore(A, ts); }
                                }
                            Pose(A, st, clips, actors, moveStart, faceStart);
                            if(o.onFlowPose!=null && A.hips && A.chest)
                                o.onFlowPose(st,A.name,A.body,A.hips.position,A.chest.position);
                            if (o.onBladePose!=null && A.blade!=null)
                            {
                                Vector3 Foot(HumanBodyBones b) => A.anim && A.anim.isHuman
                                    ? (A.anim.GetBoneTransform(b)?.position ?? A.hips.position) : A.hips.position;
                                o.onBladePose(st,A.name,A.hips.position,A.chest.position,A.HiltWorld,A.TipWorld,Head(A),
                                    Foot(HumanBodyBones.LeftFoot),Foot(HumanBodyBones.RightFoot));
                            }
                            if (A.blade != null) { A.samples.Add((st, A.HiltWorld, A.TipWorld)); A.sampleBlend.Add(A.blending); SampleMore(A, st); }
                            if (A.visible && A.body.IsHuman && st > A.bodyAt + 1e-5f) { A.bodyAt = st; var bs = BodySample(A, st, wall); if (bs != null) res.bodies.Add(bs); }
                        }
                        while (showi < shows.Count && (float)shows[showi]["at"] <= st + 1e-4f) { SetVisible(actors[(string)shows[showi]["actor"]], (bool)shows[showi]["visible"]); showi++; }
                        foreach (var A in actors.Values) { Body(A, st, warnings); Dissolve(A, st, warnings); }
                        ghosts.Tick(st, Dt, n => actors[n].visible ? actors[n].renderers : null);
                        // 대본 fx: 멈춤 중에는 장면 시간이 멈춰 있으니 여기서 뜨는 것은 멈춤이 시작된 바로 그때의 이펙트다.
                        // 그 이펙트는 멈춤 첫 장에 띄우고 멈춤 동안에도 흐르게 한다(찌르는 순간 멈추며 솟는 연출). 먼저 떠 있던 것은 굳는다.
                        while (fxi < fxEvents.Count && (float)fxEvents[fxi]["at"] <= st + 1e-4f)
                        {
                            var e = fxEvents[fxi++];
                            float fat = (float)e["at"];
                            string cueId = (string)e["cue"];
                            VfxForgePlayer player = null;
                            if (cueId == null)
                            {
                                if (!Spawn(e, FxLook(J, e), actors, stage, p, fxLive, warnings, st)) continue;
                                player = fxLive[fxLive.Count - 1];
                                groups?.Bind(player, e);
                                if (e["id"] != null) fxById[(string)e["id"]] = player;
                                fxMeta[player] = (fat, (bool?)e["ground"] ?? false, false);
                                if (((bool?)e["ground"] ?? false) || e["center"] != null)
                                {
                                    var gr = new SeqGround { fx = fxList.IndexOf(e), name = (string)e["recipe"] ?? Path.GetFileNameWithoutExtension((string)e["prefab"]), center = (string)e["center"], until = e["life"] != null ? fat + (float)e["life"] : float.PositiveInfinity };
                                    groundOf[player] = gr; res.grounds.Add(gr);
                                }
                                // 멈춤 첫 장이나 그 한 장 앞에 뜬 대본 fx는 멈춤 동안에도 흐른다.
                                if (stopped || clock.Stops.Any(h => h.scene >= fat - 1e-4f && h.scene - fat <= Dt + 1e-4f)) freeInStop.Add(player);
                            }
                            if (e["contactGlow"] != null && (groups == null || groups.Visible(e)))
                            {
                                var light = CheckGlow(e["contactGlow"], "fx.contactGlow");
                                contactPoint = player != null ? player.transform.position
                                    : e["where"] is JArray xyz ? ToV3(xyz) : Point((string)e["where"], actors, st);
                                contactPoint.w = (float)light[3];
                                contactGlow = new Vector4((float)light[0], (float)light[1], (float)light[2], 1);
                                contactWall = wall;
                                glowTime = (float)light[4];
                            }
                            if (cueId != null && e["sound"] == null) continue; // 조명 전용 사건은 합성음도 내지 않는다.
                            var near = clock.Keys.FirstOrDefault(h => Mathf.Abs(h.scene - fat) < 0.03f);
                            // 소리의 시각은 가장 가까운 타격의 벽시간에 맞춘다. 기존 믹스 이름과 사건 식별자를 구분한다.
                            res.cues.Add(new SeqCue { wall = near != null ? near.wall : wall, kind = (string)e["kind"] ?? "fx",
                                recipe = (string)e["mixAs"] ?? cueId ?? (string)e["recipe"] ?? Path.GetFileNameWithoutExtension((string)e["prefab"]),
                                cueId = cueId, sound = (string)e["sound"], strength = (float?)e["strength"] ?? 1f,
                                rate = cueRate, role = (string)e["role"] ?? near?.role,
                                pitch = (float?)e["pitch"] ?? 0f, gain = (float?)e["gain"] ?? 0f, step = (int?)e["step"] ?? 0 });
                        }
                        if (res.castHands.Count > 0) SampleCastHands(res, actors, fxArr, fxById, st, wall);
                        // 묶음 사건은 멈춤 중에도 제때 띄운다(멈춤이 그 사건에서 시작하므로). 멈춤을 건 사건의 이펙트는 멈춤 동안에도 흐른다.
                        while (pi < pending.Count && pending[pi].se.scene <= st + 1e-4f)
                        {
                            var x = pending[pi++];
                            var pl = Fire(x, actors[x.se.actor], actors, stage, fxLive, launches, res, wall, st, cueRate);
                            if (pl != null) { speedOf[pl] = x.speed; if (x.rule.stop > 0f) freeInStop.Add(pl); bool stepFx = x.se.e.kind == "plant" || x.se.e.kind == "land"; fxMeta[pl] = (x.se.scene, stepFx, stepFx); }
                        }
                        while (sgi < signals.Count && (float)signals[sgi]["at"] <= st + 1e-4f)
                        {
                            var sg = signals[sgi++]; string sid = (string)sg["fx"], snm = (string)sg["name"];
                            if (fxById.TryGetValue(sid, out var spl) && spl != null && !spl.Done)
                            {
                                spl.Signal(snm);
                                if (stopped && (bool?)sg["flowInStop"] == true) signalled[spl] = stopNow;
                                res.signals.Add($"{wall:0.###} {sid} {snm}");
                            }
                            else warnings.Add($"신호 '{snm}'(at {(float)sg["at"]:0.###}): fx '{sid}'가 아직 안 떴거나 이미 끝났다");
                        }
                        if (!stopped && Clashes(actors, st, wall, clock, shakes, lastClash, stage, fxLive, launches, freeInStop, res)) SyncKeyWalls(res, clock, firstFx);
                        foreach (var A in actors.Values) TrailMesh(A, st);
                        // 이펙트는 앞 장 끝에 나아갔다. 그 뒤 이 장에서 몸이 옮겨졌으니 따라가는 이펙트를 지금 몸 자리에 다시 놓는다
                        foreach (var f in fxLive)
                        {
                            if(!f)continue;
                            f.Retrack();
                            if(!f.Done && f.TryGetComponent<FlowMotion>(out var water))
                            {
                                water.Expose(wall);
                                if(water.Bound && J["flowCheck"]!=null)
                                    res.flow.Add(FlowObservation.Read(water,st,wall));
                            }
                        }
                        foreach (var kv in groundOf) SampleGround(kv.Value, kv.Key, actors.Values, st, wall);
                        // 카메라: 키마다 앞 상태에서 dur 동안 부드럽게 옮겨 간다
                        while (camKey + 1 < cams.Count && (float)cams[camKey + 1]["at"] <= st + 1e-4f)
                        {
                            camKey++; camFrom = cs.Copy(); camWall0 = wall;
                            if (cams[camKey]["around"] != null) cams[camKey] = Around(cams[camKey], actors, $"{S}.cams[{camKey}]");
                        }
                        if (camKey >= 0)
                        {
                            // cut(또는 dur ≤ 0): 그 장에서 바로. clock "wall": 벽시간으로 보간(멈춤·느려짐 중에도 돈다). 기본은 장면 시간.
                            var k = cams[camKey];
                            float dur = (float?)k["dur"] ?? 0.3f;
                            bool cutNow = ((bool?)k["cut"] ?? false) || (k["dur"] != null && dur <= 0f);
                            float since = (string)k["clock"] == "wall" ? wall - camWall0 : st - (float)k["at"];
                            float w = cutNow ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(since / Mathf.Max(1e-3f, dur)));
                            var goal = camFrom.With(k, p);
                            if (goal.lookAt != null)
                            {
                                // lookAt: 그 자리를 매 장 다시 읽어 시간상수 0.08초로 따라간다
                                var pt = Point(goal.lookAt, actors, st);
                                look = look == null ? pt : Vector3.Lerp(look.Value, pt, 1f - Mathf.Exp(-Dt / 0.08f));
                                goal.target = look.Value;
                            }
                            else look = null;
                            cs = CamState.Lerp(camFrom, goal, w);
                            cs.lookAt = goal.lookAt;
                        }
                        var rot = Quaternion.Euler(cs.pitch, cs.yaw, cs.roll);
                        var cpos = cs.target - rot * Vector3.forward * cs.distance;
                        var actorShake = new List<(Actor, Vector3)>();
                        foreach (var sh in shakes)
                        {
                            float since = wall - clock.WallAt(sh.at); // 흔들림은 벽시간으로 흐른다(히트스톱 중에도 흔들림)
                            if (since < 0f || since >= sh.dur) continue;
                            if(sh.samples!=null)
                            {
                                float sample=since/sh.dur*(sh.samples.Length-1);
                                int i=Mathf.Min((int)sample,sh.samples.Length-2);
                                cpos+=rot*Vector3.Lerp(sh.samples[i],sh.samples[i+1],sample-i)*sh.amp;
                                continue;
                            }
                            float u = 1f - since / sh.dur;
                            float amp = sh.amp * (sh.curve == "sq" ? u * u : u);
                            if (sh.actor == null) { cpos += rot * (Vector3)CamShake(since) * amp; continue; }
                            // 배우 떨림: 땅에서는 배우 오른쪽 축으로, 뛰어올라 있으면 위아래로
                            var A = actors[sh.actor];
                            var axis = A.lift > 0.05f ? Vector3.up : Facing(A) * Vector3.right;
                            actorShake.Add((A, axis * Mathf.Cos(since * 138f) * amp)); // 약 22 Hz: 60fps에서 190 rad/s는 π 배수에 걸려 거의 안 떤다
                        }
                        cam.transform.SetPositionAndRotation(cpos, rot); cam.fieldOfView = cs.fov;
                        if (stopNow != null && stopNow.key)
                        {
                            int ki = res.keys.IndexOf(stopNow);
                            if (ki >= 0 && res.keyHits[ki] == null)
                            {
                                // 날아가 닿는 fx(to·dur)가 이 멈춤 때 도착하거나 지연·원거리 폭발(delayed: true)이면 멀리서 맞힌 것: 칼선 헛침은 재지 않는다
                                bool ranged = (bool?)J["delayed"] == true
                                    || Arr(J, "hitstop").Any(x => (bool?)x["delayed"] == true && Mathf.Abs((float)x["at"] - stopNow.scene) <= 0.05f + 1e-4f)
                                    || fxEvents.Any(x => (x["to"] != null && Mathf.Abs((float)x["at"] + (float)x["dur"] - stopNow.scene) <= 0.05f + 1e-4f)
                                        || ((bool?)x["delayed"] == true && Mathf.Abs((float)x["at"] - stopNow.scene) <= 0.08f));
                                res.keyHits[ki] = KeyHit(stopNow, actors, fxMeta, cam, ranged);
                            }
                        }
                        foreach (var (A, off) in actorShake) A.rig.position += off;

                        bool output = o.wallClock ? res.frames >= firstFrame : st >= o.from - 1e-4f;
                        bool onCell = o.sheet != null && (o.wallClock
                            ? (res.frames - firstFrame) % Mathf.Max(1, Mathf.RoundToInt(o.sheetStep * 60f)) == 0
                            : !stopped && Mathf.Abs(st - Mathf.Round(st / o.sheetStep) * o.sheetStep) < 0.5f * Dt);
                        bool shoot = output && (o.outDir != null || onCell || o.onFrame != null || measurer != null);
                        stage.Clock = st;
                        // VFX Graph: 쌓인 걸음을 그리기 직전에 한 번 계산하고, 찍지 않는 장도 그려 둔다(안 그리면 컬링돼 다음 장에 빠진다)
                        if (fxLive.Exists(f => f != null && f.HasGraphs))
                        {
                            if (!VfxGraphTick.Run() && !graphWarned) { graphWarned = true; warnings.Add("이 유니티에서 VFX Graph 계산 단계(PostLateUpdate.VFXUpdate)를 못 찾아 VFX Graph 이펙트가 안 움직인다"); }
                            if (!shoot) Object.DestroyImmediate(stage.Render());
                        }
                        if (shoot)
                        {
                            Texture2D tex;
                            if (wall-contactWall<glowTime)
                            {
                                // Light advances through hitstop. Keep preview state local to this draw.
                                var oldPoint=Shader.GetGlobalVector("_DuelPoint");
                                var oldLight=Shader.GetGlobalVector("_DuelGlow");
                                contactGlow.w=Mathf.Pow(1f-(wall-contactWall)/glowTime,2f);
                                Shader.SetGlobalVector("_DuelGlow",contactGlow);
                                Shader.SetGlobalVector("_DuelPoint",contactPoint);
                                try { tex=DrawFrame(); }
                                finally
                                {
                                    Shader.SetGlobalVector("_DuelPoint",oldPoint);
                                    Shader.SetGlobalVector("_DuelGlow",oldLight);
                                }
                            }
                            else tex=DrawFrame();
                            bool kept = false; // 그림판 칸으로 가면 끝에 지운다. 아니면 이 장에서 지운다(중간에 멈춰도)
                            try
                            {
                                if (res.rendered == 0) res.wallFrom = wall;
                                pngs?.Add($"{o.outDir}/f{res.rendered:D4}.png", tex);
                                var frame = new SeqFrame { index = res.rendered, scene = st, wall = wall, stopped = stopped, image = tex, stage = stage, live = fxLive, launches = launches,
                                    keyWalls = res.keyWalls, end = to, last = res.frames + 1 >= endFrame || st + Dt * rate > to + 1e-4f, actorRenderers = actorRenderers,
                                    frozenAt = rate == 0f ? stopNow?.scene : null };
                                measurer?.OnFrame(frame);
                                o.onFrame?.Invoke(frame);
                                res.rendered++;
                                if (onCell)
                                {
                                    cells.Add((Mathf.Round((o.wallClock ? wall : st) * 100f) / 100f, tex)); kept = true;
                                    res.probe.Add($"{st:F2} " + string.Join(" ", actors.Values.Select(A => $"{A.name}=({A.hips.position.x:F1},{A.hips.position.z:F1}) yaw{A.rig.eulerAngles.y + A.rmYaw:F0}")));
                                }
                            }
                            finally { if (!kept) Object.DestroyImmediate(tex); }
                        }
                        foreach (var (A, off) in actorShake) A.rig.position -= off;
                        res.frames++;
                        foreach (var f in fxLive)
                        {
                            if (f == null) continue;
                            // 멈춤을 건 이펙트는 멈춤 동안 보통 빠르기, 나머지는 장면 빠르기(멈춤 0, 느려짐 rate)
                            bool flow = stopped && (freeInStop.Contains(f) || signalled.TryGetValue(f, out var hold) && hold == stopNow);
                            float r = flow ? 1f : rate;
                            if (r > 0f) f.Step(Dt * r * (speedOf.TryGetValue(f, out var fs) ? fs : 1f));
                        }
                        wall += Dt;
                        st += Dt * rate;
                    }
                    res.wall = wall;
                    groups?.Report(warnings);
                    foreach (var c in res.castHands) c.CollectWarnings(warnings);
                    foreach (var k in res.keys)
                    {
                        if (k.by == null || !actors.TryGetValue(k.by, out var by) || !by.body.IsHuman) continue;
                        var sg = by.segs.LastOrDefault(x => x.at <= k.scene + 1e-4f);
                        if (sg == null) continue;
                        // 파일 하나에 동작 하나면 파일 이름이 더 알아보기 쉽다(동작 이름이 "mixamo.com" 같은 것이 많다)
                        var cl = clips[sg.clip]; var cp = AssetDatabase.GetAssetPath(cl);
                        res.strikes.Add(new SeqStrike { actor = by.name, clip = sg.clip, name = string.IsNullOrEmpty(cp) ? cl.name : Path.GetFileNameWithoutExtension(cp), scene = k.scene, lie = MotionPose.Lie(by.spec, cl) });
                    }
                    for (int i = 0; i < res.keyHits.Count; i++) if (res.keyHits[i] == null) res.keyHits[i] = new SeqKeyHit();
                    res.shakes = shakes.Select(sh => new SeqShake { wall = clock.WallAt(sh.at), amp = sh.amp, dur = sh.dur, actor = sh.actor }).ToList();
                    if (measurer != null) res.measure = measurer.Report();
                    pngs?.Finish();
                    if (o.sheet != null && cells.Count > 0)
                    {
                        var row = new SheetRow { label = scriptName };
                        foreach (var c in cells) row.cells.Add(c);
                        var sh = Sheet.Compose(new List<SheetRow> { row }, size[0] / 4, size[1] / 4, 6);
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(o.sheet)));
                            File.WriteAllBytes(o.sheet, sh.EncodeToPNG());
                        }
                        finally { Object.DestroyImmediate(sh); }
                    }
                }
                finally
                {
                    pngs?.Dispose();
                    foreach (var A in actors.Values) if (A.graph.IsValid()) A.graph.Destroy();
                    foreach (var A in actors.Values) A.body?.Dispose();
                    foreach (var A in actors.Values) A.heights.Dispose();
                    foreach (var A in actors.Values) FreeMade(A);
                    foreach (var f in fxLive) if (f != null) Object.DestroyImmediate(f.gameObject);
                    ghosts?.Dispose();
                    // 그림판 칸: 다 찍었든 중간에 멈췄든 지운다(검토 12-12 4단계: 멈추면 남았다)
                    foreach (var c in cells) if (c.Item2 != null) Object.DestroyImmediate(c.Item2);
                }
            }
            return res;
        }

        /// 동작마다 엉덩이가 배우 자리에서 처음·가운데·끝에 얼마나 벗어나는지(루트 모션 확인용)
        public static string Roots(string path)
        {
            var J = Load(path);
            var warnings = new List<string>();
            var p = Forge.LoadProfile(warnings);
            var outp = new List<string>();
            using (var stage = new PreviewStage(p, null, 64, 64, warnings))
            {
                var A = MakeActor((JObject)((JArray)J["actors"])[0], "seq.actors[0]", J, stage, p);
                try
                {
                    foreach (var kv in (JObject)J["clips"])
                    {
                        var c = ClipRef.Load((string)kv.Value, $"seq.clips.{kv.Key}");
                        var tb = RootTable(A, c);
                        var pa = RootPath(A, c);
                        string walk = pa == null ? "뿌리 길 없음" : $"뿌리 길 끝({pa[pa.Length - 1].p.x:F2},{pa[pa.Length - 1].p.z:F2}) 끝 방향 {pa[pa.Length - 1].yaw:F0}° 돈 폭 {pa.Max(q => q.yaw) - pa.Min(q => q.yaw):F0}°";
                        outp.Add($"{kv.Key} {c.length:F2}s start({tb[0].x:F2},{tb[0].z:F2}) mid({tb[tb.Length / 2].x:F2},{tb[tb.Length / 2].z:F2}) end({tb[tb.Length - 1].x:F2},{tb[tb.Length - 1].z:F2}) {walk}");
                    }
                }
                finally { A.graph.Destroy(); A.body.Dispose(); A.heights.Dispose(); FreeMade(A); }
            }
            return string.Join("\n", outp);
        }

        static IEnumerable<JObject> Arr(JObject J, string key) => (J[key] as JArray ?? new JArray()).Select(x => (JObject)x);

        /// 키 벽 시각을 시계에 맞춘다. 칼 부딪힘 멈춤이 렌더 중에 끼면 뒤 키가 밀리는데, 옛 사본은 그대로라 hit 그림·60fps 창이 어긋났다(검토 12-12 4단계).
        /// 같은 목록을 고쳐 쓴다(장마다 넘긴 SeqFrame.keyWalls도 같이 맞는다).
        public static void SyncKeyWalls(SeqResult res, SeqClock clock, float? firstFxScene)
        {
            res.keyWalls.Clear();
            if (res.keys.Count > 0) res.keyWalls.AddRange(res.keys.Select(h => h.wall));
            else if (firstFxScene.HasValue) res.keyWalls.Add(clock.WallAt(firstFxScene.Value));
        }

        // 히트스톱으로 늘어난 벽시간: 장면 시각 t 앞에서 멈춘 시간의 합을 더한다
        public static float WallAt(List<(float, float)> stops, float t) => t + stops.Where(s => s.Item1 < t - 1e-4f).Sum(s => s.Item2);

        /// 묶음 규칙의 키 역할(role)이 있으면 그것.
        static string RuleRole(VfxMotionRule r) => r?.role;

        /// 미리 푼 묶음 사건 하나와 고른 규칙.
        class Pending { public SeqEvent se; public VfxMotionRule rule; public VfxMotionTrack track; public float speed = 1f; }

        class CamState
        {
            public float pitch, yaw, distance, fov, roll; public Vector3 target; public string lookAt;
            public CamState Copy() => (CamState)MemberwiseClone();
            public CamState With(JObject k, Profile p)
            {
                var c = Copy();
                if (k["preset"] != null) { var pr = p.Camera((string)k["preset"]); c.pitch = pr.pitch; c.yaw = pr.yaw; c.distance = pr.distance; c.fov = pr.fov; c.target = pr.target; }
                if (k["pitch"] != null) c.pitch = (float)k["pitch"];
                if (k["yaw"] != null) c.yaw = (float)k["yaw"];
                if (k["distance"] != null) c.distance = (float)k["distance"];
                if (k["fov"] != null) c.fov = (float)k["fov"];
                if (k["target"] != null) { var v = k["target"].ToObject<float[]>(); c.target = new Vector3(v[0], v[1], v[2]); c.lookAt = null; }
                if (k["roll"] != null) c.roll = (float)k["roll"];
                if (k["lookAt"] != null) c.lookAt = (string)k["lookAt"];
                return c;
            }
            public static CamState Lerp(CamState a, CamState b, float w) => new CamState
            {
                pitch = Mathf.Lerp(a.pitch, b.pitch, w), yaw = Mathf.LerpAngle(a.yaw, b.yaw, w), distance = Mathf.Lerp(a.distance, b.distance, w),
                fov = Mathf.Lerp(a.fov, b.fov, w), target = Vector3.Lerp(a.target, b.target, w), roll = Mathf.LerpAngle(a.roll, b.roll, w), lookAt = b.lookAt
            };
        }

        /// 카메라 흔들림 모양(진폭 1): 가로 sin, 세로 cos×0.7. 가로는 138 rad/s(≈22 Hz): 190은 60fps에서 π 배수 근처라 장마다 거의 0이었다(배우 떨림과 같은 까닭).
        public static Vector2 CamShake(float since) => new Vector2(Mathf.Sin(since * 138f), Mathf.Cos(since * 150f) * 0.7f);

    }
}
