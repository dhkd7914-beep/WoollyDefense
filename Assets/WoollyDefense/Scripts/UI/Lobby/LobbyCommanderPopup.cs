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
    /// 지휘관 정보 (v0.8 — 이전 프로젝트 '계정 레벨' 명세). 계정 = 지휘관.
    /// 늑대를 처치하면 지휘관 경험치 (스테이지 클리어 여부와 상관없이), 레벨마다 지휘관 효과를 자동으로 받는다.
    /// · 경험치 막대는 누적 (다음 레벨 누적 / 보유 누적), 최대 레벨이면 가득 찬 상태
    /// · 목록: 레벨 조건 + 효과, 활성 (노랑) / 잠김 (자물쇠). 마지막으로 받은 효과가 가운데, 1개 이하면 맨 위, 전부 받으면 맨 아래
    /// · 전투 정산 뒤 로비에 오면 레벨업 연출 (ShowLevelUp) — 새로 받은 효과를 알려 준다.
    /// </summary>
    public static class LobbyCommanderPopup
    {
        const float RowH = 32f, RowGap = 4f;

        public static LobbyPopup Show()
        {
            return LobbyPopup.Show("지휘관 정보", 336f, 600f, Build);
        }

        static void Build(LobbyPopup p)
        {
            var body = p.Body;
            int lv = Outgame.P.AccountLevel, max = Outgame.MaxAccountLevel;
            bool maxed = lv >= max;

            // ---- 지휘관 · 경험치
            var top = UIK.Panel(body, Pal.Hex("efe0c4"), Pal.Hex("c9b28c"), 12f, 2f, "Profile");
            LK.Outer(top).At(12f, 30f, 312f, 82f);
            var hero = Outgame.CurrentHero;
            LK.Avatar(top.transform, hero.Key, 64f, Pal.Hex("e9dcff"), Pal.Outline).At(8f, 8f, 64f, 64f);
            LK.Txt(top.transform, "<b>지휘관</b>", 15, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(82f, 8f, 140f, 22f);
            var badge = UIK.Box(top.transform, Pal.Hex("ffd84a"), 8f, "Lv");
            badge.rectTransform.At(82f, 36f, 48f, 30f);
            LK.Txt(badge.transform, "<b>" + lv + "</b>", 18, LK.Brown, TextAnchor.MiddleCenter).rectTransform.Fill();
            int cur = Outgame.P.AccountExp;
            int next = maxed ? Outgame.AccountExpForLevel(max) : Outgame.AccountExpForLevel(lv + 1);
            int from = Outgame.AccountExpForLevel(lv);
            float frac = maxed ? 1f : (float)(cur - from) / Mathf.Max(1, next - from);
            LK.Bar(top.transform, frac, Pal.Hex("a8e05f"), Pal.Hex("2b2420"), 18f).At(136f, 40f, 166f, 22f);
            var et = LK.Txt(top.transform, maxed ? $"{LK.Num(cur)} (MAX)" : $"{LK.Num(cur)} / {LK.Num(next)}", 10.5f, Color.white, TextAnchor.MiddleCenter, true);
            et.rectTransform.At(136f, 40f, 166f, 22f);
            var kill = LK.Txt(top.transform, $"늑대 처치 +{DB.RuleInt("AccountExpPerKill", 1)} · 정예 +{DB.RuleInt("AccountExpPerEliteKill", 3)} · 보스 +{DB.RuleInt("AccountExpPerBossKill", 30)}",
                9f, LK.BrownSoft, TextAnchor.MiddleLeft);
            kill.rectTransform.At(136f, 64f, 170f, 14f);
            kill.OneLine();

            // ---- 받은 효과 합계
            var totals = Outgame.AccountRewardTotals(lv).Select(t => Outgame.AccountRewardText(new AccountLevelExpRow { RewardStat = t.stat, RewardApply = t.apply, RewardValue = (int)t.value })).ToList();
            var sum = LK.Txt(body, totals.Count == 0 ? "아직 받은 지휘관 효과가 없습니다" : "받은 효과  " + string.Join(" · ", totals), 10f, LK.Brown, TextAnchor.MiddleLeft);
            sum.rectTransform.At(16f, 116f, 304f, 30f);

            // ---- 레벨 목록
            var holder = UIK.Node("Levels", body);
            holder.Fill(12f, 150f, 12f, 58f);
            UIK.Box(holder, Pal.Hex("5a4130"), 10f, "Bg").rectTransform.Fill();
            var content = UIK.VScroll(holder, out var sr, RowGap, new RectOffset(6, 6, 6, 6));
            LK.RT(sr).Fill();
            for (int L = 2; L <= max; L++)
            {
                var r = Outgame.AccountRow(L);
                bool active = L <= lv;
                var row = LK.Row(content, RowH, "Lv" + L);
                UIK.Box(row, active ? Pal.Hex("ffd84a") : Pal.Hex("9a7a5c"), 7f, "Face").rectTransform.Fill();
                var lb = UIK.Box(row, active ? Pal.Hex("fff3b0") : Pal.Hex("6e5440"), 6f, "LvBox");
                lb.rectTransform.At(3f, 3f, 40f, RowH - 6f);
                LK.Txt(lb.transform, "<b>" + L + "</b>", 13f, active ? LK.Brown : Color.white, TextAnchor.MiddleCenter, !active).rectTransform.Fill();
                var t = LK.Txt(row, Outgame.AccountRewardText(r), 12f, active ? LK.Brown : Pal.Hex("f2e6d6"), TextAnchor.MiddleRight, !active);
                t.rectTransform.Fill(50f, 0f, active ? 10f : 28f, 0f);
                t.OneLine();
                if (!active) UIK.Icon(row, "Lock", 15f).rectTransform.AtAnchor(1f, 0.5f, -14f, 0f, 15f, 15f);
            }
            int activeCount = lv - 1, total = max - 1;
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            float contentH = content.rect.height;
            float listH = holder.rect.height;
            float pos = 1f;
            if (activeCount >= total) pos = 0f;
            else if (activeCount > 1 && contentH > listH)
            {
                float center = 6f + (activeCount - 1) * (RowH + RowGap) + RowH * 0.5f;
                pos = 1f - Mathf.Clamp01((center - listH * 0.5f) / (contentH - listH));
            }
            sr.verticalNormalizedPosition = pos;

            var foot = LK.Txt(body, "지휘관 레벨이 오르면 위 효과가 모든 모험에 자동으로 더해집니다.", 10.5f, LK.Brown, TextAnchor.MiddleCenter);
            foot.rectTransform.AtBottom(0f, 14f, 300f, 34f);
        }

        /// <summary>정산 뒤 로비에서 — 지휘관 레벨 업 연출 + 새로 받은 효과.</summary>
        public static LobbyPopup ShowLevelUp(int fromLevel, int toLevel)
        {
            int gained = Mathf.Max(0, toLevel - fromLevel);
            int shown = Mathf.Min(gained, 5);
            float h = 214f + shown * 30f + (gained > shown ? 20f : 0f);
            var p = LobbyPopup.Show("지휘관 레벨 업!", 300f, h, pp =>
            {
                var b = pp.Body;
                var glow = UIK.Pic(b, SpriteLib.Fx("Glow"));
                glow.color = new Color(1f, 0.85f, 0.3f, 0.45f);
                glow.raycastTarget = false;
                glow.rectTransform.AtTop(62f, 28f, 120f, 76f);
                var big = LK.Txt(b, $"<b>Lv.{fromLevel}  →  <size=30>Lv.{toLevel}</size></b>", 20, LK.Brown, TextAnchor.MiddleCenter);
                big.rectTransform.AtTop(0f, 40f, 260f, 48f);
                UIK.Pop(big.rectTransform, 1.5f, 0.35f);
                ForgeUi.Play(big.transform, UiCue.Level, 158f, 100f, delay: .1f);
                LK.Txt(b, "새로운 지휘관 효과", 11, LK.BrownSoft).rectTransform.AtTop(0f, 92f, 260f, 18f);
                for (int i = 0; i < shown; i++)
                {
                    int L = fromLevel + 1 + i;
                    var row = UIK.Box(b, Pal.Hex("ffd84a"), 7f, "New" + L);
                    row.rectTransform.AtTop(0f, 114f + i * 30f, 260f, 26f);
                    LK.Txt(row.transform, $"<b>Lv.{L}</b>", 11, LK.Brown, TextAnchor.MiddleLeft).rectTransform.Fill(10f, 0f, 0f, 0f);
                    LK.Txt(row.transform, Outgame.AccountRewardText(Outgame.AccountRow(L)), 11.5f, LK.Brown, TextAnchor.MiddleRight).rectTransform.Fill(60f, 0f, 10f, 0f);
                    UIK.Pop(row.rectTransform, 0.85f, 0.2f + i * 0.06f);
                }
                if (gained > shown)
                    LK.Txt(b, $"외 {gained - shown}개 — 지휘관 정보에서 볼 수 있어요", 10, LK.BrownSoft).rectTransform.AtTop(0f, 116f + shown * 30f, 260f, 16f);
                var ok = UIK.Button(b, "확인", Pal.Green, Pal.GreenDark, 16, pp.Close);
                ok.Rt.AtBottom(-64f, 12f, 116f, 44f);
                var more = UIK.Button(b, "지휘관 정보", Pal.Blue, Pal.BlueDark, 13, () => { pp.Close(); Show(); });
                more.Rt.AtBottom(64f, 12f, 116f, 44f);
            }, Pal.Gold, Pal.GoldDark, dimClose: false);
            p.Live = false;
            p.OnBack = p.Close;   // 뒤로 가기 = 확인 (본 것은 이미 저장됨)
            Sound.Play("Great");
            return p;
        }
    }
}
