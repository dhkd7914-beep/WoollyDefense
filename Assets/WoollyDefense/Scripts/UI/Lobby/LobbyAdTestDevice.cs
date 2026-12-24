using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 메뉴의 '광고 테스트 기기' 줄 — 이 기기의 AdMob 테스트 기기 ID 를 보여 주고 복사한다.
    /// 테스트 빌드와 등록된 기기에만 ID를 표시한다. 나머지는 버전 표시를 여러 번 누른 뒤 직접 복사할 수 있다.
    /// 이 동작만으로 테스트 기기 권한이 부여되거나 외부에 ID가 전송되지 않는다.
    /// Android 는 앱 서명 키마다 ID 가 달라서, Play 로 설치한 게임에서 읽은 ID 를 표에 넣어야 한다.
    /// </summary>
    public static class LobbyAdTestDevice
    {
        public const float Height = 26f;

        public static void AddVersion(Transform body)
        {
#if WOOLLY_AD_CHECK
            var check = UIK.Button(body, "광고 검사", Pal.Blue, Pal.BlueDark, 11, () =>
                LK.Confirm("광고 연동 검사", "테스트 도구에서 Test만 선택하세요.\nLive는 실제 광고를 요청합니다.\n검사 중에는 게임 보상이 지급되지 않습니다.", "검사 열기", Pal.Blue, Pal.BlueDark, () =>
                {
                    if (Ads.OpenIntegrationCheck == null) GameRoot.I.Toast("검사 모듈을 확인해 주세요");
                    else Ads.OpenIntegrationCheck();
                }), 8f);
            check.Rt.AtBottom(-104f, 14f, 60f, 36f);
#else
            if (!(Ads.Provider is IAdTestDevice device)) return;
            int taps = 0;
            float last = 0;
            var version = UIK.Node("AdDeviceVersion", body);
            version.AtBottom(-105f, 16f, 60f, 30f);
            LK.Txt(version, "v" + Application.version, 10f, LK.BrownSoft).rectTransform.Fill();
            UIK.Hit(version, () =>
            {
                float now = Time.unscaledTime;
                if (now - last > 1.5f) taps = 0;
                last = now;
                if (++taps < 5) return;
                taps = 0;
                string id = device.ThisDeviceTestId;
                if (string.IsNullOrEmpty(id)) { GameRoot.I.Toast("테스트 기기 ID를 읽지 못했습니다"); return; }
                LK.Confirm("광고 테스트 기기", Ads.IsTestDevice(id) ? "테스트 기기로 등록되어 있습니다.\n기기 ID를 복사할까요?" :
                    "이 기기의 테스트 ID를 복사할까요?\n복사만으로 등록되지는 않습니다.", "복사", Pal.Blue, Pal.BlueDark, () =>
                {
                    GUIUtility.systemCopyBuffer = id;
                    GameRoot.I.Toast("테스트 기기 ID를 복사했습니다");
                });
            });
#endif
        }

        public static bool Visible(out IAdTestDevice device)
        {
            device = Ads.Provider as IAdTestDevice;
            if (device == null) return false;
            return Ads.TestUnits || Ads.IsTestDevice(device.ThisDeviceTestId);
        }

        /// <summary>메뉴 본문 y 위치에 두 줄 (높이 26) + 복사 버튼. 보일 조건이 아니면 아무것도 만들지 않고 false.</summary>
        public static bool Build(Transform body, float y)
        {
            if (!Visible(out var device)) return false;
            string id = device.ThisDeviceTestId;
            bool registered = Ads.IsTestDevice(id);

            var head = LK.Txt(body, registered ? "광고 테스트 기기 · 등록됨" : "광고 테스트 기기 · 등록 안 됨", 10,
                              registered ? LK.GreenText : LK.BrownSoft, TextAnchor.MiddleLeft);
            head.rectTransform.TopBand(y, 13f, 16f, 72f);
            var idText = LK.Txt(body, string.IsNullOrEmpty(id) ? "ID 를 읽지 못했습니다" : id, 10, LK.Brown, TextAnchor.MiddleLeft);
            idText.rectTransform.TopBand(y + 13f, 13f, 16f, 72f);

            if (!string.IsNullOrEmpty(id))
            {
                var copy = UIK.Button(body, "복사", Pal.Blue, Pal.BlueDark, 11, () =>
                {
                    GUIUtility.systemCopyBuffer = id;
                    GameRoot.I.Toast("테스트 기기 ID 를 복사했습니다");
                }, 8f);
                copy.Rt.AtTop(106f, y + 1f, 52f, 24f);
            }
            return true;
        }
    }
}
