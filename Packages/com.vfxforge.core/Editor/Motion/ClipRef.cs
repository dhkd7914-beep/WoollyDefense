using System.Linq;
using UnityEditor;
using UnityEngine;

namespace VfxForge.Editor
{
    /// 동작 경로 풀기. `경로`면 첫 동작, `경로#이름`이면 그 이름의 동작(한 FBX에 여럿 든 꾸러미용). 미리보기 동작(__preview)은 뺀다.
    public static class ClipRef
    {
        public static AnimationClip Load(string spec, string errPath)
        {
            if (string.IsNullOrEmpty(spec)) throw new RecipeError(errPath, "동작 경로가 비었다");
            // 경로 전체가 에셋이면 그대로(폴더 이름에 #이 든 경로). 아니면 앞에서부터 #으로 나눠 앞쪽이 에셋인 첫 자리(동작 이름에 #이 들어도 된다).
            string path = spec, name = null;
            var all = Clips(spec);
            for (int h = spec.IndexOf('#'); all.Count == 0 && h >= 0; h = spec.IndexOf('#', h + 1))
            {
                all = Clips(spec.Substring(0, h));
                if (all.Count > 0) { path = spec.Substring(0, h); name = spec.Substring(h + 1); }
            }
            if (all.Count == 0)
            {
                int h = spec.IndexOf('#');
                throw new RecipeError(errPath, $"동작이 없다: {(h >= 0 ? spec.Substring(0, h) : spec)}");
            }
            // 이름이 없으면 주 에셋이 동작일 때 그것(.anim·동작 묶음 에셋), 아니면 첫 동작(FBX — 전과 같음)
            if (name == null) return AssetDatabase.LoadMainAssetAtPath(path) is AnimationClip m && all.Contains(m) ? m : all[0];
            // 정확히 같은 이름 먼저, 없으면 앞뒤 공백을 무시하고(꾸러미 클립 이름 끝에 공백이 붙은 것이 있다)
            return all.FirstOrDefault(x => x.name == name) ?? all.FirstOrDefault(x => x.name.Trim() == name.Trim())
                   ?? throw new RecipeError(errPath, $"'{name}' 동작이 없다({path}). 있는 것: {string.Join(", ", all.Take(12).Select(x => x.name))}{(all.Count > 12 ? " …" : "")}");
        }

        static System.Collections.Generic.List<AnimationClip> Clips(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(x => !x.name.StartsWith("__preview")).ToList();
    }
}
