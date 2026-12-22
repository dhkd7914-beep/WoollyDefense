using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VfxForge.Editor.Shot
{
    /// vfx approve: 사용자가 좋다고 한 판을 남긴다. <p.approvals>/<yyyyMMdd-HHmm>_<장면>/ 에
    /// scene.json(대본 사본), recipes/<이름>.json(extends를 푼 조립표), sets/·looks/(묶음·모습 원본, 대본·fx look 포함), metrics.json(가장 최근 판), approval.json.
    /// 가장 최근 판의 영수증(receipt.json)과 대본·조립표·모습 해시가 다르면 승인하지 않는다(다시 찍어 보인다).
    /// 찍은 판이 없거나, 영수증이 없거나, 틀림(findings의 error)이 남은 판도 승인하지 않는다(검토 12-12: 틀림 → 제안 → 승인 차단).
    /// 다음 작업에서 "사용자가 좋다고 한 값"을 읽는 곳이다(kb/approvals.md).
    public static class Approve
    {
        /// accept: 틀림이 남은 판을 일부러 승인하는 까닭(예: "필살기라 화면을 덮는 것이 의도"). 주면 남은 틀림과 함께 approval.json에 적고 승인한다.
        public static object Run(string file, string note, Profile p, string shotRoot = null, string accept = null)
        {
            if (string.IsNullOrWhiteSpace(note)) return new { error = "note: 사용자가 한 말을 그대로 적는다(무엇이 좋았는지)", path = "note" };
            if (string.IsNullOrEmpty(file)) return new { error = "file: 승인할 대본 경로가 필요하다", path = "file" };
            string abs = Abs(file);
            if (!File.Exists(abs)) return new { error = $"대본이 없다: {file}", path = "file" };
            string scene = Path.GetFileNameWithoutExtension(abs);
            JObject J;
            try { J = JObject.Parse(File.ReadAllText(abs)); }
            catch (JsonReaderException e) { return new { error = $"{scene}: {e.Message}", path = $"json(line {e.LineNumber})" }; }

            var warnings = new List<string>();
            var accepted = new List<string>();
            byte[] reference = null;
            string referenceName = null;
            var recipes = new Dictionary<string, JObject>();
            var sets = new Dictionary<string, string>();
            var setTexts = new Dictionary<string, string>();   // 파일 글 그대로: 찍은 판의 해시와 견준다
            var looks = new Dictionary<string, string>();
            void AddLook(string look)
            {
                if (string.IsNullOrEmpty(look) || looks.ContainsKey(look)) return;
                var lf = Path.Combine(Forge.ProjectRoot, p.looks, look + ".json");
                if (File.Exists(lf)) looks[look] = File.ReadAllText(lf);
                else warnings.Add($"모습 파일이 없어 빼고 남겼다: {p.looks}/{look}.json");
            }
            try
            {
                foreach (var name in Names(J["fx"], "recipe")) recipes[name] = RecipeFiles.Read(p, name, warnings);
                // 대본 맨 위 look과 fx[i].look: 조립표는 칸 이름(core, rim …)으로 색을 적으므로 모습이 있어야 색이 되살아난다
                AddLook((string)J["look"]);
                foreach (var fx in (J["fx"] as JArray ?? new JArray()).OfType<JObject>()) AddLook((string)fx["look"]);
                foreach (var a in (J["actors"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    var set = (string)a["set"];
                    if (string.IsNullOrEmpty(set)) continue;
                    var sf = Path.Combine(Forge.ProjectRoot, p.sets, set + ".json");
                    if (!File.Exists(sf)) { warnings.Add($"묶음 파일이 없어 빼고 남겼다: {p.sets}/{set}.json"); continue; }
                    setTexts[set] = File.ReadAllText(sf);
                    JObject sj;
                    try { sj = JObject.Parse(setTexts[set]); }
                    catch (JsonReaderException e) { return new { error = $"묶음 {set}: {e.Message}", path = $"{p.sets}/{set}.json(line {e.LineNumber})" }; }
                    sets[set] = sj.ToString(Formatting.Indented);
                    foreach (var name in Names(sj, "recipe")) if (!recipes.ContainsKey(name)) recipes[name] = RecipeFiles.Read(p, name, warnings);
                    AddLook((string)a["look"]); AddLook((string)sj["look"]);
                }
            }
            catch (RecipeError e) { return new { error = e.Message, path = e.Path }; }

            // 가장 최근 판이 지금 파일로 찍은 것인지 본다(찍은 뒤 고쳤으면 사용자가 본 것과 남길 것이 다르다)
            string shotDir = ShotStore.Latest(string.IsNullOrEmpty(shotRoot) ? Abs(ShotStore.DefaultRoot) : shotRoot, scene);
            if (shotDir == null)
                return new { error = $"'{scene}'을 찍은 판이 없다 → vfx shot으로 찍어 사용자에게 보인 뒤 승인한다", path = "file" };
            var receiptFile = Path.Combine(shotDir, "receipt.json");
            string measured = Path.Combine(shotDir, "metrics.json");
            JObject reviewedMetrics = null;
            if (!File.Exists(receiptFile))
                return new { error = $"가장 최근 판({Rel(shotDir)})에 receipt.json이 없어 지금 파일로 찍은 판인지 알 수 없다 → vfx shot으로 다시 찍은 뒤 승인한다", path = "file" };
            {
                JObject rc;
                try { rc = JObject.Parse(File.ReadAllText(receiptFile)); }
                catch (JsonReaderException e) { return new { error = $"영수증을 못 읽음({Rel(receiptFile)}): {e.Message} → vfx shot으로 다시 찍는다", path = "file" }; }
                var stale = new List<string>();
                if (((int?)rc["version"] ?? 0) >= 2)
                {
                    if ((int)rc["version"] != ShotDependencies.Version || !(rc["dependencies"] is JObject deps) || !(rc["products"] is JObject products))
                        return new { error = "촬영 기록의 의존성 정보나 버전을 확인할 수 없다", path = "receipt" };
                    if ((string)rc["inputHash"] != ShotDependencies.SceneHash(J)) stale.Add("대본");
                    stale.AddRange(ShotDependencies.Changed(deps.ToObject<Dictionary<string,string>>(), ShotDependencies.Capture(J,p)));
                    stale.AddRange(ShotDependencies.Changed(products.ToObject<Dictionary<string,string>>(), ShotDependencies.Outputs(shotDir)));
                }
                else
                {
                    if (rc["sceneHash"] == null)
                        return new { error = "촬영 기록에 대본 해시가 없어 지금 파일로 찍은 판인지 알 수 없다 → vfx shot으로 다시 찍은 뒤 승인한다", path = "receipt" };
                    if ((string)rc["sceneHash"] != ShotStore.Hash(File.ReadAllText(abs))) stale.Add("대본");
                    if (rc["sources"] is JObject legacy && legacy.Properties().Any(x=>x.Name.StartsWith("prefab:",StringComparison.Ordinal)))
                        stale.Add("직접 프리팹의 이전 촬영 기록에는 코드·재질 검증이 없다");
                }
                var src = rc["sources"] as JObject;
                if (J["review"] != null)
                {
                    if (!(rc["metrics"]?["review"]?["files"] is JObject proof) || !ReviewIntact(shotDir, proof))
                        return new { error = "가장 최근 판의 검수 자료가 없거나 달라졌다 → vfx shot으로 다시 찍는다", path = "review" };
                    try { if (File.Exists(measured)) reviewedMetrics = JObject.Parse(File.ReadAllText(measured)); }
                    catch (JsonException) { }
                    if (!JToken.DeepEquals(reviewedMetrics?["review"], rc["metrics"]["review"]) ||
                        !JToken.DeepEquals(reviewedMetrics?["findings"], rc["metrics"]["findings"]))
                        return new { error = "검수 기록과 metrics.json의 결과가 일치하지 않는다 → vfx shot으로 다시 찍는다", path = "review" };
                    try
                    {
                        referenceName = ReviewPlan.Parse(J).reference?.file;
                        if (referenceName != null)
                        {
                            reference = ReviewCapture.ReadImage(abs, referenceName);
                            if ((string)src?[ReviewCapture.RefKey] != ReviewCapture.Hash(reference)) stale.Add("검수 기준 그림");
                        }
                    }
                    catch (RecipeError e) { return new { error = e.Message, path = e.Path }; }
                }
                if (src != null)
                {
                    foreach (var kv in recipes) if (src["recipe:" + kv.Key] != null && (string)src["recipe:" + kv.Key] != ShotStore.SourceHash(kv.Value)) stale.Add(kv.Key);
                    foreach (var kv in looks) if (src["look:" + kv.Key] != null && (string)src["look:" + kv.Key] != ShotStore.Hash(kv.Value)) stale.Add("모습 " + kv.Key);
                    foreach (var kv in setTexts) if (src["set:" + kv.Key] != null && (string)src["set:" + kv.Key] != ShotStore.Hash(kv.Value)) stale.Add("묶음 " + kv.Key);
                }
                if (stale.Count > 0)
                    return new { error = $"가장 최근 판({Rel(shotDir)})을 찍은 뒤 바뀌었다: {string.Join(", ", stale)} → vfx shot으로 다시 찍어 사용자에게 보인 뒤 승인한다", path = "file" };
                accepted = ErrorChecks(shotDir, rc);
                // 틀림이 남았으면 알리고 고칠 길을 보여 준다. 의도한 것이면 --accept "<까닭>"으로 까닭과 함께 승인한다(사용자 기조 12-12: 막기보다 방향)
                if (accepted.Count > 0 && string.IsNullOrWhiteSpace(accept))
                    return new { error = $"가장 최근 판({Rel(shotDir)})에 틀림이 남았다: {string.Join(", ", accepted)} → shot 결과의 findings·patches로 고쳐 다시 찍거나, 의도한 것이면 --accept \"<까닭>\"으로 승인한다(까닭과 남은 틀림이 approval.json에 남는다)", path = "file", errors = accepted };
            }

            string root = Abs(p.approvals);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmm") + "_" + scene, dir = Path.Combine(root, stamp);
            for (int i = 2; Directory.Exists(dir); i++) dir = Path.Combine(root, $"{stamp}_{i}");
            Directory.CreateDirectory(dir);
            File.Copy(abs, Path.Combine(dir, "scene.json"));
            if (reference != null)
            {
                var path = Path.Combine(dir, referenceName.Replace('\\', '/'));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, reference);
            }
            Write(dir, "recipes", recipes.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(Formatting.Indented)));
            Write(dir, "sets", sets);
            Write(dir, "looks", looks);

            if (reviewedMetrics?["review"] is JObject info)
            {
                string relative = Path.GetRelativePath(dir, shotDir).Replace('\\', '/');
                info["viewer"] = relative + "/review/index.html";
                info["manifest"] = relative + "/review/review.json";
                info["shotDir"] = relative;
                File.WriteAllText(Path.Combine(dir, "metrics.json"), reviewedMetrics.ToString(Formatting.Indented));
            }
            else if (File.Exists(measured)) File.Copy(measured, Path.Combine(dir, "metrics.json"));
            else warnings.Add($"판({Rel(shotDir)})에 metrics.json이 없어 잰 값 없이 남겼다");

            var approval = new JObject
            {
                ["note"] = note, ["when"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["scene"] = Rel(abs),
                ["recipes"] = new JArray(recipes.Keys.OrderBy(k => k)), ["sets"] = new JArray(sets.Keys), ["looks"] = new JArray(looks.Keys),
                ["shotDir"] = Rel(shotDir),
            };
            if (accepted.Count > 0)
            {
                // 틀림을 알고 승인했다: 다음 작업이 이 값을 "좋다"로 읽을 때 무엇을 받아들였는지 같이 본다
                approval["acceptedErrors"] = new JArray(accepted);
                approval["acceptReason"] = accept.Trim();
                warnings.Add($"틀림 {string.Join(", ", accepted)}을(를) 까닭과 함께 승인했다: {accept.Trim()}");
            }
            File.WriteAllText(Path.Combine(dir, "approval.json"), approval.ToString(Formatting.Indented));
            return new { dir = Rel(dir), recipes = recipes.Keys.OrderBy(k => k).ToList(), sets = sets.Keys.ToList(), looks = looks.Keys.ToList(), shotDir = approval["shotDir"]?.ToString(), warnings };
        }

        static bool ReviewIntact(string dir, JObject proof)
        {
            if (proof["review/index.html"] == null || proof["review/review.json"] == null) return false;
            try
            {
                foreach (var pair in proof)
                {
                    string name = pair.Key;
                    if (name != "shot.mp4" && (!name.StartsWith("review/", StringComparison.Ordinal) ||
                        name != "review/" + Path.GetFileName(name) || name.Contains(":"))) return false;
                    string file = Path.Combine(dir, name);
                    if (!File.Exists(file) || ReviewCapture.FileHash(file) != (string)pair.Value) return false;
                }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// 판에 남은 틀림 이름들(metrics.json findings, 없으면 영수증 metrics.findings에서 error가 참인 것, 중복 없이).
        static List<string> ErrorChecks(string shotDir, JObject receipt)
        {
            JToken findings = null;
            var mf = Path.Combine(shotDir, "metrics.json");
            if (File.Exists(mf))
            {
                try { findings = JObject.Parse(File.ReadAllText(mf))["findings"]; }
                catch (JsonReaderException) { }
            }
            findings = findings ?? receipt?["metrics"]?["findings"];
            return (findings as JArray ?? new JArray()).OfType<JObject>()
                // 적힌 error 표시나 지금의 틀림 목록 둘 중 하나면 틀림(옛 판은 지금 틀림이 된 것을 error:false로 적었다)
                .Where(f => f["error"]?.Type == JTokenType.Boolean && (bool)f["error"] || ShotChecks.Errors.Contains((string)f["check"] ?? ""))
                .Select(f => (string)f["check"] ?? "?").Distinct().ToList();
        }

        /// JSON 안의 모든 "<key>": "<이름>" 값(중복 없이, 나온 순서).
        static IEnumerable<string> Names(JToken t, string key) =>
            !(t is JContainer c) ? Enumerable.Empty<string>()
            : c.Descendants().OfType<JProperty>()
                .Where(pr => pr.Name == key && pr.Value.Type == JTokenType.String).Select(pr => (string)pr.Value).Where(n => n.Length > 0).Distinct();

        static void Write(string dir, string sub, Dictionary<string, string> files)
        {
            if (files.Count == 0) return;
            Directory.CreateDirectory(Path.Combine(dir, sub));
            foreach (var kv in files) File.WriteAllText(Path.Combine(dir, sub, kv.Key + ".json"), kv.Value);
        }

        static string Abs(string path) => Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(Forge.ProjectRoot, path));
        static string Rel(string abs)
        {
            var full = Path.GetFullPath(abs); var root = Path.GetFullPath(Forge.ProjectRoot);
            return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length + 1).Replace('\\', '/') : full;
        }
    }
}
