package com.airport.client

import java.text.SimpleDateFormat
import java.util.Locale
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/**
 * 离线激活（终身版）：设备码 + 授权码。
 *
 * 授权码 = 期号(4 位) + HMAC-SHA256(签名密钥, "v3|设备码|期号") 的 Base32 前 12 位，四位一组。
 * 签名密钥是 32 字节随机密钥，逐字节异或 0x5A 存放，运行时还原，代码里不出现明文字符串。
 * 设备码另用独立的公共种子生成，口径与旧版完全一致，老用户的设备码不变。
 * 校验入口对输入做宽松解析：从任意粘贴文本里自动挑出 16 位激活码，前后夹带说明文字也能识别。
 *
 * v4 限时授权码（作者端用于试用/短期会员）：
 *   前 4 位 = 4 位 base32 小时数（自 2026-01-01 00:00 UTC 起算，向上取整，最长约 119 年），
 *   后 12 位 = HMAC-SHA256("v4|设备码|前4位") 的 base32 前缀。
 *   校验通过后直接返回到期时间戳，App 存的 proUntil 到点自动失效，不需要联网。
 *   v3 终身码（"v3|设备码|期号" 签名）保持原样，老码继续可用；两种码靠签名区分，互不干扰。
 */
object Pay {

    /** 仅用于生成设备码展示值，不参与授权签名 */
    private const val DEVSEED = "AirPort-2026-Kaidy-Lac"

    /** 授权签名密钥（32 字节，逐字节异或 0x5A） */
    private val K = intArrayOf(
        141, 43, 218, 32, 96, 10, 144, 210, 214, 59, 145, 92, 123, 221, 66, 165,
        137, 46, 137, 156, 105, 203, 34, 195, 180, 173, 234, 179, 182, 212, 146, 179
    )

    private val ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".toCharArray()

    /** "0000-XXXX-XXXX-XXXX" 形式的授权码，容忍缺省短横线与小写 */
    private val PATTERN = Regex("([0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})")

    private val KEY: ByteArray by lazy { ByteArray(K.size) { (K[it] xor 0x5A).toByte() } }

    private fun mac(key: ByteArray, msg: String): ByteArray {
        val m = Mac.getInstance("HmacSHA256")
        m.init(SecretKeySpec(key, "HmacSHA256"))
        return m.doFinal(msg.toByteArray(Charsets.UTF_8))
    }

    fun hmac(msg: String): ByteArray = mac(KEY, msg)

    fun base32(bytes: ByteArray, len: Int): String {
        val sb = StringBuilder()
        var buf = 0
        var bits = 0
        for (b in bytes) {
            buf = (buf shl 8) or (b.toInt() and 0xFF)
            bits += 8
            while (bits >= 5 && sb.length < len) {
                sb.append(ALPHABET[(buf shr (bits - 5)) and 0x1F])
                bits -= 5
            }
            if (sb.length >= len) break
        }
        return sb.toString()
    }

    fun deviceCodeFrom(seed: String): String =
        base32(mac(DEVSEED.toByteArray(Charsets.UTF_8), "device|" + seed), 8)

    /** 终身授权的时间戳上限（2100-01-01） */
    const val LIFETIME = 4102444800000L

    /** 限时码的计时原点：2026-01-01 00:00 UTC */
    private const val TIMED_EPOCH = 1767225600000L

    private fun b32num(v: Int, len: Int): String {
        val sb = StringBuilder()
        for (i in len - 1 downTo 0) sb.append(ALPHABET[(v shr (i * 5)) and 0x1F])
        return sb.toString()
    }

    private fun b32dec(s: String): Int {
        var v = 0
        for (ch in s) {
            val i = ALPHABET.indexOf(ch)
            if (i < 0) return -1
            v = (v shl 5) or i
        }
        return v
    }

    /** 从任意文本里取出 16 位授权码（按 4-4-4-4 优先匹配，失败则取前 16 个字母数字） */
    fun normalize(input: String): String {
        val up = input.uppercase()
        val m = PATTERN.find(up)
        if (m != null) {
            val g = m.groupValues
            return g[1] + g[2] + g[3] + g[4]
        }
        val sb = StringBuilder()
        for (ch in up) {
            if (ch in 'A'..'Z' || ch in '0'..'9') sb.append(ch)
            if (sb.length == 16) break
        }
        return sb.toString()
    }

    /** 规范展示形式 0000-XXXX-XXXX-XXXX */
    fun fmt(raw: String): String {
        val s = raw.replace("-", "").replace(" ", "").uppercase()
        if (s.length != 16) return raw
        val sb = StringBuilder()
        for (i in s.indices) {
            if (i > 0 && i % 4 == 0) sb.append('-')
            sb.append(s[i])
        }
        return sb.toString()
    }

    /** 生成限时授权码（作者端使用）：给出到期时间，到点自动失效 */
    fun makeTimedCode(device: String, untilMs: Long): String {
        // 向上取整到整点，保证给出的到期时间不小于请求值
        val raw = untilMs - TIMED_EPOCH
        val hours = ((raw + 3599999L) / 3600000L).coerceIn(0L, 1048575L)
        val pre = b32num(hours.toInt(), 4)
        val sig = base32(hmac("v4|" + device.uppercase() + "|" + pre), 12)
        return fmt(pre + sig)
    }

    /** 生成终身授权码（作者端使用） */
    fun makeCode(device: String, yyMM: String = "0000"): String {
        val sig = base32(hmac("v3|" + device.uppercase() + "|" + yyMM), 12)
        return fmt(yyMM + sig)
    }

    /** 校验授权码，有效返回终身时间戳；无效返回 0 */
    fun verify(device: String, code: String): Long {
        val c = normalize(code)
        if (c.length != 16) return 0
        val pre = c.substring(0, 4)
        val sig = c.substring(4)
        // v3：前 4 位是期号（纯数字）→ 终身授权
        if (pre.all { it in '0'..'9' }) {
            val expect = base32(hmac("v3|" + device.uppercase() + "|" + pre), 12)
            if (!sig.equals(expect, ignoreCase = true)) return 0
            return LIFETIME
        }
        // v4：前 4 位是小时数 → 限时授权，返回真实到期时间
        val tExp = base32(hmac("v4|" + device.uppercase() + "|" + pre), 12)
        if (sig.equals(tExp, ignoreCase = true)) {
            val h = b32dec(pre)
            if (h > 0) return TIMED_EPOCH + h * 3600000L
        }
        return 0
    }

    fun fmtDate(ms: Long): String {
        if (ms <= 0) return "—"
        if (ms >= LIFETIME) return "永久有效"
        // 限时会员（试用码）会精确到分钟，避免「同一天但已过期」看起来还像有效
        return SimpleDateFormat("yyyy-MM-dd HH:mm", Locale.ROOT).format(java.util.Date(ms))
    }
}
