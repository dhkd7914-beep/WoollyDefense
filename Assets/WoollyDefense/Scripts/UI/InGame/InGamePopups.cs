using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>인게임 팝업 — 판정 · 선택지 · 칸 초과 · 결과 · 일시 정지 · 획득 선택지 · 미니언 정보 · 보스 등장.</summary>
    public partial class InGameScreen
    {
        RectTransform _judge, _choice, _overflow, _result, _pause, _acquired, _minionInfo, _detail;
        UIButton _confirmChoice;
        Text _choiceHint, _replaceHint;
        RectTransform _selectedChoiceIcon;
        UIButton _confirmReplace;
        int _replaceSlot = -1;
        bool _skipJudge;
        int _selectedCard = -1;
        bool _defeatShown;

        RectTransform Popup(string name, float alpha = 0.74f)
        {
            var root = UIK.Node(name, GameRoot.I.PopupLayer);
            root.Fill();
            UIK.Dim(root, alpha);
            return root;
        }

        static void Close(ref RectTransform rt)
        {
            if (rt != null) Object.Destroy(rt.gameObject);
            rt = null;
        }

        void RefreshPrompts()
        {
            // 판정
            if (RC.Phase == RunPhase.Judging && RC.Judge != null && !_judgeShown) ShowJudge(RC.Judge);
            // 선택지
            if (RC.Choice != null)
            {
                var key = string.Join(",", RC.Choice.Cards.Select(c => c.Key)) + RC.Choice.AdRerollsLeft + RC.S.FreeRerolls;
                if (key != _lastChoiceKey) { _lastChoiceKey = key; ShowChoice(); }
            }
            else if (_choice != null) { Close(ref _choice); _lastChoiceKey = null; }
            // 만남 이벤트 (v1.0, InGameScenePopup.cs) — 판정 연출이 끝난 뒤에 띄운다
            RefreshScene(_judgeShown);
            // 칸 초과
            if (RC.Overflow != null)
            {
                if (!RC.Overflow.ReplaceMode && !_overflowShown) ShowOverflow();
            }
            else
            {
                if (_overflow != null) Close(ref _overflow);
                _overflowShown = false;
                if (View != null && View.ReplaceMode) { View.ReplaceMode = false; SetReplaceBanner(false); }
            }
            // 패배 → 광고 부활
            if (RC.AwaitingRevive && !_defeatShown) { _defeatShown = true; ShowDefeat(); }
        }

        // ------------------------------------------------------------------ 다음날 판정 (UI 기획서 p.19)

        void ShowJudge(JudgePrompt jp)
        {
            _judgeShown = true;
            _judge = Popup("Judge", 0.6f);
            var rib = UIK.Ribbon(_judge, "오늘의 운명은?", Pal.Orange, Pal.OrangeDark);
            rib.AtCenter(0f, 178f, 250f, 46f);
            var tiles = new RectTransform[3];
            var outlines = new Image[3];
            string[] names = { "실패", "보통", "대성공" };
            Color[] cols = { Pal.Red, Pal.Green, Pal.Gold };
            Color[] darks = { Pal.RedDark, Pal.GreenDark, Pal.GoldDark };
            float[] rates = { jp.Fail, jp.Normal, jp.Great };
            for (int i = 0; i < 3; i++)
            {
                bool locked = i == 0 && jp.FailLocked;
                var o = UIK.Box(_judge, Pal.Outline, 12f, "Tile");
                o.rectTransform.AtCenter((i - 1) * 112f, 92f, 98f, 98f);
                outlines[i] = o;
                var band = UIK.Box(o.transform, locked ? Pal.GrayDark : darks[i], 10f, "Band");
                band.rectTransform.Fill(3, 3, 3, 3);
                var face = UIK.Box(o.transform, locked ? Pal.Gray : cols[i], 10f, "Face");
                face.rectTransform.Fill(3, 3, 3, 8);
                var t = UIK.Label(face.transform, names[i], 20, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline, 1.6f);
                t.rectTransform.TopBand(14f, 30f);
                var p = UIK.Label(face.transform, locked ? "잠김" : $"예시 {Mathf.RoundToInt(rates[i] * 100f)}%", 12, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                p.rectTransform.TopBand(52f, 22f);
                if (locked)
                {
                    var lk = UIK.Icon(o.transform, "Lock", 26f);
                    lk.rectTransform.AtCenter(34f, 34f, 26f, 26f);
                }
                tiles[i] = o.rectTransform;
            }
            var hint = UIK.Label(_judge, jp.FailLocked ? "연속 실패 방지 · 오늘은 실패가 나오지 않습니다" : "행운 스탯이 높을수록 대성공 확률 증가", 11, Color.white, TextAnchor.MiddleCenter, false);
            hint.rectTransform.AtCenter(0f, 26f, 320f, 20f);
            foreach (var t in tiles) UIK.Pop(t, 0.5f, 0.3f);
            _skipJudge = false;
            if (!JudgeStamp)
            {
                var skip = UIK.Button(_judge, "결과 보기", Pal.Gray, Pal.GrayDark, 13, () => _skipJudge = true);
                skip.Rt.AtCenter(0f, -50f, 124f, 44f);
            }
            UIK.Run(JudgeAnim(jp, tiles, outlines));
        }

        /// <summary>GameRule JudgeSkip = 1 — 룰렛을 돌리지 않고 결과 칸에 바로 도장 (비교작처럼 운은 결과로 보여 주고 기다리게 하지 않음).</summary>
        static bool JudgeStamp => DB.RuleInt("JudgeSkip", 0) == 1;

        IEnumerator JudgeAnim(JudgePrompt jp, RectTransform[] tiles, Image[] outlines)
        {
            float sp = Speed;
            int target = (int)jp.Result;
            bool stamp = JudgeStamp;
            if (stamp)
            {
                // 칸 세 개가 튀어나오는 동안만 잠깐 보여 주고 바로 결과
                _skipJudge = true;
                yield return new WaitForSecondsRealtime(0.15f / sp);
            }
            float t = 0f;
            float spinEnd = 2.6f / sp;
            int cur = 0;
            float next = 0.35f / sp;
            // 하이라이트가 타일을 돌며 점점 느려지다가 결과에서 멈춤 (결과는 이미 정해져 있음)
            while (t < spinEnd && !_skipJudge)
            {
                if (_pause != null) { yield return null; continue; }   // 일시 정지 중에는 연출도 멈춤
                t += Time.unscaledDeltaTime;
                if (t >= next)
                {
                    cur = (cur + 1) % 3;
                    if (cur == 0 && jp.FailLocked) cur = 1;
                    Sound.Play("Tick", 0.5f, 0.02f, 0f);
                    float k = t / spinEnd;
                    next = t + Mathf.Lerp(0.07f, 0.32f, k * k) / sp;
                }
                for (int i = 0; i < 3; i++)
                {
                    if (outlines[i] == null) yield break;
                    bool on = i == cur;
                    outlines[i].color = on ? Pal.Hex("fff07a") : Pal.Outline;
                    tiles[i].localScale = Vector3.one * (on ? 1.06f : 1f);
                }
                yield return null;
            }
            for (int i = 0; i < 3; i++)
            {
                if (outlines[i] == null) yield break;
                outlines[i].color = i == target ? Pal.Hex("fff07a") : Pal.Outline;
                tiles[i].localScale = Vector3.one * (i == target ? 1.18f : 0.92f);
                if (i != target) UIK.Group(tiles[i]).alpha = 0.55f;
            }
            var arrow = UIK.Icon(tiles[target], "ArrowDown", 28f);
            arrow.rectTransform.AtCenter(0f, 72f, 28f, 28f);
            arrow.color = Pal.Gold;
            if (stamp)
            {
                // 결과 도장 — 칸 위에 비스듬히 찍힘
                string word = jp.Result == JudgeResult.Great ? "대성공!" : jp.Result == JudgeResult.Fail ? "실패…" : "보통";
                var ink = jp.Result == JudgeResult.Great ? Pal.Gold : jp.Result == JudgeResult.Fail ? Pal.Red : Pal.Green;
                // 칸 제목은 그대로 두고, 아래 확률 줄을 색 스티커로 덮어 찍는다 (글자가 겹쳐 보이지 않게)
                var plate = UIK.Box(tiles[target], ink, 8f, "Stamp");
                plate.rectTransform.AtCenter(0f, -24f, 104f, 34f);
                plate.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 7f);
                var mark = UIK.Label(plate.transform, word, jp.Result == JudgeResult.Normal ? 19 : 21, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline, 2f);
                mark.rectTransform.Fill();
                UIK.Pop(plate.rectTransform, 1.8f, 0.16f);
            }
            if (jp.Result == JudgeResult.Great) UIK.Flash(_flash, new Color(1f, 0.85f, 0.3f, 0.6f), 0.6f);
            Sound.Play(jp.Result == JudgeResult.Great ? "Great" : jp.Result == JudgeResult.Fail ? "Fail" : "Normal");
            if (jp.Result == JudgeResult.Fail) Haptics.Medium();
            // 도장은 보통이면 짧게, 대성공 · 실패는 읽을 만큼
            yield return new WaitForSecondsRealtime((stamp ? (jp.Result == JudgeResult.Normal ? 0.45f : 0.7f) : 0.4f) / sp);
            Close(ref _judge);
            _judgeShown = false;
            RC.ConfirmJudge();
        }

        // ------------------------------------------------------------------ 선택지 (UI 기획서 p.20)

        void ShowChoice()
        {
            Close(ref _choice);
            var cp = RC.Choice;
            _selectedCard = -1;
            _choice = Popup("Choice");
            bool upper = cp.Upper;
            if (upper)
            {
                // 대성공 · 보스 보상 — 영웅 뒤 금빛 후광 (컨셉 기획서 p.29)
                var halo = UIK.Pic(_choice, SpriteLib.Fx("Glow"));
                halo.color = new Color(1f, 0.85f, 0.3f, 0.85f);
                halo.rectTransform.AtCenter(-116f, 166f, 150f, 150f);
                halo.raycastTarget = false;
                UIK.Run(SpinHalo(halo.rectTransform));
            }
            var hero = UIK.Pic(_choice, SpriteLib.Portrait(RC.S.HeroDef.Key));
            hero.rectTransform.AtCenter(-116f, 166f, 85f, 85f);
            var title = cp.Group.Key == "CG_Start" ? "출정 — 함께 싸울 양 고르기"
                : cp.Source == ChoiceSource.Boss || cp.Group.Key == "CG_Boss" ? (RC.LastOutcome == Battle.BattleOutcome.Cleared ? "보스 처치! 상위 선택지" : "보스 퇴각 · 상위 선택지")
                : cp.Source == ChoiceSource.WaveClear ? (upper ? "웨이브 보상! 상위 선택지" : "웨이브 보상 선택지")
                : upper ? "대성공! 상위 선택지" : "선택지";
            var bubble = UIK.Panel(_choice, Pal.Cream, Pal.Outline, 8f, 2f, "Speech");
            LobbyKit.Outer(bubble).AtCenter(29f, 166f, 220f, 45f);
            var tail = UIK.Box(bubble.transform, Pal.Cream, 0f, "Tail");
            tail.rectTransform.At(-4f, 22f, 9f, 9f);
            tail.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var prompt = UIK.Label(bubble.transform, title, 15f, Pal.Ink);
            prompt.rectTransform.Fill(9f, 1f, 9f, 1f);
            prompt.OneLine();

            for (int i = 0; i < cp.Cards.Count; i++) BuildChoiceCard(cp.Cards[i], i, upper);

            bool free = RC.NextRerollFree;
            string rlabel = free ? $"무료 리롤 ({RC.S.FreeRerolls})" : cp.AdRerollsLeft > 0 ? "리롤 (광고)" : "리롤 없음";
            var rr = UIK.Button(_choice, rlabel, free ? Pal.Blue : Pal.Gray, free ? Pal.BlueDark : Pal.GrayDark, 13, () =>
            {
                // 특성 무료 리롤이 먼저, 없으면 광고 (AdPlacement AD_Reroll)
                if (RC.NextRerollFree) RC.RerollChoice();
                else if (RC.CanReroll) Ads.ShowRewarded("AD_Reroll", () => RC.RerollChoice(), msg => GameRoot.I.Toast(msg));
            }, 10f);
            rr.Rt.AtCenter(-80f, -234f, 146f, 44f);
            _confirmChoice = UIK.Button(_choice, "선택 확정", Pal.Green, Pal.GreenDark, 15, () =>
            {
                if (RC.Choice != cp || _selectedCard < 0) return;
                if (!Outgame.P.ChoiceCoachSeen) { Outgame.P.ChoiceCoachSeen = true; Outgame.Save(); }
                var selected = cp.Cards[_selectedCard];
                var screen = RectTransformUtility.WorldToScreenPoint(null, _selectedChoiceIcon.TransformPoint(_selectedChoiceIcon.rect.center));
                var origin = GameRoot.I.Cam.ScreenToWorldPoint(screen);
                RC.PickChoice(_selectedCard);
                View.ChoiceApplied(selected, ChoiceIcon(selected), origin);
            });
            _confirmChoice.Rt.AtCenter(80f, -234f, 146f, 44f);
            _confirmChoice.SetEnabled(false);
            rr.SetEnabled(RC.CanReroll);
            if (!free && cp.AdRerollsLeft > 0)
            {
                var pl = UIK.Icon(rr.Face.transform, "Play", 18f);
                pl.rectTransform.At(8f, 7f, 18f, 18f);
            }
            _choiceHint = UIK.Label(_choice, Outgame.P.ChoiceCoachSeen ? "" : "함께 싸울 카드를 한 장 고르세요", 10, new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleCenter, false);
            _choiceHint.rectTransform.AtCenter(0f, -200f, 300f, 16f);
        }

        static System.Collections.IEnumerator SpinHalo(RectTransform rt)
        {
            float t = 0f;
            while (rt != null)
            {
                t += Time.unscaledDeltaTime;
                float s = 1f + Mathf.Sin(t * 3f) * 0.06f;
                rt.localScale = new Vector3(s, s, 1f);
                yield return null;
            }
        }

        string AttackPreview(ChoiceRow card)
        {
            foreach (string key in card.EffectKeys)
            {
                if (!DB.RunEffects.TryGetValue(key, out var fx) || fx.StatType != "MinionAttack" || fx.ApplyType != "Rate") continue;
                foreach (var unit in RC.S.Board.All())
                {
                    if ((fx.Target != "Minion" && unit.Type.SkillTag != fx.Target) || unit.Def.TargetPriority == "Barricade") continue;
                    float current = RC.S.MinionAttack(unit);
                    float future = unit.Def.Attack * RunState.StarMul(unit.Star)
                        * Mathf.Max(0f, 1f + RC.S.MinionAtkBonus(unit) + fx.Value / 10000f);
                    return $"{unit.Name} ★{unit.Star} 공격력  {current:0} → {future:0}";
                }
            }
            return null;
        }

        void BuildChoiceCard(ChoiceRow c, int i, bool upper)
        {
            var outer = UIK.Box(_choice, upper ? Pal.GoldDark : Pal.CardCreamLine, 12f, "Card");
            outer.raycastTarget = true;
            outer.rectTransform.AtCenter(0f, 78f - i * 108f, 320f, 104f);
            var face = UIK.Box(outer.transform, upper ? Pal.Hex("fff4cf") : Pal.CardCream, 10f, "Face");
            face.rectTransform.Fill(3, 3, 3, 3);
            var iconBg = UIK.Box(face.transform, Pal.Hex("e5d2a9"), 7f, "IconBg");
            iconBg.rectTransform.At(9f, 9f, 66f, 66f);
            var ic = UIK.Pic(iconBg.transform, ChoiceIcon(c));
            ic.rectTransform.Fill(5, 5, 5, 5);
            var name = UIK.Label(face.transform, DB.Text(c.NameKey, c.Key), 14, Pal.Ink, TextAnchor.UpperLeft);
            name.rectTransform.At(84f, 7f, 160f, 20f);
            name.OneLine();

            // 선택지 트리 — 단계 (●●○ 2단계) · 조합 재료
            float descY = 31f;
            var tier = ChoiceTierLine(c);
            if (tier != null)
            {
                var tl = UIK.Label(face.transform, tier, 9.5f, c.Category == "Fusion" ? Pal.PurpleDark : Pal.BlueDark, TextAnchor.UpperLeft);
                tl.rectTransform.At(84f, 27f, 222f, 13f);
                tl.OneLine();
                descY = 41f;
            }
            var desc = UIK.Label(face.transform, DB.Text(c.DescKey, ""), 10.5f, Pal.InkSoft, TextAnchor.UpperLeft, false);
            desc.rectTransform.At(84f, descY, 222f, 80f - descY);
            desc.fontStyle = FontStyle.Bold;
            var (tagText, tagCol) = ChoiceTag(c, upper);
            var tag = UIK.Panel(face.transform, tagCol, Pal.Outline, 7f, 1.5f, "Tag");
            ((RectTransform)tag.transform.parent).At(314f - 8f - Mathf.Max(52f, tagText.Length * 10f + 10f) - 3f, 7f, Mathf.Max(52f, tagText.Length * 10f + 10f), 18f);
            var tt = UIK.Label(tag.transform, tagText, 9, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            tt.rectTransform.Fill();
            // 교체 · 선행 완료 · 다음 단계
            var chain = ChoiceChainLine(c);
            if (chain != null)
            {
                var r = UIK.Label(face.transform, chain, 9, Pal.InkSoft, TextAnchor.LowerLeft);
                r.rectTransform.At(84f, 81f, 222f, 13f);
                r.OneLine();
            }
            if (upper)
            {
                var up = UIK.Panel(face.transform, Pal.Red, Pal.Outline, 7f, 1.5f, "Upper");
                ((RectTransform)up.transform.parent).At(4f, 4f, 36f, 16f);
                var ut = UIK.Label(up.transform, "상위", 9, Color.white);
                ut.rectTransform.Fill();
            }
            int idx = i;
            UIK.Hit(outer.rectTransform, () =>
            {
                _confirmChoice.SetEnabled(true);
                if (!Outgame.P.ChoiceCoachSeen) UIK.Pop(_confirmChoice.Rt, 0.86f, 0.22f);
                _choiceHint.text = Outgame.P.ChoiceCoachSeen ? "" : "선택 확정을 눌러 데려가세요";
                _selectedChoiceIcon = ic.rectTransform;
                _selectedCard = idx;
                var preview = AttackPreview(c);
                if (preview != null) _choiceHint.text = preview;
                foreach (Transform ch in _choice)
                    if (ch.name == "Card") ch.GetComponent<Image>().color = upper ? Pal.GoldDark : Pal.CardCreamLine;
                outer.color = Pal.Green;
                UIK.Pop(outer.rectTransform, 0.95f, 0.15f);
            });
            UIK.Pop(outer.rectTransform, 0.7f, 0.25f, 0.06f * i);
        }

        static (string, Color) ChoiceTag(ChoiceRow c, bool upper)
        {
            switch (c.Category)
            {
                case "HeroSkill": return (c.CardTagText ?? "영웅 기술", upper ? Pal.Red : Pal.Blue);
                case "MinionSkill": return (c.CardTagText ?? "미니언 기술", upper ? Pal.Red : Pal.GreenDark);
                case "Stat": return (c.CardTagText ?? "스탯", upper ? Pal.Red : Pal.OrangeDark);
                case "Summon": return (c.CardTagText ?? "소환", Pal.GreenDark);
                case "Fusion": return (c.CardTagText ?? "조합 기술", Pal.PurpleDark);
                default: return (c.CardTagText ?? "특수", upper ? Pal.Red : Pal.Purple);
            }
        }

        /// <summary>카드 이름 아래 단계 줄 — "●●○ 2단계" · 보조 · 조합 재료. 트리 밖 카드는 null.</summary>
        static string ChoiceTierLine(ChoiceRow c)
        {
            if (c.Tier >= 4)
                return "조합 · " + string.Join(" + ", (c.RequireChoices ?? new string[0]).Select(ChoiceTree.ChoiceName));
            if (c.Tier < 1 || string.IsNullOrEmpty(c.Family)) return null;
            int max = Mathf.Max(c.Tier, ChoiceTree.MainTiers(c.Family));
            string pips = new string('●', c.Tier) + new string('○', max - c.Tier);
            return $"{pips}  {c.Tier}단계{(ChoiceTree.IsSide(c) ? " 보조" : c.Tier == max ? " 완성" : "")} · {ChoiceTree.FamilyName(c.Family)}";
        }

        /// <summary>카드 아래 한 줄 — 교체되는 기술 · 선행 완료 · 다음 단계 미리보기.</summary>
        string ChoiceChainLine(ChoiceRow c)
        {
            var parts = new System.Collections.Generic.List<string>();
            var rep = RC.ReplaceTargetName(c);
            if (rep != null) parts.Add($"<color=#{ColorUtility.ToHtmlStringRGB(Pal.BlueDark)}>교체: {rep}</color>");
            else if (c.Tier < 4 && ChoiceTree.HasChoicePrereq(c))
                parts.Add($"<color=#{ColorUtility.ToHtmlStringRGB(Pal.GreenDark)}>선행 완료: {string.Join(" + ", (c.RequireChoices ?? new string[0]).Select(ChoiceTree.ChoiceName))}</color>");
            var next = ChoiceTree.FollowUpsOf(c.Key).Where(f => f.Family == c.Family).Take(2)
                .Select(f => ChoiceTree.ChoiceName(f.Key) + (f.RequireMinStar > 0 ? $" ({f.RequireMinStar}성)" : "") + (f.Tier >= 4 ? " (조합)" : "")).ToList();
            if (next.Count > 0) parts.Add("다음: " + string.Join(" · ", next));
            return parts.Count > 0 ? string.Join("   ", parts) : null;
        }

        public static Sprite ChoiceIcon(ChoiceRow c)
        {
            if (c.Category == "MinionSkill" || c.Category == "Fusion" || (c.Category == "Summon" && DB.MinionTypeByTag.ContainsKey(c.TagTarget ?? "")))
                return SpriteLib.Portrait(DB.MinionTypeByTag[c.TagTarget].MinionKey);
            var k = (c.SkillKey ?? "") + "|" + string.Join(",", c.EffectKeys);
            if (k.Contains("Lightning")) return SpriteLib.Fx("PJ_Lightning");
            if (k.Contains("Explosion")) return SpriteLib.Fx("PJ_Explosion");
            if (k.Contains("Illusion")) return SpriteLib.Fx("PJ_Illusion");
            if (k.Contains("Frost")) return SpriteLib.Fx("PJ_Ice");
            if (k.Contains("Shockwave")) return SpriteLib.Fx("PJ_Shockwave");
            if (k.Contains("Pierce")) return SpriteLib.Fx("PJ_SwordWavePierce");
            if (k.Contains("Regen") || k.Contains("MaxHp") || k.Contains("Heal")) return SpriteLib.Icon("Heart");
            if (k.Contains("Combo")) return SpriteLib.Fx("PJ_HeroSlash");
            if (k.Contains("SteelFence") || k.Contains("Barricade")) return SpriteLib.Icon("Fence");
            if (k.Contains("QuickFix")) return SpriteLib.Icon("Hammer");
            if (k.Contains("Aspd")) return SpriteLib.Icon("Speed");
            if (k.Contains("Crit") || k.Contains("StarUp")) return SpriteLib.Icon("Star");
            if (k.Contains("Luck") || k.Contains("NoFail")) return SpriteLib.Icon("Clover");
            if (k.Contains("Coin")) return SpriteLib.Icon("Coin");
            if (k.Contains("Summon")) return SpriteLib.Portrait("10102_BowLam");
            return SpriteLib.Icon("Sword");
        }

        // ------------------------------------------------------------------ 칸 초과 (UI 기획서 p.22)

        void ShowOverflow()
        {
            _overflowShown = true;
            Close(ref _overflow);
            var m = RC.Overflow.NewMinion;
            _overflow = Popup("Overflow");
            var panel = UIK.Panel(_overflow, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, 10f, 300f, 250f);
            var rib = UIK.Ribbon(_overflow, "칸이 가득 찼어요", Pal.Orange, Pal.OrangeDark, 220f);
            rib.AtCenter(0f, 135f, 220f, 42f);
            var p = UIK.Pic(panel.transform, SpriteLib.Portrait(m.UnitKey));
            p.rectTransform.AtTop(0f, 26f, 90f, 90f);
            var n = UIK.Label(panel.transform, $"{m.Name}  ★{m.Star}", 15, Pal.Ink);
            n.rectTransform.TopBand(118f, 22f);
            var d = UIK.Label(panel.transform, "같은 타입 · 같은 성급 미니언이 부족해 머지할 수 없습니다.\n기존 미니언과 교체하거나, 새 미니언을 판매하세요.", 10.5f, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            d.rectTransform.TopBand(142f, 36f, 14f, 14f);
            var rep = UIK.Button(panel.transform, "교체하기", Pal.Orange, Pal.OrangeDark, 15, () =>
            {
                RC.OverflowBeginReplace(true);
                View.ReplaceMode = true;
                Close(ref _overflow);
                SetReplaceBanner(true);
            });
            rep.Rt.AtBottom(-68f, 14f, 124f, 46f);
            int sell = DB.SellValue(m.Star);
            var sl = UIK.Button(panel.transform, "판매하기", Pal.Green, Pal.GreenDark, 15, () => RC.OverflowSell());
            sl.Rt.AtBottom(68f, 14f, 124f, 46f);
            var st = UIK.Label(sl.Rt, $"양털 +{sell}", 9, Color.white, TextAnchor.LowerCenter, true, Pal.Outline);
            st.rectTransform.Fill(0, 0, 0, 7);
            sl.Label.rectTransform.Fill(4, 0, 4, 14);
            UIK.Pop(prt, 0.8f);
        }

        void SetReplaceBanner(bool on)
        {
            if (!on)
            {
                if (_replaceBanner != null) Object.Destroy(_replaceBanner.gameObject);
                _replaceBanner = null;
                return;
            }
            if (_replaceBanner != null) return;
            // 하단 패널 (스탯 · 기록 · 다음날 버튼) 자리에 띄운다 — 전투 영역 위쪽에 두면 맵에 따라 맨 윗줄 칸의 양을 가려 고르기 어렵다
            var b = UIK.Panel(_bottom, Pal.PanelDark.A(0.97f), Pal.Outline, 10f);
            _replaceBanner = (RectTransform)b.transform.parent;
            _replaceBanner.Fill(6f, 0f, 6f, 4f);
            var incoming = RC.Overflow.NewMinion;
            _replaceSlot = -1;
            UIK.Pic(b.transform, SpriteLib.Portrait(incoming.UnitKey)).rectTransform.At(8f, 4f, 38f, 38f);
            _replaceHint = UIK.Label(b.transform, $"{incoming.Name} ★{incoming.Star} · 교체할 양을 고르세요", 12, Color.white);
            _replaceHint.rectTransform.TopBand(4f, 36f, 48f, 4f);
            _confirmReplace = UIK.Button(b.transform, "교체 확정", Pal.Green, Pal.GreenDark, 13, () =>
            {
                if (_replaceSlot < 0 || RC.Overflow == null) return;
                View.ReplaceMode = false;
                RC.OverflowReplace(_replaceSlot);
                SetReplaceBanner(false);
            });
            _confirmReplace.Rt.AtBottom(-50f, 12f, 170f, 50f);
            _confirmReplace.SetEnabled(false);
            var cancel = UIK.Button(b.transform, "취소", Pal.Gray, Pal.GrayDark, 11, () =>
            {
                View.ReplaceMode = false;
                RC.OverflowBeginReplace(false);
                SetReplaceBanner(false);
                _overflowShown = false;
                RefreshPrompts();
            }, 7f);
            cancel.Rt.anchorMin = cancel.Rt.anchorMax = new Vector2(1f, 0f);
            cancel.Rt.pivot = new Vector2(1f, 0f);
            cancel.Rt.anchoredPosition = new Vector2(-14f, 12f);
            cancel.Rt.sizeDelta = new Vector2(92f, 50f);
        }

        // ------------------------------------------------------------------ 보스 등장 (UI 기획서 p.23)

        void ShowBossBanner(string unitKey, string name)
        {
            var root = UIK.Node("BossBanner", _battleArea);
            _bossBanner = root;
            root.AtCenter(0f, 40f, 480f, 74f);
            root.localRotation = Quaternion.Euler(0f, 0f, 6f);
            var band = UIK.Box(root, Pal.Outline, 0f, "Band");
            band.rectTransform.Fill();
            var inner = UIK.Box(band.transform, Pal.Hex("c8352c"), 0f, "Inner");
            inner.rectTransform.Fill(0, 4, 0, 4);
            var dia = UIK.Box(root, Pal.Outline, 6f, "Dia");
            dia.rectTransform.AtCenter(-118f, 0f, 50f, 50f);
            dia.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var diaIn = UIK.Box(dia.transform, Pal.PurpleDark, 5f, "In");
            diaIn.rectTransform.Fill(3, 3, 3, 3);
            var sk = UIK.Icon(root, "Skull", 30f);
            sk.rectTransform.AtCenter(-118f, 0f, 30f, 30f);
            var t1 = UIK.Label(root, $"BOSS WAVE · {RC.S.Day}일차", 12, Pal.Hex("ffd6d0"), TextAnchor.MiddleLeft, true, Pal.Outline);
            t1.rectTransform.AtCenter(10f, 14f, 200f, 18f);
            var t2 = UIK.Label(root, name, 22, Color.white, TextAnchor.MiddleLeft, true, Pal.Outline, 1.8f);
            t2.rectTransform.AtCenter(10f, -10f, 200f, 30f);
            UIK.Run(BannerAnim(root));
        }

        IEnumerator BannerAnim(RectTransform root)
        {
            float e = 0f;
            var cg = UIK.Group(root);
            while (e < 3f && root != null)
            {
                e += Time.unscaledDeltaTime;
                float x = e < 0.3f ? Mathf.Lerp(-420f, 0f, e / 0.3f) : e > 2.8f ? Mathf.Lerp(0f, 420f, (e - 2.8f) / 0.2f) : 0f;
                root.anchoredPosition = new Vector2(x, 40f);
                cg.alpha = e > 2.8f ? 1f - (e - 2.8f) / 0.2f : 1f;
                yield return null;
            }
            if (root != null) Object.Destroy(root.gameObject);
        }

        // ------------------------------------------------------------------ 미니언 정보 (길게 누르기, UI 기획서 p.16)

        int _infoSlot = -1;

        void ShowMinionInfo(int slot)
        {
            _infoSlot = slot;
            if (_minionInfo != null) Object.Destroy(_minionInfo.gameObject);
            var m = RC.S.Board.Slots[slot];
            if (m == null) return;
            var s = RC.S;
            var w = RC.Battle;
            Battle.MinionUnit mu = w?.Minions.FirstOrDefault(x => x.Slot == slot);
            float atk = mu != null ? w.MinionAttacker(mu).Atk : s.MinionAttack(m);
            float aspd = mu != null ? w.MinionAttackSpeedNow(mu) : s.MinionAttackSpeed(m);
            float crit = s.MinionCrit(m);
            float range = m.Def.AttackRange / 10000f;

            var panel = UIK.Panel(_floatLayer, Pal.Cream, Pal.Outline, 12f, 2.5f, "MinionInfo");
            _minionInfo = (RectTransform)panel.transform.parent;
            _minionInfo.anchorMin = _minionInfo.anchorMax = new Vector2(0.5f, 0.5f);
            _minionInfo.pivot = new Vector2(0.5f, 0f);
            var linked = ChoiceTree.LinkedKeys();
            var skills = s.RunSkills.Where(k => DB.Skills.TryGetValue(k, out var sk) && sk.Owner == m.Type.SkillTag && !linked.Contains(k)).ToList();
            float h = 150f + (skills.Count > 0 ? 24f * skills.Count + 6f : 0f);
            _minionInfo.sizeDelta = new Vector2(230f, h);

            var por = UIK.Pic(panel.transform, SpriteLib.Portrait(m.UnitKey));
            por.rectTransform.At(6f, 4f, 50f, 50f);
            var nm = UIK.Label(panel.transform, $"{m.Name}  <color=#c4902a>★{m.Star}</color>", 14, Pal.Ink, TextAnchor.MiddleLeft);
            nm.rectTransform.At(60f, 6f, 160f, 20f);
            string atkType = m.Def.AttackType == "Melee" ? "근거리 단일" : m.Def.AttackType == "Area" ? "원거리 범위" : m.Def.AttackType == "Support" ? "보조 (회복)" : "원거리 단일";
            int need = MinionBoard.MergeNeeded(m.Star);
            string progress = need == 0 ? "최대 성급" : $"합성 {s.Board.SameCount(m)}/{need}";
            var sub = UIK.Label(panel.transform, $"{atkType} · {progress}", 10, Pal.InkSoft, TextAnchor.MiddleLeft, false);
            sub.rectTransform.At(60f, 28f, 160f, 16f);

            string[] labels = { m.Def.TargetPriority == "Barricade" ? "회복량" : "공격력", "공격 속도", "사거리", "치명타" };
            string[] vals =
            {
                m.Def.TargetPriority == "Barricade" ? Mathf.RoundToInt(m.Def.Attack * RunState.StarMul(m.Star) * s.RepairMul).ToString() : Mathf.RoundToInt(atk).ToString(),
                $"{aspd:0.00}/초",
                m.Def.TargetPriority == "Barricade" ? "전체" : $"{range:0.#}m",
                $"{crit * 100f:0}%",
            };
            for (int i = 0; i < 4; i++)
            {
                var cell = UIK.Box(panel.transform, Pal.Hex("efe2c4"), 7f, "Stat");
                cell.rectTransform.At(6f + i * 54f, 58f, 50f, 40f);
                var l = UIK.Label(cell.transform, labels[i], 8.5f, Pal.InkSoft, TextAnchor.UpperCenter, false);
                l.rectTransform.Fill(0, 4, 0, 0);
                var v = UIK.Label(cell.transform, vals[i], 12, Pal.Ink, TextAnchor.LowerCenter);
                v.rectTransform.Fill(0, 0, 0, 5);
                v.OneLine();
            }
            s.Loadout.MinionLevelBonus.TryGetValue(m.Type.SkillTag, out var lvb);
            float bonus = s.MinionAtkBonus(m) - lvb;
            var f = UIK.Label(panel.transform, $"기본 {m.Def.Attack} × 성급 {RunState.StarMul(m.Star):0.#} × (1 + 레벨 {lvb * 100f:0}% + 미니언 공격력 {bonus * 100f:0}%)", 9, Pal.InkSoft, TextAnchor.MiddleLeft, false);
            f.rectTransform.At(8f, 102f, 216f, 30f);
            float y = 134f;
            foreach (var k in skills)
            {
                var sk = DB.Skills[k];
                var card = UIK.Box(panel.transform, Pal.Hex("cdeec2"), 6f, "Skill");
                card.rectTransform.At(6f, y, 218f, 21f);
                var st = UIK.Label(card.transform, $"{DB.Text(sk.NameKey)} — {DB.Text(sk.DescKey)}", 9, Pal.GreenDark, TextAnchor.MiddleLeft);
                st.rectTransform.Fill(6, 0, 4, 0);
                st.OneLine();
                y += 24f;
            }
            UIK.Pop(_minionInfo, 0.85f, 0.15f);
        }

        void UpdateMinionInfo()
        {
            if (_minionInfo == null || _infoSlot < 0) return;
            var p = WorldToLocal(View.SlotWorld(_infoSlot) + new Vector2(0f, 1.9f));
            float halfW = _floatLayer.rect.width / 2f - 118f;
            p.x = Mathf.Clamp(p.x, -halfW, halfW);
            float top = _floatLayer.rect.height / 2f - _minionInfo.sizeDelta.y - 4f;
            p.y = Mathf.Min(p.y, top);
            _minionInfo.anchoredPosition = p;
        }

        void HideMinionInfo()
        {
            _infoSlot = -1;
            if (_minionInfo != null) Object.Destroy(_minionInfo.gameObject);
            _minionInfo = null;
        }

        // ------------------------------------------------------------------ 일시 정지 · 획득 선택지 · 스탯 상세

        void ShowPause()
        {
            if (_pause != null || RC.Result != null) return;
            _pause = Popup("Pause");
            var panel = UIK.Panel(_pause, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            ((RectTransform)panel.transform.parent).AtCenter(0f, 0f, 260f, 350f);
            var rib = UIK.Ribbon(_pause, "일시 정지", Pal.Gray, Pal.GrayDark, 200f);
            rib.AtCenter(0f, 172f, 200f, 42f);
            var info = UIK.Label(panel.transform, $"{DB.Text(Stage.NameKey)} · {RC.S.Day}일차 / {RC.S.TotalDays}일\n처치한 늑대 {RC.S.Kills}마리", 12, Pal.Ink, TextAnchor.MiddleCenter, false);
            info.rectTransform.TopBand(28f, 44f);
            var cont = UIK.Button(panel.transform, "계속하기", Pal.Green, Pal.GreenDark, 16, () => Close(ref _pause));
            cont.Rt.AtTop(0f, 84f, 200f, 46f);
            var give = UIK.Button(panel.transform, "포기하기", Pal.Red, Pal.RedDark, 14, () =>
            {
                Confirm("정말 포기할까요?\n생존 일수만큼 계정 경험치만 받고 로비로 돌아갑니다.", () => { Close(ref _pause); RC.GiveUp(); });
            });
            give.Rt.AtTop(0f, 140f, 200f, 40f);
            // 설정 — 소리 · 진동 (UI 기획서 p.14)
            SettingsRows.Build((RectTransform)panel.transform, 192f, 220f, Pal.Ink);
            UIK.Pop(panel.transform.parent, 0.85f);
        }

        void Confirm(string msg, System.Action yes)
        {
            RectTransform pop = null;
            pop = Popup("Confirm", 0.6f);
            var panel = UIK.Panel(pop, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            ((RectTransform)panel.transform.parent).AtCenter(0f, 0f, 270f, 160f);
            var t = UIK.Label(panel.transform, msg, 12, Pal.Ink, TextAnchor.MiddleCenter, false);
            t.rectTransform.TopBand(14f, 70f, 12f, 12f);
            var no = UIK.Button(panel.transform, "취소", Pal.Gray, Pal.GrayDark, 14, () => Object.Destroy(pop.gameObject));
            no.Rt.AtBottom(-62f, 14f, 110f, 42f);
            var ok = UIK.Button(panel.transform, "확인", Pal.Red, Pal.RedDark, 14, () => { Object.Destroy(pop.gameObject); yes(); });
            ok.Rt.AtBottom(62f, 14f, 110f, 42f);
        }

        void ShowAcquired()
        {
            Close(ref _acquired);
            _acquired = Popup("Acquired");
            UIK.Hit(_acquired.GetChild(0) as RectTransform, () => Close(ref _acquired));
            var panel = UIK.Panel(_acquired, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, -6f, 320f, 460f);
            var rib = UIK.Ribbon(_acquired, "기술 트리", Pal.Orange, Pal.OrangeDark, 220f);
            rib.AtCenter(0f, 222f, 220f, 42f);
            var content = UIK.VScroll(panel.transform, out var sr, 6f, new RectOffset(10, 10, 30, 10));
            sr.GetComponent<RectTransform>().Fill(0, 0, 0, 56);

            // 선택지 트리 — 고른 계열 먼저, 그다음 지금 나올 수 있는 계열 (잠긴 계열은 숨김)
            var s = RC.S;
            var fams = DB.ChoicesByFamily.Keys.ToList();
            bool AnyNode(string f, System.Func<ChoiceRow, bool> p) => DB.ChoicesByFamily[f].Any(c => c.Tier >= 1 && p(c));
            var owned = fams.Where(f => AnyNode(f, c => ChoiceTree.Picked(s, c.Key))).ToList();
            var open = fams.Except(owned).Where(f => AnyNode(f, c => ChoiceTree.State(s, c, out _) == NodeState.Available)).ToList();
            var extras = s.AcquiredChoices.Where(k => DB.Choices.TryGetValue(k, out var x) && x.Tier < 1)
                .GroupBy(k => k).Select(g => (row: DB.Choices[g.Key], n: g.Count())).ToList();

            if (owned.Count + open.Count + extras.Count == 0)
                UIK.Layout(UIK.Label(content, "아직 고른 선택지가 없습니다.", 12, Pal.InkSoft), 40f);
            if (owned.Count > 0) TreeSection(content, "고른 기술");
            foreach (var f in owned) TreeFamilyRow(content, f);
            if (open.Count > 0) TreeSection(content, "지금 나올 수 있는 계열");
            foreach (var f in open) TreeFamilyRow(content, f);
            if (extras.Count > 0)
            {
                TreeSection(content, "스탯 · 소환 · 특수");
                foreach (var (c, n) in extras)
                {
                    var row = UIK.Box(content, Pal.Hex("f3e4c4"), 8f, "Row");
                    UIK.Layout(row, 26f);
                    var t = UIK.Label(row.transform, DB.Text(c.NameKey, c.Key) + (n > 1 ? $"  ×{n}" : ""), 11, Pal.Ink, TextAnchor.MiddleLeft);
                    t.rectTransform.Fill(10, 0, 8, 0);
                    t.OneLine();
                }
            }
            var note = UIK.Label(content, "조합 기술은 상위 선택지(대성공 · 보스 보상)에서만 나옵니다.\n미니언 기술은 그 미니언이 필드에 없으면 멈춥니다.", 9, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            UIK.Layout(note, 30f);

            var close = UIK.Button(panel.transform, "닫기", Pal.Gray, Pal.GrayDark, 14, () => Close(ref _acquired));
            close.Rt.AtBottom(0f, 10f, 130f, 38f);
            UIK.Pop(prt, 0.85f);
        }

        static void TreeSection(RectTransform content, string title)
        {
            var t = UIK.Label(content, title, 11, Pal.OrangeDark, TextAnchor.LowerLeft);
            UIK.Layout(t, 18f);
        }

        static float TextW(string t, float size)
        {
            float w = 0f;
            foreach (var ch in t) w += ch < 128 ? 0.55f : 1f;
            return w * size;
        }

        /// <summary>기술 트리 한 줄 — 계열 이름 + 단계 칩 (고름 · 교체됨 · 나올 수 있음 · 잠김).</summary>
        void TreeFamilyRow(RectTransform content, string fam)
        {
            var s = RC.S;
            var nodes = DB.ChoicesByFamily[fam].Where(c => c.Tier >= 1)
                .OrderBy(c => c.Tier).ThenBy(c => ChoiceTree.IsSide(c) ? 1 : 0).ToList();
            const float inner = 276f, chipH = 20f, gap = 5f;
            var chips = new System.Collections.Generic.List<(ChoiceRow c, string text, float x, float y, float w, NodeState st)>();
            float cx = 0f, cy = 0f;
            foreach (var c in nodes)
            {
                var st = ChoiceTree.State(s, c, out var reason);
                string label = (c.Tier >= 4 ? "조합 " : c.Tier + (ChoiceTree.IsSide(c) ? "보조 " : " ")) + DB.Text(c.NameKey, c.Key);
                if (st == NodeState.Locked && reason != null)
                {
                    if (reason.StartsWith("선행: "))
                    {
                        // 같은 줄에서 보이는 선행은 생략, 다른 계열 재료(조합)만 표시
                        var other = (c.RequireChoices ?? new string[0]).Where(k => !ChoiceTree.Picked(s, k) && DB.Choices.TryGetValue(k, out var rq) && rq.Family != fam)
                            .Select(ChoiceTree.ChoiceName).ToList();
                        if (other.Count > 0) label += " · " + string.Join(" + ", other) + " 필요";
                    }
                    else label += " · " + reason.Replace(ChoiceTree.TagName(fam) + " ", "");
                }
                float w = Mathf.Min(inner, TextW(label, 10f) + 14f);
                if (cx > 0f && cx + w > inner) { cx = 0f; cy += chipH + gap; }
                chips.Add((c, label, cx, cy, w, st));
                cx += w + gap;
            }
            float h = 26f + cy + chipH + 8f;
            var row = UIK.Box(content, Pal.Hex("f3e4c4"), 8f, "Family");
            UIK.Layout(row, h);
            var head = UIK.Label(row.transform, ChoiceTree.FamilyName(fam), 12, Pal.Ink, TextAnchor.MiddleLeft);
            head.rectTransform.At(8f, 4f, 150f, 18f);
            // 미니언 계열인데 그 미니언이 필드에 없으면 기술이 멈춤
            bool dormant = s.RunSkills.Any(k => DB.Skills.TryGetValue(k, out var sk) && sk.Owner == fam && ChoiceTree.Dormant(s, k));
            if (dormant)
            {
                var dz = UIK.Label(row.transform, ChoiceTree.TagName(fam) + " 없음 · 기술 멈춤", 9, Pal.RedDark, TextAnchor.MiddleRight);
                dz.rectTransform.At(130f, 4f, 154f, 18f);
            }
            foreach (var (c, text, x, y, w, st) in chips)
            {
                bool active = st == NodeState.Owned && (string.IsNullOrEmpty(c.SkillKey) || s.RunSkills.Contains(c.SkillKey));
                Color fill = st == NodeState.Owned ? (active ? Pal.Hex("cdeec2") : Pal.Hex("e4ead9")) : st == NodeState.Available ? Pal.Hex("fffaf0") : Pal.Hex("e3ddd3");
                Color line = st == NodeState.Owned ? (active ? Pal.GreenDark : Pal.Gray) : st == NodeState.Available ? Pal.GoldDark : Pal.Gray;
                Color ink = st == NodeState.Owned ? (active ? Pal.GreenDark : Pal.InkSoft) : st == NodeState.Available ? Pal.Ink : Pal.GrayDark;
                var chip = UIK.Panel(row.transform, fill, line, 6f, 1.5f, "Node");
                ((RectTransform)chip.transform.parent).At(8f + x, 26f + y, w, chipH);
                var t = UIK.Label(chip.transform, text, 10, ink);
                t.rectTransform.Fill(4, 0, 4, 0);
                t.OneLine();
            }
        }

        void ShowStatDetail(string kind)
        {
            Close(ref _detail);
            _detail = Popup("Detail", 0.5f);
            UIK.Hit(_detail.GetChild(0) as RectTransform, () => Close(ref _detail));
            var s = RC.S;
            var w = RC.Battle;
            string title, body;
            switch (kind)
            {
                case "hp":
                    title = "영웅 체력";
                    body = $"체력  {Mathf.CeilToInt(s.HeroHp)} / {Mathf.RoundToInt(s.HeroMaxHp)}\n방어력  {s.HeroDefence:0}\n받는 피해 감소  {(w != null ? w.HeroDtr : s.Player.R(StatKind.DamageTakenReduce)) * 100f:0}%\n울타리 내구도  {Mathf.CeilToInt(s.BarricadeHp)} / {Mathf.RoundToInt(s.BarricadeMax)}";
                    break;
                case "atk":
                    title = "영웅 공격";
                    body = $"공격력  {(w != null ? w.HeroAtk : s.HeroAttack):0}\n공격 속도  {(w != null ? w.HeroAspd : s.HeroAttackSpeed):0.00}회/초\n치명타  {s.HeroCritChance * 100f:0}% · {s.HeroCritDamage * 100f:0}%\n사거리  {s.HeroDef.AttackRange / 10000f:0.#}m · 행운 {s.Luck / 100f:0.#}%";
                    break;
                default:
                    title = "미니언";
                    body = s.Board.Count == 0 ? "배치된 미니언이 없습니다." :
                        string.Join("\n", s.Board.All().Select(m => $"{m.Name} ★{m.Star} · 공격력 {Mathf.RoundToInt(s.MinionAttack(m))}"));
                    body += "\n<size=9>칸의 미니언을 길게 누르면 상세 정보</size>";
                    break;
            }
            var panel = UIK.Panel(_detail, Pal.Cream, Pal.CardCreamLine, 12f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, 0f, 270f, 190f);
            var t = UIK.Label(panel.transform, title, 15, Pal.Ink);
            t.rectTransform.TopBand(10f, 22f);
            var b = UIK.Label(panel.transform, body, 12, Pal.Ink, TextAnchor.UpperLeft, false);
            b.rectTransform.Fill(16, 40, 16, 10);
            b.fontStyle = FontStyle.Bold;
            UIK.Pop(prt, 0.9f, 0.15f);
        }

        // ------------------------------------------------------------------ 결과 (승리 · 패배)

        void ShowDefeat()
        {
            Close(ref _result);
            _result = Popup("Defeat", 0.8f);
            var panel = UIK.Panel(_result, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, 0f, 290f, 280f);
            var rib = UIK.Ribbon(_result, "패배…", Pal.Gray, Pal.GrayDark, 200f);
            rib.AtCenter(0f, 138f, 200f, 44f);
            var hero = UIK.Pic(panel.transform, SpriteLib.Portrait(RC.S.HeroDef.Key));
            hero.rectTransform.AtTop(0f, 26f, 86f, 86f);
            hero.color = new Color(0.7f, 0.7f, 0.75f);
            var t = UIK.Label(panel.transform, $"{RC.S.Day}일차 · {(RC.LastOutcome == Battle.BattleOutcome.Timeout ? "시간 초과" : RC.LastOutcome == Battle.BattleOutcome.BossEscaped ? "보스 이탈" : "영웅 체력 소진")}\n생존 {Mathf.Max(0, RC.S.Day - 1)}일 · 처치 {RC.S.Kills}마리", 13, Pal.Ink);
            t.rectTransform.TopBand(116f, 40f);
            var rev = UIK.Button(panel.transform, "광고 보고 부활", Pal.Green, Pal.GreenDark, 15, () =>
                Ads.ShowRewarded("AD_Revive", () =>
                {
                    Close(ref _result);
                    _defeatShown = false;
                    RC.Revive();
                }, msg => GameRoot.I.Toast(msg)));
            rev.Rt.AtTop(0f, 183f, 220f, 46f);
            var pl = UIK.Icon(rev.Face.transform, "Play", 20f);
            pl.rectTransform.At(10f, 8f, 20f, 20f);
            var sub = UIK.Label(panel.transform, $"체력 {RC.ReviveHealthFraction:P0} · 울타리 {RC.ReviveWallFraction:P0} 회복 · 오늘 다시 도전", 9, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            sub.rectTransform.TopBand(154f, 26f);
            var give = UIK.Button(panel.transform, "포기", Pal.Gray, Pal.GrayDark, 13, () =>
            {
                Close(ref _result);
                RC.DeclineRevive();
            });
            give.Rt.AtTop(0f, 232f, 120f, 34f);
            UIK.Pop(prt, 0.8f);
        }

        void ShowResult()
        {
            Close(ref _result);
            Close(ref _choice);
            var r = RC.Result;
            var st = Settlement;
            _result = Popup("Result", 0.8f);
            var panel = UIK.Panel(_result, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, 0f, 300f, 440f);
            var rib = r.Victory ? UIK.Ribbon(_result, "생존 성공!", Pal.Gold, Pal.GoldDark, 220f) : UIK.Ribbon(_result, r.GaveUp ? "포기" : "패배…", Pal.Gray, Pal.GrayDark, 200f);
            Sound.Play(r.Victory ? "Victory" : "Defeat");
            Sound.Bgm(null);
            rib.AtCenter(0f, 218f, 220f, 46f);
            if (r.Victory)
            {
                var halo = UIK.Pic(panel.transform, SpriteLib.Fx("Glow"));
                halo.color = new Color(1f, 0.85f, 0.3f, 0.7f);
                halo.rectTransform.AtTop(0f, 6f, 130f, 130f);
            }
            var hero = UIK.Pic(panel.transform, SpriteLib.Portrait(RC.S.HeroDef.Key));
            hero.rectTransform.AtTop(0f, 22f, 90f, 90f);
            if (!r.Victory) hero.color = new Color(0.7f, 0.7f, 0.75f);
            var days = UIK.Label(panel.transform, $"생존 {r.SurvivedDays}일 / {RC.S.TotalDays}일", 16, Pal.Ink);
            days.rectTransform.TopBand(114f, 24f);
            var best = UIK.Label(panel.transform, st.NewBest ? $"<color=#e8a21a>최고 기록 갱신!</color> (이전 {st.PrevBest}일)" : $"최고 기록 {Outgame.StageSave(Stage.Key).BestDay}일 · 처치 {r.Kills}마리", 11, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            best.rectTransform.TopBand(138f, 18f);

            var box = UIK.Box(panel.transform, Pal.Hex("efe2c4"), 10f, "Rewards");
            box.rectTransform.TopBand(162f, 206f, 14f, 14f);
            var content = UIK.VScroll(box.transform, out var sr, 3f, new RectOffset(8, 8, 6, 6));
            sr.GetComponent<RectTransform>().Fill();
            AddRewardRow(content, "Star", $"계정 경험치 +{st.AccountExp}" + (st.LevelUp ? $"  <color=#2f8a35>Lv.{Outgame.P.AccountLevel} 달성!</color>" : ""));
            if (st.FirstClear) AddRewardRow(content, "Check", "<color=#c4902a>최초 클리어 보상</color>");
            foreach (var line in st.Rewards)
            {
                bool dbl = st.Doubled && (line.Key == "Gold" || line.Key == "Gem");
                AddRewardRow(content, IconOf(line.Key), $"{DB.ItemName(line.Key)} +{UIK.Num(dbl ? line.Amount * 2 : line.Amount)}" + (dbl ? "  <color=#c4902a>×2</color>" : !st.Doubled && (line.Key == "Gold" || line.Key == "Gem") ? $" → {UIK.Num(line.Amount * 2)} (2배 시)" : ""));
            }
            foreach (var d in st.NewChests) AddRewardRow(content, "Chest", $"{d}일 생존 상자 — 로비에서 받기");
            if (!r.Victory && st.Rewards.Count == 0) AddRewardRow(content, "Coin", "<size=10>런 재화(양털)는 런이 끝나면 사라집니다</size>");

            var ok = UIK.Button(panel.transform, "확인", r.Victory ? Pal.Gold : Pal.Green, r.Victory ? Pal.GoldDark : Pal.GreenDark, 17, () => GameRoot.I.ShowLobby());
            if (Outgame.CanDoubleRunRewards(st))
            {
                // 광고 보고 보상 2배 (컨셉 기획서 p.36 · AdPlacement AD_DoubleReward)
                ok.Rt.AtBottom(70f, 14f, 124f, 48f);
                var dbl = UIK.Button(panel.transform, "보상 2배", Pal.Blue, Pal.BlueDark, 15, () =>
                    Ads.ShowRewarded("AD_DoubleReward", () =>
                    {
                        if (!Outgame.DoubleRunRewards(st)) return;
                        Sound.Play("Coin");
                        GameRoot.I.Toast("재화 보상 2배!");
                        ShowResult();
                    }, msg => GameRoot.I.Toast(msg)));
                dbl.Rt.name = "DoubleReward";
                dbl.Rt.AtBottom(-70f, 14f, 124f, 48f);
                var pl = UIK.Icon(dbl.Face.transform, "Play", 16f);
                pl.rectTransform.At(7f, 8f, 16f, 16f);
            }
            else ok.Rt.AtBottom(0f, 14f, 170f, 48f);
            UIK.Pop(prt, 0.8f);
        }

        static string IconOf(string key)
        {
            if (key == "Gold") return "Coin";
            if (key == "Gem") return "Gem";
            if (key == "Stamina") return "Bolt";
            if (key.StartsWith("HeroShard_")) return "Sheep:" + key.Substring(10);
            if (key.StartsWith("MinionCard_")) return "Card";
            if (key.StartsWith("ChestKey")) return "Key";
            if (key.Contains("Scroll")) return "Scroll";
            return "Star";
        }

        static void AddRewardRow(RectTransform content, string icon, string text)
        {
            var row = UIK.Node("Row", content);
            UIK.Layout(row, 24f);
            var ic = UIK.Pic(row, SpriteLib.Icon(icon));
            ic.rectTransform.At(0f, 2f, 20f, 20f);
            var t = UIK.Label(row, text, 12, Pal.Ink, TextAnchor.MiddleLeft);
            t.rectTransform.Fill(26, 0, 0, 0);
            t.OneLine();
        }
    }
}
