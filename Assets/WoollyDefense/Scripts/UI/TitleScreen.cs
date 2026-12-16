using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    // 앱을 열 때만 쓰는 도입 영상과 터치 대기 화면. 출정·귀환은 LoadingScreen이 맡는다.
    internal sealed class TitleScreen : MonoBehaviour
    {
        // 원본 4.6초에 두 캐릭터가 마주 보고 5초부터 상단 수관이 내려온다.
        const float LogoCue = 4.92f;
        const float StallLimit = 2.5f;
        VideoPlayer _player;
        TitleMovie _movie;
        Texture2D _idleStill;
        RectTransform _safe, _logo, _prompt;
        CanvasGroup _brand, _hint;
        Text _skip;
        Button _tap;
        bool _failed, _ended, _skipRequested, _enter, _paused, _suspended;
        bool _idle;
        float _stillTime;
        long _lastFrame;
        readonly Image[] _lights = new Image[12];

        public static TitleScreen Create(CanvasGroup loading)
        {
            // 자동 진행은 기존처럼 로비까지 입력 없이 진입한다.
            if (QaBot.Requested || AutoPilot.Requested || TempoCapture.Requested ||
                SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return null;

            var logo = Resources.Load<Sprite>("Sprites/UI/Icon_WollyDefense");
            var still = Resources.Load<Texture2D>("Title/IdleStill");
            if (logo == null || still == null) return null;
            var bg = UIK.Box(loading.transform, Pal.Hex("1c1c27"), name: "Title");
            bg.rectTransform.Fill();
            bg.raycastTarget = true;
            var screen = bg.gameObject.AddComponent<TitleScreen>();
            screen.Build(logo, still);
            return screen;
        }

        void Build(Sprite logo, Texture2D still)
        {
            _idleStill = still;
            var art = UIK.Node("Movie", transform);
            art.Fill();
            art.gameObject.AddComponent<CanvasRenderer>();
            _movie = art.gameObject.AddComponent<TitleMovie>();
            _movie.raycastTarget = false;
            _movie.texture = Resources.Load<Texture2D>("Title/IntroStill") ?? still;

            _player = gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.renderMode = VideoRenderMode.APIOnly;
            _player.audioOutputMode = VideoAudioOutputMode.None;
            _player.waitForFirstFrame = true;
            _player.errorReceived += VideoError;
            _player.loopPointReached += VideoEnd;

            _safe = UIK.Node("TitleSafe", transform);
            _skip = UIK.Label(_safe, "건너뛰기  》", 13, Pal.Hex("f6e6ca"), TextAnchor.MiddleRight,
                outline: Pal.Outline);
            _skip.rectTransform.AtAnchor(1f, 0f, -68f, 34f, 96f, 32f);
            var glow = SpriteLib.Fx("Glow");
            for (int i = 0; i < _lights.Length; i++)
            {
                var dot = UIK.Pic(_safe, glow, "Firefly");
                dot.color = Color.clear;
                _lights[i] = dot;
            }

            _logo = UIK.Pic(_safe, logo, "TitleLogo").rectTransform;
            _brand = UIK.Group(_logo);
            _brand.alpha = 0f;
            _prompt = UIK.Node("Prompt", _safe);
            _hint = UIK.Group(_prompt);
            _hint.alpha = 0f;
            var caption = UIK.Label(_prompt, "화면을 터치하세요", 18f, Pal.Hex("fff0cf"), outline: Pal.Outline);
            caption.rectTransform.AtCenter(0, 0, 190, 36);
            foreach (int sign in new[] { -1, 1 })
            {
                var gold = Pal.Hex("e7ba75");
                UIK.Box(_prompt, gold, name: "Diamond").rectTransform.AtCenter(sign * 86, 0, 5, 5)
                    .localRotation = Quaternion.Euler(0, 0, 45);
                UIK.Box(_prompt, gold.A(.68f), name: "Rule").rectTransform.AtCenter(sign * 105, 0, 21, 1);
            }
            Fit();
            _tap = gameObject.AddComponent<Button>();
            _tap.transition = Selectable.Transition.None;
            _tap.navigation = new Navigation { mode = Navigation.Mode.None };
            _tap.onClick.AddListener(Tap);
        }

        Rect _lastSafe;
        Vector2 _lastSize;
        void Fit()
        {
            Rect area = Screen.safeArea;
            var size = ((RectTransform)transform).rect.size;
            if (size.x < 1 || size.y < 1 || Screen.width < 1 || Screen.height < 1) return;
            if (area.width < 1 || area.height < 1) area = new Rect(0, 0, Screen.width, Screen.height);
            if (area == _lastSafe && size == _lastSize) return;
            _lastSafe = area;
            _lastSize = size;
            var pixels = new Vector2(Screen.width, Screen.height);
            _safe.anchorMin = area.min / pixels;
            _safe.anchorMax = area.max / pixels;
            _safe.offsetMin = _safe.offsetMax = Vector2.zero;
            // 양의 모자와 늑대 귀는 영상 상단에서 약 1/3 지점부터 나온다.
            float wide = TitleMovie.Wide(size.x / size.y);
            float height = Mathf.Min(size.y * Mathf.Lerp(.246f, .211f, wide), _safe.rect.width * .49f);
            float y = Mathf.Max(height * .52f, size.y * (Mathf.Lerp(.158f, .135f, wide) - (1f - _safe.anchorMax.y)));
            _logo.AtAnchor(.5f, 1f, 0, -y, 1.5f * height, height);
            float bottom = size.y * (Mathf.Lerp(.118f, .076f, wide) - _safe.anchorMin.y);
            _prompt.AtAnchor(.5f, 0f, 0, Mathf.Max(30, bottom), 250, 42);
        }

        void Tap()
        {
            if (_paused || GameRoot.PlayDelta <= 0f || _enter) return;
            if (_hint.alpha >= .3f)
            {
                _enter = true;
                _tap.interactable = false;
                Sound.Play("Click");
                Haptics.Light();
            }
            else _skipRequested = true;
        }

        void VideoError(VideoPlayer player, string reason)
        {
            _failed = true;
            Debug.LogWarning("[Title] 영상 대신 정지 화면을 사용합니다. " + reason);
        }

        void VideoEnd(VideoPlayer player)
        {
            if (!_idle) _ended = true;
        }

        void StartClip(bool idle)
        {
            _idle = idle;
            _ended = _failed = false;
            _lastFrame = -1;
            _stillTime = 0;
            if (idle) _movie.texture = _idleStill;
            _player.Stop();
            _player.clip = Resources.Load<VideoClip>(idle ? "Title/Idle" : "Title/Intro");
            if (_player.clip == null) { _failed = true; return; }
            _player.isLooping = idle;
            _player.Play();
        }

        void UpdateFrame(float dt)
        {
            if (_failed) return;
            long frame = _player.frame;
            if (frame >= 0 && _player.texture != null && frame != _lastFrame)
            {
                _movie.texture = _player.texture;
                _lastFrame = frame;
                _stillTime = 0;
            }
            else if ((_stillTime += dt) >= StallLimit) _failed = true;
        }

        public IEnumerator Present()
        {
            if (!_skipRequested) StartClip(false);
            float revealed = -1f;
            bool howl = false, draw = false, chime = false;
            while (!_enter)
            {
                yield return null;
                Fit();
                float dt = GameRoot.PlayDelta;
                if (_paused || dt <= 0)
                {
                    if (!_suspended && _player.isPlaying) { _player.Pause(); _suspended = true; }
                    continue;
                }
                if (_suspended) { _suspended = false; _player.Play(); }
                var keyboard = UnityEngine.InputSystem.Keyboard.current;
                if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame))
                    Tap();
                UpdateFrame(dt);
                if (!_idle)
                {
                    float t = (float)_player.time;
                    if (_skipRequested || _ended || _failed)
                    {
                        StartClip(true);
                        revealed = Mathf.Max(0, revealed);
                    }
                    else
                    {
                        if (!howl && t >= .22f) { howl = true; Sound.Play("WolfCall", .36f); }
                        if (!draw && t >= 4.50f) { draw = true; Sound.Play("Creak", .42f); }
                        if (t >= LogoCue) revealed = t - LogoCue;
                    }
                }
                else
                {
                    if (_failed && _movie.texture != _idleStill)
                    {
                        _movie.texture = _idleStill;
                        _player.Stop();
                    }
                    revealed += dt;
                }
                if (revealed < 0) continue;
                if (!chime && revealed > .28f) { chime = true; Sound.Play("Bell", .48f); }
                Animate(revealed);
            }
            _skip.enabled = false;
            var curtain = UIK.Box(transform, Color.clear, name: "Dusk");
            curtain.rectTransform.Fill();
            var dusk = Pal.Hex("1c1c27");
            float scale = _logo.localScale.x, alpha = _hint.alpha;
            for (float elapsed = 0; elapsed < .26f; elapsed += GameRoot.PlayDelta)
            {
                float p = elapsed / .26f;
                _logo.localScale = Vector3.one * (scale + .045f * p * p);
                _hint.alpha = alpha * (1f - p);
                curtain.color = dusk.A(Mathf.SmoothStep(0, 1, p));
                yield return null;
            }
            curtain.color = dusk;
            yield return null;
        }

        // 0.42초에 안착한 뒤 로고는 작게 호흡하고, 수관과 풀밭에만 반딧불이 돈다.
        void Animate(float time)
        {
            _skip.enabled = false;
            float x = Mathf.Clamp01(time / .42f) - 1f;
            float bounce = 1f + x * x * (2.65f * x + 1.65f);
            _brand.alpha = Mathf.SmoothStep(0, 1, time / .24f);
            _logo.localScale = Vector3.one * (.74f + .26f * bounce + .009f * Mathf.Sin(time * 2.15f));
            _logo.localRotation = Quaternion.Euler(0, 0, -4f * (1f - bounce));
            float pulse = .86f + .14f * Mathf.Cos(time * 2.8f);
            _hint.alpha = Mathf.SmoothStep(0, pulse, (time - .67f) / .35f);
            for (int i = 0; i < _lights.Length; i++)
            {
                float age = Mathf.Repeat(time * (.15f + .022f * (i % 4)) + .618f * i, 1f);
                float light = Mathf.Sin(Mathf.PI * age);
                float ax = .05f + .9f * Mathf.Repeat(.382f * i, 1f);
                float ay = (i % 2 == 0 ? .75f : .04f) + age * .19f;
                float d = 7f + (i % 3) * 3f;
                _lights[i].rectTransform.AtAnchor(ax, ay, 6f * Mathf.Sin(i + time * .86f), 0, d, d);
                _lights[i].color = new Color(1f, .76f, .35f, .76f * light * light * _brand.alpha);
            }
        }

        void OnApplicationPause(bool paused) => _paused = paused;

        void OnDisable()
        {
            if (_player == null) return;
            _player.errorReceived -= VideoError;
            _player.loopPointReached -= VideoEnd;
            _player.Stop();
        }
    }
}
