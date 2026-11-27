using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    /// <summary>화면 하나 (로비 / 인게임). Root 아래에 자기 UI 를 만든다.</summary>
    public abstract class ScreenBase
    {
        public RectTransform Root;
        protected ScreenBase(RectTransform parent, string name)
        {
            Root = UIK.Node(name, parent);
            Root.Fill();
        }
        public virtual void Tick(float dt) { }
        public virtual void Dispose()
        {
            if (Root != null) Object.Destroy(Root.gameObject);
        }
    }

    /// <summary>
    /// 게임 시작점. 데이터 · 저장 데이터를 읽고 카메라 · 캔버스 · 이벤트 시스템을 만든 뒤 로비 ↔ 인게임을 전환한다.
    /// Main 씬에 붙어 있지만, 다른 씬에서 Play 해도 자동으로 만들어진다.
    /// </summary>
    public class GameRoot : MonoBehaviour
    {
        public static GameRoot I { get; private set; }

        public Camera Cam { get; private set; }
        public Canvas Canvas { get; private set; }
        public RectTransform UiRoot { get; private set; }
        public RectTransform ScreenLayer { get; private set; }
        public RectTransform PopupLayer { get; private set; }
        public RectTransform ToastLayer { get; private set; }
        /// <summary>광고 화면 (시뮬레이션) — 배너 띠까지 화면 전체를 덮는 맨 위 층.</summary>
        public RectTransform AdLayer { get; private set; }
        public const float MaxColumn = 400f;
        RectTransform _safe, _backL, _backR, _banner, _bannerSlot;

        /// <summary>
        /// 게임이 쓰는 화면 영역 (뷰포트 비율) — 노치(안전 영역)와 상단 배너 띠를 뺀 곳.
        /// 로비 · 인게임 UI 컬럼과 전투 카메라가 모두 이 영역을 기준으로 잡히므로, 배너가 켜지면 전부 그만큼 내려온다.
        /// </summary>
        public Rect SafeViewport
        {
            get
            {
                var rect = Screen.safeArea;
                if (rect.width < 1 || rect.height < 1) return new Rect(0, 0, 1, 1);
                float top = Mathf.Min(BannerReservePx, rect.height * 0.3f);
                rect.height -= top;
                return new Rect(rect.x / Screen.width, rect.y / Screen.height, rect.width / Screen.width, rect.height / Screen.height);
            }
        }

        /// <summary>dp → 화면 픽셀 (배너 띠 계산용, 캔버스 배율과 무관하게 안전 영역 기준).</summary>
        static float PxPerDp
        {
            get
            {
                var r = Screen.safeArea;
                if (r.width < 1 || r.height < 1) r = new Rect(0, 0, Screen.width, Screen.height);
                return Mathf.Max(0.1f, Mathf.Min(r.width / 360f, r.height / 640f));
            }
        }

        /// <summary>
        /// 상단 배너가 차지하는 높이 (화면 픽셀) — SDK 배너 높이 (없으면 GameRule BannerSimHeightDp)
        /// + 아래 빈 띠 BannerGapDp (배너와 버튼이 붙어 실수 클릭이 나지 않게 · AdMob 정책).
        /// </summary>
        public float BannerReservePx
        {
            get
            {
                if (!Ads.BannerVisible) return 0f;
                float h = Ads.Provider.BannerHeightPx;
                if (h <= 0f) h = DB.RuleInt("BannerSimHeightDp", 50) * PxPerDp;
                return h + DB.RuleInt("BannerGapDp", 6) * PxPerDp;
            }
        }
        public float CanvasHeight => _safe != null ? _safe.rect.height : UiRoot.rect.height;
        /// <summary>게임 UI 컬럼 폭 (dp). 세로 폰은 화면 전체 폭과 같다.</summary>
        public float CanvasWidth => _safe != null ? _safe.rect.width : UiRoot.rect.width;
        public float FullWidth => UiRoot.rect.width;

        Rect _lastViewport;
        float _sideBarDp;

        /// <summary>양옆 검은 띠 높이 (dp). 0 = 화면 전체 (로비), 전투 중에는 아래 UI 띠 높이만.</summary>
        public void SetSideBars(float bottomDp)
        {
            _sideBarDp = Mathf.Max(0f, bottomDp);
            UpdateColumn();
        }

        void UpdateColumn()
        {
            if (_safe == null) return;
            Rect safe = SafeViewport;
            _safe.anchorMin = new Vector2(safe.center.x, safe.yMin);
            _safe.anchorMax = new Vector2(safe.center.x, safe.yMax);
            float w = Mathf.Min(UiRoot.rect.width * safe.width, MaxColumn);
            if (w <= 1f) w = 360f;
            if (Mathf.Abs(_safe.sizeDelta.x - w) > 0.1f) _safe.sizeDelta = new Vector2(w, 0f);
            float side = Mathf.Max(0f, UiRoot.rect.width * safe.center.x - w / 2f);
            float right = Mathf.Max(0f, UiRoot.rect.width - side - w);
            if (_backL != null)
            {
                // 전투 중에는 아래 UI 띠 옆만 가리고, 위쪽은 넓어진 맵이 보이게 둔다 (UI 기획서 p.04 태블릿)
                bool band = _sideBarDp > 0f;
                _backL.anchorMin = new Vector2(0f, 0f); _backL.anchorMax = new Vector2(0f, band ? 0f : 1f);
                _backL.pivot = new Vector2(0f, band ? 0f : 0.5f);
                _backL.sizeDelta = new Vector2(side + 1f, band ? _sideBarDp + safe.yMin * UiRoot.rect.height : 0f);
                _backL.anchoredPosition = Vector2.zero;
                _backR.anchorMin = new Vector2(1f, 0f); _backR.anchorMax = new Vector2(1f, band ? 0f : 1f);
                _backR.pivot = new Vector2(1f, band ? 0f : 0.5f);
                _backR.sizeDelta = new Vector2(right + 1f, band ? _sideBarDp + safe.yMin * UiRoot.rect.height : 0f);
                _backR.anchoredPosition = Vector2.zero;
                _backL.gameObject.SetActive(side > 0.5f);
                _backR.gameObject.SetActive(right > 0.5f);
            }
        }

        ScreenBase _screen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoBoot()
        {
            if (FindAnyObjectByType<GameRoot>() != null) return;
            new GameObject("GameRoot").AddComponent<GameRoot>();
        }

        void Awake()
        {
            if (I != null && I != this) { Destroy(gameObject); return; }
            I = this;
            Application.targetFrameRate = 60;
            // 모바일: 전투 중 화면이 꺼지지 않게
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            DB.Load();
            Outgame.Load();
            UIK.Init(this);
            SetupCamera();
            SetupCanvas();
            Sound.Init(gameObject);
            // 광고 — 기기(Android · iOS)에 AdMob 연결부가 있으면 AdMob (동의 창 → 초기화), 없으면 가짜 광고 화면.
            // QA 봇 · 자동 진행은 기다리지 않게 바로 보상
            Ads.Provider = QaBot.Requested || AutoPilot.Requested ? new InstantAdProvider()
                : Ads.NativeFactory?.Invoke() ?? new SimulatedAdProvider();
        }

        void Start()
        {
            if (AutoPilot.Requested) gameObject.AddComponent<AutoPilot>();
            if (QaBot.Requested) gameObject.AddComponent<QaBot>();
            ShowLobby();
        }

        void SetupCamera()
        {
            Cam = Camera.main;
            if (Cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                Cam = go.AddComponent<Camera>();
                go.AddComponent<UniversalAdditionalCameraData>();
            }
            Cam.orthographic = true;
            Cam.clearFlags = CameraClearFlags.SolidColor;
            Cam.backgroundColor = Pal.Hex("1d1b24");
            Cam.transform.position = new Vector3(0f, 5f, -10f);
            Cam.nearClipPlane = 0.1f;
            Cam.farClipPlane = 100f;
            if (Cam.GetComponent<Physics2DRaycaster>() == null) Cam.gameObject.AddComponent<Physics2DRaycaster>();
            // 전투 카메라 뷰포트 밖(넓은 화면 양옆 등)을 늘 어둡게 지워 두는 배경 카메라
            if (GameObject.Find("Bg Camera") == null)
            {
                var bgo = new GameObject("Bg Camera");
                var bc = bgo.AddComponent<Camera>();
                bgo.AddComponent<UniversalAdditionalCameraData>();
                bc.depth = Cam.depth - 1;
                bc.cullingMask = 0;
                bc.clearFlags = CameraClearFlags.SolidColor;
                bc.backgroundColor = Cam.backgroundColor;
                bc.orthographic = true;
                DontDestroyOnLoad(bgo);
            }

            if (FindAnyObjectByType<Light2D>() == null)
            {
                var lg = new GameObject("Global Light 2D");
                var l = lg.AddComponent<Light2D>();
                l.lightType = Light2D.LightType.Global;
                l.intensity = 1f;
                l.color = Color.white;
            }
        }

        void SetupCanvas()
        {
            var cgo = new GameObject("UI", typeof(RectTransform));
            Canvas = cgo.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = 10;
            var scaler = cgo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(360f, 640f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            // 세로가 긴 화면은 폭 기준 (늘어난 높이는 전투 영역이 가져감), 태블릿처럼 넓은 화면은 높이 기준
            scaler.matchWidthOrHeight = (float)Screen.width / Mathf.Max(1, Screen.height) > 360f / 640f ? 1f : 0f;
            scaler.referencePixelsPerUnit = 100f;
            cgo.AddComponent<GraphicRaycaster>();
            UiRoot = (RectTransform)cgo.transform;

            // 세로 화면 밖(태블릿 · 에디터 가로 Game 뷰)은 검은 바탕 + 가운데 세로 컬럼 (최대 400dp)
            // 전체 화면 바탕을 깔면 전투 카메라를 덮으므로, 컬럼 바깥 좌우 여백에만 깐다
            _backL = UIK.Box(UiRoot, Color.black, 0f, "SideL").rectTransform;
            _backR = UIK.Box(UiRoot, Color.black, 0f, "SideR").rectTransform;
            var safe = UIK.Node("Safe", UiRoot);
            _safe = safe;
            safe.anchorMin = new Vector2(0.5f, 0f);
            safe.anchorMax = new Vector2(0.5f, 1f);
            safe.pivot = new Vector2(0.5f, 0.5f);
            safe.sizeDelta = new Vector2(360f, 0f);
            UpdateColumn();
            ScreenLayer = UIK.Node("Screens", safe);
            ScreenLayer.Fill();
            PopupLayer = UIK.Node("Popups", safe);
            PopupLayer.Fill();
            ToastLayer = UIK.Node("Toasts", safe);
            ToastLayer.Fill();
            BuildBanner();
            AdLayer = UIK.Node("Ads", UiRoot);
            AdLayer.Fill();

            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>();
            }
        }

        // ------------------------------------------------------------------ 상단 배너 띠 (v0.6 BM)

        void BuildBanner()
        {
            _banner = UIK.Node("Banner", UiRoot);
            var band = UIK.Box(_banner, Pal.Hex("1d1b24"), 0f, "Band");
            band.rectTransform.Fill();
            band.raycastTarget = true;   // 띠를 눌러도 아래 게임으로 넘어가지 않게
            _bannerSlot = UIK.Node("Slot", _banner);
            var slot = UIK.Panel(_bannerSlot, Pal.Hex("e9e4dc"), Pal.Hex("8d867c"), 2f, 1.5f, "Placeholder");
            LobbyKit.Outer(slot).Fill();
            var chip = UIK.Box(slot.transform, Pal.Gold, 3f, "AdChip");
            chip.rectTransform.AtAnchor(0f, 0.5f, 17f, 0f, 22f, 13f);
            UIK.Label(chip.transform, "AD", 8, Pal.Ink).rectTransform.Fill();
            var t = UIK.Label(slot.transform, "광고 배너 자리 · 320×50", 10, Pal.Hex("6f675e"));
            t.rectTransform.Fill(30f, 0f, 6f, 0f);
            t.OneLine();
            _banner.gameObject.SetActive(false);
        }

        void UpdateBanner()
        {
            if (_banner == null) return;
            float reserve = Mathf.Min(BannerReservePx, Screen.safeArea.height * 0.3f);
            bool on = reserve > 0.5f;
            if (_banner.gameObject.activeSelf != on) _banner.gameObject.SetActive(on);
            if (!on) return;
            var raw = Screen.safeArea;
            if (raw.width < 1 || raw.height < 1) raw = new Rect(0, 0, Screen.width, Screen.height);
            float H = Mathf.Max(1f, Screen.height), W = Mathf.Max(1f, Screen.width);
            float top = (raw.y + raw.height) / H;
            _banner.anchorMin = new Vector2(raw.x / W, top - reserve / H);
            _banner.anchorMax = new Vector2((raw.x + raw.width) / W, top);
            _banner.offsetMin = _banner.offsetMax = Vector2.zero;
            // 배너 자리 표시 — SDK 가 배너를 그리면 숨기고 어두운 띠만 (광고가 안 채워질 때 빈 띠)
            _bannerSlot.gameObject.SetActive(!Ads.Provider.DrawsBanner);
            float sf = Mathf.Max(0.01f, Canvas.scaleFactor);
            float gapPx = DB.RuleInt("BannerGapDp", 6) * PxPerDp;
            _bannerSlot.anchorMin = _bannerSlot.anchorMax = new Vector2(0.5f, 1f);
            _bannerSlot.pivot = new Vector2(0.5f, 1f);
            _bannerSlot.anchoredPosition = Vector2.zero;
            _bannerSlot.sizeDelta = new Vector2(Mathf.Min(320f * PxPerDp, raw.width) / sf, Mathf.Max(1f, reserve - gapPx) / sf);
        }

        /// <summary>모바일은 백그라운드에서 종료 콜백 없이 꺼질 수 있으므로 나갈 때 아웃게임을 저장한다.</summary>
        void OnApplicationPause(bool paused)
        {
            if (paused) Outgame.Save();
        }

        float _lastAspect;
        void Update()
        {
            Sound.Tick(Time.unscaledDeltaTime);
            Rect viewport = SafeViewport;
            float aspect = Screen.width * viewport.width / Mathf.Max(1f, Screen.height * viewport.height);
            if (Mathf.Abs(aspect - _lastAspect) > 0.001f || viewport != _lastViewport)
            {
                _lastAspect = aspect;
                _lastViewport = viewport;
                var scaler = Canvas.GetComponent<CanvasScaler>();
                scaler.referenceResolution = new Vector2(360f / viewport.width, 640f / viewport.height);
                scaler.matchWidthOrHeight = aspect > 360f / 640f + 0.01f ? 1f : 0f;
            }
            UpdateColumn();
            UpdateBanner();
            _screen?.Tick(Time.unscaledDeltaTime);
            // 로비: ESC · 뒤로 가기로 열린 팝업 닫기
            if (_screen is LobbyScreen && UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame)
                LobbyPopup.CloseAll();
        }

        // ------------------------------------------------------------------ 화면 전환

        public ScreenBase Current => _screen;

        void Swap(ScreenBase next)
        {
            _screen?.Dispose();
            UIK.Clear(PopupLayer);
            _screen = next;
        }

        public void ShowLobby()
        {
            Sound.Bgm("Bgm_Lobby");
            Ads.UpdateBanner(false);   // AdPlacement BN_Top.ShowInLobby — 화면을 만들기 전에 띠 높이를 정해 둔다
            SetSideBars(0f);
            Cam.enabled = false;
            Swap(new LobbyScreen(ScreenLayer));
            // 팝업 층은 Swap 에서 비우므로, 이어 하기 제안은 화면을 바꾼 뒤에 띄운다
            (_screen as LobbyScreen)?.OfferResume();
        }

        /// <summary>저장해 둔 런 이어 하기 (스태미나는 이미 썼으므로 다시 쓰지 않음).</summary>
        public bool ResumeRun(RunSave sv)
        {
            if (sv == null || sv.Stage == null) return false;
            Sound.Bgm("Bgm_Battle");
            Ads.UpdateBanner(true);
            UpdateColumn();
            Cam.enabled = true;
            Swap(new InGameScreen(ScreenLayer, sv.Stage, sv.Loadout.ToLoadout(), sv));
            return true;
        }

        /// <summary>로비 시작 버튼 — 스태미나를 쓰고 1일차로 바로 입장 (로딩 최소화).</summary>
        public bool StartRun(StageRow stage)
        {
            var loadout = Outgame.StartRun(stage);
            if (loadout == null)
            {
                Toast("스태미나가 부족합니다");
                return false;
            }
            Cam.enabled = true;
            Sound.Bgm("Bgm_Battle");
            Ads.UpdateBanner(true);   // AdPlacement BN_Top.ShowInBattle
            UpdateColumn();
            Swap(new InGameScreen(ScreenLayer, stage, loadout));
            return true;
        }

        // ------------------------------------------------------------------ 토스트

        public void Toast(string msg, float seconds = 1.6f)
        {
            var box = UIK.Panel(ToastLayer, Pal.PanelDark.A(0.92f), Pal.Outline, 10f);
            var rt = (RectTransform)box.transform.parent;
            rt.AtCenter(0f, 40f, 260f, 40f);
            var t = UIK.Label(box.transform, msg, 13, Color.white);
            t.rectTransform.Fill(8, 2, 8, 2);
            UIK.Pop(rt, 0.8f, 0.18f);
            UIK.After(seconds, () => { if (rt != null) Destroy(rt.gameObject); });
        }
    }
}
