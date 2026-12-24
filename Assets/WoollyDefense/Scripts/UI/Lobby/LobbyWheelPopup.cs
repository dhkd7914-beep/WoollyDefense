using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 행운의 돌림판 팝업 (v0.9 · Shop.xlsx LuckyWheel · LuckyWheelBonus) — 모험 탭 왼쪽 '돌림판' 버튼.
    /// 하루 무료 회전을 쓰면 광고로 더 돌린다. 보상은 돌리는 순간 지급 (LuckyWheel) 하고,
    /// 화면은 바늘(12시) 아래에 뽑힌 칸이 멈추는 연출 → 보상 팝업만 맡는다.
    /// </summary>
    public static class LobbyWheelPopup
    {
        const float WheelSize = 250f;
        const float RimSize = WheelSize + 18f;
        const float SpinSeconds = 4.2f;
        const int Turns = 5;
        const int LightCount = 16;

        static readonly Color RimColor = Pal.Hex("5b4236");
        static readonly Color LineColor = Pal.Hex("8a6a4f");
        static readonly Color LightOn = Pal.Hex("ffe9a3");
        static readonly Color LightOff = Pal.Hex("b38a52");
        static readonly Color[] SegColors = { Pal.Hex("f6ead4"), Pal.Hex("e8c9a6") };
        static readonly Color JackpotColor = Pal.Hex("f0c75e");

        /// <summary>마지막에 멈춘 각도 — 팝업을 다시 만들어도 그 자리에서 시작.</summary>
        static float _angle;
        static bool _spinning;
        /// <summary>지금 돌고 있는 SpinCo 번호 — 앞 코루틴이 늦게 끝나며 다음 회전의 _spinning 을 끄지 않게.</summary>
        static int _spinId;
        static Sprite _disc;

        public static bool Spinning => _spinning;

        /// <summary>로비 버튼 (위치는 부르는 쪽이 정한다). 돌림판 데이터가 없으면 null.</summary>
        public static RectTransform LobbyButton(RectTransform parent)
        {
            if (!LuckyWheel.Available()) return null;
            var b = UIK.Button(parent, "", Pal.Purple, Pal.PurpleDark, 12, () => Show(), 9f);
            b.Rt.name = "WheelButton";
            LK.Shortcut(b, "Cream", "Wheel", "돌림판");
            if (LuckyWheel.HasFree()) LK.Dot(b.Rt, -3f, -3f);
            return b.Rt;
        }

        public static LobbyPopup Show()
        {
            // 지난번 돌림판이 멈추기 전에 닫혔다면 그 보상부터
            if (!_spinning && LuckyWheel.ClaimPending()) Outgame.Commit();
            // 돌아가는 동안 Outgame.Changed 로 다시 만들지 않게 Live 를 끈다 (다 멈춘 뒤 직접 Rebuild)
            var p = LobbyPopup.Show("행운의 돌림판", 336f, 560f, Build, Pal.Purple, Pal.PurpleDark, dimClose: false);
            p.Live = false;
            // 뒤로 가기 = 닫기 버튼 (돌아가는 동안은 닫기 버튼처럼 막는다)
            p.OnBack = () => { if (!_spinning) p.Close(); };
            // 켜 둔 채 자정이 지나면 오늘 횟수 · 무료 회전을 다시 그린다 (돌아가는 중이면 멈춘 뒤)
            var day = System.DateTime.Now.Date;
            bool free = Ads.FreeRewards;
            p.OnTick = () =>
            {
                if (_spinning || (System.DateTime.Now.Date == day && free == Ads.FreeRewards)) return;
                free = Ads.FreeRewards;
                day = System.DateTime.Now.Date;
                p.Rebuild();
            };
            return p;
        }

        static void Build(LobbyPopup p)
        {
            var body = p.Body;
            var slots = LuckyWheel.Slots();
            int n = Mathf.Max(1, slots.Count);
            float step = 360f / n;

            var sub = LK.Txt(body, Ads.FreeRewards
                ? $"매일 무료 {LuckyWheel.FreePerDay}번 · 광고 없이 {LuckyWheel.AdLimit}번 더"
                : $"매일 무료 {LuckyWheel.FreePerDay}번 · 광고를 보면 {LuckyWheel.AdLimit}번 더", 11, LK.BrownSoft);
            sub.rectTransform.TopBand(30f, 16f, 10f, 10f);

            // ---- 돌림판 — 낮은 화면에서는 팝업 높이(p.H)에 맞춰 줄인다 (아래 누적 보상 · 버튼 자리 273)
            const float wheelTop = 64f;
            float rim = Mathf.Clamp(p.H - wheelTop - 211f, 170f, RimSize);
            var holder = UIK.Node("WheelHolder", body);
            holder.AtTop(0f, wheelTop, RimSize, RimSize);
            holder.localScale = Vector3.one * (rim / RimSize);
            Disc(holder, RimColor, RimSize, "Rim");
            Disc(holder, Pal.Gold, WheelSize + 6f, "RimGold");
            var wheel = UIK.Node("Wheel", holder);
            wheel.AtCenter(0f, 0f, WheelSize, WheelSize);
            wheel.localEulerAngles = new Vector3(0f, 0f, _angle);

            for (int i = 0; i < slots.Count; i++)
            {
                var seg = Disc(wheel, slots[i].IsJackpot ? JackpotColor : SegColors[i % 2], WheelSize, "Seg_" + i);
                seg.type = Image.Type.Filled;
                seg.fillMethod = Image.FillMethod.Radial360;
                seg.fillOrigin = (int)Image.Origin360.Top;
                seg.fillClockwise = true;
                seg.fillAmount = 1f / n;
                seg.rectTransform.localEulerAngles = new Vector3(0f, 0f, step * 0.5f - i * step);
            }
            for (int i = 0; i < slots.Count; i++)
            {
                var line = UIK.Box(wheel, LineColor, 0f, "Line_" + i);
                var rt = line.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0f);
                rt.anchoredPosition = Vector2.zero;
                rt.sizeDelta = new Vector2(2f, WheelSize * 0.5f);
                rt.localEulerAngles = new Vector3(0f, 0f, step * 0.5f - i * step);
            }
            float r = WheelSize * 0.5f;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                var c = UIK.Node("Slot_" + i, wheel);
                c.AtCenter(0f, 0f, 0f, 0f);
                c.localEulerAngles = new Vector3(0f, 0f, -i * step);
                var face = UIK.Node("Face", c);
                face.AtCenter(0f, r * 0.62f, 70f, 76f);
                if (s.IsJackpot)
                {
                    var tag = LK.Txt(face, "대박", 10, Pal.RedDark, TextAnchor.MiddleCenter);
                    tag.rectTransform.AtCenter(0f, 27f, 50f, 14f);
                }
                var ic = UIK.Pic(face, LK.ItemSprite(s.RewardKey), "Icon");
                ic.rectTransform.AtCenter(0f, 8f, 34f, 34f);
                var amt = LK.Txt(face, "x" + LK.Short(s.RewardValue), 12, LK.Brown, TextAnchor.MiddleCenter);
                amt.rectTransform.AtCenter(0f, -20f, 64f, 16f);
                amt.OneLine();
            }

            // 가운데 축 · 테 조명 · 바늘 (돌지 않음)
            Disc(holder, RimColor, 54f, "Hub");
            Disc(holder, Pal.Gold, 44f, "HubGold");
            UIK.Icon(holder, "Clover", 26f).rectTransform.AtCenter(0f, 0f, 26f, 26f);
            var lights = new List<Image>();
            float lr = RimSize * 0.5f - 5f;
            for (int i = 0; i < LightCount; i++)
            {
                float a = (90f - i * 360f / LightCount) * Mathf.Deg2Rad;
                var d = Disc(holder, i % 2 == 0 ? LightOn : LightOff, 7f, "Light_" + i);
                d.rectTransform.AtCenter(Mathf.Cos(a) * lr, Mathf.Sin(a) * lr, 7f, 7f);
                lights.Add(d);
            }
            var pin = UIK.Icon(holder, "WheelPin", 34f);
            pin.rectTransform.AtTop(0f, -17f, 34f, 34f);

            // ---- 오늘 돌린 횟수 · 누적 보상
            int spun = LuckyWheel.SpunToday(), max = Mathf.Max(1, LuckyWheel.MaxSpinsToday);
            float y = wheelTop + rim + 6f;
            var count = LK.Txt(body, $"오늘 돌린 횟수  {LK.C(Mathf.Min(spun, max) + "", LK.Brown)} / {max}", 12, LK.BrownSoft);
            count.rectTransform.TopBand(y, 18f, 10f, 10f);
            const float barW = 240f;
            LK.Bar(body, Mathf.Clamp01((float)spun / max), Pal.Gold, Pal.Hex("3a2f28"), 8f).AtTop(0f, y + 22f, barW, 8f);
            foreach (var b in LuckyWheel.Bonuses())
            {
                float x = -barW * 0.5f + barW * Mathf.Clamp01((float)b.SpinCount / max);
                bool got = spun >= b.SpinCount;
                var tile = UIK.Panel(body, got ? Pal.Hex("e6dccb") : Pal.Hex("fff3c4"), got ? Pal.Hex("b39b78") : Pal.GoldDark, 7f, 2f, "Bonus_" + b.Key);
                LK.Outer(tile).AtTop(Mathf.Clamp(x, -barW * 0.5f + 20f, barW * 0.5f - 20f), y + 34f, 40f, 40f);
                var bi = UIK.Pic(tile.transform, LK.ItemSprite(b.RewardKey), "Icon");
                bi.rectTransform.AtCenter(0f, 3f, 24f, 24f);
                if (got) bi.color = new Color(1f, 1f, 1f, 0.45f);
                var ba = LK.Txt(tile.transform, "x" + LK.Short(b.RewardValue), 9, got ? LK.BrownSoft : LK.Brown, TextAnchor.LowerCenter);
                ba.rectTransform.Fill(1f, 1f, 1f, 1f);
                if (got) UIK.Icon(tile.transform, "Check", 20f).rectTransform.AtCenter(10f, 8f, 20f, 20f);
                var bc = LK.Txt(body, $"{b.SpinCount}번", 9, LK.BrownSoft);
                bc.rectTransform.AtTop(Mathf.Clamp(x, -barW * 0.5f + 20f, barW * 0.5f - 20f), y + 75f, 40f, 12f);
            }

            // ---- 버튼
            var buttons = new List<UIButton>();
            System.Action onSpin = () => OnSpin(p, wheel, lights, buttons);
            UIButton spin;
            if (LuckyWheel.HasFree())
            {
                spin = UIK.Button(body, "무료로 돌리기", Pal.Green, Pal.GreenDark, 17, onSpin);
                spin.Breathe();
            }
            else if (LuckyWheel.AdLeft > 0)
            {
                string action = Ads.FreeRewards ? "무료로 더 돌리기" : "광고 보고 돌리기";
                if (LuckyWheel.AdLimit > 0) action += $" ({LuckyWheel.AdLeft}/{LuckyWheel.AdLimit})";
                spin = UIK.Button(body, action, Pal.Orange, Pal.OrangeDark, 15, onSpin);
            }
            else
            {
                spin = UIK.Button(body, "오늘은 모두 돌렸어요", Pal.Gray, Pal.GrayDark, 15, null);
                spin.SetEnabled(false);
            }
            spin.Rt.name = "WheelSpin";
            spin.Rt.AtBottom(0f, 62f, 230f, 50f);
            buttons.Add(spin);

            var odds = UIK.Button(body, "확률 보기", Pal.Blue, Pal.BlueDark, 14, ShowOdds);
            odds.Rt.name = "WheelOdds";
            odds.Rt.AtBottom(-62f, 12f, 112f, 42f);
            buttons.Add(odds);
            var close = UIK.Button(body, "닫기", Pal.Gray, Pal.GrayDark, 15, p.Close);
            close.Rt.name = "WheelClose";
            close.Rt.AtBottom(62f, 12f, 112f, 42f);
            buttons.Add(close);
        }

        static void OnSpin(LobbyPopup p, RectTransform wheel, List<Image> lights, List<UIButton> buttons)
        {
            if (_spinning || !p.IsOpen) return;
            Sound.Play("Click");
            if (LuckyWheel.HasFree())
            {
                var s = LuckyWheel.SpinFree();
                if (s != null) UIK.Run(SpinCo(p, wheel, lights, buttons, s));
                return;
            }
            LuckyWheel.SpinWithAd(s =>
            {
                // 광고를 보는 사이 팝업이 닫혔으면 (뒤로 가기 등) 돌림판 연출 없이 바로 지급
                if (!p.IsOpen || wheel == null) { GrantWithoutSpin(s); return; }
                UIK.Run(SpinCo(p, wheel, lights, buttons, s));
            }, msg => GameRoot.I.Toast(msg));
        }

        /// <summary>돌림판이 없을 때 (팝업이 닫힘) — 받을 보상을 바로 지급하고 보상 팝업 (로비가 아니면 토스트).</summary>
        static void GrantWithoutSpin(WheelSpin s)
        {
            if (LuckyWheel.ClaimPending()) Outgame.Commit();
            if (s == null) return;
            var lines = new List<RewardLine> { s.Reward };
            lines.AddRange(s.Bonus);
            if (LobbyScreen.Current != null && GameRoot.I != null && GameRoot.I.Current == LobbyScreen.Current)
                LK.ShowRewards(s.Slot.IsJackpot ? "대박!" : "돌림판 보상", lines,
                               s.Bonus.Count > 0 ? $"오늘 {s.SpunToday}번째 회전 — 누적 보상도 받았어요" : null);
            else if (GameRoot.I != null)
                GameRoot.I.Toast($"돌림판 보상 {LK.ItemName(s.Reward.Key)} x{LK.Short(s.Reward.Amount)}", icon: LK.ItemSprite(s.Reward.Key));
        }

        static IEnumerator SpinCo(LobbyPopup p, RectTransform wheel, List<Image> lights, List<UIButton> buttons, WheelSpin s)
        {
            // 늦게 온 광고 콜백 등으로 팝업 · 돌림판이 이미 없으면 지급만
            if (p == null || !p.IsOpen || wheel == null)
            {
                GrantWithoutSpin(s);
                yield break;
            }
            int id = ++_spinId;
            _spinning = true;
            bool paid = false;
            try
            {
                foreach (var b in buttons) b.SetEnabled(false);
                int n = Mathf.Max(1, LuckyWheel.Slots().Count);
                float step = 360f / n;
                // z 각도(반시계 +)가 Index × step 이면 그 칸 가운데가 12시 바늘 아래 — 칸 안에서 조금 비껴 멈춘다
                float target = s.Index * step + Random.Range(-0.32f, 0.32f) * step;
                float start = _angle;
                float total = 360f * Turns + Mathf.Repeat(start - target, 360f);
                int lastTick = Mathf.FloorToInt((start + step * 0.5f) / step);
                float t = 0f;
                while (t < SpinSeconds)
                {
                    if (wheel == null)
                    {
                        _angle = Mathf.Repeat(start - total, 360f);
                        yield break;   // 지급은 finally
                    }
                    t += GameRoot.PlayDelta;
                    float k = Mathf.Clamp01(t / SpinSeconds);
                    _angle = start - total * (1f - Mathf.Pow(1f - k, 4f));
                    // 출발할 때 반대로 살짝 젖혔다가 돌고, 멈추기 직전 칸 끝을 조금 넘었다가 되돌아와 선다
                    float windup = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.2f)) * 7f;
                    float settle = Mathf.Sin(Mathf.PI * Mathf.Clamp01((k - 0.86f) / 0.14f)) * step * 0.16f;
                    _angle += windup - settle;
                    wheel.localEulerAngles = new Vector3(0f, 0f, _angle);
                    int tick = Mathf.FloorToInt((_angle + step * 0.5f) / step);
                    if (tick != lastTick)
                    {
                        lastTick = tick;
                        if (k >= 0.72f) Sound.Play("Tick", 0.30f, 0.30f, 0f);
                    }
                    int phase = Mathf.FloorToInt(t * (k < 0.7f ? 10f : 5f)) % 2;
                    for (int i = 0; i < lights.Count; i++)
                        if (lights[i] != null) lights[i].color = (i + phase) % 2 == 0 ? LightOn : LightOff;
                    yield return null;
                }
                _angle = Mathf.Repeat(start - total, 360f);
                if (wheel == null) yield break;
                wheel.localEulerAngles = new Vector3(0f, 0f, _angle);
                _spinning = false;

                bool jackpot = s.Slot.IsJackpot;
                Sound.Play(jackpot ? "Legendary" : "Great");
                if (jackpot) Haptics.Heavy(); else Haptics.Medium();
                var face = wheel.Find("Slot_" + s.Index + "/Face");
                if (face != null) UIK.Pop(face, 1.45f, 0.35f);
                if (face) ForgeUi.Play(face, UiCue.Wheel, 85f);
                if (jackpot) ForgeUi.Play(wheel, UiCue.Jackpot, 285f, delay: .025f);
                foreach (var l in lights) if (l != null) l.color = LightOn;
                // 멈춘 뒤에 지급 — 위쪽 재화가 이때 오른다
                paid = true;
                if (LuckyWheel.ClaimPending()) Outgame.Commit();
                for (float wait = jackpot ? 0.8f : 0.5f; wait > 0f; wait -= GameRoot.PlayDelta) yield return null;
                if (!p.IsOpen) yield break;

                var lines = new List<RewardLine> { s.Reward };
                lines.AddRange(s.Bonus);
                string cap = jackpot ? "대박 칸이 나왔어요!" : null;
                if (s.Bonus.Count > 0) cap = (cap != null ? cap + " " : "") + $"오늘 {s.SpunToday}번째 회전 — 누적 보상도 받았어요";
                p.Rebuild();
                LK.ShowRewards(jackpot ? "대박!" : "돌림판 보상", lines, cap);
            }
            finally
            {
                // 어느 길로 끝나도 (팝업 닫힘 · 오류) 회전 버튼이 막히지 않게 · 멈추기 전에 끝났으면 뽑힌 보상은 지금 지급
                if (_spinId == id) _spinning = false;
                if (!paid && LuckyWheel.ClaimPending()) Outgame.Commit();
            }
        }

        /// <summary>칸마다 나올 확률 (Weight 비중) — 무료 · 광고 회전 모두 같다.</summary>
        static void ShowOdds()
        {
            var slots = LuckyWheel.Slots();
            float h = 92f + slots.Count * 26f + 64f;
            var p = LobbyPopup.Show("돌림판 확률", 300f, h, pp =>
            {
                var note = LK.Txt(pp.Body, Ads.FreeRewards ? "기본 회전과 추가 회전의 확률은 같습니다" : "무료로 돌려도, 광고를 보고 돌려도 확률은 같습니다", 11, LK.BrownSoft);
                note.rectTransform.TopBand(32f, 16f, 10f, 10f);
                float y = 56f;
                foreach (var s in slots)
                {
                    var row = UIK.Panel(pp.Body, s.IsJackpot ? Pal.Hex("fff3c4") : Pal.Hex("f6ead4"), Pal.Hex("b39b78"), 7f, 1.5f, "Odds_" + s.Key);
                    LK.Outer(row).TopBand(y, 24f, 16f, 16f);
                    var ic = UIK.Pic(row.transform, LK.ItemSprite(s.RewardKey), "Icon");
                    ic.rectTransform.At(6f, 2f, 18f, 18f);
                    var nm = LK.Txt(row.transform, $"{LK.ItemName(s.RewardKey)} x{LK.Num(s.RewardValue)}" + (s.IsJackpot ? "  " + LK.C("대박", Pal.RedDark) : ""),
                                    11, LK.Brown, TextAnchor.MiddleLeft);
                    nm.rectTransform.Fill(30f, 0f, 70f, 0f);
                    nm.OneLine();
                    var pc = LK.Txt(row.transform, (LuckyWheel.Chance(s) * 100f).ToString("0.0") + "%", 11, LK.Brown, TextAnchor.MiddleRight);
                    pc.rectTransform.Fill(0f, 0f, 10f, 0f);
                    y += 26f;
                }
                var ok = UIK.Button(pp.Body, "확인", Pal.Green, Pal.GreenDark, 16, pp.Close);
                ok.Rt.AtBottom(0f, 12f, 140f, 44f);
            });
            p.Live = false;
        }

        /// <summary>부드러운 원 (돌림판 · 칸 채우기용, 가장자리 안티에일리어싱). 모험 중 돌림판(InGameScenePopup)도 쓴다.</summary>
        internal static Image Disc(Transform parent, Color c, float size, string name)
        {
            var img = UIK.Box(parent, c, 0f, name);
            img.sprite = DiscSprite();
            img.rectTransform.AtCenter(0f, 0f, size, size);
            return img;
        }

        static Sprite DiscSprite()
        {
            if (_disc != null) return _disc;
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float rad = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(rad, rad));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(rad - d) * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply();
            _disc = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            return _disc;
        }
    }
}
