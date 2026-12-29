// RemotePC TV, 2026. GPL-3.0. Standalone launcher for the non-root Moonlight client.
package com.limelight.tv;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.hardware.input.InputManager;
import android.os.Build;
import android.os.Bundle;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.Display;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.View;
import android.view.WindowManager;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.TextView;
import android.widget.Toast;
import com.limelight.PcView;
import com.limelight.R;
import com.limelight.BuildConfig;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.preferences.AddComputerManually;
import com.limelight.preferences.StreamSettings;
import com.limelight.utils.UiHelper;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

@SuppressWarnings("deprecation")
public final class TvHomeActivity extends Activity implements InputManager.InputDeviceListener, TvHostMonitor.Listener {
    private static final int BG=0xff091420, PANEL=0xff101f2f, EDGE=0xff263c51, SEA=0xff58e3bb;
    private static final int WHITE=0xfff1f7ff, DIM=0xffadc1d6, SKY=0xff87baff, INK=0xff09242a;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private FrameLayout board;
    private InputManager inputs;
    private View add, manage, preset60, p120, f120;
    private TvHostMonitor monitor;
    private TvHostList hostList;
    private TextView count, empty, help;
    private List<ComputerDetails> hosts=Collections.emptyList();
    private boolean failed, awaitingList=true;
    private TextView profile, active, modes, h265, av1, status, pad;
    private TvCapabilities caps;
    private float scale;
    private boolean saving;

    // The stream overlay must read the active display, not the requested stream size
    // or the mode reported before the player entered fullscreen.
    public static String liveMode(Display d) {
        if (d == null || !d.isValid()) return "";
        try {
            if (Build.VERSION.SDK_INT >= 23) {
                Display.Mode m = d.getMode();
                return "\n系统显示模式  " + m.getPhysicalWidth() + " × " + m.getPhysicalHeight()
                        + "  ·  " + Math.round(m.getRefreshRate()) + " Hz";
            }
            return "\n系统刷新率  " + Math.round(d.getRefreshRate()) + " Hz";
        } catch (RuntimeException removed) { return ""; }
    }

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN);
        inputs = (InputManager)getSystemService(INPUT_SERVICE);
        monitor = new TvHostMonitor(this,this);
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(BG);
        setContentView(root);
        root.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob) -> {
            if (r <= l || b <= t) return;
            float factor = Math.min((r-l)/1280f,(b-t)/720f);
            if (board == null || scale != factor) {
                scale = factor;
                root.removeAllViews();
                board = new FrameLayout(this);
                root.addView(board,new FrameLayout.LayoutParams(u(1280),u(720),Gravity.CENTER));
                drawHome();
                update();
            }
        });
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused) getWindow().getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | View.SYSTEM_UI_FLAG_FULLSCREEN |
                View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN |
                View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_STABLE);
    }

    private int u(int units) { return Math.round(units*scale); }
    private void place(View v,int x,int y,int w,int h) {
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(u(w),u(h));
        lp.leftMargin=u(x); lp.topMargin=u(y);
        board.addView(v,lp);
    }
    private GradientDrawable box(int fill,int stroke,int radius,int thickness) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(fill); d.setCornerRadius(u(radius));
        d.setStroke(Math.max(1,u(thickness)),stroke);
        return d;
    }
    private TextView label(String s,int size,int color,boolean strong,int x,int y,int w,int h) {
        TextView v = new TextView(this);
        v.setText(s); v.setSingleLine(); v.setEllipsize(TextUtils.TruncateAt.END);
        v.setGravity(Gravity.CENTER_VERTICAL|Gravity.LEFT);
        v.setTextColor(color);
        v.setTextSize(TypedValue.COMPLEX_UNIT_PX, u(size));
        v.setTypeface(Typeface.create("sans-serif",strong ? Typeface.BOLD : Typeface.NORMAL));
        v.setIncludeFontPadding(false);
        place(v,x,y,w,h);
        return v;
    }
    private TextView right(String s,int size,int color,int x,int y,int w,int h) {
        TextView v = label(s,size,color,false,x,y,w,h);
        v.setGravity(Gravity.CENTER_VERTICAL|Gravity.RIGHT);
        return v;
    }
    private void panel(int x,int y,int w,int h,int color) {
        View v=new View(this);
        v.setBackground(box(color,EDGE,19,1)); place(v,x,y,w,h);
    }
    private View control(String title,String detail,int x,int y,int w,int h,Runnable action) {
        boolean preset = detail != null;
        View key = new View(this);
        place(key,x,y,w,h);
        key.setId(View.generateViewId());
        TextView main=label(title,preset ? 23 : 18, WHITE,true,x+8,y+(preset?14:0),w-16,preset?38:h);
        main.setGravity(Gravity.CENTER);
        TextView sub=preset ? label(detail,17,DIM,false,x+8,y+55,w-16,31) : null;
        if (sub != null) sub.setGravity(Gravity.CENTER);
        key.setContentDescription(preset ? title+"，"+detail : title);
        main.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        if (sub != null) sub.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        key.setFocusable(true);
        key.setOnClickListener(v -> { if (!saving) action.run(); });
        key.setOnFocusChangeListener((v,focused)->{
            v.setBackground(box(focused ? SEA : 0xff182d42,focused ? WHITE : 0xff31495e,13,focused?2:1));
            main.setTextColor(focused ? INK : WHITE);
            if (sub!=null) sub.setTextColor(focused ? 0xff155349 : DIM);
        });
        key.getOnFocusChangeListener().onFocusChange(key,key.isFocused());
        return key;
    }

    private void drawHome() {
        ImageView mark = new ImageView(this);
        mark.setImageResource(R.drawable.rpc_tv_icon);
        place(mark,64,32,46,46);
        label("RemotePC TV",30,WHITE,true,126,28,320,55);
        pad=right("",18,SKY,454,35,454,40);
        View settings=control("串流设置",null,936,31,134,48,()->open(StreamSettings.class));
        View gamepad=control("手柄测试",null,1082,31,134,48,()->open(PadActivity.class));
        panel(64,102,704,330,PANEL);
        label("我的电脑",24,WHITE,true,87,116,120,43);
        count=label("",17,DIM,false,211,118,255,40);
        add=control("＋ 添加 IP",null,490,115,141,46,()->open(AddComputerManually.class));
        manage=control("管理",null,643,115,106,46,()->open(PcView.class));
        empty=label("",23,WHITE,true,88,235,656,44);
        help=label("",18,DIM,false,88,282,656,38);
        empty.setGravity(Gravity.CENTER);
        help.setGravity(Gravity.CENTER);

        panel(788,102,428,330,PANEL);
        label("电视能力",22,WHITE,true,812,120,180,36);
        right("系统报告",16,DIM,991,120,201,36);
        String[] names={"当前模式","最高模式","HEVC 硬解","AV1 硬解"};
        TextView[] data = new TextView[4];
        for (int i=0;i<4;i++) {
            int y=159+39*i;
            label(names[i],18,DIM,false,812,y,108,38);
            data[i]=right("检测中",18,i>1?SEA:WHITE,918,y,274,38);
        }
        active=data[0]; modes=data[1]; h265=data[2]; av1=data[3];

        View line=new View(this); line.setBackgroundColor(EDGE); place(line,812,327,380,1);
        label("串流目标",17,SKY,false,812,339,380,29);
        profile=label("",21,WHITE,true,812,369,381,43);
        label("画质预设",22,WHITE,true,64,446,200,39);
        right("所有电脑共用   ·   选择后按确定应用",17,DIM,348,447,868,36);
        preset60=control("4K  ·  60 FPS","推荐起步    60 Mbps",64,495,276,105,()->choose(3840,60,60));
        p120=control("4K  ·  120 FPS","高帧试用    100 Mbps",356,495,276,105,()->choose(3840,120,100));
        f120=control("1080p  ·  120 FPS","优先帧率    40 Mbps",648,495,276,105,()->choose(1920,120,40));
        View f60=control("1080p  ·  60 FPS","节省带宽    20 Mbps",940,495,276,105,()->choose(1920,60,20));
        settings.setNextFocusDownId(manage.getId()); gamepad.setNextFocusDownId(manage.getId());
        manage.setNextFocusUpId(settings.getId()); add.setNextFocusUpId(settings.getId());
        manage.setNextFocusRightId(settings.getId()); settings.setNextFocusLeftId(manage.getId());
        f60.setNextFocusUpId(gamepad.getId());
        hostList=new TvHostList(this,scale,add,preset60,this::selectHost);
        place(hostList,82,174,668,246);
        renderHosts();
        status=label("正在读取电视的显示模式和解码能力…",19,SEA,false,64,608,1152,39);
        label("方向键选择    ·    确定 / A 打开    ·    返回 / B 退出",16,DIM,false,64,650,560,33);
        right("RemotePC TV "+BuildConfig.VERSION_NAME+"    ·    基于 Moonlight Android 12.2    ·    非官方版",15,DIM,610,650,606,33);
        // Some TV launchers leave the new activity in Android touch mode.
        // Start on the recommended preset only until the user has configured video.
        board.post(() -> {
            if (board.isAttachedToWindow()) {
                (TvProfiles.configured(this) ? hostList.preferred() : preset60).requestFocusFromTouch();
            }
        });
    }

    @Override public void hostsChanged(List<ComputerDetails> snapshot) {
        hosts=snapshot;
        failed=false;
        renderHosts();
    }

    @Override public void discoveryUnavailable() {
        hosts=Collections.emptyList();
        failed=true;
        renderHosts();
    }

    private void renderHosts() {
        if (hostList==null) return;
        int online=0;
        for (ComputerDetails host:hosts) if (host.state==ComputerDetails.State.ONLINE) online++;
        boolean none=hosts.isEmpty();
        count.setText(none ? (failed?"发现服务不可用":"搜索中…") : online+" 台在线  /  共 "+hosts.size()+" 台");
        empty.setText(failed?"暂时无法搜索电脑":"正在查找局域网内的电脑");
        help.setText(failed?"请检查网络，或选择「管理」重试":"请在电脑上运行 Sunshine，也可选择「添加 IP」手动连接");
        empty.setVisibility(none?View.VISIBLE:View.GONE);
        help.setVisibility(none?View.VISIBLE:View.GONE);
        hostList.render(hosts);
        View first=hostList.preferred();
        manage.setNextFocusDownId(none?preset60.getId():first.getId());
        p120.setNextFocusUpId(first.getId());
        f120.setNextFocusUpId(first.getId());
        if (awaitingList && !none) {
            awaitingList=false;
            if (add.hasFocus() && TvProfiles.configured(this)) first.requestFocusFromTouch();
        }
    }

    private void selectHost(ComputerDetails host) {
        if (saving) return;
        if (host.state==ComputerDetails.State.OFFLINE) {
            new AlertDialog.Builder(this).setTitle("电脑离线")
                    .setMessage("请检查电脑电源和 Sunshine。也可以在「管理」中长按电脑，查看唤醒或移除选项。")
                    .setNegativeButton("返回",null).setPositiveButton("管理电脑",(d,w)->open(PcView.class)).show();
        } else if (host.state!=ComputerDetails.State.ONLINE || host.activeAddress==null) {
            Toast.makeText(this,"正在检测电脑，请稍后重试",Toast.LENGTH_SHORT).show();
        } else startActivity(TvHostRequest.forHost(this,host));
    }

    private void open(Class<?> target) { startActivity(new Intent(this,target)); }

    private void update() {
        if (board==null) return;
        profile.setText(TvProfiles.current(this));
        refreshPad();
        if (caps==null) return;
        active.setText(caps.current); modes.setText(caps.bestMode);
        h265.setText(caps.hevc); av1.setText(caps.av1);
        if (caps.uhd120 && (caps.hevc120 || caps.av1120))
            status.setText("系统已报告 4K120 显示和解码能力。请用游戏中的渲染帧数与系统显示模式验证。");
        else if (caps.uhd120)
            status.setText("系统有 4K120 显示模式，硬解能力待测。建议先试 4K 60 FPS。");
        else if (caps.fhd120)
            status.setText("系统未列出 4K 120 Hz 模式。追求高帧率可先试 1080p 120 FPS。");
        else
            status.setText("系统未列出 4K 120 Hz 模式。先试 4K 60 FPS，卡顿时可切到 1080p。");
    }

    private void choose(int width,int fps,int mbps) {
        boolean uhd=width==3840, fast=fps==120;
        boolean hevc=caps!=null && (fast?caps.hevc120:caps.hevc60);
        boolean avOne=caps!=null && (fast?caps.av1120:caps.av160);
        String codec=!uhd ? "auto" : hevc ? "hevc" : avOne ? "av1" : "auto";
        Runnable apply=()->{
            saving=true;
            worker.execute(()->{
                boolean ok=TvProfiles.apply(getApplicationContext(),width,uhd?2160:1080,fps,mbps,codec);
                runOnUiThread(()->{
                    saving=false;
                    if (isDestroyed() || isFinishing()) return;
                    update();
                    if (ok) hostList.preferred().requestFocusFromTouch();
                    Toast.makeText(this,ok ? "已保存，新串流会使用此设置" : "未能保存设置，请检查可用空间",Toast.LENGTH_SHORT).show();
                });
            });
        };
        if (fast && (caps==null || (uhd ? !caps.uhd120 || !(hevc || avOne) : !caps.fhd120))) {
            new AlertDialog.Builder(this).setTitle("试用 120 FPS？")
                .setMessage("系统尚未确认此档可完整显示。串流中请查看渲染帧数和系统显示模式。若画面卡顿或仍是 60 Hz，请改回 60 FPS。")
                .setNegativeButton("取消",null).setPositiveButton("试用",(d,which)->apply.run()).show();
        } else apply.run();
    }

    @Override protected void onResume() {
        super.onResume();
        UiHelper.showDecoderCrashDialog(this);
        monitor.resume();
        if (inputs!=null) inputs.registerInputDeviceListener(this,null);
        update();
        Display screen=getWindowManager().getDefaultDisplay();
        worker.execute(()->{
            TvCapabilities results=TvCapabilities.inspect(screen);
            runOnUiThread(()->{
                if (!isDestroyed() && !isFinishing()) { caps=results; update(); }
            });
        });
    }
    @Override protected void onPause() {
        monitor.pause();
        if (inputs!=null) inputs.unregisterInputDeviceListener(this);
        super.onPause();
    }
    @Override protected void onDestroy() { monitor.destroy(); worker.shutdown(); super.onDestroy(); }
    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        if (event.getKeyCode()==KeyEvent.KEYCODE_BUTTON_B) {
            if (event.getAction()==KeyEvent.ACTION_UP && !event.isCanceled()) finish();
            return true;
        }
        return super.dispatchKeyEvent(event);
    }
    private void refreshPad() { if (pad!=null) pad.setText(PadActivity.summary(this)); }
    @Override public void onInputDeviceAdded(int id) { refreshPad(); }
    @Override public void onInputDeviceRemoved(int id) { refreshPad(); }
    @Override public void onInputDeviceChanged(int id) { refreshPad(); }
}
