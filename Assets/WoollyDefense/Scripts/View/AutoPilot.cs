using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    /// <summary>
    /// 검증용 자동 진행 — 실행 인자 -autopilot [-shots 폴더] [-apstage S_01] [-apspeed 3] [-apdays N]
    /// 로비 → 런 1판을 자동으로 진행하며 주요 화면을 PNG 로 저장하고 종료한다.
    /// </summary>
    public class AutoPilot : MonoBehaviour
    {
#if WOOLLY_STORE
        // 스토어 빌드에서는 켤 수 없다 (광고 없이 보상 · 프로필 초기화 · 재화 지급이 들어 있음)
        public static bool Requested => false;
#else
        public static bool Requested => System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-autopilot") >= 0;
#endif

        /// <summary>
        /// 자동 진행은 저장하지 않는다 — PC 빌드는 에디터와 같은 저장 폴더(LocalLow/WKH/Woolly Defense)를 써서,
        /// 프로필 초기화 · 스태미나 지급이 개발자의 저장을 덮어쓴다. GameRoot 가 프로필을 읽기 전(씬 로드 전)에 끈다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void DisableSaves()
        {
            if (Requested) Outgame.SaveEnabled = false;
        }

        string _dir;
        int _n = 1;
        float _speed = 3f;
        int _maxDays = 99;

        static string Arg(string key)
        {
            var a = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(a, key);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        void Shot(string name)
        {
            var p = Path.Combine(_dir, $"{_n++:00}_{name}.png");
            ScreenCapture.CaptureScreenshot(p);
            Debug.Log("[AutoPilot] shot " + p);
            _pendingShot = true;
        }

        bool _pendingShot;

        /// <summary>캡처는 프레임 끝에 일어나므로, 찍은 뒤 다음 프레임까지 화면을 바꾸지 않는다.</summary>
        IEnumerator Settle()
        {
            if (!_pendingShot) yield break;
            _pendingShot = false;
            yield return null;
            yield return null;
        }

        static IEnumerator Wait(float s)
        {
            float e = 0f;
            while (e < s) { e += Time.unscaledDeltaTime; yield return null; }
        }

        IEnumerator Start()
        {
            _dir = Arg("-shots") ?? Path.Combine(Application.dataPath, "..", "Shots");
            Directory.CreateDirectory(_dir);
            if (float.TryParse(Arg("-apspeed"), out var sp)) _speed = sp;
            if (int.TryParse(Arg("-apdays"), out var md)) _maxDays = md;
            var stageKey = Arg("-apstage") ?? "S_01";

            Outgame.SaveEnabled = false;   // DisableSaves 와 같음 — 프로필을 건드리기 전에 한 번 더 확실히
            Outgame.ResetProfile();
            Outgame.Grant("Stamina", 60);
            Outgame.Commit();
            yield return Wait(1.2f);
            Shot("lobby");
            yield return Settle();

            yield return LobbyTour();

            GameRoot.I.StartRun(DB.Stages[stageKey]);
            yield return Wait(1.0f);
            var g = GameRoot.I.Current as InGameScreen;
            if (g == null) { Debug.LogError("[AutoPilot] 인게임 화면 없음"); Application.Quit(1); yield break; }
            g.SetSpeed(_speed);
            Shot("day1_intro");

            bool shotJudge = false, shotChoice = false, shotUpper = false, shotShop = false, shotOverflow = false, shotScene = false;
            bool shotBattle = false, shotBoss = false, shotLog = false, shotInfo = false;
            int revives = 0;
            float guard = 0f;
            while (g.RC.Result == null && guard < 1800f)
            {
                guard += Time.unscaledDeltaTime;
                var rc = g.RC;
                if (g.HasPresentationAction) { g.AdvancePresentation(); yield return null; continue; }
                if (rc.AwaitingRevive)
                {
                    yield return Wait(0.8f);
                    Shot("defeat");
                    yield return Settle();
                    if (revives++ == 0) g.AutoRevive();
                    else rc.DeclineRevive();
                    yield return null;
                    continue;
                }
                if (rc.Phase == RunPhase.Judging)
                {
                    if (!shotJudge && rc.S.Day >= 2) { yield return Wait(1.2f / _speed); Shot("judge"); shotJudge = true; }
                    yield return null;
                    continue;
                }
                if (rc.Choice != null)
                {
                    yield return Wait(0.7f);
                    if (rc.Choice == null) continue;
                    if (rc.Choice.Upper && !shotUpper) { Shot("choice_upper"); shotUpper = true; }
                    else if (!shotChoice && rc.Choice.Group.Key != "CG_Start") { Shot("choice"); shotChoice = true; }
                    else if (rc.S.Day == 1) Shot("choice_start");
                    yield return Settle();
                    rc.PickChoice(PickBest(rc.Choice));
                    yield return Wait(0.3f);
                    continue;
                }
                if (rc.Overflow != null)
                {
                    yield return Wait(0.5f);
                    if (!shotOverflow) { Shot("overflow"); shotOverflow = true; }
                    yield return Settle();
                    rc.OverflowSell();
                    continue;
                }
                if (rc.Shop != null)
                {
                    yield return Wait(0.6f);
                    if (!shotShop) { Shot("shop"); shotShop = true; }
                    yield return Settle();
                    int idx = rc.Shop.Offers.FindIndex(o => rc.CanBuy(o) && !o.PayWithHp);
                    if (idx >= 0) rc.BuyShop(idx); else rc.SkipShop();
                    continue;
                }
                if (rc.Scene != null)
                {
                    // 만남 이벤트 (v1.0) — 창이 뜬 걸 보고 AutoPlayer 규칙대로
                    yield return Wait(0.6f);
                    if (rc.Scene == null) continue;
                    if (!shotScene) { Shot("scene"); shotScene = true; }
                    yield return Settle();
                    AutoPlayer.SceneStep(rc);
                    continue;
                }
                if (rc.Phase == RunPhase.Battle && rc.Battle != null)
                {
                    var w = rc.Battle;
                    if (!shotBattle && rc.S.Day >= 3 && w.Time > 12f) { Shot("battle"); shotBattle = true; }
                    if (!shotInfo && shotBattle && rc.S.Board.Count > 0 && w.Time > 14f)
                    {
                        g.DebugShowInfo(rc.S.Board.Order.First(i => rc.S.Board.Slots[i] != null));
                        yield return Wait(0.3f);
                        Shot("minion_info");
                        yield return Settle();
                        g.DebugHideInfo();
                        shotInfo = true;
                    }
                    if (!shotBoss && w.IsBossWave && w.Time > 1.2f) { Shot("boss_banner"); shotBoss = true; }
                    if (shotBoss && w.IsBossWave && w.Time > 9f && w.Time < 9.2f) Shot("boss_fight");
                    yield return null;
                    continue;
                }
                if (rc.CanNextDay)
                {
                    yield return Wait(0.4f);
                    if (!shotLog && rc.S.Day >= 2) { Shot("wave_end_log"); shotLog = true; }
                    yield return Settle();
                    if (rc.S.Day >= _maxDays) { rc.GiveUp(); yield return null; continue; }
                    AutoPlayer.PrepareDay(rc);
                    rc.NextDay();
                }
                yield return null;
            }
            yield return Wait(1.5f);
            Shot("result");
            yield return Settle();
            GameRoot.I.ShowLobby();
            yield return Wait(1.2f);
            Shot("lobby_after");
            Debug.Log("[AutoPilot] done");
            Application.Quit(0);
        }

        IEnumerator LobbyTour()
        {
            foreach (var tab in new[] { "영웅", "미니언", "특성", "상점" })
            {
                if (ClickByLabel(tab))
                {
                    yield return Wait(0.8f);
                    Shot("lobby_" + tab);
                    yield return Settle();
                }
            }
            ClickByLabel("모험");
            yield return Wait(0.5f);
        }

        /// <summary>화면에서 문구가 같은 버튼을 찾아 누른다 (아래쪽 탭 우선).</summary>
        static bool ClickByLabel(string label)
        {
            var texts = FindObjectsByType<Text>(FindObjectsInactive.Exclude)
                .Where(t => t.text == label).OrderBy(t => t.transform.position.y).ToList();
            foreach (var t in texts)
            {
                var b = t.GetComponentInParent<Button>();
                if (b != null && b.interactable) { b.onClick.Invoke(); return true; }
            }
            return false;
        }

        static int PickBest(ChoicePrompt cp)
        {
            string[] order = { "Summon", "MinionSkill", "HeroSkill", "Stat", "Special" };
            int best = 0, bestRank = 99;
            for (int i = 0; i < cp.Cards.Count; i++)
            {
                int r = System.Array.IndexOf(order, cp.Cards[i].Category);
                if (r >= 0 && r < bestRank) { bestRank = r; best = i; }
            }
            return best;
        }
    }
}
