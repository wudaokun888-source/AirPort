package com.airport.client

import android.content.Context
import android.content.Intent
import android.util.Log

/**
 * 授权指令的执行入口（前台页面和后台守护进程共用）。
 *
 * 以前开通报文只在主界面 onResume 之后的前台心跳里处理，作者在商家端撤销/开通会员，
 * 用户把 App 退到后台就一直不生效，回到前台还要等一次轮询才变。
 * 现在统一走这里：谁先收到报文谁就应用，应用完广播一次，界面自己刷新。
 */
object Auth {

    /** 授权状态变了就发这个 action，主界面收到后重画概览 / 会员页 */
    const val ACTION_AUTH = "com.airport.client.AUTH_CHANGED"

    /** 从下行报文里取字段（授权/撤销都带作者签名） */
    fun field(text: String, k: String): String {
        return try {
            val s = text.trim()
            if (!s.startsWith("{")) "" else org.json.JSONObject(s).optString(k, "")
        } catch (e: Exception) {
            ""
        }
    }

    /** 取报文里的内层 JSON（外层 k/m/t 外壳里的 m 才是真正的授权载荷） */
    fun payload(text: String): String {
        val t = text.trim()
        if (!t.startsWith("{")) return t
        val inner = field(t, "m")
        return if (inner.trim().startsWith("{")) inner.trim() else t
    }

    /** 商家端「撤销会员」指令：必须带作者签名，否则视为伪造并忽略 */
    fun revoke(c: Context, text: String): Boolean {
        val dev = Prefs.deviceCode(c)
        val body = payload(text)
        val st = field(body, "t").toLongOrNull() ?: 0L
        if (!Sig.verifyRevoke(dev, st, field(body, "sg"))) {
            Log.i("AirPort", "[sig] 撤销报文未通过验签，已忽略")
            return false
        }
        if (st <= Prefs.revokeSeen(c)) return false
        val wasPro = Prefs.isPro(c)
        Prefs.setProUntil(c, 0L)
        Prefs.setRevokeSeen(c, st)
        // 记死撤销时间：授权从此对本机失效，重装后只要联网也会重新落黑
        Prefs.setRevokedAt(c, st)
        return wasPro
    }

    /** 作者恢复开通：解除撤销标记，真正的开通以随后到达的签名授权为准 */
    fun restore(c: Context, text: String): Boolean {
        val dev = Prefs.deviceCode(c)
        val body = payload(text)
        val st = field(body, "t").toLongOrNull() ?: 0L
        if (!Sig.verifyRestore(dev, st, field(body, "sg"))) {
            Log.i("AirPort", "[sig] 恢复报文未通过验签，已忽略")
            return false
        }
        if (st <= Prefs.revokeSeen(c)) return false
        Prefs.setRevokeSeen(c, st)
        Prefs.setRevokedAt(c, 0L)
        return true
    }

    /** 作者「确认收款 · 直接开通」：只认作者私钥签名的授权，明文一律不认 */
    fun grant(c: Context, text: String): Boolean {
        val body = payload(text)
        val jo = try {
            if (body.startsWith("{")) org.json.JSONObject(body) else null
        } catch (e: Exception) {
            null
        } ?: return false
        val until = jo.optLong("u", 0L)
        if (until <= 0L) return false
        val plan = jo.optString("p", "")
        val t = jo.optLong("t", 0L)
        val dev = Prefs.deviceCode(c)
        if (!Sig.verifyGrant(dev, plan, until, t, jo.optString("sg", ""))) {
            Log.i("AirPort", "[sig] 授权报文未通过验签，已忽略")
            return false
        }
        if (until < Pay.LIFETIME && until <= System.currentTimeMillis()) return false

        val wasPro = Prefs.isPro(c)
        val had = Prefs.proUntil(c)
        if (until <= had && wasPro) return false
        Prefs.setRevokedAt(c, 0L)
        Prefs.setProUntil(c, until)
        return true
    }

    /**
     * 一条下行消息的授权处理。返回 true 表示会员状态变了。
     * chat 类消息不在这里处理。
     */
    fun apply(c: Context, kind: String, text: String): Boolean {
        val changed = when (kind) {
            Wire.KIND_REVOKE -> revoke(c, text)
            Wire.KIND_RESTORE -> restore(c, text)
            Wire.KIND_GRANT -> grant(c, text)
            else -> false
        }
        if (changed) {
            try { c.sendBroadcast(Intent(ACTION_AUTH).setPackage(c.packageName)) } catch (ignored: Throwable) {
            }
        }
        return changed
    }
}
