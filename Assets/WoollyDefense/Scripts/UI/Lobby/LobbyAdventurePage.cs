using System.Collections.Generic;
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
    /// 모험 탭 (기본) — 스테이지 이름 · 최고 생존 일수 · 영웅과 미니언 · 생존 상자 · 시작 버튼 · 공지 띠 (UI 기획서 p.25).
    /// </summary>
    public class LobbyAdventurePage : LobbyPage
    {
        static readonly string[] Notices =
        {
            "<color=#ffd84a>[공지]</color> 신규 영웅 ‘방패 양’ — ‘양떼 마을’ 클리어 후 조각을 모아 해금하세요!",
            "<color=#ffd84a>[이벤트]</color> 고급 상자는 40회 안에 전설 장비가 확정됩니다.",
            "<color=#ffd84a>[공지]</color> 최고 생존 일수를 늘려 스테이지별 생존 상자를 받아 가세요.",
            "<color=#ffd84a>[공지]</color> 특성은 계정 레벨이 오르면 하나씩 열립니다.",
        };

        static int _noticeIdx;
        RectTransform _noticeRt, _noticeView;
        Text _noticeText;
        readonly List<(Image image, Sprite[] frames)> _actors = new List<(Image, Sprite[])>();
        static int _nextDisplayIndex;
        int _displayIndex;
        string _shownStage;
        float _noticeX, _noticeTime, _idleTime;

        public override void OnShow()
        {
            int count = DB.MinionTypes.Count;
            _displayIndex = count == 0 ? 0 : _nextDisplayIndex % count;
            _nextDisplayIndex = count == 0 ? 0 : (_displayIndex + 5) % count;
        }

        public LobbyAdventurePage(LobbyScreen l) : base(l) { }

        public override Color Bg => Pal.Hex("475c5e");

        public override void Build(RectTransform root)
        {
            _actors.Clear();
            _idleTime = 0f;
            var stage = Outgame.LobbyStage;
            var save = Outgame.StageSave(stage.Key);

            // 맵 배경 (선택한 스테이지의 전투 맵)
            var scene = UIK.Node("Scene", root);
            scene.Fill();
            scene.gameObject.AddComponent<RectMask2D>();
            var bgSprite = SpriteLib.LobbyCamp(Outgame.LobbyStageTheme(stage));
            if (bgSprite != null)
            {
                var bg = UIK.Pic(scene, bgSprite, "Map");
                bg.preserveAspect = false;
                var arf = bg.gameObject.AddComponent<AspectRatioFitter>();
                arf.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                arf.aspectRatio = bgSprite.rect.width / Mathf.Max(1f, bgSprite.rect.height);
            }
            if (_shownStage != null && _shownStage != stage.Key)
            {
                var fade = UIK.Group(scene);
                fade.alpha = 0f;
                UIK.Run(UIK.Fade(fade, 1f, 0.28f));
            }
            _shownStage = stage.Key;
            var col = LK.Column(root);
            var plaque = UIK.Panel(col, Pal.Cream, Pal.GoldDark, 8f, 2f, "StageSelector");
            LK.Outer(plaque).AtTop(0f, 17f, 218f, 44f);
            var title = LK.Txt(col, $"{stage.StageIndex}. {DB.Text(stage.NameKey)} <size=13>▼</size>", 22, Pal.Ink);
            title.rectTransform.AtTop(0f, 19f, 208f, 40f);
            title.OneLine();
            var titleHit = UIK.Node("TitleHit", col);
            titleHit.AtTop(0f, 17f, 218f, 44f);
            UIK.Hit(titleHit, () => LobbyStagePopup.Show(), visual: title.rectTransform);

            string best = $"최고 생존 일수: {LK.C(save.BestDay + "일", LK.GoldText)}";
            if (save.Cleared) best += "  ·  " + LK.C("클리어", LK.GreenLight);
            var bestT = LK.Txt(col, best, 12, Color.white, TextAnchor.MiddleCenter, true);
            bestT.rectTransform.AtTop(0f, 59f, 280f, 26f);

            // 햄버거 메뉴
            var menu = UIK.Button(col, "", LK.TabFace, LK.TabLine, 12, () => L.OpenMenu(), 9f);
            menu.Rt.At(6f, 3f, 44f, 44f);
            UIK.Icon(menu.Rt, "Menu", 20f).rectTransform.AtCenter(0f, 2f, 20f, 20f);

            // 미션 (v0.6 BM — 보석 주요 통로) — 햄버거 메뉴 아래, 받을 수 있으면 빨간 점
            var mission = UIK.Button(col, "", Pal.Gold, Pal.GoldDark, 12, () => LobbyMissionPopup.Show(), 9f);
            mission.Rt.name = "MissionButton";
            mission.Rt.At(6f, 51f, 44f, 48f);
            UIK.Icon(mission.Rt, "Check", 20f).rectTransform.AtCenter(0f, 7f, 20f, 20f);
            var ml = LK.Txt(mission.Rt, "미션", 10, Color.white, TextAnchor.MiddleCenter, true);
            ml.rectTransform.BottomBand(2f, 15f);
            if (Outgame.AnyMissionClaimable()) LK.Dot(mission.Rt, -3f, -3f);
            // 행운의 돌림판 (v0.9) — 미션 아래, 무료 회전이 남으면 빨간 점
            LobbyWheelPopup.LobbyButton(col)?.At(6f, 103f, 44f, 48f);

            // 영웅 + 미니언
            var sceneCol = LK.Column(scene);
            var stage2 = UIK.Node("Stage", sceneCol);
            stage2.Fill(0f, 0f, 0f, 0f);
            var hero = Outgame.CurrentHero;
            GroundShadow(stage2, 0f, 1f, 59f);
            AddActor(stage2, hero.Key, "Hero", 0f, 48f, 110f, hero: true);

            Vector2[] spots = { new Vector2(-79f, 78f), new Vector2(77f, 89f), new Vector2(-95f, -5f), new Vector2(93f, 2f), new Vector2(-32f, 124f) };
            // 영웅 1 + 편성한 램 5 (v0.8)
            int si = 0;
            foreach (var key in Outgame.Deck)
            {
                if (si >= spots.Length) break;
                GroundShadow(stage2, spots[si].x, spots[si].y - 27f, 47f);
                var m = AddActor(stage2, key, "Minion", spots[si].x, spots[si].y, 62f);
                if (spots[si].x > 0f) m.localScale = new Vector3(-1f, 1f, 1f);
                si++;
            }

            // 생존 상자 — 다음 받을 상자 · 받을 수 있으면 빨간 점
            var next = Outgame.NextChest(stage);
            bool ready = Outgame.ChestReady(stage);
            var chest = UIK.Button(col, "", ready ? Pal.Green : Pal.Hex("314f4c"),
                ready ? Pal.GreenDark : Pal.Outline, 12, () => OnChest(stage), 9f);
            chest.Rt.name = "Chest";
            chest.Rt.AtBottom(0f, 110f, 184f, 46f);
            var ci = UIK.Icon(chest.Rt, "Chest", 30f);
            ci.rectTransform.At(8f, 8f, 30f, 30f);
            var chestName = LK.Txt(chest.Rt, "생존 상자", 11, LK.GoldText, TextAnchor.MiddleLeft, true);
            chestName.rectTransform.At(46f, 3f, 130f, 18f);
            string progress = next == null ? "모든 보상 수령 완료" : ready ? "보상 받기" : $"최고 기록 {save.BestDay}/{next.Day}일";
            var chestStatus = LK.Txt(chest.Rt, progress, 13, Color.white, TextAnchor.MiddleLeft, true);
            chestStatus.rectTransform.At(46f, 20f, 130f, 22f);
            if (next != null)
            {
                var track = UIK.Box(chest.Rt, Pal.Outline, 1f, "ChestProgress");
                track.rectTransform.At(46f, 40f, 124f, 3f);
                float fraction = Mathf.Clamp01((float)save.BestDay / Mathf.Max(1, next.Day));
                if (fraction > 0f)
                {
                    var fill = UIK.Box(track.transform, ready ? LK.GreenLight : LK.GoldText, 1f, "Fill");
                    fill.rectTransform.At(0f, 0f, 124f * fraction, 3f);
                }
            }
            if (ready) LK.Dot(chest.Rt, -3f, -3f);

            // 시작 버튼
            bool unlocked = Outgame.StageUnlocked(stage);
            var start = UIK.Button(col, "", Pal.Green, Pal.GreenDark, 26, () => OnStart(), 14f);
            start.Rt.AtBottom(0f, 34f, 200f, 66f);
            var st = LK.Txt(start.Rt, Outgame.P.NextDayCoachSeen || PlayerProfile.Get(Outgame.P.Counters, "C:PlayStage") > 0 ? "시작" : "첫 모험 시작", 27, Color.white, TextAnchor.MiddleCenter, true);
            st.rectTransform.anchorMin = new Vector2(0f, 0.4f);
            st.rectTransform.anchorMax = new Vector2(1f, 1f);
            st.rectTransform.offsetMin = new Vector2(4f, 0f);
            st.rectTransform.offsetMax = new Vector2(-4f, -3f);
            start.Label = st;
            var cost = LK.HRow(start.Rt, 2f);
            LK.RowIcon(cost, SpriteLib.Icon("Bolt"), 16f);
            LK.RowText(cost, "x" + stage.StaminaCost, 13, Outgame.P.Stamina >= stage.StaminaCost ? Color.white : LK.RedLight, true);
            cost.AtAnchor(0.5f, 0.27f, 0f, 0f, 0f, 18f);
            start.SetEnabled(unlocked);

            // 공지 띠
            var bar = UIK.Box(root, new Color(0.08f, 0.07f, 0.1f, 0.62f), 0f, "Notice");
            bar.rectTransform.BottomBand(4f, 22f);
            _noticeView = bar.rectTransform;
            bar.gameObject.AddComponent<RectMask2D>();
            var nt = _noticeText = LK.Txt(bar.transform, Notices[_noticeIdx % Notices.Length], 11, Color.white, TextAnchor.MiddleLeft);
            nt.horizontalOverflow = HorizontalWrapMode.Overflow;
            _noticeRt = nt.rectTransform;
            _noticeRt.anchorMin = new Vector2(0f, 0f);
            _noticeRt.anchorMax = new Vector2(0f, 1f);
            _noticeRt.pivot = new Vector2(0f, 0.5f);
            _noticeRt.sizeDelta = new Vector2(nt.preferredWidth + 10f, 0f);
            _noticeTime = 0f;
            _noticeX = 10f;
            _noticeRt.anchoredPosition = new Vector2(_noticeX, 0f);
        }

        static void GroundShadow(RectTransform parent, float x, float y, float width)
        {
            var shadow = UIK.Pic(parent, SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), "FootShadow");
            shadow.rectTransform.AtCenter(x, y, width, width * 0.35f);
        }

        RectTransform AddActor(RectTransform parent, string key, string name, float x, float y, float size, bool hero = false)
        {
            var frames = SpriteLib.CampIdleFrames(key, hero);
            var image = UIK.Pic(parent, SpriteLib.SamplePose(frames, Mathf.Repeat(_actors.Count * 0.25f, 1f)), name);
            image.rectTransform.AtCenter(x, y, size, size);
            _actors.Add((image, frames));
            return image.rectTransform;
        }

        public override void Tick(float dt)
        {
            _idleTime = Mathf.Repeat(_idleTime + dt, SpriteLib.IdleSeconds);
            for (int i = 0; i < _actors.Count; i++)
            {
                var actor = _actors[i];
                var sprite = SpriteLib.SamplePose(actor.frames, Mathf.Repeat(_idleTime / SpriteLib.IdleSeconds + i * 0.25f, 1f));
                if (actor.image.sprite != sprite) actor.image.sprite = sprite;
            }

            _noticeTime += dt;
            float width = _noticeRt.sizeDelta.x;
            if (width > _noticeView.rect.width - 20f)
            {
                if (_noticeTime <= 2f) return;
                _noticeX -= 18f * dt;
                _noticeRt.anchoredPosition = new Vector2(_noticeX, 0f);
                if (_noticeX > -width) return;
            }
            else if (_noticeTime < 5f) return;

            _noticeIdx = (_noticeIdx + 1) % Notices.Length;
            _noticeText.text = Notices[_noticeIdx];
            _noticeRt.sizeDelta = new Vector2(_noticeText.preferredWidth + 10f, 0f);
            _noticeTime = 0f;
            _noticeX = 10f;
            _noticeRt.anchoredPosition = new Vector2(_noticeX, 0f);
        }

        void OnStart()
        {
            var stage = Outgame.LobbyStage;
            if (!Outgame.StageUnlocked(stage))
            {
                GameRoot.I.Toast("아직 잠긴 스테이지입니다");
                return;
            }
            Outgame.UpdateStamina();
            if (Outgame.P.Stamina < stage.StaminaCost)
            {
                GameRoot.I.Toast("스태미나가 부족합니다");
                LobbyShopPage.ShowStaminaPopup();
                return;
            }
            GameRoot.I.StartRun(stage);
        }

        static void OnChest(StageRow stage)
        {
            var next = Outgame.NextChest(stage);
            if (next == null)
            {
                GameRoot.I.Toast("이 스테이지의 생존 상자를 모두 받았습니다");
                return;
            }
            if (Outgame.ChestReady(stage))
            {
                var lines = Outgame.ClaimReadyChests(stage);
                if (lines.Count > 0) LK.ShowRewards("생존 상자 모두 받기", lines, DB.Text(stage.NameKey));
                return;
            }
            LK.ShowRewards("생존 상자", Outgame.LobbyRewardPreview(next.RewardKey),
                           $"최고 생존 {next.Day}일 달성 시 받을 수 있어요 (현재 {Outgame.StageSave(stage.Key).BestDay}일)", preview: true);
        }
    }

    /// <summary>스테이지 선택 (UI 기획서 p.26) — 맵 배경 카드 · 생존 상자 · 잠김 표시.</summary>
    public static class LobbyStagePopup
    {
        public static void Show()
        {
            float h = 150f + DB.StageList.Count * 134f;
            LobbyPopup.Show("모험", 344f, h, p =>
            {
                var view = UIK.VScroll(p.Body, out var sr, 10f, new RectOffset(8, 8, 4, 8));
                LK.RT(sr).Fill(2f, 30f, 2f, 68f);
                foreach (var s in DB.StageList) Card(view, s, p);
                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 16, p.Close);
                close.Rt.AtBottom(0f, 12f, 150f, 46f);
            });
        }

        static void Card(RectTransform content, StageRow s, LobbyPopup popup)
        {
            bool unlocked = Outgame.StageUnlocked(s);
            bool selected = Outgame.P.SelectedStage == s.Key;
            var save = Outgame.StageSave(s.Key);

            var holder = LK.Row(content, 124f, "Stage_" + s.Key);
            var fill = UIK.Panel(holder, Pal.PanelDark, selected ? Pal.Gold : Pal.Outline, 14f, selected ? 4f : 2.5f, "Card");
            var outer = LK.Outer(fill);
            outer.Fill();
            fill.gameObject.AddComponent<Mask>();

            var bgSprite = SpriteLib.LobbyCamp(Outgame.LobbyStageTheme(s));
            if (bgSprite != null)
            {
                var bg = UIK.Pic(fill.transform, bgSprite, "Map");
                bg.preserveAspect = false;
                var arf = bg.gameObject.AddComponent<AspectRatioFitter>();
                arf.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                arf.aspectRatio = bgSprite.rect.width / Mathf.Max(1f, bgSprite.rect.height);
            }
            var shade = UIK.Box(fill.transform, new Color(0f, 0f, 0f, 0.28f), 0f, "Shade");
            shade.rectTransform.Fill();

            var nm = LK.Txt(fill.transform, $"{s.StageIndex}. {DB.Text(s.NameKey)}", 19, Color.white, TextAnchor.MiddleLeft, true);
            nm.rectTransform.At(16f, 8f, 260f, 28f);
            // 권장 전투력 (아웃게임 기획서 p.08) — 지금 전투력이 넘으면 초록, 모자라면 빨강
            string rec = s.RecommendPower > 0 ? $" · 권장 <color={(Outgame.Power() >= s.RecommendPower ? "#a6f29a" : "#ffab9c")}>{s.RecommendPower:N0}</color>" : "";
            var info = LK.Txt(fill.transform, $"{s.TotalDays}일 생존 · 미니언 {s.SlotCount}칸{rec}", 11, Color.white, TextAnchor.MiddleLeft, true);
            info.rectTransform.At(16f, 36f, 260f, 16f);

            string line;
            Color lineColor;
            if (!unlocked)
            {
                string prev = !string.IsNullOrEmpty(s.UnlockStageKey) && DB.Stages.TryGetValue(s.UnlockStageKey, out var ps) ? DB.Text(ps.NameKey) : "이전 스테이지";
                line = $"‘{prev}’ 클리어 시 열림";
                lineColor = Pal.Hex("ff6b5e");
            }
            else
            {
                line = $"최고 기록 {save.BestDay}일" + (save.Cleared ? " · 클리어" : "");
                lineColor = LK.GoldText;
            }
            var lt = LK.Txt(fill.transform, line, 11, lineColor, TextAnchor.MiddleLeft, true);
            lt.rectTransform.At(16f, 53f, 280f, 16f);
            if (s.StageIndex >= 4)
            {
                var material = DB.RewardGroup(s.ClearReward).Where(x => x.ContentKey.StartsWith("EquipScroll_"))
                    .OrderByDescending(x => x.Amount).FirstOrDefault();
                if (material != null)
                    LK.Txt(fill.transform, "집중 보상 · " + DB.ItemName(material.ContentKey), 10, LK.GoldText, TextAnchor.MiddleRight)
                        .rectTransform.At(145f, 52f, 146f, 18f);
            }

            // 생존 상자 — 받음 ✓ / 받을 수 있음 (빨간 점) / 아직 (흐림)
            if (DB.SurviveRewards.TryGetValue(s.Key, out var chests))
            {
                for (int i = 0; i < chests.Count; i++)
                {
                    var c = chests[i];
                    bool claimed = save.ClaimedChests.Contains(c.Day);
                    bool reached = save.BestDay >= c.Day;
                    float x = 18f + i * 50f;
                    var ic = UIK.Icon(fill.transform, "Chest", 26f);
                    ic.rectTransform.At(x, 74f, 26f, 26f);
                    if (!claimed && !reached) ic.color = new Color(1f, 1f, 1f, 0.45f);
                    if (claimed)
                    {
                        var ck = UIK.Icon(ic.transform, "Check", 14f);
                        ck.rectTransform.AtAnchor(1f, 0f, -1f, 3f, 14f, 14f);
                    }
                    else if (reached && unlocked) LK.Dot(ic.rectTransform, -1f, -1f);
                    var dl = LK.Txt(fill.transform, c.Day + "일", 9.5f, claimed || reached ? Color.white : new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter, true);
                    dl.rectTransform.At(x - 8f, 100f, 42f, 13f);
                }
            }

            if (!unlocked)
            {
                var dark = UIK.Box(fill.transform, new Color(0.02f, 0.03f, 0.08f, 0.62f), 0f, "Locked");
                dark.rectTransform.Fill();
                lt.transform.SetAsLastSibling();
                var lk = UIK.Icon(fill.transform, "Lock", 40f);
                lk.rectTransform.AtAnchor(1f, 0.5f, -40f, 0f, 40f, 40f);
            }
            else if (selected)
            {
                var tag = LK.Badge(fill.transform, "선택됨", Pal.Gold, 52f, 18f);
                tag.AtAnchor(1f, 1f, -36f, -18f, 52f, 18f);
            }

            UIK.Hit(outer, () =>
            {
                if (!unlocked)
                {
                    GameRoot.I.Toast(line);
                    UIK.Shake(outer, 5f, 0.25f);
                    return;
                }
                popup.Close();
                if (Outgame.P.SelectedStage != s.Key)
                {
                    Outgame.P.SelectedStage = s.Key;
                    Outgame.Commit();
                }
            });
        }
    }
}
