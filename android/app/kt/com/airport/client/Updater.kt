package com.airport.client

import org.json.JSONArray

/**
 * 检查更新：读 GitHub 仓库的 release 列表，只认 android-v* 这类标签，
 * 取版本号最大的一个，跟本机 versionName 比大小。
 *
 * 直连 api.github.com 在国内并不总是通，走了代理也可能被限流，
 * 所以按「直连 → 两个反代 → release atom」的顺序逐级退让；
 * 全都失败时把真实原因写进 [diag]，界面上如实显示，不再一律说「已是最新」。
 */
object Updater {

    const val REPO = "wudaokun888-source/AirPort"
    const val PAGE = "https://github.com/$REPO/releases"
    private const val API_PATH = "/repos/$REPO/releases?per_page=30"

    /** 空串代表直连，其余是反代前缀 */
    private val HOSTS = arrayOf("", "https://gh-proxy.com", "https://ghproxy.net")

    /** 最近一次检查的结论：正常时为「已是最新」或空，失败时是原因 */
    @Volatile
    var diag = ""

    /** 这次成功用的出口，下载安装包沿用同一条路 */
    @Volatile
    var mirror = ""

    class Info(val version: String, val apkUrl: String?, val pageUrl: String)

    private fun via(h: String, u: String): String = if (h.isEmpty()) u else h + "/" + u

    private fun hostName(h: String): String =
        if (h.isEmpty()) "GitHub 直连" else h.substringAfter("://").substringBefore("/")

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

    /** 从 release 数组里挑版本号最大的安卓包；接口正常但没有新版时返回 null。 */
    private fun pick(arr: JSONArray, h: String): Info? {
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
                    if (!a.optString("name", "").endsWith(".apk", true)) continue
                    val u = a.optString("browser_download_url", "")
                    if (u.isNotEmpty()) {
                        apk = via(h, u)
                        break
                    }
                }
            }
            bestVersion = ver
            best = Info(ver, apk, o.optString("html_url", PAGE))
        }
        return best
    }

    /** 查最新安卓版。调用方放子线程。 */
    fun latest(localVersion: String): Info? {
        diag = ""
        mirror = ""
        val notes = ArrayList<String>()
        var bestVer = ""
        var bestInfo: Info? = null

        // 各条出口都可能给出不同结果：反代有缓存、直连可能限流，
        // 所以全部问一遍，取其中最高的版本，别让某条缓存挡住新版本。
        fun consider(ver: String, info: Info?, h: String) {
            if (ver.isEmpty()) return
            if (bestVer.isNotEmpty() && !isNewer(ver, bestVer)) return
            bestVer = ver
            mirror = h
            bestInfo = info
        }

        for (h in HOSTS) {
            val body = Fetch.get(via(h, "https://api.github.com" + API_PATH), 10000)
            if (body == null) {
                notes.add(hostName(h) + "不通")
                continue
            }
            val arr = try {
                JSONArray(body)
            } catch (t: Throwable) {
                notes.add(if (body.contains("rate limit")) hostName(h) + "被限流" else hostName(h) + "返回异常")
                continue
            }
            val info = pick(arr, h)
            if (info == null) {
                notes.add(hostName(h) + "无安卓版本")
                continue
            }
            consider(info.version, info, h)
        }

        // release 的 atom 没有缓存，接口全挂时靠它拿版本号，安装包按命名约定拼
        for (h in HOSTS) {
            val atom = Fetch.get(via(h, "https://github.com/$REPO/releases.atom"), 10000) ?: continue
            val re = Regex("releases/tag/android-v([0-9]+(?:\\.[0-9]+)*)")
            for (m in re.findAll(atom)) {
                val v = m.groupValues[1]
                consider(v, Info(v, via(h, "https://github.com/$REPO/releases/download/android-v$v/AirPort-$v.apk"), PAGE), h)
            }
        }

        if (bestVer.isEmpty()) {
            diag = if (notes.isEmpty()) "拿不到版本信息" else notes.joinToString("、")
            return null
        }
        if (!isNewer(bestVer, localVersion)) {
            diag = "已是最新"
            return null
        }
        return bestInfo ?: Info(bestVer, via(mirror, "https://github.com/$REPO/releases/download/android-v$bestVer/AirPort-$bestVer.apk"), PAGE)
    }
}
