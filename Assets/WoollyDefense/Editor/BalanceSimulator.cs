using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.EditorTools
{
    /// <summary>
    /// 밸런스 시뮬레이션 — 스테이지 × 영웅 × 성장 단계마다 자동 런을 여러 번 돌려 승률 · 평균 생존 일수를 CSV 로 남긴다.
    /// 전투 기획서의 '다음 단계: 아군 DPS 곡선 vs 목표(필요 DPS × 1.5)' 검증용.
    /// </summary>
    public static class BalanceSimulator
    {
        public const int Seeds = 12;

        // 신규 프로필, 우편 수령과 추가 성장 없이 같은 난수로 비교한다. 출시 후 제안 목표 70~80%.
        public static void RunStarterBatch()
        {
            DB.Load();
            bool save = Outgame.SaveEnabled;
            Outgame.SaveEnabled = false;
            try
            {
                Outgame.UseProfile(Outgame.NewProfile());
                var stage = DB.Stages["S_01"];
                bool sweep = System.Environment.GetCommandLineArgs().Contains("-starterSweep");
                int n = sweep ? 80 : 200;
                var last = DB.StageDay(stage.Key, stage.TotalDays);
                int hp = last.HpMag, atk = last.AtkMag;
                var rows = new StringBuilder("시드,이어하기,승리,도달일,패인,전투초\n");
                foreach (float scale in sweep ? new[] { .95f, .90f, .85f, .80f, .75f } : new[] { 1f })
                foreach (bool revive in sweep ? new[] { false } : new[] { false, true })
                {
                    last.HpMag = Mathf.RoundToInt(hp * scale);
                    last.AtkMag = Mathf.RoundToInt(atk * scale);
                    int wins = 0;
                    for (int i = 1; i <= n; i++)
                    {
                        var rep = AutoPlayer.Play(stage, Outgame.BuildLoadout(), 1000 + i, revive);
                        if (rep.Result == null) throw new System.InvalidOperationException($"진행 멈춤 {i}");
                        if (rep.Result.Victory) wins++;
                        rows.AppendLine($"{1000+i},{revive},{rep.Result.Victory},{rep.ReachedDay},{rep.Result.Cause},{rep.BattleSec:F1}");
                    }
                    Debug.Log($"[Starter] 최종일 {scale} 이어하기 {revive} · 승리 {wins}/{n}");
                }
                last.HpMag = hp;
                last.AtkMag = atk;
                if (!sweep) File.WriteAllText("StarterReport.csv", rows.ToString(), new UTF8Encoding(true));
            }
            finally { Outgame.SaveEnabled = save; }
        }

        public class Preset
        {
            public string Name;
            public int HeroLevel, Awaken, TrainAtk, TrainHp, TrainCrit, MinionLevel, AccountLevel = 1;
            public string[] Equips = new string[0];
        }

        public static readonly Preset[] Presets =
        {
            new Preset { Name = "신규 (성장 없음)", HeroLevel = 1, MinionLevel = 1, AccountLevel = 1 },
            new Preset { Name = "초반 (Lv10 · 훈련 10 · 램 Lv5 · 지휘관 8)", HeroLevel = 10, TrainAtk = 10, TrainHp = 10, MinionLevel = 5, AccountLevel = 8, Equips = new[] { "EQ_W01_U", "EQ_A01_U" } },
            new Preset { Name = "중반 (Lv20 각성1 · 훈련 20 · 램 Lv10 · 지휘관 20 · 희귀)", HeroLevel = 20, Awaken = 1, TrainAtk = 20, TrainHp = 20, TrainCrit = 10, MinionLevel = 10, AccountLevel = 20, Equips = new[] { "EQ_W01_R", "EQ_A01_R", "EQ_R02_R" } },
            new Preset { Name = "후반 (Lv40 각성2 · 훈련 40 · 램 Lv15 · 지휘관 40 · 영웅)", HeroLevel = 40, Awaken = 2, TrainAtk = 40, TrainHp = 40, TrainCrit = 20, MinionLevel = 15, AccountLevel = 40, Equips = new[] { "EQ_W02_E", "EQ_A02_E", "EQ_R02_E", "EQ_N02_E" } },
        };

        /// <summary>성장 단계 → 실제 아웃게임 계산(Outgame.BuildLoadout)과 같은 경로로 로드아웃을 만든다.</summary>
        public static RunLoadout Build(Preset pr, string heroKey)
        {
            var p = Outgame.NewProfile();
            p.AccountLevel = pr.AccountLevel;
            p.SelectedHero = heroKey;
            Outgame.UseProfile(p);
            foreach (var h in Outgame.P.Heroes) h.Unlocked = true;
            // UseProfile 의 정리 단계가 잠긴 영웅 선택을 대장 양으로 되돌리므로 해금 뒤에 다시 고른다
            Outgame.P.SelectedHero = heroKey;
            var hs = Outgame.GetHero(heroKey);
            hs.Level = pr.HeroLevel;
            hs.Awaken = pr.Awaken;
            p.SharedAtk = pr.TrainAtk;
            p.SharedHp = pr.TrainHp;
            p.SharedCrit = pr.TrainCrit;
            foreach (var mt in DB.MinionTypes) PlayerProfile.Set(Outgame.P.MinionLevels, mt.MinionKey, Mathf.Min(pr.MinionLevel, DB.LamMaxLevel(mt.MinionKey)));
            foreach (var key in pr.Equips)
            {
                var e = Outgame.AddEquip(key);
                Outgame.P.Equipped[(int)Outgame.SlotOf(Outgame.Row(e))] = e.Uid;
            }
            var lo = Outgame.BuildLoadout();
            // 위즈램은 그림자 숲 클리어 전 잠김 — 시뮬레이션은 해금 안 된 상태 기준
            return lo;
        }

        [MenuItem("WoollyDefense/밸런스 시뮬레이션 (CSV)")]
        public static void RunMenu()
        {
            var path = Run(Seeds, true);
            EditorUtility.RevealInFinder(path);
        }

        public static string Run(int seeds, bool progress)
        {
            DB.Load();
            bool save = Outgame.SaveEnabled;
            Outgame.SaveEnabled = false;
            var sb = new StringBuilder();
            sb.AppendLine("스테이지,영웅,성장 단계,판수,승률,평균 생존 일수,평균 도달 일차,시간 초과(판당),부활 사용(판당),전투력,일반 웨이브(초),보스 웨이브(초),판당 전투 합계(초)");
            int total = DB.StageList.Count * DB.Heroes.Count * Presets.Length, n = 0;
            try
            {
                foreach (var st in DB.StageList)
                    foreach (var hero in DB.Heroes)
                        foreach (var pr in Presets)
                        {
                            n++;
                            if (progress && EditorUtility.DisplayCancelableProgressBar("밸런스 시뮬레이션", $"{DB.Text(st.NameKey)} · {DB.UnitName(hero.Key)} · {pr.Name}", n / (float)total)) break;
                            var reps = new List<AutoPlayer.Report>();
                            int power = 0;
                            for (int s = 1; s <= seeds; s++)
                            {
                                var lo = Build(pr, hero.Key);
                                power = Outgame.Power(lo);
                                reps.Add(AutoPlayer.Play(st, lo, 1000 + s));
                            }
                            float win = reps.Count(r => r.Result != null && r.Result.Victory) / (float)reps.Count;
                            sb.AppendLine(string.Join(",",
                                DB.Text(st.NameKey), DB.UnitName(hero.Key), pr.Name, reps.Count,
                                (win * 100f).ToString("0") + "%",
                                reps.Average(r => r.Result?.SurvivedDays ?? 0).ToString("0.0"),
                                reps.Average(r => r.ReachedDay).ToString("0.0"),
                                reps.Average(r => r.Timeouts).ToString("0.00"),
                                reps.Average(r => r.Revives).ToString("0.00"),
                                power,
                                // 웨이브 전투 시간 (1배속 게임 시간) — 일반 · 정예 / 보스 · 최종 보스 한 번 평균, 한 판 합계
                                (reps.Sum(r => r.NormalWaveSec) / System.Math.Max(1, reps.Sum(r => r.NormalWaves))).ToString("0.0"),
                                (reps.Sum(r => r.BossWaveSec) / System.Math.Max(1, reps.Sum(r => r.BossWaves))).ToString("0.0"),
                                reps.Average(r => r.BattleSec).ToString("0")));
                        }
            }
            finally
            {
                if (progress) EditorUtility.ClearProgressBar();
                Outgame.SaveEnabled = save;
                if (Outgame.P != null && save) Outgame.Load();
            }
            var file = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "BalanceReport.csv"));
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            Debug.Log("[WoollyDefense] 밸런스 리포트: " + file + "\n" + sb);
            return file;
        }

        /// <summary>
        /// 처음 도착했을 때 성장 (2026-12-08, Claude 가정값): 성장 단계 0 신규 · 1 초반 · 2 중반 · 3 후반 사이를 지역 순서로 보간한다.
        /// 들판 0 · 2번째 0.5 · 그림자 숲 1.0 · 이후 지역은 1.0 에서 3.0 까지 고르게. 영웅은 그때까지 열린 영웅만.
        /// 목표 (사용자 결정 2026-12-08): 첫 도전 승률 40~50%.
        /// </summary>
        public static float ArrivalStep(int stageIndex) =>
            stageIndex <= 1 ? 0f : stageIndex == 2 ? 0.5f : 1f + (Mathf.Min(100, stageIndex) - 3) * 2f / 97f;

        public static Preset Lerp(float step)
        {
            int a = Mathf.Clamp(Mathf.FloorToInt(step), 0, Presets.Length - 1), b = Mathf.Min(a + 1, Presets.Length - 1);
            float t = Mathf.Clamp01(step - a);
            var pa = Presets[a]; var pb = Presets[b];
            int L(int x, int y) => Mathf.RoundToInt(Mathf.Lerp(x, y, t));
            return new Preset
            {
                Name = $"첫 도착 (단계 {step:0.00})",
                HeroLevel = L(pa.HeroLevel, pb.HeroLevel), Awaken = L(pa.Awaken, pb.Awaken),
                TrainAtk = L(pa.TrainAtk, pb.TrainAtk), TrainHp = L(pa.TrainHp, pb.TrainHp), TrainCrit = L(pa.TrainCrit, pb.TrainCrit),
                MinionLevel = Mathf.Max(1, L(pa.MinionLevel, pb.MinionLevel)), AccountLevel = Mathf.Max(1, L(pa.AccountLevel, pb.AccountLevel)),
                Equips = t >= 0.5f ? pb.Equips : pa.Equips,
            };
        }

        static bool OpenAt(UnitDataRow hero, int stageIndex)
        {
            if (!DB.HeroUnlocks.TryGetValue(hero.Key, out var u) || u.UnlockType != "StageClear") return true;
            var cond = DB.StageList.FirstOrDefault(s => s.Key == u.ConditionKey);
            return cond != null && cond.StageIndex < stageIndex;
        }

        /// <summary>batchmode: -executeMethod WoollyDefense.EditorTools.BalanceSimulator.RunArrivalBatch [-arrivalOut file.csv] [-seeds N]</summary>
        public static void RunArrivalBatch()
        {
            DB.Load();
            var args = System.Environment.GetCommandLineArgs();
            string Arg(string k) { int i = System.Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            int seeds = int.TryParse(Arg("-seeds"), out var sd) ? sd : Seeds;
            var file = Arg("-arrivalOut") ?? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ArrivalReport.csv"));
            bool save = Outgame.SaveEnabled;
            Outgame.SaveEnabled = false;
            // -scales 1,0.8,0.6 : 그 지역 모든 날의 늑대 체력·공격력 배율을 바꿔 가며 잰다 (조정값 찾기용, 데이터는 안 바꿈)
            var scales = (Arg("-scales") ?? "1").Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var only = Arg("-stages")?.Split(',');
            var sb = new StringBuilder();
            sb.AppendLine("스테이지,순서,성장 단계,적 배율,영웅,판수,승률,평균 도달 일차,전투력,일반 웨이브(초),보스 웨이브(초),판당 전투 합계(초)");
            try
            {
                foreach (var st in DB.StageList)
                foreach (var scale in scales)
                {
                    if (only != null && !only.Contains(st.Key)) continue;
                    var days = DB.T.StageDay.Where(r => r.StageKey == st.Key).ToList();
                    var orig = days.Select(r => (r.HpMag, r.AtkMag)).ToList();
                    foreach (var r in days) { r.HpMag = Mathf.RoundToInt(r.HpMag * scale); r.AtkMag = Mathf.RoundToInt(r.AtkMag * scale); }
                    string sc = scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                    var pr = Lerp(ArrivalStep(st.StageIndex));
                    // 확장 구간에서 기존 지역의 도착 성장 가정을 바꾸지 않고 일반 램만 3지역당 1레벨씩 올린다.
                    if (st.StageIndex > 100) pr.MinionLevel += (st.StageIndex - 100) / 3;
                    int wins = 0, games = 0; var all = new List<AutoPlayer.Report>();
                    foreach (var hero in DB.Heroes.Where(h => OpenAt(h, st.StageIndex)))
                    {
                        var reps = new List<AutoPlayer.Report>();
                        int power = 0;
                        for (int s = 1; s <= seeds; s++)
                        {
                            var lo = Build(pr, hero.Key);
                            power = Outgame.Power(lo);
                            reps.Add(AutoPlayer.Play(st, lo, 5000 + s));
                        }
                        int w = reps.Count(r => r.Result != null && r.Result.Victory);
                        wins += w; games += reps.Count; all.AddRange(reps);
                        sb.AppendLine(string.Join(",", st.Key, st.StageIndex, ArrivalStep(st.StageIndex).ToString("0.00"), sc, hero.Key, reps.Count,
                            (100f * w / reps.Count).ToString("0") + "%", reps.Average(r => r.ReachedDay).ToString("0.0"), power));
                    }
                    sb.AppendLine(string.Join(",", st.Key, st.StageIndex, ArrivalStep(st.StageIndex).ToString("0.00"), sc, "전체", games, (100f * wins / System.Math.Max(1, games)).ToString("0") + "%", "", "",
                        (all.Sum(r => r.NormalWaveSec) / System.Math.Max(1, all.Sum(r => r.NormalWaves))).ToString("0.0"),
                        (all.Sum(r => r.BossWaveSec) / System.Math.Max(1, all.Sum(r => r.BossWaves))).ToString("0.0"),
                        all.Average(r => r.BattleSec).ToString("0")));
                    for (int i = 0; i < days.Count; i++) { days[i].HpMag = orig[i].HpMag; days[i].AtkMag = orig[i].AtkMag; }
                }
            }
            finally { Outgame.SaveEnabled = save; }
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            Debug.Log("[WoollyDefense] 첫 도착 승률: " + file + "\n" + sb);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        /// <summary>batchmode: -executeMethod WoollyDefense.EditorTools.BalanceSimulator.RunBatch</summary>
        public static void RunBatch()
        {
            Run(Seeds, false);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
