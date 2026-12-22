using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using WoollyDefense.View;

namespace WoollyDefense.UI
{
    public partial class InGameScreen
    {
        internal bool HoldUiCues => ReadingOrPaused || _minionInfo != null;
        int _inkSession, _restoredLines;

        IEnumerator WriteJournal(Text line, bool judging, bool dark, float seconds)
        {
            int session = _inkSession;
            int day = RC.Log.Day;
            var ink = JournalInk.Begin(line, dark);
            bool skipped = false;
            for (float elapsed = 0f; elapsed < seconds; )
            {
                if (!line || Root == null) yield break;
                if (!line.gameObject.activeInHierarchy || session != _inkSession || RC.Log.Day != day ||
                    (judging && (_judge == null || _skipJudge)) || !ForgeUi.Enabled)
                {
                    skipped = true;
                    break;
                }
                if (PresentationDelta > 0f)
                {
                    elapsed += Mathf.Min(.05f, PresentationDelta);
                    if (ink) ink.Write(Mathf.Min(.999f, elapsed / seconds));
                }
                yield return null;
            }
            if (ink) ink.Finish(!skipped);
        }

        void WriteNewCard(RectTransform holder)
        {
            if (!ForgeUi.Enabled || _journalDragging || _judgeShown || !_logOpen || RC.Battle != null || _choice || _scene) return;
            var line = holder.GetChild(0).Find("Text")?.GetComponent<Text>();
            if (!line) return;
            // 짧은 안내는 다음 입력을 막지 않는다.
            UIK.Run(WriteJournal(line, false, false, Mathf.Clamp(line.text.Length * .012f, .28f, .42f)));
        }

        static void RewardLight(RectTransform tile, string key, float delay = 0f)
        {
            ForgeUi.Play(tile, UiCue.Arrival, 54f, delay: delay, color: key == "Gem" ? Pal.Hex("76edff") : Pal.Hex("ffdd5c"));
        }
    }
}
