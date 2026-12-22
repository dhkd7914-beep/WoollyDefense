using UnityEngine;
using UnityEngine.UI;
using VfxForge;
using WoollyDefense.Meta;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    // 연출 크기와 시간은 제안값. 시뮬레이션과 보상 지급을 기다리게 하지 않는다.
    public sealed class ForgeUi : MonoBehaviour
    {
        ForgeUiClip clip;
        RawImage image, reflection;
        Color tint;
        float age;
        Vector2 origin, drift;
        int lastFrame = -1;
        public static bool Enabled => Application.isPlaying && Outgame.P?.ReduceBattleEffects != true;

        public static ForgeUi Play(Transform target, UiCue cue, float width, float height = 0f,
            float delay = 0f, float x = 0f, float y = 0f, bool behind = false, Color? color = null,
            Vector2? anchor = null, Vector2? travel = null, bool symmetric = false)
        {
            if (!target || !Enabled) return null;
            var clip = Resources.Load<ForgeUiClip>(ForgeUiClip.Key(cue));
            if (!clip || !clip.sheet) return null;
            var rect = UIK.Node("UiForge_" + cue, target);
            rect.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            rect.anchorMin = rect.anchorMax = anchor ?? new Vector2(.5f, .5f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height > 0f ? height : width);
            if (behind) rect.SetAsFirstSibling();
            var image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.texture = clip.sheet;
            image.enabled = false;
            var fx = rect.gameObject.AddComponent<ForgeUi>();
            fx.image = image;
            fx.clip = clip;
            // 상승광은 왼쪽 반을 반사해 양쪽이 같은 높이와 시점에 켜지게 한다.
            if (symmetric)
            {
                rect.pivot = new Vector2(1f, .5f);
                rect.sizeDelta = new Vector2(width * .5f, rect.sizeDelta.y);
                var other = UIK.Node("Mirror", rect);
                other.anchorMin = new Vector2(1f, 0f);
                other.anchorMax = new Vector2(2f, 1f);
                other.offsetMin = other.offsetMax = Vector2.zero;
                fx.reflection = other.gameObject.AddComponent<RawImage>();
                fx.reflection.raycastTarget = false;
                fx.reflection.texture = clip.sheet;
                fx.reflection.enabled = false;
            }
            fx.origin = rect.anchoredPosition;
            fx.drift = travel ?? Vector2.zero;
            fx.tint = color ?? Color.white;
            fx.age = -delay - clip.timing.start;
            return fx;
        }

        // 새 화면에 효과가 남지 않도록 대상과 함께 수명을 끝낸다.
        void OnDisable()
        {
            if (image) image.enabled = false;
            if (reflection) reflection.enabled = false;
            if (clip) Destroy(gameObject);
        }

        void Update()
        {
            if (!Enabled || !clip || age >= clip.Duration)
            {
                Destroy(gameObject);
                return;
            }
            if (GameRoot.I?.Current is InGameScreen game && game.HoldUiCues) return;
            age += Mathf.Min(.05f, GameRoot.PlayDelta);
            if (age < 0f) return;
            if (age >= clip.Duration) { image.enabled = false; Destroy(gameObject); return; }
            float progress = age / clip.Duration;
            int frame = (int)(progress * clip.rows * clip.columns);
            if (frame != lastFrame)
            {
                var uv = clip.Frame(age);
                if (reflection)
                {
                    uv.width *= .5f;
                    reflection.uvRect = new Rect(uv.xMax, uv.y, -uv.width, uv.height);
                    reflection.enabled = true;
                }
                image.uvRect = uv;
                image.enabled = true;
                lastFrame = frame;
            }
            var c = tint;
            c.a *= Envelope.Alpha(clip.timing, 0f, age);
            image.color = c;
            if (reflection) reflection.color = c;
            if (drift != Vector2.zero) image.rectTransform.anchoredPosition = origin + drift * progress;
        }
    }
}
