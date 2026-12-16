using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 인게임 화면 (UI 기획서 03장): 위 = 전투(라인 디펜스) + 상단 HUD, 아래 = 스탯 바 · 로그 · 하단 버튼 (카피바라 고 구조).
    /// </summary>
    public partial class InGameScreen : ScreenBase
    {
        const float StatH = 46f, LogH = 152f, LogToggleH = 32f, ButtonsH = 78f;
        const float PreviewRowH = 25f, PreviewH = 18f + PreviewRowH * 3f + 5f;
        const float JudgeBandH = 90f;
        readonly Queue<LogCard> _recentLog = new Queue<LogCard>(3);
        readonly Text[] _journalPreview = new Text[3];
        bool _logOpen, _wasInBattle;
        float _resultReadTime;
        bool _compactCombat;
        float _previewHeight = PreviewH;
        float RecordH => _logOpen ? LogToggleH : _previewHeight;
        float BottomH => StatH + RecordH + (_compactCombat ? 0f : ButtonsH);
        float BattleInset => BottomH + (_logOpen ? LogH : 0f) + (_judgeShown ? JudgeBandH : 0f);
        RectTransform _journal, _journalToggle;
        Text _journalCaption;

        public readonly RunController RC;
        public readonly StageRow Stage;
        public BattleView View { get; private set; }
        public float Speed { get; private set; } = 1f;
        public RunSettlement Settlement { get; private set; }

        RectTransform _battleArea, _floatLayer, _hud, _bottom;
        Image _flash;
        // HUD
        RectTransform _track;
        Text _waveLabel;
        Image _waveBg, _timerFill;
        RectTransform _timerBar;
        UIButton _speedBtn;
        RectTransform _bossBar;
        Image _bossFill;
        Text _bossText;
        // 스탯 바
        Image _hpFill, _hpTrail;
        Image _heart;
        PrimeTween.Tween _heartBeat;   // 체력 30% 이하 — 하트가 빠르게 뛴다
        float _trailRatio = -1f, _trailHold;
        UICounter _coinCount;
        int _timerSecond = -1;
        Text _hpPct, _hpText, _atkText, _coinText, _minionText;
        RectTransform _hpCell, _atkCell, _coinCell, _minionCell;
        // 로그
        RectTransform _logContent;
        ScrollRect _logScroll;
        readonly Dictionary<LogCard, RectTransform> _cardViews = new Dictionary<LogCard, RectTransform>();
        Text _logHeader;
        bool _logDirty;
        // 하단
        UIButton _mainBtn;
        Image _bossActionIcon;

        RectTransform _bossBanner;
        Rect _lastSafe;
        RectTransform _shopRow;
        RectTransform _choiceListBtn, _choiceIcon, _choiceLabel;
        // 오버레이 (숫자 · 성급 뱃지)
        // lift · width: 강조 문구끼리 겹치면 위로 쌓는 높이와 받침 폭 (숫자는 0)
        readonly List<(RectTransform rt, Text t, Vector2 world, float life, float dur, int target, int damage, float lift, float width)> _floats
            = new List<(RectTransform, Text, Vector2, float, float, int, int, float, float)>();
        sealed class MergeBadge
        {
            public RectTransform Root, Track, Fill;
            public Text Rank;
            public int LastStar = -1;
            public RunMinion Minion;
        }
        readonly MergeBadge[] _starBadges;
        readonly Rect[] _badgeFaceBounds;
        RectTransform _replaceBanner;

        float _lastCanvasH = -1f, _lastCanvasW = -1f;
        bool _resultShown, _settlementStored;
        /// <summary>결과 · 패배 창이 떠 있는지 — 알림을 창 리본과 겹치지 않는 곳에 띄울 때 쓴다 (GameRoot.Toast)</summary>
        public bool ResultPopupOpen => _result != null;
        float _saveRetryAt;
        string _lastShopKey, _lastChoiceKey;
        bool _judgeShown, _overflowShown;

        /// <summary>검증용 (TempoCapture) — 다음 런의 시드를 고정한다. 평소에는 null.</summary>
        public static int? ForcedSeed;

        public InGameScreen(RectTransform parent, StageRow stage, RunLoadout loadout, RunSave resume = null) : base(parent, "InGame")
        {
            Stage = stage;
            var s = resume != null ? resume.CreateState() : new RunState(stage, loadout, ForcedSeed ?? System.Environment.TickCount);
            RC = new RunController(s, manualBattleStart: true);
            _previousDaySummary = s.WaveSummary != null && !s.WaveSummary.StartsWith(s.Day + "일차 ") ? s.WaveSummary : null;
            Speed = loadout.SpeedUnlocked && Outgame.P.SpeedX2 ? SpeedOptions().Max() : SpeedOptions().Min();

            BuildLayout();
            View = new BattleView(RC);
            View.FloatText = SpawnFloat;
            View.NormalDamage = SpawnNormalDamage;
            View.WallBroken = () => UIK.Flash(_flash, new Color(1f, 0.45f, 0.15f, 0.24f), 0.28f);
            View.CoinGained = (world, amount) =>
            {
                if (Outgame.P.ReduceBattleEffects || _coinCell == null) return;
                var from = _floatLayer.TransformPoint(WorldToLocal(world));
                UIK.FlyIcons(GameRoot.I.ToastLayer, "Coin", from, _coinCell, Mathf.Clamp(2 + amount / 10, 3, 6), 18f);
            };
            View.LongPress = ShowMinionInfo;
            View.ReleasePress = HideMinionInfo;
            View.SlotTapped = slot =>
            {
                var current = RC.S.Board.Slots[slot];
                var incoming = RC.Overflow?.NewMinion;
                if (current == null || incoming == null || _replaceHint == null) return;
                _replaceSlot = slot;
                _replaceHint.text = $"{current.Name} ★{current.Star} → {incoming.Name} ★{incoming.Star}";
                // 선택지 트리 — 그 타입의 마지막 미니언을 빼면 그 타입 기술이 멈춘다
                var lost = incoming.Type.SkillTag == current.Type.SkillTag ? null : ChoiceTree.SkillsLostIfRemoved(RC.S, current);
                if (lost != null && lost.Count > 0)
                    _replaceHint.text += $"\n<size=10><color=#ffb0a8>마지막 {current.Name} — {string.Join(" · ", lost)} 멈춤</color></size>";
                _confirmReplace.SetEnabled(true);
            };
            View.BossAppear = (k, n) =>
            {
                RC.TraceRun("boss", k);
                _battleIntro = BossBannerDuration;
                ShowBossBanner(k, n);
            };
            View.FirstStrike = () => RC.TraceRun("first_strike");
            View.FinalKill = OnFinalKill;
            _starBadges = new MergeBadge[RC.S.Map.Slots.Length];
            _badgeFaceBounds = new Rect[_starBadges.Length];
            for (int i = 0; i < _starBadges.Length; i++) _starBadges[i] = MakeStarBadge();

            RC.Log.Added += card =>
            {
                if (card != null)
                {
                    if (_recentLog.Count == _journalPreview.Length) _recentLog.Dequeue();
                    _recentLog.Enqueue(card);
                }
                _logDirty = true;
            };
            RC.Log.Cleared += () => { _snapToLatest = true; _logDirty = true; };
            RC.Changed += OnChanged;
            RC.Merged += mi => { View.PlayMerge(mi); };
            RC.Promoted += (slot, m) => { View.ShowPromotion(slot, m); };
            // 길게 누르기 안내는 첫 소환 때가 아니라 첫 웨이브가 끝난 뒤 (출정 소환 직후 바로 웨이브가 시작돼 첫 접촉 장면을 가렸음)
            RC.Summoned += (m, slot) => { View.PlaySummon(slot); Sound.Play("Summon");
                if (!Outgame.P.HoldHintSeen) _holdHintPending = true; };
            RC.Flash += OnFlash;
            RC.StatPing += OnStatPing;
            // 웨이브 직전 · 부활 선택 시점 저장, 만남 이벤트 결과 즉시 기록 — 앱을 꺼서 패배 · 나쁜 결과를 무르지 못하게
            RC.Checkpoint += mode => { if (RC.Result == null) RunSave.Write(RC, mode); };
            RC.SceneLockRecorded += RunSave.AddSceneLock;
            if (resume != null) RC.Resume(resume);
            else RC.Begin();
            SetJournalOpen(true);
            Layout();
            RebuildLog();
            RefreshAll();
        }

        public override void Dispose()
        {
            View?.Dispose();
            GameRoot.I.Cam.ResetAspect();
            base.Dispose();
        }

        // ------------------------------------------------------------------ 레이아웃

        void BuildLayout()
        {
            _battleArea = UIK.Node("BattleArea", Root);
            _floatLayer = UIK.Node("Floats", _battleArea);
            _floatLayer.Fill();
            _hud = UIK.Node("HUD", _battleArea);
            _hud.Fill();
            BuildHud();

            _bottom = UIK.Node("Bottom", Root);
            _bottom.BottomBand(0f, BottomH);
            var bbg = UIK.Box(_bottom, LobbyKit.TabBarColor, 0f, "Bg");
            bbg.rectTransform.Fill();
            bbg.raycastTarget = true;
            BuildStatBar();
            BuildLog();
            BuildButtons();

            _flash = UIK.Box(Root, new Color(1f, 0f, 0f, 0f), 0f, "Flash");
            _flash.rectTransform.Fill();
            _flash.gameObject.SetActive(false);
        }

        /// <summary>캔버스 크기에 맞춰 전투 카메라 뷰포트와 줌을 다시 잡는다.</summary>
        void Layout()
        {
            float H = GameRoot.I.CanvasHeight;
            float W = GameRoot.I.CanvasWidth;
            _bottom.BottomBand(0f, BottomH);
            _lastSafe = Screen.safeArea;
            _lastCanvasH = H;
            _lastCanvasW = GameRoot.I.FullWidth;
            if (!Mathf.Approximately(_journalWidth, W)) _logDirty = true;
            _journalToggle.TopBand(StatH, RecordH - 4f, 6f, _compactCombat ? 97f : 6f);
            _journal.BottomBand(BottomH, LogH);
            if (_judge != null) _judge.BottomBand(BottomH + LogH + 2f, JudgeBandH - 2f);
            LayoutPopupShades();
            _battleArea.Fill(0f, 0f, 0f, BattleInset);
            float areaH = Mathf.Max(1f, H - BattleInset);
            var cam = GameRoot.I.Cam;
            float full = Mathf.Max(W, GameRoot.I.FullWidth);
            const float bottomWorld = -1.25f;
            // 구도 (2026-11-28) — 길 · 쓰는 칸 · 굴 입구를 감싸는 영역이 화면을 채우게 줌을 잡는다 (입구 · 첫 타격 지점 · 울타리가 한눈에).
            // 예전 값 (25dp/m × 최대 1.15, 폭 12.8m 고정)은 세로가 긴 폰에서 굴 위로 숲이 6m 넘게 남고 유닛이 작았다.
            var (contentHalfW, contentTop) = BattleContent();
            const float hudDp = 56f;   // 위쪽 WAVE 표시 · 설정 · 배속 버튼 자리 (폴드 내부처럼 세로가 짧으면 이 값이 줌을 정함)
            float fitW = W / (2f * contentHalfW);
            // 기본 전투 구도로만 배율을 정한다. 기록과 판정이 펼쳐지면 전투 하단을
            // 그 위로 옮기고, 늘어난 높이만큼 맵의 위쪽을 잘라낸다.
            float baseAreaH = Mathf.Max(1f, H - StatH - PreviewH);
            float fitH = Mathf.Max(baseAreaH * 0.65f, baseAreaH - hudDp) / Mathf.Max(4f, contentTop - bottomWorld);
            float dpPerM = Mathf.Min(fitW, fitH, 40f);
            // 넓은 화면(태블릿)은 UI 컬럼 밖까지 맵을 보여 준다 — 맵 가장자리까지만 (UI 기획서 p.04)
            var map = RC.S.Map;
            float mapHalf = map.FromTilemap ? Mathf.Max(6.4f, map.Bounds.width / 2f - 1f) : 7.6f;
            float camW = Mathf.Clamp(2f * mapHalf * dpPerM, W, full);
            Rect safe = GameRoot.I.SafeViewport;
            float width = Mathf.Min(camW / full, safe.width);
            float viewportHeight = safe.height * areaH / H;
            cam.rect = new Rect(safe.center.x - width / 2f, safe.y + safe.height * BattleInset / H, width, viewportHeight);
            cam.aspect = width * Screen.width / (viewportHeight * Screen.height);
            GameRoot.I.SetSideBars(BattleInset);
            float ortho = areaH / dpPerM / 2f;
            cam.orthographicSize = ortho;
            cam.transform.position = new Vector3(0f, bottomWorld + ortho, -10f);
            View?.FitBackdrop(bottomWorld, bottomWorld + baseAreaH / dpPerM, 2f * ortho * cam.aspect);
        }

        /// <summary>전투에서 보여야 하는 영역 — 길 전체 · 이번 스테이지에서 쓰는 칸 (+ 유닛 · 굴 그림 여유). (가로 반폭, 위쪽 끝) m.</summary>
        (float halfW, float top) BattleContent()
        {
            var map = RC.S.Map;
            float half = 0f, top = map.Hero.y;
            foreach (var p in map.Path) { half = Mathf.Max(half, Mathf.Abs(p.x)); top = Mathf.Max(top, p.y); }
            for (int i = 0; i < map.Slots.Length; i++)
                if (RC.S.Board.IsUsable(i)) { half = Mathf.Max(half, Mathf.Abs(map.Slots[i].x)); top = Mathf.Max(top, map.Slots[i].y + 1.2f); }
            // 가로 여백 1.7m — 오른쪽 가장자리의 일차 트랙(해골 · n/10)이 길 끝을 덮지 않게
            return (half + 1.7f, top + 2.4f);
        }

        // ------------------------------------------------------------------ HUD

        void BuildHud()
        {
            var gear = UIK.Button(_hud, null, LobbyKit.TabFace, LobbyKit.TabLine, 12, ShowPause, 8f);
            gear.Rt.At(8f, 8f, 30f, 30f);
            gear.Outer.raycastPadding = new Vector4(-7f, -7f, -7f, -7f);
            gear.Rt.name = "PauseButton";
            var gi = UIK.Icon(gear.Face.transform, "Gear", 20f);
            gi.rectTransform.AtCenter(0f, 1f, 20f, 20f);

            var trackBg = UIK.Box(_hud, Pal.Outline, 4f, "Track");
            _track = trackBg.rectTransform;
            _track.anchorMin = _track.anchorMax = new Vector2(1f, 0.48f);
            _track.anchoredPosition = new Vector2(-18f, 0f);
            _track.sizeDelta = new Vector2(6f, 88f);

            _speedBtn = UIK.Button(_hud, "x1", LobbyKit.TabFace, LobbyKit.TabLine, 14, ToggleSpeed, 8f);
            _speedBtn.Outer.raycastPadding = new Vector4(-4f, -7f, -4f, -7f);
            _speedBtn.Rt.name = "SpeedButton";
            var srt = _speedBtn.Rt;
            srt.anchorMin = srt.anchorMax = new Vector2(1f, 1f);
            srt.pivot = new Vector2(1f, 1f);
            srt.anchoredPosition = new Vector2(-8f, -8f);
            srt.sizeDelta = new Vector2(38f, 30f);

            _waveBg = UIK.Box(_hud, LobbyKit.PillColor, 6f, "Wave");
            UIK.Surface(_waveBg);
            _waveBg.rectTransform.At(8f, 44f, 150f, 20f);
            _waveLabel = UIK.Label(_waveBg.transform, "", 10.5f, Color.white, TextAnchor.MiddleCenter);
            _waveLabel.rectTransform.Fill(6, 0, 6, 0);
            _waveLabel.OneLine();
            _timerBar = UIK.Box(_hud, new Color(0f, 0f, 0f, 0.5f), 2f, "Timer").rectTransform;
            _timerBar.At(12f, 66f, 142f, 4f);
            _timerFill = UIK.Box(_timerBar, Pal.Gold, 2f, "Fill");
            _timerFill.rectTransform.Fill();

            _bossBar = UIK.Node("BossBar", _hud);
            _bossBar.At(8f, 43f, 204f, 23f);
            var bb = UIK.Box(_bossBar, Pal.Outline, 5f, "Bg");
            bb.rectTransform.Fill();
            var bbIn = UIK.Box(bb.transform, Pal.Hex("3a2850"), 4f, "In");
            bbIn.rectTransform.Fill(2, 2, 2, 2);
            _bossFill = UIK.Box(bbIn.transform, Pal.Purple, 4f, "Fill");
            _bossFill.rectTransform.Fill();
            _bossText = UIK.Label(_bossBar, "", 10, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            _bossText.rectTransform.Fill(4f, 0f, 4f, 0f);
            _bossText.OneLine();
            _bossBar.gameObject.SetActive(false);
        }

        void RefreshTrack()
        {
            UIK.Clear(_track);
            var s = RC.S;
            int bossDay = Mathf.Clamp(s.DaysToNextBoss(), s.Day, s.TotalDays);
            var rail = UIK.Box(_track, Pal.Gold, 2f, "Route");
            rail.rectTransform.Fill(2f, 2f, 2f, 2f);
            var goal = UIK.Panel(_track, Pal.Purple, Pal.Outline, 8f, 2f, "BossDay");
            LobbyKit.Outer(goal).AtTop(0f, -8f, 29f, 27f);
            UIK.Icon(goal.transform, "Skull").rectTransform.AtCenter(0f, 3f, 12f, 12f);
            UIK.Label(goal.transform, bossDay.ToString(), 9f, Color.white).rectTransform.AtBottom(0f, -1f, 24f, 12f);
            float progress = (float)s.Day / Mathf.Max(1, s.TotalDays);
            var marker = UIK.Box(_track, Pal.Outline, 5f, "DayMarker");
            marker.rectTransform.AtTop(0f, Mathf.Lerp(83f, 23f, progress), 28f, 17f);
            UIK.Label(marker.transform, $"{s.Day}/{s.TotalDays}", 9f, Pal.Cream).rectTransform.Fill();
        }

        static string OutcomeName(BattleOutcome outcome)
        {
            switch (outcome)
            {
                case BattleOutcome.Cleared: return "방어 성공";
                case BattleOutcome.HeroDead: return "영웅 쓰러짐";
                case BattleOutcome.BossEscaped: return "보스 이탈";
                case BattleOutcome.Timeout: return "시간 초과";
                default: return "종료 사유 미기록";
            }
        }

        (int day, int remaining, int total, BattleOutcome outcome, int seconds, bool boss) _waveReadout;
        (string unit, int percent, int seconds) _bossReadout;
        float _displayedSpeed = -1f;
        bool _crisisMusic;
        void RefreshHud()
        {
            var w = RC.Battle;
            var rule = RC.S.TodayRule;
            bool boss = rule.WaveType == "Boss" || rule.WaveType == "FinalBoss";
            var status = (RC.S.Day, w?.RemainingEnemies ?? -1, w?.TotalEnemies ?? -1, w?.Outcome ?? BattleOutcome.None,
                w != null && !w.Ended && w.TimeLeft <= 3f ? Mathf.CeilToInt(w.TimeLeft) : -1, boss);
            if (!_waveReadout.Equals(status))
            {
                _waveReadout = status;
                string label;
                if (w != null)
                {
                    if (w.Ended) label = OutcomeName(w.Outcome);
                    else label = $"{RC.S.Day}일차 · {(boss ? "보스전" : "전투 중")} · 늑대 {w.RemainingEnemies}/{w.TotalEnemies}";
                }
                else
                {
                    int total = DB.WaveGroups.TryGetValue(RC.S.Today.WaveGroupKey, out var rows) ? rows.Sum(r => r.SpawnCount) : 0;
                    label = $"WAVE {RC.S.Day} · 늑대 ×{total}";
                }
                if (boss && w == null) label = label.Replace("WAVE " + RC.S.Day, "보스전 준비");
                if (w != null && !w.Ended && w.TimeLeft <= 3f) label += $" · {Mathf.CeilToInt(w.TimeLeft)}초";
                _waveLabel.text = label;
            }
            _waveBg.color = boss || (w != null && w.Ended && w.Outcome != BattleOutcome.Cleared) ? new Color(0.75f, 0.18f, 0.16f, 0.9f) : new Color(0.08f, 0.07f, 0.12f, 0.72f);
            _timerBar.gameObject.SetActive(w != null);
            if (w != null)
            {
                float k = Mathf.Clamp01(w.TimeLeft / Mathf.Max(1f, w.Duration));
                _timerFill.rectTransform.anchorMax = new Vector2(k, 1f);
                _timerFill.color = k < 0.2f ? Pal.Red : boss ? Pal.Purple : Pal.Gold;
                int second = Mathf.CeilToInt(w.TimeLeft);
                if (!w.Ended && second > 0 && second <= 3 && second != _timerSecond)
                    UIK.Pop(_waveLabel.rectTransform, 1.12f, 0.18f);
                _timerSecond = second;
            }
            else _timerSecond = -1;
            bool speedOk = RC.S.Loadout.SpeedUnlocked;
            if (_displayedSpeed != Speed)
            {
                _displayedSpeed = Speed;
                _speedBtn.SetText(speedOk ? "x" + Speed.ToString("0.#") : "Lv" + DB.RuleInt("SpeedUnlockAccountLevel", 3));
                _speedBtn.SetEnabled(true);
                if (!speedOk) _speedBtn.SetColors(Pal.Gray, Pal.GrayDark);
            }

            var bossE = w?.Boss;
            bool showBoss = _bossBanner == null && bossE != null && !bossE.Dead && !w.Ended;
            _waveBg.gameObject.SetActive(_bossBanner == null && !showBoss);
            if (_bossBar.gameObject.activeSelf != showBoss)
            {
                _bossBar.gameObject.SetActive(showBoss);
                _timerBar.At(12f, showBoss ? 68f : 66f, showBoss ? 196f : 142f, 4f);
            }
            if (showBoss)
            {
                _bossFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(bossE.HpRatio), 1f);
                var readout = (bossE.Def.Key, Mathf.CeilToInt(bossE.HpRatio * 100f), Mathf.CeilToInt(w.TimeLeft));
                if (!_bossReadout.Equals(readout))
                {
                    _bossReadout = readout;
                    _bossText.text = $"{DB.UnitName(readout.Key)}  {readout.Item2}% · {readout.Item3}초";
                }
            }
        }

        static float[] SpeedOptions()
        {
            var o = DB.RuleFloatList("SpeedOptions", 10000f).Where(v => v > 0f).ToArray();
            return o.Length > 0 ? o : new[] { 1f, 2f };
        }

        void ToggleSpeed()
        {
            if (!RC.S.Loadout.SpeedUnlocked) { GameRoot.I.Toast($"계정 Lv.{DB.RuleInt("SpeedUnlockAccountLevel", 3)}에 x2 배속이 열립니다"); return; }
            // GameRule SpeedOptions (만분율, 예: "10000, 20000") 를 차례로 돈다
            var opts = SpeedOptions();
            int i = System.Array.FindIndex(opts, o => Mathf.Abs(o - Speed) < 0.01f);
            Speed = opts[(i + 1) % opts.Length];
            Outgame.P.SpeedX2 = Speed > 1.01f;
            Outgame.Save();
            RefreshHud();
        }

        // ------------------------------------------------------------------ 스탯 바

        RectTransform StatCell(string title, float x, float w)
        {
            var plate = UIK.Box(_bottom, LobbyKit.PillColor, 6f, "Cell");
            UIK.Surface(plate);
            var cell = plate.rectTransform;
            cell.At(x, 16f, w, 26f);
            var t = UIK.Label(_bottom, title, 8, Pal.Cream, TextAnchor.MiddleCenter, false);
            t.rectTransform.At(x, 4f, w, 12f);
            return cell;
        }

        void BuildStatBar()
        {
            _hpCell = StatCell("영웅 체력", 6f, 178f);
            var heart = _heart = UIK.Icon(_hpCell, "Heart", 30f);
            heart.rectTransform.At(-4f, -3f, 32f, 32f);
            _hpPct = UIK.Label(heart.transform, "100%", 8, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            _hpPct.rectTransform.Fill(0, 2, 0, 0);
            var barBg = UIK.Box(_hpCell, Pal.Hex("3a3442"), 5f, "HpBg");
            barBg.rectTransform.At(30f, 8f, 140f, 11f);
            _hpTrail = UIK.Box(barBg.transform, Pal.Gold, 5f, "RecentDamage");
            _hpTrail.rectTransform.Fill();
            _hpFill = UIK.Box(barBg.transform, Pal.Red, 5f, "HpFill");
            _hpFill.rectTransform.Fill();
            _hpText = UIK.Label(barBg.transform, "", 10, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            _hpText.rectTransform.Fill(0, -3, 0, -3);
            UIK.Hit(_hpCell, () => ShowStatDetail("hp"));
            _hpCell.name = "HpCell";

            _atkCell = StatCell("공격력", 188f, 56f);
            var sw = UIK.Icon(_atkCell, "Sword", 20f);
            sw.rectTransform.At(2f, 3f, 20f, 20f);
            _atkText = UIK.Label(_atkCell, "", 12, Color.white, TextAnchor.MiddleRight);
            _atkText.OneLine().rectTransform.Fill(22, 5, 5, 5);
            UIK.Hit(_atkCell, () => ShowStatDetail("atk"));
            _atkCell.name = "AtkCell";

            _coinCell = StatCell("재화", 248f, 50f);
            var coin = UIK.Icon(_coinCell, "Coin", 20f);
            coin.rectTransform.At(2f, 3f, 20f, 20f);
            _coinText = UIK.Label(_coinCell, "", 12, Color.white, TextAnchor.MiddleRight);
            _coinText.OneLine().rectTransform.Fill(22, 5, 5, 5);
            _coinText.resizeTextMinSize = 7;
            _coinCount = new UICounter(_coinText, UIK.Num);

            _minionCell = StatCell("미니언", 302f, 52f);
            var sheep = UIK.Icon(_minionCell, "TabMinion", 20f);
            sheep.rectTransform.At(2f, 3f, 20f, 20f);
            _minionText = UIK.Label(_minionCell, "", 11, Color.white, TextAnchor.MiddleRight);
            _minionText.OneLine().rectTransform.Fill(22, 5, 5, 5);
            UIK.Hit(_minionCell, () => ShowStatDetail("minion"));
            _minionCell.name = "MinionCell";
        }

        (int hp, int max, int pct, int atk, int coin, int count, int slots) _statReadout;
        bool _hasStatReadout;
        void RefreshStats()
        {
            var s = RC.S;
            float r = Mathf.Clamp01(s.HeroHp / Mathf.Max(1f, s.HeroMaxHp));
            var values = (Mathf.CeilToInt(s.HeroHp), Mathf.RoundToInt(s.HeroMaxHp), Mathf.CeilToInt(r * 100f),
                Mathf.RoundToInt(RC.Battle != null ? RC.Battle.HeroAtk : s.HeroAttack), s.Coin, s.Board.Count, s.Board.SlotCount);
            if (_hasStatReadout && _statReadout.Equals(values)) return;
            _statReadout = values;
            _hasStatReadout = true;
            float previous = _hpFill.rectTransform.anchorMax.x;
            if (_trailRatio < 0f || r > _trailRatio) _trailRatio = r;
            else if (r < previous) _trailHold = 0.20f;
            _hpTrail.rectTransform.anchorMax = new Vector2(_trailRatio, 1f);
            _hpFill.color = Pal.HeroHealth(r);
            _hpFill.rectTransform.anchorMax = new Vector2(r, 1f);
            _hpPct.text = Mathf.CeilToInt(r * 100f) + "%";
            bool danger = r > 0f && r <= 0.3f;
            if (danger && !_heartBeat.isAlive && _heart != null) _heartBeat = UIFx.Heartbeat(_heart.transform, 0.2f, 0.3f);
            else if (!danger && _heartBeat.isAlive) { _heartBeat.Stop(); if (_heart != null) _heart.transform.localScale = Vector3.one; }
            _hpText.text = RunState.Gauge(s.HeroHp, s.HeroMaxHp);
            float atk = RC.Battle != null ? RC.Battle.HeroAtk : s.HeroAttack;
            _atkText.text = Mathf.RoundToInt(atk).ToString();
            _coinCount.Set(s.Coin);
            int n = s.Board.Count;
            _minionText.text = $"{n}/{s.Board.SlotCount}";
            _minionText.color = n >= s.Board.SlotCount ? Pal.Orange : Color.white;
        }

        void OnStatPing(string k)
        {
            switch (k)
            {
                case "hp-": UIK.Shake(_hpCell, 4f, 0.4f); PingCell(_hpCell, Pal.Red); break;
                case "hp+": PingCell(_hpCell, Pal.Green); break;
                case "coin-":
                    PingCell(_coinCell, Pal.Red);
                    // 양털을 쓴 순간 — 재화 칸에서 동전이 튀어나와 흩어진다 (상인 · 양털 공방)
                    if (!Outgame.P.ReduceBattleEffects) UIFx.Spend(GameRoot.I.ToastLayer, "Coin", _coinCell, 3, 16f);
                    break;
                case "coin+": PingCell(_coinCell, Pal.Gold); Sound.Play("Coin", 0.7f, 0.15f); break;
                case "atk+": PingCell(_atkCell, Pal.Blue); break;
                case "atk-": PingCell(_atkCell, Pal.Red); break;
                case "wall+": case "wall-":
                    View.PulseFence(k == "wall+");
                    break;
                case "luck": GameRoot.I.Toast($"행운 {RC.S.Luck / 100f:0.##}%"); break;
                case "speed": GameRoot.I.Toast($"영웅 공격 속도 {RC.S.HeroAttackSpeed:0.##}회/초"); break;
                case "minion": PingCell(_minionCell, Pal.Green); break;
            }
        }

        void PingCell(RectTransform cell, Color c)
        {
            if (Outgame.P.ReduceBattleEffects) return;
            var ring = UIK.Box(cell, c, 13f, "Ping");
            ring.rectTransform.Fill(-2, -2, -2, -2);
            ring.transform.SetAsFirstSibling();
            UIK.Flash(ring, c, 0.8f);
            UIK.After(0.85f, () => { if (ring != null) Object.Destroy(ring.gameObject); });
        }

        // ------------------------------------------------------------------ 로그

        void BuildLog()
        {
            var toggle = UIK.Box(_bottom, LobbyKit.PillColor, 5f, "JournalToggle");
            UIK.Surface(toggle);
            _journalToggle = toggle.rectTransform.TopBand(StatH, LogToggleH, 6f, 6f);
            _journalCaption = UIK.Label(toggle.transform, "", 12f, Pal.Cream, TextAnchor.MiddleLeft);
            _journalCaption.OneLine();
            for (int i = 0; i < _journalPreview.Length; i++)
            {
                var line = UIK.Label(toggle.transform, "", 10f, Pal.Cream, TextAnchor.MiddleLeft, false);
                line.rectTransform.TopBand(18f + PreviewRowH * i, PreviewRowH, 10f, 7f);
                _journalPreview[i] = line;
            }
            UIK.Hit(toggle.rectTransform, () =>
            {
                if (_judgeShown) return;
                SetJournalOpen(!_logOpen);
                RebuildLog();
                RefreshButtons();
            });
            _journal = UIK.Node("Log", _bottom);
            _journal.BottomBand(BottomH, LogH);
            var paper = UIK.Box(_journal, Pal.PanelDark, 8f, "JournalBack");
            UIK.Surface(paper, true);
            paper.rectTransform.Fill();
            paper.raycastTarget = true;
            _journal.gameObject.SetActive(false);
            _logContent = UIK.VScroll(_journal, out _logScroll, 4f, new RectOffset(6, 6, 4, 4));
            _logScroll.GetComponent<RectTransform>().Fill();
            var input = _logScroll.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();
            foreach (var type in new[] { UnityEngine.EventSystems.EventTriggerType.BeginDrag, UnityEngine.EventSystems.EventTriggerType.EndDrag, UnityEngine.EventSystems.EventTriggerType.Scroll })
            {
                var entry = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = type };
                entry.callback.AddListener(_ =>
                {
                    if (type == UnityEngine.EventSystems.EventTriggerType.BeginDrag) _journalDragging = true;
                    if (type == UnityEngine.EventSystems.EventTriggerType.EndDrag) _journalDragging = false;
                    bool wasBusy = JournalBusy;
                    _scrollTime = 0f;
                    _snapToLatest = false;
                    if (wasBusy && !JournalBusy) { RefreshButtons(); RefreshPrompts(); }
                });
                input.triggers.Add(entry);
            }
            var fit = _logContent.GetComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        void SetJournalOpen(bool open)
        {
            if (_logOpen == open) return;
            _logDirty = true;
            _snapToLatest = open;
            _journalDragging = false;
            _scrollTime = 0f;
            _logOpen = open;
            _journal.gameObject.SetActive(open);
            _journalCaption.rectTransform.TopBand(open ? 0f : 3f, open ? LogToggleH - 4f : 15f, 10f, 7f);
            foreach (var line in _journalPreview) line.gameObject.SetActive(!open);
            Layout();
        }

        void RebuildLog(bool showWaveResult = false)
        {
            _logDirty = false;
            var log = RC.Log;
            var latest = RC.Battle != null && _battleContext != null ? _battleContext : log.Cards.LastOrDefault();
            _journalCaption.text = _logOpen ? "전투 기록 접기  −" : "전투 기록  +";
            if (!_logOpen)
            {
                int i = 0;
                foreach (var card in _recentLog) _journalPreview[i++].text = CardText(card);
                if (i == 0) _journalPreview[i++].text = HeaderText(log);
                while (i < _journalPreview.Length) _journalPreview[i++].text = "";
                float y = 18f;
                foreach (var line in _journalPreview)
                {
                    float height = Mathf.Max(PreviewRowH, Mathf.Ceil(line.preferredHeight) + 4f);
                    line.rectTransform.TopBand(y, height, 10f, 7f);
                    y += height;
                }
                if (!Mathf.Approximately(_previewHeight, y + 5f))
                {
                    _previewHeight = y + 5f;
                    Layout();
                }
                return;
            }
            // 새로 생긴 카드만 추가, 날이 바뀌면 전부 다시
            bool follow = !_journalDragging && (_snapToLatest || _scrollTime > 0f || _logScroll.verticalNormalizedPosition < 0.01f || _logContent.rect.height <= LogH);
            bool newDay = _logHeader == null || _logHeader.text != HeaderText(log);
            if (newDay)
            {
                UIK.Clear(_logContent);
                _cardViews.Clear();
                if (!string.IsNullOrEmpty(_previousDaySummary))
                {
                    var previous = UIK.Label(_logContent, _previousDaySummary, 11, Pal.Cream, TextAnchor.MiddleLeft);
                    previous.OneLine();
                    UIK.Layout(previous, 20f);
                }
                var h = UIK.Node("Header", _logContent);
                UIK.Layout(h, 20f);
                _logHeader = UIK.Label(h, HeaderText(log), 12, Color.white, TextAnchor.MiddleLeft);
                _logHeader.rectTransform.Fill(2, 0, 0, 0);
                if (log.BossDay)
                {
                    var sk = UIK.Icon(h, "Skull", 15f);
                    sk.rectTransform.At(44f, 2.5f, 15f, 15f);
                }
            }
            bool added = false, resized = false;
            bool reflow = !Mathf.Approximately(_journalWidth, GameRoot.I.CanvasWidth);
            _journalWidth = GameRoot.I.CanvasWidth;
            foreach (var c in log.Cards)
            {
                if (_cardViews.TryGetValue(c, out var view))
                {
                    resized |= RefreshCard(view, c, reflow);
                    continue;
                }
                if (!showWaveResult && (added || _cardDelay > 0f))
                {
                    _logDirty = true;
                    break;
                }
                var cv = MakeCard(c);
                _cardViews[c] = cv;
                if (!showWaveResult || c == latest)
                    UIK.FadeUp((RectTransform)cv.GetChild(0), 14f, 0.22f);
                _cardDelay = showWaveResult ? 0f : 0.24f;
                added = true;
            }
            if (showWaveResult || follow && (added || resized || _snapToLatest || newDay))
            {
                Canvas.ForceUpdateCanvases();
                _scrollTime = showWaveResult ? 0f : 0.22f;
                if (showWaveResult) _logScroll.verticalNormalizedPosition = 0f;
                _snapToLatest = false;
            }
        }

        static string CardText(LogCard card) => card.Text.Replace("{Minion}", "양");

        static string HeaderText(RunLog log) => log.BossDay ? $"{log.Day}일차       보스 출현" : $"{log.Day}일차";

        static (Color fill, Color line) CardColors(LogStyle s)
        {
            switch (s)
            {
                case LogStyle.Buff: return (Pal.CardSky, Pal.CardSkyLine);
                case LogStyle.Fail: return (Pal.CardPink, Pal.CardPinkLine);
                case LogStyle.Great: return (Pal.CardGold, Pal.CardGoldLine);
                case LogStyle.Plain: return (Pal.CardPlain, Pal.CardPlainLine);
                default: return (Pal.CardCream, Pal.CardCreamLine);
            }
        }

        RectTransform MakeCard(LogCard c)
        {
            var holder = UIK.Node("Card", _logContent);
            var vl = holder.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.childControlHeight = true;
            vl.childControlWidth = true;
            vl.childForceExpandHeight = false;
            vl.padding = new RectOffset(0, 0, 0, 0);
            var inner = UIK.Node("Inner", holder);
            var ivl = inner.gameObject.AddComponent<VerticalLayoutGroup>();
            ivl.childControlHeight = true;
            ivl.childControlWidth = true;
            ivl.childForceExpandHeight = false;
            ivl.padding = new RectOffset(10, c.Badge != LogBadge.None ? 74 : 10, 8, 8);
            ivl.spacing = 5f;
            var bgOuter = inner.gameObject.AddComponent<Image>();
            bgOuter.sprite = SpriteLib.Round(16);
            bgOuter.type = Image.Type.Sliced;
            var face = UIK.Box(inner, Color.white, 7f, "Face");
            UIK.Surface(face, true);
            face.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            face.rectTransform.Fill(2, 2, 2, 2);
            RefreshCardContent(inner, c);
            return holder;
        }

        bool RefreshCard(RectTransform holder, LogCard c, bool reflow)
        {
            var inner = (RectTransform)holder.GetChild(0);
            int needChips = c.Chips.Count;
            var chips = inner.Find("Chips");
            int hasChips = chips == null ? 0 : inner.GetComponentsInChildren<HorizontalLayoutGroup>().Count(g => g.name == "Chip");
            var txtT = inner.Find("Text");
            var txt = txtT != null ? txtT.GetComponent<Text>() : null;
            if (!reflow && needChips == hasChips && txt != null && txt.text == CardText(c)) return false;
            for (int i = inner.childCount - 1; i >= 0; i--)
            {
                var ch = inner.GetChild(i);
                if (ch.name == "Face") continue;
                ch.SetParent(null, false);
                Object.Destroy(ch.gameObject);
            }
            RefreshCardContent(inner, c);
            if (needChips > hasChips && inner.Find("Chips") is RectTransform chipRow) UIK.FadeUp(chipRow, 8f, 0.17f);
            return true;
        }

        void RefreshCardContent(RectTransform inner, LogCard c)
        {
            var (fill, line) = CardColors(c.Badge == LogBadge.Great ? LogStyle.Great : c.Badge == LogBadge.Fail ? LogStyle.Fail : c.Style);
            inner.GetComponent<Image>().color = line;
            inner.Find("Face").GetComponent<Image>().color = fill;

            var t = UIK.Label(inner, CardText(c), 13, Pal.Ink, TextAnchor.MiddleLeft, false);
            t.name = "Text";
            t.fontStyle = FontStyle.Bold;
            UIK.Layout(t, -1, -1, 16f);
            if (c.Badge != LogBadge.None)
            {
                var (bt, bc) = Badge(c.Badge);
                var b = UIK.Panel(inner, bc, Pal.Outline, 8f, 2f, "Badge");
                var brt = (RectTransform)b.transform.parent;
                brt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                brt.anchorMin = brt.anchorMax = new Vector2(1f, 1f);
                brt.pivot = new Vector2(1f, 0.5f);
                brt.anchoredPosition = new Vector2(-7f, -13f);
                brt.sizeDelta = new Vector2(Mathf.Max(52f, bt.Length * 10f + 20f), 18f);
                var bl = UIK.Label(b.transform, bt, 10, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                string glyph = ResultIcon(c.Badge);
                if (glyph != null)
                {
                    UIK.Icon(b.transform, glyph, 14f).rectTransform.At(2f, 1f, 14f, 14f);
                    bl.rectTransform.Fill(14f, 0f, 0f, 0f);
                }
                else bl.rectTransform.Fill();
                t.rectTransform.sizeDelta = Vector2.zero;
            }
            if (c.Chips.Count > 0)
            {
                RectTransform row = null;
                float used = 0f;
                float available = GameRoot.I.CanvasWidth - (c.Badge == LogBadge.None ? 42f : 106f);
                foreach (var chip in c.Chips)
                {
                    var chipView = MakeChip(inner, chip, available);
                    float width = LayoutUtility.GetPreferredWidth(chipView);
                    if (row == null || used + width > available)
                    {
                        row = UIK.Node(row == null ? "Chips" : "MoreChips", inner);
                        var group = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                        group.spacing = 4f;
                        group.childControlWidth = true;
                        group.childForceExpandWidth = false;
                        group.childControlHeight = true;
                        group.childForceExpandHeight = false;
                        UIK.Layout(row, minH: 22f);
                        used = 0f;
                    }
                    chipView.SetParent(row, false);
                    used += width + 4f;
                }
            }
            if (c.Style == LogStyle.Great)
            {
                var glow = UIK.Box(inner, new Color(1f, 0.85f, 0.3f, 0.35f), 14f, "Glow");
                glow.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                glow.rectTransform.Fill(-4, -4, -4, -4);
                glow.transform.SetAsFirstSibling();
            }
        }

        static (string, Color) Badge(LogBadge b)
        {
            switch (b)
            {
                case LogBadge.Normal: return ("성공", Pal.Green);
                case LogBadge.Fail: return ("실패", Pal.Red);
                case LogBadge.Great: return ("대성공", Pal.GoldDark);
                case LogBadge.Boss: return ("보스", Pal.Purple);
                case LogBadge.TimeOver: return ("TIME OVER", Pal.Red);
                case LogBadge.Clear: return ("방어 성공", Pal.Blue);
            }
            return ("", Pal.Gray);
        }

        RectTransform MakeChip(RectTransform parent, LogChip chip, float available)
        {
            var c = UIK.Box(parent, Pal.Chip(chip.Color), 10f, "Chip");
            var hl = c.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(4, 9, 2, 2);
            hl.spacing = 3f;
            hl.childControlWidth = true;
            hl.childControlHeight = true;
            hl.childForceExpandWidth = false;
            hl.childAlignment = TextAnchor.MiddleLeft;
            if (!string.IsNullOrEmpty(chip.Icon))
            {
                var ic = UIK.Pic(c.transform, SpriteLib.Icon(chip.Icon), "Icon");
                UIK.Layout(ic, 16f, 16f);
            }
            var t = UIK.Label(c.transform, chip.Text, 11, Color.white, TextAnchor.MiddleLeft);
            float inset = hl.padding.horizontal + (string.IsNullOrEmpty(chip.Icon) ? 0f : 16f + hl.spacing);
            float width = Mathf.Clamp(Mathf.Ceil(t.preferredWidth) + 1f, 1f, Mathf.Max(1f, available - inset));
            UIK.Layout(t, prefW: width, minH: 18f);
            UIK.Layout(c, prefW: width + inset);
            return c.rectTransform;
        }

        // ------------------------------------------------------------------ 하단 버튼

        void BuildButtons()
        {
            var area = UIK.Node("Buttons", _bottom);
            area.BottomBand(0f, ButtonsH);
            _mainBtn = UIK.Button(area, "다음날", Pal.Green, Pal.GreenDark, 21, OnMain, 16f);
            _mainBtn.Rt.name = "DayAction";
            _mainBtn.Label.rectTransform.SetParent(_mainBtn.Face.transform, false);
            _mainBtn.Rt.GetComponent<PressScale>().MoveFace(_mainBtn.Face.rectTransform);
            _mainBtn.Rt.AtCenter(0f, 2f, 180f, 52f);
            _bossActionIcon = UIK.Icon(_mainBtn.Face.transform, "Skull", 18f);
            _bossActionIcon.rectTransform.AtCenter(-62f, 0f, 18f, 18f);
            _bossActionIcon.gameObject.SetActive(false);
            _shopRow = UIK.Node("Shop", area);
            _shopRow.Fill(6, 8, 6, 8);
            _shopRow.gameObject.SetActive(false);

            var cl = UIK.Button(area, null, Pal.Orange, Pal.OrangeDark, 10, ShowAcquired, 9f);
            _choiceListBtn = cl.Rt;
            _choiceListBtn.name = "AcquiredButton";
            var st = UIK.Icon(cl.Face.transform, "Star", 26f);
            _choiceIcon = st.rectTransform;
            _choiceLabel = UIK.Label(cl.Face.transform, "기술 트리", 10, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline).rectTransform;
            LayoutChoiceShortcut();
        }

        void LayoutChoiceShortcut()
        {
            if (_compactCombat)
            {
                _choiceListBtn.AtAnchor(1f, 0f, -48.5f, 23f, 85f, 42f);
                _choiceIcon.AtCenter(-28f, 0f, 16f, 16f);
                _choiceLabel.AtCenter(9f, 0f, 54f, 18f);
            }
            else
            {
                _choiceListBtn.AtAnchor(1f, 0f, -34f, 37f, 52f, 58f);
                _choiceIcon.AtCenter(0f, 6f, 22f, 22f);
                _choiceLabel.AtCenter(0f, -12f, 48f, 14f);
            }
        }

        LogCard _battleContext;
        string _previousDaySummary;
        float _cardDelay, _scrollTime, _battleIntro;
        float _journalWidth;
        bool _snapToLatest, _journalDragging;
        OverflowPrompt _reviewedOverflow;
        bool OverflowNeedsReview => RC.Overflow != null && RC.Overflow != _reviewedOverflow;
        ChoicePrompt _openedChoice;
        bool JournalBusy => _logOpen && (_cardDelay > 0f || _logDirty || _scrollTime > 0f);
        bool IsChest => RC.Choice != null && (RC.Choice.Source == ChoiceSource.Boss ||
            RC.Choice.OriginEventKey == "EV_G_Supply" ||
            RC.Choice.Group.Key == "CG_Start" && !Outgame.P.ChoiceCoachSeen);
        bool ChoiceNeedsOpening => RC.Choice != null && RC.Choice != _openedChoice && RC.Choice.Group.Key != "CG_Start" &&
            (IsChest || RC.Choice.Source == ChoiceSource.Event);
        public bool HasPresentationAction => OverflowNeedsReview || ChoiceNeedsOpening || RC.AwaitingBattleStart;
        static string ResultIcon(LogBadge badge) => badge == LogBadge.Great ? "CrownedHoof" :
            badge == LogBadge.Fail ? "TornFlag" : badge == LogBadge.Normal ? "Hoof" : null;

        void UpdateFieldProp()
        {
            string icon = ChoiceNeedsOpening ? (IsChest ? "Chest" : "Card") : RC.Shop != null ? "Shop" : null;
            View.SetEventProp(icon);
        }

        public bool AdvancePresentation()
        {
            if (_judgeShown) return false;
            if (OverflowNeedsReview)
            {
                if (JournalBusy) return false;
                _reviewedOverflow = RC.Overflow;
                RefreshAll();
                return true;
            }
            if (ChoiceNeedsOpening)
            {
                _openedChoice = RC.Choice;
                UpdateFieldProp();
                RefreshAll();
                return true;
            }
            if (!RC.AwaitingBattleStart) return false;
            SetJournalOpen(false);
            var boss = RC.TodayBoss();
            _battleIntro = boss == null ? 0.26f : 0.55f;
            View.WarnApproach(boss?.UnitKey);
            RC.ConfirmBattleStart();
            return true;
        }

        void OnMain()
        {
            if (_judgeShown) return;
            if (AdvancePresentation()) return;
            if (!RC.CanNextDay) return;
            _previousDaySummary = RC.Started ? RC.S.WaveSummary : null;
            _battleContext = null;
            _cardDelay = 0f;
            if (!Outgame.P.NextDayCoachSeen)
            {
                Outgame.P.NextDayCoachSeen = true;
                Outgame.Save();
            }
            RC.NextDay();
        }

        void RefreshButtons()
        {
            bool shop = RC.Shop != null && !_judgeShown;
            bool combat = RC.Battle != null && !shop && !OverflowNeedsReview && !ChoiceNeedsOpening;
            if (combat != _compactCombat)
            {
                _compactCombat = combat;
                LayoutChoiceShortcut();
                Layout();
            }
            _shopRow.gameObject.SetActive(shop);
            _bossActionIcon.gameObject.SetActive(RC.S.IsBossDay(RC.S.Day) && RC.AwaitingBattleStart);
            bool hasAction = HasPresentationAction || RC.CanNextDay;
            _mainBtn.Show(hasAction && !combat && !shop && !_judgeShown && RC.Result == null);
            _choiceListBtn.gameObject.SetActive(!shop);

            if (shop)
            {
                var key = string.Join(",", RC.Shop.Offers.Select(o => o.Row.Key)) + RC.S.Coin + "|" + RC.S.HeroHp;
                if (key != _lastShopKey) { _lastShopKey = key; BuildShopRow(); }
                return;
            }
            _lastShopKey = null;
            bool available = !_judgeShown;
            if (OverflowNeedsReview)
            {
                _mainBtn.SetText("편성 정리");
                _mainBtn.SetColors(Pal.Orange, Pal.OrangeDark);
                _mainBtn.SetEnabled(available && !JournalBusy);
            }
            else if (ChoiceNeedsOpening)
            {
                _mainBtn.SetText(IsChest ? "상자 열기" : "선택하기");
                _mainBtn.SetColors(Pal.Orange, Pal.OrangeDark);
                _mainBtn.SetEnabled(available);
            }
            else if (RC.AwaitingBattleStart)
            {
                bool boss = RC.S.IsBossDay(RC.S.Day);
                _mainBtn.SetText(boss ? "보스전 시작" : "전투 시작");
                _mainBtn.SetColors(Pal.Red, Pal.RedDark);
                _mainBtn.SetEnabled(RC.AwaitingBattleStart && available);
            }
            else if (RC.CanNextDay)
            {
                _mainBtn.SetText(Outgame.P.NextDayCoachSeen ? "다음날" : "눌러서 다음날로");
                _mainBtn.SetColors(Pal.Green, Pal.GreenDark);
                _mainBtn.SetEnabled(available);
                if (_pulseNextDay && available)
                {
                    // 마지막 처치에서 날아온 금빛 조각이 기록에 닿은 뒤 — 다음 행동은 여기
                    _pulseNextDay = false;
                    UIK.Pop(_mainBtn.Rt, 0.86f, 0.28f);
                    BattleView.Trace?.Invoke("다음날 버튼 강조");
                }
            }
            else
            {
                _mainBtn.SetText("다음날");
                _mainBtn.SetColors(Pal.Green, Pal.GreenDark);
                _mainBtn.SetEnabled(false);
            }
        }

        /// <summary>상인 — 메인 버튼 자리에 상품 버튼 2~3개 + 지나가기 (UI 기획서 p.21).</summary>
        void BuildShopRow()
        {
            UIK.Clear(_shopRow);
            var sp = RC.Shop;
            var shopGroup = UIK.Group(_shopRow);
            shopGroup.interactable = false;
            UIK.After(0.24f, () => { if (shopGroup != null && RC.Shop == sp) shopGroup.interactable = true; });
            int n = sp.Offers.Count + (sp.Group.AllowSkip ? 1 : 0);
            float gap = 6f;
            float total = 348f;
            float w = Mathf.Min(108f, (total - gap * (n - 1)) / n);
            float x0 = -((w + gap) * n - gap) / 2f + w / 2f;
            for (int i = 0; i < sp.Offers.Count; i++)
            {
                var o = sp.Offers[i];
                int idx = i;
                string locked = RC.ShopLockReason(o);
                string gain = RC.RepairText(o.Effect) ?? DB.Text(o.Effect?.ChipTextKey, DB.Text(o.Row.EffectKey + "_Name", ""));
                string name = o.Effect?.EffectType switch
                {
                    "HeroHeal" => "치료", "BarricadeRepair" => "울타리 수리", "SummonMinion" => "양 영입",
                    "OpenChoice" => "전술 습득", "StatMod" => "훈련", _ => "구입"
                };
                var b = UIK.Button(_shopRow, null, Pal.Orange, Pal.OrangeDark, 12, () => RC.BuyShop(idx), 12f);
                b.Rt.AtCenter(x0 + i * (w + gap), 0f, w, 58f);
                var t = UIK.Label(b.Face.transform, name, 11, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                t.rectTransform.TopBand(1f, 17f, 4f, 4f);
                var effect = UIK.Label(b.Face.transform, gain, 9f, Pal.Cream);
                effect.rectTransform.TopBand(18f, 14f, 3f, 3f);
                effect.OneLine();
                t.OneLine();
                var chip = UIK.Box(b.Face.transform, new Color(0f, 0f, 0f, 0.35f), 8f, "Cost");
                chip.rectTransform.AtBottom(0f, 5f, w - 16f, 20f);
                var ic = UIK.Icon(chip.transform, o.PayWithHp ? "Heart" : "Coin", 16f);
                ic.rectTransform.At(4f, 2f, 16f, 16f);
                var pt = UIK.Label(chip.transform, o.Price.ToString(), 11, o.PayWithHp ? Pal.Hex("ffb3ad") : Color.white, TextAnchor.MiddleCenter);
                pt.rectTransform.Fill(18, 0, 2, 0);
                if (o.Discounted)
                {
                    // 원래 가격에 취소선 (UI 기획서 p.21)
                    string orig = o.OriginalPrice.ToString();
                    var ol = UIK.Label(chip.transform, orig, 8.5f, Pal.Hex("d8d0c8"), TextAnchor.MiddleCenter, false);
                    ol.rectTransform.anchorMin = ol.rectTransform.anchorMax = new Vector2(0.5f, 1f);
                    ol.rectTransform.pivot = new Vector2(0.5f, 0f);
                    ol.rectTransform.anchoredPosition = new Vector2(8f, 1f);
                    ol.rectTransform.sizeDelta = new Vector2(40f, 11f);
                    var strike = UIK.Box(ol.transform, Pal.Hex("b45d63"), 0f, "Strike");
                    strike.rectTransform.AtCenter(0f, 0f, orig.Length * 5.2f + 4f, 1.4f);
                    var tag = UIK.Panel(b.Rt, Pal.Red, Pal.Outline, 6f, 1.5f, "Sale");
                    ((RectTransform)tag.transform.parent).At(w - 30f, -8f, 34f, 15f);
                    var tl = UIK.Label(tag.transform, "-30%", 9, Color.white);
                    tl.rectTransform.Fill();
                }
                b.SetEnabled(locked == null);
                if (locked != null) effect.text = locked;
            }
            if (sp.Group.AllowSkip)
            {
                var skip = UIK.Button(_shopRow, "지나가기", Pal.Gray, Pal.GrayDark, 13, RC.SkipShop, 12f);
                skip.Rt.AtCenter(x0 + sp.Offers.Count * (w + gap), 0f, w, 58f);
            }
            for (int i = 0; i < _shopRow.childCount; i++)
            {
                var offer = (RectTransform)_shopRow.GetChild(i);
                if (offer.gameObject.activeSelf) UIK.FadeUp(offer, 10f, 0.16f, Mathf.Min(i, 3) * 0.045f);
            }
        }

        // ------------------------------------------------------------------ 프레임

        bool _holdHintPending;

        void OnChanged()
        {
            if (OverflowNeedsReview) SetJournalOpen(true);
            if (_holdHintPending && RC.CanNextDay && RC.Battle == null && RC.S.Board.Count > 0)
            {
                _holdHintPending = false;
                GameRoot.I.Toast("양을 길게 누르면 능력치를 볼 수 있어요");
                Outgame.P.HoldHintSeen = true;
                Outgame.Save();
            }
            if (!_wasInBattle && RC.Battle != null && RC.Result == null) ShowDayBanner();
            if (_wasInBattle && RC.Battle == null)
            {
                SetJournalOpen(true);
                RebuildLog(showWaveResult: true);
                _resultReadTime = 0.75f;
            }
            _wasInBattle = RC.Battle != null;
            UpdateFieldProp();
            RefreshAll();
            SaveRunIfIdle();
        }

        int _savedSig = -1;

        /// <summary>하루가 끝나 '다음날'을 기다리는 시점마다 런을 저장한다 (모바일에서 앱이 꺼져도 이어 하기).</summary>
        void SaveRunIfIdle()
        {
            if (_resultShown || RC.Result != null || !RC.CanNextDay) return;
            int sig = RC.S.Day * 2 + (RC.Started ? 1 : 0);
            if (sig == _savedSig) return;
            if (RunSave.Write(RC)) _savedSig = sig;
        }

        void RefreshAll()
        {
            RefreshTrack();
            RefreshHud();
            RefreshStats();
            RefreshButtons();
            RefreshPrompts();
        }

        public override void Tick(float dt)
        {
            if (_lastSafe != Screen.safeArea || Mathf.Abs(GameRoot.I.CanvasHeight - _lastCanvasH) > 0.5f || Mathf.Abs(GameRoot.I.FullWidth - _lastCanvasW) > 0.5f) Layout();
            RC.PresentationSpeed = Speed;
            bool paused = ReadingOrPaused;
            bool intro = _battleIntro > 0f;
            if (!paused && intro) _battleIntro = Mathf.Max(0f, _battleIntro - dt);
            if (!paused && !intro) RC.Tick(dt * (RC.Battle != null && RC.Battle.Ended ? 1f : Speed));
            if (RC.Result == null)
            {
                var battle = RC.Battle;
                bool fighting = battle != null && !battle.Ended;
                float heroRatio = RC.S.HeroHp / Mathf.Max(1f, RC.S.HeroMaxHp);
                _crisisMusic = fighting && heroRatio <= (_crisisMusic ? 0.38f : 0.25f);
                Sound.Bgm(_crisisMusic ? "Bgm_Crisis" : fighting && battle.IsBossWave ? "Bgm_Boss" : "Bgm_Battle");
            }
            View.Update(paused ? 0f : dt * (RC.Phase == RunPhase.Battle && !intro ? Speed : 1f));
            bool busy = JournalBusy;
            if (!paused)
            {
                _cardDelay = Mathf.Max(0f, _cardDelay - dt);
                if (_logDirty && _cardDelay == 0f) RebuildLog();
                if (_scrollTime > 0f && _logOpen)
                {
                    float k = Mathf.Min(1f, dt / _scrollTime);
                    _logScroll.verticalNormalizedPosition *= 1f - k;
                    _scrollTime = Mathf.Max(0f, _scrollTime - dt);
                }
            }
            if (busy && !JournalBusy) { RefreshButtons(); RefreshPrompts(); }
            if (!paused && _resultReadTime > 0f)
            {
                _resultReadTime = Mathf.Max(0f, _resultReadTime - dt);
                if (_resultReadTime == 0f)
                {
                    RefreshButtons();
                    RefreshPrompts();
                }
            }
            if (RC.Phase == RunPhase.Battle || RC.Battle != null)
            {
                RefreshHud();
                RefreshStats();
            }
            _coinCount.Tick(dt);
            if (!paused && _trailRatio > _hpFill.rectTransform.anchorMax.x)
            {
                if (_trailHold > 0f) _trailHold -= dt;
                else
                {
                    _trailRatio = Mathf.MoveTowards(_trailRatio, _hpFill.rectTransform.anchorMax.x, dt * 1.35f);
                    _hpTrail.rectTransform.anchorMax = new Vector2(_trailRatio, 1f);
                }
            }
            UpdateFloats(dt);
            UpdateKillTrail(paused ? 0f : dt);
            UpdateStarBadges();
            UpdateMinionInfo();
            bool pressed = BattleView.SimulatedHold || (Pointer.current != null && Pointer.current.press.isPressed);
            if (View.IsPressing && !pressed) View.ForceRelease();
            View.WatchDrag(pressed);
            if (RC.Result != null)
            {
                if (!_settlementStored && Time.unscaledTime >= _saveRetryAt)
                {
                    _saveRetryAt = Time.unscaledTime + 2f;
                    if (RunSave.Write(RC) && Outgame.TrySettle(Stage, RC.Result, RC.S.RunId, out var settled))
                    {
                        Settlement = settled;
                        _settlementStored = true;
                        RunSave.Delete();
                    }
                    else GameRoot.I.Toast("결과 저장 중 · 저장 공간을 확인해 주세요");
                }
                if (_settlementStored && !_resultShown && (_resultReadTime <= 0f || RepeatExpeditionClear)) OnRunFinished();
            }
            HandleBackKey();
        }

        /// <summary>ESC · 안드로이드 뒤로 가기 — 열린 정보 팝업 닫기, 없으면 일시 정지 열기/닫기 (선택이 필요한 팝업은 그대로).</summary>
        void HandleBackKey()
        {
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            if (Ads.Busy) return;   // 광고 · '불러오는 중' 화면이 맨 위
            if (_giveUpConfirm != null) { Close(ref _giveUpConfirm); return; }
            if (_detail != null) { Close(ref _detail); return; }
            if (_acquired != null) { Close(ref _acquired); return; }
            if (_pause != null) { Close(ref _pause); return; }
            if (RC.Result == null && !RC.HasPrompt && RC.Phase != RunPhase.Judging && !RC.AwaitingRevive) ShowPause();
        }

        void OnFlash(string kind)
        {
            switch (kind)
            {
                case "fail": Haptics.Medium(); break;
                case "hurt": if (RC.S.HeroHp > RC.S.HeroMaxHp * 0.25f) break; UIK.Flash(_flash, new Color(1f, 0.1f, 0.1f, 0.35f), 0.5f); UIK.Shake(_battleArea, 6f, 0.3f); BattleView.ShakeCamera(0.1f, 0.3f); Sound.Play("Hurt"); Haptics.Heavy(); break;
                case "great": UIK.Flash(_flash, new Color(1f, 0.85f, 0.3f, 0.25f), 0.4f); break;
                case "boss": break;
            }
        }

        // ------------------------------------------------------------------ 월드 ↔ UI

        public Vector2 WorldToLocal(Vector2 world)
        {
            var cam = GameRoot.I.Cam;
            var sp = cam.WorldToScreenPoint(new Vector3(world.x, world.y, 0f));
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_floatLayer, sp, null, out var local);
            return local;
        }

        readonly Stack<(RectTransform rt, Text t)> _damagePool = new Stack<(RectTransform, Text)>();
        readonly Stack<(RectTransform rt, Text t)> _labelPool = new Stack<(RectTransform, Text)>();

        void SpawnNormalDamage(int id, Vector2 world, int damage)
        {
            if (Outgame.P.ReduceBattleEffects) return;
            for (int i = _floats.Count - 1; i >= 0; i--)
            {
                var f = _floats[i];
                if (f.life >= 0.16f) break;
                if (f.damage <= 0 || f.target != id) continue;
                f.damage += damage;
                f.t.text = f.damage.ToString();
                _floats[i] = f;
                return;
            }
            if (_floats.Count >= 48) return;
            SpawnFloat(world, damage.ToString(), Color.white, 12f);
            int last = _floats.Count - 1;
            var added = _floats[last];
            added.target = id;
            added.damage = damage;
            _floats[last] = added;
        }

        /// <summary>
        /// 같은 종류 문구 ("7마리 적중!" · "4마리 적중!" 처럼 숫자만 다른 것) 가 가까이에서 막 떠올랐으면
        /// 새로 쌓지 않고 그 문구를 바꿔 다시 튀게 한다 — 여러 개가 탑처럼 쌓여 전장을 가리던 문제 (2026-12-10).
        /// </summary>
        bool MergeLabel(Vector2 world, string text, Color color, float size)
        {
            string kind = new string(text.Where(ch => !char.IsDigit(ch)).ToArray());
            var p = WorldToLocal(world);
            for (int i = _floats.Count - 1; i >= 0; i--)
            {
                var f = _floats[i];
                if (f.width <= 0f || f.rt == null || f.life > 0.6f) continue;
                if ((WorldToLocal(f.world) - p).sqrMagnitude > 90f * 90f) continue;
                if (new string(f.t.text.Where(ch => !char.IsDigit(ch)).ToArray()) != kind) continue;
                f.t.text = text;
                f.t.color = color;
                f.t.fontSize = Mathf.Max(f.t.fontSize, Mathf.RoundToInt(size));
                f.width = f.t.preferredWidth + 14f;
                var back = (RectTransform)f.rt.Find("Back");
                if (back != null) back.sizeDelta = new Vector2(f.width, f.t.fontSize + 9f);
                f.life = 0f;   // 처음부터 다시 튀어 오른다
                _floats[i] = f;
                return true;
            }
            return false;
        }

        void SpawnFloat(Vector2 world, string text, Color color, float size)
        {
            if (_floats.Count >= (size <= 10f ? 48 : 60)) return;
            bool label = size >= 11.5f && text.Any(ch => !char.IsDigit(ch) && ch != '+' && ch != '-' && ch != '!' && ch != ' ');
            if (Outgame.P.ReduceBattleEffects && !label) return;
            if (label && MergeLabel(world, text, color, size)) return;
            var pool = label ? _labelPool : _damagePool;
            RectTransform rt;
            Text t;
            if (pool.Count > 0)
            {
                (rt, t) = pool.Pop();
                rt.gameObject.SetActive(true);
                rt.SetAsLastSibling();
                rt.localScale = Vector3.one;
                if (label) rt.GetComponent<CanvasGroup>().alpha = 1f;
                t.text = text;
                t.color = color;
                t.fontSize = Mathf.RoundToInt(size);
            }
            else
            {
                rt = UIK.Node("Float", _floatLayer);
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(120f, 24f);
                if (label)
                {
                    UIK.Box(rt, new Color(0.12f, 0.1f, 0.16f, 0.62f), 8f, "Back").raycastTarget = false;
                    rt.gameObject.AddComponent<CanvasGroup>();
                }
                t = UIK.Label(rt, text, size, color, TextAnchor.MiddleCenter, true, Pal.Outline, label ? 1.8f : 1.4f);
                t.rectTransform.Fill();
                t.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            rt.anchoredPosition = WorldToLocal(world);
            float lift = 0f, width = 0f;
            if (label)
            {
                var back = (RectTransform)rt.Find("Back");
                back.anchorMin = back.anchorMax = new Vector2(0.5f, 0.5f);
                width = t.preferredWidth + 14f;
                back.sizeDelta = new Vector2(width, size + 9f);
                // 아직 떠 있는 다른 문구와 겹치면 받침 높이만큼 위로 (같은 순간 '선제 타격' · 기술 이름이 한자리에 몰려도 읽히게)
                var p = WorldToLocal(world);
                float h = size + 11f;
                for (int pass = 0; pass < 4; pass++)
                {
                    bool hit = false;
                    foreach (var o in _floats)
                    {
                        if (o.width <= 0f || o.rt == null || o.life > o.dur * 0.75f) continue;
                        var q = WorldToLocal(o.world) + new Vector2(0f, o.lift);
                        if (Mathf.Abs(q.x - p.x) < (o.width + width) * 0.5f && Mathf.Abs(q.y - (p.y + lift)) < h) { lift = q.y - p.y + h; hit = true; }
                    }
                    if (!hit) break;
                }
            }
            _floats.Add((rt, t, world, 0f, label ? 1.25f : size >= 14f ? 0.95f : 0.7f, -1, 0, lift, width));
        }

        const float HudBandHeight = 72f;

        void UpdateFloats(float dt)
        {
            for (int i = _floats.Count - 1; i >= 0; i--)
            {
                var f = _floats[i];
                f.life += dt;
                if (f.rt == null || f.life >= f.dur)
                {
                    if (f.rt != null)
                    {
                        f.rt.gameObject.SetActive(false);
                        (f.width > 0f ? _labelPool : _damagePool).Push((f.rt, f.t));
                    }
                    _floats.RemoveAt(i);
                    continue;
                }
                float k = f.life / f.dur;
                var p = WorldToLocal(f.world);
                p.y += f.lift + 18f * k + (k < 0.15f ? (0.15f - k) * -40f : 0f);
                if (f.width > 0f)
                {
                    var rect = _floatLayer.rect;
                    float half = Mathf.Min(rect.width * 0.5f, f.width * 0.5f + 3f);
                    p.x = Mathf.Clamp(p.x, rect.xMin + half, rect.xMax - half);
                    p.y = Mathf.Min(p.y, rect.yMax - f.t.fontSize - 8f);
                }
                // 위쪽 HUD 띠(톱니 · 웨이브 · 보스 체력 띠, 위에서 72) 아래에서 멈춘다 — 숫자 · 기술 이름이 보스 체력을 가리지 않게. 2026-12-10
                p.y = Mathf.Min(p.y, _floatLayer.rect.yMax - HudBandHeight - f.t.fontSize * 0.5f - (f.width > 0f ? 5f : 0f));
                f.rt.anchoredPosition = p;
                float s = Outgame.P.ReduceBattleEffects ? 1f : k < 0.12f ? 0.7f + k / 0.12f * 0.5f : k < 0.25f ? 1.2f - (k - 0.12f) / 0.13f * 0.2f : 1f;
                f.rt.localScale = Vector3.one * s;
                var c = f.t.color;
                c.a = k < 0.7f ? 1f : 1f - (k - 0.7f) / 0.3f;
                f.t.color = c;
                var group = f.rt.GetComponent<CanvasGroup>();
                if (group != null) group.alpha = c.a;
                _floats[i] = f;
            }
        }

        // ------------------------------------------------------------------ 마지막 처치 → 결과 기록 · 다음날

        bool _pulseNextDay;
        readonly List<(RectTransform rt, Vector2 from, Vector2 ctrl, float t, float dur)> _killTrail = new List<(RectTransform, Vector2, Vector2, float, float)>();

        /// <summary>
        /// 마지막 처치 — 금빛 조각이 전장에서 아래 기록 줄(결과 카드가 뜨는 곳)로 날아가고, '다음날'이 켜질 때 버튼이 한 번 튄다.
        /// 다음 입력 시점은 그대로 (전투 종료 대기 0.9초 안에서 끝나는 연출만).
        /// </summary>
        void OnFinalKill(Vector2 world, bool boss)
        {
            _pulseNextDay = true;
            var from = ScreenLocal(GameRoot.I.Cam.WorldToScreenPoint(new Vector3(world.x, world.y + 0.6f, 0f)));
            int count = Outgame.P.ReduceBattleEffects ? 1 : 7;
            for (int k = 0; k < count; k++)
            {
                bool seal = boss && k == count / 2;
                var ic = UIK.Icon(Root, seal ? "CrownedHoof" : "Star", seal ? 26f : 15f);
                ic.raycastTarget = false;
                ic.color = new Color(1f, 0.88f, 0.4f);
                var rt = ic.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = from;
                // 퍼졌다가 모이는 곡선 (조각마다 조금씩 다른 조절점)
                var ctrl = from + new Vector2((k - count / 2) * 26f, 70f + (k % 3) * 18f);
                _killTrail.Add((rt, from, ctrl, -k * 0.035f, 0.62f));
            }
        }

        Vector2 ScreenLocal(Vector3 screen)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, screen, null, out var local);
            return local;
        }

        void UpdateKillTrail(float dt)
        {
            if (_killTrail.Count == 0) return;
            // 목적지 = 아래 기록 줄 (전투가 끝나면 그 위로 결과 카드가 펼쳐진다)
            var cap = _journalCaption.rectTransform;
            var to = ScreenLocal(RectTransformUtility.WorldToScreenPoint(null, cap.TransformPoint(cap.rect.center)));
            for (int i = _killTrail.Count - 1; i >= 0; i--)
            {
                var f = _killTrail[i];
                f.t += dt;
                if (f.rt == null || f.t >= f.dur)
                {
                    if (f.rt != null) Object.Destroy(f.rt.gameObject);
                    _killTrail.RemoveAt(i);
                    continue;
                }
                _killTrail[i] = f;
                float k = Mathf.Clamp01(f.t / f.dur);
                if (f.t < 0f) { f.rt.localScale = Vector3.zero; continue; }
                float e = k * k;   // 처음엔 천천히, 끝에서 빨려 들어감
                var a = Vector2.Lerp(f.from, f.ctrl, e);
                var b = Vector2.Lerp(f.ctrl, to, e);
                f.rt.anchoredPosition = Vector2.Lerp(a, b, e);
                f.rt.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.55f, k);
            }
        }

        MergeBadge MakeStarBadge()
        {
            var back = UIK.Box(_floatLayer, Pal.Outline, 2f, "MergeProgress");
            var root = back.rectTransform;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(27f, 9f);
            UIK.Icon(root, "Star", 7f).rectTransform.At(1f, 1f, 7f, 7f);
            var rank = UIK.Label(root, "", 7, Pal.Cream, TextAnchor.MiddleLeft);
            rank.rectTransform.At(8f, 0f, 5f, 9f);
            var track = UIK.Box(root, Pal.PanelDark2, 0f, "Track").rectTransform;
            track.At(13f, 2.5f, 12f, 4f);
            var fill = UIK.Box(track, Pal.Gold, 0f, "Progress").rectTransform;
            fill.Fill();
            root.gameObject.SetActive(false);
            return new MergeBadge { Root = root, Rank = rank, Track = track, Fill = fill };
        }

        void UpdateStarBadges()
        {
            var board = RC.S.Board;
            int obstacleCount = 0;
            for (int i = 0; i < board.Slots.Length; i++)
            {
                if (board.Slots[i] == null) continue;
                var body = View.MinionBounds(i);
                if (body.size.x <= 0f || body.size.y <= 0f) continue;
                // 스프라이트의 상반부를 보호하되 칸 안의 발밑 공간은 배지에 쓴다.
                var min = WorldToLocal(body.min + new Vector3(body.size.x * 0.20f, body.size.y * 0.48f));
                var max = WorldToLocal(body.max - new Vector3(body.size.x * 0.20f, body.size.y * 0.09f));
                _badgeFaceBounds[obstacleCount++] = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            }
            for (int i = 0; i < _starBadges.Length; i++)
            {
                var m = board.Slots[i];
                var badge = _starBadges[i];
                badge.Root.gameObject.SetActive(m != null);
                if (m == null) { badge.LastStar = -1; continue; }
                badge.Root.anchoredPosition = SlotBadgePosition(i, badge.Root.rect.size, obstacleCount);
                // 합성 재료가 날아오는 동안은 예전 성급 (막대는 가득) — 도착 프레임에 새 성급으로 바뀌며 튄다
                int star = View.ShownStar(i);
                bool arriving = View.MergeArriving(i);
                int need = MinionBoard.MergeNeeded(star);
                if (badge.LastStar != star)
                {
                    // 승급이 아니라 다른 칸에서 옮겨 온 양이면 튀지 않는다
                    bool moved = false;
                    foreach (var o in _starBadges) if (o != badge && o.Minion == m) moved = true;
                    bool up = !moved && badge.LastStar > 0 && star > badge.LastStar;
                    badge.LastStar = star;
                    badge.Rank.text = need == 0 ? $"{star} MAX" : star.ToString();
                    badge.Rank.rectTransform.At(8f, 0f, need == 0 ? 18f : 5f, 9f);
                    badge.Track.gameObject.SetActive(need > 0);
                    if (up)
                    {
                        UIK.Pop(badge.Root, 0.55f, 0.26f);
                        BattleView.Trace?.Invoke($"성급 뱃지 ★{star}");
                    }
                }
                if (need > 0)
                    badge.Fill.anchorMax = new Vector2(arriving ? 1f : Mathf.Clamp01((float)board.SameCount(m) / need), 1f);
            }
            for (int i = 0; i < _starBadges.Length; i++) _starBadges[i].Minion = board.Slots[i];
        }

        Vector2 SlotBadgePosition(int slot, Vector2 size, int faceCount)
        {
            var bounds = View.SlotBounds(slot);
            Vector2 min = WorldToLocal(bounds.min);
            Vector2 max = WorldToLocal(bounds.max);
            Vector2 center = (min + max) * 0.5f;
            Vector2 inset = size * 0.5f + Vector2.one;
            float bottom = Mathf.Min(min.y + inset.y, center.y);
            float top = Mathf.Max(max.y - inset.y, center.y);
            float left = Mathf.Min(min.x + inset.x, center.x);
            float right = Mathf.Max(max.x - inset.x, center.x);
            var best = new Vector2(center.x, bottom);
            float bestOverlap = float.PositiveInfinity;

            // 이동 범위는 해당 칸의 위·아래 가장자리로 제한한다.
            for (int i = 0; i < 6; i++)
            {
                float x = i % 3 == 0 ? center.x : i % 3 == 1 ? left : right;
                var candidate = new Vector2(x, i < 3 ? bottom : top);
                var badge = new Rect(candidate - size * 0.5f, size);
                float overlap = 0f;
                for (int j = 0; j < faceCount; j++)
                {
                    var face = _badgeFaceBounds[j];
                    float width = Mathf.Max(0f, Mathf.Min(badge.xMax, face.xMax) - Mathf.Max(badge.xMin, face.xMin));
                    float height = Mathf.Max(0f, Mathf.Min(badge.yMax, face.yMax) - Mathf.Max(badge.yMin, face.yMin));
                    overlap += width * height;
                }
                if (overlap <= 0f) return candidate;
                if (overlap < bestOverlap) { best = candidate; bestOverlap = overlap; }
            }
            return best;
        }

        // ------------------------------------------------------------------ 자동 진행(검증)용

        public void SetSpeed(float s) => Speed = s;
        public void DebugShowInfo(int slot) => ShowMinionInfo(slot);
        public void DebugHideInfo() => HideMinionInfo();

        public void AutoRevive()
        {
            if (Root == null || !RC.AwaitingRevive) return;
            Close(ref _result);
            _defeatShown = false;
            RC.Revive();
            View.PulseFence(true);
            PingCell(_hpCell, Pal.Green);
            Sound.Play("Heal", 0.75f);
            GameRoot.I.Toast("부활 · 영웅과 울타리 회복", icon: SpriteLib.Icon("Heart"));
        }

        // ------------------------------------------------------------------ 런 종료

        bool ExpeditionClear => RC.Result?.Victory == true && Stage.Key == DB.StageList[DB.StageList.Count - 1].Key;
        bool RepeatExpeditionClear => ExpeditionClear && Settlement != null && !Settlement.FirstClear;

        void OnRunFinished()
        {
            _resultShown = true;
            if (!RepeatExpeditionClear && RC.Result.Victory && RC.LastOutcome == BattleOutcome.Cleared && RC.S.IsBossDay(RC.S.Day))
            {
                View.SetEventProp("Chest");
                UIK.After(0.36f, () =>
                {
                    if (Root == null) return;
                    View.OpenEventChest();
                    UIK.After(0.4f, () => { if (Root != null) ShowResult(); });
                });
            }
            else ShowResult();
        }
    }
}
