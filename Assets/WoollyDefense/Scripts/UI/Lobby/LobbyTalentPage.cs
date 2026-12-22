using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>특성 탭 — 계정 레벨로 열리는 3 × 3 노드 + 선택 노드 상세 (UI 기획서 p.28).</summary>
    public class LobbyTalentPage : LobbyPage
    {
        string _sel;

        public LobbyTalentPage(LobbyScreen l) : base(l) { }

        public override Color Bg => Pal.Hex("405850");

        public override void OnShow()
        {
            _sel = null;
            foreach (var t in DB.Talents)
                if (Outgame.TalentOpen(t) && Outgame.TalentLevel(t.Key) < t.MaxLevel) { _sel = t.Key; break; }
            if (_sel == null && DB.Talents.Count > 0) _sel = DB.Talents[0].Key;
        }

        static string Icon(TalentRow t)
        {
            switch (t.StatType)
            {
                case "StartRunCoin": return "Coin";
                case "Luck": return "Clover";
                case "BarricadeMaxHP": return "Fence";
                case "MaxHP": return "Heart";
                case "MinionAttack": return "Sheep:10201_SwordLam";
                case "RunCoinGain": return "Coin";
                case "TimeoutDamageReduce": return "Hourglass";
                case "ReviveBarricadeRate": return "Refresh";
                case "FreeChoiceReroll": return "Card";
                default: return "Star";
            }
        }

        static Color NodeColor(TalentRow t)
        {
            switch (t.StatType)
            {
                case "StartRunCoin": return Pal.Hex("e8c35a");
                case "Luck": return Pal.Hex("7cc46a");
                case "BarricadeMaxHP": return Pal.Hex("b48a6a");
                case "MaxHP": return Pal.Hex("e07a8a");
                case "MinionAttack": return Pal.Hex("7cc46a");
                case "RunCoinGain": return Pal.Hex("e8c35a");
                case "TimeoutDamageReduce": return Pal.Hex("6aa6e0");
                case "ReviveBarricadeRate": return Pal.Hex("f0a060");
                default: return Pal.Hex("a986e0");
            }
        }

        public override void Build(RectTransform root)
        {
            var p = Outgame.P;
            var clip = UIK.Node("GlowClip", root);   // 넓은 화면(태블릿 · 접는 폰)에서 양옆 검은 띠로 넘치지 않게
            clip.Fill();
            clip.gameObject.AddComponent<RectMask2D>();
            var glow = UIK.Box(clip, new Color(0.45f, 0.65f, 1f, 0.08f), 0f, "Glow");
            glow.sprite = SpriteLib.Circle(64);
            glow.rectTransform.AtTop(0f, 40f, 460f, 460f);

            var col = LK.Column(root);
            LK.Txt(col, "특성", 21, Color.white, TextAnchor.MiddleCenter, true).rectTransform.AtTop(0f, 2f, 200f, 30f);

            // 계정 레벨 + 경험치 바
            int lv = p.AccountLevel;
            bool maxLv = lv >= Outgame.MaxAccountLevel;
            int cur = Outgame.AccountExpForLevel(lv);
            int nxt = maxLv ? cur : Outgame.AccountExpForLevel(lv + 1);
            float frac = maxLv ? 1f : (float)(p.AccountExp - cur) / Mathf.Max(1, nxt - cur);
            LK.Txt(col, $"계정 Lv.{lv}", 13, LK.SkyText, TextAnchor.MiddleCenter, true).rectTransform.AtTop(0f, 32f, 200f, 18f);
            LK.Bar(col, frac, LK.SkyText, Pal.Hex("16203a"), 8f).AtTop(0f, 53f, 200f, 10f);
            LK.Txt(col, maxLv ? "MAX" : $"EXP {p.AccountExp - cur} / {nxt - cur}", 9, LK.Lavender).rectTransform.AtTop(0f, 64f, 200f, 13f);

            // 노드 3 × 3 — 위쪽 영역에 고르게
            var nodes = UIK.Node("Nodes", col);
            nodes.Fill(0f, 80f, 0f, 140f);
            var list = DB.Talents;
            int rows = Mathf.Max(1, (list.Count + 2) / 3);
            for (int i = 0; i < list.Count; i++)
            {
                int r = i / 3, c = i % 3;
                float ay = 1f - (r + 0.5f) / rows;
                // 같은 줄 왼쪽 노드와 선 연결 — 둘 다 열렸으면 금색
                if (c > 0)
                {
                    bool both = Outgame.TalentOpen(list[i]) && Outgame.TalentOpen(list[i - 1]);
                    var ln = UIK.Box(nodes, both ? Pal.Gold : Pal.Hex("3a4458"), 2.5f, "Line");
                    ln.rectTransform.AtAnchor(0.5f, ay, (c - 1.5f) * 112f, 10f, 52f, 6f);
                    if (both && (UIFx.Is("Talent:" + list[i].Key) || (c == 1 && UIFx.Is("Talent:" + list[i - 1].Key))))
                    {
                        float sign = UIFx.Is("Talent:" + list[i].Key) ? 1f : -1f;
                        ForgeUi.Play(ln.transform, UiCue.Quill, 29f, x: -sign * 26f, travel: new Vector2(sign * 52f, 0f));
                    }
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                int r = i / 3, c = i % 3;
                float ay = 1f - (r + 0.5f) / rows;
                Node(nodes, list[i], ay, (c - 1) * 112f);
            }

            Detail(root);
        }

        void Node(RectTransform parent, TalentRow t, float ay, float x)
        {
            bool open = Outgame.TalentOpen(t);
            int lv = Outgame.TalentLevel(t.Key);
            bool sel = _sel == t.Key;

            var holder = UIK.Node("Talent_" + t.Key, parent);
            holder.AtAnchor(0.5f, ay, x, 10f, 60f, 60f);
            if (sel)
            {
                var ring = UIK.Box(holder, new Color(1f, 0.92f, 0.4f, 0.9f), 34f, "Sel");
                ring.rectTransform.AtCenter(0f, 0f, 68f, 68f);
            }
            var outer = UIK.Box(holder, open && Outgame.CanTalent(t) ? Pal.Gold : Pal.Outline, 28f, "Node");
            outer.rectTransform.AtCenter(0f, 0f, 56f, 56f);
            var face = UIK.Box(outer.transform, open ? NodeColor(t) : Pal.Hex("645e69"), 25f, "Face");
            face.rectTransform.Fill(3f, 3f, 3f, 3f);
            var shine = UIK.Box(face.transform, new Color(1f, 1f, 1f, 0.18f), 12f, "Shine");
            shine.rectTransform.TopBand(3f, 18f, 8f, 8f);
            var ic = UIK.Icon(face.transform, open ? Icon(t) : "Lock", 30f);
            ic.rectTransform.AtCenter(0f, 0f, 30f, 30f);

            var nm = LK.Txt(parent, DB.Text(t.Key + "_Name", t.StatType), 10.5f, Color.white, TextAnchor.MiddleCenter, true);
            nm.rectTransform.AtAnchor(0.5f, ay, x, -32f, 104f, 15f);
            nm.OneLine();
            string sub = !open ? LK.C($"Lv.{t.RequireAccountLevel} 필요", LK.RedLight)
                       : lv >= t.MaxLevel ? LK.C("MAX", LK.GoldText)
                       : LK.C($"Lv.{lv}/{t.MaxLevel}", LK.GoldText);
            var subText = LK.Txt(parent, sub, 10, Color.white, TextAnchor.MiddleCenter, true);
            subText.rectTransform.AtAnchor(0.5f, ay, x, -46f, 104f, 14f);
            if (UIFx.Is("Talent:" + t.Key))
            {
                // 강화 — 노드 뒤로 그 색 빛이 번지고, 노드가 튀며 레벨 글자가 찍힌다
                var c = NodeColor(t);
                UIFx.Burst(holder, new Color(c.r, c.g, c.b, 0.9f), 150f, 0.55f);
                UIK.Pop(outer.rectTransform, 0.78f, 0.32f);
                ForgeUi.Play(holder, UiCue.Link, 108f, delay: .16f);
                UIFx.Sparkle(holder, 7, 56f, 0.04f);
                UIFx.Stamp(subText.transform, 1.9f, 0.18f, 0.08f);
            }

            if (open && Outgame.CanTalent(t)) LK.Dot(outer.rectTransform, -4f, -4f);
            string key = t.Key;
            UIK.Hit(holder, () =>
            {
                _sel = key;
                L.RebuildPage();
            });
        }

        void Detail(RectTransform root)
        {
            TalentRow t = null;
            foreach (var x in DB.Talents) if (x.Key == _sel) t = x;
            if (t == null) return;

            var col = LK.Column(root);
            var fill = UIK.Panel(col, Pal.CardCream, CardLine, 14f, 3f, "Detail");
            LK.Outer(fill).BottomBand(8f, 126f, 12f, 12f);
            int lv = Outgame.TalentLevel(t.Key);
            bool open = Outgame.TalentOpen(t);
            bool max = lv >= t.MaxLevel;

            string name = DB.Text(t.Key + "_Name", t.StatType);
            string head = max ? $"{name} <size=12>{LK.C("Lv." + lv + " (최대)", LK.BrownSoft)}</size>"
                              : $"{name} <size=12>{LK.C($"Lv.{lv} → {lv + 1}", LK.BrownSoft)}</size>";
            LK.Txt(fill.transform, head, 15, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(14f, 10f, 300f, 22f);

            string now = lv > 0 ? Outgame.TalentEffectText(t, lv) : "효과 없음";
            string eff = max ? LK.C(now, LK.GreenText) : $"{now} → {LK.C(Outgame.TalentEffectText(t, lv + 1), LK.GreenText)}";
            var et = LK.Txt(fill.transform, eff, 11.5f, LK.Brown, TextAnchor.MiddleLeft);
            et.rectTransform.At(14f, 36f, 300f, 24f);
            et.OneLine();
            if (UIFx.Is("Talent:" + t.Key)) UIK.Pop(et.transform, 1.15f, 0.28f, 0.1f);

            LK.Txt(fill.transform, $"계정 Lv.{t.RequireAccountLevel}부터 · 최대 Lv.{t.MaxLevel}", 9.5f, LK.BrownSoft, TextAnchor.MiddleLeft)
              .rectTransform.At(14f, 78f, 180f, 16f);

            UIButton b;
            string key = t.Key;
            if (!open)
            {
                b = UIK.Button(fill.transform, $"계정 Lv.{t.RequireAccountLevel}", Pal.Gray, Pal.GrayDark, 13, null, 10f);
                b.SetEnabled(false);
            }
            else if (max)
            {
                b = UIK.Button(fill.transform, "최대", Pal.Gray, Pal.GrayDark, 15, null, 10f);
                b.SetEnabled(false);
            }
            else
            {
                var cost = new List<(string key, long n)> { (t.CostKey, Outgame.TalentCost(t)) };
                b = LK.CostButton(fill.transform, "강화", cost, Pal.Green, Pal.GreenDark, () =>
                {
                    TalentRow row = null;
                    foreach (var x in DB.Talents) if (x.Key == key) row = x;
                    bool upgraded = false;
                    if (row != null) UIFx.With("Talent:" + key, () => upgraded = Outgame.UpgradeTalent(row));
                    if (upgraded)
                    {
                        int newLevel = Outgame.TalentLevel(key);
                        GameRoot.I.Toast($"{name} Lv.{newLevel - 1} → {newLevel} · {Outgame.TalentEffectText(row, newLevel)}", icon: SpriteLib.Icon("TabTalent"));
                    }
                }, 14f);
                b.SetEnabled(Outgame.CanTalent(t));
            }
            b.Rt.AtAnchor(1f, 0f, -66f, 34f, 112f, 50f);
        }

        static readonly Color CardLine = Pal.Hex("6b4a2f");
    }
}
