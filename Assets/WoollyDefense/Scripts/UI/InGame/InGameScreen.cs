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
        const float StatH = 40f, LogH = 152f, LogToggleH = 32f, ButtonsH = 78f;
        bool _logOpen, _wasInBattle;
        float _journalLift;
        float BottomH => StatH + ButtonsH + LogToggleH;
        RectTransform _journal;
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
        Image _hpFill;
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
        Text _battleStatus;
        RectTransform _bossBanner;
        Rect _lastSafe;
        RectTransform _shopRow;
        RectTransform _choiceListBtn;
        // 오버레이 (숫자 · 성급 뱃지)
        // lift · width: 강조 문구끼리 겹치면 위로 쌓는 높이와 받침 폭 (숫자는 0)
        readonly List<(RectTransform rt, Text t, Vector2 world, float life, float dur, int target, int damage, float lift, float width)> _floats
            = new List<(RectTransform, Text, Vector2, float, float, int, int, float, float)>();
        sealed class MergeBadge
        {
            public RectTransform Root, Track, Fill;
            public Text Rank;
            public int LastStar = -1;
        }
        readonly MergeBadge[] _starBadges;
        RectTransform _replaceBanner;

        float _lastCanvasH = -1f, _lastCanvasW = -1f;
        bool _resultShown;
        string _lastShopKey, _lastChoiceKey;
        bool _judgeShown, _overflowShown;

        /// <summary>검증용 (TempoCapture) — 다음 런의 시드를 고정한다. 평소에는 null.</summary>
        public static int? ForcedSeed;

        public InGameScreen(RectTransform parent, StageRow stage, RunLoadout loadout, RunSave resume = null) : base(parent, "InGame")
        {
            Stage = stage;
            var s = resume != null ? resume.CreateState() : new RunState(stage, loadout, ForcedSeed ?? System.Environment.TickCount);
            RC = new RunController(s);
            Speed = loadout.SpeedUnlocked && Outgame.P.SpeedX2 ? SpeedOptions().Max() : SpeedOptions().Min();

            BuildLayout();
            View = new BattleView(RC);
            View.FloatText = SpawnFloat;
            View.NormalDamage = SpawnNormalDamage;
            View.WallBroken = () => UIK.Flash(_flash, new Color(1f, 0.45f, 0.15f, 0.24f), 0.28f);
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
            View.BossAppear = (k, n) => ShowBossBanner(k, n);
            View.FinalKill = OnFinalKill;
            _starBadges = new MergeBadge[RC.S.Map.Slots.Length];
            for (int i = 0; i < _starBadges.Length; i++) _starBadges[i] = MakeStarBadge();

            RC.Log.Added += _ => _logDirty = true;
            RC.Log.Cleared += () => { SetJournalOpen(false); _logDirty = true; };
            RC.Changed += OnChanged;
            // 칸이 바뀌는 순간 (소환 · 합성 · 승급) 열린 기록이 영웅 옆 칸을 가리면 접는다 — 착지 · 성급 변화가 보이게 ('기록 +' 로 다시 열림)
            RC.Merged += mi => { SetJournalOpen(false); View.PlayMerge(mi); };
            RC.Promoted += (slot, m) => { SetJournalOpen(false); View.ShowPromotion(slot, m); };
            // 길게 누르기 안내는 첫 소환 때가 아니라 첫 웨이브가 끝난 뒤 (출정 소환 직후 바로 웨이브가 시작돼 첫 접촉 장면을 가렸음)
            RC.Summoned += (m, slot) => { SetJournalOpen(false); View.PlaySummon(slot); Sound.Play("Summon");
                if (!Outgame.P.HoldHintSeen) _holdHintPending = true; };
            RC.Flash += OnFlash;
            RC.StatPing += OnStatPing;
            if (resume != null) RC.Resume(resume);
            else RC.Begin();
            Layout();
            RebuildLog();
            RefreshAll();
        }

        public override void Dispose()
        {
            View?.Dispose();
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

        /// <summary>캔버스 높이에 맞춰 전투 카메라 뷰포트와 줌을 다시 잡는다 (UI 기획서 p.04 — 라인 길이 고정, 최대 ×1.15).</summary>
        void Layout()
        {
            float H = GameRoot.I.CanvasHeight;
            float W = GameRoot.I.CanvasWidth;
            _bottom.BottomBand(0f, BottomH);
            _lastSafe = Screen.safeArea;
            _lastCanvasH = H;
            _lastCanvasW = GameRoot.I.FullWidth;
            _battleArea.Fill(0f, 0f, 0f, BottomH);
            float areaH = Mathf.Max(100f, H - BottomH);
            var cam = GameRoot.I.Cam;
            float full = Mathf.Max(W, GameRoot.I.FullWidth);
            const float bottomWorld = -1.25f;
            // 구도 (2026-11-28) — 길 · 쓰는 칸 · 굴 입구를 감싸는 영역이 화면을 채우게 줌을 잡는다 (입구 · 첫 타격 지점 · 울타리가 한눈에).
            // 예전 값 (25dp/m × 최대 1.15, 폭 12.8m 고정)은 세로가 긴 폰에서 굴 위로 숲이 6m 넘게 남고 유닛이 작았다.
            var (contentHalfW, contentTop) = BattleContent();
            const float hudDp = 56f;   // 위쪽 WAVE 표시 · 설정 · 배속 버튼 자리 (폴드 내부처럼 세로가 짧으면 이 값이 줌을 정함)
            float fitW = W / (2f * contentHalfW);
            float fitH = (areaH - hudDp) / Mathf.Max(4f, contentTop - bottomWorld);
            float dpPerM = Mathf.Clamp(Mathf.Min(fitW, fitH), 22f, 40f);
            // 넓은 화면(태블릿)은 UI 컬럼 밖까지 맵을 보여 준다 — 맵 가장자리까지만 (UI 기획서 p.04)
            var map = RC.S.Map;
            float mapHalf = map.FromTilemap ? Mathf.Max(6.4f, map.Bounds.width / 2f - 1f) : 7.6f;
            float camW = Mathf.Clamp(2f * mapHalf * dpPerM, W, full);
            Rect safe = GameRoot.I.SafeViewport;
            float width = Mathf.Min(camW / full, safe.width);
            cam.rect = new Rect(safe.center.x - width / 2f, safe.y + safe.height * BottomH / H, width, safe.height * areaH / H);
            GameRoot.I.SetSideBars(BottomH);
            float ortho = areaH / dpPerM / 2f;
            cam.orthographicSize = ortho;
            cam.transform.position = new Vector3(0f, bottomWorld + ortho, -10f);
            View?.FitBackdrop(bottomWorld, bottomWorld + 2f * ortho);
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

            _waveBg = UIK.Box(_hud, new Color(0.08f, 0.07f, 0.12f, 0.72f), 9f, "Wave");
            _waveBg.rectTransform.At(8f, 44f, 150f, 20f);
            _waveLabel = UIK.Label(_waveBg.transform, "", 10.5f, Color.white, TextAnchor.MiddleCenter);
            _waveLabel.rectTransform.Fill(6, 0, 6, 0);
            _waveLabel.OneLine();
            _timerBar = UIK.Box(_hud, new Color(0f, 0f, 0f, 0.5f), 2f, "Timer").rectTransform;
            _timerBar.At(12f, 66f, 142f, 4f);
            _timerFill = UIK.Box(_timerBar, Pal.Gold, 2f, "Fill");
            _timerFill.rectTransform.Fill();

            _bossBar = UIK.Node("BossBar", _hud);
            _bossBar.sizeDelta = new Vector2(150f, 26f);
            var bb = UIK.Box(_bossBar, Pal.Outline, 5f, "Bg");
            bb.rectTransform.At(0f, 12f, 150f, 14f);
            bb.rectTransform.anchorMin = bb.rectTransform.anchorMax = new Vector2(0f, 1f);
            var bbIn = UIK.Box(bb.transform, Pal.Hex("3a2850"), 4f, "In");
            bbIn.rectTransform.Fill(2, 2, 2, 2);
            _bossFill = UIK.Box(bbIn.transform, Pal.Purple, 4f, "Fill");
            _bossFill.rectTransform.Fill();
            _bossText = UIK.Label(_bossBar, "", 10, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            _bossText.rectTransform.At(0f, -2f, 150f, 14f);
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

        void RefreshHud()
        {
            var w = RC.Battle;
            if (w != null && _battleStatus != null) _battleStatus.text = w.IsBossWave ? "보스전" : $"전투 중 · 남은 적 {w.RemainingEnemies}";
            var rule = RC.S.TodayRule;
            bool boss = rule.WaveType == "Boss" || rule.WaveType == "FinalBoss";
            string label;
            if (w != null)
            {
                if (w.Ended && w.Outcome != BattleOutcome.Cleared) label = "TIME OVER";
                else label = $"WAVE {RC.S.Day} · 늑대 {w.RemainingEnemies}/{w.TotalEnemies}";
            }
            else
            {
                int total = DB.WaveGroups.TryGetValue(RC.S.Today.WaveGroupKey, out var rows) ? rows.Sum(r => r.SpawnCount) : 0;
                label = $"WAVE {RC.S.Day} · 늑대 ×{total}";
            }
            if (boss) label = (w != null ? "BOSS · " : "BOSS WAVE · ") + label.Replace("WAVE " + RC.S.Day + " · ", "");
            _waveLabel.text = label;
            _waveBg.color = boss || (w != null && w.Ended && w.Outcome != BattleOutcome.Cleared) ? new Color(0.75f, 0.18f, 0.16f, 0.9f) : new Color(0.08f, 0.07f, 0.12f, 0.72f);
            _timerBar.gameObject.SetActive(w != null);
            if (w != null)
            {
                float k = Mathf.Clamp01(w.TimeLeft / Mathf.Max(1f, w.Duration));
                bool drain = rule.TimerUI == "TimerDrain";
                _timerFill.rectTransform.anchorMax = new Vector2(drain ? k : 1f - k, 1f);
                _timerFill.color = k < 0.2f ? Pal.Red : boss ? Pal.Purple : Pal.Gold;
            }
            bool speedOk = RC.S.Loadout.SpeedUnlocked;
            _speedBtn.SetText(speedOk ? "x" + Speed.ToString("0.#") : "Lv" + DB.RuleInt("SpeedUnlockAccountLevel", 3));
            _speedBtn.SetEnabled(speedOk);

            // 보스 체력 바 — 보스를 따라 움직이고 화면 위 44dp 에서 멈춤
            var bossE = w?.Boss;
            _waveBg.gameObject.SetActive(_bossBanner == null);
            bool showBoss = _bossBanner == null && bossE != null && !bossE.Dead && !w.Ended;
            _bossBar.gameObject.SetActive(showBoss);
            if (showBoss)
            {
                var p = WorldToLocal(bossE.Pos + new Vector2(0f, 3.1f));
                float top = _floatLayer.rect.height / 2f - 44f - 26f;
                p.y = Mathf.Min(p.y, top);
                _bossBar.anchorMin = _bossBar.anchorMax = new Vector2(0.5f, 0.5f);
                _bossBar.pivot = new Vector2(0.5f, 0f);
                _bossBar.anchoredPosition = new Vector2(Mathf.Clamp(p.x, -100f, 100f), p.y);
                _bossFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(bossE.HpRatio), 1f);
                _bossText.text = $"{DB.UnitName(bossE.Def.Key)} {Mathf.CeilToInt(bossE.HpRatio * 100f)}%";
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
            var cell = UIK.Box(_bottom, LobbyKit.PillColor, 13f, "Cell").rectTransform;
            cell.At(x, 11f, w, 26f);
            var t = UIK.Label(_bottom, title, 8, Pal.Cream, TextAnchor.MiddleCenter, false);
            t.rectTransform.At(x, 0f, w, 11f);
            return cell;
        }

        void BuildStatBar()
        {
            _hpCell = StatCell("영웅 체력", 6f, 178f);
            var heart = UIK.Icon(_hpCell, "Heart", 30f);
            heart.rectTransform.At(-4f, -3f, 32f, 32f);
            _hpPct = UIK.Label(heart.transform, "100%", 8, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            _hpPct.rectTransform.Fill(0, 2, 0, 0);
            var barBg = UIK.Box(_hpCell, Pal.Hex("3a3442"), 5f, "HpBg");
            barBg.rectTransform.At(30f, 8f, 140f, 11f);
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
            _atkText.rectTransform.Fill(20, 0, 6, 0);
            UIK.Hit(_atkCell, () => ShowStatDetail("atk"));
            _atkCell.name = "AtkCell";

            _coinCell = StatCell("재화", 248f, 50f);
            var coin = UIK.Icon(_coinCell, "Coin", 20f);
            coin.rectTransform.At(2f, 3f, 20f, 20f);
            _coinText = UIK.Label(_coinCell, "", 12, Color.white, TextAnchor.MiddleRight);
            _coinText.rectTransform.Fill(20, 0, 5, 0);
            _coinText.OneLine();

            _minionCell = StatCell("미니언", 302f, 52f);
            var sheep = UIK.Pic(_minionCell, SpriteLib.Portrait("10201_SwordLam"));
            sheep.rectTransform.At(0f, 1f, 24f, 24f);
            _minionText = UIK.Label(_minionCell, "", 11, Color.white, TextAnchor.MiddleRight);
            _minionText.rectTransform.Fill(20, 0, 5, 0);
            UIK.Hit(_minionCell, () => ShowStatDetail("minion"));
            _minionCell.name = "MinionCell";
        }

        void RefreshStats()
        {
            var s = RC.S;
            float r = Mathf.Clamp01(s.HeroHp / Mathf.Max(1f, s.HeroMaxHp));
            _hpFill.color = Pal.HeroHealth(r);
            _hpFill.rectTransform.anchorMax = new Vector2(r, 1f);
            _hpPct.text = Mathf.CeilToInt(r * 100f) + "%";
            _hpText.text = $"{Mathf.CeilToInt(s.HeroHp)} / {Mathf.RoundToInt(s.HeroMaxHp)}";
            float atk = RC.Battle != null ? RC.Battle.HeroAtk : s.HeroAttack;
            _atkText.text = Mathf.RoundToInt(atk).ToString();
            _coinText.text = s.Coin.ToString();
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
                case "coin-": PingCell(_coinCell, Pal.Red); break;
                case "coin+": PingCell(_coinCell, Pal.Gold); Sound.Play("Coin", 0.7f, 0.15f); break;
                case "atk+": PingCell(_atkCell, Pal.Blue); break;
                case "atk-": PingCell(_atkCell, Pal.Red); break;
                case "minion": PingCell(_minionCell, Pal.Green); break;
            }
        }

        void PingCell(RectTransform cell, Color c)
        {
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
            toggle.rectTransform.TopBand(StatH, LogToggleH, 6f, 6f);
            _journalCaption = UIK.Label(toggle.transform, "", 12f, Pal.Cream, TextAnchor.MiddleLeft);
            _journalCaption.rectTransform.Fill(10f, 0f, 7f, 0f);
            _journalCaption.OneLine();
            UIK.Hit(toggle.rectTransform, () =>
            {
                SetJournalOpen(!_logOpen);
                RebuildLog();
            });
            _journal = UIK.Node("Log", _bottom);
            _journal.BottomBand(BottomH, LogH);
            var paper = UIK.Box(_journal, Pal.PanelDark, 8f, "JournalBack");
            paper.rectTransform.Fill();
            paper.raycastTarget = true;
            _journal.gameObject.SetActive(false);
            _logContent = UIK.VScroll(_journal, out _logScroll, 4f, new RectOffset(6, 6, 4, 4));
            _logScroll.GetComponent<RectTransform>().Fill();
            var fit = _logContent.GetComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        void SetJournalOpen(bool open)
        {
            if (_logOpen == open) return;
            _logOpen = open;
            _journal.gameObject.SetActive(open);
            _journalLift = open ? 22f : 0f;
            _journal.BottomBand(BottomH - _journalLift, LogH);
        }

        void RebuildLog()
        {
            _logDirty = false;
            var log = RC.Log;
            string latest = log.Cards.Count > 0 ? LobbyKit.StripTag(log.Cards[log.Cards.Count - 1].Text) : HeaderText(log);
            _journalCaption.text = _logOpen ? "전투 기록 접기  −" : "기록  +    " + latest;
            if (!_logOpen) return;
            // 새로 생긴 카드만 추가, 날이 바뀌면 전부 다시
            bool newDay = _logHeader == null || _logHeader.text != HeaderText(log);
            if (newDay)
            {
                UIK.Clear(_logContent);
                _cardViews.Clear();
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
            bool animateCards = _cardViews.Count > 0;
            foreach (var c in log.Cards)
            {
                if (_cardViews.TryGetValue(c, out var view))
                {
                    RefreshCard(view, c);
                    continue;
                }
                var cv = MakeCard(c);
                _cardViews[c] = cv;
                if (animateCards) UIK.FadeUp(cv, 8f, 0.18f);
            }
            Canvas.ForceUpdateCanvases();
            _logScroll.StopMovement();
            _logScroll.verticalNormalizedPosition = 0f;
        }

        static string HeaderText(RunLog log) => $"{log.Day}일차";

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
            face.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            face.rectTransform.Fill(2, 2, 2, 2);
            RefreshCardContent(inner, c);
            return holder;
        }

        void RefreshCard(RectTransform holder, LogCard c)
        {
            var inner = (RectTransform)holder.GetChild(0);
            int needChips = c.Chips.Count;
            var chips = inner.Find("Chips");
            int hasChips = chips != null ? chips.childCount : 0;
            var txtT = inner.Find("Text");
            var txt = txtT != null ? txtT.GetComponent<Text>() : null;
            if (needChips == hasChips && txt != null && txt.text == c.Text) return;
            for (int i = inner.childCount - 1; i >= 0; i--)
            {
                var ch = inner.GetChild(i);
                if (ch.name == "Face") continue;
                ch.SetParent(null, false);
                Object.Destroy(ch.gameObject);
            }
            RefreshCardContent(inner, c);
        }

        void RefreshCardContent(RectTransform inner, LogCard c)
        {
            var (fill, line) = CardColors(c.Style);
            inner.GetComponent<Image>().color = line;
            inner.Find("Face").GetComponent<Image>().color = fill;

            var t = UIK.Label(inner, c.Text, 11, Pal.Ink, TextAnchor.MiddleLeft, false);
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
                brt.anchoredPosition = new Vector2(-8f, -1f);
                brt.sizeDelta = new Vector2(Mathf.Max(40f, bt.Length * 11f + 12f), 18f);
                var bl = UIK.Label(b.transform, bt, 10, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                bl.rectTransform.Fill();
                t.rectTransform.sizeDelta = Vector2.zero;
            }
            if (c.Chips.Count > 0)
            {
                var row = UIK.Node("Chips", inner);
                var hl = row.gameObject.AddComponent<HorizontalLayoutGroup>();
                hl.spacing = 5f;
                hl.childControlWidth = true;
                hl.childControlHeight = true;
                hl.childForceExpandWidth = false;
                hl.childAlignment = TextAnchor.MiddleLeft;
                UIK.Layout(row, 22f);
                foreach (var chip in c.Chips.Take(4)) MakeChip(row, chip);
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
                case LogBadge.Normal: return ("보통", Pal.Green);
                case LogBadge.Fail: return ("실패", Pal.Red);
                case LogBadge.Great: return ("대성공", Pal.GoldDark);
                case LogBadge.Boss: return ("보스", Pal.Purple);
                case LogBadge.TimeOver: return ("TIME OVER", Pal.Red);
                case LogBadge.Clear: return ("방어 성공", Pal.Blue);
            }
            return ("", Pal.Gray);
        }

        void MakeChip(RectTransform row, LogChip chip)
        {
            var c = UIK.Box(row, Pal.Chip(chip.Color), 10f, "Chip");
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
            var t = UIK.Label(c.transform, chip.Text, 10, Color.white, TextAnchor.MiddleLeft);
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            UIK.Layout(t, 18f);
        }

        // ------------------------------------------------------------------ 하단 버튼

        void BuildButtons()
        {
            var area = UIK.Node("Buttons", _bottom);
            area.BottomBand(0f, ButtonsH);
            _mainBtn = UIK.Button(area, "다음날", Pal.Green, Pal.GreenDark, 21, OnMain, 16f);
            _mainBtn.Rt.AtCenter(0f, 2f, 180f, 52f);
            _battleStatus = UIK.Label(area, "", 17, Pal.Cream);
            _battleStatus.rectTransform.AtCenter(0f, 2f, 184f, 48f);

            _shopRow = UIK.Node("Shop", area);
            _shopRow.Fill(6, 8, 6, 8);
            _shopRow.gameObject.SetActive(false);

            var cl = UIK.Button(area, null, Pal.Orange, Pal.OrangeDark, 10, ShowAcquired, 9f);
            _choiceListBtn = cl.Rt;
            _choiceListBtn.name = "AcquiredButton";
            _choiceListBtn.anchorMin = _choiceListBtn.anchorMax = new Vector2(1f, 0.5f);
            _choiceListBtn.pivot = new Vector2(1f, 0.5f);
            _choiceListBtn.anchoredPosition = new Vector2(-16f, 6f);
            _choiceListBtn.sizeDelta = new Vector2(40f, 40f);
            var st = UIK.Icon(cl.Face.transform, "Star", 26f);
            st.rectTransform.AtCenter(0f, 1f, 26f, 26f);
            var lbl = UIK.Label(area, "기술 트리", 9, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            lbl.rectTransform.anchorMin = lbl.rectTransform.anchorMax = new Vector2(1f, 0f);
            lbl.rectTransform.pivot = new Vector2(1f, 0f);
            lbl.rectTransform.anchoredPosition = new Vector2(-4f, 3f);
            lbl.rectTransform.sizeDelta = new Vector2(64f, 14f);
            lbl.name = "ChoiceLabel";
        }

        void OnMain()
        {
            if (!RC.CanNextDay) return;
            if (!Outgame.P.NextDayCoachSeen)
            {
                Outgame.P.NextDayCoachSeen = true;
                Outgame.Save();
            }
            RC.NextDay();
        }

        void RefreshButtons()
        {
            bool shop = RC.Shop != null;
            _shopRow.gameObject.SetActive(shop);
            _mainBtn.Show(!shop && RC.Result == null && RC.Phase != RunPhase.Battle);
            _battleStatus.gameObject.SetActive(!shop && RC.Result == null && RC.Phase == RunPhase.Battle);
            _choiceListBtn.gameObject.SetActive(!shop);
            var lbl = _choiceListBtn.parent.Find("ChoiceLabel");
            if (lbl != null) lbl.gameObject.SetActive(!shop);

            if (shop)
            {
                var key = string.Join(",", RC.Shop.Offers.Select(o => o.Row.Key)) + RC.S.Coin + "|" + RC.S.HeroHp;
                if (key != _lastShopKey) { _lastShopKey = key; BuildShopRow(); }
                return;
            }
            _lastShopKey = null;
            if (RC.CanNextDay)
            {
                _mainBtn.SetText(Outgame.P.NextDayCoachSeen ? "다음날" : "눌러서 다음날로");
                _mainBtn.SetColors(Pal.Green, Pal.GreenDark);
                _mainBtn.SetEnabled(true);
                if (_pulseNextDay)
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
            int n = sp.Offers.Count + (sp.Group.AllowSkip ? 1 : 0);
            float gap = 6f;
            float total = 348f;
            float w = Mathf.Min(108f, (total - gap * (n - 1)) / n);
            float x0 = -((w + gap) * n - gap) / 2f + w / 2f;
            for (int i = 0; i < sp.Offers.Count; i++)
            {
                var o = sp.Offers[i];
                int idx = i;
                bool can = RC.CanBuy(o);
                var name = DB.Text(o.Effect != null ? o.Effect.Key + "_Name" : o.Row.EffectKey, o.Row.EffectKey);
                var b = UIK.Button(_shopRow, null, Pal.Orange, Pal.OrangeDark, 12, () => RC.BuyShop(idx), 12f);
                b.Rt.AtCenter(x0 + i * (w + gap), 0f, w, 58f);
                var t = UIK.Label(b.Face.transform, name, 11, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                t.rectTransform.TopBand(4f, 18f, 4f, 4f);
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
                b.SetEnabled(can);
                if (!can)
                {
                    var lack = UIK.Label(b.Rt, "부족", 9, Pal.Hex("eed6d0"), TextAnchor.UpperRight, true, Pal.Outline);
                    lack.rectTransform.Fill(0, 2, 6, 0);
                }
            }
            if (sp.Group.AllowSkip)
            {
                var skip = UIK.Button(_shopRow, "지나가기", Pal.Gray, Pal.GrayDark, 13, RC.SkipShop, 12f);
                skip.Rt.AtCenter(x0 + sp.Offers.Count * (w + gap), 0f, w, 58f);
            }
            UIK.Pop(_shopRow, 0.85f, 0.2f);
        }

        // ------------------------------------------------------------------ 프레임

        bool _holdHintPending;

        void OnChanged()
        {
            if (_holdHintPending && RC.CanNextDay && RC.Battle == null && RC.S.Board.Count > 0)
            {
                _holdHintPending = false;
                GameRoot.I.Toast("양을 길게 누르면 능력치를 볼 수 있어요");
                Outgame.P.HoldHintSeen = true;
                Outgame.Save();
            }
            if (_wasInBattle && RC.Battle == null) SetJournalOpen(true);
            _wasInBattle = RC.Battle != null;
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
            _savedSig = sig;
            RunSave.Write(RC);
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
            bool paused = _pause != null;
            if (!paused) RC.Tick(dt * Speed);
            if (RC.Result == null) Sound.Bgm(RC.Battle != null && RC.Battle.IsBossWave && !RC.Battle.Ended ? "Bgm_Boss" : "Bgm_Battle");
            View.Update(paused ? 0f : dt * (RC.Phase == RunPhase.Battle ? Speed : 1f));
            if (_logDirty) RebuildLog();
            if (RC.Phase == RunPhase.Battle || RC.Battle != null)
            {
                RefreshHud();
                RefreshStats();
            }
            UpdateFloats(dt);
            UpdateKillTrail(dt);
            if (_journalLift > 0f)
            {
                _journalLift = Mathf.MoveTowards(_journalLift, 0f, dt * 160f);
                _journal.BottomBand(BottomH - _journalLift, LogH);
            }
            UpdateStarBadges();
            UpdateMinionInfo();
            if (View.IsPressing && !BattleView.SimulatedHold && Pointer.current != null && !Pointer.current.press.isPressed) View.ForceRelease();
            if (RC.Result != null && !_resultShown) OnRunFinished();
            HandleBackKey();
        }

        /// <summary>ESC · 안드로이드 뒤로 가기 — 열린 정보 팝업 닫기, 없으면 일시 정지 열기/닫기 (선택이 필요한 팝업은 그대로).</summary>
        void HandleBackKey()
        {
            var kb = Keyboard.current;
            if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
            if (_detail != null) { Close(ref _detail); return; }
            if (_acquired != null) { Close(ref _acquired); return; }
            if (_pause != null) { Close(ref _pause); return; }
            if (RC.Result == null && !RC.HasPrompt && RC.Phase != RunPhase.Judging && !RC.AwaitingRevive) ShowPause();
        }

        void OnFlash(string kind)
        {
            switch (kind)
            {
                case "fail": UIK.Flash(_flash, new Color(1f, 0.1f, 0.1f, 0.45f), 0.5f); UIK.Shake(_battleArea, 8f, 0.35f); Haptics.Medium(); break;
                case "hurt": if (RC.S.HeroHp > RC.S.HeroMaxHp * 0.25f) break; UIK.Flash(_flash, new Color(1f, 0.1f, 0.1f, 0.35f), 0.5f); UIK.Shake(_battleArea, 6f, 0.3f); Sound.Play("Hurt"); Haptics.Heavy(); break;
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

        void SpawnNormalDamage(int id, Vector2 world, int damage)
        {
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

        void SpawnFloat(Vector2 world, string text, Color color, float size)
        {
            if (_floats.Count >= (size <= 10f ? 48 : 60)) return;
            var rt = UIK.Node("Float", _floatLayer);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(120f, 24f);
            // 숫자가 아닌 문구(누가 · 무엇을 했는지)는 어두운 받침을 깔고 조금 더 오래 — 작은 화면 · 밝은 풀밭 위에서도 읽히게
            bool label = size >= 11.5f && text.Any(ch => !char.IsDigit(ch) && ch != '+' && ch != '-' && ch != '!' && ch != ' ');
            if (label)
            {
                var back = UIK.Box(rt, new Color(0.12f, 0.1f, 0.16f, 0.62f), 8f, "Back");
                back.raycastTarget = false;
                rt.gameObject.AddComponent<CanvasGroup>();
            }
            var t = UIK.Label(rt, text, size, color, TextAnchor.MiddleCenter, true, Pal.Outline, label ? 1.8f : 1.4f);
            t.rectTransform.Fill();
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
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

        void UpdateFloats(float dt)
        {
            for (int i = _floats.Count - 1; i >= 0; i--)
            {
                var f = _floats[i];
                f.life += dt;
                if (f.rt == null || f.life >= f.dur)
                {
                    if (f.rt != null) Object.Destroy(f.rt.gameObject);
                    _floats.RemoveAt(i);
                    continue;
                }
                float k = f.life / f.dur;
                var p = WorldToLocal(f.world);
                f.rt.anchoredPosition = p + new Vector2(0f, f.lift + 18f * k + (k < 0.15f ? (0.15f - k) * -40f : 0f));
                float s = k < 0.12f ? 0.7f + k / 0.12f * 0.5f : k < 0.25f ? 1.2f - (k - 0.12f) / 0.13f * 0.2f : 1f;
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
            for (int k = 0; k < 7; k++)
            {
                var ic = UIK.Icon(Root, "Star", 15f);
                ic.raycastTarget = false;
                ic.color = new Color(1f, 0.88f, 0.4f);
                var rt = ic.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = from;
                // 퍼졌다가 모이는 곡선 (조각마다 조금씩 다른 조절점)
                var ctrl = from + new Vector2((k - 3) * 26f, 70f + (k % 3) * 18f);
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
            root.sizeDelta = new Vector2(35f, 11f);
            var rank = UIK.Label(root, "", 8, Pal.Cream);
            rank.rectTransform.At(1f, 0f, 13f, 11f);
            var track = UIK.Box(root, Pal.PanelDark2, 0f, "Track").rectTransform;
            track.At(15f, 3f, 18f, 5f);
            var fill = UIK.Box(track, Pal.Gold, 0f, "Progress").rectTransform;
            fill.Fill();
            root.gameObject.SetActive(false);
            return new MergeBadge { Root = root, Rank = rank, Track = track, Fill = fill };
        }

        void UpdateStarBadges()
        {
            var board = RC.S.Board;
            for (int i = 0; i < _starBadges.Length; i++)
            {
                var m = board.Slots[i];
                var badge = _starBadges[i];
                badge.Root.gameObject.SetActive(m != null);
                if (m == null) { badge.LastStar = -1; continue; }
                badge.Root.anchoredPosition = WorldToLocal(View.SlotWorld(i) + new Vector2(0f, -0.32f));
                // 합성 재료가 날아오는 동안은 예전 성급 (막대는 가득) — 도착 프레임에 새 성급으로 바뀌며 튄다
                int star = View.ShownStar(i);
                bool arriving = View.MergeArriving(i);
                int need = MinionBoard.MergeNeeded(star);
                if (badge.LastStar != star)
                {
                    bool up = badge.LastStar > 0 && star > badge.LastStar;
                    badge.LastStar = star;
                    badge.Rank.text = need == 0 ? "★5 MAX" : "★" + star;
                    badge.Rank.rectTransform.At(1f, 0f, need == 0 ? 33f : 13f, 11f);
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
        }

        // ------------------------------------------------------------------ 자동 진행(검증)용

        public void SetSpeed(float s) => Speed = s;
        public void DebugShowInfo(int slot) => ShowMinionInfo(slot);
        public void DebugHideInfo() => HideMinionInfo();

        public void AutoRevive()
        {
            Close(ref _result);
            _defeatShown = false;
            RC.Revive();
        }

        // ------------------------------------------------------------------ 런 종료

        void OnRunFinished()
        {
            _resultShown = true;
            RunSave.Delete();
            Settlement = Outgame.Settle(Stage, RC.Result);
            ShowResult();
        }
    }
}
