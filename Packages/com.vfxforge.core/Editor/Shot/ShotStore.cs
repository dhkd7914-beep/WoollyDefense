using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace VfxForge.Editor.Shot
{
    /// 찍은 판 하나의 영수증: 무엇으로(대본·조립표 해시) 찍었고 무엇이 나왔나(잰 값, 걸린 시간).
    public class ShotReceipt
    {
        public int version;
        public string inputHash;
        public SortedDictionary<string,string> dependencies;
        public Dictionary<string,string> products;
        public int width, height, fps;
        public string scene, sceneHash, when;
        public Dictionary<string, string> recipeHashes = new Dictionary<string, string>();
        /// "recipe:<이름>"·"look:<이름>" → 내용 해시(ShotRunner.SceneBake.sources)
        public Dictionary<string, string> sources = new Dictionary<string, string>();
        public Dictionary<string, double> stepsMs = new Dictionary<string, double>();
        public object metrics;
        public double ms;
    }

    /// 찍은 판 폴더: <root>/<장면>/<NNN>. 덮어쓰지 않고 다음 번호를 만든다.
    public static class ShotStore
    {
        public const string DefaultRoot = "Logs/VfxForge/shots";

        public static string Next(string root, string scene)
        {
            var dir = Path.Combine(root, scene);
            Directory.CreateDirectory(dir);
            int max = Directory.GetDirectories(dir).Select(Path.GetFileName)
                .Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var k) ? k : 0).DefaultIfEmpty(0).Max();
            for (int k = max + 1; ; k++)
            {
                var d = Path.Combine(dir, k.ToString("000", CultureInfo.InvariantCulture));
                if (Directory.Exists(d)) continue;
                Directory.CreateDirectory(d);
                return d;
            }
        }

        /// 가장 최근 판 폴더(없으면 null).
        public static string Latest(string root, string scene)
        {
            var dir = Path.Combine(root, scene);
            if (!Directory.Exists(dir)) return null;
            return Directory.GetDirectories(dir)
                .Select(d => (d, k: int.TryParse(Path.GetFileName(d), NumberStyles.None, CultureInfo.InvariantCulture, out var k) ? k : -1))
                .Where(x => x.k >= 0).OrderByDescending(x => x.k).Select(x => x.d).FirstOrDefault();
        }

        public static void WriteReceipt(string dir, ShotReceipt r)
        {
            if (string.IsNullOrEmpty(r.when)) r.when = System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(dir, "receipt.json"), JsonConvert.SerializeObject(r, Formatting.Indented));
        }

        /// 펼친 조립표(또는 모습) JSON의 내용 해시. 찍은 판과 승인할 파일이 같은지 견줄 때 쓴다.
        public static string SourceHash(Newtonsoft.Json.Linq.JToken json) => Hash(json?.ToString(Newtonsoft.Json.Formatting.None));

        public static string Hash(string text)
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return string.Concat(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text ?? "")).Take(8).Select(b => b.ToString("x2")));
        }
    }

    /// 한 장의 잰 값. 이펙트를 켠 장과 끈 장을 견줘서 낸다(ShotStats.Measure).
    public class FrameStat
    {
        public float scene, wall;
        public bool stopped;
        /// fxLuma: 이펙트가 더한 빛(켠 장 − 끈 장 밝기, 0 아래는 0)의 화면 평균. fxArea: 이펙트가 바꾼 픽셀 비율.
        /// blowout: 바뀐 픽셀 중 하얗게 탄(밝기 ≥ 0.98) 비율. edgeCut: 화면 가장자리 2픽셀 띠 중 이펙트가 닿은 비율(화면 밖으로 잘림).
        /// occlusion: 캐릭터 실루엣 중 이펙트가 덮은 비율(실루엣을 안 쟀으면 −1). screenLuma: 켠 장 화면 평균 밝기(깜빡임).
        public float fxLuma, fxArea, blowout, edgeCut, occlusion = -1f, screenLuma;
        /// 이펙트가 바꾼 픽셀의 무게중심(0~1, 세로는 아래부터, 없으면 −1)과 색 수(채도 있는 픽셀이 10 % 넘게 든 30° 색상 칸 수).
        public float cx = -1f, cy = -1f;
        public int hues;
    }

    public static class ShotStats
    {
        public const int EdgeBand = 2;
        const float Diff = 0.02f;

        public static float Luma(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;

        /// on: 이펙트를 켠 장, off: 끈 장, silhouette: 캐릭터 픽셀(null이면 가림을 안 잼). 픽셀 순서는 Texture2D.GetPixels32(아래 줄부터).
        public static FrameStat Measure(Color32[] on, Color32[] off, bool[] silhouette, int w, int h)
        {
            var s = new FrameStat();
            int n = Mathf.Min(on.Length, off.Length), lim = Mathf.RoundToInt(Diff * 255f);
            int changed = 0, blow = 0, band = 0, bandHit = 0, sil = 0, silHit = 0, sat = 0;
            double light = 0, screen = 0, sx = 0, sy = 0;
            var bins = new int[12];
            for (int i = 0; i < n; i++)
            {
                var a = on[i]; var b = off[i];
                float la = Luma(a);
                screen += la;
                bool ch = Mathf.Abs(a.r - b.r) > lim || Mathf.Abs(a.g - b.g) > lim || Mathf.Abs(a.b - b.b) > lim;
                int x = i % w, y = i / w;
                bool inBand = x < EdgeBand || y < EdgeBand || x >= w - EdgeBand || y >= h - EdgeBand;
                if (inBand) band++;
                bool inSil = silhouette != null && i < silhouette.Length && silhouette[i];
                if (inSil) sil++;
                if (!ch) continue;
                changed++;
                sx += (x + 0.5) / w; sy += (y + 0.5) / h;
                light += Mathf.Max(0f, la - Luma(b));
                Color.RGBToHSV(a, out float hu, out float sa, out float va);
                if (sa >= 0.25f && va >= 0.15f) { bins[Mathf.Min(11, (int)(hu * 12f))]++; sat++; }
                if (la >= 0.98f) blow++;
                if (inBand) bandHit++;
                if (inSil) silHit++;
            }
            if (n == 0) return s;
            s.fxArea = changed / (float)n;
            s.fxLuma = (float)(light / n);
            s.blowout = changed > 0 ? blow / (float)changed : 0f;
            s.edgeCut = band > 0 ? bandHit / (float)band : 0f;
            s.occlusion = silhouette == null ? -1f : sil > 0 ? silHit / (float)sil : 0f;
            s.screenLuma = (float)(screen / n);
            if (changed > 0) { s.cx = (float)(sx / changed); s.cy = (float)(sy / changed); }
            s.hues = sat == 0 ? 0 : bins.Count(c => c >= 0.1f * sat);
            return s;
        }
    }
}
