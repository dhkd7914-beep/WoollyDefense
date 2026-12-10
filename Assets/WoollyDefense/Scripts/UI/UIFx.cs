using System;
using PrimeTween;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 성장 · 결과 화면용 PrimeTween 연출 묶음 (2026-12-08).
    /// 로비는 Outgame.Changed 때 화면을 통째로 다시 그리므로, 동작 직전에 Mark 로 표시해 두면
    /// 다시 그려진 새 요소가 Is 로 그 표시를 보고 연출을 건다 (다시 그리기는 같은 호출 안에서 끝난다).
    /// </summary>
    public static class UIFx
    {
        static string _mark;

        /// <summary>act 가 부르는 다시 그리기 동안만 mark 가 켜져 있다.</summary>
        public static void With(string mark, Action act)
        {
            var before = _mark;
            _mark = mark;
            try { act(); }
            finally { _mark = before; }
        }

        public static bool Is(string mark) => _mark != null && _mark == mark;

        static bool Valid(Component c) => c != null && c.gameObject != null;

        /// <summary>숫자가 from 에서 to 까지 차오른다.</summary>
        public static void CountUp(Text t, long from, long to, Func<long, string> format, float dur = 0.5f, float delay = 0f)
        {
            if (!Valid(t)) return;
            t.text = format(from);
            if (dur <= 0f || from == to) { t.text = format(to); return; }
            Tween.Custom(t, 0f, 1f, dur, (x, k) => x.text = format((long)Math.Round(from + (to - from) * (double)k)),
                Ease.OutCubic, startDelay: delay, useUnscaledTime: true)
                .OnComplete(t, x => x.text = format(to), warnIfTargetDestroyed: false);
        }

        /// <summary>크게 떠 있다가 쾅 찍히듯 내려앉는다 (도장 · 별 · 새로 들어온 칸).</summary>
        public static void Stamp(Transform t, float from = 2.1f, float dur = 0.2f, float delay = 0f, Action land = null)
        {
            if (!Valid(t)) return;
            var cg = Group(t);
            t.localScale = Vector3.one * from;
            if (cg != null) cg.alpha = delay > 0f ? 0f : 1f;
            var seq = Sequence.Create(useUnscaledTime: true);
            if (cg != null) seq.Group(Tween.Alpha(cg, 0f, 1f, dur * 0.5f, Ease.Linear, startDelay: delay));
            seq.Group(Tween.Scale(t, from, 0.92f, dur, Ease.InQuad, startDelay: delay))
               .Chain(Tween.Scale(t, 0.92f, 1f, 0.12f, Ease.OutBack));
            // 연출 도중 화면이 닫혀 대상이 사라지면 조용히 건너뛴다 (결과 창 '확인' 등)
            if (land != null) seq.ChainCallback(t, _ => land(), warnIfTargetDestroyed: false);
        }

        /// <summary>요소 뒤에서 빛이 퍼지며 사라진다. parent 의 가운데 기준.</summary>
        public static void Burst(Transform parent, Color c, float size = 150f, float dur = 0.55f, float delay = 0f, float x = 0f, float y = 0f)
        {
            if (!Valid(parent)) return;
            var img = UIK.Pic(parent, SpriteLib.Fx("Glow"), "Burst");
            img.raycastTarget = false;
            img.color = new Color(c.r, c.g, c.b, 0f);
            img.rectTransform.AtCenter(x, y, size, size);
            img.transform.SetAsFirstSibling();
            Tween.Scale(img.transform, 0.3f, 1.35f, dur, Ease.OutCubic, startDelay: delay, useUnscaledTime: true);
            Sequence.Create(useUnscaledTime: true)
                .Chain(Tween.Alpha(img, 0f, c.a, dur * 0.25f, Ease.OutQuad, startDelay: delay))
                .Chain(Tween.Alpha(img, c.a, 0f, dur * 0.75f, Ease.InQuad))
                .OnComplete(img, i => UnityEngine.Object.Destroy(i.gameObject), warnIfTargetDestroyed: false);
        }

        /// <summary>뒤에서 빛살이 천천히 돈다 (성장 결과 · 승리). 오브젝트가 지워지면 저절로 멈춘다.</summary>
        public static Image Rays(Transform parent, Color c, float size, float x = 0f, float y = 0f, float period = 6f)
        {
            if (!Valid(parent)) return null;
            var img = UIK.Pic(parent, SpriteLib.Fx("Glow"), "Rays");
            img.raycastTarget = false;
            img.color = c;
            img.rectTransform.AtCenter(x, y, size, size);
            img.transform.SetAsFirstSibling();
            Tween.LocalEulerAngles(img.transform, Vector3.zero, new Vector3(0f, 0f, -360f), period, Ease.Linear, cycles: -1, useUnscaledTime: true);
            Tween.Scale(img.transform, 0.94f, 1.06f, period / 4f, Ease.InOutSine, cycles: -1, cycleMode: CycleMode.Yoyo, useUnscaledTime: true);
            Tween.Alpha(img, 0f, c.a, 0.3f, Ease.OutQuad, useUnscaledTime: true);
            return img;
        }

        /// <summary>작은 별 조각이 둘레로 튀었다가 사라진다.</summary>
        public static void Sparkle(Transform parent, int count = 6, float radius = 60f, float delay = 0f, string icon = "Star", float size = 14f)
        {
            if (!Valid(parent)) return;
            for (int i = 0; i < count; i++)
            {
                var img = UIK.Icon(parent, icon, size);
                img.raycastTarget = false;
                var rt = img.rectTransform;
                rt.AtCenter(0f, 0f, size, size);
                float a = (i + UnityEngine.Random.value * 0.6f) / count * Mathf.PI * 2f;
                var to = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius * UnityEngine.Random.Range(0.75f, 1.15f);
                rt.localScale = Vector3.zero;
                float d = delay + i * 0.02f;
                Tween.UIAnchoredPosition(rt, Vector2.zero, to, 0.45f, Ease.OutCubic, startDelay: d, useUnscaledTime: true);
                Sequence.Create(useUnscaledTime: true)
                    .Chain(Tween.Scale(rt, 0f, 1.1f, 0.15f, Ease.OutBack, startDelay: d))
                    .Chain(Tween.Scale(rt, 1.1f, 0f, 0.3f, Ease.InQuad))
                    .OnComplete(rt, r => UnityEngine.Object.Destroy(r.gameObject), warnIfTargetDestroyed: false);
            }
        }

        /// <summary>
        /// 둘레에서 작은 아이콘들이 가운데(target)로 빨려 들어간다 (머지 재료). 마지막이 도착하면 arrive.
        /// </summary>
        public static float Absorb(Transform parent, Sprite sprite, int count, float radius, float size, float x = 0f, float y = 0f, Action arrive = null)
        {
            if (!Valid(parent) || sprite == null || count <= 0) { arrive?.Invoke(); return 0f; }
            count = Mathf.Clamp(count, 1, 6);
            float last = 0f;
            for (int i = 0; i < count; i++)
            {
                var img = UIK.Pic(parent, sprite, "Absorb");
                img.raycastTarget = false;
                var rt = img.rectTransform;
                float a = (i / (float)count) * Mathf.PI * 2f + Mathf.PI * 0.5f;
                var from = new Vector2(x + Mathf.Cos(a) * radius, y + Mathf.Sin(a) * radius);
                rt.AtCenter(from.x, from.y, size, size);
                rt.localScale = Vector3.zero;
                float d = i * 0.06f;
                last = d + 0.16f + 0.32f;
                bool final = i == count - 1;
                Sequence.Create(useUnscaledTime: true)
                    .Chain(Tween.Scale(rt, 0f, 1f, 0.16f, Ease.OutBack, startDelay: d))
                    .Group(Tween.UIAnchoredPosition(rt, from, new Vector2(x, y), 0.32f, Ease.InBack, startDelay: d + 0.16f))
                    .Group(Tween.Scale(rt, 1f, 0.4f, 0.32f, Ease.InQuad, startDelay: d + 0.16f))
                    .OnComplete(rt, r =>
                    {
                        UnityEngine.Object.Destroy(r.gameObject);
                        if (final) arrive?.Invoke();
                    }, warnIfTargetDestroyed: false);
            }
            return last;
        }

        /// <summary>
        /// 화면 맨 위 층에 그 자리 그림을 하나 띄워 아래로 떨어지며 사라지게 한다 (덱에서 빠지는 램).
        /// 화면을 다시 그리기 전에 원래 요소의 위치를 잡아 두고 부른다.
        /// </summary>
        public static void DropGhost(Transform layer, Sprite sprite, Vector3 worldPos, float size)
        {
            if (!Valid(layer) || sprite == null) return;
            var img = UIK.Pic(layer, sprite, "Ghost");
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            rt.position = worldPos;
            var start = rt.anchoredPosition;
            float spin = UnityEngine.Random.value < 0.5f ? -25f : 25f;
            Tween.UIAnchoredPosition(rt, start, start + new Vector2(spin * 0.6f, -70f), 0.42f, Ease.InQuad, useUnscaledTime: true);
            Tween.LocalEulerAngles(rt, Vector3.zero, new Vector3(0f, 0f, spin), 0.42f, Ease.InQuad, useUnscaledTime: true);
            Tween.Alpha(img, 1f, 0f, 0.42f, Ease.InQuad, useUnscaledTime: true)
                .OnComplete(img, i => UnityEngine.Object.Destroy(i.gameObject), warnIfTargetDestroyed: false);
        }

        /// <summary>
        /// 재화 칸에서 아이콘이 튀어나와 흩어지며 사라진다 (돈을 쓴 순간 — 쓴 게 보이게).
        /// </summary>
        public static void Spend(Transform layer, string icon, RectTransform from, int count = 3, float size = 16f)
        {
            if (!Valid(layer) || from == null) return;
            Vector3 origin = from.TransformPoint(from.rect.center);
            for (int i = 0; i < Mathf.Clamp(count, 1, 5); i++)
            {
                var img = UIK.Icon(layer, icon, size);
                img.raycastTarget = false;
                var rt = img.rectTransform;
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.position = origin;
                var start = rt.anchoredPosition;
                var to = start + new Vector2(UnityEngine.Random.Range(-28f, 28f), UnityEngine.Random.Range(-46f, -30f));
                float d = i * 0.05f;
                rt.localScale = Vector3.zero;
                Tween.Scale(rt, 0f, 1f, 0.12f, Ease.OutBack, startDelay: d, useUnscaledTime: true);
                Tween.UIAnchoredPosition(rt, start, to, 0.4f, Ease.OutQuad, startDelay: d, useUnscaledTime: true);
                Tween.Alpha(img, 1f, 0f, 0.25f, Ease.InQuad, startDelay: d + 0.17f, useUnscaledTime: true)
                    .OnComplete(img, x => UnityEngine.Object.Destroy(x.gameObject), warnIfTargetDestroyed: false);
            }
        }

        /// <summary>빠르게 커졌다 작아지기를 되풀이하는 경고 박동. 멈출 때는 돌려받은 Tween 을 Stop 하고 크기를 1 로.</summary>
        public static Tween Heartbeat(Transform t, float amount = 0.18f, float period = 0.32f)
        {
            if (!Valid(t)) return default;
            t.localScale = Vector3.one;
            return Tween.Scale(t, 1f, 1f + amount, period, Ease.OutQuad, cycles: -1, cycleMode: CycleMode.Yoyo, useUnscaledTime: true);
        }

        static CanvasGroup Group(Transform t) => t is RectTransform ? UIK.Group(t) : null;
    }
}
