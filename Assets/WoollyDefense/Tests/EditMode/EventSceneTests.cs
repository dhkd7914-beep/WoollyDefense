using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>만남 이벤트 (Event.xlsx EventScene · EventSceneOption · EventSceneOutcome, v1.0).</summary>
    public class EventSceneTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
        }

        static RunController NewRun(int day = 5, int seed = 11)
        {
            var s = new RunState(DB.Stages["S_03"], RunLoadout.CreateDefault("10001_Captain"), seed) { Day = day };
            return new RunController(s);
        }

        static ScenePrompt Open(RunController rc, string scene)
        {
            var card = rc.Log.Add(LogStyle.Normal, LogBadge.Normal, "테스트 " + scene);
            rc.ApplyEffect("RE_Scene_" + scene, card);
            Assert.IsNotNull(rc.Scene, scene + " 창이 열려야 함");
            Assert.IsTrue(rc.HasPrompt, "만남 이벤트도 프롬프트");
            return rc.Scene;
        }

        [Test]
        public void Data_ScenesResolveAndWeightsSum()
        {
            Assert.AreEqual(9, DB.T.EventScene.Length);
            foreach (var sc in DB.T.EventScene)
            {
                Assert.IsTrue(DB.EventSceneOptions.TryGetValue(sc.Key, out var opts) && opts.Count > 0, sc.Key + " 버튼 없음");
                Assert.IsTrue(DB.RunEffects.Values.Any(e => e.EffectType == "OpenScene" && e.RefKey == sc.Key), sc.Key + " 를 여는 효과 없음");
                Assert.IsTrue(DB.T.Event.Any(e => e.EventType == "Scene" && e.EffectKeys.Any(k => DB.RunEffects[k].RefKey == sc.Key)), sc.Key + " 이벤트 없음");
                foreach (var o in opts)
                {
                    Assert.IsTrue(DB.EventSceneOutcomes.TryGetValue(o.OutcomeGroup, out var outs) && outs.Count > 0, o.Key + " 결과 묶음 없음");
                    foreach (var r in outs) foreach (var k in r.EffectKeys) Assert.IsTrue(DB.RunEffects.ContainsKey(k), r.Key + " 효과 " + k);
                    if (sc.PickMode != "Blind") Assert.AreEqual(10000, outs.Sum(r => r.Weight), o.OutcomeGroup + " 비중 합");
                    Assert.AreEqual(0, outs.Sum(r => r.LuckMul) * (sc.PickMode == "Blind" ? 0 : 1), o.OutcomeGroup + " 행운 보정 합");
                    foreach (var r in outs) Assert.IsFalse(string.IsNullOrEmpty(DB.Text(r.TextKey, null)), r.Key + " 결과 문구");
                }
                Assert.IsFalse(string.IsNullOrEmpty(DB.Text(sc.TitleKey, null)), sc.Key + " 제목");
            }
            Assert.AreEqual(8, DB.EventSceneOutcomes["OG_Wheel"].Count, "돌림판 8칸");
            // 평일 보통 결과에 만남 이벤트가 들어 있다
            var normal = DB.EventGroups["EG_Normal"];
            Assert.GreaterOrEqual(normal.Count(g => DB.Events[g.EventKey].EventType == "Scene"), 6);
        }

        [Test]
        public void Option_PickThenConfirm_AppliesResultAndCost()
        {
            var rc = NewRun();
            rc.S.Coin = 5000;
            rc.S.BarricadeHp = rc.S.BarricadeMax * 0.3f;   // 떠돌이 대장장이 — 수리 결과가 보이게 울타리를 깎아 둔다
            var sp = Open(rc, "Smith");
            Assert.AreEqual(2, sp.Options.Count);
            var small = sp.Options[0];
            Assert.AreEqual(35, small.Cost, "내구도가 30% 남으면 완전 수리 비용의 70%만 낸다");
            Assert.AreEqual(1f, small.GoodChance, "수리는 확정");
            int before = rc.S.Coin;
            Assert.IsTrue(rc.PickScene(0));
            Assert.AreEqual(SceneStage.Revealed, sp.Stage);
            Assert.AreEqual(before - small.Cost, rc.S.Coin, "고르면 바로 비용");
            Assert.AreEqual("Good", sp.Outcome.Tone);
            int cards = rc.Log.Cards.Count;
            rc.ConfirmScene();
            Assert.IsNull(rc.Scene, "버튼형은 한 번만");
            Assert.AreEqual(cards + 1, rc.Log.Cards.Count, "결과 로그 카드");
            Assert.AreEqual(before - small.Cost, rc.S.Coin, "양털은 비용으로만 나가고 돌려받지 않는다 (도박 아님)");
            Assert.AreEqual(rc.S.BarricadeMax, rc.S.BarricadeHp, 0.01f);
        }

        [Test]
        public void Option_LocksWhenCostOrRequirementMissing()
        {
            var rc = NewRun();
            rc.S.Coin = 0;
            var sp = Open(rc, "Smith");
            Assert.IsTrue(sp.Options.All(o => o.Locked && o.LockReason == "양털 부족"));
            Assert.IsFalse(rc.PickScene(0), "잠긴 버튼은 못 고름");
            rc.CloseScene();
            Assert.IsNull(rc.Scene);
            Assert.IsTrue(rc.Log.Cards.Last().Text.Contains("지나쳤습니다"));

            var train = Open(rc, "Train");
            Assert.AreEqual(0, rc.S.Board.Count);
            Assert.IsTrue(train.Options.All(o => o.Locked), "양이 없으면 훈련 불가");
            rc.CloseScene();

            rc.S.HeroHp = rc.S.HeroMaxHp * 0.1f;
            var altar = Open(rc, "Altar");
            Assert.AreEqual("체력 부족", altar.Options[0].LockReason, "체력 15% 를 내면 1 아래");
            Assert.IsFalse(altar.Options[1].Locked, "울타리는 그대로");
        }

        [TestCase("Smith")]
        [TestCase("Weaver")]
        public void ReinforceAlsoRebuildsBrokenFence(string scene)
        {
            var rc = NewRun();
            rc.S.Coin = 100;
            rc.S.BarricadeHp = 0;
            float old = rc.S.BarricadeMax;
            var sp = Open(rc, scene);
            Assert.AreEqual(1f, sp.Options[1].GoodChance);
            Assert.True(rc.PickScene(1));
            rc.ConfirmScene();
            Assert.AreEqual(0, rc.S.Coin);
            Assert.Greater(rc.S.BarricadeMax, old);
            Assert.AreEqual(rc.S.BarricadeMax * .5f, rc.S.BarricadeHp, .01f);
        }

        [Test]
        public void Weaver_SpendsWoolForSureUpgrade()
        {
            var rc = NewRun();
            rc.S.Coin = 5000;
            var sp = Open(rc, "Weaver");
            Assert.AreEqual(3, sp.Options.Count, "털 망토 · 털 덧대기 · 털 깃발");
            Assert.IsTrue(sp.Options.All(o => o.Row.CostType == "RunCoin" && o.Cost > 0), "양털로 산다");
            Assert.IsTrue(sp.Options[0].Cost < sp.Options[2].Cost, "깃발이 가장 비쌈");
            int before = rc.S.Coin;
            Assert.IsTrue(rc.PickScene(0));
            Assert.AreNotEqual("Bad", sp.Outcome.Tone, "돈 내고 사는 것 — 꽝 없음 (도박 아님)");
            rc.ConfirmScene();
            Assert.IsNull(rc.Scene);
            Assert.AreEqual(before - sp.Options[0].Cost, rc.S.Coin);
            Assert.IsTrue(rc.S.Mods.Any(m => m.SourceKey == "RE_MaxHp_15" && m.DaysLeft == 0), "털 망토 → 대장 최대 체력 +15% (런 끝까지)");
        }

        [Test]
        public void Altar_TradesHpForRunLongAttack()
        {
            var rc = NewRun();
            var sp = Open(rc, "Altar");
            float hp = rc.S.HeroHp;
            Assert.IsTrue(rc.PickScene(0));
            Assert.AreEqual(hp - sp.Options[0].Cost, rc.S.HeroHp, 0.01f);
            rc.ConfirmScene();
            Assert.IsTrue(rc.S.Mods.Any(m => m.SourceKey == "RE_Atk_15" && m.DaysLeft == 0), "공격력 +15% (런 끝까지)");
        }

        [Test]
        public void PaidSecondChestSurvivesRestartBeforeAndAfterReveal()
        {
            Outgame.UseProfile(Outgame.NewProfile());
            var run = new RunController(NewRun().S, true);
            var entry = RunSave.Capture(run);
            var chest = Open(run, "Chest");
            int first = chest.Slots.FindIndex(o => o.Tone == "Bad");
            run.PickScene(0, first);
            run.ConfirmScene();
            run.RetrySceneWithAd();
            RunController Restore()
            {
                var re = new RunController(entry.CreateState(), true);
                Open(re, "Chest");
                re.PickScene(0, first);
                re.ConfirmScene();
                return re;
            }
            var afterAd = Restore();
            Assert.AreEqual(SceneStage.Choosing, afterAd.Scene.Stage);
            int second = afterAd.Scene.Opened.ToList().IndexOf(false);
            Assert.IsTrue(afterAd.PickScene(0, second));
            var key = afterAd.Scene.Outcome.Key;
            var afterReveal = Restore();
            Assert.AreEqual(SceneStage.Revealed, afterReveal.Scene.Stage);
            Assert.AreEqual(second, afterReveal.Scene.OutcomeIndex);
            Assert.AreEqual(key, afterReveal.Scene.Outcome.Key);
            Assert.IsFalse(afterReveal.Scene.CanRetry);
        }

        [Test]
        public void Blind_TrapCountAndAdRetry()
        {
            var rc = NewRun();
            var sp = Open(rc, "Chest");
            Assert.AreEqual(3, sp.Slots.Count);
            Assert.AreEqual(1, sp.Slots.Count(o => o.Tone == "Bad"), "가짜 상자 1개");
            Assert.AreEqual(1f / 3f, sp.Options[0].BadChance, 0.001f);
            // 가짜 상자를 열어도 죽지 않는다
            int trap = sp.Slots.FindIndex(o => o.Tone == "Bad");
            rc.S.HeroHp = 2f;
            Assert.IsFalse(rc.PickScene(0, -1), "상자 번호가 필요");
            Assert.IsTrue(rc.PickScene(0, trap));
            rc.ConfirmScene();
            Assert.GreaterOrEqual(rc.S.HeroHp, 1f, "만남 이벤트로는 죽지 않음 (SceneNoDeath)");
            Assert.AreSame(sp, rc.Scene, "광고로 하나 더 열기 제안");
            Assert.AreEqual(SceneStage.Retry, sp.Stage);
            Assert.IsTrue(sp.CanRetry);
            rc.RetrySceneWithAd();
            Assert.AreEqual(SceneStage.Choosing, sp.Stage);
            Assert.AreEqual(0f, sp.Options[0].BadChance, 0.001f, "남은 상자는 모두 진짜");
            Assert.IsFalse(rc.PickScene(0, trap), "연 상자는 다시 못 엶");
            int other = sp.Opened.ToList().IndexOf(false);
            Assert.IsTrue(rc.PickScene(0, other));
            Assert.AreNotEqual("Bad", sp.Outcome.Tone);
            rc.ConfirmScene();
            Assert.IsNull(rc.Scene, "광고 다시 하기는 1번");

            var all = Open(rc, "ChestAll");
            Assert.IsFalse(all.Slots.Any(o => o.Tone == "Bad"), "반짝이는 상자는 모두 진짜");
        }

        [Test]
        public void Wheel_SpinStopsOnSlotAndOffersOneRetry()
        {
            var rc = NewRun();
            var sp = Open(rc, "Wheel");
            Assert.IsTrue(sp.IsWheel);
            Assert.AreEqual(8, sp.Slots.Count);
            Assert.IsTrue(sp.Slots.Select(s => s.Slot).SequenceEqual(Enumerable.Range(1, 8)), "칸 순서 = Slot");
            Assert.IsTrue(rc.PickScene(0));
            Assert.AreSame(sp.Slots[sp.OutcomeIndex], sp.Outcome);
            rc.ConfirmScene();
            // 상위 선택지 칸이면 선택지부터
            if (rc.Choice != null) rc.PickChoice(0);
            if (rc.Overflow != null) rc.OverflowSell();
            Assert.AreEqual(SceneStage.Retry, rc.Scene?.Stage);
            rc.CloseScene();
            Assert.IsNull(rc.Scene);
            Assert.IsFalse(rc.HasPrompt);
        }

        [Test]
        public void Option_OutcomeFollowsWeightsAndLuck()
        {
            var rc = NewRun(seed: 3);
            int wins = 0, n = 3000;
            float expect = 0f;
            for (int i = 0; i < n; i++)
            {
                rc.S.Coin = 100000;
                var sp = Open(rc, "HurtSheep");
                expect = sp.Options[0].GoodChance;
                rc.PickScene(0);
                if (ScenePrompt.IsGood(sp.Outcome)) wins++;
                rc.ConfirmScene();
                if (rc.Overflow != null) rc.OverflowSell();
            }
            Assert.AreEqual(expect, wins / (float)n, 0.03f);
        }

        [Test]
        public void AutoPlayer_PlaysRunsWithScenes()
        {
            int scenes = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                var s = new RunState(DB.Stages["S_03"], RunLoadout.CreateDefault("10001_Captain"), seed);
                var rc = new RunController(s);
                rc.Begin();
                int guard = 0;
                while (rc.Result == null && guard++ < 20000)
                {
                    if (rc.Scene != null) scenes++;
                    if (!AutoPlayer.Step(rc)) break;
                }
                Assert.IsNotNull(rc.Result, "자동 진행이 만남 이벤트에서 멈추지 않음 (seed " + seed + ")");
            }
            Assert.Greater(scenes, 0, "30일 동안 만남 이벤트가 한 번은 나옴");
        }
    }
}
