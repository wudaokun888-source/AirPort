package com.airport.client;

import android.util.Base64;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public class Parse {

    static final String[][] COUNTRY = {
            {"香港", "HK"}, {"台湾", "TW"}, {"日本", "JP"}, {"新加坡", "SG"}, {"美国", "US"},
            {"韩国", "KR"}, {"德国", "DE"}, {"英国", "GB"}, {"法国", "FR"}, {"荷兰", "NL"},
            {"俄罗斯", "RU"}, {"加拿大", "CA"}, {"澳大利亚", "AU"}, {"印度", "IN"}, {"土耳其", "TR"},
            {"波兰", "PL"}, {"丹麦", "DK"}, {"瑞典", "SE"}, {"芬兰", "FI"}, {"瑞士", "CH"},
            {"意大利", "IT"}, {"西班牙", "ES"}, {"巴西", "BR"}, {"阿根廷", "AR"}, {"马来西亚", "MY"},
            {"泰国", "TH"}, {"越南", "VN"}, {"菲律宾", "PH"}, {"印尼", "ID"}, {"阿联酋", "AE"},
            {"以色列", "IL"}, {"南非", "ZA"}, {"乌克兰", "UA"}, {"罗马尼亚", "RO"}, {"立陶宛", "LT"},
            {"拉脱维亚", "LV"}, {"爱沙尼亚", "EE"}, {"摩尔多瓦", "MD"}, {"保加利亚", "BG"}, {"捷克", "CZ"},
            {"奥地利", "AT"}, {"挪威", "NO"}, {"爱尔兰", "IE"}, {"葡萄牙", "PT"}, {"墨西哥", "MX"},
            {"智利", "CL"}, {"哥伦比亚", "CO"}, {"秘鲁", "PE"}, {"蒙古", "MN"}, {"尼泊尔", "NP"},
            {"巴基斯坦", "PK"}, {"孟加拉", "BD"}, {"斯里兰卡", "LK"}, {"柬埔寨", "KH"}, {"老挝", "LA"},
            {"缅甸", "MM"}, {"文莱", "BN"}, {"沙特", "SA"}, {"卡塔尔", "QA"}, {"科威特", "KW"},
            {"巴林", "BH"}, {"阿曼", "OM"}, {"约旦", "JO"}, {"黎巴嫩", "LB"}, {"埃及", "EG"},
            {"摩洛哥", "MA"}, {"尼日利亚", "NG"}, {"肯尼亚", "KE"}, {"新西兰", "NZ"}, {"哈萨克", "KZ"},
            {"亚美尼亚", "AM"}, {"格鲁吉亚", "GE"}, {"阿塞拜疆", "AZ"}, {"白俄罗斯", "BY"}, {"塞尔维亚", "RS"},
            {"克罗地亚", "HR"}, {"斯洛文尼亚", "SI"}, {"斯洛伐克", "SK"}, {"匈牙利", "HU"}, {"希腊", "GR"},
            {"卢森堡", "LU"}, {"冰岛", "IS"}, {"中国", "CN"}, {"澳门", "MO"}, {"朝鲜", "KP"}
    };

    static final String[][] CODES = {
            {"HK", "香港"}, {"TW", "台湾"}, {"JP", "日本"}, {"SG", "新加坡"}, {"US", "美国"},
            {"KR", "韩国"}, {"DE", "德国"}, {"GB", "英国"}, {"UK", "英国"}, {"FR", "法国"},
            {"NL", "荷兰"}, {"RU", "俄罗斯"}, {"CA", "加拿大"}, {"AU", "澳大利亚"}, {"IN", "印度"},
            {"TR", "土耳其"}, {"PL", "波兰"}, {"DK", "丹麦"}, {"SE", "瑞典"}, {"FI", "芬兰"},
            {"CH", "瑞士"}, {"IT", "意大利"}, {"ES", "西班牙"}, {"BR", "巴西"}, {"AR", "阿根廷"},
            {"MY", "马来西亚"}, {"TH", "泰国"}, {"VN", "越南"}, {"PH", "菲律宾"}, {"ID", "印尼"},
            {"AE", "阿联酋"}, {"IL", "以色列"}, {"ZA", "南非"}, {"UA", "乌克兰"}, {"RO", "罗马尼亚"},
            {"LT", "立陶宛"}, {"LV", "拉脱维亚"}, {"EE", "爱沙尼亚"}, {"MD", "摩尔多瓦"}, {"BG", "保加利亚"},
            {"CZ", "捷克"}, {"AT", "奥地利"}, {"NO", "挪威"}, {"IE", "爱尔兰"}, {"PT", "葡萄牙"},
            {"MX", "墨西哥"}, {"CL", "智利"}, {"CO", "哥伦比亚"}, {"PE", "秘鲁"}, {"MN", "蒙古"},
            {"NZ", "新西兰"}, {"KZ", "哈萨克"}, {"CN", "中国"}, {"MO", "澳门"}
    };

    /** 从节点名离线推断国家/地区 */
    public static String countryFromName(String name) {
        if (name == null || name.length() == 0) return "";
        String up = name.toUpperCase(Locale.ROOT);
        for (String[] p : COUNTRY) {
            if (name.contains(p[0])) return p[1];
        }
        for (String[] c : CODES) {
            String code = c[0];
            if (up.contains(code)) {
                int i = up.indexOf(code);
                boolean leftOk = i == 0 || !Character.isLetter(up.charAt(i - 1));
                int end = i + code.length();
                boolean rightOk = end >= up.length() || !Character.isLetter(up.charAt(end));
                if (leftOk && rightOk) return code.equals("UK") ? "GB" : code;
            }
        }
        return "";
    }

    static String tryBase64(String s) {
        String t = s.trim().replace("\r", "").replace("\n", "").replace(" ", "");
        if (t.length() < 16) return null;
        try {
            byte[] b = Base64.decode(t, Base64.DEFAULT);
            if (b == null || b.length == 0) return null;
            String d = new String(b, "UTF-8");
            if (d.contains("://") || d.contains("proxies:") || d.contains("proxy:")) return d;
        } catch (Exception ignored) {
        }
        return null;
    }

    public static List<Node> parseSubscription(String text, int startIndex) {
        List<Node> out = new ArrayList<>();
        if (text == null) return out;
        String body = text;
        if (!body.contains("proxies:") && !body.contains("://")) {
            String dec = tryBase64(body);
            if (dec != null) body = dec;
        }
        if (body.contains("://") && body.contains("vmess://") || body.contains("ss://")
                || body.contains("trojan://") || body.contains("vless://")) {
            if (!body.contains("proxies:")) {
                List<Node> links = parseLinks(body, startIndex);
                if (!links.isEmpty()) return links;
            }
        }
        return parseYaml(body, startIndex);
    }

    // ---------------- Clash YAML ----------------

    static int indentOf(String line) {
        int i = 0;
        while (i < line.length() && (line.charAt(i) == ' ' || line.charAt(i) == '\t')) i++;
        return i;
    }

    public static List<Node> parseYaml(String text, int startIndex) {
        List<Node> list = new ArrayList<>();
        if (text == null) return list;
        String[] lines = text.replace("\r", "").split("\n");
        int i = 0;
        while (i < lines.length) {
            String line = lines[i];
            String t = line.trim();
            if (!t.startsWith("- ")) { i++; continue; }
            String after = t.substring(2).trim();
            if (after.length() == 0 || after.startsWith("#")) { i++; continue; }
            if (!after.contains(":")) { i++; continue; }
            int base = indentOf(line);
            List<String> block = new ArrayList<>();
            block.add(line.substring(base));
            i++;
            while (i < lines.length) {
                String l2 = lines[i];
                if (l2.trim().length() == 0) { i++; continue; }
                int ind = indentOf(l2);
                if (ind <= base) break;
                String rest = l2.substring(Math.min(base, l2.length()));
                block.add(rest);
                i++;
            }
            String body = join(block, "\n");
            Node n = toNode(body);
            if (n != null) list.add(n);
        }
        // 重新编号国家前缀
        return list;
    }

    static String join(List<String> ls, String sep) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < ls.size(); i++) {
            if (i > 0) sb.append(sep);
            sb.append(ls.get(i));
        }
        return sb.toString();
    }

    static final Pattern FLOW = Pattern.compile("^\\s*-\\s*\\{(.*)\\}\\s*$", Pattern.DOTALL);

    static Node toNode(String rawBlock) {
        String block = rawBlock;
        String type = field(block, "type");
        String server = field(block, "server");
        String port = field(block, "port");
        if (type == null || server == null || port == null) return null;
        int p;
        try {
            p = Integer.parseInt(port.trim());
        } catch (Exception e) {
            return null;
        }
        if (p <= 0 || p > 65535) return null;
        String t = type.trim().toLowerCase(Locale.ROOT);
        if (!(t.equals("ss") || t.equals("ssr") || t.equals("vmess") || t.equals("vless")
                || t.equals("trojan") || t.equals("hysteria") || t.equals("hysteria2")
                || t.equals("tuic") || t.equals("wireguard") || t.equals("socks5")
                || t.equals("http") || t.equals("anytls") || t.equals("ssh")
                || t.equals("mieru") || t.equals("snell"))) {
            return null;
        }
        Node n = new Node();
        n.type = t;
        n.server = server.trim();
        n.port = p;
        String nm = field(block, "name");
        n.name = nm == null ? (n.server + ":" + p) : nm.trim();
        n.country = countryFromName(n.name);
        n.block = block;
        return n;
    }

    public static String field(String block, String key) {
        Matcher m = Pattern.compile("(?:^|[\\s,{])" + Pattern.quote(key) + "\\s*:\\s*([^,\\n}]*)").matcher(block);
        if (m.find()) {
            String v = m.group(1).trim();
            if (v.startsWith("\"") || v.startsWith("'")) v = v.substring(1);
            if (v.endsWith("\"") || v.endsWith("'")) v = v.substring(0, v.length() - 1);
            return v.trim();
        }
        return null;
    }

    public static String retag(String block, String tag) {
        Matcher m = Pattern.compile("(name\\s*:\\s*)(\"[^\"]*\"|'[^']*'|[^,\\n}]*)").matcher(block);
        if (m.find()) {
            return m.replaceFirst(Matcher.quoteReplacement(m.group(1)) + Matcher.quoteReplacement(tag));
        }
        if (block.trim().startsWith("-")) {
            return block.replaceFirst("^\\s*-\\s*", "- name: " + Matcher.quoteReplacement(tag) + ", ");
        }
        return block;
    }

    // ---------------- 链接订阅 ----------------

    static List<Node> parseLinks(String body, int startIndex) {
        List<Node> out = new ArrayList<>();
        String[] lines = body.replace("\r", "").split("\n");
        for (String raw : lines) {
            String s = raw.trim();
            if (s.length() < 8) continue;
            try {
                if (s.startsWith("vmess://")) {
                    Node n = vmess(s.substring(8));
                    if (n != null) out.add(n);
                } else if (s.startsWith("vless://")) {
                    Node n = vless(s);
                    if (n != null) out.add(n);
                } else if (s.startsWith("trojan://")) {
                    Node n = trojan(s);
                    if (n != null) out.add(n);
                } else if (s.startsWith("ss://")) {
                    Node n = ss(s);
                    if (n != null) out.add(n);
                }
            } catch (Exception ignored) {
            }
        }
        return out;
    }

    static String[] splitHostPort(String hp) {
        int i = hp.lastIndexOf(':');
        if (i < 0) return null;
        String h = hp.substring(0, i);
        String p = hp.substring(i + 1);
        if (h.startsWith("[")) h = h.substring(1, h.length() - 1);
        return new String[]{h, p};
    }

    static String nameFromFragment(String s, String fallback) {
        int i = s.indexOf('#');
        if (i < 0) return fallback;
        try {
            return java.net.URLDecoder.decode(s.substring(i + 1), "UTF-8");
        } catch (Exception e) {
            return fallback;
        }
    }

    static Map<String, String> query(String s) {
        Map<String, String> m = new LinkedHashMap<>();
        int q = s.indexOf('?');
        if (q < 0) return m;
        String rest = s.substring(q + 1);
        int h = rest.indexOf('#');
        if (h >= 0) rest = rest.substring(0, h);
        for (String kv : rest.split("&")) {
            int e = kv.indexOf('=');
            if (e <= 0) continue;
            try {
                m.put(kv.substring(0, e), java.net.URLDecoder.decode(kv.substring(e + 1), "UTF-8"));
            } catch (Exception ignored) {
            }
        }
        return m;
    }

    static Node base(String type, String server, int port, String name) {
        Node n = new Node();
        n.type = type;
        n.server = server;
        n.port = port;
        n.name = name;
        n.country = countryFromName(name);
        return n;
    }

    static Node vmess(String b64) {
        byte[] dec = Base64.decode(b64.trim(), Base64.DEFAULT);
        JSONObject o = new JSONObject(new String(dec, "UTF-8"));
        String add = o.optString("add");
        int port = o.optInt("port");
        if (add.length() == 0 || port == 0) return null;
        String ps = o.optString("ps", add);
        Node n = base("vmess", add, port, ps);
        StringBuilder sb = new StringBuilder();
        sb.append("- name: ").append(ps).append("\n");
        sb.append("  type: vmess\n");
        sb.append("  server: ").append(add).append("\n");
        sb.append("  port: ").append(port).append("\n");
        sb.append("  uuid: ").append(o.optString("id")).append("\n");
        sb.append("  alterId: ").append(o.optInt("aid", 0)).append("\n");
        sb.append("  cipher: ").append(o.optString("scy", "auto")).append("\n");
        String net = o.optString("net", "tcp");
        sb.append("  network: ").append(net.length() == 0 ? "tcp" : net).append("\n");
        if (o.optString("tls", "").equals("tls")) sb.append("  tls: true\n");
        if (o.optString("host", "").length() > 0) sb.append("  servername: ").append(o.optString("host")).append("\n");
        String path = o.optString("path", "");
        if (net.equals("ws")) {
            sb.append("  ws-opts:\n    path: ").append(path.length() == 0 ? "/" : path).append("\n");
            if (o.optString("host", "").length() > 0) sb.append("    headers:\n      Host: ").append(o.optString("host")).append("\n");
        } else if (net.equals("grpc")) {
            sb.append("  grpc-opts:\n    grpc-service-name: ").append(path).append("\n");
        }
        n.block = sb.toString().trim();
        return n;
    }

    static Node vless(String s) {
        String body = s.substring(8);
        int at = body.indexOf('@');
        if (at < 0) return null;
        String uuid = body.substring(0, at);
        String hostPart = body.substring(at + 1);
        int q = hostPart.indexOf('?');
        int hash = hostPart.indexOf('#');
        String hp = hostPart;
        if (q >= 0) hp = hostPart.substring(0, q);
        else if (hash >= 0) hp = hostPart.substring(0, hash);
        String[] sp = splitHostPort(hp);
        if (sp == null) return null;
        int port;
        try {
            port = Integer.parseInt(sp[1]);
        } catch (Exception e) {
            return null;
        }
        Map<String, String> p = query(s);
        String name = nameFromFragment(s, sp[0]);
        Node n = base("vless", sp[0], port, name);
        StringBuilder sb = new StringBuilder();
        sb.append("- name: ").append(name).append("\n");
        sb.append("  type: vless\n");
        sb.append("  server: ").append(sp[0]).append("\n");
        sb.append("  port: ").append(port).append("\n");
        sb.append("  uuid: ").append(uuid).append("\n");
        String security = p.containsKey("security") ? p.get("security") : "none";
        if (security.equals("tls") || security.equals("reality")) {
            sb.append("  tls: true\n");
            if (p.containsKey("sni")) sb.append("  servername: ").append(p.get("sni")).append("\n");
            if (security.equals("reality")) {
                sb.append("  reality-opts:\n");
                if (p.containsKey("pbk")) sb.append("    public-key: ").append(p.get("pbk")).append("\n");
                if (p.containsKey("sid")) sb.append("    short-id: ").append(p.get("sid")).append("\n");
            }
        }
        String net = p.containsKey("type") ? p.get("type") : "tcp";
        sb.append("  network: ").append(net).append("\n");
        if (net.equals("ws")) {
            sb.append("  ws-opts:\n    path: ").append(p.containsKey("path") ? p.get("path") : "/").append("\n");
            if (p.containsKey("host")) sb.append("    headers:\n      Host: ").append(p.get("host")).append("\n");
        } else if (net.equals("grpc")) {
            sb.append("  grpc-opts:\n    grpc-service-name: ").append(p.containsKey("serviceName") ? p.get("serviceName") : "").append("\n");
        }
        n.block = sb.toString().trim();
        return n;
    }

    static Node trojan(String s) {
        String body = s.substring(9);
        int at = body.indexOf('@');
        if (at < 0) return null;
        String pass = body.substring(0, at);
        String hostPart = body.substring(at + 1);
        int q = hostPart.indexOf('?');
        int hash = hostPart.indexOf('#');
        String hp = hostPart;
        if (q >= 0) hp = hostPart.substring(0, q);
        else if (hash >= 0) hp = hostPart.substring(0, hash);
        String[] sp = splitHostPort(hp);
        if (sp == null) return null;
        int port;
        try {
            port = Integer.parseInt(sp[1]);
        } catch (Exception e) {
            return null;
        }
        Map<String, String> p = query(s);
        String name = nameFromFragment(s, sp[0]);
        Node n = base("trojan", sp[0], port, name);
        StringBuilder sb = new StringBuilder();
        sb.append("- name: ").append(name).append("\n");
        sb.append("  type: trojan\n");
        sb.append("  server: ").append(sp[0]).append("\n");
        sb.append("  port: ").append(port).append("\n");
        sb.append("  password: ").append(pass).append("\n");
        if (p.containsKey("sni")) sb.append("  sni: ").append(p.get("sni")).append("\n");
        if (p.containsKey("allowInsecure")) sb.append("  skip-cert-verify: true\n");
        String net = p.containsKey("type") ? p.get("type") : "tcp";
        if (net.equals("ws")) {
            sb.append("  network: ws\n  ws-opts:\n    path: ").append(p.containsKey("path") ? p.get("path") : "/").append("\n");
            if (p.containsKey("host")) sb.append("    headers:\n      Host: ").append(p.get("host")).append("\n");
        }
        n.block = sb.toString().trim();
        return n;
    }

    static Node ss(String s) {
        String body = s.substring(5);
        String name = nameFromFragment(body, "");
        int hash = body.indexOf('#');
        if (hash >= 0) body = body.substring(0, hash);
        String host, portS, cred;
        if (body.contains("@")) {
            int at = body.lastIndexOf('@');
            cred = body.substring(0, at);
            String hp = body.substring(at + 1);
            int q = hp.indexOf('?');
            if (q >= 0) hp = hp.substring(0, q);
            String[] sp = splitHostPort(hp);
            if (sp == null) return null;
            host = sp[0];
            portS = sp[1];
            if (!cred.contains(":")) {
                try {
                    cred = new String(Base64.decode(cred, Base64.DEFAULT), "UTF-8");
                } catch (Exception ignored) {
                }
            }
        } else {
            String dec = new String(Base64.decode(body, Base64.DEFAULT), "UTF-8");
            int at = dec.lastIndexOf('@');
            if (at < 0) return null;
            cred = dec.substring(0, at);
            String[] sp = splitHostPort(dec.substring(at + 1));
            if (sp == null) return null;
            host = sp[0];
            portS = sp[1];
        }
        int c = cred.indexOf(':');
        if (c < 0) return null;
        String method = cred.substring(0, c);
        String pass = cred.substring(c + 1);
        int port;
        try {
            port = Integer.parseInt(portS.trim());
        } catch (Exception e) {
            return null;
        }
        if (name.length() == 0) name = host;
        Node n = base("ss", host, port, name);
        StringBuilder sb = new StringBuilder();
        sb.append("- name: ").append(name).append("\n");
        sb.append("  type: ss\n");
        sb.append("  server: ").append(host).append("\n");
        sb.append("  port: ").append(port).append("\n");
        sb.append("  cipher: ").append(method).append("\n");
        sb.append("  password: ").append(pass).append("\n");
        sb.append("  udp: true\n");
        n.block = sb.toString().trim();
        return n;
    }

    static {
        // 保证 ByteArrayOutputStream 被引用，避免裁剪误报
        new ByteArrayOutputStream();
    }
}
