package com.airport.client

import android.util.Base64
import java.math.BigInteger
import java.security.AlgorithmParameters
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec

/**
 * 授权签名校验（ECDSA P-256）。
 *
 * 作者端用私钥对「设备码 + 档位 + 到期时间 + 时间戳」签名并下发，客户端只内置公钥。
 * 反编译客户端最多拿到公钥 —— 造不出有效授权，激活码也不再是「自己算得出来的凭证」。
 * 签名统一用 IEEE P1363（r||s 各 32 字节），和电脑端保持一致。
 */
object Sig {

    /** 公钥坐标 x||y（base64）。私钥只存在于商家端。 */
    private const val PUB = "TtfuuOvdTncdBFViIxto+cIYJmx0Y8BA8WGnfhRnqQ4G/dK87VUmAqUaxKvKB2Ey8Rtd5m1eoWGCjNbZxady8w=="

    private var key: java.security.PublicKey? = null
    private var broken = false

    private fun key(): java.security.PublicKey? {
        key?.let { return it }
        if (broken) return null
        try {
            val xy = Base64.decode(PUB, Base64.DEFAULT)
            if (xy.size != 64) {
                broken = true
                return null
            }
            val ap = AlgorithmParameters.getInstance("EC")
            ap.init(ECGenParameterSpec("secp256r1"))
            val spec = ap.getParameterSpec(ECParameterSpec::class.java)
            val x = BigInteger(1, xy.copyOfRange(0, 32))
            val y = BigInteger(1, xy.copyOfRange(32, 64))
            val pub = KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(ECPoint(x, y), spec))
            key = pub
            return pub
        } catch (e: Exception) {
            broken = true
            return null
        }
    }

    /** P1363 的 r||s 转成 Java 要的 DER（SEQUENCE{INTEGER r, INTEGER s}） */
    private fun der(sig: ByteArray): ByteArray? {
        if (sig.size != 64) return null
        val r = BigInteger(1, sig.copyOfRange(0, 32)).toByteArray()
        val s = BigInteger(1, sig.copyOfRange(32, 64)).toByteArray()
        val len = 2 + r.size + 2 + s.size
        if (len > 127) return null
        val out = ByteArray(2 + len)
        var i = 0
        out[i++] = 0x30
        out[i++] = len.toByte()
        out[i++] = 0x02
        out[i++] = r.size.toByte()
        System.arraycopy(r, 0, out, i, r.size); i += r.size
        out[i++] = 0x02
        out[i++] = s.size.toByte()
        System.arraycopy(s, 0, out, i, s.size)
        return out
    }

    private fun check(canonical: String, sigB64: String?): Boolean {
        if (sigB64.isNullOrEmpty()) return false
        val pub = key() ?: return false
        val sig = try {
            Base64.decode(sigB64.trim(), Base64.DEFAULT)
        } catch (e: Exception) {
            return false
        }
        if (sig.size != 64) return false
        val d = der(sig) ?: return false
        return try {
            val digest = MessageDigest.getInstance("SHA-256").digest(canonical.toByteArray(Charsets.UTF_8))
            val v = Signature.getInstance("NONEwithECDSA")
            v.initVerify(pub)
            v.update(digest)
            v.verify(d)
        } catch (e: Exception) {
            false
        }
    }

    fun grantCanonical(dev: String, plan: String, until: Long, t: Long): String =
        "GR|" + dev.uppercase() + "|" + plan + "|" + until + "|" + t

    fun revokeCanonical(dev: String, t: Long): String = "RV|" + dev.uppercase() + "|" + t

    fun verifyGrant(dev: String, plan: String, until: Long, t: Long, sig: String?): Boolean {
        if (until <= 0L || t <= 0L) return false
        if (until > Pay.LIFETIME) return false
        return check(grantCanonical(dev, plan, until, t), sig)
    }

    fun verifyRestore(dev: String, t: Long, sig: String?): Boolean {
        if (t <= 0L) return false
        return check("RS|" + dev.uppercase() + "|" + t, sig)
    }

    fun verifyRevoke(dev: String, t: Long, sig: String?): Boolean {
        if (t <= 0L) return false
        return check(revokeCanonical(dev, t), sig)
    }
}
