package com.airport.seller

import android.util.Base64
import java.math.BigInteger
import java.security.AlgorithmParameters
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPrivateKeySpec

/**
 * 授权签名（ECDSA P-256）。私钥只在本商家端，客户端只有公钥。
 *
 * 签名覆盖：设备码 + 档位 + 到期时间 + 签名时间，客户端拿到后无法伪造、也无法复用给别的设备。
 * 输出统一成 IEEE P1363（r||s 各 32 字节）再 base64，和电脑端、安卓客户端保持一套格式。
 */
object Crypto {

    // 私钥标量（32 字节 hex）在构建时从仓库外的密钥文件注入到 KeyMaterial.kt（不随仓库分发）。
    private val D: String get() = KeyMaterial.D

    private var key: java.security.PrivateKey? = null

    private fun key(): java.security.PrivateKey? {
        key?.let { return it }
        return try {
            val ap = AlgorithmParameters.getInstance("EC")
            ap.init(ECGenParameterSpec("secp256r1"))
            val spec = ap.getParameterSpec(ECParameterSpec::class.java)
            val d = BigInteger(1, hexToBytes(D))
            val k = KeyFactory.getInstance("EC").generatePrivate(ECPrivateKeySpec(d, spec))
            key = k
            k
        } catch (e: Exception) {
            null
        }
    }

    private fun hexToBytes(h: String): ByteArray {
        val out = ByteArray(h.length / 2)
        for (i in out.indices) out[i] = h.substring(i * 2, i * 2 + 2).toInt(16).toByte()
        return out
    }

    /** DER(SEQUENCE{INTEGER r, INTEGER s}) -> P1363(r||s, 各 32 字节) */
    private fun p1363(der: ByteArray): ByteArray? {
        if (der.size < 8 || der[0].toInt() != 0x30) return null
        var i = 2
        if (der[1].toInt() and 0xFF > 0x80) i = 3
        if (der[i].toInt() != 0x02) return null
        val rl = der[i + 1].toInt() and 0xFF
        val r = der.copyOfRange(i + 2, i + 2 + rl)
        i = i + 2 + rl
        if (der[i].toInt() != 0x02) return null
        val sl = der[i + 1].toInt() and 0xFF
        val s = der.copyOfRange(i + 2, i + 2 + sl)
        val out = ByteArray(64)
        val rr = if (r.size > 32) r.copyOfRange(r.size - 32, r.size) else r
        val ss = if (s.size > 32) s.copyOfRange(s.size - 32, s.size) else s
        System.arraycopy(rr, 0, out, 32 - rr.size, rr.size)
        System.arraycopy(ss, 0, out, 64 - ss.size, ss.size)
        return out
    }

    fun sign(canonical: String): String {
        val k = key() ?: return ""
        return try {
            val digest = MessageDigest.getInstance("SHA-256").digest(canonical.toByteArray(Charsets.UTF_8))
            val v = Signature.getInstance("NONEwithECDSA")
            v.initSign(k)
            v.update(digest)
            val p = p1363(v.sign()) ?: return ""
            Base64.encodeToString(p, Base64.NO_WRAP)
        } catch (e: Exception) {
            ""
        }
    }

    fun grantCanonical(dev: String, plan: String, until: Long, t: Long): String =
        "GR|" + dev.uppercase() + "|" + plan + "|" + until + "|" + t

    fun revokeCanonical(dev: String, t: Long): String = "RV|" + dev.uppercase() + "|" + t

    fun restoreCanonical(dev: String, t: Long): String = "RS|" + dev.uppercase() + "|" + t
}
