using System;
using UnityEngine;

namespace WoollyDefense.Meta
{
    // 영상 광고와 별개다. 완료 알림, 닫기, 광고 로드 실패는 보석 지급 근거가 아니다.
    public interface IOfferwallClient
    {
        void Request(bool open, string user, string lastReceipt, Action<string, string, int> reply);
        void Present();
    }

    public static partial class Outgame
    {
        public static void RefreshOfferwall() => Changed?.Invoke();

        internal static bool SaveOfferwallUser()
        {
            if (!string.IsNullOrEmpty(P.OfferwallUser)) return true;
            P.OfferwallUser = Guid.NewGuid().ToString("N");
            if (TrySave()) return true;
            P.OfferwallUser = null;
            return false;
        }

        // 공급자는 저장에 성공한 마지막 영수증을 전달받을 때까지 같은 영수증을 다시 보낸다.
        public static bool StoreOfferwallMail(string user, string receipt, int gems)
        {
            if (P == null || string.IsNullOrEmpty(user) || user != P.OfferwallUser ||
                !Guid.TryParseExact(receipt, "N", out _) || gems <= 0 ||
                P.OfferwallReceipt == receipt || P.OfferwallMail < 0 || P.OfferwallMail > long.MaxValue - gems) return false;
            string previous = P.OfferwallReceipt;
            P.OfferwallReceipt = receipt;
            P.OfferwallMail += gems;
            if (!TrySave())
            {
                P.OfferwallReceipt = previous;
                P.OfferwallMail -= gems;
                return false;
            }
            Changed?.Invoke();
            return true;
        }

        public static long ClaimOfferwallMail()
        {
            long amount = Math.Min(P.OfferwallMail, CurrencyCap - P.Gem);
            if (amount <= 0) return 0;
            P.OfferwallMail -= amount;
            P.Gem += amount;
            if (!TrySave())
            {
                P.Gem -= amount;
                P.OfferwallMail += amount;
                return 0;
            }
            Changed?.Invoke();
            return amount;
        }
    }

    public static class Offerwall
    {
        static IOfferwallClient _client;
        static int _request;
        static bool _busy, _presented, _visible;
        static double _next, _timeout;
        static Action<string> _status;
        static Func<bool> _stillOpen;
        public static bool Available => _client != null && !Ads.FreeRewards && !Ads.InBattleBannerContext;
        public static bool Busy => _busy;

        public static void Configure(IOfferwallClient client)
        {
            _client = client;
            _next = 0;
            Finish(null);
        }

        public static void Resume()
        {
            _next = Time.realtimeSinceStartupAsDouble + 4;
            if (_presented) _timeout = _next;
        }

        // 로비에서만 실행한다. 처음 의뢰를 열기 전에는 탭조이에 접속하지 않는다.
        public static void Tick()
        {
            if (_visible != Available)
            {
                _visible = Available;
                Outgame.RefreshOfferwall();
            }
            var now = Time.realtimeSinceStartupAsDouble;
            if (_busy)
            {
                if (_presented && now >= _timeout)
                {
                    // 외부 화면에서 복귀할 때 닫기 콜백이 유실돼도 다음 조회를 막지 않는다.
                    Finish(null);
                    _next = now;
                }
                else if (!_presented && (_stillOpen != null && !_stillOpen() || now >= _timeout))
                    Finish("응답이 늦어지고 있어요. 잠시 후 다시 시도해 주세요.");
                return;
            }
            if (Available && !Ads.Busy && !string.IsNullOrEmpty(Outgame.P?.OfferwallUser) && now >= _next)
                CheckMail(null);
        }

        public static void Open(Func<bool> stillOpen, Action<string> status) => Start(true, stillOpen, status);
        public static void CheckMail(Action<string> status) => Start(false, null, status);

        static void Start(bool open, Func<bool> stillOpen, Action<string> status)
        {
            if (!Available || Ads.Busy || _busy || Outgame.P == null)
            {
                status?.Invoke("잠시 후 다시 시도해 주세요.");
                return;
            }
            if (!open && string.IsNullOrEmpty(Outgame.P.OfferwallUser)) return;
            if (!Outgame.SaveOfferwallUser()) { status?.Invoke("저장 공간을 확인해 주세요."); return; }
            string user = Outgame.P.OfferwallUser;
            int request = ++_request;
            _status = status;
            _stillOpen = stillOpen;
            _busy = true;
            _timeout = Time.realtimeSinceStartupAsDouble + 20;
            _next = Time.realtimeSinceStartupAsDouble + 90;
            try
            {
                _client.Request(open, user, Outgame.P.OfferwallReceipt ?? "", (state, receipt, amount) =>
                {
                    if (request != _request || !_busy) return;
                    if (user != Outgame.P?.OfferwallUser) { Finish(null); return; }
                    switch (state)
                    {
                        case "ready" when open:
                            if (_presented) return;
                            if (!Available || Ads.Busy || stillOpen?.Invoke() != true) { Finish(null); return; }
                            _presented = true;
                            _timeout = Time.realtimeSinceStartupAsDouble + 60;
                            try { _client.Present(); }
                            catch (Exception) { Finish("의뢰를 열지 못했어요."); }
                            return;
                        case "closed" when open:
                            Resume();
                            Finish(null);
                            return;
                        case "receipt" when !open:
                            bool saved = Outgame.StoreOfferwallMail(user, receipt, amount);
                            if (saved) Resume();
                            Finish(saved ? $"특별 의뢰 보석 {amount:N0}개가 우편함에 도착했어요." : "우편함 저장 상태를 확인해 주세요.");
                            return;
                        case "empty":
                            Finish(open ? "지금 참여 가능한 의뢰가 없어요." : "새 보상이 없어요. 확인에 시간이 걸릴 수 있어요.");
                            return;
                        case "pending":
                            Finish("이전 보상을 확인 중이에요. 지연 시 의뢰 내역에서 문의해 주세요.");
                            return;
                        default:
                            Finish("탭조이에 연결하지 못했어요. 잠시 후 다시 시도해 주세요.");
                            return;
                    }
                });
            }
            catch (Exception) { Finish("의뢰를 불러오지 못했어요."); }
        }

        static void Finish(string message)
        {
            var status = _status;
            _status = null;
            _stillOpen = null;
            _busy = _presented = false;
            ++_request;
            status?.Invoke(message);
        }
    }
}
