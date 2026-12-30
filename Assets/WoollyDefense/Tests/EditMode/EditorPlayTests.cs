using System.Collections;
using System.Linq;
using UnityEngine.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.UI;
using WoollyDefense.View;

namespace WoollyDefense.Tests
{
    /// <summary>
    /// 에디터에서 씬을 열고 Play 했을 때의 경로 — SampleScene(자동 부팅) · Main 씬 모두 로비 → 1일차 → 웨이브까지 오류 없이 도는지.
    /// (예상하지 못한 Error · Exception 로그가 나오면 Test Framework 가 실패 처리한다.)
    /// </summary>
    public class EditorPlayTests
    {
        sealed class TestPhone : IAdProvider, IAdTestDevice
        {
            public string ThisDeviceTestId => new string('0', 32);
            public float BannerHeightPx => 0f;
            public bool DrawsBanner => true;
            public void SetBanner(bool visible) { }
            public void ShowRewarded(string key, System.Action<AdResult> done) =>
                Assert.Fail("테스트 기기 확인 중 광고를 요청함");
        }

        static IEnumerator CheckDeviceCopyPrompt(LobbyScreen lobby)
        {
            var provider = Ads.Provider;
            var phone = new TestPhone();
            try
            {
                Ads.Provider = phone;
                lobby.OpenMenu();
                yield return new WaitForSecondsRealtime(0.4f);
                var menu = LobbyPopup.Top;
                var version = menu.Body.Find("AdDeviceVersion").GetComponent<Button>();
                for (int i = 0; i < 4; ++i) version.onClick.Invoke();
                Assert.AreSame(menu, LobbyPopup.Top);
                version.onClick.Invoke();
                Assert.AreNotSame(menu, LobbyPopup.Top);
                Assert.True(LobbyPopup.Top.Body.GetComponentsInChildren<Text>().Any(t => t.text == "복사"));
                Assert.False(Ads.IsTestDevice(phone.ThisDeviceTestId));
            }
            finally
            {
                Ads.Provider = provider;
                LobbyPopup.CloseAll();
            }
        }

        static IEnumerator Frames(int n)
        {
            // EditMode의 테스트 반복은 Play의 Update보다 여러 번 먼저 돌 수 있다.
            int end = Time.frameCount + n;
            float deadline = Time.realtimeSinceStartup + 5f;
            while (Time.frameCount < end && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.GreaterOrEqual(Time.frameCount, end, "플레이 프레임 대기 시간 초과");
        }

        static IEnumerator WaitForScreen()
        {
            float deadline = Time.realtimeSinceStartup + 20f;
            while ((GameRoot.I == null || GameRoot.I.Current == null || GameRoot.I.IsLoading)
                   && Time.realtimeSinceStartup < deadline)
            {
                var title = GameRoot.I != null ? GameRoot.I.UiRoot.Find("Loading/Title") : null;
                if (title != null && title.TryGetComponent<Button>(out var tap) && tap.IsInteractable())
                    tap.onClick.Invoke();
                yield return null;
            }
            Assert.IsNotNull(GameRoot.I);
            Assert.IsNotNull(GameRoot.I.Current);
            Assert.IsFalse(GameRoot.I.IsLoading, "로딩 화면이 닫히지 않음");
        }

        IEnumerator PlayScene(string scenePath)
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene(scenePath);
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Assert.IsNotNull(GameRoot.I, "GameRoot 가 만들어지지 않음");
            Assert.IsInstanceOf<LobbyScreen>(GameRoot.I.Current, "로비가 열리지 않음");

            Outgame.UseProfile(Outgame.NewProfile());
            var lobby = GameRoot.I.Current;
            yield return CheckDeviceCopyPrompt((LobbyScreen)lobby);
            var start = lobby.Root.GetComponentsInChildren<Button>().First(b =>
                b.GetComponentsInChildren<Text>().Any(t => t.text == "시작" || t.text == "첫 모험 시작"));
            int stamina = Outgame.P.Stamina;
            var game = GameRoot.I;
            game.SimulateNetwork(NetworkReachability.NotReachable);
            yield return Frames(3);
            var notice = game.UiRoot.Find("ConnectionPause");
            Assert.IsNotNull(notice, "연결 안내창이 생성되지 않음");
            Assert.IsTrue(notice.gameObject.activeInHierarchy);
            Assert.IsTrue(notice.GetComponent<Image>().raycastTarget);
            Assert.IsFalse(start.IsInteractable());
            Assert.AreEqual(stamina, Outgame.P.Stamina);
            game.SimulateNetwork(NetworkReachability.ReachableViaCarrierDataNetwork);
            yield return Frames(3);
            Assert.IsFalse(notice.gameObject.activeSelf);
            Assert.IsTrue(start.IsInteractable());
            start.onClick.Invoke();
            Assert.IsTrue(GameRoot.I.IsLoading);
            var banner = Resources.Load<Texture2D>("Sprites/UI/Loading_Banner");
            Assert.IsNotNull(banner, "로딩 배너 리소스 누락");
            var art = GameRoot.I.UiRoot.Find("Loading/Camp/BannerArt").GetComponent<Graphic>();
            Assert.AreSame(banner, art.mainTexture, "출정 화면에 스토어 원화 표시");
            Assert.AreSame(lobby, GameRoot.I.Current);
            Assert.IsFalse(start.IsInteractable());
            start.onClick.Invoke();
            game.SimulateNetwork(NetworkReachability.NotReachable);
            yield return Frames(8);
            Assert.AreSame(lobby, game.Current);
            Assert.IsTrue(game.IsLoading);
            Assert.IsTrue(notice.gameObject.activeSelf);
            Assert.AreEqual(stamina, Outgame.P.Stamina);
            game.SimulateNetwork(NetworkReachability.ReachableViaLocalAreaNetwork);
            yield return WaitForScreen();
            Assert.AreEqual(stamina - DB.Stages["S_01"].StaminaCost, Outgame.P.Stamina, "연속 입력은 한 번만 입장");
            var g = GameRoot.I.Current as InGameScreen;
            Assert.IsNotNull(g, "인게임 화면이 아님");
            g.SetSpeed(8f);
            g.RC.NextDay();
            // 판정 연출은 실제 시간으로 흐르므로 실제 시간 기준으로 기다린다
            float t0 = Time.realtimeSinceStartup;
            while (g.RC.Phase != RunPhase.Battle && Time.realtimeSinceStartup - t0 < 20f)
            {
                if (g.HasPresentationAction)
                {
                    if (g.RC.AwaitingBattleStart)
                    {
                        Assert.IsNull(g.RC.Battle, "전투 시작 입력 전까지 사건을 읽을 수 있어야 합니다");
                        Assert.IsNotEmpty(g.RC.Log.Cards);
                    }
                    var next = g.Root.GetComponentsInChildren<Button>().First(b => b.name == "DayAction");
                    if (next.interactable) next.onClick.Invoke();
                    yield return null;
                    continue;
                }
                if (g.RC.Choice != null)
                {
                    var prompt = g.RC.Choice;
                    var buttons = GameRoot.I.PopupLayer.GetComponentsInChildren<Button>();
                    var card = buttons.FirstOrDefault(b => b.name == "Card");
                    if (card == null || !card.IsInteractable()) { yield return null; continue; }
                    var confirm = buttons.First(b => b.GetComponentsInChildren<Text>().Any(label => label.text == "선택 확정"));
                    Assert.IsFalse(confirm.interactable);
                    card.onClick.Invoke();
                    card.onClick.Invoke();
                    Assert.AreSame(prompt, g.RC.Choice, "카드를 다시 눌러도 확정 전까지 선택 화면을 유지");
                    Assert.IsTrue(confirm.interactable);
                    confirm.onClick.Invoke();
                    Assert.AreNotSame(prompt, g.RC.Choice);
                    if (g.RC.CanNextDay) g.RC.NextDay();
                }
                yield return null;
            }
            Assert.AreEqual(RunPhase.Battle, g.RC.Phase, "1일차 웨이브가 시작되지 않음");
            Assert.IsTrue(GameRoot.I.Cam.enabled, "전투 카메라 꺼짐");
            // 전투가 실제로 시작된 뒤 끊고, 복구해도 사용자가 열어 둔 일시 정지 창을 닫지 않는다.
            float deadline = Time.realtimeSinceStartup + 5f;
            while (g.RC.Battle.Time <= 0f && Time.realtimeSinceStartup < deadline) yield return null;
            var battle = g.RC.Battle;
            Assert.Greater(battle.Time, 0f);
            var pause = g.Root.GetComponentsInChildren<Button>().First(b => b.name == "PauseButton");
            game.SimulateNetwork(NetworkReachability.NotReachable);
            yield return Frames(2);
            float frozen = battle.Time;
            deadline = Time.realtimeSinceStartup + 0.65f;
            while (Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreSame(battle, g.RC.Battle);
            Assert.AreEqual(frozen, battle.Time);
            Assert.IsFalse(pause.IsInteractable());
            game.SimulateNetwork(NetworkReachability.ReachableViaLocalAreaNetwork);
            yield return Frames(3);
            Assert.IsTrue(pause.IsInteractable());
            deadline = Time.realtimeSinceStartup + 2f;
            while (battle.Time == frozen && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.Greater(battle.Time, frozen);
            pause.onClick.Invoke();
            frozen = battle.Time;
            game.SimulateNetwork(NetworkReachability.NotReachable);
            yield return Frames(2);
            game.SimulateNetwork(NetworkReachability.ReachableViaCarrierDataNetwork);
            yield return Frames(3);
            Assert.AreEqual(frozen, battle.Time);
            var resume = game.PopupLayer.GetComponentsInChildren<Button>().First(b =>
                b.GetComponentsInChildren<Text>().Any(t => t.text == "계속하기"));
            Assert.IsTrue(resume.IsInteractable());
            resume.onClick.Invoke();
            t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 3f) yield return null;
            Assert.Greater(g.RC.Battle != null ? g.RC.Battle.Time : 99f, 0.5f, "전투 시뮬레이션이 진행되지 않음");
            GameRoot.I.ShowLobby();
            yield return Frames(5);
            Assert.IsInstanceOf<LobbyScreen>(GameRoot.I.Current);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SampleScene_AutoBoots_LobbyToBattle() => PlayScene("Assets/Scenes/SampleScene.unity");

        [UnityTest]
        public IEnumerator MainScene_LobbyToBattle() => PlayScene("Assets/WoollyDefense/Scenes/Main.unity");

        [UnityTest]
        public IEnumerator Equipment_SalvagePreviewCancelAndConfirm()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.AddEquip("EQ_W01_M");
            Outgame.AddEquip("EQ_W01_C");
            Outgame.AddEquip("EQ_W01_M");
            GameRoot.I.ShowLobby();
            yield return Frames(3);
            ((LobbyScreen)GameRoot.I.Current).ShowTab(LobbyScreen.Tab.Hero);
            yield return Frames(3);

            void Tap(RectTransform root, string text)
            {
                var button = root.GetComponentsInChildren<Text>().Where(t => t.text == text)
                    .Select(t => t.GetComponentInParent<Button>()).First(b => b != null && b.IsInteractable());
                button.onClick.Invoke();
            }
            Tap(GameRoot.I.ScreenLayer, "장비");
            yield return Frames(3);
            Tap(GameRoot.I.ScreenLayer, "중복 분해");
            yield return Frames(3);
            var preview = LobbyPopup.Top;
            Assert.IsTrue(preview.Body.GetComponentsInChildren<Text>().Any(t => t.text.Contains("주문서 2장 획득")));
            Tap(preview.Body, "신화 1");
            yield return Frames(3);
            Assert.IsTrue(preview.Body.GetComponentsInChildren<Text>().Any(t => t.text.Contains("주문서 182장 획득")));
            Tap(preview.Body, "분해하기");
            yield return Frames(3);
            Tap(LobbyPopup.Top.Body, "취소");
            yield return Frames(3);
            Assert.AreEqual(3, Outgame.P.Equips.Count);
            Tap(preview.Body, "분해하기");
            yield return Frames(3);
            Tap(LobbyPopup.Top.Body, "분해 확정");
            yield return Frames(3);
            Assert.AreEqual(1, Outgame.P.Equips.Count);
            Assert.AreEqual(182, Outgame.Count("EquipScroll_Weapon"));
            LobbyPopup.CloseAll();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator StageList_OpensAtSelectedStage_AndFillsCardsWhileScrolling()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            foreach (var stage in DB.StageList.Take(59))
                Outgame.Settle(stage, new RunResult { Victory = true, SurvivedDays = stage.TotalDays });
            GameRoot.I.ShowLobby();
            yield return Frames(3);

            foreach (var key in new[] { "S_01", "S_60", DB.StageList.Last().Key })
            {
                LobbyPopup.CloseAll();
                Outgame.P.SelectedStage = key;
                LobbyStagePopup.Show();
                yield return Frames(3);
                var scroll = LobbyPopup.Top.Body.GetComponentInChildren<ScrollRect>();
                var slot = (RectTransform)scroll.content.Find("Stage_" + key);
                Assert.IsNotNull(slot.GetComponentInChildren<Button>(), $"{key}: 카드가 비어 있음");
                var view = scroll.viewport;
                var center = view.InverseTransformPoint(slot.TransformPoint(slot.rect.center));
                Assert.IsTrue(view.rect.Contains(center), $"{key}: 고른 스테이지가 화면 밖");
                int cards = scroll.content.GetComponentsInChildren<Button>().Length;
                Assert.Less(cards, 15, $"{key}: 카드를 한꺼번에 {cards}장 만듦");
            }

            var list = LobbyPopup.Top.Body.GetComponentInChildren<ScrollRect>();
            StringAssert.Contains("119. ", list.content.Find("Stage_S_120").GetComponentsInChildren<Text>()
                .Single(t => t.text.Contains("클리어 시 열림")).text);
            for (float y = 1f; y >= 0f; y -= 0.05f)
            {
                list.verticalNormalizedPosition = y;
                yield return Frames(1);
                foreach (RectTransform slot in list.content)
                {
                    var center = list.viewport.InverseTransformPoint(slot.TransformPoint(slot.rect.center));
                    if (list.viewport.rect.Contains(center))
                        Assert.IsNotNull(slot.GetComponentInChildren<Button>(), $"{slot.name}: 보이는데 카드가 비어 있음");
                }
            }
            LobbyPopup.CloseAll();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ClearedCardOnlyGrantsChests_AndEachGemButtonShowsOneAd()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;
            var first = DB.Stages["S_01"];
            Outgame.Settle(first, new RunResult { Victory = true, SurvivedDays = first.TotalDays });
            game.ShowLobby();
            yield return Frames(3);
            var lobby = (LobbyScreen)game.Current;
            int stamina = Outgame.P.Stamina;
            Assert.IsFalse(game.StartRun(first));
            for (int tap = 0; tap < 2; tap++)
            {
                LobbyPopup.CloseAll();
                LobbyStagePopup.Show();
                var card = LobbyPopup.Top.Body.GetComponentsInChildren<RectTransform>()
                    .Single(r => r.name == "Stage_S_01");
                var label = tap == 0 ? "상자 받기" : "완료";
                Assert.IsTrue(card.GetComponentsInChildren<Text>().Any(t => t.text == label));
                card.GetComponentInChildren<Button>().onClick.Invoke();
                Assert.IsFalse(Outgame.ChestReady(first));
                Assert.AreEqual("S_02", Outgame.P.SelectedStage);
                Assert.AreEqual(stamina, Outgame.P.Stamina);
                Assert.AreSame(lobby, game.Current);
            }
            LobbyPopup.CloseAll();
            var provider = new InstantAdProvider();
            var previous = Ads.Provider;
            try
            {
                Ads.Provider = provider;
                lobby.ShowTab(LobbyScreen.Tab.Shop);
                long gems = Outgame.P.Gem;
                foreach (var key in new[] { "SP_G_AdSmall", "SP_G_AdBig" })
                {
                    var buy = lobby.Root.GetComponentsInChildren<Button>().Single(b => b.name == "Buy_" + key);
                    buy.onClick.Invoke();
                    gems += key == "SP_G_AdSmall" ? 600 : 1200;
                    Assert.AreEqual(gems, Outgame.P.Gem);
                    Assert.AreEqual(Ads.FreeRewards ? 0 : key == "SP_G_AdSmall" ? 1 : 2, provider.Shown);
                    Assert.AreEqual(1, Outgame.DailyCount(key));
                }
            }
            finally { Ads.Provider = previous; }
            Outgame.LobbyCheatClearStages();
            Outgame.UseProfile(Outgame.P);
            lobby.ShowTab(LobbyScreen.Tab.Adventure);
            var done = lobby.Root.GetComponentsInChildren<Text>().Single(t => t.text == "원정 완주");
            Assert.IsFalse(done.GetComponentInParent<Button>().interactable);
            yield return new ExitPlayMode();
        }

        [Test]
        public void BattleMusicRepeatsTenStreamingThemes()
        {
            DB.Load();
            var themes = new[] {
                "Bgm_Battle", "Bgm_S002", "Bgm_S003", "Bgm_S004", "Bgm_S005",
                "Bgm_S006", "Bgm_S007", "Bgm_S008", "Bgm_S009", "Bgm_S010"
            };
            Assert.GreaterOrEqual(DB.StageList.Count, themes.Length * 2);
            foreach (var row in DB.StageList)
            {
                int index = (row.StageIndex - 1) % themes.Length;
                Assert.AreEqual(themes[index], Sound.BattleTheme(row.StageIndex), row.Key);
            }
            foreach (string key in themes.Concat(new[] { "Bgm_Lobby", "Bgm_Boss", "Bgm_Crisis" }))
            {
                var clip = Resources.Load<AudioClip>("Audio/" + key);
                Assert.IsNotNull(clip, key);
                Assert.Greater(clip.length, 20f, key);
                Assert.AreEqual(AudioClipLoadType.Streaming, clip.loadType, key);
            }
        }

        [UnityTest]
        public IEnumerator WorkshopRecruitmentAndTranscendenceButtons()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;
            game.ShowLobby();
            yield return Frames(2);
            var lobby = (LobbyScreen)game.Current;
            lobby.ShowRecruitment();
            yield return Frames(3);
            var boxes = game.ScreenLayer.GetComponentsInChildren<RectTransform>().Where(t => t.name.StartsWith("Box_")).Select(t => t.name);
            CollectionAssert.AreEquivalent(new[] { "Box_Lam_Box", "Box_Equip_Premium" }, boxes);
            LobbyShopPage.ShowRates(Outgame.RecruitGroup);
            yield return Frames(3);
            Assert.True(LobbyPopup.Top.Body.GetComponentsInChildren<Text>().Any(t => t.text.Contains("75%")));
            LobbyPopup.CloseAll();
            var hero = Outgame.CurrentHero;
            Outgame.Grant(Outgame.HeroShardKey(hero.Key), 100);
            lobby.ShowTab(LobbyScreen.Tab.Hero);
            yield return Frames(3);
            var upgrade = game.ScreenLayer.GetComponentsInChildren<Button>().Single(b => b.name == "HeroTranscend");
            Assert.True(upgrade.IsInteractable());
            upgrade.onClick.Invoke();
            upgrade.onClick.Invoke();
            Assert.AreEqual(1, hero.Awaken);
            Assert.AreEqual(80, Outgame.Count(Outgame.HeroShardKey(hero.Key)));
            LobbyPopup.CloseAll();
            var s = new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), 18) { Day = 2, Coin = 100, BarricadeHp = 0 };
            var save = RunSave.Capture(new RunController(s), RunSaveMode.BattleStart);
            save.Started = true;
            Assert.True(game.ResumeRun(save));
            yield return Frames(3);
            var g = (InGameScreen)game.Current;
            var button = game.ScreenLayer.GetComponentsInChildren<Button>().Single(b => b.name == "WorkshopButton");
            button.onClick.Invoke();
            Assert.False(g.HasPresentationAction);
            float until = Time.realtimeSinceStartup + .55f;
            while (Time.realtimeSinceStartup < until) yield return null;
            var repair = game.PopupLayer.GetComponentsInChildren<Button>().Single(b => b.name == "ShopOffer_0");
            Assert.True(repair.IsInteractable());
            repair.onClick.Invoke();
            repair.onClick.Invoke();
            Assert.AreEqual(60, g.RC.S.Coin);
            Assert.True(g.HasPresentationAction);
            Assert.False(button.gameObject.activeInHierarchy);
            Assert.True(g.AdvancePresentation());
            Assert.IsNotNull(g.RC.Battle);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MerchantUsesEventCardForEveryShopAndChargesOnce()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            var game = GameRoot.I;
            var open = typeof(RunController).GetMethod("OpenShop",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (string key in new[] { "SH_Normal", "SH_Big", "SH_Starter" })
            {
                Outgame.UseProfile(Outgame.NewProfile());
                Assert.True(game.StartRun(DB.Stages["S_01"]));
                var rc = ((InGameScreen)game.Current).RC;
                rc.S.Coin = 1000;
                open.Invoke(rc, new object[] { key });
                var shop = game.PopupLayer.Find("Shop");
                Assert.IsNotNull(shop, key);
                var offers = shop.GetComponentsInChildren<Button>()
                    .Where(b => b.name.StartsWith("ShopOffer_")).ToArray();
                Assert.AreEqual(rc.Shop.Offers.Count, offers.Length);
                Assert.False(offers[0].IsInteractable());
                float until = Time.realtimeSinceStartup + .55f;
                while (Time.realtimeSinceStartup < until) yield return null;
                for (int i = 0; i < offers.Length; i++)
                {
                    Assert.AreEqual(rc.CanBuy(rc.Shop.Offers[i]), offers[i].IsInteractable(), key);
                    if (i > 0) Assert.Less(offers[i].transform.position.y, offers[i-1].transform.position.y);
                }
                bool buy = key == "SH_Starter";
                var tap = buy ? offers[1] : shop.GetComponentsInChildren<Button>()
                    .Single(b => b.GetComponentsInChildren<Text>().Any(t => t.text == "지나가기"));
                Assert.True(tap.IsInteractable());
                tap.onClick.Invoke();
                tap.onClick.Invoke();
                Assert.IsNull(rc.Shop);
                Assert.AreEqual(buy ? 910 : 1000, rc.S.Coin);
                yield return Frames(2);
                Assert.IsTrue(shop == null || !shop.gameObject.activeInHierarchy);
                game.ShowLobby();
                yield return Frames(2);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator BossCountdown_TracksTodayAndSkipsCompletedBossOnResume()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;

            void Check(string expected, string day)
            {
                var track = game.Current.Root.Find("BattleArea/HUD/Track");
                var badge = (RectTransform)track.Find("BossDay");
                var marker = (RectTransform)track.Find("DayMarker");
                var lines = badge.GetComponentsInChildren<Text>();
                Assert.AreEqual(expected, string.Join(" ", lines.Select(t => t.text)));
                Assert.AreEqual(day, marker.GetComponentInChildren<Text>().text);
                var hud = (RectTransform)track.parent;
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(hud, badge);
                Assert.LessOrEqual(bounds.max.x, hud.rect.xMax, "화면 오른쪽 잘림");
                Assert.LessOrEqual(bounds.max.y, RectTransformUtility.CalculateRelativeRectTransformBounds(hud, hud.Find("SpeedButton")).min.y, "배속 버튼과 겹침");
                Assert.Greater(badge.anchoredPosition.y - badge.rect.height, marker.anchoredPosition.y, "현재 일차와 겹침");
                Assert.IsFalse(badge.GetComponentsInChildren<Graphic>().Any(g => g.raycastTarget));
            }

            Assert.IsTrue(game.StartRun(DB.Stages["S_01"]));
            Check("보스까지 9일", "1/10");
            foreach (var (key, day, now, next) in new[]
            {
                ("S_11", 4, "보스까지 11일", "보스까지 10일"), // 중간 보스 없는 스테이지
                ("S_02", 4, "보스까지 3일", "보스까지 2일"),
                ("S_02", 6, "보스까지 1일", "오늘 보스"),
                ("S_02", 7, "보스까지 8일", "보스까지 7일"), // 중간 보스전 후 이어하기
                ("S_02", 14, "보스까지 1일", "오늘 보스")
            })
            {
                var stage = DB.Stages[key];
                Outgame.StageSave(stage.UnlockStageKey).Cleared = true;
                var save = RunSave.Capture(new RunController(new RunState(stage, Outgame.BuildLoadout(), 18)));
                save.Started = true;
                save.Day = day;
                Assert.IsTrue(game.ResumeRun(save));
                Check(now, $"{day}/{stage.TotalDays}");
                ((InGameScreen)game.Current).RC.NextDay();
                Check(next, $"{day + 1}/{stage.TotalDays}");
            }
            game.ShowLobby();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator BattleActorsAreVisibleBeforeTheFirstTick()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;
            Assert.IsTrue(game.StartRun(DB.Stages["S_01"]));
            var screen = (InGameScreen)game.Current;
            var hero = screen.View.Root.transform.Find("Hero").GetComponent<SpriteRenderer>();
            var pose = hero.sprite;
            var scale = hero.transform.localScale;
            var order = hero.sortingOrder;
            Assert.IsTrue(pose);
            screen.Tick(0f);
            Assert.AreSame(pose, hero.sprite);
            Assert.AreEqual(scale, hero.transform.localScale);
            Assert.AreEqual(order, hero.sortingOrder);

            screen.RC.DebugSummon("10101_MeeLam", 1);
            AssertFirstMinionVisible(screen);
            Assert.IsTrue(game.ResumeRun(RunSave.Capture(screen.RC)));
            AssertFirstMinionVisible((InGameScreen)game.Current);
            game.ShowLobby();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SlotColorsFollowMinionsAndChangeOnMergeLanding()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;
            Assert.IsTrue(game.StartRun(DB.Stages["S_01"]));
            var screen = (InGameScreen)game.Current;
            var board = screen.RC.S.Board;
            var map = screen.View.Root.transform.Find("Map").gameObject;
            var main = Maps.MapBaker.Layer(map, Maps.MapBaker.SlotsLayer);
            var extra = Maps.MapBaker.Layer(map, Maps.MapBaker.ExtraSlotsLayer);
            Color32 Tint(int slot)
            {
                var cell = screen.RC.S.Map.SlotCells[slot];
                return (main.HasTile(cell) ? main : extra).GetColor(cell);
            }

            var empty = board.Order.Select(Tint).ToArray();
            Assert.AreEqual(2, empty.Distinct().Count());
            int first = board.Order.First(), last = board.Order.Last();
            const string unit = "10101_MeeLam";
            screen.RC.DebugSummon(unit, 1);
            var common = Tint(first);
            CollectionAssert.DoesNotContain(empty, common);
            Assert.IsTrue(screen.RC.TryReposition(first, last, board.Slots[first]));
            screen.View.Update(0f);
            Assert.AreEqual(empty.First(), Tint(first));
            Assert.AreEqual(common, Tint(last));

            screen.RC.DebugSummon(unit, 1);
            screen.RC.DebugSummon(unit, 1);
            screen.View.Update(0f);
            Assert.AreEqual(2, board.Slots[first].Star);
            Assert.AreEqual(common, Tint(first), "재료가 날아오는 동안에는 이전 성급");
            Assert.AreEqual(empty.Last(), Tint(last));
            screen.View.Update(0.4f);
            Assert.AreNotEqual(common, Tint(first), "재료가 도착하면 승급 색으로 변경");
            CollectionAssert.DoesNotContain(empty, Tint(first));
            game.ShowLobby();
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MinionFeetAndShadowStayOnTileAcrossRanksAndSides()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;
            Assert.IsTrue(game.StartRun(DB.Stages["S_01"]));
            var screen = (InGameScreen)game.Current;
            var map = screen.RC.S.Map;
            var board = screen.RC.S.Board;
            var grid = screen.View.Root.transform.Find("Map").GetComponent<Grid>();
            var slots = board.Order.Take(5).ToArray();
            Assert.AreEqual(5, slots.Length);
            foreach (var def in DB.Units.Values.Where(u => u.UnitType == "Minion"))
            {
                for (int j = 0; j < slots.Length; j++) board.Slots[slots[j]] = board.Create(def.Key, j + 1);
                screen.View.Update(1f);
                var bodies = screen.View.Root.GetComponentsInChildren<SpriteRenderer>()
                    .Where(r => r.name == "Minion" && r.enabled).ToArray();
                Assert.AreEqual(slots.Length, bodies.Length, def.Key);
                Assert.IsTrue(bodies.Any(r => r.flipX) && bodies.Any(r => !r.flipX), def.Key);
                Assert.IsTrue(bodies.All(r => r.sprite != null), def.Key);
                var foot = IdleFoot(bodies[0].sprite);
                var shadows = screen.View.Root.GetComponentsInChildren<SpriteRenderer>()
                    .Where(r => r.name == "Shadow" && r.enabled).ToArray();
                foreach (int i in slots)
                {
                    var tile = grid.GetCellCenterWorld(map.SlotCells[i]);
                    Assert.IsTrue(shadows.Any(r => Vector2.Distance(tile, r.transform.position) < 0.001f), def.Key);
                }
                var remaining = slots.ToList();
                foreach (var body in bodies)
                {
                    Assert.AreEqual(bodies[0].transform.localScale, body.transform.localScale, def.Key);
                    var sprite = body.sprite;
                    var delta = (foot - sprite.pivot) / sprite.pixelsPerUnit;
                    if (body.flipX) delta.x = -delta.x;
                    Vector2 feet = body.transform.TransformPoint(delta);
                    int matches = remaining.RemoveAll(i =>
                    {
                        Vector2 tile = grid.GetCellCenterWorld(map.SlotCells[i]);
                        return Mathf.Abs(feet.x - tile.x) < 0.01f &&
                            Mathf.Abs(feet.y - tile.y + 0.09f * map.CellSize) < 0.001f;
                    });
                    Assert.AreEqual(1, matches, $"{def.Key} 발 위치 {feet}");
                }
            }
            game.ShowLobby();
            yield return new ExitPlayMode();
        }

        // 원본 대기 첫 컷의 발바닥부터 읽는다. 지팡이와 검은 두 발의 왼쪽에 있다.
        static Vector2 IdleFoot(Sprite sprite)
        {
            var texture = new Texture2D(2, 2);
            try
            {
                var path = UnityEditor.AssetDatabase.GetAssetPath(sprite.texture);
                Assert.IsTrue(texture.LoadImage(System.IO.File.ReadAllBytes(path)), path);
                int side = texture.width / 12;
                var pixels = texture.GetPixels(0, texture.height - side, side, side);
                bool Solid(int x, int y) => pixels[y * side + x].a >= 80f / 255f;
                var columns = Enumerable.Range(0, side);
                int bottom = columns.First(y => columns.Any(x => Solid(x, y)));
                int row = bottom + 1;
                var starts = columns.Where(x => Solid(x, row) && (x == 0 || !Solid(x - 1, row))).ToArray();
                // 두 번째 줄에서 오른쪽 두 덩어리가 양발이다. 한 덩어리인 긴 옷은 밑단을 쓴다.
                if (starts.Length < 2) row = bottom;
                int left = starts.Length >= 2 ? starts[starts.Length - 2] : columns.First(x => Solid(x, row));
                int right = columns.Last(x => Solid(x, row)) + 1;
                return new Vector2((left + right) * 0.5f, bottom);
            }
            finally { Object.DestroyImmediate(texture); }
        }

        static void AssertFirstMinionVisible(InGameScreen screen)
        {
            var minions = screen.View.Root.GetComponentsInChildren<SpriteRenderer>()
                .Where(renderer => renderer.name == "Minion" && renderer.enabled).ToArray();
            Assert.AreEqual(1, minions.Length);
            Assert.IsTrue(minions[0].sprite);
            Assert.AreEqual(0f, minions[0].sprite.rect.xMin);
        }

        [UnityTest]
        public IEnumerator LobbyRewards_StayUntilConfirmed_AndCannotClaimAgainByClosing()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            var lines = new[] { new RewardLine { Key = "Gold", Amount = 100 }, new RewardLine { Key = "Gem", Amount = 5 } };
            long balance = Outgame.P.Gold;
            var popup = LobbyKit.ShowRewards("미션 보상", lines);
            var confirm = popup.Body.GetComponentInChildren<Button>();
            Assert.IsFalse(confirm.IsInteractable());
            confirm.onClick.Invoke();
            Assert.IsTrue(popup.IsOpen);
            float deadline = Time.realtimeSinceStartup + 3f;
            while (!confirm.IsInteractable() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(confirm.IsInteractable());
            Assert.IsTrue(popup.IsOpen);
            confirm.onClick.Invoke();
            confirm.onClick.Invoke();
            Assert.IsFalse(popup.IsOpen);
            Assert.AreEqual(balance, Outgame.P.Gold);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FullBoard_AwaitsJournalReviewBeforeSelling()
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return WaitForScreen();
            Outgame.UseProfile(Outgame.NewProfile());
            var game = GameRoot.I;
            Assert.IsTrue(game.StartRun(DB.Stages["S_01"]));
            var screen = (InGameScreen)game.Current;
            var rc = screen.RC;
            var action = screen.Root.GetComponentsInChildren<Button>().First(b => b.name == "DayAction");
            string[] units = { "10201_SwordLam", "10102_BowLam", "20003_GunSheep", "10104_MedicLam" };
            for (int i = 0; i < rc.S.Board.SlotCount; i++)
                rc.DebugSummon(units[i % units.Length], 1 + i / units.Length);
            rc.DebugSummon(units[0], 4);   // 3성은 합성되므로 보드에 없는 성급으로 판매 화면을 확인한다.
            Assert.IsNotNull(rc.Overflow);
            action.onClick.Invoke();
            action.onClick.Invoke();
            Assert.IsNull(game.PopupLayer.Find("Overflow"));

            float deadline = Time.realtimeSinceStartup + 15f;
            while (!action.IsInteractable() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(action.IsInteractable());
            Assert.IsTrue(screen.Root.Find("Bottom/Log").gameObject.activeInHierarchy);
            Assert.IsNull(game.PopupLayer.Find("Overflow"), "로그가 다 올라와도 입력 전에는 편성 화면을 열지 않습니다.");
            action.onClick.Invoke();
            var popup = game.PopupLayer.Find("Overflow");
            Assert.IsNotNull(popup);
            var sell = popup.GetComponentsInChildren<Button>().First(b =>
                b.GetComponentsInChildren<Text>().Any(t => t.text == "판매하기"));
            int expected = rc.S.Coin + DB.SellValue(rc.Overflow.NewMinion.Star);
            sell.onClick.Invoke();
            sell.onClick.Invoke();
            Assert.IsNull(rc.Overflow);
            Assert.AreEqual(expected, rc.S.Coin);
            game.ShowLobby();
            yield return new ExitPlayMode();
        }
    }
}
