package com.airport.seller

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

    /** 上行主镜像：客户端默认也发这里，商家端必须首先读它 */
    private const val UP_HOST = "https://ntfy.sh"
    /** 上行备用镜像：客户端 ntfy.sh 发不出去时会落到这里，所以商家端也要读 */
    private val UP_HOSTS = arrayOf("https://ntfy.sh", "https://ntfy.envs.net")
    private const val DN_HOST = "https://ntfy.envs.net"
    /** 两个镜像都发一遍：任一成功后客户 App 双读都能收到，避免单点限流(429)导致撤销失效 */
    private val DN_HOSTS = arrayOf("https://ntfy.envs.net", "https://ntfy.sh")
    private const val SKEY = "AirPort-2026-Kaidy-Lac"
    private const val UP_SALT = "apx-up-2026"

    const val KIND_PAY = "pay"
    const val KIND_CHAT = "chat"
    const val KIND_CODE = "code"
    /** 客户激活成功回执，商家端收到即自动记账 */
    const val KIND_USE = "use"
    const val KIND_REVOKE = "revoke"
    const val KIND_RESTORE = "restore"
    /** 确认收款后直接开通会员：客户 App 收到即生效，不用激活码 */
    const val KIND_GRANT = "grant"
    /** 客户提交激活码/申请开通（只是申请，会员必须作者签名下发） */
    const val KIND_ACT = "act"

    data class Msg(
        val id: String, val time: Long, val kind: String, val device: String,
        val text: String, val model: String,
        /** 付款/开通回执里带的套餐名（年会员 / 终身会员），老客户端为空 */
        val plan: String = "",
        /** 该笔金额（元），老客户端为 0，由商家端按默认价兜底 */
        val amt: Double = 0.0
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

    /** 发一条消息到上行 topic（客户 → 作者） */
    fun sendToSeller(device: String, kind: String, text: String, model: String = ""): Boolean = try {
        val body = JSONObject()
            .put("k", kind)
            .put("d", device)
            .put("m", text)
            .put("n", model)
            .put("t", System.currentTimeMillis())
            .toString()
        val sealed = seal(device, body)
        val c = URL("$UP_HOST/" + upTopic()).openConnection() as HttpURLConnection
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
        c.inputStream?.close()
        c.disconnect()
        ok
    } catch (e: Exception) {
        false
    }

    /** 拉取作者回复（作者 → 客户），sinceSec 为服务器时间秒 */
    fun fetchFromSeller(device: String, sinceSec: Long): Pair<List<Msg>, Long> {
        var last = sinceSec
        val out = ArrayList<Msg>()
        try {
            val txt = http("GET", "$DN_HOST/" + dnTopic(device) + "/json?poll=1&since=" + sinceSec, null, 12000)
            for (line in txt.split("\n")) {
                val s = line.trim()
                if (s.isEmpty()) continue
                val o = try {
                    JSONObject(s)
                } catch (e: Exception) {
                    continue
                }
                if (o.optString("event") != "message") continue
                val time = o.optLong("time", 0L)
                if (time > last) last = time
                val raw = o.optString("message", "")
                if (raw.isEmpty()) continue
                val plain = open(device, raw)
                val jo = try {
                    JSONObject(plain)
                } catch (e: Exception) {
                    JSONObject().put("k", KIND_CHAT).put("m", plain).put("d", device).put("n", "")
                }
                out.add(
                    Msg(
                        o.optString("id", time.toString()),
                        time,
                        jo.optString("k", KIND_CHAT),
                        jo.optString("d", device),
                        jo.optString("m", ""),
                        jo.optString("n", ""),
                        jo.optString("p", ""),
                        jo.optDouble("a", 0.0)
                    )
                )
            }
        } catch (e: Exception) {
            // 网络不通时静默，页面稍后再试
        }
        return Pair(out, last)
    }

    /** 商家端：拉取所有买家发来的消息（上行 topic，全设备汇总） */
    /** 只读一个 host（轮询交替用，省 ntfy 按 IP 配额） */
    fun fetchBuyerBoxOne(host: String, sinceSec: Long): Pair<List<Msg>, Long> {
        var last = sinceSec
        val out = ArrayList<Msg>()
        val seen = HashSet<String>()
    try {
        val txt = http("GET", "$host/" + upTopic() + "/json?poll=1&since=" + sinceSec, null, 15000)
        for (line in txt.split("\n")) {
            val s = line.trim()
            if (s.isEmpty()) continue
            val o = try {
                JSONObject(s)
            } catch (e: Exception) {
                continue
            }
            if (o.optString("event") != "message") continue
            val time = o.optLong("time", 0L)
            if (time > last) last = time
            val raw = o.optString("message", "")
            if (raw.isEmpty()) continue
            // 正文 = "设备码|密文"
            val cut = raw.indexOf('|')
            if (cut <= 0) continue
            val dev = raw.substring(0, cut).trim()
            if (dev.isEmpty()) continue
            val plain = open(dev, raw.substring(cut + 1))
            val body = try {
                JSONObject(plain)
            } catch (e: Exception) {
                continue
            }
            val kindName = body.optString("k", KIND_CHAT)
            val text = body.optString("m", "")
            val stamp = body.optLong("t", time)
            if (!seen.add(dev + "|" + kindName + "|" + text + "|" + stamp)) continue
            out.add(
                Msg(
                    o.optString("id", time.toString()),
                    stamp,
                    kindName,
                    dev,
                    text,
                    body.optString("n", ""),
                    body.optString("p", ""),
                    body.optDouble("a", 0.0)
                )
            )
        }
    } catch (e: Exception) {
    }
        out.sortBy { it.time }
        return Pair(out, last)
    }

    /** 两个镜像都读，按内容去重（老接口，保留给其它调用） */
    fun fetchBuyerBox(sinceSec: Long): Pair<List<Msg>, Long> {
        var last = sinceSec
        val out = ArrayList<Msg>()
        for (h in UP_HOSTS) {
            val (l, n) = fetchBuyerBoxOne(h, sinceSec)
            for (m in l) if (out.none { it.id == m.id }) out.add(m)
            if (n > last) last = n
        }
        out.sortBy { it.time }
        return Pair(out, last)
    }

    fun hosts(): Array<String> = UP_HOSTS

    /** 上行数据实际只落在 ntfy.sh，SSE 必须连它；连错镜像会静默收到 0 条 */
    fun upPrimary(): String = UP_HOST

    /**
     * 商家端 SSE 长连接：一条连接收下所有客户的上行消息。
     * ntfy 免费实例按 IP 限流（约 60 次/小时），15 秒轮询会把配额打满并连累客户端收不到消息，
     * 所以主通道改成 SSE 常连，轮询只在 SSE 断开时兜底。
     */
    fun streamBuyerBox(
        host: String,
        alive: () -> Boolean,
        onOpen: () -> Unit,
        onMsg: (Msg) -> Unit
    ) {
        var c: HttpURLConnection? = null
        try {
            val u = URL(host + "/" + upTopic() + "/sse")
            c = u.openConnection() as HttpURLConnection
            c.connectTimeout = 15000
            // ntfy 每 ~45s 发一次 keepalive；留 70s 空闲超时，连接静默（比如连到了没有数据的镜像）就断开重连
            c.readTimeout = 70000
            c.setRequestProperty("Accept", "text/event-stream")
            c.setRequestProperty("Cache-Control", "no-cache")
            if (c.responseCode != 200) throw RuntimeException("http " + c.responseCode)
            onOpen()
            c.inputStream.bufferedReader().use { br ->
                while (alive()) {
                    val line = br.readLine() ?: break
                    if (!line.startsWith("data:")) continue
                    val s = line.substring(5).trim()
                    if (s.isEmpty()) continue
                    val o = try {
                        JSONObject(s)
                    } catch (e: Exception) {
                        continue
                    }
                    if (o.optString("event") != "message") continue
                    val time = o.optLong("time", 0L)
                    val raw = o.optString("message", "")
                    if (raw.isEmpty()) continue
                    val cut = raw.indexOf('|')
                    if (cut <= 0) continue
                    val dev = raw.substring(0, cut).trim()
                    if (dev.isEmpty()) continue
                    val plain = open(dev, raw.substring(cut + 1))
                    val body = try {
                        JSONObject(plain)
                    } catch (e: Exception) {
                        continue
                    }
                    onMsg(
                        Msg(
                            o.optString("id", time.toString()),
                            body.optLong("t", time),
                            body.optString("k", KIND_CHAT),
                            dev,
                            body.optString("m", ""),
                            body.optString("n", ""),
                            body.optString("p", ""),
                            body.optDouble("a", 0.0)
                        )
                    )
                }
            }
        } finally {
            try {
                c?.disconnect()
            } catch (ignored: Exception) {
            }
        }
    }

    /** 下行「直接开通」报文：带作者签名，客户端只认签名 */
    fun grantBody(dev: String, plan: String, until: Long): String {
        val t = System.currentTimeMillis()
        return JSONObject()
            .put("u", until).put("p", plan).put("t", t)
            .put("sg", Crypto.sign(Crypto.grantCanonical(dev, plan, until, t)))
            .toString()
    }

    /** 下行「撤销」报文：带作者签名，避免别人伪造撤销把客户踢下线 */
    fun revokeBody(dev: String, text: String): String {
        val t = System.currentTimeMillis()
        return JSONObject()
            .put("t", t).put("m", text)
            .put("sg", Crypto.sign(Crypto.revokeCanonical(dev, t)))
            .toString()
    }

    /** 下行「恢复开通」报文：带作者签名 */
    fun restoreBody(dev: String, text: String): String {
        val t = System.currentTimeMillis()
        return JSONObject()
            .put("t", t).put("m", text)
            .put("sg", Crypto.sign(Crypto.restoreCanonical(dev, t)))
            .toString()
    }

    /** 商家端：给某个设备回消息（下行 topic） */
    fun sendToBuyer(device: String, kind: String, text: String): Boolean {
        val body = JSONObject()
            .put("k", kind)
            .put("d", device)
            .put("m", text)
            .put("n", "seller")
            .put("t", System.currentTimeMillis())
            .toString()
        val sealed = seal(device, body)
        // 同一个 topic 只发一条：先 ntfy.sh，失败再退到 envs.net。
        // 以前两个镜像都发，客户端两个镜像都读，同一句话会出现两遍，用户会以为消息重复。
        // ntfy 免费实例按 IP 限流，密集发送会 429。退避重试 0s/5s/12s/20s，
        // 每轮先主镜像再备镜像；发一次就放弃等于这条回复永远到不了客户手机。
        val waits = longArrayOf(0, 5000, 12000, 20000)
        for (w in waits) {
            if (w > 0) try {
                Thread.sleep(w)
            } catch (ignored: InterruptedException) {
                return false
            }
            for (host in DN_HOSTS) {
                if (post(host, device, kind, sealed)) return true
            }
        }
        return false
    }

    private fun post(host: String, device: String, kind: String, sealed: String): Boolean = try {
        val c = URL("$host/" + dnTopic(device)).openConnection() as HttpURLConnection
        c.requestMethod = "POST"
        c.connectTimeout = 12000
        c.readTimeout = 12000
        c.doOutput = true
        c.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
        c.setRequestProperty("Title", if (kind == KIND_CODE) "AirPort Code" else "AirPort Reply")
        c.setRequestProperty("Priority", "high")
        c.setRequestProperty("Tags", if (kind == KIND_CODE) "key" else "speech_balloon")
        c.setRequestProperty("Cache", "yes")
        c.outputStream.use { it.write(sealed.toByteArray(Charsets.UTF_8)) }
        val ok = c.responseCode in 200..299
        c.inputStream?.close()
        c.disconnect()
        ok
    } catch (e: Exception) {
        false
    }
}
