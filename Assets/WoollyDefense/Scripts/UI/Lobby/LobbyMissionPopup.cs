using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 미션 팝업 (v0.6 BM · Shop.xlsx Mission) — 일일 · 주간 · 업적 탭, 진행 막대, 받기 · 모두 받기.
    /// 보석을 넉넉히 주는 주요 통로라 모험 탭 왼쪽 위 버튼과 탭 빨간 점으로 알린다.
    /// </summary>
    public static class LobbyMissionPopup
    {
        static string _tab = Outgame.Daily;
        static readonly string[] Tabs = { Outgame.Daily, Outgame.Weekly, Outgame.Achievement };
        static readonly string[] TabNames = { "일일", "주간", "업적" };

        public static void Show(string tab = null)
        {
            if (tab != null) _tab = tab;
            LobbyPopup.Show("미션", 336f, float.PositiveInfinity, Build, heightMargin: 90f);
        }

        static void Build(LobbyPopup p)
        {
            // 탭
            for (int i = 0; i < Tabs.Length; i++)
            {
                string t = Tabs[i];
                bool sel = t == _tab;
                var b = UIK.Button(p.Body, TabNames[i], sel ? Pal.Orange : Pal.Hex("cdbb9c"), sel ? Pal.OrangeDark : Pal.Hex("9b8a6e"), 14, () => { _tab = t; p.Rebuild(); }, 10f);
                b.Rt.name = "MissionTab_" + t;
                b.Rt.AtTop((i - 1) * 100f, 30f, 94f, 34f);
                if (Outgame.AnyMissionClaimable(t)) LK.Dot(b.Rt, -4f, -4f);
            }
            // 초기화까지 — 열어 둔 동안 1초마다 갱신 (자정이 지나면 로비가 Commit → 이 팝업도 다시 만든다)
            var rt = LK.Txt(p.Body, ResetText(), 10, LK.BrownSoft);
            rt.rectTransform.TopBand(68f, 14f, 10f, 10f);
            p.OnTick = () => { if (rt != null) rt.text = ResetText(); };

            var view = UIK.Node("List", p.Body);
            view.Fill(10f, 86f, 10f, 64f);
            var content = UIK.VScroll(view, out var sr, 6f, new RectOffset(0, 0, 0, 6));
            LK.RT(sr).Fill();
            // 받을 수 있는 것 → 진행 중 → 받은 것 순
            var list = Outgame.MissionsOf(_tab)
                .OrderBy(m => Outgame.CanClaimMission(m) ? 0 : Outgame.MissionClaimed(m) ? 2 : 1).ThenBy(m => m.Order).ToList();
            // 이 목록에서 마지막으로 찍힌 도장이 끝날 때 한 번만 정렬한다.
            int revision = 0;

            var all = UIK.Button(p.Body, "모두 받기", Pal.Green, Pal.GreenDark, 15, () =>
            {
                var got = Outgame.ClaimMissionRewards(_tab);
                if (got.Count == 0) return;
                if (!got.Any(r => r.Key == "Gold" || r.Key == "Gem")) Sound.Play("Coin");
                LK.ShowRewards("미션 보상", got);
            });
            all.Rt.name = "MissionClaimAll";
            all.Rt.AtBottom(-72f, 12f, 132f, 44f);
            all.SetEnabled(Outgame.AnyMissionClaimable(_tab));
            all.Breathe();
            foreach (var m in list) Row(content, m, p, () =>
            {
                int ticket = ++revision;
                UIK.After(ClaimHold, () =>
                {
                    if (ticket == revision && p.IsOpen && view != null && view.gameObject.activeInHierarchy)
                        p.Rebuild();
                });
                all.SetEnabled(Outgame.AnyMissionClaimable(_tab));
            });
            var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 15, p.Close);
            close.Rt.AtBottom(72f, 12f, 132f, 44f);
        }

        static string ResetText()
        {
            var left = Outgame.MissionResetIn(_tab);
            if (_tab == Outgame.Daily) return "초기화까지 " + (left.Days > 0 ? left.Days + "일 " : "") + $"{left.Hours:00}:{left.Minutes:00}";
            if (_tab == Outgame.Weekly) return $"초기화까지 {left.Days}일 {left.Hours}시간 (월요일 0시)";
            return "한 번만 받는 보상";
        }

        // 연출 제안값. 도장과 빛이 끝난 다음 정렬한다.
        const float ClaimImpact = 0.16f, ClaimHold = 0.45f;

        static void StampClaim(Transform parent)
        {
            var slot = UIK.Node("ClaimSlot", parent);
            slot.AtRight(8f, 31f, 82f, 34f);
            UIK.Group(slot).blocksRaycasts = false;
            var seal = UIK.Panel(slot, Pal.Hex("edffdf"), Pal.GreenDark, 9f, 2f, "ClaimStamp");
            var core = LK.Outer(seal);
            core.AtCenter(0f, 0f, 66f, 28f);
            core.localRotation = Quaternion.Euler(0f, 0f, 6f);
            LK.Txt(seal.transform, "완료", 14, Pal.GreenDark).rectTransform.Fill();
            UIFx.Stamp(core, 1.55f, ClaimImpact);
            UIFx.Burst(core, Pal.Gold, 74f, 0.22f, ClaimImpact);
            ForgeUi.Play(slot, UiCue.Claim, 108f, 73f, delay: ClaimImpact, behind: true);
        }

        static void Row(RectTransform content, MissionRow m, LobbyPopup popup, System.Action stamped)
        {
            long cur = Outgame.MissionProgress(m);
            bool claimed = Outgame.MissionClaimed(m), can = !claimed && cur >= m.Target;
            var row = LK.Row(content, 62f, "Mission_" + m.Key);
            var fill = UIK.Panel(row, claimed ? Pal.Hex("e6dccb") : can ? Pal.Hex("fff3c4") : Pal.Hex("f6ead4"),
                can ? Pal.GoldDark : Pal.Hex("b39b78"), 10f, 2f, "Card");
            LK.Outer(fill).Fill();
            var f = fill.transform;

            // 보상
            var ic = UIK.Pic(f, LK.ItemSprite(m.RewardKey), "Reward");
            ic.rectTransform.At(8f, 8f, 30f, 30f);
            var amt = LK.Txt(f, "x" + LK.Num(m.RewardValue), 10, LK.Brown);
            amt.rectTransform.At(2f, 38f, 42f, 14f);
            amt.OneLine();

            string name = Ads.FreeRewards && m.Counter == "WatchAd" ? $"무료 보너스 {m.Target}번 받기" : DB.Text(m.NameKey, m.Key);
            var nm = LK.Txt(f, name, 12, claimed ? LK.BrownSoft : LK.Brown, TextAnchor.MiddleLeft);
            nm.rectTransform.At(50f, 6f, 180f, 18f);
            nm.OneLine();
            long shown = System.Math.Min(cur, m.Target);
            LK.Bar(f, (float)shown / Mathf.Max(1, m.Target), can || claimed ? Pal.Green : Pal.Gold, Pal.Hex("3a2f28"), 9f).At(50f, 30f, 150f, 11f);
            var pr = LK.Txt(f, $"{LK.Num(shown)} / {LK.Num(m.Target)}", 9.5f, LK.BrownSoft, TextAnchor.MiddleLeft);
            pr.rectTransform.At(50f, 42f, 150f, 14f);

            UIButton b = null;
            if (claimed)
            {
                b = UIK.Button(f, "완료", Pal.Gray, Pal.GrayDark, 13, null, 10f);
                b.SetEnabled(false);
            }
            else if (can)
            {
                b = UIK.Button(f, "받기", Pal.Green, Pal.GreenDark, 14, () =>
                {
                    if (!popup.IsOpen || !content.gameObject.activeInHierarchy || !b.Btn.interactable) return;
                    // Commit은 즉시 실행하되 이번 변경 통지에서 미션 창만 재생성하지 않는다.
                    bool live = popup.Live;
                    popup.Live = false;
                    RewardLine reward;
                    try { if (!Outgame.ClaimMission(m, out reward)) return; }
                    finally { popup.Live = live; }
                    b.SetEnabled(false);
                    b.Rt.gameObject.SetActive(false);
                    stamped();
                    StampClaim(f);
                    if (m.RewardKey != "Gold" && m.RewardKey != "Gem") Sound.Play("Coin");
                    if (reward.Deferred > 0) LK.ShowRewards("미션 보상", new[] { reward });
                    else GameRoot.I.Toast($"{LK.ItemName(reward.Key)} +{LK.Num(reward.Amount)}", icon: LK.ItemSprite(reward.Key));
                }, 10f);
                b.Breathe(0.06f);
            }
            else
            {
                b = UIK.Button(f, "진행 중", Pal.Hex("cdbb9c"), Pal.Hex("9b8a6e"), 12, null, 10f);
                b.SetEnabled(false);
            }
            b.Rt.name = "Claim_" + m.Key;
            b.Rt.AtRight(8f, 31f, 82f, 34f);
        }
    }
}
