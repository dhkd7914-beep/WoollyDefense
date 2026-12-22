using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    // 시작 로딩 화면에만 붙는다. 최신 버전 확인이 끝나기 전에는 타이틀을 만들지 않는다.
    public sealed class PlayUpdateGate : MonoBehaviour
    {
        public enum Result { Pending = 0, Current = 1, Required = 2, Error = 3 }

        public interface IStore
        {
            void Begin();
            Result Poll();
            bool OpenStore();
        }

#if UNITY_ANDROID
        sealed class GooglePlay : IStore, IDisposable
        {
            const string Bridge = "com.wkh.woollydefense.PlayUpdateBridge";
            AndroidJavaObject _request;

            public void Begin()
            {
                Dispose();
                _request = new AndroidJavaObject(Bridge, UnityEngine.Android.AndroidApplication.currentContext);
            }

            public Result Poll() => (Result)_request.Call<int>("poll");

            public bool OpenStore()
            {
                using (var api = new AndroidJavaClass(Bridge))
                    return api.CallStatic<bool>("openStore", UnityEngine.Android.AndroidApplication.currentContext);
            }

            public void Dispose()
            {
                _request?.Dispose();
                _request = null;
            }
        }

        internal static IEnumerator RequireCurrent(LoadingScreen loading, Func<bool> offline)
        {
            loading.SetStep("구글 플레이에서 버전을 확인하는 중", 0f);
            var gate = loading.Group.gameObject.AddComponent<PlayUpdateGate>();
            using (var store = new GooglePlay())
                yield return gate.Verify(store, offline);
            loading.SetStep("마을 지도를 펼치는 중", 0f);
        }
#endif

        GameObject _notice;
        Text _heading, _body;
        bool _retry, _away;

        void OnApplicationPause(bool paused) => TrackReturn(paused);
        void OnApplicationFocus(bool focused) => TrackReturn(!focused);

        void TrackReturn(bool away)
        {
            if (!away && _away) _retry = true;
            _away = away;
        }

        public IEnumerator Verify(IStore store, Func<bool> offline, float timeout = 12f)
        {
            bool required = false;
            while (true)
            {
                if (_notice != null) _notice.SetActive(false);
                while (offline()) yield return null;
                _retry = false;
                float end = Time.realtimeSinceStartup + timeout;
                Result result = Result.Pending;
                try { store.Begin(); }
                catch (Exception e) { Debug.LogWarning(e.Message); result = Result.Error; }
                while (result == Result.Pending && !offline() && !_retry)
                {
                    try { result = store.Poll(); }
                    catch (Exception e) { Debug.LogWarning(e.Message); result = Result.Error; }
                    if (result != Result.Pending || Time.realtimeSinceStartup >= end) break;
                    yield return new WaitForSecondsRealtime(0.2f);
                }
                if (offline() || _retry) continue;

                // 설치 시 Android가 앱을 다시 시작한다. 스토어 방문이나 재조회만으로 기존 앱을 풀지 않는다.
                if (result == Result.Required) required = true;
                if (result == Result.Current && !required) yield break;
                if (_notice == null) BuildNotice(store);
                _heading.text = required ? "새 버전이 나왔어요" : "버전을 확인할 수 없어요";
                _body.text = required
                    ? "구글 플레이에서 업데이트한 뒤\n게임을 다시 시작해 주세요."
                    : "인터넷 연결과 구글 플레이 로그인 상태를\n확인한 뒤 다시 시도해 주세요.";
                _notice.SetActive(true);
                while (!_retry && !offline()) yield return null;
            }
        }

        void BuildNotice(IStore store)
        {
            var shade = UIK.Box(transform, Pal.Dim, 0f, "PlayUpdate");
            shade.raycastTarget = true;
            shade.rectTransform.Fill();
            _notice = shade.gameObject;
            var panel = UIK.Panel(shade.transform, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            LobbyKit.Outer(panel).AtCenter(0f, 0f, 310f, 194f);
            _heading = UIK.Label(panel.transform, "", 19f, Pal.Ink).OneLine();
            _heading.rectTransform.AtCenter(0f, 58f, 280f, 30f);
            _body = UIK.BodyLabel(panel.transform, "", 14f, Pal.Ink);
            _body.rectTransform.AtCenter(0f, 9f, 282f, 54f);
            UIK.Button(panel.transform, "다시 확인", Pal.Blue, Pal.BlueDark, 15f, () => _retry = true)
                .Rt.AtCenter(-71f, -52f, 124f, 46f);
            UIK.Button(panel.transform, "업데이트", Pal.Green, Pal.GreenDark, 16f, () =>
            {
                try { if (store.OpenStore()) return; }
                catch (Exception e) { Debug.LogWarning(e.Message); }
                _body.text = "스토어를 열 수 없어요.\n구글 플레이에서 양털 수비대를 검색해 주세요.";
            }).Rt.AtCenter(68f, -52f, 130f, 46f);
        }
    }
}
