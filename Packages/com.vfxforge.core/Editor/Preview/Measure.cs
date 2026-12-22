using System;
using System.Collections.Generic;
using UnityEngine;

namespace VfxForge.Editor
{
    public class LayerMeasure
    {
        public string name;
        public float firstVisible = -1f, lastVisible = -1f;
        /// 판정 중심에서 이 겹이 닿은 가장 먼 바닥 거리(m).
        public float maxReach;
    }

    /// 시뮬레이션 동안 잰 값. 보임 = 입자의 지금 알파 > 0.02.
    public class MeasureReport
    {
        public List<LayerMeasure> layers = new List<LayerMeasure>();
        public float judgeEnd, lastVisible = -1f, lateSeconds, earlySeconds;
        /// (이펙트 반경 - 판정 반경) / 판정 반경 × 100. 판정 구간 안, 무언가 보이는 칸만.
        public float sizeDiffMeanPct, sizeDiffMaxPct;
        public int belowGroundMax, particlesMax, drawCallsMax;
        /// 보이는 입자 화면 넓이 합 / 화면 넓이(대략).
        public float overdrawMax;
    }

    /// 칸마다 Sample을 부르고 끝에 Finish로 보고서를 만든다.
    public class Measure
    {
        public const float VisibleAlpha = 0.02f;

        readonly MeasureReport report = new MeasureReport();
        readonly Dictionary<string, LayerMeasure> byName = new Dictionary<string, LayerMeasure>();
        readonly HashSet<string> earlyLayers = new HashSet<string>();
        readonly float tolerance;
        readonly Matrix4x4 viewProj;
        readonly Vector3 camPos;
        readonly float tanHalf, aspect;
        double diffSum; int diffCount; float diffMax = float.NegativeInfinity;
        float lastEarlyVisible = -1f;
        ParticleSystem.Particle[] buffer = new ParticleSystem.Particle[256];

        public Measure(VfxForgeInfo info, float judgeEnd, float tolerance, CameraPreset cam, float aspect)
        {
            report.judgeEnd = judgeEnd;
            this.tolerance = tolerance;
            this.aspect = aspect;
            if (info != null)
                foreach (var l in info.layers)
                {
                    var m = new LayerMeasure { name = l.name };
                    report.layers.Add(m);
                    byName[l.name] = m;
                    if (l.anchor != Anchor.Landing) earlyLayers.Add(l.name);
                }
            var rot = Quaternion.Euler(cam.pitch, cam.yaw, 0f);
            camPos = cam.target - rot * Vector3.forward * cam.distance;
            viewProj = Matrix4x4.Inverse(Matrix4x4.TRS(camPos, rot, Vector3.one));
            tanHalf = Mathf.Tan(cam.fov * 0.5f * Mathf.Deg2Rad);
        }

        /// 입자계가 속한 겹: 자신부터 이펙트 뿌리까지 올라가며 처음 만난 겹 이름(결정 겹의 crystal_i·shard_i는 그 겹).
        LayerMeasure LayerOf(Transform t, Transform root)
        {
            for (var x = t; x != null && x != root; x = x.parent)
                if (byName.TryGetValue(x.name, out var m)) return m;
            return null;
        }

        /// t: 발사 뒤 시각. players[0]만 크기를 판정과 비교한다.
        public void Sample(float t, IList<VfxForgePlayer> players, IList<Vector3> judgeCenters, float judgeRadius, bool inJudge)
        {
            int below = 0, particles = 0, draws = 0;
            float overdraw = 0f, effectRadius = -1f;
            bool any = false;
            for (int pi = 0; pi < players.Count; pi++)
            {
                var pl = players[pi];
                if (pl == null) continue;
                var c = judgeCenters[pi];
                foreach (var ps in pl.GetComponentsInChildren<ParticleSystem>(true))
                {
                    int n = ps.particleCount;
                    if (n == 0) continue;
                    if (buffer.Length < n) buffer = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(n)];
                    n = ps.GetParticles(buffer, n);
                    particles += n;
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    bool local = ps.main.simulationSpace == ParticleSystemSimulationSpace.Local;
                    var tr = ps.transform;
                    float scale = tr.lossyScale.x;
                    bool visibleHere = false;
                    LayerMeasure lm = pi == 0 ? LayerOf(ps.transform, pl.transform) : null;
                    for (int k = 0; k < n; k++)
                    {
                        var p = buffer[k];
                        var wp = local ? tr.TransformPoint(p.position) : p.position;
                        if (wp.y < -0.01f) below++;
                        if (p.GetCurrentColor(ps).a / 255f <= VisibleAlpha) continue;
                        visibleHere = true;
                        float size = KindKit.RenderedSize(r, p.GetCurrentSize(ps)) * scale;
                        overdraw += ScreenArea(wp, size, r);
                        if (pi != 0) continue;
                        float reach = Reach(wp, size, r, tr, c);
                        if (lm != null) lm.maxReach = Mathf.Max(lm.maxReach, reach);
                        effectRadius = Mathf.Max(effectRadius, reach);
                    }
                    if (!visibleHere) continue;
                    any = true;
                    draws++;
                    if (pi == 0 && lm != null)
                    {
                        if (lm.firstVisible < 0f) lm.firstVisible = t;
                        lm.lastVisible = t;
                        if (earlyLayers.Contains(lm.name)) lastEarlyVisible = t;
                    }
                }
            }
            if (any) report.lastVisible = t;
            report.belowGroundMax = Mathf.Max(report.belowGroundMax, below);
            report.particlesMax = Mathf.Max(report.particlesMax, particles);
            report.drawCallsMax = Mathf.Max(report.drawCallsMax, draws);
            report.overdrawMax = Mathf.Max(report.overdrawMax, overdraw);
            if (inJudge && effectRadius >= 0f && judgeRadius > 1e-4f)
            {
                float d = (effectRadius - judgeRadius) / judgeRadius * 100f;
                diffSum += d; diffCount++;
                diffMax = Mathf.Max(diffMax, d);
            }
        }

        /// 판정 중심에서 이 입자가 닿는 바닥 거리. 메시 입자는 메시 경계 모서리로 잰다.
        static float Reach(Vector3 wp, float size, ParticleSystemRenderer r, Transform tr, Vector3 c)
        {
            if (r != null && r.renderMode == ParticleSystemRenderMode.Mesh && r.mesh != null)
            {
                var b = r.mesh.bounds;
                var rot = r.alignment == ParticleSystemRenderSpace.Local ? tr.rotation : Quaternion.identity;
                float best = 0f;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    var w = wp + rot * (corner * size);
                    best = Mathf.Max(best, Flat(w - c));
                }
                return best;
            }
            return Flat(wp - c) + size * 0.5f;
        }

        static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        float ScreenArea(Vector3 wp, float size, ParticleSystemRenderer r)
        {
            var v = viewProj.MultiplyPoint3x4(wp);
            float depth = v.z;
            if (depth < 0.1f) return 0f;
            float extent = size;
            if (r != null && r.renderMode == ParticleSystemRenderMode.Mesh && r.mesh != null)
                extent = size * r.mesh.bounds.size.magnitude * 0.7071f;
            float hFrac = extent / (2f * depth * tanHalf);
            float wFrac = hFrac / Mathf.Max(0.01f, aspect);
            return Mathf.Min(hFrac, 1f) * Mathf.Min(wFrac, 1f);
        }

        public MeasureReport Finish()
        {
            if (diffCount > 0)
            {
                report.sizeDiffMeanPct = (float)(diffSum / diffCount);
                report.sizeDiffMaxPct = diffMax;
            }
            report.lateSeconds = report.lastVisible < 0f ? 0f : Mathf.Max(0f, report.lastVisible - (report.judgeEnd + tolerance));
            report.earlySeconds = lastEarlyVisible < 0f ? 0f : Mathf.Max(0f, report.judgeEnd - lastEarlyVisible);
            return report;
        }
    }
}
