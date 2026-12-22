using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 발사를 앞둔 한 장의 세계 좌표(m). 뻗은 거리는 발사 때 정해진 목표를 향한 가슴 기준의 투영값이다.
    public class SeqCastHandSample
    {
        public float scene, wall;
        public float[] chest, left, right;
        public float? leftReach, rightReach;
    }

    /// 대본 castHands 한 줄의 검수 결과. 선언한 손, 동작의 cast 사건, 실제 발사 위치를 별도로 기록한다.
    public class SeqCastHand
    {
        public const float Window = 0.15f, Tolerance = 0.05f;
        const float Epsilon = 1e-4f;
        public string actor, hand, projectile, where, expectedWhere, eventHand, leading;
        public bool whereMatches, autoBound;
        public List<string> bind = new List<string>();
        public int fx;
        public float at;
        public int? frame;
        public float? scene, wall, originGap, leftReach, rightReach, leftPeak, rightPeak;
        public float[] origin, target;
        public List<SeqCastHandSample> samples = new List<SeqCastHandSample>();
        public List<string> warnings = new List<string>();

        /// fx의 at을 장면 초로 풀고 to·dur 짝을 검사한 뒤에 읽는다. auto는 렌더용 대본 사본에만 적용한다.
        public static List<SeqCastHand> Parse(JObject script, IReadOnlyCollection<string> actors, string path,
            System.Func<string, IEnumerable<SeqEvent>> eventsOf = null)
        {
            var result = new List<SeqCastHand>();
            if (script["castHands"] == null) return result;
            if (!(script["castHands"] is JArray declarations)) throw new RecipeError(path + ".castHands", "발사 손 선언의 배열이어야 한다");
            var effects = script["fx"] as JArray ?? new JArray();
            var indices = new Dictionary<string, int>();
            for (int i = 0; i < effects.Count; i++)
            {
                if (!(effects[i] is JObject effect) || effect["id"]?.Type != JTokenType.String) continue;
                string id = (string)effect["id"];
                if (indices.ContainsKey(id)) throw new RecipeError($"{path}.fx[{i}].id", $"'{id}' — 같은 id가 둘이다");
                indices.Add(id, i);
            }
            var used = new HashSet<string>();
            int Claim(string id, string key)
            {
                if (!indices.TryGetValue(id, out int index)) throw new RecipeError(key, $"'{id}'인 fx가 없다");
                if (!used.Add(id)) throw new RecipeError(key, $"'{id}'의 발사 손을 여러 번 선언했다");
                return index;
            }
            var changes = new List<(JObject fx, string joint)>();
            for (int i = 0; i < declarations.Count; i++)
            {
                string p = $"{path}.castHands[{i}]";
                if (!(declarations[i] is JObject d)) throw new RecipeError(p, "actor, hand, projectile을 적은 객체여야 한다");
                foreach (var k in d.Properties())
                    if (k.Name != "actor" && k.Name != "hand" && k.Name != "projectile" && k.Name != "bind")
                        throw new RecipeError(p + "." + k.Name, "actor, hand, projectile, bind만 쓸 수 있다");
                string Read(string key) => d[key]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)d[key])
                    ? (string)d[key] : throw new RecipeError(p + "." + key, "이름이 필요하다");
                string actor = Read("actor"), hand = Read("hand"), id = Read("projectile");
                if (!actors.Contains(actor)) throw new RecipeError(p + ".actor", $"'{actor}' 배우가 없다");
                bool auto = hand == "auto";
                if (!auto && hand != "left" && hand != "right") throw new RecipeError(p + ".hand", "left, right 또는 auto로 적는다");
                if (d["bind"] != null && (!auto || !(d["bind"] is JArray)))
                    throw new RecipeError(p + ".bind", "hand가 auto일 때 함께 옮길 fx id의 배열로 적는다");
                int index = Claim(id, p + ".projectile");
                var e = (JObject)effects[index];
                if (e["to"] == null || e["to"].Type == JTokenType.Null) throw new RecipeError(p + ".projectile", $"'{id}'는 to가 있는 fx의 id여야 한다");
                if (e["at"]?.Type != JTokenType.Integer && e["at"]?.Type != JTokenType.Float)
                    throw new RecipeError($"{path}.fx[{index}].at", "발사 시각을 먼저 장면 초로 풀어야 한다");
                float at = (float)e["at"];
                var events = eventsOf?.Invoke(actor);
                if (auto) hand = AutoHand(events, actor, at, p + ".hand");
                string expected = actor + (hand == "left" ? ".lhand" : ".rhand");
                var where = e["where"];
                var c = new SeqCastHand
                {
                    actor = actor, hand = hand, projectile = id, fx = index, at = at, autoBound = auto,
                    expectedWhere = expected, where = auto ? expected : where?.Type == JTokenType.String ? (string)where : where?.ToString(Newtonsoft.Json.Formatting.None),
                    whereMatches = auto || (where?.Type == JTokenType.String && (string)where == expected)
                };
                if (auto)
                {
                    c.eventHand = hand;
                    void Bind(int j)
                    {
                        var fx = (JObject)effects[j];
                        CheckBinding(fx, actor, $"{path}.fx[{j}]");
                        changes.Add((fx, expected));
                    }
                    Bind(index);
                    if (d["bind"] is JArray ids)
                        for (int j = 0; j < ids.Count; j++)
                        {
                            string key = $"{p}.bind[{j}]";
                            if (ids[j].Type != JTokenType.String || string.IsNullOrWhiteSpace((string)ids[j]))
                                throw new RecipeError(key, "함께 옮길 fx id가 필요하다");
                            Bind(Claim((string)ids[j], key));
                            c.bind.Add((string)ids[j]);
                        }
                }
                else
                {
                    if (!c.whereMatches) c.Warn($"fx[{index}].where가 '{c.where ?? "(생략)"}'이다. 선언한 손은 '{expected}'이다");
                    if (events != null) c.MatchEvent(events);
                }
                result.Add(c);
            }
            // 모든 선언을 검사한 뒤 한 번에 반영한다. follow:true 또는 초는 Spawn이 where에서 읽는다.
            foreach (var change in changes)
            {
                change.fx["where"] = change.joint;
                if (change.fx["follow"]?.Type == JTokenType.String) change.fx["follow"] = change.joint;
            }
            return result;
        }

        static string AutoHand(IEnumerable<SeqEvent> events, string actor, float at, string path)
        {
            // SeqTimes.Resolve가 사건으로 적은 at을 소수 넷째 자리로 반올림한다. 프레임 근처의 다른 사건을 빌리지 않는다.
            var matches = events?.Where(ev => ev.actor == actor && ev.e?.kind == "cast" &&
                (ev.scene == at || (float)System.Math.Round(ev.scene, 4) == at)).Take(2).ToArray();
            if (matches == null || matches.Length == 0)
                throw new RecipeError(path, $"'{actor}'의 발사 시각 {at:0.####}초에 cast 사건이 없다");
            if (matches.Length != 1 || (matches[0].e.blade != 0 && matches[0].e.blade != 1))
                throw new RecipeError(path, $"'{actor}'의 {at:0.####}초 cast 사건에서 한 손을 확정할 수 없다. left 또는 right로 지정한다");
            return matches[0].e.blade == 0 ? "left" : "right";
        }

        static void CheckBinding(JObject fx, string actor, string path)
        {
            bool Joint(JToken t) => t?.Type == JTokenType.String &&
                ((string)t == actor + ".lhand" || (string)t == actor + ".rhand" || (string)t == actor + ".tip");
            if (!Joint(fx["where"])) throw new RecipeError(path + ".where", $"자동 지정은 '{actor}'의 lhand, rhand, tip에서만 가능하다");
            if (fx["follow"]?.Type == JTokenType.String && !Joint(fx["follow"]))
                throw new RecipeError(path + ".follow", $"자동 지정한 손과 함께 움직이려면 true, 초 또는 '{actor}'의 손을 쓴다");
            if (fx["ground"] != null && (fx["ground"].Type != JTokenType.Boolean || (bool)fx["ground"]))
                throw new RecipeError(path + ".ground", "바닥에 붙이는 효과는 손에 자동 지정할 수 없다");
        }

        void Warn(string message) => warnings.Add($"castHands {actor}/{projectile} ({at:0.###}초) {message}");

        /// MotionSampler의 hands 순서는 왼손, 오른손이다. 한 장에 두 사건이 함께 있으면 어느 손도 배제하지 않는다.
        public void MatchEvent(IEnumerable<SeqEvent> events)
        {
            bool left = false, right = false;
            foreach (var ev in events)
            {
                if (ev.actor != actor || ev.e?.kind != "cast" || Mathf.Abs(ev.scene - at) > Epsilon) continue;
                left |= ev.e.blade == 0;
                right |= ev.e.blade == 1;
            }
            eventHand = left && right ? "both" : left ? "left" : right ? "right" : null;
            if (eventHand != null && eventHand != "both" && eventHand != hand)
                Warn($"동작의 cast 사건은 {eventHand}인데 선언한 손은 {hand}다");
        }

        static float[] XYZ(Vector3 v) => new[] { v.x, v.y, v.z };
        static Vector3 Point(float[] p) => new Vector3(p[0], p[1], p[2]);

        public void Sample(float st, float time, Vector3 chest, Vector3 left, Vector3 right)
        {
            if (scene.HasValue || st < at - Window - Epsilon || (samples.Count > 0 && st <= samples[samples.Count - 1].scene + 1e-5f)) return;
            samples.Add(new SeqCastHandSample { scene = st, wall = time, chest = XYZ(chest), left = XYZ(left), right = XYZ(right) });
        }

        /// fx의 offset·ground까지 반영된 실제 원점과 Spawn이 쓴 목표를 첫 장에서 잰다. 표본은 히트스톱 중에 중복하지 않는다.
        public void Launch(int index, float st, float time, Vector3 from, Vector3 to)
        {
            frame = index; scene = st; wall = time;
            origin = XYZ(from); target = XYZ(to);
            samples.RemoveAll(s => s.scene < st - Window - Epsilon);
            foreach (var s in samples)
            {
                var chest = Point(s.chest);
                var dir = to - chest;
                if (dir.sqrMagnitude < 1e-8f) continue;
                dir.Normalize();
                float l = Vector3.Dot(Point(s.left) - chest, dir), r = Vector3.Dot(Point(s.right) - chest, dir);
                s.leftReach = l; s.rightReach = r;
                leftPeak = Mathf.Max(leftPeak ?? l, l); rightPeak = Mathf.Max(rightPeak ?? r, r);
            }
            var last = samples.LastOrDefault();
            if (last == null || Mathf.Abs(last.scene - st) > Epsilon)
            {
                Warn("발사 장에서 두 손의 뼈를 찾지 못해 손 위치를 확인할 수 없다");
                return;
            }
            float gap = Vector3.Distance(from, Point(hand == "left" ? last.left : last.right));
            originGap = gap;
            if (gap > Tolerance + 1e-5f) Warn($"발사 원점이 {expectedWhere}에서 {gap:0.###} m 떨어졌다. where, offset, ground를 확인한다");
            leftReach = last.leftReach; rightReach = last.rightReach;
            if (!leftReach.HasValue || !rightReach.HasValue)
            {
                Warn("목표가 가슴과 겹쳐 어느 손이 더 뻗었는지 잴 수 없다");
                return;
            }
            float diff = leftReach.Value - rightReach.Value;
            leading = Mathf.Abs(diff) <= Tolerance + 1e-5f ? "tie" : diff > 0 ? "left" : "right";
            if (eventHand == null && leading != "tie" && leading != hand)
                Warn($"발사 장에서 선언한 {hand}보다 {leading} 손이 목표 쪽으로 {Mathf.Abs(diff):0.###} m 더 뻗었다");
        }

        public void CollectWarnings(List<string> output)
        {
            if (!scene.HasValue) Warn("촬영 구간에 발사체가 나오지 않아 손 위치를 확인할 수 없다");
            output.AddRange(warnings);
        }
    }

    public static partial class Seq
    {
        static void SampleCastHands(SeqResult result, Dictionary<string, Actor> actors, List<JObject> effects,
            Dictionary<string, VfxForgePlayer> fxById, float st, float wall)
        {
            foreach (var c in result.castHands)
            {
                if (c.scene.HasValue || st < c.at - SeqCastHand.Window - 1e-4f) continue;
                var a = actors[c.actor];
                // Hand()는 뼈가 없으면 가슴 자리를 돌려준다. 그 자리를 손으로 잘못 측정하지 않는다.
                if (a.body.IsHuman && a.anim.avatar != null && a.anim.avatar.isValid)
                {
                    var l = a.anim.GetBoneTransform(HumanBodyBones.LeftHand);
                    var r = a.anim.GetBoneTransform(HumanBodyBones.RightHand);
                    if (l != null && r != null) c.Sample(st, wall, a.chest.position, l.position, r.position);
                }
                if (!fxById.TryGetValue(c.projectile, out var player)) continue;
                var to = effects[c.fx]["to"];
                var target = to.Type == JTokenType.Array ? ToV3(to) : Point((string)to, actors, st);
                c.Launch(result.frames, st, wall, player.transform.position, target);
            }
        }
    }
}
