using System;

namespace WoollyDefense.Meta
{
    /// <summary>모바일 광고 한 건의 표시·시청·닫힘을 따로 추적한다. 모든 신호는 Unity 메인 스레드에서 받는다.</summary>
    public sealed class RewardedAdSession
    {
        // 앱이 전면에 있는 시간만 센다. 광고 화면이나 잠금 화면에서 보낸 시간은 복귀 후 대기 시간을 소모하지 않는다.
        const float DisplayStartLimit = 8f;
        const float PlaybackLimit = 90f;
        const float CallbackGrace = 5f;

        public static RewardedAdSession Active { get; private set; }
        Action<AdResult> _done;
        bool _displayed, _earned, _closed, _away;
        float _left = DisplayStartLimit;

        public RewardedAdSession(Action<AdResult> done)
        {
            if (Active != null) throw new InvalidOperationException("이미 보상형 광고가 진행 중입니다.");
            _done = done ?? throw new ArgumentNullException(nameof(done));
            Active = this;
        }

        public void Displayed()
        {
            if (_displayed || _closed || _earned) return;
            _displayed = true;
            _left = PlaybackLimit;
        }

        public void Rewarded()
        {
            if (_earned) return;
            _earned = true;
            if (_closed) Complete(AdResult.Rewarded);
            else _left = CallbackGrace;
        }

        public void Closed()
        {
            if (_closed) return;
            _closed = true;
            if (_earned) Complete(AdResult.Rewarded);
            else _left = CallbackGrace;
        }

        public void Failed() => Complete(AdResult.Unavailable);

        public void Advance(float delta, bool foreground)
        {
            if (_done == null) return;
            if (!foreground) { _away = true; return; }
            if (_away)
            {
                _away = false;
                _left = CallbackGrace;
                return;
            }
            _left -= delta;
            if (_left <= 0f)
                Complete(_earned ? AdResult.Rewarded : _closed ? AdResult.Closed : AdResult.Unavailable);
        }

        void Complete(AdResult result)
        {
            // 상태를 먼저 비우고 결과를 전달한다. 콜백 안에서 다음 요청이 시작돼도 이전 광고의 신호가 영향을 주지 않는다.
            if (_done == null) return;
            var done = _done;
            _done = null;
            Active = null;
            done(result);
        }
    }
}
