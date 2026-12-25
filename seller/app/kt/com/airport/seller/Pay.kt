package com.airport.seller

import java.text.SimpleDateFormat
import java.util.Locale
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/**
 * 离线出码（终身版）：设备码 + 授权码。
 * 授权码 = "0000" + HMAC_SHA256(签名密钥, "v3|设备码|0000") 的 Base32 前 12 位，四位一组。
 * 与客户端使用同一套签名密钥与消息格式：客户端 0.98 起只认这一套，旧算法出的码一律失效。
 * 签名密钥为 32 字节，逐字节异或 0x5A 存放，源码里不出现明文。
 */
object Pay {

    private val K = intArrayOf(
        141, 43, 218, 32, 96, 10, 144, 210, 214, 59, 145, 92, 123, 221, 66, 165,
        137, 46, 137, 156, 105, 203, 34, 195, 180, 173, 234, 179, 182, 212, 146, 179
    )

    private val ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".toCharArray()
    private val PATTERN = Regex("([0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})")

    private val KEY: ByteArray by lazy { ByteArray(K.size) { (K[it] xor 0x5A).toByte() } }

    fun hmac(msg: String): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(KEY, "HmacSHA256"))
        return mac.doFinal(msg.toByteArray(Charsets.UTF_8))
    }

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

    /** 设备码展示值（与客户端同一口径） */
    fun deviceCodeFrom(seed: String): String =
        base32(hmac("device|" + seed), 8)

    /** 终身授权的时间戳上限（2100-01-01） */
    const val LIFETIME = 4102444800000L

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

    /** 生成终身授权码 */
    fun makeCode(device: String, yyMM: String = "0000"): String {
        val sig = base32(hmac("v3|" + device.uppercase() + "|" + yyMM), 12)
        return fmt(yyMM + sig)
    }

    /** 校验授权码 */
    fun verify(device: String, code: String): Long {
        val c = normalize(code)
        if (c.length != 16) return 0
        val yyMM = c.substring(0, 4)
        if (!yyMM.all { it in '0'..'9' }) return 0
        val sig = c.substring(4)
        val expect = base32(hmac("v3|" + device.uppercase() + "|" + yyMM), 12)
        if (!sig.equals(expect, ignoreCase = true)) return 0
        return LIFETIME
    }

    fun fmtDate(ms: Long): String {
        if (ms <= 0) return "—"
        if (ms >= LIFETIME) return "永久有效"
        return SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).format(java.util.Date(ms))
    }
}
