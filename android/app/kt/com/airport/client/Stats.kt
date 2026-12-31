package com.airport.client

import android.content.Context
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.security.MessageDigest
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * 匿名装机统计：只回答一个问题 —— 有多少台真实设备在跑 AirPort。
 *
 * 触发点固定在「检查更新」里（启动静默检查 / 手动点检查更新都会走到），
 * 每台设备每天最多发一条，内容是「版本号 + 平台 + 装机匿名指纹」，
 * 不含设备码原文、不含任何账号、机型或网络信息，也没有定位。
 * 指纹是设备码再做一次加盐 SHA-256 取前 10 位，无法反推出设备码。
 *
 * 通道用 ntfy 公共 topic（和 App 既有的消息通道同一套），失败静默重试下一个节点，
 * 统计不到也绝不影响检查更新本身。
 */
object Stats {

    private const val TOPIC = "airport-stat-75a1652bsj56xty"
    private val HOSTS = arrayOf("https://ntfy.sh", "https://ntfy.envs.net")

    private fun fp(c: Context): String = try {
        val salt = "airport-stat-v1"
        val md = MessageDigest.getInstance("SHA-256")
        val h = md.digest((Prefs.deviceCode(c) + "|" + salt).toByteArray(Charsets.UTF_8))
        val sb = StringBuilder()
        for (i in 0 until 5) sb.append(String.format(Locale.US, "%02x", h[i]))
        sb.toString()
    } catch (t: Throwable) {
        ""
    }

    /** @param ver 当前版本号；@param platform a=安卓 w=电脑 s=商家端 */
    fun ping(c: Context, ver: String, platform: String = "a") {
        if (ver.isEmpty()) return
        val today = SimpleDateFormat("yyyyMMdd", Locale.US).format(Date())
        if (Prefs.statDay(c) == today) return          // 每天一次，绝不刷量
        val k = fp(c)
        if (k.isEmpty()) return
        Prefs.setStatDay(c, today)
        Thread {
            val msg = "v=" + ver + "&p=" + platform + "&k=" + k
            val body = try {
                URLEncoder.encode(msg, "UTF-8")
            } catch (t: Throwable) {
                return@Thread
            }
            for (h in HOSTS) {
                try {
                    val conn = URL("$h/$TOPIC/publish?message=$body&priority=min").openConnection() as HttpURLConnection
                    conn.connectTimeout = 6000
                    conn.readTimeout = 6000
                    conn.requestMethod = "GET"
                    val code = conn.responseCode
                    conn.disconnect()
                    if (code in 200..299) return@Thread
                } catch (t: Throwable) {
                }
            }
        }.apply { isDaemon = true }.start()
    }
}
