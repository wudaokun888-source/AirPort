package com.airport.client

import java.io.DataOutputStream
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL

/** 订阅生成与上传 */
object Sub {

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
        sb.append("  - name: 自动选择\n    type: url-test\n    url: http://www.gstatic.com/generate_204\n")
        sb.append("    interval: 300\n    tolerance: 60\n    proxies:\n")
        for (n in nodes) sb.append("      - ").append(n.name).append("\n")
        sb.append("  - name: PROXY\n    type: select\n    proxies:\n      - 自动选择\n")
        for (n in nodes) sb.append("      - ").append(n.name).append("\n")
        sb.append("      - DIRECT\n")
        sb.append("rules:\n")
        sb.append("  - DOMAIN-SUFFIX,cn,DIRECT\n")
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

    /** 上传到文件床，返回直链；失败返回空串。litterbox 只保留 72 小时，失败时退到长期保存的 paste.rs */
    fun upload(file: File?): String {
        val a = uploadLitter(file)
        if (a.isNotEmpty()) return a
        return uploadPaste(file)
    }

    private fun uploadPaste(file: File?): String {
        if (file == null || !file.exists()) return ""
        var c: HttpURLConnection? = null
        return try {
            val u = URL("https://paste.rs/")
            c = u.openConnection() as HttpURLConnection
            c.doOutput = true
            c.connectTimeout = 15000
            c.readTimeout = 30000
            c.requestMethod = "POST"
            c.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
            c.outputStream.use { it.write(file.readBytes()) }
            if (c.responseCode / 100 != 2) return ""
            val r = c.inputStream.bufferedReader().use { it.readText() }.trim()
            if (r.startsWith("http")) r else ""
        } catch (e: Exception) {
            ""
        } finally {
            c?.disconnect()
        }
    }

    private fun uploadLitter(file: File?): String {
        if (file == null || !file.exists()) return ""
        val boundary = "----AirPortBoundary7d13"
        var c: HttpURLConnection? = null
        return try {
            val u = URL("https://litterbox.catbox.moe/resources/internals/api.php")
            c = u.openConnection() as HttpURLConnection
            c.doOutput = true
            c.connectTimeout = 15000
            c.readTimeout = 40000
            c.requestMethod = "POST"
            c.setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
            DataOutputStream(c.outputStream).use { out ->
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"reqtype\"\r\n\r\nfileupload\r\n")
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"time\"\r\n\r\n72h\r\n")
                out.writeBytes("--$boundary\r\n")
                out.writeBytes("Content-Disposition: form-data; name=\"fileToUpload\"; filename=\"airport.yaml\"\r\n")
                out.writeBytes("Content-Type: text/yaml\r\n\r\n")
                out.write(file.readBytes())
                out.writeBytes("\r\n--$boundary--\r\n")
                out.flush()
            }
            if (c.responseCode / 100 != 2) return ""
            c.inputStream.bufferedReader().use { it.readText() }.trim()
        } catch (e: Exception) {
            ""
        } finally {
            c?.disconnect()
        }
    }
}
