package com.airport.client

import org.json.JSONArray

/**
 * 检查更新：读 GitHub 仓库的 release 列表，只认 android-v* 这类标签，
 * 取版本号最大的一个，跟本机 versionName 比大小。
 */
object Updater {

    const val REPO = "wudaokun888-source/AirPort"
    const val API = "https://api.github.com/repos/$REPO/releases?per_page=30"
    const val PAGE = "https://github.com/$REPO/releases"

    class Info(val version: String, val apkUrl: String?, val pageUrl: String)

    /** 1.0.16 这种版本号按段比较；解析不出来就当 0。 */
    private fun parts(v: String): IntArray {
        val clean = v.trim().removePrefix("android-v").removePrefix("v")
        val out = IntArray(3)
        val seg = clean.split(".")
        for (i in 0 until minOf(3, seg.size)) out[i] = seg[i].toIntOrNull() ?: 0
        return out
    }

    fun isNewer(remote: String, local: String): Boolean {
        val a = parts(remote)
        val b = parts(local)
        for (i in 0 until 3) {
            if (a[i] > b[i]) return true
            if (a[i] < b[i]) return false
        }
        return false
    }

    /** 查最新安卓版；网络不通或没找到返回 null。调用方放子线程。 */
    fun latest(localVersion: String): Info? {
        val body = Fetch.get(API, 12000) ?: return null
        val arr = try {
            JSONArray(body)
        } catch (t: Throwable) {
            return null
        }
        var best: Info? = null
        var bestVersion = ""
        for (i in 0 until arr.length()) {
            val o = arr.optJSONObject(i) ?: continue
            val tag = o.optString("tag_name", "")
            if (!tag.startsWith("android-")) continue
            val ver = tag.removePrefix("android-v").removePrefix("android-").removePrefix("v")
            if (ver.isEmpty()) continue
            if (bestVersion.isNotEmpty() && !isNewer(ver, bestVersion)) continue
            var apk: String? = null
            val assets = o.optJSONArray("assets")
            if (assets != null) {
                for (k in 0 until assets.length()) {
                    val a = assets.optJSONObject(k) ?: continue
                    val name = a.optString("name", "")
                    if (name.endsWith(".apk", true)) {
                        apk = a.optString("browser_download_url", null)
                        if (apk != null && apk.isNotEmpty()) break else apk = null
                    }
                }
            }
            bestVersion = ver
            best = Info(ver, apk, o.optString("html_url", PAGE))
        }
        if (best == null) return null
        return if (isNewer(best.version, localVersion)) best else null
    }
}
