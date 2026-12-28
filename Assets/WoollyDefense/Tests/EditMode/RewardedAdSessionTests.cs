using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Meta;
using WoollyDefense.UI;

namespace WoollyDefense.Tests
{
    public sealed class RewardedAdSessionTests
    {
        readonly List<AdResult> _results = new List<AdResult>();
        RewardedAdSession _session;

        [SetUp]
        public void Begin()
        {
            _results.Clear();
            _session = new RewardedAdSession(_results.Add);
        }

        [TearDown]
        public void Cleanup() => RewardedAdSession.Active?.Failed();

        [TestCase(0.8f)]
        [TestCase(1.2f)]
        [TestCase(4.9f)]
        public void CloseBeforeReward(float delay)
        {
            _session.Closed();
            _session.Advance(delay, true);
            Assert.IsEmpty(_results);
            _session.Rewarded();
            _session.Rewarded();
            _session.Closed();
            CollectionAssert.AreEqual(new[] { AdResult.Rewarded }, _results);
            Assert.IsNull(RewardedAdSession.Active);
        }

        [Test]
        public void MissingCloseCreditsOnlyConfirmedReward()
        {
            _session.Rewarded();
            _session.Advance(5.1f, true);
            _session.Closed();
            CollectionAssert.AreEqual(new[] { AdResult.Rewarded }, _results);
            Assert.IsNull(RewardedAdSession.Active);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NoResponseClearsOnlyItsOwnRequest(bool displayed)
        {
            if (displayed) _session.Displayed();
            _session.Advance(120, true);
            Assert.IsNull(RewardedAdSession.Active);
            var next = new RewardedAdSession(_results.Add);
            _session.Closed();
            _session.Rewarded();
            _session.Failed();
            Assert.AreSame(next, RewardedAdSession.Active);
            next.Rewarded();
            next.Closed();
            CollectionAssert.AreEqual(new[] {AdResult.Unavailable, AdResult.Rewarded}, _results);
        }

        [Test]
        public void ResumeWaitsForDelayedSignal()
        {
            _session.Displayed();
            _session.Advance(120, false);
            _session.Advance(120, true);
            _session.Advance(1.2f, true);
            Assert.IsEmpty(_results);
            _session.Rewarded();
            _session.Closed();
            CollectionAssert.AreEqual(new[] { AdResult.Rewarded }, _results);
        }

        [Test]
        public void DuplicateCloseDoesNotExtendTimeout()
        {
            _session.Closed();
            _session.Advance(4, true);
            _session.Closed();
            _session.Advance(1.1f, true);
            _session.Rewarded();
            CollectionAssert.AreEqual(new[] { AdResult.Closed }, _results);
        }

        [Test]
        public void DisplayFailureIsNeverLoadRelief()
        {
            _session.Failed();
            _session.Rewarded();
            CollectionAssert.AreEqual(new[] { AdResult.Unavailable }, _results);
        }
    }

    public sealed class BattleNumberLayoutTests
    {
        [TestCase(0, 0, 9)]
        [TestCase(176, 118, 9)]
        [TestCase(-176, -118, 9)]
        [TestCase(176, -118, 25)]
        [TestCase(-176, 118, 25)]
        public void ClusterFitsWithoutOverlap(int x, int y, int count)
        {
            var bounds = new Rect(-180, -120, 360, 240);
            var boxes = new List<Rect>();
            var size = new Vector2(52, 26);
            for (int i = 0; i < count; ++i)
            {
                var center = BattleNumberLayout.Place(new Vector2(x,y), size, bounds, boxes);
                var box = new Rect(center - size * 0.5f, size);
                Assert.GreaterOrEqual(box.xMin, bounds.xMin);
                Assert.GreaterOrEqual(box.yMin, bounds.yMin);
                Assert.LessOrEqual(box.xMax, bounds.xMax);
                Assert.LessOrEqual(box.yMax, bounds.yMax);
                foreach (var prior in boxes) Assert.IsFalse(prior.Overlaps(box), $"겹친 숫자 {i}");
                boxes.Add(box);
            }
        }

        [Test]
        public void DamageAndSkillAvoidBossCountdown()
        {
            var area = new Rect(-180, -180, 360, 360);
            var track = BattleNumberLayout.TrackBounds(area);
            var boxes = new List<Rect> {track};
            foreach (var size in new[] {new Vector2(55, 25), new Vector2(98, 28), new Vector2(42, 21)})
            {
                var center = BattleNumberLayout.Place(track.center, size, area, boxes);
                var box = new Rect(center - size * 0.5f, size);
                foreach (var prior in boxes) Assert.IsFalse(prior.Overlaps(box));
                boxes.Add(box);
            }
        }

        [Test]
        public void SingleHitStaysAtContact()
        {
            var pos = new Vector2(5, 7);
            Assert.AreEqual(pos, BattleNumberLayout.Place(pos, new Vector2(45, 24),
                new Rect(-180, -120, 360, 240), new List<Rect>()));
        }
    }
}
