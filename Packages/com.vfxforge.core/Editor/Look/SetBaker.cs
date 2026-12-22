using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 묶음을 모습 하나로 굽는다: 쓰는 레시피마다 모습을 입혀 &lt;output&gt;/Looks/&lt;look&gt;/Recipe_&lt;이름&gt;@&lt;look&gt;.prefab,
    /// 규칙은 &lt;output&gt;/Sets/&lt;set&gt;@&lt;look&gt;.asset(VfxMotionSet).
    public static class SetBaker
    {
        public static (VfxMotionSet set, List<string> baked) Bake(string set, string look, Profile p, List<string> warnings = null)
        {
            var s = SetLoader.Load(set, p);
            var problems = SetLoader.Check(s, p);
            if (problems.Count > 0) throw new RecipeError(problems[0].Split(':')[0], problems[0].Substring(problems[0].IndexOf(':') + 1).Trim() + (problems.Count > 1 ? $" (그 밖 {problems.Count - 1}개)" : ""));
            look = string.IsNullOrEmpty(look) ? s.look : look;
            if (string.IsNullOrEmpty(look)) throw new RecipeError(s.Prefix + ".look", "모습이 없다. 묶음에 look을 적거나 --look을 준다");
            var L = LookLoader.Load(look, p);

            var rules = Rules(s);
            string folder = $"{p.output.TrimEnd('/')}/Looks/{look}";
            var prefabs = new Dictionary<string, GameObject>();
            var baked = new List<string>();
            foreach (var name in rules.Select(r => r.recipe).Distinct())
            {
                var raw = RecipeFiles.Read(p, name);
                var applied = LookApply.Apply(raw, L);
                var vars = Variants.Expand(applied, Forge.VariantCap, out _);
                if (vars.Count > 1) warnings?.Add($"{name}: 안이 {vars.Count}개라 첫 안({vars[0].id})만 묶음에 굽는다");
                var doc = RecipeLoader.FromJObject(applied);
                var res = Baker.Bake(doc, vars[0], p, folder, false);
                if (!res.skipped) baked.Add(res.prefabPath);
                prefabs[name] = AssetDatabase.LoadAssetAtPath<GameObject>(res.prefabPath);
            }
            foreach (var r in rules) r.prefab = prefabs[r.recipe];

            var asset = ScriptableObject.CreateInstance<VfxMotionSet>();
            asset.set = set; asset.look = look; asset.style = L.style; asset.rules = rules.ToArray();
            string sets = $"{p.output.TrimEnd('/')}/Sets";
            TextureCache.EnsureFolder(sets);
            string path = $"{sets}/{set}@{look}.asset";
            var old = AssetDatabase.LoadAssetAtPath<VfxMotionSet>(path);
            if (old != null)
            {
                EditorUtility.CopySerialized(asset, old);
                EditorUtility.SetDirty(old);
                Object.DestroyImmediate(asset);
                asset = old;
            }
            else AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            return (asset, baked);
        }

        /// 묶음 → 런타임 규칙(프리팹 없이). 동작 덮어쓰기 규칙이 앞.
        public static List<VfxMotionRule> Rules(SetSpec s)
        {
            var list = new List<VfxMotionRule>();
            foreach (var clip in s.clips)
                foreach (var kv in clip.Value)
                {
                    SetLoader.TryKey(kv.Key, out var kind, out var index);
                    for (int i = 0; i < kv.Value.Count; i++)
                        list.Add(Rule(kv.Value[i], kind, clip.Key, index, $"{s.Prefix}.clips.{clip.Key}.{kv.Key}[{i}]"));
                }
            foreach (var kv in s.on)
                for (int i = 0; i < kv.Value.Count; i++)
                    list.Add(Rule(kv.Value[i], kv.Key, null, -1, $"{s.Prefix}.on.{kv.Key}[{i}]"));
            return list;
        }

        static VfxMotionRule Rule(JObject o, string kind, string clip, int index, string path) => new VfxMotionRule
        {
            kind = kind, clip = clip, index = index,
            recipe = (string)o["recipe"],
            when = o["when"] != null ? SetLoader.ParseWhen((string)o["when"], path + ".when") : new VfxCond[0],
            size = RecipeLoader.Num(o["size"], path + ".size", 1f),
            stop = RecipeLoader.Num(o["stop"], path + ".stop", 0f),
            shake = SetLoader.Shake(o["shake"], path + ".shake"),
            sound = (string)o["sound"],
            role = Role(o["role"], path + ".role"),
        };

        static readonly string[] Roles = { "light", "heavy", "finisher" };
        static string Role(Newtonsoft.Json.Linq.JToken t, string path)
        {
            if (t == null || t.Type == Newtonsoft.Json.Linq.JTokenType.Null) return null;
            var r = (string)t;
            if (System.Array.IndexOf(Roles, r) < 0) throw new RecipeError(path, $"'{r}' — light | heavy | finisher");
            return r;
        }
    }
}
