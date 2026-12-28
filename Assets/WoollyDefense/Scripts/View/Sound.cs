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
        const int CombatVoices = 6;
        const int BackgroundPriority = 180;
        static readonly Dictionary<string, string[]> _takes = new Dictionary<string, string[]>
        {
            { "JournalTap", new[] { "JournalTap1", "JournalTap2", "JournalTap3" } },
            { "Hit", new[] { "Hit", "Hit_2", "Hit_3" } },
            { "BowRelease", new[] { "BowRelease", "BowRelease_2", "BowRelease_3" } },
            { "Slash", new[] { "Slash", "Slash_2", "Slash_3" } },
            { "WolfDie", new[] { "WolfDie", "WolfDie_2", "WolfDie_3" } }
        };
        static readonly Dictionary<string, int> _nextTake = new Dictionary<string, int>();
        static readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        static readonly Dictionary<string, float> _last = new Dictionary<string, float>();
        static string _bgmName;
        static float _fadeT;
        const float BgmVolume = 0.45f, FadeTime = 0.6f;

        public static bool SfxOn => Outgame.P == null || !Outgame.P.SfxOff;
        public static bool BgmOn => Outgame.P == null || !Outgame.P.BgmOff;

        /// <summary>
        /// 플레이 시작마다 정적 상태를 비운다 — 에디터에서 Domain Reload 를 끈 채(Enter Play Mode Options) 다시 실행하면
        /// 지난 판의 곡 이름(_bgmName) 때문에 로비 배경음이 안 나오고, 지난 판 시각(_last) 때문에 효과음이 그 시간만큼 막힌다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _bgm = null;
            _bgmFade = null;
            for (int i = 0; i < _sfx.Length; i++) _sfx[i] = null;
            _nextTake.Clear();
            _clips.Clear();
            _last.Clear();
            _bgmName = null;
            _fadeT = 0f;
        }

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
            if (loop) s.priority = 32;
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

        // 전투 테마 10곡을 1~10 순서로 반복한다. 첫 곡은 기존 리소스 이름을 쓴다.
        public static string BattleTheme(int stageIndex)
        {
            int theme = (stageIndex - 1) % 10 + 1;
            return theme == 1 ? "Bgm_Battle" : $"Bgm_S{theme:D3}";
        }

        internal static System.Collections.IEnumerator PrepareBgm(string name, System.Action<float> progress)
        {
            if (_clips.ContainsKey(name)) yield break;
            var request = Resources.LoadAsync<AudioClip>("Audio/" + name);
            while (!request.isDone)
            {
                progress(request.progress);
                yield return null;
            }
            _clips[name] = request.asset as AudioClip;
        }

        /// <summary>효과음. minGap: 같은 소리를 다시 낼 수 있는 최소 간격(초, 실제 시간).</summary>
        public static void Play(string name, float volume = 1f, float minGap = 0.05f, float pitchJitter = 0.015f)
        {
            if (!SfxOn || _bgm == null || string.IsNullOrEmpty(name)) return;
            float now = Time.unscaledTime;
            if (_last.TryGetValue(name, out var t) && now - t < minGap) return;
            int priority = VoicePriority(name);
            var s = FindVoice(priority);
            if (s == null) return;
            var clip = NextClip(name);
            if (clip == null) return;
            _last[name] = now;
            s.priority = priority;
            s.clip = clip;
            s.volume = Mathf.Clamp01(volume);
            s.pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
            s.Play();
        }

        static AudioClip NextClip(string name)
        {
            if (!_takes.TryGetValue(name, out var takes)) return Clip(name);
            _nextTake.TryGetValue(name, out int index);
            _nextTake[name] = (index + 1) % takes.Length;
            return Clip(takes[index]) ?? Clip(name);
        }

        static int VoicePriority(string name)
        {
            switch (name)
            {
                case "JournalTap":
                case "Hit": case "Slash": case "BowRelease": case "GunPop": case "WolfDie":
                case "Arcane": case "Boom": case "Ice": case "Zap": case "FenceHit":
                    return BackgroundPriority;
                case "BossRoar": case "HeroAbility": case "FenceBreak": case "FinalKill":
                case "Victory": case "Defeat": case "Legendary": case "Merge": case "Summon":
                    return 60;
                default: return 110;
            }
        }

        static AudioSource FindVoice(int priority)
        {
            int limit = priority == BackgroundPriority ? CombatVoices : _sfx.Length;
            AudioSource replace = null;
            // Foreground cues use the reserved half first; a busy hit can be interrupted.
            for (int i = 0; i < limit; i++)
            {
                int slot = priority == BackgroundPriority ? i : (i + CombatVoices) % _sfx.Length;
                var voice = _sfx[slot];
                if (!voice.isPlaying) return voice;
                if (voice.priority > priority && (replace == null || voice.priority > replace.priority))
                    replace = voice;
            }
            return replace;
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
            if (!SfxOn)
                foreach (var source in _sfx) source.Stop();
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

        static float _last = -1f;

        /// <summary>Domain Reload 를 끈 채 다시 실행해도 지난 판 시각이 남지 않게 (Sound.ResetStatics 와 같은 이유).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _last = -1f;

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
