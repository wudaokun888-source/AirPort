package com.airport.client

import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec
import android.util.Base64

/**
 * 离线留言通道：借 ntfy.sh 公共实例做中转，不需要自己的服务器。
 * 上行 topic 由固定盐派生，下行 topic 由「设备码 + 盐」派生，双方都算得出、外人猜不到。
 * 正文用 HMAC 派生的密钥流做异或再 Base64，避免别人翻 topic 直接看到激活码。
 */
object Wire {

    /** 上行（客户→作者）：ntfy.sh 允许安卓直连发布 */
    private const val UP_HOST = "https://ntfy.sh"
    /** 主镜像不通时的备用上行镜像（商家端两个镜像都会读） */
    private const val UP_FALLBACK = "https://ntfy.envs.net"
    /** 下行（作者→客户）：浏览器可以跨域发布的环境，网页商家端才能回消息 */
    private const val DN_HOST = "https://ntfy.envs.net"
    /** 下行读两个镜像：任一可用即可，避免单个实例限流(429)就把消息吞掉 */
    private val DN_HOSTS = arrayOf("https://ntfy.envs.net", "https://ntfy.sh")
    private const val SKEY = "AirPort-2026-Kaidy-Lac"
    private const val UP_SALT = "apx-up-2026"

    const val KIND_PAY = "pay"
    const val KIND_CHAT = "chat"
    const val KIND_CODE = "code"
    /** 作者撤销本机会员授权 */
    const val KIND_REVOKE = "revoke"
    /** 作者恢复/重新开通本机会员授权 */
    const val KIND_RESTORE = "restore"
    /** 作者确认收款后直接开通会员（客户不用输激活码） */
    const val KIND_GRANT = "grant"
    /** 本机激活成功回执：商家端收到即自动记一笔账 */
    const val KIND_USE = "use"
    /** 客户提交激活码/申请开通：只是「请求」，会员由作者签名下发 */
    const val KIND_ACT = "act"

    data class Msg(
        val id: String,
        val time: Long,
        val kind: String,
        val device: String,
        val text: String,
        val model: String,
        /** "me" = 本机发的，作者端回的是 "author"，气泡左右靠它区分 */
        val from: String = "author"
    )

    fun hex(b: ByteArray): String {
        val sb = StringBuilder()
        for (x in b) sb.append(String.format("%02x", x))
        return sb.toString()
    }

    private fun sha256(s: String): ByteArray =
        MessageDigest.getInstance("SHA-256").digest(s.toByteArray(Charsets.UTF_8))

    fun upTopic(): String = "apx" + hex(sha256(UP_SALT + "|" + SKEY)).substring(0, 14)

    fun dnTopic(device: String): String = "apx" + hex(sha256("dn|" + device.uppercase() + "|" + SKEY)).substring(0, 14)

    private fun mac(msg: String): ByteArray {
        val m = Mac.getInstance("HmacSHA256")
        m.init(SecretKeySpec(SKEY.toByteArray(Charsets.UTF_8), "HmacSHA256"))
        return m.doFinal(msg.toByteArray(Charsets.UTF_8))
    }

    private fun mask(device: String, data: ByteArray): ByteArray {
        val key = mac("mask|" + device.uppercase())
        val out = ByteArray(data.size)
        for (i in data.indices) out[i] = (data[i].toInt() xor key[i % key.size].toInt()).toByte()
        return out
    }

    fun seal(device: String, text: String): String =
        Base64.encodeToString(mask(device, text.toByteArray(Charsets.UTF_8)), Base64.NO_WRAP)

    fun open(device: String, b64: String): String = try {
        String(mask(device, Base64.decode(b64, Base64.NO_WRAP)), Charsets.UTF_8)
    } catch (e: Exception) {
        b64
    }

    private fun http(method: String, url: String, body: ByteArray?, timeout: Int): String {
        val c = URL(url).openConnection() as HttpURLConnection
        c.requestMethod = method
        c.connectTimeout = timeout
        c.readTimeout = timeout
        c.setRequestProperty("User-Agent", "AirPort/1.1")
        if (body != null) {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
            c.outputStream.use { it.write(body) }
        }
        val code = c.responseCode
        val stream = if (code in 200..299) c.inputStream else c.errorStream
        val txt = stream?.bufferedReader()?.readText() ?: ""
        c.disconnect()
        if (code !in 200..299) throw RuntimeException("HTTP $code")
        return txt
    }

    /**
     * 发一条消息到上行 topic（客户 → 作者）。
     * ntfy.sh 免费实例按 IP 限流，密集请求会回 429；发一次失败就丢消息等于消息永远收不到，
     * 所以这里按 0s / 4s / 10s / 20s 退避重试，每轮主镜像和备用镜像都试一次。
     */
    fun sendToSeller(device: String, kind: String, text: String, model: String = "", extra: String = ""): Boolean {
        val waits = longArrayOf(0, 4000, 10000, 20000)
        for (w in waits) {
            if (w > 0) try {
                Thread.sleep(w)
            } catch (e: InterruptedException) {
                return false
            }
            if (postOnce(device, kind, text, model, UP_HOST, extra)) return true
            if (postOnce(device, kind, text, model, UP_FALLBACK, extra)) return true
        }
        return false
    }

    private fun postOnce(device: String, kind: String, text: String, model: String, host: String,
                         extra: String = ""): Boolean = try {
        val jo = JSONObject()
            .put("k", kind)
            .put("d", device)
            .put("m", text)
            .put("n", model)
            .put("t", System.currentTimeMillis())
        // 附加字段：pay/use 带上套餐 p 与金额 a，商家端按此记账并显示档位
        if (extra.isNotEmpty()) try {
            val ex = JSONObject(extra)
            ex.keys().forEach { k -> jo.put(k, ex.get(k)) }
        } catch (ignored: Throwable) {
        }
        val body = jo.toString()
        // 明文设备码前缀：商家端据此知道用什么密钥解，正文仍是密文
        val sealed = device.uppercase() + "|" + seal(device, body)
        val c = URL("$host/" + upTopic()).openConnection() as HttpURLConnection
        c.requestMethod = "POST"
        c.connectTimeout = 12000
        c.readTimeout = 12000
        c.doOutput = true
        c.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
        c.setRequestProperty("Title", if (kind == KIND_PAY) "AirPort Payment" else "AirPort Message")
        c.setRequestProperty("Priority", "high")
        c.setRequestProperty("Tags", if (kind == KIND_PAY) "moneybag" else "speech_balloon")
        c.setRequestProperty("Cache", "yes")
        c.outputStream.use { it.write(sealed.toByteArray(Charsets.UTF_8)) }
        val ok = c.responseCode in 200..299
        try { c.inputStream?.close() } catch (e: Exception) {}
        c.disconnect()
        ok
    } catch (e: Exception) {
        false
    }

    /** 判断解出来的文本是否是可正常显示的文本（丢掉二进制垃圾） */
    private fun readable(s: String): Boolean {
        var bad = 0
        for (ch in s) {
            val c = ch.code
            if (c < 0x20 && ch != '\n' && ch != '\t') bad++
            else if (ch == '\uFFFD') bad++
        }
        return bad * 10 <= s.length
    }

    /** 解析 ntfy 的一行 JSON（/json 行或 /sse 的 data: 内容），解不出就返回 null */
    fun parseLine(device: String, line: String): Msg? {
        val s = line.trim()
        if (s.isEmpty()) return null
        val o = try {
            JSONObject(s)
        } catch (e: Exception) {
            return null
        }
        if (o.optString("event") != "message") return null
        val tSec = o.optLong("time", 0L)
        val time = if (tSec in 1..100000000000L) tSec * 1000 else tSec
        val raw = o.optString("message", "")
        if (raw.isEmpty()) return null
        val plain = open(device, raw).trim()
        if (!plain.startsWith("{")) return null
        val jo = try {
            JSONObject(plain)
        } catch (e: Exception) {
            return null
        }
        val body = jo.optString("m", "")
        if (body.isEmpty() || !readable(body)) return null
        val mid = o.optString("id", time.toString())
        return Msg(
            mid,
            time,
            jo.optString("k", KIND_CHAT),
            jo.optString("d", device),
            body,
            jo.optString("n", ""),
            "author"
        )
    }

    /**
     * 实时订阅作者消息：ntfy 的 SSE 长连接，作者一发表这里立刻收到，
     * 比定时轮询快很多。连接断了由调用方重连，退避几秒即可。
     */
    fun streamFromSeller(device: String, sinceSec: Long, alive: () -> Boolean, onMsg: (Msg) -> Unit) {
        var conn: HttpURLConnection? = null
        try {
            val url = URL(DN_HOSTS[0] + "/" + dnTopic(device) + "/sse?since=" + sinceSec)
            conn = url.openConnection() as HttpURLConnection
            conn.connectTimeout = 15000
            conn.readTimeout = 90000
            conn.setRequestProperty("User-Agent", "AirPort/1.1")
            val reader = conn.inputStream.bufferedReader()
            while (alive()) {
                val line = reader.readLine() ?: break
                if (!line.startsWith("data:")) continue
                val m = parseLine(device, line.substring(5)) ?: continue
                onMsg(m)
            }
        } catch (t: Throwable) {
            // 断线交给外层重连
        } finally {
            try {
                conn?.disconnect()
            } catch (ignored: Exception) {
            }
        }
    }

    /** 拉取作者回复（作者 → 客户），sinceSec 为服务器时间秒 */
    fun fetchFromSeller(device: String, sinceSec: Long): Pair<List<Msg>, Long> {
        var last = sinceSec
        val out = ArrayList<Msg>()
        val seen = HashSet<String>()
        for (host in DN_HOSTS) {
        try {
            val txt = http("GET", "$host/" + dnTopic(device) + "/json?poll=1&since=" + sinceSec, null, 12000)
            for (line in txt.split("\n")) {
                val s = line.trim()
                if (s.isEmpty()) continue
                val o = try {
                    JSONObject(s)
                } catch (e: Exception) {
                    continue
                }
                if (o.optString("event") != "message") continue
                // ntfy 给的是秒；本机发的消息记的是毫秒，这里统一成毫秒，否则作者回复会排到最上面
                val tSec = o.optLong("time", 0L)
                val time = if (tSec in 1..100000000000L) tSec * 1000 else tSec
                if (tSec > last) last = tSec
                val raw = o.optString("message", "")
                if (raw.isEmpty()) continue
                val plain = open(device, raw).trim()
                // 解不出结构化报文就丢弃，避免把二进制垃圾当文本渲染成乱码气泡
                if (!plain.startsWith("{")) continue
                val jo = try {
                    JSONObject(plain)
                } catch (e: Exception) {
                    continue
                }
                val body = jo.optString("m", "")
                if (body.isEmpty() || !readable(body)) continue
                val mid = o.optString("id", time.toString())
                val key = jo.optString("k", "") + "|" + body + "|" + time
                if (!seen.add(mid) || !seen.add(key)) continue
                out.add(
                    Msg(
                        mid,
                        time,
                        jo.optString("k", KIND_CHAT),
                        jo.optString("d", device),
                        jo.optString("m", ""),
                        jo.optString("n", ""),
                        "author"
                    )
                )
            }
        } catch (e: Exception) {
            // 单个镜像不通就换下一个，页面稍后再试
        }
        }
        return Pair(out, last)
    }
}
