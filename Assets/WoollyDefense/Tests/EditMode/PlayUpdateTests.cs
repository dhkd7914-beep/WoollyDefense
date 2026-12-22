using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.View;
using Result = WoollyDefense.View.PlayUpdateGate.Result;

namespace WoollyDefense.Tests
{
    public sealed class PlayUpdateTests
    {
        sealed class Store : PlayUpdateGate.IStore
        {
            public Result Reply;
            public int Requests, Visits;
            public bool CanOpen = true;
            public void Begin() => Requests++;
            public Result Poll() => Reply;
            public bool OpenStore() { Visits++; return CanOpen; }
        }

        PlayUpdateGate _gate;
        Store _store;

        [SetUp]
        public void Setup()
        {
            _gate = new GameObject("Loading", typeof(RectTransform)).AddComponent<PlayUpdateGate>();
            _store = new Store();
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(_gate.gameObject);

        Button Button(string label) => _gate.GetComponentsInChildren<Button>().Single(
            b => b.GetComponentInChildren<Text>().text == label);

        [Test]
        public void CurrentVersionStartsWithoutPrompt()
        {
            _store.Reply = Result.Current;
            Assert.False(_gate.Verify(_store, () => false).MoveNext());
            Assert.AreEqual(1, _store.Requests);
            Assert.IsNull(_gate.transform.Find("PlayUpdate"));
        }

        [TestCase("OnApplicationPause", true)]
        [TestCase("OnApplicationFocus", false)]
        public void VisitingPlayAndRetryingCannotUnlockOldProcess(string callback, bool away)
        {
            _store.Reply = Result.Required;
            var check = _gate.Verify(_store, () => false);
            Assert.True(check.MoveNext());
            Assert.True(_gate.transform.Find("PlayUpdate").GetComponent<Image>().raycastTarget);
            Button("업데이트").onClick.Invoke();
            Assert.AreEqual(1, _store.Visits);
            // 편집 모드에서는 SendMessage로 앱 생명주기 이벤트를 보낼 수 없다.
            var notify = typeof(PlayUpdateGate).GetMethod(callback, BindingFlags.Instance | BindingFlags.NonPublic);
            notify.Invoke(_gate, new object[] { away });
            notify.Invoke(_gate, new object[] { !away });
            Assert.True(check.MoveNext());
            Assert.AreEqual(2, _store.Requests);
            _store.Reply = Result.Current;
            Button("다시 확인").onClick.Invoke();
            Assert.True(check.MoveNext());
            Assert.AreEqual(3, _store.Requests);
            Assert.AreEqual(2, _gate.GetComponentsInChildren<Button>().Length);
        }

        [TestCase(Result.Pending)]
        [TestCase(Result.Error)]
        public void TimeoutOrErrorRequiresSuccessfulRetry(Result reply)
        {
            _store.Reply = reply;
            _store.CanOpen = false;
            var check = _gate.Verify(_store, () => false, 0f);
            Assert.True(check.MoveNext());
            Button("업데이트").onClick.Invoke();
            Assert.True(_gate.GetComponentsInChildren<Text>().Any(t => t.text.Contains("스토어를 열 수 없어요")));
            Assert.True(check.MoveNext());
            _store.Reply = Result.Current;
            Button("다시 확인").onClick.Invoke();
            Assert.False(check.MoveNext());
            Assert.AreEqual(2, _store.Requests);
            Assert.False(_gate.transform.Find("PlayUpdate").gameObject.activeSelf);
        }

        [Test]
        public void ReconnectionDiscardsPendingRequest()
        {
            bool offline = true;
            var check = _gate.Verify(_store, () => offline);
            Assert.True(check.MoveNext());
            Assert.Zero(_store.Requests);
            offline = false;
            Assert.True(check.MoveNext());
            Assert.AreEqual(1, _store.Requests);
            offline = true;
            _store.Reply = Result.Current;
            Assert.True(check.MoveNext());
            offline = false;
            Assert.False(check.MoveNext());
            Assert.AreEqual(2, _store.Requests);
        }
    }
}
