using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 칼 하나. model이 있으면 bone에 붙이고 칼날 선은 메시 가장 긴 축(또는 hilt/tip, 칼 로컬).
    /// model이 없으면 몸으로 베는 것(손톱, 꼬리): hilt/tip은 bone 로컬.
    public class BladeSpec
    {
        public string name, model, bone, mat;
        public Vector3 pos;
        public Quaternion rot = Quaternion.identity;
        public float scale = 1f;
        public Vector3? hilt, tip;
    }

    /// 캐릭터 설정. Assets/VfxForge/Rigs/&lt;이름&gt;.json.
    public class RigSpec
    {
        public string name, model, mat, hips;
        /// 설정 글의 해시. 동작 기록에 남겨 설정이 바뀌면 다시 굽는다.
        public string hash = "";
        public List<BladeSpec> blades = new List<BladeSpec>();
        public List<string> feet;
        public DetectSpec detect = new DetectSpec();
        /// 두 손 쥠: 두 손으로 쥔 서 있는 자세 동작 경로. 있으면 몸을 세울 때 칼을 그 자세의 두 손에 맞춰 붙인다(굽기와 촬영이 같은 칼).
        public string twoHand;
        /// 대본이 칼 쥠(twoHand)·크기(swordScale)를 설정과 다르게 바꿨다. 동작 기록을 장면에서 새로 잰다(설정 폴더에 저장하지 않음).
        public bool sceneGeometry;
        /// 파일 대신 이 몸을 쓴다(시험, 장면 안 몸).
        public GameObject modelObject;
        public string Prefix => "rigs/" + name;
    }

    public static class RigLoader
    {
        static readonly string[] Keys = { "model", "mat", "blades", "feet", "hips", "twoHand", "detect", "note" };
        static readonly string[] BladeKeys = { "name", "model", "bone", "pos", "rot", "scale", "mat", "hilt", "tip" };

        public static RigSpec Load(string name, Profile p)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '/', '\\', '.' }) >= 0)
                throw new RecipeError("rig", "rig은 캐릭터 설정 파일 이름(확장자 없이)이다");
            var path = Path.Combine(Forge.ProjectRoot, p.rigs, name + ".json");
            if (!File.Exists(path))
            {
                var dir = Path.Combine(Forge.ProjectRoot, p.rigs);
                var have = Directory.Exists(dir) ? string.Join(", ", Directory.GetFiles(dir, "*.json").Select(Path.GetFileNameWithoutExtension)) : "";
                throw new RecipeError("rig", $"캐릭터 설정이 없다: {p.rigs}/{name}.json (있는 것: {have})");
            }
            return Parse(File.ReadAllText(path), name);
        }

        public static RigSpec Parse(string json, string name)
        {
            var r = new RigSpec { name = name, hash = Hash128.Compute((json ?? "") + MotionDetect.Version).ToString() };
            string P = r.Prefix;
            JObject o;
            try { o = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException e) { throw new RecipeError(P, e.Message); }
            foreach (var prop in o.Properties())
                if (!Keys.Contains(prop.Name)) throw new RecipeError($"{P}.{prop.Name}", $"모르는 키다({string.Join(", ", Keys)})");
            r.model = Str(o["model"], P + ".model");
            r.mat = Str(o["mat"], P + ".mat");
            r.hips = Str(o["hips"], P + ".hips");
            r.twoHand = Str(o["twoHand"], P + ".twoHand");
            if (o["feet"] != null)
            {
                var fa = o["feet"] as JArray ?? throw new RecipeError(P + ".feet", "뼈 이름 목록이어야 한다");
                r.feet = fa.Select((f, i) => Str(f, $"{P}.feet[{i}]") ?? throw new RecipeError($"{P}.feet[{i}]", "글자여야 한다")).ToList();
            }
            if (o["blades"] != null)
            {
                var ba = o["blades"] as JArray ?? throw new RecipeError(P + ".blades", "칼 목록이어야 한다");
                for (int i = 0; i < ba.Count; i++)
                {
                    string bp = $"{P}.blades[{i}]";
                    var bo = ba[i] as JObject ?? throw new RecipeError(bp, "객체여야 한다");
                    foreach (var prop in bo.Properties())
                        if (!BladeKeys.Contains(prop.Name)) throw new RecipeError($"{bp}.{prop.Name}", $"모르는 키다({string.Join(", ", BladeKeys)})");
                    var b = new BladeSpec
                    {
                        name = Str(bo["name"], bp + ".name") ?? (ba.Count == 1 ? "R" : "B" + i),
                        model = Str(bo["model"], bp + ".model"),
                        bone = Str(bo["bone"], bp + ".bone") ?? throw new RecipeError(bp + ".bone", "칼을 붙일 뼈가 필요하다"),
                        mat = Str(bo["mat"], bp + ".mat"),
                        scale = RecipeLoader.Num(bo["scale"], bp + ".scale", 1f),
                    };
                    if (bo["pos"] != null) b.pos = RecipeLoader.Vec(bo["pos"], bp + ".pos");
                    if (bo["rot"] != null) b.rot = Rot(bo["rot"], bp + ".rot");
                    if (bo["hilt"] != null) b.hilt = RecipeLoader.Vec(bo["hilt"], bp + ".hilt");
                    if (bo["tip"] != null) b.tip = RecipeLoader.Vec(bo["tip"], bp + ".tip");
                    if (b.hilt.HasValue != b.tip.HasValue) throw new RecipeError(bp + (b.hilt.HasValue ? ".tip" : ".hilt"), "hilt와 tip은 함께 준다");
                    if (b.model == null && !b.tip.HasValue) throw new RecipeError(bp + ".tip", "칼 모델이 없으면 hilt와 tip(뼈 로컬)이 필요하다");
                    r.blades.Add(b);
                }
            }
            if (o["detect"] != null)
            {
                var d = o["detect"] as JObject ?? throw new RecipeError(P + ".detect", "객체여야 한다");
                var fields = typeof(DetectSpec).GetFields(BindingFlags.Public | BindingFlags.Instance).ToDictionary(f => f.Name);
                foreach (var prop in d.Properties())
                {
                    if (!fields.TryGetValue(prop.Name, out var f)) throw new RecipeError($"{P}.detect.{prop.Name}", $"모르는 기준이다({string.Join(", ", fields.Keys)})");
                    f.SetValue(r.detect, RecipeLoader.Num(prop.Value, $"{P}.detect.{prop.Name}", 0f));
                }
            }
            return r;
        }

        /// [x,y,z,w] 쿼터니언 또는 [x,y,z] 오일러(도).
        static Quaternion Rot(JToken t, string path)
        {
            if (t is JArray a && a.Count == 4)
                return new Quaternion(RecipeLoader.Num(a[0], path, 0), RecipeLoader.Num(a[1], path, 0), RecipeLoader.Num(a[2], path, 0), RecipeLoader.Num(a[3], path, 1)).normalized;
            if (t is JArray e && e.Count == 3) return Quaternion.Euler(RecipeLoader.Vec(e, path));
            throw new RecipeError(path, "[x, y, z, w] 쿼터니언이나 [x, y, z] 오일러여야 한다");
        }

        static string Str(JToken t, string path)
        {
            if (t == null || t.Type == JTokenType.Null) return null;
            if (t.Type == JTokenType.String) return (string)t;
            throw new RecipeError(path, "글자여야 한다");
        }
    }
}
