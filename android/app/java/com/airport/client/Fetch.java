package com.airport.client;

import android.content.Context;
import android.os.Handler;
import android.os.Looper;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.URL;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.Date;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;

/** 抓取 → 去重 → 端口预筛 → 真实延迟 → 真实测速 → 可用节点 */
public class Fetch {

    public interface Cb {
        void log(String msg);

        void progress(int pct, String stage);

        void node(Node n);

        void finish(List<Node> ok, String subUrl);
    }

    public static final String[] SOURCES = {
            "https://raw.githubusercontent.com/free18/v2ray/main/c.yaml",
            "https://raw.githubusercontent.com/haiwanai/free-nodes/main/sub.yaml",
            "https://raw.githubusercontent.com/awesome-vpn/awesome-vpn/master/clash.yaml",
            "https://raw.githubusercontent.com/ripaojiedian/freenode/main/clash",
            "https://raw.githubusercontent.com/anaer/Sub/main/clash.yaml",
            "https://raw.githubusercontent.com/snakem982/proxypool/main/source/clash-meta-2.yaml",
            "https://raw.githubusercontent.com/ermaozi/get_subscribe/main/subscribe/clash.yml",
            "https://raw.githubusercontent.com/ermaozi01/free_clash_vpn/main/subscribe/clash.yml",
            "https://raw.githubusercontent.com/Barabama/FreeNodes/main/nodes/clashmeta.yaml",
            "https://raw.githubusercontent.com/peasoft/NoMoreWalls/master/list.yml",
            "https://raw.githubusercontent.com/mahdibland/ShadowsocksAggregator/master/Eternity.yml",
            "https://raw.githubusercontent.com/zhangkaiitugithub/passcro/main/speednodes.yaml",
            "https://raw.githubusercontent.com/chengaopan/AutoMergePublicNodes/master/list.yml",
            "https://raw.githubusercontent.com/ts-sf/fly/main/clash",
            "https://raw.githubusercontent.com/pojiezhiyuanjun/freev2ray/master/clash.yaml",
            "https://raw.githubusercontent.com/mahdibland/V2RayAggregator/master/sub/sub_merge_yaml.yml",
            "https://raw.githubusercontent.com/aiboboxx/clashfree/main/clash.yml",
            "https://raw.githubusercontent.com/mfuu/v2ray/master/clash.yaml",
            "https://raw.githubusercontent.com/vveg26/get_proxy/main/dist/clash.config.yaml",
            "https://raw.githubusercontent.com/Leon406/SubCrawler/main/sub/share/all",
            "https://raw.githubusercontent.com/Flik6/getNode/main/clash.yaml",
            "https://raw.githubusercontent.com/w1770946466/Auto_proxy/main/Long_term_subscription_num"
    };

    static final int CAP = 900;
    static final int TARGET = 15;
    static final int MIN_SPEED = 100;

    public static volatile boolean running = false;

    static Handler ui = new Handler(Looper.getMainLooper());
    static SimpleDateFormat HF = new SimpleDateFormat("HH:mm:ss", Locale.CHINA);

    public static String[] mirrors(String url) {
        List<String> out = new ArrayList<>();
        out.add(url);
        String p = "https://raw.githubusercontent.com/";
        if (url.startsWith(p)) {
            String rest = url.substring(p.length());
            out.add("https://cdn.jsdelivr.net/gh/" + rest);
            out.add("https://gh-proxy.com/" + url);
            out.add("https://ghfast.top/" + url);
        }
        return out.toArray(new String[0]);
    }

    public static String get(String url, int timeoutMs) {
        HttpURLConnection c = null;
        try {
            c = (HttpURLConnection) new URL(url).openConnection();
            c.setConnectTimeout(timeoutMs);
            c.setReadTimeout(timeoutMs);
            c.setRequestProperty("User-Agent", "clash-verge/1.0");
            c.setInstanceFollowRedirects(true);
            if (c.getResponseCode() / 100 != 2) return null;
            InputStream in = c.getInputStream();
            java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream();
            byte[] buf = new byte[65536];
            int n;
            int total = 0;
            while ((n = in.read(buf)) > 0) {
                total += n;
                if (total > 6 * 1024 * 1024) break;
                bos.write(buf, 0, n);
            }
            in.close();
            return new String(bos.toByteArray(), "UTF-8");
        } catch (Exception e) {
            return null;
        } finally {
            if (c != null) c.disconnect();
        }
    }

    static String fetchOne(String url) {
        for (String u : mirrors(url)) {
            String body = get(u, 12000);
            if (body != null && body.length() > 80) return body;
        }
        return null;
    }

    public static int tcpRtt(String host, int port, int timeoutMs) {
        Socket s = new Socket();
        try {
            long t0 = System.currentTimeMillis();
            s.connect(new InetSocketAddress(host, port), timeoutMs);
            return (int) (System.currentTimeMillis() - t0);
        } catch (Exception e) {
            return -1;
        } finally {
            try {
                s.close();
            } catch (Exception ignored) {
            }
        }
    }

    public static void run(final Context ctx, final Cb cb) {
        if (running) {
            cb.log("已有任务在执行，请稍候");
            return;
        }
        running = true;
        new Thread(new Runnable() {
            public void run() {
                long t0 = System.currentTimeMillis();
                try {
                    doRun(ctx, cb, t0);
                } catch (Exception e) {
                    log(cb, "执行出错：" + e);
                } finally {
                    running = false;
                    ui.post(new Runnable() {
                        public void run() {
                            cb.progress(100, "完成");
                        }
                    });
                }
            }
        }).start();
    }

    static void log(Cb cb, final String m) {
        final String line = HF.format(new Date()) + "  " + m;
        ui.post(new Runnable() {
            public void run() {
                cb.log(line);
            }
        });
    }

    static void prog(Cb cb, final int pct, final String stage) {
        ui.post(new Runnable() {
            public void run() {
                cb.progress(pct, stage);
            }
        });
    }

    static void doRun(final Context ctx, final Cb cb, long t0) throws Exception {
        prog(cb, 2, "抓取订阅源");
        log(cb, "[1/6] 抓取订阅源：共 " + SOURCES.length + " 个公开源，8 线程并行");

        final Map<String, String> texts = Collections.synchronizedMap(new LinkedHashMap<String, String>());
        ExecutorService pool = Executors.newFixedThreadPool(8);
        final AtomicInteger done = new AtomicInteger();
        for (final String url : SOURCES) {
            pool.submit(new Runnable() {
                public void run() {
                    String body = fetchOne(url);
                    if (body != null) {
                        texts.put(url, body);
                        log(cb, "  源有效 " + shortUrl(url) + "  " + body.length() + " 字节");
                    } else {
                        log(cb, "  源失败 " + shortUrl(url));
                    }
                    int d = done.incrementAndGet();
                    prog(cb, 2 + d * 12 / SOURCES.length, "抓取订阅源");
                }
            });
        }
        pool.shutdown();
        pool.awaitTermination(180, TimeUnit.SECONDS);
        log(cb, "[1/6] 抓取结束：可用源 " + texts.size() + "/" + SOURCES.length + "，用时 " + sec(t0) + " 秒");

        prog(cb, 16, "解析与去重");
        Map<String, Node> uniq = new LinkedHashMap<>();
        int raw = 0;
        for (String body : texts.values()) {
            List<Node> list = Parse.parseSubscription(body, 0);
            for (Node n : list) {
                raw++;
                if (!uniq.containsKey(n.key())) uniq.put(n.key(), n);
            }
        }
        log(cb, "[2/6] 解析与去重：原始 " + raw + " 条，去重后 " + uniq.size() + " 个");
        prog(cb, 22, "端口预筛");

        List<Node> all = new ArrayList<>(uniq.values());
        log(cb, "[3/6] 端口预筛：" + all.size() + " 个节点，192 线程并发，单点 1.2 秒");
        final List<Node> ok = Collections.synchronizedList(new ArrayList<Node>());
        ExecutorService tp = Executors.newFixedThreadPool(192);
        final AtomicInteger idx = new AtomicInteger();
        for (final Node n : all) {
            tp.submit(new Runnable() {
                public void run() {
                    int rtt = tcpRtt(n.server, n.port, 1200);
                    if (rtt >= 0) {
                        n.tcpMs = rtt;
                        ok.add(n);
                    }
                    int i = idx.incrementAndGet();
                    if (i % 400 == 0) {
                        prog(cb, 22 + Math.min(14, i * 14 / Math.max(1, all.size())), "端口预筛 " + i + "/" + all.size());
                    }
                }
            });
        }
        tp.shutdown();
        tp.awaitTermination(180, TimeUnit.SECONDS);
        log(cb, "[3/6] 预筛完成：可达 " + ok.size() + " 个，用时 " + sec(t0) + " 秒");

        List<Node> cand = new ArrayList<>(ok);
        Collections.sort(cand, new Comparator<Node>() {
            public int compare(Node a, Node b) {
                return a.tcpMs - b.tcpMs;
            }
        });
        if (cand.size() > CAP) cand = new ArrayList<>(cand.subList(0, CAP));
        log(cb, "[3/6] 按建连速度取前 " + cand.size() + " 个进入握手测延迟");

        // 名称统一成 国家-序号
        Map<String, Integer> cnt = new LinkedHashMap<>();
        for (Node n : cand) {
            String c = n.country.length() > 0 ? n.country : "XX";
            int k = cnt.containsKey(c) ? cnt.get(c) + 1 : 1;
            cnt.put(c, k);
            String tag = c + "-" + String.format(Locale.ROOT, "%02d", k);
            n.name = tag;
            n.block = Parse.retag(n.block, tag);
        }

        File home = new File(ctx.getFilesDir(), "test");
        home.mkdirs();
        File cfg = new File(home, "test.yaml");
        Kernel main = new Kernel(9095, "airport");
        Kernel lane = new Kernel(9098, "airport");

        writeFile(cfg, Kernel.buildConfig(cand, "TEST", 7900, 9095, "airport"));
        log(cb, "[4/6] 启动测试内核…");
        boolean started = main.start(ctx, home, cfg.getAbsolutePath());
        if (!started) {
            log(cb, "[4/6] 测试内核启动失败，请检查内核文件");
            cb.finish(new ArrayList<Node>(), "");
            return;
        }

        prog(cb, 38, "握手测延迟");
        final List<Node> passed = Collections.synchronizedList(new ArrayList<Node>());
        ExecutorService dp = Executors.newFixedThreadPool(64);
        final AtomicInteger tested = new AtomicInteger();
        for (final Node n : cand) {
            final Node node = n;
            dp.submit(new Runnable() {
                public void run() {
                    if (passed.size() >= 70) return;
                    int d = main.delay(node.name, 2500);
                    node.delay = d;
                    int t = tested.incrementAndGet();
                    if (d > 0) {
                        node.alive = true;
                        passed.add(node);
                    }
                    if (t % 20 == 0) {
                        log(cb, "  已测 " + t + "/" + cand.size() + "，通过 " + passed.size());
                        prog(cb, 38 + Math.min(20, t * 20 / Math.max(1, cand.size())), "握手测延迟 " + t + "/" + cand.size());
                    }
                }
            });
        }
        dp.shutdown();
        dp.awaitTermination(180, TimeUnit.SECONDS);
        log(cb, "[4/6] 延迟测完：通过 " + passed.size() + " 个，用时 " + sec(t0) + " 秒");

        List<Node> byDelay = new ArrayList<>(passed);
        Collections.sort(byDelay, new Comparator<Node>() {
            public int compare(Node a, Node b) {
                return a.delay - b.delay;
            }
        });
        if (byDelay.size() > 40) byDelay = new ArrayList<>(byDelay.subList(0, 40));

        File lcfg = new File(home, "lane.yaml");
        writeFile(lcfg, Kernel.buildConfig(byDelay, "TEST", 7902, 9098, "airport"));
        boolean laneOk = lane.start(ctx, new File(home, "lane"), lcfg.getAbsolutePath());
        log(cb, "[5/6] 真实下载测速：达标线 " + MIN_SPEED + " KB/s，2 路并行，最多测 " + byDelay.size() + " 个");

        prog(cb, 60, "真实下载测速");
        final List<Node> finalOk = Collections.synchronizedList(new ArrayList<Node>());
        final AtomicInteger si = new AtomicInteger();
        final CountDownLatch latch = new CountDownLatch(byDelay.size());
        final int lanes = laneOk ? 2 : 1;
        for (int l = 0; l < lanes; l++) {
            final Kernel k = l == 0 ? main : lane;
            final int port = l == 0 ? 7900 : 7902;
            new Thread(new Runnable() {
                public void run() {
                    while (true) {
                        int i = si.getAndIncrement();
                        if (i >= byDelay.size()) break;
                        Node n = byDelay.get(i);
                        k.select("TEST", n.name);
                        try {
                            Thread.sleep(220);
                        } catch (InterruptedException ignored) {
                        }
                        double sp = Kernel.speed(port, 900 * 1024, 8000);
                        n.speed = sp;
                        if (sp >= MIN_SPEED) {
                            n.alive = true;
                            finalOk.add(n);
                            log(cb, "  " + n.name + " " + Math.round(sp) + " KB/s · " + n.delay + " ms · 达标");
                            ui.post(new Runnable() {
                                public void run() {
                                    cb.node(n);
                                }
                            });
                        } else {
                            log(cb, "  " + n.name + " " + Math.round(sp) + " KB/s · " + n.delay + " ms · 偏慢");
                        }
                        int doneCount = byDelay.size() - latch.getCount() + 1;
                        prog(cb, 60 + Math.min(30, doneCount * 30 / Math.max(1, byDelay.size())), "真实下载测速 " + doneCount + "/" + byDelay.size());
                        latch.countDown();
                    }
                }
            }).start();
        }
        latch.await(240, TimeUnit.SECONDS);

        List<Node> result = new ArrayList<>(finalOk);
        Collections.sort(result, new Comparator<Node>() {
            public int compare(Node a, Node b) {
                return Double.compare(b.speed, a.speed);
            }
        });
        if (result.size() > 40) result = new ArrayList<>(result.subList(0, 40));

        log(cb, "[5/6] 测速结束：达标 " + result.size() + " 个，用时 " + sec(t0) + " 秒");
        prog(cb, 92, "生成订阅");
        log(cb, "[6/6] 结果已写入本地，正在生成订阅…");

        Nodes.save(ctx, result);
        String sub = Sub.build(result);
        log(cb, "—— 本次小结 ——");
        log(cb, "源 " + texts.size() + "/" + SOURCES.length + " · 原始 " + raw + " 条 · 去重 " + uniq.size()
                + " · 端口可达 " + ok.size() + " · 延迟通过 " + passed.size() + " · 可用 " + result.size());
        log(cb, "总用时 " + sec(t0) + " 秒");

        final String fsub = sub;
        final List<Node> fres = result;
        ui.post(new Runnable() {
            public void run() {
                cb.finish(fres, fsub);
            }
        });

        main.stop();
        lane.stop();
    }

    static void writeFile(File f, String text) throws Exception {
        FileOutputStream fo = new FileOutputStream(f);
        fo.write(text.getBytes("UTF-8"));
        fo.close();
    }

    static String sec(long t0) {
        return String.valueOf((System.currentTimeMillis() - t0) / 1000);
    }

    static String shortUrl(String u) {
        String s = u.replace("https://raw.githubusercontent.com/", "");
        return s.length() > 46 ? s.substring(0, 46) + "…" : s;
    }

    static {
        // 保证集合类引用（避免某些裁剪情况）
        new LinkedHashSet<String>();
    }
}
