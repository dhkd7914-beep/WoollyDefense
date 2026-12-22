using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 폴더(또는 파일 하나)의 동작 클립 목록과 사건. 기록이 없거나 낡은 클립만 굽고, Motions/<rig>/_list.json에 쓴다.
    /// 산 동작 꾸러미에서 꺼낸 수백 개 중 쓸 것을 고를 때 본다(사건 종류·닿는 때·길이).
    public static class MotionList
    {
        public class Ev { public string kind, dir; public float t, contact; public bool recovery; }
        /// 베기·hit·찌르기 방향 분류("down"|"up"|"horiz"|"thrust", 해당 없으면 null).
        public static string SwingDir(string kind, Vector3 direction)
        {
            if (kind == "thrust") return "thrust";
            if (kind != "swing" && kind != "hit") return null;
            if (direction.sqrMagnitude < 1e-4f) return null;
            var d = direction.normalized;
            if (d.y <= -0.5f) return "down";
            if (d.y >= 0.5f) return "up";
            return "horiz";
        }

        /// 사건의 방향. swing의 direction은 베기 면의 법선이라(MotionDetect) 칼끝 길 처음→끝(몸 뿌리 공간)으로 나눈다.
        /// 칼끝 표본이 없으면 법선이 위아래일 때만 가로로 본다(세로 면은 내려·올려를 알 수 없어 null).
        public static string SwingDir(VfxMotionEvent e)
        {
            if (e == null) return null;
            if (e.kind != "swing") return SwingDir(e.kind, e.direction);
            if (e.tips != null && e.tips.Length >= 2)
            {
                var pts = e.tips.Select(t => Seq.SeqEvents.SampleToRoot(e, t)).ToList();
                float len = 0f, rise = 0f;
                for (int i = 1; i < pts.Count; i++) { len += (pts[i] - pts[i - 1]).magnitude; rise += Mathf.Abs(pts[i].y - pts[i - 1].y); }
                var chord = pts[pts.Count - 1] - pts[0];
                // 거의 한 바퀴 도는 베기는 처음·끝이 가까워 현이 방향을 못 준다: 길 전체에서 오르내린 몫이 작으면 가로(검토 12-12 2단계)
                // 길이 10 cm 아래는 떨림: 현·길로 방향을 못 정하니 법선으로 돌아간다
                if (len >= 0.1f && chord.magnitude < 0.3f * len) return rise < 0.5f * len ? "horiz" : null;
                if (len >= 0.1f && chord.sqrMagnitude >= 1e-4f) return SwingDir("swing", chord);
            }
            return e.direction.sqrMagnitude > 1e-4f && Mathf.Abs(e.direction.normalized.y) >= 0.5f ? "horiz" : null;
        }

        public class Item
        {
            public string clip, path; public float length; public List<Ev> events = new List<Ev>();
            /// 클립 끝까지 몸 뿌리 이동 [x, z](m)·회전(도)과 제자리 여부(휴머노이드 루트 모션 평균값으로 계산).
            public float[] rootMove; public float rootTurn; public bool inPlace;
            /// 바닥에 누워 있는 때 [처음, 끝](초). 없으면 null. 맞고 쓰러지는 동작을 공격으로 고르지 않게.
            public float[] lie;
        }

        public class Root { public float[] move; public float turn; public bool inPlace; }

        /// 제자리로 보는 한계: 이동 0.15 m, 회전 15도.
        public const float InPlaceMove = 0.15f, InPlaceTurn = 15f;

        /// 평균 속도(m/s, 뿌리 공간)·평균 각속도(도/초)·길이로 뿌리 요약.
        public static Root RootSummary(Vector3 averageSpeed, float averageAngularSpeed, float length)
        {
            var m = averageSpeed * length;
            float turn = averageAngularSpeed * length;
            return new Root { move = new[] { R(m.x), R(m.z) }, turn = R(turn), inPlace = new Vector2(m.x, m.z).magnitude < InPlaceMove && Mathf.Abs(turn) < InPlaceTurn };
        }
        public class Result { public List<Item> items = new List<Item>(); public int baked; public string file; }

        public static Result Run(RigSpec r, string clipOrFolder, Profile p, List<string> warnings)
        {
            string src = (clipOrFolder ?? "").TrimEnd('/');
            var paths = AssetDatabase.IsValidFolder(src)
                ? AssetDatabase.FindAssets("t:AnimationClip", new[] { src }).Select(AssetDatabase.GUIDToAssetPath).Distinct().OrderBy(x => x).ToList()
                : new List<string> { src };
            if (paths.Count == 0 || paths.Count == 1 && !File.Exists(Path.Combine(Forge.ProjectRoot, paths[0])))
                throw new RecipeError("folder", $"'{clipOrFolder}'에 동작이 없다");
            string folder = $"{p.motions.TrimEnd('/')}/{r.name}";
            var manual = ManualEvents.Load(folder);
            var res = new Result { file = $"{folder}/_list.json" };
            foreach (var path in paths)
            {
                var clips = MotionBake.Clips(path);
                var have = Tracks(folder);
                if (clips.Any(c => !MotionBake.Fresh(MotionBake.Find(have, c), r, c, manual)))
                {
                    MotionBake.Bake(r, path, p, warnings);
                    res.baked += clips.Count;
                    have = Tracks(folder);
                }
                foreach (var c in clips)
                {
                    var t = MotionBake.Find(have, c);
                    if (t == null) { warnings.Add($"{path}: '{c.name}' 기록을 못 만들었다"); continue; }
                    var root = RootSummary(c.averageSpeed, c.averageAngularSpeed, c.length);
                    var lie = MotionPose.Lie(r, c);
                    res.items.Add(new Item
                    {
                        clip = c.name, path = path, length = R(t.length), rootMove = root.move, rootTurn = root.turn, inPlace = root.inPlace,
                        lie = lie == null ? null : new[] { R(lie.Value.x), R(lie.Value.y) },
                        events = t.events.Select(e => new Ev { kind = e.kind, dir = SwingDir(e), t = R(e.time), contact = R(Seq.SeqTimes.Contact(e)), recovery = e.recovery }).ToList(),
                    });
                }
            }
            TextureCache.EnsureFolder(folder);
            File.WriteAllText(Path.Combine(Forge.ProjectRoot, res.file), JsonConvert.SerializeObject(res.items, Formatting.Indented));
            return res;
        }

        static List<VfxMotionTrack> Tracks(string folder) =>
            AssetDatabase.IsValidFolder(folder)
                ? AssetDatabase.FindAssets("t:VfxMotionTrack", new[] { folder }).Select(g => AssetDatabase.LoadAssetAtPath<VfxMotionTrack>(AssetDatabase.GUIDToAssetPath(g))).ToList()
                : new List<VfxMotionTrack>();

        static float R(float x) => (float)System.Math.Round(x, 3);
    }
}
