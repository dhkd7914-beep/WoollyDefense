using System;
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
        static readonly string[] TabNames = { "상점", "영웅", "모험", "미니언", "특성" };

        public static LobbyScreen Current { get; private set; }

        readonly LobbyPage[] _pages;
        Tab _tab = Tab.Adventure;
        readonly Image _bg;
        readonly RectTransform _content, _tabs;
        RectTransform _pageRoot, _avatarHolder;
        Text _stamina, _stTimer, _gem, _gold, _name, _title, _power;
        string _avatarKey;
        float _acc;

        public Tab CurrentTab => _tab;

        public LobbyScreen(RectTransform parent) : base(parent, "Lobby")
        {
            Current = this;
            LobbyPopup.CloseAll();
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

        /// <summary>앱이 꺼지기 전에 하던 런이 있으면 이어 할지 묻는다 (포기하면 그 일차로 정산).</summary>
        public void OfferResume()
        {
            var sv = RunSave.Load();
            if (sv == null) return;
            var stageName = DB.Text(sv.Stage.NameKey, sv.Stage.Key);
            var p = LobbyPopup.Show("진행 중인 모험", 292f, 214f, pp =>
            {
                var t = LK.Txt(pp.Body, $"{stageName} {sv.Day}일차까지 버틴 모험이 있습니다.\n이어서 할까요?", 12, LK.Brown);
                t.rectTransform.Fill(16f, 34f, 16f, 70f);
                var quit = UIK.Button(pp.Body, "포기하기", Pal.Gray, Pal.GrayDark, 16, () =>
                {
                    LK.Confirm("모험 포기", $"{sv.Day}일차까지의 기록으로 정산하고 끝냅니다.", "포기하기", Pal.Red, Pal.RedDark, () =>
                    {
                        pp.Close();
                        if (GameRoot.I.ResumeRun(sv) && GameRoot.I.Current is InGameScreen g) g.RC.GiveUp();
                    });
                });
                quit.Rt.name = "ResumeGiveUp";
                quit.Rt.AtBottom(-68f, 12f, 122f, 46f);
                var go = UIK.Button(pp.Body, "이어하기", Pal.Green, Pal.GreenDark, 16, () =>
                {
                    pp.Close();
                    GameRoot.I.ResumeRun(sv);
                });
                go.Rt.name = "ResumeContinue";
                go.Rt.AtBottom(68f, 12f, 122f, 46f);
            }, dimClose: false);
            p.Live = false;
        }

        // ------------------------------------------------------------------ 상단 바

        void BuildTopBar()
        {
            var top = UIK.Node("Top", Root);
            top.TopBand(0f, TopH);
            var bg = UIK.Box(top, LK.TopBarColor, 0f, "Bg");
            bg.rectTransform.Fill();
            bg.raycastTarget = true;
            var line = UIK.Box(top, new Color(0f, 0f, 0f, 0.35f), 0f, "Line");
            line.rectTransform.BottomBand(0f, 2f);

            var col = LK.Column(top);

            // 프로필 — 누르면 영웅 탭
            _avatarHolder = UIK.Node("AvatarHolder", col);
            _avatarHolder.At(6f, 4f, 38f, 38f);
            UIK.Hit(_avatarHolder, () => ShowTab(Tab.Hero));

            _name = LK.Txt(col, "", 9, LK.Lavender, TextAnchor.MiddleLeft);
            _name.rectTransform.At(50f, 3f, 98f, 13f);
            _name.OneLine();
            _title = LK.Txt(col, "", 11, LK.GoldText, TextAnchor.MiddleLeft, true);
            _title.rectTransform.At(50f, 16f, 98f, 14f);
            _title.OneLine();
            var sw = UIK.Icon(col, "Sword", 11f);
            sw.rectTransform.At(50f, 31f, 11f, 11f);
            _power = LK.Txt(col, "", 10, Color.white, TextAnchor.MiddleLeft, true);
            _power.rectTransform.At(64f, 30f, 84f, 13f);
            _power.OneLine();

            // 재화 — 스태미나는 충전 팝업, 보석 · 골드는 상점
            _stamina = Pill(col, "Bolt", 150f, 62f, () => LobbyShopPage.ShowStaminaPopup());
            _stTimer = LK.Txt(col, "", 8, LK.SkyText, TextAnchor.MiddleCenter);
            _stTimer.rectTransform.At(150f, 32f, 62f, 11f);
            _gem = Pill(col, "Gem", 216f, 62f, () => ShowTab(Tab.Shop));
            _gold = Pill(col, "Coin", 282f, 72f, () => ShowTab(Tab.Shop));
        }

        static Text Pill(RectTransform parent, string icon, float x, float w, Action onClick)
        {
            var p = UIK.Box(parent, LK.PillColor, 10f, "Pill");
            p.rectTransform.At(x, 9f, w, 22f);
            var ic = UIK.Icon(p.transform, icon, 18f);
            ic.rectTransform.AtAnchor(0f, 0.5f, 11f, 0f, 19f, 19f);
            var label = LK.Txt(p.transform, "", 11, Color.white, TextAnchor.MiddleCenter, true);
            label.rectTransform.Fill(20f, 0f, 4f, 0f);
            label.OneLine();
            UIK.Hit(p.rectTransform, onClick);
            return label;
        }

        void RefreshTop(bool full)
        {
            var p = Outgame.P;
            _stamina.text = p.Stamina + "/" + Outgame.StaminaNaturalMax;
            int sec = Outgame.StaminaNextSeconds();
            _stTimer.text = sec > 0 ? $"+1  {sec / 60:00}:{sec % 60:00}" : "";
            _gem.text = LK.Short(p.Gem);
            _gold.text = LK.Short(p.Gold);
            if (!full) return;

            var h = Outgame.CurrentHero;
            if (h == null) return;
            _name.text = DB.UnitName(h.Key) + "  Lv." + h.Level;
            _title.text = Outgame.HeroTitle(h);
            _power.text = LK.Num(Outgame.Power());
            if (_avatarKey != h.Key)
            {
                _avatarKey = h.Key;
                LK.ClearChildren(_avatarHolder);
                var av = LK.Avatar(_avatarHolder, h.Key, 38f, Pal.Hex("3a3346"), Color.white);
                av.Fill();
            }
        }

        // ------------------------------------------------------------------ 하단 탭

        bool TabDot(Tab t)
        {
            switch (t)
            {
                case Tab.Shop: return Outgame.LobbyShopDot;
                case Tab.Hero: return Outgame.LobbyHeroDot;
                case Tab.Adventure: return Outgame.LobbyAdventureDot;
                case Tab.Minion: return Outgame.LobbyMinionDot;
                default: return Outgame.LobbyTalentOpen && Outgame.LobbyTalentDot;
            }
        }

        void BuildTabs()
        {
            LK.ClearChildren(_tabs);
            var bg = UIK.Box(_tabs, LK.TabBarColor, 0f, "Bg");
            bg.rectTransform.Fill();
            bg.raycastTarget = true;
            var line = UIK.Box(_tabs, Pal.Hex("4a3a30"), 0f, "Line");
            line.rectTransform.TopBand(0f, 2f);

            var col = LK.Column(_tabs);
            float x = 4f;
            for (int i = 0; i < 5; i++)
            {
                var tab = (Tab)i;
                bool sel = tab == _tab;
                float w = sel ? 72f : 61f, h = sel ? 74f : 61f;
                var fill = UIK.Panel(col, sel ? Pal.Gold : LK.TabFace, sel ? Pal.Hex("7a4f10") : LK.TabLine, 12f, 2.5f, "Tab" + i);
                var rt = LK.Outer(fill);
                rt.anchorMin = rt.anchorMax = Vector2.zero;
                rt.pivot = Vector2.zero;
                rt.anchoredPosition = new Vector2(x, sel ? 8f : 7f);
                rt.sizeDelta = new Vector2(w, h);
                TabIcon(fill.transform, tab, sel ? 14f : 6f);
                var lbl = LK.Txt(fill.transform, TabNames[i], 11, Color.white, TextAnchor.MiddleCenter, true);
                lbl.rectTransform.BottomBand(4f, 16f, 2f, 2f);
                lbl.OneLine();

                if (TabDot(tab)) LK.Dot(rt, -4f, -4f);
                UIK.Hit(rt, () => OnTab(tab));
                rt.gameObject.AddComponent<PressScale>();
                x += w + 9f;
            }
        }

        void TabIcon(Transform parent, Tab t, float y)
        {
            var symbol = UIK.Icon(parent, "Tab" + t, 32f);
            symbol.rectTransform.AtTop(0f, y, 32f, 32f);
            if (t == Tab.Talent && !Outgame.LobbyTalentOpen)
            {
                symbol.color = new Color(1f, 1f, 1f, 0.55f);
                UIK.Icon(parent, "Lock", 13f).rectTransform.AtTop(12f, y + 18f, 13f, 13f);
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

        public void ShowTab(Tab t)
        {
            if (t == Tab.Talent && !Outgame.LobbyTalentOpen) t = Tab.Adventure;
            _tab = t;
            var page = _pages[(int)t];
            page.Scroll = null;
            page.OnShow();
            _bg.color = page.Bg;
            RefreshTop(true);
            BuildTabs();
            RebuildPage(false);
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
            _acc += dt;
            if (_acc >= 1f)
            {
                _acc = 0f;
                Outgame.UpdateStamina();
                RefreshTop(false);
            }
            _pages[(int)_tab].Tick(dt);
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
            LobbyPopup.Show("메뉴", 300f, 540f, p =>
            {
                // 설정 — 배경음 · 효과음 · 진동
                SettingsRows.Build(p.Body, 30f, 240f, LK.Brown);
                if (Ads.Provider is IAdPrivacy privacy && privacy.PrivacyOptionsRequired)
                {
                    // 광고 동의를 다시 고를 수 있는 입구 (UMP — 유럽 등 규정상 필요한 지역에서만 보임)
                    var pb = UIK.Button(p.Body, "광고 · 개인정보 설정", Pal.Blue, Pal.BlueDark, 11, () => privacy.ShowPrivacyOptions(null), 8f);
                    pb.Rt.AtTop(0f, 128f, 190f, 24f);
                }
                else
                {
                    var cap = LK.Txt(p.Body, "우편은 준비 중입니다 (서버 필요) · 미션은 모험 탭 왼쪽 위", 10, LK.BrownSoft);
                    cap.rectTransform.TopBand(134f, 14f, 12f, 12f);
                }

                var reset = UIK.Button(p.Body, "데이터 초기화", Pal.Red, Pal.RedDark, 15, () =>
                    LK.Confirm("데이터 초기화", "모든 진행 상황이 사라집니다.\n정말 초기화할까요?", "초기화", Pal.Red, Pal.RedDark, () =>
                    {
                        LobbyPopup.CloseAll();
                        Outgame.ResetProfile();
                        GameRoot.I.Toast("데이터를 초기화했습니다");
                    }));
                reset.Rt.AtTop(0f, 154f, 200f, 44f);

                // 개발용 치트 — 눈에 띄게 따로 묶는다
                var dev = UIK.Panel(p.Body, Pal.Hex("ffe2c2"), Pal.OrangeDark, 10f, 2f, "Dev");
                LK.Outer(dev).TopBand(210f, 250f, 12f, 12f);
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

                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 16, p.Close);
                close.Rt.AtBottom(0f, 10f, 140f, 44f);
            }).Live = false;
        }
    }
}
