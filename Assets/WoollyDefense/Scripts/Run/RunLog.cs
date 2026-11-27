using System;
using System.Collections.Generic;

namespace WoollyDefense.Run
{
    public class LogChip
    {
        public string Color;   // red / blue / green / gold / "" (기본 어두운 칩)
        public string Icon;    // Heart / Coin / Fence / Sheep / Star / Sword ...
        public string Text;
    }

    public class LogCard
    {
        public LogStyle Style;
        public LogBadge Badge;
        public string Text;
        public readonly List<LogChip> Chips = new List<LogChip>();

        public LogCard Chip(string color, string icon, string text)
        {
            Chips.Add(new LogChip { Color = color, Icon = icon, Text = text });
            return this;
        }
    }

    /// <summary>하단 로그 — 그날 기록만 남기고 다음날이 되면 비운다 (GameRule LogKeepScope = Day).</summary>
    public class RunLog
    {
        public int Day;
        public bool BossDay;
        public readonly List<LogCard> Cards = new List<LogCard>();
        public event Action Cleared;
        public event Action<LogCard> Added;

        public void NewDay(int day, bool bossDay)
        {
            Day = day;
            BossDay = bossDay;
            Cards.Clear();
            Cleared?.Invoke();
        }

        public LogCard Add(LogStyle style, LogBadge badge, string text)
        {
            var c = new LogCard { Style = style, Badge = badge, Text = text };
            Cards.Add(c);
            Added?.Invoke(c);
            return c;
        }

        /// <summary>칩을 붙인 뒤 화면을 다시 그리게 할 때.</summary>
        public void Touch(LogCard c) => Added?.Invoke(null);
    }

    /// <summary>
    /// 한국어 조사 자동 선택 — 받침 유무로 이/가 · 을/를 · 은/는 · 으로/로. 서식 태그(&lt;color&gt;)는 건너뛰고 판단한다.
    /// </summary>
    public static class Josa
    {
        static int LastChar(string w)
        {
            var plain = System.Text.RegularExpressions.Regex.Replace(w ?? "", "<[^>]+>", "").TrimEnd();
            return plain.Length > 0 ? plain[plain.Length - 1] : 0;
        }

        /// <summary>받침 종류: -1 없음, 0 받침, 8 = ㄹ 받침.</summary>
        static int Final(string w)
        {
            int c = LastChar(w);
            if (c >= 0xAC00 && c <= 0xD7A3)
            {
                int jong = (c - 0xAC00) % 28;
                return jong == 0 ? -1 : jong == 8 ? 8 : 0;
            }
            switch (c)
            {
                case '0': case '1': case '3': case '6': case '7': case '8': return c == '1' || c == '7' || c == '8' ? 8 : 0;
                default: return -1;
            }
        }

        public static string IGa(string w) => w + (Final(w) == -1 ? "가" : "이");
        public static string EulReul(string w) => w + (Final(w) == -1 ? "를" : "을");
        public static string EunNeun(string w) => w + (Final(w) == -1 ? "는" : "은");
        public static string EuRo(string w) { int f = Final(w); return w + (f == -1 || f == 8 ? "로" : "으로"); }
    }

    /// <summary>로그 문구 색 (강조 단어: 빨강 = 위협 · 파랑 = 아군 · 노랑 = 보상).</summary>
    public static class Rt
    {
        public const string Blue = "#2f7fd8";
        public const string Red = "#e0463a";
        public const string Gold = "#e8a21a";
        public static string Ally(string s) => $"<color={Blue}>{s}</color>";
        public static string Threat(string s) => $"<color={Red}>{s}</color>";
        public static string Reward(string s) => $"<color={Gold}>{s}</color>";
    }
}
