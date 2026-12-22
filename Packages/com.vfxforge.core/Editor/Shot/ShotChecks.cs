using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Shot
{
    /// 점검 기준. 모두 [추정] 출발값(승인 3건이 모이면 다시 본다, kb/rules.md).
    public class ShotLimits
    {
        /// 키 시각 둘레에서 볼 구간(초): [키 + before, 키 + after].
        public float before = -0.3f, after = 0.6f;
        /// 정점은 키 ± peakFrames장 안.
        public int peakFrames = 2;
        /// 가장 밝은 순간(정점 밝기의 flashLevel 이상)이 이어지는 장 수.
        public int flashMin = 1, flashMax = 3;
        public float flashLevel = 0.9f;
        /// 정점 ±2장 밖에서 하얗게 탄 비율 상한.
        public float blowout = 0.02f;
        /// 마지막 장에 남은 이펙트 면적 상한.
        public float exitArea = 0.002f;
        /// 화면 밝기가 이만큼 넘게 오르내림을 바꾸는 횟수(초당) 상한.
        public float flickerStep = 0.06f, flickerPerSec = 3f;
        /// 가장자리 띠에 닿은 비율 상한(화면 밖으로 잘림).
        public float edgeCut = 0.05f;
        /// 정점 ±occlusionGuard장 밖에서 캐릭터를 덮는 비율 상한.
        public float occlusion = 0.3f;
        public int occlusionGuard = 6;
        /// 맞는 장(키 ±peakFrames장) 섬광이 창 최댓값의 이 비율 이상이면 통과(뒤에 더 커지는 겹은 피어남).
        public float contactRatio = 0.6f;
        /// 창은 앞 키 멈춤 끝 + 이 장부터, 다음 키 − 이 장까지.
        public int keyGap = 2;
        /// finisher 키의 가림 상한.
        public float finisherOcclusion = 0.65f;
        /// 화면 평균 밝기가 whiteLuma 이상인 장이 whiteoutMax장 이하로 이어지면 하얀 화면(맞음 섬광)으로 보고 밝음·가림·잘림·깜빡임을 안 본다.
        public float whiteLuma = 0.85f;
        public int whiteoutMax = 3;
        /// 초라함: 키 창의 이펙트 면적 최댓값이 역할별 이 값 미만.
        public float underLight = 0.03f, underHeavy = 0.07f, underFinisher = 0.16f;
        /// 헛침: 칼선–몸통, fx 원점–몸통 거리(m).
        public float whiffBlade = 0.75f, whiffFx = 0.85f;

        /// 소리(키 셋 이상일 때): 마무리 여유(LU) 아래면 sound_margin, 마무리 앞 100 ms가 정점보다 이만큼(dB) 작지 않으면 sound_gap.
        public float soundMargin = 4f, soundGap = -30f;
        /// 뜬 몸: 공중 동작이 아닌데 가장 낮은 뼈가 floatHeight(m) 넘게 floatTime(장면 초) 넘게 떠 있으면 float.
        public float floatHeight = 0.25f, floatTime = 1.0f;
        /// 발 미끄럼: 반복 동작 구간에서 몸이 slideMove(m/s) 넘게 옮겨질 때 디딤발이 slideSpeed(m/s) 넘게 slideTime(장면 초) 넘게 미끄러지면 foot_slide.
        public float slideSpeed = 0.25f, slideTime = 0.5f, slideMove = 0.2f;
        /// 튀는 돌기: 몸(골반)이 snapTime(장면 초) 안에 snapDeg(도) 넘게, 초당 snapSpeed(도) 넘는 빠르기로 돌면 snap
        /// (시험 04: 원본 연속기가 두 장 0.033초에 65°, 초당 약 2000°. 회전 베기는 초당 1000° 안팎).
        public float snapDeg = 40f, snapTime = 0.067f, snapSpeed = 1500f;
        /// 대본 이동 끌림: 대본 moves(by·face)가 몸을 옮기거나 돌리는 동안 디딘 발이 끌린 거리 합이 이보다 길면 move_drag(m).
        public float dragDist = 0.25f;
        public float Under(string role) => role == "finisher" ? underFinisher : role == "heavy" ? underHeavy : underLight;
    }

    /// 키 하나: 멈춤 시작 벽시각, 멈춤 길이(벽 초), 역할(light|heavy|finisher), 멈춤 첫 장에 잰 헛침 거리(m, 모르면 −1), 화면 접촉점(0~1, 아래부터).
    public class ShotKey
    {
        public float wall, stop;
        public string role = "light";
        public float bladeGap = -1f, fxGap = -1f;
        public Vector2 contact = new Vector2(-1f, -1f);
    }

    /// 키 창에서 잰 것: 창, 맞는 장(키 ±peakFrames장) 최대 밝기와 그 장, 창 최댓값과 그 장, 피어남(창 최댓값이 키 뒤 몇 장), 창 면적 최댓값.
    public class KeyPeak
    {
        public float lo, hi, contactLuma, maxLuma, area;
        public int bloom;
        public FrameStat peak, contact;
        public List<FrameStat> win = new List<FrameStat>();
    }

    public class ShotFinding
    {
        public string check, message;
        /// 몇 번째 키(히트스톱)인지. 화면 전체 점검은 −1.
        public int keyIndex = -1;
        public float value, limit, wall, scene;
        /// 헛침(whiff)일 때 칼선·맞음 fx가 맞는 몸통에서 떨어진 거리(m, 못 쟀으면 −1). 고칠 제안이 칼 문제인지 fx 자리 문제인지 가른다.
        public float bladeGap = -1f, fxGap = -1f;
        /// 틀림(누가 봐도 잘못: 헛침·허공 베기·뜬 몸·발 미끄럼·튀는 돌기·끌림·적은 의도와 어긋난 문양·이펙트 없음·빠진 소리 파일·소리 못 만듦). 나머지는 취향 의견(가림·밝기·섬광 길이 …).
        public bool error => ShotChecks.Errors.Contains(check);
    }

    /// 찍은 장들의 잰 값(FrameStat)을 키(히트스톱 시작 벽시간)마다 본다.
    /// contact: 맞는 장(키 ±2장)에 창 최댓값 0.6 이상 섬광이 있다(뒤에 더 커지는 겹은 피어남 — 경고 아님). flash: 가장 밝은 순간 1~3장.
    /// blowout: 정점 밖 하얗게 탐. exit: 끝 장에 남음. flicker: 화면 밝기 깜빡임. edge: 화면 밖으로 잘림. occlusion: 유예 밖에서 캐릭터를 덮음.
    /// underwhelming: 역할에 비해 작음. whiff: 칼선·fx가 맞는 몸통에서 멂. nokey: 볼 키가 없음. nofx: 키 둘레에 이펙트 빛이 없음.
    /// 키 창은 before~after이되 앞 키 멈춤 끝 + 2장부터, 다음 키 2장 앞까지(연타). 3장 이하 하얀 화면은 밝음·가림·잘림·깜빡임에서 뺀다.
    public static class ShotChecks
    {
        /// 틀림으로 보는 검사. 시험 05: 취향 숫자까지 맞추느라 효과를 줄여 점수가 내려갔다 → 결과에는 틀림만 앞에 낸다.
        public static readonly HashSet<string> Errors = new HashSet<string> { "whiff", "air_swing", "float", "foot_slide", "snap", "move_drag", "center_off", "nofx", "sound_missing_wav", "sound_failed", "cast_hand" };

        /// 허공 베기: 묶음 이펙트를 띄운 베기의 칼선이 상대 몸통에서 whiffBlade(m) 넘게 떨어졌다. 키 멈춤 장만 보는 whiff가 못 본다(시험 04).
        public static List<ShotFinding> AirSwings(IList<SeqSwing> swings, ShotLimits lim)
        {
            var o = new List<ShotFinding>();
            if (swings == null) return o;
            foreach (var s in swings.OrderBy(x => x.scene))
                if (s.gap > lim.whiffBlade)
                    o.Add(new ShotFinding { check = "air_swing", value = s.gap, limit = lim.whiffBlade, scene = s.scene, wall = s.wall,
                        message = $"'{s.actor}' {s.scene:0.00}초 베기(동작 '{s.clip}')가 상대 몸통에서 {s.gap:0.00} m 떨어진 허공을 벤다({lim.whiffBlade} m까지). " +
                                  "묶음 호가 상대 없는 데 그려진다 → 상대를 그 베기 길에 세우거나(자리·face), 그 베기를 뺀다(to·from)" });
            return o;
        }

        /// sfx.py 재기(<wav>.json)에서 소리 경고. 빠진 소리 파일(sound_missing_wav, 틀림)은 늘 본다.
        /// 마무리 크기 비교(margin·gap·묻힌 heavy)는 키가 셋 이상이고 잰 값이 있을 때만.
        public static List<ShotFinding> Sound(Newtonsoft.Json.Linq.JObject m, int keyCount, ShotLimits lim)
        {
            var o = new List<ShotFinding>();
            if (m == null) return o;
            if (m["missingWavs"] is Newtonsoft.Json.Linq.JArray mw && mw.Count > 0)
                o.Add(new ShotFinding { check = "sound_missing_wav", value = mw.Count, limit = 0f,
                    message = $"소리 파일 {mw.Count}개가 없어 소리 없이 섞였다: {string.Join(", ", mw.Take(3))} → 대본·묶음의 sound 경로를 있는 파일로 고친다" });
            if (keyCount < 3) return o;
            float? margin = m["finisherMarginLU"]?.Type == Newtonsoft.Json.Linq.JTokenType.Float || m["finisherMarginLU"]?.Type == Newtonsoft.Json.Linq.JTokenType.Integer ? (float?)m["finisherMarginLU"] : null;
            float? gap = m["preFinisherGapDb"]?.Type == Newtonsoft.Json.Linq.JTokenType.Float || m["preFinisherGapDb"]?.Type == Newtonsoft.Json.Linq.JTokenType.Integer ? (float?)m["preFinisherGapDb"] : null;
            if (margin < lim.soundMargin)
                o.Add(new ShotFinding { check = "sound_margin", value = margin.Value, limit = lim.soundMargin,
                    message = $"마무리 순간 크기가 앞 타보다 {margin.Value:0.0} LU만 크다(+{lim.soundMargin:0} LU 넘게). 마무리 큐 gain을 올리거나 s_finisher를 쓰고, 앞 타 gain을 내린다" });
            if (gap > lim.soundGap)
                o.Add(new ShotFinding { check = "sound_gap", value = gap.Value, limit = lim.soundGap,
                    message = $"마무리 앞 100 ms가 마무리 정점보다 {-gap.Value:0} dB만 작다({-lim.soundGap:0} dB 넘게 조용해야). 마무리 키에 role finisher를 달거나 그 앞 큐를 0.15초 비운다" });
            if (m["quietHeavyKeys"] is Newtonsoft.Json.Linq.JArray qh)
                foreach (var item in qh)
                    if (item is Newtonsoft.Json.Linq.JObject qo && qo["deltaToFinisher"] != null && qo["t"] != null)
                        o.Add(new ShotFinding { check = "sound_buried_heavy", value = (float)qo["deltaToFinisher"], limit = 12f, wall = (float)qo["t"],
                            message = $"{(float)qo["t"]:0.00}초 heavy 타격/폭발음이 마무리보다 {(float)qo["deltaToFinisher"]:0.0} LU 낮아 묻힐 수 있다(권장: 12 LU 이내로 gain 상향 또는 앞 키 쉼 조정)" });
            return o;
        }

        const float Fps = 60f;

        /// 옛 꼴: 키 벽시각만(역할 light, 멈춤 0).
        public static List<ShotFinding> Run(IList<FrameStat> frames, IList<float> keyWalls, ShotLimits lim) =>
            Run(frames, keyWalls?.Select(w => new ShotKey { wall = w }).ToList(), lim);

        public static List<KeyPeak> Peaks(IList<FrameStat> frames, IList<ShotKey> keys, ShotLimits lim)
        {
            var fr = frames.OrderBy(f => f.wall).ToList();
            var o = new List<KeyPeak>();
            if (keys == null) return o;
            float gap = lim.keyGap / Fps, near = (lim.peakFrames + 0.5f) / Fps;
            for (int k = 0; k < keys.Count; k++)
            {
                float K = keys[k].wall, lo = K + lim.before, hi = K + lim.after;
                foreach (var other in keys)
                {
                    if (other.wall < K - 1e-4f) lo = Mathf.Max(lo, other.wall + other.stop + gap);
                    else if (other.wall > K + 1e-4f) hi = Mathf.Min(hi, other.wall - gap);
                }
                lo = Mathf.Min(lo, K); hi = Mathf.Max(hi, K + near);
                var P = new KeyPeak { lo = lo, hi = hi };
                P.win = fr.Where(f => f.wall >= lo - 1e-4f && f.wall <= hi + 1e-4f).ToList();
                if (P.win.Count > 0)
                {
                    P.peak = P.win.OrderByDescending(f => f.fxLuma).ThenBy(f => f.wall).First();
                    P.maxLuma = P.peak.fxLuma;
                    P.contact = P.win.Where(f => Mathf.Abs(f.wall - K) <= near).OrderByDescending(f => f.fxLuma).ThenBy(f => Mathf.Abs(f.wall - K)).FirstOrDefault();
                    P.contactLuma = P.contact?.fxLuma ?? 0f;
                    P.bloom = Mathf.RoundToInt((P.peak.wall - K) * Fps);
                    P.area = P.win.Max(f => f.fxArea);
                }
                o.Add(P);
            }
            return o;
        }

        public static List<ShotFinding> Run(IList<FrameStat> frames, IList<ShotKey> keys, ShotLimits lim)
        {
            var o = new List<ShotFinding>();
            var fr = frames.OrderBy(f => f.wall).ToList();
            if (fr.Count == 0) return o;
            if (keys == null || keys.Count == 0)
                o.Add(new ShotFinding { check = "nokey", message = "기준 시각(히트스톱·대본 fx)이 없어 맞는 장·섬광·가림은 재지 않았다 → 대본에 hitstop이나 fx를 넣는다" });
            var white = ShortWhite(fr, lim);
            var peaks = Peaks(fr, keys, lim);

            for (int k = 0; keys != null && k < keys.Count; k++)
            {
                var key = keys[k]; float K = key.wall; var P = peaks[k]; var win = P.win;
                if (win.Count == 0) continue;
                float scene = fr.OrderBy(f => Mathf.Abs(f.wall - K)).First().scene;
                if (P.maxLuma <= 1e-5f)
                {
                    o.Add(new ShotFinding { check = "nofx", keyIndex = k, wall = K, scene = scene,
                        message = $"키 {k}({K:0.###}초) 둘레에 이펙트 빛이 없다 → 대본 fx의 at·recipe·variant와 '프리팹 없음' 경고를 본다" });
                    continue;
                }
                var peak = P.peak;
                if (P.contactLuma < lim.contactRatio * P.maxLuma)
                {
                    int off = P.bloom;
                    o.Add(new ShotFinding { check = "contact", keyIndex = k, value = off, limit = lim.peakFrames, wall = peak.wall, scene = scene,
                        message = $"키 {k}({K:0.###}초) 맞는 장(±{lim.peakFrames}장) 섬광이 창 최댓값의 {P.contactLuma / P.maxLuma:P0}뿐이다(가장 밝은 장이 {Mathf.Abs(off)}장 {(off > 0 ? "늦다" : "이르다")}) → 맞는 순간 섬광·심을 밝게 하거나 fx 시각을 맞춘다" });
                }

                // flash: 정점 둘레로 이어지는 밝은 장 수(빈틈 없는 장만)
                {
                    int at = win.IndexOf(peak), n = 1;
                    for (int i = at - 1; i >= 0 && Near(win[i], win[i + 1]) && win[i].fxLuma >= lim.flashLevel * peak.fxLuma; i--) n++;
                    for (int i = at + 1; i < win.Count && Near(win[i - 1], win[i]) && win[i].fxLuma >= lim.flashLevel * peak.fxLuma; i++) n++;
                    if (n < lim.flashMin || n > lim.flashMax)
                        o.Add(new ShotFinding { check = "flash", keyIndex = k, value = n, limit = lim.flashMax, wall = peak.wall, scene = scene,
                            message = $"키 {k}의 가장 밝은 순간이 {n}장 간다({lim.flashMin}~{lim.flashMax}장) → 섬광·심 겹 fade를 줄인다" });
                }

                float pf = (lim.peakFrames + 0.5f) / Fps;
                var burnt = win.Where(f => !white.Contains(f) && Mathf.Abs(f.wall - peak.wall) > pf && Mathf.Abs(f.wall - K) > pf).OrderByDescending(f => f.blowout).FirstOrDefault();
                if (burnt != null && burnt.blowout > lim.blowout)
                    o.Add(new ShotFinding { check = "blowout", keyIndex = k, value = burnt.blowout, limit = lim.blowout, wall = burnt.wall, scene = scene,
                        message = $"키 {k} 정점 밖({burnt.wall:0.###}초)에서 이펙트의 {burnt.blowout:P0}가 하얗게 탔다 → 더하기 겹 밝기를 낮추거나 밑겹을 받친다" });

                float guard = (Guard(key, lim) + 0.5f) / Fps, occLim = key.role == "finisher" ? lim.finisherOcclusion : lim.occlusion;
                var cover = win.Where(f => f.occlusion >= 0f && !white.Contains(f) && Mathf.Abs(f.wall - peak.wall) > guard && Mathf.Abs(f.wall - K) > guard)
                    .OrderByDescending(f => f.occlusion).FirstOrDefault();
                if (cover != null && cover.occlusion > occLim)
                    o.Add(new ShotFinding { check = "occlusion", keyIndex = k, value = cover.occlusion, limit = occLim, wall = cover.wall, scene = scene,
                        message = $"키 {k} 유예 밖({cover.wall:0.###}초)에서 캐릭터의 {cover.occlusion:P0}를 이펙트가 덮는다({occLim:P0}까지) → 자리(offset)를 옮기거나 더 빨리 걷는다(크기는 줄이지 않는다)" });

                float under = lim.Under(key.role);
                if (P.area < under)
                    o.Add(new ShotFinding { check = "underwhelming", keyIndex = k, value = P.area, limit = under, wall = K, scene = scene,
                        message = $"키 {k}({key.role}) 이펙트가 화면의 {P.area:P1}까지만 덮는다({key.role}는 {under:P0} 이상) → 크기·겹·파편을 키운다" });

                bool bw = key.bladeGap > lim.whiffBlade, fw = key.fxGap > lim.whiffFx;
                if (bw || fw)
                    o.Add(new ShotFinding { check = "whiff", keyIndex = k, value = bw ? key.bladeGap : key.fxGap, limit = bw ? lim.whiffBlade : lim.whiffFx, wall = K, scene = scene,
                        bladeGap = key.bladeGap, fxGap = key.fxGap,
                        message = $"키 {k} 헛침: {(bw ? $"칼선이 맞는 몸통에서 {key.bladeGap:0.00} m({lim.whiffBlade} m까지)" : "")}{(bw && fw ? ", " : "")}{(fw ? $"맞음 fx가 몸통에서 {key.fxGap:0.00} m({lim.whiffFx} m까지)" : "")} → 상대 자리·moves to·트랙 hit을 고치고 fx where는 contact.때린.맞는으로" });
            }

            var last = fr[fr.Count - 1];
            if (last.fxArea > lim.exitArea)
                o.Add(new ShotFinding { check = "exit", value = last.fxArea, limit = lim.exitArea, wall = last.wall, scene = last.scene,
                    message = $"끝 장({last.wall:0.###}초)에 이펙트가 화면의 {last.fxArea:P1} 남았다 → 겹 fade를 줄이거나 장면 length를 늘린다" });

            // flicker: 빈틈 없는 이웃 장 사이 큰 오르내림의 방향이 바뀐 횟수(짧은 하얀 화면은 빈틈으로 본다)
            int flips = 0, lastSign = 0;
            for (int i = 1; i < fr.Count; i++)
            {
                if (!Near(fr[i - 1], fr[i]) || white.Contains(fr[i]) || white.Contains(fr[i - 1])) { lastSign = 0; continue; }
                float d = fr[i].screenLuma - fr[i - 1].screenLuma;
                if (Mathf.Abs(d) < lim.flickerStep) continue;
                int sg = d > 0 ? 1 : -1;
                if (lastSign != 0 && sg != lastSign) flips++;
                lastSign = sg;
            }
            float span = Mathf.Max(1f / Fps, last.wall - fr[0].wall);
            if (flips / span > lim.flickerPerSec)
                o.Add(new ShotFinding { check = "flicker", value = flips / span, limit = lim.flickerPerSec, wall = fr[0].wall, scene = fr[0].scene,
                    message = $"화면 밝기가 초당 {flips / span:0.#}번 오르내린다({lim.flickerPerSec}번까지) → 번쩍임 겹을 줄이거나 간격을 벌린다" });

            // edge: finisher 키는 유예 안 잘림을 안 본다(화면을 채우는 마무리)
            var free = new List<(float a, float b)>();
            for (int k = 0; keys != null && k < keys.Count; k++)
                if (keys[k].role == "finisher")
                {
                    float g = (Guard(keys[k], lim) + 0.5f) / Fps, pw = peaks[k].peak?.wall ?? keys[k].wall;
                    free.Add((Mathf.Min(keys[k].wall, pw) - g, Mathf.Max(keys[k].wall, pw) + g));
                }
            var edge = fr.Where(f => !white.Contains(f) && !free.Any(x => f.wall >= x.a && f.wall <= x.b)).OrderByDescending(f => f.edgeCut).FirstOrDefault();
            if (edge != null && edge.edgeCut > lim.edgeCut)
                o.Add(new ShotFinding { check = "edge", value = edge.edgeCut, limit = lim.edgeCut, wall = edge.wall, scene = edge.scene,
                    message = $"{edge.wall:0.###}초에 이펙트가 화면 가장자리의 {edge.edgeCut:P0}에 닿아 잘린다 → 카메라 구도(거리·FOV·target)를 본다(크기는 줄이지 않는다)" });
            return o;
        }

        /// 가림 유예(장): max(기본, 멈춤 장 수 + 6).
        static int Guard(ShotKey key, ShotLimits lim) => Mathf.Max(lim.occlusionGuard, Mathf.RoundToInt(key.stop * Fps) + 6);

        /// whiteoutMax장 이하로 이어진 하얀 화면 장들.
        static HashSet<FrameStat> ShortWhite(List<FrameStat> fr, ShotLimits lim)
        {
            var o = new HashSet<FrameStat>();
            for (int i = 0; i < fr.Count;)
            {
                if (fr[i].screenLuma < lim.whiteLuma) { i++; continue; }
                int j = i;
                while (j + 1 < fr.Count && fr[j + 1].screenLuma >= lim.whiteLuma && Near(fr[j], fr[j + 1])) j++;
                if (j - i + 1 <= lim.whiteoutMax) for (int q = i; q <= j; q++) o.Add(fr[q]);
                i = j + 1;
            }
            return o;
        }

        static bool Near(FrameStat a, FrameStat b) => Mathf.Abs(b.wall - a.wall) <= 1.5f / Fps;
    }
}
