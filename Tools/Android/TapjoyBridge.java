package com.wkh.woollydefense;

import android.app.Activity;
import android.content.SharedPreferences;
import android.os.Handler;
import android.os.Looper;
import androidx.annotation.Keep;
import com.tapjoy.*;
import java.util.Hashtable;
import java.util.UUID;

// 이 지갑은 탭조이 관리형 보상 전용이다. 기존 게임 보석 잔액은 전송하지 않는다.
@Keep
public final class TapjoyBridge {
    @Keep public interface Reply { void done(String state, String receipt, int amount); }
    private static final Handler ui = new Handler(Looper.getMainLooper());
    private static String connectedUser;
    private static TJPlacement ready;
    private static Reply active;
    private static boolean spending;

    private static void finish(Reply reply, String state) {
        if (active != reply) return;
        ready = null;
        active = null;
        reply.done(state, "", 0);
    }

    private static void run(Reply reply, Runnable command) {
        ui.post(() -> {
            if (active != reply) return;
            try { command.run(); }
            catch (RuntimeException failure) { finish(reply, "error"); }
        });
    }

    public static void request(Activity activity, String key, String placement, String currency,
                               boolean open, String user, String ack, Reply reply) {
        ui.post(() -> {
            if (spending) { reply.done("pending", "", 0); return; }
            ready = null;
            active = reply;
            Runnable connected = () -> {
                if (activity.isFinishing() || activity.isDestroyed()) { finish(reply, "error"); return; }
                if (open) load(placement, reply);
                else sync(activity.getSharedPreferences("wd.tapjoy." + user, 0), currency, ack, reply);
            };
            run(reply, () -> {
                if (Tapjoy.isConnected()) {
                    // 프로필 초기화 후 다른 사용자의 지갑을 열지 않는다.
                    if (!user.equals(connectedUser)) { finish(reply, "error"); return; }
                    connected.run();
                    return;
                }
                Tapjoy.getPrivacyPolicy().setUsageStatsConsent(TJStatus.FALSE);
                Hashtable<String, Object> flags = new Hashtable<>();
                flags.put(TapjoyConnectFlag.USER_ID, user);
                if (!Tapjoy.connect(activity, key, flags, new TJConnectListener() {
                    @Override public void onConnectSuccess() {
                        ui.post(() -> { connectedUser = user; run(reply, connected); });
                    }
                    @Override public void onConnectFailure(int code, String message) {
                        run(reply, () -> finish(reply, "error"));
                    }
                })) finish(reply, "error");
            });
        });
    }

    private static void load(String name, Reply reply) {
        TJPlacement placement = Tapjoy.getPlacement(name, new TJPlacementListener() {
            @Override public void onRequestSuccess(TJPlacement p) {
                run(reply, () -> { if (!p.isContentAvailable()) finish(reply, "empty"); });
            }
            @Override public void onRequestFailure(TJPlacement p, TJError error) {
                run(reply, () -> finish(reply, "error"));
            }
            @Override public void onContentReady(TJPlacement p) {
                run(reply, () -> {
                    ready = p;
                    reply.done("ready", "", 0);
                });
            }
            @Override public void onContentShow(TJPlacement p) { }
            @Override public void onContentDismiss(TJPlacement p) {
                run(reply, () -> finish(reply, "closed"));
            }
        });
        placement.setEntryPoint(TJEntryPoint.ENTRY_POINT_STORE);
        placement.requestContent();
    }

    public static void present() {
        ui.post(() -> {
            Reply reply = active;
            if (reply == null) return;
            run(reply, () -> {
                TJPlacement p = ready;
                ready = null;
                if (p == null || !p.isContentReady()) { finish(reply, "empty"); return; }
                p.showContent();
            });
        });
    }

    // 한 번에 미확인 영수증 하나만 둔다. 저장 실패·앱 재시작 시 같은 번호로 재전송한다.
    private static void sync(SharedPreferences journal, String currency, String ack, Reply reply) {
        String receipt = journal.getString("receipt", "");
        if (!receipt.isEmpty() && !receipt.equals(ack)) {
            active = null;
            reply.done("receipt", receipt, journal.getInt("amount", 0));
            return;
        }
        // 앱이 차감 요청 도중 종료됐다면 추정 지급하지 않는다. 재시작 뒤 조회한
        // 실제 잔액만 다시 교환하고, 잔액이 없다면 내역 확인 경로를 안내한다.
        boolean interrupted = journal.contains("pending");
        Tapjoy.getCurrencyBalance(new TJGetCurrencyBalanceListener() {
            @Override public void onGetCurrencyBalanceResponseFailure(String error) {
                run(reply, () -> finish(reply, "error"));
            }
            @Override public void onGetCurrencyBalanceResponse(String name, int balance) {
                run(reply, () -> {
                    if (!currency.equals(name) || balance < 0) { finish(reply, "error"); return; }
                    if (balance == 0) { finish(reply, interrupted ? "pending" : "empty"); return; }
                    if (!spending) transfer(journal, currency, balance, reply);
                });
            }
        });
    }

    private static void transfer(SharedPreferences journal, String currency, int amount, Reply reply) {
        String id = UUID.randomUUID().toString().replace("-", "");
        if (!journal.edit().putString("pending", id).commit()) { finish(reply, "error"); return; }
        spending = true;
        try {
            Tapjoy.spendCurrency(amount, new TJSpendCurrencyListener() {
                @Override public void onSpendCurrencyResponseFailure(String error) {
                    ui.post(() -> {
                        if (!id.equals(journal.getString("pending", ""))) return;
                        spending = false;
                        journal.edit().remove("pending").commit();
                        finish(reply, "error");
                    });
                }
                @Override public void onSpendCurrencyResponse(String name, int remaining) {
                    ui.post(() -> {
                        if (!id.equals(journal.getString("pending", ""))) return;
                        spending = false;
                        // 차감이 확인된 금액만 우편함으로 보낸다. remaining은 지급액이 아니다.
                        if (!currency.equals(name) || remaining < 0 || !journal.edit().remove("pending")
                                .putString("receipt", id).putInt("amount", amount).commit()) {
                            finish(reply, "pending");
                            return;
                        }
                        if (active == reply) {
                            active = null;
                            reply.done("receipt", id, amount);
                        }
                    });
                }
            });
        } catch (RuntimeException uncertain) {
            spending = false;
            finish(reply, "pending");
        }
    }
}
