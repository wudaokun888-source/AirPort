package com.airport.client

import android.content.Context
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import java.security.MessageDigest
import java.security.SecureRandom
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * 授权与额度的加密仓：AES-GCM 加密 + 完整性校验，密钥由「安装包签名指纹 + 本机 ANDROID_ID + 包名」派生。
 *
 * 为什么需要它：之前 pro_until / free_start / free_used 这些值就明放在 SharedPreferences 的 XML 里，
 * 有 root 或能改备份的人一行数字就能变会员、把免费次数清零。现在：
 *   · 改任意一个字节 → GCM 校验失败 → 整仓视为无效 → 按免费版处理（fail-closed）
 *   · 把别的机器/别的签名的存档拷过来 → 密钥不同 → 同样失败
 *   · 系统时间往回调去续免费额度 → 记录过的最大时间对不上 → 视为无效
 *   · 改安装包重新签名以重新派生密钥 → 签名校验（Guard）那一关先过不去
 */
object Vault {
    private const val SP = "airport"
    private const val TAG = "vault2"
    private const val IV_LEN = 12
    private const val CLOCK_TOLERANCE = 86400000L   // 允许 1 天的时间误差

    @Volatile private var cache: HashMap<String, String>? = null
    @Volatile var tampered: Boolean = false
        private set

    private fun sp(c: Context) = c.getSharedPreferences(SP, Context.MODE_PRIVATE)

    private fun sigHash(c: Context): String = try {
        val pm = c.packageManager
        val bytes: List<ByteArray> = if (Build.VERSION.SDK_INT >= 28) {
            val info = pm.getPackageInfo(c.packageName, PackageManager.GET_SIGNING_CERTIFICATES)
            info.signingInfo?.apkContentsSigners?.map { it.toByteArray() } ?: emptyList()
        } else {
            @Suppress("DEPRECATION")
            val info = pm.getPackageInfo(c.packageName, PackageManager.GET_SIGNATURES)
            @Suppress("DEPRECATION")
            info.signatures?.map { it.toByteArray() } ?: emptyList()
        }
        val md = MessageDigest.getInstance("SHA-256")
        bytes.forEach { md.update(it) }
        md.digest().joinToString("") { String.format("%02x", it) }
    } catch (t: Throwable) { "nosig" }

    private fun androidId(c: Context): String = try {
        Settings.Secure.getString(c.contentResolver, Settings.Secure.ANDROID_ID) ?: "noid"
    } catch (t: Throwable) { "noid" }

    private fun key(c: Context): ByteArray {
        val raw = "apv1|" + sigHash(c) + "|" + androidId(c) + "|" + c.packageName
        return MessageDigest.getInstance("SHA-256").digest(raw.toByteArray(Charsets.UTF_8))
    }

    private fun decode(c: Context, b64: String): HashMap<String, String>? = try {
        val all = android.util.Base64.decode(b64, android.util.Base64.NO_WRAP)
        if (all.size < IV_LEN + 16) null else {
            val iv = all.copyOfRange(0, IV_LEN)
            val body = all.copyOfRange(IV_LEN, all.size)
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(key(c), "AES"), GCMParameterSpec(128, iv))
            val map = HashMap<String, String>()
            String(cipher.doFinal(body), Charsets.UTF_8).split('\n').forEach {
                val i = it.indexOf('=')
                if (i > 0) map[it.substring(0, i)] = it.substring(i + 1)
            }
            map
        }
    } catch (t: Throwable) { null }

    @Synchronized
    private fun load(c: Context): HashMap<String, String> {
        cache?.let { return it }
        val raw = sp(c).getString(TAG, "") ?: ""
        val m: HashMap<String, String> = if (raw.isEmpty()) migrate(c) else (decode(c, raw) ?: run {
            tampered = true
            HashMap()
        })
        cache = m
        return m
    }

    /** 老版本把这些值明放在偏好里，升级后一次性搬进加密仓并删掉明文 */
    private fun migrate(c: Context): HashMap<String, String> {
        val p = sp(c)
        val m = HashMap<String, String>()
        for (k in arrayOf("pro_until", "revoked_at", "free_start", "free_day", "free_used", "free_expired")) {
            if (p.contains(k)) {
                when (val v = p.all[k]) {
                    is Long -> m[k] = v.toString()
                    is Int -> m[k] = v.toString()
                    is Boolean -> m[k] = if (v) "1" else "0"
                    is String -> m[k] = v
                }
            }
        }
        if (m.isNotEmpty()) {
            flush(c, m)
            p.edit().remove("pro_until").remove("revoked_at").remove("free_start")
                .remove("free_day").remove("free_used").remove("free_expired").apply()
        }
        return m
    }

    @Synchronized
    private fun flush(c: Context, m: HashMap<String, String>) {
        cache = m
        try {
            val sb = StringBuilder()
            for ((k, v) in m) sb.append(k).append('=').append(v).append('\n')
            val iv = ByteArray(IV_LEN)
            SecureRandom().nextBytes(iv)
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key(c), "AES"), GCMParameterSpec(128, iv))
            val body = cipher.doFinal(sb.toString().toByteArray(Charsets.UTF_8))
            val all = ByteArray(iv.size + body.size)
            System.arraycopy(iv, 0, all, 0, iv.size)
            System.arraycopy(body, 0, all, iv.size, body.size)
            sp(c).edit().putString(TAG, android.util.Base64.encodeToString(all, android.util.Base64.NO_WRAP)).apply()
        } catch (t: Throwable) { }
    }

    fun getLong(c: Context, k: String, def: Long): Long = load(c)[k]?.toLongOrNull() ?: def
    fun putLong(c: Context, k: String, v: Long) { val m = HashMap(load(c)); m[k] = v.toString(); flush(c, m) }

    fun getInt(c: Context, k: String, def: Int): Int = load(c)[k]?.toIntOrNull() ?: def
    fun putInt(c: Context, k: String, v: Int) { val m = HashMap(load(c)); m[k] = v.toString(); flush(c, m) }

    fun getString(c: Context, k: String, def: String): String = load(c)[k] ?: def
    fun putString(c: Context, k: String, v: String) { val m = HashMap(load(c)); m[k] = v; flush(c, m) }

    fun getBool(c: Context, k: String, def: Boolean): Boolean =
        load(c)[k]?.let { it == "1" } ?: def
    fun putBool(c: Context, k: String, v: Boolean) { val m = HashMap(load(c)); m[k] = if (v) "1" else "0"; flush(c, m) }

    /**
     * 时间回拨检查：记录见过的最大时间，系统时间明显落后就认为是在续免费额度。
     * 返回 false 表示时间不可信。
     */
    fun clockOk(c: Context): Boolean {
        val now = System.currentTimeMillis()
        val max = getLong(c, "maxseen", 0L)
        if (max > now + CLOCK_TOLERANCE) {
            tampered = true
            return false
        }
        if (now > max) putLong(c, "maxseen", now)
        return true
    }
}
