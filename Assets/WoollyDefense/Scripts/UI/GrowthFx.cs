using PrimeTween;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    // 원화 520px 기준. 무기·망토의 끝 대신 양발 사이와 몸통을 지나는 축을 사용한다.
    // 성장 화면 전용 보정이다. 전투, 도감의 스프라이트 피벗은 유지한다.
    public static class GrowthFx
    {
        public static int Axis(string key) => key switch
        {
            "10001_Captain" => 318,
            "10002_Shield" => 302,
            "10003_Carpenter" => 291,
            "10004_MeeNecro" => 284,
            "10005_BlackMeadow" => 232,
            "10006_MeeSnow" => 271,
            "10007_SporeKeeper" => 289,
            _ => 260
        };

        const float Ground = -64f;

        public static void PlaceHero(RectTransform pic, string key)
        {
            pic.AtCenter(0f, Ground, 174f, 174f);
            pic.pivot = new Vector2(Axis(key) / 520f, 13f / 520f);
        }

        // 연출 수치 제안값. 연속 성장도 먼저 재생한 잔광을 끝까지 살리고 세 단계까지만 키운다.
        public static void Level(RectTransform stage, RectTransform pic, int combo)
        {
            Sound.Play("LevelUp", combo > 1 ? .43f : .6f, .2f);
            UIK.Pop(pic, .84f, .32f);
            if (!ForgeUi.Enabled) return;
            float extra = (combo - 1) * 8f;
            UIFx.Burst(stage, new Color(1f, .82f, .30f, .8f), 226f + extra, .60f, y: 2f);
            ForgeUi.Play(stage, UiCue.Level, 222f + extra, 195f, y: -4f, symmetric: true);
            ForgeUi.Play(stage, UiCue.Link, 181f + extra, 39f, y: Ground);
            ForgeUi.Play(stage, UiCue.Deck, 143f + extra, 62f, y: Ground, delay: .09f);
            // 앞면의 별은 얼굴 바깥을 따라 한 쌍씩 위로 지나간다.
            for (int i = -1; i <= 1; i += 2)
            {
                ForgeUi.Play(pic.parent, UiCue.Quill, 38f, x: i * 54f, y: -38f,
                    delay: .055f, travel: new Vector2(i * 15f, 69f));
                ForgeUi.Play(pic.parent, UiCue.Quill, 24f, x: i * 72f, y: -15f,
                    delay: .15f, travel: new Vector2(i * -18f, 80f));
            }
            UIFx.Sparkle(stage, 7 + combo, 92f + extra, .05f);
        }

        public static void Lam(Image pic, RectTransform avatar, Transform chip, RectTransform row)
        {
            if (!ForgeUi.Enabled) return;
            var inside = pic.transform.parent;
            UIFx.Burst(inside, new Color(1f, .91f, .4f, .95f), 130f, .54f);
            ForgeUi.Play(inside, UiCue.Level, 102f, 96f, behind: true, symmetric: true);
            var rim = avatar.GetComponent<Image>();
            var original = rim.color;
            Tween.Color(rim, Pal.Hex("fff7a0"), original, .54f, Ease.InQuad, useUnscaledTime: true);
            ForgeUi.Play(avatar, UiCue.Quill, 34f, x: 36f, y: 35f, delay: .06f);
            UIK.Pop(pic.transform, .86f, .31f);
            UIK.Pop(chip, 1.17f, .29f);
            ForgeUi.Play(row, UiCue.Ink, 130f, 20f, x: -67f, y: -9f, delay: .18f,
                anchor: new Vector2(1f, .5f));
        }

        // 성장 메시지는 목록 하단에 두고 닫거나 연속 강화하면 해당 팝업과 함께 정리한다.
        public static void LamNotice(Transform body, string change)
        {
            var notice = UIK.Box(body, Pal.PanelDark.A(.96f), 8f, "LevelNotice");
            notice.rectTransform.AtBottom(0f, 90f, 282f, 26f);
            var label = UIK.Label(notice.transform, change, 12, Pal.Hex("fff1ab"));
            label.rectTransform.Fill(5f, 1f, 5f, 1f);
            label.OneLine();
            UIK.SlideIn(notice.rectTransform, Vector2.down * 8f, .16f);
            var group = UIK.Group(notice.rectTransform);
            group.blocksRaycasts = false;
            Tween.Alpha(group, 1f, 0f, .23f, startDelay: 1.35f, useUnscaledTime: true)
                .OnComplete(notice, n => Object.Destroy(n.gameObject), warnIfTargetDestroyed: false);
        }
    }
}
