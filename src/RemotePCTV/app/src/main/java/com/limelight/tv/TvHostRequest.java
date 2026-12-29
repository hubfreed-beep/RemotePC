// RemotePC TV, GPL-3.0. Non-exported, single-use transition to Moonlight's PC flow.
package com.limelight.tv;

import android.content.Context;
import android.content.Intent;
import android.os.Build;
import com.limelight.PcView;
import com.limelight.AppView;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.PairingManager.PairState;
import com.limelight.preferences.GlPreferences;

public final class TvHostRequest {
    static final String TARGET="io.remotepc.livingroom.target";
    private static final String MAY_PAIR="io.remotepc.livingroom.requestPair";
    private TvHostRequest() {}

    // The picker receives callbacks for every PC. Only act on one fresh observation
    // of the explicitly chosen UUID. A connect request never silently becomes pairing.
    public enum Action { NONE, APPS, PAIR }
    public static final class Pending {
        private String target;
        private final boolean mayPair;
        public Pending(Intent intent) {
            target=intent.getStringExtra(TARGET);
            mayPair=intent.getBooleanExtra(MAY_PAIR,false);
        }
        public Action take(ComputerDetails host) {
            if (target==null || !target.equals(host.uuid) || host.state==ComputerDetails.State.UNKNOWN)
                return Action.NONE;
            target=null;
            if (host.state!=ComputerDetails.State.ONLINE || host.activeAddress==null) return Action.NONE;
            if (host.pairState==PairState.PAIRED) return Action.APPS;
            return mayPair ? Action.PAIR : Action.NONE;
        }
    }

    static Intent forHost(Context context, ComputerDetails host) {
        GlPreferences gl=GlPreferences.readPreferences(context);
        // The first visit to PcView also collects the GL renderer required for decoder selection.
        if (host.pairState==PairState.PAIRED && Build.FINGERPRINT.equals(gl.savedFingerprint)
                && !gl.glRenderer.isEmpty()) {
            return new Intent(context,AppView.class)
                    .putExtra(AppView.UUID_EXTRA,host.uuid).putExtra(AppView.NAME_EXTRA,host.name);
        }
        return new Intent(context,PcView.class)
                .putExtra(TARGET,host.uuid).putExtra(MAY_PAIR,host.pairState!=PairState.PAIRED);
    }
}
