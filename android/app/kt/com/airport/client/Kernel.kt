package com.airport.client

import android.content.Context
import android.util.Log
import java.io.BufferedReader
import java.io.File
import java.io.FileOutputStream
import java.io.InputStreamReader
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URL
import java.net.URLEncoder

/** mihomo 内核进程与 REST 控制 */
class Kernel(val ctrlPort: Int, val secret: String) {

    var proc: Process? = null

    fun start(ctx: Context, home: File, cfgPath: String): Boolean {
        return try {
            val bin = ensureBinary(ctx)
            home.mkdirs()
            val pb = ProcessBuilder(bin.absolutePath, "-d", home.absolutePath, "-f", cfgPath)
            // Go 运行时的内存约束：软上限 + 更积极的回收，减少常驻内存与后台被杀概率
            try {
                val env = pb.environment()
                env["GOMEMLIMIT"] = "192MiB"
                env["GOGC"] = "100"
                env["GODEBUG"] = "madvdontneed=1"
            } catch (ignored: Throwable) {
            }
            pb.redirectErrorStream(true)
            val p = pb.start()
            proc = p
            Thread {
                var n = 0
                try {
                    BufferedReader(InputStreamReader(p.inputStream, Charsets.UTF_8)).use { br ->
                        var line = br.readLine()
                        while (line != null) {
                            Log.w(TAG, line)
                            // 内核自身的报错必须落到文件里，否则启动失败无从判断
                            if (n++ < 200) dlog(ctx, "k " + line.take(240))
                            line = br.readLine()
                        }
                    }
                } catch (ignored: Exception) {
                }
                try {
                    dlog(ctx, "kernel exit " + p.waitFor())
                } catch (ignored: Exception) {
                }
            }.apply { isDaemon = true }.start()
            val ok = waitReady(20000)
            // 起不来就必须把进程收掉：留着它会一直占着端口和内存，
            // 之后再起测试内核会撞上端口冲突，越抓越起不来
            if (!ok) stop()
            ok
        } catch (e: Exception) {
            Log.e(TAG, "start fail", e)
            dlog(ctx, "start fail: " + e)
            stop()
            false
        }
    }

    fun alive(): Boolean {
        val p = proc ?: return false
        return try {
            p.exitValue()
            false
        } catch (e: IllegalThreadStateException) {
            true
        }
    }

    fun waitReady(ms: Int): Boolean {
        val end = System.currentTimeMillis() + ms
        while (System.currentTimeMillis() < end) {
            val p = proc
            if (p != null) {
                try {
                    p.exitValue()
                    return false
                } catch (ignored: IllegalThreadStateException) {
                }
            }
            val v = http("http://127.0.0.1:$ctrlPort/version", secret, 1200)
            if (v != null && v.contains("version")) return true
            try {
                Thread.sleep(220)
            } catch (ignored: InterruptedException) {
            }
        }
        return false
    }

    fun stop() {
        val p = proc ?: return
        proc = null
        try {
            p.destroy()
        } catch (ignored: Exception) {
        }
        // 只发 SIGTERM 不够：内核卡在网络栈上时不理会，进程会留着，
        // 一秒内没退掉就强杀，保证端口真正释放
        try {
            if (!p.waitFor(1, java.util.concurrent.TimeUnit.SECONDS)) p.destroyForcibly()
        } catch (ignored: Exception) {
            try {
                p.destroyForcibly()
            } catch (ignored2: Exception) {
            }
        }
        try {
            p.inputStream.close()
        } catch (ignored: Exception) {
        }
    }

    fun select(group: String, name: String): Boolean {
        return try {
            if (name.contains("/")) return false
            val body = "{\"name\":\"" + name.replace("\\", "\\\\").replace("\"", "\\\"") + "\"}"
            val r = put("http://127.0.0.1:$ctrlPort/proxies/" + URLEncoder.encode(group, "UTF-8"), body, 3000)
            r != null && !r.contains("\"message\"")
        } catch (e: Exception) {
            false
        }
    }

    /** 切换并复核：mihomo 偶尔返回成功但实际未生效，复核失败再补切一次 */
    fun selectVerified(group: String, name: String): Boolean {
        if (!select(group, name)) return false
        val cur = current(group)
        if (cur == null || cur == name) return true
        return select(group, name) && current(group) == name
    }

    fun current(group: String): String? {
        val r = http("http://127.0.0.1:$ctrlPort/proxies/" + URLEncoder.encode(group, "UTF-8"), secret, 2000) ?: return null
        val i = r.indexOf("\"now\":")
        if (i < 0) return null
        val s = r.indexOf('"', i + 6)
        if (s < 0) return null
        val e = r.indexOf('"', s + 1)
        if (e < 0) return null
        return r.substring(s + 1, e)
    }

    // 探测地址：只问 gstatic 会误判——有些节点（尤其 ss/中转）访问 gstatic 被拦，
    // 但 Cloudflare 完全正常，于是被错标「失效」。两个都问，任一个通就算可达。
    private val probeUrls = arrayOf(
        "https://www.gstatic.com/generate_204",
        "https://cp.cloudflare.com/generate_204"
    )

    fun delay(name: String, timeoutMs: Int): Int {
        for (u in probeUrls) {
            val d = delayOne(name, timeoutMs, u)
            if (d >= 0) return d
        }
        return -1
    }

    private fun delayOne(name: String, timeoutMs: Int, probe: String): Int {
        return try {
            val url = "http://127.0.0.1:$ctrlPort/proxies/" + URLEncoder.encode(name, "UTF-8") +
                    "/delay?timeout=" + timeoutMs + "&url=" + URLEncoder.encode(probe, "UTF-8")
            val r = http(url, secret, timeoutMs + 2500) ?: return -1
            val i = r.indexOf("\"delay\":")
            if (i < 0) return -1
            var j = i + 8
            val sb = StringBuilder()
            while (j < r.length && r[j].isDigit()) {
                sb.append(r[j])
                j++
            }
            if (sb.isEmpty()) -1 else sb.toString().toInt()
        } catch (e: Exception) {
            -1
        }
    }

    private fun put(url: String, body: String, timeoutMs: Int): String? {
        var c: HttpURLConnection? = null
        return try {
            c = URL(url).openConnection() as HttpURLConnection
            c.requestMethod = "PUT"
            c.doOutput = true
            c.connectTimeout = timeoutMs
            c.readTimeout = timeoutMs
            c.setRequestProperty("Content-Type", "application/json")
            if (secret.isNotEmpty()) c.setRequestProperty("Authorization", "Bearer $secret")
            c.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            val code = c.responseCode
            val ins = if (code >= 400) c.errorStream else c.inputStream
            if (ins == null) "" else BufferedReader(InputStreamReader(ins, Charsets.UTF_8)).use { br ->
                val sb = StringBuilder()
                var l = br.readLine()
                while (l != null) {
                    sb.append(l)
                    l = br.readLine()
                }
                sb.toString()
            }
        } catch (e: Exception) {
            null
        } finally {
            c?.disconnect()
        }
    }

    companion object {
        const val TAG = "AirPortKernel"

        private fun dlog(ctx: Context, s: String) {
            try {
                File(ctx.getExternalFilesDir(null), "kernel.log").appendText(s + "\n")
            } catch (ignored: Exception) {
            }
        }

        fun ensureBinary(ctx: Context): File {
            val libDir = ctx.applicationInfo.nativeLibraryDir
            val lib = File(libDir, "libmihomo.so")
            dlog(ctx, "libDir=" + libDir + " exists=" + lib.exists() + " len=" + lib.length())
            if (lib.exists() && lib.length() > 1000000L) {
                try { lib.setExecutable(true, false) } catch (ignored: Exception) {}
                dlog(ctx, "useLib canExec=" + lib.canExecute())
                if (lib.canExecute()) return lib
            }
            val bin = File(ctx.filesDir, "bin/mihomo")
            bin.parentFile?.mkdirs()
            if (!bin.exists() || bin.length() < 1000000L) {
                var hasPack = false
                try {
                    ctx.assets.open("kernel/mihomo.gz").close()
                    hasPack = true
                } catch (ignored: Throwable) {
                }
                if (hasPack) {
                    val raw = java.util.zip.GZIPInputStream(ctx.assets.open("kernel/mihomo.gz"), 65536)
                    raw.use { ins ->
                        FileOutputStream(bin).use { out ->
                            val buf = ByteArray(65536)
                            var n = ins.read(buf)
                            while (n > 0) {
                                out.write(buf, 0, n)
                                n = ins.read(buf)
                            }
                        }
                    }
                }
            }
            if (!bin.exists() || bin.length() < 1000000L) {
                dlog(ctx, "no usable kernel: lib not executable and no assets/kernel/mihomo.gz")
                throw IllegalStateException("内核不可用：libmihomo.so 无法执行，且 APK 内没有备用内核")
            }
            bin.setExecutable(true, false)
            dlog(ctx, "fallback=" + bin.absolutePath + " canExec=" + bin.canExecute() + " len=" + bin.length())
            return bin
        }

        fun http(url: String, secret: String, timeoutMs: Int): String? {
            var c: HttpURLConnection? = null
            return try {
                c = URL(url).openConnection() as HttpURLConnection
                c.connectTimeout = timeoutMs
                c.readTimeout = timeoutMs
                c.setRequestProperty("Accept", "application/json")
                if (secret.isNotEmpty()) c.setRequestProperty("Authorization", "Bearer $secret")
                val code = c.responseCode
                val ins = if (code >= 400) c.errorStream else c.inputStream
                if (ins == null) null else BufferedReader(InputStreamReader(ins, Charsets.UTF_8)).use { br ->
                    val sb = StringBuilder()
                    var l = br.readLine()
                    while (l != null) {
                        sb.append(l)
                        l = br.readLine()
                    }
                    sb.toString()
                }
            } catch (e: Exception) {
                null
            } finally {
                c?.disconnect()
            }
        }

        /** 通过本地代理真实访问一个网址，返回是否拿到 2xx/3xx 响应 */
        fun reach(proxyPort: Int, url: String, timeoutMs: Int): Boolean {
            var c: HttpURLConnection? = null
            return try {
                val p = Proxy(Proxy.Type.HTTP, InetSocketAddress("127.0.0.1", proxyPort))
                val u = URL(url)
                c = u.openConnection(p) as HttpURLConnection
                c.connectTimeout = timeoutMs
                c.readTimeout = timeoutMs
                c.instanceFollowRedirects = false
                c.setRequestProperty("User-Agent", "AirPort/1.0")
                val code = c.responseCode
                code in 200..399
            } catch (t: Throwable) {
                false
            } finally {
                try {
                    c?.disconnect()
                } catch (ignored: Throwable) {
                }
            }
        }

        /**
         * 测速样本源：HTTP 优先。免费节点大量卡在 TLS 握手上，https 的测速地址会把
         * 「节点其实能用」误判成 0 KB/s；多个源轮换，避免全押在一个站上被限速。
         */
        private fun speedUrl(idx: Int, bytes: Int): String = when (((idx % 4) + 4) % 4) {
            0 -> "http://speed.cloudflare.com/__down?bytes=$bytes"
            1 -> "http://cachefly.cachefly.net/3mb.test"
            2 -> "http://ipv4.download.thinkbroadband.com/5MB.zip"
            else -> "https://speed.cloudflare.com/__down?bytes=$bytes"
        }

        /**
         * 通过本地代理真实下载，返回 KB/s。
         * 从 [srcPref] 指定的源开始，主源跑不出流量就换下一个源（最多 3 个），
         * 只要任意一个源真的下了数据就返回，避免「源挂了 → 整批节点全判死」。
         */
        fun speed(proxyPort: Int, bytes: Int, timeoutMs: Int, earlyMinKBps: Double = 0.0, abortBelowKBps: Double = 0.0, srcPref: Int = 0): Double {
            var best = 0.0
            val hardEnd = System.currentTimeMillis() + timeoutMs + 2600L
            for (k in 0 until 3) {
                val v = speedOne(proxyPort, speedUrl(srcPref + k, bytes), timeoutMs, earlyMinKBps, abortBelowKBps)
                if (v > best) best = v
                if (v > 0.0) return v
                if (System.currentTimeMillis() + 1200 > hardEnd) break
            }
            return best
        }

        /** 单个源下载一段，返回 KB/s；首块数据 1.2 秒还没到就判这一段失败，省下一次空等 */
        private fun speedOne(proxyPort: Int, url: String, timeoutMs: Int, earlyMinKBps: Double, abortBelowKBps: Double): Double {
            var c: HttpURLConnection? = null
            return try {
                val p = Proxy(Proxy.Type.HTTP, InetSocketAddress("127.0.0.1", proxyPort))
                val u = URL(url)
                c = u.openConnection(p) as HttpURLConnection
                c.connectTimeout = 6000
                c.readTimeout = timeoutMs
                c.instanceFollowRedirects = true
                c.setRequestProperty("User-Agent", "Mozilla/5.0 (Linux; Android 14) AirPort/1.0")
                val t0 = System.currentTimeMillis()
                var total = 0L
                c.inputStream.use { ins ->
                    val buf = ByteArray(32768)
                    val deadline = t0 + timeoutMs
                    // 首块数据 1.2 秒还没到就直接判死，省下整整一个超时的空等
                    val holder = arrayOfNulls<Int>(1)
                    val reader = Thread {
                        try { holder[0] = ins.read(buf) } catch (t: Throwable) { holder[0] = -1 }
                    }
                    reader.isDaemon = true
                    reader.start()
                    reader.join(1200)
                    val first = holder[0]
                    if (first == null || first <= 0) {
                        try { c.disconnect() } catch (ignored: Throwable) {}
                        return 0.0
                    }
                    var n: Int = first
                    while (n > 0) {
                        total += n
                        val el = System.currentTimeMillis() - t0
                        if (System.currentTimeMillis() > deadline) break
                        if (earlyMinKBps > 0 && el > 2000 && total / 1024.0 / (el / 1000.0) < earlyMinKBps / 3.0) break
                        if (abortBelowKBps > 0 && el > 1800 && total / 1024.0 / (el / 1000.0) < abortBelowKBps * 0.5) break
                        n = ins.read(buf)
                    }
                }
                var dt = System.currentTimeMillis() - t0
                if (dt < 50) dt = 50
                total / 1024.0 / (dt / 1000.0)
            } catch (e: Exception) {
                0.0
            } finally {
                try { c?.disconnect() } catch (ignored: Throwable) {}
            }
        }

        /**
         * 多连接聚合测速：同一节点上并发开 [conns] 条连接，各自下载 [bytesPerConn]，
         * 把每条连接的速度加起来。单连接容易卡在服务端限速或单流窗口上，测不出真实带宽；
         * 精测阶段独占带宽跑这个，成绩才接近实际使用体验。
         */
        /**
         * 全速测速：在 [windowMs] 窗口里持续下载 100MB 级大样本，边下边回报瞬时速度。
         * 样本按候选列表择优——某条连接能下完就继续用同一个，失败才换下一个，这样在不同网络环境下
         * 都能自动挑到真正跑得动的样本；6 条连接各分到一个不同的源，避免全押在同一个源上被单站限速。
         * 返回窗口内平均 KB/s；累计字节与耗时通过 [onTick] 实时给出去。
         */
        fun speedLive(proxyPort: Int, conns: Int, windowMs: Int,
                      onTick: (kbps: Double, bytes: Long, elapsedMs: Int) -> Unit,
                      shouldStop: () -> Boolean = { false }): Double {
            val urls = arrayOf(
                "https://speed.cloudflare.com/__down?bytes=104857600",
                "https://cachefly.cachefly.net/100mb.test",
                "https://proof.ovh.net/files/100Mb.dat",
                "https://sgp-ping.vultr.com/vultr.com.100MB.bin",
                "http://ipv4.download.thinkbroadband.com/100MB.zip",
                "https://lg-sin.fdcservers.net/100MBtest.zip"
            )
            val total = java.util.concurrent.atomic.AtomicLong(0)
            val stop = java.util.concurrent.atomic.AtomicBoolean(false)
            val firstAt = java.util.concurrent.atomic.AtomicLong(-1)
            val t0 = System.currentTimeMillis()
            val ths = ArrayList<Thread>()
            val n = if (conns < 1) 1 else conns
            for (i in 0 until n) {
                val t = Thread {
                    var idx = i % urls.size
                    while (!stop.get() && !shouldStop()) {
                        var c: HttpURLConnection? = null
                        try {
                            val p = Proxy(Proxy.Type.HTTP, InetSocketAddress("127.0.0.1", proxyPort))
                            c = URL(urls[idx]).openConnection(p) as HttpURLConnection
                            c.connectTimeout = 8000
                            c.readTimeout = 15000
                            c.instanceFollowRedirects = true
                            c.setRequestProperty("User-Agent", "Mozilla/5.0 (Linux; Android 14) AirPort/1.0")
                            c.inputStream.use { ins ->
                                val buf = ByteArray(65536)
                                while (!stop.get() && !shouldStop()) {
                                    val k = ins.read(buf)
                                    if (k <= 0) break
                                    total.addAndGet(k.toLong())
                                    if (firstAt.get() < 0) firstAt.compareAndSet(-1L, System.currentTimeMillis())
                                }
                            }
                        } catch (t2: Throwable) {
                            idx = (idx + 1) % urls.size
                            try { Thread.sleep(200) } catch (ignored: InterruptedException) {}
                        } finally {
                            try { c?.disconnect() } catch (ignored: Throwable) {}
                        }
                    }
                }
                t.isDaemon = true
                t.start()
                ths.add(t)
            }
            var lastB = 0L
            var lastT = 0L
            while (System.currentTimeMillis() - t0 < windowMs && !shouldStop()) {
                try { Thread.sleep(300) } catch (ignored: InterruptedException) {}
                val cur = total.get()
                val now = System.currentTimeMillis() - t0
                var kb = 0.0
                if (lastT > 0L && now > lastT) kb = (cur - lastB) / 1024.0 / ((now - lastT) / 1000.0)
                lastB = cur
                lastT = now
                try { onTick(kb, cur, now.toInt()) } catch (ignored: Throwable) {}
            }
            stop.set(true)
            for (t in ths) {
                try { t.join(1200) } catch (ignored: InterruptedException) {}
            }
            val got = total.get()
            if (got <= 0L) return 0.0
            val fb = firstAt.get()
            var span = (System.currentTimeMillis() - (if (fb > 0) fb else t0)) / 1000.0
            if (span < 1.0) span = 1.0
            return got / 1024.0 / span
        }

        fun speedMulti(proxyPort: Int, conns: Int, bytesPerConn: Int, timeoutMs: Int, earlyMinKBps: Double = 0.0, abortBelowKBps: Double = 0.0): Double {
            if (conns <= 1) return speed(proxyPort, bytesPerConn, timeoutMs, earlyMinKBps, abortBelowKBps, 0)
            val res = DoubleArray(conns)
            val ths = ArrayList<Thread>()
            val per = if (earlyMinKBps > 0) earlyMinKBps / conns else 0.0
            val abortPer = if (abortBelowKBps > 0) abortBelowKBps / conns else 0.0
            for (i in 0 until conns) {
                val t = Thread { res[i] = speed(proxyPort, bytesPerConn, timeoutMs, per, abortPer, i) }
                t.isDaemon = true
                t.start()
                ths.add(t)
            }
            for (t in ths) {
                try {
                    t.join(timeoutMs + 5000L)
                } catch (ignored: InterruptedException) {
                }
            }
            var sum = 0.0
            for (v in res) sum += v
            return sum
        }

        /** YAML 双引号字符串：节点名里出现冒号、井号、引号时不做转义会把配置写坏 */
    fun quoteYaml(v: String): String =
        "\"" + v.replace("\\", "\\\\").replace("\"", "\\\"") + "\""

    // 由界面写入的运行期选项（DNS / 嗅探 / IPv6），配置生成时直接用
    @Volatile var optDns: String = ""
    @Volatile var optSniff: Boolean = true
    @Volatile var optIpv6: Boolean = false

    fun applyPrefs(c: android.content.Context) {
        optDns = Prefs.dnsList(c)
        optSniff = Prefs.sniff(c)
        optIpv6 = Prefs.ipv6(c)
    }

    fun buildConfig(
            nodes: List<Node>,
            groupName: String,
            mixedPort: Int,
            ctrlPort: Int,
            secret: String,
            rules: List<String>? = null
        ): String {
            val sb = StringBuilder()
            sb.append("mixed-port: ").append(mixedPort).append("\n")
            sb.append("allow-lan: false\n")
            sb.append("bind-address: 127.0.0.1\n")
            sb.append("mode: rule\n")
            sb.append("log-level: warning\n")
            sb.append("ipv6: ").append(if (optIpv6) "true" else "false").append("\n")
            sb.append("unified-delay: true\n")
            sb.append("tcp-concurrent: true\n")
            sb.append("find-process-mode: off\n")
            sb.append("geo-auto-update: false\n")
            sb.append("keep-alive-interval: 30\n")
            sb.append("keep-alive-idle: 600\n")
            sb.append("profile:\n  store-selected: false\n  store-fakeip: false\n")
            sb.append("external-controller: 127.0.0.1:").append(ctrlPort).append("\n")
            if (secret.isNotEmpty()) sb.append("secret: \"").append(secret).append("\"\n")
            sb.append("dns:\n  enable: true\n  ipv6: ").append(if (optIpv6) "true" else "false").append("\n  use-hosts: false\n  enhanced-mode: redir-host\n")
            sb.append("  default-nameserver:\n    - 223.5.5.5\n    - 119.29.29.29\n")
            sb.append("  proxy-server-nameserver:\n    - 223.5.5.5\n    - 119.29.29.29\n")
            val dns = optDns.split(",", " ", ";").map { it.trim() }.filter { it.isNotEmpty() }
            val nsList = if (dns.isEmpty()) listOf("223.5.5.5", "119.29.29.29", "8.8.8.8") else dns
            sb.append("  nameserver:\n")
            for (d in nsList) sb.append("    - ").append(d).append("\n")
            sb.append("sniffer:\n")
            sb.append("  enable: ").append(if (optSniff) "true" else "false").append("\n")
            sb.append("  parse-pure-ip: true\n")
            sb.append("  override-destination: true\n")
            sb.append("  sniff:\n")
            sb.append("    TLS:\n      ports: [443, 8443]\n")
            sb.append("    HTTP:\n      ports: [80, 8080-8880]\n      override-destination: true\n")
            sb.append("    QUIC:\n      ports: [443, 8443]\n")
            sb.append("  skip-domain:\n")
            sb.append("    - \"+.push.apple.com\"\n")
            sb.append("    - \"Mijia Cloud\"\n")
            sb.append("proxies:\n")
            for (n in nodes) sb.append(indentBlock(n.block)).append("\n")
            sb.append("proxy-groups:\n")
            sb.append("  - name: ").append(quoteYaml(groupName)).append("\n")
            sb.append("    type: select\n")
            sb.append("    proxies:\n")
            for (n in nodes) sb.append("      - ").append(quoteYaml(n.name)).append("\n")
            sb.append("rules:\n")
            if (rules != null) {
                for (r in rules) sb.append("  - ").append(r).append("\n")
            }
            sb.append("  - MATCH,").append(groupName).append("\n")
            return sb.toString()
        }

        fun indentBlock(block: String): String {
            val sb = StringBuilder()
            val lines = block.replace("\r", "").split("\n")
            var first = true
            for (raw in lines) {
                val l = if (first) raw.trim() else raw
                first = false
                if (l.trim().isEmpty()) continue
                sb.append("  ").append(l).append("\n")
            }
            if (sb.isNotEmpty()) sb.setLength(sb.length - 1)
            return sb.toString()
        }
    }
}
