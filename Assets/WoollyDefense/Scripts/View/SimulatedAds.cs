using System;
using System.Collections;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.UI;

namespace WoollyDefense.View
{
    /// <summary>
    /// 광고 SDK 없이 돌리는 가짜 광고 (에디터 · PC · 프로토타입 빌드).
    /// 보상형: 화면 전체를 덮고 몇 초 카운트다운 → '보상 받기' (중간에 닫으면 보상 없음).
    /// 배너: 직접 그리지 않음 — GameRoot 가 상단에 '배너 자리'를 그린다.
    /// 실제 SDK(AdMob 등)를 붙일 때는 IAdProvider 를 구현해 GameRoot.Awake 에서 Ads.Provider 에 넣으면 된다.
    /// </summary>
    public sealed class SimulatedAdProvider : IAdProvider
    {
        public float Seconds = 2.5f;

        public bool DrawsBanner => false;
        public float BannerHeightPx => 0f;
        public void SetBanner(bool visible) { }

        public void ShowRewarded(string placementKey, Action<AdResult> done)
        {
            if (Seconds <= 0f || GameRoot.I == null) { done?.Invoke(AdResult.Rewarded); return; }
            var root = UIK.Node("SimulatedAd", GameRoot.I.AdLayer);
            root.Fill();
            var bg = UIK.Box(root, new Color(0.04f, 0.04f, 0.07f, 1f), 0f, "Bg");
            bg.rectTransform.Fill();
            bg.raycastTarget = true;

            var chip = UIK.Panel(root, Pal.Gold, Pal.Outline, 6f, 1.5f, "AdChip");
            ((RectTransform)chip.transform.parent).AtCenter(0f, 150f, 52f, 24f);
            UIK.Label(chip.transform, "AD", 13, Pal.Ink).rectTransform.Fill();
            var title = UIK.Label(root, "광고 (시뮬레이션)", 18, Color.white);
            title.rectTransform.AtCenter(0f, 110f, 300f, 28f);
            var place = UIK.Label(root, DB.Text(placementKey + "_Name", placementKey) + " 보상", 13, new Color(1f, 1f, 1f, 0.7f));
            place.rectTransform.AtCenter(0f, 82f, 300f, 20f);
            var count = UIK.Label(root, "", 44, Pal.Gold);
            count.rectTransform.AtCenter(0f, 10f, 200f, 60f);
            var note = UIK.Label(root, "실제 빌드에서는 광고 SDK가 이 자리를 맡습니다", 10, new Color(1f, 1f, 1f, 0.45f));
            note.rectTransform.AtCenter(0f, -36f, 300f, 16f);

            bool finished = false;
            void End(bool ok)
            {
                if (finished) return;
                finished = true;
                if (root != null) UnityEngine.Object.Destroy(root.gameObject);
                done?.Invoke(ok ? AdResult.Rewarded : AdResult.Closed);
            }
            var close = UIK.Button(root, "닫기", Pal.Gray, Pal.GrayDark, 12, () => End(false), 8f);
            close.Rt.name = "AdClose";
            close.Rt.anchorMin = close.Rt.anchorMax = new Vector2(1f, 1f);
            close.Rt.pivot = new Vector2(1f, 1f);
            close.Rt.anchoredPosition = new Vector2(-10f, -10f);
            close.Rt.sizeDelta = new Vector2(64f, 30f);
            var claim = UIK.Button(root, "보상 받기", Pal.Green, Pal.GreenDark, 16, () => End(true));
            claim.Rt.name = "AdClaim";
            claim.Rt.AtCenter(0f, -90f, 180f, 48f);
            claim.Rt.gameObject.SetActive(false);
            UIK.Run(Countdown(count, claim.Rt, Seconds));
        }

        static IEnumerator Countdown(UnityEngine.UI.Text label, RectTransform claim, float seconds)
        {
            float t = seconds;
            while (t > 0f && label != null)
            {
                label.text = Mathf.CeilToInt(t).ToString();
                t -= Time.unscaledDeltaTime;
                yield return null;
            }
            if (label != null) label.text = "끝!";
            if (claim != null) claim.gameObject.SetActive(true);
        }
    }
}
