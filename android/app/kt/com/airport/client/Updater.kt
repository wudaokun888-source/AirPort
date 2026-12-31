package com.airport.client

import android.net.Uri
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
    val HOSTS = arrayOf("", "https://gh-proxy.com", "https://ghproxy.net")

    /** 最近一次检查的结论：正常时为「已是最新」或空，失败时是原因 */
    @Volatile
    var diag = ""

    /** 已经知道的新版本号（静默检查或手动检查发现时写入）：底部「设置」tab 与设置页据此亮红点 */
    @Volatile
    var newVer = ""

    /** 这次成功用的出口，下载安装包沿用同一条路 */
    @Volatile
    var mirror = ""

    class Info(val version: String, val apkUrl: String?, val pageUrl: String, val apkSize: Long = 0L)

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
            var apkSize = 0L
            val assets = o.optJSONArray("assets")
            if (assets != null) {
                for (k in 0 until assets.length()) {
                    val a = assets.optJSONObject(k) ?: continue
                    if (!a.optString("name", "").endsWith(".apk", true)) continue
                    val u = a.optString("browser_download_url", "")
                    if (u.isNotEmpty()) {
                        apk = via(h, u)
                        apkSize = a.optLong("size", 0L)
                        break
                    }
                }
            }
            bestVersion = ver
            best = Info(ver, apk, o.optString("html_url", PAGE), apkSize)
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

    // ---------------- 安装包下载：先选最快的出口，再分块多连接抢 ----------------

    private fun openConn(u: String, rangeFrom: Long, rangeTo: Long): java.net.HttpURLConnection {
        val c = (java.net.URL(u).openConnection() as java.net.HttpURLConnection)
        c.connectTimeout = 9000
        c.readTimeout = 20000
        c.instanceFollowRedirects = true
        c.setRequestProperty("User-Agent", "AirPort/1.0")
        c.setRequestProperty("Accept", "*/*")
        // ghproxy 这类反代对 Range 支持有限，先问 128KB 试探出口速度
        if (rangeFrom >= 0) c.setRequestProperty("Range", "bytes=" + rangeFrom + "-" + rangeTo)
        return c
    }

    /** 探出口速度：只拉 128KB，2.5 秒封顶，返回 KB/s（0 表示不通） */
    private fun probe(u: String): Double {
        var c: java.net.HttpURLConnection? = null
        return try {
            c = openConn(u, 0, 131071)
            val code = c.responseCode
            if (code < 200 || code > 299) return 0.0
            val t0 = System.currentTimeMillis()
            var got = 0L
            c.inputStream.use { ins ->
                val buf = ByteArray(16384)
                while (System.currentTimeMillis() - t0 < 2500) {
                    val n = ins.read(buf)
                    if (n <= 0) break
                    got += n
                    if (got >= 131072) break
                }
            }
            val ms = (System.currentTimeMillis() - t0).coerceAtLeast(1)
            got / 1024.0 / (ms / 1000.0)
        } catch (t: Throwable) {
            0.0
        } finally {
            try {
                c?.disconnect()
            } catch (ignored: Throwable) {
            }
        }
    }

    /**
     * 多连接分块下载：4 条连接同时拉不同字节段，写进同一个文件。
     * 出口不支持 Range（返回 200）时自动退回单连接整段下载。
     */
    fun download(
        urls: List<String>,
        out: java.io.File,
        progress: (Int, String) -> Unit,
        cancelled: () -> Boolean
    ): Boolean {
        val list = urls.distinct().filter { it.isNotEmpty() }
        if (list.isEmpty()) return false
        var best = ""
        var bestKbps = 0.0
        // 并行探速，谁快用谁；全部不通就直接失败，省得白等
        val scores = java.util.Collections.synchronizedMap(HashMap<String, Double>())
        val ts = list.map { u ->
            Thread {
                val v = probe(u)
                scores[u] = v
            }.apply { isDaemon = true }
        }
        for (t in ts) t.start()
        for (t in ts) t.join(9000)
        for (u in list) {
            val v = scores[u] ?: 0.0
            if (v > bestKbps) {
                bestKbps = v
                best = u
            }
        }
        if (best.isEmpty() || bestKbps <= 0) return false
        val host = Uri.parse(best).host ?: best
        progress(0, "出口 " + host + " · " + bestKbps.toInt() + " KB/s，开始下载")

        // 先拿总长度
        var total = 0L
        var conn: java.net.HttpURLConnection? = null
        try {
            conn = openConn(best, -1, -1)
            total = conn.contentLengthLong
        } catch (t: Throwable) {
            total = 0
        } finally {
            try {
                conn?.disconnect()
            } catch (ignored: Throwable) {
            }
        }
        if (total <= 0) return single(best, out, progress, cancelled)

        val parts = if (bestKbps > 300) 4 else 2
        val raf = java.io.RandomAccessFile(out, "rw")
        val got = java.util.concurrent.atomic.AtomicLong(0)
        val errs = java.util.concurrent.atomic.AtomicInteger(0)
        val lastPctRef = java.util.concurrent.atomic.AtomicInteger(-1)
        try {
            raf.setLength(total)
            val chunk = total / parts
            val threads = ArrayList<Thread>()
            for (i in 0 until parts) {
                val from = i * chunk
                val to = if (i == parts - 1) total - 1 else (from + chunk - 1)
                val th = Thread {
                    var c: java.net.HttpURLConnection? = null
                    try {
                        c = openConn(best, from, to)
                        val code = c.responseCode
                        if (code != 206) {
                            errs.incrementAndGet()
                            return@Thread
                        }
                        c.inputStream.use { ins ->
                            val buf = ByteArray(32768)
                            var pos = from
                            while (true) {
                                if (cancelled()) return@Thread
                                val n = ins.read(buf)
                                if (n <= 0) break
                                synchronized(raf) {
                                    raf.seek(pos)
                                    raf.write(buf, 0, n)
                                }
                                pos += n
                                val g = got.addAndGet(n.toLong())
                                val p = ((g * 100) / total).toInt().coerceIn(0, 99)
                                val lastPct = lastPctRef.get()
                                if (p != lastPct && lastPctRef.compareAndSet(lastPct, p)) {
                                    progress(
                                        p, "已下载 " + String.format(java.util.Locale.US, "%.1f", g / 1048576.0) +
                                                " / " + String.format(java.util.Locale.US, "%.1f", total / 1048576.0) + " MB"
                                    )
                                }
                            }
                        }
                    } catch (t: Throwable) {
                        errs.incrementAndGet()
                    } finally {
                        try {
                            c?.disconnect()
                        } catch (ignored: Throwable) {
                        }
                    }
                }
                th.isDaemon = true
                threads.add(th)
                th.start()
            }
            for (t in threads) t.join()
        } catch (t: Throwable) {
            try {
                raf.close()
            } catch (ignored: Throwable) {
            }
            out.delete()
            return false
        } finally {
            try {
                raf.close()
            } catch (ignored: Throwable) {
            }
        }
        if (cancelled()) {
            out.delete()
            return false
        }
        if (got.get() < total - 4096 || errs.get() > 0) {
            // 分块有缺口：退回单连接整段重下，保证拿到完整包
            out.delete()
            return single(best, out, progress, cancelled)
        }
        progress(100, "下载完成，正在校验…")
        return true
    }

    /**
     * 安装包落盘后的硬校验：包名、版本号、签名必须与当前 App 一致。
     * 以前只判「下载字节数够不够」，镜像给一个同名但别处签名的包时全交给系统安装器去拒，
     * 用户看到的只是「应用未安装」，不知道是包不对。
     * 返回 null 表示通过，否则是可读的失败原因。
     */
    fun verifyApk(ctx: android.content.Context, f: java.io.File, wantVer: String): String? {
        try {
            if (!f.exists() || f.length() < 512 * 1024) return "安装包不完整"
            val pm = ctx.packageManager
            val flags = if (android.os.Build.VERSION.SDK_INT >= 28)
                android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES
            else
                @Suppress("DEPRECATION") android.content.pm.PackageManager.GET_SIGNATURES
            val ai = pm.getPackageArchiveInfo(f.absolutePath, flags) ?: return "安装包无法解析，可能没下完整"
            if (ai.packageName != ctx.packageName) return "包名不符（" + ai.packageName + "）"
            if (!ai.versionName.isNullOrEmpty() && wantVer.isNotEmpty() && ai.versionName != wantVer)
                return "包内版本是 " + ai.versionName + "，与即将更新的 " + wantVer + " 不符"

            val mine = mutableListOf<String>()
            val theirs = mutableListOf<String>()
            if (android.os.Build.VERSION.SDK_INT >= 28) {
                val s1 = ai.signingInfo
                if (s1 != null) s1.apkContentsSigners.forEach { mine.add(it.toCharsString()) }
                val s2 = pm.getPackageInfo(ctx.packageName, android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES).signingInfo
                if (s2 != null) s2.apkContentsSigners.forEach { theirs.add(it.toCharsString()) }
            } else {
                @Suppress("DEPRECATION")
                ai.signatures?.forEach { mine.add(it.toCharsString()) }
                @Suppress("DEPRECATION")
                pm.getPackageInfo(ctx.packageName, android.content.pm.PackageManager.GET_SIGNATURES).signatures?.forEach { theirs.add(it.toCharsString()) }
            }
            if (mine.isEmpty()) return "安装包里读不到签名"
            if (theirs.isEmpty()) return "读不到本机签名"
            if (mine.size != theirs.size) return "签名数量不一致"
            for (i in mine.indices) if (mine[i] != theirs[i]) return "签名与已安装版本不一致"
            return null
        } catch (t: Throwable) {
            return "校验异常：" + (t.message ?: t.javaClass.simpleName)
        }
    }

    private fun single(
        u: String,
        out: java.io.File,
        progress: (Int, String) -> Unit,
        cancelled: () -> Boolean
    ): Boolean {
        var c: java.net.HttpURLConnection? = null
        return try {
            progress(0, "正在连接 " + (Uri.parse(u).host ?: "下载地址") + "…")
            c = openConn(u, -1, -1)
            if (c.responseCode !in 200..299) return false
            val total = c.contentLengthLong
            var got = 0L
            var last = -1
            c.inputStream.use { ins ->
                java.io.FileOutputStream(out).use { fos ->
                    val buf = ByteArray(65536)
                    while (true) {
                        if (cancelled()) return false
                        val n = ins.read(buf)
                        if (n <= 0) break
                        fos.write(buf, 0, n)
                        got += n
                        val p = if (total > 0) ((got * 100) / total).toInt().coerceIn(0, 100) else 0
                        if (p != last) {
                            last = p
                            progress(
                                p,
                                if (total > 0) "已下载 " + String.format(java.util.Locale.US, "%.1f", got / 1048576.0) +
                                        " / " + String.format(java.util.Locale.US, "%.1f", total / 1048576.0) + " MB"
                                else "已下载 " + String.format(java.util.Locale.US, "%.1f", got / 1048576.0) + " MB"
                            )
                        }
                    }
                }
            }
            got > 512 * 1024
        } catch (t: Throwable) {
            out.delete()
            false
        } finally {
            try {
                c?.disconnect()
            } catch (ignored: Throwable) {
            }
        }
    }
}
