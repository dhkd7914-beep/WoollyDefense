using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 장마다 카메라(벽시각, 자리, 방향, FOV).
    public class CamSample { public float wall, fov; public Vector3 pos; public Quaternion rot; }

    /// 사용자 판정 축을 숫자로(점수 아님). 위치·화려함·타격감·박자·카메라.
    public class KeyAxes
    {
        public int index; public float wall; public string role;
        /// 위치: 맞는 장 이펙트 무게중심–화면 접촉점 거리(화면 높이 대비 %, 모르면 −1). 헛침 거리(m, 모르면 −1).
        public float place = -1f, whiffBlade = -1f, whiffFx = -1f;
        /// 화려함: 창 안 이펙트 면적·밝기 최댓값, 색 수(창 안 최댓값).
        public float area, luma; public int hues;
        /// 타격감: 멈춤 길이(초), 키에서 맞는 장 섬광·소리 시작·흔들림 시작이 몇 장 어긋나는지(없으면 null), 흔들림 세기.
        public float stop, shakeAmp; public int punchFlash; public int? punchSound, punchShake;
        /// 피어남: 창 최댓값이 키 뒤 몇 장.
        public int bloom;
    }

    public class PreFinisher { public int key = -1; public float seconds, luma; public int cues; }
    public class CamSeg { public float from, to, move, turn, fov; }

    public class AxesReport
    {
        public List<KeyAxes> keys = new List<KeyAxes>();
        /// 박자: 키 간격(초), 키마다 면적·밝기(오름), 마무리 앞 쉼(마무리 키 = 첫 finisher, 없으면 마지막 키).
        public List<float> gaps = new List<float>(), riseArea = new List<float>(), riseLuma = new List<float>();
        public PreFinisher preFinisher = new PreFinisher();
        /// 카메라: 키로 나눈 구간마다 움직인 양(m, 도, FOV 도).
        public List<CamSeg> cam = new List<CamSeg>();
        public string summary;
    }

    public static class ShotAxes
    {
        const float Fps = 60f, Near = 0.25f;

        public static AxesReport Compute(IList<FrameStat> frames, IList<ShotKey> keys, IList<KeyPeak> peaks, IList<SeqCue> cues, IList<SeqShake> shakes, IList<CamSample> cam, float aspect, ShotLimits lim = null)
        {
            lim = lim ?? new ShotLimits();
            var a = new AxesReport();
            var fr = frames.OrderBy(f => f.wall).ToList();
            cues = cues ?? new List<SeqCue>(); shakes = shakes ?? new List<SeqShake>(); cam = cam ?? new List<CamSample>();
            for (int k = 0; keys != null && k < keys.Count; k++)
            {
                var key = keys[k]; var P = k < peaks.Count ? peaks[k] : new KeyPeak();
                var x = new KeyAxes { index = k, wall = key.wall, role = key.role, whiffBlade = key.bladeGap, whiffFx = key.fxGap, stop = key.stop,
                    area = P.area, luma = P.maxLuma, hues = P.win.Count > 0 ? P.win.Max(f => f.hues) : 0, bloom = P.bloom };
                if (P.contact != null && P.contact.cx >= 0f && key.contact.x >= 0f)
                    x.place = Mathf.Sqrt(Sq((P.contact.cx - key.contact.x) * aspect) + Sq(P.contact.cy - key.contact.y)) * 100f;
                x.punchFlash = P.contact != null ? Mathf.RoundToInt((P.contact.wall - key.wall) * Fps) : 0;
                var cue = cues.Where(c => c.kind != "clash" && Mathf.Abs(c.wall - key.wall) <= Near).OrderBy(c => Mathf.Abs(c.wall - key.wall)).Select(c => (SeqCue?)c).FirstOrDefault();
                if (cue != null) x.punchSound = Mathf.RoundToInt((cue.Value.wall - key.wall) * Fps);
                var sh = shakes.Where(s => Mathf.Abs(s.wall - key.wall) <= Near).OrderBy(s => Mathf.Abs(s.wall - key.wall)).FirstOrDefault();
                if (sh != null) { x.punchShake = Mathf.RoundToInt((sh.wall - key.wall) * Fps); x.shakeAmp = sh.amp; }
                a.keys.Add(x);
                a.riseArea.Add(P.area); a.riseLuma.Add(P.maxLuma);
                if (k > 0) a.gaps.Add((float)System.Math.Round(key.wall - keys[k - 1].wall, 4));
            }

            if (keys != null && keys.Count > 0)
            {
                int fi = keys.ToList().FindIndex(k => k.role == "finisher");
                if (fi < 0) fi = keys.Count - 1;
                float K = keys[fi].wall, from = K - Near, to = K - 2f / Fps;
                float start = fi > 0 ? keys[fi - 1].wall + keys[fi - 1].stop : fr.Count > 0 ? fr[0].wall : 0f;
                var quiet = fr.Where(f => f.wall >= from && f.wall <= to).ToList();
                float top = fi < peaks.Count ? peaks[fi].maxLuma : 0f;
                a.preFinisher = new PreFinisher { key = fi, seconds = Mathf.Max(0f, K - start),
                    luma = quiet.Count > 0 && top > 1e-5f ? quiet.Average(f => f.fxLuma) / top : 0f,
                    cues = cues.Count(c => c.wall >= from && c.wall <= to) };
            }

            if (cam.Count > 0)
            {
                var cs = cam.OrderBy(c => c.wall).ToList();
                var cuts = new List<float> { cs[0].wall };
                if (keys != null) cuts.AddRange(keys.Select(k => k.wall).Where(w => w > cs[0].wall && w < cs[cs.Count - 1].wall));
                cuts.Add(cs[cs.Count - 1].wall);
                for (int i = 0; i + 1 < cuts.Count; i++) a.cam.Add(new CamSeg { from = cuts[i], to = cuts[i + 1] });
                for (int i = 0; i + 1 < cs.Count; i++)
                {
                    // 이웃한 두 장 사이 움직임은 앞 장이 든 구간으로
                    var seg = a.cam.LastOrDefault(s => cs[i].wall >= s.from - 1e-4f) ?? a.cam[0];
                    seg.move += (cs[i + 1].pos - cs[i].pos).magnitude;
                    seg.turn += Quaternion.Angle(cs[i].rot, cs[i + 1].rot);
                    seg.fov += Mathf.Abs(cs[i + 1].fov - cs[i].fov);
                }
            }

            int n = a.keys.Count, whiff = a.keys.Count(x => x.whiffBlade > lim.whiffBlade || x.whiffFx > lim.whiffFx);
            var places = a.keys.Where(x => x.place >= 0f).Select(x => x.place).ToList();
            int unmeasured = a.keys.Count(x => x.whiffBlade < 0f && x.whiffFx < 0f); // 칼선도 fx 거리도 못 잰 키(target 없음·먼 키에 fx 없음)
            a.summary = $"축 — 헛침 {whiff}/{n}{(unmeasured > 0 ? $"(못 잼 {unmeasured})" : "")} · 위치 {(places.Count > 0 ? $"평균 {places.Average():0}%" : "모름")}" +
                        $" · 면적 {(n > 0 ? $"{a.keys.Min(x => x.area):P0}~{a.keys.Max(x => x.area):P0}" : "-")}" +
                        $" · 간격 {(a.gaps.Count > 0 ? string.Join("/", a.gaps.Select(g => g.ToString("0.00"))) + "초" : "-")}" +
                        $" · 마무리 앞 쉼 {a.preFinisher.seconds:0.00}초" +
                        $" · 카메라 {a.cam.Sum(c => c.move):0.0} m {a.cam.Sum(c => c.turn):0}°";
            return a;
        }

        static float Sq(float v) => v * v;
    }
}
