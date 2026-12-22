using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    /// 열린 장면을 건드리지 않는 미리보기 장면. 게임 카메라 각도, 바닥·격자·사람 막대, 설정의 볼륨과 배경.
    public sealed class PreviewStage : IDisposable
    {
        public const int VolumeLayer = 31;
        static readonly int AfterPostId = Shader.PropertyToID("_VfxForgeAfterPost"), ClockId = Shader.PropertyToID("_VfxForgeClock");

        /// 장면 시각(초). 흐르는 무늬(scroll)가 이 시각을 써서 같은 장은 언제 찍어도 같다.
        public float Clock { get; set; }

        public Scene Scene { get; }
        public Camera Camera { get; }
        public int Width { get; }
        public int Height { get; }

        readonly RenderTexture rt;
        readonly List<Object> owned = new List<Object>();
        /// slot마다 점선 조각들.
        readonly List<List<LineRenderer>> judgeDashes = new List<List<LineRenderer>>();
        const float DashLen = 0.12f, GapLen = 0.12f, JudgeWidth = 0.03f;
        readonly Material judgeMat;
        readonly IVfxPreviewPost post;
        bool disposed, warmed;

        public PreviewStage(Profile p, string camera, int w, int h, List<string> warnings)
        {
            Width = w; Height = h;
            var preset = p.Camera(camera);
            Scene = EditorSceneManager.NewPreviewScene();

            rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "VfxForgePreview", hideFlags = HideFlags.HideAndDontSave };
            rt.Create();

            var camGo = Add(new GameObject("PreviewCamera"));
            var cam = camGo.AddComponent<Camera>();
            cam.scene = Scene;
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = p.sky;
            cam.fieldOfView = preset.fov;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            cam.allowHDR = true;
            cam.allowMSAA = false;
            cam.targetTexture = rt;
            var rot = Quaternion.Euler(preset.pitch, preset.yaw, 0f);
            cam.transform.SetPositionAndRotation(preset.target - rot * Vector3.forward * preset.distance, rot);
            var data = camGo.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.volumeLayerMask = 1 << VolumeLayer;
            data.volumeTrigger = cam.transform;
            data.antialiasing = AntialiasingMode.None;
            if (p.rendererIndex >= 0) data.SetRenderer(p.rendererIndex);
            Camera = cam;

            if (!string.IsNullOrEmpty(p.volume))
            {
                var vp = AssetDatabase.LoadAssetAtPath<VolumeProfile>(p.volume);
                if (vp == null) warnings.Add($"volume: '{p.volume}' 볼륨 프로필이 없어 후처리 없이 찍는다");
                else
                {
                    var vgo = Add(new GameObject("PreviewVolume") { layer = VolumeLayer });
                    var vol = vgo.AddComponent<Volume>();
                    vol.isGlobal = true;
                    vol.priority = 1000f;
                    vol.sharedProfile = vp;
                }
            }

            BuildGround(p, warnings);
            judgeMat = Own(Unlit(new Color(0.2f, 1f, 0.95f, 1f)));

            if (!string.IsNullOrEmpty(p.backdrop))
            {
                var bd = AssetDatabase.LoadAssetAtPath<GameObject>(p.backdrop);
                if (bd == null) warnings.Add($"backdrop: '{p.backdrop}' 배경 프리팹이 없어 빈 바닥에서 찍는다");
                else owned.Add(PrefabUtility.InstantiatePrefab(bd, Scene));
            }

            if (!string.IsNullOrEmpty(p.previewPost))
            {
                var t = TypeCache.GetTypesDerivedFrom<IVfxPreviewPost>()
                    .FirstOrDefault(x => !x.IsAbstract && (x.FullName == p.previewPost || x.Name == p.previewPost));
                if (t == null) warnings.Add($"previewPost: '{p.previewPost}' 형식을 못 찾아 게임 후처리 없이 찍는다");
                else
                {
                    try { post = (IVfxPreviewPost)Activator.CreateInstance(t); post.Begin(cam); }
                    catch (Exception e) { post = null; warnings.Add($"previewPost: '{p.previewPost}' 시작 실패({e.Message})"); }
                }
            }
        }

        GameObject Add(GameObject go)
        {
            SceneManager.MoveGameObjectToScene(go, Scene);
            owned.Add(go);
            return go;
        }

        T Own<T>(T o) where T : Object { owned.Add(o); return o; }

        static Material Unlit(Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.HideAndDontSave };
            m.SetColor("_BaseColor", c);
            return m;
        }

        void BuildGround(Profile p, List<string> warnings)
        {
            Material groundMat = null;
            if (!string.IsNullOrEmpty(p.ground.material))
            {
                groundMat = AssetDatabase.LoadAssetAtPath<Material>(p.ground.material);
                if (groundMat == null) warnings.Add($"ground.material: '{p.ground.material}' 재질이 없어 색으로 깐다");
            }
            if (groundMat == null) groundMat = Own(Unlit(p.ground.color));
            var ground = Add(GameObject.CreatePrimitive(PrimitiveType.Plane));
            ground.name = "Ground";
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.localScale = new Vector3(8f, 1f, 8f); // 80m
            ground.GetComponent<MeshRenderer>().sharedMaterial = groundMat;

            if (p.ground.grid > 0f)
            {
                var c = p.ground.color;
                var gridMat = Own(Unlit(new Color(c.r * 0.75f, c.g * 0.75f, c.b * 0.75f, 1f)));
                float step = Mathf.Max(0.5f, p.ground.grid);
                for (float x = -40f; x <= 40.001f; x += step)
                {
                    Line(gridMat, 0.04f, new Vector3(x, 0.005f, -40f), new Vector3(x, 0.005f, 40f));
                    Line(gridMat, 0.04f, new Vector3(-40f, 0.005f, x), new Vector3(40f, 0.005f, x));
                }
            }
            if (p.ground.bar <= 0f) return; // 막대 0 = 끔. 두께 0 판이 바닥에 남지 않게 아예 두지 않는다.
            var bar = Add(GameObject.CreatePrimitive(PrimitiveType.Cube));
            bar.name = "PersonBar";
            Object.DestroyImmediate(bar.GetComponent<Collider>());
            bar.transform.localScale = new Vector3(0.25f, p.ground.bar, 0.25f);
            bar.transform.position = new Vector3(-1.5f, p.ground.bar * 0.5f, 0f);
            bar.GetComponent<MeshRenderer>().sharedMaterial = Own(Unlit(new Color(0.75f, 0.75f, 0.75f, 1f)));
        }

        LineRenderer Line(Material m, float width, params Vector3[] pts)
        {
            var go = Add(new GameObject("Line"));
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = m;
            lr.useWorldSpace = true;
            lr.widthMultiplier = width;
            lr.positionCount = pts.Length;
            lr.SetPositions(pts);
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        /// 판정 모양을 바닥 위 0.02m에 밝은 청록 점선으로. slot마다 하나(여러 발 시나리오).
        /// 점선인 까닭: 크기가 잘 맞는 이펙트일수록 가장자리가 판정 선과 겹치는데, 실선이면 그 가장자리를 가린다.
        public void SetJudgeOutline(JudgeInfo judge, Vector3 center, Vector3 dir, float radius, int slot = 0)
        {
            while (judgeDashes.Count <= slot) judgeDashes.Add(new List<LineRenderer>());
            var dashes = judgeDashes[slot];
            foreach (var d in dashes) d.enabled = false;
            if (judge.shape == "none" || string.IsNullOrEmpty(judge.shape)) return;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-8f) dir = Vector3.forward;
            var rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            var pts = new List<Vector3>();
            switch (judge.shape)
            {
                case "sector":
                {
                    float half = judge.angle * 0.5f;
                    pts.Add(center);
                    for (int i = 0; i <= 48; i++) pts.Add(center + rot * (Quaternion.Euler(0f, Mathf.Lerp(-half, half, i / 48f), 0f) * Vector3.forward) * radius);
                    pts.Add(center);
                    break;
                }
                case "box":
                case "band":
                {
                    float hw = radius, len = judge.shape == "box" ? Mathf.Max(0.01f, judge.length * radius) : Mathf.Max(0.01f, judge.length);
                    pts.Add(center + rot * new Vector3(-hw, 0, 0)); pts.Add(center + rot * new Vector3(hw, 0, 0));
                    pts.Add(center + rot * new Vector3(hw, 0, len)); pts.Add(center + rot * new Vector3(-hw, 0, len));
                    pts.Add(center + rot * new Vector3(-hw, 0, 0));
                    break;
                }
                default:
                    for (int i = 0; i <= 96; i++)
                    {
                        float a = i / 96f * Mathf.PI * 2f;
                        pts.Add(center + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * radius);
                    }
                    break;
            }
            int used = 0;
            foreach (var dash in Dashes(pts))
            {
                if (used >= dashes.Count) dashes.Add(Line(judgeMat, JudgeWidth, Vector3.zero, Vector3.zero));
                var lr = dashes[used++];
                lr.positionCount = dash.Count;
                lr.SetPositions(dash.ToArray());
                lr.enabled = true;
            }
        }

        /// 꺾은선을 DashLen 선 + GapLen 틈으로 자른다. 높이는 바닥 위 0.02m.
        static IEnumerable<List<Vector3>> Dashes(List<Vector3> pts)
        {
            const float y = 0.02f;
            var cur = new List<Vector3>();
            bool on = true; float left = DashLen;
            for (int i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                float segLen = Vector3.Distance(a, b), pos = 0f;
                while (segLen - pos > 1e-5f)
                {
                    float step = Mathf.Min(left, segLen - pos);
                    var p0 = Vector3.Lerp(a, b, pos / segLen); var p1 = Vector3.Lerp(a, b, (pos + step) / segLen);
                    if (on)
                    {
                        if (cur.Count == 0) cur.Add(new Vector3(p0.x, y, p0.z));
                        cur.Add(new Vector3(p1.x, y, p1.z));
                    }
                    pos += step; left -= step;
                    if (left <= 1e-5f)
                    {
                        if (on && cur.Count > 1) { yield return cur; cur = new List<Vector3>(); }
                        on = !on; left = on ? DashLen : GapLen;
                    }
                }
            }
            if (on && cur.Count > 1) yield return cur;
        }

        public void HideJudgeOutlines()
        {
            foreach (var slot in judgeDashes) foreach (var d in slot) d.enabled = false;
        }

        /// 지금 장면을 찍어 새 Texture2D(RGB24)로 돌려준다. 받은 쪽이 지운다.
        public Texture2D Render()
        {
            float oldAfterPost = Shader.GetGlobalFloat(AfterPostId);
            Shader.SetGlobalFloat(AfterPostId, 0f); // 미리보기는 후처리를 거치므로 후처리 뒤 톤을 끈다.
            var oldClock = Shader.GetGlobalVector(ClockId);
            Shader.SetGlobalVector(ClockId, new Vector4(Clock, 1f, 0f, 0f));
            var prev = RenderTexture.active;
            // 처음 쓰는 셰이더 변형은 비동기 컴파일이면 끝날 때까지 하늘색 자리표시로 그려진다. 찍는 장은 늘 완성본이어야 하므로 기다려 컴파일한다.
            bool oldAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                // 에디터 한 프레임 안에서 여러 장을 찍으면 뼈 메시는 첫 장의 스키닝을 다시 쓴다(몸이 첫 자세에 굳고 손뼈의 칼만 움직임).
                // 장마다 지금 뼈로 다시 스키닝하게 한다.
                foreach (var root in Scene.GetRootGameObjects())
                    foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        smr.forceMatrixRecalculationPerRender = true;
                // The first render after importing hero materials can contain the pipeline's
                // fallback pass. Resolve it once without ticking the actors, particles or shot clock.
                if (!warmed)
                {
                    Camera.Render();
                    warmed = true;
                }
                Camera.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false) { name = "VfxForgeFrame" };
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply(false);
                return tex;
            }
            finally
            {
                RenderTexture.active = prev;
                Shader.SetGlobalFloat(AfterPostId, oldAfterPost);
                Shader.SetGlobalVector(ClockId, oldClock);
                ShaderUtil.allowAsyncCompilation = oldAsync;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { post?.End(); }
            catch (Exception e) { Debug.LogWarning($"VfxForge previewPost End 실패: {e.Message}"); }
            if (Camera != null) Camera.targetTexture = null;
            for (int i = owned.Count - 1; i >= 0; i--) if (owned[i] != null) Object.DestroyImmediate(owned[i]);
            owned.Clear();
            rt.Release();
            Object.DestroyImmediate(rt);
            EditorSceneManager.ClosePreviewScene(Scene);
        }
    }
}
