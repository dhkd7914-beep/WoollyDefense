using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    public class BakeResult
    {
        public string prefabPath, partsPath, hash;
        public bool skipped;
        public double ms;
    }

    /// 조립표(안 하나) → 프리팹 + 부품 그릇. 같은 해시면 건너뛴다.
    public static class Baker
    {
        /// 굽는 규칙이 바뀌면 올린다(해시에 들어가 다시 굽게 한다).
        public const string Version = "9"; // 9: crystal 겹·신호(on/until)·ice 재질. 2: 칼 궤적 띠 겹에 기본 lift를 넣지 않음. 3: 메시 파편 부딪힘 반지름을 메시 치수로. 4: 돌 여러 개 든 메시를 낱개로. 5: 메시 파편 인스턴싱 끔. 6: 멎은 메시 파편은 안 돎. 7: 멎음 문턱을 중력에 맞춤. 8: shape 겹

        public static BakeResult Bake(RecipeDoc doc, VariantDoc v, Profile p, string folder, bool force)
        {
            var sw = Stopwatch.StartNew();
            var vdoc = RecipeLoader.FromJObject(v.doc);
            var reg = KindRegistry.Load();
            var kinds = new IVfxLayerKind[vdoc.layers.Count];
            for (int i = 0; i < vdoc.layers.Count; i++)
                if (!reg.TryGet(vdoc.layers[i].kind, out kinds[i]))
                    throw new RecipeError($"layers[{i}].kind", $"'{vdoc.layers[i].kind}'은 모르는 종류({string.Join(", ", reg.Ids)})");
            string name = !string.IsNullOrEmpty(vdoc.name) ? vdoc.name : doc.name;
            if (string.IsNullOrEmpty(name)) throw new RecipeError("name", "이름이 없다");
            folder = folder.TrimEnd('/');
            string suffix = v.id == "base" ? "" : "__" + v.id;
            var res = new BakeResult
            {
                prefabPath = $"{folder}/{p.outputPrefix}{name}{suffix}.prefab",
                partsPath = $"{folder}/{name}{suffix}_parts.asset",
                hash = Hash(v.doc, p),
            };
            if (!force)
            {
                var old = AssetDatabase.LoadAssetAtPath<GameObject>(res.prefabPath);
                var oi = old != null ? old.GetComponent<VfxForgeInfo>() : null;
                if (oi != null && oi.hash == res.hash) { res.skipped = true; res.ms = sw.Elapsed.TotalMilliseconds; return res; }
            }

            TextureCache.EnsureFolder(folder);
            var parts = new List<Object>();
            var root = new GameObject(Path.GetFileNameWithoutExtension(res.prefabPath));
            try
            {
                var info = root.AddComponent<VfxForgeInfo>();
                root.AddComponent<VfxForgePlayer>();
                info.recipe = name;
                info.variant = v.id;
                info.hash = res.hash;
                info.vanishTolerance = p.vanishTolerance;
                info.judge = new JudgeInfo
                {
                    shape = vdoc.judge.shape, start = vdoc.judge.start, end = vdoc.judge.end,
                    angle = vdoc.judge.angle, length = vdoc.judge.length, flies = vdoc.judge.flies,
                };
                var groups = new Dictionary<Anchor, Transform>();
                foreach (Anchor a in new[] { Anchor.Origin, Anchor.Projectile, Anchor.Landing })
                {
                    var g = new GameObject(a.ToString()).transform;
                    g.SetParent(root.transform, false);
                    groups[a] = g;
                }
                var infos = new LayerInfo[vdoc.layers.Count];
                for (int i = 0; i < vdoc.layers.Count; i++)
                {
                    var l = vdoc.layers[i];
                    var timing = Timing(l.time);
                    var alpha = ColorResolver.AlphaKeys(ColorResolver.Resolve(l.color, p, $"layers[{i}].color"));
                    var ctx = new BuildContext
                    {
                        profile = p, seed = vdoc.seed, index = i, timing = timing, alpha = alpha,
                        texture = spec => TextureCache.Get(spec, p),
                        addPart = parts.Add,
                    };
                    var go = new GameObject(l.name);
                    go.transform.SetParent(groups[l.anchor], false);
                    go.transform.localPosition = l.pos;
                    go.transform.localEulerAngles = l.rot;
                    var ps = go.AddComponent<ParticleSystem>();
                    Common(ps, l, i, vdoc.seed, timing, alpha, p, kinds[i]);
                    kinds[i].Build(l, ctx, ps);
                    if (!string.IsNullOrEmpty(l.on) || !string.IsNullOrEmpty(l.until))
                    {
                        var sig = go.GetComponent<VfxForgeSignal>() ?? go.AddComponent<VfxForgeSignal>();
                        if (!string.IsNullOrEmpty(l.on)) sig.on = l.on;
                        if (!string.IsNullOrEmpty(l.until)) sig.until = l.until;
                    }
                    KindKit.Flipbook(ps, l.@params, $"layers[{i}].params.flipbook");
                    if (KindKit.IsFlatBillboard(ps.GetComponent<ParticleSystemRenderer>()))
                    {
                        var mm = ps.main;
                        mm.startSizeXMultiplier *= KindKit.FlatBillboardFix;
                        if (mm.startSize3D) { mm.startSizeYMultiplier *= KindKit.FlatBillboardFix; mm.startSizeZMultiplier *= KindKit.FlatBillboardFix; }
                    }
                    infos[i] = new LayerInfo { name = l.name, kind = l.kind, anchor = l.anchor, timing = timing, alpha = alpha, trailSeconds = ctx.trailSeconds };
                    if (ctx.shedBand.HasValue)
                    {
                        infos[i].swingShape = true;
                        infos[i].band = ctx.shedBand.Value;
                    }
                    if (ctx.swing != null)
                    {
                        infos[i].arc = true;
                        infos[i].swingMesh = ctx.swing.swingMesh;
                        infos[i].sweepOn = ctx.swing.sweepOn;
                        infos[i].band = ctx.swing.band;
                        infos[i].taper = ctx.swing.taper;
                        infos[i].cup = ctx.swing.cup;
                    }
                }
                info.layers = infos;

                if (AssetDatabase.LoadMainAssetAtPath(res.partsPath) != null) AssetDatabase.DeleteAsset(res.partsPath);
                var box = ScriptableObject.CreateInstance<VfxForgeParts>();
                box.recipe = name; box.variant = v.id;
                AssetDatabase.CreateAsset(box, res.partsPath);
                foreach (var part in parts) AssetDatabase.AddObjectToAsset(part, box);
                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(root, res.prefabPath, out bool ok);
                if (!ok) throw new RecipeError("bake", $"프리팹 저장 실패: {res.prefabPath}");
            }
            finally
            {
                Object.DestroyImmediate(root);
                foreach (var part in parts) if (part != null && !AssetDatabase.Contains(part)) Object.DestroyImmediate(part);
            }
            res.ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        public static LayerTiming Timing(TimingSpec t) => new LayerTiming
        {
            start = t.start, appear = t.appear, peak = t.peak, sustain = t.sustain, fade = t.fade,
            sustainLevel = t.sustainLevel, sustainFlight = t.sustainFlight, sweep = t.sweep,
        };

        public static string Hash(JObject variantDoc, Profile p)
        {
            string pkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Baker).Assembly)?.version ?? "0";
            string s = TextureCache.Normalize(variantDoc).ToString(Formatting.None) + "\n" + p.json + "\n" + pkg + "\n" + Version + "\n" + CodeHash(variantDoc);
            foreach (var layer in (variantDoc["layers"] as JArray ?? new JArray()).OfType<JObject>())
                if ((string)layer["kind"] == "mesh-fx")
                    s += "\n" + MeshFxKind.DependencyHash(layer["params"] as JObject ?? new JObject());
            return Sha1(s);
        }

        static string Sha1(string s)
        {
            using (var sha = SHA1.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(b => b.ToString("x2")));
        }

        /// 굽는 코드의 해시: 이 꾸러미의 Editor/Kinds·Editor/Bake 소스와, 조립표가 쓰는 바깥 종류의 스크립트.
        /// 종류 코드를 고치고 Version을 깜빡해도 옛 프리팹을 건너뛰지 않는다(검토 12-12 4단계). 코드가 바뀌면 다시 컴파일되어 캐시도 비워진다.
        public static string CodeHash(JObject variantDoc)
        {
            var parts = new List<string> { OwnCodeHash() };
            var ids = (variantDoc?["layers"] as JArray ?? new JArray()).Select(l => (l as JObject)?["kind"]?.Type == JTokenType.String ? (string)l["kind"] : null)
                .Where(x => x != null).Distinct().OrderBy(x => x, System.StringComparer.Ordinal).ToList();
            if (ids.Count > 0)
            {
                var reg = KindRegistry.Load();
                foreach (var id in ids)
                    if (reg.TryGet(id, out var k) && k.GetType().Assembly != typeof(Baker).Assembly) parts.Add(id + ":" + ForeignHash(k.GetType()));
            }
            return string.Join(",", parts);
        }

        static string ownHash;
        static string OwnCodeHash()
        {
            if (ownHash != null) return ownHash;
            var root = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Baker).Assembly)?.resolvedPath;
            // 굽기에 닿는 코드: 종류·굽기, 조립표 읽기·색(Model), 프리팹에 굽히는 시간 곡선(Runtime/Envelope.cs)
            ownHash = root == null ? "-" : SourceHash(new[] { Path.Combine(root, "Editor", "Kinds"), Path.Combine(root, "Editor", "Bake"), Path.Combine(root, "Editor", "Model"), Path.Combine(root, "Runtime", "Envelope.cs") });
            return ownHash;
        }

        static readonly Dictionary<System.Type, string> foreignHashes = new Dictionary<System.Type, string>();
        static string ForeignHash(System.Type t)
        {
            if (foreignHashes.TryGetValue(t, out var h)) return h;
            var ms = AssetDatabase.FindAssets($"{t.Name} t:MonoScript").Select(g => AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(g)))
                .FirstOrDefault(m => m != null && m.GetClass() == t);
            // 스크립트를 못 찾으면(파일 이름이 클래스와 다름 등) 어셈블리 빌드 id: 그 어셈블리를 다시 컴파일하면 다시 굽는다
            h = ms != null ? Sha1(ms.text.Replace("\r\n", "\n")) : t.Assembly.ManifestModule.ModuleVersionId.ToString();
            foreignHashes[t] = h;
            return h;
        }

        /// 폴더들의 *.cs(파일을 주면 그 파일)를 이름 순으로 이어 해시한다(줄 끝 차이는 무시).
        public static string SourceHash(IEnumerable<string> dirs)
        {
            var sb = new StringBuilder();
            foreach (var d in dirs)
            {
                var files = File.Exists(d) ? new[] { d } : Directory.Exists(d) ? Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories) : new string[0];
                foreach (var f in files.OrderBy(x => x.Replace('\\', '/'), System.StringComparer.Ordinal))
                    sb.Append(Path.GetFileName(f)).Append('\n').Append(File.ReadAllText(f).Replace("\r\n", "\n")).Append('\n');
            }
            return Sha1(sb.ToString());
        }

        /// 모든 종류에 같은 설정: 때·색·씨앗·좌표계·한 번 방출·그리기 순서.
        static void Common(ParticleSystem ps, LayerSpec l, int index, int seed, LayerTiming timing, Vector2[] alpha, Profile p, IVfxLayerKind kind)
        {
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var pr = ParamDoc.Effective(kind.Params, l.@params);
            string space = ParamDoc.S(pr, "space", "local");
            if (space != "local" && space != "world") throw new RecipeError($"layers[{index}].params.space", "local이나 world여야 한다");

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.prewarm = false;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = space == "world" ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
            main.startSpeed = 0f;
            main.startSize = l.size;
            main.startRotation = 0f;
            main.gravityModifier = 0f;
            main.maxParticles = 1000;
            ps.useAutoRandomSeed = false;
            ps.randomSeed = (uint)(seed + index);

            var em = ps.emission;
            em.enabled = true;
            em.rateOverTime = 0f;
            em.rateOverDistance = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            var sh = ps.shape;
            sh.enabled = false;

            var g = ColorResolver.Resolve(l.color, p, $"layers[{index}].color");
            // 알파가 수명 동안 바뀌면 시간 모양에 곱하고, 한 값이면 시작 색에 둔다
            main.startColor = new Color(1f, 1f, 1f, alpha.Length > 0 ? 1f : g.Evaluate(0f).a);
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(g);
            Envelope.Apply(ps, timing, 0f, alpha);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sortingOrder = l.order;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.minParticleSize = 0f;
            r.maxParticleSize = 10f;
        }
    }
}
