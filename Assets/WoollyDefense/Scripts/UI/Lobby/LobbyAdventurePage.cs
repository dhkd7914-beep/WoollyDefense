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
        static readonly string[] FixedNotices =
        {
            "<color=#ffd84a>[이벤트]</color> 장비 상자는 40회 안에 전설 장비가 확정됩니다.",
            "<color=#ffd84a>[공지]</color> 최고 생존 일수를 늘려 스테이지별 생존 상자를 받아 가세요.",
            "<color=#ffd84a>[공지]</color> 특성은 계정 레벨이 오르면 하나씩 열립니다.",
        };

        /// <summary>공지 띠 문구 — 아직 얻지 못한 영웅 중 가장 앞 지역에서 열리는 영웅을 알려 준다 (모두 얻었으면 그 공지는 빠진다). 2026-12-10</summary>
        static string[] Notices
        {
            get
            {
                var next = DB.HeroUnlocks.Values
                    .Where(u => u.UnlockType == "StageClear" && !(Outgame.GetHero(u.HeroKey)?.Unlocked ?? false) && DB.Stages.ContainsKey(u.ConditionKey) && DB.Units.ContainsKey(u.HeroKey))
                    .OrderBy(u => DB.Stages[u.ConditionKey].StageIndex)
                    .FirstOrDefault();
                if (next == null) return FixedNotices;
                string hero = DB.Text(DB.Units[next.HeroKey].NameKey, next.HeroKey);
                string stage = DB.Text(DB.Stages[next.ConditionKey].NameKey, next.ConditionKey);
                return new[] { $"<color=#ffd84a>[공지]</color> 신규 영웅 ‘{hero}’ — ‘{stage}’ 첫 클리어와 함께 합류합니다!" }.Concat(FixedNotices).ToArray();
            }
        }

        static int _noticeIdx;
        RectTransform _noticeRt, _noticeView;
        Text _noticeText;
        sealed class CampActor
        {
            public string Key;
            public RectTransform Root;
            public Image Image;
            public Sprite[] Frames;
            public Vector2 Destination;
            public float Rest, IdleOffset, Step, FootHeight, Speed;
        }

        readonly List<CampActor> _actors = new List<CampActor>();
        /// <summary>화면을 다시 그려도(미션 · 상자 수령, 스태미나 회복) 캐릭터가 다른 자리로 튀지 않게 마지막 자리를 기억한다.</summary>
        readonly Dictionary<string, Vector2> _campSpots = new Dictionary<string, Vector2>();
        readonly System.Random _campRandom = new System.Random();
        string _shownStage;
        float _noticeX, _noticeTime, _idleTime;

        public LobbyAdventurePage(LobbyScreen l) : base(l) { }

        void ShowMail()
        {
            bool refund = Outgame.P.PendingTrainingGold > 0 || Outgame.P.PendingTalentGems > 0;
            var pending = Outgame.P.DeferredRewards;
            float height = (refund ? 350f : 252f) + (pending.Count > 0 ? 88f : 0f);
            LobbyPopup.Show("우편함", 312f, height, p =>
            {
                bool special = LobbyOfferwall.MailVisible;
                long shown = Outgame.P.OfferwallMail;
                p.Resize(height + (special ? 56f : 0f));
                if (special) LobbyOfferwall.Mail(p, height - 60f);
                p.OnTick = () =>
                {
                    if (shown != Outgame.P.OfferwallMail || special != LobbyOfferwall.MailVisible) p.Rebuild();
                };
                bool received = Outgame.P.WelcomeClaimed;
                LK.Txt(p.Body, "수비대 모집 지원금", 17, LK.Brown).rectTransform.TopBand(36f, 24f);
                UIK.Icon(p.Body, "Gem", 32f).rectTransform.AtTop(-55f, 68f, 32f, 32f);
                LK.Txt(p.Body, $"{Outgame.WelcomeGems:N0}", 23, LK.Brown).rectTransform.AtTop(15f, 66f, 100f, 34f);
                LK.Txt(p.Body, received ? "수령 완료 · 프로필당 1회" : "영웅과 램을 모집해 보세요!  ·  1회 지급", 12, LK.BrownSoft)
                    .rectTransform.TopBand(104f, 22f);
                UIK.Button(p.Body, received ? "모집하러 가기" : "받고 모집하러 가기", Pal.Green, Pal.GreenDark, 15, () =>
                {
                    if (!received)
                    {
                        if (!Outgame.ClaimWelcome()) { GameRoot.I.Toast("보유 한도와 저장 상태를 확인해 주세요."); return; }
                        GameRoot.I.Toast($"보석 +{Outgame.WelcomeGems:N0}", icon: SpriteLib.Icon("Gem"));
                    }
                    p.Close();
                    L.ShowRecruitment();
                }).Rt.AtTop(0f, 135f, 225f, 46f);
                if (refund)
                {
                    LK.Txt(p.Body, $"훈련·특성 환급 잔액\n골드 {Outgame.P.PendingTrainingGold:N0} · 보석 {Outgame.P.PendingTalentGems:N0}", 12, LK.Brown)
                        .rectTransform.TopBand(188f, 41f);
                    UIK.Button(p.Body, "환급금 받기", Pal.Gold, Pal.GoldDark, 13, () =>
                    {
                        if (!Outgame.ClaimRefund()) { GameRoot.I.Toast("보유 한도와 저장 상태를 확인해 주세요."); return; }
                        p.Close();
                        GameRoot.I.Toast("보유 가능한 만큼 받았습니다.");
                    }).Rt.AtTop(0f, 233f, 174f, 40f);
                }
                if (pending.Count > 0)
                {
                    float y = refund ? 282f : 185f;
                    string summary = pending.Count == 1 ? $"{LK.ItemName(pending[0].K)} {pending[0].V:N0}개" : $"{pending.Count}종";
                    LK.Txt(p.Body, "한도 초과 보상 · " + summary, 13, LK.Brown).rectTransform.TopBand(y, 24f);
                    UIK.Button(p.Body, "내역 보기", Pal.Blue, Pal.BlueDark, 13, () =>
                    {
                        var lines = pending.Select(entry => new RewardLine { Key = entry.K, Amount = entry.V }).ToList();
                        LK.ShowRewards("보관 중인 보상", lines, "보유 한도에 여유가 생기면 받을 수 있어요.", preview: true);
                    }).Rt.AtTop(-76f, y + 30f, 106f, 40f);
                    UIK.Button(p.Body, "보관 보상 받기", Pal.Green, Pal.GreenDark, 13, () =>
                    {
                        var paid = Outgame.ClaimDeferredRewards();
                        if (paid.Count == 0) { GameRoot.I.Toast("보유 한도와 저장 상태를 확인해 주세요."); return; }
                        p.Close();
                        LK.ShowRewards("보관 보상 수령", paid, Outgame.P.DeferredRewards.Count > 0 ? "남은 보상은 우편함에 보관했어요." : null);
                    }).Rt.AtTop(60f, y + 30f, 138f, 40f);
                }
                UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 14, p.Close).Rt.AtBottom(0f, 12f, 142f, 40f);
            }).Live = false;
        }

        public override Color Bg => Pal.Hex("475c5e");

        public override void Build(RectTransform root)
        {
            foreach (var actor in _actors)
                if (actor.Root != null) _campSpots[actor.Key] = actor.Root.anchoredPosition;
            _actors.Clear();
            _idleTime = 0f;
            var stage = Outgame.LobbyStage;
            var save = Outgame.StageSave(stage.Key);

            // 선택한 지역의 원경. 위쪽 풍경과 아래쪽 장식 사이의 여백만 화면 높이에 맞춘다.
            var scene = UIK.Node("Scene", root);
            scene.Fill();
            scene.gameObject.AddComponent<RectMask2D>();
            string theme = Outgame.LobbyStageTheme(stage);
            var bgSprite = SpriteLib.LobbyCamp(theme);
            if (bgSprite != null)
            {
                var bg = UIK.Pic(scene, bgSprite, "Map");
                bg.color = new Color(1f, 1f, 1f, 0.68f);
                bg.preserveAspect = false;
                bg.type = Image.Type.Sliced;
                bg.pixelsPerUnitMultiplier = bgSprite.rect.width / 360f;
                bg.rectTransform.Fill();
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
            UIK.Frame(plaque, "Sign", 4.8f);
            LK.Outer(plaque).AtTop(0f, 31f, 230f, 67f);
            var title = LK.Txt(plaque.transform, $"{stage.StageIndex}. {DB.Text(stage.NameKey)}", 22, Pal.Ink);
            title.rectTransform.TopBand(12f, 27f, 22f, 28f);
            title.OneLine();
            title.resizeTextMinSize = 13;
            var arrow = UIK.Icon(plaque.transform, "ArrowDown", 13f);
            arrow.color = Pal.GoldDark;
            arrow.rectTransform.AtRight(11f, 31f, 12f, 12f);
            var titleHit = UIK.Node("TitleHit", col);
            titleHit.AtTop(0f, 34f, 230f, 64f);
            UIK.Hit(titleHit, () => LobbyStagePopup.Show(), visual: LK.Outer(plaque));
            // 탭의 빨간 점은 모든 지역의 상자를 본다 — 다른 지역에 받을 상자가 있으면 지역 이름판에도 점을 찍어 어디인지 알린다
            if (DB.StageList.Any(s => s.Key != stage.Key && Outgame.StageUnlocked(s) && Outgame.ChestReady(s))) LK.Dot(titleHit, -3f, -3f);

            string best = $"최고 생존 일수: {LK.C(save.BestDay + "일", LK.Brown)}";
            if (save.Cleared) best += "  ·  " + LK.C("클리어", LK.GreenText);
            var bestT = LK.Txt(plaque.transform, best, 11, LK.BrownSoft);
            bestT.rectTransform.BottomBand(7f, 17f, 12f, 12f);
            bestT.OneLine();

            // 햄버거 메뉴
            var menu = UIK.Button(col, "", LK.TabFace, LK.TabLine, 12, () => L.OpenMenu(), 9f);
            menu.SetBoard("Cream");
            menu.Rt.At(10f, 12f, 46f, 46f);
            for (int i = -1; i <= 1; i++)
                UIK.Box(menu.Rt, Pal.Ink, 2f, "MenuLine").rectTransform.AtCenter(0f, 1f + 6f * i, 21f, 3.5f);

            // 지역 제목 양옆에 로비 바로가기를 둔다.
            var mission = UIK.Button(col, "", Pal.Gold, Pal.GoldDark, 12, () => LobbyMissionPopup.Show(), 9f);
            mission.Rt.name = "MissionButton";
            mission.Rt.At(10f, 104f, 52f, 56f);
            LK.Shortcut(mission, "Honey", "Mission", "미션");
            if (Outgame.AnyMissionClaimable()) LK.Dot(mission.Rt, -3f, -3f);
            var mail = UIK.Button(col, "", Pal.Blue, Pal.BlueDark, 12, ShowMail, 9f);
            mail.Rt.name = "Mailbox";
            mail.Rt.At(10f, 168f, 52f, 56f);
            LK.Shortcut(mail, "Mint", "Mail", "우편함");
            if (Outgame.HasMail) LK.Dot(mail.Rt, -3f, -3f);
            LobbyWheelPopup.LobbyButton(col)?.AtRight(10f, 132f, 52f, 56f);
            LobbyOfferwall.Home(col);

            BuildCamp(LK.Column(scene), theme);

            // 생존 상자 — 다음 받을 상자 · 받을 수 있으면 빨간 점
            var next = Outgame.NextChest(stage);
            bool ready = Outgame.ChestReady(stage);
            var chest = UIK.Button(col, "", ready ? Pal.Green : Pal.Hex("314f4c"),
                ready ? Pal.GreenDark : Pal.Outline, 12, () => OnChest(stage), 9f);
            chest.Rt.name = "Chest";
            if (!ready) chest.SetBoard("Counter");
            chest.Rt.AtBottom(0f, 114f, 164f, 56f);
            var ci = UIK.Icon(chest.Rt, "Chest", 30f);
            ci.rectTransform.At(6f, 10f, 32f, 32f);
            var chestName = LK.Txt(chest.Rt, "생존 상자", 11, LK.GoldText, TextAnchor.MiddleLeft, true);
            chestName.rectTransform.At(39f, 7f, 96f, 17f);
            string progress = next == null ? "모든 보상 수령 완료" : ready ? "보상 받기" : $"최고 기록 {save.BestDay}/{next.Day}일";
            var chestStatus = LK.Txt(chest.Rt, progress, 13, Color.white, TextAnchor.MiddleLeft, true);
            chestStatus.rectTransform.At(39f, 24f, 118f, 18f);
            chestStatus.OneLine();
            chestStatus.resizeTextMinSize = 9;   // '모든 보상 수령 완료' 가 끝까지 보이게
            if (next != null)
            {
                var track = UIK.Box(chest.Rt, Pal.Outline, 1f, "ChestProgress");
                track.rectTransform.At(39f, 45f, 92f, 3f);
                float fraction = Mathf.Clamp01((float)save.BestDay / Mathf.Max(1, next.Day));
                if (fraction > 0f)
                {
                    var fill = UIK.Box(track.transform, ready ? LK.GreenLight : LK.GoldText, 1f, "Fill");
                    fill.rectTransform.At(0f, 0f, 92f * fraction, 3f);
                }
            }
            if (ready) LK.Dot(chest.Rt, -3f, -3f);

            // 시작 버튼
            bool playable = Outgame.StagePlayable(stage);
            var start = UIK.Button(col, "", Pal.Green, Pal.GreenDark, 26, () => OnStart(), 14f);
            start.SetBoard("Start");
            start.Rt.AtBottom(0f, 34f, 212f, 68f);
            bool first = !Outgame.P.NextDayCoachSeen && PlayerProfile.Get(Outgame.P.Counters, "C:PlayStage") == 0;
            string caption = save.Cleared ? "원정 완주" : first ? "첫 모험 시작" : "시작";
            var st = LK.Txt(start.Rt, caption, 27, Color.white, TextAnchor.MiddleCenter, true);
            st.rectTransform.anchorMin = new Vector2(0f, playable ? 0.4f : 0f);
            st.rectTransform.anchorMax = new Vector2(1f, 1f);
            st.rectTransform.offsetMin = new Vector2(4f, 0f);
            st.rectTransform.offsetMax = new Vector2(-4f, -6f);
            start.Label = st;
            if (playable)
            {
                var cost = LK.HRow(start.Rt, 2f);
                LK.RowIcon(cost, SpriteLib.Icon("Bolt"), 16f);
                LK.RowText(cost, "x" + stage.StaminaCost, 13, Outgame.P.Stamina >= stage.StaminaCost ? Color.white : LK.RedLight, true);
                cost.AtAnchor(0.5f, 0.30f, 0f, 0f, 0f, 18f);
            }
            start.SetEnabled(playable);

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

        void BuildCamp(RectTransform parent, string theme)
        {
            var camp = UIK.Node("Camp", parent);
            // 제목판 아래(98)부터 생존 상자 위(170)까지의 공간을 기준으로 섬과 양을 함께 배치한다.
            camp.AtAnchor(0.5f, 0.5f, 0f, 36f, 280f, 256f);
            var terrain = Resources.Load<Texture2D>("LobbyDiorama/" + theme);
            if (terrain != null)
            {
                var picture = camp.gameObject.AddComponent<RawImage>();
                picture.texture = terrain;
                picture.raycastTarget = false;
                var shadow = camp.gameObject.AddComponent<Shadow>();
                shadow.effectColor = new Color(0.12f, 0.07f, 0.16f, 0.24f);
                shadow.effectDistance = new Vector2(0f, -3f);
            }

            var deck = Outgame.Deck;
            for (int i = 0; i <= deck.Count; i++)
            {
                bool champion = i == 0;
                var key = champion ? Outgame.CurrentHero.Key : deck[i - 1];
                float size = champion ? 77f : 56f;
                float shadowWidth = size * 0.5f;
                var anchor = UIK.Node(champion ? "CampChampion" : "CampMinion", camp);
                string spotKey = (champion ? "hero/" : "lam/") + key;
                if (!_campSpots.TryGetValue(spotKey, out var initial)) initial = PickCampSpot();
                anchor.AtCenter(initial.x, initial.y, 0f, 0f);
                var shadow = UIK.Pic(anchor, SpriteLib.Battle("Shadow", new Vector2(0.5f, 0.5f), 100f), "FootShadow");
                shadow.rectTransform.AtCenter(0f, 0f, shadowWidth, shadowWidth * 0.3f);

                var frames = SpriteLib.CampIdleFrames(key, champion);
                var image = UIK.Pic(anchor, frames[0], champion ? "Hero" : "Minion");
                float footHeight = size * (0.5f - (champion ? 3f : 6f) / 64f);
                image.rectTransform.AtCenter(0f, footHeight, size, size);
                image.rectTransform.localScale = new Vector3(i % 2 == 0 ? 1f : -1f, 1f, 1f);
                _actors.Add(new CampActor
                {
                    Key = spotKey, Root = anchor, Image = image, Frames = frames, Destination = initial,
                    Rest = CampRange(0.35f, 2.2f), IdleOffset = CampRange(0f, 1f),
                    FootHeight = footHeight, Speed = CampRange(15f, 26f)
                });
            }
            SortCampActors();
        }

        float CampRange(float min, float max) =>
            Mathf.Lerp(min, max, (float)_campRandom.NextDouble());

        Vector2 PickCampSpot()
        {
            Vector2 spot = default;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                spot = new Vector2(CampRange(-92f, 92f), CampRange(-55f, -22f));
                if (_actors.All(actor => (actor.Destination - spot).sqrMagnitude > 28f * 28f
                    && (actor.Root.anchoredPosition - spot).sqrMagnitude > 28f * 28f))
                    break;
            }
            return spot;
        }

        void SortCampActors()
        {
            _actors.Sort((a, b) => b.Root.anchoredPosition.y.CompareTo(a.Root.anchoredPosition.y));
            for (int i = 0; i < _actors.Count; i++)
                if (_actors[i].Root.GetSiblingIndex() != i) _actors[i].Root.SetSiblingIndex(i);
        }

        public override void Tick(float dt)
        {
            _idleTime = Mathf.Repeat(_idleTime + dt, SpriteLib.IdleSeconds);
            bool moved = false;
            foreach (var actor in _actors)
            {
                var position = actor.Root.anchoredPosition;
                var delta = actor.Destination - position;
                float hop = 0f;
                if (delta.sqrMagnitude > 0.01f)
                {
                    if (Mathf.Abs(delta.x) > 1f)
                        actor.Image.rectTransform.localScale = new Vector3(delta.x > 0f ? -1f : 1f, 1f, 1f);
                    var next = Vector2.MoveTowards(position, actor.Destination, actor.Speed * dt);
                    actor.Root.anchoredPosition = next;
                    actor.Step = Mathf.Repeat(actor.Step + Vector2.Distance(position, next) * 0.54f, Mathf.PI);
                    hop = 2.6f * Mathf.Sin(actor.Step);
                    moved = true;
                }
                else if ((actor.Rest -= dt) <= 0f)
                {
                    actor.Destination = PickCampSpot();
                    actor.Rest = CampRange(0.8f, 2.8f);
                    actor.Step = 0f;
                }
                actor.Image.rectTransform.anchoredPosition = new Vector2(0f, actor.FootHeight + hop);
                var sprite = SpriteLib.SamplePose(actor.Frames, Mathf.Repeat(_idleTime / SpriteLib.IdleSeconds + actor.IdleOffset, 1f));
                if (actor.Image.sprite != sprite) actor.Image.sprite = sprite;
            }
            if (moved) SortCampActors();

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

            var notices = Notices;
            _noticeIdx = (_noticeIdx + 1) % notices.Length;
            _noticeText.text = notices[_noticeIdx];
            _noticeRt.sizeDelta = new Vector2(_noticeText.preferredWidth + 10f, 0f);
            _noticeTime = 0f;
            _noticeX = 10f;
            _noticeRt.anchoredPosition = new Vector2(_noticeX, 0f);
        }

        void OnStart()
        {
            var stage = Outgame.LobbyStage;
            if (!Outgame.StagePlayable(stage))
            {
                GameRoot.I.Toast(Outgame.StageUnlocked(stage) ? "이미 클리어한 스테이지입니다" : "아직 잠긴 스테이지입니다");
                return;
            }
            Outgame.UpdateStamina();
            if (Outgame.P.Stamina < stage.StaminaCost)
            {
                GameRoot.I.Toast("스태미나가 부족합니다");
                LobbyShopPage.ShowStaminaPopup();
                return;
            }
            var game = GameRoot.I;
            game.Travel(stage, false, () => game.StartRun(stage));
        }

        internal static void OnChest(StageRow stage)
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
                if (lines.Count > 0) LK.ShowRewards("생존 상자 모두 받기", lines, DB.Text(stage.NameKey), chest: true);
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
                BuildList(view, sr, p);
                var close = UIK.Button(p.Body, "닫기", Pal.Gray, Pal.GrayDark, 16, p.Close);
                close.Rt.AtBottom(0f, 12f, 150f, 46f);
            });
        }

        const float CardHeight = 124f, CardStep = CardHeight + 10f;

        /// <summary>자리만 먼저 만들고 카드는 화면 근처만 채운다. 고른 스테이지가 가운데 오게 연다.</summary>
        static void BuildList(RectTransform view, ScrollRect sr, LobbyPopup popup)
        {
            var stages = DB.StageList;
            var slots = new RectTransform[stages.Count];
            var filled = new bool[stages.Count];
            int selected = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = LK.Row(view, CardHeight, "Stage_" + stages[i].Key);
                if (stages[i].Key == Outgame.P.SelectedStage) selected = i;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(view);

            float height = sr.viewport.rect.height;
            float max = Mathf.Max(0f, view.rect.height - height);
            view.anchoredPosition = new Vector2(0f, Mathf.Clamp(selected * CardStep - (height - CardHeight) * 0.5f, 0f, max));

            void Fill()
            {
                float top = view.anchoredPosition.y;
                int from = Mathf.Max(0, Mathf.FloorToInt(top / CardStep) - 1);
                int to = Mathf.Min(slots.Length - 1, Mathf.CeilToInt((top + height) / CardStep) + 1);
                for (int i = from; i <= to; i++)
                {
                    if (filled[i]) continue;
                    filled[i] = true;
                    Card(slots[i], stages[i], popup);
                }
            }
            Fill();
            sr.onValueChanged.AddListener(_ => Fill());
        }

        const string StageSeenPrefix = "C:StageSeen:";

        /// <summary>새 지역 열림 — 자물쇠가 덜컹거리다 커지며 깨지고, 어둠이 걷히고 '새 지역!'이 찍힌다.</summary>
        static void PlayUnlock(RectTransform holder, Image fill)
        {
            var dark = UIK.Box(fill.transform, new Color(0.02f, 0.03f, 0.08f, 0.62f), 0f, "Unlocking");
            dark.rectTransform.Fill();
            dark.raycastTarget = false;
            PrimeTween.Tween.Alpha(dark, 0.62f, 0f, 0.35f, PrimeTween.Ease.OutQuad, startDelay: 0.62f, useUnscaledTime: true)
                .OnComplete(dark, d => Object.Destroy(d.gameObject), warnIfTargetDestroyed: false);
            var lk = UIK.Icon(holder, "Lock", 40f);
            lk.raycastTarget = false;
            lk.rectTransform.AtAnchor(1f, 0.5f, -40f, 0f, 40f, 40f);
            PrimeTween.Tween.PunchLocalRotation(lk.transform, new Vector3(0f, 0f, 28f), 0.45f, 12f, startDelay: 0.15f, useUnscaledTime: true);
            PrimeTween.Tween.Scale(lk.transform, 1f, 1.9f, 0.24f, PrimeTween.Ease.OutQuad, startDelay: 0.6f, useUnscaledTime: true);
            PrimeTween.Tween.Alpha(lk, 1f, 0f, 0.24f, PrimeTween.Ease.InQuad, startDelay: 0.6f, useUnscaledTime: true)
                .OnComplete(lk, l => Object.Destroy(l.gameObject), warnIfTargetDestroyed: false);
            UIFx.Burst(holder, new Color(1f, 0.86f, 0.42f, 0.8f), 300f, 0.6f, 0.6f);
            UIFx.Sparkle(lk.transform.parent, 8, 70f, 0.62f);
            ForgeUi.Play(holder, UiCue.Unlock, 143f, 126f, delay: .6f, anchor: new Vector2(1f, .5f), x: -40f);
            var tag = LK.Badge(fill.transform, "새 지역!", Pal.Orange, 60f, 18f);
            tag.AtAnchor(1f, 1f, -40f, -18f, 60f, 18f);
            UIFx.Stamp(tag, 2.2f, 0.2f, 0.82f);
            UIK.After(0.6f, () => Sound.Play("Great", 0.6f));
        }

        static void Card(RectTransform holder, StageRow s, LobbyPopup popup)
        {
            bool unlocked = Outgame.StageUnlocked(s);
            bool selected = Outgame.P.SelectedStage == s.Key;
            var save = Outgame.StageSave(s.Key);

            var fill = UIK.Panel(holder, Pal.PanelDark, selected ? Pal.Gold : Pal.Outline, 14f, selected ? 4f : 2.5f, "Card");
            var outer = LK.Outer(fill);
            outer.Fill();
            fill.gameObject.AddComponent<Mask>();

            var bgSprite = SpriteLib.LobbyCamp(Outgame.LobbyStageTheme(s));
            if (bgSprite != null)
            {
                var bg = UIK.Pic(fill.transform, bgSprite, "Map");
                // 목록의 가로 썸네일에는 캠프 뒤 빈터 위쪽의 지역 풍경을 담는다.
                bg.rectTransform.pivot = new Vector2(0.5f, 0.88f);
                bg.preserveAspect = false;
                var arf = bg.gameObject.AddComponent<AspectRatioFitter>();
                arf.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
                arf.aspectRatio = bgSprite.rect.width / Mathf.Max(1f, bgSprite.rect.height);
            }
            var shade = UIK.Box(fill.transform, new Color(0f, 0f, 0f, 0.42f), 0f, "Shade");
            shade.rectTransform.Fill();

            var nm = LK.Txt(fill.transform, $"{s.StageIndex}. {DB.Text(s.NameKey)}", 19, Color.white, TextAnchor.MiddleLeft, true);
            nm.rectTransform.At(16f, 8f, 260f, 28f);
            // 권장 전투력 (아웃게임 기획서 p.08) — 지금 전투력이 넘으면 초록, 모자라면 빨강
            string rec = s.RecommendPower > 0 ? $" · 권장 <color={(Outgame.Power() >= s.RecommendPower ? "#a6f29a" : "#ffab9c")}>{s.RecommendPower:N0}</color>" : "";
            var info = LK.Txt(fill.transform, $"{s.TotalDays}일 생존 · 미니언 최대 {s.SlotCount}마리{rec}", 11, Color.white, TextAnchor.MiddleLeft, true);
            info.rectTransform.At(16f, 36f, 260f, 16f);

            string line;
            Color lineColor;
            if (!unlocked)
            {
                string prev = !string.IsNullOrEmpty(s.UnlockStageKey) && DB.Stages.TryGetValue(s.UnlockStageKey, out var ps) ? $"{ps.StageIndex}. {DB.Text(ps.NameKey)}" : "이전 스테이지";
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
            if (unlocked && !save.Cleared && s.StageIndex >= 4)   // 잠긴 지역은 '클리어 시 열림' 글자 · 자물쇠와 겹친다
            {
                var material = DB.RewardGroup(s.ClearReward).Where(x => x.ContentKey.StartsWith("EquipScroll_"))
                    .OrderByDescending(x => x.Amount).FirstOrDefault();
                int total = DB.RewardGroup(s.ClearReward).Where(x => x.GrantType == "Random").Sum(x => x.Weight);
                string odds = material != null && material.GrantType == "Random" && total > 0 ? $" {material.Weight * 100f / total:0}%" : "";
                if (material != null)
                    LK.Txt(fill.transform, "집중 보상 · " + DB.ItemName(material.ContentKey) + odds, 10, LK.GoldText, TextAnchor.MiddleRight)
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
            else if (save.Cleared)
            {
                var tag = LK.Badge(fill.transform, Outgame.ChestReady(s) ? "상자 받기" : "완료", LK.GreenLight, 66f, 20f);
                tag.AtAnchor(1f, 1f, -44f, -18f, 66f, 20f);
            }
            else if (selected)
            {
                var tag = LK.Badge(fill.transform, "선택됨", Pal.Gold, 52f, 18f);
                tag.AtAnchor(1f, 1f, -36f, -18f, 52f, 18f);
            }
            if (unlocked && !save.Cleared && s.StageIndex > 1 && PlayerProfile.Get(Outgame.P.Counters, StageSeenPrefix + s.Key) == 0)
            {
                PlayerProfile.Set(Outgame.P.Counters, StageSeenPrefix + s.Key, 1);
                Outgame.Save();
                // 새로 열린 지역은 처음 볼 때 한 번 — 가장 뒤에 열린 지역만 (예전 저장에서 열린 지역들이 한꺼번에 터지지 않게)
                if (DB.StageList.LastOrDefault(Outgame.StageUnlocked) == s) PlayUnlock(holder, fill);
            }

            UIK.Hit(outer, () =>
            {
                if (!unlocked)
                {
                    GameRoot.I.Toast(line);
                    UIK.Shake(outer, 5f, 0.25f);
                    return;
                }
                if (save.Cleared)
                {
                    if (!Outgame.ChestReady(s))
                    {
                        GameRoot.I.Toast("이미 클리어한 스테이지입니다");
                        return;
                    }
                    popup.Close();
                    LobbyAdventurePage.OnChest(s);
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
