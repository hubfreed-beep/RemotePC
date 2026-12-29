package com.limelight.tv;

import android.content.Context;
import android.content.SharedPreferences;
import android.preference.PreferenceManager;
import android.view.KeyEvent;
import android.view.ViewGroup;

import com.limelight.nvstream.jni.MoonBridge;
import com.limelight.preferences.PreferenceConfiguration;
import com.limelight.preferences.PreferenceConfiguration.FormatOption;

import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.android.controller.ActivityController;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.Implementation;
import org.robolectric.annotation.Implements;

import java.util.HashMap;
import java.util.Map;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

@RunWith(RobolectricTestRunner.class)
@Config(sdk = 33, shadows = TvProfilesTest.ShadowMoonBridge.class)
@SuppressWarnings("deprecation")
public class TvProfilesTest {
    // readPreferences accesses MoonBridge's audio constants. Skip the Android JNI
    // library initializer on the JVM and exercise the real preference reader.
    @Implements(value = MoonBridge.class, isInAndroidSdk = false)
    public static class ShadowMoonBridge {
        @Implementation
        protected static void __staticInitializer__() {}
    }

    private Context context;
    private SharedPreferences prefs;

    @Before
    public void resetPreferences() {
        context = RuntimeEnvironment.getApplication();
        prefs = PreferenceManager.getDefaultSharedPreferences(context);
        assertTrue(prefs.edit().clear().commit());
    }

    @Test
    public void homePresetsMatchTheStreamReaderAndSummary() {
        checkProfile(3840, 2160, 60, 60, "hevc", FormatOption.FORCE_HEVC,
                "4K · 60 FPS · 60 Mbps · HEVC");
        checkProfile(3840, 2160, 120, 100, "hevc", FormatOption.FORCE_HEVC,
                "4K · 120 FPS · 100 Mbps · HEVC");
        checkProfile(3840, 2160, 120, 100, "av1", FormatOption.FORCE_AV1,
                "4K · 120 FPS · 100 Mbps · AV1");
        checkProfile(1920, 1080, 120, 40, "auto", FormatOption.AUTO,
                "1080p · 120 FPS · 40 Mbps · 自动");
        checkProfile(1920, 1080, 60, 20, "auto", FormatOption.AUTO,
                "1080p · 60 FPS · 20 Mbps · 自动");
    }

    private void checkProfile(int width, int height, int fps, int mbps, String codec,
                              FormatOption format, String summary) {
        assertTrue(TvProfiles.apply(context, width, height, fps, mbps, codec));
        PreferenceConfiguration stream = PreferenceConfiguration.readPreferences(context);
        assertEquals(width, stream.width);
        assertEquals(height, stream.height);
        assertEquals(fps, stream.fps);
        assertEquals(mbps * 1000, stream.bitrate);
        assertEquals(format, stream.videoFormat);
        assertEquals(PreferenceConfiguration.FRAME_PACING_MIN_LATENCY, stream.framePacing);
        assertTrue(stream.enablePerfOverlay);
        assertFalse(stream.enableHdr);
        if (fps > 60) assertTrue(stream.unlockFps);
        assertEquals(summary, TvProfiles.current(context));
    }

    @Test
    public void firstMoonlightReadCannotRestoreLegacyVideoValuesOverNewPreset() {
        prefs.edit().putString("list_resolution_fps", "720p30")
                .putBoolean("checkbox_disable_frame_drop", true)
                .putInt("seekbar_bitrate", 8)
                .putBoolean("checkbox_enable_hdr", true).apply();

        checkProfile(3840, 2160, 120, 100, "hevc", FormatOption.FORCE_HEVC,
                "4K · 120 FPS · 100 Mbps · HEVC");
        assertFalse(prefs.contains("seekbar_bitrate"));
    }

    @Test
    public void invalidParametersLeaveEveryExistingPreferenceIntact() {
        assertTrue(TvProfiles.apply(context, 1920, 1080, 60, 20, "auto"));
        prefs.edit().putInt("seekbar_deadzone", 14).putInt("seekbar_bitrate", 5).apply();
        Map<String, ?> before = new HashMap<>(prefs.getAll());
        assertFalse(TvProfiles.apply(context, 0, 2160, 120, 100, "hevc"));
        assertFalse(TvProfiles.apply(context, 3840, -2, 120, 100, "hevc"));
        assertFalse(TvProfiles.apply(context, 3839, 2160, 120, 100, "hevc"));
        assertFalse(TvProfiles.apply(context, 3840, 2159, 120, 100, "hevc"));
        assertFalse(TvProfiles.apply(context, 3840, 2160, 0, 100, "hevc"));
        assertFalse(TvProfiles.apply(context, 3840, 2160, 120, 0, "hevc"));
        assertFalse(TvProfiles.apply(context, 3840, 2160, 120, 151, "hevc"));
        assertFalse(TvProfiles.apply(context, 3840, 2160, 120, 100, "unknown"));
        assertFalse(TvProfiles.apply(context, 3840, 2160, 120, 100, null));
        assertEquals(before, prefs.getAll());
    }

    @Test
    public void videoPresetPreservesCustomGamepadSettings() {
        prefs.edit().putBoolean("checkbox_multi_controller", false)
                .putBoolean("checkbox_usb_driver", false)
                .putBoolean("checkbox_flip_face_buttons", true)
                .putBoolean("checkbox_gamepad_touchpad_as_mouse", true)
                .putBoolean("checkbox_gamepad_motion_sensors", false)
                .putInt("seekbar_deadzone", 16)
                .putString("analog_scrolling", "left").apply();

        assertTrue(TvProfiles.apply(context, 3840, 2160, 120, 100, "av1"));
        PreferenceConfiguration stream = PreferenceConfiguration.readPreferences(context);
        assertFalse(stream.multiController);
        assertFalse(stream.usbDriver);
        assertTrue(stream.flipFaceButtons);
        assertTrue(stream.gamepadTouchpadAsMouse);
        assertFalse(stream.gamepadMotionSensors);
        assertEquals(16, stream.deadzonePercentage);
        assertEquals(PreferenceConfiguration.AnalogStickForScrolling.LEFT,
                stream.analogStickForScrolling);
    }

    @Test
    public void summaryMatchesLegacyStreamWithoutTriggeringMigration() {
        prefs.edit().putString("list_resolution_fps", "1080p30")
                .putString("video_format", "neverh265")
                .putBoolean("checkbox_51_surround", true).apply();
        Map<String, ?> before = new HashMap<>(prefs.getAll());
        String summary = TvProfiles.current(context);
        assertEquals("1080p · 30 FPS · 10 Mbps · H.264", summary);
        assertEquals(before, prefs.getAll());

        PreferenceConfiguration stream = PreferenceConfiguration.readPreferences(context);
        assertEquals(1920, stream.width);
        assertEquals(1080, stream.height);
        assertEquals(30, stream.fps);
        assertEquals(10_000, stream.bitrate);
        assertEquals(FormatOption.FORCE_H264, stream.videoFormat);
        assertEquals(summary, TvProfiles.current(context));
    }

    @Test
    public void localPadTestOpensWithoutAHostAndExitsOnBackRelease() {
        try (ActivityController<PadActivity> controller = Robolectric.buildActivity(PadActivity.class)) {
            PadActivity activity = controller.setup().get();
            ViewGroup content = activity.findViewById(android.R.id.content);
            assertTrue(content.getChildCount() > 0);
            assertTrue(activity.dispatchKeyEvent(new KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_BACK)));
            assertFalse(activity.isFinishing());
            assertTrue(activity.dispatchKeyEvent(new KeyEvent(KeyEvent.ACTION_UP, KeyEvent.KEYCODE_BACK)));
            assertTrue(activity.isFinishing());
        }
    }
}
