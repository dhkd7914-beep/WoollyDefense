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
            hs.TrainAtk = pr.TrainAtk;
            hs.TrainHp = pr.TrainHp;
            hs.TrainCrit = pr.TrainCrit;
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

        /// <summary>batchmode: -executeMethod WoollyDefense.EditorTools.BalanceSimulator.RunBatch</summary>
        public static void RunBatch()
        {
            Run(Seeds, false);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
    }
}
