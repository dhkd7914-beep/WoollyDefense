using System;
using UnityEngine;
using WoollyDefense.Meta;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    /// <summary>설정 줄 3개 (배경음 · 효과음 · 진동) — 로비 메뉴와 인게임 일시 정지에서 같이 쓴다 (UI 기획서 p.14 · p.25).</summary>
    public static class SettingsRows
    {
        public const float RowH = 34f;

        /// <summary>parent 위쪽 top(dp)부터 3줄을 만든다. 다 쓴 높이를 돌려준다.</summary>
        public static float Build(RectTransform parent, float top, float width, Color ink)
        {
            Row(parent, top, width, ink, "배경음", () => !Outgame.P.BgmOff, on => Outgame.P.BgmOff = !on, "SettingBgm");
            Row(parent, top + RowH, width, ink, "효과음", () => !Outgame.P.SfxOff, on => Outgame.P.SfxOff = !on, "SettingSfx");
            Row(parent, top + RowH * 2, width, ink, "진동", () => !Outgame.P.VibrationOff, on => Outgame.P.VibrationOff = !on, "SettingVibration");
            Row(parent, top + RowH * 3, width, ink, "전투 연출 줄이기", () => Outgame.P.ReduceBattleEffects, on => Outgame.P.ReduceBattleEffects = on, "ReduceBattleEffects");
            return RowH * 4;
        }

        static void Row(RectTransform parent, float y, float width, Color ink, string label, Func<bool> get, Action<bool> set, string name)
        {
            var row = UIK.Node(name, parent);
            row.AtTop(0f, y, width, RowH - 4f);
            var t = UIK.Label(row, label, 13, ink, TextAnchor.MiddleLeft, false);
            t.rectTransform.Fill(8f, 0f, 90f, 0f);
            UIButton btn = null;
            void Refresh()
            {
                bool on = get();
                btn.SetColors(on ? Pal.Green : Pal.Gray, on ? Pal.GreenDark : Pal.GrayDark);
                btn.SetText(on ? "켜짐" : "꺼짐");
            }
            btn = UIK.Button(row, "켜짐", Pal.Green, Pal.GreenDark, 13, () =>
            {
                set(!get());
                Outgame.Save();
                Sound.ApplySettings();
                if (name == "SettingVibration") Haptics.Medium();
                Refresh();
            }, 9f);
            btn.Rt.name = name + "Toggle";
            var r = btn.Rt;
            r.anchorMin = r.anchorMax = new Vector2(1f, 0.5f);
            r.pivot = new Vector2(1f, 0.5f);
            r.anchoredPosition = new Vector2(-6f, 0f);
            r.sizeDelta = new Vector2(76f, RowH - 6f);
            Refresh();
        }
    }
}
