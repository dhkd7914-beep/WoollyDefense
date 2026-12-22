using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor
{
    /// 조립표 검사. 문제마다 "<경로>: <설명>" 한 줄.
    public static class RecipeCheck
    {
        /// 종류 목록과 재질 프리셋, 종류별 params 이름까지 본다.
        public static List<string> Run(RecipeDoc doc, Profile p, KindRegistry reg)
        {
            var problems = Run(doc, p, reg.Ids.ToList(), m => MaterialFactory.Has(m, p));
            for (int i = 0; i < doc.layers.Count; i++)
            {
                var l = doc.layers[i];
                if (!reg.TryGet(l.kind, out var k)) continue;
                if (k is MeshFxKind)
                    try { MeshFxKind.Validate(l); }
                    catch (RecipeError e) { problems.Add($"layers[{i}].{e.Message}"); }
                var known = new HashSet<string>(k.Params.Select(x => x.name));
                foreach (var prop in l.@params.Properties())
                    if (!known.Contains(prop.Name))
                        problems.Add($"layers[{i}].params.{prop.Name}: '{l.kind}'에 없는 값({string.Join(", ", known)})");
            }
            return problems;
        }

        public static List<string> Run(RecipeDoc doc, Profile p, ICollection<string> kindIds, Func<string, bool> materialKnown = null)
        {
            var problems = new List<string>();
            var raw = doc.raw;
            foreach (var prop in raw.Properties())
                if (Array.IndexOf(RecipeLoader.TopKeys, prop.Name) < 0) problems.Add($"{prop.Name}: 모르는 키");

            var names = new HashSet<string>();
            for (int i = 0; i < doc.layers.Count; i++)
            {
                var l = doc.layers[i];
                string lp = $"layers[{i}]";
                if (raw["layers"][i] is JObject lo)
                    foreach (var prop in lo.Properties())
                        if (Array.IndexOf(RecipeLoader.LayerKeys, prop.Name) < 0) problems.Add($"{lp}.{prop.Name}: 모르는 키");
                if (!names.Add(l.name)) problems.Add($"{lp}.name: '{l.name}' 이름이 겹친다");
                if (!kindIds.Contains(l.kind)) problems.Add($"{lp}.kind: '{l.kind}'은 모르는 종류({string.Join(", ", kindIds)})");
                if (l.role != null && Array.IndexOf(RecipeLoader.Roles, l.role) < 0) problems.Add($"{lp}.role: '{l.role}'은 모르는 역할({string.Join(", ", RecipeLoader.Roles)})");
                try { ColorResolver.Resolve(l.color, p, lp + ".color"); }
                catch (RecipeError e) { problems.Add(e.Message); }
                if (l.anchor != Anchor.Origin && !doc.judge.flies)
                    problems.Add($"{lp}.anchor: 날지 않는 조립표(judge.flies=false)에는 origin만 쓴다");
                if (l.time.sustainFlight && l.anchor != Anchor.Projectile)
                    problems.Add($"{lp}.time.sustain: \"flight\"는 anchor가 projectile인 겹만 쓴다");
                if (materialKnown != null && l.material != null && !materialKnown(l.material))
                    problems.Add($"{lp}.material: '{l.material}' 재질 프리셋이 없다");
            }

            for (int i = 0; i < doc.refs.Count; i++)
            {
                var r = doc.refs[i];
                if (r.layers.Count == 0) problems.Add($"refs[{i}]: '{r.element}'을 맡은 겹 없음");
                foreach (var n in r.layers)
                    if (!names.Contains(n)) problems.Add($"refs[{i}].layers: '{n}' 겹이 없다");
            }

            try { Variants.Expand(raw, 12, out _); }
            catch (RecipeError e) { problems.Add(e.Message); }
            return problems;
        }
    }
}
