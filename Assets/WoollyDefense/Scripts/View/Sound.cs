using System.Collections.Generic;
using UnityEngine;
using WoollyDefense.Meta;

namespace WoollyDefense.View
{
    /// <summary>
    /// 효과음 · 배경음. Resources/Audio/&lt;이름&gt; 을 찾아 재생하고, 파일이 없으면 조용히 넘어간다 (진짜 사운드는 같은 이름으로 바꿔 넣기).
    /// 설정(배경음 · 효과음 끄기)은 PlayerProfile 에 저장된다. 같은 소리가 너무 자주 겹치지 않게 최소 간격을 둔다.
    /// </summary>
    public static class Sound
    {
        static AudioSource _bgm, _bgmFade;
        static readonly AudioSource[] _sfx = new AudioSource[12];
        static int _next;
        static readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        static readonly Dictionary<string, float> _last = new Dictionary<string, float>();
        static string _bgmName;
        static float _fadeT;
        const float BgmVolume = 0.45f, FadeTime = 0.6f;

        public static bool SfxOn => Outgame.P == null || !Outgame.P.SfxOff;
        public static bool BgmOn => Outgame.P == null || !Outgame.P.BgmOff;

        public static void Init(GameObject host)
        {
            if (_bgm != null) return;
            if (Object.FindAnyObjectByType<AudioListener>() == null) host.AddComponent<AudioListener>();
            _bgm = MakeSource(host, true);
            _bgmFade = MakeSource(host, true);
            for (int i = 0; i < _sfx.Length; i++) _sfx[i] = MakeSource(host, false);
        }

        static AudioSource MakeSource(GameObject host, bool loop)
        {
            var s = host.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.loop = loop;
            s.spatialBlend = 0f;
            return s;
        }

        static AudioClip Clip(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!_clips.TryGetValue(name, out var c))
            {
                c = Resources.Load<AudioClip>("Audio/" + name);
                _clips[name] = c;
            }
            return c;
        }

        /// <summary>효과음. minGap: 같은 소리를 다시 낼 수 있는 최소 간격(초, 실제 시간).</summary>
        public static void Play(string name, float volume = 1f, float minGap = 0.05f, float pitchJitter = 0.04f)
        {
            if (!SfxOn || _bgm == null) return;
            float now = Time.unscaledTime;
            if (_last.TryGetValue(name, out var t) && now - t < minGap) return;
            var clip = Clip(name);
            if (clip == null) return;
            _last[name] = now;
            var s = _sfx[_next];
            _next = (_next + 1) % _sfx.Length;
            s.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            s.PlayOneShot(clip, Mathf.Clamp01(volume));
        }

        /// <summary>배경음 바꾸기 (같은 곡이면 그대로, 바뀌면 짧게 교차 페이드).</summary>
        public static void Bgm(string name)
        {
            if (_bgm == null || _bgmName == name) return;
            _bgmName = name;
            (_bgm, _bgmFade) = (_bgmFade, _bgm);
            _bgm.clip = Clip(name);
            _bgm.volume = 0f;
            if (_bgm.clip != null && BgmOn) _bgm.Play();
            _fadeT = 0f;
        }

        /// <summary>설정을 바꾼 뒤 곧바로 반영.</summary>
        public static void ApplySettings()
        {
            if (_bgm == null) return;
            if (!BgmOn) { _bgm.Stop(); _bgmFade.Stop(); }
            else if (_bgm.clip != null && !_bgm.isPlaying) { _bgm.volume = BgmVolume; _bgm.Play(); }
        }

        /// <summary>GameRoot.Update 에서 — 배경음 페이드.</summary>
        public static void Tick(float dt)
        {
            if (_bgm == null) return;
            _fadeT += dt;
            float k = Mathf.Clamp01(_fadeT / FadeTime);
            if (BgmOn) _bgm.volume = BgmVolume * k;
            _bgmFade.volume = BgmVolume * (1f - k);
            if (k >= 1f && _bgmFade.isPlaying) _bgmFade.Stop();
        }
    }

    /// <summary>
    /// 진동 (UI 기획서 p.06 — 누를 수 있는 버튼은 짧게 진동, 비활성 버튼은 진동 없음). 설정에서 끌 수 있다.
    /// Android 는 진동 길이를 직접 정하고(API 26+), 실패하면 기본 진동으로 대신한다.
    /// </summary>
    public static class Haptics
    {
        public static bool On => Outgame.P == null || !Outgame.P.VibrationOff;

        public static void Light() => Pulse(12);
        public static void Medium() => Pulse(30);
        public static void Heavy() => Pulse(60);

        static float _last;

        static void Pulse(long ms)
        {
            if (!On) return;
            if (Time.unscaledTime - _last < 0.06f) return;
            _last = Time.unscaledTime;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var vib = activity.Call<AndroidJavaObject>("getSystemService", "vibrator"))
                using (var fx = new AndroidJavaClass("android.os.VibrationEffect"))
                using (var effect = fx.CallStatic<AndroidJavaObject>("createOneShot", ms, -1))
                    vib.Call("vibrate", effect);
            }
            catch
            {
                if (ms >= 30) Handheld.Vibrate();
            }
#endif
        }
    }
}
