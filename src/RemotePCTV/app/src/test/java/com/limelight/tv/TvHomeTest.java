package com.limelight.tv;

import android.app.AlertDialog;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.os.Looper;
import android.os.Build;
import android.preference.PreferenceManager;
import android.view.View;
import android.view.ViewGroup;
import com.limelight.PcView;
import com.limelight.AppView;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.PairingManager.PairState;
import com.limelight.preferences.AddComputerManually;
import com.limelight.preferences.GlPreferences;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.Shadows;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.GraphicsMode;
import org.robolectric.shadows.ShadowAlertDialog;
import java.io.FileOutputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import static org.junit.Assert.*;

@RunWith(RobolectricTestRunner.class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk=33,qualifiers="zh-rCN-w1280dp-h720dp-land-television-mdpi")
public class TvHomeTest {
    private static ArrayList<View> buttons(View root) {
        ArrayList<View> list=new ArrayList<>();
        if (root.isClickable() && root.getContentDescription()!=null) list.add(root);
        if (root instanceof ViewGroup) {
            ViewGroup g=(ViewGroup)root;
            for (int i=0;i<g.getChildCount();i++) list.addAll(buttons(g.getChildAt(i)));
        }
        return list;
    }

    private View key(View root,String label) {
        for (View v:buttons(root)) if (v.getContentDescription().toString().contains(label)) return v;
        throw new AssertionError("Missing control "+label);
    }
    private ComputerDetails host(int n, String name, boolean online, boolean paired) {
        ComputerDetails h=new ComputerDetails();
        h.uuid="test-"+n;
        h.name=name;
        h.localAddress=new ComputerDetails.AddressTuple("192.0.2."+n,47989);
        h.activeAddress=online?h.localAddress:null;
        h.state=online?ComputerDetails.State.ONLINE:ComputerDetails.State.OFFLINE;
        h.pairState=paired?PairState.PAIRED:PairState.NOT_PAIRED;
        return h;
    }
    private void idle() { Shadows.shadowOf(Looper.getMainLooper()).idle(); }

    @Test public void firstPairUsesOnlySelectedUuidAndOnlyOnce() {
        android.content.Context ctx=org.robolectric.RuntimeEnvironment.getApplication();
        ComputerDetails chosen=host(8,"Shared Name",true,false);
        TvHostRequest.Pending pending=new TvHostRequest.Pending(TvHostRequest.forHost(ctx,chosen));
        assertEquals(TvHostRequest.Action.NONE,pending.take(host(7,"Shared Name",true,false)));
        chosen.state=ComputerDetails.State.UNKNOWN;
        assertEquals(TvHostRequest.Action.NONE,pending.take(chosen));
        chosen.state=ComputerDetails.State.ONLINE;
        assertEquals(TvHostRequest.Action.PAIR,pending.take(chosen));
        assertEquals(TvHostRequest.Action.NONE,pending.take(chosen));
    }

    @Test public void connectCannotBecomeUnrequestedPairOrResumeAfterDisconnect() {
        android.content.Context ctx=org.robolectric.RuntimeEnvironment.getApplication();
        Intent connect=TvHostRequest.forHost(ctx,host(9,"PC",true,true));
        TvHostRequest.Pending pending=new TvHostRequest.Pending(connect);
        assertEquals(TvHostRequest.Action.NONE,pending.take(host(9,"PC",true,false)));
        pending=new TvHostRequest.Pending(connect);
        assertEquals(TvHostRequest.Action.NONE,pending.take(host(9,"PC",false,true)));
        assertEquals(TvHostRequest.Action.NONE,pending.take(host(9,"PC",true,true)));
        pending=new TvHostRequest.Pending(connect);
        assertEquals(TvHostRequest.Action.APPS,pending.take(host(9,"PC",true,true)));
    }

    @Test public void emptyHomeAllowsManualIpAndManagement() {
        try (ActivityController<TvHomeActivity> c=Robolectric.buildActivity(TvHomeActivity.class)) {
            TvHomeActivity home=c.setup().get();
            idle();
            home.hostsChanged(Collections.emptyList());
            ViewGroup root=home.findViewById(android.R.id.content);
            key(root,"添加 IP").performClick();
            assertEquals(AddComputerManually.class.getName(),Shadows.shadowOf(home).getNextStartedActivity().getComponent().getClassName());
            key(root,"管理").performClick();
            assertEquals(PcView.class.getName(),Shadows.shadowOf(home).getNextStartedActivity().getComponent().getClassName());
        }
    }

    @Test public void launcherWorksWithDpadAndConnectsByUuid() throws Exception {
        try (ActivityController<TvHomeActivity> c=Robolectric.buildActivity(TvHomeActivity.class)) {
            TvHomeActivity home=c.setup().get();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            ViewGroup root=home.findViewById(android.R.id.content);
            home.hostsChanged(Arrays.asList(host(10,"游戏主机",true,true),
                    host(21,"工作室电脑",true,false),host(35,"书房电脑",false,true)));
            idle();
            ArrayList<View> keys=buttons(root);
            assertEquals(11,keys.size());
            for (View key : keys) {
                assertTrue(key.isFocusable());
                assertTrue(key.getWidth()>100);
            }
            View connect=key(root,"游戏主机");
            View preset=key(root,"推荐起步");
            assertEquals(key(root,"工作室电脑").getId(),connect.getNextFocusDownId());
            assertEquals(connect.getId(),preset.getNextFocusUpId());
            assertEquals(preset.getId(),key(root,"书房电脑").getNextFocusDownId());
            assertTrue(TvHomeActivity.liveMode(home.getWindowManager().getDefaultDisplay()).contains("Hz"));
            assertTrue(preset.hasFocus());
            preset.performClick();
            for (int i=0; i<100 && !connect.hasFocus(); i++) {
                Thread.sleep(20);
                Shadows.shadowOf(Looper.getMainLooper()).idle();
            }
            assertTrue(connect.hasFocus());
            assertTrue(TvProfiles.current(home).startsWith("4K · 60 FPS · 60 Mbps"));
            String screenshot=System.getenv("RPC_TV_TEST_SCREENSHOT");
            if (screenshot!=null) {
                Bitmap b=Bitmap.createBitmap(root.getWidth(),root.getHeight(),Bitmap.Config.ARGB_8888);
                root.draw(new Canvas(b));
                try (FileOutputStream f=new FileOutputStream(screenshot)) { b.compress(Bitmap.CompressFormat.PNG,100,f); }
            }
            GlPreferences gl=GlPreferences.readPreferences(home);
            gl.savedFingerprint=Build.FINGERPRINT;
            gl.glRenderer="Test";
            gl.writePreferences();
            connect.performClick();
            Intent intent=Shadows.shadowOf(home).getNextStartedActivity();
            assertEquals(AppView.class.getName(),intent.getComponent().getClassName());
            assertEquals("test-10",intent.getStringExtra(AppView.UUID_EXTRA));
            key(root,"工作室电脑").performClick();
            Intent pair=Shadows.shadowOf(home).getNextStartedActivity();
            assertEquals(PcView.class.getName(),pair.getComponent().getClassName());
            assertEquals("test-21",pair.getStringExtra(TvHostRequest.TARGET));
            key(root,"书房电脑").performClick();
            assertNull(Shadows.shadowOf(home).getNextStartedActivity());
            assertTrue(ShadowAlertDialog.getLatestAlertDialog().isShowing());
        }
    }

    @Test public void twoHostsWithSameNameAndNewAddressKeepFocusAndIndependentTargets() {
        try (ActivityController<TvHomeActivity> c=Robolectric.buildActivity(TvHomeActivity.class)) {
            TvHomeActivity home=c.setup().get(); idle();
            ViewGroup root=home.findViewById(android.R.id.content);
            ComputerDetails a=host(1,"Gaming",true,true),b=host(2,"Gaming",true,true);
            home.hostsChanged(Arrays.asList(a,b)); idle();
            View second=key(root,"192.0.2.2");
            second.requestFocusFromTouch();
            ComputerDetails changed=host(2,"Gaming",true,true);
            changed.activeAddress=new ComputerDetails.AddressTuple("192.0.2.55",48500);
            home.hostsChanged(Arrays.asList(changed,a)); idle();
            assertSame(second,key(root,"192.0.2.55:48500"));
            assertTrue(second.hasFocus());
            assertEquals(10,buttons(root).size());
            second.performClick();
            Intent route=Shadows.shadowOf(home).getNextStartedActivity();
            assertEquals("test-2",route.getStringExtra(TvHostRequest.TARGET));
            home.hostsChanged(Collections.singletonList(a)); idle();
            assertEquals(9,buttons(root).size());
            assertNotNull(key(root,"192.0.2.1"));
        }
    }

    @Test public void scrollingCanReachAndActivateLastHost() {
        try (ActivityController<TvHomeActivity> c=Robolectric.buildActivity(TvHomeActivity.class)) {
            TvHomeActivity home=c.setup().get(); idle();
            ViewGroup root=home.findViewById(android.R.id.content);
            ArrayList<ComputerDetails> pcs=new ArrayList<>();
            for(int n=1;n<=9;n++) pcs.add(host(n,"PC "+n,true,true));
            home.hostsChanged(pcs); idle();
            View row=key(root,"PC 1");
            row.requestFocusFromTouch();
            for (int n=2;n<=9;n++) {
                View next=row.focusSearch(View.FOCUS_DOWN);
                assertSame(key(root,"PC "+n),next);
                assertTrue(next.requestFocusFromTouch());
                idle();
                row=next;
            }
            View list=(View)row.getParent().getParent();
            assertTrue(list.getScrollY()>0);
            assertTrue(row.getBottom()<=list.getScrollY()+list.getHeight());
            row.performClick();
            assertEquals("test-9",Shadows.shadowOf(home).getNextStartedActivity().getStringExtra(TvHostRequest.TARGET));
        }
    }

    @Test public void padScreenCanRenderWithoutBluetooth() throws Exception {
        try (ActivityController<PadActivity> c=Robolectric.buildActivity(PadActivity.class)) {
            View root=c.setup().get().findViewById(android.R.id.content);
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            Bitmap b=Bitmap.createBitmap(root.getWidth(),root.getHeight(),Bitmap.Config.ARGB_8888);
            root.draw(new Canvas(b));
            assertTrue(b.getWidth()>b.getHeight());
            String screenshot=System.getenv("RPC_TV_TEST_SCREENSHOT");
            if (screenshot!=null) try (FileOutputStream f=new FileOutputStream(screenshot+".pad.png")) {
                b.compress(Bitmap.CompressFormat.PNG,100,f);
            }
        }
    }

    @Test public void unsupported120RequiresOptInAndCancelKeepsPreviousSetting() {
        try (ActivityController<TvHomeActivity> c=Robolectric.buildActivity(TvHomeActivity.class)) {
            TvHomeActivity home=c.setup().get();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            SharedPreferences prefs=PreferenceManager.getDefaultSharedPreferences(home);
            String before=TvProfiles.current(home);
            key(home.findViewById(android.R.id.content),"高帧试用").performClick();
            AlertDialog dialog=ShadowAlertDialog.getLatestAlertDialog();
            assertNotNull(dialog);
            dialog.getButton(AlertDialog.BUTTON_NEGATIVE).performClick();
            Shadows.shadowOf(Looper.getMainLooper()).idle();
            assertEquals(before,TvProfiles.current(home));
            assertFalse(prefs.getBoolean("checkbox_unlock_fps",false));
        }
    }
}
