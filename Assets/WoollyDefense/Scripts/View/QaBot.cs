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
#if WOOLLY_STORE
        // 스토어 빌드에서는 켤 수 없다 (광고 없이 보상 · 프로필 초기화 · 재화 · 스테이지 치트가 들어 있음)
        public static bool Requested => false;
#else
        public static bool Requested => System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-qa") >= 0;
#endif

        // ------------------------------------------------------------------ 개발자 저장 보호
        // PC QA 빌드는 에디터와 같은 저장 폴더(LocalLow/WKH/Woolly Defense)를 쓰는데, QA 는 프로필을 초기화하고 치트로 재화 · 스테이지를 바꾼다.
        // 이어 하기(ResumeCheck) · 저장 → 다시 읽기(SaveReload) 확인은 실제 저장 파일이 있어야 의미가 있어서 저장을 끄지 않고,
        // 실행 전에 저장 파일을 옆 폴더(qa_save_backup)로 복사해 두었다가 끝날 때(정상 종료 · 창 닫기) 되돌린 뒤 저장을 끈다.
        // 강제 종료로 되돌리지 못하면 백업 폴더가 남고, 다음 QA 실행은 그 백업(= QA 전 원본)을 덮어쓰지 않고 끝날 때 그것으로 되돌린다.
        static readonly string[] SaveFiles = { "woolly_profile.json", "woolly_run.json" };
        static string SaveBackupDir => Path.Combine(Application.persistentDataPath, "qa_save_backup");
        static bool _savesBackedUp;
        static string _backupNote;
#if UNITY_EDITOR
        static bool _saveWas = true;
#endif

        /// <summary>저장 파일과 안전 저장의 .bak · .tmp.</summary>
        static IEnumerable<string> SaveFamily()
        {
            foreach (var name in SaveFiles)
            {
                var p = Path.Combine(Application.persistentDataPath, name);
                yield return p;
                yield return p + ".bak";
                yield return p + ".tmp";
            }
        }

        /// <summary>GameRoot 가 프로필을 읽고 쓰기 전(씬 로드 전)에 저장 파일을 백업한다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void BackupSaves()
        {
            _savesBackedUp = false;
            _backupNote = null;
            if (!Requested) return;
#if UNITY_EDITOR
            _saveWas = Outgame.SaveEnabled;
#endif
            var dir = SaveBackupDir;
            try
            {
                if (Directory.Exists(dir))
                {
                    _savesBackedUp = true;
                    _backupNote = "지난 QA 실행이 되돌리지 못한 저장 백업이 남아 있어 덮어쓰지 않음 — 이번 실행이 끝날 때 이것으로 되돌림: " + dir;
                }
                else
                {
                    Directory.CreateDirectory(dir);
                    int n = 0;
                    foreach (var f in SaveFamily())
                        if (File.Exists(f)) { File.Copy(f, Path.Combine(dir, Path.GetFileName(f)), true); n++; }
                    File.WriteAllText(Path.Combine(dir, "README.txt"),
                        "QA 봇 실행 전 저장 파일 백업. QA 가 끝나면 자동으로 되돌리고 이 폴더를 지운다.\n" +
                        "이 폴더가 남아 있으면 QA 가 중간에 꺼진 것 — 다음 QA 실행이 끝날 때 되돌리거나, 안의 json 을 한 단계 위 폴더로 직접 옮기면 된다.\n",
                        new UTF8Encoding(true));
                    _savesBackedUp = true;
                    _backupNote = $"저장 파일 {n}개 백업 → {dir}";
                }
            }
            catch (System.Exception e)
            {
                // 백업을 못 하면 개발자 저장을 지키려고 저장을 끈다 (이어 하기 · 저장 다시 읽기 확인은 이슈로 남는다)
                Outgame.SaveEnabled = false;
                _backupNote = "저장 백업 실패 — 이번 QA 는 저장을 끄고 진행: " + e.Message;
            }
            Debug.Log("[QA] " + _backupNote);
        }

        /// <summary>QA 전 저장 파일로 되돌리고, 이 실행에서는 더 저장하지 않는다 (종료 · 일시 정지 때 저장이 되돌린 파일을 덮지 않게). 여러 번 불러도 한 번만.</summary>
        void RestoreSaves()
        {
            if (!_savesBackedUp) return;
            _savesBackedUp = false;
            Outgame.SaveEnabled = false;
            var dir = SaveBackupDir;
            try
            {
                foreach (var f in SaveFamily())
                {
                    var src = Path.Combine(dir, Path.GetFileName(f));
                    if (File.Exists(src)) File.Copy(src, f, true);
                    else if (File.Exists(f)) File.Delete(f);   // QA 전에는 없던 파일 (QA 가 만든 런 저장 등)
                }
                Directory.Delete(dir, true);
                Log("QA 전 저장 파일로 되돌림");
            }
            catch (System.Exception e) { Issue($"저장 되돌리기 실패 — {dir} 안의 json 을 한 단계 위 폴더로 직접 옮기세요: {e.Message}"); }
        }

        void OnApplicationQuit() => RestoreSaves();

#if UNITY_EDITOR
        // 에디터는 Domain Reload 를 끄고 쓰므로, 끈 저장을 플레이가 끝날 때 원래대로
        void OnDestroy() => Outgame.SaveEnabled = _saveWas;
#endif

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

        /// <summary>로비 팝업이 baseline 개보다 많아질 때까지 (결과 · 보상 팝업이 한 박자 늦게 뜬다) 최대 maxWait 초 기다린다.</summary>
        IEnumerator WaitPopupAbove(int baseline, float maxWait = 1.5f)
        {
            float until = Time.unscaledTime + maxWait;
            yield return null;
            while (LobbyPopup.Opened.Count <= baseline && Time.unscaledTime < until) yield return null;
            yield return Wait(0.2f);
        }

        /// <summary>버튼(또는 글자)을 찾아 스크롤로 보이게 한 뒤 그 좌표를 탭.</summary>
        IEnumerator Tap(string text, bool contains = false, int nth = 0, bool required = true, bool bottomFirst = false, float after = 0.45f)
        {
            var rt = FindTarget(text, contains, nth, bottomFirst, out var b);
            if (rt != null && !_clearingGuides && GuideCovers(rt))
            {
                yield return ClearGuidesBefore(text);
                rt = FindTarget(text, contains, nth, bottomFirst, out b);   // 탭을 옮겼다 돌아오면 다시 그려졌을 수 있다
            }
            if (rt == null)
            {
                if (required) Issue($"버튼 못 찾음: '{text}'");
                else Log($"(선택) 버튼 없음: '{text}'");
                yield break;
            }
            yield return ScrollIntoView(rt);
            float waitUntil = Time.unscaledTime + 1.5f;
            while (b != null && b.interactable && !b.IsInteractable() && Time.unscaledTime < waitUntil) yield return null;
            if (rt == null) yield break;
            if (b != null && !b.interactable) Log($"비활성 버튼 탭: '{text}'");
            Log($"tap '{text}'");
            var hit = TapAt(CenterOf(rt), b != null ? b.gameObject : null, text);
            if (b == null && hit == null) Issue($"'{text}' 를 눌러도 반응하는 대상이 없음");
            yield return Wait(after);
            if (GameRoot.I.IsLoading)
                yield return new WaitUntil(() => !GameRoot.I.IsLoading, System.TimeSpan.FromSeconds(30),
                    () => Issue("화면 전환 시간 초과"));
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
            int shown = 0;
            for (int i = 0; i < 12; i++)
            {
                // 로비 Tick 은 1초마다 다음 안내를 띄운다 — 1.3초 동안 아무것도 안 뜨면 끝
                // (예전 0.7초는 짧아서, 끝났다고 본 직후 다음 안내가 떠 다음 탭 · 미션 버튼을 가렸다)
                LobbyPopup open = null;
                float until = Time.realtimeSinceStartup + 1.3f;
                while (Time.realtimeSinceStartup < until && (open = LobbyPopup.Opened.LastOrDefault(p => p.IsOpen)) == null) yield return null;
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
                yield return Wait(0.3f);   // 팝업이 들어오는 연출
                if (!open.IsOpen) continue;
                string tag = shotTag != null ? $"{shotTag}_{++shown}" : null;
                if (tag != null) { Shot(tag); yield return Settle(); }
                yield return PressGuideButton(open, tag);
            }
            Issue("로비 안내 팝업이 12번 넘게 이어서 뜸");
        }

        static string LabelOf(Button b) => Plain(b.GetComponentInChildren<Text>()?.text);

        static readonly string[] GuideTitles = { "새 콘텐츠 해금", "지휘관 레벨 업!" };
        static readonly string[] TabLabels = { "상점", "영웅", "모험", "램", "특성" };   // LobbyScreen.Tab 순서
        bool _clearingGuides;

        /// <summary>지금 떠 있는 로비 안내 팝업 (새 콘텐츠 해금 · 지휘관 레벨업) 중 맨 위. 리본 제목으로 알아본다.</summary>
        static LobbyPopup OpenGuide() => LobbyPopup.Opened.LastOrDefault(p => p.IsOpen && p.Panel != null &&
            p.Panel.GetComponentsInChildren<Text>().Any(t => GuideTitles.Contains(Plain(t.text))));

        /// <summary>로비에서 t 를 누르려는데 안내 팝업이 그 위를 덮고 있는지 (안내 팝업 안의 버튼 · 안내 위에 뜬 팝업은 아님).</summary>
        static bool GuideCovers(Transform t)
        {
            if (t == null || !(GameRoot.I.Current is LobbyScreen)) return false;
            var guide = OpenGuide();
            if (guide == null || t.IsChildOf(guide.Root)) return false;
            var layer = GameRoot.I.PopupLayer;
            for (var p = t; p != null; p = p.parent)
                if (p.parent == layer) return p.GetSiblingIndex() < guide.Root.GetSiblingIndex();
            return true;   // 팝업 밖 (로비 화면 · 탭 바)
        }

        /// <summary>안내 팝업의 안내 버튼을 누른다. 새 콘텐츠 해금은 '상자 열기' → 0.5초 동안 잠겼다가 같은 버튼이
        /// 안내 버튼('확인' · '특성 보기' · '장비 보기')으로 바뀌는 2단계. shot 이 있으면 상자를 연 모습도 찍는다.</summary>
        IEnumerator PressGuideButton(LobbyPopup open, string shot)
        {
            for (int step = 0; step < 3 && open.IsOpen; step++)
            {
                var buttons = open.Body.GetComponentsInChildren<Button>().Where(b => b.isActiveAndEnabled).ToList();
                var pick = buttons.FirstOrDefault(b => LabelOf(b) == "확인") ?? buttons.LastOrDefault();
                if (pick == null) { Issue("안내 팝업에 누를 버튼이 없음"); open.Close(); yield break; }
                float until = Time.realtimeSinceStartup + 2f;
                while (pick != null && open.IsOpen && !pick.IsInteractable() && Time.realtimeSinceStartup < until) yield return null;
                if (!open.IsOpen) yield break;
                if (pick == null) continue;   // 다시 그려짐 — 버튼을 다시 찾는다
                string label = LabelOf(pick);
                if (!pick.IsInteractable()) { Issue($"안내 팝업 버튼 '{label}' 이 2초 넘게 잠겨 있음"); yield break; }
                Log($"안내 팝업 '{label}'");
                TapAt(CenterOf((RectTransform)pick.transform), pick.gameObject, label);
                yield return Wait(0.25f);
                if (label != "상자 열기") yield break;
                if (shot != null)
                {
                    yield return Wait(0.4f);   // 상자가 열리고 기능 아이콘이 나오는 연출
                    Shot(shot + "_open");
                    yield return Settle();
                }
            }
            if (open.IsOpen) Issue("안내 팝업이 안내 버튼을 눌러도 닫히지 않음");
        }

        /// <summary>로비 버튼을 누르기 전에 — 로비가 1초마다 띄우는 안내 팝업이 그 버튼을 덮고 있으면 사람처럼 안내 버튼으로 넘기고,
        /// 안내 버튼이 다른 탭으로 옮겼으면 원래 탭으로 돌아온다 (안내 팝업 자체는 DismissGuides 의 Shot 으로 확인).</summary>
        IEnumerator ClearGuidesBefore(string label)
        {
            _clearingGuides = true;
            var lobby = LobbyScreen.Current;
            var tab = lobby != null ? lobby.CurrentTab : LobbyScreen.Tab.Adventure;
            LobbyPopup guide;
            for (int i = 0; i < 6 && (guide = OpenGuide()) != null; i++)
            {
                Log($"'{label}' 을 덮은 안내 팝업을 먼저 넘김");
                yield return Wait(0.3f);   // 팝업이 들어오는 연출
                yield return PressGuideButton(guide, null);
                yield return Wait(0.2f);
            }
            if (OpenGuide() != null) Issue($"'{label}' 을 덮은 안내 팝업이 닫히지 않음");
            lobby = LobbyScreen.Current;
            if (lobby != null && GameRoot.I.Current == lobby && lobby.CurrentTab != tab)
                yield return Tap(TabLabels[(int)tab], bottomFirst: true);
            _clearingGuides = false;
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

        // ------------------------------------------------------------------ 인게임 연출 기다리기
        // 웨이브 뒤 결과 기록 카드를 읽는 동안 아래 버튼이 잠기고, 선택지 카드는 한 장씩 날아와 뒤집히며, 마지막 보스 뒤에는
        // 상자 연출 다음에 결과 창이 뜬다. 사람처럼 '누를 수 있게 될 때까지' 기다리되, 오래 걸리면 이슈로 남긴다 (실제 시간).
        const float NextDayWait = 10f, ChoiceWait = 10f, ResultWait = 12f;
        /// <summary>마지막 WaitNextDay 결과 — 켜진 '다음날' 버튼을 기다렸는지 (아니면 '눌렀는데 진행되지 않음' 판정을 하지 않는다),
        /// 기다리는 사이 다른 단계로 바뀌었는지 (그러면 누르지 않는다).</summary>
        bool _nextDayReady, _nextDayChanged;

        static RectTransform FindNamed(string goName) =>
            FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).FirstOrDefault(r => r.name == goName && r.gameObject.activeInHierarchy);

        /// <summary>인게임 아래 큰 버튼 (다음날 · 전투 시작 · 상자 열기 · 선택하기 · 편성 정리).</summary>
        static Button DayActionButton() => FindNamed("DayAction")?.GetComponent<Button>();

        /// <summary>팝업 층(GameRoot.PopupLayer) 바로 아래의 켜진 팝업 (InGamePopups.Popup 이름: Choice · Result · Defeat …).</summary>
        static Transform ActivePopup(string name)
        {
            var layer = GameRoot.I != null ? GameRoot.I.PopupLayer : null;
            if (layer == null) return null;
            for (int i = layer.childCount - 1; i >= 0; i--)
            {
                var c = layer.GetChild(i);
                if (c.name == name && c.gameObject.activeInHierarchy) return c;
            }
            return null;
        }

        /// <summary>
        /// 인게임 '다음날' — 처음에는 '눌러서 다음날로' (InGameScreen 코치 문구).
        /// 웨이브가 끝나면 결과 기록 카드를 읽는 동안(_resultReadTime · JournalBusy) 버튼이 잠겨 있으므로 켜질 때까지 기다렸다 누른다
        /// (10초 넘으면 이슈). 기다리는 사이 다른 단계(선택지 · 상자 · 결과)로 바뀌면 누르지 않고 돌아간다.
        /// </summary>
        IEnumerator TapNextDay()
        {
            yield return WaitNextDay();
            if (_nextDayChanged) yield break;
            yield return Tap("다음날", contains: true, bottomFirst: true);
        }

        /// <summary>'다음날' 버튼이 켜질 때까지 (TapNextDay 참고). 결과는 _nextDayReady · _nextDayChanged.</summary>
        IEnumerator WaitNextDay()
        {
            _nextDayReady = false;
            _nextDayChanged = false;
            var g = GameRoot.I.Current as InGameScreen;
            float t0 = Time.realtimeSinceStartup;
            yield return null;   // 못 누르고 바로 돌아가도 부르는 쪽 반복문이 한 프레임 안에서 계속 돌지 않게
            while (true)
            {
                if (g != null && (g.RC.Result != null || g.HasPresentationAction || !g.RC.CanNextDay))
                {
                    _nextDayChanged = true;
                    Log("다음날을 기다리는 사이 다른 단계로 바뀜");
                    yield break;
                }
                var b = DayActionButton();
                if (b != null && b.IsInteractable()) { _nextDayReady = true; break; }
                if (Time.realtimeSinceStartup - t0 > NextDayWait)
                {
                    Issue($"'다음날' 버튼이 {NextDayWait:0}초 안에 켜지지 않음 (day {(g != null ? g.RC.S.Day : -1)})");
                    break;
                }
                yield return null;
            }
            float waited = Time.realtimeSinceStartup - t0;
            if (waited > 0.1f) Log($"다음날 버튼이 켜지기까지 {waited:0.0}초");
        }

        /// <summary>아래 큰 버튼으로 연출 단계 넘기기 (상자 열기 · 선택하기 · 편성 정리 · 전투 시작) — 기록을 읽는 동안 잠겨 있으면 켜질 때까지 (10초 넘으면 이슈).</summary>
        IEnumerator TapDayAction(InGameScreen g)
        {
            float t0 = Time.realtimeSinceStartup;
            Button b;
            while (g.HasPresentationAction && ((b = DayActionButton()) == null || !b.IsInteractable()))
            {
                if (Time.realtimeSinceStartup - t0 > NextDayWait)
                {
                    Issue($"아래 버튼('{(b != null ? LabelOf(b) : "없음")}')이 {NextDayWait:0}초 안에 켜지지 않음 (day {g.RC.S.Day})");
                    break;
                }
                yield return null;
            }
            if (!g.HasPresentationAction) { yield return null; yield break; }
            yield return Settle();   // 막 켜진 버튼은 한 번 그려진 뒤에야 눌린다 (사람은 그 전에 누를 수 없다)
            if (!g.HasPresentationAction) yield break;
            yield return TapNamed("DayAction");
        }

        /// <summary>
        /// 선택지 창 — 기록을 읽는 동안에는 창이 늦게 뜨고, 뜬 뒤에도 카드가 한 장씩 날아와 뒤집히는 동안('한 번에 보기' RevealHand 가 있음)은
        /// 카드 글자 · '선택 확정' · '리롤'이 아직 없거나 잠겨 있다. 카드를 누를 수 있을 때까지 기다린다 (10초 넘으면 이슈).
        /// </summary>
        IEnumerator WaitChoiceReady(RunController rc)
        {
            var cp = rc.Choice;
            float t0 = Time.realtimeSinceStartup;
            yield return null;
            while (cp != null && rc.Choice == cp && !ChoiceReady())
            {
                if (Time.realtimeSinceStartup - t0 > ChoiceWait)
                {
                    Issue($"선택지 카드가 {ChoiceWait:0}초 안에 펼쳐지지 않음 ({cp.Group.Key}, day {rc.S.Day})");
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>선택지 창이 떠 있고, 펼치기 연출이 끝나('한 번에 보기'가 사라지고) 카드를 누를 수 있는지.</summary>
        static bool ChoiceReady()
        {
            var popup = ActivePopup("Choice");
            if (popup == null) return false;
            var reveal = popup.Find("RevealHand");
            if (reveal != null && reveal.gameObject.activeSelf) return false;
            for (int i = 0; i < popup.childCount; i++)
            {
                var c = popup.GetChild(i);
                if (c.name != "Card" || !c.gameObject.activeInHierarchy) continue;
                var b = c.GetComponent<Button>();
                return b != null && b.IsInteractable();
            }
            return false;
        }

        /// <summary>선택지 카드 한 장을 눌러 고르고 '선택 확정' — 카드가 다 펼쳐질 때까지 먼저 기다린다.</summary>
        IEnumerator PickCardByTap(RunController rc, int index)
        {
            yield return WaitChoiceReady(rc);
            if (rc.Choice == null) yield break;
            var c = rc.Choice.Cards[Mathf.Clamp(index, 0, rc.Choice.Cards.Count - 1)];
            yield return Tap(DB.Text(c.NameKey, c.Key), after: 0.3f);
            if (rc.Choice != null) yield return Tap("선택 확정");
        }

        /// <summary>
        /// 런 결과 창 — 마지막 보스를 잡으면 전장에 상자가 떨어져 열리는 연출 뒤에 뜨고, 버튼은 보상 줄을 읽을 시간이 지나야 켜진다.
        /// '확인'('보상 2배'도 같은 때 켜짐)을 누를 수 있을 때까지 기다린다 (12초 넘으면 이슈).
        /// </summary>
        IEnumerator WaitResultReady(string tag)
        {
            float t0 = Time.realtimeSinceStartup;
            yield return null;
            while (!ResultReady())
            {
                if (Time.realtimeSinceStartup - t0 > ResultWait)
                {
                    Issue($"{tag}: 결과 창 '확인' 버튼이 {ResultWait:0}초 안에 켜지지 않음");
                    yield break;
                }
                yield return null;
            }
            Log($"{tag}: 결과 창 준비까지 {Time.realtimeSinceStartup - t0:0.0}초");
        }

        static bool ResultReady()
        {
            var popup = ActivePopup("Result");
            if (popup == null) return false;
            foreach (var b in popup.GetComponentsInChildren<Button>())
                if (LabelOf(b) == "확인" || LabelOf(b) == "로비로 가기") return b.IsInteractable();
            return false;
        }

        IEnumerator TapNamed(string goName, float after = 0.45f)
        {
            // 전투 직후에는 아직 버튼 위치가 바뀌고, 공방 카드는 등장 연출 중 입력을 막는다.
            // 고정 시간 후 누르지 말고 실제로 누를 수 있는 첫 프레임에 한 번만 입력한다.
            if (goName == "WorkshopButton" || goName.StartsWith("ShopOffer_"))
            {
                var hits = new List<RaycastResult>();
                float elapsed = 0f;
                while (true)
                {
                    var target = FindNamed(goName);
                    var es = EventSystem.current;
                    if (target != null && es != null && target.TryGetComponent<Button>(out var button) && button.IsInteractable())
                    {
                        es.RaycastAll(new PointerEventData(es) { position = CenterOf(target) }, hits);
                        if (hits.Count > 0 && ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject) == target.gameObject)
                            break;
                    }
                    if (elapsed >= 4f) { Issue("공방 버튼 입력 대기 초과: " + goName); yield break; }
                    yield return null;
                    elapsed += Mathf.Min(Time.unscaledDeltaTime, .25f);
                }
                Log($"공방 입력 가능 #{goName} · {elapsed:0.00}초 대기");
            }
            var go = FindNamed(goName);
            if (go != null && !_clearingGuides && GuideCovers(go)) { yield return ClearGuidesBefore("#" + goName); go = FindNamed(goName); }
            if (go == null) { Issue("오브젝트 못 찾음: " + goName); yield break; }
            Log("tap #" + goName);
            TapAt(CenterOf(go), go.gameObject, goName);
            yield return Wait(after);
        }

        /// <summary>이름으로 찾아 스크롤로 화면에 꺼낸 뒤 누른다 (상점 아래쪽 상품 등).</summary>
        IEnumerator TapNamedScroll(string goName, float after = 0.45f)
        {
            var go = FindNamed(goName);
            if (go != null && !_clearingGuides && GuideCovers(go)) { yield return ClearGuidesBefore("#" + goName); go = FindNamed(goName); }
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
            if (_backupNote != null) Log(_backupNote);
            if (!_savesBackedUp)
            {
                // 백업이 없으면 (백업 실패 · BackupSaves 가 불리지 않음) 개발자 저장을 지키려고 저장을 끈다
                Outgame.SaveEnabled = false;
                Issue("저장 백업 없이 진행 — 저장을 끔 (이어 하기 · 저장 다시 읽기 확인은 실패로 나옴)");
            }
            yield return Wait(1.0f);
            Outgame.ResetProfile();
            GameRoot.I.ShowLobby();   // 지난 실행에서 남은 '이어 하기' 제안 등을 지우고 새 프로필로 다시 연다
            yield return Wait(0.8f);

            if (scenario == "lite") yield return Lite();
            else if (scenario == "late") yield return LateGame();
            else if (scenario == "fail") yield return FailFlows();
            else if (scenario == "lam") yield return LamScreens();
            else if (scenario == "relief") yield return FreeRewardFlow();
            else if (scenario == "workshop") yield return WorkshopAndRecruitment();
            else if (scenario == "feedback") yield return ReleaseFeedback();
            else if (scenario == "progression") yield return Progression();
            else if (scenario == "regions") yield return Regions();
            else
            {
                yield return LobbyTour();
                yield return PlayRun("S_01", "stage1", 99);
                yield return AfterRun();
                yield return SecondStage();
                yield return SaveReload();
            }

            RestoreSaves();   // 보고서에 되돌린 결과까지 남도록 먼저
            File.WriteAllText(Path.Combine(_dir, "qa_report.txt"),
                $"ISSUES ({_issues.Count})\n" + string.Join("\n", _issues.Distinct()) + "\n\nLOG\n" + _log, new UTF8Encoding(true));
            Debug.Log($"[QA] done, issues {_issues.Count}");
            Application.Quit(0);
        }

        IEnumerator Progression()
        {
            var game = GameRoot.I;
            Outgame.P.AccountLevel = 10;
            var ring = Outgame.AddEquip("EQ_R01_M");
            ring.Level = 47;
            Outgame.Equip(ring);
            foreach (string key in new[] { "EQ_W01_M", "EQ_W01_C", "EQ_A01_R", "EQ_A01_U", "EQ_R01_M",
                "EQ_R01_C", "EQ_N01_L", "EQ_N01_C", "EQ_N01_C" }) Outgame.AddEquip(key);
            const string sword = "10201_SwordLam";
            PlayerProfile.Set(Outgame.P.MinionLevels, sword, 29);
            Outgame.Grant(Outgame.MinionCardKey(sword), 25);
            Outgame.Grant("Gold", 3000);
            Outgame.StageSave("S_01").Cleared = true;
            Outgame.P.SelectedStage = "S_02";
            Outgame.Commit();
            game.ShowLobby();
            yield return Wait(.8f);
            yield return DismissGuides("unlock");
            yield return Tap("영웅", bottomFirst: true);
            yield return Tap("장비", required: false);
            Shot("01_inventory");
            yield return Settle();
            yield return Tap("중복 분해");
            yield return Tap("신화 1");
            Shot("02_salvage");
            yield return Settle();
            yield return Tap("분해하기");
            Shot("03_confirm");
            yield return Settle();
            yield return Tap("분해 확정", after: .9f);
            Expect(Outgame.Count("EquipScroll_Ring") == 182 && Outgame.IsEquipped(ring), "장착 반지 보호 및 중복 분해");
            Shot("04_scrolls");
            yield return Settle();
            LobbyPopup.CloseAll();
            LobbyLamPopup.Show(sword, null);
            yield return Wait(.5f);
            Shot("05_lam");
            yield return Settle();
            LobbyPopup.CloseAll();
            var run = new RunController(new RunState(DB.Stages["S_02"], Outgame.BuildLoadout(), 33));
            run.Begin();
            run.S.Day = 11;
            run.S.Coin = 400;
            run.DebugSummon(sword, 3);
            var ready = RunSave.Capture(run);
            ready.Started = true;
            game.ResumeRun(ready);
            yield return Wait(.8f);
            var screen = (InGameScreen)game.Current;
            yield return TapNamed("WorkshopButton");
            Shot("06_workshop");
            yield return Settle();
            yield return TapNamed("ShopOffer_3");
            Expect(screen.RC.S.Board.All().Any(m => m.Star == 4) && screen.RC.S.Coin == 80, "공방 4성 승급");
            yield return Wait(.8f);
            Shot("07_four_stars");
            yield return Settle();
            screen.RC.NextDay();
            yield return Wait(.6f);
            Shot("08_judge");
            yield return Settle();
        }

        IEnumerator FreeRewardFlow()
        {
            if (!Ads.FreeRewards) { Issue("무료 지급 기간이 아닙니다"); yield break; }
            var original = Ads.Provider;
            var ad = new InstantAdProvider { Result = AdResult.Unavailable };
            Ads.Provider = ad;
            try
            {
                var lobby = (LobbyScreen)GameRoot.I.Current;
                lobby.ShowRecruitment();
                yield return Wait(.7f);
                var banner = GameRoot.I.UiRoot.Find("Banner");
                Expect(Ads.BannerReserved && GameRoot.I.BannerReservePx > 0f && banner.gameObject.activeInHierarchy,
                    "무료 지급 중 상단 배너 여백 유지");
                Expect(!Ads.BannerVisible && !banner.Find("Slot").gameObject.activeInHierarchy, "배너 광고와 예시 문구 숨김");
                Shot("equipment");
                yield return Settle();
                long gems = Outgame.P.Gem;
                yield return TapNamedScroll("Pull_Normal_AD");
                yield return WaitFor("확인", 20f);
                yield return Wait(.85f);
                var result = GameRoot.I.PopupLayer.Find("GachaResult");
                var labels = result == null ? new string[0] : result.GetComponentsInChildren<Text>().Select(t => Plain(t.text)).ToArray();
                Expect(labels.Contains("무료 장비 상자") && labels.Contains("다시 무료 뽑기"), "무료 장비 뽑기 결과와 재시도 안내");
                Expect(Outgame.P.Gem == gems && Outgame.DailyCount("Normal_AD") == 1, "장비 무료 뽑기 1회");
                Shot("equipment_result");
                yield return Settle();
                yield return Tap("확인");
                yield return TapNamedScroll("Buy_SP_G_AdSmall");
                yield return TapNamedScroll("Buy_SP_G_AdBig");
                yield return Wait(.7f);
                Expect(Outgame.P.Gem == gems + 1800, "무료 보석 두 상품");
                Expect(Ads.CooldownLeft("AD_GemBig") > 0 && Outgame.DailyCount("SP_G_AdSmall") == 1, "보석 주머니 대기 · 한 줌 매진");
                Shot("gems");
                yield return Settle();
                yield return TapNamedScroll("Buy_SP_S_AdStamina");
                Expect(Outgame.DailyCount("SP_S_AdStamina") == 1, "무료 스태미나");
                yield return Settle();
                lobby.ShowTab(LobbyScreen.Tab.Adventure);
                yield return Wait(.65f);
                LobbyPopup.CloseAll();
                LobbyMissionPopup.Show(Outgame.Daily);
                yield return Wait(.65f);
                yield return Wait(.7f);
                Expect(Outgame.DailyCount("C:WatchAd") == 4, "기존 광고 미션 집계");
                Shot("missions");
                yield return Settle();
                LobbyPopup.CloseAll();
                LuckyWheel.SpinFree();
                LuckyWheel.ClaimPending();
                LobbyWheelPopup.Show();
                yield return Wait(.7f);
                Shot("wheel");
                yield return Settle();
                yield return TapNamed("WheelSpin");
                Expect(LuckyWheel.AdLeft == 4 && LuckyWheel.FreeLeft() == 0, "추가 회전만 1회 차감");
                Expect(ad.Shown == 0 && !Ads.Busy, "광고 창 및 SDK 호출 없음");
                yield return Wait(4f);
            }
            finally { Ads.Provider = original; }
        }

        IEnumerator WorkshopAndRecruitment()
        {
            var root = GameRoot.I;
            var hero = Outgame.CurrentHero;
            Outgame.Grant(Outgame.HeroShardKey(hero.Key), 20);
            Outgame.Grant(Outgame.NormalKey, 6);
            Outgame.Grant(Outgame.PremiumKey, 4);
            Outgame.Grant("Gem", 900);
            Outgame.Commit();
            var lobby = (LobbyScreen)root.Current;
            lobby.ShowTab(LobbyScreen.Tab.Hero);
            yield return Wait(1.6f);
            var transcend = FindNamed("HeroTranscend");
            if (transcend == null) { Issue("초월 버튼 없음"); yield break; }
            yield return ScrollIntoView(transcend);
            Shot("01_hero");
            yield return Settle();
            yield return TapNamed("HeroTranscend", .8f);
            Expect(hero.Level == 1 && hero.Awaken == 1, "레벨 1 초월");
            Shot("02_transcend");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            lobby.ShowRecruitment();
            yield return Wait(.65f);
            Shot("03_recruit");
            yield return Settle();
            LobbyShopPage.ShowRates(Outgame.RecruitGroup);
            yield return Wait(.5f);
            Shot("04_rates");
            yield return Settle();
            yield return Tap("닫기");
            yield return TapNamedScroll("Pull_Lam_10");
            yield return WaitFor("확인", 20f);
            yield return Wait(.55f);
            Shot("05_results");
            yield return Settle();
            Expect(Outgame.P.Heroes.Count(h => h.Unlocked) >= 2, "첫 10회 영웅 합류");
            yield return Tap("확인");
            var equipment = FindNamed("Box_Equip_Premium");
            if (equipment == null) { Issue("장비 상자 없음"); yield break; }
            yield return ScrollIntoView(equipment);
            Shot("06_equipment");
            yield return Settle();
            long gem = Outgame.P.Gem;
            yield return TapNamedScroll("Pull_Premium_10");
            yield return WaitFor("확인", 20f);
            Expect(Outgame.EquipmentKeys == 0 && Outgame.P.Gem == gem, "장비 열쇠 합산");
            yield return Tap("확인");
            var initial = new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), 1009) { Day = 5, Coin = 125, BarricadeHp = 0 };
            var save = RunSave.Capture(new RunController(initial), RunSaveMode.BattleStart);
            save.LogDay = initial.Day;
            save.Started = true;
            root.ResumeRun(save);
            var rc = ((InGameScreen)root.Current).RC;
            yield return Wait(.65f);
            Shot("07_prepare");
            yield return Settle();
            yield return TapNamed("WorkshopButton", .65f);
            Shot("08_workshop");
            yield return Settle();
            yield return TapNamed("ShopOffer_0", .7f);
            Shot("09_repaired");
            yield return Settle();
            Expect(rc.S.Coin == 85 && Mathf.Approximately(rc.S.BarricadeHp, rc.S.BarricadeMax * .5f), "무너진 울타리 복구");
            yield return TapNamed("DayAction");
            Expect(rc.Battle != null, "구매 뒤 전투 시작");
        }

        IEnumerator ReleaseFeedback()
        {
            Shot("01_lobby");
            yield return Settle();
            yield return TapNamed("Mailbox");
            Shot("02_mail");
            yield return Settle();
            yield return Tap("받고 모집하러 가기");
            Expect(Outgame.P.WelcomeClaimed && Outgame.P.Gem == 2100, "우편 1,800 보석");
            Shot("03_shop");
            yield return Settle();
            var group = FindNamed("Box_Lam_Box");
            var ten = group == null ? null : group.GetComponentsInChildren<Button>().FirstOrDefault(b => LabelOf(b) == "10회");
            if (ten == null) { Issue("수비대 10회 모집 버튼을 찾을 수 없음"); yield break; }
            TapAt(CenterOf((RectTransform)ten.transform), ten.gameObject, "수비대 10회 모집");
            yield return WaitFor("확인", 12f);
            yield return Wait(.6f);
            Shot("04_heroes");
            yield return Settle();
            Expect(Outgame.P.Heroes.Count(h => h.Unlocked) >= 2, "신규 영웅 합류");
            yield return Tap("확인");
            LobbyPopup.CloseAll();

            // 체력이 낮은 채 마지막 날에 도달한 상황부터 정산, 로비 복귀까지 확인한다.
            var s = new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), 1007);
            var init = new RunController(s);
            init.Begin();
            s.Day = 10;
            s.Kills = 123;
            s.KillExp = 90;
            s.BarricadeHp = 0;
            s.HeroHp = 12;
            var save = RunSave.Capture(init, RunSaveMode.BattleStart);
            save.Started = true;
            GameRoot.I.ResumeRun(save);
            var g = (InGameScreen)GameRoot.I.Current;
            var rc = g.RC;
            g.SetSpeed(_speed);
            rc.ConfirmBattleStart();
            yield return WaitFor(Ads.FreeRewards ? "무료 이어하기" : "광고 보고 이어하기", 35f);
            yield return Wait(.7f);
            if (Ads.FreeRewards)
                Expect(!Ads.BannerVisible && Ads.BannerReserved && GameRoot.I.BannerReservePx > 0f, "전투 배너 여백 유지");
            Shot("05_continue");
            yield return Settle();
            var stopped = rc.Battle;
            yield return Tap(Ads.FreeRewards ? "무료 이어하기" : "광고 보고 이어하기", after: .15f);
            Expect(rc.S.ReviveUsed && stopped == rc.Battle, "같은 전투 이어하기");
            yield return WaitFor("로비로 가기", 35f);
            yield return Wait(.8f);
            Shot("06_loss");
            yield return Settle();
            if (Outgame.ChestReady(s.Stage)) yield return Tap("생존 상자 모두 받기");
            if (g.Settlement != null && Outgame.CanDoubleRunRewards(g.Settlement)) yield return TapNamed("DoubleReward");
            Shot("07_rewards");
            yield return Settle();
            yield return Tap("로비로 가기");
            yield return Wait(1.2f);
            Expect(GameRoot.I.Current is LobbyScreen, "패배 후 로비 복귀");
            foreach (var tab in new[] { LobbyScreen.Tab.Hero, LobbyScreen.Tab.Minion })
            {
                LobbyPopup.CloseAll();
                var next = new RunController(new RunState(DB.Stages["S_01"], Outgame.BuildLoadout(), 33));
                next.Begin();
                next.S.Day = 3;
                var ready = RunSave.Capture(next);
                ready.Started = true;
                GameRoot.I.ResumeRun(ready);
                var game = (InGameScreen)GameRoot.I.Current;
                if (tab == LobbyScreen.Tab.Hero)
                {
                    game.RC.NextDay();
                    yield return Wait(1.2f);
                    Shot("08_judge");
                    yield return Settle();
                    yield return Wait(2.4f);
                    Expect(game.RC.Shop != null || game.RC.Scene != null, "4일차 방문");
                    if (game.RC.Shop != null) game.RC.SkipShop();
                    else game.RC.CloseScene();
                    Expect(game.RC.Battle == null && !game.RC.AwaitingBattleStart, "방문 뒤 전투 생략");
                }
                game.RC.GiveUp();
                yield return WaitResultReady("바로가기");
                yield return Tap(tab == LobbyScreen.Tab.Hero ? "영웅 강화" : "램 편성");
                yield return Wait(1.2f);
                Expect(GameRoot.I.Current is LobbyScreen screen && screen.CurrentTab == tab, "바로가기 " + tab);
                Shot("09_" + tab);
                yield return Settle();
            }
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

        // QA 프로필은 목표 지역 직전까지만 클리어한 상태로 준비한다.
        static void PrepareStage(string key)
        {
            foreach (var stage in DB.StageList)
            {
                if (stage.Key == key) break;
                var save = Outgame.StageSave(stage.Key);
                save.Cleared = true;
                save.ClearCount = Mathf.Max(1, save.ClearCount);
                save.BestDay = stage.TotalDays;
            }
            Outgame.P.SelectedStage = key;
        }

        /// <summary>실패 흐름 — 공격력을 0 으로 만들어 시간 초과 · 중간 보스 놓침(큰 피해 + 보상 지급)을 UI 로 확인.</summary>
        IEnumerator FailFlows()
        {
            PrepareStage("S_02");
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
            bool shotTimeout = false, fought = false;
            while (Time.realtimeSinceStartup - t0 < 120f)
            {
                if (g.HasPresentationAction) { yield return TapDayAction(g); continue; }
                if (rc.Choice != null) { yield return PickCardByTap(rc, 0); continue; }
                if (rc.Battle != null) fought = true;
                if (rc.Battle != null && rc.Battle.Ended && !shotTimeout) { shotTimeout = true; Shot("fail_timeover_hud"); yield return Settle(); }
                if (rc.CanNextDay)
                {
                    if (fought) break;
                    yield return TapNextDay();   // 첫 '다음날'이 안 눌렸으면 다시 (1일차를 시작해야 시간 초과를 볼 수 있다)
                    continue;
                }
                yield return null;
            }
            Shot("fail_timeout_log");
            yield return Settle();
            Expect(rc.LastOutcome == WoollyDefense.Battle.BattleOutcome.Timeout && rc.Log.Cards.Any(c => c.Text != null && c.Text.Contains("시간 초과")), "시간 초과 로그 카드");
            // 7일차 중간 보스로 건너뛰기
            rc.S.Day = 6;
            float hpBefore = rc.S.HeroHp;
            yield return TapNextDay();
            t0 = Time.realtimeSinceStartup;
            bool shotBoss = false;
            while (Time.realtimeSinceStartup - t0 < 150f && rc.Result == null)
            {
                if (!g.HasPresentationAction && rc.Choice != null && rc.Choice.Group.Key == "CG_Boss") break;
                if (g.HasPresentationAction) { yield return TapDayAction(g); continue; }
                if (rc.Choice != null) { yield return PickCardByTap(rc, 0); continue; }
                if (rc.Shop != null) { yield return Tap("지나가기"); continue; }
                if (rc.Scene != null) { yield return SceneByTap(rc, null); continue; }
                if (rc.Overflow != null) { yield return Tap("판매하기"); continue; }
                if (rc.CanNextDay)
                {
                    // 결과 기록을 읽는 동안 잠겨 있어 '다음날'이 안 눌렸으면 다시 (예전에는 여기서 그대로 멈춰 1일차에 머묾).
                    // 보스 날(7일차)이 끝났는데 상위 선택지가 없으면 더 넘기지 않는다 — 아래 Expect 가 잡는다.
                    if (rc.S.Day >= 7) break;
                    yield return TapNextDay();
                    continue;
                }
                if (!shotBoss && rc.Battle != null && rc.Battle.IsBossWave && rc.Battle.Time > 20f) { shotBoss = true; Shot("fail_boss_reaching"); yield return Settle(); }
                yield return null;
            }
            if (rc.Choice != null) yield return WaitChoiceReady(rc);   // 상위 선택지 창은 기록을 읽은 뒤 뜨고 카드가 펼쳐진다
            yield return Wait(0.3f);
            Shot("fail_boss_escaped_reward");
            yield return Settle();
            Expect(rc.Log.Cards.Any(c => c.Text.Contains("보스 이탈")), "보스 놓침 로그");
            Expect(rc.Choice != null && rc.Choice.Group.Key == "CG_Boss", "보스를 놓쳐도 상위 선택지 지급");
            Expect(FindTarget("보스 퇴각", true, 0, false, out _) != null, "보스를 놓쳤을 때 선택지 제목 = 보스 퇴각");
            Expect(rc.S.HeroHp < hpBefore, "보스 놓침 큰 피해");
        }

        /// <summary>후반 — 만렙 성장으로 그림자 숲 15일을 끝까지 (보스 2종 · 정예 · 무리 소환 · 칸 봉쇄 · 성능).</summary>
        IEnumerator LateGame()
        {
            var p = Outgame.P;
            PrepareStage("S_03");
            Outgame.AddAccountExp(100000);
            p.Gold = 1_000_000; p.Gem = 100_000; p.Stamina = 99;
            var h = Outgame.GetHero("10001_Captain");
            h.Level = 60; h.Awaken = 3; p.SharedHp = 100; p.SharedAtk = 100; p.SharedCrit = 30;
            foreach (var mt in DB.MinionTypes) PlayerProfile.Set(p.MinionLevels, mt.MinionKey, DB.LamMaxLevel(mt.MinionKey));
            foreach (var t in DB.Talents) PlayerProfile.Set(p.Talents, t.Key, t.MaxLevel);
            foreach (var key in new[] { "EQ_W01_M", "EQ_A02_M", "EQ_R02_M", "EQ_N02_M" })
            {
                var e = Outgame.AddEquip(key);
                e.Level = Outgame.Row(e).MaxLevel;
                p.Equipped[(int)Outgame.SlotOf(Outgame.Row(e))] = e.Uid;
            }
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

        /// <summary>4~10지역 화면 — 만렙 성장으로 지역마다 15일을 끝까지 (길 · 배경 · 보스 · 글자 확인용 캡처).
        /// -qaregions S_04,S_07 로 지역을 고를 수 있다 (기본 S_04 ~ S_10). -qaregiondays 2 면 2일차에 포기 (화면만 빠르게 볼 때).</summary>
        IEnumerator Regions()
        {
            var p = Outgame.P;
            Outgame.AddAccountExp(100000);
            p.Gold = 1_000_000; p.Gem = 100_000;
            var h = Outgame.GetHero("10001_Captain");
            h.Level = 60; h.Awaken = 3; p.SharedHp = 100; p.SharedAtk = 100; p.SharedCrit = 30;
            foreach (var mt in DB.MinionTypes) PlayerProfile.Set(p.MinionLevels, mt.MinionKey, DB.LamMaxLevel(mt.MinionKey));
            foreach (var t in DB.Talents) PlayerProfile.Set(p.Talents, t.Key, t.MaxLevel);
            foreach (var key in new[] { "EQ_W01_M", "EQ_A02_M", "EQ_R02_M", "EQ_N02_M" })
            {
                var e = Outgame.AddEquip(key);
                e.Level = Outgame.Row(e).MaxLevel;
                p.Equipped[(int)Outgame.SlotOf(Outgame.Row(e))] = e.Uid;
            }
            var keys = (Arg("-qaregions") ?? "S_04,S_05,S_06,S_07,S_08,S_09,S_10").Split(',');
            foreach (var key in keys)
            {
                p.Stamina = 99;
                PrepareStage(key);
                Outgame.Commit();
                GameRoot.I.ShowLobby();
                yield return Wait(0.8f);
                yield return DismissGuides();
                Shot("reg" + key.Substring(2) + "_lobby");
                yield return Settle();
                yield return TapStart();
                yield return Wait(1f);
                yield return PlayRun(key, "reg" + key.Substring(2), int.TryParse(Arg("-qaregiondays"), out var rd) ? rd : 99);
                yield return Wait(0.6f);
                yield return DismissGuides();
                LobbyPopup.CloseAll();
            }
        }

        /// <summary>v0.8 램 · 지휘관 화면 확인용 — 지휘관 레벨업 연출 · 수비대 모집 10회 결과 · 램 탭 · 미보유 / 얻은 램 정보.</summary>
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
            yield return WaitFor("확인", 20f);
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
            Expect(Outgame.P.FirstHeroTenUsed && Outgame.P.Heroes.Count(h => h.Unlocked) >= 2, "수비대 모집 10회 → 신규 영웅 합류");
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
            for (int i = 0; i < 3; i++) yield return Tap("보석 +1,000");   // 장비 10회 + 수비대 모집 10회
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
            int popupsBeforeMerge = LobbyPopup.Opened.Count;
            yield return Tap("일괄 머지", required: false);
            yield return WaitPopupAbove(popupsBeforeMerge);
            Shot("bulk_merge");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            yield return Wait(0.3f);
            LobbyPopup.CloseAll();   // 결과 팝업이 한 박자 늦게 뜨는 경우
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
            yield return TapNamedScroll("Pull_Premium_10");
            yield return WaitFor("확인", 20f);
            yield return Wait(0.3f);
            Shot("gacha_result");
            yield return Settle();
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();
            // 수비대 모집은 위치 대신 상품으로 찾는다
            int owned0 = Outgame.OwnedLamCount;
            long gemLam = Outgame.P.Gem;
            var lamBox = FindObjectsByType<RectTransform>(FindObjectsInactive.Exclude).FirstOrDefault(r => r.name == "Box_Lam_Box");
            if (lamBox != null) yield return ScrollIntoView(lamBox); else Issue("상점에 수비대 모집 상자가 없음");
            Shot("lam_box");
            yield return Settle();
            yield return TapNamedScroll("Pull_Lam_10");
            yield return WaitFor("확인", 20f);
            yield return Wait(0.3f);
            Shot("lam_gacha_result");
            yield return Settle();
            var lamTen = DB.GachaProducts.Single(p => p.Key == "Lam_10");
            Expect(Outgame.OwnedLamCount >= owned0 && Outgame.P.Gem == gemLam - lamTen.CostValue,
                $"수비대 모집 10회 — 보석 {lamTen.CostValue:N0} 사용 · 결과 반영");
            yield return Tap("확인", required: false);
            LobbyPopup.CloseAll();

            // 광고 보석 (v0.6 BM) — 가짜 광고 화면을 실제로 띄워 끝까지 보고 보상 받기
            var keepAds = Ads.Provider;
            Ads.Provider = new SimulatedAdProvider { Seconds = 1f };
            var adSmall = DB.ShopProducts.FirstOrDefault(p => p.Key == "SP_G_AdSmall");
            long gemBefore = Outgame.P.Gem;
            yield return TapNamedScroll("Buy_SP_G_AdSmall");
            yield return Wait(0.3f);
            if (!Ads.FreeRewards)
            {
                Shot("ad_simulated");
                yield return Wait(1.3f);
                yield return TapNamed("AdClaim");
            }
            Expect(adSmall != null && Outgame.P.Gem == gemBefore + adSmall.RewardValue, "보석 한 줌 지급");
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
            int popupsBeforeClaim = LobbyPopup.Opened.Count;
            yield return TapNamed("MissionClaimAll");
            Expect(Outgame.MissionClaimed(DB.Missions.First(m => m.Key == "MS_D_Login")) && Outgame.P.Gem > gemM, "미션 — 출석 보상 받기");
            // 보상 팝업이 미션 창 위에 뜬다 — 닫고 나서 업적 탭으로
            yield return WaitPopupAbove(popupsBeforeClaim);
            if (LobbyPopup.Opened.Count > popupsBeforeClaim) { LobbyPopup.Top?.Back(); yield return Wait(0.3f); }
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
            bool didResume = false, didWorkshop = false;
            bool didSpeed = false, didPause = false, didInfo = false, didAcq = false, didStat = false, didReplace = false, didReroll = false;
            int choices = 0, shops = 0, revives = 0, overflows = 0, guard = 0, shopTries = 0;
            float t0 = Time.realtimeSinceStartup;
            float frameSum = 0f, worstFrame = 0f; int frames = 0, lastBossDay = 0, sceneShots = 0;
            while (g.RC.Result == null && Time.realtimeSinceStartup - t0 < 900f && guard++ < 100000)
            {
                var rc = g.RC;
                if (g.HasPresentationAction) { yield return TapDayAction(g); continue; }
                if (rc.AwaitingRevive)
                {
                    yield return Wait(0.6f);
                    Shot(tag + "_defeat");
                    yield return Settle();
                    if (revives++ == 0) yield return Tap(Ads.FreeRewards ? "무료 이어하기" : "광고 보고 이어하기", contains: true);
                    else yield return Tap("모험 끝내고 보상 보기");
                    continue;
                }
                if (rc.Phase == RunPhase.Judging) { yield return null; continue; }
                if (rc.Choice != null)
                {
                    // 카드가 날아와 뒤집히는 연출이 끝나야 카드 · '선택 확정' · '리롤'을 누를 수 있다
                    yield return WaitChoiceReady(rc);
                    if (rc.Choice == null) continue;
                    if (choices++ < 3 || rc.Choice.Upper) { Shot(tag + "_choice_" + rc.Choice.Group.Key); yield return Settle(); }
                    if (!didReroll && rc.CanReroll)
                    {
                        didReroll = true;
                        var before = string.Join(",", rc.Choice.Cards.Select(c => c.Key));
                        yield return Tap("리롤", contains: true);
                        Log("reroll " + before + " → " + string.Join(",", rc.Choice.Cards.Select(c => c.Key)));
                        yield return WaitChoiceReady(rc);   // 리롤하면 카드를 다시 나눠 준다
                        if (rc.Choice == null) continue;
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
                    var shop = rc.Shop;
                    var o = shop.Offers.FirstOrDefault(x => rc.CanBuy(x) && !x.PayWithHp);
                    if (o != null && shopTries < 3)
                    {
                        int coin = rc.S.Coin;
                        string label = g.ShopBenefit(o);
                        // 상인 버튼은 0.26초 동안 눌리지 않고 떠오른다 — 못 찾으면 몇 번만 다시 (3번째도 못 찾으면 아래에서 이슈 + 지나가기)
                        yield return Tap(label, required: false);
                        if (rc.Shop == shop && rc.S.Coin == coin) { shopTries++; continue; }
                        Expect(rc.S.Coin == coin - o.Price || rc.Shop == null, "상인 구매로 양털 차감");
                    }
                    else
                    {
                        if (o != null && shopTries == 3) Issue($"상인 버튼을 눌러도 사지 못해 지나감: '{DB.Text(o.Effect?.ChipTextKey, o.Row.EffectKey)}'");
                        yield return Tap("지나가기", required: shopTries >= 6);
                        if (rc.Shop == shop && shopTries >= 8)
                        {
                            Issue("상인 창을 버튼으로 닫지 못해 직접 넘김");
                            rc.SkipShop();
                        }
                        else if (rc.Shop == shop) { shopTries++; continue; }   // '지나가기'도 떠오르는 중 — 다시
                    }
                    shopTries = 0;
                    continue;
                }
                if (rc.Scene != null) { yield return SceneByTap(rc, sceneShots++ < 6 ? tag : null); continue; }
                if (rc.Phase == RunPhase.Battle && rc.Battle != null)
                {
                    var w = rc.Battle;
                    if (w.Time > 1f) { frameSum += Time.unscaledDeltaTime; frames++; worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime); }
                    bool reg = tag.StartsWith("reg");
                    if (reg && rc.S.Day == 1 && w.Time > 6f && w.Time < 6.2f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_battle_d1"); yield return Settle(); }
                    if ((tag == "stage3" || reg) && lastBossDay != rc.S.Day && w.IsBossWave && w.Time > 12f && w.Time < 12.2f + Time.unscaledDeltaTime * _speed) { lastBossDay = rc.S.Day; Shot(tag + "_bossfight_d" + rc.S.Day); yield return Settle(); }
                    if ((tag == "stage3" || reg) && (rc.S.Day == 5 || rc.S.Day == 9) && w.Time > 14f && w.Time < 14.2f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_battle_d" + rc.S.Day); yield return Settle(); }
                    // 캡처나 팝업을 기다리다 전투가 끝날 수 있다. 한 번 조작할 때마다 현재 화면을 다시 확인한다.
                    if (rc.Phase != RunPhase.Battle || rc.Battle != w || rc.HasPrompt || rc.AwaitingRevive) continue;
                    if (!didSpeed && w.Time > 1f)
                    {
                        didSpeed = true;
                        g.SetSpeed(1f);
                        yield return TapNamed("SpeedButton");
                        Expect(rc.S.Loadout.SpeedUnlocked ? g.Speed > 1.5f : g.Speed < 1.5f, "배속 버튼 (계정 Lv 기준 잠금 · 해금)");
                        g.SetSpeed(_speed);
                        continue;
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
                        continue;
                    }
                    if (!didInfo && rc.S.Day >= 2 && w.Time > 5f && rc.S.Board.Count > 0)
                    {
                        didInfo = true;
                        int slot = rc.S.Board.Order.First(i => rc.S.Board.Slots[i] != null);
                        yield return HoldWorld(rc.S.Map.Slots[slot], 0.7f, tag + "_minion_info");
                        continue;
                    }
                    if (!didAcq && rc.S.Day >= 3 && w.Time > 6f)
                    {
                        didAcq = true;
                        yield return TapNamed("AcquiredButton");
                        Shot(tag + "_acquired");
                        yield return Settle();
                        yield return Tap("닫기");
                        continue;
                    }
                    if (!didStat && rc.S.Day >= 3 && w.Time > 9f)
                    {
                        didStat = true;
                        yield return TapNamed("HpCell");
                        Shot(tag + "_stat_detail");
                        yield return Settle();
                        yield return TapNamed("Dim");
                        continue;
                    }
                    if (w.IsBossWave && w.Time > 1.5f && w.Time < 1.6f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_boss"); yield return Settle(); }
                    if (rc.S.Day == 4 && w.Time > 15f && w.Time < 15.1f + Time.unscaledDeltaTime * _speed) { Shot(tag + "_battle_d4"); yield return Settle(); }
                    yield return null;
                    continue;
                }
                if (rc.CanNextDay && !injected && tag == "stage2" && rc.S.Day == 2)
                {
                    // 칸 초과 강제: 서로 머지되지 않게 타입 · 성급을 섞어 12칸을 채운 뒤 하나 더
                    injected = true;
                    string[] keys = { "10201_SwordLam", "10102_BowLam", "20003_GunSheep", "10104_MedicLam" };
                    var order = new List<(string, int)>();
                    for (int st = 5; st >= 1; st--) foreach (var k in keys) order.Add((k, st));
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
                    rc.DebugSummon("10102_BowLam", 5);   // 4성은 이제 두 마리만으로 바로 합성된다.
                    yield return Wait(0.3f);
                    Expect(rc.Overflow != null, "두 번째 칸 초과 (판매 경로)");
                    continue;
                }
                if (!didWorkshop && rc.CanOpenWorkshop && rc.CanNextDay && rc.S.Coin >= 40)
                {
                    didWorkshop = true;
                    yield return TapNamed("WorkshopButton");
                    if (rc.Shop?.IsWorkshop == true)
                    {
                        Shot(tag + "_workshop");
                        yield return Settle();
                        int amount = rc.S.Coin, price = rc.Shop.Offers[1].Price;
                        yield return TapNamed("ShopOffer_1");
                        Expect(rc.Shop == null && rc.S.Coin == amount - price && !rc.CanOpenWorkshop, "공방 구매 1회");
                    }
                    else Issue("양털 공방이 열리지 않음");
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
                    // 결과 기록 카드를 다 읽어 '다음날'이 켜질 때까지 (예전에는 잠긴 버튼을 한 번 누르고 '진행되지 않음' 이슈를 남겼다)
                    yield return WaitNextDay();
                    if (_nextDayChanged) continue;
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
                    yield return Tap("다음날", contains: true, bottomFirst: true);   // 위 WaitNextDay 로 이미 켜진 버튼
                    yield return Wait(0.2f);
                    // 켜진 버튼을 눌렀는데도 그대로면 진짜 문제 (10초 동안 안 켜진 경우는 WaitNextDay 가 따로 이슈로 남김)
                    if (_nextDayReady && rc.Phase == RunPhase.Ready && rc.S.Day == d && rc.CanNextDay) Issue("다음날 버튼을 눌렀는데 진행되지 않음 (day " + d + ")");
                    continue;
                }
                if (g.Speed != _speed && rc.Phase == RunPhase.Battle) g.SetSpeed(_speed);
                yield return null;
            }
            if (g.RC.Result == null) { Issue($"{tag}: 런이 제한 시간 안에 끝나지 않음 (day {g.RC.S.Day}, phase {g.RC.Phase})"); yield break; }
            // 결과 창은 기록을 읽은 뒤 · 마지막 보스면 상자 연출 뒤에 뜨고, 버튼은 보상 줄을 읽을 시간 뒤에 켜진다
            yield return WaitResultReady(tag);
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
                yield return WaitResultReady(tag + " 보상 2배 뒤");   // 2배를 받으면 결과 창을 다시 그린다 (버튼도 다시 읽을 시간 뒤에)
                Shot(tag + "_result_doubled");
                yield return Settle();
            }
            yield return Tap(g.RC.Result.Victory ? "확인" : "로비로 가기");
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
                PrepareStage("S_02");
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
            if (LobbyPopup.Opened.Any(p => p.Body.Find("GrowthIcon") != null)) yield return Tap("확인");
            yield return Tap("방패 양", required: false);
            yield return Tap("출전하기", required: false);
            for (int i = 0; i < 19; i++) yield return Tap("레벨업", after: 0.2f);
            var sh = Outgame.GetHero("10002_Shield");
            if (Outgame.CanAwaken(sh)) yield return Tap($"{Outgame.NextAwaken(sh).Step}단계 초월", required: false);
            if (LobbyPopup.Opened.Any(p => p.Body.Find("GrowthIcon") != null)) yield return Tap("확인");
            Shot("hero_shield");
            yield return Settle();
            Log($"방패 양 Lv.{Outgame.GetHero("10002_Shield").Level} 초월 {Outgame.GetHero("10002_Shield").Awaken}");
            Expect(Outgame.P.SelectedHero == "10002_Shield", "방패 양 해금 · 선택");
            // 스테이지 2 선택
            yield return Tap("모험", bottomFirst: true);
            Expect(Outgame.P.SelectedStage == "S_02", "클리어 후 다음 스테이지 자동 선택");
            yield return Tap("서리 언덕", contains: true);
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
