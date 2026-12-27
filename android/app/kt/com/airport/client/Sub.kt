package com.airport.client

import java.io.DataOutputStream
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL

/** 订阅生成与上传 */
object Sub {

    /** 节点名可能带冒号、#、引号等 YAML 特殊字符，必须整体加引号并转义 */
    private fun yamlName(n: String): String =
        "\"" + n.replace("\\", "\\\\").replace("\"", "\\\"") + "\""

    fun build(nodes: List<Node>): String {
        val sb = StringBuilder()
        sb.append("mixed-port: 7890\n")
        sb.append("allow-lan: false\n")
        sb.append("mode: rule\n")
        sb.append("log-level: info\n")
        sb.append("dns:\n  enable: true\n  ipv6: false\n")
        sb.append("  nameserver:\n    - 223.5.5.5\n    - 119.29.29.29\n")
        sb.append("proxies:\n")
        for (n in nodes) sb.append(Kernel.indentBlock(n.block)).append("\n")
        sb.append("proxy-groups:\n")
        sb.append("  - name: 自动选择\n    type: url-test\n    url: https://www.gstatic.com/generate_204\n")
        sb.append("    interval: 300\n    tolerance: 60\n    proxies:\n")
        for (n in nodes) sb.append("      - ").append(yamlName(n.name)).append("\n")
        sb.append("  - name: \"PROXY\"\n    type: select\n    proxies:\n      - \"自动选择\"\n")
        for (n in nodes) sb.append("      - ").append(yamlName(n.name)).append("\n")
        sb.append("      - DIRECT\n")
        sb.append("rules:\n")
        sb.append("  - DOMAIN-SUFFIX,cn,DIRECT\n")
        sb.append("  - DOMAIN-SUFFIX,local,DIRECT\n")
        sb.append("  - IP-CIDR,127.0.0.0/8,DIRECT,no-resolve\n")
        sb.append("  - IP-CIDR,10.0.0.0/8,DIRECT,no-resolve\n")
        sb.append("  - IP-CIDR,172.16.0.0/12,DIRECT,no-resolve\n")
        sb.append("  - IP-CIDR,192.168.0.0/16,DIRECT,no-resolve\n")
        sb.append("  - IP-CIDR,100.64.0.0/10,DIRECT,no-resolve\n")
        sb.append("  - IP-CIDR,169.254.0.0/16,DIRECT,no-resolve\n")
        sb.append("  - IP-CIDR,224.0.0.0/4,DIRECT,no-resolve\n")
        // 不用 GEOIP 规则：订阅方缺少 geoip 数据时会直接加载失败（小火箭/Clash 都一样），
        // 改成显式域名列表，零数据依赖
        for (d in Rules.CN_DOMAINS) sb.append("  - DOMAIN-SUFFIX,").append(d).append(",DIRECT\n")
        sb.append("  - MATCH,PROXY\n")
        return sb.toString()
    }

    fun save(dir: File, content: String): File? = try {
        dir.mkdirs()
        val f = File(dir, "airport.yaml")
        f.writeText(content, Charsets.UTF_8)
        f
    } catch (e: Exception) {
        null
    }

    /** 一次上传结果：url 为空表示全部失败，detail 说明各端点情况 */
    class Up(val url: String, val detail: String)

    /**
     * 多端点竞速上传，谁先成功用谁。
     * 之前只打 litterbox + paste.rs：catbox 在国内基本连不上、paste.rs 时通时不通，
     * 所以经常整条链路失败。现在同时打 5 个点（envs.sh / ntfy / paste.rs / litterbox / 0x0.st），
     * 任意一个成功就返回，全失败才报错，并把失败的点列出来。
     */
    fun uploadEx(file: File?): Up {
        if (file == null || !file.exists()) return Up("", "本地订阅文件写入失败")
        val bytes = try {
            file.readBytes()
        } catch (e: Exception) {
            return Up("", "读取订阅文件失败")
        }

        val ops: List<Pair<String, (ByteArray) -> String>> = listOf(
            "envs.sh" to { b -> upMultipart("https://envs.sh", "file", "airport.yaml", b) },
            "ntfy" to { b -> upNtfy(b) },
            "paste.rs" to { b -> upRaw("https://paste.rs", b) },
            "litterbox" to { b -> upLitter(b) },
            "0x0" to { b -> upMultipart("https://0x0.st", "file", "airport.yaml", b) }
        )

        val winner = java.util.concurrent.atomic.AtomicReference("")
        val done = java.util.concurrent.atomic.AtomicBoolean(false)
        val latch = java.util.concurrent.CountDownLatch(1)
        val errs = java.util.Collections.synchronizedList(ArrayList<String>())

        for ((name, fn) in ops) {
            Thread {
                val r = try {
                    fn(bytes)
                } catch (t: Throwable) {
                    ""
                }
                if (r.startsWith("http")) {
                    if (done.compareAndSet(false, true)) {
                        winner.set(r)
                        latch.countDown()
                    }
                } else {
                    errs.add(name)
                    if (errs.size >= ops.size) latch.countDown()
                }
            }.start()
        }

        try {
            latch.await(18, java.util.concurrent.TimeUnit.SECONDS)
        } catch (ignored: Exception) {
        }
        val u = winner.get()
        return if (u.isNotEmpty()) Up(u, "") else Up("", errs.joinToString("/"))
    }

    fun upload(file: File?): String = uploadEx(file).url

    /** 通用 multipart 上传（0x0 系：envs.sh、0x0.st 都是 POST 一个 file 字段） */
    private fun upMultipart(url: String, field: String, name: String, bytes: ByteArray): String {
        val boundary = "----AirPortBoundary" + System.nanoTime()
        var c: HttpURLConnection? = null
        return try {
            c = URL(url).openConnection() as HttpURLConnection
            c.doOutput = true
            c.connectTimeout = 8000
            c.readTimeout = 20000
            c.requestMethod = "POST"
            c.setRequestProperty("User-Agent", "AirPort/1.0 (Android)")
            c.setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
            DataOutputStream(c.outputStream).use { out ->
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"$field\"; filename=\"$name\"\r\n")
                out.writeBytes("Content-Type: text/yaml\r\n\r\n")
                out.write(bytes)
                out.writeBytes("\r\n--$boundary--\r\n")
                out.flush()
            }
            if (c.responseCode / 100 != 2) return ""
            val r = c.inputStream.bufferedReader().use { it.readText() }.trim()
            if (r.startsWith("http")) r else ""
        } catch (e: Exception) {
            ""
        } finally {
            c?.disconnect()
        }
    }

    /** 纯文本 POST（paste.rs） */
    private fun upRaw(url: String, bytes: ByteArray): String {
        var c: HttpURLConnection? = null
        return try {
            c = URL(url).openConnection() as HttpURLConnection
            c.doOutput = true
            c.connectTimeout = 8000
            c.readTimeout = 20000
            c.requestMethod = "POST"
            c.setRequestProperty("User-Agent", "AirPort/1.0 (Android)")
            c.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
            c.outputStream.use { it.write(bytes) }
            if (c.responseCode / 100 != 2) return ""
            val r = c.inputStream.bufferedReader().use { it.readText() }.trim()
            if (r.startsWith("http")) r else ""
        } catch (e: Exception) {
            ""
        } finally {
            c?.disconnect()
        }
    }

    /** litterbox：72 小时临时文件床（requesttype / time / fileToUpload 三个字段） */
    private fun upLitter(bytes: ByteArray): String {
        val boundary = "----AirPortBoundary" + System.nanoTime()
        var c: HttpURLConnection? = null
        return try {
            val u = URL("https://litterbox.catbox.moe/resources/internals/api.php")
            c = u.openConnection() as HttpURLConnection
            c.doOutput = true
            c.connectTimeout = 8000
            c.readTimeout = 20000
            c.requestMethod = "POST"
            c.setRequestProperty("User-Agent", "Mozilla/5.0 (Linux; Android 14) AirPort/1.0")
            c.setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
            DataOutputStream(c.outputStream).use { out ->
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"reqtype\"\r\n\r\nfileupload\r\n")
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"time\"\r\n\r\n72h\r\n")
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"fileToUpload\"; filename=\"airport.yaml\"\r\n")
                out.writeBytes("Content-Type: text/yaml\r\n\r\n")
                out.write(bytes)
                out.writeBytes("\r\n--$boundary--\r\n")
                out.flush()
            }
            if (c.responseCode / 100 != 2) return ""
            val r = c.inputStream.bufferedReader().use { it.readText() }.trim()
            if (r.startsWith("http")) r else ""
        } catch (e: Exception) {
            ""
        } finally {
            c?.disconnect()
        }
    }

    /**
     * ntfy 附件上传：跟 App 里收付款消息走同一个域名（ntfy.envs.net），
     * 国内可达性最好，附件保留 3 小时，够对方马上导入。
     */
    private fun upNtfy(bytes: ByteArray): String {
        var c: HttpURLConnection? = null
        return try {
            val topic = "airportsub" + Integer.toHexString((System.currentTimeMillis() xor (bytes.size * 2654435761L)).toInt())
            c = URL("https://ntfy.envs.net/$topic").openConnection() as HttpURLConnection
            c.doOutput = true
            c.connectTimeout = 8000
            c.readTimeout = 20000
            c.requestMethod = "PUT"
            c.setRequestProperty("User-Agent", "AirPort/1.0 (Android)")
            c.setRequestProperty("Filename", "airport.yaml")
            c.setRequestProperty("Cache", "yes")
            c.outputStream.use { it.write(bytes) }
            if (c.responseCode / 100 != 2) return ""
            val r = c.inputStream.bufferedReader().use { it.readText() }
            val m = Regex("\"url\"\\s*:\\s*\"(https?://[^\"]+)\"").find(r)
            m?.groupValues?.get(1) ?: ""
        } catch (e: Exception) {
            ""
        } finally {
            c?.disconnect()
        }
    }
}
