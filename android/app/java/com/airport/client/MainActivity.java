package com.airport.client;

import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.io.File;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.TreeMap;

public class MainActivity extends Activity implements Fetch.Cb {

    static final int BG = 0xFF0B0E13, CARD = 0xFF151A22, CARD2 = 0xFF1B212B;
    static final int TXT = 0xFFF2F4F8, SUB = 0xFF7C8798, ACCENT = 0xFF2F7BFF;
    static final int GREEN = 0xFF30D158, RED = 0xFFFF453A, LINE = 0xFF232A36;

    LinearLayout content;
    LinearLayout navBar;
    TextView[] navItems;
    int page = 0;

    // 概览
    TextView ovState, ovNode, ovMeta, ovSpeed;
    TextView btnToggle;

    // 节点
    LinearLayout nodeList;
    TextView nodeHead;

    // 获取
    TextView btnFetch, fetchStage, fetchPct, logView;
    ProgressBar bar;
    LinearLayout logBox;
    ScrollView logScroll;
    String subUrl = "";

    // 设置
    TextView setAuto, subText;

    List<Node> nodes = new ArrayList<>();
    Handler ui = new Handler(Looper.getMainLooper());
    SimpleDateFormat hf = new SimpleDateFormat("HH:mm:ss", Locale.CHINA);
    static final int REQ_VPN = 1001;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        try {
            getWindow().setStatusBarColor(BG);
            getWindow().setNavigationBarColor(BG);
        } catch (Exception ignored) {
        }
        buildUi();
        nodes = Nodes.load(this);
        refreshOverview();
        renderNodes();
        startTicker();
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"}, 2001);
            } catch (Exception ignored) {
            }
        }
    }

    // ---------------- 基础绘制工具 ----------------

    int dp(float v) {
        return (int) (v * getResources().getDisplayMetrics().density + 0.5f);
    }

    GradientDrawable bg(int color, float radius) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(color);
        g.setCornerRadius(dp(radius));
        return g;
    }

    GradientDrawable bgStroke(int color, float radius, int strokeColor, float w) {
        GradientDrawable g = bg(color, radius);
        g.setStroke(dp(w), strokeColor);
        return g;
    }

    TextView tv(String text, int size, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(text);
        t.setTextSize(size);
        t.setTextColor(color);
        if (bold) t.setTypeface(null, 1);
        return t;
    }

    LinearLayout.LayoutParams lp(int w, int h) {
        return new LinearLayout.LayoutParams(w, h);
    }

    View card(LinearLayout inner, float pad) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setBackground(bg(CARD, 16));
        int p = dp(pad);
        box.setPadding(p, p, p, p);
        box.addView(inner);
        return box;
    }

    TextView button(String text, int bgColor, int textColor) {
        TextView t = tv(text, 16, textColor, true);
        t.setGravity(Gravity.CENTER);
        t.setBackground(bg(bgColor, 12));
        t.setPadding(dp(16), dp(14), dp(16), dp(14));
        return t;
    }

    // ---------------- 界面 ----------------

    void buildUi() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(BG);
        root.setFitsSystemWindows(true);

        LinearLayout head = new LinearLayout(this);
        head.setOrientation(LinearLayout.HORIZONTAL);
        head.setGravity(Gravity.CENTER_VERTICAL);
        int hp = dp(18);
        head.setPadding(hp, dp(14), hp, dp(6));
        TextView title = tv("AirPort", 22, TXT, true);
        head.addView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        TextView ver = tv("1.0.0", 12, SUB, false);
        head.addView(ver);
        root.addView(head);

        content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        root.addView(content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));

        navBar = new LinearLayout(this);
        navBar.setOrientation(LinearLayout.HORIZONTAL);
        navBar.setBackgroundColor(0xFF0E1219);
        navBar.setPadding(dp(6), dp(6), dp(6), dp(8));
        String[] tabs = {"概览", "节点", "获取", "设置"};
        navItems = new TextView[tabs.length];
        for (int i = 0; i < tabs.length; i++) {
            final int idx = i;
            TextView t = tv(tabs[i], 13, SUB, false);
            t.setGravity(Gravity.CENTER);
            t.setPadding(0, dp(10), 0, dp(10));
            t.setOnClickListener(new View.OnClickListener() {
                public void onClick(View v) {
                    switchPage(idx);
                }
            });
            navBar.addView(t, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
            navItems[i] = t;
        }
        root.addView(navBar);
        setContentView(root);

        buildOverview();
        switchPage(0);
    }

    void switchPage(int i) {
        page = i;
        for (int k = 0; k < navItems.length; k++) {
            navItems[k].setTextColor(k == i ? ACCENT : SUB);
            navItems[k].setTypeface(null, k == i ? 1 : 0);
        }
        content.removeAllViews();
        switch (i) {
            case 0:
                content.addView(pageOverview());
                refreshOverview();
                break;
            case 1:
                content.addView(pageNodes());
                renderNodes();
                break;
            case 2:
                content.addView(pageFetch());
                break;
            default:
                content.addView(pageSettings());
                break;
        }
    }

    ScrollView scroll(View inner) {
        ScrollView s = new ScrollView(this);
        s.addView(inner);
        return s;
    }

    // ---------------- 概览 ----------------

    View pageOverview() {
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setPadding(dp(16), dp(6), dp(16), dp(16));

        LinearLayout hero = new LinearLayout(this);
        hero.setOrientation(LinearLayout.VERTICAL);
        ovState = tv("未连接", 13, SUB, false);
        ovNode = tv("—", 26, TXT, true);
        ovNode.setPadding(0, dp(8), 0, dp(2));
        ovMeta = tv("点击下方按钮开始代理", 13, SUB, false);
        hero.addView(ovState);
        hero.addView(ovNode);
        hero.addView(ovMeta);
        LinearLayout heroWrap = new LinearLayout(this);
        heroWrap.setOrientation(LinearLayout.VERTICAL);
        heroWrap.setPadding(dp(18), dp(18), dp(18), dp(18));
        heroWrap.setBackground(bg(CARD, 18));
        heroWrap.addView(hero);
        col.addView(heroWrap);

        ovSpeed = tv("0 KB/s · 实时速度", 15, TXT, true);
        ovSpeed.setPadding(0, dp(18), 0, dp(6));
        col.addView(ovSpeed);

        btnToggle = button("启动代理", ACCENT, Color.WHITE);
        btnToggle.setTextSize(18);
        btnToggle.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                toggle();
            }
        });
        LinearLayout.LayoutParams bp = lp(ViewGroup.LayoutParams.MATCH_PARENT, dp(58));
        bp.topMargin = dp(10);
        col.addView(btnToggle, bp);

        TextView regionTitle = tv("按地区选择最快节点", 13, SUB, false);
        regionTitle.setPadding(0, dp(24), 0, dp(8));
        col.addView(regionTitle);
        col.addView(regionRow());

        return scroll(col);
    }

    View regionRow() {
        HorizontalScrollView h = new HorizontalScrollView(this);
        h.setHorizontalScrollBarEnabled(false);
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        final TreeMap<String, Node> best = new TreeMap<>();
        for (Node n : nodes) {
            String c = n.country.length() == 0 ? "XX" : n.country;
            Node cur = best.get(c);
            if (cur == null || n.speed > cur.speed) best.put(c, n);
        }
        for (Map.Entry<String, Node> e : best.entrySet()) {
            final Node n = e.getValue();
            TextView chip = tv(e.getKey() + " · " + Math.round(n.speed) + "K", 12, TXT, false);
            chip.setBackground(bgStroke(CARD2, 14, LINE, 1));
            chip.setPadding(dp(12), dp(8), dp(12), dp(8));
            LinearLayout.LayoutParams p = lp(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            p.rightMargin = dp(8);
            chip.setOnClickListener(new View.OnClickListener() {
                public void onClick(View v) {
                    Prefs.setSelectedNode(MainActivity.this, n.name);
                    toast("已选择 " + n.name);
                    if (AirportService.active) sendAction(AirportService.ACTION_STOP, true);
                    refreshOverview();
                }
            });
            row.addView(chip, p);
        }
        if (best.isEmpty()) {
            TextView t = tv("先到「获取」页拉取节点", 12, SUB, false);
            row.addView(t);
        }
        h.addView(row);
        return h;
    }

    void toggle() {
        if (AirportService.active) {
            sendAction(AirportService.ACTION_STOP, false);
            btnToggle.setText("启动中…");
            ui.postDelayed(new Runnable() {
                public void run() {
                    refreshOverview();
                }
            }, 700);
            return;
        }
        if (nodes.isEmpty()) {
            toast("还没有节点，先去「获取」拉取");
            switchPage(2);
            return;
        }
        Intent prep = VpnService.prepare(this);
        if (prep != null) {
            startActivityForResult(prep, REQ_VPN);
        } else {
            sendAction(AirportService.ACTION_START, false);
        }
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == REQ_VPN) {
            if (res == RESULT_OK) sendAction(AirportService.ACTION_START, false);
            else toast("未授权 VPN 权限");
        }
    }

    void sendAction(String action, boolean interim) {
        Intent i = new Intent(this, AirportService.class);
        i.setAction(action);
        if (Build.VERSION.SDK_INT >= 26) startForegroundService(i);
        else startService(i);
        if (!interim) {
            ui.postDelayed(new Runnable() {
                public void run() {
                    refreshOverview();
                }
            }, 900);
        }
    }

    void refreshOverview() {
        if (ovState == null) return;
        boolean on = AirportService.active;
        ovState.setText(on ? "● 已连接 · 本地 198.18.0.1:7891" : "○ 未连接");
        ovState.setTextColor(on ? GREEN : SUB);
        String cur = AirportService.currentName;
        if (cur == null || cur.length() == 0) cur = Prefs.selectedNode(this);
        if (cur == null || cur.length() == 0) {
            Node first = nodes.isEmpty() ? null : nodes.get(0);
            cur = first == null ? "—" : first.name;
        }
        ovNode.setText(cur);
        int d = AirportService.currentDelay;
        Node found = null;
        for (Node n : nodes) if (n.name.equals(cur)) found = n;
        if (found != null) d = found.delay;
        String country = found == null ? "" : found.country;
        ovMeta.setText(country.length() > 0 ? country + " · 延迟 " + (d > 0 ? d + " ms" : "—")
                : "点击下方按钮开始代理");
        btnToggle.setText(on ? "停止代理" : "启动代理");
        btnToggle.setBackground(bg(on ? RED : ACCENT, 12));
    }

    void startTicker() {
        ui.postDelayed(new Runnable() {
            public void run() {
                if (page == 0) {
                    if (ovSpeed != null) {
                        double sp = AirportService.active ? AirportService.currentSpeed : 0;
                        if (sp <= 0 && AirportService.active) sp = 0;
                        ovSpeed.setText((AirportService.active ? String.format(Locale.ROOT, "%.0f", sp) : "0")
                                + " KB/s · 实时速度");
                    }
                    refreshOverview();
                    if (btnToggle != null) {
                        btnToggle.setEnabled(true);
                    }
                }
                ui.postDelayed(this, 1500);
            }
        }, 800);
    }

    // ---------------- 节点 ----------------

    View pageNodes() {
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setPadding(dp(14), dp(4), dp(14), dp(8));

        LinearLayout head = new LinearLayout(this);
        head.setOrientation(LinearLayout.HORIZONTAL);
        head.setGravity(Gravity.CENTER_VERTICAL);
        nodeHead = tv("可用节点 " + nodes.size(), 13, SUB, false);
        head.addView(nodeHead, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        TextView sort = button("按速度排序", CARD2, TXT);
        sort.setTextSize(12);
        sort.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                java.util.Collections.sort(nodes, new java.util.Comparator<Node>() {
                    public int compare(Node a, Node b) {
                        return Double.compare(b.speed, a.speed);
                    }
                });
                renderNodes();
            }
        });
        head.addView(sort);
        col.addView(head);

        ScrollView sc = new ScrollView(this);
        nodeList = new LinearLayout(this);
        nodeList.setOrientation(LinearLayout.VERTICAL);
        sc.addView(nodeList);
        col.addView(sc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));
        return col;
    }

    void renderNodes() {
        if (nodeList == null) return;
        nodeList.removeAllViews();
        if (nodeHead != null) nodeHead.setText("可用节点 " + nodes.size());
        for (final Node n : nodes) {
            LinearLayout row = new LinearLayout(this);
            row.setOrientation(LinearLayout.HORIZONTAL);
            row.setGravity(Gravity.CENTER_VERTICAL);
            row.setPadding(dp(12), dp(12), dp(12), dp(12));
            row.setBackground(bg(CARD, 12));

            LinearLayout left = new LinearLayout(this);
            left.setOrientation(LinearLayout.VERTICAL);
            TextView name = tv(n.name, 15, TXT, true);
            TextView meta = tv((n.country.length() > 0 ? n.country : "未知") + " · " + n.type + " · " + n.server, 11, SUB, false);
            left.addView(name);
            left.addView(meta);
            row.addView(left, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));

            LinearLayout right = new LinearLayout(this);
            right.setOrientation(LinearLayout.VERTICAL);
            right.setGravity(Gravity.END);
            TextView sp = tv(Math.round(n.speed) + " KB/s", 13, n.speed >= 100 ? GREEN : SUB, true);
            TextView dl = tv(n.delay > 0 ? n.delay + " ms" : "—", 11, SUB, false);
            sp.setGravity(Gravity.END);
            dl.setGravity(Gravity.END);
            right.addView(sp);
            right.addView(dl);
            row.addView(right);

            LinearLayout.LayoutParams rp = lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            rp.bottomMargin = dp(8);
            row.setOnClickListener(new View.OnClickListener() {
                public void onClick(View v) {
                    Prefs.setSelectedNode(MainActivity.this, n.name);
                    toast("已切换到 " + n.name);
                    refreshOverview();
                }
            });
            nodeList.addView(row, rp);
        }
        if (nodes.isEmpty()) {
            TextView t = tv("还没有节点，去「获取」页点击获取免费节点", 13, SUB, false);
            t.setPadding(dp(4), dp(20), dp(4), dp(20));
            nodeList.addView(t);
        }
    }

    // ---------------- 获取 ----------------

    View pageFetch() {
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setPadding(dp(16), dp(6), dp(16), dp(8));

        btnFetch = button("获取免费节点", ACCENT, Color.WHITE);
        btnFetch.setTextSize(17);
        btnFetch.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                if (Fetch.running) {
                    toast("正在获取中…");
                    return;
                }
                logView.setText("");
                appendLog("开始获取免费节点");
                Fetch.run(MainActivity.this, MainActivity.this);
            }
        });
        col.addView(btnFetch, lp(ViewGroup.LayoutParams.MATCH_PARENT, dp(54)));

        LinearLayout prog = new LinearLayout(this);
        prog.setOrientation(LinearLayout.HORIZONTAL);
        prog.setGravity(Gravity.CENTER_VERTICAL);
        prog.setPadding(0, dp(14), 0, dp(4));
        bar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        bar.setMax(100);
        bar.setProgress(0);
        prog.addView(bar, new LinearLayout.LayoutParams(0, dp(10), 1));
        fetchPct = tv("0%", 20, TXT, true);
        fetchPct.setPadding(dp(12), 0, 0, 0);
        prog.addView(fetchPct);
        col.addView(prog);

        fetchStage = tv("等待开始", 12, SUB, false);
        col.addView(fetchStage);

        subText = tv("", 11, SUB, false);
        subText.setPadding(0, dp(8), 0, 0);
        col.addView(subText);

        logScroll = new ScrollView(this);
        logView = tv("", 11, 0xFF9AA5B6, false);
        logView.setPadding(dp(10), dp(10), dp(10), dp(10));
        logView.setBackground(bg(0xFF0F141B, 10));
        logView.setTextIsSelectable(true);
        logScroll.addView(logView);
        col.addView(logScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));
        return col;
    }

    void appendLog(String s) {
        if (logView == null) return;
        logView.append(s + "\n");
        if (logScroll != null) {
            logScroll.post(new Runnable() {
                public void run() {
                    logScroll.fullScroll(View.FOCUS_DOWN);
                }
            });
        }
    }

    // ---------------- 设置 ----------------

    View pageSettings() {
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setPadding(dp(16), dp(6), dp(16), dp(16));

        LinearLayout c1 = new LinearLayout(this);
        c1.setOrientation(LinearLayout.HORIZONTAL);
        c1.setGravity(Gravity.CENTER_VERTICAL);
        LinearLayout txt = new LinearLayout(this);
        txt.setOrientation(LinearLayout.VERTICAL);
        txt.addView(tv("自动切换最快节点", 15, TXT, true));
        txt.addView(tv("运行中延迟超过阈值自动切换", 11, SUB, false));
        c1.addView(txt, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1));
        setAuto = tv(Prefs.autoSwitch(this) ? "开" : "关", 14, Prefs.autoSwitch(this) ? GREEN : SUB, true);
        setAuto.setBackground(bg(CARD2, 10));
        setAuto.setPadding(dp(14), dp(8), dp(14), dp(8));
        setAuto.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                boolean v2 = !Prefs.autoSwitch(MainActivity.this);
                Prefs.setAutoSwitch(MainActivity.this, v2);
                setAuto.setText(v2 ? "开" : "关");
                setAuto.setTextColor(v2 ? GREEN : SUB);
            }
        });
        c1.addView(setAuto);
        LinearLayout cardA = new LinearLayout(this);
        cardA.addView(c1);
        View cardAView = card(cardA, 14);
        col.addView(cardAView);

        LinearLayout c2 = new LinearLayout(this);
        c2.setOrientation(LinearLayout.VERTICAL);
        c2.addView(tv("切换阈值", 15, TXT, true));
        c2.addView(tv("延迟超过 " + Prefs.switchBelow(this) + " ms 视为劣化", 11, SUB, false));
        final TextView th = tv(String.valueOf(Prefs.switchBelow(this)), 14, ACCENT, true);
        th.setPadding(0, dp(8), 0, 0);
        th.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                int cur = Prefs.switchBelow(MainActivity.this);
                cur = cur >= 300 ? 80 : cur + 40;
                Prefs.setSwitchBelow(MainActivity.this, cur);
                th.setText(String.valueOf(cur));
                toast("阈值 " + cur + " ms");
            }
        });
        c2.addView(th);
        View c2v = card(c2, 14);
        LinearLayout.LayoutParams c2p = lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        c2p.topMargin = dp(10);
        col.addView(c2v, c2p);

        LinearLayout c3 = new LinearLayout(this);
        c3.setOrientation(LinearLayout.VERTICAL);
        c3.addView(tv("手机订阅", 15, TXT, true));
        TextView copy = button("生成并复制订阅链接", CARD2, TXT);
        copy.setTextSize(13);
        copy.setOnClickListener(new View.OnClickListener() {
            public void onClick(View v) {
                buildSub();
            }
        });
        LinearLayout.LayoutParams cp = lp(ViewGroup.LayoutParams.MATCH_PARENT, dp(44));
        cp.topMargin = dp(10);
        c3.addView(copy, cp);
        View c3v = card(c3, 14);
        LinearLayout.LayoutParams c3p = lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        c3p.topMargin = dp(10);
        col.addView(c3v, c3p);

        TextView about = tv("AirPort 1.0.0 · 免费节点自动获取、筛选与智能切换\n节点来自公开订阅源，仅用于学习与网络调试", 11, SUB, false);
        about.setPadding(0, dp(18), 0, 0);
        col.addView(about);
        return scroll(col);
    }

    void buildSub() {
        if (nodes.isEmpty()) {
            toast("还没有节点");
            return;
        }
        toast("正在生成订阅…");
        new Thread(new Runnable() {
            public void run() {
                String yaml = Sub.build(nodes);
                final File f = Sub.save(getFilesDir(), yaml);
                final String url = Sub.upload(f);
                ui.post(new Runnable() {
                    public void run() {
                        if (url != null && url.startsWith("http")) {
                            subUrl = url;
                            copy(url);
                            toast("订阅已复制，72 小时有效");
                        } else {
                            copy(yaml);
                            toast("上传失败，已把订阅内容复制到剪贴板");
                        }
                    }
                });
            }
        }).start();
    }

    void copy(String s) {
        ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        cm.setPrimaryClip(ClipData.newPlainText("airport", s));
    }

    void toast(String s) {
        Toast.makeText(this, s, Toast.LENGTH_SHORT).show();
    }

    // ---------------- Fetch 回调 ----------------

    public void log(final String msg) {
        ui.post(new Runnable() {
            public void run() {
                appendLog(msg);
            }
        });
    }

    public void progress(final int pct, final String stage) {
        ui.post(new Runnable() {
            public void run() {
                if (bar == null) return;
                bar.setProgress(pct);
                if (fetchPct != null) fetchPct.setText(pct + "%");
                if (fetchStage != null) fetchStage.setText(stage);
            }
        });
    }

    public void node(final Node n) {
        ui.post(new Runnable() {
            public void run() {
                nodes.add(n);
                if (nodeList != null && page == 1) renderNodes();
                if (nodeHead != null) nodeHead.setText("可用节点 " + nodes.size());
            }
        });
    }

    public void finish(List<Node> ok, String sub) {
        nodes = ok;
        if (ok.size() > 0) Prefs.setSelectedNode(this, ok.get(0).name);
        ui.post(new Runnable() {
            public void run() {
                renderNodes();
                refreshOverview();
                appendLog("完成，共 " + nodes.size() + " 个可用节点");
            }
        });
    }
}
