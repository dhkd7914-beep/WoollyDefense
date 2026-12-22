using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// 잔상(분신): 배우 몸을 장면 시간 [from, to] 동안 every초마다 굳혀 빛나는 껍데기로 남기고 life초(벽시간)에 걸쳐 지운다.
    /// 대본 "ghost": [{actor, from, to, every?, life?, color?:[r,g,b], intensity?, rim?, core?}]
    public sealed class SeqGhosts : IDisposable
    {
        public class Spec
        {
            public string actor; public float from, to, every = 0.08f, life = 0.5f, rim = 2.5f, core = 0.25f;
            public Color color = new Color(0.85f, 0.92f, 1f) * 2.2f;
        }

        const string Baked = "__ghostBaked";
        class Ghost { public GameObject go; public Material mat; public float age, life; }
        class Run { public Spec spec; public float next; }

        readonly List<Run> runs;
        readonly List<Ghost> live = new List<Ghost>();
        readonly Scene scene;
        public int Spawned { get; private set; }
        public int Alive => live.Count;

        public SeqGhosts(IEnumerable<Spec> specs, Scene scene)
        {
            this.scene = scene;
            runs = specs.Select(s => new Run { spec = s, next = s.from }).ToList();
        }

        public static List<Spec> Parse(IEnumerable<JToken> arr, string path)
        {
            var list = new List<Spec>();
            int i = 0;
            foreach (var t in arr ?? Enumerable.Empty<JToken>())
            {
                string P = $"{path}[{i++}]";
                if (!(t is JObject o)) throw new RecipeError(P, "객체여야 한다");
                var s = new Spec
                {
                    actor = (string)o["actor"] ?? throw new RecipeError(P + ".actor", "배우 이름이 필요하다"),
                    from = RecipeLoader.Num(o["from"] ?? throw new RecipeError(P + ".from", "필요하다"), P + ".from", 0f),
                };
                s.to = o["to"] != null ? RecipeLoader.Num(o["to"], P + ".to", s.from) : s.from;
                if (s.to < s.from) throw new RecipeError(P + ".to", "from보다 앞설 수 없다");
                if (o["every"] != null) s.every = RecipeLoader.Num(o["every"], P + ".every", s.every);
                if (s.every <= 0f) throw new RecipeError(P + ".every", "0보다 커야 한다");
                if (o["life"] != null) s.life = RecipeLoader.Num(o["life"], P + ".life", s.life);
                if (s.life <= 0f) throw new RecipeError(P + ".life", "0보다 커야 한다");
                if (o["rim"] != null) s.rim = RecipeLoader.Num(o["rim"], P + ".rim", s.rim);
                if (o["core"] != null) s.core = Mathf.Clamp01(RecipeLoader.Num(o["core"], P + ".core", s.core));
                float k = o["intensity"] != null ? RecipeLoader.Num(o["intensity"], P + ".intensity", 1f) : 2.2f;
                if (o["color"] is JArray c && c.Count >= 3) s.color = new Color((float)c[0], (float)c[1], (float)c[2]) * k;
                else if (o["color"] != null) throw new RecipeError(P + ".color", "[r, g, b]여야 한다");
                else s.color = new Color(0.85f, 0.92f, 1f) * k;
                list.Add(s);
            }
            return list;
        }

        public IEnumerable<string> Actors => runs.Select(r => r.spec.actor).Distinct();

        /// 한 장(벽시간 wallDt): 장면 시각 st까지 차례가 된 잔상을 굳히고, 살아 있는 잔상을 늙혀 지운다.
        /// renderersOf가 null을 주면(숨은 배우) 그 차례는 건너뛴다.
        public void Tick(float st, float wallDt, Func<string, IEnumerable<Renderer>> renderersOf)
        {
            foreach (var r in runs)
                while (r.next <= st + 1e-4f && r.next <= r.spec.to + 1e-4f)
                {
                    var rs = renderersOf(r.spec.actor);
                    if (rs != null)
                    {
                        var mat = MakeMaterial(r.spec.color, r.spec.rim, r.spec.core);
                        live.Add(new Ghost { go = Snapshot(rs, mat, scene), mat = mat, life = r.spec.life });
                        Spawned++;
                    }
                    r.next += r.spec.every;
                }
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var g = live[i];
                g.age += wallDt;
                float u = Mathf.Clamp01(g.age / g.life);
                if (u >= 1f) { Kill(g); live.RemoveAt(i); continue; }
                g.mat.SetFloat("_Alpha", 1f - u * u);
            }
        }

        public static Material MakeMaterial(Color color, float rim, float core = 0.25f)
        {
            var shader = Shader.Find("VfxForge/Ghost") ?? throw new InvalidOperationException("VfxForge/Ghost 셰이더가 없다");
            var m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            m.SetColor("_Color", color); m.SetFloat("_Rim", rim); m.SetFloat("_Core", core); m.SetFloat("_Alpha", 1f);
            return m;
        }

        /// 보이는 몸 그릇(뼈 메시·보통 메시)을 지금 자세 그대로 굳혀 한 덩이로 남긴다.
        public static GameObject Snapshot(IEnumerable<Renderer> renderers, Material mat, Scene scene)
        {
            var root = new GameObject("ghost") { hideFlags = HideFlags.DontSave };
            SceneManager.MoveGameObjectToScene(root, scene);
            foreach (var r in renderers)
            {
                if (!r || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Mesh mesh; Vector3 scale;
                if (r is SkinnedMeshRenderer smr)
                {
                    if (!smr.sharedMesh) continue;
                    mesh = new Mesh { name = Baked, hideFlags = HideFlags.HideAndDontSave };
                    smr.BakeMesh(mesh, true);
                    scale = Vector3.one;
                }
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh)
                {
                    mesh = mf.sharedMesh; scale = r.transform.lossyScale;
                }
                else continue;
                var part = new GameObject(r.name) { hideFlags = HideFlags.DontSave };
                part.transform.SetParent(root.transform, false);
                part.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                part.transform.localScale = scale;
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = part.AddComponent<MeshRenderer>();
                mr.sharedMaterials = Enumerable.Repeat(mat, Mathf.Max(1, mesh.subMeshCount)).ToArray();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return root;
        }

        static void Kill(Ghost g)
        {
            if (g.go)
            {
                foreach (var mf in g.go.GetComponentsInChildren<MeshFilter>())
                    if (mf.sharedMesh && mf.sharedMesh.name == Baked) Object.DestroyImmediate(mf.sharedMesh);
                Object.DestroyImmediate(g.go);
            }
            if (g.mat) Object.DestroyImmediate(g.mat);
        }

        public void Dispose()
        {
            foreach (var g in live) Kill(g);
            live.Clear();
        }
    }
}
