package com.airport.client

import android.util.Base64
import org.json.JSONObject
import java.net.URLDecoder
import java.util.Locale

/** 订阅解析：Clash YAML + vmess/vless/trojan/ss 链接 */
object Parse {

    private val COUNTRY = arrayOf(
        "香港" to "HK", "台湾" to "TW", "日本" to "JP", "新加坡" to "SG", "美国" to "US",
        "韩国" to "KR", "德国" to "DE", "英国" to "GB", "法国" to "FR", "荷兰" to "NL",
        "俄罗斯" to "RU", "加拿大" to "CA", "澳大利亚" to "AU", "印度" to "IN", "土耳其" to "TR",
        "波兰" to "PL", "丹麦" to "DK", "瑞典" to "SE", "芬兰" to "FI", "瑞士" to "CH",
        "意大利" to "IT", "西班牙" to "ES", "巴西" to "BR", "阿根廷" to "AR", "马来西亚" to "MY",
        "泰国" to "TH", "越南" to "VN", "菲律宾" to "PH", "印尼" to "ID", "阿联酋" to "AE",
        "以色列" to "IL", "南非" to "ZA", "乌克兰" to "UA", "罗马尼亚" to "RO", "立陶宛" to "LT",
        "拉脱维亚" to "LV", "爱沙尼亚" to "EE", "摩尔多瓦" to "MD", "保加利亚" to "BG", "捷克" to "CZ",
        "奥地利" to "AT", "挪威" to "NO", "爱尔兰" to "IE", "葡萄牙" to "PT", "墨西哥" to "MX",
        "智利" to "CL", "哥伦比亚" to "CO", "秘鲁" to "PE", "蒙古" to "MN", "尼泊尔" to "NP",
        "巴基斯坦" to "PK", "孟加拉" to "BD", "斯里兰卡" to "LK", "柬埔寨" to "KH", "老挝" to "LA",
        "缅甸" to "MM", "文莱" to "BN", "沙特" to "SA", "卡塔尔" to "QA", "科威特" to "KW",
        "巴林" to "BH", "阿曼" to "OM", "约旦" to "JO", "黎巴嫩" to "LB", "埃及" to "EG",
        "摩洛哥" to "MA", "尼日利亚" to "NG", "肯尼亚" to "KE", "新西兰" to "NZ", "哈萨克" to "KZ",
        "亚美尼亚" to "AM", "格鲁吉亚" to "GE", "阿塞拜疆" to "AZ", "白俄罗斯" to "BY", "塞尔维亚" to "RS",
        "克罗地亚" to "HR", "斯洛文尼亚" to "SI", "斯洛伐克" to "SK", "匈牙利" to "HU", "希腊" to "GR",
        "卢森堡" to "LU", "冰岛" to "IS", "中国" to "CN", "澳门" to "MO"
    )

    private val CODES = arrayOf(
        "HK" to "香港", "TW" to "台湾", "JP" to "日本", "SG" to "新加坡", "US" to "美国",
        "KR" to "韩国", "DE" to "德国", "GB" to "英国", "FR" to "法国", "NL" to "荷兰",
        "RU" to "俄罗斯", "CA" to "加拿大", "AU" to "澳大利亚", "IN" to "印度", "TR" to "土耳其",
        "PL" to "波兰", "DK" to "丹麦", "SE" to "瑞典", "FI" to "芬兰", "CH" to "瑞士",
        "IT" to "意大利", "ES" to "西班牙", "BR" to "巴西", "AR" to "阿根廷", "MY" to "马来西亚",
        "TH" to "泰国", "VN" to "越南", "PH" to "菲律宾", "ID" to "印尼", "AE" to "阿联酋",
        "IL" to "以色列", "ZA" to "南非", "UA" to "乌克兰", "RO" to "罗马尼亚", "LT" to "立陶宛",
        "LV" to "拉脱维亚", "EE" to "爱沙尼亚", "MD" to "摩尔多瓦", "BG" to "保加利亚", "CZ" to "捷克",
        "AT" to "奥地利", "NO" to "挪威", "IE" to "爱尔兰", "PT" to "葡萄牙", "MX" to "墨西哥",
        "CL" to "智利", "CO" to "哥伦比亚", "PE" to "秘鲁", "MN" to "蒙古", "NZ" to "新西兰",
        "KZ" to "哈萨克", "CN" to "中国", "MO" to "澳门"
    )

    /** 把 ISO 代码转成中文地区名；传入中文名则原样返回 */
    fun cnName(codeOrName: String?): String {
        if (codeOrName == null || codeOrName.isEmpty()) return ""
        if (codeOrName.length > 3) return codeOrName
        val up = codeOrName.uppercase(Locale.ROOT)
        for (p in COUNTRY) if (p.first == up) return p.second
        for (c in CODES) if (c.first == up) return c.second
        return codeOrName
    }

    fun countryFromName(name: String?): String {
        if (name == null || name.isEmpty()) return ""
        val up = name.uppercase(Locale.ROOT)
        for (p in COUNTRY) if (name.contains(p.first)) return p.second
        for (c in CODES) {
            val code = c.first
            var idx = up.indexOf(code)
            while (idx >= 0) {
                val leftOk = idx == 0 || !up[idx - 1].isLetter()
                val end = idx + code.length
                val rightOk = end >= up.length || !up[end].isLetter()
                if (leftOk && rightOk) return code
                idx = up.indexOf(code, idx + 1)
            }
        }
        return ""
    }

    private fun tryBase64(s: String): String? {
        val t = s.trim().replace("\r", "").replace("\n", "").replace(" ", "")
        if (t.length < 16) return null
        return try {
            val b = Base64.decode(t, Base64.DEFAULT)
            if (b == null || b.isEmpty()) return null
            val d = String(b, Charsets.UTF_8)
            if (d.contains("://") || d.contains("proxies:")) d else null
        } catch (e: Exception) {
            null
        }
    }

    fun parseSubscription(text: String?): List<Node> {
        if (text == null) return ArrayList()
        var body: String = text
        if (!body.contains("proxies:") && !body.contains("://")) {
            tryBase64(body)?.let { body = it }
        }
        val looksLinks = body.contains("vmess://") || body.contains("ss://") ||
                body.contains("trojan://") || body.contains("vless://")
        if (looksLinks && !body.contains("proxies:")) {
            val links = parseLinks(body)
            if (links.isNotEmpty()) return links
        }
        return parseYaml(body)
    }

    // ---------- YAML ----------

    private fun indentOf(line: String): Int {
        var i = 0
        while (i < line.length && (line[i] == ' ' || line[i] == '\t')) i++
        return i
    }

    fun parseYaml(text: String): List<Node> {
        val out = ArrayList<Node>()
        val lines = text.replace("\r", "").split("\n")
        var i = 0
        while (i < lines.size) {
            val line = lines[i]
            val t = line.trim()
            if (!t.startsWith("- ")) {
                i++
                continue
            }
            val after = t.substring(2).trim()
            if (after.isEmpty() || after.startsWith("#") || !after.contains(":")) {
                i++
                continue
            }
            val base = indentOf(line)
            val sb = StringBuilder()
            sb.append(line.substring(base))
            i++
            while (i < lines.size) {
                val l2 = lines[i]
                if (l2.trim().isEmpty()) {
                    i++
                    continue
                }
                val ind = indentOf(l2)
                if (ind <= base) break
                sb.append("\n").append(l2.substring(minOf(base, l2.length)))
                i++
            }
            toNode(sb.toString())?.let { out.add(it) }
        }
        return out
    }

    private fun toNode(block: String): Node? {
        val type = field(block, "type") ?: return null
        val server = field(block, "server") ?: return null
        val portS = field(block, "port") ?: return null
        val port = portS.trim().toIntOrNull() ?: return null
        if (port <= 0 || port > 65535) return null
        val t = type.trim().lowercase(Locale.ROOT)
        val allowed = setOf(
            "ss", "ssr", "vmess", "vless", "trojan", "hysteria", "hysteria2",
            "tuic", "wireguard", "socks5", "http", "anytls", "ssh", "mieru", "snell"
        )
        if (!allowed.contains(t)) return null
        val n = Node()
        n.type = t
        n.server = server.trim()
        n.port = port
        val nm = field(block, "name")
        n.name = if (nm == null) "${n.server}:$port" else nm.trim()
        n.country = countryFromName(n.name)
        n.block = block
        return n
    }

    fun field(block: String, key: String): String? {
        val m = Regex("(?:^|[\\s,{])" + Regex.escape(key) + "\\s*:\\s*([^,\\n}]*)").find(block)
        if (m != null) {
            var v = m.groupValues[1].trim()
            if (v.startsWith("\"") || v.startsWith("'")) v = v.substring(1)
            if (v.endsWith("\"") || v.endsWith("'")) v = v.dropLast(1)
            return v.trim()
        }
        return null
    }

    fun retag(block: String, tag: String): String {
        // 只认行首（含 "- name:"）真正的键，避免把 servername / sni 里的 name 一起改坏
        val line = Regex("(?m)^(\\s*-?\\s*)name\\s*:\\s*(\"[^\"]*\"|'[^']*'|[^,\\n}]*)")
        val lm = line.find(block)
        if (lm != null) {
            return block.substring(0, lm.range.first) + lm.groupValues[1] + "name: " + tag +
                    block.substring(lm.range.last + 1)
        }
        val re = Regex("(name\\s*:\\s*)(\"[^\"]*\"|'[^']*'|[^,\\n}]*)")
        val m = re.find(block)
        if (m != null) {
            return block.substring(0, m.range.first) + m.groupValues[1] + tag + block.substring(m.range.last + 1)
        }
        val t = block.trimStart()
        return if (t.startsWith("-")) block.replaceFirst(Regex("^\\s*-\\s*"), "- name: $tag, ") else block
    }

    // ---------- 链接 ----------

    private fun parseLinks(body: String): List<Node> {
        val out = ArrayList<Node>()
        for (raw in body.replace("\r", "").split("\n")) {
            val s = raw.trim()
            if (s.length < 8) continue
            try {
                when {
                    s.startsWith("vmess://") -> vmess(s.substring(8))?.let { out.add(it) }
                    s.startsWith("vless://") -> vless(s)?.let { out.add(it) }
                    s.startsWith("trojan://") -> trojan(s)?.let { out.add(it) }
                    s.startsWith("ss://") -> ss(s)?.let { out.add(it) }
                }
            } catch (e: Exception) {
            }
        }
        return out
    }

    private fun splitHostPort(hp: String): Pair<String, String>? {
        val i = hp.lastIndexOf(':')
        if (i < 0) return null
        var h = hp.substring(0, i)
        val p = hp.substring(i + 1)
        if (h.startsWith("[")) h = h.substring(1, h.length - 1)
        return h to p
    }

    private fun nameFromFragment(s: String, fallback: String): String {
        val i = s.indexOf('#')
        if (i < 0) return fallback
        return try {
            URLDecoder.decode(s.substring(i + 1), "UTF-8")
        } catch (e: Exception) {
            fallback
        }
    }

    private fun query(s: String): Map<String, String> {
        val m = HashMap<String, String>()
        val q = s.indexOf('?')
        if (q < 0) return m
        var rest = s.substring(q + 1)
        val h = rest.indexOf('#')
        if (h >= 0) rest = rest.substring(0, h)
        for (kv in rest.split("&")) {
            val e = kv.indexOf('=')
            if (e <= 0) continue
            try {
                m[kv.substring(0, e)] = URLDecoder.decode(kv.substring(e + 1), "UTF-8")
            } catch (ignored: Exception) {
            }
        }
        return m
    }

    private fun base(type: String, server: String, port: Int, name: String): Node {
        val n = Node()
        n.type = type
        n.server = server
        n.port = port
        n.name = name
        n.country = countryFromName(name)
        return n
    }

/** YAML 双引号字符串：值里出现冒号、井号、引号、空格时不加引号会把整份配置写坏 */
    private fun q(v: String): String =
        "\"" + v.replace("\\", "\\\\").replace("\"", "\\\"") + "\""

    /** ws 的 Host 头：只留第一段，去掉空白与引号，避免 mihomo 判定 headers[Host] invalid */
    private fun cleanHost(v: String): String =
        v.trim().split(",")[0].replace("\"", "").replace(" ", "").trim()

    private fun wsBlock(path: String, host: String?): String {
        val sb = StringBuilder()
        sb.append("  ws-opts:\n    path: ").append(q(path.ifEmpty { "/" })).append("\n")
        if (host != null) {
            val h = cleanHost(host)
            if (h.isNotEmpty()) sb.append("    headers:\n      Host: ").append(q(h)).append("\n")
        }
        return sb.toString()
    }

    private fun vmess(b64: String): Node? {
        val dec = Base64.decode(b64.trim(), Base64.DEFAULT)
        val o = JSONObject(String(dec, Charsets.UTF_8))
        val add = o.optString("add")
        val port = o.optInt("port")
        if (add.isEmpty() || port == 0) return null
        val ps = o.optString("ps", add)
        val n = base("vmess", add, port, ps)
        val net = o.optString("net", "tcp").ifEmpty { "tcp" }
        val sb = StringBuilder()
        sb.append("- name: ").append(q(ps)).append("\n")
        sb.append("  type: vmess\n")
        sb.append("  server: ").append(add).append("\n")
        sb.append("  port: ").append(port).append("\n")
        sb.append("  uuid: ").append(q(o.optString("id"))).append("\n")
        sb.append("  alterId: ").append(o.optInt("aid", 0)).append("\n")
        sb.append("  cipher: ").append(q(o.optString("scy", "auto").ifEmpty { "auto" })).append("\n")
        sb.append("  network: ").append(net).append("\n")
        if (o.optString("tls") == "tls") sb.append("  tls: true\n")
        val host = o.optString("host")
        if (host.isNotEmpty()) sb.append("  servername: ").append(q(host)).append("\n")
        val path = o.optString("path")
        if (net == "ws") {
            sb.append(wsBlock(path, host))
        } else if (net == "grpc") {
            sb.append("  grpc-opts:\n    grpc-service-name: ").append(q(path)).append("\n")
        }
        n.block = sb.toString().trim()
        return n
    }

    private fun vless(s: String): Node? {
        val body = s.substring(8)
        val at = body.indexOf('@')
        if (at < 0) return null
        val uuid = body.substring(0, at)
        val hostPart = body.substring(at + 1)
        val q = hostPart.indexOf('?')
        val hash = hostPart.indexOf('#')
        var hp = hostPart
        if (q >= 0) hp = hostPart.substring(0, q) else if (hash >= 0) hp = hostPart.substring(0, hash)
        val sp = splitHostPort(hp) ?: return null
        val port = sp.second.trim().toIntOrNull() ?: return null
        val p = query(s)
        val name = nameFromFragment(s, sp.first)
        val n = base("vless", sp.first, port, name)
        val sb = StringBuilder()
        sb.append("- name: ").append(q(name)).append("\n")
        sb.append("  type: vless\n")
        sb.append("  server: ").append(sp.first).append("\n")
        sb.append("  port: ").append(port).append("\n")
        sb.append("  uuid: ").append(q(uuid)).append("\n")
        val security = p["security"] ?: "none"
        if (security == "tls" || security == "reality") {
            sb.append("  tls: true\n")
            p["sni"]?.let { sb.append("  servername: ").append(q(it)).append("\n") }
            if (security == "reality") {
                sb.append("  reality-opts:\n")
                p["pbk"]?.let { sb.append("    public-key: ").append(q(it)).append("\n") }
                p["sid"]?.let { sb.append("    short-id: ").append(q(it)).append("\n") }
            }
        }
        val net = p["type"] ?: "tcp"
        sb.append("  network: ").append(net).append("\n")
        if (net == "ws") {
            sb.append(wsBlock(p["path"] ?: "/", p["host"]))
        } else if (net == "grpc") {
            sb.append("  grpc-opts:\n    grpc-service-name: ").append(q(p["serviceName"] ?: "")).append("\n")
        }
        n.block = sb.toString().trim()
        return n
    }

    private fun trojan(s: String): Node? {
        val body = s.substring(9)
        val at = body.indexOf('@')
        if (at < 0) return null
        val pass = body.substring(0, at)
        val hostPart = body.substring(at + 1)
        val q = hostPart.indexOf('?')
        val hash = hostPart.indexOf('#')
        var hp = hostPart
        if (q >= 0) hp = hostPart.substring(0, q) else if (hash >= 0) hp = hostPart.substring(0, hash)
        val sp = splitHostPort(hp) ?: return null
        val port = sp.second.trim().toIntOrNull() ?: return null
        val p = query(s)
        val name = nameFromFragment(s, sp.first)
        val n = base("trojan", sp.first, port, name)
        val sb = StringBuilder()
        sb.append("- name: ").append(q(name)).append("\n")
        sb.append("  type: trojan\n")
        sb.append("  server: ").append(sp.first).append("\n")
        sb.append("  port: ").append(port).append("\n")
        sb.append("  password: ").append(q(pass)).append("\n")
        p["sni"]?.let { sb.append("  sni: ").append(q(it)).append("\n") }
        if (p.containsKey("allowInsecure")) sb.append("  skip-cert-verify: true\n")
        val net = p["type"] ?: "tcp"
        if (net == "ws") {
            sb.append("  network: ws\n").append(wsBlock(p["path"] ?: "/", p["host"]))
        }
        n.block = sb.toString().trim()
        return n
    }

    private fun ss(s: String): Node? {
        var body = s.substring(5)
        var name = nameFromFragment(body, "")
        val hash = body.indexOf('#')
        if (hash >= 0) body = body.substring(0, hash)
        var host: String
        var portS: String
        var cred: String
        if (body.contains("@")) {
            val at = body.lastIndexOf('@')
            cred = body.substring(0, at)
            var hp = body.substring(at + 1)
            val q = hp.indexOf('?')
            if (q >= 0) hp = hp.substring(0, q)
            val sp = splitHostPort(hp) ?: return null
            host = sp.first
            portS = sp.second
            if (!cred.contains(":")) {
                cred = try {
                    String(Base64.decode(cred, Base64.DEFAULT), Charsets.UTF_8)
                } catch (e: Exception) {
                    cred
                }
            }
        } else {
            val dec = try {
                String(Base64.decode(body, Base64.DEFAULT), Charsets.UTF_8)
            } catch (e: Exception) {
                return null
            }
            val at = dec.lastIndexOf('@')
            if (at < 0) return null
            cred = dec.substring(0, at)
            val sp = splitHostPort(dec.substring(at + 1)) ?: return null
            host = sp.first
            portS = sp.second
        }
        val c = cred.indexOf(':')
        if (c < 0) return null
        val method = cred.substring(0, c)
        val pass = cred.substring(c + 1)
        val port = portS.trim().toIntOrNull() ?: return null
        if (name.isEmpty()) name = host
        val n = base("ss", host, port, name)
        val sb = StringBuilder()
        sb.append("- name: ").append(q(name)).append("\n")
        sb.append("  type: ss\n")
        sb.append("  server: ").append(host).append("\n")
        sb.append("  port: ").append(port).append("\n")
        sb.append("  cipher: ").append(q(method)).append("\n")
        sb.append("  password: ").append(q(pass)).append("\n")
        sb.append("  udp: true\n")
        n.block = sb.toString().trim()
        return n
    }
}
