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
            for (int i = 0; i < n; i++) yield return null;
        }

        IEnumerator PlayScene(string scenePath)
        {
            Outgame.SaveEnabled = false;
            EditorSceneManager.OpenScene(scenePath);
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            yield return Frames(10);
            Assert.IsNotNull(GameRoot.I, "GameRoot 가 만들어지지 않음");
            Assert.IsInstanceOf<LobbyScreen>(GameRoot.I.Current, "로비가 열리지 않음");

            Outgame.UseProfile(Outgame.NewProfile());
            Assert.IsTrue(GameRoot.I.StartRun(DB.Stages["S_01"]), "입장 실패");
            yield return Frames(5);
            var g = GameRoot.I.Current as InGameScreen;
            Assert.IsNotNull(g, "인게임 화면이 아님");
            g.SetSpeed(8f);
            g.RC.NextDay();
            // 판정 연출은 실제 시간으로 흐르므로 실제 시간 기준으로 기다린다
            float t0 = Time.realtimeSinceStartup;
            while (g.RC.Phase != RunPhase.Battle && Time.realtimeSinceStartup - t0 < 20f)
            {
                if (g.RC.Choice != null)
                {
                    var prompt = g.RC.Choice;
                    var buttons = GameRoot.I.PopupLayer.GetComponentsInChildren<Button>();
                    var card = buttons.First(b => b.name == "Card");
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
    }
}
