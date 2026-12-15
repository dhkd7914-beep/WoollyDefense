using UnityEngine;
using UnityEngine.EventSystems;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    public partial class GameRoot
    {
        // 광고 재고나 서버 응답은 판정에 쓰지 않는다. 기기가 보고한 연결 상태만 확인한다.
        const float ConnectionInterval = 0.5f;
        float _nextConnectionCheck;
        bool _offline;
        RectTransform _connectionNotice;

        // 전투 외에도 판정, 만남, 돌림판 등은 실제 시간을 쓰는 코루틴으로 진행된다.
        internal static float PlayDelta => I != null && I._offline ? 0f : Time.unscaledDeltaTime;

#if UNITY_EDITOR
        NetworkReachability _editorNetwork = NetworkReachability.ReachableViaLocalAreaNetwork;
        public void SimulateNetwork(NetworkReachability state)
        {
            _editorNetwork = state;
            _nextConnectionCheck = 0f;
        }
#endif

        void OnApplicationFocus(bool focused)
        {
            if (focused) _nextConnectionCheck = 0f;
        }

        void CheckConnection()
        {
            if (Time.unscaledTime < _nextConnectionCheck) return;
            _nextConnectionCheck = Time.unscaledTime + ConnectionInterval;
#if UNITY_EDITOR
            var state = _editorNetwork;
#elif UNITY_ANDROID || UNITY_IOS
            var state = Application.internetReachability;
#else
            var state = NetworkReachability.ReachableViaLocalAreaNetwork;
#endif
            bool offline = state == NetworkReachability.NotReachable;
            if (_offline == offline) return;
            _offline = offline;
            if (offline)
            {
                (_screen as InGameScreen)?.View.CancelInput();
                EventSystem.current?.SetSelectedGameObject(null);
                if (_connectionNotice == null) _connectionNotice = BuildConnectionNotice();
                _connectionNotice.SetAsLastSibling();
            }
            else (_screen as LobbyScreen)?.OnResume();
            _connectionNotice.gameObject.SetActive(offline);
            _gameInput.interactable = !offline && !IsLoading;
            if (offline) _gameInput.blocksRaycasts = false;
        }

        RectTransform BuildConnectionNotice()
        {
            // 로딩, 팝업, 전투 칸까지 가리는 별도 층. 사용자가 열어 둔 일시 정지 창은 그대로 둔다.
            var shade = UIK.Box(UiRoot, Pal.Dim, 0f, "ConnectionPause");
            shade.raycastTarget = true;
            shade.rectTransform.Fill();
            var panel = UIK.Panel(shade.transform, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            LobbyKit.Outer(panel).AtCenter(0f, 0f, 300f, 144f);
            UIK.Label(panel.transform, "인터넷 연결이 끊겼어요", 19, Pal.Ink)
                .rectTransform.AtCenter(0f, 35f, 276f, 28f);
            UIK.Box(panel.transform, Pal.CardCreamLine, 1f).rectTransform.AtCenter(0f, 11f, 246f, 1f);
            UIK.BodyLabel(panel.transform, "와이파이나 모바일 데이터를 켜 주세요.", 14, Pal.Ink)
                .rectTransform.AtCenter(0f, -12f, 280f, 24f);
            UIK.Label(panel.transform, "연결되면 자동으로 이어서 진행합니다.", 13, Pal.GreenDark)
                .rectTransform.AtCenter(0f, -37f, 280f, 22f);
            return shade.rectTransform;
        }
    }
}
