package com.limelight.tv;

import android.annotation.TargetApi;
import android.graphics.Point;
import android.media.MediaCodecInfo;
import android.media.MediaCodecInfo.VideoCapabilities;
import android.media.MediaCodecInfo.VideoCapabilities.PerformancePoint;
import android.media.MediaCodecList;
import android.media.MediaFormat;
import android.os.Build;
import android.view.Display;

import java.util.List;
import java.util.Locale;

/** Android's display and decoder declarations. No modes are changed or codecs started. */
final class TvCapabilities {
    final boolean uhd120, uhd60, fhd120;
    final boolean hevc120, av1120, hevc60, av160;
    final String current, bestMode, hevc, av1;

    private static final String UNKNOWN = "未报告";
    private static final int UHD_WIDTH = 3840;
    private static final int UHD_HEIGHT = 2160;

    private TvCapabilities(Modes modes, Decoder h265, Decoder av01) {
        current = modes.current;
        bestMode = modes.best;
        uhd120 = modes.uhd120;
        uhd60 = modes.uhd60;
        fhd120 = modes.fhd120;
        hevc120 = h265.at120;
        av1120 = av01.at120;
        hevc60 = h265.at60;
        av160 = av01.at60;
        hevc = h265.label();
        av1 = av01.label();
    }

    static TvCapabilities inspect(Display display) {
        Modes modes = new Modes();
        Decoder hevc = new Decoder();
        Decoder av1 = new Decoder();
        if (display != null) {
            try {
                modes.read(display);
            } catch (RuntimeException ignored) {
                // A display can disappear while its modes are being queried.
            }
        }

        MediaCodecInfo[] codecs;
        try {
            codecs = new MediaCodecList(MediaCodecList.REGULAR_CODECS).getCodecInfos();
        } catch (RuntimeException ignored) {
            return new TvCapabilities(modes, hevc, av1);
        }
        for (MediaCodecInfo codec : codecs) {
            try {
                if (codec.isEncoder() || !hardwareCandidate(codec)) continue;
                for (String type : codec.getSupportedTypes()) {
                    if (MediaFormat.MIMETYPE_VIDEO_HEVC.equalsIgnoreCase(type)) {
                        hevc.check(codec, type);
                    } else if ("video/av01".equalsIgnoreCase(type)) {
                        av1.check(codec, type);
                    }
                }
            } catch (RuntimeException ignored) {
                // Malformed vendor entries must not hide other working decoders.
            }
        }
        return new TvCapabilities(modes, hevc, av1);
    }

    private static final class Modes {
        String current = UNKNOWN;
        String best = UNKNOWN;
        boolean uhd120, uhd60, fhd120;
        long bestPixels;
        float bestHz;

        @SuppressWarnings("deprecation")
        void read(Display display) {
            if (!display.isValid()) return;
            if (Build.VERSION.SDK_INT < 23) {
                // Legacy logical dimensions cannot prove an available physical mode.
                Point size = new Point();
                display.getRealSize(size);
                current = describe(size.x, size.y, display.getRefreshRate());
                return;
            }
            Display.Mode active = display.getMode();
            if (active != null) {
                current = describe(active.getPhysicalWidth(), active.getPhysicalHeight(),
                        active.getRefreshRate());
                add(active.getPhysicalWidth(), active.getPhysicalHeight(), active.getRefreshRate());
            }
            for (Display.Mode mode : display.getSupportedModes()) {
                if (mode != null) {
                    add(mode.getPhysicalWidth(), mode.getPhysicalHeight(), mode.getRefreshRate());
                }
            }
        }

        private void add(int w, int h, float hz) {
            if (!valid(w, h, hz)) return;
            // Include 59.94 / 119.88. A 144 Hz mode alone doesn't advertise 120 Hz.
            boolean uhd = w == UHD_WIDTH && h == UHD_HEIGHT;
            boolean fhd = w == 1920 && h == 1080;
            uhd120 |= uhd && Math.abs(hz - 120) < 0.5f;
            uhd60 |= uhd && Math.abs(hz - 60) < 0.5f;
            fhd120 |= fhd && Math.abs(hz - 120) < 0.5f;
            long pixels = (long) w * h;
            if (pixels > bestPixels || (pixels == bestPixels && hz > bestHz)) {
                bestPixels = pixels;
                bestHz = hz;
                String resolution = uhd ? "4K" : fhd ? "1080p" : w + " × " + h;
                best = resolution + " " + rate(hz);
            }
        }

        private static boolean valid(int w, int h, float hz) {
            return w > 0 && h > 0 && hz > 0 && !Float.isInfinite(hz);
        }

        private static String describe(int w, int h, float hz) {
            return valid(w, h, hz) ? w + " × " + h + " · " + rate(hz) : UNKNOWN;
        }

        private static String rate(float hz) {
            return Math.abs(hz - Math.round(hz)) < 0.005f
                    ? Math.round(hz) + " Hz" : String.format(Locale.ROOT, "%.2f Hz", hz);
        }
    }

    private static boolean hardwareCandidate(MediaCodecInfo codec) {
        if (Build.VERSION.SDK_INT >= 29 && (codec.isAlias() || codec.isSoftwareOnly()
                || !codec.isHardwareAccelerated())) return false;
        String name = codec.getName().toLowerCase(Locale.ROOT);
        return !name.startsWith("omx.google.") && !name.startsWith("omx.ffmpeg.")
                && !name.startsWith("c2.android.") && !name.startsWith("c2.google.")
                && !name.contains(".sw.") && !name.contains("swvdec")
                && !name.endsWith(".secure");
    }

    private static final class Decoder {
        boolean candidate, at60, at120;

        void check(MediaCodecInfo codec, String type) {
            VideoCapabilities video = codec.getCapabilitiesForType(type).getVideoCapabilities();
            if (video == null || !video.isSizeSupported(UHD_WIDTH, UHD_HEIGHT)) return;
            boolean size60 = video.areSizeAndRateSupported(UHD_WIDTH, UHD_HEIGHT, 60);
            boolean size120 = video.areSizeAndRateSupported(UHD_WIDTH, UHD_HEIGHT, 120);
            if (!size60 && !size120) return;
            candidate = true;
            if (Build.VERSION.SDK_INT >= 29) checkPoints(video, size60, size120);
        }

        @TargetApi(29)
        private void checkPoints(VideoCapabilities video, boolean size60, boolean size120) {
            List<PerformancePoint> points = video.getSupportedPerformancePoints();
            if (points == null) return;
            for (PerformancePoint point : points) {
                if (point == null) continue;
                // Never combine the size limits of one decoder with another's performance.
                at60 |= size60 && point.covers(PerformancePoint.UHD_60);
                at120 |= size120 && point.covers(PerformancePoint.UHD_120);
            }
        }

        String label() {
            if (at120) return "4K120 已声明";
            if (at60) return "4K60 已声明";
            return candidate ? "支持待测" : UNKNOWN;
        }
    }
}
