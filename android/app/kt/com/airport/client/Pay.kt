package com.airport.client

import java.text.SimpleDateFormat
import java.util.Locale
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/**
 * 离线激活（终身版）：设备码 + 签名。
 * 激活码 = "0000" + HMAC_SHA256(密钥, 设备码|0000) 的 Base32 前 12 位，四位一组。
 * 校验完全在本地完成，不需要服务器。
 */
object Pay {

    private const val SECRET = "AirPort-2026-Kaidy-Lac"
    private val ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".toCharArray()

    fun hmac(msg: String): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(SECRET.toByteArray(Charsets.UTF_8), "HmacSHA256"))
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

    fun deviceCodeFrom(seed: String): String =
        base32(hmac("device|" + seed), 8)

    /** 终身授权的时间戳上限（2100-01-01） */
    const val LIFETIME = 4102444800000L

    /** 生成终身激活码 */
    fun makeCode(device: String, yyMM: String = "0000"): String {
        val sig = base32(hmac(device.uppercase() + "|" + yyMM), 12)
        val all = yyMM + sig
        val sb = StringBuilder()
        for (i in all.indices) {
            if (i > 0 && i % 4 == 0) sb.append('-')
            sb.append(all[i])
        }
        return sb.toString()
    }

    /** 校验激活码，有效则返回终身时间戳；无效返回 0 */
    fun verify(device: String, code: String): Long {
        val c = code.uppercase().replace("-", "").replace(" ", "")
        if (c.length != 16) return 0
        val yyMM = c.substring(0, 4)
        if (!yyMM.all { it.isDigit() }) return 0
        val sig = c.substring(4)
        val expect = base32(hmac(device.uppercase() + "|" + yyMM), 12)
        if (!sig.equals(expect, ignoreCase = true)) return 0
        // 终身授权：任意通过签名校验的激活码均视为永久有效
        return LIFETIME
    }

    fun fmtDate(ms: Long): String {
        if (ms <= 0) return "—"
        if (ms >= LIFETIME) return "永久有效"
        return SimpleDateFormat("yyyy-MM-dd", Locale.ROOT).format(java.util.Date(ms))
    }
}
