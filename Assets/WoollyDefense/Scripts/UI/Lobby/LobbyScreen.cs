using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>로비 탭 한 장. Build 는 Outgame.Changed 때마다 다시 불린다 (스크롤 위치는 유지).</summary>
    public abstract class LobbyPage
    {
        protected readonly LobbyScreen L;
        public ScrollRect Scroll;
        protected LobbyPage(LobbyScreen l) { L = l; }
        public abstract Color Bg { get; }
        public abstract void Build(RectTransform root);
        public virtual void OnShow() { }
        /// <summary>뒤로 가기 — 이 탭이 하던 일(편성 교체 등)을 취소했으면 true.</summary>
        public virtual bool Back() => false;
        public virtual void Tick(float dt) { }
    }

    /// <summary>
    /// 로비 (UI 기획서 p.25 · 아웃게임 기획서 p.06) — 상단 바 (영웅 · 칭호 · 전투력 / 스태미나 · 보석 · 골드),
    /// 하단 5탭 (상점 · 영웅 · 모험 · 미니언 · 특성), 가운데 모험 탭이 기본.
    /// </summary>
    public class LobbyScreen : ScreenBase
    {
        public enum Tab { Shop, Hero, Adventure, Minion, Talent }

        public const float TopH = 46f, TabH = 76f;
        static readonly string[] TabNames = { "상점", "영웅", "모험", "램", "특성" };

        public static LobbyScreen Current { get; private set; }

        readonly LobbyPage[] _pages;
        Tab _tab = Tab.Adventure;
        Tab? _poppedTab;
        readonly Image _bg;
        readonly RectTransform _content, _tabs;
        RectTransform _pageRoot, _avatarHolder;
        Text _stamina, _stTimer, _gem, _gold, _name, _title, _power;
        UICounter _gemCount, _goldCount, _powerCount;
        string _avatarKey;
        Text _cmdLv;
        float _acc;
        float _lastViewportHeight;
        /// <summary>일일 · 주간 초기화를 마지막으로 확인한 날 — 로비를 켜 둔 채 자정이 지나면 Tick 이 다시 확인한다.</summary>
        DateTime _day;

        public Tab CurrentTab => _tab;

        public LobbyScreen(RectTransform parent) : base(parent, "Lobby")
        {
            Current = this;
            LobbyPopup.CloseAll();
            _day = DateTime.Now.Date;
            Outgame.CheckDaily();
            Outgame.CheckWeekly();
            Outgame.TrackLogin();   // 일일 · 주간 미션 출석
            Outgame.UpdateStamina();

            _pages = new LobbyPage[]
            {
                new LobbyShopPage(this),
                new LobbyHeroPage(this),
                new LobbyAdventurePage(this),
                new LobbyMinionPage(this),
                new LobbyTalentPage(this),
            };

            _bg = UIK.Box(Root, Pal.Hex("94a5ae"), 0f, "Bg");
            _bg.rectTransform.Fill();
            _bg.raycastTarget = true;

            _content = UIK.Node("Content", Root);
            _content.Fill(0f, TopH, 0f, TabH);

            BuildTopBar();
            _tabs = UIK.Node("Tabs", Root);
            _tabs.BottomBand(0f, TabH);

            Outgame.Changed += OnChanged;
            ShowTab(Tab.Adventure);
        }

        // ------------------------------------------------------------------ 런 이어 하기

        LobbyPopup _resume;

        /// <summary>
        /// 앱이 꺼지기 전에 하던 런이 있으면 이어 할지 묻는다 (포기하면 다 버틴 날까지로 정산).
        /// 시작 버튼 (GameRoot.StartRun) 도 저장된 런이 남아 있으면 새 런으로 덮어쓰지 않고 이걸 다시 띄운다. 띄웠으면 (이미 떠 있어도) true.
        /// </summary>
        public bool OfferResume()
        {
            if (_resume != null && _resume.IsOpen) return true;
            var sv = RunSave.Load();
            if (sv == null) return false;
            if (sv.IsFinished && sv.Finished != null) return GameRoot.I.ResumeRun(sv);
            var stageName = DB.Text(sv.Stage.NameKey, sv.Stage.Key);
            // 다 버틴 날 (RunSave.ClearedDays) — 웨이브 직전 · 부활 대기 저장은 그날을 아직 못 버텼다
            int cleared = sv.ClearedDays;
            string hint = sv.SaveMode == RunSaveMode.BattleStart && sv.ReviveUsed && sv.WaveFrame > 0 ?
                $"\n({sv.Day}일차 이어하기 · 영웅 체력 회복 완료)"
                : sv.SaveMode == RunSaveMode.BattleStart ? $"\n({sv.Day}일차 전투 직전)"
                : sv.SaveMode == RunSaveMode.Revive ? $"\n({sv.Day}일차 부활 선택 중)"
                : sv.SaveMode == RunSaveMode.WaveReward ? $"\n({sv.Day}일차 보상 고르는 중)" : "";
            string msg = (cleared > 0 ? $"{stageName} {cleared}일차까지 버틴 모험이 있습니다." : $"{stageName} 진행 중인 모험이 있습니다.")
                + hint + "\n이어서 할까요?";
            string settle = cleared > 0 ? $"{cleared}일차까지의 기록으로 정산하고 끝냅니다." : "아직 버틴 날이 없어 0일 기록으로 끝냅니다.";
            var p = LobbyPopup.Show("진행 중인 모험", 292f, 214f, pp =>
            {
                void Enter(bool giveUp)
                {
                    pp.Close();
                    var game = GameRoot.I;
                    game.Travel(sv.Stage, false, () =>
                    {
                        if (game.ResumeRun(sv) && giveUp && game.Current is InGameScreen g) g.RC.GiveUp();
                    }, giveUp ? "모험 결과를 준비하는 중" : "저장한 모험으로 돌아가는 중");
                }
                var t = LK.Txt(pp.Body, msg, 12, LK.Brown);
                t.rectTransform.Fill(16f, 34f, 16f, 70f);
                var quit = UIK.Button(pp.Body, "포기하기", Pal.Gray, Pal.GrayDark, 16, () =>
                {
                    LK.Confirm("모험 포기", settle, "포기하기", Pal.Red, Pal.RedDark, () => Enter(true));
                });
                quit.Rt.name = "ResumeGiveUp";
                quit.Rt.AtBottom(-68f, 12f, 122f, 46f);
                var go = UIK.Button(pp.Body, "이어하기", Pal.Green, Pal.GreenDark, 16, () => Enter(false));
                go.Rt.name = "ResumeContinue";
                go.Rt.AtBottom(68f, 12f, 122f, 46f);
            }, dimClose: false);
            p.Live = false;
            // 뒤로 가기로 닫으면 다른 모험을 시작해 이 런이 정산 없이 덮어써지므로 꼭 고르게 한다
            p.OnBack = () => GameRoot.I.Toast("이어하기 또는 포기하기를 골라 주세요");
            _resume = p;
            return true;
        }

        // ------------------------------------------------------------------ 상단 바

        void BuildTopBar()
        {
            var top = UIK.Node("Top", Root);
            top.TopBand(0f, TopH);
            LK.Rail(top, true);

            var col = LK.Column(top);

            // 지휘관 초상은 편성 중인 영웅을 따라간다.
            _avatarHolder = UIK.Node("AvatarHolder", col);
            _avatarHolder.At(6f, 4f, 38f, 38f);
            // 프로필 = 지휘관 (v0.8) — 누르면 지휘관 정보 (레벨 · 경험치 · 레벨 효과)
            UIK.Hit(_avatarHolder, () => LobbyCommanderPopup.Show());
            var cmd = UIK.Box(col, Pal.Gold, 5f, "CmdLv");
            UIK.Paint(cmd, InterfaceArt.Board("Honey"), 14f);
            cmd.rectTransform.At(2f, 30f, 25f, 15f);
            cmd.raycastTarget = false;
            _cmdLv = LK.Txt(cmd.transform, "", 9f, LK.Brown);
            _cmdLv.rectTransform.Fill();

            _name = LK.Txt(col, "", 10, LK.Lavender, TextAnchor.MiddleLeft);
            _name.rectTransform.At(50f, 3f, 98f, 13f);
            _name.OneLine();
            _title = LK.Txt(col, "", 11, LK.GoldText, TextAnchor.MiddleLeft, true);
            _title.rectTransform.At(50f, 16f, 98f, 14f);
            _title.OneLine();
            var sw = UIK.Icon(col, "Sword", 13f);
            sw.rectTransform.At(49f, 29f, 13f, 13f);
            _power = LK.Txt(col, "", 10, Color.white, TextAnchor.MiddleLeft, true);
            _power.rectTransform.At(64f, 29f, 84f, 13f);
            _power.OneLine();

            // 재화 — 스태미나는 충전 팝업, 보석 · 골드는 상점
            _stamina = Pill(col, "Bolt", 150f, 62f, () => LobbyShopPage.ShowStaminaPopup());
            _stTimer = LK.Txt(col, "", 8, LK.SkyText, TextAnchor.MiddleRight);
            _stTimer.rectTransform.At(150f, 32f, 57f, 11f);
            _gem = Pill(col, "Gem", 216f, 62f, () => ShowTab(Tab.Shop));
            _gold = Pill(col, "Coin", 282f, 72f, () => ShowTab(Tab.Shop));
            _gemCount = new UICounter(_gem, LK.Short);
            _goldCount = new UICounter(_gold, LK.Short);
            _powerCount = new UICounter(_power, LK.Num);
        }

        static Text Pill(RectTransform parent, string icon, float x, float w, Action onClick)
        {
            var p = UIK.Box(parent, LK.PillColor, 10f, "Pill");
            UIK.Paint(p, InterfaceArt.Board("Counter"), 8.5f);
            p.rectTransform.AtAnchor(0f, 1f, x + w * 0.5f, -20f, w, 25f);
            var ic = UIK.Icon(p.transform, icon, 22f);
            ic.rectTransform.AtAnchor(0f, 0.5f, 8f, 0f, 22f, 22f);
            var label = LK.Txt(p.transform, "", 11, Color.white, TextAnchor.MiddleRight, true);
            label.rectTransform.Fill(18f, 1f, 5f, 1f);
            label.OneLine().resizeTextMinSize = 7;
            var hit = UIK.Node("CurrencyHit", parent);
            hit.At(x, 1f, w, 44f);
            UIK.Hit(hit, onClick, visual: p.rectTransform);
            return label;
        }

        long _shownGem = -1, _shownGold = -1;

        /// <summary>보석 · 골드가 늘면 방금 누른 자리(없으면 화면 가운데)에서 아이콘이 위쪽 재화 칸으로 날아가 꽂힌다.</summary>
        static void FlyGain(Text label, UICounter counter, ref long shown, long now, string icon)
        {
            long gain = shown < 0 ? 0 : now - shown;
            shown = now;
            if (gain <= 0 || label == null || GameRoot.I == null) return;
            if (!ForgeUi.Enabled) { Sound.Play("Coin"); return; }
            var pill = label.transform.parent as RectTransform;
            var pointer = UnityEngine.InputSystem.Pointer.current;
            Vector2 sp = pointer != null ? pointer.position.ReadValue() : Vector2.zero;
            if (sp.sqrMagnitude < 1f || sp.x > Screen.width || sp.y > Screen.height) sp = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            int count = Mathf.Clamp(Mathf.RoundToInt(2f + Mathf.Log10(gain) * 1.6f), 3, 8);
            UIK.FlyIcons(GameRoot.I.ToastLayer, icon, sp, pill, count, 22f, counter.OnArrival(now, () =>
            {
                Sound.Play("Coin", .82f, .12f);
                if (pill) ForgeUi.Play(pill, UiCue.Arrival, 70f, 43f, behind: true,
                    color: icon == "Gem" ? Pal.Hex("82f5ff") : Pal.Hex("ffe569"));
            }));
        }

        void RefreshTop(bool full)
        {
            var p = Outgame.P;
            _stamina.text = p.Stamina + "/" + Outgame.StaminaNaturalMax;
            int sec = Outgame.StaminaNextSeconds();
            _stTimer.text = sec > 0 ? $"+1  {sec / 60:00}:{sec % 60:00}" : "";
            FlyGain(_gem, _gemCount, ref _shownGem, p.Gem, "Gem");
            FlyGain(_gold, _goldCount, ref _shownGold, p.Gold, "Coin");
            _gemCount.Set(p.Gem);
            _goldCount.Set(p.Gold);
            if (_cmdLv != null) _cmdLv.text = p.AccountLevel.ToString();
            if (!full) return;

            var h = Outgame.CurrentHero;
            if (h == null) return;
            _name.text = DB.UnitName(h.Key) + "  Lv." + h.Level;
            _title.text = Outgame.HeroTitle(h);
            _powerCount.Set(Outgame.Power());
            if (_avatarKey != h.Key)
            {
                _avatarKey = h.Key;
                LK.ClearChildren(_avatarHolder);
                var av = LK.Avatar(_avatarHolder, h.Key, 38f, Pal.Hex("ffe9bb"), Pal.Gold, out var portrait);
                av.Fill();
                portrait.rectTransform.AtCenter(-4f, -4f, 71f, 71f);
            }
        }

        // ------------------------------------------------------------------ 하단 탭

        bool TabDot(Tab t)
        {
            switch (t)
            {
                case Tab.Shop: return Outgame.LobbyShopDot;
                case Tab.Hero:
                    // 새 영웅 해금은 받을 보상처럼 늘 알린다
                    if (DB.Heroes.Any(x => Outgame.CanUnlockHero(x.Key, out _))) return true;
                    return Outgame.LobbyHeroDot && HasUnseen(t);
                case Tab.Adventure: return Outgame.LobbyAdventureDot;
                case Tab.Minion: return Outgame.LobbyMinionDot && HasUnseen(t);
                default: return Outgame.LobbyTalentOpen && Outgame.LobbyTalentDot && HasUnseen(t);
            }
        }

        // 성장 탭(영웅 · 램 · 특성) 빨간 점은 '지금 올릴 수 있는 것' 이 거의 늘 있어 꺼질 일이 없었다 (2026-12-10).
        // 탭을 열면 그때 올릴 수 있던 것들을 본 것으로 적어 두고, 그 뒤 새로 올릴 수 있게 된 것이 있을 때만 다시 켠다.
        // 받을 보상 (상점 무료 · 미션 · 생존 상자 · 영웅 해금) 은 지금처럼 늘 켠다. PlayerPrefs 라 저장 형식은 그대로.

        static string SeenPref(Tab t) => "wd.dotSeen." + t;

        static System.Collections.Generic.List<string> GrowthKeys(Tab t)
        {
            var keys = new System.Collections.Generic.List<string>();
            switch (t)
            {
                case Tab.Hero:
                    foreach (var h in Outgame.P.Heroes)
                    {
                        if (!h.Unlocked) continue;
                        if (Outgame.CanLevelUpHero(h)) keys.Add("lv:" + h.Key);
                        if (Outgame.CanAwaken(h)) keys.Add("aw:" + h.Key);
                    }
                    foreach (var k in Outgame.LobbyMergeableKeys()) keys.Add("merge:" + k);
                    foreach (var slot in Outgame.SlotOrder) if (Outgame.LobbySlotFillable(slot)) keys.Add("slot:" + slot);
                    break;
                case Tab.Minion:
                    foreach (var m in DB.MinionTypes) if (Outgame.CanLevelUpMinion(m.MinionKey)) keys.Add(m.MinionKey);
                    break;
                case Tab.Talent:
                    foreach (var tal in DB.Talents) if (Outgame.CanTalent(tal)) keys.Add(tal.Key);
                    break;
            }
            return keys;
        }

        static bool HasUnseen(Tab t)
        {
            var seen = new System.Collections.Generic.HashSet<string>(PlayerPrefs.GetString(SeenPref(t), "").Split('|'));
            return GrowthKeys(t).Any(k => !seen.Contains(k));
        }

        static void MarkSeen(Tab t)
        {
            if (t != Tab.Hero && t != Tab.Minion && t != Tab.Talent) return;
            string now = string.Join("|", GrowthKeys(t));
            if (PlayerPrefs.GetString(SeenPref(t), null) == now) return;
            PlayerPrefs.SetString(SeenPref(t), now);
            PlayerPrefs.Save();
        }

        void BuildTabs()
        {
            LK.ClearChildren(_tabs);
            LK.Rail(_tabs, false);

            MarkSeen(_tab);   // 지금 열린 탭은 본 것으로
            var col = LK.Column(_tabs);
            const float tabWidth = 64f, gap = 8f;
            float x = 4f;
            for (int i = 0; i < 5; i++)
            {
                var tab = (Tab)i;
                bool sel = tab == _tab;
                float h = sel ? 70f : 58f;
                var rt = UIK.Node("Tab" + i, col);
                var fill = UIK.Pic(rt, InterfaceArt.Board(sel ? "Mint" : "Cream"), "Fill");
                fill.preserveAspect = false;
                if (sel) fill.color = Pal.Hex("dfffde");
                fill.rectTransform.Fill();
                rt.anchorMin = rt.anchorMax = Vector2.zero;
                rt.pivot = Vector2.zero;
                rt.anchoredPosition = new Vector2(x, sel ? 8f : 7f);
                rt.sizeDelta = new Vector2(tabWidth, h);
                TabIcon(fill.transform, tab, sel ? 3f : 2f);
                var lbl = LK.Txt(fill.transform, TabNames[i], sel ? 13 : 12, sel ? Pal.GreenDark : Pal.Ink);
                lbl.rectTransform.BottomBand(sel ? 8f : 7f, 16f, 3f, 3f);
                lbl.OneLine();

                if (TabDot(tab)) LK.Dot(rt, -4f, -4f);
                UIK.Hit(rt, () => OnTab(tab), visual: fill.rectTransform);
                x += tabWidth + gap;
            }
        }

        void TabIcon(Transform parent, Tab t, float y)
        {
            float size = _tab == t ? 43f : 35f;
            // 메에램의 축하 포즈는 양옆으로 벌린 두 손까지 담는다.
            float width = t == Tab.Minion ? size + 7f : size;
            var symbol = UIK.Icon(parent, "Tab" + t, size);
            symbol.rectTransform.AtTop(0f, y, width, size);
            symbol.rectTransform.pivot = Vector2.one * 0.5f;
            symbol.rectTransform.anchoredPosition = Vector2.down * (y + size * 0.5f);
            // 새로 고른 탭 아이콘이 톡 튀어 오른다 (같은 탭을 다시 그릴 때는 가만히)
            if (_tab == t && _poppedTab != t)
            {
                // 연출 제안값. 처음 열 때는 기존 팝만, 다른 탭으로 옮길 때는 금빛과 작은 별을 더한다.
                if (_poppedTab.HasValue)
                {
                    UIFx.Burst(parent, new Color(1f, 0.78f, 0.24f, 0.82f), 58f, 0.32f, y: 7f);
                    UIFx.Sparkle(symbol.transform, 4, 21f, 0.08f, size: 7f);
                }
                _poppedTab = t;
                UIK.Pop(symbol.rectTransform, 0.62f, 0.3f);
            }
            if (t == Tab.Talent && !Outgame.LobbyTalentOpen)
            {
                symbol.color = new Color(0.8f, 0.77f, 0.78f, 0.72f);
                UIK.Icon(parent, "Lock", 16f).rectTransform.AtTop(13f, y + 19f, 16f, 16f);
            }
        }

        void OnTab(Tab t)
        {
            if (t == Tab.Talent && !Outgame.LobbyTalentOpen)
            {
                GameRoot.I.Toast($"특성은 계정 Lv.{Outgame.LobbyTalentFirstLevel}에 열립니다");
                return;
            }
            if (t == _tab)
            {
                var page = _pages[(int)_tab];
                if (page.Scroll != null) page.Scroll.verticalNormalizedPosition = 1f;
                return;
            }
            ShowTab(t);
        }

        internal void ChooseMinionSlot(string key)
        {
            ShowTab(Tab.Minion);
            ((LobbyMinionPage)_pages[(int)Tab.Minion]).BeginSwap(key);
        }

        public void ShowRecruitment()
        {
            ShowTab(Tab.Shop);
            var scroll = _pages[(int)Tab.Shop].Scroll;
            if (scroll == null) return;
            Canvas.ForceUpdateCanvases();
            var box = scroll.content.Find("Box_" + Outgame.RecruitGroup) as RectTransform;
            if (box == null) return;
            scroll.StopMovement();
            float max = Mathf.Max(0f, scroll.content.rect.height - ((RectTransform)scroll.transform).rect.height);
            scroll.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(-box.anchoredPosition.y - box.rect.yMax - 38f, 0f, max));
        }

        public void ShowTab(Tab t)
        {
            if (t == Tab.Talent && !Outgame.LobbyTalentOpen) t = Tab.Adventure;
            var direction = (int)t - (int)_tab;
            _tab = t;
            var page = _pages[(int)t];
            page.Scroll = null;
            page.OnShow();
            _bg.color = page.Bg;
            RefreshTop(true);
            BuildTabs();
            RebuildPage(false);
            if (direction != 0)
                UIK.SlideIn(_pageRoot, Vector2.right * (Mathf.Sign(direction) * 20f), 0.19f);
        }

        // ------------------------------------------------------------------ 갱신

        /// <summary>현재 탭을 다시 만든다 (스크롤 위치 유지).</summary>
        public void RebuildPage(bool keepScroll = true)
        {
            var page = _pages[(int)_tab];
            float y = 0f;
            bool had = false;
            if (keepScroll && page.Scroll != null && page.Scroll.content != null)
            {
                y = page.Scroll.content.anchoredPosition.y;
                had = true;
            }
            if (page is LobbyHeroPage heroes) heroes.KeepLevelEffect(_content);
            if (_pageRoot != null) LK.Kill(_pageRoot);
            page.Scroll = null;
            _pageRoot = UIK.Node("Page_" + _tab, _content);
            _pageRoot.Fill();
            page.Build(_pageRoot);
            _bg.color = page.Bg;

            if (had && page.Scroll != null)
            {
                var c = page.Scroll.content;
                LayoutRebuilder.ForceRebuildLayoutImmediate(c);
                var vp = page.Scroll.viewport != null ? page.Scroll.viewport : (RectTransform)page.Scroll.transform;
                float max = Mathf.Max(0f, c.rect.height - vp.rect.height);
                c.anchoredPosition = new Vector2(c.anchoredPosition.x, Mathf.Clamp(y, 0f, max));
            }
        }

        void OfferUnlock()
        {
            var profile = Outgame.P;
            var keys = new System.Collections.Generic.List<string>();
            var details = new System.Collections.Generic.List<string>();
            Action visit = null;
            void Add(string key, int level, string detail, Action open = null)
            {
                if (level <= profile.GuideBaselineLevel || level > profile.AccountLevel || PlayerProfile.Get(profile.Counters, key) != 0) return;
                keys.Add(key);
                details.Add(detail);
                if (visit == null) visit = open;
            }
            if (Outgame.LobbyTalentOpen) Add("Guide:Talent", Outgame.LobbyTalentFirstLevel, "특성 · 골드로 영구 능력치 강화", () => ShowTab(Tab.Talent));
            foreach (var slot in Outgame.SlotOrder)
                Add("Guide:Slot:" + slot, Outgame.SlotUnlockLevel(slot), LK.SlotKo(slot) + " · 장비 장착 가능", () =>
                {
                    ((LobbyHeroPage)_pages[(int)Tab.Hero]).SelectEquipment(slot);
                    ShowTab(Tab.Hero);
                });
            Add("Guide:Speed", DB.RuleInt("SpeedUnlockAccountLevel", 3), "전투 배속 · 전투 화면에서 ×2 전환");
            int from = profile.CommanderLevelShownFrom;
            if (keys.Count == 0)
            {
                if (from <= 0) return;
                profile.CommanderLevelShownFrom = 0;
                Outgame.Save();
                if (from < profile.AccountLevel) LobbyCommanderPopup.ShowLevelUp(from, profile.AccountLevel);
                return;
            }
            if (from > 0)
            {
                var rewards = DB.AccountLevels.Values.Where(row => row.Level > from && row.Level <= profile.AccountLevel && !string.IsNullOrEmpty(row.RewardStat))
                    .GroupBy(row => (row.RewardStat, row.RewardApply));
                foreach (var group in rewards)
                    details.Add(Outgame.AccountRewardText(new AccountLevelExpRow { RewardStat = group.Key.RewardStat,
                        RewardApply = group.Key.RewardApply, RewardValue = group.Sum(row => row.RewardValue) }));
            }
            float height = 185f + 27f * details.Count;
            var popup = LobbyPopup.Show("새 콘텐츠 해금", 306f, height, p =>
            {
                var heading = from > 0 ? $"지휘관 Lv.{from} → Lv.{profile.AccountLevel}" : $"지휘관 Lv.{profile.AccountLevel}";
                LK.Txt(p.Body, heading, 18, LK.Brown).rectTransform.AtTop(0f, 35f, 276f, 30f);
                var list = UIK.VScroll(p.Body, out var scroll, 2f, new RectOffset(8, 8, 0, 0));
                scroll.GetComponent<RectTransform>().Fill(18f, 72f, 18f, 68f);
                foreach (string detail in details) UIK.Layout(LK.Txt(list, detail, 13, LK.Brown, TextAnchor.MiddleLeft), 24f);
                void Dismiss()
                {
                    foreach (var key in keys) PlayerProfile.Set(profile.Counters, key, 1);
                    profile.CommanderLevelShownFrom = 0;
                    Outgame.Save();
                    p.Close();
                }
                p.OnBack = Dismiss;
                UIK.Button(p.Body, "확인", Pal.Green, Pal.GreenDark, 15, Dismiss).Rt.AtBottom(visit == null ? 0f : -66f, 12f, 116f, 44f);
                if (visit != null) UIK.Button(p.Body, "바로가기", Pal.Blue, Pal.BlueDark, 15, () => { Dismiss(); visit(); }).Rt.AtBottom(66f, 12f, 116f, 44f);
            }, dimClose: false);
            popup.Live = false;
        }

        void OnChanged()
        {
            if (Root == null) return;
            RefreshTop(true);
            BuildTabs();
            RebuildPage(true);
            LobbyPopup.RefreshAll();
        }

        public override void Tick(float dt)
        {
            float height = GameRoot.I.CanvasHeight;
            if (Mathf.Abs(height - _lastViewportHeight) > 0.1f)
            {
                _lastViewportHeight = height;
                foreach (var popup in LobbyPopup.Opened)
                    if (popup.IsOpen) popup.FitHeight(height);
            }
            Offerwall.Tick();
            _gemCount.Tick(dt);
            _goldCount.Tick(dt);
            _powerCount.Tick(dt);
            _acc += dt;
            if (_acc >= 1f)
            {
                _acc = 0f;
                int stamina = Outgame.P.Stamina;
                Outgame.UpdateStamina();
                // 자정이 지났으면 일일 · 주간 초기화 + 출석 (그 안에서 Commit), 아니면 자연 회복으로 스태미나가 바뀌었을 때
                // Commit — 시작 버튼의 스태미나 색 · 상점 · 열린 팝업이 다시 그려진다
                if (!CheckNewDay() && Outgame.P.Stamina != stamina) Outgame.Commit();
                RefreshTop(false);
                LobbyPopup.TickAll();
                if (_tab == Tab.Adventure && LobbyPopup.Opened.Count == 0)
                {
                    OfferUnlock();
                }
            }
            _pages[(int)_tab].Tick(dt);
        }

        /// <summary>
        /// 로비를 켜 둔 채 (또는 백그라운드에 둔 채) 자정이 지났으면 일일 · 주간 초기화와 출석을 다시 하고 Commit 으로 화면을 새로 그린다
        /// (출석 미션 · 일일 횟수 · 상점 품절 · 빨간 점). 바뀌었으면 true.
        /// </summary>
        bool CheckNewDay()
        {
            var today = DateTime.Now.Date;
            if (today == _day) return false;
            _day = today;
            Outgame.CheckDaily();
            Outgame.CheckWeekly();
            Outgame.TrackLogin();
            Outgame.Commit();
            return true;
        }

        /// <summary>앱이 백그라운드에서 돌아왔을 때 (GameRoot.OnApplicationPause) — 다음 Tick 에서 바로 날짜 · 스태미나 · 남은 시간을 확인.</summary>
        public void OnResume() { _acc = 1f; Offerwall.Resume(); }

        // ------------------------------------------------------------------ 뒤로 가기

        /// <summary>
        /// Android 뒤로 가기 · ESC (GameRoot.Update) — 맨 위 하나만: 뽑기 결과 (뒤집는 중이면 한 번에 열기, 다 열렸으면 닫기)
        /// 또는 맨 위 팝업 (LobbyPopup.Back — 꼭 골라야 하는 팝업은 무시하거나 정해 둔 동작). 아무것도 없으면 종료 확인.
        /// </summary>
        public void HandleBack()
        {
            if (Ads.Busy) return;   // 광고 · '불러오는 중' 화면이 맨 위
            var top = LobbyPopup.Top;
            if (LobbyGachaResult.Back(top != null && top.Root != null ? top.Root.GetSiblingIndex() : -1)) return;
            if (top != null)
            {
                top.Back();
                return;
            }
            if (_pages[(int)_tab] is LobbyPage page && page.Back()) return;
            LK.Confirm("게임 종료", "게임을 종료할까요?", "종료", Pal.Red, Pal.RedDark, () =>
            {
                Outgame.Save();
#if UNITY_EDITOR
                GameRoot.I.Toast("에디터에서는 종료하지 않습니다");
#else
                Application.Quit();
#endif
            });
        }

        public override void Dispose()
        {
            Outgame.Changed -= OnChanged;
            LobbyPopup.CloseAll();
            if (Current == this) Current = null;
            base.Dispose();
        }

        // ------------------------------------------------------------------ 메뉴 (햄버거)

        public void OpenMenu()
        {
            LobbyPopup.Show("메뉴", 300f, Outgame.LobbyDevCheats ? 574f : 312f, p =>
            {
                // 설정 — 배경음 · 효과음 · 진동
                SettingsRows.Build(p.Body, 30f, 240f, LK.Brown);
                LobbyAdTestDevice.AddVersion(p.Body);
                if (Ads.Provider is IAdPrivacy privacy && privacy.PrivacyOptionsRequired)
                {
                    // 광고 동의를 다시 고를 수 있는 입구 (UMP — 유럽 등 규정상 필요한 지역에서만 보임)
                    var pb = UIK.Button(p.Body, "광고 · 개인정보 설정", Pal.Blue, Pal.BlueDark, 11, () => privacy.ShowPrivacyOptions(null), 8f);
                    pb.Rt.AtTop(0f, 162f, 190f, 24f);
                }
#if !WOOLLY_STORE
                else if (!LobbyAdTestDevice.Build(p.Body, 160f))   // 광고 테스트 기기 ID (테스트 광고 빌드 · 등록된 기기에서만)
                {
                    // 개발 빌드 메모 — 스토어용 빌드(WOOLLY_STORE)에서는 보이지 않는다
                    var cap = LK.Txt(p.Body, "우편함과 미션은 모험 탭 왼쪽 위에 있습니다", 10, LK.BrownSoft);
                    cap.rectTransform.TopBand(168f, 14f, 12f, 12f);
                    cap.OneLine();
                }
#else
                else LobbyAdTestDevice.Build(p.Body, 160f);   // 광고 테스트 기기 ID (테스트 광고 빌드 · 등록된 기기에서만)
#endif

                var reset = UIK.Button(p.Body, "데이터 초기화", Pal.Red, Pal.RedDark, 15, () =>
                    LK.Confirm("데이터 초기화", "모든 진행 상황이 사라집니다.\n정말 초기화할까요?", "초기화", Pal.Red, Pal.RedDark, () =>
                    {
                        LobbyPopup.CloseAll();
                        Outgame.ResetProfile();
                        Sound.ApplySettings();   // 배경음을 꺼 둔 채 초기화하면 설정은 '켜짐'으로 돌아가므로 다시 튼다
                        GameRoot.I.Toast("데이터를 초기화했습니다");
                    }));
                reset.Rt.AtTop(0f, 188f, 200f, 44f);

                // 개발용 치트 — 눈에 띄게 따로 묶는다 (스토어용 빌드에서는 숨김)
                if (Outgame.LobbyDevCheats)
                {
                    var dev = UIK.Panel(p.Body, Pal.Hex("ffe2c2"), Pal.OrangeDark, 10f, 2f, "Dev");
                    LK.Outer(dev).TopBand(244f, 250f, 12f, 12f);
                    var dt = LK.Txt(dev.transform, "개발용 치트 (테스트 전용)", 12, Pal.OrangeDark);
                    dt.rectTransform.TopBand(6f, 18f, 6f, 6f);

                    void Cheat(string label, int i, Action a)
                    {
                        var b = UIK.Button(dev.transform, label, Pal.Orange, Pal.OrangeDark, 12, () =>
                        {
                            a();
                            GameRoot.I.Toast("[개발용] " + label);
                        }, 9f);
                        float bx = i % 2 == 0 ? -64f : 64f;
                        b.Rt.AtTop(bx, 30f + (i / 2) * 42f, 120f, 36f);
                    }

                    Cheat("골드 +10,000", 0, () => Outgame.LobbyCheatGrant("Gold", 10000));
                    Cheat("보석 +1,000", 1, () => Outgame.LobbyCheatGrant("Gem", 1000));
                    Cheat("스태미나 +30", 2, () => Outgame.LobbyCheatGrant("Stamina", 30));
                    Cheat("각종 재료 지급", 3, Outgame.LobbyCheatMaterials);
                    Cheat("장비 지급", 4, Outgame.LobbyCheatEquips);
                    Cheat("계정 경험치 +100", 5, () => Outgame.LobbyCheatAccountExp(100));
                    Cheat("스테이지 전부 클리어", 6, Outgame.LobbyCheatClearStages);
                }

                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 16, p.Close);
                close.Rt.AtBottom(0f, 10f, 140f, 44f);
            }).Live = false;
        }
    }
}
