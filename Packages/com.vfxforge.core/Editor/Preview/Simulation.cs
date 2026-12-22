using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace VfxForge.Editor
{
    public class SimResult
    {
        public List<Texture2D> frames = new List<Texture2D>();
        /// frames와 같은 순서의 시각(초).
        public List<float> times = new List<float>();
        public MeasureReport report;
        public double ms;
    }

    /// 프리팹을 시나리오대로 틀어 정해진 시각마다 찍고(무대가 있으면) 잰다(measure면).
    public static class Simulation
    {
        public const float Dt = 1f / 60f;
        const float MaxExtra = 5f;

        public static SimResult Run(GameObject prefab, ScenarioSpec sc, float[] times, Profile p, PreviewStage stage, bool measure)
        {
            var sw = Stopwatch.StartNew();
            var res = new SimResult();
            var info = prefab.GetComponent<VfxForgeInfo>();
            var judge = info != null ? info.judge : new JudgeInfo { shape = "none" };
            float tol = info != null ? info.vanishTolerance : p.vanishTolerance;
            bool flies = judge.flies && sc.seconds > 0f;
            float judgeEnd = (flies ? sc.seconds : 0f) + judge.end;

            var shots = new List<float>(times ?? new float[0]);
            if (flies) { shots.Add(judgeEnd); shots.Add(judgeEnd + tol); }
            shots.Sort();
            var merged = new List<float>();
            foreach (var s in shots) if (merged.Count == 0 || s - merged[merged.Count - 1] > 0.02f) merged.Add(s);

            int count = Mathf.Max(1, sc.count);
            var dirs = new Vector3[count];
            for (int i = 0; i < count; i++) dirs[i] = Quaternion.Euler(0f, (i - (count - 1) * 0.5f) * sc.stepDeg, 0f) * Vector3.forward;

            Scene scene = stage != null ? stage.Scene : EditorSceneManager.NewPreviewScene();
            var players = new List<VfxForgePlayer>();
            var centers = new Vector3[count];
            var cam = p.Camera(null);
            float aspect = stage != null ? (float)stage.Width / stage.Height : (float)p.cellW / p.cellH;
            var m = measure ? new Measure(info, judgeEnd, tol, cam, aspect) : null;
            try
            {
                int shot = 0;
                // 발사 전 시각: 빈 화면.
                for (; shot < merged.Count && merged[shot] < 0f; shot++)
                {
                    if (stage == null) continue;
                    stage.HideJudgeOutlines();
                    stage.Clock = merged[shot];
                    res.frames.Add(stage.Render()); res.times.Add(merged[shot]);
                }
                for (int i = 0; i < count; i++)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                    var pl = go.GetComponent<VfxForgePlayer>() ?? go.AddComponent<VfxForgePlayer>();
                    pl.Manual = true;
                    pl.KillAtJudgeEnd = !measure;
                    pl.DestroyOnFinish = false;
                    pl.Launch(Vector3.zero, dirs[i], sc.size, new VfxFlight { speed = sc.speed, seconds = sc.seconds, endScale = sc.endScale });
                    players.Add(pl);
                }

                float t = 0f;
                float stopAt = merged.Count > 0 ? merged[merged.Count - 1] : 0f;
                if (measure) stopAt = Mathf.Max(stopAt, judgeEnd + tol);
                Judge(stage, judge, sc, flies, judgeEnd, dirs, centers, 0f, out float jr, out bool inJ);
                m?.Sample(0f, players, centers, jr, inJ);
                while (true)
                {
                    while (shot < merged.Count && merged[shot] <= t + 1e-5f)
                    {
                        if (stage != null) { stage.Clock = merged[shot]; res.frames.Add(stage.Render()); res.times.Add(merged[shot]); }
                        shot++;
                    }
                    bool more = shot < merged.Count || t < stopAt - 1e-5f;
                    if (!more && measure && t < judgeEnd + tol + MaxExtra && players.Any(pl => !pl.Done && Alive(pl))) more = true;
                    if (!more) break;
                    float next = t + Dt;
                    if (shot < merged.Count && merged[shot] < next - 1e-5f) next = merged[shot];
                    float dt = next - t;
                    foreach (var pl in players) pl.Step(dt);
                    t = next;
                    Judge(stage, judge, sc, flies, judgeEnd, dirs, centers, t, out jr, out inJ);
                    m?.Sample(t, players, centers, jr, inJ);
                }
                res.times = res.times.Select(x => Mathf.Round(x * 1000f) / 1000f).ToList();
                res.report = m?.Finish();
            }
            catch
            {
                foreach (var f in res.frames) if (f != null) Object.DestroyImmediate(f);
                res.frames.Clear();
                throw;
            }
            finally
            {
                foreach (var pl in players) if (pl != null) Object.DestroyImmediate(pl.gameObject);
                if (stage == null) EditorSceneManager.ClosePreviewScene(scene);
                else stage.HideJudgeOutlines();
            }
            res.ms = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        static bool Alive(VfxForgePlayer pl)
        {
            foreach (var ps in pl.GetComponentsInChildren<ParticleSystem>(true))
                if (ps.particleCount > 0 || ps.IsAlive(false)) return true;
            return false;
        }

        /// 시각 t의 판정 중심·반경을 정하고, 무대가 있으면 판정 구간 동안 선을 그린다.
        static void Judge(PreviewStage stage, JudgeInfo judge, ScenarioSpec sc, bool flies, float judgeEnd, Vector3[] dirs, Vector3[] centers,
            float t, out float radius, out bool inJudge)
        {
            float tc = flies ? Mathf.Min(t, sc.seconds) : 0f;
            float k = flies && sc.seconds > 0f ? tc / sc.seconds : 0f;
            radius = sc.size * Mathf.Lerp(1f, sc.endScale, k);
            inJudge = t >= judge.start - 1e-5f && t <= judgeEnd + 1e-5f;
            for (int i = 0; i < dirs.Length; i++) centers[i] = dirs[i] * (flies ? sc.speed * tc : 0f);
            if (stage == null) return;
            if (!inJudge) { stage.HideJudgeOutlines(); return; }
            for (int i = 0; i < dirs.Length; i++) stage.SetJudgeOutline(judge, centers[i], dirs[i], radius, i);
        }
    }
}
