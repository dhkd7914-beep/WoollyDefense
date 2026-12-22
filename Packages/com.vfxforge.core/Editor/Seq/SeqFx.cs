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
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Seq
{
    /// Seq 나눈 조각(12-12 검토 4단계, 동작은 그대로): 이펙트: 대본 fx 띄우기, 묶음(set) 사건과 발사, 칼 부딪힘.
    public static partial class Seq
    {
        /// 대본 fx의 모습: fx.look이 있으면 그것("" = 모습 없음), 없으면 대본 맨 위 look. 없으면 null.
        public static string FxLook(JObject scene, JObject fx)
        {
            var l = fx["look"] != null ? (string)fx["look"] : (string)scene["look"];
            return string.IsNullOrEmpty(l) ? null : l;
        }

        /// 구운 자리 이름: 모습이 있으면 조립표@모습.
        public static string FxKey(string recipe, string look) => look == null ? recipe : recipe + "@" + look;

        /// 모습을 입히면 조립표 이름이 조립표@모습이 되어 프리팹 이름도 그렇다(LookApply).
        public static string FxPrefab(Profile p, string recipe, string look, string vid) =>
            $"{p.work.TrimEnd('/')}/{FxKey(recipe, look)}/{p.outputPrefix}{FxKey(recipe, look)}{(vid != null ? "__" + vid : "")}.prefab";

        // Use the actor selected by the cue even if two hands occupy the same position.
        // Standalone coordinates deliberately use Pinion's unbound fixture.
        static VfxBowBinding? BowInputs(JObject e, Dictionary<string, Actor> actors)
        {
            if (e["where"]?.Type != JTokenType.String) return null;
            var id = (string)e["id"] ?? "fx";
            var origin = ((string)e["where"]).Split('.');
            if (origin.Length != 2 || (origin[1] != "lhand" && origin[1] != "rhand") ||
                !actors.TryGetValue(origin[0], out var actor) || !actor.body.IsHuman)
                throw new RecipeError(id+".bind.grip", "시전자의 lhand 또는 rhand를 지정한다");
            bool left = origin[1] == "lhand";
            var grip = actor.anim.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var fingers = actor.anim.GetBoneTransform(left ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            if (!grip) throw new RecipeError(id+".bind.grip", "활을 들 손이 없다");
            if (!fingers || grip == fingers) throw new RecipeError(id+".bind.stringHand", "반대편 손이 없다");
            Transform bow = null;
            foreach (var blade in actor.body.Blades)
            {
                if (!blade.t || blade.t == grip || !blade.t.IsChildOf(grip)) continue;
                if (bow) throw new RecipeError(id+".bind.bow", "같은 손에 장착한 무기가 둘 이상이다");
                bow = blade.t;
            }
            if (!bow) throw new RecipeError(id+".bind.bow", origin[0]+"의 "+origin[1]+"에 활이 없다");
            string dir = (string)e["dir"];
            var target = dir != null && dir.StartsWith("to:", StringComparison.Ordinal)
                ? PointTransform(dir.Substring(3), actors) : null;
            if (!target) throw new RecipeError(id+".bind.target", "dir에 to:배우.chest 등 조준할 지점을 적는다");
            return new VfxBowBinding { Grip = grip, StringHand = fingers, Bow = bow, Target = target };
        }

        /// 연출 이펙트 하나: 작업 폴더에 구운 프리팹(변이가 있으면 __<id>)이나 대본이 준 프리팹(prefab)을 이름 붙은 자리에 띄운다.
        /// to·dur: where에서 to까지 dur초에 날아간다(남의 프리팹은 통째로, 조립표는 날기 겹).
        static bool Spawn(JObject e, string look, Dictionary<string, Actor> actors, PreviewStage stage, Profile p, List<VfxForgePlayer> live, List<string> warnings, float st = float.NaN)
        {
            var name = (string)e["recipe"]; var vid = (string)e["variant"];
            string prefabPath = (string)e["prefab"] ?? FxPrefab(p, name, look, vid);
            bool direct = IsGraphAsset(prefabPath);
            var prefab = direct ? null : AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (!direct && prefab == null) { warnings.Add($"이펙트 프리팹 없음: {prefabPath} (vfx shot·vfx seq가 대본 fx를 굽는다 — Seq.Render만 부르면 먼저 ShotRunner.BakeScene)"); return false; }
            var at = e["where"] != null && e["where"].Type == JTokenType.Array ? ToV3(e["where"]) : Point((string)e["where"] ?? actors.Keys.First() + ".root", actors, st);
            if ((bool?)e["ground"] ?? false) at.y = 0f;
            var dir = Dir((string)e["dir"], at, actors);
            if (e["offset"] != null) at += Quaternion.LookRotation(dir) * ToV3(e["offset"]);
            var flight = new VfxFlight { speed = (float?)e["speed"] ?? 0f, seconds = (float?)e["seconds"] ?? 0f, endScale = (float?)e["endScale"] ?? 1f, arcHeight = (float?)e["arcHeight"] ?? 0f, ease = (string)e["ease"] };
            if (e["to"] != null)
            {
                var to = e["to"].Type == JTokenType.Array ? ToV3(e["to"]) : Point((string)e["to"], actors, st);
                float dur = (float)e["dur"], dist = (to - at).magnitude;
                flight.seconds = dur; flight.speed = dist / dur;
                if (dist > 1e-4f) dir = to - at;
            }
            var playback = new VfxPlayback {
                Life = (float?)e["life"], Tail = (float?)e["tail"], Rate = (float?)e["rate"],
                ContactTime=(float?)e["contactTime"], AxisDegrees=(float?)e["axisDegrees"]
            };
            if (!direct && prefab.TryGetComponent<PinionMotion>(out var motion) && motion.action == PinionMotion.Action.Nock)
                playback.Bow = BowInputs(e, actors);
            if (e["bladeBinding"] != null)
            {
                var specBlade = e["bladeBinding"] as JObject;
                var actorId = (string)specBlade?["actor"];
                string handName = (string)specBlade?["hand"];
                if (actorId == null || !actors.TryGetValue(actorId,out var owner) || !owner.body.IsHuman ||
                    (handName != "left" && handName != "right"))
                    throw new RecipeError("fx.bladeBinding","배우 이름과 무기를 쥔 손 left/right가 필요하다");
                var hand = owner.anim.GetBoneTransform(handName=="left" ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                int index = (int?)specBlade["index"] ?? 0;
                if(index<0 || index>=owner.body.Blades.Length || direct ||
                    !prefab.GetComponentsInChildren<VfxArticulated>(true).Any(a => a is IVfxBladePose))
                    throw new RecipeError("fx.bladeBinding","사용할 수 있는 칼 번호와 검 연결형 프리팹이 필요하다");
                var (weapon, hilt, tip) = owner.body.Blades[index];
                if (!hand || !weapon || !weapon.IsChildOf(hand))
                    throw new RecipeError("fx.bladeBinding.hand","선택한 손에 해당 칼이 없다");
                playback.Blade = new VfxBladeBinding { Grip=hand, Weapon=weapon, Pivot=owner.hips, Hilt=hilt, Tip=tip };
            }
            if (e["prefab"] != null && (direct || prefab.GetComponentsInChildren<ParticleSystem>(true).Length == 0))
            {
                string hold = e["life"] != null ? $"life {(float)e["life"]:0.##}초" : $"애니메이터 클립 길이(없으면 {VfxForgePlayer.NoParticleHold:0}초)";
                if (direct || prefab.GetComponentsInChildren<VisualEffect>(true).Length > 0)
                {
                    // VFX Graph 프리팹은 남은 입자를 못 센다: life만큼 낸 뒤 꼬리만큼 더 둔다. life를 적었으면 알릴 것이 없다
                    if (e["life"] == null) warnings.Add($"'{e["prefab"]}'은 VFX Graph 프리팹이라 남은 입자를 못 센다 — {hold}만큼 낸 뒤 {((float?)e["tail"] ?? VfxForgePlayer.ForeignTail):0.##}초 더 두고 거둔다. 다른 길이는 life·tail로");
                }
                else if (!prefab.GetComponentInChildren<VfxArticulated>(true) ||
                    (e["life"] == null && !prefab.GetComponentsInChildren<VfxArticulated>(true).Any(pose => pose.enabled && pose.DefaultLife > 0f)))
                    warnings.Add($"'{e["prefab"]}' 프리팹에 입자계가 없다 — {hold}만큼 둔다. 다른 길이는 life로");
            }
            GameObject go;
            if (direct)
            {
                go = new GameObject(Path.GetFileNameWithoutExtension(prefabPath));
                SceneManager.MoveGameObjectToScene(go, stage.Scene);
                go.AddComponent<VisualEffect>().visualEffectAsset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(prefabPath);
            }
            else go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stage.Scene);
            var spec = e["graph"] as JObject;
            VisualEffect graph = null;
            if (spec != null)
            {
                graph = PickGraph(go, spec, spec.Path);
                GraphProperties(graph.visualEffectAsset, spec, spec.Path, actors, graph);
                // StartForeign의 Reinit이 시작 사건을 보낸다. SendEvent로 중복 발사하지 않는다.
                if (spec["event"] != null) graph.initialEventName = (string)spec["event"];
            }
            var pl = go.GetComponent<VfxForgePlayer>() ?? go.AddComponent<VfxForgePlayer>();
            pl.Manual = true; pl.KillAtJudgeEnd = false; pl.DestroyOnFinish = false;
            if (e["afterArrival"] != null)
            {
                NeedNum(e,"afterArrival","fx",true);
                if (flight.seconds<=0 || (float)e["afterArrival"]<0 || e["prefab"]==null)
                    throw new RecipeError("fx.afterArrival","비행하는 프리팹에 도착 후 남을 초를 0 이상으로 적는다");
                playback.AfterArrival=(float)e["afterArrival"];
            }
            if (e["tint"] != null || e["alpha"] != null)
            {
                var tint = e["tint"] != null ? PrefabTweak.ParseColor(e["tint"], "fx.tint") : Color.white;
                if (PrefabTweak.Apply(go, tint, (float?)e["alpha"] ?? 1f) == 0)
                    warnings.Add($"'{prefabPath}'에 입자계가 없어 tint·alpha가 먹지 않았다(VFX Graph·메시는 그대로)");
            }
            bool align3D = (bool?)e["align3D"] ?? (e["to"] != null && e["rot"] == null && Mathf.Abs(dir.normalized.y) > 0.05f);
            if (e["follow"] != null)
            {
                var fl = e["follow"];
                string targetSpec = fl.Type == JTokenType.String ? (string)fl
                    : ((fl.Type == JTokenType.Boolean && (bool)fl) || fl.Type == JTokenType.Float || fl.Type == JTokenType.Integer)
                        ? (e["where"]?.Type == JTokenType.String ? (string)e["where"] : null) : null;
                float? followSec = (fl.Type == JTokenType.Float || fl.Type == JTokenType.Integer) ? (float)fl : (float?)e["followDur"];
                var tr = PointTransform(targetSpec, actors);
                if (tr != null)
                {
                    playback.Follow = tr;
                    playback.FollowSeconds = followSec;
                }
                else if (fl.Type != JTokenType.Boolean || (bool)fl)
                    warnings.Add($"fx.follow: '{targetSpec ?? "(where 없음)"}' 뼈/자리를 못 찾아 제자리에 뒀다");
            }
            pl.Launch(at, dir, (float?)e["size"] ?? 1f, flight, playback, align3D);
            if (spec?["signals"] is JObject signals)
                foreach (var route in signals.Properties()) pl.BindGraphSignal(route.Name, graph, (string)route.Value);
            // Apply the cue's extra rotation after launch, then preserve it in follow space.
            if (e["rot"] != null)
            {
                go.transform.rotation *= Quaternion.Euler(ToV3(e["rot"]));
                var tr = playback.Follow;
                if (tr) pl.Follow(tr, tr.InverseTransformPoint(at), Quaternion.Inverse(tr.rotation) * go.transform.rotation,
                    playback.FollowSeconds ?? float.PositiveInfinity);
            }
            live.Add(pl);
            return true;
        }

        /// 배우의 동작 기록(없거나 캐릭터·클립이 바뀌었으면 굽는다). 배우마다 별칭당 한 번.
        static VfxMotionTrack TrackOf(Actor A, string alias, Dictionary<string, AnimationClip> clips, Profile p, List<string> warnings)
        {
            if (A.trackCache.TryGetValue(alias, out var t)) return t;
            var clip = clips[alias];
            if (A.spec.sceneGeometry)
            {
                if (A.trackCache.Count == 0)
                    warnings.Add($"{A.name}: 대본 twoHand·swordScale이 캐릭터 설정과 달라 동작 기록을 이 칼로 장면마다 새로 잰다(늘 쓰면 캐릭터 설정에 넣는다)");
                var manual = A.rigName != null ? ManualEvents.Load($"{p.motions.TrimEnd('/')}/{A.rigName}") : null;
                return A.trackCache[alias] = MotionBake.Analyze(A.spec, clip, A.rigName ?? A.name, manual);
            }
            if (A.rigName != null)
            {
                string folder = $"{p.motions.TrimEnd('/')}/{A.rigName}";
                t = AssetDatabase.IsValidFolder(folder)
                    ? MotionBake.Find(AssetDatabase.FindAssets("t:VfxMotionTrack", new[] { folder }).Select(g => AssetDatabase.LoadAssetAtPath<VfxMotionTrack>(AssetDatabase.GUIDToAssetPath(g))), clip)
                    : null;
                if (t == null || !MotionBake.Fresh(t, A.spec, clip, ManualEvents.Load(folder)))
                {
                    string why = t == null ? "없어" : "캐릭터 설정이나 클립이 바뀌어(낡음)";
                    t = MotionBake.Find(MotionBake.Bake(A.spec, AssetDatabase.GetAssetPath(clip), p, warnings).Select(r => r.track), clip);
                    warnings.Add($"{A.name}: '{clip.name}' 동작 기록이 {why} 다시 구웠다");
                }
            }
            else t = MotionBake.Analyze(A.spec, clip, A.name);
            return A.trackCache[alias] = t;
        }

        /// 배우 구간들의 동작 사건을 장면 시각으로(맞는 구간·moves 돌진 없이). 사건 시각 풀기와 묶음 사건이 함께 쓴다.
        static List<SeqEvent> ActorEvents(Actor A, Dictionary<string, AnimationClip> clips, Profile p, float end, List<string> warnings)
        {
            var segs = A.segs.Select(s => new SeqSegment { at = s.at, from = s.from, to = s.to, speed = s.speed, loop = s.loop, clip = s.clip, clipLength = clips[s.clip].length }).ToList();
            return SeqEvents.Resolve(A.name, segs, alias => TrackOf(A, alias, clips, p, warnings), end);
        }

        /// 배우 하나의 묶음 사건: 동작 기록(없으면 굽기)의 사건을 구간대로 장면 시각에 풀고, 맞는 구간 밖 hit을 빼고, moves 돌진을 더해 규칙을 고른다.
        static List<Pending> SetEvents(Actor A, JObject jo, string path, Dictionary<string, AnimationClip> clips, Profile p, float end, Dictionary<string, VfxMotionSet> sets, List<string> warnings)
        {
            string setName = (string)jo["set"], look = (string)jo["look"];
            string key = setName + "@" + look;
            if (!sets.TryGetValue(key, out var set)) sets[key] = set = SetBaker.Bake(setName, look, p, warnings).set;
            A.set = set;
            VfxMotionTrack Track(string alias) => TrackOf(A, alias, clips, p, warnings);
            var evs = ActorEvents(A, clips, p, end, warnings);
            List<Vector2> windows;
            try
            {
                windows = jo["hits"] == null ? new List<Vector2>()
                    : jo["hits"].Type == JTokenType.String && (string)jo["hits"] == "all" ? null
                    : jo["hits"].ToObject<float[][]>().Select(w => new Vector2(w[0], w[1])).ToList();
            }
            catch (Exception) { throw new RecipeError(path + ".hits", "[[시작, 끝], ...] 장면 초 목록이나 \"all\"이어야 한다"); }
            evs = SeqEvents.FilterHits(evs, windows);
            evs.AddRange(MoveDashes(A, end));
            var o = new List<Pending>();
            foreach (var se in evs)
            {
                var track = se.world ? null : Track(se.clip);
                var rule = set.Pick(track != null ? track.clip : "", track != null ? track.clipName : null, se.e);
                if (rule == null || rule.prefab == null) continue;
                var seg = A.segs.LastOrDefault(s => s.at <= se.scene + 1e-4f);
                o.Add(new Pending { se = se, rule = rule, track = track, speed = se.world || seg == null ? 1f : Mathf.Max(1e-3f, seg.speed) });
            }
            return o;
        }

        /// 배우 moves가 4 m/s 넘게 옮기는 구간 → 돌진(세계 좌표). 자리는 출발점.
        static IEnumerable<SeqEvent> MoveDashes(Actor A, float end)
        {
            if (A.moves.Count == 0) yield break;
            var start = new Dictionary<Move, Vector3>();
            var planned = A.planned;
            var pts = new List<Vector3>();
            for (int k = 0; k * Dt <= end + 1e-4f; k++)
            {
                float t = k * Dt;
                foreach (var m in A.moves)
                {
                    if (t < m.at - 1e-4f) break;
                    if (!start.ContainsKey(m)) start[m] = planned;
                    if (t > m.at + m.dur + Dt) continue;
                    float u = Mathf.Clamp01((t - m.at) / m.dur);
                    float e = m.ease == "linear" ? u : m.ease == "in" ? u * u : m.ease == "inout" ? Mathf.SmoothStep(0, 1, u) : 1f - (1f - u) * (1f - u);
                    planned = Vector3.Lerp(start[m], m.by ? start[m] + m.to : m.to, e);
                }
                pts.Add(planned);
            }
            var vel = new List<(float t, Vector3 v)>();
            for (int i = 0; i + 1 < pts.Count; i++) vel.Add((i * Dt, (pts[i + 1] - pts[i]) / Dt));
            foreach (var e in MotionDetect.Dash(vel, 4f))
            {
                e.position = pts[Mathf.Clamp(Mathf.RoundToInt(e.start / Dt), 0, pts.Count - 1)];
                yield return new SeqEvent { scene = e.time, e = e, actor = A.name, world = true, seg = -1 };
            }
        }

        /// 묶음 사건 하나를 띄운다. hit은 지금 칼끝(target이 있으면 칼끝 길 위 상대 가슴에 가장 가까운 점), 세계 좌표 사건은 몸 뿌리 기준으로 바꿔서.
        static VfxForgePlayer Fire(Pending x, Actor A, Dictionary<string, Actor> actors, PreviewStage stage, List<VfxForgePlayer> live, List<SeqLaunch> launches, SeqResult res, float wall, float st, float rate = 1f)
        {
            var e = x.se.e; var root = A.body.Root;
            var ev = e;
            if (x.se.world || e.kind == "hit") ev = JsonUtility.FromJson<VfxMotionEvent>(JsonUtility.ToJson(e));
            if (x.se.world) { ev.position = root.InverseTransformPoint(e.position); ev.direction = root.InverseTransformDirection(e.direction); }
            if (e.kind == "hit")
            {
                var world = A.blade != null ? A.TipOf(e.blade) : root.TransformPoint(e.position);
                if (A.target != null && actors.TryGetValue(A.target, out var hitT)) hitT.struckAt = st;
                if (A.target != null && actors.TryGetValue(A.target, out var T) && x.track != null)
                {
                    var cut = x.track.events.FirstOrDefault(s => (s.kind == "swing" || s.kind == "thrust") && s.blade == e.blade && Mathf.Abs(s.start - e.start) < 1e-4f);
                    // 칼끝 길: 표본마다 그 시각의 몸 뿌리로(뿌리 길이 도는 회전 베기에서 띄운 순간 뿌리 하나로 펴면 길이 비틀린다)
                    if (cut?.tips != null && cut.tips.Length > 1) world = SeqEvents.ClosestOnBladeSweep(BladeWorld(A, x.se.seg, cut, cut.hilts), BladeWorld(A, x.se.seg, cut, cut.tips), T.chest.position);
                }
                ev.position = root.InverseTransformPoint(world);
            }
            // 허공 베기 재기: 이 베기 칼선(칼자루~칼끝, 띄운 순간 몸 기준)이 상대 몸통(골반~가슴)에 가장 가까웠던 거리
            if (e.kind == "swing" && A.target != null && actors.TryGetValue(A.target, out var TT) && e.tips != null && e.hilts != null && e.tips.Length > 0 && e.hilts.Length == e.tips.Length)
            {
                // target 하나만 재면 여러 적을 누비며 벨 때 둘째부터 모두 헛친 것으로 나왔다(시험 08)
                var others = actors.Values.Where(o => o == TT || (o != A && o.visible && o.hips != null && o.chest != null)).ToList();
                var path = new List<(Vector3, Vector3)>();
                for (int i = 0; i < e.tips.Length; i++)
                {
                    var M = RootWorldAt(A, x.se.seg, SampleTime(e, i));
                    path.Add((M.MultiplyPoint3x4(SeqEvents.SampleToRoot(e, e.hilts[i])), M.MultiplyPoint3x4(SeqEvents.SampleToRoot(e, e.tips[i]))));
                }
                res.swings.Add(new SeqSwing { actor = A.name, clip = x.se.clip, scene = x.se.scene, wall = wall, gap = SeqWhiff.NearestGap(path, others.Select(o => (o.hips.position, o.chest.position))) });
            }
            // 장 단위로 늦게 띄운 만큼(동작 초) 앞당겨 칼끝과 맞춘다
            var pl = Launch(x.rule, ev, A, stage, live, Mathf.Max(0f, (st - x.se.scene) * x.speed));
            launches.Add(new SeqLaunch { player = pl, e = ev, actor = A.name, scene = x.se.scene, speed = x.speed, tip = A.blade != null ? () => A.TipOf(ev.blade) : (Func<Vector3>)null });
            res.cues.Add(new SeqCue { wall = wall, kind = e.kind, recipe = x.rule.recipe, sound = x.rule.sound, strength = e.strength > 0f ? e.strength : 1f, rate = rate, role = RuleRole(x.rule) });
            return pl;
        }

        static VfxForgePlayer Launch(VfxMotionRule rule, VfxMotionEvent ev, Actor A, PreviewStage stage, List<VfxForgePlayer> live, float late = 0f)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(rule.prefab, stage.Scene);
            var pl = go.GetComponent<VfxForgePlayer>() ?? go.AddComponent<VfxForgePlayer>();
            pl.Manual = true; pl.KillAtJudgeEnd = false; pl.DestroyOnFinish = false;
            VfxMotionLaunch.Launch(pl, ev, A.body.Root, rule.size * A.size, late);
            live.Add(pl);
            return pl;
        }

        /// "around": 배우 이름이면 그 순간 몸이 보는 방향 기준으로 바꾼다: yaw는 보는 방향에 더하고(180이면 정면에서 봄),
        /// target은 골반 아래 땅 점에서 몸 뿌리 기준(배우 yaw + 동작이 돌린 몸 방향) [오른쪽, 위, 앞] 만큼.
        static JObject Around(JObject k, Dictionary<string, Actor> actors, string path)
        {
            var name = (string)k["around"];
            if (!actors.TryGetValue(name, out var A)) throw new RecipeError(path + ".around", $"없는 배우다: {name}");
            float face = A.rig.eulerAngles.y + A.rmYaw;
            if (A.body.IsHuman)
            {
                var l = A.anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg); var r = A.anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                if (l != null && r != null) face = SeqEvents.FacingYaw(l.position, r.position);
            }
            var o = (JObject)k.DeepClone();
            o.Remove("around");
            o["yaw"] = face + ((float?)k["yaw"] ?? 180f);
            var off = k["target"]?.ToObject<float[]>() ?? new[] { 0f, 1f, 0f };
            var hp = A.hips.position;
            var t = new Vector3(hp.x, 0f, hp.z) + Facing(A) * new Vector3(off[0], off[1], off[2]);
            o["target"] = new JArray(t.x, t.y, t.z);
            o["facing"] = face;
            return o;
        }

        /// 두 배우의 칼날 선이 0.1 m 안으로 들어오고 둘 다 4 m/s 넘게 움직이면 칼 부딪힘(같은 짝은 0.3초에 한 번). 묶음이 있는 쪽의 규칙으로 띄운다.
        /// 칼 부딪힘을 보고 띄운다. 멈춤을 넣었으면 true(뒤 키 벽 시각이 밀린다).
        static bool Clashes(Dictionary<string, Actor> actors, float st, float wall, SeqClock clock, List<Shake> shakes,
            Dictionary<string, float> last, PreviewStage stage, List<VfxForgePlayer> live, List<SeqLaunch> launches, HashSet<VfxForgePlayer> free, SeqResult res)
        {
            bool stopAdded = false;
            var list = actors.Values.Where(a => a.blade != null && a.visible && a.hasLast && a.samples.Count > 0).ToList();
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    Actor a = list[i], b = list[j];
                    var owner = a.set != null ? a : b.set != null ? b : null;
                    if (owner == null) continue;
                    var sa = a.samples[a.samples.Count - 1]; var sb = b.samples[b.samples.Count - 1];
                    if (sa.t - a.lastT < 1e-5f || sb.t - b.lastT < 1e-5f) continue;
                    float va = (sa.p - a.lastTip).magnitude / (sa.t - a.lastT), vb = (sb.p - b.lastTip).magnitude / (sb.t - b.lastT);
                    // 앞 장과 이 장 사이를 잘게 나눠 가장 가까웠던 때로 판정한다(빠른 칼은 한 장에 서로 지나친다)
                    SeqEvents.SweptDistance(a.lastHilt, a.lastTip, sa.h, sa.p, b.lastHilt, b.lastTip, sb.h, sb.p, out var c1, out var c2);
                    if (!SeqEvents.Clash(c1, c1, c2, c2, va, vb)) continue;
                    string key = a.name + "|" + b.name;
                    if (last.TryGetValue(key, out var lt) && st - lt < 0.3f) continue;
                    last[key] = st;
                    var root = owner.body.Root;
                    var ev = new VfxMotionEvent
                    {
                        kind = "clash", time = st, start = st, end = st, speed = Mathf.Min(va, vb), strength = Mathf.Clamp01(Mathf.Min(va, vb) / 12f),
                        position = root.InverseTransformPoint((c1 + c2) * 0.5f), rotation = Quaternion.identity, direction = Vector3.forward,
                    };
                    var rule = owner.set.Pick("", ev);
                    if (rule == null || rule.prefab == null) continue;
                    var pl = Launch(rule, ev, owner, stage, live);
                    launches.Add(new SeqLaunch { player = pl, e = ev, actor = owner.name, scene = st });
                    if (rule.stop > 0f) { clock.AddStop(st, rule.stop, 0f, null, false); free.Add(pl); stopAdded = true; } // 부딪힘 멈춤은 키가 아니다(옛 그대로)
                    if (rule.shake.x > 0f) shakes.Add(new Shake { at = st, amp = rule.shake.x, dur = Mathf.Max(0.01f, rule.shake.y) });
                    res.cues.Add(new SeqCue { wall = wall, kind = "clash", recipe = rule.recipe, sound = rule.sound, strength = ev.strength, rate = 1f });
                }
            return stopAdded;
        }
    }
}
