using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.View;
using LK = WoollyDefense.UI.LobbyKit;

namespace WoollyDefense.UI
{
    /// <summary>
    /// 메뉴의 '광고 테스트 기기' 줄 — 이 기기의 AdMob 테스트 기기 ID 를 보여 주고 복사한다.
    /// 기기 빌드(AdMob 연결부)에서, 테스트 광고 모드(GameRule AdMobTestMode = 1)이거나 이 기기가 이미
    /// 등록(GameRule AdMobTestDeviceIds)돼 있을 때만 보인다 — 실제 광고로 출시한 뒤 일반 사용자에게는 안 보임.
    /// Android 는 앱 서명 키마다 ID 가 달라서, Play 로 설치한 게임에서 읽은 ID 를 표에 넣어야 한다.
    /// </summary>
    public static class LobbyAdTestDevice
    {
        public const float Height = 26f;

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
