using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>
    /// 2026-12-01 전체 QA 버그 수정 확인 — 이어 하기 처치 경험치 · 포기 생존 일수 · 부활 재시작 처치 수 ·
    /// 저장 시점(웨이브 직전 · 부활 선택) · 만남 이벤트 결과 고정 · 저장 파일 안전 쓰기.
    /// </summary>
    public class QaFixTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        static RunController RunUntil(string stage, string hero, int seed, System.Func<RunController, bool> stop, int guardMax = 20000)
        {
            var rc = new RunController(new RunState(DB.Stages[stage], RunLoadout.CreateDefault(hero), seed));
            rc.Begin();
            int guard = 0;
            while (!stop(rc) && rc.Result == null && guard++ < guardMax)
                if (!AutoPlayer.Step(rc)) break;
            return rc;
        }

        static RunSave RoundTrip(RunController rc, RunSaveMode mode) =>
            JsonUtility.FromJson<RunSave>(JsonUtility.ToJson(RunSave.Capture(rc, mode)));

        // ------------------------------------------------------------------ 2026-12-23 전체 QA

        [Test]
        public void RecommendPower_NeverDropsAtRepeatedRegions()
        {
            for (int i = 1; i < DB.StageList.Count; i++)
                Assert.GreaterOrEqual(DB.StageList[i].RecommendPower, DB.StageList[i - 1].RecommendPower, DB.StageList[i].Key);
        }

        [Test]
        public void PlayerText_UsesOneNameForFenceAndGem()
        {
            foreach (var row in JsonUtility.FromJson<LocTable>(Resources.Load<TextAsset>("Data/Localization").text).rows)
            {
                StringAssert.DoesNotContain("바리케이드", row.Ko, row.Key);
                StringAssert.DoesNotContain("다이아", row.Ko, row.Key);
            }
        }

        // ------------------------------------------------------------------ H1 처치 경험치

        [Test]
        public void Resume_KeepsKillExp()
        {
            var rc = RunUntil("S_01", "10001_Captain", 11, r => r.CanNextDay && r.S.Day >= 4);
            Assert.IsNull(rc.Result);
            Assert.Greater(rc.S.KillExp, 0, "4일차까지 처치 경험치가 쌓여야 함");
            var s2 = RoundTrip(rc, RunSaveMode.Ready).CreateState();
            Assert.AreEqual(rc.S.KillExp, s2.KillExp, "이어 하기 뒤 처치 경험치");
            Assert.AreEqual(rc.S.Kills, s2.Kills);
        }

        // ------------------------------------------------------------------ M4 포기 생존 일수

        [Test]
        public void GiveUp_AfterClearingDay_CountsThatDay()
        {
            var rc = RunUntil("S_01", "10001_Captain", 11, r => r.CanNextDay && r.Started && r.S.Day >= 3);
            Assert.IsNull(rc.Result);
            int day = rc.S.Day;
            rc.GiveUp();
            Assert.AreEqual(day, rc.Result.SurvivedDays, "그날 웨이브를 막고 포기하면 그날까지");

            // 이어 하기 → 로비에서 포기해도 같은 값
            var rc2 = RunUntil("S_01", "10001_Captain", 11, r => r.CanNextDay && r.Started && r.S.Day >= 3);
            var sv = RoundTrip(rc2, RunSaveMode.Ready);
            Assert.AreEqual(day, sv.ClearedDays);
            var rc3 = new RunController(sv.CreateState());
            rc3.Resume(sv);
            rc3.GiveUp();
            Assert.AreEqual(day, rc3.Result.SurvivedDays, "이어 한 런을 포기해도 그날까지");
        }

        [Test]
        public void GiveUp_DuringBattle_CountsPreviousDay()
        {
            var rc = RunUntil("S_01", "10001_Captain", 11, r => r.Phase == RunPhase.Battle && r.S.Day >= 3);
            Assert.AreEqual(RunPhase.Battle, rc.Phase);
            int day = rc.S.Day;
            rc.GiveUp();
            Assert.AreEqual(day - 1, rc.Result.SurvivedDays, "전투 중 포기는 전날까지");
        }

        // ------------------------------------------------------------------ L1 부활 재시작 · M3 저장 시점

        static RunController DefeatedWithKills(out int killsAtWaveStart, out int killExpAtWaveStart)
        {
            var rc = RunUntil("S_01", "10001_Captain", 11, r => r.Phase == RunPhase.Battle && r.S.Day >= 2);
            Assert.AreEqual(RunPhase.Battle, rc.Phase);
            killsAtWaveStart = rc.S.Kills;
            killExpAtWaveStart = rc.S.KillExp;
            for (int i = 0; i < 4000 && rc.S.Kills == killsAtWaveStart && rc.Phase == RunPhase.Battle; i++) rc.Tick(0.05f);
            Assert.Greater(rc.S.Kills, killsAtWaveStart, "웨이브에서 늑대를 잡아야 함");
            rc.S.HeroHp = 0f;
            for (int i = 0; i < 400 && rc.Phase == RunPhase.Battle; i++) rc.Tick(0.05f);
            Assert.IsTrue(rc.AwaitingRevive, "영웅이 쓰러지면 부활 선택");
            return rc;
        }

        [Test]
        public void Revive_KeepsTheSameBattleAndKills()
        {
            var rc = DefeatedWithKills(out _, out _);
            int kills = rc.S.Kills, exp = rc.S.KillExp;
            var w = rc.Battle;
            float left = w.TimeLeft, fence = rc.S.BarricadeHp;
            rc.Revive();
            Assert.AreSame(w, rc.Battle);
            Assert.AreEqual(left, w.TimeLeft);
            Assert.AreEqual(fence, rc.S.BarricadeHp);
            Assert.AreEqual(rc.S.HeroMaxHp, rc.S.HeroHp);
            Assert.AreEqual(kills, rc.S.Kills);
            Assert.AreEqual(exp, rc.S.KillExp);
            Assert.AreEqual(RunPhase.Battle, rc.Phase);
        }

        [Test]
        public void Checkpoints_WaveStartAndRevive()
        {
            var modes = new System.Collections.Generic.List<RunSaveMode>();
            var rc = new RunController(new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault("10001_Captain"), 11));
            rc.Checkpoint += modes.Add;
            rc.Begin();
            int guard = 0;
            while (rc.Phase != RunPhase.Battle && rc.Result == null && guard++ < 2000) AutoPlayer.Step(rc);
            CollectionAssert.Contains(modes, RunSaveMode.BattleStart, "웨이브 직전 저장");
        }

        [Test]
        public void Resume_ReviveSave_ReturnsToRevivePrompt()
        {
            var rc = DefeatedWithKills(out _, out _);
            var sv = RoundTrip(rc, RunSaveMode.Revive);
            Assert.AreEqual(RunSaveMode.Revive, sv.SaveMode);
            Assert.AreEqual(rc.S.Day - 1, sv.ClearedDays);
            var rc2 = new RunController(sv.CreateState());
            rc2.Resume(sv);
            Assert.IsTrue(rc2.AwaitingRevive, "앱을 껐다 켜도 부활 선택 창");
            Assert.AreEqual(0f, rc2.S.HeroHp);
            Assert.IsFalse(rc2.CanNextDay, "그날을 처음부터 다시 할 수 없음");
            rc2.Revive();
            Assert.AreEqual(RunPhase.Battle, rc2.Phase);
            Assert.IsTrue(rc2.S.ReviveUsed);
        }

        [Test]
        public void Resume_BattleStartSave_RestartsThatWave()
        {
            var rc = RunUntil("S_01", "10001_Captain", 11, r => r.Phase == RunPhase.Battle && r.S.Day >= 2);
            var sv = RoundTrip(rc, RunSaveMode.BattleStart);
            var rc2 = new RunController(sv.CreateState());
            rc2.Resume(sv);
            Assert.AreEqual(rc.S.Day, rc2.S.Day);
            Assert.AreEqual(RunPhase.Battle, rc2.Phase, "판정 · 이벤트 없이 그 웨이브부터");

            var manual = new RunController(sv.CreateState(), manualBattleStart: true);
            manual.Resume(sv);
            Assert.IsTrue(manual.AwaitingBattleStart, "직접 시작하는 화면에서는 '전투 시작' 대기");
        }

        // ------------------------------------------------------------------ M3 만남 이벤트 결과 고정

        [Test]
        public void SceneResult_ReplaysAfterResume()
        {
            var s = new RunState(DB.Stages["S_03"], RunLoadout.CreateDefault("10001_Captain"), 11) { Day = 5 };
            var rc = new RunController(s);
            var card = rc.Log.Add(LogStyle.Normal, LogBadge.Normal, "테스트 Cave");
            SceneLockEntry recorded = null;
            rc.SceneLockRecorded += e => recorded = e;
            rc.ApplyEffect("RE_Scene_Cave", card);
            Assert.IsNotNull(rc.Scene);
            Assert.IsTrue(rc.PickScene(0));
            var first = rc.Scene.Outcome.Key;
            Assert.IsNotNull(recorded, "결과를 정하면 저장에 적을 수 있게 알림");
            Assert.AreEqual(first, recorded.OutcomeKey);

            var sv = RoundTrip(rc, RunSaveMode.Ready);
            var rc2 = new RunController(sv.CreateState());
            var card2 = rc2.Log.Add(LogStyle.Normal, LogBadge.Normal, "테스트 Cave");
            rc2.ApplyEffect("RE_Scene_Cave", card2);
            Assert.IsNotNull(rc2.Scene);
            Assert.AreEqual(SceneStage.Revealed, rc2.Scene.Stage, "같은 날 같은 장면은 바로 지난 결과");
            Assert.AreEqual(first, rc2.Scene.Outcome.Key);
        }

        // ------------------------------------------------------------------ H3 저장 파일 안전 쓰기

        [Test]
        public void SafeFile_FallsBackToBackup_AndQuarantines()
        {
            string dir = Path.Combine(Path.GetTempPath(), "woolly_safefile_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "save.json");
                SafeFile.WriteAtomic(path, "{\"v\":1}");
                SafeFile.WriteAtomic(path, "{\"v\":2}");
                Assert.AreEqual("{\"v\":2}", File.ReadAllText(path));
                Assert.AreEqual("{\"v\":1}", File.ReadAllText(SafeFile.BackupPath(path)), "바로 전 저장은 .bak");

                File.WriteAllText(path, "");   // 쓰다 끊긴 파일
                var v = SafeFile.Read(path, t => t.Contains("\"v\"") ? t : null, out bool fromBackup, out _);
                Assert.AreEqual("{\"v\":1}", v);
                Assert.IsTrue(fromBackup);

                SafeFile.Quarantine(path);
                Assert.IsFalse(File.Exists(path));
                Assert.AreEqual(1, Directory.GetFiles(dir, "save.json.broken-*").Length, "깨진 파일은 지우지 않고 보관");

                SafeFile.DeleteWithBackup(path);
                Assert.IsFalse(File.Exists(SafeFile.BackupPath(path)));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
