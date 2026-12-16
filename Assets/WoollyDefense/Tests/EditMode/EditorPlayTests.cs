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
            rc.DebugSummon(units[0], 3);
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
