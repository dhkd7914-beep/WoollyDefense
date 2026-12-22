using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor.Seq
{
    /// Seq 나눈 조각(12-12 검토 4단계, 동작은 그대로): 배우: 설정 읽기·만들기·지우기, 보이기, 덧칠 재질.
    public static partial class Seq
    {
        /// 배우의 몸과 칼: rig가 있으면 그 캐릭터 설정, 없으면 model·mat에 대본 blade(없으면 hero 설정의 칼).
        /// mat·bladeMat·swordScale·twoHand는 덮어쓴다. 칼 쥠·크기가 설정과 달라지면 sceneGeometry: 동작 기록을 이 칼로 새로 잰다
        /// (시험 04: twoHand로 칼을 돌렸는데 한손 쥠으로 구운 칼끝 길을 써서 베기 호가 칼에서 0.3 m 떨어졌다).
        static RigSpec ActorSpec(JObject ja, string path, JObject J, Profile p)
        {
            RigSpec spec;
            if (ja["rig"] != null) spec = RigLoader.Load((string)ja["rig"], p);
            else
            {
                if (ja["model"] == null) throw new RecipeError(path + ".model", "rig나 model이 필요하다");
                if (J["blade"] is JObject blade)
                    spec = RigLoader.Parse(new JObject { ["model"] = ja["model"], ["blades"] = new JArray(blade) }.ToString(), (string)ja["name"]);
                else
                {
                    // rig도 blade도 없는 배우는 기본 캐릭터 설정(Rigs/hero.json)의 칼 자리를 빌린다
                    try { spec = RigLoader.Load("hero", p); }
                    catch (RecipeError noHero) { throw new RecipeError(path + ".rig", $"rig가 없는 배우는 대본 blade나 기본 캐릭터 설정 {p.rigs}/hero.json이 있어야 한다 → actors[].rig를 적거나 대본에 blade를 준다({noHero.Message})"); }
                    spec.hips = null; spec.feet = null;
                }
            }
            if (ja["model"] != null) { spec.model = (string)ja["model"]; spec.modelObject = null; }
            if (ja["mat"] != null) spec.mat = (string)ja["mat"];
            if (ja["bladeMat"] != null) foreach (var b in spec.blades) b.mat = (string)ja["bladeMat"];
            if (ja["swordScale"] != null)
                foreach (var b in spec.blades)
                {
                    float sc = (float)ja["swordScale"];
                    if (Mathf.Abs(sc - b.scale) > 1e-4f) spec.sceneGeometry = true;
                    b.scale = sc;
                }
            if (ja["twoHand"] != null)
            {
                string alias = (string)ja["twoHand"];
                string cp = (string)J["clips"]?[alias] ?? throw new RecipeError(path + ".twoHand", $"'{alias}' 동작 별칭이 clips에 없다");
                ClipRef.Load(cp, path + ".twoHand");
                if (cp != spec.twoHand) { spec.twoHand = cp; spec.sceneGeometry = true; }
            }
            return spec;
        }

        static Actor MakeActor(JObject ja, string path, JObject J, PreviewStage stage, Profile p)
        {
            var A = new Actor { name = (string)ja["name"] ?? throw new RecipeError(path + ".name", "이름이 필요하다") };
            try { return BuildActor(A, ja, path, J, stage, p); }
            catch
            {
                // 중간에 멈추면 아직 actors에 없어 Render의 finally가 못 지운다: 여기서 치운다(검토 12-12 4단계)
                if (A.graph.IsValid()) A.graph.Destroy();
                A.body?.Dispose();
                A.heights.Dispose();
                FreeMade(A);
                throw;
            }
        }

        static Actor BuildActor(Actor A, JObject ja, string path, JObject J, PreviewStage stage, Profile p)
        {
            var spec = ActorSpec(ja, path, J, p);
            A.spec = spec; A.rigName = (string)ja["rig"]; A.target = (string)ja["target"]; A.size = (float?)ja["size"] ?? 1f;
            float actorScale = (float?)ja["scale"] ?? 1f;
            if (actorScale <= 0f) throw new RecipeError(path + ".scale", "0보다 큰 몸 배율이어야 한다");
            var rig = new GameObject("Rig_" + A.name); SceneManager.MoveGameObjectToScene(rig, stage.Scene);
            A.rig = rig.transform;
            var pos = ja["pos"]?.ToObject<float[]>() ?? new[] { 0f, 0f };
            A.planned = new Vector3(pos[0], 0, pos[1]);
            A.rig.SetPositionAndRotation(A.planned, Quaternion.Euler(0, (float?)ja["yaw"] ?? 0f, 0));
            A.rig.localScale = Vector3.one * actorScale;
            // twoHand(설정이나 대본): 몸을 세울 때 칼을 두 손 서 있는 자세에 맞춰 붙인다(RigInstance.Create)
            A.body = RigInstance.Create(spec, stage.Scene, A.rig);
            A.anim = A.body.Animator;
            A.hips = A.body.Hips;
            A.chest = A.body.IsHuman ? (A.anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? A.anim.GetBoneTransform(HumanBodyBones.Chest) ?? A.hips) : A.hips;
            A.renderers.AddRange(A.body.Renderers);
            if (A.body.Blades.Length > 0) (A.blade, A.hilt, A.tip) = A.body.Blades[0];
            if (ja["bladePlant"] != null)
                A.bladePlant = new BladePlant(ja["bladePlant"],path+".bladePlant",A.anim,A.blade,A.hilt,A.tip);
            if (ja["bladeRest"] != null)
            {
                if (A.bladePlant!=null) throw new RecipeError(path+".bladeRest","검을 꽂는 배우는 bladePlant.rest에 지정한다");
                A.bladePlant = new BladePlant(ja["bladeRest"],path+".bladeRest",A.anim,A.blade,A.tip);
            }
            for (int bi = 1; bi < A.body.Blades.Length; bi++) { A.moreSamples.Add(new List<(float, Vector3, Vector3)>()); A.morePrev.Add(null); }
            A.graph = PlayableGraph.Create("Seq_" + A.name);
            A.graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            A.mixer = AnimationMixerPlayable.Create(A.graph, 2);
            AnimationPlayableOutput.Create(A.graph, "out", A.anim).SetSourcePlayable(A.mixer);
            var tc = ja["trail"]?.ToObject<float[]>() ?? new[] { 0.85f, 0.92f, 1f, 3.2f };
            A.trailMin = (float?)ja["trailMin"] ?? 9f;
            A.trailLife = (float?)ja["trailLife"] ?? 0.11f;
            var tg = new GameObject("Trail_" + A.name); SceneManager.MoveGameObjectToScene(tg, stage.Scene);
            A.trail = new Mesh(); A.trail.MarkDynamic();
            tg.AddComponent<MeshFilter>().sharedMesh = A.trail;
            var tr = tg.AddComponent<MeshRenderer>();
            Color ink = new Color(tc[0], tc[1], tc[2]) * tc[3];
            if (ja["bladeLight"] != null)
            {
                if (!A.blade || !(A.trailLife>0)) throw new RecipeError(path+".bladeLight","칼이 있는 배우와 양수 trailLife가 필요하다");
                if (ja["bladeLight"] is JArray strokes)
                {
                    A.strokes = strokes.Select((v,i) => new BladeLight(v,$"{path}.bladeLight[{i}]")).ToArray();
                    if (A.strokes.Length == 0 || A.strokes.Skip(1).Where((v,i) => v.Start < A.strokes[i].End).Any())
                        throw new RecipeError(path+".bladeLight","하나 이상, 겹치지 않게 시간순으로 둔다");
                    A.bladeLight = A.strokes[0];
                }
                else A.bladeLight = new BladeLight(ja["bladeLight"],path+".bladeLight");
                A.trailMat = A.bladeLight.MaterialFor(ink,path+".bladeLight");
            }
            else A.trailMat = TrailMaterial(ink, Tex((string)ja["trailTex"], path + ".trailTex"), Tex((string)ja["trailErode"], path + ".trailErode"));
            tr.sharedMaterial = A.trailMat;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return A;
        }

        /// 배우마다 이 판에서 만든 메시·재질·텍스처를 지운다(HideAndDontSave라 장면을 닫아도 남는다. 검토 12-12 4단계).
        static void FreeMade(Actor A)
        {
            if (A.trail != null) Object.DestroyImmediate(A.trail);
            if (A.trailMat != null)
            {
                var t = A.trailMat.GetTexture("_BaseMap");
                if (t != null && !AssetDatabase.Contains(t)) Object.DestroyImmediate(t); // 만든 단색 꼬리 결(에셋 텍스처는 두고)
                Object.DestroyImmediate(A.trailMat);
            }
            if (A.dissolveMats != null) foreach (var m in A.dissolveMats) if (m != null) Object.DestroyImmediate(m);
            A.trail = null; A.trailMat = null; A.dissolveMats = null;
        }

        static Texture2D Tex(string assetPath, string path)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath) ?? throw new RecipeError(path, $"'{assetPath}' 텍스처가 없다");
        }

        static void SetVisible(Actor A, bool v)
        {
            A.visible = v;
            foreach (var r in A.renderers) if (r) r.enabled = v;
            if (!v) A.pts.Clear();
        }

        /// 덧칠 재질(VfxForge/Dissolve 사본)을 끼운다. 처음 한 번 만들고(원래 색·텍스처를 옮겨) 그 뒤엔 바꿔 끼우기만. 셰이더가 없으면 false.
        static bool Overlay(Actor A, List<string> warnings)
        {
            if (A.overlayOn) return true;
            if (A.dissolveMats == null)
            {
                A.dissolveMats = new List<Material>();
                var shader = Shader.Find("VfxForge/Dissolve");
                if (shader == null) { warnings.Add("VfxForge/Dissolve 셰이더가 없어 녹기·맞는 몸 덧칠을 못 한다"); return false; }
                var noise = string.IsNullOrEmpty(A.dissolveNoise) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(A.dissolveNoise);
                if (!string.IsNullOrEmpty(A.dissolveNoise) && noise == null) warnings.Add($"녹기 잡음 텍스처가 없다: {A.dissolveNoise}");
                var made = new Dictionary<Material, Material>();
                var root = new Vector3(A.hips.position.x, 0f, A.hips.position.z);
                A.origMats = new List<Material[]>(); A.overlayMats = new List<Material[]>();
                foreach (var r in A.renderers)
                {
                    var orig = r ? r.sharedMaterials : new Material[0];
                    A.origMats.Add(orig);
                    A.overlayMats.Add(orig.Select(src =>
                    {
                        if (src == null) return null;
                        if (made.TryGetValue(src, out var m)) return m;
                        m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                        if (src.HasProperty("_BaseColor")) m.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                        if (src.HasProperty("_BaseMap") && src.GetTexture("_BaseMap")) m.SetTexture("_BaseMap", src.GetTexture("_BaseMap"));
                        if (src.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", src.GetFloat("_Smoothness"));
                        if (noise != null) m.SetTexture("_ErodeMap", noise);
                        m.SetColor("_EdgeColor", A.dissolveEdge);
                        m.SetVector("_Origin", root);
                        made[src] = m; A.dissolveMats.Add(m);
                        return m;
                    }).ToArray());
                }
            }
            if (A.overlayMats == null) return false;
            for (int i = 0; i < A.renderers.Count; i++) if (A.renderers[i]) A.renderers[i].sharedMaterials = A.overlayMats[i];
            A.overlayOn = true;
            return true;
        }

        /// 원래 재질로 돌린다.
        static void Unoverlay(Actor A)
        {
            if (!A.overlayOn) return;
            for (int i = 0; i < A.renderers.Count; i++) if (A.renderers[i]) A.renderers[i].sharedMaterials = A.origMats[i];
            A.overlayOn = false;
        }
    }
}
