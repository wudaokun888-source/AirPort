package com.airport.client;

import android.content.Context;
import android.util.Log;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.InetSocketAddress;
import java.net.Proxy;
import java.net.URL;
import java.net.URLEncoder;
import java.util.List;

/** mihomo 内核进程控制与 REST/测速工具 */
public class Kernel {

    static final String TAG = "AirPortKernel";

    public Process proc;
    public int ctrlPort;
    public String secret;

    public Kernel(int ctrlPort, String secret) {
        this.ctrlPort = ctrlPort;
        this.secret = secret;
    }

    /** 把内置内核释放到私有目录并赋可执行权限 */
    public static File ensureBinary(Context ctx) throws IOException {
        File bin = new File(ctx.getFilesDir(), "bin/mihomo");
        bin.getParentFile().mkdirs();
        if (!bin.exists() || bin.length() < 1000000) {
            InputStream in = ctx.getAssets().open("kernel/mihomo");
            OutputStream out = new FileOutputStream(bin);
            byte[] buf = new byte[65536];
            int n;
            while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            out.close();
            in.close();
        }
        bin.setExecutable(true, false);
        return bin;
    }

    public boolean start(Context ctx, File home, String cfgPath) {
        try {
            File bin = ensureBinary(ctx);
            home.mkdirs();
            ProcessBuilder pb = new ProcessBuilder(bin.getAbsolutePath(), "-d", home.getAbsolutePath(), "-f", cfgPath);
            pb.redirectErrorStream(true);
            proc = pb.start();
            final InputStream is = proc.getInputStream();
            new Thread(new Runnable() {
                public void run() {
                    try {
                        BufferedReader br = new BufferedReader(new InputStreamReader(is, "UTF-8"));
                        String line;
                        while ((line = br.readLine()) != null) Log.w(TAG, line);
                    } catch (Exception ignored) {
                    }
                }
            }).start();
            return waitReady(9000);
        } catch (Exception e) {
            Log.e(TAG, "start fail: " + e);
            return false;
        }
    }

    public boolean alive() {
        if (proc == null) return false;
        try {
            proc.exitValue();
            return false;
        } catch (IllegalThreadStateException e) {
            return true;
        }
    }

    public boolean waitReady(int ms) {
        long end = System.currentTimeMillis() + ms;
        while (System.currentTimeMillis() < end) {
            if (proc != null) {
                try {
                    proc.exitValue();
                    return false;
                } catch (IllegalThreadStateException alive) {
                    // 仍在运行
                }
            }
            String v = http("http://127.0.0.1:" + ctrlPort + "/version", secret, 1200);
            if (v != null && v.contains("version")) return true;
            try {
                Thread.sleep(220);
            } catch (InterruptedException ignored) {
            }
        }
        return false;
    }

    public void stop() {
        if (proc != null) {
            try {
                proc.destroy();
            } catch (Exception ignored) {
            }
            proc = null;
        }
    }

    public static String http(String url, String secret, int timeoutMs) {
        HttpURLConnection c = null;
        try {
            c = (HttpURLConnection) new URL(url).openConnection();
            c.setConnectTimeout(timeoutMs);
            c.setReadTimeout(timeoutMs);
            c.setRequestProperty("Accept", "application/json");
            if (secret != null && secret.length() > 0) c.setRequestProperty("Authorization", "Bearer " + secret);
            int code = c.getResponseCode();
            InputStream in = code >= 400 ? c.getErrorStream() : c.getInputStream();
            if (in == null) return null;
            BufferedReader br = new BufferedReader(new InputStreamReader(in, "UTF-8"));
            StringBuilder sb = new StringBuilder();
            String l;
            while ((l = br.readLine()) != null) sb.append(l);
            br.close();
            return sb.toString();
        } catch (Exception e) {
            return null;
        } finally {
            if (c != null) c.disconnect();
        }
    }

    static String put(String url, String secret, String body, int timeoutMs) {
        HttpURLConnection c = null;
        try {
            c = (HttpURLConnection) new URL(url).openConnection();
            c.setRequestMethod("PUT");
            c.setDoOutput(true);
            c.setConnectTimeout(timeoutMs);
            c.setReadTimeout(timeoutMs);
            c.setRequestProperty("Content-Type", "application/json");
            if (secret != null) c.setRequestProperty("Authorization", "Bearer " + secret);
            OutputStream os = c.getOutputStream();
            os.write(body.getBytes("UTF-8"));
            os.close();
            int code = c.getResponseCode();
            InputStream in = code >= 400 ? c.getErrorStream() : c.getInputStream();
            if (in == null) return "";
            BufferedReader br = new BufferedReader(new InputStreamReader(in, "UTF-8"));
            StringBuilder sb = new StringBuilder();
            String l;
            while ((l = br.readLine()) != null) sb.append(l);
            br.close();
            return sb.toString();
        } catch (Exception e) {
            return null;
        } finally {
            if (c != null) c.disconnect();
        }
    }

    public boolean select(String group, String name) {
        try {
            if (name.contains("/")) return false;
            String body = "{\"name\":\"" + name.replace("\\", "\\\\").replace("\"", "\\\"") + "\"}";
            String r = put("http://127.0.0.1:" + ctrlPort + "/proxies/" + URLEncoder.encode(group, "UTF-8"),
                    secret, body, 3000);
            return r != null && !r.contains("\"message\"");
        } catch (Exception e) {
            return false;
        }
    }

    public String current(String group) {
        String r = http("http://127.0.0.1:" + ctrlPort + "/proxies/" + URLEncoder.encode(group, "UTF-8"), secret, 2000);
        if (r == null) return null;
        int i = r.indexOf("\"now\":");
        if (i < 0) return null;
        int s = r.indexOf('"', i + 6);
        if (s < 0) return null;
        int e = r.indexOf('"', s + 1);
        if (e < 0) return null;
        return r.substring(s + 1, e);
    }

    public int delay(String name, int timeoutMs) {
        try {
            String url = "http://127.0.0.1:" + ctrlPort + "/proxies/" + URLEncoder.encode(name, "UTF-8")
                    + "/delay?timeout=" + timeoutMs + "&url="
                    + URLEncoder.encode("http://www.gstatic.com/generate_204", "UTF-8");
            String r = http(url, secret, timeoutMs + 2500);
            if (r == null) return -1;
            int i = r.indexOf("\"delay\":");
            if (i < 0) return -1;
            int j = i + 8;
            StringBuilder sb = new StringBuilder();
            while (j < r.length() && Character.isDigit(r.charAt(j))) {
                sb.append(r.charAt(j));
                j++;
            }
            if (sb.length() == 0) return -1;
            return Integer.parseInt(sb.toString());
        } catch (Exception e) {
            return -1;
        }
    }

    /** 通过本地代理真实下载，返回 KB/s */
    public static double speed(int proxyPort, int bytes, int timeoutMs) {
        HttpURLConnection c = null;
        try {
            Proxy p = new Proxy(Proxy.Type.HTTP, new InetSocketAddress("127.0.0.1", proxyPort));
            URL u = new URL("http://speed.cloudflare.com/__down?bytes=" + bytes);
            c = (HttpURLConnection) u.openConnection(p);
            c.setConnectTimeout(6000);
            c.setReadTimeout(timeoutMs);
            c.setRequestProperty("User-Agent", "AirPort/1.0");
            long t0 = System.currentTimeMillis();
            InputStream in = c.getInputStream();
            byte[] buf = new byte[32768];
            long total = 0;
            long deadline = t0 + timeoutMs;
            while (true) {
                int n = in.read(buf);
                if (n <= 0) break;
                total += n;
                if (System.currentTimeMillis() > deadline) break;
            }
            in.close();
            long dt = System.currentTimeMillis() - t0;
            if (dt < 50) dt = 50;
            return total / 1024.0 / (dt / 1000.0);
        } catch (Exception e) {
            return 0;
        } finally {
            if (c != null) {
                try {
                    c.disconnect();
                } catch (Exception ignored) {
                }
            }
        }
    }

    public static String buildConfig(List<Node> nodes, String groupName, int mixedPort, int ctrlPort, String secret) {
        StringBuilder sb = new StringBuilder();
        sb.append("mixed-port: ").append(mixedPort).append("\n");
        sb.append("allow-lan: false\n");
        sb.append("bind-address: 127.0.0.1\n");
        sb.append("mode: rule\n");
        sb.append("log-level: warning\n");
        sb.append("external-controller: 127.0.0.1:").append(ctrlPort).append("\n");
        if (secret != null && secret.length() > 0) sb.append("secret: \"").append(secret).append("\"\n");
        sb.append("dns:\n  enable: true\n  ipv6: false\n");
        sb.append("  nameserver:\n    - 223.5.5.5\n    - 119.29.29.29\n    - 8.8.8.8\n");
        sb.append("proxies:\n");
        for (Node n : nodes) sb.append(indentBlock(n.block)).append("\n");
        sb.append("proxy-groups:\n");
        sb.append("  - name: ").append(groupName).append("\n");
        sb.append("    type: select\n");
        sb.append("    proxies:\n");
        for (Node n : nodes) sb.append("      - ").append(n.name).append("\n");
        sb.append("rules:\n  - MATCH,").append(groupName).append("\n");
        return sb.toString();
    }

    static String indentBlock(String block) {
        StringBuilder sb = new StringBuilder();
        String[] lines = block.replace("\r", "").split("\n");
        for (int i = 0; i < lines.length; i++) {
            String l = lines[i];
            if (i == 0) l = l.trim();
            if (l.trim().length() == 0) continue;
            sb.append("  ").append(l).append("\n");
        }
        if (sb.length() > 0) sb.setLength(sb.length() - 1);
        return sb.toString();
    }
}
