using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    public partial class InGameScreen
    {
        void ReturnToLobby(LobbyScreen.Tab tab = LobbyScreen.Tab.Adventure)
        {
            var game = GameRoot.I;
            game.Travel(Stage, true, () =>
            {
                game.ShowLobby();
                if (tab != LobbyScreen.Tab.Adventure && game.Current is LobbyScreen lobby) lobby.ShowTab(tab);
            });
        }

        void ShowLoss()
        {
            var r = RC.Result;
            var st = Settlement;
            Sound.Play("Defeat");
            Sound.Bgm(null);
            bool chest = Outgame.ChestReady(Stage);
            bool ad = Outgame.CanDoubleRunRewards(st);
            float h = 472f + (ad ? 56f : 0f) + (chest ? 56f : 0f);
            var anchor = UIK.Node("Bottom", _result).AtBottom(0f, 12f, 330f, h);
            anchor.localScale = Vector3.one * Mathf.Min(1f, (GameRoot.I.CanvasHeight - 24f) / (h + 26f));
            var panel = UIK.Panel(anchor, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.Fill();
            var body = panel.transform;
            var rib = UIK.Ribbon(anchor, r.GaveUp ? "모험 종료" : "패배", Pal.Gray, Pal.GrayDark, 220f);
            rib.AtTop(0f, -22f, 220f, 46f);
            UIK.SlideIn(rib, Vector2.up * 12f, 0.22f);
            UIK.Label(body, $"{DB.Text(Stage.NameKey)} · {RC.S.Day}일차", 12, Pal.InkSoft).rectTransform.TopBand(30f, 18f);
            var hero = UIK.Pic(body, SpriteLib.Portrait(RC.S.HeroDef.Key));
            hero.rectTransform.At(32f, 44f, 64f, 64f);
            PrimeTween.Tween.UIAnchoredPosition(hero.rectTransform, hero.rectTransform.anchoredPosition + Vector2.up * 10f,
                hero.rectTransform.anchoredPosition, 0.45f, PrimeTween.Ease.OutBounce, useUnscaledTime: true);
            var days = UIK.Label(body, "", 20, Pal.Ink);
            days.rectTransform.At(100f, 50f, 184f, 28f);
            UIFx.CountUp(days, 0, r.SurvivedDays, d => $"{d}일 생존 / {RC.S.TotalDays}일", .45f, .14f);
            int bars = Mathf.Min(10, RC.S.TotalDays);
            for (int i = 0; i < bars; i++)
            {
                float width = 180f / bars;
                bool done = (i + 1) * RC.S.TotalDays <= r.SurvivedDays * bars;
                var tick = UIK.Box(body, Pal.Hex("d5c6a2"), 3f, "DayStep");
                tick.rectTransform.At(104f + width * i, 82f, width - 2f, 7f);
                if (!done) continue;
                if (!ForgeUi.Enabled) { tick.color = Pal.Green; continue; }
                // 생존 숫자와 같은 OutCubic 곡선의 각 칸 도달 시점을 구한다.
                int day = Mathf.CeilToInt((i + 1f) * RC.S.TotalDays / bars);
                float t = (day - .5f) / r.SurvivedDays;
                float delay = .14f + .45f * (1f - Mathf.Pow(1f - t, 1f / 3f));
                PrimeTween.Tween.Color(tick, Pal.Green, .09f, startDelay: delay, useUnscaledTime: true);
                var light = UIK.Box(tick.transform, Pal.Hex("fff7a0"), 3f);
                light.rectTransform.Fill();
                UIFx.Stamp(light.transform, 1.35f, .08f, delay);
                PrimeTween.Tween.Alpha(light, 0f, .17f, startDelay: delay + .04f, useUnscaledTime: true);
                if (day == r.SurvivedDays)
                    ForgeUi.Play(tick.transform, UiCue.Quill, 27f, delay: delay + .06f);
            }
            UIK.Label(body, $"늑대 {r.Kills}마리 처치", 12, Pal.InkSoft).rectTransform.At(100f, 94f, 184f, 20f);
            if (st.NewBest)
            {
                var seal = ResultSeal(body, "최고 기록!", Pal.Hex("e8a21a"), 76f);
                seal.At(26f, 100f, 76f, 22f);
                seal.localRotation = Quaternion.Euler(0f, 0f, 8f);
                ForgeUi.Play(seal, UiCue.Record, 121f, 65f, delay: .84f, behind: true);
                ForgeUi.Play(seal, UiCue.Great, 112f, 54f, delay: .83f, behind: true);
                UIFx.Stamp(seal, 1.7f, .2f, .66f, () => { Sound.Play("Coin", .8f); UIK.Shake(prt, 3f, .16f); });
            }
            string cause = r.GaveUp ? "모험을 마쳤어요" : r.Cause == Battle.BattleOutcome.HeroDead ? "영웅이 쓰러졌어요" :
                r.Cause == Battle.BattleOutcome.BossEscaped ? $"보스가 달아났어요 · 체력 {r.BossHealthPercent}%" : "제한 시간이 끝났어요";
            UIK.Label(body, cause, 13, Pal.Hex("ae4335")).rectTransform.TopBand(126f, 21f);
            UIK.Label(body, "이번 모험 보상", 14, Pal.Ink, TextAnchor.MiddleLeft).rectTransform.TopBand(154f, 22f, 16f, 16f);
            var paid = UIK.Label(body, st.LevelUp ? $"Lv.{Outgame.P.AccountLevel} 달성!" : "지급 완료", 11, Pal.InkSoft, TextAnchor.MiddleRight);
            paid.rectTransform.AtRight(16f, 165f, 104f, 22f);
            if (st.LevelUp)
                UIFx.Stamp(paid.rectTransform, 1.35f, .2f, .86f, () =>
                {
                    Sound.Play("LevelUp", .6f);
                    UIFx.Sparkle(paid.rectTransform, 6, 30f, 0f, size: 10f);
                });
            var box = UIK.Box(body, Pal.Hex("efd8ad"), 10f, "Rewards");
            box.rectTransform.TopBand(181f, 96f, 14f, 14f);
            void Rewards()
            {
                UIK.Clear(box.transform);
                var lines = Outgame.TotalRewards(st.Rewards);
                var keys = new[] { "AccountExp", "Gold", "Gem", "HeroScroll" };
                var titles = new[] { "경험치", "골드", "보석", "주문서" };
                for (int i = 0; i < keys.Length; i++)
                {
                    string key = keys[i];
                    long amount = i == 0 ? st.AccountExp : lines.Where(l => l.Key == key).Sum(l => l.Amount);
                    if (st.BonusPaid.TryGetValue(key, out long extra)) amount += extra;
                    var col = UIK.Node(key, box.transform).AtTop(71f * (i - 1.5f), 9f, 69f, 78f);
                    UIK.Icon(col, i == 0 ? "Star" : IconOf(key), 28f).rectTransform.AtTop(0f, 0f, 28f, 28f);
                    UIK.Label(col, "+" + UIK.Num(amount), 15, Pal.Ink).rectTransform.TopBand(31f, 21f);
                    if (lines.Any(l => l.Key == key && l.Deferred > 0)) titles[i] += " · 우편";
                    UIK.Label(col, titles[i], 11, Pal.InkSoft).rectTransform.TopBand(56f, 18f);
                    UIK.FadeUp(col, 10f, .2f, .12f + .07f * i);
                    if (extra > 0) RewardLight((RectTransform)col.GetChild(0), key, .22f + .07f * i);
                }
            }
            Rewards();
            float y = 286f;
            if (chest)
            {
                UIButton claim = null;
                claim = UIK.Button(body, "생존 상자 모두 받기", Pal.Orange, Pal.OrangeDark, 15, () =>
                {
                    var got = Outgame.ClaimReadyChests(Stage);
                    if (got.Count == 0) return;
                    claim.SetEnabled(false);
                    ForgeUi.Play(claim.Rt, UiCue.Chest, 95f, 80f, x: -116f);
                    // 보상 내역은 수령 버튼 자리에 둔다. 하단 로비 버튼을 가리지 않는다.
                    claim.Label.rectTransform.Fill(48f, 2f, 12f, 6f);
                    claim.Label.fontSize = 12;
                    claim.SetText((got.Any(l => l.Deferred > 0) ? "초과분 우편 보관  " : "수령 완료  ") + string.Join(" · ", got.Select(l => $"{DB.ItemName(l.Key)} +{UIK.Num(l.Amount)}")));
                    Sound.Play("Coin");
                });
                claim.Rt.AtTop(0f, y, 294f, 48f);
                UIK.Icon(claim.Face.transform, "Chest", 24f).rectTransform.At(17f, 8f, 24f, 24f);
                UIK.RevealActionAfter(claim.Rt, .54f);
                y += 56f;
            }
            if (ad)
            {
                bool limited = Outgame.TotalRewards(st.Rewards).Any(l => (l.Key == "Gold" || l.Key == "Gem") &&
                    (l.Amount == 0 || Outgame.RunBonusAmount(l) < l.Amount));
                UIButton bonus = null;
                bonus = UIK.Button(body, limited ? "광고 보고 추가 보상 받기" : "광고 보고 골드·보석 2배", Pal.Blue, Pal.BlueDark, 14, () =>
                {
                    if (!Outgame.CanDoubleRunRewards(st)) { bonus.SetEnabled(false); return; }
                    Ads.ShowRewarded("AD_DoubleReward", () =>
                    {
                        if (!Outgame.DoubleRunRewards(st) || box == null) return;
                        Sound.Play("Coin");
                        bonus.SetEnabled(false);
                        bonus.SetText("추가 보상 수령 완료");
                        Rewards();
                    }, msg => GameRoot.I.Toast(msg));
                });
                bonus.Rt.name = "DoubleReward";
                bonus.Rt.AtTop(0f, y, 294f, 48f);
                var play = UIK.Icon(bonus.Face.transform, "Play", 18f);
                play.rectTransform.At(14f, 11f, 18f, 18f);
                GameRoot.I.FreeRewardLabel(bonus, limited ? "무료 추가 보상 받기" : "무료로 골드·보석 2배", play);
                UIK.RevealActionAfter(bonus.Rt, .54f);
            }
            UIK.Label(body, "다음 도전 준비", 13, Pal.Ink).rectTransform.TopBand(h - 179f, 24f);
            void Shortcut(string label, LobbyScreen.Tab tab, float x)
            {
                var btn = UIK.Button(body, label, Pal.Cream, Pal.CardCreamLine, 14, () => ReturnToLobby(tab));
                btn.Rt.AtBottom(x, 88f, 143f, 48f);
                btn.Label.color = Pal.Ink;
                btn.Label.GetComponent<UnityEngine.UI.Outline>().enabled = false;
                btn.Label.rectTransform.Fill(26f, 2f, 16f, 6f);
                UIK.Icon(btn.Face.transform, "Tab" + tab, 23f).rectTransform.At(8f, 9f, 23f, 23f);
                var arrow = UIK.Icon(btn.Face.transform, "ArrowDown", 13f);
                arrow.rectTransform.AtRight(13f, 21f, 13f, 13f);
                arrow.rectTransform.pivot = Vector2.one * .5f;
                arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                UIK.RevealActionAfter(btn.Rt, .54f);
            }
            Shortcut("영웅 강화", LobbyScreen.Tab.Hero, -76f);
            Shortcut("램 편성", LobbyScreen.Tab.Minion, 76f);
            var lobby = UIK.Button(body, "로비로 가기", Pal.Green, Pal.GreenDark, 20, () => ReturnToLobby());
            lobby.Rt.AtBottom(0f, 12f, 298f, 60f);
            lobby.Label.rectTransform.Fill(32f, 2f, 4f, 6f);
            UIK.Icon(lobby.Face.transform, "TabAdventure", 32f).rectTransform.At(52f, 10f, 32f, 32f);
            UIK.RevealActionAfter(lobby.Rt, .54f);
            UIK.Pop(prt, .86f);
        }
    }
}
