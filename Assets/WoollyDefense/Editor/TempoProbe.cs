using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.EditorTools
{
    /// <summary>
    /// 초반 전투 템포 측정 — 스테이지(-tempoStage, 기본 양떼 마을) 1~3일차를 신규 계정 · 같은 시드 · 1배속 게임 시간으로 돌려
    /// 일차별 첫 공격 · 첫 유효 타격 · 마지막 처치 · 웨이브 종료 시각과 울타리 체력을 CSV 로 남긴다.
    /// 편성: 기본(출정 소드램) · 단일(출정 보우램) · 광역(출정 뒤 위즈램으로 바꿈 — 측정용).
    /// batchmode: -executeMethod WoollyDefense.EditorTools.TempoProbe.RunBatch
    /// </summary>
    public static class TempoProbe
    {
        public const int MainSeed = 1001, SeedCount = 10, Days = 3;
        /// <summary>측정할 스테이지 (배치 인자 -tempoStage S_02, 기본 양떼 마을).</summary>
        static string _stage = "S_01";

        static readonly (string Name, string StartChoice, string SwapTo)[] Lineups =
        {
            ("기본 (소드램)", "CH_S_Sword", null),
            ("단일 (보우램)", "CH_S_Bow", null),
            ("광역 (위즈램)", "CH_S_Sword", "10103_WizLam"),
        };

        public class Row
        {
            public string Lineup;
            public int Seed, Day, Wolves;
            public float FirstShot = -1f, FirstHit = -1f, LastKill = -1f, End;
            public string FirstHitter = "", Outcome = "";
            public float BarStart, BarEnd, BarMax, HeroEnd;
            public int Leaked;   // 울타리 · 영웅을 공격한 늑대 수 (마리)
        }

        [MenuItem("WoollyDefense/초반 전투 템포 측정 (CSV)")]
        public static void RunMenu() => EditorUtility.RevealInFinder(Run(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TempoReport.csv"))));

        public static void RunBatch()
        {
            string outPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "TempoReport.csv"));
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-tempoOut");
            if (i >= 0 && i + 1 < args.Length) outPath = args[i + 1];
            int j = System.Array.IndexOf(args, "-tempoStage");
            _stage = j >= 0 && j + 1 < args.Length ? args[j + 1] : "S_01";
            Run(outPath);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        public static string Run(string outPath)
        {
            DB.Load();
            bool save = Outgame.SaveEnabled;
            Outgame.SaveEnabled = false;
            var rows = new List<Row>();
            var info = new StringBuilder();
            try
            {
                foreach (var lu in Lineups)
                    for (int s = 0; s < SeedCount; s++)
                        rows.AddRange(PlayDays(lu, MainSeed + s, s == 0 ? info : null));
            }
            finally
            {
                Outgame.SaveEnabled = save;
                if (Outgame.P != null && save) Outgame.Load();
            }

            var sb = new StringBuilder();
            sb.AppendLine($"스테이지 {_stage}");
            sb.AppendLine("편성,시드,일차,늑대 수,첫 공격(초),첫 유효 타격(초),첫 공격 유닛,마지막 처치(초),웨이브 종료(초),결과,울타리 시작,울타리 끝,울타리 최대,웨이브 중 울타리 피해,도달 늑대,영웅 체력 끝");
            foreach (var r in rows)
                sb.AppendLine(string.Join(",", r.Lineup, r.Seed, r.Day, r.Wolves, F(r.FirstShot), F(r.FirstHit), r.FirstHitter, F(r.LastKill), F(r.End), r.Outcome,
                    r.BarStart.ToString("0"), r.BarEnd.ToString("0"), r.BarMax.ToString("0"), (r.BarStart - r.BarEnd).ToString("0"), r.Leaked, r.HeroEnd.ToString("0")));
            // 편성 × 일차 평균 (시드 SeedCount 개)
            sb.AppendLine();
            sb.AppendLine("편성,일차,평균 첫 유효 타격(초),평균 마지막 처치(초),평균 웨이브 종료(초),평균 웨이브 중 울타리 피해,평균 울타리 끝,평균 도달 늑대");
            foreach (var g in rows.GroupBy(r => (r.Lineup, r.Day)))
                sb.AppendLine(string.Join(",", g.Key.Lineup, g.Key.Day, F(g.Average(r => r.FirstHit)), F(g.Average(r => r.LastKill)), F(g.Average(r => r.End)),
                    g.Average(r => r.BarStart - r.BarEnd).ToString("0.0"), g.Average(r => r.BarEnd).ToString("0.0"), g.Average(r => r.Leaked).ToString("0.0")));
            sb.AppendLine();
            sb.Append(info);
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
            Debug.Log("[WoollyDefense] 템포 리포트: " + outPath + "\n" + sb);
            return outPath;
        }

        static string F(float v) => v < 0f ? "-" : v.ToString("0.00");

        static List<Row> PlayDays((string Name, string StartChoice, string SwapTo) lu, int seed, StringBuilder info)
        {
            var lo = BalanceSimulator.Build(BalanceSimulator.Presets[0], "10001_Captain");
            var s = new RunState(DB.Stages[_stage], lo, seed);
            var rc = new RunController(s);
            var rows = new List<Row>();
            rc.Begin();
            int guard = 0;
            while (rc.Result == null && guard++ < 5000)
            {
                if (rc.Choice != null && rc.Choice.Group.Key == "CG_Start")
                {
                    int idx = rc.Choice.Cards.FindIndex(c => c.Key == lu.StartChoice);
                    rc.PickChoice(Mathf.Max(0, idx));
                    if (lu.SwapTo != null)
                    {
                        for (int k = 0; k < s.Board.Slots.Length; k++)
                            if (s.Board.Slots[k] != null) s.Board.Restore(k, s.Board.Create(lu.SwapTo, s.Board.Slots[k].Star));
                        // 출정 선택이 끝나면 곧바로 1일차 웨이브가 만들어지므로, 바꾼 칸으로 웨이브를 다시 만든다 (측정 전용)
                        if (rc.Phase == RunPhase.Battle)
                            typeof(RunController).GetMethod("StartWave", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(rc, null);
                    }
                    continue;
                }
                if (rc.Phase == RunPhase.Battle)
                {
                    if (s.Day > Days) break;
                    rows.Add(MeasureWave(rc, lu.Name, seed, info));
                    continue;
                }
                if (rc.CanNextDay && s.Day >= Days && rows.Count >= Days) break;
                if (!AutoPlayer.Step(rc)) break;
            }
            return rows;
        }

        static Row MeasureWave(RunController rc, string lineup, int seed, StringBuilder info)
        {
            var s = rc.S;
            var w = rc.Battle;
            var r = new Row { Lineup = lineup, Seed = seed, Day = s.Day, Wolves = w.TotalEnemies, BarStart = s.BarricadeHp, BarMax = s.BarricadeMax };
            if (info != null && s.Day == 1) info.AppendLine(MapLine(s, w, lineup));
            var leaked = new HashSet<int>();
            int guard = 0;
            while (rc.Phase == RunPhase.Battle && guard++ < 60 * 200)
            {
                rc.Tick(BattleWorld.FixedDt);
                if (r.FirstShot < 0f && w.Projectiles.Count > 0)
                {
                    r.FirstShot = w.Time;
                    var src = w.Projectiles[0].Src;
                    r.FirstHitter = src.Minion != null ? src.Minion.Data.UnitKey : src.IsHero ? "영웅" : "?";
                }
                foreach (var e in w.Enemies) if (e.InQueue && e.BasicMotion.HasStruck) leaked.Add(e.Id);
                foreach (var ev in w.Events)
                {
                    if (ev.Kind == FxKind.Damage && ev.EntityId > 0 && ev.Value > 0f && r.FirstHit < 0f) r.FirstHit = w.Time;
                    if (ev.Kind == FxKind.Death) r.LastKill = w.Time;
                }
                w.Events.Clear();
            }
            r.End = w.Time;
            r.Outcome = w.Outcome.ToString();
            r.BarEnd = s.BarricadeHp;
            r.HeroEnd = s.HeroHp;
            r.Leaked = leaked.Count;
            return r;
        }

        /// <summary>맵 · 사거리 요약 — 첫 굽이 거리, 영웅 · 미니언 사거리에 처음 들어오는 길 위 거리.</summary>
        static string MapLine(RunState s, BattleWorld w, string lineup)
        {
            var map = s.Map;
            float bend = -1f;
            for (int i = 1; i < map.Path.Length - 1; i++)
            {
                var a = (map.Path[i] - map.Path[i - 1]).normalized;
                var b = (map.Path[i + 1] - map.Path[i]).normalized;
                if (Vector2.Dot(a, b) < 0.9f) { bend = map.PathAt[i]; break; }
            }
            float heroIn = FirstInRange(map, map.Hero, w.HeroRange);
            float minionIn = float.MaxValue;
            foreach (var m in w.Minions)
                minionIn = Mathf.Min(minionIn, FirstInRange(map, m.Pos, m.Data.Def.AttackRange / 10000f));
            return $"맵 {map.Key} ({lineup}): 길 {map.LaneLength:0.0}m · 울타리 {map.BarricadeDist:0.0}m · 첫 굽이 {bend:0.00}m · 영웅 사거리 진입 {heroIn:0.0}m · 미니언 사거리 진입 {(minionIn < float.MaxValue ? minionIn.ToString("0.0") : "-")}m · 칸 {string.Join(" ", w.Minions.Select(m => m.Slot + ":" + m.Data.UnitKey + $"@({m.Pos.x:0.0} {m.Pos.y:0.0})"))}"
                 + $"\n  길 점(거리@x y): {string.Join(" ", map.Path.Select((p, i) => $"{map.PathAt[i]:0.0}@({p.x:0.0} {p.y:0.0})"))}"
                 + $"\n  칸 전체: {string.Join(" ", map.Slots.Select((p, i) => $"{i}({p.x:0.0} {p.y:0.0})"))} · 순서 {string.Join(",", map.SlotOrder ?? new int[0])} · 영웅 ({map.Hero.x:0.0} {map.Hero.y:0.0}) · 사거리 영웅 {w.HeroRange:0.0}m";
        }

        static float FirstInRange(BattleMapInfo map, Vector2 from, float range)
        {
            for (float d = 0f; d <= map.LaneLength; d += 0.05f)
                if ((map.Eval(d) - from).sqrMagnitude <= range * range) return d;
            return -1f;
        }
    }
}
