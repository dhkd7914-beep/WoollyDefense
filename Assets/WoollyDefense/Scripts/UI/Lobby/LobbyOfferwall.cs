using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    public static class LobbyOfferwall
    {
        static void Notify(string text)
        {
            if (!string.IsNullOrEmpty(text) && LobbyScreen.Current != null) GameRoot.I.Toast(text);
        }

        public static void Home(RectTransform parent)
        {
            if (!Offerwall.Available) return;
            var video = UIK.Button(parent, "", Pal.Blue, Pal.BlueDark, 12, () => Choices(), 9f);
            video.Rt.name = "VideoRewards";
            video.Rt.AtRight(10f, 196f, 52f, 56f);
            LK.Shortcut(video, "Mint", "Play", "영상 보상");
            var offer = UIK.Button(parent, "", Pal.Gold, Pal.GoldDark, 12, Details, 9f);
            offer.Rt.name = "SpecialMissions";
            offer.Rt.AtRight(10f, 260f, 52f, 56f);
            LK.Shortcut(offer, "Honey", "ChestGold", "특별 의뢰");
        }

        public static void ShopCard(Transform parent)
        {
            var root = UIK.Node("Product_Offerwall", parent);
            var panel = UIK.Panel(root, Pal.Hex("fff1bf"), Pal.Hex("8a5a12"), 12f, 2.5f, "Card");
            LK.Outer(panel).Fill();
            var f = panel.transform;
            LK.Txt(f, "특별 의뢰소", 11, LK.Brown).rectTransform.TopBand(5f, 15f);
            UIK.Icon(f, "ChestGold", 40f).rectTransform.AtTop(0f, 21f, 40f, 40f);
            LK.Txt(f, "보석 보상", 12, LK.Brown).rectTransform.TopBand(61f, 17f);
            LK.Txt(f, "외부 미션 · 우편 지급", 9, LK.BrownSoft).rectTransform.TopBand(78f, 13f);
            var go = UIK.Button(f, "의뢰 보기", Pal.Gold, Pal.GoldDark, 13, Details, 10f);
            go.Rt.name = "ShopOfferwall";
            go.Rt.AtBottom(0f, 5f, 92f, 32f);
        }

        public static bool Shortage(long cost)
        {
            if (!Offerwall.Available || cost <= Outgame.P.Gem) return false;
            Choices(cost);
            return true;
        }

        static void Choices(long cost = 0)
        {
            LobbyPopup.Show(cost > 0 ? "보석 부족" : "보석 받기", 332f, 352f, p =>
            {
                long missing = cost - Outgame.P.Gem;
                string caption = cost <= 0 ? "영상 보상은 매일 자정에 다시 열려요." :
                    missing > 0 ? $"보석이 {missing:N0}개 더 필요해요." : "보석을 모았어요. 닫고 다시 시도해 보세요.";
                LK.Txt(p.Body, caption, 13, LK.Brown).rectTransform.TopBand(32f, 23f);
                float y = 63;
                Action update = null;
                foreach (var item in DB.ShopProducts.Where(x => x.Tab == "Gem" && x.CostType == "AD").OrderBy(x => x.Order))
                {
                    var row = Row(p.Body, y, "Play", $"영상 보상  ·  {item.RewardValue:N0}개", out var note);
                    var b = UIK.Button(row, "영상 보기", Pal.Blue, Pal.BlueDark, 13, () => LobbyShopPage.Buy(item), 10f);
                    b.Rt.name = "Video_" + item.Key;
                    b.Rt.AtRight(8, 30, 93, 40);
                    update += () =>
                    {
                        long left = Math.Max(0, item.LimitCount - Outgame.DailyCount(item.Key));
                        int wait = Ads.CooldownLeft(item.AdPlacementKey);
                        bool can = Outgame.CanBuy(item, out var reason);
                        int interval = Ads.Row(item.AdPlacementKey)?.CooldownSec ?? 0;
                        note.text = left == 0 ? "오늘 보상 수령 완료" : $"오늘 남은 횟수  {left}/{item.LimitCount}";
                        if (left > 0 && interval > 0) note.text += $" · {Ads.FormatWait(interval)} 간격";
                        b.SetText(!can ? reason == "매진" ? "완료" : "보유 한도" :
                            wait > 0 ? $"{wait / 60:00}:{wait % 60:00}" : "영상 보기");
                        b.SetEnabled(can && wait == 0 && !Ads.Busy && !Ads.FreeRewards);
                    };
                    y += 68;
                }
                update?.Invoke();
                p.OnTick = update;
                if (Offerwall.Available)
                {
                    var row = Row(p.Body, y, "ChestGold", "특별 의뢰소", out var note);
                    note.text = "외부 미션 완료 후 우편 지급";
                    var b = UIK.Button(row, "의뢰 보기", Pal.Gold, Pal.GoldDark, 13, () => { p.Close(); Details(); }, 10f);
                    b.Rt.name = "ChoiceOfferwall";
                    b.Rt.AtRight(8, 30, 93, 40);
                }
                LK.Txt(p.Body, "영상은 끝까지 시청하면 보석을 바로 받아요.", 11, LK.BrownSoft)
                    .rectTransform.TopBand(y + 65, 21f);
                UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 14, p.Close).Rt.AtBottom(0f, 12f, 142f, 40f);
            });
        }

        static Transform Row(Transform parent, float y, string icon, string title, out Text note)
        {
            var panel = UIK.Panel(parent, Pal.CardCream, Pal.CardCreamLine, 10f, 2f, "Choice");
            LK.Outer(panel).AtTop(0, y, 302, 60);
            var f = panel.transform;
            UIK.Icon(f, icon, 32).rectTransform.At(8, 13, 32, 32);
            LK.Txt(f, title, 13, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(47, 9, 148, 22);
            note = LK.Txt(f, "", 10.5f, LK.BrownSoft, TextAnchor.MiddleLeft);
            note.rectTransform.At(47, 31, 148, 18);
            return f;
        }

        static void Details()
        {
            if (!Offerwall.Available) { Notify("지금은 특별 의뢰를 열 수 없어요."); return; }
            var popup = LobbyPopup.Show("특별 의뢰소", 324, 304, p =>
            {
                UIK.Icon(p.Body, "ChestGold", 52).rectTransform.AtTop(0, 32, 52, 52);
                LK.Txt(p.Body, "외부 미션을 완료하면 보석을 드려요", 15, LK.Brown).rectTransform.TopBand(88, 24);
                LK.Txt(p.Body, "탭조이에서 미션별 조건과 보상을 확인하세요.\n참여하면 다른 앱이나 사이트로 이동할 수 있어요.", 12, LK.BrownSoft)
                    .rectTransform.TopBand(116, 45);
                LK.Txt(p.Body, "확인이 끝나면 우편함에 도착해요.\n보상이 늦어지면 의뢰 내역에서 문의하세요.", 12, LK.Brown)
                    .rectTransform.TopBand(169, 45);
                UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 14, p.Close).Rt.AtTop(-80, 236, 112, 46);
                UIButton open = null;
                open = UIK.Button(p.Body, "탭조이 열기", Pal.Green, Pal.GreenDark, 14, () =>
                {
                    open.SetEnabled(false);
                    open.SetText("불러오는 중");
                    Offerwall.Open(() => p.IsOpen && LobbyPopup.Top == p && LobbyScreen.Current != null, message =>
                    {
                        if (!p.IsOpen) return;
                        if (message == null) { p.Close(); return; }
                        open.SetText("다시 열기");
                        open.SetEnabled(true);
                        Notify(message);
                    });
                });
                open.Rt.name = "OpenTapjoy";
                open.Rt.AtTop(64, 236, 146, 46);
            });
            popup.Live = false;
        }

        public static bool MailVisible => Outgame.P.OfferwallMail > 0 ||
            (Offerwall.Available && !string.IsNullOrEmpty(Outgame.P.OfferwallUser));

        public static void Mail(LobbyPopup p, float y)
        {
            long amount = Outgame.P.OfferwallMail;
            var title = LK.Txt(p.Body, "특별 의뢰", 13, LK.Brown, TextAnchor.MiddleLeft);
            title.rectTransform.At(20, y, 160, 21);
            var note = LK.Txt(p.Body, amount > 0 ? $"보석 {amount:N0}개" : "도착한 보상이 없어요", 11, LK.BrownSoft, TextAnchor.MiddleLeft);
            note.rectTransform.At(20, y + 21, 160, 18);
            var b = UIK.Button(p.Body, amount > 0 ? "보석 받기" : "보상 확인", Pal.Green, Pal.GreenDark, 13, () =>
            {
                if (Outgame.P.OfferwallMail <= 0) { Offerwall.CheckMail(Notify); return; }
                long paid = Outgame.ClaimOfferwallMail();
                if (paid <= 0) { Notify("보유 한도와 저장 상태를 확인해 주세요."); return; }
                p.Close();
                GameRoot.I.Toast($"특별 의뢰 보석 +{paid:N0}", icon: SpriteLib.Icon("Gem"));
            });
            b.Rt.name = "OfferwallMail";
            b.Rt.AtRight(18, y + 20, 112, 40);
        }
    }
}
