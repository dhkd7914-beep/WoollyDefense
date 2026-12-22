package com.wkh.woollydefense;

import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.util.Log;

import androidx.annotation.Keep;

import com.google.android.gms.tasks.Task;
import com.google.android.play.core.appupdate.AppUpdateInfo;
import com.google.android.play.core.appupdate.AppUpdateManagerFactory;
import com.google.android.play.core.install.model.UpdateAvailability;

/** One request per instance. An old task cannot complete a newer Unity check. */
@Keep
public final class PlayUpdateBridge {
    private final Task<AppUpdateInfo> request;
    private final int installedCode;

    @SuppressWarnings("deprecation") // versionCode also supports Android 8 (minSdk 26).
    public PlayUpdateBridge(Context context) throws android.content.pm.PackageManager.NameNotFoundException {
        Context app = context.getApplicationContext();
        installedCode = app.getPackageManager().getPackageInfo(app.getPackageName(), 0).versionCode;
        request = AppUpdateManagerFactory.create(app).getAppUpdateInfo();
    }

    // Matches PlayUpdateGate.Result. Compare version codes, even when version names match.
    public int poll() {
        if (!request.isComplete()) return 0;
        if (!request.isSuccessful()) {
            Log.w("WoollyUpdate", "Cannot query Play update", request.getException());
            return 3;
        }
        AppUpdateInfo info = request.getResult();
        switch (info.updateAvailability()) {
            case UpdateAvailability.UPDATE_NOT_AVAILABLE:
                return 1;
            case UpdateAvailability.UPDATE_AVAILABLE:
            case UpdateAvailability.DEVELOPER_TRIGGERED_UPDATE_IN_PROGRESS:
                return info.availableVersionCode() > installedCode ? 2 : 3;
            default:
                return 3;
        }
    }

    public static boolean openStore(Context context) {
        Uri listing = Uri.parse("https://play.google.com/store/apps/details?id=" + context.getPackageName());
        Intent intent = new Intent(Intent.ACTION_VIEW, listing).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        try {
            context.startActivity(intent.setPackage("com.android.vending"));
            return true;
        } catch (RuntimeException unavailable) {
            try {
                context.startActivity(intent.setPackage(null));
                return true;
            } catch (RuntimeException failed) {
                return false;
            }
        }
    }
}
