using System;
using System.Collections.Generic;
using NUnit.Framework;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    public sealed class ProgressAnalyticsTests
    {
        Dictionary<string, string> _prefs;
        List<string> _events;
        ProgressAnalytics _tracker;
        ProgressAnalytics Create() => new ProgressAnalytics(
            k => _prefs.TryGetValue(k, out var v) ? v : "",
            (k, v) => _prefs[k] = v,
            (name, day) => _events.Add(name + "/" + day));

        [SetUp]
        public void SetUp()
        {
            _prefs = new Dictionary<string, string>();
            _events = new List<string>();
            _tracker = Create();
        }

        [Test]
        public void NoWritesBeforePermissionOrAfterWithdrawal()
        {
            _tracker.Battle(1);
            _tracker.Day(3);
            _tracker.Finish(5, "run", false, false);
            _tracker.Allow(true);
            _tracker.Allow(false);
            _tracker.Merge(1);
            _tracker.Wave(10, true, true);
            Assert.IsEmpty(_prefs);
            Assert.IsEmpty(_events);
            _tracker.Allow(true);
            _tracker.Battle(4);
            CollectionAssert.AreEqual(new[] { "wd_first_battle/4" }, _events);
        }

        [Test]
        public void OncePerInstallationAcrossRestartAndChainMerges()
        {
            for (int i = 0; i < 2; i++)
            {
                var t = Create();
                t.Allow(true);
                t.Battle(1);
                t.Battle(2);
                t.Merge(2);
                t.Merge(2);
                t.Day(3);
                t.Wave(10, true, true);
            }
            CollectionAssert.AreEqual(new[] { "wd_first_battle/1", "wd_first_merge/2",
                "wd_day3_reached/3", "wd_day10_boss_win/10" }, _events);
        }

        [Test]
        public void OnlyExactMilestonesAndActualBossClear()
        {
            _tracker.Allow(true);
            _tracker.Battle(0);
            _tracker.Day(2);
            _tracker.Day(4);
            _tracker.Wave(10, true, false);
            _tracker.Wave(10, false, true);
            _tracker.Wave(20, true, true);
            Assert.IsEmpty(_events);
        }

        [Test]
        public void OnlyOneTerminalLossPerRunAndNoIdentifiers()
        {
            _tracker.Allow(true);
            _tracker.Finish(5, "a", false, true);
            _tracker.Finish(10, "b", true, false);
            _tracker.Finish(5, "", false, false);
            _tracker.Finish(5, "local-a", false, false);
            var again = Create();
            again.Allow(true);
            again.Finish(5, "local-a", false, false);
            again.Finish(5, "local-b", false, false);
            CollectionAssert.AreEqual(new[] { "wd_defeat/5", "wd_defeat/5" }, _events);
            Assert.AreEqual(1, _prefs.Count);
        }

        [Test]
        public void FailureDoesNotInterruptBattleOrConsumeFirstMarker()
        {
            var t = new ProgressAnalytics(k => "", (k, v) => _prefs[k] = v,
                (name, day) => throw new InvalidOperationException());
            t.Allow(true);
            Assert.DoesNotThrow(() => t.Battle(1));
            Assert.IsEmpty(_prefs);
        }
    }
}
