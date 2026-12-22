using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace VfxForge.Editor.Seq
{
    /// 동작에 붙인 이펙트를 잰 값. 어긋남(off*: 칼끝 ↔ 띠의 칼끝 선)·늦음(lag)은 베기가 펼쳐지는 동안 매 장, 날아감·뭉개짐은 몇 장마다 이펙트를 켜고 끈 두 장을 비교.
    public class SeqMeasureReport
    {
        /// lagMax: 띠 앞머리가 칼끝보다 늦은 최대(초), leadMax: 앞선 최대(초). 앞머리 자리는 휩쓸기 시간(경과/베기 길이)으로 계산한 값이다(화면에서 본 것이 아님).
        public float offMaxM, offMeanM, offMaxPx, offMeanPx, lagMax, leadMax, blowout, blowoutAt = -1f, crush, crushAt = -1f;
        /// 모습이 일부러 칼끝 밖으로 낸 바깥 가장자리 거리의 최대(band 1 초과, cup). 어긋남(off*)에는 넣지 않는다.
        public float edgeM;
        public int layers, particlesMax, drawCalls, offSamples;
    }

    public static class SeqMeasure
    {
        /// 드러난 바깥 가장자리(처음 revealedCount 점의 꺾은선)까지 가장 가까운 거리. 드러난 점이 없으면 NaN.
        public static float EdgeDistance(Vector3 tipWorld, IList<Vector3> outerEdgeWorld, int revealedCount)
        {
            int n = Mathf.Min(revealedCount, outerEdgeWorld.Count);
            if (n <= 0) return float.NaN;
            if (n == 1) return (outerEdgeWorld[0] - tipWorld).magnitude;
            float best = float.MaxValue;
            for (int i = 0; i + 1 < n; i++) best = Mathf.Min(best, PointSegment(tipWorld, outerEdgeWorld[i], outerEdgeWorld[i + 1], out _));
            return best;
        }

        /// u가 head 이하인 점들 + head 자리(앞뒤 점 사이를 u로 보간)의 점. us는 오름차순.
        public static List<Vector3> Revealed(IList<Vector3> pts, IList<float> us, float head)
        {
            var r = new List<Vector3>();
            for (int i = 0; i < pts.Count; i++)
            {
                if (us[i] <= head + 1e-5f) { r.Add(pts[i]); continue; }
                if (i > 0)
                {
                    float k = Mathf.InverseLerp(us[i - 1], us[i], head);
                    if (k > 1e-4f) r.Add(Vector3.Lerp(pts[i - 1], pts[i], k));
                }
                break;
            }
            return r;
        }

        /// 꺾은선에서 p에 가장 가까운 점의 u(점마다 us). 늦음 계산용.
        public static float NearestU(Vector3 p, IList<Vector3> pts, IList<float> us)
        {
            if (pts.Count == 0) return 0f;
            if (pts.Count == 1) return us[0];
            float best = float.MaxValue, bu = us[0];
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                float d = PointSegment(p, pts[i], pts[i + 1], out var t);
                if (d < best) { best = d; bu = Mathf.Lerp(us[i], us[i + 1], t); }
            }
            return bu;
        }

        /// 휩쓸기 앞머리(headU)가 칼끝(tipU)보다 얼마나 늦은지, 초. 음수면 앞선다.
        /// 칼끝 선(약속 좌표)과 0~1 시간 비율. 띠와 같이 빠르게 도는 표본 사이는 호를 따라 나눈다(SwingBand.Dense).
        public static (List<Vector3> pts, List<float> us) TipLine(VfxMotionEvent e)
        {
            var (_, tips, tm) = SwingBand.Dense(e);
            float t0 = tm[0], span = Mathf.Max(1e-6f, tm[tm.Count - 1] - t0);
            return (tips, tm.Select(x => (x - t0) / span).ToList());
        }

        /// 늦음(+, 띠 앞머리가 칼끝보다 뒤)과 앞섬(−)을 따로 가장 큰 값으로.
        public static void AddLag(SeqMeasureReport r, float lag)
        {
            r.lagMax = Mathf.Max(r.lagMax, lag);
            r.leadMax = Mathf.Max(r.leadMax, -lag);
        }

        /// 밝기(날아감·뭉개짐)를 재는 장: every장마다, 그리고 갓 띄운(Young초 안) 이펙트가 있으면 두 장마다(두 장짜리 타격 번쩍임도 한 번은 잰다).
        public const float Young = 0.15f;
        public static bool ShouldSample(int index, int every, float youngest) => every > 0 && (index % every == 0 || (youngest < Young && index % 2 == 0));

        public static float LagSeconds(float headU, float tipU, float swingLength) => (tipU - headU) * swingLength;

        /// 켠 장과 끈 장에서 바뀐 픽셀(어느 채널이든 diff 넘게) 중 밝기 ≥ 0.98(날아감), ≤ 0.03(뭉개짐) 비율.
        /// 바뀐 픽셀이 전체의 minChanged보다 적으면 (0, 0): 몇 픽셀로 낸 비율은 잡음이다.
        public static (float blowout, float crush) Region(Color32[] withFx, Color32[] withoutFx, float diff = 0.02f, float minChanged = 0f)
        {
            int changed = 0, blow = 0, crush = 0;
            int lim = Mathf.RoundToInt(diff * 255f);
            for (int i = 0; i < withFx.Length && i < withoutFx.Length; i++)
            {
                var a = withFx[i]; var b = withoutFx[i];
                if (Mathf.Abs(a.r - b.r) <= lim && Mathf.Abs(a.g - b.g) <= lim && Mathf.Abs(a.b - b.b) <= lim) continue;
                changed++;
                float l = (0.2126f * a.r + 0.7152f * a.g + 0.0722f * a.b) / 255f;
                if (l >= 0.98f) blow++;
                if (l <= 0.03f) crush++;
            }
            if (changed == 0 || changed < minChanged * withFx.Length) return (0f, 0f);
            return (blow / (float)changed, crush / (float)changed);
        }

        static float PointSegment(Vector3 p, Vector3 a, Vector3 b, out float t)
        {
            var ab = b - a;
            t = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).magnitude;
        }
    }
}

namespace VfxForge.Editor.Seq
{
    /// 띄운 이펙트 하나(잰 값용): 어떤 사건으로, 언제, 누구의 칼끝을 따르는지.
    public class SeqLaunch
    {
        public VfxForgePlayer player;
        public VfxMotionEvent e;
        public string actor;
        public float scene, speed = 1f;
        public System.Func<Vector3> tip;
    }

    /// Seq.Render(measure)가 장마다 넘겨 잰 값을 모은다.
    public class SeqMeasurer
    {
        public int every = 6;
        /// 날아감·뭉개짐을 낼 만큼 이펙트가 바꾼 화면 비율의 하한(0.2%).
        public const float MinChanged = 0.002f;
        readonly SeqMeasureReport r = new SeqMeasureReport();
        float offSum, offPxSum;
        readonly ParticleSystem.Particle[] buf = new ParticleSystem.Particle[4];

        public SeqMeasureReport Report()
        {
            r.offMeanM = r.offSamples > 0 ? offSum / r.offSamples : 0f;
            r.offMeanPx = r.offSamples > 0 ? offPxSum / r.offSamples : 0f;
            return r;
        }

        public void OnFrame(SeqFrame f)
        {
            var cam = f.stage.Camera;
            int particles = 0, draws = 0;
            foreach (var pl in f.live)
            {
                if (pl == null) continue;
                foreach (var ps in pl.GetComponentsInChildren<ParticleSystem>())
                {
                    particles += ps.particleCount;
                    var rd = ps.GetComponent<ParticleSystemRenderer>();
                    if (ps.particleCount > 0 && rd != null && rd.enabled) draws += Mathf.Max(1, rd.sharedMaterials.Length);
                }
                var info = pl.GetComponent<VfxForgeInfo>();
                if (info != null) r.layers = Mathf.Max(r.layers, info.layers.Length);
            }
            r.particlesMax = Mathf.Max(r.particlesMax, particles);
            r.drawCalls = Mathf.Max(r.drawCalls, draws);

            if (f.launches != null)
                foreach (var L in f.launches)
                    if (L.e.kind == "swing" && L.tip != null && L.player != null) Swing(L, cam);

            float youngest = float.MaxValue;
            foreach (var pl in f.live) if (pl != null && !pl.Done) youngest = Mathf.Min(youngest, pl.Elapsed);
            if (SeqMeasure.ShouldSample(f.index, every, youngest) && f.live.Exists(p => p != null))
            {
                var hidden = new List<Renderer>();
                foreach (var pl in f.live)
                    if (pl != null)
                        foreach (var rd in pl.GetComponentsInChildren<Renderer>())
                            if (rd.enabled) { rd.enabled = false; hidden.Add(rd); }
                var off = f.stage.Render();
                foreach (var rd in hidden) rd.enabled = true;
                var (blow, crush) = SeqMeasure.Region(f.image.GetPixels32(), off.GetPixels32(), 0.02f, MinChanged);
                Object.DestroyImmediate(off);
                if (blow > r.blowout) { r.blowout = blow; r.blowoutAt = f.wall; }
                if (crush > r.crush) { r.crush = crush; r.crushAt = f.wall; }
            }
        }

        /// 베기가 펼쳐지는 동안: 그려진 띠(swing 겹 중 바깥이 가장 넓은 것)의 칼끝 선과 실제 칼끝 사이 거리, 앞머리 늦음,
        /// 그리고 칼끝 선과 그려진 바깥 가장자리의 차이(모습이 일부러 칼끝 밖으로 낸 만큼).
        void Swing(SeqLaunch L, Camera cam)
        {
            var e = L.e;
            if (e.tips == null || e.times == null || e.tips.Length < 2) return;
            float len = Mathf.Max(1e-3f, e.end - e.start);
            var info = L.player.GetComponent<VfxForgeInfo>();
            if (info == null) return;
            LayerInfo layer = null;
            foreach (var l in info.layers) if (l.swingMesh && (layer == null || l.band.y > layer.band.y)) layer = l;
            if (layer == null) return;
            float t = L.player.Elapsed - layer.timing.start;
            if (t < 0f || t > len) return;
            var g = L.player.Group(layer.anchor);
            var tr = g != null ? g.Find(layer.name) : null;
            var ps = tr != null ? tr.GetComponent<ParticleSystem>() : null;
            var mesh = ps != null ? ps.GetComponent<ParticleSystemRenderer>().mesh : null;
            if (mesh == null || ps.GetParticles(buf) == 0) return;
            var p = buf[0];
            var m = (ps.main.simulationSpace == ParticleSystemSimulationSpace.Local ? ps.transform.localToWorldMatrix : Matrix4x4.identity)
                    * Matrix4x4.TRS(p.position, Quaternion.Euler(p.rotation3D), p.GetCurrentSize3D(ps));
            var (conv, lu) = SeqMeasure.TipLine(e);
            var line = conv.Select(x => m.MultiplyPoint3x4(x)).ToList();
            float head = Mathf.Clamp01(t / len);
            var shown = SeqMeasure.Revealed(line, lu, head);
            var tip = L.tip();
            float d = SeqMeasure.EdgeDistance(tip, shown, shown.Count);
            if (float.IsNaN(d)) return;
            float depth = Vector3.Dot(tip - cam.transform.position, cam.transform.forward);
            float px = depth > 1e-3f ? d * cam.pixelHeight / (2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad)) : 0f;
            r.offSamples++; offSum += d; offPxSum += px;
            r.offMaxM = Mathf.Max(r.offMaxM, d); r.offMaxPx = Mathf.Max(r.offMaxPx, px);
            SeqMeasure.AddLag(r, SeqMeasure.LagSeconds(head, SeqMeasure.NearestU(tip, line, lu), len));
            // 앞머리 자리에서 칼끝 선과 그려진 바깥 가장자리 사이
            var v = mesh.vertices; var uv = mesh.uv;
            var outer = new List<Vector3>(); var ou = new List<float>();
            for (int i = 1; i < v.Length; i += 2) { outer.Add(m.MultiplyPoint3x4(v[i])); ou.Add(uv[i].x); }
            var so = SeqMeasure.Revealed(outer, ou, head);
            if (so.Count > 0 && shown.Count > 0) r.edgeM = Mathf.Max(r.edgeM, (so[so.Count - 1] - shown[shown.Count - 1]).magnitude);
        }
    }
}
