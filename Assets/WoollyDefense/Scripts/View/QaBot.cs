using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    /// <summary>
    /// QA 봇 — 실행 인자 -qa [-shots 폴더] [-qascenario full|lite] [-shotscale 2 (스크린샷 배율, 스토어 이미지용)]
    /// 게임 로직을 직접 부르지 않고, 화면의 버튼을 '그 좌표에서 레이캐스트로 맨 위에 있는 대상'에 클릭 이벤트를 보내 플레이한다.
    /// 다른 UI 에 가려 눌리지 않는 버튼 · 못 찾은 버튼 · 예외 · 상태 이상은 [QA] 로그와 qa_report.txt 로 남긴다.
    /// </summary>
    public class QaBot : MonoBehaviour
    {
        public static bool Requested => System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-qa") >= 0;

        string _dir;
        int _n = 1;
        float _speed = 4f;
        readonly List<string> _issues = new List<string>();
        readonly StringBuilder _log = new StringBuilder();

        static string Arg(string key)
        {
            var a = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(a, key);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        void Log(string s)
        {
            _log.AppendLine($"[{Time.realtimeSinceStartup,7:0.0}] {s}");
            Debug.Log("[QA] " + s);
        }

        void Issue(string s)
        {
            _issues.Add(s);
            Log("ISSUE " + s);
        }

        void OnEnable() => Application.logMessageReceived += OnLog;
        void OnDisable() => Application.logMessageReceived -= OnLog;

        void OnLog(string cond, string stack, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            {
                if (cond.StartsWith("[QA]")) return;
                Issue($"{type}: {cond} | {stack.Split('\n').FirstOrDefault()}");
            }
        }

        static readonly int ShotScale = int.TryParse(Arg("-shotscale"), out var s) && s > 1 ? s : 1;

        void Shot(string name)
        {
            var p = Path.Combine(_dir, $"{_n++:00}_{name}.png");
            ScreenCapture.CaptureScreenshot(p, ShotScale);
            Log("shot " + name);
        }

        IEnumerator Settle()
        {
            yield return null;
            yield return null;
        }

        static IEnumerator Wait(float s)
        {
            float e = 0f;
            while (e < s) { e += Time.unscaledDeltaTime; yield return null; }
        }

        // ------------------------------------------------------------------ 실제 좌표 탭

        static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", "<[^>]+>", "").Trim();

        static string PathOf(Transform t)
        {
            var parts = new List<string>();
            while (t != null && parts.Count < 5) { parts.Add(t.name); t = t.parent; }
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>
        /// 문구가 같은(또는 포함하는) 텍스트를 찾는다. 버튼 안의 글자면 버튼을, 아니면 글자 자체(그 위를 누르는 사람처럼)를 대상으로.
        /// bottomFirst = 아래쪽(탭 바) 우선.
        /// </summary>
        static RectTransform FindTarget(string text, bool contains, int nth, bool bottomFirst, out Button btn)
        {
            var list = new List<(RectTransform rt, Button b, float y, float x)>();
            foreach (var t in FindObjectsByType<Text>(FindObjectsInactive.Exclude))
            {
                if (!t.isActiveAndEnabled) continue;
                var p = Plain(t.text);
                if (contains ? !p.Contains(text) : p != text) continue;
                var b = t.GetComponentInParent<Button>();
                if (b != null && !b.isActiveAndEnabled) b = null;
                var rt = b != null ? (RectTransform)b.transform : t.rectTransform;
                var sp = RectTransformUtility.WorldToScreenPoint(null, t.transform.position);
                if (!list.Any(x => x.rt == rt)) list.Add((rt, b, sp.y, sp.x));
            }
            var ordered = (bottomFirst ? list.OrderBy(x => x.y).ThenBy(x => x.x) : list.OrderByDescending(x => x.y).ThenBy(x => x.x)).ToList();
            var pick = ordered.Skip(nth).FirstOrDefault();
            btn = pick.b;
            return pick.rt;
        }

        IEnumerator WaitFor(string text, float timeout, bool contains = false)
        {
            float e = 0f;
            while (e < timeout && FindTarget(text, contains, 0, false, out _) == null) { e += Time.unscaledDeltaTime; yield return null; }
        }
        static Vector2 CenterOf(RectTransform rt) => RectTransformUtility.WorldToScreenPoint(null, rt.TransformPoint(rt.rect.center));

        /// <summary>화면 좌표 p 를 실제 입력처럼 누른다 — 레이캐스트 맨 위 대상의 핸들러에 down/up/click.</summary>
        GameObject TapAt(Vector2 p, GameObject expected, string label)
        {
            var es = EventSystem.current;
            if (es == null) { Issue("EventSystem 없음"); return null; }
            if (p.x < 0 || p.y < 0 || p.x > Screen.width || p.y > Screen.height) { Issue($"화면 밖 버튼 '{label}' at {p}"); return null; }
            var ped = new PointerEventData(es) { position = p, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            es.RaycastAll(ped, hits);
            if (hits.Count == 0) { Issue($"'{label}' 위치에 아무것도 맞지 않음 {p}"); return null; }
            var top = hits[0].gameObject;
            var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(top);
            if (expected != null && click != expected)
                Issue($"'{label}' 가 가려짐 — 맨 위: {PathOf(top.transform)} → 클릭 대상 {(click != null ? PathOf(click.transform) : "없음")}");
            ped.pointerCurrentRaycast = hits[0];
            ped.pointerPressRaycast = hits[0];
            var down = ExecuteEvents.ExecuteHierarchy(top, ped, ExecuteEvents.pointerDownHandler);
            ped.pointerPress = down ?? click;
            ped.rawPointerPress = top;
            ExecuteEvents.ExecuteHierarchy(top, ped, ExecuteEvents.pointerUpHandler);
            if (click != null) ExecuteEvents.Execute(click, ped, ExecuteEvents.pointerClickHandler);
            return click;
        }

        /// <summary>버튼(또는 글자)을 찾아 스크롤로 보이게 한 뒤 그 좌표를 탭.</summary>
        IEnumerator Tap(string text, bool contains = false, int nth = 0, bool required = true, bool bottomFirst = false, float after = 0.45f)
        {
            var rt = FindTarget(text, contains, nth, bottomFirst, out var b);
            if (rt == null)
            {
                if (required) Issue($"버튼 못 찾음: '{text}'");
                else Log($"(선택) 버튼 없음: '{text}'");
                yield break;
            }
            yield return ScrollIntoView(rt);
            if (b != null && !b.interactable) Log($"비활성 버튼 탭: '{text}'");
            Log($"tap '{text}'");
            var hit = TapAt(CenterOf(rt), b != null ? b.gameObject : null, text);
            if (b == null && hit == null) Issue($"'{text}' 를 눌러도 반응하는 대상이 없음");
            yield return Wait(after);
        }
        /// <summary>모험 탭의 시작 버튼 — 첫 판 전에는 '첫 모험 시작'. 로비로 돌아올 때 뜨는 레벨업 · 새 콘텐츠 안내 팝업이 있으면
        /// 사람이 하듯 닫고 누른다 (안내 팝업 자체는 각 시나리오의 Shot 으로 확인).</summary>
        IEnumerator TapStart()
        {
            yield return DismissGuides();
            yield return Tap(FindTarget("시작", false, 0, false, out _) != null ? "시작" : "첫 모험 시작");
        }

        /// <summary>로비 안내 팝업 (지휘관 레벨업 · 새 콘텐츠 해금) — 안내 버튼을 눌러야 다시 안 뜨므로 닫지 않고 버튼을 누른다.
        /// 안내가 여러 개면 로비가 하나씩 띄우므로 더 안 뜰 때까지. shotTag 가 있으면 팝업마다 캡처.</summary>
        IEnumerator DismissGuides(string shotTag = null)
        {
            for (int i = 0; i < 12; i++)
            {
                yield return Wait(0.7f);   // 로비 Tick 이 다음 안내를 띄울 시간
                var open = LobbyPopup.Opened.FirstOrDefault(p => p.IsOpen);
                if (open == null)
                {
                    // '특성 보기' · '장비 보기' 는 다른 탭으로 옮겨 가고 남은 안내는 모험 탭에서 뜬다 — 모험 탭으로 돌아와 한 번 더 본다
                    var lobby = LobbyScreen.Current;
                    if (lobby != null && GameRoot.I.Current == lobby && lobby.CurrentTab != LobbyScreen.Tab.Adventure)
                    {
                        yield return Tap("모험", bottomFirst: true);
                        continue;
                    }
                    yield break;
                }
                if (shotTag != null) { Shot($"{shotTag}_{i + 1}"); yield return Settle(); }
                var buttons = open.Body.GetComponentsInChildren<Button>().Where(b => b.isActiveAndEnabled).ToList();
                string LabelOf(Button b) => Plain(b.GetComponentInChildren<Text>()?.text);
                var pick = buttons.FirstOrDefault(b => LabelOf(b) == "확인") ?? buttons.LastOrDefault();
                if (pick == null) { Issue("안내 팝업에 누를 버튼이 없음"); open.Close(); continue; }
                Log($"안내 팝업 '{LabelOf(pick)}'");
                TapAt(CenterOf((RectTransform)pick.transform), pick.gameObject, LabelOf(pick));
            }
            Issue("로비 안내 팝업이 12번 넘게 이어서 뜸");
        }

        /// <summary>
        /// 만남 이벤트 (v1.0) — 화면 버튼을 눌러 진행. 고르기는 AutoPlayer.PickScene 과 같은 규칙,
        /// 결과 연출 뒤 '확인', 광고로 한 번 더 하기는 닫는다. shotTag 가 있으면 단계마다 찍는다.
        /// </summary>
        IEnumerator SceneByTap(RunController rc, string shotTag)
        {
            var sp = rc.Scene;
            string want = sp.Stage == SceneStage.Choosing ? (sp.IsWheel ? "SceneSpin" : sp.IsBlind ? "Box_0" : "SceneOption_1")
                : sp.Stage == SceneStage.Revealed ? "SceneConfirm" : "SceneClose";
            float until = Time.realtimeSinceStartup + (sp.IsWheel ? 8f : 5f);
            while (Time.realtimeSinceStartup < until && rc.Scene == sp && !FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).Any(r => r.name == want && r.gameObject.activeInHierarchy))
                yield return null;
            if (rc.Scene != sp) yield break;
            yield return Wait(0.3f);
            if (shotTag != null) { Shot($"{shotTag}_scene_{sp.Scene.Key}_{sp.Stage}"); yield return Settle(); }
            switch (sp.Stage)
            {
                case SceneStage.Choosing:
                {
                    int i = AutoPlayer.PickScene(rc);
                    int coin = rc.S.Coin;
                    bool firstTry = sp.Tries == 0;
                    if (i < 0) yield return TapNamed("SceneSkip");
                    else if (sp.IsBlind) yield return TapNamed("Box_" + System.Array.IndexOf(sp.Opened, false));
                    else if (sp.IsWheel) yield return TapNamed("SceneSpin");
                    else yield return TapNamed("SceneOption_" + sp.Options[i].Row.OptionNo);
                    if (i < 0) { Expect(rc.Scene == null, "만남 이벤트 지나가기"); break; }
                    Expect(rc.Scene == sp && sp.Stage == SceneStage.Revealed && sp.Outcome != null, "만남 이벤트 — 누르면 결과가 정해짐");
                    if (firstTry && sp.Options[i].Row.CostType == "RunCoin")
                        Expect(rc.S.Coin == coin - sp.Options[i].Cost, "만남 이벤트 비용 양털 차감");
                    break;
                }
                case SceneStage.Revealed:
                {
                    var o = sp.Outcome;
                    yield return TapNamed("SceneConfirm", 0.5f);
                    Expect(rc.Scene != sp || sp.Stage == SceneStage.Retry, "만남 이벤트 확인 → 결과 적용 (" + o.Key + ")");
                    Expect(rc.Log.Cards.Any(c => c.Text.Contains(SceneTextHead(o))), "만남 이벤트 결과 로그");
                    break;
                }
                default:
                    yield return TapNamed("SceneClose");
                    Expect(rc.Scene == null, "만남 이벤트 닫기");
                    break;
            }
        }

        static string SceneTextHead(EventSceneOutcomeRow o)
        {
            // {Minion} 은 로그에서 실제 이름으로 바뀌므로 그 앞뒤 중 긴 쪽 앞 8글자로 찾는다
            var part = DB.Text(o.TextKey, o.Key).Split(new[] { "{Minion}" }, System.StringSplitOptions.None).OrderByDescending(x => x.Length).First().Trim();
            return part.Substring(0, Mathf.Min(8, part.Length));
        }

        /// <summary>인게임 '다음날' — 처음에는 '눌러서 다음날로' (InGameScreen 코치 문구).</summary>
        IEnumerator TapNextDay() => Tap("다음날", contains: true, bottomFirst: true);
        IEnumerator TapNamed(string goName, float after = 0.45f)
        {
            var go = FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).FirstOrDefault(r => r.name == goName && r.gameObject.activeInHierarchy);
            if (go == null) { Issue("오브젝트 못 찾음: " + goName); yield break; }
            Log("tap #" + goName);
            TapAt(CenterOf(go), go.gameObject, goName);
            yield return Wait(after);
        }

        /// <summary>이름으로 찾아 스크롤로 화면에 꺼낸 뒤 누른다 (상점 아래쪽 상품 등).</summary>
        IEnumerator TapNamedScroll(string goName, float after = 0.45f)
        {
            var go = FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).FirstOrDefault(r => r.name == goName && r.gameObject.activeInHierarchy);
            if (go == null) { Issue("오브젝트 못 찾음: " + goName); yield break; }
            yield return ScrollIntoView(go);
            Log("tap #" + goName);
            TapAt(CenterOf(go), go.gameObject, goName);
            yield return Wait(after);
        }

        IEnumerator ScrollIntoView(RectTransform rt)
        {
            var sr = rt.GetComponentInParent<ScrollRect>();
            if (sr == null || sr.viewport == null) yield break;
            var vp = sr.viewport;
            for (int i = 0; i < 30; i++)
            {
                var c = vp.InverseTransformPoint(rt.TransformPoint(rt.rect.center));
                var r = vp.rect;
                if (c.y > r.yMin + 20f && c.y < r.yMax - 20f) yield break;
                float h = Mathf.Max(1f, sr.content.rect.height - r.height);
                sr.verticalNormalizedPosition = Mathf.Clamp01(sr.verticalNormalizedPosition + (c.y < r.yMin ? -1f : 1f) * Mathf.Min(0.5f, Mathf.Abs(c.y - r.center.y) / h));
                yield return null;
            }
        }

        IEnumerator HoldWorld(Vector2 world, float seconds, string shotName)
        {
            var cam = GameRoot.I.Cam;
            var sp = (Vector2)cam.WorldToScreenPoint(new Vector3(world.x, world.y + 0.6f, 0f));
            var es = EventSystem.current;
            var ped = new PointerEventData(es) { position = sp };
            var hits = new List<RaycastResult>();
            es.RaycastAll(ped, hits);
            if (hits.Count == 0 || hits[0].gameObject.GetComponent<SlotTouch>() == null)
            {
                Issue($"미니언 칸 길게 누르기 실패 — 맨 위: {(hits.Count > 0 ? PathOf(hits[0].gameObject.transform) : "없음")}");
                yield break;
            }
            var top = hits[0].gameObject;
            BattleView.SimulatedHold = true;
            ExecuteEvents.Execute(top, ped, ExecuteEvents.pointerDownHandler);
            yield return Wait(seconds);
            if (shotName != null) { Shot(shotName); yield return Settle(); }
            ExecuteEvents.Execute(top, ped, ExecuteEvents.pointerUpHandler);
            BattleView.SimulatedHold = false;
            yield return Wait(0.2f);
        }

        IEnumerator TapWorld(Vector2 world)
        {
            var cam = GameRoot.I.Cam;
            var sp = (Vector2)cam.WorldToScreenPoint(new Vector3(world.x, world.y + 0.6f, 0f));
            TapAt(sp, null, "world " + world);
            yield return Wait(0.4f);
        }

        /// <summary>화면 위쪽(전투 영역) 평균 밝기 — 전투 카메라가 가려지거나 안 그려지면 0 에 가깝다.</summary>
        IEnumerator CheckBattleVisible(string tag)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            float sum = 0f; int n = 0;
            for (int y = tex.height * 2 / 3; y < tex.height - 10; y += 7)
                for (int x = 10; x < tex.width - 10; x += 7) { var c = tex.GetPixel(x, y); sum += c.r * 0.3f + c.g * 0.59f + c.b * 0.11f; n++; }
            Destroy(tex);
            float lum = n > 0 ? sum / n : 0f;
            Expect(lum > 0.12f, $"{tag} 전투 영역이 보임 (평균 밝기 {lum:0.00})");
        }

        void Expect(bool cond, string what)
        {
            if (!cond) Issue("기대와 다름: " + what);
            else Log("ok: " + what);
        }

        // ------------------------------------------------------------------ 시나리오

        IEnumerator Start()
        {
            _dir = Arg("-shots") ?? Path.Combine(Application.dataPath, "..", "QaShots");
            Directory.CreateDirectory(_dir);
            if (float.TryParse(Arg("-apspeed"), out var sp)) _speed = sp;
            var scenario = Arg("-qascenario") ?? "full";
            yield return Wait(1.0f);
            Outgame.ResetProfile();
            GameRoot.I.ShowLobby();   // 지난 실행에서 남은 '이어 하기' 제안 등을 지우고 새 프로필로 다시 연다
            yield return Wait(0.8f);

            if (scenario == "lite") yield return Lite();
            else if (scenario == "late") yield return LateGame();
            else if (scenario == "fail") yield return FailFlows();
            else if (scenario == "lam") yield return LamScreens();
            else
            {
                yield return LobbyTour();
                yield return PlayRun("S_01", "stage1", 99);
                yield return AfterRun();
                yield return SecondStage();
                yield return SaveReload();
            }

            File.WriteAllText(Path.Combine(_dir, "qa_report.txt"),
                $"ISSUES ({_issues.Count})\n" + string.Join("\n", _issues.Distinct()) + "\n\nLOG\n" + _log, new UTF8Encoding(true));
            Debug.Log($"[QA] done, issues {_issues.Count}");
            Application.Quit(0);
        }

        IEnumerator Lite()
        {
            Shot("lobby");
            yield return Settle();
            yield return Tap("영웅", bottomFirst: true);
            Shot("lobby_hero");
            yield return Settle();
            yield return Tap("상점", bottomFirst: true);
            Shot("lobby_shop");
            yield return Settle();
            yield return Tap("모험", bottomFirst: true);
            yield return TapStart();
            yield return Wait(1f);
            yield return PlayRun(null, "lite", 3);
        }

        /// <summary>실패 흐름 — 공격력을 0 으로 만들어 시간 초과 · 중간 보스 놓침(큰 피해 + 보상 지급)을 UI 로 확인.</summary>
        IEnumerator FailFlows()
        {
            Outgame.LobbyCheatClearStages();
            Outgame.P.SelectedStage = "S_02";
            Outgame.Commit();
            GameRoot.I.ShowLobby();
            yield return Wait(0.6f);
            yield return TapStart();
            yield return Wait(1f);
            var g = GameRoot.I.Current as InGameScreen;
            var rc = g.RC;
            g.SetSpeed(_speed);
            rc.S.Mods.Add(new RunMod { Target = "Hero", Stat = StatKind.Attack, IsRate = true, Value = -50000 });
            rc.S.Mods.Add(new RunMod { Target = "Minion", Stat = StatKind.MinionAttack, IsRate = true, Value = -50000 });
            rc.S.Mods.Add(new RunMod { Target = "Hero", Stat = StatKind.MaxHP, IsRate = true, Value = 200000 });
            rc.S.Recompute();
            rc.S.HeroHp = rc.S.HeroMaxHp;
            yield return TapNextDay();
            // 1일차 — 선택 후 웨이브가 시간 초과로 끝날 때까지
            float t0 = Time.realtimeSinceStartup;
            bool shotTimeout = false;
            while (Time.realtimeSinceStartup - t0 < 120f)
            {
                if (rc.Choice != null) { var c = rc.Choice.Cards[0]; yield return Tap(DB.Text(c.NameKey, c.Key), after: 0.3f); if (rc.Choice != null) yield return Tap("선택 확정"); continue; }
                if (rc.Battle != null && rc.Battle.Ended && !shotTimeout) { shotTimeout = true; Shot("fail_timeover_hud"); yield return Settle(); }
                if (rc.CanNextDay) break;
                yield return null;
            }
            Shot("fail_timeout_log");
            yield return Settle();
            Expect(rc.Log.Cards.Any(c => c.Badge == LogBadge.TimeOver), "시간 초과 로그 카드 (TIME OVER)");
            // 10일차 중간 보스로 건너뛰기
            rc.S.Day = 9;
            float hpBefore = rc.S.HeroHp;
            yield return TapNextDay();
            t0 = Time.realtimeSinceStartup;
            bool shotBoss = false;
            while (Time.realtimeSinceStartup - t0 < 150f && rc.Result == null)
            {
                if (rc.Choice != null && rc.Choice.Group.Key == "CG_Boss") break;
                if (rc.Choice != null) { var c = rc.Choice.Cards[0]; yield return Tap(DB.Text(c.NameKey, c.Key), after: 0.3f); if (rc.Choice != null) yield return Tap("선택 확정"); continue; }
                if (rc.Shop != null) { yield return Tap("지나가기"); continue; }
                if (rc.Scene != null) { yield return SceneByTap(rc, null); continue; }
                if (rc.Overflow != null) { yield return Tap("판매하기"); continue; }
                if (!shotBoss && rc.Battle != null && rc.Battle.IsBossWave && rc.Battle.Time > 20f) { shotBoss = true; Shot("fail_boss_reaching"); yield return Settle(); }
                yield return null;
            }
            yield return Wait(0.6f);
            Shot("fail_boss_escaped_reward");
            yield return Settle();
            Expect(rc.Log.Cards.Any(c => c.Text.Contains("휩쓸고 물러났습니다")), "보스 놓침 로그");
            Expect(rc.Choice != null && rc.Choice.Group.Key == "CG_Boss", "보스를 놓쳐도 상위 선택지 지급");
            Expect(FindTarget("보스 퇴각", true, 0, false, out _) != null, "보스를 놓쳤을 때 선택지 제목 = 보스 퇴각");
            Expect(rc.S.HeroHp < hpBefore, "보스 놓침 큰 피해");
        }

        /// <summary>후반 — 만렙 성장으로 그림자 숲 30일을 끝까지 (보스 3종 · 정예 · 무리 소환 · 칸 봉쇄 · 성능).</summary>
        IEnumerator LateGame()
        {
            var p = Outgame.P;
            Outgame.LobbyCheatClearStages();
            Outgame.AddAccountExp(100000);
            p.Gold = 1_000_000; p.Gem = 100_000; p.Stamina = 99;
            var h = Outgame.GetHero("10001_Captain");
            h.Level = 60; h.Awaken = 3; h.TrainHp = 100; h.TrainAtk = 100; h.TrainCrit = 30;
            foreach (var mt in DB.MinionTypes) PlayerProfile.Set(p.MinionLevels, mt.MinionKey, Outgame.MaxMinionLevel);
            foreach (var t in DB.Talents) PlayerProfile.Set(p.Talents, t.Key, t.MaxLevel);
            foreach (var key in new[] { "EQ_W01_M", "EQ_A02_M", "EQ_R02_M", "EQ_N02_M" })
            {
                var e = Outgame.AddEquip(key);
                e.Level = Outgame.Row(e).MaxLevel;
                p.Equipped[(int)Outgame.SlotOf(Outgame.Row(e))] = e.Uid;
            }
            p.SelectedStage = "S_03";
            Outgame.Commit();
            GameRoot.I.ShowLobby();
            yield return Wait(0.8f);
            Shot("late_lobby");
            yield return Settle();
            Log($"전투력 {Outgame.Power()}");
            yield return TapStart();
            yield return Wait(1f);
            yield return PlayRun("S_03", "stage3", 99);
        }

        /// <summary>v0.8 램 · 지휘관 화면 확인용 — 지휘관 레벨업 연출 · 램 모집 10회 결과 · 램 탭 · 미보유 / 얻은 램 정보.</summary>
        IEnumerator LamScreens()
        {
            var p = Outgame.P;
            p.GuideBaselineLevel = 100;   // 새 콘텐츠 해금 안내는 이 시나리오에서 건너뜀
            Outgame.AddAccountExp(700);
            p.CommanderLevelShownFrom = 1;
            Outgame.Grant("Gem", 5000);
            Outgame.Grant("Gold", 50000);
            Outgame.Commit();
            GameRoot.I.ShowLobby();
            yield return Wait(1.8f);
            Shot("lam_commander_levelup");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            yield return Tap("상점", bottomFirst: true);
            var lamBox = FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).FirstOrDefault(r => r.name == "Box_Lam_Box");
            if (lamBox != null) yield return ScrollIntoView(lamBox);
            Shot("lam_box");
            yield return Settle();
            LobbyShopPage.DoPull(DB.GachaProducts.First(x => x.Key == "Lam_10"));
            yield return WaitFor("확인", 6f);
            yield return Wait(0.6f);
            Shot("lam_gacha_result");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            yield return Tap("램", bottomFirst: true);
            Shot("lam_tab_owned");
            yield return Settle();
            string unowned = DB.MinionTypes.Select(m => m.MinionKey).LastOrDefault(k => !Outgame.MinionOwned(k));
            string rare = DB.MinionTypes.Select(m => m.MinionKey).FirstOrDefault(k => Outgame.MinionOwned(k) && DB.LamGrade(k) != "Common");
            if (unowned != null) { LobbyLamPopup.Show(unowned, null); yield return Wait(0.5f); Shot("lam_info_unowned"); yield return Settle(); LobbyPopup.CloseAll(); }
            if (rare != null) { LobbyLamPopup.Show(rare, null); yield return Wait(0.5f); Shot("lam_info_rare"); yield return Settle(); LobbyPopup.CloseAll(); }
            Expect(Outgame.OwnedLamCount > 6, "램 모집 10회 → 새 램 보유");
        }

        IEnumerator LobbyTour()
        {
            Shot("lobby_fresh");
            yield return Settle();
            // 스테이지 선택 팝업
            yield return Tap("양떼 마을", contains: true);
            Shot("stage_popup");
            yield return Settle();
            yield return Tap("닫기", required: false);
            LobbyPopup.CloseAll();
            yield return Wait(0.3f);

            // 개발용 치트로 성장 재료 확보
            LobbyScreen.Current.OpenMenu();
            yield return Wait(0.5f);
            Shot("menu");
            yield return Settle();
            yield return Tap("골드 +10,000");
            yield return Tap("골드 +10,000");
            for (int i = 0; i < 3; i++) yield return Tap("보석 +1,000");   // 장비 10회 + 램 모집 10회 (1,350)
            yield return Tap("각종 재료 지급");
            yield return Tap("장비 지급");
            for (int i = 0; i < 3; i++) yield return Tap("계정 경험치 +100");
            Expect(Outgame.P.Gold >= 20000, "골드 치트 반영");
            Expect(Outgame.P.AccountLevel >= 3, "계정 레벨 3 이상 (x2 배속 해금)");
            yield return Tap("닫기", required: false);
            LobbyPopup.CloseAll();
            // 계정 레벨이 올라 뜨는 새 콘텐츠 해금 안내 (특성 · 슬롯 · 배속) — 캡처하고 안내 버튼으로 넘긴다
            yield return DismissGuides("unlock");

            // 영웅 — 성장 ('장비 보기' 안내를 누르면 영웅 탭이 장비 화면으로 열려 있다)
            yield return Tap("영웅", bottomFirst: true);
            yield return Tap("성장", required: false);
            Shot("hero_growth");
            yield return Settle();
            var h = Outgame.CurrentHero;
            int lv0 = h.Level;
            for (int i = 0; i < 9; i++) yield return Tap("레벨업", after: 0.25f);
            Expect(h.Level == lv0 + 9, $"영웅 레벨업 버튼 9회 → Lv.{h.Level}");
            Shot("hero_growth_after");
            yield return Settle();

            // 영웅 — 장비
            yield return Tap("장비");
            Shot("hero_equip");
            yield return Settle();
            var e = Outgame.P.Equips.FirstOrDefault(x => !Outgame.IsEquipped(x) && Outgame.SlotUnlocked(Outgame.SlotOf(Outgame.Row(x))));
            if (e != null)
            {
                LobbyEquipPopup.Show(e.Uid);
                yield return Wait(0.5f);
                Shot("equip_detail");
                yield return Settle();
                int el = e.Level;
                yield return Tap("강화", contains: true, required: false);
                Expect(e.Level > el || !Outgame.CanEnhance(e), "장비 강화");
                yield return Tap("장착", contains: true, required: false);
                Expect(Outgame.IsEquipped(e), "장비 장착");
                Shot("equip_after");
                yield return Settle();
                yield return Tap("닫기", required: false);
                LobbyPopup.CloseAll();
            }
            else Issue("장비 지급 후 장착 가능한 장비가 없음");
            yield return Tap("일괄 머지", required: false);
            yield return Wait(0.4f);
            Shot("bulk_merge");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            yield return Tap("성장");

            // 램 (v0.8) — 편성 · 도감 → 램 정보 팝업 레벨업 → 편성 교체 → 지휘관 정보
            yield return Tap("램", bottomFirst: true);
            Shot("lam_tab");
            yield return Settle();
            int ml = Outgame.MinionLevel("10201_SwordLam");
            yield return TapNamedScroll("Lam_10201_SwordLam");
            yield return Wait(0.4f);
            Shot("lam_info");
            yield return Settle();
            yield return Tap("레벨 업");
            yield return Wait(0.5f);
            Expect(Outgame.MinionLevel("10201_SwordLam") > ml, "램 레벨업 (중복 + 골드)");
            Shot("lam_info_after");
            yield return Settle();
            LobbyPopup.CloseAll();
            yield return Wait(0.3f);
            yield return TapNamedScroll("Lam_10101_MeeLam");
            yield return Wait(0.4f);
            yield return Tap("편성하기");
            yield return Wait(0.4f);
            Shot("lam_swap");
            yield return Settle();
            yield return TapNamedScroll("Slot0");
            Expect(Outgame.Deck[0] == "10101_MeeLam", "램 편성 교체 (1번 칸)");
            yield return Wait(0.3f);
            Shot("lam_tab_after");
            yield return Settle();
            yield return TapNamed("AvatarHolder");
            yield return Wait(0.5f);
            Shot("commander");
            yield return Settle();
            LobbyPopup.CloseAll();
            yield return Wait(0.3f);

            // 특성
            yield return Tap("특성", bottomFirst: true);
            Shot("talent_tab");
            yield return Settle();
            yield return Tap("강화", required: false);
            Shot("talent_after");
            yield return Settle();

            // 상점 · 뽑기
            yield return Tap("상점", bottomFirst: true);
            Shot("shop_tab");
            yield return Settle();
            long g0 = Outgame.P.Gold;
            yield return Tap("무료", required: false);
            Expect(Outgame.P.Gold > g0, "일일 무료 골드");
            yield return Tap("10회", nth: 1, required: false);
            yield return WaitFor("확인", 6f);
            yield return Wait(0.3f);
            Shot("gacha_result");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            // 램 모집 (v0.8) — 세 번째 '10회' 버튼
            int owned0 = Outgame.OwnedLamCount;
            long gemLam = Outgame.P.Gem;
            var lamBox = FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).FirstOrDefault(r => r.name == "Box_Lam_Box");
            if (lamBox != null) yield return ScrollIntoView(lamBox); else Issue("상점에 램 모집 상자가 없음");
            Shot("lam_box");
            yield return Settle();
            yield return Tap("10회", nth: 2, required: false);
            yield return WaitFor("확인", 6f);
            yield return Wait(0.3f);
            Shot("lam_gacha_result");
            yield return Settle();
            Expect(Outgame.OwnedLamCount >= owned0 && Outgame.P.Gem == gemLam - 1350, "램 모집 10회 — 보석 1,350 사용 · 결과 반영");
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();

            // 광고 보석 (v0.6 BM) — 가짜 광고 화면을 실제로 띄워 끝까지 보고 보상 받기
            var keepAds = Ads.Provider;
            Ads.Provider = new SimulatedAdProvider { Seconds = 1f };
            var adSmall = DB.ShopProducts.FirstOrDefault(p => p.Key == "SP_G_AdSmall");
            long gemBefore = Outgame.P.Gem;
            yield return TapNamedScroll("Buy_SP_G_AdSmall");
            yield return Wait(0.3f);
            Shot("ad_simulated");
            yield return Wait(1.3f);
            yield return TapNamed("AdClaim");
            Expect(adSmall != null && Outgame.P.Gem == gemBefore + adSmall.RewardValue, "광고 보석 — 가짜 광고를 끝까지 보면 보석 지급");
            Shot("shop_gem_ads");
            yield return Settle();
            Ads.Provider = keepAds;

            yield return Tap("모험", bottomFirst: true);
            // 미션 (v0.6 BM) — 출석 · 성장 미션은 이미 채워졌으므로 모두 받기
            yield return TapNamed("MissionButton");
            yield return Wait(0.3f);
            Shot("missions_daily");
            yield return Settle();
            long gemM = Outgame.P.Gem;
            yield return TapNamed("MissionClaimAll");
            Expect(Outgame.MissionClaimed(DB.Missions.First(m => m.Key == "MS_D_Login")) && Outgame.P.Gem > gemM, "미션 — 출석 보상 받기");
            yield return TapNamed("MissionTab_Achievement");
            Shot("missions_achievement");
            yield return Settle();
            LobbyPopup.CloseAll();
            Shot("lobby_ready");
            yield return Settle();
            yield return TapStart();
            yield return Wait(1.0f);
            Expect(GameRoot.I.Current is InGameScreen, "시작 버튼 → 인게임");
        }

        IEnumerator PlayRun(string stageKey, string tag, int maxDays)
        {
            var g = GameRoot.I.Current as InGameScreen;
            if (g == null) { Issue("인게임 화면이 아님"); yield break; }
            Shot(tag + "_day1");
            yield return Settle();
            yield return CheckBattleVisible(tag);
            bool injected = false;
            bool didResume = false;
            bool didSpeed = false, didPause = false, didInfo = false, didAcq = false, didStat = false, didReplace = false, didReroll = false;
            int choices = 0, shops = 0, revives = 0, overflows = 0, guard = 0;
            float t0 = Time.realtimeSinceStartup;
            float frameSum = 0f, worstFrame = 0f; int frames = 0, bossShots = 0, sceneShots = 0;
            while (g.RC.Result == null && Time.realtimeSinceStartup - t0 < 900f && guard++ < 100000)
            {
                var rc = g.RC;
                if (rc.AwaitingRevive)
                {
                    yield return Wait(0.6f);
                    Shot(tag + "_defeat");
                    yield return Settle();
                    if (revives++ == 0) yield return Tap("부활", contains: true);
                    else yield return Tap("포기");
                    continue;
                }
                if (rc.Phase == RunPhase.Judging) { yield return null; continue; }
                if (rc.Choice != null)
                {
                    yield return Wait(0.5f);
                    if (rc.Choice == null) continue;
                    if (choices++ < 3 || rc.Choice.Upper) { Shot(tag + "_choice_" + rc.Choice.Group.Key); yield return Settle(); }
                    if (!didReroll && rc.CanReroll)
                    {
                        didReroll = true;
                        var before = string.Join(",", rc.Choice.Cards.Select(c => c.Key));
                        yield return Tap("리롤", contains: true);
                        Log("reroll " + before + " → " + string.Join(",", rc.Choice.Cards.Select(c => c.Key)));
                    }
                    var card = rc.Choice.Cards[AutoPlayer.PickChoice(rc.Choice)];
                    var name = DB.Text(card.NameKey, card.Key);
                    yield return Tap(name, after: 0.3f);
                    if (rc.Choice != null) yield return Tap("선택 확정", after: 0.4f);
                    if (rc.Choice != null && rc.Choice.Cards.Contains(card)) Issue("선택지 카드를 두 번 눌러도 확정되지 않음: " + name);
                    continue;
                }
                if (rc.Overflow != null)
                {
                    yield return Wait(0.5f);
                    overflows++;
                    Shot(tag + "_overflow");
                    yield return Settle();
                    if (!didReplace)
                    {
                        didReplace = true;
                        yield return Tap("교체하기");
                        Shot(tag + "_replace_mode");
                        yield return Settle();
                        int slot = rc.S.Board.Order.Last(i => rc.S.Board.Slots[i] != null);
                        var old = rc.S.Board.Slots[slot];
                        yield return TapWorld(rc.S.Map.Slots[slot]);
                        yield return Tap("교체 확정");
                        Expect(rc.Overflow == null && rc.S.Board.Slots[slot] != old, "교체 모드에서 칸을 눌러 교체");
                    }
                    else yield return Tap("판매하기");
                    continue;
                }
                if (rc.Shop != null)
                {
                    yield return Wait(0.5f);
                    if (shops++ < 2) { Shot(tag + "_shop"); yield return Settle(); }
                    var o = rc.Shop.Offers.FirstOrDefault(x => rc.CanBuy(x) && !x.PayWithHp);
                    if (o != null)
                    {
                        int coin = rc.S.Coin;
                        yield return Tap(DB.Text(o.Effect != null ? o.Effect.Key + "_Name" : o.Row.EffectKey, o.Row.EffectKey));
                        Expect(rc.S.Coin == coin - o.Price || rc.Shop == null, "상인 구매로 양털 차감");
                    }
                    else yield return Tap("지나가기");
                    continue;
                }
                if (rc.Scene != null) { yield return SceneByTap(rc, sceneShots++ < 6 ? tag : null); continue; }
                if (rc.Phase == RunPhase.Battle && rc.Battle != null)
                {
                    var w = rc.Battle;
                    if (w.Time > 1f) { frameSum += Time.unscaledDeltaTime; frames++; worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime); }
                    if (tag == "stage3" && w.IsBossWave && w.Time > 12f && bossShots < 3 && w.Time < 12.2f + Time.unscaledDeltaTime * _speed) { bossShots++; Shot(tag + "_bossfight_d" + rc.S.Day); yield return Settle(); }
                    if (tag == "stage3" && (rc.S.Day == 15 || rc.S.Day == 29) && w.Time > 14f && w.Time < 14.2f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_battle_d" + rc.S.Day); yield return Settle(); }
                    if (!didSpeed && w.Time > 1f)
                    {
                        didSpeed = true;
                        g.SetSpeed(1f);
                        yield return TapNamed("SpeedButton");
                        Expect(rc.S.Loadout.SpeedUnlocked ? g.Speed > 1.5f : g.Speed < 1.5f, "배속 버튼 (계정 Lv 기준 잠금 · 해금)");
                        g.SetSpeed(_speed);
                    }
                    if (!didPause && rc.S.Day >= 2 && w.Time > 3f)
                    {
                        didPause = true;
                        float bt = w.Time;
                        yield return TapNamed("PauseButton");
                        yield return Wait(0.6f);
                        Shot(tag + "_pause");
                        yield return Settle();
                        Expect(Mathf.Abs(w.Time - bt) < 0.05f, "일시 정지 중 전투 시간 정지");
                        // 설정 — 효과음 끄기 · 다시 켜기 (저장까지)
                        bool sfx0 = Outgame.P.SfxOff;
                        yield return TapNamed("SettingSfxToggle");
                        Expect(Outgame.P.SfxOff != sfx0, "일시 정지 설정 — 효과음 끄기");
                        yield return TapNamed("SettingSfxToggle");
                        Expect(Outgame.P.SfxOff == sfx0, "일시 정지 설정 — 효과음 다시 켜기");
                        yield return Tap("계속하기");
                    }
                    if (!didInfo && rc.S.Day >= 2 && w.Time > 5f && rc.S.Board.Count > 0)
                    {
                        didInfo = true;
                        int slot = rc.S.Board.Order.First(i => rc.S.Board.Slots[i] != null);
                        yield return HoldWorld(rc.S.Map.Slots[slot], 0.7f, tag + "_minion_info");
                    }
                    if (!didAcq && rc.S.Day >= 3 && w.Time > 6f)
                    {
                        didAcq = true;
                        yield return TapNamed("AcquiredButton");
                        Shot(tag + "_acquired");
                        yield return Settle();
                        yield return Tap("닫기");
                    }
                    if (!didStat && rc.S.Day >= 3 && w.Time > 9f)
                    {
                        didStat = true;
                        yield return TapNamed("HpCell");
                        Shot(tag + "_stat_detail");
                        yield return Settle();
                        yield return TapNamed("Dim");
                    }
                    if (w.IsBossWave && w.Time > 1.5f && w.Time < 1.6f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_boss"); yield return Settle(); }
                    if (rc.S.Day == 4 && w.Time > 15f && w.Time < 15.1f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_battle_d4"); yield return Settle(); }
                    yield return null;
                    continue;
                }
                if (rc.CanNextDay && !injected && tag == "stage2" && rc.S.Day == 2)
                {
                    // 칸 초과 강제: 서로 머지되지 않게 타입 · 성급을 섞어 8칸을 채운 뒤 하나 더
                    injected = true;
                    string[] keys = { "10201_SwordLam", "10102_BowLam", "20003_GunSheep", "10104_MedicLam" };
                    var order = new List<(string, int)>();
                    for (int st = 3; st >= 1; st--) foreach (var k in keys) order.Add((k, st));
                    foreach (var (k, st) in order)
                    {
                        if (rc.Overflow != null) break;
                        rc.DebugSummon(k, st);
                        yield return Wait(0.15f);
                    }
                    Log($"칸 초과 강제 — 배치 {rc.S.Board.Count}/{rc.S.Board.SlotCount}, 팝업 {(rc.Overflow != null)}");
                    Expect(rc.Overflow != null, "칸이 가득 차면 칸 초과 팝업");
                    continue;
                }
                if (rc.CanNextDay && injected && tag == "stage2" && rc.S.Day == 2 && overflows == 1)
                {
                    rc.DebugSummon("10102_BowLam", 4);
                    yield return Wait(0.3f);
                    Expect(rc.Overflow != null, "두 번째 칸 초과 (판매 경로)");
                    continue;
                }
                if (rc.CanNextDay && tag == "lite" && rc.S.Day == 2 && !didResume)
                {
                    didResume = true;
                    yield return ResumeCheck(tag);
                    g = GameRoot.I.Current as InGameScreen;
                    if (g == null) yield break;
                    continue;
                }
                if (rc.CanNextDay)
                {
                    yield return Wait(0.35f);
                    if (rc.S.Day >= maxDays)
                    {
                        // 포기 — 설정 → 포기하기 → 확인 (UI 경로)
                        yield return TapNamed("PauseButton");
                        Shot(tag + "_pause_giveup");
                        yield return Settle();
                        yield return Tap("포기하기");
                        yield return Tap("확인");
                        if (rc.Result == null) { Issue("포기 버튼으로 런이 끝나지 않음"); rc.GiveUp(); }
                        continue;
                    }
                    if (rc.S.Day == 2 || rc.S.Day == 5) { Shot(tag + "_log_d" + rc.S.Day); yield return Settle(); }
                    int d = rc.S.Day;
                    yield return TapNextDay();
                    yield return Wait(0.2f);
                    if (rc.Phase == RunPhase.Ready && rc.S.Day == d && rc.CanNextDay) Issue("다음날 버튼을 눌렀는데 진행되지 않음 (day " + d + ")");
                    continue;
                }
                if (g.Speed != _speed && rc.Phase == RunPhase.Battle) g.SetSpeed(_speed);
                yield return null;
            }
            if (g.RC.Result == null) { Issue($"{tag}: 런이 제한 시간 안에 끝나지 않음 (day {g.RC.S.Day}, phase {g.RC.Phase})"); yield break; }
            yield return Wait(1.2f);
            Shot(tag + "_result_" + (g.RC.Result.Victory ? "win" : "lose"));
            yield return Settle();
            if (frames > 0)
            {
                float avg = frameSum / frames;
                Log($"{tag}: 전투 평균 {1f / avg:0} FPS · 최악 프레임 {worstFrame * 1000f:0} ms (x{_speed} 배속)");
                if (1f / avg < 30f) Issue($"{tag}: 전투 중 평균 FPS {1f / avg:0} (30 미만)");
            }
            Log($"{tag}: {(g.RC.Result.Victory ? "승리" : "패배")} 생존 {g.RC.Result.SurvivedDays}일 · 처치 {g.RC.Result.Kills} · 선택지 {choices} · 상인 {shops} · 칸초과 {overflows}");
            if (Outgame.CanDoubleRunRewards(g.Settlement))
            {
                // 결과 화면 '보상 2배' — 골드 · 보석 보상을 한 번 더
                long gold0 = Outgame.P.Gold, gem0 = Outgame.P.Gem;
                long add = g.Settlement.Rewards.Where(r => r.Key == "Gold" || r.Key == "Gem").Sum(r => r.Amount);
                yield return TapNamed("DoubleReward");
                Expect(Outgame.P.Gold + Outgame.P.Gem - gold0 - gem0 == add, $"보상 2배 (+{add})");
                Shot(tag + "_result_doubled");
                yield return Settle();
            }
            yield return Tap("확인");
            yield return Wait(1f);
            Expect(GameRoot.I.Current is LobbyScreen, "결과 확인 → 로비");
        }

        IEnumerator AfterRun()
        {
            // 지휘관 레벨업 연출 (v0.8) — 로비에 들어오면 1초 안에 뜬다
            yield return Wait(0.6f);
            yield return DismissGuides("after_run_popup");
            Shot("lobby_after_run");
            yield return Settle();
            // 생존 상자 받기
            yield return Tap("받기", contains: true, required: false);
            yield return Wait(0.6f);
            Shot("chest_reward");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
        }

        IEnumerator SecondStage()
        {
            var s1 = Outgame.StageSave("S_01");
            if (!s1.Cleared)
            {
                Log("양떼 마을 미클리어 — 치트로 스테이지 해금");
                LobbyScreen.Current.OpenMenu();
                yield return Wait(0.4f);
                yield return Tap("스테이지 전부 클리어");
                yield return Tap("각종 재료 지급");
                LobbyPopup.CloseAll();
            }
            yield return DismissGuides();
            // 방패 양 해금 · 선택 — 영웅 탭은 마지막에 본 '장비' 화면으로 열릴 수 있다 ('장비 보기' 안내)
            yield return Tap("영웅", bottomFirst: true);
            yield return Tap("성장", required: false);
            yield return Tap("방패 양", required: false);
            Shot("hero_shield_locked");
            yield return Settle();
            yield return Tap("해금", required: false, bottomFirst: true);   // 카드 모서리의 '해금' 표시가 아니라 아래 해금 버튼
            yield return Tap("방패 양", required: false);
            for (int i = 0; i < 19; i++) yield return Tap("레벨업", after: 0.2f);
            var sh = Outgame.GetHero("10002_Shield");
            if (Outgame.CanAwaken(sh)) yield return Tap($"{Outgame.NextAwaken(sh).Step}성 각성", required: false);
            Shot("hero_shield");
            yield return Settle();
            Log($"방패 양 Lv.{Outgame.GetHero("10002_Shield").Level} 각성 {Outgame.GetHero("10002_Shield").Awaken}");
            Expect(Outgame.P.SelectedHero == "10002_Shield", "방패 양 해금 · 선택");
            // 스테이지 2 선택
            yield return Tap("모험", bottomFirst: true);
            yield return Tap("양떼 마을", contains: true);
            yield return Tap("서리 언덕", contains: true);
            yield return Wait(0.3f);
            LobbyPopup.CloseAll();
            Expect(Outgame.P.SelectedStage == "S_02", "스테이지 선택 → 서리 언덕");
            Shot("lobby_stage2");
            yield return Settle();
            yield return TapStart();
            yield return Wait(1f);
            yield return PlayRun("S_02", "stage2", 11);
        }

        static string RunSig(RunController r) =>
            $"day {r.S.Day} · 체력 {Mathf.RoundToInt(r.S.HeroHp)} · 울타리 {Mathf.RoundToInt(r.S.BarricadeHp)} · 양털 {r.S.Coin} · 기술 {r.S.RunSkills.Count} · " +
            "칸 " + string.Join(",", r.S.Board.Slots.Select(m => m == null ? "-" : m.UnitKey.Substring(0, 5) + "*" + m.Star));

        /// <summary>런 이어 하기 — 하루가 끝난 뒤 앱을 다시 켠 것처럼 로비로 가서 '이어하기'를 누르면 같은 상태로 돌아오는지.</summary>
        IEnumerator ResumeCheck(string tag)
        {
            var g = GameRoot.I.Current as InGameScreen;
            var before = RunSig(g.RC);
            int logs = g.RC.Log.Cards.Count;
            Expect(RunSave.Exists, "하루가 끝나면 런 저장 파일이 생김");
            GameRoot.I.ShowLobby();
            yield return Wait(0.8f);
            Shot(tag + "_resume_offer");
            yield return Settle();
            yield return Tap("이어하기");
            yield return Wait(1f);
            var g2 = GameRoot.I.Current as InGameScreen;
            Expect(g2 != null, "이어하기 → 인게임");
            if (g2 == null) yield break;
            Shot(tag + "_resumed");
            yield return Settle();
            var after = RunSig(g2.RC);
            Expect(before == after, "이어 한 런 상태 일치 (" + after + ")");
            Expect(g2.RC.Log.Cards.Count == logs + 1, "이어 하기 로그 복원");
            Expect(g2.RC.CanNextDay, "이어 한 뒤 다음날 버튼 사용 가능");
        }

        IEnumerator SaveReload()
        {
            var before = JsonUtility.ToJson(Outgame.P);
            Outgame.Load();
            var after = JsonUtility.ToJson(Outgame.P);
            Expect(before == after, "저장 → 다시 읽기 일치");
            yield return null;
        }
    }
}
