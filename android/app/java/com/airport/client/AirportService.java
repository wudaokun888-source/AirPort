package com.airport.client;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Intent;
import android.net.VpnService;
import android.os.Build;
import android.os.IBinder;
import android.os.ParcelFileDescriptor;
import android.util.Log;

import java.io.File;
import java.io.FileOutputStream;
import java.util.List;

public class AirportService extends VpnService {

    public static final String ACTION_START = "com.airport.client.START";
    public static final String ACTION_STOP = "com.airport.client.STOP";
    public static final String CHANNEL = "airport_vpn";
    public static final int NOTIFY_ID = 1001;

    public static volatile boolean active = false;
    public static volatile String currentName = "";
    public static volatile int currentDelay = -1;
    public static volatile double currentSpeed = 0;
    public static volatile String lastError = "";

    ParcelFileDescriptor tun;
    Kernel kernel;
    Thread monitor;
    volatile boolean stopping = false;

    @Override
    public IBinder onBind(Intent intent) {
        return super.onBind(intent);
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent == null ? ACTION_START : intent.getAction();
        if (ACTION_STOP.equals(action)) {
            shuttingDown();
            stopSelf();
            return START_NOT_STICKY;
        }
        startVpn();
        return START_STICKY;
    }

    void notifyForeground(String text) {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, "AirPort 连接状态", NotificationManager.IMPORTANCE_LOW);
            ch.setShowBadge(false);
            nm.createNotificationChannel(ch);
        }
        Intent i = new Intent(this, MainActivity.class);
        PendingIntent pi = PendingIntent.getActivity(this, 0, i,
                Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
        Notification.Builder b = Build.VERSION.SDK_INT >= 26
                ? new Notification.Builder(this, CHANNEL) : new Notification.Builder(this);
        b.setContentTitle("AirPort 已连接")
                .setContentText(text)
                .setSmallIcon(android.R.drawable.stat_sys_vpn_ic)
                .setOngoing(true)
                .setContentIntent(pi);
        startForeground(NOTIFY_ID, b.build());
    }

    void startVpn() {
        if (active) return;
        lastError = "";
        try {
            notifyForeground("正在启动…");
            List<Node> nodes = Nodes.load(this);
            if (nodes.isEmpty()) {
                lastError = "还没有可用节点，请先获取";
                notifyForeground(lastError);
                stopSelf();
                return;
            }
            String want = Prefs.selectedNode(this);
            Node pick = nodes.get(0);
            for (Node n : nodes) {
                if (n.name.equals(want)) {
                    pick = n;
                    break;
                }
            }

            File dir = new File(getFilesDir(), "run");
            dir.mkdirs();
            File cfg = new File(dir, "run.yaml");
            FileOutputStream fo = new FileOutputStream(cfg);
            fo.write(Kernel.buildConfig(nodes, "PROXY", 7891, 9091, "airport").getBytes("UTF-8"));
            fo.close();

            kernel = new Kernel(9091, "airport");
            if (!kernel.start(this, dir, cfg.getAbsolutePath())) {
                lastError = "内核启动失败";
                notifyForeground(lastError);
                stopSelf();
                return;
            }
            kernel.select("PROXY", pick.name);
            currentName = pick.name;
            currentDelay = pick.delay;

            Builder b = new Builder();
            b.setSession("AirPort");
            b.setMtu(8500);
            b.addAddress("198.18.0.1", 30);
            b.addRoute("0.0.0.0", 0);
            b.addDnsServer("8.8.8.8");
            b.addDnsServer("223.5.5.5");
            if (Build.VERSION.SDK_INT >= 21) {
                try {
                    b.addDisallowedApplication(getPackageName());
                } catch (Exception ignored) {
                }
            }
            tun = b.establish();
            if (tun == null) {
                lastError = "VPN 建立被拒绝";
                kernel.stop();
                notifyForeground(lastError);
                stopSelf();
                return;
            }

            File tcfg = new File(dir, "tunnel.yaml");
            FileOutputStream to = new FileOutputStream(tcfg);
            String yaml = "tunnel:\n  mtu: 8500\n  ipv4: 198.18.0.1\n"
                    + "socks5:\n  port: 7891\n  address: 127.0.0.1\n  udp: 'udp'\n"
                    + "misc:\n  task-stack-size: 20480\n  log-level: warn\n";
            to.write(yaml.getBytes("UTF-8"));
            to.close();

            boolean ok = Tunnel.TProxyStartService(tcfg.getAbsolutePath(), tun.getFd());
            if (!ok) {
                lastError = "隧道启动失败";
                tun.close();
                kernel.stop();
                notifyForeground(lastError);
                stopSelf();
                return;
            }
            active = true;
            notifyForeground("当前节点 " + pick.name);
            startMonitor();
        } catch (Exception e) {
            lastError = "启动异常：" + e;
            Log.e("AirPort", "start fail", e);
            notifyForeground(lastError);
            stopSelf();
        }
    }

    void startMonitor() {
        monitor = new Thread(new Runnable() {
            public void run() {
                while (!stopping && active) {
                    try {
                        Thread.sleep(8000);
                        if (kernel == null) continue;
                        String cur = kernel.current("PROXY");
                        if (cur != null) currentName = cur;
                        int d = kernel.delay(currentName, 2500);
                        currentDelay = d;
                        if (Prefs.autoSwitch(AirportService.this)) {
                            int limit = Prefs.switchBelow(AirportService.this);
                            if (d < 0 || d > limit) {
                                List<Node> nodes = Nodes.load(AirportService.this);
                                Node best = null;
                                for (Node n : nodes) {
                                    if (n.name.equals(currentName)) continue;
                                    if (best == null || n.speed > best.speed) best = n;
                                }
                                if (best != null) {
                                    if (kernel.select("PROXY", best.name)) {
                                        currentName = best.name;
                                        currentDelay = best.delay;
                                        Prefs.setSelectedNode(AirportService.this, best.name);
                                        notifyForeground("已切换 " + best.name);
                                    }
                                }
                            }
                        }
                    } catch (InterruptedException ie) {
                        break;
                    } catch (Exception ignored) {
                    }
                }
            }
        });
        monitor.start();
    }

    void shuttingDown() {
        stopping = true;
        active = false;
        try {
            Tunnel.TProxyStopService();
        } catch (Throwable ignored) {
        }
        try {
            if (tun != null) tun.close();
        } catch (Exception ignored) {
        }
        tun = null;
        if (kernel != null) {
            kernel.stop();
            kernel = null;
        }
        if (monitor != null) monitor.interrupt();
        stopForeground(true);
    }

    @Override
    public void onRevoke() {
        shuttingDown();
        stopSelf();
        super.onRevoke();
    }

    @Override
    public void onDestroy() {
        shuttingDown();
        super.onDestroy();
    }
}
