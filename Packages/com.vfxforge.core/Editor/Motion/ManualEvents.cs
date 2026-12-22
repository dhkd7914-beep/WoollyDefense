using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 손으로 적은 동작 사건: Motions/<rig>/_events.json = {"<클립 이름>#<초>": "<사건>"}.
    /// 자동으로 못 찾는 때(활 놓기 release, 주문 시전 cast 등)를 적는다. 한 클립에 적은 종류는 자동 것을 덮는다.
    public static class ManualEvents
    {
        public const string File = "_events.json";

        /// 클립 이름 → (초, 사건) 목록.
        public static Dictionary<string, List<(float t, string kind)>> Parse(string json, string path)
        {
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException e) { throw new RecipeError(path, "JSON이 아니다: " + e.Message); }
            var r = new Dictionary<string, List<(float, string)>>();
            foreach (var p in o.Properties())
            {
                int i = p.Name.LastIndexOf('#');
                if (i <= 0 || !float.TryParse(p.Name.Substring(i + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float t) || t < 0f)
                    throw new RecipeError($"{path}.{p.Name}", "열쇠는 \"<클립 이름>#<초>\" (예: \"Cast_Fireball#0.42\")");
                string kind = p.Value.Type == JTokenType.String ? (string)p.Value : null;
                if (kind == null || System.Array.IndexOf(VfxMotionEvent.Kinds, kind) < 0)
                    throw new RecipeError($"{path}.{p.Name}", $"'{p.Value}' — 사건 이름({string.Join(", ", VfxMotionEvent.Kinds)}). 활 놓기·주문 떠남은 release");
                string clip = p.Name.Substring(0, i);
                if (!r.TryGetValue(clip, out var l)) r[clip] = l = new List<(float, string)>();
                l.Add((t, kind));
            }
            return r;
        }

        /// 폴더의 _events.json(없으면 빈 것).
        public static Dictionary<string, List<(float t, string kind)>> Load(string folder)
        {
            string f = Path.Combine(Forge.ProjectRoot, folder, File);
            return System.IO.File.Exists(f) ? Parse(System.IO.File.ReadAllText(f), $"{folder}/{File}") : new Dictionary<string, List<(float, string)>>();
        }

        /// 이 클립을 가리키는 열쇠: 클립 이름, 없으면 파일 이름(동작 하나짜리 FBX).
        public static string Key(Dictionary<string, List<(float t, string kind)>> manual, AnimationClip clip)
        {
            if (manual == null || clip == null) return clip != null ? clip.name : "";
            if (manual.ContainsKey(clip.name)) return clip.name;
            var file = Path.GetFileNameWithoutExtension(UnityEditor.AssetDatabase.GetAssetPath(clip));
            return !string.IsNullOrEmpty(file) && manual.ContainsKey(file) ? file : clip.name;
        }

        /// 이 클립 몫을 글자로(없으면 ""). 기록이 낡았는지 볼 때 쓴다.
        public static string Hash(Dictionary<string, List<(float t, string kind)>> manual, string clip) =>
            manual != null && manual.TryGetValue(clip, out var l)
                ? string.Join(";", l.OrderBy(x => x.t).Select(x => $"{x.t.ToString("0.####", CultureInfo.InvariantCulture)}={x.kind}"))
                : "";

        /// 자동 사건에 손으로 적은 것을 합친다. 자리는 그때 오른손(손이 없으면 엉덩이), 방향은 가슴→손.
        public static List<VfxMotionEvent> Merge(List<VfxMotionEvent> auto, Dictionary<string, List<(float t, string kind)>> manual, string clip, MotionSamples s)
        {
            if (manual == null || !manual.TryGetValue(clip, out var mine) || mine.Count == 0) return auto;
            var kinds = new HashSet<string>(mine.Select(x => x.kind));
            var o = auto.Where(e => !kinds.Contains(e.kind)).ToList();
            foreach (var (t, kind) in mine)
            {
                int i = s.count > 0 ? Mathf.Clamp(Mathf.RoundToInt(t / s.dt), 0, s.count - 1) : 0;
                Vector3 pos = s.hips.Length > i ? s.hips[i] : Vector3.zero, dir = Vector3.forward;
                if (s.hands.Length > 0)
                {
                    pos = s.hands[s.hands.Length - 1][i];
                    var chest = s.chest.Length > i ? s.chest[i] : pos - Vector3.forward * 0.3f;
                    if ((pos - chest).sqrMagnitude > 1e-6f) dir = (pos - chest).normalized;
                }
                o.Add(new VfxMotionEvent { kind = kind, blade = s.hands.Length > 0 ? s.hands.Length - 1 : 0, time = t, start = t, end = t, position = pos, direction = dir, rotation = Quaternion.LookRotation(dir, Vector3.up), strength = 1f });
            }
            return MotionDetect.Order(o);
        }
    }
}
