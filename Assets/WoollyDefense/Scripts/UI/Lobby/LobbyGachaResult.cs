using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 뽑기 결과 (UI 기획서 p.29) — 5 × 2 그리드, 카드가 0.1초 간격으로 한 장씩 뒤집힘,
    /// 전설 이상은 멈춤 + 빛, NEW 배지, 미니언 카드는 초록 카드 + 타입 초상. 화면을 누르면 나머지를 한 번에 연다.
    /// </summary>
    public static class LobbyGachaResult
    {
        class Slot
        {
            public RectTransform Root, Back, Front, Label, Glow;
            public bool Big;
            public EquipGrade Grade;
            public bool Recruit;
        }

        class State
        {
            public bool Skip;
            public System.Action ShowMeter;
            /// <summary>카드를 다 열어 확인 버튼이 나온 뒤.</summary>
            public bool Done;
        }

        /// <summary>떠 있는 결과 화면 (뒤로 가기용 — 한 번에 하나만 뜬다).</summary>
        static RectTransform _root;
        static State _state;

        /// <summary>
        /// 뒤로 가기 (LobbyScreen.HandleBack) — 결과 화면이 떠 있고 aboveIndex (맨 위 LobbyPopup 의 순서) 보다 위에 있으면
        /// 카드가 뒤집히는 중에는 나머지를 한 번에 열고, 다 열렸으면 '확인'처럼 닫는다. 처리했으면 true.
        /// </summary>
        public static bool Back(int aboveIndex)
        {
            if (_root == null || _state == null || !_root.gameObject.activeSelf) return false;
            if (_root.GetSiblingIndex() < aboveIndex) return false;
            if (!_state.Done) _state.Skip = true;
            else
            {
                LK.Kill(_root);
                _root = null;
                _state = null;
            }
            return true;
        }

        public static void Show(GachaProductRow prod, List<GachaItem> items)
        {
            // 이전 결과가 남아 있으면 닫는다 (다시 뽑기를 바로 이어 누를 때 옛 버튼이 비쳐 보이던 문제 · 2026-12-10)
            if (_root != null) LK.Kill(_root);
            var root = UIK.Node("GachaResult", GameRoot.I.PopupLayer);
            root.Fill();
            var st = new State();
            _root = root;
            _state = st;
            // 불투명 — 선형 색 공간이라 알파 0.95 로도 뒤 상점 글자가 25% 밝기로 비쳐 결과 글자와 겹쳤다 (2026-12-10)
            var dim = UIK.Box(root, new Color(0.09f, 0.06f, 0.04f, 1f), 0f, "Dim");
            dim.rectTransform.Fill();
            dim.raycastTarget = true;
            UIK.Hit(dim.rectTransform, () => st.Skip = true, false);
            // 테두리가 딱딱한 원 대신 흐릿한 빛 (화면 전체를 덮는 노란 원처럼 보이던 문제)
            var glow = UIK.Box(root, new Color(1f, 0.8f, 0.4f, 0.22f), 0f, "Glow");
            glow.sprite = SpriteLib.Fx("Glow");
            glow.rectTransform.AtCenter(0f, 110f, 470f, 470f);

            DB.GachaGroups.TryGetValue(prod.GachaGroup, out var g);
            string title = Ads.FreeRewards && prod.CostType == "AD" ? "무료 장비 상자" : DB.Text(prod.ProductNameKey);
            var rib = UIK.Ribbon(root, title, Pal.Gold, Pal.GoldDark, 236f, 44f);
            rib.anchoredPosition = new Vector2(0f, 248f);
            UIK.Pop(rib, 0.7f, 0.25f);

            int n = items.Count;
            bool single = n == 1;
            int rows = Mathf.Max(1, (n + 4) / 5);
            var slots = new List<Slot>();
            for (int i = 0; i < n; i++)
            {
                float size = single ? 86f : 56f;
                float x = single ? 0f : ((i % 5) - 2) * 64f;
                float y = single ? 130f : 170f - (i / 5) * 94f;
                slots.Add(MakeSlot(root, items[i], x, y, size));
            }

            // 요약 · 버튼 (다 열린 뒤에 보임)
            float bottom = single ? 130f - 43f - 24f : 170f - (rows - 1) * 94f - 28f - 22f;
            var after = UIK.Node("After", root);
            after.Fill();
            var inner = UIK.Node("Inner", after);
            inner.Fill();

            var best = items.Where(it => !it.IsCard).OrderByDescending(it => GradeUtil.Parse(it.Grade)).FirstOrDefault();
            string highlight = $"신규 {items.Count(it => it.IsNew)}개" + (best == null ? "" : $" · 최고 {GradeUtil.Ko(GradeUtil.Parse(best.Grade))}");
            LK.Txt(inner, highlight, 12, Pal.Gold).rectTransform.AtCenter(0f, bottom - (g != null && g.PityCount > 0 ? 65f : 62f), 330f, 18f);
            var sum = LK.Txt(inner, Summary(items), 13, Color.white, TextAnchor.MiddleCenter, true);
            sum.rectTransform.AtCenter(0f, bottom - 18f, 330f, 20f);
            sum.OneLine();
            if (g != null && g.PityCount > 0)
            {
                var pg = GradeUtil.Parse(g.PityGrade);
                bool hit = items.Any(it => !it.IsCard && GradeUtil.Parse(it.Grade) >= pg);
                int current = Outgame.Pity(g.GroupKey);
                int credited = DB.RuleInt("GachaCardCountsPity", 1) != 0 ? n : items.Count(it => !it.IsCard);
                int start = hit ? 0 : Mathf.Max(0, current - credited);
                string pity = $"{GradeUtil.Ko(pg)} 이상 확정까지 {current} / {g.PityCount}" + (hit ? " (달성)" : "");
                var label = LK.Txt(inner, pity, 11, Pal.Hex("ffe9bb"));
                label.rectTransform.AtCenter(0f, bottom - 36f, 330f, 16f);
                var track = UIK.Box(inner, Pal.Hex("63503c"), 3f, "PityTrack");
                track.rectTransform.AtCenter(0f, bottom - 49f, 172f, 6f);
                var bar = UIK.Box(track.transform, Pal.Hex("ffbc42"), 3f, "PityFill");
                bar.rectTransform.Fill();
                bar.rectTransform.anchorMax = new Vector2(Mathf.Clamp01((float)start / g.PityCount), 1f);
                st.ShowMeter = () =>
                {
                    float goal = Mathf.Clamp01((float)current / g.PityCount);
                    if (!ForgeUi.Enabled) { bar.rectTransform.anchorMax = new Vector2(goal, 1f); return; }
                    if (hit) ForgeUi.Play(track.transform, UiCue.Record, 179f, 28f, behind: true);
                    PrimeTween.Tween.Custom(bar.rectTransform, bar.rectTransform.anchorMax.x, goal, .48f,
                        (rt, k) => rt.anchorMax = new Vector2(k, 1f), PrimeTween.Ease.OutCubic, useUnscaledTime: true);
                    if (current > start)
                        ForgeUi.Play(track.transform, UiCue.Quill, 26f, x: (goal - .5f) * 172f, delay: .23f);
                    if (goal >= .9f || g.PityCount - current == 1)
                    {
                        label.color = Pal.Hex("ffd452");
                        UIK.Breathe(track.transform, .04f, .46f);
                        PrimeTween.Tween.Color(bar, Pal.Hex("fffbb1"), .45f, cycles: -1,
                            cycleMode: PrimeTween.CycleMode.Yoyo, useUnscaledTime: true);
                    }
                };
            }

            var duplicates = items.Where(it => !it.IsNew && LK.IsPortraitKey(it.Key))
                .GroupBy(it => it.Key).ToList();
            float byy = bottom - 104f;
            if (duplicates.Count > 0)
            {
                var lines = new List<string>();
                foreach (var group in duplicates)
                {
                    string unit = LK.PortraitUnit(group.Key);
                    if (group.Key.StartsWith("HeroShard_"))
                    {
                        var next = Outgame.NextAwaken(Outgame.GetHero(unit));
                        string progress = next == null ? "최대 초월" : $"초월 {Outgame.Count(group.Key)}/{next.MaterialsValue}";
                        lines.Add($"{DB.UnitName(unit)} 조각 +{group.Sum(it => it.Amount)} · {progress}");
                        continue;
                    }
                    if (DB.MinionTypeOf(unit) == null) continue;
                    long owned = Outgame.Count(group.Key);
                    long need = Outgame.MinionLevelCost(unit).FirstOrDefault(x => x.key == group.Key).n;
                    lines.Add($"{DB.UnitName(unit)} +{group.Sum(it => it.Amount)} · " + (need > 0 ? $"{owned}/{need}" : "최고 레벨"));
                }
                if (lines.Count > 0)
                {
                    var area = UIK.Box(inner, Pal.Hex("554735"), 6f).rectTransform;
                    // 줄 수에 맞춘 높이 (1줄인데 60 높이 상자가 비어 보이던 문제 · 2026-12-10) — 3줄 넘으면 스크롤
                    float areaH = Mathf.Min(60f, lines.Count * 18f + 6f);
                    area.AtCenter(0f, byy + 26f - areaH * 0.5f, 296f, areaH);
                    var list = UIK.VScroll(area, out var scroll, 1f, new RectOffset(6, 6, 2, 2));
                    scroll.GetComponent<RectTransform>().Fill();
                    foreach (var line in lines) UIK.Layout(LK.Txt(list, line, 12, Color.white), 18f);
                    byy -= areaH + 13f;
                    var ready = duplicates.Select(gp => Outgame.CardUnit(gp.Key)).Where(k => k != null).FirstOrDefault(Outgame.CanLevelUpMinion);
                    if (ready != null)
                        UIK.Button(inner, "레벨업 보기", Pal.Green, Pal.GreenDark, 13, () => { LK.Kill(root); if (GameRoot.I.Current is LobbyScreen lobby) LobbyLamPopup.Show(ready, lobby.ChooseMinionSlot); }).Rt.AtCenter(0f, byy - 49f, 156f, 36f);
                }
            }
            var ok = UIK.Button(inner, "확인", Pal.Green, Pal.GreenDark, 19, () => LK.Kill(root));
            ok.Rt.AtCenter(-74f, byy, 134f, 52f);

            bool can = Outgame.CanPull(prod, out var pay);
            string again = prod.CostType == "AD" ? "다시 (광고)" : $"다시 {prod.PullCount}회";
            Sprite icon;
            string cost;
            if (prod.CostType == "AD")
            {
                icon = Ads.FreeRewards ? null : SpriteLib.Icon("Play");
                cost = prod.LimitCount > 0 ? $"남은 {System.Math.Max(0, prod.LimitCount - Outgame.DailyCount(prod.Key))}/{prod.LimitCount}" : "무료";
            }
            else if (!string.IsNullOrEmpty(prod.SubCostKey) && pay == prod.SubCostKey)
            {
                icon = SpriteLib.Icon("Key");
                cost = "x" + prod.SubCostValue;
            }
            else
            {
                icon = LK.ItemSprite(prod.CostKey);
                cost = LK.Num(prod.CostValue);
            }
            var re = LK.TwoLineButton(inner, again, icon, cost, Pal.Gold, Pal.GoldDark, () =>
            {
                LK.Kill(root);
                LobbyShopPage.DoPull(prod);
            }, 14f);
            re.Rt.AtCenter(74f, byy, 134f, 52f);
            re.SetEnabled(can || pay == "Gem" && Offerwall.Available);
            if (prod.CostType == "AD") GameRoot.I.FreeRewardLabel(re, "다시 무료 뽑기");

            after.gameObject.SetActive(false);
            var skip = UIK.Button(root, "한 번에 열기", Pal.Blue, Pal.BlueDark, 14, () => st.Skip = true);
            skip.Rt.AtCenter(0f, byy, 146f, 46f);
            UIK.Run(Reveal(slots, after, st, skip));
        }

        static string Summary(List<GachaItem> items)
        {
            if (items.Any(it => it.Deferred > 0)) return LK.MailNotice;
            var parts = new List<string>();
            for (var gr = EquipGrade.Mythic; gr >= EquipGrade.Common; gr--)
            {
                var g = gr;
                int c = items.Count(it => !it.IsCard && GradeUtil.Parse(it.Grade) == g);
                if (c > 0) parts.Add(LK.C($"{GradeUtil.Ko(g)} {c}", Color.Lerp(Pal.Grade(g), Color.white, 0.35f)));
            }
            int cards = items.Count(it => it.IsCard);
            if (cards > 0) parts.Add(LK.C($"미니언 카드 {cards}", LK.GreenLight));
            return string.Join(" · ", parts);
        }

        static Slot MakeSlot(RectTransform root, GachaItem it, float x, float y, float size)
        {
            var s = new Slot();
            s.Root = UIK.Node("Card", root);
            s.Root.AtCenter(x, y, size, size);
            var grade = it.IsCard ? EquipGrade.Uncommon : GradeUtil.Parse(it.Grade);
            s.Grade = grade;
            s.Recruit = !it.IsCard && it.IsNew && (it.RewardType == "Hero" || Outgame.CardUnit(it.Key) != null);
            s.Big = grade >= EquipGrade.Legendary || s.Recruit;
            float r = Mathf.Round(size * 0.17f);

            if (s.Big)
            {
                // 옆 칸의 장비를 덮지 않게 모든 칸 뒤 (배경 빛 바로 앞)에 둔다
                var gl = UIK.Box(root, Pal.Grade(grade).A(0.65f), 0f, "Glow");
                gl.sprite = SpriteLib.Fx("Glow") ?? SpriteLib.Circle(64);
                gl.rectTransform.AtCenter(x, y, size * 2.1f, size * 2.1f);
                gl.transform.SetSiblingIndex(2);
                gl.gameObject.SetActive(false);
                s.Glow = gl.rectTransform;
            }

            var back = LK.GradeFrame(s.Root, Pal.Hex("6a4a32"), r);
            back.Fill();
            LK.Txt(back, "?", size * 0.45f, Pal.Hex("f0d39a"), TextAnchor.MiddleCenter, true).rectTransform.Fill(0f, 0f, 0f, 3f);
            s.Back = back;

            var front = UIK.Node("Front", s.Root);
            front.Fill();
            s.Front = front;
            string label;
            Color labelColor;
            BuildFront(front, it, grade, size, r, out label, out labelColor);
            front.gameObject.SetActive(false);

            var lt = LK.Txt(root, label, 10.5f, labelColor, TextAnchor.MiddleCenter, true);
            lt.rectTransform.AtCenter(x, y - size * 0.5f - 11f, Mathf.Max(62f, size), 16f);   // 칸 간격(64) 안 — 긴 이름이 옆 이름과 붙지 않게
            lt.OneLine();
            lt.resizeTextMinSize = 7;
            s.Label = lt.rectTransform;
            lt.gameObject.SetActive(false);
            return s;
        }

        static void BuildFront(RectTransform front, GachaItem it, EquipGrade grade, float size, float r, out string label, out Color labelColor)
        {
            labelColor = Color.Lerp(Pal.Grade(grade), Color.white, 0.25f);
            if (it.RewardType == "Equip" && DB.Equips.TryGetValue(it.Key, out var er))
            {
                var tile = LK.EquipTileRaw(front, er, 1, size, false, null);
                tile.Fill();
                if (it.IsNew) LK.Badge(tile, "NEW", Pal.Green, 34f, 16f).AtAnchor(1f, 1f, -8f, 0f, 34f, 16f);
                label = DB.Text(er.NameKey, er.Key);
                return;
            }
            if (it.IsCard)
            {
                var fr = LK.GradeFrame(front, Pal.Green, r);
                fr.Fill();
                string unit = LK.PortraitUnit(it.Key);
                LK.Avatar(fr, unit, size * 0.7f, Pal.Hex("c9efb5"), LobbyMinionPage.GradeColor(unit)).AtCenter(0f, 4f, size * 0.7f, size * 0.7f);
                LK.Txt(fr, "카드 x" + it.Amount, Mathf.Max(8f, Mathf.Round(size * 0.17f)), Color.white, TextAnchor.LowerCenter, true).rectTransform.Fill(2f, 2f, 2f, 5f);
                label = DB.UnitName(LK.PortraitUnit(it.Key));
                labelColor = LK.GreenLight;
                return;
            }
            var f2 = LK.GradeFrame(front, Pal.Grade(grade), r);
            f2.Fill();
            if (Outgame.CardUnit(it.Key) is string lam && DB.MinionTypeOf(lam) != null)
            {
                // 램 모집 (v0.8) — 처음이면 NEW · 보유, 아니면 레벨업 재료 +1
                LK.Avatar(f2, lam, size * 0.7f, Pal.Hex("e8f5dc"), LobbyMinionPage.GradeColor(lam)).AtCenter(0f, 4f, size * 0.7f, size * 0.7f);
                LK.Txt(f2, it.IsNew ? "획득!" : "+" + it.Amount, Mathf.Max(8f, Mathf.Round(size * 0.17f)), Color.white, TextAnchor.LowerCenter, true).rectTransform.Fill(2f, 2f, 2f, 5f);
                if (it.IsNew) LK.Badge(f2, "NEW", Pal.Green, 34f, 16f).AtAnchor(1f, 1f, -8f, 0f, 34f, 16f);
                label = DB.UnitName(lam);
                return;
            }
            if (LK.IsPortraitKey(it.Key))
            {
                LK.Avatar(f2, LK.PortraitUnit(it.Key), size * 0.7f, Pal.Hex("e9dcff"), Pal.Outline).AtCenter(0f, 4f, size * 0.7f, size * 0.7f);
                LK.Txt(f2, it.RewardType == "Hero" ? "합류!" : "조각 x" + it.Amount, Mathf.Max(8f, Mathf.Round(size * 0.17f)), Color.white, TextAnchor.LowerCenter, true).rectTransform.Fill(2f, 2f, 2f, 5f);
                if (it.RewardType == "Hero") LK.Badge(f2, "NEW", Pal.Green, 34f, 16f).AtAnchor(1f, 1f, -8f, 0f, 34f, 16f);
                label = DB.UnitName(LK.PortraitUnit(it.Key)) + (it.RewardType == "Hero" ? "" : " 조각");
            }
            else
            {
                var ic = UIK.Pic(f2, LK.ItemSprite(it.Key), "Icon");
                ic.rectTransform.AtCenter(0f, 3f, size * 0.6f, size * 0.6f);
                LK.Txt(f2, "x" + LK.Short(it.Amount), Mathf.Max(8f, Mathf.Round(size * 0.17f)), Color.white, TextAnchor.LowerRight, true).rectTransform.Fill(3f, 3f, 5f, 6f);
                label = LK.ItemName(it.Key);
            }
        }

        static IEnumerator Reveal(List<Slot> slots, RectTransform after, State st, UIButton skip)
        {
            yield return Wait(0.3f, st);
            foreach (var s in slots)
            {
                if (s.Root == null) yield break;
                if (st.Skip)
                {
                    Open(s);
                    continue;
                }
                const float d = 0.09f;
                float e = 0f;
                if (s.Big)
                {
                    // 높은 등급은 뒤집기 전에 덜컹덜컹 흔들리며 뜸을 들인다
                    const float wobble = 0.34f;
                    ForgeUi.Play(s.Root, UiCue.Gather, s.Root.sizeDelta.x * 1.62f);
                    for (float w = 0f; w < wobble && !st.Skip; w += GameRoot.PlayDelta)
                    {
                        if (s.Root == null) yield break;
                        float k = w / wobble;
                        s.Root.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(w * 55f) * 9f * k);
                        s.Root.localScale = Vector3.one * (1f + 0.08f * k);
                        yield return null;
                    }
                    if (s.Root == null) yield break;
                    s.Root.localRotation = Quaternion.identity;
                    if (st.Skip) { Open(s); continue; }
                }
                while (e < d)
                {
                    if (s.Root == null) yield break;
                    e += GameRoot.PlayDelta;
                    s.Root.localScale = new Vector3(Mathf.Max(0f, 1f - e / d), 1f, 1f);
                    yield return null;
                }
                if (s.Root == null) yield break;
                Open(s);
                e = 0f;
                while (e < d)
                {
                    if (s.Root == null) yield break;
                    e += GameRoot.PlayDelta;
                    s.Root.localScale = new Vector3(Mathf.Min(1f, e / d), 1f, 1f);
                    yield return null;
                }
                if (s.Root == null) yield break;
                s.Root.localScale = Vector3.one;
                UIK.FadeUp(s.Label, 8f, 0.2f);
                if (!st.Skip)
                {
                    var effect = s.Recruit ? UiCue.Recruit : s.Big ? UiCue.Legend :
                        s.Grade == EquipGrade.Epic ? UiCue.Epic : UiCue.Unveil;
                    Color tint = effect == UiCue.Unveil && s.Grade != EquipGrade.Common
                        ? Color.Lerp(Pal.Grade(s.Grade), Color.white, .22f) : Color.white;
                    // 등급 빛은 뒷겹에 두고, 겹치는 이웃 카드와 이름을 보호한다.
                    float span = s.Root.sizeDelta.x * (s.Big ? 2.15f : 1.58f);
                    var light = ForgeUi.Play(s.Root.parent, effect, span, span * .9f,
                        x: s.Root.anchoredPosition.x, y: s.Root.anchoredPosition.y + 4f, color: tint);
                    if (light) light.transform.SetSiblingIndex(slots[0].Root.GetSiblingIndex());
                }
                if (s.Big)
                {
                    Sound.Play("Legendary", 0.75f, 0.3f);
                    Haptics.Medium();
                    UIK.Pop(s.Root, 1.35f, 0.3f);
                    yield return Wait(0.6f, st);
                }
                else
                {
                    UIK.Pop(s.Root, 1.14f, 0.18f);   // 뒤집힌 카드가 톡 튀어 자리 잡는다
                    yield return Wait(0.1f, st);
                }
            }
            if (after == null) yield break;
            st.Done = true;
            skip.Show(false);
            after.gameObject.SetActive(true);
            st.ShowMeter?.Invoke();
            UIK.RevealActionAfter(after, 0.35f);
        }

        static void Open(Slot s)
        {
            if (s.Root == null) return;
            s.Root.localScale = Vector3.one;
            s.Back.gameObject.SetActive(false);
            s.Front.gameObject.SetActive(true);
            s.Label.gameObject.SetActive(true);
            if (s.Glow != null) s.Glow.gameObject.SetActive(true);
        }

        static IEnumerator Wait(float sec, State st)
        {
            float e = 0f;
            while (e < sec && !st.Skip)
            {
                e += GameRoot.PlayDelta;
                yield return null;
            }
        }
    }
}
