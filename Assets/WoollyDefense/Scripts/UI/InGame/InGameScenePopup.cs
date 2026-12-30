using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 만남 이벤트 창 (v1.0 · Event.xlsx EventScene) — 버튼 고르기 · 상자 고르기 · 돌림판.
    /// 고르면 결과가 바로 정해지고 (RunController.PickScene), 짧은 연출 뒤 결과 창 → '확인' 에서 효과가 들어간다 (ConfirmScene).
    /// </summary>
    public partial class InGameScreen
    {
        const float SceneW = 322f;
        const float SceneTop = 112f;
        const float SceneWheel = 210f;

        RectTransform _scene;
        string _lastSceneKey;
        bool _sceneAnimating;
        static float _sceneWheelAngle;

        /// <param name="wait">true 면 아직 띄우지 않는다 (판정 연출 · 기록 카드를 읽는 중 — 부르는 쪽이 정함). 닫기는 언제나.</param>
        void RefreshScene(bool wait = false)
        {
            var sp = RC.Scene;
            if (sp == null)
            {
                if (_scene != null) Close(ref _scene);
                _lastSceneKey = null;
                _sceneAnimating = false;
                return;
            }
            if (_sceneAnimating || wait) return;
            string key = $"{sp.GetHashCode()}|{sp.Stage}|{sp.Tries}|{RC.S.Coin}|{Mathf.RoundToInt(RC.S.HeroHp)}|{Mathf.RoundToInt(RC.S.BarricadeHp)}";
            if (key == _lastSceneKey && _scene != null) return;
            _lastSceneKey = key;
            ShowScene(sp);
        }

        static RectTransform EventCard(RectTransform parent, float h, Color tint, string icon,
            string heading, string description, out RectTransform card)
        {
            var face = UIK.Panel(parent, Pal.Cream, Pal.Outline, 14f, 2.5f, "SceneCard");
            card = LobbyKit.Outer(face);
            card.AtCenter(0f, 18f, SceneW, h);
            var body = face.rectTransform;

            // 머리 — 그림 · 제목 · 설명
            var badge = UIK.Panel(card, tint, Pal.Outline, 30f, 2.5f, "Badge");
            LobbyKit.Outer(badge).AtTop(0f, -30f, 64f, 64f);
            var bi = UIK.Icon(badge.transform, icon, 42f);
            bi.rectTransform.AtCenter(0f, 0f, 42f, 42f);
            var title = UIK.Label(body, heading, 18f, Pal.Ink);
            title.rectTransform.TopBand(38f, 24f, 12f, 12f);
            title.OneLine();
            var desc = UIK.BodyLabel(body, description, 12f, Pal.Ink, TextAnchor.UpperCenter);
            desc.rectTransform.TopBand(66f, 42f, 20f, 20f);
            desc.fontStyle = FontStyle.Bold;
            return body;
        }

        RectTransform _shop;
        ShopPrompt _shownShop;

        internal string ShopBenefit(ShopOffer offer)
        {
            if (offer.Effect?.EffectType == "MinionStarUp")
            {
                var m = RC.S.Board.PromotionTarget;
                return m == null ? "승급 가능한 램이 없습니다" : $"{m.Name} {m.Star}성 → {m.Star + 1}성";
            }
            if (offer.Effect?.EffectType == "BarricadeRepair")
            {
                float hp = RC.S.BarricadeHp, max = RC.S.BarricadeMax;
                float next = Mathf.Min(max, hp + RC.RepairCapacity(offer.Effect));
                return $"내구도 {hp:0} → {next:0} / {max:0}";
            }
            return DB.Text(offer.Effect?.ChipTextKey, DB.Text((offer.Effect?.Key ?? offer.Row.EffectKey) + "_Name", ""));
        }

        string ShopReceipt(ShopOffer offer) => offer.Effect.EffectType == "BarricadeRepair"
            ? $"울타리 수리 완료 · 내구도 {RC.S.BarricadeHp:0}/{RC.S.BarricadeMax:0}"
            : DB.Text(offer.Effect.ChipTextKey, "훈련 완료") + " · 모험 끝까지";

        // 일반·대형·첫 방문 상인은 만남 이벤트와 같은 카드에서 한 번만 선택한다.
        void RefreshShop()
        {
            var sp = RC.Shop;
            if (_shownShop == sp && (_shop != null || sp == null)) return;
            Close(ref _shop);
            _shownShop = sp;
            if (sp == null) return;

            _shop = Popup("Shop");
            var group = UIK.Group(_shop);
            group.interactable = false;
            float h = SceneTop + 64f * sp.Offers.Count + (sp.Group.AllowSkip ? 64f : 14f);
            string desc = $"상품을 하나 골라 주세요.\n보유 양털 {RC.S.Coin:N0}  ·  체력 {Mathf.CeilToInt(RC.S.HeroHp):N0}";
            if (sp.IsWorkshop) desc = $"{RC.PreparationDay}일차 준비 · 한 가지 선택  |  양털 {RC.S.Coin:N0}개\n수리·훈련은 쓸수록, 승급은 성급에 따라 비싸져요.";
            var body = EventCard(_shop, h, Pal.Gold, sp.IsWorkshop ? "Coin" : "Shop",
                sp.IsWorkshop ? "양털 공방" : "떠돌이 상인", desc, out var card);

            void Select(int index)
            {
                if (RC.Shop != sp || !group.interactable) return;
                if (index >= 0 && !RC.CanBuy(sp.Offers[index])) return;
                group.interactable = false;
                if (index < 0) RC.SkipShop();
                else
                {
                    var offer = sp.Offers[index];
                    bool promote = offer.Effect.EffectType == "MinionStarUp";
                    string benefit = promote ? ShopBenefit(offer) : null;
                    RC.BuyShop(index);
                    if (sp.IsWorkshop && RC.Shop == null)
                        GameRoot.I.Toast(benefit ?? ShopReceipt(offer), icon: SpriteLib.Icon(promote ? "Star" : offer.Effect.EffectType == "BarricadeRepair" ? "Fence" : "Sword"));
                }
            }

            for (int i = 0; i < sp.Offers.Count; i++)
            {
                var o = sp.Offers[i];
                int idx = i;
                string locked = RC.ShopLockReason(o);
                string name = o.Effect?.EffectType switch
                {
                    "HeroHeal" => "치료", "BarricadeRepair" => "울타리 수리", "SummonMinion" => "양 영입",
                    "OpenChoice" => "전술 습득", "StatMod" => "훈련", "MinionStarUp" => "램 승급", _ => "구입"
                };
                if (sp.IsWorkshop && o.Effect?.EffectType == "StatMod")
                    name = o.Effect.Target == "Hero" ? "영웅 훈련" : "미니언 훈련";
                var b = UIK.Button(body, null, Pal.Orange, Pal.OrangeDark, 14f, () => Select(idx));
                b.Rt.name = "ShopOffer_" + idx;
                b.Rt.AtTop(0f, SceneTop + i * 64f, SceneW - 36f, 58f);
                var title = UIK.Label(b.Face.transform, locked == null ? name : name + " · " + locked,
                    15f, locked == null ? Color.white : Pal.Cream, TextAnchor.MiddleLeft, true, Pal.Outline);
                title.rectTransform.TopBand(4f, 23f, 14f, 94f);
                title.OneLine();
                var benefit = ShopBenefit(o);
                if (sp.IsWorkshop && o.Effect?.EffectType == "StatMod") benefit += " · 모험 끝까지";
                var gain = UIK.Label(b.Face.transform, benefit, 12f, locked == null ? Pal.Ink : Pal.Cream, TextAnchor.MiddleLeft);
                gain.rectTransform.TopBand(28f, 18f, 14f, 94f);
                gain.OneLine().resizeTextMinSize = 9;

                var chip = UIK.Box(b.Face.transform, new Color(0f, 0f, 0f, 0.35f), 8f, "Cost");
                chip.rectTransform.AtAnchor(1f, .5f, -48f, o.Discounted ? -7f : 0f, 76f, 30f);
                UIK.Icon(chip.transform, o.PayWithHp ? "Heart" : "Coin", 18f).rectTransform.At(6f, 6f, 18f, 18f);
                UIK.Label(chip.transform, o.Price.ToString(), 13f, o.PayWithHp ? Pal.Hex("ffb3ad") : Color.white)
                    .rectTransform.Fill(24f, 0f, 4f, 0f);
                if (o.Discounted)
                {
                    string orig = o.OriginalPrice.ToString();
                    var old = UIK.Label(chip.transform, orig, 10f, Pal.Cream);
                    old.rectTransform.AtTop(14f, -15f, 40f, 15f);
                    UIK.Box(old.transform, Pal.RedDark, 0f, "Strike").rectTransform.AtCenter(0f, 0f, orig.Length * 6f + 4f, 1.5f);
                    UIK.Label(chip.transform, "할인", 10f, Pal.White, TextAnchor.MiddleCenter, true, Pal.RedDark)
                        .rectTransform.AtTop(-20f, -15f, 32f, 15f);
                }
                b.SetEnabled(locked == null);
                UIK.FadeUp(b.Rt, 10f, .16f, i * .045f);
            }
            if (sp.Group.AllowSkip)
                UIK.Button(body, sp.IsWorkshop ? "닫기" : "지나가기", Pal.Gray, Pal.GrayDark, 14f, () => Select(-1))
                    .Rt.AtBottom(0f, 14f, 150f, 42f);
            UIK.Pop(card, .92f, .18f);
            UIK.After(.26f, () => { if (group != null && RC.Shop == sp) group.interactable = true; });
        }

        void ShowScene(ScenePrompt sp)
        {
            Close(ref _scene);
            _scene = Popup("Scene");
            float h = SceneTop + (sp.IsWheel ? SceneWheel + 64f : sp.IsBlind ? 168f : Mathf.Max(sp.Options.Count * 64f, 128f)) + 64f;
            var body = EventCard(_scene, h, ToneColor(sp.Stage == SceneStage.Choosing ? null : sp.Outcome),
                sp.Scene.Icon, sp.Title, sp.Desc, out var card);

            if (sp.IsWheel) BuildSceneWheel(sp, body);
            else if (sp.IsBlind) BuildSceneBoxes(sp, body);
            else BuildSceneOptions(sp, body);
            BuildSceneButtons(sp, body);
            UIK.Pop(card, 0.92f, 0.18f);
        }

        // ------------------------------------------------------------------ 버튼 고르기 (Option)

        void BuildSceneOptions(ScenePrompt sp, RectTransform body)
        {
            if (sp.Stage != SceneStage.Choosing)
            {
                SceneResultPanel(sp, body, SceneTop + 2f, 124f);
                return;
            }
            for (int i = 0; i < sp.Options.Count; i++)
            {
                var o = sp.Options[i];
                int idx = i;
                bool free = o.Row.CostType == "None";
                var b = UIK.Button(body, null, free ? Pal.Blue : Pal.Orange, free ? Pal.BlueDark : Pal.OrangeDark, 14, () => ScenePick(sp, idx, -1), 12f);
                b.Rt.name = "SceneOption_" + o.Row.OptionNo;
                b.Rt.AtTop(0f, SceneTop + i * 64f, SceneW - 36f, 58f);
                var nm = UIK.Label(b.Face.transform, DB.Text(o.Row.TextKey, o.Row.Key), 15f, Color.white, TextAnchor.MiddleLeft, true, Pal.Outline);
                nm.rectTransform.TopBand(5f, 24f, 14f, free ? 14f : 92f);
                nm.OneLine();
                nm.resizeTextMinSize = 10;   // "털 덧대기 · 울타리 최대 내구도 +20%" 처럼 긴 이름도 끝 수치까지 보이게 (2026-12-10)
                var odds = UIK.Label(b.Face.transform, o.Locked ? o.LockReason : OddsText(o), 10.5f, o.Locked ? Pal.Hex("ffd0c8") : Pal.Cream, TextAnchor.MiddleLeft);
                odds.rectTransform.TopBand(29f, 16f, 14f, free ? 14f : 92f);
                odds.OneLine();
                if (!free)
                {
                    var chip = UIK.Box(b.Face.transform, new Color(0f, 0f, 0f, 0.3f), 8f, "Cost");
                    chip.rectTransform.anchorMin = chip.rectTransform.anchorMax = chip.rectTransform.pivot = new Vector2(1f, 0.5f);
                    chip.rectTransform.anchoredPosition = new Vector2(-10f, 0f);
                    chip.rectTransform.sizeDelta = new Vector2(76f, 30f);
                    var ic = UIK.Icon(chip.transform, CostIcon(o.Row.CostType), 18f);
                    ic.rectTransform.At(6f, 6f, 18f, 18f);
                    var ct = UIK.Label(chip.transform, o.Cost.ToString(), 13f, o.Locked ? Pal.Hex("ffb3ad") : Color.white, TextAnchor.MiddleCenter);
                    ct.rectTransform.Fill(24f, 0f, 4f, 0f);
                }
                b.SetEnabled(!o.Locked);
                UIK.FadeUp(b.Rt, 12f, 0.2f, 0.08f + i * 0.06f);
            }
        }

        static string OddsText(SceneOption o)
        {
            if (o.GoodChance >= 0.999f) return "확정";
            string s = $"성공 {Mathf.RoundToInt(o.GoodChance * 100f)}%";
            if (o.BadChance > 0.001f) s += $" · 위험 {Mathf.RoundToInt(o.BadChance * 100f)}%";
            return s;
        }

        static string CostIcon(string costType) => costType == "HeroHpRate" ? "Heart" : costType == "BarricadeRate" ? "Fence" : "Coin";

        // ------------------------------------------------------------------ 상자 고르기 (Blind)

        void BuildSceneBoxes(ScenePrompt sp, RectTransform body)
        {
            int n = sp.Slots.Count;
            float w = 88f, gap = 10f;
            float x0 = -((w + gap) * n - gap) / 2f + w / 2f;
            bool canPick = sp.Stage == SceneStage.Choosing;
            for (int i = 0; i < n; i++)
            {
                int idx = i;
                bool open = sp.Opened[i];
                var o = sp.Slots[i];
                bool last = i == sp.OutcomeIndex && sp.Stage != SceneStage.Choosing;
                var tile = UIK.Panel(body, open ? ToneFill(o) : Pal.CardGold, last ? Pal.Gold : open ? Pal.CardPlainLine : Pal.CardGoldLine, 10f, last ? 3.5f : 2f, "Box_" + i);
                var rt = LobbyKit.Outer(tile);
                rt.AtTop(x0 + i * (w + gap), SceneTop + 4f, w, 100f);
                if (open)
                {
                    OutcomeImage(tile.transform, o, 38f).AtCenter(0f, 12f, 38f, 38f);
                    var lb = UIK.Label(tile.transform, DB.Text(o.LabelKey, ""), 12f, ToneInk(o), TextAnchor.MiddleCenter);
                    lb.rectTransform.BottomBand(10f, 20f, 4f, 4f);
                    lb.OneLine();
                    if (!last) UIK.Group(rt).alpha = 0.6f;
                }
                else
                {
                    var ic = UIK.Icon(tile.transform, sp.Scene.Icon == "ChestGold" ? "ChestGold" : "Chest", 52f);
                    ic.rectTransform.AtCenter(0f, 8f, 52f, 52f);
                    var q = UIK.Label(tile.transform, "?", 16f, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                    q.rectTransform.BottomBand(8f, 22f);
                    if (canPick) UIK.Hit(rt, () => ScenePick(sp, 0, idx));
                }
                if (last)
                {
                    UIK.Pop(rt, 1.25f, 0.25f);
                    if (sp.Stage == SceneStage.Revealed) SceneBurst(rt, sp.Outcome, 117f, 9f);
                }
                else if (canPick) UIK.FadeUp(rt, 12f, 0.2f, 0.06f + i * 0.06f);
            }
            string hint;
            if (sp.Stage == SceneStage.Choosing)
            {
                int traps = sp.Slots.Where((s, i) => !sp.Opened[i] && s.Tone == "Bad").Count();
                hint = sp.Tries > 0 ? "남은 상자 하나를 더 여세요" : traps > 0 ? $"상자 하나를 골라 여세요 · 가짜 상자 {traps}개" : "상자 하나를 골라 여세요 · 모두 진짜!";
                var ht = UIK.Label(body, hint, 11f, Pal.InkSoft);
                ht.rectTransform.TopBand(SceneTop + 112f, 18f, 12f, 12f);
            }
            else SceneResultLine(sp, body, SceneTop + 110f);
        }

        // ------------------------------------------------------------------ 돌림판 (Wheel)

        void BuildSceneWheel(ScenePrompt sp, RectTransform body)
        {
            int n = Mathf.Max(1, sp.Slots.Count);
            float step = 360f / n;
            float size = SceneWheel - 14f;
            var holder = UIK.Node("WheelHolder", body);
            holder.AtTop(0f, SceneTop - 4f, SceneWheel, SceneWheel);
            LobbyWheelPopup.Disc(holder, Pal.Hex("5b4236"), SceneWheel, "Rim");
            LobbyWheelPopup.Disc(holder, Pal.Gold, size + 5f, "RimGold");
            var wheel = UIK.Node("Wheel", holder);
            wheel.AtCenter(0f, 0f, size, size);
            if (sp.Stage != SceneStage.Choosing && sp.OutcomeIndex >= 0) _sceneWheelAngle = sp.OutcomeIndex * step;
            wheel.localEulerAngles = new Vector3(0f, 0f, _sceneWheelAngle);
            Color[] seg = { Pal.Hex("f6ead4"), Pal.Hex("e8c9a6") };
            for (int i = 0; i < n; i++)
            {
                var o = sp.Slots[i];
                var s = LobbyWheelPopup.Disc(wheel, o.Tone == "Jackpot" ? Pal.Hex("f0c75e") : o.Tone == "Bad" ? Pal.Hex("c9b8b0") : seg[i % 2], size, "Seg_" + i);
                s.type = Image.Type.Filled;
                s.fillMethod = Image.FillMethod.Radial360;
                s.fillOrigin = (int)Image.Origin360.Top;
                s.fillClockwise = true;
                s.fillAmount = 1f / n;
                s.rectTransform.localEulerAngles = new Vector3(0f, 0f, step * 0.5f - i * step);
            }
            for (int i = 0; i < n; i++)
            {
                var line = UIK.Box(wheel, Pal.Hex("8a6a4f"), 0f, "Line_" + i);
                var rt = line.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(2f, size * 0.5f);
                rt.localEulerAngles = new Vector3(0f, 0f, step * 0.5f - i * step);
            }
            for (int i = 0; i < n; i++)
            {
                var o = sp.Slots[i];
                var c = UIK.Node("Slot_" + i, wheel);
                c.AtCenter(0f, 0f, 0f, 0f);
                c.localEulerAngles = new Vector3(0f, 0f, -i * step);
                var f = UIK.Node("Face", c);
                f.AtCenter(0f, size * 0.5f * 0.62f, 58f, 58f);
                OutcomeImage(f, o, 26f).AtCenter(0f, 8f, 26f, 26f);
                var lb = UIK.Label(f, DB.Text(o.LabelKey, ""), 9.5f, o.Tone == "Jackpot" ? Pal.RedDark : Pal.Ink, TextAnchor.MiddleCenter);
                lb.rectTransform.AtCenter(0f, -15f, 58f, 13f);
                lb.OneLine();
            }
            LobbyWheelPopup.Disc(holder, Pal.Hex("5b4236"), 40f, "Hub");
            LobbyWheelPopup.Disc(holder, Pal.Gold, 32f, "HubGold");
            UIK.Icon(holder, "Clover", 20f).rectTransform.AtCenter(0f, 0f, 20f, 20f);
            var pin = UIK.Icon(holder, "WheelPin", 30f);
            pin.rectTransform.AtTop(0f, -15f, 30f, 30f);
            if (sp.Stage != SceneStage.Choosing)
            {
                var hit = wheel.Find("Slot_" + sp.OutcomeIndex + "/Face");
                if (hit != null && sp.Stage == SceneStage.Revealed)
                {
                    UIK.Pop(hit, 1.5f, 0.3f);
                    SceneBurst(hit, sp.Outcome, 94f, 0f);
                }
                SceneResultLine(sp, body, SceneTop + SceneWheel + 2f);
            }
            else
            {
                var opt = sp.Options.Count > 0 ? sp.Options[0] : null;
                string line = opt == null ? "" : $"좋은 칸 {Mathf.RoundToInt(opt.GoodChance * 100f)}% · 꽝 {Mathf.RoundToInt(opt.BadChance * 100f)}%";
                var ht = UIK.Label(body, line + "  (행운이 높을수록 대박 칸 확률 증가)", 10.5f, Pal.InkSoft);
                ht.rectTransform.TopBand(SceneTop + SceneWheel + 8f, 16f, 10f, 10f);
                ht.OneLine();
            }
        }

        IEnumerator SceneWheelSpin(ScenePrompt sp)
        {
            var wheel = FindDeep(_scene, "Wheel");
            int n = Mathf.Max(1, sp.Slots.Count);
            float step = 360f / n;
            float target = sp.OutcomeIndex * step + Random.Range(-0.3f, 0.3f) * step;
            float start = _sceneWheelAngle;
            float total = 360f * 4f + Mathf.Repeat(start - target, 360f);
            int lastTick = Mathf.FloorToInt((start + step * 0.5f) / step);
            const float dur = 3.2f;
            float t = 0f;
            while (t < dur && wheel != null && RC.Scene == sp)
            {
                yield return null;
                if (_pause != null) continue;
                t += GameRoot.PlayDelta;
                float k = Mathf.Clamp01(t / dur);
                _sceneWheelAngle = start - total * (1f - Mathf.Pow(1f - k, 4f));
                wheel.localEulerAngles = new Vector3(0f, 0f, _sceneWheelAngle);
                int tick = Mathf.FloorToInt((_sceneWheelAngle + step * 0.5f) / step);
                if (tick != lastTick)
                {
                    lastTick = tick;
                    if (k >= 0.72f) Sound.Play("Tick", 0.30f, 0.30f, 0f);
                }
            }
            _sceneWheelAngle = Mathf.Repeat(start - total, 360f);
            yield return SceneReveal(sp, 0.25f);
        }

        static RectTransform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            foreach (var t in root.GetComponentsInChildren<RectTransform>(true)) if (t.name == name) return t;
            return null;
        }

        // ------------------------------------------------------------------ 결과 · 아래 버튼

        static void SceneBurst(Transform target, EventSceneOutcomeRow outcome, float span, float y)
        {
            if (outcome == null) return;
            var fx = outcome.Tone switch
            {
                "Jackpot" => UiCue.Jackpot, "Good" => UiCue.Good,
                "Bad" => UiCue.Bad, _ => UiCue.Normal
            };
            ForgeUi.Play(target, fx, span, span * .86f, delay: .06f, y: y);
        }

        void SceneResultPanel(ScenePrompt sp, RectTransform body, float y, float h)
        {
            var o = sp.Outcome;
            if (o == null) return;
            var p = UIK.Panel(body, ToneFill(o), ToneColor(o), 10f, 2.5f, "Result");
            var rt = LobbyKit.Outer(p);
            rt.AtTop(0f, y, SceneW - 36f, h);
            var picked = sp.Picked != null ? DB.Text(sp.Picked.Row.TextKey, "") : "";
            var pk = UIK.Label(p.transform, picked, 10.5f, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            pk.rectTransform.TopBand(6f, 15f, 10f, 10f);
            pk.OneLine();
            var emblem = OutcomeImage(p.transform, o, 30f).AtTop(0f, 22f, 30f, 30f);
            if (sp.Stage == SceneStage.Revealed) SceneBurst(emblem, o, 84f, 0f);
            var lb = UIK.Label(p.transform, DB.Text(o.LabelKey, ""), 16f, ToneInk(o));
            lb.rectTransform.TopBand(54f, 20f, 10f, 10f);
            lb.OneLine();
            var tx = UIK.BodyLabel(p.transform, SceneText(o), 11f, Pal.Ink, TextAnchor.UpperCenter);
            tx.rectTransform.TopBand(76f, 28f, 12f, 12f);
            tx.fontStyle = FontStyle.Bold;
            var fx = EffectLine(o);
            if (fx != null)
            {
                var fl = UIK.Label(p.transform, fx, 10.5f, ToneInk(o), TextAnchor.MiddleCenter);
                fl.rectTransform.BottomBand(4f, 15f, 10f, 10f);
                fl.OneLine();
            }
            if (sp.Stage == SceneStage.Revealed) UIK.Pop(rt, 0.8f, 0.22f);
        }

        void SceneResultLine(ScenePrompt sp, RectTransform body, float y)
        {
            var o = sp.Outcome;
            if (o == null) return;
            var tx = UIK.BodyLabel(body, SceneText(o), 11.5f, ToneInk(o), TextAnchor.UpperCenter);
            tx.rectTransform.TopBand(y, 30f, 16f, 16f);
            var fx = EffectLine(o);
            if (fx != null)
            {
                var fl = UIK.Label(body, fx, 10.5f, Pal.InkSoft, TextAnchor.MiddleCenter);
                fl.rectTransform.TopBand(y + 30f, 15f, 16f, 16f);
                fl.OneLine();
            }
        }

        string EffectLine(EventSceneOutcomeRow o) =>
            o.EffectKeys == null || o.EffectKeys.Length == 0 ? null : string.Join(" · ", o.EffectKeys.Select(RC.SceneEffectText));

        static string SceneText(EventSceneOutcomeRow o) => DB.Text(o.TextKey, "").Replace("{Minion}", "양");

        void BuildSceneButtons(ScenePrompt sp, RectTransform body)
        {
            switch (sp.Stage)
            {
                case SceneStage.Choosing:
                    if (sp.IsWheel)
                    {
                        var spin = UIK.Button(body, sp.Tries > 0 ? "한 번 더 돌리기" : "무료로 돌리기", Pal.Green, Pal.GreenDark, 16, () => ScenePick(sp, 0, -1));
                        spin.Rt.name = "SceneSpin";
                        spin.Rt.AtBottom(sp.Tries > 0 ? 0f : -62f, 14f, sp.Tries > 0 ? 180f : 140f, 44f);
                    }
                    if (sp.Tries == 0 && sp.Scene.AllowSkip)
                    {
                        var skip = UIK.Button(body, "지나가기", Pal.Gray, Pal.GrayDark, 14, () => { if (RC.Scene == sp && !_sceneAnimating) RC.CloseScene(); });
                        skip.Rt.name = "SceneSkip";
                        skip.Rt.AtBottom(sp.IsWheel ? 78f : 0f, 14f, sp.IsWheel ? 110f : 150f, 42f);
                    }
                    break;
                case SceneStage.Revealed:
                    var ok = UIK.Button(body, "확인", Pal.Green, Pal.GreenDark, 16, () => { if (RC.Scene == sp && sp.Stage == SceneStage.Revealed) RC.ConfirmScene(); });
                    ok.Rt.name = "SceneConfirm";
                    ok.Rt.AtBottom(0f, 14f, 150f, 44f);
                    UIK.FadeUp(ok.Rt, 10f, 0.18f, 0.25f);
                    break;
                case SceneStage.Retry:
                    var ad = UIK.Button(body, sp.IsBlind ? "광고 보고 하나 더 열기" : "광고 보고 한 번 더", Pal.Orange, Pal.OrangeDark, 13, () =>
                    {
                        if (RC.Scene != sp || sp.Stage != SceneStage.Retry) return;
                        Ads.ShowRewarded(RunController.SceneAdKey, () => RC.RetrySceneWithAd(), msg => GameRoot.I.Toast(msg));
                    });
                    ad.Rt.name = "SceneRetry";
                    ad.Rt.AtBottom(-58f, 14f, 176f, 44f);
                    var pl = UIK.Icon(ad.Face.transform, "Play", 16f);
                    pl.rectTransform.At(8f, 8f, 16f, 16f);
                    GameRoot.I.FreeRewardLabel(ad, sp.IsBlind ? "무료로 하나 더 열기" : "무료로 한 번 더", pl);
                    var close = UIK.Button(body, "닫기", Pal.Gray, Pal.GrayDark, 14, () => { if (RC.Scene == sp) RC.CloseScene(); });
                    close.Rt.name = "SceneClose";
                    close.Rt.AtBottom(96f, 14f, 100f, 44f);
                    break;
            }
        }

        /// <summary>버튼 · 상자 · 돌림판을 눌렀을 때 — 결과를 정하고 연출 뒤 결과 창.</summary>
        void ScenePick(ScenePrompt sp, int option, int box)
        {
            if (_sceneAnimating || RC.Scene != sp || sp.Stage != SceneStage.Choosing) return;
            Sound.Play("Click");
            _sceneAnimating = true;
            if (!RC.PickScene(option, box)) { _sceneAnimating = false; _lastSceneKey = null; RefreshScene(); return; }
            Haptics.Light();
            if (sp.IsWheel) { UIK.Run(SceneWheelSpin(sp)); return; }
            if (sp.IsBlind)
            {
                var tile = FindDeep(_scene, "Box_" + box);
                if (tile != null) UIK.Shake(tile, 5f, 0.45f);
                Sound.Play("Creak", 0.8f);
                UIK.Run(SceneReveal(sp, 0.55f));
                return;
            }
            // 두근두근 — 고른 버튼만 남기고 잠깐
            foreach (var b in _scene.GetComponentsInChildren<Button>(true))
                if (!b.transform.name.EndsWith("_" + sp.Picked.Row.OptionNo)) UIK.Group(b).alpha = 0.35f;
            UIK.Run(SceneReveal(sp, 0.6f));
        }

        /// <summary>연출 대기 (실제 시간) — 일시 정지 중에는 멈춘다.</summary>
        IEnumerator SceneBeat(float seconds)
        {
            while (_scene != null && seconds > 0f)
            {
                yield return null;
                if (_pause == null) seconds -= GameRoot.PlayDelta;
            }
        }

        IEnumerator SceneReveal(ScenePrompt sp, float wait)
        {
            yield return SceneBeat(wait);
            _sceneAnimating = false;
            if (RC.Scene != sp || Root == null) yield break;
            _lastSceneKey = null;
            RefreshScene();
            var o = sp.Outcome;
            if (o == null) yield break;
            switch (o.Tone)
            {
                case "Jackpot": Sound.Play("Legendary"); Haptics.Heavy(); break;
                case "Good": Sound.Play("Great"); Haptics.Medium(); break;
                case "Bad": Sound.Play("Fail"); Haptics.Medium(); if (_scene != null) UIK.Shake(_scene, 5f, 0.3f); break;
                default: Sound.Play("Normal"); break;
            }
        }

        // ------------------------------------------------------------------ 색 · 그림

        static Color ToneColor(EventSceneOutcomeRow o)
        {
            if (o == null) return Pal.Orange;
            switch (o.Tone)
            {
                case "Jackpot": return Pal.Gold;
                case "Good": return Pal.Green;
                case "Bad": return Pal.Red;
                default: return Pal.Gray;
            }
        }

        static Color ToneFill(EventSceneOutcomeRow o)
        {
            switch (o?.Tone)
            {
                case "Jackpot": return Pal.Hex("fff1c2");
                case "Good": return Pal.Hex("e3ecd8");
                case "Bad": return Pal.Hex("f1d6d2");
                default: return Pal.Hex("ece3d6");
            }
        }

        static Color ToneInk(EventSceneOutcomeRow o)
        {
            switch (o?.Tone)
            {
                case "Jackpot": return Pal.Hex("8a5a12");
                case "Good": return Pal.GreenDark;
                case "Bad": return Pal.RedDark;
                default: return Pal.InkSoft;
            }
        }

        RectTransform OutcomeImage(Transform parent, EventSceneOutcomeRow outcome, float size)
        {
            string icon = OutcomeIcon(outcome);
            return icon.StartsWith("Sheep:")
                ? LobbyKit.LamPortrait(parent, icon.Substring("Sheep:".Length), out _)
                : UIK.Icon(parent, icon, size).rectTransform;
        }

        /// <summary>결과 그림 — 첫 효과의 종류로 (효과 없음 = 꽝 · 나쁨은 해골).</summary>
        string OutcomeIcon(EventSceneOutcomeRow o)
        {
            var first = o.EffectKeys != null && o.EffectKeys.Length > 0 && DB.RunEffects.TryGetValue(o.EffectKeys[0], out var e) ? e : null;
            if (first == null) return o.Tone == "Bad" ? "Skull" : "Hourglass";
            switch (first.EffectType)
            {
                case "RunCoin": return "Coin";
                case "HeroHeal": return "Heart";
                case "HeroDamage": return "Skull";
                case "BarricadeRepair": return "Fence";
                case "SummonMinion":
                    var t = DB.MinionTypes.FirstOrDefault(m => RC.S.Loadout.UnlockedMinions.Contains(m.MinionKey)) ?? DB.MinionTypes.FirstOrDefault();
                    return t != null ? "Sheep:" + t.MinionKey : "Plus";
                case "MinionStarUp": return "Star";
                case "OpenChoice": return "Card";
                case "JudgeMod": return "Clover";
                case "StatMod": return first.StatType == "Luck" ? "Clover" : first.StatType == "BarricadeMaxHP" ? "Fence" : first.StatType != null && first.StatType.Contains("Speed") ? "Speed" : "Sword";
                default: return "Star";
            }
        }
    }
}
