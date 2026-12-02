using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    /// <summary>
    /// 초반 전투 전후 비교 캡처 — 실행 인자
    ///   -tempocap &lt;폴더&gt; [-tcpick CH_S_Sword] [-tcseed 1001] [-tcspeed 1] [-tcdays 3] [-tcfps 10] [-tcmerge 1]
    /// 양떼 마을을 같은 시드 · 같은 출정 선택으로 1~tcdays 일차까지 진행하며 전투 화면을 일정 간격으로 PNG 로 저장한다.
    /// -tcmerge 1 이면 1일차가 끝난 뒤 같은 양을 한 마리 더 불러 합성을 일으키고 (DebugSummon), 그 구간은 30fps 로 찍는다.
    /// 화면에 일어난 일의 시각은 BattleView.Trace 로 timeline.csv 에 남긴다 (게임 시간 · 실제 시간 · 프레임 번호).
    /// 게임 규칙은 바꾸지 않는다 — 시드 고정(InGameScreen.ForcedSeed)과 자동 선택만 한다.
    /// </summary>
    public class TempoCapture : MonoBehaviour
    {
        static string Arg(string key)
        {
            var a = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(a, key);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

#if WOOLLY_STORE
        // 스토어 빌드에서는 켤 수 없다 (프로필 초기화 · 영웅 해금 등 검증용 조작이 들어 있음)
        public static bool Requested => false;
#else
        public static bool Requested => Arg("-tempocap") != null;
#endif

        /// <summary>캡처는 저장하지 않는다 — PC 빌드는 에디터와 같은 저장 폴더를 써서 프로필 초기화가 개발자의 저장을 덮어쓴다.
        /// GameRoot 가 프로필을 읽기 전(씬 로드 전)에 끈다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void DisableSaves()
        {
            if (Requested) Outgame.SaveEnabled = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!Requested) return;
            var go = new GameObject("TempoCapture");
            DontDestroyOnLoad(go);
            go.AddComponent<TempoCapture>();
        }

        string _dir;
        int _frame;
        float _real0;
        readonly StringBuilder _timeline = new StringBuilder();
        InGameScreen _g;

        void Mark(string what)
        {
            var w = _g?.RC?.Battle;
            _timeline.AppendLine($"{_g?.RC?.S.Day ?? 0},{(w != null ? w.Time.ToString("0.000") : "-")},{Time.realtimeSinceStartup - _real0:0.000},{_frame},{what}");
        }

        void Shot(string tag)
        {
            var p = Path.Combine(_dir, $"{_frame:00000}_{tag}.png");
            ScreenCapture.CaptureScreenshot(p);
            _frame++;
        }

        static IEnumerator Wait(float s)
        {
            float e = 0f;
            while (e < s) { e += Time.unscaledDeltaTime; yield return null; }
        }

        IEnumerator Start()
        {
            _dir = Arg("-tempocap");
            Directory.CreateDirectory(_dir);
            string pick = Arg("-tcpick") ?? "CH_S_Sword";
            int seed = int.TryParse(Arg("-tcseed"), out var sd) ? sd : 1001;
            float speed = float.TryParse(Arg("-tcspeed"), out var sp) ? sp : 1f;
            int days = int.TryParse(Arg("-tcdays"), out var dd) ? dd : 3;
            float fps = float.TryParse(Arg("-tcfps"), out var f) ? f : 10f;
            bool merge = Arg("-tcmerge") == "1";
            // 울타리 위기 · 회복 확인용 — 웨이브 시작 때 울타리 체력을 이 비율로 (전날 피해가 이월된 상태와 같음, 피해를 더하지는 않음)
            // 쉼표로 일차별 값 (예: 0.3,0.46 — 마지막 값이 이후 날에도 쓰임)
            var fences = (Arg("-tcfence") ?? "").Split(',').Select(x => float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fr) ? fr : -1f).ToArray();
            string hero = Arg("-tchero");
            _timeline.AppendLine("일차,전투 시간(초),실제 시간(초),프레임,일");
            BattleView.Trace = Mark;

            while (GameRoot.I == null || GameRoot.I.Current == null || GameRoot.I.IsLoading) yield return null;
            yield return Wait(1.0f);
            Outgame.SaveEnabled = false;   // DisableSaves 와 같음 — 프로필을 건드리기 전에 한 번 더 확실히
            Outgame.ResetProfile();
            Outgame.Grant("Stamina", 60);
            if (!string.IsNullOrEmpty(hero))
            {
                foreach (var h in Outgame.P.Heroes) if (h.Key == hero) h.Unlocked = true;
                Outgame.P.SelectedHero = hero;
            }
            Outgame.Commit();
            yield return Wait(0.5f);
            InGameScreen.ForcedSeed = seed;
            GameRoot.I.StartRun(DB.Stages["S_01"]);
            InGameScreen.ForcedSeed = null;
            yield return Wait(0.5f);
            _g = GameRoot.I.Current as InGameScreen;
            if (_g == null) { Debug.LogError("[TempoCapture] 인게임 화면 없음"); Application.Quit(1); yield break; }
            _g.SetSpeed(speed);
            _real0 = Time.realtimeSinceStartup;
            Mark($"시작 (시드 {seed} · 출정 {pick} · 배속 {speed})");

            float nextShot = 0f, after = -1f;
            bool merged = false;
            int lastDay = 0;
            float guard = 0f;
            while (_g.RC.Result == null && guard < 600f)
            {
                guard += Time.unscaledDeltaTime;
                var rc = _g.RC;
                if (rc.S.Day != lastDay) { lastDay = rc.S.Day; Mark("새 날"); }
                if (_g.HasPresentationAction) { _g.AdvancePresentation(); yield return null; continue; }
                if (rc.AwaitingRevive) { rc.DeclineRevive(); yield return null; continue; }
                if (rc.Choice != null)
                {
                    yield return Wait(0.4f);
                    if (rc.Choice == null) continue;
                    int idx = rc.Choice.Group.Key == "CG_Start" ? Mathf.Max(0, rc.Choice.Cards.FindIndex(c => c.Key == pick)) : AutoPlayer.PickChoice(rc.Choice);
                    Mark("선택 " + rc.Choice.Cards[idx].Key);
                    rc.PickChoice(idx);
                    yield return null;
                    continue;
                }
                if (rc.Overflow != null) { rc.OverflowSell(); yield return null; continue; }
                if (rc.Shop != null) { rc.SkipShop(); yield return null; continue; }
                if (rc.Scene != null) { AutoPlayer.SceneStep(rc); yield return null; continue; }   // 만남 이벤트 (v1.0)

                bool battle = rc.Phase == RunPhase.Battle && rc.Battle != null;
                float fence = fences.Length > 0 ? fences[Mathf.Clamp(rc.S.Day - 1, 0, fences.Length - 1)] : -1f;
                if (battle && fence > 0f && rc.Battle != _fenceSet && rc.Battle.Time < 0.1f)
                {
                    _fenceSet = rc.Battle;
                    rc.Battle.Barricades[0].Hp = rc.Battle.Barricades[0].Max * fence;
                    Mark($"울타리 시작 체력 {fence * 100f:0}% 로 둠");
                }
                if (battle) after = -1f;
                // 전투 중 + 끝난 뒤 1.6초 (마지막 처치 → 결과 로그 · 다음날 버튼) 를 찍는다
                bool judging = rc.Phase == RunPhase.Judging;
                bool capture = battle || judging || (after >= 0f && after < 1.6f);
                float rate = _mergeWindow > 0f ? 30f : fps;
                if ((capture || _mergeWindow > 0f) && Time.realtimeSinceStartup - _real0 >= nextShot)
                {
                    nextShot = Time.realtimeSinceStartup - _real0 + 1f / rate;
                    Shot($"d{rc.S.Day}{(battle ? "_w" : judging ? "_j" : "_e")}");
                }
                _mergeWindow = Mathf.Max(0f, _mergeWindow - Time.unscaledDeltaTime);

                if (!battle && rc.CanNextDay)
                {
                    if (after < 0f) { after = 0f; Mark("다음날 버튼 활성"); }
                    after += Time.unscaledDeltaTime;
                    if (merge && !merged && rc.S.Day == 1 && after >= 1.6f)
                    {
                        // 같은 양 한 마리 더 → 합성 (재료가 모이는 0.3초를 30fps 로)
                        var first = rc.S.Board.All().FirstOrDefault();
                        if (first != null)
                        {
                            merged = true;
                            _mergeWindow = 1.4f;
                            Mark($"합성 유도 ({first.UnitKey} ★{first.Star} · 같은 양 {rc.S.Board.SameCount(first)}마리)");
                            rc.DebugSummon(first.UnitKey, first.Star);
                            yield return null;
                            continue;
                        }
                    }
                    if (after >= 1.6f && _mergeWindow <= 0f)
                    {
                        if (rc.S.Day >= days) break;
                        after = -1f;
                        Mark("다음날 누름");
                        rc.NextDay();
                    }
                }
                yield return null;
            }
            Mark("끝");
            yield return Wait(0.5f);
            File.WriteAllText(Path.Combine(_dir, "timeline.csv"), _timeline.ToString(), new UTF8Encoding(true));
            Debug.Log("[TempoCapture] done " + _dir);
            Application.Quit(0);
        }

        float _mergeWindow;
        Battle.BattleWorld _fenceSet;
    }
}
