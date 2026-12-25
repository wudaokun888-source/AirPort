package com.airport.client;

import java.io.DataOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.List;

/** 订阅生成与上传 */
public class Sub {

    public static String build(List<Node> nodes) {
        StringBuilder sb = new StringBuilder();
        sb.append("mixed-port: 7890\n");
        sb.append("allow-lan: false\n");
        sb.append("mode: rule\n");
        sb.append("log-level: info\n");
        sb.append("dns:\n  enable: true\n  ipv6: false\n");
        sb.append("  nameserver:\n    - 223.5.5.5\n    - 119.29.29.29\n");
        sb.append("proxies:\n");
        for (Node n : nodes) sb.append(Kernel.indentBlock(n.block)).append("\n");
        sb.append("proxy-groups:\n");
        sb.append("  - name: 自动选择\n    type: url-test\n    url: http://www.gstatic.com/generate_204\n");
        sb.append("    interval: 300\n    tolerance: 60\n    proxies:\n");
        for (Node n : nodes) sb.append("      - ").append(n.name).append("\n");
        sb.append("  - name: PROXY\n    type: select\n    proxies:\n      - 自动选择\n");
        for (Node n : nodes) sb.append("      - ").append(n.name).append("\n");
        sb.append("      - DIRECT\n");
        sb.append("rules:\n");
        sb.append("  - DOMAIN-SUFFIX,cn,DIRECT\n");
        sb.append("  - GEOSITE,private,DIRECT\n");
        sb.append("  - MATCH,PROXY\n");
        return sb.toString();
    }

    /** 把订阅保存到应用目录，返回文件路径 */
    public static File save(java.io.File dir, String content) {
        try {
            dir.mkdirs();
            File f = new File(dir, "airport.yaml");
            FileOutputStream fo = new FileOutputStream(f);
            fo.write(content.getBytes("UTF-8"));
            fo.close();
            return f;
        } catch (Exception e) {
            return null;
        }
    }

    /** 上传到 litterbox，返回直链；失败返回空串 */
    public static String upload(File file) {
        if (file == null || !file.exists()) return "";
        String boundary = "----AirPortBoundary7d13";
        HttpURLConnection c = null;
        try {
            URL u = new URL("https://litterbox.catbox.moe/resources/internals/api.php");
            c = (HttpURLConnection) u.openConnection();
            c.setDoOutput(true);
            c.setConnectTimeout(15000);
            c.setReadTimeout(40000);
            c.setRequestMethod("POST");
            c.setRequestProperty("Content-Type", "multipart/form-data; boundary=" + boundary);
            DataOutputStream out = new DataOutputStream(c.getOutputStream());
            writeField(out, boundary, "reqtype", "fileupload");
            writeField(out, boundary, "time", "72h");
            out.writeBytes("--" + boundary + "\r\n");
            out.writeBytes("Content-Disposition: form-data; name=\"fileToUpload\"; filename=\"airport.yaml\"\r\n");
            out.writeBytes("Content-Type: text/yaml\r\n\r\n");
            java.io.FileInputStream fi = new java.io.FileInputStream(file);
            byte[] buf = new byte[8192];
            int n;
            while ((n = fi.read(buf)) > 0) out.write(buf, 0, n);
            fi.close();
            out.writeBytes("\r\n--" + boundary + "--\r\n");
            out.flush();
            out.close();
            int code = c.getResponseCode();
            if (code / 100 != 2) return "";
            InputStream in = c.getInputStream();
            java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream();
            byte[] b2 = new byte[4096];
            while ((n = in.read(b2)) > 0) bos.write(b2, 0, n);
            in.close();
            return new String(bos.toByteArray(), "UTF-8").trim();
        } catch (Exception e) {
            return "";
        } finally {
            if (c != null) c.disconnect();
        }
    }

    static void writeField(OutputStream out, String boundary, String name, String value) throws Exception {
        out.write(("--" + boundary + "\r\n").getBytes("UTF-8"));
        out.write(("Content-Disposition: form-data; name=\"" + name + "\"\r\n\r\n").getBytes("UTF-8"));
        out.write((value + "\r\n").getBytes("UTF-8"));
    }
}
