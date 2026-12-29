package com.limelight.tv;

import android.content.Context;
import android.content.SharedPreferences;
import android.preference.PreferenceManager;

import com.limelight.preferences.PreferenceConfiguration;

import java.math.BigDecimal;

/** Video-only presets for the Moonlight Android 12.2 engine in this app. */
@SuppressWarnings("deprecation")
final class TvProfiles {
    private TvProfiles() {}

    static boolean configured(Context context) {
        SharedPreferences p=PreferenceManager.getDefaultSharedPreferences(context);
        return p.contains("list_resolution") || p.contains("list_resolution_fps");
    }

    static boolean apply(Context context, int width, int height, int fps, int mbps, String codec) {
        if (width <= 0 || height <= 0 || (width & 1) != 0 || (height & 1) != 0 ||
                fps <= 0 || mbps < 1 || mbps > 150) {
            return false;
        }
        String format;
        if ("hevc".equals(codec)) format = "forceh265";
        else if ("av1".equals(codec)) format = "forceav1";
        else if ("auto".equals(codec)) format = "auto";
        else return false;

        SharedPreferences.Editor edit = PreferenceManager.getDefaultSharedPreferences(context).edit()
                // Older keys take precedence during Moonlight's first-read migration.
                .remove("list_resolution_fps")
                .remove("checkbox_disable_frame_drop")
                .remove("seekbar_bitrate")
                .putString("list_resolution", width + "x" + height)
                .putString("list_fps", Integer.toString(fps))
                .putInt("seekbar_bitrate_kbps", mbps * 1000)
                .putString("frame_pacing", "latency")
                .putString("video_format", format)
                .putBoolean("checkbox_enable_perf_overlay", true)
                .putBoolean("checkbox_enable_hdr", false);
        // StreamSettings otherwise replaces high FPS and resets bitrate if the TV
        // temporarily advertises only 60 Hz while displaying the settings page.
        if (fps > 60) edit.putBoolean("checkbox_unlock_fps", true);
        return edit.commit();
    }

    static String current(Context context) {
        // Reading a card should not trigger migrations for audio, gamepads, or the UI.
        SharedPreferences prefs = PreferenceManager.getDefaultSharedPreferences(context);
        String resolution = prefs.getString("list_resolution", "1280x720");
        String fps = prefs.getString("list_fps", "60");
        String legacy = prefs.getString("list_resolution_fps", null);
        if (legacy != null && legacy.matches("(360p|720p|1080p|4K)(30|60)")) {
            resolution = legacy.substring(0, legacy.length() - 2);
            fps = legacy.substring(legacy.length() - 2);
        }
        // Normalize older resolution labels before calculating Moonlight's default bitrate.
        switch (resolution) {
            case "360p": resolution = "640x360"; break;
            case "480p": resolution = "854x480"; break;
            case "720p": resolution = "1280x720"; break;
            case "1080p": resolution = "1920x1080"; break;
            case "1440p": resolution = "2560x1440"; break;
            case "4K": resolution = "3840x2160"; break;
        }
        int kbps = prefs.getInt("seekbar_bitrate_kbps", prefs.getInt("seekbar_bitrate", 0) * 1000);
        if (kbps == 0) kbps = PreferenceConfiguration.getDefaultBitrate(resolution, fps);
        String rate = BigDecimal.valueOf(kbps, 3).stripTrailingZeros().toPlainString();

        String size;
        switch (resolution) {
            case "3840x2160": size = "4K"; break;
            case "2560x1440": size = "1440p"; break;
            case "1920x1080": size = "1080p"; break;
            case "1280x720": size = "720p"; break;
            default: size = resolution.replace('x', '×');
        }
        String codec;
        switch (prefs.getString("video_format", "auto")) {
            case "forceh265": codec = "HEVC"; break;
            case "forceav1": codec = "AV1"; break;
            case "neverh265": codec = "H.264"; break;
            default: codec = "自动";
        }
        return size + " · " + fps + " FPS · " + rate + " Mbps · " + codec;
    }
}
