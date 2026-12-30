using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.UI;
using WoollyDefense.View;

namespace WoollyDefense.Tests
{
    public class OfferwallTests
    {
        sealed class Fake : IOfferwallClient
        {
            public int Calls, Shows;
            public string User, Ack;
            public Action<string, string, int> Reply;
            public void Request(bool open, string user, string lastReceipt, Action<string, string, int> reply)
            {
                ++Calls;
                User = user;
                Ack = lastReceipt;
                Reply = reply;
            }
            public void Present() => ++Shows;
        }

        Fake _client;
        const string Receipt = "6b2c8d01f82d48bebd770a7403213346";

        [SetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
            Ads.ResetForTests();
            Offerwall.Configure(_client = new Fake());
        }

        [TearDown]
        public void Cleanup()
        {
            Offerwall.Configure(null);
            Ads.ResetForTests();
        }

        [Test]
        public void NeverConnectBeforeOptInOrInBattleOrFreeMode()
        {
            Offerwall.Tick();
            Offerwall.CheckMail(null);
            Ads.UpdateBanner(true);
            Offerwall.Open(() => true, null);
            Assert.False(Offerwall.Available);
            Ads.UpdateBanner(false);
            Ads.SetRewardTimeForTests(new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero));
            Assert.True(Ads.FreeRewards);
            Offerwall.Open(() => true, null);
            Assert.AreEqual(0, _client.Calls);
            Assert.True(string.IsNullOrEmpty(Outgame.P.OfferwallUser));
        }

        [Test]
        public void CancelOrWithdrawBeforeReadyAndIgnoreLateCallbacks()
        {
            bool visible = true;
            Offerwall.Open(() => visible, null);
            Offerwall.Open(() => true, null);
            Assert.AreEqual(1, _client.Calls);
            visible = false;
            _client.Reply("ready", "", 0);
            Assert.AreEqual(0, _client.Shows);
            Offerwall.Open(() => true, null);
            Offerwall.Configure(null);
            _client.Reply("ready", "", 0);
            _client.Reply("receipt", Receipt, 1200);
            Assert.False(Offerwall.Busy);
            Assert.AreEqual(0, _client.Shows);
            Assert.AreEqual(0, Outgame.P.OfferwallMail);
        }

        [Test]
        public void ClosingIsNotPaymentAndDoesNotCountAsVideo()
        {
            Offerwall.Open(() => true, null);
            _client.Reply("ready", "", 0);
            _client.Reply("ready", "", 0);
            Assert.AreEqual(1, _client.Shows);
            _client.Reply("closed", "", 0);
            _client.Reply("receipt", Receipt, 3000);
            Assert.False(Offerwall.Busy);
            Assert.AreEqual(0, Outgame.P.OfferwallMail);
            Assert.AreEqual(0, Ads.ShownToday("AD_GemSmall"));
            Assert.AreEqual(0, Outgame.DailyCount("SP_G_AdSmall"));
        }

        [Test]
        public void ConfirmedWithdrawalReplaysOnceAndSurvivesSaveReload()
        {
            var p = Outgame.P;
            p.WelcomeClaimed = true;
            Assert.False(Outgame.HasMail);
            long initial = p.Gem;
            Offerwall.Open(() => true, null);
            _client.Reply("closed", "", 0);
            Offerwall.CheckMail(null);
            _client.Reply("receipt", Receipt, 1500);
            _client.Reply("receipt", Receipt, 1500);
            Assert.True(Outgame.HasMail);
            Assert.AreEqual(initial, p.Gem);
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(p)));
            Offerwall.CheckMail(null);
            Assert.AreEqual(Receipt, _client.Ack);
            _client.Reply("receipt", Receipt, 1500);
            Assert.AreEqual(1500, Outgame.P.OfferwallMail);
            Assert.AreEqual(1500, Outgame.ClaimOfferwallMail());
            Assert.AreEqual(0, Outgame.ClaimOfferwallMail());
            Assert.AreEqual(initial + 1500, Outgame.P.Gem);
            Assert.False(Outgame.HasMail);
        }

        [Test]
        public void PendingFailuresAndOtherProfilesGiveNothing()
        {
            Offerwall.Open(() => true, null);
            _client.Reply("error", "", 0);
            foreach (string state in new[] { "pending", "error", "empty" })
            {
                Offerwall.CheckMail(null);
                _client.Reply(state, Receipt, 500);
                Assert.False(Offerwall.Busy);
            }
            Assert.False(Outgame.StoreOfferwallMail(_client.User, "", 500));
            Assert.False(Outgame.StoreOfferwallMail(_client.User, Receipt, -1));
            Assert.False(Outgame.StoreOfferwallMail("other", Receipt, 500));
            Assert.AreEqual(0, Outgame.P.OfferwallMail);
            Offerwall.CheckMail(null);
            Outgame.UseProfile(Outgame.NewProfile());
            _client.Reply("receipt", Receipt, 1500);
            Assert.AreEqual(0, Outgame.P.OfferwallMail);
        }

        [Test]
        public void CapLeavesRemainderAndMailIsAvailableAfterSwitchOff()
        {
            Outgame.P.OfferwallUser = "one";
            Assert.True(Outgame.StoreOfferwallMail("one", Receipt, 1500));
            Offerwall.Configure(null);
            Outgame.P.Gem = Outgame.CurrencyCap - 100;
            Assert.AreEqual(100, Outgame.ClaimOfferwallMail());
            Assert.AreEqual(Outgame.CurrencyCap, Outgame.P.Gem);
            Assert.AreEqual(0, Outgame.ClaimOfferwallMail());
            Assert.AreEqual(1400, Outgame.P.OfferwallMail);
            Assert.True(LobbyOfferwall.MailVisible);
        }

        [UnityTest]
        public IEnumerator LobbyShopShortageAndMailbox()
        {
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            double end = Time.realtimeSinceStartupAsDouble + 40;
            while ((GameRoot.I == null || GameRoot.I.Current == null || GameRoot.I.IsLoading)
                && Time.realtimeSinceStartupAsDouble < end)
            {
                var title = GameRoot.I != null ? GameRoot.I.UiRoot.Find("Loading/Title") : null;
                if (title && title.TryGetComponent<Button>(out var start) && start.IsInteractable()) start.onClick.Invoke();
                yield return null;
            }
            Assert.IsNotNull(GameRoot.I);
            Setup();
            Outgame.P.Gem = 0;
            var game = GameRoot.I;
            game.ShowLobby();
            var lobby = (LobbyScreen)game.Current;
            Button Find(Transform parent, string key) =>
                parent.GetComponentsInChildren<Button>().Single(b => b.name == key);
            void Tap(Transform parent, string key)
            {
                var b = Find(parent, key);
                Assert.True(b.interactable, key);
                b.onClick.Invoke();
            }

            try
            {
                LobbyPopup.CloseAll();
                Offerwall.Tick();
                Assert.IsNotNull(Find(lobby.Root, "SpecialMissions"));
                Tap(lobby.Root, "VideoRewards");
                Tap(LobbyPopup.Top.Body, "Video_SP_G_AdSmall");
                Assert.AreEqual(600, Outgame.P.Gem);
                Assert.False(Find(LobbyPopup.Top.Body, "Video_SP_G_AdSmall").interactable);
                LobbyPopup.CloseAll();
                lobby.ShowTab(LobbyScreen.Tab.Shop);
                Assert.IsNotNull(Find(lobby.Root, "ShopOfferwall"));
                Tap(lobby.Root, "Pull_Lam_10");
                Assert.AreEqual(600, Outgame.P.Gem);
                Tap(LobbyPopup.Top.Body, "ChoiceOfferwall");
                Assert.AreEqual(0, _client.Calls);
                Tap(LobbyPopup.Top.Body, "OpenTapjoy");
                _client.Reply("ready", "", 0);
                _client.Reply("closed", "", 0);
                Offerwall.CheckMail(null);
                _client.Reply("receipt", Receipt, 1500);
                lobby.ShowTab(LobbyScreen.Tab.Adventure);
                Tap(lobby.Root, "Mailbox");
                Tap(LobbyPopup.Top.Body, "OfferwallMail");
                Assert.AreEqual(2100, Outgame.P.Gem);
                Assert.AreEqual(1, Ads.ShownToday("AD_GemSmall"));
                Offerwall.Configure(null);
                Offerwall.Tick();
                Assert.False(lobby.Root.GetComponentsInChildren<Button>().Any(b => b.name == "SpecialMissions"));
            }
            finally
            {
                LobbyPopup.CloseAll();
                Cleanup();
            }
            yield return new ExitPlayMode();
        }
    }
}
