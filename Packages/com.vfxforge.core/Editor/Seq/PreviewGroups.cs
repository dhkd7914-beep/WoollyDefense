using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// Filter the draw only. Players, triggers, signals, cues, child poses and random streams keep advancing.
    internal sealed class PreviewGroups
    {
        readonly string[] solo, hide;
        readonly Dictionary<VfxForgePlayer, JObject> owners = new Dictionary<VfxForgePlayer, JObject>();
        readonly List<Renderer> masked = new List<Renderer>();
        readonly List<(Light light, float intensity)> darkened = new List<(Light, float)>();
        readonly HashSet<string> unmatched;

        static string[] Patterns(string spec, string key)
        {
            if (string.IsNullOrEmpty(spec)) return Array.Empty<string>();
            var patterns = spec.Split(',').Select(s => s.Trim()).Distinct().ToArray();
            if (patterns.Any(s => s.Length == 0 || (s.Contains("*") && s.IndexOf('*') != s.Length - 1)))
                throw new RecipeError(key, "그룹 이름은 쉼표로 나누고 *은 끝에 한 번만 쓴다");
            return patterns;
        }

        public PreviewGroups(string show, string omit)
        {
            solo = Patterns(show, "solo");
            hide = Patterns(omit, "hide");
            unmatched = new HashSet<string>(solo.Concat(hide));
        }

        public void Bind(VfxForgePlayer player, JObject row) => owners[player] = row;
        public void Report(List<string> warnings)
        {
            if (unmatched.Count > 0)
                warnings.Add("입력 구간에서 이펙트 그룹을 찾지 못했다: " + string.Join(", ", unmatched.OrderBy(x => x)));
        }

        static bool Match(string value, string pattern)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return pattern.EndsWith("*", StringComparison.Ordinal)
                ? value.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.Ordinal)
                : value == pattern;
        }

        bool Matches(string[] filters, JObject row, Transform node, Transform root)
        {
            bool any = false;
            foreach (string pattern in filters)
            {
                bool hit = row != null && (Match((string)row["group"], pattern) || Match((string)row["id"], pattern)
                    || Match((string)row["cue"], pattern) || Match((string)row["recipe"], pattern)
                    || Match(Path.GetFileNameWithoutExtension((string)row["prefab"]), pattern));
                for (var t = node; !hit && t != null; t = t.parent)
                {
                    hit = Match(t.name, pattern);
                    if (t == root) break;
                }
                if (!hit) continue;
                unmatched.Remove(pattern);
                any = true;
            }
            return any;
        }

        public bool Visible(JObject row, Transform node = null, Transform root = null)
        {
            bool chosen = solo.Length == 0 || Matches(solo, row, node, root);
            return !Matches(hide, row, node, root) && chosen;
        }

        public Texture2D Render(PreviewStage stage, List<VfxForgePlayer> live)
        {
            try
            {
                foreach (var player in live)
                {
                    if (player == null || player.Done) continue;
                    owners.TryGetValue(player, out var e);
                    foreach (var r in player.GetComponentsInChildren<Renderer>())
                    {
                        if (r.forceRenderingOff || Visible(e, r.transform, player.transform)) continue;
                        masked.Add(r);
                        r.forceRenderingOff = true;
                    }
                    foreach (var light in player.GetComponentsInChildren<Light>())
                    {
                        if (Visible(e, light.transform, player.transform)) continue;
                        darkened.Add((light, light.intensity));
                        light.intensity = 0;
                    }
                }
                return stage.Render();
            }
            finally
            {
                foreach (var r in masked) if (r) r.forceRenderingOff = false;
                foreach (var item in darkened) if (item.light) item.light.intensity = item.intensity;
                masked.Clear();
                darkened.Clear();
            }
        }
    }
}
