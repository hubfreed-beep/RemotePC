package com.limelight.tv;

import android.app.Activity;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Typeface;
import android.hardware.input.InputManager;
import android.os.Bundle;
import android.text.TextPaint;
import android.text.TextUtils;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.Window;
import android.view.WindowManager;

import static android.view.KeyEvent.*;
import static android.view.MotionEvent.*;

/** Local input test. No stream or host connection is required. */
public final class PadActivity extends Activity implements InputManager.InputDeviceListener {
    private static final String NO_PAD = "未检测到手柄";
    private static final int NONE = Integer.MIN_VALUE;
    private static final int BG = 0xff091420, CARD = 0xff101f2f, LINE = 0xff263c51;
    private static final int WHITE = 0xfff1f7ff, MUTED = 0xffa3b8ce;
    private static final int MINT = 0xff58e3bb, BLUE = 0xff87baff;
    private InputManager inputs;
    private Panel panel;
    private int current = NONE;
    private final boolean[] keys = new boolean[KeyEvent.getMaxKeyCode() + 1];
    private float lx, ly, rx, ry, lt, rt, hatX, hatY;
    private final Runnable exit = this::finish;

    private static boolean isPad(InputDevice d) {
        return d != null && !d.isVirtual() && (d.supportsSource(InputDevice.SOURCE_GAMEPAD)
                || d.supportsSource(InputDevice.SOURCE_JOYSTICK));
    }

    private static InputDevice firstPad(InputManager manager) {
        if (manager != null) {
            for (int id : manager.getInputDeviceIds()) {
                InputDevice d = manager.getInputDevice(id);
                if (isPad(d)) return d;
            }
        }
        return null;
    }

    private static String name(InputDevice d) {
        if (d == null) return NO_PAD;
        String label = d.getName().trim();
        return label.isEmpty() ? "游戏手柄" : label;
    }

    public static String summary(Context context) {
        return name(firstPad((InputManager) context.getSystemService(Context.INPUT_SERVICE)));
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        requestWindowFeature(Window.FEATURE_NO_TITLE);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN
                | WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        inputs = (InputManager) getSystemService(INPUT_SERVICE);
        panel = new Panel(this);
        setContentView(panel);
    }

    @Override protected void onResume() {
        super.onResume();
        inputs.registerInputDeviceListener(this, null);
        select(firstPad(inputs));
    }

    @Override protected void onPause() {
        inputs.unregisterInputDeviceListener(this);
        reset();
        super.onPause();
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused) {
            getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
                    | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                    | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                    | View.SYSTEM_UI_FLAG_LAYOUT_STABLE);
        } else if (panel != null) reset();
    }

    private void reset() {
        panel.removeCallbacks(exit);
        java.util.Arrays.fill(keys, false);
        lx = ly = rx = ry = lt = rt = hatX = hatY = 0;
        panel.invalidate();
    }

    private void select(InputDevice d) {
        reset();
        current = d != null ? d.getId() : NONE;
        panel.setName(name(d));
    }

    @Override public void onInputDeviceAdded(int id) {
        if (current == NONE) select(firstPad(inputs));
    }

    @Override public void onInputDeviceRemoved(int id) {
        if (current == id) select(firstPad(inputs));
    }

    @Override public void onInputDeviceChanged(int id) {
        if (current == id || current == NONE) {
            InputDevice d = inputs.getInputDevice(id);
            select(isPad(d) ? d : firstPad(inputs));
        }
    }

    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        int code = event.getKeyCode();
        if (code == KEYCODE_BACK || code == KEYCODE_ESCAPE) {
            if (event.getAction() == KeyEvent.ACTION_UP && !event.isCanceled()) finish();
            return true;
        }
        InputDevice d = event.getDevice();
        if (!isPad(d) || !(KeyEvent.isGamepadButton(code) || (code >= KEYCODE_DPAD_UP
                && code <= KEYCODE_DPAD_RIGHT))) return super.dispatchKeyEvent(event);
        if (current != d.getId()) select(d);
        boolean down = event.getAction() == KeyEvent.ACTION_DOWN;
        if (keys[code] != down) {
            keys[code] = down;
            // Short B presses are test input. Controllers without Back can hold B to leave.
            if (code == KEYCODE_BUTTON_B) {
                panel.removeCallbacks(exit);
                if (down) panel.postDelayed(exit, 1200);
            }
            panel.postInvalidateOnAnimation();
        }
        return true;
    }

    private static float stick(MotionEvent e, int axis) {
        return Math.max(-1f, Math.min(1f, e.getAxisValue(axis)));
    }

    private static float trigger(InputDevice d, MotionEvent e, int axis, int fallback) {
        InputDevice.MotionRange range = d.getMotionRange(axis);
        if (range == null) range = d.getMotionRange(fallback);
        if (range == null || range.getRange() <= 0) return 0;
        float level = (e.getAxisValue(range.getAxis()) - range.getMin()) / range.getRange();
        return Math.max(0f, Math.min(1f, level));
    }

    @Override public boolean dispatchGenericMotionEvent(MotionEvent e) {
        if (e.getActionMasked() != MotionEvent.ACTION_MOVE || !e.isFromSource(InputDevice.SOURCE_JOYSTICK))
            return super.dispatchGenericMotionEvent(e);
        InputDevice d = e.getDevice();
        if (!isPad(d)) return super.dispatchGenericMotionEvent(e);
        float x = stick(e, AXIS_X), y = stick(e, AXIS_Y);
        boolean standard = d.getMotionRange(AXIS_Z) != null && d.getMotionRange(AXIS_RZ) != null;
        float u = stick(e, standard ? AXIS_Z : AXIS_RX), v = stick(e, standard ? AXIS_RZ : AXIS_RY);
        float l = trigger(d, e, AXIS_LTRIGGER, AXIS_BRAKE);
        float r = trigger(d, e, AXIS_RTRIGGER, AXIS_GAS);
        float hx = stick(e, AXIS_HAT_X), hy = stick(e, AXIS_HAT_Y);
        // Ignore small resting drift from another controller while testing this one.
        if (current != d.getId()) {
            if (Math.abs(x) + Math.abs(y) + Math.abs(u) + Math.abs(v)
                    + l + r + Math.abs(hx) + Math.abs(hy) < .35f) return true;
            select(d);
        }
        lx = x; ly = y; rx = u; ry = v; lt = l; rt = r; hatX = hx; hatY = hy;
        panel.postInvalidateOnAnimation();
        return true;
    }

    private final class Panel extends View {
        private final TextPaint p = new TextPaint(Paint.ANTI_ALIAS_FLAG);
        private final Path arrow = new Path();
        private String device = NO_PAD;

        Panel(Context context) {
            super(context);
            setBackgroundColor(BG);
            arrow.moveTo(-13, 7);
            arrow.lineTo(0, -6);
            arrow.lineTo(13, 7);
        }

        void setName(String name) {
            p.setTextSize(28);
            p.setTypeface(Typeface.DEFAULT_BOLD);
            device = TextUtils.ellipsize(name, p, 800, TextUtils.TruncateAt.END).toString();
        }

        private void fill(int color) {
            p.setColor(color);
            p.setStyle(Paint.Style.FILL);
        }

        private void box(Canvas c, float x, float y, float w, float h, float radius, int color) {
            fill(color);
            c.drawRoundRect(x, y, x + w, y + h, radius, radius, p);
        }

        private void text(Canvas c, String s, float x, float y, float size, int color, boolean bold) {
            fill(color);
            p.setTextSize(size);
            p.setTypeface(bold ? Typeface.DEFAULT_BOLD : Typeface.DEFAULT);
            p.setTextAlign(Paint.Align.CENTER);
            c.drawText(s, x, y - (p.ascent() + p.descent()) / 2, p);
        }

        private void button(Canvas c, float x, float y, float w, String s, int code, int accent) {
            box(c, x - w / 2, y - 32, w, 64, 16, keys[code] ? accent : LINE);
            text(c, s, x, y, 27, keys[code] ? BG : WHITE, true);
        }

        private void shoulder(Canvas c, boolean left) {
            int color = left ? MINT : BLUE;
            int key = left ? KEYCODE_BUTTON_L2 : KEYCODE_BUTTON_R2;
            float value = left ? lt : rt;
            if (value == 0 && keys[key]) value = 1;
            button(c, left ? 182 : 1418, 239, 144, left ? "LB" : "RB",
                    left ? KEYCODE_BUTTON_L1 : KEYCODE_BUTTON_R1, color);
            text(c, left ? "LT" : "RT", left ? 310 : 1290, 239, 29, color, true);
            text(c, Math.round(100 * value) + "%", left ? 696 : 904, 239, 28, WHITE, true);
            box(c, left ? 352 : 967, 230, 281, 18, 9, LINE);
            if (value > 0) box(c, left ? 352 : 1248 - 281 * value, 230, 281 * value, 18, 9, color);
        }

        private void analog(Canvas c, boolean left) {
            int color = left ? MINT : BLUE;
            int x = left ? 257 : 1343;
            float dx = left ? lx : rx, dy = left ? ly : ry;
            boolean pressed = keys[left ? KEYCODE_BUTTON_THUMBL : KEYCODE_BUTTON_THUMBR];
            fill(pressed ? color : LINE);
            c.drawCircle(x, 449, 121, p);
            fill(BG);
            c.drawCircle(x, 449, 116, p);
            fill(LINE);
            p.setStrokeWidth(3);
            c.drawLine(x - 116, 449, x + 116, 449, p);
            c.drawLine(x, 333, x, 565, p);
            p.setStyle(Paint.Style.STROKE);
            c.drawCircle(x, 449, 76, p);
            float scale = 76f / Math.max(1f, (float) Math.hypot(dx, dy));
            float px = x + dx * scale, py = 449 + dy * scale;
            fill(pressed ? WHITE : color);
            c.drawCircle(px, py, 39, p);
            text(c, left ? "LS" : "RS", px, py, 26, BG, true);
            String label = left ? "左摇杆" : "右摇杆";
            text(c, pressed ? label + "已按下" : label, x, 619, 30, pressed ? color : WHITE, true);
            text(c, "X " + Math.round(dx * 100) + "%    Y " + Math.round(dy * 100) + "%",
                    x, 672, 24, MUTED, false);
        }

        private void direction(Canvas c, int degrees, boolean down) {
            c.save();
            c.translate(602, 449);
            c.rotate(degrees);
            box(c, -35, -117, 70, 82, 12, down ? MINT : LINE);
            c.translate(0, -80);
            fill(down ? BG : WHITE);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(6);
            p.setStrokeCap(Paint.Cap.ROUND);
            p.setStrokeJoin(Paint.Join.ROUND);
            c.drawPath(arrow, p);
            c.restore();
        }

        private void face(Canvas c, int x, int y, String letter, int key, int color) {
            fill(keys[key] ? color : LINE);
            c.drawCircle(x, y, 39, p);
            text(c, letter, x, y, 32, keys[key] ? BG : color, true);
        }

        private void clusters(Canvas c) {
            boolean up = keys[KEYCODE_DPAD_UP] || hatY < -.5f;
            boolean down = keys[KEYCODE_DPAD_DOWN] || hatY > .5f;
            boolean left = keys[KEYCODE_DPAD_LEFT] || hatX < -.5f;
            boolean right = keys[KEYCODE_DPAD_RIGHT] || hatX > .5f;
            box(c, 568, 415, 68, 68, 10, LINE);
            direction(c, 0, up);
            direction(c, 90, right);
            direction(c, 180, down);
            direction(c, 270, left);
            String pad = (left ? "左" : "") + (right ? "右" : "") + (up ? "上" : "") + (down ? "下" : "");
            text(c, "方向键", 602, 619, 30, WHITE, true);
            text(c, pad.isEmpty() ? "未按下" : pad, 602, 672, 25, pad.isEmpty() ? MUTED : MINT, false);
            face(c, 998, 364, "Y", KEYCODE_BUTTON_Y, 0xffffce70);
            face(c, 913, 449, "X", KEYCODE_BUTTON_X, BLUE);
            face(c, 1083, 449, "B", KEYCODE_BUTTON_B, 0xffff8d87);
            face(c, 998, 534, "A", KEYCODE_BUTTON_A, MINT);
            String buttons = (keys[KEYCODE_BUTTON_A] ? "A  " : "") + (keys[KEYCODE_BUTTON_B] ? "B  " : "")
                    + (keys[KEYCODE_BUTTON_X] ? "X  " : "") + (keys[KEYCODE_BUTTON_Y] ? "Y" : "");
            text(c, "动作键", 998, 619, 30, WHITE, true);
            text(c, buttons.isEmpty() ? "未按下" : buttons.trim(), 998, 672, 25, buttons.isEmpty() ? MUTED : BLUE, false);
        }

        @Override protected void onDraw(Canvas c) {
            super.onDraw(c);
            float scale = Math.min(getWidth() / 1600f, getHeight() / 900f);
            c.save();
            c.translate((getWidth() - 1600 * scale) / 2f, (getHeight() - 900 * scale) / 2f);
            c.scale(scale, scale);
            text(c, "手柄检测", 180, 81, 52, WHITE, true);
            String hint = current == NONE ? "请用蓝牙或 USB 将手柄连接到电视" : "转动两个摇杆，依次按下各个按键和扳机";
            p.setTextSize(26);
            p.setTypeface(Typeface.DEFAULT);
            text(c, hint, 76 + p.measureText(hint) / 2, 137, 26, MUTED, false);
            int status = current == NONE ? 0xffffce70 : MINT;
            p.setTextSize(28);
            p.setTypeface(Typeface.DEFAULT_BOLD);
            float width = p.measureText(device);
            text(c, device, 1524 - width / 2, 89, 28, status, true);
            fill(status);
            c.drawCircle(1500 - width, 89, 8, p);
            for (int x = 76; x <= 818; x += 742) {
                box(c, x, 174, 706, 551, 28, CARD);
                box(c, x + 33, 299, 640, 2, 1, LINE);
            }
            shoulder(c, true);
            shoulder(c, false);
            analog(c, true);
            analog(c, false);
            clusters(c);
            button(c, 193, 800, 234, "视图   SELECT", KEYCODE_BUTTON_SELECT, MINT);
            button(c, 447, 800, 234, "菜单   START", KEYCODE_BUTTON_START, BLUE);
            text(c, "按返回键或长按 B 退出检测", 1350, 800, 27, MUTED, false);
            c.restore();
        }
    }
}
