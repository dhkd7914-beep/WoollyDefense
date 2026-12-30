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
    /// <summary>인게임 팝업 — 판정 · 선택지 · 칸 초과 · 결과 · 일시 정지 · 획득 선택지 · 미니언 정보 · 보스 등장.</summary>
    public partial class InGameScreen
    {
        RectTransform _judge, _choice, _overflow, _result, _pause, _giveUpConfirm, _acquired, _minionInfo, _detail;
        UIButton _confirmChoice;
        Text _choiceHint, _replaceHint;
        RectTransform _choiceHintBg;
        RectTransform _selectedChoiceIcon;
        ForgeUi _choiceFocus;
        ChoicePrompt _shownChoice;
        UIButton _confirmReplace;
        int _replaceSlot = -1;
        bool _skipJudge;
        int _selectedCard = -1;
        bool _defeatShown;

        RectTransform Popup(string name, float alpha = 0.74f)
        {
            var root = UIK.Node(name, GameRoot.I.PopupLayer);
            root.Fill();
            var dim = UIK.Dim(root, alpha);
            FitPopupShade(dim);
            var shade = UIK.Group(dim);
            shade.alpha = 0f;
            UIK.Run(UIK.Fade(shade, 1f, 0.14f));
            return root;
        }

        void LayoutPopupShades()
        {
            foreach (RectTransform popup in GameRoot.I.PopupLayer)
                if (popup.childCount > 0 && popup.GetChild(0) is RectTransform dim && dim.name == "Dim")
                    FitPopupShade(dim);
        }

        static void FitPopupShade(RectTransform dim)
        {
            var canvas = GameRoot.I.UiRoot;
            var parent = (RectTransform)dim.parent;
            Vector2 min = parent.InverseTransformPoint(canvas.TransformPoint(canvas.rect.min));
            Vector2 max = parent.InverseTransformPoint(canvas.TransformPoint(canvas.rect.max));
            dim.offsetMin = min - parent.rect.min;
            dim.offsetMax = max - parent.rect.max;
        }

        static void Close(ref RectTransform rt)
        {
            if (rt != null) LobbyKit.Kill(rt);
            rt = null;
        }

        void RefreshPrompts()
        {
            // 끝난 만남 이벤트 창은 먼저 닫는다 — 결과가 선택지를 열면(동굴 대박 · 상자 · 돌림판) 아래의 선택지 분기가
            // 일찍 return 해서 RefreshScene 까지 가지 못하고, 남은 창의 어두운 바탕이 화면 전체를 막았다.
            if (RC.Scene == null && _scene != null) RefreshScene();
            if (RC.Shop == null && _shop != null) RefreshShop();
            // 판정
            if (RC.Phase == RunPhase.Judging && RC.Judge != null && !_judgeShown)
            {
                if (RC.S.Day == 1 && RC.Judge.Normal >= 0.9999f) { RC.ConfirmJudge(); return; }
                ShowJudge(RC.Judge);
            }
            if (_judgeShown) return;
            // 선택지
            if (RC.Choice != null)
            {
                if (ChoiceNeedsOpening) return;
                var key = string.Join(",", RC.Choice.Cards.Select(c => c.Key)) + RC.Choice.AdRerollsLeft + RC.S.FreeRerolls;
                if (_shownChoice != RC.Choice || key != _lastChoiceKey) { _lastChoiceKey = key; ShowChoice(); }
            }
            else if (_choice != null) { Close(ref _choice); _shownChoice = null; _lastChoiceKey = null; }
            if (RC.Shop != null) { RefreshShop(); return; }
            // 만남 이벤트 (v1.0, InGameScenePopup.cs) — 기록 카드를 다 읽은 뒤에 띄운다
            RefreshScene();
            // 칸 초과
            if (RC.Overflow != null)
            {
                if (OverflowNeedsReview)
                {
                    Close(ref _overflow);
                    _overflowShown = false;
                    if (View.ReplaceMode) { View.ReplaceMode = false; SetReplaceBanner(false); }
                }
                else if (!RC.Overflow.ReplaceMode && !_overflowShown) ShowOverflow();
            }
            else
            {
                _reviewedOverflow = null;
                if (_overflow != null) Close(ref _overflow);
                _overflowShown = false;
                if (View != null && View.ReplaceMode) { View.ReplaceMode = false; SetReplaceBanner(false); }
            }
            // 패배 → 광고 부활
            if (RC.AwaitingRevive && !_defeatShown) { _defeatShown = true; ShowDefeat(); }
            else if (!RC.AwaitingRevive && _defeatShown && !_resultShown) { Close(ref _result); _defeatShown = false; }   // 로비에서 포기하고 들어온 경우 등
        }

        // ------------------------------------------------------------------ 다음날 판정 (UI 기획서 p.19)

        void ShowJudge(JudgePrompt jp)
        {
            _judgeShown = true;
            SetJournalOpen(true);
            _judge = UIK.Node("Judge", _bottom);
            Layout();
            var back = UIK.Box(_judge, Pal.PanelDark, 8f, "JudgeBand");
            back.rectTransform.Fill(4, 0, 4, 0);
            var tiles = new RectTransform[3];
            var outlines = new Image[3];
            string[] names = { "실패", "성공", "대성공" };
            Color[] cols = { Pal.Red, Pal.Green, Pal.Gold };
            Color[] darks = { Pal.RedDark, Pal.GreenDark, Pal.GoldDark };
            float[] rates = { jp.Fail, jp.Normal, jp.Great };
            // 반지 강화 한 단계의 변화까지 표시하고, 성공을 나머지로 계산해 합계를 맞춘다.
            int failPct = Mathf.RoundToInt(jp.Fail * 10000f), greatPct = Mathf.RoundToInt(jp.Great * 10000f);
            int[] pcts = { failPct, 10000 - failPct - greatPct, greatPct };
            for (int i = 0; i < 3; i++)
            {
                bool locked = rates[i] <= 0f;
                var o = UIK.Box(_judge, Pal.Outline, 12f, "Tile");
                o.rectTransform.AtCenter((i - 1) * 105f, 6f, 90f, 54f);
                outlines[i] = o;
                var band = UIK.Box(o.transform, locked ? Pal.GrayDark : darks[i], 10f, "Band");
                band.rectTransform.Fill(3, 3, 3, 3);
                var face = UIK.Box(o.transform, locked ? Pal.Gray : cols[i], 10f, "Face");
                face.rectTransform.Fill(3, 3, 3, 8);
                var t = UIK.Label(face.transform, names[i], 20, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline, 1.6f);
                t.rectTransform.TopBand(1f, 25f);
                var p = UIK.Label(face.transform, locked ? "0%" : pcts[i] == 0 ? "0.01% 미만" : $"{pcts[i] / 100f:0.##}%", 12, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
                p.rectTransform.TopBand(25f, 18f);
                if (locked)
                {
                    var lk = UIK.Icon(o.transform, "Lock", 26f);
                    lk.rectTransform.AtCenter(-28f, -10f, 12f, 12f);
                }
                tiles[i] = o.rectTransform;
            }
            var hint = UIK.Label(_judge, jp.FailLocked ? (RC.S.NoFailDays > 0 ? "네잎클로버 · 오늘은 실패가 나오지 않습니다" : "연속 실패 방지 · 오늘은 실패가 나오지 않습니다") : "행운이 높을수록 실패 확률 감소 · 대성공 확률 증가", 11, Color.white, TextAnchor.MiddleCenter, false);
            hint.rectTransform.AtBottom(0f, 1f, 320f, 16f);
            _skipJudge = false;
            var skip = UIK.Node("Reveal", _judge);
            skip.Fill();
            if (DB.RuleInt("JudgeSkip", 1) != 0) UIK.Hit(skip, () => _skipJudge = true, false);
            UIK.Run(JudgeAnim(jp, tiles, outlines, hint));
        }

        IEnumerator JudgeAnim(JudgePrompt jp, RectTransform[] tiles, Image[] outlines, Text hint)
        {
            string rule = hint.text;
            string story = RC.S.IsBossDay(RC.S.Day) ? "멀리서 커다란 울음소리가 들려요…" :
                jp.Normal == 1f ? "오늘은 마을에 손님이 찾아왔어요!" :
                RC.S.Day % 2 == 0 ? "길모퉁이에 발자국이 이어져요…" : "풀숲 너머에서 바스락 소리가 나요…";
            hint.text = story;
            hint.fontSize = 13;
            hint.color = Pal.Hex("ffe9a3");
            if (ForgeUi.Enabled) yield return WriteJournal(hint, true, true, .36f);
            else yield return ReadBeat(_skipJudge ? .01f : .36f);
            if (_judge == null || RC.Judge != jp) yield break;
            int target = (int)jp.Result;
            var eligible = new List<int>();
            if (jp.Fail > 0f) eligible.Add(0);
            if (jp.Normal > 0f) eligible.Add(1);
            if (jp.Great > 0f) eligible.Add(2);
            int stop = eligible.IndexOf(target);
            int count = eligible.Count;
            int steps = count <= 1 ? 1 : count + 2;
            var cursor = UIK.Icon(_judge, "Hoof", 23f);
            cursor.name = "JudgeHoof";
            cursor.rectTransform.AtCenter(0f, 0f, 23f, 23f);
            cursor.raycastTarget = false;
            Vector2 start = _judge.InverseTransformPoint(_mainBtn.Rt.TransformPoint(_mainBtn.Rt.rect.center));
            cursor.rectTransform.anchoredPosition = start;
            for (int step = 0; step < steps && !_skipJudge; step++)
            {
                if (_judge == null || RC.Judge != jp) yield break;
                int lit = count == 0 ? target : eligible[(stop + count * steps - steps + step + 1) % count];
                Vector2 end = tiles[lit].anchoredPosition + new Vector2(-28f, 24f);
                float duration = step == 0 ? 0.19f : Mathf.Lerp(0.10f, 0.22f, step / (float)(steps - 1));
                for (float t = 0f; t < 1f && !_skipJudge;)
                {
                    if (_judge == null || RC.Judge != jp) yield break;
                    t = Mathf.Min(1f, t + PresentationDelta / duration);
                    float arc = Mathf.Sin(Mathf.PI * t);
                    cursor.rectTransform.anchoredPosition = Vector2.Lerp(start, end, Mathf.SmoothStep(0f, 1f, t)) + Vector2.up * (arc * 15f);
                    cursor.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Sign(end.x - start.x) * 16f * arc);
                    yield return null;
                }
                if (_skipJudge) break;
                if (_judge == null || RC.Judge != jp) yield break;   // 마지막 프레임에 화면이 바뀌었으면 (로비로 나감 등)
                for (int i = 0; i < tiles.Length; i++)
                {
                    outlines[i].color = i == lit ? Pal.Gold : Pal.Outline;
                    tiles[i].localScale = Vector3.one * (i == lit ? 1.04f : 1f);
                }
                if (step < steps - 1) Sound.Play("Tick", 0.42f);
                start = end;
            }
            if (_judge == null || RC.Judge != jp) yield break;
            bool great = jp.Result == JudgeResult.Great;
            bool fail = jp.Result == JudgeResult.Fail;
            if (great && !_skipJudge)
            {
                for (float windup = 0f; windup < 0.14f && !_skipJudge; windup += PresentationDelta)
                {
                    if (_judge == null || RC.Judge != jp) yield break;
                    cursor.rectTransform.anchoredPosition = start + Vector2.up * (windup / 0.14f * 9f);
                    yield return null;
                }
            }
            if (_judge == null || RC.Judge != jp) yield break;
            cursor.gameObject.SetActive(false);
            for (int i = 0; i < 3; i++)
            {
                if (outlines[i] == null) yield break;
                outlines[i].color = i == target ? (great ? Pal.Hex("fff07a") : fail ? Pal.Red : Pal.Green) : Pal.Outline;
                float size = i == target ? (great ? 1.19f : 1.10f) : 0.92f;
                tiles[i].localScale = Vector3.one * size;
                // 고른 칸은 크게 떴다가 '쾅' 찍히듯 내려앉는다 (OutBack 으로 살짝 눌렸다 제 크기)
                if (i == target) PrimeTween.Tween.Scale(tiles[i], size * 1.32f, size, great ? 0.24f : 0.2f, PrimeTween.Ease.OutBack, useUnscaledTime: true);
                if (i != target) UIK.Group(tiles[i]).alpha = 0.55f;
            }
            if (!fail) UIK.Shake(_judge, great ? 4f : 2.5f, 0.2f);
            string glyph = ResultIcon(jp.Result == JudgeResult.Fail ? LogBadge.Fail :
                jp.Result == JudgeResult.Great ? LogBadge.Great : LogBadge.Normal);
            var seal = UIK.Icon(tiles[target], glyph, 17f);
            seal.rectTransform.AtCenter(-28f, -10f, 17f, 17f);
            seal.rectTransform.localRotation = Quaternion.Euler(0f, 0f, fail ? -12f : 0f);
            UIK.Pop(seal.rectTransform, great ? 2.05f : fail ? 1.32f : 1.65f, great ? 0.25f : 0.16f);
            if (fail) UIK.Shake(tiles[target], 4f, 0.18f);
            if (great)
            {
                Haptics.Medium();
                UIK.Run(RewardGlints(tiles[target], 30f));
            }
            ForgeUi.Play(tiles[target].Find("Face"), great ? UiCue.Great : fail ? UiCue.Fail : UiCue.Normal,
                great ? 158f : 129f, great ? 92f : 69f, behind: true, color: new Color(1f, 1f, 1f, .83f));
            Sound.Play(great ? "Great" : fail ? "Fail" : "Normal", 1f, 0.05f, 0f);
            hint.fontSize = 11;
            hint.color = Color.white;
            // 일반 판정 0.36 + 0.89 + 0.40 + 글쓰기 0.46~0.86 + 0.50초. 탭해도 도장과 지급 순서를 지킨다.
            hint.text = RC.VisitDay ? "오늘은 전투 없이 양털과 보상을 받습니다" : rule;
            yield return ReadBeat(0.40f);
            if (_judge == null || RC.Judge != jp) yield break;
            bool hasEvent = RC.RevealJudgeEvent();
            RebuildLog();
            if (hasEvent)
            {
                _battleContext = RC.Log.Cards.Last();
                if (_logOpen && !_journalDragging) UIK.Run(FlySealToJournal(seal.rectTransform, glyph));
            }
            Text sentence = null;
            if (hasEvent && !_journalDragging)
            {
                if (_logOpen && _cardViews.TryGetValue(_battleContext, out var row))
                    sentence = row.GetChild(0).Find("Text")?.GetComponent<Text>();
                else if (!_logOpen && _recentLog.Count > 0)
                    sentence = _journalPreview[_recentLog.Count - 1];
            }
            if (sentence && ForgeUi.Enabled && !_skipJudge)
                yield return WriteJournal(sentence, true, !_logOpen, Mathf.Clamp(sentence.text.Length * .03f, .46f, .86f));
            else yield return ReadBeat(_skipJudge ? .08f : .4f);
            if (_judge == null || RC.Result != null) yield break;
            if (hasEvent)
            {
                RC.ResolveJudgeEvent();
                RebuildLog();
                if (_cardViews.TryGetValue(_battleContext, out var view) && view.GetChild(0).Find("Chips") is RectTransform gains)
                {
                    UIK.Pop(gains, .86f, .21f);
                    ForgeUi.Play(gains, UiCue.Claim, 118f, 55f, x: 49f, behind: true, anchor: new Vector2(0f,.5f));
                }
            }
            yield return ReadBeat(.50f);
            if (_judge == null) yield break;
            Close(ref _judge);
            _judgeShown = false;
            Layout();
            RefreshAll();
        }

        IEnumerator FlySealToJournal(RectTransform seal, string glyph)
        {
            var track = _judge;
            var ink = UIK.Icon(track, glyph, 17f);
            ink.rectTransform.AtCenter(0f, 0f, 17f, 17f);
            Vector2 from = track.InverseTransformPoint(seal.position);
            Vector2 to = track.InverseTransformPoint(_journal.TransformPoint(
                new Vector2(_journal.rect.xMin + 18f, _journal.rect.yMax - 14f)));
            for (float t = 0f; t < 1f;)
            {
                if (ink == null) yield break;
                if (!_logOpen || _journalDragging) break;
                t = Mathf.Min(1f, t + PresentationDelta / 0.26f);
                ink.rectTransform.anchoredPosition = Vector2.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t)) + Vector2.up * (12f * Mathf.Sin(Mathf.PI * t));
                ink.color = Color.white.A(1f - t * t);
                yield return null;
            }
            if (ink != null) Object.Destroy(ink.gameObject);
        }

        bool ReadingOrPaused => _giveUpConfirm != null || _pause != null || _acquired != null || _detail != null;
        float PresentationDelta => !ReadingOrPaused && _minionInfo == null ? GameRoot.PlayDelta : 0f;

        IEnumerator ReadBeat(float seconds)
        {
            while (Root != null && seconds > 0f)
            {
                yield return null;
                seconds -= PresentationDelta;
            }
        }

        // ------------------------------------------------------------------ 선택지 (UI 기획서 p.20)

        void ShowChoice()
        {
            bool reroll = _shownChoice == RC.Choice;
            bool chest = !reroll && IsChest;
            Close(ref _choice);
            var cp = RC.Choice;
            _shownChoice = cp;
            _selectedCard = -1;
            _choice = Popup("Choice");
            bool upper = cp.Upper;
            var controls = UIK.Group(_choice);
            controls.interactable = false;
            if (upper)
            {
                // 대성공 · 보스 보상 — 영웅 뒤 금빛 후광 (컨셉 기획서 p.29)
                var halo = UIK.Pic(_choice, ChoiceHalo());
                halo.color = new Color(1f, 0.85f, 0.3f);
                halo.rectTransform.AtCenter(-116f, 166f, 150f, 150f);
                halo.raycastTarget = false;
                UIK.Run(PulseHalo(halo.rectTransform));
            }
            var hero = UIK.Pic(_choice, SpriteLib.Portrait(RC.S.HeroDef.Key));
            hero.rectTransform.AtCenter(-116f, 166f, 85f, 85f);
            var title = cp.Group.Key == "CG_Start" ? "출정 — 함께 싸울 양 고르기"
                : cp.Source == ChoiceSource.Boss || cp.Group.Key == "CG_Boss" ? (RC.LastOutcome == Battle.BattleOutcome.Cleared ? "보스 처치! 상위 선택지" : "보스 퇴각 · 상위 선택지")
                : cp.Source == ChoiceSource.WaveClear ? (upper ? "웨이브 보상! 상위 선택지" : "웨이브 보상 선택지")
                : upper ? (cp.OriginEventKey != null && cp.OriginEventKey.StartsWith("EV_G_") ? "대성공! 상위 선택지" : "상위 선택지") : "선택지";
            var bubble = UIK.Panel(_choice, Pal.Cream, Pal.Outline, 8f, 2f, "Speech");
            LobbyKit.Outer(bubble).AtCenter(29f, 166f, 220f, 45f);
            var tail = UIK.Box(bubble.transform, Pal.Cream, 0f, "Tail");
            tail.rectTransform.At(-4f, 22f, 9f, 9f);
            tail.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var prompt = UIK.Label(bubble.transform, title, 15f, Pal.Ink);
            prompt.rectTransform.Fill(9f, 1f, 9f, 1f);
            prompt.OneLine();

            var hand = new RewardCard[cp.Cards.Count];
            for (int i = 0; i < hand.Length; i++) hand[i] = BuildChoiceCard(cp.Cards[i], i, upper);

            bool free = RC.NextRerollFree;
            bool available = RC.CanReroll;
            string rlabel = !available && (free || cp.AdRerollsLeft > 0) ? "새 카드 없음" : free ? $"무료 리롤 ({RC.S.FreeRerolls})" : cp.AdRerollsLeft > 0 ? "리롤 (광고)" : "리롤 없음";
            var rr = UIK.Button(_choice, rlabel, free ? Pal.Blue : Pal.Gray, free ? Pal.BlueDark : Pal.GrayDark, 13, () =>
            {
                // 특성 무료 리롤이 먼저, 없으면 광고 (AdPlacement AD_Reroll)
                if (RC.Choice != cp || !RC.CanReroll) return;
                if (RC.NextRerollFree) RC.RerollChoice();
                else Ads.ShowRewarded("AD_Reroll", () => { if (RC.Choice == cp) RC.RerollChoice(); }, msg => GameRoot.I.Toast(msg));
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
                if (cp.Group.Key == "CG_Start" && RC.AwaitingBattleStart) AdvancePresentation();
            });
            _confirmChoice.Rt.AtCenter(80f, -234f, 146f, 44f);
            _confirmChoice.SetEnabled(false);
            rr.SetEnabled(available);
            if (available && !free && cp.AdRerollsLeft > 0)
            {
                var pl = UIK.Icon(rr.Face.transform, "Play", 18f);
                pl.rectTransform.At(8f, 7f, 18f, 18f);
                GameRoot.I.FreeRewardLabel(rr, $"무료 리롤 ({cp.AdRerollsLeft})", pl);
            }
            // 안내 문구 — 어두운 바탕 위에 (바탕 없이 아래 영웅 체력 줄과 겹쳐 읽기 어렵던 문제 · 2026-12-10)
            _choiceHintBg = UIK.Box(_choice, new Color(0.13f, 0.10f, 0.08f, 0.9f), 8f, "HintBg").rectTransform;
            _choiceHintBg.AtCenter(0f, -201f, 316f, 22f);
            _choiceHint = UIK.BodyLabel(_choiceHintBg, "", 12, Pal.Cream);
            _choiceHint.rectTransform.Fill(6f, 1f, 6f, 1f);
            SetChoiceHint(Outgame.P.ChoiceCoachSeen ? "" : "함께 싸울 카드를 한 장 고르세요");
            UIK.Run(DealRewardHand(_choice, controls, cp, hand, rr, chest, reroll));
        }

        /// <summary>선택지 아래 안내 — 비면 바탕까지 숨기고, 두 줄이면 바탕을 키운다.</summary>
        void SetChoiceHint(string text)
        {
            if (_choiceHint == null || _choiceHintBg == null) return;
            _choiceHint.text = text ?? "";
            bool show = !string.IsNullOrEmpty(_choiceHint.text);
            _choiceHintBg.gameObject.SetActive(show);
            if (show) _choiceHintBg.sizeDelta = new Vector2(316f, Mathf.Clamp(_choiceHint.preferredHeight + 6f, 22f, 34f));
        }

        static Sprite _choiceHalo;

        static Sprite ChoiceHalo()
        {
            if (_choiceHalo != null) return _choiceHalo;
            const int size = 192;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ChoiceHalo",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var point = new Vector2(x + 0.5f, y + 0.5f) / (size * 0.5f) - Vector2.one;
                float radius = point.magnitude;
                float glow = 1f - Mathf.SmoothStep(0f, 1f, radius);
                float ring = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Abs(radius - 0.62f) / 0.09f);
                byte alpha = (byte)Mathf.RoundToInt(255f * (0.52f * glow + 0.36f * ring));
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            _choiceHalo = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * 0.5f, 100f, 0, SpriteMeshType.FullRect);
            return _choiceHalo;
        }

        static System.Collections.IEnumerator PulseHalo(RectTransform rt)
        {
            float t = 0f;
            while (rt != null)
            {
                t += GameRoot.PlayDelta;
                float s = 1f + Mathf.Sin(t * 3f) * 0.06f;
                rt.localScale = new Vector3(s, s, 1f);
                yield return null;
            }
        }

        string StatPreview(ChoiceRow card)
        {
            foreach (string key in card.EffectKeys)
                if (DB.RunEffects.TryGetValue(key, out var fx) && RC.S.StatPreview(fx) is string preview) return preview;
            return null;
        }

        RewardCard BuildChoiceCard(ChoiceRow c, int i, bool upper)
        {
            var outer = UIK.Box(_choice, upper ? Pal.GoldDark : Pal.CardCreamLine, 12f, "Card");
            outer.raycastTarget = true;
            outer.rectTransform.AtCenter(0f, 78f - i * 108f, 320f, 104f);
            var face = UIK.Box(outer.transform, upper ? Pal.Hex("fff4cf") : Pal.CardCream, 10f, "Face");
            UIK.Paint(face, InterfaceArt.Board(upper ? "Honey" : "Cream"), 8f);
            face.rectTransform.Fill(3, 3, 3, 3);
            Image ic;
            var lam = ChoiceMinionKey(c);
            if (lam != null)
                LobbyKit.LamPortrait(face.transform, lam, out ic).At(9f, 9f, 66f, 66f);
            else
            {
                var iconBg = UIK.Box(face.transform, Pal.Hex("f2c37e"), 10f, "IconBg");
                iconBg.rectTransform.At(9f, 9f, 66f, 66f);
                ic = UIK.Pic(iconBg.transform, ChoiceIcon(c));
                ic.rectTransform.Fill(5, 5, 5, 5);
                // 충격파 그림은 연한 살구색 고리라 베이지 카드 위에서 빈 원처럼 보였다 — 카드에서만 진한 파랑으로 (2026-12-10)
                if (ic.sprite != null && ic.sprite.name.Contains("Shockwave")) ic.color = Pal.Hex("2f6fb0");
            }
            var name = UIK.Label(face.transform, DB.Text(c.NameKey, c.Key), 14, Pal.Ink, TextAnchor.UpperLeft);
            name.rectTransform.At(84f, 7f, 160f, 20f);
            name.OneLine();

            // 선택지 트리 — 단계 (●●○ 2단계) · 조합 재료
            float descY = 31f;
            var tier = ChoiceTierLine(c);
            if (tier != null)
            {
                var tl = UIK.Label(face.transform, tier, 11f, c.Category == "Fusion" ? Pal.PurpleDark : Pal.BlueDark, TextAnchor.UpperLeft);
                tl.rectTransform.At(84f, 27f, 222f, 15f);
                tl.OneLine();
                tl.resizeTextMinSize = 7;   // 재료 이름이 긴 조합 카드도 끝까지 보이게
                descY = 41f;
            }
            string description = DB.Text(c.DescKey, "");
            if (RC.Choice.Group.Key == "CG_Start") description = description.Replace(" + ", "\n");
            var desc = UIK.BodyLabel(face.transform, description, 13f, Pal.Ink, TextAnchor.UpperLeft);
            desc.rectTransform.At(84f, descY, 222f, 96f - descY);
            var (tagText, tagCol) = ChoiceTag(c, upper);
            if (RC.ReplaceTargetName(c) != null) { tagText = "교체"; tagCol = Pal.Orange; }
            var tag = UIK.Panel(face.transform, tagCol, Pal.Outline, 7f, 1.5f, "Tag");
            ((RectTransform)tag.transform.parent).At(314f - 8f - Mathf.Max(52f, tagText.Length * 10f + 10f) - 3f, 7f, Mathf.Max(52f, tagText.Length * 10f + 10f), 18f);
            var tt = UIK.BodyLabel(tag.transform, tagText, 10, Color.white);
            tt.rectTransform.Fill();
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
                SetChoiceHint(Outgame.P.ChoiceCoachSeen ? "" : "선택 확정을 눌러 데려가세요");
                _selectedChoiceIcon = ic.rectTransform;
                _selectedCard = idx;
                var preview = StatPreview(c);
                var replaced = RC.ReplaceTargetName(c);
                string hint = preview ?? ChoiceChainLine(c) ?? DB.Text(c.DescKey, "");
                if (replaced != null) hint = "교체 · " + replaced + (preview == null ? "" : "\n" + preview);
                SetChoiceHint(hint);
                foreach (Transform ch in _choice)
                    if (ch.name == "Card") ch.GetComponent<Image>().color = upper ? Pal.GoldDark : Pal.CardCreamLine;
                outer.color = Pal.Green;
                if (_choiceFocus) Object.Destroy(_choiceFocus.gameObject);
                _choiceFocus = ForgeUi.Play(outer.transform, UiCue.Focus, 398f, 132f, behind: true);
                UIK.Pop(outer.rectTransform, 0.95f, 0.15f);
            });
            return new RewardCard(outer.rectTransform, face.rectTransform, upper);
        }

        sealed class RewardCard
        {
            public readonly RectTransform Root, Face, Back;
            public readonly Vector2 Slot;
            public bool Revealed;

            public RewardCard(RectTransform root, RectTransform face, bool upper)
            {
                Root = root;
                Face = face;
                Slot = root.anchoredPosition;
                Back = UIK.Box(root, upper ? Pal.GoldDark : Pal.BlueDark, 10f, "CardBack").rectTransform;
                Back.Fill(3f, 3f, 3f, 3f);
                var border = UIK.Box(Back, upper ? Pal.Gold : Pal.CardCreamLine, 7f, "Stitch");
                border.rectTransform.Fill(7f, 7f, 7f, 7f);
                UIK.Box(border.transform, upper ? Pal.OrangeDark : Pal.PanelDark, 6f).rectTransform.Fill(2f, 2f, 2f, 2f);
                var crest = UIK.Icon(Back, upper ? "CrownedHoof" : "Hoof", 38f);
                crest.rectTransform.AtCenter(0f, 0f, 38f, 38f);
                face.gameObject.SetActive(false);
                root.localScale = Vector3.zero;
            }
        }

        IEnumerator DealRewardHand(RectTransform popup, CanvasGroup controls, ChoicePrompt prompt, RewardCard[] hand, UIButton rerollButton, bool chest, bool reroll)
        {
            Vector2 origin = new Vector2(0f, -22f);
            var prop = UIK.Icon(popup, chest ? "Chest" : "Card", 92f);
            prop.name = "RewardSource";
            if (reroll)
            {
                ForgeUi.Play(popup, UiCue.Reroll, 207f, y: origin.y);
                foreach (var card in hand)
                    ForgeUi.Play(popup, UiCue.Unveil, 148f, 75f, x: card.Slot.x, y: card.Slot.y,
                        color: Pal.Hex("b0eaff"), travel: (origin - card.Slot) * .8f);
            }
            prop.rectTransform.AtCenter(origin.x, origin.y, 92f, 92f);
            bool fastForward = false;
            rerollButton.Show(false);
            _confirmChoice.Show(false);
            _choiceHintBg.gameObject.SetActive(false);
            var skip = UIK.Button(popup, "한 번에 보기", Pal.Gray, Pal.GrayDark, 13f, () => fastForward = true).Rt;
            skip.name = "RevealHand";
            skip.AtCenter(0f, -234f, 146f, 44f);
            UIK.Group(skip).ignoreParentGroups = true;
            float windup = reroll ? 0.10f : chest ? 0.36f : 0.20f;
            float stagger = reroll ? 0.06f : 0.11f;
            const float travel = 0.27f, flip = 0.22f;
            float finish = windup + Mathf.Max(0, hand.Length - 1) * stagger + travel + flip;
            bool opened = false;
            if (chest) Sound.Play("WoodLock", 0.65f);
            for (float time = 0f; ;)
            {
                if (popup == null || popup != _choice || RC.Choice != prompt || Root == null) yield break;
                time = fastForward ? finish : Mathf.Min(finish, time + PresentationDelta);
                float charge = Mathf.Clamp01(time / windup);
                if (!opened && time >= windup)
                {
                    opened = true;
                    if (chest) prop.sprite = SpriteLib.Icon("ChestOpen");
                    Sound.Play(chest ? "Open" : "Reveal", 0.70f);
                    if (chest || prompt.Upper) Haptics.Light();
                    if (!fastForward && !reroll)
                    {
                        var bloom = ForgeUi.Play(popup, chest ? UiCue.Chest : UiCue.Deal, chest ? 236f : 168f, y: origin.y);
                        if (bloom && hand.Length > 0) bloom.transform.SetSiblingIndex(hand[0].Root.GetSiblingIndex());
                    }
                    if (prompt.Upper && !fastForward) UIK.Run(RewardGlints(prop.rectTransform, 58f));
                }
                float lift = Mathf.Clamp01((time - windup) / travel);
                float squash = Mathf.Sin(charge * Mathf.PI * 0.5f) * (1f - lift);
                prop.rectTransform.localRotation = Quaternion.Euler(0f, 0f, opened ? 0f : Mathf.Sin(charge * 3f * Mathf.PI) * 9f * charge);
                prop.rectTransform.localScale = new Vector3(1f + 0.12f * squash, 1f - 0.16f * squash + 0.22f * Mathf.Sin(lift * Mathf.PI), 1f);
                prop.rectTransform.anchoredPosition = origin + Vector2.up * (lift * 28f);
                prop.color = Color.white.A(1f - lift);
                for (int i = 0; i < hand.Length; i++)
                {
                    var card = hand[i];
                    float age = time - windup - i * stagger;
                    if (age < 0f) continue;
                    float deal = Mathf.Clamp01(age / travel);
                    float turn = fastForward || time >= finish ? 1f : Mathf.Clamp01((age - travel) / flip);
                    float arc = Mathf.Sin(deal * Mathf.PI);
                    card.Root.anchoredPosition = Vector2.Lerp(origin, card.Slot, 1f - (1f - deal) * (1f - deal)) + Vector2.right * (arc * (i % 2 == 0 ? -24f : 24f));
                    card.Root.localRotation = Quaternion.Euler(0f, 0f, (1f - deal) * (i % 2 == 0 ? 9f : -9f));
                    float size = Mathf.Lerp(0.16f, 1f, deal);
                    card.Root.localScale = new Vector3(size, size * Mathf.Max(0.025f, Mathf.Abs(Mathf.Cos(turn * Mathf.PI))), 1f);
                    if (!card.Revealed && turn >= 0.5f)
                    {
                        card.Revealed = true;
                        card.Back.gameObject.SetActive(false);
                        card.Face.gameObject.SetActive(true);
                    if (!fastForward && card.Face.childCount > 0)
                    {
                        var icon = card.Face.GetChild(0);
                        ForgeUi.Play(icon, prompt.Upper ? UiCue.Epic : UiCue.Unveil, prompt.Upper ? 106f : 87f, delay: .07f);
                    }
                        if (!fastForward && prompt.Upper && i == hand.Length - 1)
                            Sound.Play("Bell", 0.40f);
                    }
                }
                if (time >= finish) break;
                yield return null;
            }
            Close(ref skip);
            Object.Destroy(prop.gameObject);
            rerollButton.Show(true);
            _confirmChoice.Show(true);
            SetChoiceHint(_choiceHint.text);
            controls.interactable = true;
        }

        IEnumerator RewardGlints(RectTransform parent, float radius)
        {
            var glints = new Image[4];
            for (int i = 0; i < glints.Length; i++)
            {
                glints[i] = UIK.Box(parent, Pal.Gold, 0f, "Glint");
                glints[i].rectTransform.AtCenter(0f, 0f, 5f, 5f);
                glints[i].rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            }
            for (float t = 0f; t < 1f;)
            {
                if (parent == null) yield break;
                t = Mathf.Min(1f, t + PresentationDelta / 0.34f);
                for (int i = 0; i < glints.Length; i++)
                {
                    Vector2 dir = new Vector2(i % 2 == 0 ? -1 : 1, i < 2 ? 0.48f : -0.48f);
                    glints[i].rectTransform.anchoredPosition = dir * (radius * Mathf.Lerp(0.55f, 1.15f, t));
                    glints[i].color = Pal.Gold.A(1f - t);
                }
                yield return null;
            }
            foreach (var glint in glints) if (glint != null) Object.Destroy(glint.gameObject);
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
        string ChoiceTierLine(ChoiceRow c)
        {
            if (c.Tier >= 4)
                return "조합 · " + ChoiceMaterials(c);
            if (c.Tier < 1 || string.IsNullOrEmpty(c.Family)) return null;
            int max = Mathf.Max(c.Tier, ChoiceTree.MainTiers(c.Family));
            string pips = new string('●', c.Tier) + new string('○', max - c.Tier);
            return $"{pips}  {c.Tier}단계{(ChoiceTree.IsSide(c) ? " 보조" : c.Tier == max ? " 완성" : "")} · {ChoiceTree.FamilyName(c.Family)}";
        }

        /// <summary>선행으로 요구하는 카드 이름 — 모두 필요한 것은 +, 하나만 있으면 되는 것은 / 로 잇는다.</summary>
        string ChoiceMaterials(ChoiceRow c)
        {
            var names = ChoiceTree.Required(RC.S, c).Select(ChoiceTree.ChoiceName).ToList();
            var any = (c.RequireAnyChoices ?? new string[0]).Select(ChoiceTree.ChoiceName).ToList();
            if (any.Count > 0) names.Add(string.Join("/", any));
            return string.Join(" + ", names);
        }

        /// <summary>카드 아래 한 줄 — 교체되는 기술 · 선행 완료 · 다음 단계 미리보기.</summary>
        string ChoiceChainLine(ChoiceRow c)
        {
            var parts = new System.Collections.Generic.List<string>();
            var rep = RC.ReplaceTargetName(c);
            if (rep != null) parts.Add($"<color=#{ColorUtility.ToHtmlStringRGB(Pal.BlueDark)}>교체: {rep}</color>");
            else if (c.Tier < 4 && ChoiceTree.HasChoicePrereq(c))
                parts.Add($"<color=#{ColorUtility.ToHtmlStringRGB(Pal.GreenDark)}>선행 완료: {string.Join(" + ", ChoiceTree.Required(RC.S, c).Select(ChoiceTree.ChoiceName))}</color>");
            var next = ChoiceTree.FollowUpsOf(c.Key).Where(f => f.Family == c.Family).Take(2)
                .Select(f => ChoiceTree.ChoiceName(f.Key) + (f.RequireMinStar > 0 ? $" ({f.RequireMinStar}성)" : "") + (f.Tier >= 4 ? " (조합)" : "")).ToList();
            if (next.Count > 0) parts.Add("다음: " + string.Join(" · ", next));
            return parts.Count > 0 ? string.Join("   ", parts) : null;
        }

        static string ChoiceMinionKey(ChoiceRow c) =>
            (c.Category == "MinionSkill" || c.Category == "Fusion" || c.Category == "Summon") &&
            DB.MinionTypeByTag.TryGetValue(c.TagTarget ?? "", out var type) ? type.MinionKey : null;

        public static Sprite ChoiceIcon(ChoiceRow c)
        {
            string lam = ChoiceMinionKey(c);
            if (lam != null) return SpriteLib.Portrait(lam);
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
            if (k.Contains("Summon")) return SpriteLib.Icon("Card");   // 무작위 소환 — 어떤 램인지 정해지지 않음
            return SpriteLib.Icon("Sword");
        }

        // ------------------------------------------------------------------ 칸 초과 (UI 기획서 p.22)

        void ShowOverflow()
        {
            _overflowShown = true;
            Close(ref _overflow);
            var prompt = RC.Overflow;
            var m = prompt.NewMinion;
            _overflow = Popup("Overflow");
            var panel = UIK.Panel(_overflow, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, 10f, 300f, 250f);
            var rib = UIK.Ribbon(_overflow, "칸이 가득 찼어요", Pal.Orange, Pal.OrangeDark, 220f);
            rib.AtCenter(0f, 135f, 220f, 42f);
            LobbyKit.LamPortrait(panel.transform, m.UnitKey, out _, BattleView.StarColor(m.Star)).AtTop(0f, 26f, 90f, 90f);
            var n = UIK.Label(panel.transform, $"{m.Name}  ★{m.Star}", 15, Pal.Ink);
            n.rectTransform.TopBand(118f, 22f);
            var d = UIK.Label(panel.transform, "같은 타입 · 같은 성급 미니언이 부족해 머지할 수 없습니다.\n기존 미니언과 교체하거나, 새 미니언을 판매하세요.", 10.5f, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            d.rectTransform.TopBand(142f, 36f, 14f, 14f);
            var rep = UIK.Button(panel.transform, "교체하기", Pal.Orange, Pal.OrangeDark, 15, () =>
            {
                if (RC.Overflow != prompt || prompt.ReplaceMode) return;
                SetJournalOpen(false);
                RC.OverflowBeginReplace(true);
                View.ReplaceMode = true;
                Close(ref _overflow);
                SetReplaceBanner(true);
            });
            rep.Rt.AtBottom(-68f, 14f, 124f, 46f);
            int sell = DB.SellValue(m.Star);
            var sl = UIK.Button(panel.transform, "판매하기", Pal.Green, Pal.GreenDark, 15, () => { if (RC.Overflow == prompt && !prompt.ReplaceMode) RC.OverflowSell(); });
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
            b.raycastTarget = true;   // 배너를 눌러도 뒤의 스탯 창 · 기록 줄이 열리지 않게
            var incoming = RC.Overflow.NewMinion;
            _replaceSlot = -1;
            LobbyKit.LamPortrait(b.transform, incoming.UnitKey, out _, BattleView.StarColor(incoming.Star)).At(8f, 4f, 38f, 38f);
            _replaceHint = UIK.Label(b.transform, $"{incoming.Name} ★{incoming.Star} · 교체할 양을 고르세요", 12, Color.white);
            _replaceHint.rectTransform.TopBand(4f, 36f, 48f, 4f);
            _confirmReplace = UIK.Button(b.transform, "교체 확정", Pal.Green, Pal.GreenDark, 13, () =>
            {
                if (_replaceSlot < 0 || RC.Overflow?.NewMinion != incoming || !RC.Overflow.ReplaceMode) return;
                View.ReplaceMode = false;
                SetJournalOpen(true);
                RC.OverflowReplace(_replaceSlot);
                SetReplaceBanner(false);
            });
            _confirmReplace.Rt.AtBottom(-50f, 12f, 170f, 50f);
            _confirmReplace.SetEnabled(false);
            var cancel = UIK.Button(b.transform, "취소", Pal.Gray, Pal.GrayDark, 11, () =>
            {
                View.ReplaceMode = false;
                SetJournalOpen(true);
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

        const float BossBannerDuration = 1.36f;

        /// <summary>
        /// 전투 시작 — 'N일차 · 늑대 ×M' 글씨가 크게 찍혔다가 위로 빠진다 (보스 날은 보스 배너가 대신한다).
        /// 누를 수 없는 겉모습만이라 전투는 그대로 흘러간다.
        /// </summary>
        void ShowDayBanner()
        {
            var w = RC.Battle;
            if (w == null || _battleArea == null || w.IsBossWave) return;
            var root = UIK.Node("DayBanner", _battleArea);
            root.AtCenter(0f, 56f, 260f, 64f);
            var cg = UIK.Group(root);
            cg.blocksRaycasts = false;
            cg.interactable = false;
            var t1 = UIK.Label(root, $"{RC.S.Day}일차", 30, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline, 2f);
            t1.raycastTarget = false;
            t1.rectTransform.AtCenter(0f, 10f, 260f, 38f);
            var t2 = UIK.Label(root, $"늑대 ×{w.TotalEnemies}", 13, Pal.Hex("ffe2a8"), TextAnchor.MiddleCenter, true, Pal.Outline);
            t2.raycastTarget = false;
            t2.rectTransform.AtCenter(0f, -18f, 200f, 18f);
            UIFx.Stamp(t1.transform, 1.9f, 0.18f);
            UIK.FadeUp(t2.rectTransform, 8f, 0.18f, 0.14f);
            var start = root.anchoredPosition;
            PrimeTween.Sequence.Create(useUnscaledTime: true)
                .Chain(PrimeTween.Tween.Delay(0.75f))
                .Chain(PrimeTween.Tween.UIAnchoredPosition(root, start, start + Vector2.up * 34f, 0.28f, PrimeTween.Ease.InQuad))
                .Group(PrimeTween.Tween.Alpha(cg, 1f, 0f, 0.28f, PrimeTween.Ease.InQuad))
                .OnComplete(root, x => Object.Destroy(x.gameObject), warnIfTargetDestroyed: false);
        }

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
            var sk = UIK.Pic(root, SpriteLib.Portrait(unitKey) ?? SpriteLib.Icon("Skull"), "BossPortrait");
            sk.rectTransform.AtCenter(-118f, 0f, 44f, 44f);
            var t1 = UIK.Label(root, $"BOSS WAVE · {RC.S.Day}일차", 12, Pal.Hex("ffd6d0"), TextAnchor.MiddleLeft, true, Pal.Outline);
            t1.rectTransform.AtCenter(10f, 14f, 200f, 18f);
            var t2 = UIK.Label(root, name, 22, Color.white, TextAnchor.MiddleLeft, true, Pal.Outline, 1.8f);
            t2.rectTransform.AtCenter(10f, -10f, 200f, 30f);
            ForgeUi.Play(sk.transform, UiCue.Boss, 102f, 82f, delay: .22f);
            UIK.Run(BannerAnim(root));
        }

        IEnumerator BannerAnim(RectTransform root)
        {
            float e = 0f;
            var cg = UIK.Group(root);
            while (e < BossBannerDuration && root != null)
            {
                if (ReadingOrPaused) { yield return null; continue; }
                e += GameRoot.PlayDelta;
                // 들어올 때는 살짝 지나쳤다가 제자리에 박히고(OutBack), 박히는 순간 크게 한 번 출렁, 나갈 때는 가속하며 빠진다
                const float enter = 0.24f;
                float exit = Mathf.Clamp01((e - (BossBannerDuration - 0.2f)) / 0.2f);
                float x = e < enter ? Mathf.LerpUnclamped(-420f, 0f, OutBack(e / enter)) : 420f * exit * exit;
                root.anchoredPosition = new Vector2(x, 40f);
                float hit = Mathf.Clamp01(1f - Mathf.Abs(e - enter) / 0.14f);
                root.localScale = Vector3.one * (1f + 0.09f * hit * hit);
                cg.alpha = 1f - exit;
                yield return null;
            }
            if (root != null) Object.Destroy(root.gameObject);
        }

        static float OutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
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
            float crit = mu != null ? w.MinionAttacker(mu).CritChance : s.MinionCrit(m);
            float range = m.Def.AttackRange / 10000f;

            var panel = UIK.Panel(_hud, Pal.Cream, Pal.Outline, 12f, 2.5f, "MinionInfo");
            _minionInfo = (RectTransform)panel.transform.parent;
            _minionInfo.anchorMin = _minionInfo.anchorMax = new Vector2(0.5f, 0.5f);
            _minionInfo.pivot = new Vector2(0.5f, 0f);
            var linked = ChoiceTree.LinkedKeys();
            var skills = s.RunSkills.Where(k => DB.Skills.TryGetValue(k, out var sk) && sk.Owner == m.Type.SkillTag && !linked.Contains(k)).ToList();
            var innate = m.Def.PassiveSkillList.Where(DB.Skills.ContainsKey).Select(k => DB.Skills[k])
                .Where(sk => sk.OwnerType == "Minion").Select(sk => LobbyKit.CleanDesc(DB.Text(sk.DescKey)))
                .Where(desc => !string.IsNullOrWhiteSpace(desc)).Distinct().ToArray();
            float intrinsicHeight = 0f;
            if (innate.Length > 0)
            {
                string description = "고유 · " + string.Join("\n", innate);
                float multiplier = s.Loadout.SkillPower(m.Type.SkillTag);
                if (multiplier > 1f) description += $"\n고유 기술 위력 +{(multiplier - 1f) * 100f:0}%";
                var native = UIK.BodyLabel(panel.transform, description, 11, Pal.Ink, TextAnchor.UpperLeft);
                native.rectTransform.At(8f, 58f, 214f, 22f);
                intrinsicHeight = Mathf.Max(22f, Mathf.Ceil(native.preferredHeight) + 5f);
                native.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, intrinsicHeight);
            }
            float h = 150f + intrinsicHeight + (skills.Count > 0 ? 24f * skills.Count + 6f : 0f);
            _minionInfo.sizeDelta = new Vector2(230f, h);

            LobbyKit.LamPortrait(panel.transform, m.UnitKey, out _, BattleView.StarColor(m.Star)).At(6f, 4f, 50f, 50f);
            var nm = UIK.Label(panel.transform, $"{m.Name}  <color=#c4902a>★{m.Star}</color>", 14, Pal.Ink, TextAnchor.MiddleLeft);
            nm.rectTransform.At(60f, 6f, 160f, 20f);
            string atkType = m.Type.SplashRadius > 0 ? (m.Def.AttackType == "Melee" ? "근거리 범위" : "원거리 범위") : m.Def.AttackType == "Melee" ? "근거리 단일" : m.Def.AttackType == "Area" ? "원거리 범위" : m.Def.AttackType == "Support" ? "보조 (회복)" : "원거리 단일";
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
                cell.rectTransform.At(6f + i * 54f, 58f + intrinsicHeight, 50f, 40f);
                var l = UIK.Label(cell.transform, labels[i], 8.5f, Pal.InkSoft, TextAnchor.UpperCenter, false);
                l.rectTransform.Fill(0, 4, 0, 0);
                var v = UIK.Label(cell.transform, vals[i], 12, Pal.Ink, TextAnchor.LowerCenter);
                v.rectTransform.Fill(0, 0, 0, 5);
                v.OneLine();
            }
            s.Loadout.MinionLevelBonus.TryGetValue(m.Type.SkillTag, out var lvb);
            float bonus = s.MinionAtkBonus(m) - lvb;
            float still = s.MinionAttack(m);   // 전투 버프를 뺀 공격력
            string inBattle = still > 0f && m.Def.TargetPriority != "Barricade" && Mathf.Abs(atk / still - 1f) > 0.005f ? $" × 전투 효과 {atk / still:0.##}" : "";
            var f = UIK.Label(panel.transform, $"기본 {m.Def.Attack} × 성급 {RunState.StarMul(m.Star):0.#} × (1 + 레벨 {lvb * 100f:0}% + 미니언 공격력 {bonus * 100f:0}%){inBattle}", 9, Pal.InkSoft, TextAnchor.MiddleLeft, false);
            f.rectTransform.At(8f, 102f + intrinsicHeight, 216f, 30f);
            float y = 134f + intrinsicHeight;
            foreach (var k in skills)
            {
                var sk = DB.Skills[k];
                var card = UIK.Box(panel.transform, Pal.Hex("cdeec2"), 6f, "Skill");
                card.rectTransform.At(6f, y, 218f, 21f);
                var st = UIK.BodyLabel(card.transform, $"{DB.Text(sk.NameKey)} — {DB.Text(sk.DescKey)}", 10, Pal.GreenDark, TextAnchor.MiddleLeft);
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
            _minionInfo.SetAsLastSibling();   // 웨이브 진행 표시보다 상세 정보를 앞에 그린다.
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
                Confirm("정말 포기할까요?\n처치한 만큼 경험치, 버틴 날만큼 보상을 받습니다.", () => { Close(ref _pause); RC.GiveUp(); });
            });
            give.Rt.AtTop(0f, 140f, 200f, 40f);
            // 설정 — 소리 · 진동 (UI 기획서 p.14)
            SettingsRows.Build((RectTransform)panel.transform, 192f, 220f, Pal.Ink);
            UIK.Pop(panel.transform.parent, 0.85f);
        }

        void Confirm(string msg, System.Action yes)
        {
            if (_giveUpConfirm != null) return;
            var pop = _giveUpConfirm = Popup("Confirm", 0.6f);
            var panel = UIK.Panel(pop, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var panelRect = (RectTransform)panel.transform.parent;
            panelRect.AtCenter(0f, 0f, 270f, 160f);
            UIK.SlideIn(panelRect, Vector2.down * 10f, 0.16f);
            var t = UIK.Label(panel.transform, msg, 12, Pal.Ink, TextAnchor.MiddleCenter, false);
            t.rectTransform.TopBand(14f, 70f, 12f, 12f);
            var no = UIK.Button(panel.transform, "취소", Pal.Gray, Pal.GrayDark, 14, () => Close(ref _giveUpConfirm));
            no.Rt.AtBottom(-62f, 14f, 110f, 42f);
            var ok = UIK.Button(panel.transform, "확인", Pal.Red, Pal.RedDark, 14, () => { Close(ref _giveUpConfirm); yes(); });
            ok.Rt.AtBottom(62f, 14f, 110f, 42f);
        }

        void ShowAcquired()
        {
            Close(ref _acquired);
            _acquired = Popup("Acquired");
            UIK.Hit(_acquired.GetChild(0) as RectTransform, () => Close(ref _acquired), false);
            var panel = UIK.Panel(_acquired, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            prt.AtCenter(0f, -6f, 320f, 460f);
            var rib = UIK.Ribbon(_acquired, RC.Battle != null && !RC.Battle.Ended ? "기술 트리 · 일시정지" : "기술 트리", Pal.Orange, Pal.OrangeDark, 220f);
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
                        var other = ChoiceTree.Required(s, c).Where(k => !ChoiceTree.Picked(s, k) && DB.Choices.TryGetValue(k, out var rq) && rq.Family != fam)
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
            UIK.Hit(_detail.GetChild(0) as RectTransform, () => Close(ref _detail), false);
            var s = RC.S;
            var w = RC.Battle;
            string title, body;
            switch (kind)
            {
                case "hp":
                    title = "영웅 체력";
                    body = $"체력  {RunState.Gauge(s.HeroHp, s.HeroMaxHp)}\n방어력  {s.HeroDefence:0}\n받는 피해 감소  {(w != null ? w.HeroDtr : s.Player.R(StatKind.DamageTakenReduce)) * 100f:0}%\n울타리 내구도  {(w != null ? RunState.Gauge(w.Barricades[0].Hp, w.Barricades[0].Max) : RunState.Gauge(s.BarricadeHp, s.BarricadeMax))}";
                    break;
                case "atk":
                    title = "영웅 공격";
                    body = $"공격력  {(w != null ? w.HeroAtk : s.HeroAttack):0}\n공격 속도  {(w != null ? w.HeroAspd : s.HeroAttackSpeed):0.00}회/초\n치명타  {s.HeroCritChance * 100f:0}% · {s.HeroCritDamage * 100f:0}%\n사거리  {(w != null ? w.HeroRange : Mathf.Max(s.HeroDef.AttackRange / 10000f, WoollyDefense.Battle.BattleWorld.HeroReach(s))):0.#}m · 행운 {s.Luck / 100f:0.#}%";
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
            bool minions = kind == "minion";
            float height = minions ? 116f + Mathf.Max(1, s.Board.Count) * 15f : 190f;
            prt.AtCenter(0f, 0f, 270f, height);
            if (minions)
            {
                for (int star = 1; star <= 5; star++)
                {
                    var chip = UIK.Box(panel.transform, BattleView.StarColor(star), 5f, "StarColor");
                    chip.rectTransform.At(16f + (star - 1) * 47f, 38f, 44f, 21f);
                    UIK.Label(chip.transform, $"{star}성", 11, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline)
                        .rectTransform.Fill();
                }
            }
            var t = UIK.Label(panel.transform, title, 15, Pal.Ink);
            t.rectTransform.TopBand(10f, 22f);
            var b = UIK.Label(panel.transform, body, 12, Pal.Ink, TextAnchor.UpperLeft, false);
            b.rectTransform.Fill(16, minions ? 66 : 40, 16, 10);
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
            var w = RC.Battle;
            string enemy = RC.LastBossPercent >= 0 ? $"보스 체력 {RC.LastBossPercent}%" : $"남은 늑대 {w?.RemainingAliveCount() ?? 0}마리";
            string state = w != null ? $"{enemy} · 남은 시간 {w.TimeLeft:0.0}초" :
                RC.LastOutcome == Battle.BattleOutcome.HeroDead ? "이전 버전 저장 · 오늘 전투 재시작" : "제한 시간 종료 · 오늘 방어 정산";
            var t = UIK.Label(panel.transform, $"{RC.S.Day}일차 · {state}\n울타리 {RC.S.BarricadeHp / RC.S.BarricadeMax:P0} · 누적 처치 {RC.S.Kills}마리", 12, Pal.Ink);
            t.rectTransform.TopBand(112f, 40f);
            var rev = UIK.Button(panel.transform, "광고 보고 이어하기", Pal.Green, Pal.GreenDark, 15, () =>
                Ads.ShowRewarded("AD_Revive", AutoRevive, msg => GameRoot.I.Toast(msg)));
            rev.Rt.AtTop(0f, 179f, 240f, 46f);
            var play = UIK.Icon(rev.Face.transform, "Play", 20f);
            play.rectTransform.At(10f, 8f, 20f, 20f);
            GameRoot.I.FreeRewardLabel(rev, "무료 이어하기", play);
            UIK.Label(panel.transform, "영웅 체력만 100% 회복 · 모험당 1회", 11, Pal.InkSoft).rectTransform.TopBand(151f, 24f);
            var give = UIK.Button(panel.transform, "모험 끝내고 보상 보기", Pal.Gray, Pal.GrayDark, 13, () =>
            {
                Close(ref _result);
                RC.DeclineRevive();
            });
            give.Rt.AtTop(0f, 230f, 220f, 38f);
            UIK.FadeUp(t.rectTransform, 10f, 0.22f, 0.12f);
            UIK.RevealActionAfter(rev.Rt, 0.42f);
            UIK.RevealActionAfter(give.Rt, 0.42f);
            UIK.Pop(prt, 0.8f);
        }

        void ShowResult()
        {
            Close(ref _result);
            Close(ref _choice);
            var r = RC.Result;
            var st = Settlement;
            _result = Popup("Result", 0.8f);
            if (!r.Victory) { ShowLoss(); return; }
            var panel = UIK.Panel(_result, Pal.Cream, Pal.CardCreamLine, 14f, 3f);
            var prt = (RectTransform)panel.transform.parent;
            // 보상 줄 수에 맞춰 목록 높이를 정한다 (한 줄 27 · 최대 6줄은 스크롤 없이). 상자 버튼이 있으면 그만큼 창을 늘려
            // 마지막 줄이 버튼 위에서 잘리지 않게 한다. 줄이 적어도 창은 예전 크기(440) 아래로 줄이지 않는다. 2026-12-10
            bool chestRow = Outgame.ChestReady(Stage);
            int rowCount = 1 + (st.FirstClear ? 1 : 0) + Outgame.TotalRewards(st.Rewards).Count();
            float chestH = chestRow ? 41f : 0f;
            float boxH = Mathf.Max(27f * Mathf.Min(rowCount, 6) + 9f, 440f - 185f - 76f - chestH);
            float panelH = 185f + boxH + chestH + 76f;
            prt.AtCenter(0f, 0f, 300f, panelH);
            bool finale = ExpeditionClear;
            var rib = UIK.Ribbon(_result, finale && st.FirstClear ? "원정 완주!" : "생존 성공!", Pal.Gold, Pal.GoldDark, 220f);
            Sound.Play("Victory");
            Sound.Bgm(null);
            rib.AtCenter(0f, panelH * 0.5f - 2f, 220f, 46f);
            UIK.SlideIn(rib, Vector2.up * 12f, 0.22f);
            var heroSpot = UIK.Node("HeroSpot", panel.transform);
            heroSpot.AtTop(0f, 22f, 90f, 90f);
            {
                // 승리 — 대장 뒤로 빛살이 천천히 돌고, 등장 순간 빛이 터진다
                ForgeUi.Play(heroSpot, UiCue.Victory, 277f, 161f, delay: .12f);
                UIFx.Rays(heroSpot, new Color(1f, 0.85f, 0.3f, 0.55f), 170f, 0f, 0f, 7f);
                var halo = UIK.Pic(panel.transform, SpriteLib.Fx("Glow"));
                halo.color = new Color(1f, 0.85f, 0.3f, 0.7f);
                halo.rectTransform.AtTop(0f, 6f, 130f, 130f);
                UIK.Breathe(halo.transform, 0.08f, 1.1f);
                UIFx.Burst(heroSpot, new Color(1f, 0.9f, 0.5f, 0.9f), 190f, 0.55f, 0.1f);
            }
            var hero = UIK.Pic(panel.transform, SpriteLib.Portrait(RC.S.HeroDef.Key));
            hero.rectTransform.AtTop(0f, 22f, 90f, 90f);
            UIK.Pop(hero.rectTransform, 0.5f, 0.34f, 0.08f);
            var days = UIK.Label(panel.transform, $"생존 {r.SurvivedDays}일 / {RC.S.TotalDays}일", 16, Pal.Ink);
            days.rectTransform.TopBand(114f, 24f);
            UIK.FadeUp(days.rectTransform, 12f, 0.24f, 0.12f);
            // 버틴 날이 0일부터 차오른다
            int survived = r.SurvivedDays, totalDays = RC.S.TotalDays;
            UIFx.CountUp(days, 0, survived, d => $"생존 {d}일 / {totalDays}일", Mathf.Clamp(0.12f + survived * 0.05f, 0.3f, 0.7f), 0.14f);
            float stampAt = 0.34f + Mathf.Clamp(0.12f + survived * 0.05f, 0.3f, 0.7f);
            if (st.NewBest)
            {
                // 최고 기록 — 대장 오른쪽에 도장
                var seal = ResultSeal(panel.transform, "최고 기록!", Pal.Hex("e8a21a"), 76f);
                seal.AtTop(86f, 70f, 76f, 22f);
                seal.localRotation = Quaternion.Euler(0f, 0f, -12f);
                ForgeUi.Play(seal, UiCue.Record, 121f, 65f, delay: stampAt + .18f, behind: true);
                UIFx.Stamp(seal, 1.7f, 0.2f, stampAt, () => { Sound.Play("Coin", 0.8f); UIK.Shake(prt, 3f, 0.16f); });
            }
            if (st.LevelUp)
            {
                // 계정 레벨업 — 대장 왼쪽에 배지
                var lvSeal = ResultSeal(panel.transform, $"Lv.{Outgame.P.AccountLevel} 달성!", Pal.Hex("3f9a45"), 76f);
                lvSeal.AtTop(-86f, 70f, 76f, 22f);
                lvSeal.localRotation = Quaternion.Euler(0f, 0f, 10f);
                UIFx.Stamp(lvSeal, 1.7f, 0.2f, stampAt + (st.NewBest ? 0.22f : 0f), () => { Sound.Play("LevelUp", 0.6f); UIFx.Sparkle(lvSeal, 6, 40f, 0f, size: 10f); });
            }
            var best = UIK.Label(panel.transform, st.NewBest ? $"<color=#e8a21a>최고 기록 갱신!</color> (이전 {st.PrevBest}일) · 처치 {r.Kills}마리" : $"최고 기록 {Outgame.StageSave(Stage.Key).BestDay}일 · 처치 {r.Kills}마리", 11, Pal.InkSoft, TextAnchor.MiddleCenter, false);
            best.rectTransform.TopBand(138f, 18f);
            UIK.FadeUp(best.rectTransform, 10f, 0.20f, 0.23f);

            string advice = finale ? (st.FirstClear ? $"{RC.TodayBoss()?.Name ?? "최종 보스"} 격파 · 전 챕터 완주" : "원정 재완주 · 이번 기록과 보상") : "다음 모험에서 더 높은 챕터에 도전하세요";
            UIK.Label(panel.transform, advice, 11, Pal.InkSoft).rectTransform.TopBand(158f, 24f);
            var box = UIK.Box(panel.transform, Pal.Hex("efe2c4"), 10f, "Rewards");
            box.rectTransform.TopBand(185f, boxH, 14f, 14f);
            var content = UIK.VScroll(box.transform, out var sr, 3f, new RectOffset(8, 8, 6, 6));
            sr.GetComponent<RectTransform>().Fill();
            var claimedChests = new System.Collections.Generic.List<RewardLine>();
            UIButton doubleButton = null;
            int drawn = 0;   // 이미 보여 준 줄은 다시 그릴 때 사라졌다 나타나지 않게
            string BonusButtonTitle()
            {
                if (st.Doubled) return "받기 완료";
                if (!Outgame.CanDoubleRunRewards(st)) return "재화 가득 참";
                var limited = Outgame.TotalRewards(st.Rewards).Any(line =>
                    (line.Key == "Gold" || line.Key == "Gem") && (line.Amount == 0 || Outgame.RunBonusAmount(line) < line.Amount));
                return limited ? "추가 보상 받기" : "재화 2배";
            }
            void DrawRows(bool revealBonus = false)
            {
                UIK.Clear(content);
                int n = 0;
                void Row(string icon, string text) => AddRewardRow(content, icon, text, n++ >= drawn);
                Row("Star", $"계정 경험치 +{st.AccountExp}" + (st.LevelUp ? $"  <color=#2f8a35>Lv.{Outgame.P.AccountLevel} 달성!</color>" : ""));
                if (st.FirstClear) Row("Check", string.IsNullOrEmpty(st.NewHero) ? "<color=#c4902a>최초 클리어 보상</color>" : $"<color=#2f8a35>첫 클리어 · {DB.UnitName(st.NewHero)} 합류!</color>");
                foreach (var line in Outgame.TotalRewards(st.Rewards))
                {
                    long extra = Outgame.RunBonusAmount(line);
                    string amount = $"+{UIK.Num(line.Amount)}";
                    if (st.BonusPaid.TryGetValue(line.Key, out var paid))
                        amount = $"+{UIK.Num(line.Amount + paid)}  (보너스 +{UIK.Num(paid)})";
                    else if (!st.Doubled && extra > 0)
                        amount += Ads.FreeRewards ? $"  (보너스 +{UIK.Num(extra)})" : $"  (광고 시 +{UIK.Num(extra)} 추가)";
                    if (line.Deferred > 0) amount += $"  (우편 +{UIK.Num(line.Deferred)})";
                    Row(IconOf(line.Key), $"{DB.ItemName(line.Key)} {amount}");
                    if (revealBonus && paid > 0)
                        RewardLight((RectTransform)content.GetChild(content.childCount - 1).GetChild(0), line.Key);
                }

                if (doubleButton != null)
                {
                    doubleButton.SetEnabled(Outgame.CanDoubleRunRewards(st));
                    if (!Ads.FreeRewards || !Outgame.CanDoubleRunRewards(st))
                        doubleButton.SetText(BonusButtonTitle());
                }
                foreach (var line in claimedChests)
                    Row(IconOf(line.Key), $"상자 · {DB.ItemName(line.Key)} +{line.Amount}" +
                        (line.Deferred > 0 ? $"  (우편 +{UIK.Num(line.Deferred)})" : ""));
                drawn = n;
            }
            DrawRows();
            if (chestRow)
            {
                UIButton chests = null;
                chests = UIK.Button(panel.transform, "생존 상자 모두 받기", Pal.Orange, Pal.OrangeDark, 13, () =>
                {
                    var claimed = Outgame.ClaimReadyChests(Stage);
                    if (claimed.Count == 0) return;
                    chests.SetEnabled(false);
                    chests.SetText("생존 상자 수령 완료");
                    ForgeUi.Play(chests.Rt, UiCue.Chest, 128f, 61f);
                    claimedChests.AddRange(claimed);
                    DrawRows();
                });
                chests.Rt.AtTop(0f, 185f + boxH + 7f, 200f, 34f);
            }
            float readTime = RepeatExpeditionClear ? 0f : 0.60f + Mathf.Min(6, content.childCount - 1) * 0.075f;
            var ok = UIK.Button(panel.transform, "확인", Pal.Gold, Pal.GoldDark, 17, () => ReturnToLobby());
            if (Outgame.CanDoubleRunRewards(st))
            {
                // 광고 보고 보상 2배 (컨셉 기획서 p.36 · AdPlacement AD_DoubleReward)
                ok.Rt.AtBottom(70f, 14f, 124f, 48f);
                doubleButton = UIK.Button(panel.transform, BonusButtonTitle(), Pal.Blue, Pal.BlueDark, 15, () =>
                {
                    if (!Outgame.CanDoubleRunRewards(st)) { DrawRows(); return; }
                    Ads.ShowRewarded("AD_DoubleReward", () =>
                    {
                        if (!Outgame.DoubleRunRewards(st)) return;
                        Sound.Play("Coin");
                        GameRoot.I.Toast("추가 재화 보상을 받았습니다.");
                        if (sr == null) return;   // 광고를 보는 동안 결과 창이 닫혔으면 다시 그릴 것이 없다
                        float scrollPosition = sr.verticalNormalizedPosition;
                        DrawRows(revealBonus: true);
                        Canvas.ForceUpdateCanvases();
                        sr.verticalNormalizedPosition = scrollPosition;
                    }, msg => GameRoot.I.Toast(msg));
                });
                UIK.RevealActionAfter(doubleButton.Rt, readTime);
                doubleButton.Rt.name = "DoubleReward";
                doubleButton.Rt.AtBottom(-70f, 14f, 124f, 48f);
                var pl = UIK.Icon(doubleButton.Face.transform, "Play", 16f);
                pl.rectTransform.At(7f, 8f, 16f, 16f);
                GameRoot.I.FreeRewardLabel(doubleButton, "무료 " + BonusButtonTitle(), pl);
            }
            else ok.Rt.AtBottom(0f, 14f, 170f, 48f);
            UIK.RevealActionAfter(ok.Rt, readTime);
            UIK.Pop(prt, 0.8f);
        }

        /// <summary>결과 창 도장 딱지 — 테두리 있는 작은 색 띠에 흰 글씨.</summary>
        static RectTransform ResultSeal(Transform parent, string text, Color face, float w)
        {
            var edge = UIK.Box(parent, Pal.Outline, 6f, "Seal");
            var rt = edge.rectTransform;
            rt.sizeDelta = new Vector2(w, 22f);
            edge.raycastTarget = false;
            var fill = UIK.Box(rt, face, 5f, "Face");
            fill.rectTransform.Fill(2f, 2f, 2f, 2f);
            fill.raycastTarget = false;
            var t = UIK.Label(rt, text, 11, Color.white, TextAnchor.MiddleCenter, true, Pal.Outline);
            t.rectTransform.Fill(3f, 0f, 3f, 1f);
            t.raycastTarget = false;
            return rt;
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

        static void AddRewardRow(RectTransform content, string icon, string text, bool animate = true)
        {
            var row = UIK.Node("Row", content);
            UIK.Layout(row, 24f);
            if (animate) UIK.FadeUp(row, 12f, 0.22f, 0.32f + Mathf.Min(6, row.GetSiblingIndex()) * 0.075f);
            var ic = UIK.Pic(row, SpriteLib.Icon(icon));
            ic.rectTransform.At(0f, 2f, 20f, 20f);
            var t = UIK.Label(row, text, 12, Pal.Ink, TextAnchor.MiddleLeft);
            t.rectTransform.Fill(26, 0, 0, 0);
            t.OneLine();
        }
    }
}
