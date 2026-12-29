// RemotePC TV, GPL-3.0.
package com.limelight.tv;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.nvstream.http.PairingManager.PairState;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Key the physical focus targets by host UUID. Polls must not move a user to a different PC. */
final class TvHostList extends ScrollView {
    interface Selection { void open(ComputerDetails host); }
    private final LinearLayout column;
    private final Map<String,Row> rows=new LinkedHashMap<>();
    private final float scale;
    private final Selection selection;
    private final View above, below;
    private static final int MINT=0xff58e3bb, WHITE=0xfff1f7ff, MUTED=0xffa3b8ce, DARK=0xff09242a;
    private String selectedId;

    TvHostList(Context context, float scale, View above, View below, Selection selection) {
        super(context);
        this.scale=scale;
        this.selection=selection;
        this.above=above;
        this.below=below;
        selectedId=context.getSharedPreferences("tv_home",Context.MODE_PRIVATE).getString("selectedHost",null);
        setFocusable(false);
        setVerticalScrollBarEnabled(true);
        setScrollbarFadingEnabled(false);
        setOverScrollMode(OVER_SCROLL_NEVER);
        setSmoothScrollingEnabled(false);
        column=new LinearLayout(context);
        column.setOrientation(LinearLayout.VERTICAL);
        addView(column,new LayoutParams(LayoutParams.MATCH_PARENT,LayoutParams.WRAP_CONTENT));
    }

    private int u(int n) { return Math.round(scale*n); }

    View preferred() {
        Row selected=rows.get(selectedId);
        if (selected!=null) return selected;
        for (Row r:rows.values()) if (r.host.state==ComputerDetails.State.ONLINE) return r;
        return rows.isEmpty()?above:column.getChildAt(0);
    }

    void render(List<ComputerDetails> hosts) {
        Map<String,ComputerDetails> incoming=new LinkedHashMap<>();
        for (ComputerDetails h:hosts) {
            if (h!=null && !TextUtils.isEmpty(h.uuid)) incoming.put(h.uuid,h);
        }
        boolean hadFocus=hasFocus();
        java.util.Iterator<Map.Entry<String,Row>> it=rows.entrySet().iterator();
        while (it.hasNext()) {
            Map.Entry<String,Row> pair=it.next();
            if (!incoming.containsKey(pair.getKey())) {
                column.removeView(pair.getValue());
                it.remove();
            }
        }
        Row previous=null;
        for (ComputerDetails h:incoming.values()) {
            Row row=rows.get(h.uuid);
            if (row==null) {
                row=new Row();
                row.show(h);
                rows.put(h.uuid,row);
                column.addView(row,new LinearLayout.LayoutParams(LayoutParams.MATCH_PARENT,u(76)));
                LinearLayout.LayoutParams lp=(LinearLayout.LayoutParams)row.getLayoutParams();
                lp.bottomMargin=u(6);
                row.setLayoutParams(lp);
            } else row.show(h);
        }
        for (Row row:rows.values()) {
            row.setNextFocusUpId(previous==null?above.getId():previous.getId());
            if (previous!=null) previous.setNextFocusDownId(row.getId());
            previous=row;
        }
        if (previous!=null) previous.setNextFocusDownId(below.getId());
        int target=preferred().getId();
        above.setNextFocusDownId(rows.isEmpty()?below.getId():target);
        below.setNextFocusUpId(target);
        if (hadFocus && !hasFocus()) preferred().requestFocusFromTouch();
    }

    static String address(ComputerDetails h) {
        ComputerDetails.AddressTuple addr=h.state==ComputerDetails.State.ONLINE?h.activeAddress:null;
        if (addr==null) addr=h.manualAddress;
        if (addr==null) addr=h.localAddress;
        if (addr==null) addr=h.ipv6Address;
        if (addr==null) addr=h.remoteAddress;
        if (addr==null) addr=h.activeAddress;
        if (addr==null) return "地址待确认";
        return addr.port==NvHTTP.DEFAULT_HTTP_PORT ? addr.address : addr.toString();
    }

    private final class Row extends FrameLayout {
        final TextView title, ip, state, action;
        final DisplayIcon icon;
        ComputerDetails host;
        int indicator;
        Row() {
            super(TvHostList.this.getContext());
            setId(View.generateViewId());
            setFocusable(true);
            setClickable(true);
            icon=new DisplayIcon(getContext());
            addView(icon,params(48,48,15,14));
            title=text(79,9,305,32,21,true,false);
            ip=text(79,41,305,25,16,false,false);
            state=text(384,14,134,48,17,false,true);
            action=text(523,14,121,48,18,true,true);
            setOnClickListener(v -> {
                if (host.state==ComputerDetails.State.ONLINE && host.activeAddress!=null) {
                    selectedId=host.uuid;
                    getContext().getSharedPreferences("tv_home",Context.MODE_PRIVATE)
                            .edit().putString("selectedHost",selectedId).apply();
                }
                selection.open(host);
            });
            setOnFocusChangeListener((v,focused)->{
                style(focused);
                if (focused) {
                    selectedId=host.uuid;
                    below.setNextFocusUpId(getId());
                    above.setNextFocusDownId(getId());
                    post(()->{
                        if (!hasFocus() || !isAttachedToWindow()) return;
                        int top=TvHostList.this.getScrollY();
                        int height=TvHostList.this.getHeight();
                        if (getTop()<top) TvHostList.this.scrollTo(0,getTop());
                        else if (getBottom()>top+height) TvHostList.this.scrollTo(0,getBottom()-height);
                    });
                }
            });
        }
        private LayoutParams params(int w,int h,int x,int y) {
            LayoutParams lp=new LayoutParams(u(w),u(h));
            lp.leftMargin=u(x); lp.topMargin=u(y);
            return lp;
        }
        private TextView text(int x,int y,int w,int h,int size,boolean bold,boolean end) {
            TextView view=new TextView(getContext());
            view.setTextSize(TypedValue.COMPLEX_UNIT_PX,u(size));
            view.setTypeface(Typeface.create("sans-serif",bold?Typeface.BOLD:Typeface.NORMAL));
            view.setSingleLine(); view.setEllipsize(TextUtils.TruncateAt.END);
            view.setIncludeFontPadding(false);
            view.setGravity(Gravity.CENTER_VERTICAL|(end?Gravity.RIGHT:Gravity.LEFT));
            view.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            addView(view,params(w,h,x,y));
            return view;
        }
        void show(ComputerDetails details) {
            host=details;
            boolean online=details.state==ComputerDetails.State.ONLINE && details.activeAddress!=null;
            boolean offline=details.state==ComputerDetails.State.OFFLINE;
            boolean paired=details.pairState==PairState.PAIRED;
            indicator=!online?MUTED:paired?MINT:0xffffc970;
            String name=TextUtils.isEmpty(details.name)?"未命名电脑":details.name;
            String addr=address(details);
            String presence=online?(paired?"在线 · 已配对":"在线 · 未配对"):(offline?"离线":"正在检测");
            String task=online?(paired?"连接  ›":"配对  ›"):(offline?"查看  ›":"请稍候");
            String description=name+"，"+addr+"，"+presence+"，"+task;
            if (description.contentEquals(getContentDescription()==null?"":getContentDescription())) return;
            title.setText(name); ip.setText(addr); state.setText(presence); action.setText(task);
            setContentDescription(description);
            style(isFocused());
        }
        private void style(boolean focused) {
            GradientDrawable box=new GradientDrawable();
            box.setCornerRadius(u(12));
            box.setColor(focused?MINT:0xff182d42);
            box.setStroke(Math.max(1,u(focused?2:1)),focused?WHITE:0xff294259);
            setBackground(box);
            title.setTextColor(focused?DARK:WHITE); ip.setTextColor(focused?0xff155349:MUTED);
            state.setTextColor(focused?DARK:indicator);
            action.setTextColor(focused?DARK:indicator);
            icon.color=focused?DARK:indicator; icon.invalidate();
        }
    }

    private static final class DisplayIcon extends View {
        final Paint brush=new Paint(Paint.ANTI_ALIAS_FLAG);
        int color;
        DisplayIcon(Context c) { super(c); }
        @Override protected void onDraw(Canvas canvas) {
            canvas.save();
            canvas.scale(getWidth()/48f,getHeight()/48f);
            brush.setStyle(Paint.Style.STROKE); brush.setStrokeWidth(2.5f);
            brush.setStrokeCap(Paint.Cap.ROUND); brush.setColor(color);
            canvas.drawRoundRect(5,8,43,34,4,4,brush);
            canvas.drawLine(24,34,24,40,brush);
            canvas.drawLine(16,40,32,40,brush);
            canvas.restore();
        }
    }
}
