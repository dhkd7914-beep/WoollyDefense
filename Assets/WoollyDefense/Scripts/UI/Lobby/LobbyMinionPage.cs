using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>미니언 탭 — 타입 5개를 세로 카드로 (UI 기획서 p.28). 카드가 충분하면 초록 막대 · 초록 버튼.</summary>
    public class LobbyMinionPage : LobbyPage
    {
        static readonly Color CardFill = Pal.Hex("f7ead2");
        static readonly Color CardLine = Pal.Hex("6b4a2f");

        public LobbyMinionPage(LobbyScreen l) : base(l) { }

        public override Color Bg => Pal.Hex("526e48");

        public override void Build(RectTransform root)
        {
            var col = LK.Column(root);
            var content = UIK.VScroll(col, out var sr, 10f, new RectOffset(12, 12, 4, 18));
            LK.RT(sr).Fill();
            Scroll = sr;

            var title = LK.Row(content, 40f);
            LK.Txt(title, "미니언", 21, Color.white, TextAnchor.MiddleCenter, true).rectTransform.Fill();

            foreach (var mt in DB.MinionTypes.OrderByDescending(row => Outgame.CanLevelUpMinion(row.MinionKey))) Card(content, mt);

            var note = LK.Row(content, 22f);
            LK.Txt(note, "미니언 카드는 상점의 장비 상자에서 얻을 수 있어요", 10, Pal.Hex("d6f0c8")).rectTransform.Fill();
        }

        void Card(RectTransform content, MinionTypeRow mt)
        {
            string key = mt.MinionKey;
            bool unlocked = Outgame.MinionUnlocked(key);
            int lv = Outgame.MinionLevel(key);
            bool max = lv >= Outgame.MaxMinionLevel;

            var def = DB.Units[key];
            bool hasTrait = def.PassiveSkillList.Length > 0 && def.Tag.Length >= 3;
            var row = LK.Row(content, hasTrait ? 125f : 88f, "Minion_" + key);
            var fill = UIK.Panel(row, CardFill, CardLine, 14f, 3f, "Card");
            LK.Outer(fill).Fill();

            var av = LK.CircleAvatar(fill.transform, key, 68f, unlocked ? Pal.Hex("93d07e") : Pal.Hex("b9b9b9"), out var face);
            av.At(10f, 7f, 68f, 68f);
            if (!unlocked) face.color = new Color(0.42f, 0.42f, 0.45f, 1f);

            string name = DB.UnitName(key);
            if (!unlocked)
            {
                LK.Txt(fill.transform, name, 15, LK.Brown, TextAnchor.MiddleLeft).rectTransform.At(90f, 12f, 170f, 22f);
                string cond = DB.Stages.TryGetValue("S_03", out var s3) ? $"‘{DB.Text(s3.NameKey)}’ 첫 클리어 시 해금" : "스테이지 클리어 시 해금";
                LK.Txt(fill.transform, cond, 10.5f, LK.BrownSoft, TextAnchor.MiddleLeft).rectTransform.At(90f, 38f, 180f, 18f);
                var lockBg = UIK.Box(fill.transform, Pal.Hex("5a4536"), 22f, "LockBg");
                lockBg.rectTransform.AtAnchor(1f, 0.5f, -40f, 0f, 44f, 44f);
                UIK.Icon(lockBg.transform, "Lock", 26f).rectTransform.AtCenter(0f, 0f, 26f, 26f);
                return;
            }

            LK.Txt(fill.transform, $"{name} <size=11>{LK.C("Lv." + lv, LK.BrownSoft)}</size>", 15, LK.Brown, TextAnchor.MiddleLeft)
              .rectTransform.At(90f, 8f, 150f, 22f);

            float bonus = Outgame.MinionLevelBonus(key);
            string bonusText = $"기본 공격력 {LK.C(LK.Pct(bonus), LK.GreenText)}";
            if (!max && DB.MinionLevels.TryGetValue(lv + 1, out var nr))
                bonusText += LK.C(" → " + LK.Pct(nr.AttackBonus / 10000f), LK.BrownSoft);
            var bt = LK.Txt(fill.transform, bonusText, 10.5f, LK.Brown, TextAnchor.MiddleLeft);
            bt.rectTransform.At(90f, 30f, 150f, 16f);
            bt.OneLine();

            if (hasTrait)
            {
                string grade = GradeUtil.Ko(def.Tag[2]);
                var trait = LK.Txt(fill.transform, grade + " · " + DB.Text(def.DescKey),
                    10.5f, LK.Brown, TextAnchor.MiddleLeft);
                trait.rectTransform.anchorMin = new Vector2(0f, 0f);
                trait.rectTransform.anchorMax = new Vector2(1f, 0f);
                trait.rectTransform.offsetMin = new Vector2(12f, 4f);
                trait.rectTransform.offsetMax = new Vector2(-12f, 40f);
            }
            var cost = Outgame.MinionLevelCost(key);
            string cardKey = Outgame.MinionCardKey(key);
            long owned = Outgame.Count(cardKey);
            long need = 0, gold = 0;
            foreach (var c in cost)
            {
                if (c.key == cardKey) need = c.n;
                else if (c.key == "Gold") gold = c.n;
            }
            bool enoughCards = need > 0 && owned >= need;
            LK.Bar(fill.transform, need > 0 ? (float)owned / need : 1f, enoughCards || max ? Pal.Green : Pal.Blue, Pal.Hex("3a2f28"), 9f)
              .At(90f, 50f, 130f, 11f);
            LK.Txt(fill.transform, max ? $"카드 {owned}" : $"카드 {owned} / {need}", 9.5f, LK.BrownSoft, TextAnchor.MiddleLeft)
              .rectTransform.At(90f, 62f, 130f, 14f);

            UIButton b;
            if (max)
            {
                b = UIK.Button(fill.transform, "최대 레벨", Pal.Gray, Pal.GrayDark, 13, null, 10f);
                b.SetEnabled(false);
            }
            else
            {
                var goldCost = new System.Collections.Generic.List<(string key, long n)> { ("Gold", gold) };
                b = LK.CostButton(fill.transform, "레벨업", goldCost, Pal.Green, Pal.GreenDark, () =>
                {
                    if (Outgame.LevelUpMinion(key)) GameRoot.I.Toast($"{DB.UnitName(key)} 공격력 {LK.Pct(bonus)} → {LK.Pct(Outgame.MinionLevelBonus(key))}");
                }, 13f);
                b.SetEnabled(Outgame.CanLevelUpMinion(key));
            }
            b.Rt.AtAnchor(1f, 0.5f, -54f, 0f, 92f, 50f);
            if (!max && Outgame.CanLevelUpMinion(key)) LK.Badge(b.Rt, "성장 가능", Pal.GreenDark, 48f, 15f).AtAnchor(0.5f, 1f, 0f, 0f, 48f, 15f);
        }
    }
}
