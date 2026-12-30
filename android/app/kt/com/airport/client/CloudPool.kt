package com.airport.client

import android.content.Context
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

/**
 * 内置免费源：可被云端清单在线覆盖，界面直接展示。
 *
 * 云端清单（GitHub Pages，纯静态 JSON）：
 * { "ver":3, "updated":"2026-12-30 10:00",
 *   "builtin":["https://...","..."], "extra":["https://..."] }
 *
 * 换源只改那份 JSON，客户端不用重新发版。
 */
object CloudPool {

    const val URL_JSON = "https://wudaokun888-source.github.io/AirPort/sources.json"

    @Volatile var builtin: List<String> = emptyList()
        private set
    @Volatile var extra: List<String> = emptyList()
        private set
    /** 云端清单的版本时间；空表示还在用 APK 里打包的内置源 */
    @Volatile var updated: String = ""
        private set
    /** 最近一次体检时间 */
    @Volatile var checkedAt: String = ""

    private val st = ConcurrentHashMap<String, Int>()   // 1 可用 0 没连上；没有键 = 本轮没跑到

    fun stateOf(url: String): Int = st[url] ?: -1
    fun resetStates() {
        st.clear()
        checkedAt = ""
    }
    fun markOk(url: String) {
        st[url] = 1
    }
    fun markFail(url: String) {
        if (st[url] == null) st[url] = 0
    }
    fun markChecked() {
        checkedAt = SimpleDateFormat("MM-dd HH:mm", Locale.CHINA).format(Date())
    }
    fun okCount(): Int {
        var n = 0
        for (v in st.values) if (v == 1) n++
        return n
    }
    fun triedCount(): Int = st.size

    private fun file(ctx: Context) = File(ctx.filesDir, "sources-cloud.json")

    /** 启动时把上次拉到的云端清单读回来（没有就继续用打包在 APK 里的源）。 */
    fun load(ctx: Context) {
        try {
            val f = file(ctx)
            if (!f.exists()) return
            val o = JSONObject(f.readText())
            val b = parseList(o, "builtin")
            if (b.size < 4) return
            builtin = b
            val e = parseList(o, "extra")
            if (e.isNotEmpty()) extra = e
            updated = o.optString("updated", "")
        } catch (ignored: Throwable) {
        }
    }

    /** 从云端拉最新清单并立即生效，返回给界面看的一句话。 */
    fun update(ctx: Context): String {
        return try {
            val body = http(URL_JSON + "?t=" + System.currentTimeMillis())
            if (body == null || body.trim().length < 16) {
                "更新失败：云端清单没取到"
            } else {
                val o = JSONObject(body)
                val b = parseList(o, "builtin")
                if (b.size < 4) {
                    "更新失败：清单里可用源太少"
                } else {
                    builtin = b
                    val e = parseList(o, "extra")
                    if (e.isNotEmpty()) extra = e
                    updated = o.optString("updated", "")
                    if (updated.isEmpty())
                        updated = SimpleDateFormat("MM-dd HH:mm", Locale.CHINA).format(Date())
                    try {
                        file(ctx).writeText(body)
                    } catch (ignored: Throwable) {
                    }
                    "源已更新：" + b.size + " 个内置 + " + extra.size + " 个备用"
                }
            }
        } catch (t: Throwable) {
            "更新失败：" + (t.message ?: "网络异常")
        }
    }

    private fun parseList(o: JSONObject, key: String): List<String> {
        val arr = o.optJSONArray(key) ?: return emptyList()
        val out = ArrayList<String>(arr.length())
        for (i in 0 until arr.length()) {
            val u = arr.optString(i, "").trim()
            if (u.length > 8 && !out.contains(u)) out.add(u)
        }
        return out
    }

    private fun http(u: String): String? {
        var c: HttpURLConnection? = null
        try {
            c = URL(u).openConnection() as HttpURLConnection
            c.connectTimeout = 12000
            c.readTimeout = 15000
            c.instanceFollowRedirects = true
            c.setRequestProperty("User-Agent", "AirPort/android")
            if (c.responseCode !in 200..299) return null
            return c.inputStream.bufferedReader().use { it.readText() }
        } catch (t: Throwable) {
            return null
        } finally {
            try {
                c?.disconnect()
            } catch (ignored: Throwable) {
            }
        }
    }

    /** 源的短名：githubusercontent 取 作者/仓库，其它取域名。 */
    fun shortName(u: String): String {
        try {
            val uri = URL(u)
            val host = uri.host ?: return u.take(32)
            val seg = uri.path.trim('/').split("/")
            if (host.contains("githubusercontent") && seg.size >= 2) return seg[0] + "/" + seg[1]
            if (host.startsWith("raw.") || host.startsWith("cdn."))
                return if (seg.size >= 2) seg[0] + "/" + seg[1] else host
            return host
        } catch (t: Throwable) {
            return if (u.length > 32) u.substring(0, 32) else u
        }
    }
}
