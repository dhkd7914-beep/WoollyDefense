using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// 장면에 세운 캐릭터 몸과 칼. 몸 뿌리는 Animator가 붙은 Transform.
    public sealed class RigInstance : IDisposable
    {
        public GameObject Body;
        public Transform Root;
        public Animator Animator;
        public Transform Hips;
        public Transform[] Feet;
        public List<Renderer> Renderers = new List<Renderer>();
        /// 칼날 선(t 로컬 좌표).
        public (Transform t, Vector3 hilt, Vector3 tip)[] Blades;
        public bool IsHuman;
        /// 칼 모델을 따로 붙인 칼(돌려 다시 붙일 수 있다). 몸 뼈 자체가 칼이면 없다.
        readonly HashSet<Transform> swords = new HashSet<Transform>();

        public static RigInstance Create(RigSpec r, Scene scene, Transform parent)
        {
            string P = r.Prefix;
            var template = r.modelObject;
            if (template == null)
            {
                if (string.IsNullOrEmpty(r.model)) throw new RecipeError(P + ".model", "몸 모델 경로가 필요하다");
                template = AssetDatabase.LoadAssetAtPath<GameObject>(r.model) ?? throw new RecipeError(P + ".model", $"'{r.model}' 모델이 없다");
            }
            var inst = new RigInstance { Body = Object.Instantiate(template) };
            try
            {
                inst.Body.name = template.name;
                if (scene.IsValid()) SceneManager.MoveGameObjectToScene(inst.Body, scene);
                if (parent != null) inst.Body.transform.SetParent(parent, false);
                // 메타휴먼 FBX 뿌리는 (270,0,0)으로 들어온다. 플레이어블은 뿌리를 건드리지 않으니 직접 세운다.
                inst.Body.transform.localPosition = Vector3.zero;
                inst.Body.transform.localRotation = Quaternion.identity;
                inst.Animator = inst.Body.GetComponentInChildren<Animator>() ?? inst.Body.AddComponent<Animator>();
                inst.Animator.applyRootMotion = false;
                inst.Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                inst.Root = inst.Animator.transform;
                inst.IsHuman = inst.Animator.avatar != null && inst.Animator.avatar.isHuman;
                var bodyMat = Mat(r.mat, P + ".mat");
                foreach (var rd in inst.Body.GetComponentsInChildren<Renderer>())
                {
                    if (bodyMat != null) rd.sharedMaterials = Enumerable.Repeat(bodyMat, rd.sharedMaterials.Length).ToArray();
                    if (rd is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                    inst.Renderers.Add(rd);
                }

                if (r.hips != null) inst.Hips = inst.Bone(r.hips, P + ".hips");
                else if (inst.IsHuman) inst.Hips = inst.Animator.GetBoneTransform(HumanBodyBones.Hips);
                else throw new RecipeError(P + ".hips", "사람형이 아닌 몸은 hips(엉덩이 뼈 경로)가 필요하다");

                if (r.feet != null) inst.Feet = r.feet.Select((f, i) => inst.Bone(f, $"{P}.feet[{i}]")).ToArray();
                else if (inst.IsHuman) inst.Feet = new[] { inst.Animator.GetBoneTransform(HumanBodyBones.LeftFoot), inst.Animator.GetBoneTransform(HumanBodyBones.RightFoot) };
                else throw new RecipeError(P + ".feet", "사람형이 아닌 몸은 feet(발 뼈 경로 목록)가 필요하다");

                var blades = new List<(Transform, Vector3, Vector3)>();
                for (int i = 0; i < r.blades.Count; i++)
                {
                    var b = r.blades[i];
                    string bp = $"{P}.blades[{i}]";
                    var bone = inst.Bone(b.bone, bp + ".bone");
                    if (b.model == null) { blades.Add((bone, b.hilt.Value, b.tip.Value)); continue; }
                    var swordAsset = AssetDatabase.LoadAssetAtPath<GameObject>(b.model) ?? throw new RecipeError(bp + ".model", $"'{b.model}' 칼 모델이 없다");
                    var sword = Object.Instantiate(swordAsset);
                    sword.name = "Blade_" + b.name;
                    if (scene.IsValid()) SceneManager.MoveGameObjectToScene(sword, scene);
                    sword.transform.SetParent(bone, false);
                    sword.transform.localPosition = b.pos;
                    sword.transform.localRotation = b.rot;
                    sword.transform.localScale = Vector3.one * b.scale;
                    var sm = Mat(b.mat, bp + ".mat");
                    foreach (var rd in sword.GetComponentsInChildren<Renderer>())
                    {
                        if (sm != null) rd.sharedMaterials = Enumerable.Repeat(sm, rd.sharedMaterials.Length).ToArray();
                        if (rd is SkinnedMeshRenderer ssmr) ssmr.updateWhenOffscreen = true;
                        inst.Renderers.Add(rd);
                    }
                    var (h, t) = b.tip.HasValue ? (b.hilt.Value, b.tip.Value) : BladeEnds(sword);
                    blades.Add((sword.transform, h, t));
                    inst.swords.Add(sword.transform);
                }
                inst.Blades = blades.ToArray();
                if (!string.IsNullOrEmpty(r.twoHand)) inst.GripTwoHands(0, ClipRef.Load(r.twoHand, P + ".twoHand"), P + ".twoHand");
                return inst;
            }
            catch
            {
                inst.Dispose();
                throw;
            }
        }

        /// Humanoid 뼈 이름, 몸 안 Transform 경로, 하나뿐인 Transform 이름 순으로 찾는다.
        public Transform Bone(string s, string path)
        {
            if (IsHuman && Enum.TryParse<HumanBodyBones>(s, out var hb) && hb != HumanBodyBones.LastBone)
            {
                var t = Animator.GetBoneTransform(hb);
                if (t != null) return t;
            }
            var f = Root.Find(s) ?? Body.transform.Find(s);
            if (f != null) return f;
            var named = Body.GetComponentsInChildren<Transform>(true).Where(x => x.name == s).ToList();
            if (named.Count == 1) return named[0];
            if (named.Count > 1) throw new RecipeError(path, $"'{s}' 이름의 뼈가 {named.Count}개다. 경로로 적어라");
            throw new RecipeError(path, $"'{s}' 뼈가 몸에 없다(Humanoid 뼈 이름이나 '{Root.name}' 아래 경로)");
        }

        static Material Mat(string path, string field)
        {
            if (string.IsNullOrEmpty(path)) return null;
            return AssetDatabase.LoadAssetAtPath<Material>(path) ?? throw new RecipeError(field, $"'{path}' 재질이 없다");
        }

        /// 칼날 선: 가장 큰 메시의 가장 긴 축 양 끝(칼 로컬). 칼 원점에서 먼 쪽이 칼끝.
        public static (Vector3 hilt, Vector3 tip) BladeEnds(GameObject sword)
        {
            var mf = sword.GetComponentsInChildren<MeshFilter>().Where(m => m.sharedMesh != null)
                .OrderByDescending(m => m.sharedMesh.bounds.size.sqrMagnitude).FirstOrDefault();
            if (mf == null) throw new RecipeError("blade", $"'{sword.name}'에 메시가 없어 칼날 선을 못 잡는다. hilt와 tip을 적어라");
            var b = mf.sharedMesh.bounds;
            var toS = sword.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            var e = b.extents;
            var ax = e.x >= e.y && e.x >= e.z ? new Vector3(e.x, 0, 0) : e.y >= e.z ? new Vector3(0, e.y, 0) : new Vector3(0, 0, e.z);
            Vector3 a0 = toS.MultiplyPoint3x4(b.center + ax), z0 = toS.MultiplyPoint3x4(b.center - ax);
            return a0.sqrMagnitude > z0.sqrMagnitude ? (z0, a0) : (a0, z0);
        }

        /// 두 손 쥠: 한손 쥠으로 붙인 칼을 오른손 쥔 자리를 축으로 돌려, 칼자루 방향(칼끝 반대)이 오른손에서 왼손을 향하게 한다.
        /// 오른손 쥔 자리가 칼 축에서 떨어진 만큼 왼손도 같은 쪽으로 떨어져 칼자루를 쥔다. 모든 값은 칼을 붙인 뼈의 로컬 좌표.
        public static (Vector3 pos, Quaternion rot) TwoHandAttach(Vector3 pos, Quaternion rot, Vector3 hilt, Vector3 tip, Vector3 gripR, Vector3 gripL)
        {
            var toPommel = rot * (hilt - tip);
            var toLeft = gripL - gripR;
            if (toPommel.sqrMagnitude < 1e-12f || toLeft.sqrMagnitude < 1e-8f) return (pos, rot);
            var q = Quaternion.FromToRotation(toPommel, toLeft);
            return (gripR + q * (pos - gripR), q * rot);
        }

        /// 두 손 쥠으로 다시 붙인다(서 있는 자세 stance 기준). 사람형 몸, 칼 모델을 붙인 칼만.
        public void GripTwoHands(int blade, AnimationClip stance, string path)
        {
            if (!IsHuman) throw new RecipeError(path, "두 손 쥠은 사람형 몸만 된다(왼손 뼈로 칼자루를 잡는다)");
            if (stance == null) throw new RecipeError(path, "두 손으로 쥔 서 있는 자세 동작이 필요하다");
            if (blade < 0 || blade >= Blades.Length) throw new RecipeError(path, $"{blade}번 칼이 없다");
            var (sword, hilt, tip) = Blades[blade];
            if (!swords.Contains(sword)) throw new RecipeError(path, "칼 모델(model)을 붙인 칼만 다시 붙일 수 있다");
            var bone = sword.parent;
            Vector3 r = Vector3.zero, l = Vector3.zero;
            const int N = 8;
            for (int i = 0; i < N; i++)
            {
                stance.SampleAnimation(Animator.gameObject, stance.length * i / N);
                var (pr, pl) = Grips();
                r += bone.InverseTransformPoint(pr); l += bone.InverseTransformPoint(pl);
            }
            var (pos, rot) = TwoHandAttach(sword.localPosition, sword.localRotation, hilt, tip, r / N, l / N);
            sword.localPosition = pos; sword.localRotation = rot;
        }

        /// 오른손·왼손 쥔 자리(월드): 주먹 구멍 = 네 손가락 첫·둘째 마디의 가운데(쥔 손가락이 칼자루를 감싸는 자리).
        /// 손바닥 가운데로 맞추면 칼자루가 주먹 밖(손등 쪽)을 지났다. 손가락 뼈가 없으면 손 뼈.
        public (Vector3 right, Vector3 left) Grips()
        {
            Vector3 Fist(string side, HumanBodyBones hand)
            {
                var sum = Vector3.zero; int n = 0;
                foreach (var f in new[] { "Index", "Middle", "Ring", "Little" })
                    foreach (var j in new[] { "Proximal", "Intermediate" })
                    {
                        var t = Animator.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), side + f + j));
                        if (t != null) { sum += t.position; n++; }
                    }
                return n > 0 ? sum / n : Animator.GetBoneTransform(hand).position;
            }
            return (Fist("Right", HumanBodyBones.RightHand), Fist("Left", HumanBodyBones.LeftHand));
        }

        /// 칼 i의 칼자루·칼끝(월드).
        public (Vector3 hilt, Vector3 tip) BladeWorld(int i)
        {
            var (t, h, p) = Blades[i];
            return (t.TransformPoint(h), t.TransformPoint(p));
        }

        public void Dispose()
        {
            if (Body != null) Object.DestroyImmediate(Body);
            Body = null;
        }
    }
}
