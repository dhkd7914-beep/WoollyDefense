using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections;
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
    public partial class GameRoot : MonoBehaviour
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
                if (!_profileReady || !Ads.BannerReserved) return 0f;
                float h = BannerPx();
                return h > 0f ? h + DB.RuleInt("BannerGapDp", 6) * PxPerDp : 0f;
            }
        }

        const string BannerPref = "wd.bannerPx.";
        float _bannerPx;
        int _bannerPxWidth;

        /// <summary>
        /// 배너 높이 (화면 픽셀). SDK 배너가 아직 안 떴으면 지난번 실제 높이(없으면 어림값)만큼 자리를 비워 둔다 —
        /// 배너가 늦게 떠서 화면이 밀리면 누르려던 자리에 광고가 와 잘못 누르게 된다 (AdMob 실수 클릭 정책).
        /// 전투 진입 전부터 예약한 고정 배너는 로딩 중에도 같은 높이를 사용한다. 적응형은 기존 높이 규칙을 따른다.
        /// </summary>
        float BannerPx()
        {
            var provider = Ads.Provider;
            if (provider is IFixedBannerSlot slot && slot.FixedBannerHeightPx > 0f)
                return slot.FixedBannerHeightPx;
            float h = provider.BannerHeightPx;
            if (!provider.DrawsBanner) return h > 0f ? h : DB.RuleInt("BannerSimHeightDp", 50) * PxPerDp;
            if (_bannerPxWidth != Screen.width)
            {
                _bannerPxWidth = Screen.width;
                _bannerPx = PlayerPrefs.GetFloat(BannerPref + Screen.width, 0f);
            }
            if (h > 0f)
            {
                if (Mathf.Abs(h - _bannerPx) > 0.5f) PlayerPrefs.SetFloat(BannerPref + Screen.width, _bannerPx = h);
                return h;
            }
            return _bannerPx > 0f ? _bannerPx : Ads.ExpectedBannerPx(Screen.safeArea.width, Screen.height, Screen.dpi);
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
            _loading?.Fit(safe);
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
        LoadingScreen _loading;
        CanvasGroup _gameInput;
        bool _profileReady;
        public bool IsLoading => _loading != null;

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
            // 모바일 화면 꺼짐 — 전투(인게임) 중에만 꺼지지 않게, 로비는 기기 설정대로 (Update 의 UpdateSleep)
            UIK.Init(this);
            SetupCamera();
            SetupCanvas();
        }

        void SetupServices()
        {
            Ads.BeginRewardPeriod();
            Sound.Init(gameObject);
            if (QaBot.Requested || AutoPilot.Requested) Ads.Provider = new InstantAdProvider();
            else
            {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                Ads.Provider = Ads.CreateMobileProvider();
#else
                Ads.Provider = new SimulatedAdProvider();
#endif
            }
        }

        IEnumerator Start()
        {
            CheckConnection();
            while (_offline) yield return null;
            OpenLoading("양털 수비대", "마을 지도를 펼치는 중");
#if UNITY_ANDROID && !UNITY_EDITOR && WOOLLY_STORE
            yield return PlayUpdateGate.RequireCurrent(_loading, () => _offline);
#endif
            var title = TitleScreen.Create(_loading.Group);
            try
            {
                yield return null;
                DB.Load();
                _loading.SetStep("모험 기록을 읽는 중", 0.25f);
                yield return null;
                Outgame.Load();
                _profileReady = true;
                while (_offline) yield return null;
                SetupServices();
                _loading.SetStep("야영지를 준비하는 중", 0.5f);
                yield return Sound.PrepareBgm("Bgm_Lobby", p => _loading.SetProgress(0.5f + 0.25f * p));
                if (title != null)
                {
                    Sound.Bgm("Bgm_Lobby");
                    yield return title.Present();
                    while (_offline) yield return null;
                }
                _loading.SetStep("야영지를 여는 중", 0.75f);
                yield return null;
                ShowLobby();
                if (title != null) yield return null; // 첫 로비 생성에 걸린 시간을 페이드에서 제외한다.
                yield return RevealScreen();
            }
            finally
            {
                if (_screen != null) CloseLoading();
                else
                {
                    if (title != null) title.gameObject.SetActive(false);
                    _loading?.SetStep("게임을 열 수 없습니다. 앱을 다시 실행해 주세요.", 0f);
                }
            }
            if (AutoPilot.Requested) gameObject.AddComponent<AutoPilot>();
            if (QaBot.Requested) gameObject.AddComponent<QaBot>();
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
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            FitCanvas(scaler, SafeViewport);
            scaler.referencePixelsPerUnit = 100f;
            cgo.AddComponent<GraphicRaycaster>();
            UiRoot = (RectTransform)cgo.transform;

            // 세로 화면 밖(태블릿 · 에디터 가로 Game 뷰)은 검은 바탕 + 가운데 세로 컬럼 (최대 400dp)
            // 전체 화면 바탕을 깔면 전투 카메라를 덮으므로, 컬럼 바깥 좌우 여백에만 깐다
            _backL = UIK.Box(UiRoot, Color.black, 0f, "SideL").rectTransform;
            _backR = UIK.Box(UiRoot, Color.black, 0f, "SideR").rectTransform;
            var safe = UIK.Node("Safe", UiRoot);
            _safe = safe;
            _gameInput = UIK.Group(safe);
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
            // 손가락은 누르고 있는 동안에도 조금 움직인다 — 화면이 촘촘한 폰에서 길게 누르기가 끌기로 바뀌지 않게 8dp 까지는 누른 것으로 본다
            var events = FindAnyObjectByType<EventSystem>();
            events.pixelDragThreshold = Mathf.Max(events.pixelDragThreshold, Mathf.RoundToInt(8f * Screen.dpi / 160f));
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
            _bannerSlot.gameObject.SetActive(Ads.BannerVisible && !Ads.Provider.DrawsBanner);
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
            if (paused) RewardedAdSession.Active?.Advance(0f, false);
            else _nextConnectionCheck = 0f;
            if (!_profileReady) return;
            if (paused) Outgame.Save();
            // 돌아왔을 때 — 로비면 자정이 지났는지 · 스태미나 · 남은 시간을 바로 확인
            else (_screen as LobbyScreen)?.OnResume();
        }

        int _sleep = int.MinValue;

        /// <summary>전투(인게임) 화면에서만 화면이 꺼지지 않게 — 로비 · 메뉴는 기기 설정대로.</summary>
        void UpdateSleep()
        {
            int want = !_offline && _screen is InGameScreen ? SleepTimeout.NeverSleep : SleepTimeout.SystemSetting;
            if (want == _sleep) return;
            _sleep = want;
            Screen.sleepTimeout = want;
        }

        static void FitCanvas(CanvasScaler scaler, Rect viewport)
        {
            float aspect = Screen.width * viewport.width / Mathf.Max(1f, Screen.height * viewport.height);
            // 화면이 정사각형에 가까워질수록 고정 높이 패널과 전투가 쓸 세로 공간을 늘린다.
            float wide = Mathf.InverseLerp(360f / 640f, 3f / 4f, aspect);
            float height = Mathf.Lerp(640f, 720f, wide);
            scaler.referenceResolution = new Vector2(360f / viewport.width, height / viewport.height);
        }

        int _lastScreenWidth, _lastScreenHeight;
        void Update()
        {
            CheckConnection();
            RewardedAdSession.Active?.Advance(Mathf.Min(Time.unscaledDeltaTime, 0.25f), Application.isFocused);
            if (_profileReady && Ads.UpdateRewardPeriod(Time.realtimeSinceStartupAsDouble))
            {
                if (_screen is LobbyScreen current)
                {
                    Ads.UpdateBanner(false);
                    current.RebuildPage();
                    LobbyPopup.RefreshAll();
                }
                Toast("무료 지급 기간이 끝났어요. 이제 광고를 보면 보상을 받을 수 있어요.", 4f);
            }
            if (_profileReady && !_offline) RunTelemetry.Flush(this);
            Sound.Tick(Time.unscaledDeltaTime);
            Rect viewport = SafeViewport;
            if (Screen.width != _lastScreenWidth || Screen.height != _lastScreenHeight || viewport != _lastViewport)
            {
                _lastScreenWidth = Screen.width;
                _lastScreenHeight = Screen.height;
                _lastViewport = viewport;
                FitCanvas(Canvas.GetComponent<CanvasScaler>(), viewport);
            }
            UpdateColumn();
            UpdateBanner();
            if (_offline) { UpdateSleep(); return; }
            UpdateAdBlock();
            if (IsLoading) return;
            _screen?.Tick(Time.unscaledDeltaTime);
            UpdateSleep();
            // 로비: ESC · Android 뒤로 가기 — 맨 위 팝업 하나만 (꼭 골라야 하는 팝업은 무시), 아무것도 없으면 종료 확인
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (_screen is LobbyScreen lobby && kb != null && kb.escapeKey.wasPressedThisFrame)
                lobby.HandleBack();
        }

        // 열어 둔 전투·뽑기 결과 창도 기간이 끝나면 광고 버튼으로 돌아간다. 수령 완료 표시는 유지한다.
        public void FreeRewardLabel(UIButton button, string free, Image play = null)
        {
            if (!Ads.FreeRewards) return;
            var label = button.Label;
            string normal = label.text;
            label.text = free;
            if (play != null) play.gameObject.SetActive(false);
            StartCoroutine(Restore());

            IEnumerator Restore()
            {
                while (label != null && Ads.FreeRewards && label.text == free) yield return null;
                if (label == null || label.text != free) yield break;
                label.text = normal;
                if (play != null) play.gameObject.SetActive(true);
            }
        }

        float _adBlock;
        const float AdBlockLimit = 10f;

        /// <summary>
        /// 광고를 부른 뒤 광고 창이 앞에 나오기 전까지의 짧은 순간에 다른 버튼(포기 · 확인 등)이 눌려 보상을 놓치지 않게 게임 화면 입력을 막는다.
        /// 광고 창이 닫혔다는 신호가 끝내 오지 않아도 게임이 잠기지 않게, 게임이 앞에 떠 있는 시간으로 10초까지만 막는다.
        /// </summary>
        void UpdateAdBlock()
        {
            if (IsLoading) return;   // 화면 전환이 입력을 막는 중
            _adBlock = Ads.Busy ? _adBlock + Mathf.Min(Time.unscaledDeltaTime, 0.1f) : 0f;
            bool open = !Ads.Busy || _adBlock > AdBlockLimit;
            if (_gameInput.blocksRaycasts != open) _gameInput.blocksRaycasts = open;
        }

        // ------------------------------------------------------------------ 화면 전환

        public ScreenBase Current => _screen;

        void OpenLoading(string title, string step)
        {
            _loading = new LoadingScreen(UiRoot, _safe, SafeViewport, title);
            _loading.SetStep(step, 0f);
            _gameInput.interactable = false;
            _gameInput.blocksRaycasts = false;
            EventSystem.current?.SetSelectedGameObject(null);
        }

        IEnumerator RevealScreen()
        {
            _loading.SetProgress(1f);
            yield return UIK.Fade(_loading.Group, 0f, 0.16f);
        }

        void CloseLoading()
        {
            if (_loading == null) return;
            _loading.Group.gameObject.SetActive(false);
            Destroy(_loading.Group.gameObject);
            _loading = null;
            _gameInput.interactable = !_offline;
            _gameInput.blocksRaycasts = !_offline;
        }

        internal void Travel(StageRow stage, bool toLobby, System.Action arrive, string step = null)
        {
            if (IsLoading) return;
            OpenLoading(toLobby ? "야영지로 귀환" : DB.Text(stage.NameKey),
                step ?? (toLobby ? "야영지로 돌아가는 중" : "수비대가 출정하는 중"));
            StartCoroutine(LoadDestination(stage, toLobby, arrive));
        }

        IEnumerator LoadDestination(StageRow stage, bool toLobby, System.Action arrive)
        {
            try
            {
                yield return null;
                yield return Sound.PrepareBgm(toLobby ? "Bgm_Lobby" : Sound.BattleTheme(stage.StageIndex), p => _loading.SetProgress(0.5f * p));
                _loading.SetStep(toLobby ? "야영지를 여는 중" : "전장을 여는 중", 0.5f);
                yield return null;
                while (_offline) yield return null;
                arrive();
                yield return RevealScreen();
            }
            finally { CloseLoading(); }
        }

        /// <summary>화면을 바꾼다. 새 화면이 만들어지면서 띄운 팝업(이어 하기의 부활 창 등)은 남기고, 이전 화면의 팝업만 치운다.</summary>
        void Swap(System.Func<ScreenBase> make)
        {
            var old = new System.Collections.Generic.List<Transform>();
            foreach (Transform child in PopupLayer) old.Add(child);
            var next = make();
            _screen?.Dispose();
            foreach (var child in old)
                if (child != null)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            if (_toast != null) LobbyKit.Kill(_toast);
            _toast = null;
            _screen = next;
            var screenFade = UIK.Group(next.Root);
            screenFade.alpha = 0f;
            UIK.Run(UIK.Fade(screenFade, 1f, 0.18f));
        }

        public void ShowLobby()
        {
            Sound.Bgm("Bgm_Lobby");
            Ads.UpdateBanner(false);   // AdPlacement BN_Top.ShowInLobby — 화면을 만들기 전에 띠 높이를 정해 둔다
            SetSideBars(0f);
            Cam.enabled = false;
            Swap(() => new LobbyScreen(ScreenLayer));
            // 이어 하기 제안은 화면을 바꾼 뒤에 띄운다 (이전 로비를 정리할 때 로비 팝업이 모두 닫힌다)
            (_screen as LobbyScreen)?.OfferResume();
        }

        /// <summary>저장해 둔 런 이어 하기 (스태미나는 이미 썼으므로 다시 쓰지 않음).</summary>
        public bool ResumeRun(RunSave sv)
        {
            if (sv == null || !sv.CanResume) return false;
            Sound.Bgm(Sound.BattleTheme(sv.Stage.StageIndex));
            Ads.UpdateBanner(true);
            UpdateColumn();
            Cam.enabled = true;
            Swap(() => new InGameScreen(ScreenLayer, sv.Stage, sv.Loadout.ToLoadout(), sv));
            return true;
        }

        /// <summary>로비 시작 버튼 — 스태미나를 쓰고 1일차로 바로 입장 (로딩 최소화).</summary>
        public bool StartRun(StageRow stage)
        {
            // 저장된 런이 남아 있으면 새 런으로 덮어쓰지 않는다 (경험치 · 최고 일수 · 미션 정산이 사라짐) — 이어 하기 / 포기를 다시 묻는다
            if (RunSave.Exists && _screen is LobbyScreen lobby && lobby.OfferResume()) return false;
            if (!Outgame.StagePlayable(stage))
            {
                Toast(Outgame.StageUnlocked(stage) ? "이미 클리어한 스테이지입니다" : "아직 잠긴 스테이지입니다");
                return false;
            }
            var loadout = Outgame.StartRun(stage, InGameScreen.ForcedSeed ?? System.Environment.TickCount);
            if (loadout == null)
            {
                Toast(Outgame.P.Stamina < stage.StaminaCost ? "스태미나가 부족합니다" : "모험을 저장하지 못했습니다. 다시 시도해 주세요");
                return false;
            }
            Cam.enabled = true;
            Sound.Bgm(Sound.BattleTheme(stage.StageIndex));
            Ads.UpdateBanner(true);   // AdPlacement BN_Top.ShowInBattle
            UpdateColumn();
            Swap(() => new InGameScreen(ScreenLayer, stage, loadout, Outgame.P.EntryCheckpoint));
            return true;
        }

        // ------------------------------------------------------------------ 토스트

        RectTransform _toast;

        public void Toast(string msg, float seconds = 1.6f, Sprite icon = null)
        {
            var box = UIK.Panel(ToastLayer, Pal.PanelDark.A(0.92f), Pal.Outline, 10f);
            var rt = (RectTransform)box.transform.parent;
            if (_toast != null) LobbyKit.Kill(_toast);
            _toast = rt;
            var group = UIK.Group(rt);
            group.blocksRaycasts = false;
            float width = Mathf.Min(292f, CanvasWidth - 16f);
            float left = icon != null ? 44f : 12f;
            var t = UIK.Label(box.transform, msg, 13, Color.white, icon != null ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter);
            t.rectTransform.Fill(left, 5f, 12f, 5f);
            float height = t.cachedTextGeneratorForLayout.GetPreferredHeight(msg,
                t.GetGenerationSettings(new Vector2(width - left - 12f, 0f))) / t.pixelsPerUnit;
            // 전투 화면은 왼쪽 위 웨이브 · 보스 띠 (위에서 43~66) 아래로 내린다 — 부활 알림이 보스 띠를 덮던 문제 (2026-12-10)
            // 결과 · 패배 창이 떠 있으면 창 위쪽 리본을 덮지 않게 화면 아래쪽에 띄운다 — '보상 2배' 알림이 '생존 성공' 리본을 가리던 문제 (2026-12-10)
            if (_screen is InGameScreen ig && ig.ResultPopupOpen) rt.AtBottom(0f, 30f, width, Mathf.Max(40f, height + 14f));
            else rt.AtTop(0f, _screen is InGameScreen ? 74f : 54f, width, Mathf.Max(40f, height + 14f));
            if (icon != null)
            {
                var pic = UIK.Pic(box.transform, icon, "Item");
                pic.rectTransform.AtAnchor(0f, 0.5f, 24f, 0f, 28f, 28f);
                UIK.Pop(pic.rectTransform, 0.75f, 0.22f);
            }
            UIK.SlideIn(rt, Vector2.down * 8f, 0.16f);
            UIK.Run(DismissToast(rt, group, Mathf.Max(seconds, Mathf.Min(3.2f, msg.Length * 0.055f))));
        }

        System.Collections.IEnumerator DismissToast(RectTransform rt, CanvasGroup group, float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            if (rt == null || rt != _toast) yield break;
            yield return UIK.Fade(group, 0f, 0.16f);
            if (rt == null || rt != _toast) yield break;
            _toast = null;
            LobbyKit.Kill(rt);
        }
    }
}
