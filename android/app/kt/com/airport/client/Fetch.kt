package com.airport.client

import android.content.Context
import android.os.Handler
import android.os.Looper
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL
import java.text.SimpleDateFormat
import java.util.Collections
import java.util.Date
import java.util.Locale
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

/** 抓取 → 去重 → 端口预筛 → 真实延迟 → 真实测速 */
object Fetch {

    interface Cb {
        fun log(msg: String)
        fun progress(pct: Int, stage: String)
        fun node(n: Node)
        fun finish(ok: List<Node>, subUrl: String)
    }

    private const val CAP = 12000         // 进入握手测延迟的候选上限
    private const val MIN_SPEED = 100.0   // 达标线（KB/s），达标的排在前面
    private const val MEASURE = 600       // 进入真实测速的候选上限
    private const val PASSED_CAP = 900    // 握手通过上限
    private const val BATCH = 400         // 单次内核里挂多少个节点：太多会让内核在解析阶段退出
    private const val PRESCREEN_CONC = 512 // 端口预筛同时在飞的连接数（受单进程 fd 上限约束）

    @Volatile
    var running = false
        private set

    private val ui = Handler(Looper.getMainLooper())

    // 抓取用的网络线程池：原来每个源每个镜像都新起一个裸线程，一次抓取能冒出上百个线程，
    // 落败的镜像还会跑满超时；改成固定复用的小池子，赢家出现后直接断开其余连接
    private val netPool = Executors.newCachedThreadPool()

    // 本次任务起过的所有内核。任何一条异常路径都要能把它们收干净，
    // 否则残留的内核会一直占着端口和内存，下一次抓取直接起不来
    private val liveKernels = Collections.synchronizedList(ArrayList<Kernel>())

    private fun newKernel(ctrlPort: Int): Kernel {
        val k = Kernel(ctrlPort, "airport")
        liveKernels.add(k)
        return k
    }

    private fun stopAllKernels() {
        synchronized(liveKernels) {
            for (k in liveKernels) {
                try {
                    k.stop()
                } catch (ignored: Throwable) {
                }
            }
            liveKernels.clear()
        }
    }

    private fun sources(): List<String> {
        // 云端清单（在线更新过的）优先；没有才用 APK 里打包的内置源 + 补充池
        if (CloudPool.builtin.isNotEmpty()) {
            val out = ArrayList<String>(CloudPool.builtin.size + CloudPool.extra.size)
            val seen = HashSet<String>()
            for (u in CloudPool.builtin) if (u.isNotEmpty() && seen.add(u)) out.add(u)
            for (u in CloudPool.extra) if (u.isNotEmpty() && seen.add(u)) out.add(u)
            if (out.isNotEmpty()) return out
        }
        val n = Guard.sourceCount()
        val out = ArrayList<String>(n + 24)
        val seen = HashSet<String>()
        for (i in 0 until n) Guard.source(i)?.let { if (it.isNotEmpty() && seen.add(it)) out.add(it) }
        for (u in ExtraSources.list()) if (u.isNotEmpty() && seen.add(u)) out.add(u)
        return out
    }

    /** 全部候选源（内置 + 补充池）。 */
    fun allSources(): List<String> = sources()

    // ---- 订阅源体检：启动时后台把每个源试一遍，不够 16 个就从补充池补到 20 个 ----
    const val SRC_MIN = 16
    const val SRC_MAX = 20

    @Volatile
    private var usableSrc: List<String> = emptyList()

    /** 上次体检出来的可用源。 */
    fun usableSources(): List<String> = usableSrc

    fun loadUsable(c: Context) {
        usableSrc = Prefs.sourcesOk(c)
    }

    /** 抓取时真正要用的源：体检结果够 16 个就用它，否则退回全量候选。 */
    fun fetchSources(): List<String> {
        val u = usableSrc
        return if (u.size >= SRC_MIN) u else sources()
    }

    /**
     * 体检并补齐：并发试候选源，能拿到内容的留下，凑满 [SRC_MAX] 个就停；
     * 内置源挂掉时靠这一步从补充池里自动补上，保证手里始终有 16~20 个可用源。
     */
    fun checkSources(c: Context, log: (String) -> Unit): String {
        val all = sources()
        CloudPool.resetStates()   // 给界面用：本轮逐源状态
        val ok = Collections.synchronizedList(ArrayList<String>())
        val idx = AtomicInteger(0)
        val workers = minOf(8, maxOf(1, all.size))
        val latch = CountDownLatch(workers)
        for (w in 0 until workers) {
            netPool.execute {
                try {
                    while (true) {
                        if (ok.size >= SRC_MAX) break
                        val i = idx.getAndIncrement()
                        if (i >= all.size) break
                        val u = all[i]
                        val body = fetchOne(u)
                        if (body != null && body.length > 512) {
                            CloudPool.markOk(u)
                            if (!ok.contains(u)) {
                                ok.add(u)
                                log("源可用 " + shortUrl(u))
                            }
                        } else {
                            CloudPool.markFail(u)
                        }
                    }
                } catch (ignored: Throwable) {
                } finally {
                    latch.countDown()
                }
            }
        }
        try {
            latch.await(120, TimeUnit.SECONDS)
        } catch (ignored: InterruptedException) {
        }
        val list = ArrayList<String>(ok)
        CloudPool.markChecked()
        if (list.isNotEmpty()) {
            usableSrc = list
            Prefs.setSourcesOk(c, list)
        }
        val builtinCount = if (CloudPool.builtin.isNotEmpty()) CloudPool.builtin.size else Guard.sourceCount()
        var builtinOk = 0
        for (u in list) if (all.indexOf(u) < builtinCount) builtinOk++
        var note = "可用 ${list.size} 个（内置 $builtinOk + 补充 ${list.size - builtinOk}）"
        if (list.size < SRC_MIN) note += " · 不足 $SRC_MIN 个，补充池已试完"
        return note
    }

    private fun mirrors(url: String): List<String> {
        val out = ArrayList<String>()
        val p = "https://raw.githubusercontent.com/"
        if (url.startsWith(p)) {
            // 国内直连 GitHub raw 基本不通，镜像排前面，原始地址只做最后兜底
            val rest = url.substring(p.length)
            // 实测：手机 4G 下 ghproxy.net / gh-proxy.com 可达（1.7~3.6 秒），
            // jsdelivr 与 ghfast.top 直接超时，raw.githubusercontent 完全不通，只作兜底
            out.add("https://ghproxy.net/$url")
            out.add("https://gh-proxy.com/$url")
            out.add("https://cdn.jsdelivr.net/gh/$rest")
            out.add(url)
        } else {
            out.add(url)
        }
        return out
    }

    fun get(url: String, timeoutMs: Int): String? = get(url, timeoutMs, null, null)

    /**
     * [reg] 非空时把刚建好的连接登记进去，调用方在赢家出现后可以统一断开；
     * [winner] 非空时读正文途中发现别人已经赢了就直接放弃，不做无用下载。
     */
    private fun get(
        url: String,
        timeoutMs: Int,
        reg: MutableList<HttpURLConnection>?,
        winner: AtomicReference<String?>?
    ): String? {
        var c: HttpURLConnection? = null
        return try {
            c = URL(url).openConnection() as HttpURLConnection
            c.connectTimeout = timeoutMs
            c.readTimeout = timeoutMs
            c.instanceFollowRedirects = true
            c.setRequestProperty("User-Agent", "clash-verge/1.0")
            if (reg != null) synchronized(reg) { reg.add(c) }
            if (c.responseCode / 100 != 2) return null
            val ins: InputStream = c.inputStream
            val bos = ByteArrayOutputStream()
            val buf = ByteArray(65536)
            var total = 0
            while (true) {
                if (winner != null && winner.get() != null) return null
                val n = ins.read(buf)
                if (n <= 0) break
                total += n
                if (total > 6 * 1024 * 1024) break
                bos.write(buf, 0, n)
            }
            ins.close()
            String(bos.toByteArray(), Charsets.UTF_8)
        } catch (e: Exception) {
            null
        } finally {
            if (reg == null) c?.disconnect()
        }
    }

    /**
     * 单个源的所有镜像同时竞速，谁先返回可用内容就用谁。
     * 串行重试时一个被墙镜像就要吃掉 4 秒，22 个源经常只剩一两个能出内容；
     * 并发竞速后每个源最好情况 1-2 秒命中，可用源数量明显回升。
     */
    private fun fetchOne(url: String): String? {
        val list = mirrors(url)
        if (list.size <= 1) {
            val b = get(list[0], 6000)
            return if (b != null && b.length > 80) b else null
        }
        val latch = CountDownLatch(1)
        val res = AtomicReference<String?>(null)
        val conns = Collections.synchronizedList(ArrayList<HttpURLConnection>())
        for (u in list) {
            netPool.execute {
                try {
                    val b = get(u, 6000, conns, res)
                    if (b != null && b.length > 80 && res.compareAndSet(null, b)) latch.countDown()
                } catch (ignored: Throwable) {
                }
            }
        }
        try {
            latch.await(8000, TimeUnit.MILLISECONDS)
        } catch (ignored: InterruptedException) {
        }
        // 赢家已经定下：没用的那几路立即断开，不要再占着连接和带宽跑到超时
        synchronized(conns) {
            for (c in conns) {
                try {
                    c.disconnect()
                } catch (ignored: Throwable) {
                }
            }
            conns.clear()
        }
        return res.get()
    }

    /**
     * 端口预筛：非阻塞建连 + Selector 轮询，全程只用调用它的这一个线程。
     * 原来固定开 500 个线程各自阻塞 connect，光线程栈就要几百 MB，
     * 手机上内存一紧，紧接着起测试内核就会失败；改成异步后内存占用与候选数无关。
     * 同时在飞的连接数按 fd 上限控制在 PRESCREEN_CONC，超时的连接直接放弃。
     */
    private fun tcpPrescreen(list: List<Node>, timeoutMs: Int, cb: Cb, hostIps: Map<String, String>? = null): MutableList<Node> {
        val ok = ArrayList<Node>(list.size / 8 + 16)
        if (list.isEmpty()) return ok
        val sel = java.nio.channels.Selector.open()
        // key -> (节点, 开始时间)；超时与完成都从这里摘掉
        val jobs = HashMap<java.nio.channels.SelectionKey, Pair<Node, Long>>()
        var next = 0
        var dropped = 0

        fun launchMore() {
            while (next < list.size && jobs.size < PRESCREEN_CONC) {
                val n = list[next++]
                try {
                    val ch = java.nio.channels.SocketChannel.open()
                    ch.configureBlocking(false)
                    val key = ch.register(sel, java.nio.channels.SelectionKey.OP_CONNECT)
                    jobs[key] = Pair(n, System.currentTimeMillis())
                    val host = hostIps?.get(n.server) ?: n.server
                    if (!ch.connect(InetSocketAddress(host, n.port))) {
                        // 立即完成的连接也要走一次 finishConnect 才算成功
                    }
                } catch (e: Exception) {
                    dropped++
                }
            }
        }

        fun closeKey(key: java.nio.channels.SelectionKey) {
            jobs.remove(key)
            try {
                key.cancel()
                key.channel().close()
            } catch (ignored: Throwable) {
            }
        }

        launchMore()
        // 这里原来固定成「超时 + 3 秒」，节点一多就出大事：8510 个节点、256 并发，
        // 7 秒只够探完头 500 多个，剩下的根本没被建连过，于是「端口可达」莫名只有 2%、
        // 最终可用节点数也就上不去。改成按「要跑几轮」算总预算，保证每个候选都真被探一次。
        val waves = (list.size + PRESCREEN_CONC - 1) / PRESCREEN_CONC
        val hardEnd = System.currentTimeMillis() + (waves + 2).toLong() * (timeoutMs + 600L) + 5000L
        while (jobs.isNotEmpty() && System.currentTimeMillis() < hardEnd) {
            sel.select(150)
            val ready = sel.selectedKeys()
            val it = ready.iterator()
            while (it.hasNext()) {
                val key = it.next()
                it.remove()
                val job = jobs[key] ?: continue
                val ch = key.channel() as java.nio.channels.SocketChannel
                val connected = try {
                    if (key.isConnectable) ch.finishConnect() else ch.isConnected
                } catch (e: Exception) {
                    false
                }
                if (connected) {
                    job.first.tcpMs = (System.currentTimeMillis() - job.second).toInt().coerceAtLeast(1)
                    ok.add(job.first)
                }
                closeKey(key)
            }
            // 超时的连接：不再等，直接收掉，把名额让给后面的候选
            val now = System.currentTimeMillis()
            var expired: ArrayList<java.nio.channels.SelectionKey>? = null
            for ((k, v) in jobs) {
                if (now - v.second > timeoutMs) {
                    if (expired == null) expired = ArrayList()
                    expired.add(k)
                }
            }
            if (expired != null) for (k in expired) closeKey(k)
            launchMore()
            val done = next - jobs.size
            if (done % 400 < PRESCREEN_CONC) {
                prog(cb, 22 + minOf(14, done * 14 / maxOf(1, list.size)), "端口预筛 $done/${list.size}")
            }
        }
        // 兜底：循环结束时还没结果的（并发上限卡住的尾巴）全部收掉
        for (k in ArrayList(jobs.keys)) closeKey(k)
        try {
            sel.close()
        } catch (ignored: Throwable) {
        }
        if (dropped > 0) log(cb, "  预筛跳过非法地址 $dropped 个")
        return ok
    }

    fun run(ctx: Context, cb: Cb) {
        if (running) {
            cb.log("已有任务在执行，请稍候")
            return
        }
        running = true
        FetchHub.running = true
        FetchHub.bind(ctx)
        // 免费额度在这里扣：任务确实跑起来了才算一次
        try {
            if (!Prefs.isPro(ctx)) Prefs.addFreeUsed(ctx)
        } catch (ignored: Throwable) {
        }
        // 计时从用户点按钮那一刻算起：界面在点击时已经写好了 startedAt，
        // 服务真正起来往往晚一两秒，这里沿用它，别把计时重新归零
        val t0 = if (FetchHub.startedAt > 0) FetchHub.startedAt else System.currentTimeMillis()
        FetchHub.startedAt = t0
        FetchHub.lastSeconds = 0
        Thread {
            try {
                doRun(ctx, cb, t0)
            } catch (e: Exception) {
                log(cb, "执行出错：$e")
            } finally {
                // 无论正常结束还是中途抛错，内核都必须收干净
                try {
                    stopAllKernels()
                } catch (ignored: Throwable) {
                }
                running = false
                FetchHub.running = false
                ui.post { cb.progress(100, "完成") }
            }
        }.apply { isDaemon = true }.start()
    }

    @Volatile
    private var logLevel = 1

    private fun log(cb: Cb, m: String) {
        // 精简模式只留关键行（阶段标题、结果、失败），细化到单节点的明细行不刷屏
        if (logLevel <= 0 && m.startsWith("  ") && !m.contains("失败") && !m.contains("达标") && !m.contains("偏慢")) return
        // SimpleDateFormat 不是线程安全的，这里在多个工作线程里并发调用，必须每次新建
        val line = SimpleDateFormat("HH:mm:ss", Locale.CHINA).format(Date()) + "  " + m
        // 同时写一份到 logcat，出问题时不依赖界面也能复盘每一步的耗时
        try {
            android.util.Log.i("AirPortFetch", m)
        } catch (ignored: Throwable) {
        }
        ui.post { cb.log(line) }
    }

    private fun prog(cb: Cb, pct: Int, stage: String) {
        ui.post { cb.progress(pct, stage) }
    }

    private fun doRun(ctx: Context, cb: Cb, t0: Long) {
        // 免费版最多留 10 条可用节点（会员 200）。这里是硬上限，设置里再怎么调也越不过去
        val cap = if (Prefs.isPro(ctx)) 200 else 10
        val target = Prefs.minNodes(ctx).coerceAtMost(cap)   // 保底保留的可用节点数（设置里可改）
        val maxOut = Prefs.maxNodes(ctx).coerceAtMost(cap)   // 单次最多输出的节点数（设置里可改）
        val minSpeed = Prefs.minSpeed(ctx).toDouble()  // 速度达标线
        val maxDelay = Prefs.maxDelay(ctx)             // 最大握手延迟，0 表示不限
        val full = Prefs.fetchFull(ctx)               // 快速 / 完全 两种筛选模式（和电脑端同一套）
        val protoAllow = Prefs.protocolAllow(ctx)      // 协议白名单，空表示全部
        val excluded = Prefs.excludeWords(ctx)         // 排除关键词，逗号/换行分隔
        logLevel = Prefs.logLevel(ctx)
        Kernel.applyPrefs(ctx)
        val srcs = fetchSources()
        prog(cb, 2, "抓取订阅源")
        log(cb, "[1/6] 抓取订阅源：共 ${srcs.size} 个可用源（启动体检过的），全量并行")
        if (srcs.isEmpty()) log(cb, "[1/6] 警告：源列表为空，检查内置源与 ExtraSources")

        val texts = Collections.synchronizedMap(LinkedHashMap<String, String>())
        val pool = Executors.newFixedThreadPool(maxOf(8, srcs.size))
        val done = AtomicInteger()
        for (url in srcs) {
            pool.submit {
                val body = fetchOne(url)
                if (body != null) {
                    texts[url] = body
                    log(cb, "  源有效 ${shortUrl(url)}  ${body.length} 字节")
                } else {
                    log(cb, "  源失败 ${shortUrl(url)}")
                }
                val d = done.incrementAndGet()
                prog(cb, 2 + d * 12 / maxOf(1, srcs.size), "抓取订阅源")
            }
        }
        pool.shutdown()
        // 硬截止 16 秒：早返回的源已经拿到，超时的源不再等
        pool.awaitTermination(16, TimeUnit.SECONDS)
        pool.shutdownNow()
        log(cb, "[1/6] 抓取结束：可用源 ${texts.size}/${srcs.size}，用时 ${sec(t0)} 秒")

        prog(cb, 16, "解析与去重")
        val uniq = LinkedHashMap<String, Node>()
        var raw = 0
        for (body in texts.values) {
            for (n in Parse.parseSubscription(body)) {
                raw++
                if (!uniq.containsKey(n.key)) uniq[n.key] = n
            }
        }
        log(cb, "[2/6] 解析与去重：原始 $raw 条，去重后 ${uniq.size} 个")
        prog(cb, 22, "端口预筛")

        var all = ArrayList(uniq.values)
        // 协议白名单与排除关键词先过一遍，省得把明摆着不要的节点拿去建连
        if (protoAllow.isNotEmpty() || excluded.isNotEmpty()) {
            val allow = protoAllow.split(",", "，", " ", ";").map { it.trim().lowercase() }.filter { it.isNotEmpty() }
            val words = excluded.split(",", "，", "\n", ";").map { it.trim().lowercase() }.filter { it.isNotEmpty() }
            val before = all.size
            all = ArrayList(all.filter { n ->
                val t = (n.block.lineSequence().firstOrNull { it.contains("type:") } ?: "").lowercase()
                val okProto = allow.isEmpty() || allow.any { a -> t.contains("type: " + a) || t.contains("type:" + a) }
                val text = (n.name + " " + n.country + " " + n.block).lowercase()
                val okWord = words.isEmpty() || words.none { w -> text.contains(w) }
                okProto && okWord
            })
            log(cb, "[3/6] 按允许协议/排除词过滤：$before → ${all.size} 个")
            if (all.isEmpty()) {
                log(cb, "[3/6] 过滤后没有节点了，放宽「允许的协议」「排除关键词」再试")
                return
            }
        }
        // 候选上限：源多时去重后可达数千个，全量预筛会拖到一分钟以上；
        // 随机打散后截取，保留的节点分布不变，可达比例也不变，只是更省时间
        if (all.size > 12000) {
            Collections.shuffle(all)
            all = ArrayList(all.subList(0, 12000))
        }
        // 免费源里大量节点写的是域名，NIO 建连时逐条同步解析会把预筛拖死；
        // 先用线程池把域名批量解析成 IP，建连阶段直接用 IP，命中率明显更高。
        val hostIps = HashMap<String, String>()
        run {
            val hosts = LinkedHashSet<String>()
            for (n in all) {
                val h = n.server
                if (h.isEmpty()) continue
                val isIp = h.count { it == '.' } == 3 && h.all { it.isDigit() || it == '.' }
                if (!isIp) hosts.add(h)
            }
            if (hosts.isNotEmpty()) {
                val pool = java.util.concurrent.Executors.newFixedThreadPool(48)
                for (h in hosts) {
                    pool.submit {
                        try {
                            val ip = java.net.InetAddress.getByName(h).hostAddress
                            if (!ip.isNullOrEmpty()) synchronized(hostIps) { hostIps[h] = ip }
                        } catch (ignored: Throwable) {
                        }
                    }
                }
                pool.shutdown()
                try { pool.awaitTermination(12, java.util.concurrent.TimeUnit.SECONDS) } catch (ignored: InterruptedException) {
                }
                pool.shutdownNow()
                log(cb, "[3/6] 域名解析：${hosts.size} 个域名，解析到 IP ${hostIps.size} 个")
            }
        }
        log(cb, "[3/6] 端口预筛：${all.size} 个节点，异步建连（不占线程）")
        val okList = tcpPrescreen(all, if (full) 3500 else 2500, cb, hostIps)
        log(cb, "[3/6] 预筛完成：可达 ${okList.size} 个，用时 ${sec(t0)} 秒")
        // 一轮不够：被超时收掉的节点里常有一批其实通得了（手机网络抖动、域名解析慢）。
        // 对第一轮没过的再给一轮更长的超时，最多补筛 4000 个，可达数能明显提高。
        // 可达数已经远超目标（目标 200 的 6 倍以上）时，第二轮补筛对结果没有增益，
        // 只会白白多花一分多钟，直接跳过，本地体检更快
        val enoughForRetry = okList.size >= maxOf(1200, maxOut * 6)
        if (okList.size < all.size && !enoughForRetry) {
            val okKeys = HashSet<String>(okList.size * 2)
            for (n in okList) okKeys.add(n.key)
            val retry = ArrayList<Node>()
            for (n in all) {
                if (okKeys.contains(n.key)) continue
                retry.add(n)
            }
            if (retry.isNotEmpty()) {
                // 手机网络抖动 + 域名解析慢，第一轮被超时收掉的那一大批里常有一半其实通得了，
                // 所以第二轮不再只挑 4000 个，剩下的全给一次更长超时，可达数才能撑到设置的数量
                val again = tcpPrescreen(retry, if (full) 5500 else 4000, cb, hostIps)
                if (again.isNotEmpty()) {
                    okList.addAll(again)
                    log(cb, "[3/6] 补筛：第一轮没过、第二轮可达 ${again.size} 个，合计 ${okList.size} 个")
                }
                prog(cb, 36, "端口补筛完成")
            }
        }

        var cand = okList.sortedBy { it.tcpMs }.toMutableList()
        if (cand.size > CAP) cand = cand.subList(0, CAP).toMutableList()
        log(cb, "[3/6] 按建连速度取前 ${cand.size} 个进入握手测延迟")

        val cnt = HashMap<String, Int>()
        for (n in cand) {
            val c = if (n.country.isEmpty()) "XX" else n.country
            val k = (cnt[c] ?: 0) + 1
            cnt[c] = k
            val tag = c + "-" + String.format(Locale.ROOT, "%02d", k)
            n.name = tag
            n.block = Parse.retag(n.block, tag)
        }

        val home = File(ctx.filesDir, "test").apply { mkdirs() }
        val cfg = File(home, "test.yaml")

        prog(cb, 38, "握手测延迟")
        log(cb, "[4/6] 握手测延迟：${cand.size} 个候选，400 线程并发，分批建内核")
        val passed = Collections.synchronizedList(ArrayList<Node>())
        val tested = AtomicInteger()

        // 内核是按整份配置解析的：只要里面有一个节点写坏（字段非法），整批都起不来。
        // 所以先按批二分出「能让内核起来的干净集合」，再用它测延迟，坏节点单独剔除。
        var dropped = 0

        fun probe(list: List<Node>): Boolean {
            if (list.isEmpty()) return true
            // 探测用独立端口，避免和真正的测试内核抢 9095
            val k = newKernel(9096)
            val pc = File(home, "probe.yaml")
            writeFile(pc, Kernel.buildConfig(list, "TEST", 7901, 9096, "airport"))
            val ok = k.start(ctx, home, pc.absolutePath)
            k.stop()
            try {
                Thread.sleep(120)
            } catch (ignored: InterruptedException) {
            }
            return ok
        }

        fun prune(list: List<Node>, out: MutableList<Node>, path: String) {
            if (list.isEmpty()) return
            if (probe(list)) {
                out.addAll(list)
                return
            }
            if (list.size == 1) {
                dropped++
                log(cb, "  剔除写坏配置的节点 $path")
                return
            }
            val mid = list.size / 2
            prune(list.subList(0, mid), out, "$path.")
            prune(list.subList(mid, list.size), out, "$path.")
        }

        val queue = ArrayList(cand)
        var cursor = 0
        var skipStreak = 0
        while (cursor < queue.size && passed.size < PASSED_CAP && skipStreak < 6) {
            val end = minOf(queue.size, cursor + BATCH)
            val part = ArrayList<Node>()
            prune(ArrayList(queue.subList(cursor, end)), part, "")
            cursor = end
            if (part.isEmpty()) {
                skipStreak++
                continue
            }
            val k = newKernel(9095)
            writeFile(cfg, Kernel.buildConfig(part, "TEST", 7900, 9095, "airport"))
            if (!k.start(ctx, home, cfg.absolutePath)) {
                k.stop()
                skipStreak++
                continue
            }
            skipStreak = 0
            val dp = Executors.newFixedThreadPool(600)
            for (n in part) {
                dp.submit {
                    if (passed.size >= PASSED_CAP) return@submit
                    // 首包给 8 秒：实测 4 秒会把大部分「握手偏慢但确实能用」的节点误杀（可用数从 150 掉到 13）
                    var d = k.delay(n.name, 8000)
                    // 免费节点首包常被丢，第一次握手失败不代表节点死了，补一次长超时能救回三成
                    if (d <= 0) d = k.delay(n.name, 8000)
                    n.delay = d
                    val t = tested.incrementAndGet()
                    if (d > 0) {
                        n.alive = true
                        passed.add(n)
                    }
                    if (t % 20 == 0) {
                        log(cb, "  已测 $t/${cand.size}，通过 ${passed.size}")
                        prog(cb, 38 + minOf(20, t * 20 / maxOf(1, cand.size)), "握手测延迟 $t/${cand.size}")
                    }
                }
            }
            dp.shutdown()
            dp.awaitTermination(180, TimeUnit.SECONDS)
            dp.shutdownNow()
            k.stop()
        }
        log(cb, "[4/6] 延迟测完：通过 ${passed.size} 个，剔除坏配置 ${dropped} 个，用时 ${sec(t0)} 秒")

        var byDelay = passed.sortedBy { it.delay }
        if (maxDelay > 0) {
            val before = byDelay.size
            byDelay = byDelay.filter { it.tcpMs in 1..maxDelay }
            log(cb, "[4/6] 按最大握手延迟 ${maxDelay}ms 过滤：$before → ${byDelay.size} 个")
        }
        if (byDelay.size > MEASURE) byDelay = byDelay.subList(0, MEASURE)

        // ---- 测速 ----
        // 完全筛选：候选不多时干脆不做粗筛，握手通过的节点全部用 3 路并行做真实测速。
        //   粗筛的 300–512KB 小样本会把「首包慢、实际能跑」的节点误杀，这正是可用数量偏少的主因；
        //   候选只有一两百个时，直接精测反而更准、收得更多，总时长也差不了多少。
        // 快速筛选：仍用 5 路小样本粗筛，几十秒出结果。
        val skipRough = full && byDelay.size <= 360
        val roughSorted: List<Node>
        if (skipRough) {
            roughSorted = ArrayList(byDelay)
            log(cb, "[5/6] 完全筛选：${byDelay.size} 个握手通过的候选全部直接精测（3 路并行），不做小样本粗筛")
        } else {
            val laneSpecs = listOf(
                Triple(9098, 7902, "lane1"), Triple(9101, 7904, "lane2"), Triple(9102, 7906, "lane3"),
                Triple(9103, 7908, "lane4"), Triple(9104, 7910, "lane5")
            )
            val started = Collections.synchronizedList(ArrayList<Pair<Kernel, Int>>())
            val laneThreads = ArrayList<Thread>()
            for (spec in laneSpecs) {
                val lk = newKernel(spec.first)
                val lc = File(home, spec.third + ".yaml")
                writeFile(lc, Kernel.buildConfig(byDelay, "TEST", spec.second, spec.first, "airport"))
                val th = Thread {
                    if (lk.start(ctx, File(home, spec.third), lc.absolutePath)) started.add(Pair(lk, spec.second))
                }
                th.start()
                laneThreads.add(th)
            }
            for (th in laneThreads) th.join(12000)

            val rough = Collections.synchronizedList(ArrayList<Node>())
            val roughTotal = byDelay.size
            val roughDone = AtomicInteger()
            val si = AtomicInteger()
            val roughDeadline = System.currentTimeMillis() + 330_000L
            log(cb, "[5/6] 第一轮粗筛：${started.size} 路并行，每节点 300KB 小样本，共 $roughTotal 个候选")
            prog(cb, 60, "第一轮粗筛")
            val roughThreads = ArrayList<Thread>()
            for (pair in started) {
                val k = pair.first
                val port = pair.second
                val th = Thread {
                    while (System.currentTimeMillis() < roughDeadline) {
                        val i = si.getAndIncrement()
                        if (i >= roughTotal) break
                        val n = byDelay[i]
                        // 切换没真正生效时测的是上一个节点的速度，会把成绩记错人
                        if (!k.selectVerified("TEST", n.name)) {
                            roughDone.incrementAndGet()
                            continue
                        }
                        try {
                            Thread.sleep(60)
                        } catch (ignored: InterruptedException) {
                        }
                        val sp = Kernel.speed(port, 300 * 1024, 3500, 0.0, 0.0, i)
                        n.speed = sp
                        if (sp > 0.0) {
                            n.alive = true
                            rough.add(n)
                        }
                        val d = roughDone.incrementAndGet()
                        prog(cb, 60 + minOf(12, d * 12 / maxOf(1, roughTotal)), "第一轮粗筛 $d/$roughTotal")
                    }
                }
                th.start()
                roughThreads.add(th)
            }
            for (th in roughThreads) th.join(12_000L)
            roughSorted = rough.sortedByDescending { it.speed }
            log(cb, "[5/6] 粗筛完成：真实有速度 ${roughSorted.size} 个，用时 ${sec(t0)} 秒")
            for (p in started) {
                try {
                    p.first.stop()
                } catch (ignored: Throwable) {
                }
            }
        }

        // ---- 第二轮：精测（4 路并行独占带宽）----
        // 单车道串行 170 个候选要 18 分钟；三条车道各跑一个内核、各自独占一路带宽，
        // 总时长降到三分之一，测出来的仍然是「这个节点自己跑得动多少」。
        val refineLanes = listOf(
            Triple(9110, 7912, "refine1"), Triple(9111, 7914, "refine2"),
            Triple(9112, 7916, "refine3"), Triple(9113, 7918, "refine4"),
            Triple(9114, 7920, "refine5"), Triple(9115, 7922, "refine6")
        )
        val laneOk = Collections.synchronizedList(ArrayList<Pair<Kernel, Int>>())
        if (byDelay.isNotEmpty()) {
            val laneStart = ArrayList<Thread>()
            for (spec in refineLanes) {
                val lk = newKernel(spec.first)
                val lc = File(home, spec.third + ".yaml")
                writeFile(lc, Kernel.buildConfig(byDelay, "TEST", spec.second, spec.first, "airport"))
                val th = Thread {
                    if (lk.start(ctx, File(home, spec.third), lc.absolutePath)) laneOk.add(Pair(lk, spec.second))
                }
                th.start()
                laneStart.add(th)
            }
            for (th in laneStart) th.join(20000)
        }
        val kept = Collections.synchronizedList(ArrayList<Node>())
        var topped = 0
        var refined = 0
        var skipped = 0
        var earlyStop = 0
        // 快速筛选：只精测最有希望的十几个候选，1 条连接 1.5MB，几十秒出结果；
        // 完全筛选：全部候选排队精测，3 连接 6MB，挑得准但要多花几分钟
        val refineCap = if (full) roughSorted.size else minOf(roughSorted.size, maxOf(maxOut + 15, 36))
        val refine: List<Node> =
            if (roughSorted.size > refineCap) ArrayList(roughSorted.subList(0, refineCap)) else ArrayList(roughSorted)
        if (laneOk.isEmpty()) {
            log(cb, "[5/6] 精测内核未启动，直接用粗筛结果排序")
        } else {
            log(cb, "[5/6] 第二轮精测" + (if (full) "（完全筛选·${laneOk.size} 路并行）" else "（快速筛选）") +
                "：${refine.size} 个候选独占带宽复测，达标线 ${minSpeed.toInt()} KB/s，最多保留 $maxOut 个")
            prog(cb, 73, "第二轮精测")
            val nextIdx = AtomicInteger()
            val refinedC = AtomicInteger()
            val stopFlag = java.util.concurrent.atomic.AtomicBoolean(false)
            val workers = ArrayList<Thread>()
            for (lane in laneOk) {
                val k = lane.first
                val port = lane.second
                val th = Thread {
                    while (!stopFlag.get()) {
                        val i = nextIdx.getAndIncrement()
                        if (i >= refine.size) break
                        val n = refine[i]
                        // 保留名单已满时的两道省时判断：粗筛明显偏慢的直接跳过；测得够多就收尾
                        var skip = false
                        synchronized(kept) {
                            if (kept.size >= maxOut) {
                                val slowestSpeed = kept[kept.size - 1].speed
                                if (n.speed > 0.01 && n.speed < slowestSpeed * 0.6) {
                                    skip = true
                                    skipped++
                                } else if (refinedC.get() >= maxOut * 14 / 10) {
                                    stopFlag.set(true)
                                    skip = true
                                    earlyStop = refine.size - i
                                }
                            }
                        }
                        if (skip) continue
                        if (!k.selectVerified("TEST", n.name)) continue
                        try {
                            Thread.sleep(80)
                        } catch (ignored: InterruptedException) {
                        }
                        val abort = synchronized(kept) {
                            if (kept.size >= maxOut && kept[kept.size - 1].speed > 0) kept[kept.size - 1].speed * 0.95 else 0.0
                        }
                        val sp = if (full) Kernel.speedMulti(port, 3, 6144 * 1024, 6000, minSpeed, abort)
                        else Kernel.speedMulti(port, 1, 1536 * 1024, 2400, minSpeed, abort)
                        n.speed = sp
                        val done = refinedC.incrementAndGet()
                        synchronized(kept) { refined = done }
                        prog(cb, 73 + minOf(18, done * 18 / maxOf(1, refine.size)), "第二轮精测 $done/${refine.size} · " + n.name)
                        if (sp >= minSpeed) {
                            n.alive = true
                            var msg: String
                            synchronized(kept) {
                                if (kept.size < maxOut) {
                                    kept.add(n)
                                    kept.sortByDescending { it.speed }
                                    msg = "收下（${kept.size}/$maxOut）"
                                } else {
                                    val slowest = kept[kept.size - 1]
                                    if (sp > slowest.speed) {
                                        kept.removeAt(kept.size - 1)
                                        kept.add(n)
                                        kept.sortByDescending { it.speed }
                                        topped++
                                        msg = "顶掉 ${slowest.name} ${slowest.speed.toInt()} KB/s"
                                    } else {
                                        msg = "不如已保留的 ${slowest.speed.toInt()} KB/s，不替换"
                                    }
                                }
                            }
                            log(cb, "  ${n.name} ${sp.toInt()} KB/s · ${n.delay} ms · $msg")
                            ui.post { cb.node(n) }
                        } else {
                            log(cb, "  ${n.name} " + (if (sp > 0.0) "${sp.toInt()} KB/s 未达标，丢弃" else "无数据，丢弃"))
                        }
                    }
                }
                th.start()
                workers.add(th)
            }
            for (t in workers) t.join()
        }
        if (skipped > 0 || earlyStop > 0) {
            log(cb, "[5/6] 精测省时：跳过 $skipped 个明显偏慢的候选，提前收尾 $earlyStop 个")
        }
        // 完全筛选：把排在最前面的十几个再逐个独占带宽复核一次，取两次里较好的成绩，
        // 免得一次采样抖动让快节点掉队、慢节点侥幸排前
        val reKernel = laneOk.firstOrNull()
        if (full && reKernel != null && kept.isNotEmpty()) {
            val reN = minOf(12, kept.size)
            log(cb, "[5/6] 二次复测：前 $reN 名复核（${laneOk.size} 路并行，每个节点仍独占一路 8MB/6 秒），结果取两次较好的值")
            val reDone = AtomicInteger()
            val reThreads = ArrayList<Thread>()
            for ((li, lane) in laneOk.withIndex()) {
                val th = Thread {
                    var i = li
                    while (i < reN) {
                        val n = kept[i]
                        if (lane.first.selectVerified("TEST", n.name)) {
                            val sp2 = Kernel.speedMulti(lane.second, 3, 8192 * 1024, 6000, minSpeed, 0.0)
                            if (sp2 > n.speed) n.speed = sp2
                            val d = reDone.incrementAndGet()
                            prog(cb, 92 + minOf(5, d * 5 / reN), "二次复测 $d/$reN")
                            if (d <= 3 || d % 4 == 0)
                                log(cb, "  复测 $d/$reN ${n.name}：${sp2.toInt()} KB/s（保留 ${n.speed.toInt()}）")
                        }
                        i += laneOk.size
                    }
                }
                th.start()
                reThreads.add(th)
            }
            for (t in reThreads) t.join()
            synchronized(kept) { kept.sortByDescending { it.speed } }
        }
        // 多车道并行跑「补位 / 救回」候选：每个节点仍然独占一路车道、测的完全是同一套参数，
        // 变的只是并行度，以及「到时间就收手」——原来是单线程一个个试且没有上限，
        // 遇到几百个「握手通过但小样本没出数」的节点时会一直试下去，进度条卡在 91% 十几分钟不动。
        fun rescueParallel(
            lanes: List<Pair<Kernel, Int>>,
            cands: List<Node>,
            conns: Int,
            bytes: Int,
            timeoutMs: Int,
            budgetMs: Long,
            tag: String
        ): Int {
            if (lanes.isEmpty() || cands.isEmpty()) return 0
            val deadline = System.currentTimeMillis() + budgetMs
            val idx = AtomicInteger()
            val savedC = AtomicInteger()
            val threads = ArrayList<Thread>()
            for (lane in lanes) {
                val k = lane.first
                val port = lane.second
                val th = Thread {
                    while (System.currentTimeMillis() < deadline && kept.size < maxOut) {
                        val i = idx.getAndIncrement()
                        if (i >= cands.size) break
                        val n = cands[i]
                        if (kept.any { it.name == n.name }) continue
                        if (!k.selectVerified("TEST", n.name)) continue
                        val sp = Kernel.speedMulti(port, conns, bytes, timeoutMs, minSpeed, 0.0)
                        if (sp < minSpeed) continue
                        n.speed = sp
                        n.alive = true
                        synchronized(kept) {
                            kept.add(n)
                            kept.sortByDescending { it.speed }
                        }
                        val sv = savedC.incrementAndGet()
                        if (sv <= 2 || sv % 5 == 0)
                            log(cb, "  $tag 救回 $sv 个 · ${n.name} ${sp.toInt()} KB/s（${kept.size}/$maxOut）")
                    }
                }
                th.start()
                threads.add(th)
            }
            for (t in threads) t.join(budgetMs + 10_000L)
            return savedC.get()
        }

        val rescueLanes: List<Pair<Kernel, Int>> =
            if (laneOk.size > 4) ArrayList(laneOk.subList(0, 4)) else ArrayList(laneOk)

        // 补位第一步：粗筛里有速度但没轮到精测的，并行补测一遍再收下（预算 60 秒）
        if (rescueLanes.isNotEmpty() && kept.size < maxOut && roughSorted.isNotEmpty()) {
            val cands = ArrayList<Node>()
            for (n in roughSorted) {
                if (kept.any { it.name == n.name }) continue
                cands.add(n)
            }
            val filled = rescueParallel(rescueLanes, cands, 1, 2048 * 1024, 3200, 60_000L, "补测")
            if (filled > 0) {
                log(cb, "[5/6] 补测：粗筛里再补测 $filled 个，凑到 ${kept.size}/$maxOut 个")
                prog(cb, 91, "补测完成")
            }
        }
        // 补位第二步：握手通过、但粗筛小样本没跑出速度的，用 2MB 长样本再给一次机会
        // （小样本被首包延迟坑掉的节点，长样本往往能跑起来）
        // 按握手延迟从低到高试，4 路并行，硬预算 120 秒——不再无边无际地一个个试下去
        if (rescueLanes.isNotEmpty() && kept.size < maxOut) {
            val cands = ArrayList<Node>()
            for (n in byDelay.sortedBy { if (it.delay <= 0) 99999 else it.delay }) {
                if (roughSorted.any { it.name == n.name }) continue
                if (kept.any { it.name == n.name }) continue
                cands.add(n)
            }
            val saved = rescueParallel(rescueLanes, cands, 2, 2048 * 1024, 3600, 120_000L, "长样本")
            if (saved > 0) log(cb, "[5/6] 长样本补测：救回 $saved 个握手通过但小样本没出数的节点")
        }
        for (lane in laneOk) {
            try {
                lane.first.stop()
            } catch (ignored: Throwable) {
            }
        }

        var result: List<Node> = if (kept.isNotEmpty()) kept else roughSorted
        if (result.size > maxOut) result = result.subList(0, maxOut)
        // 保底：精测留下的不足设置的最少节点数时，先用粗筛里真实有速度的按速度补，
        // 仍不足再按延迟补握手通过但没轮到精测的节点。补进来的都是真实可连的节点。
        val picked = ArrayList<Node>(result)
        if (picked.size < target) {
            for (n in roughSorted) {
                if (picked.size >= target) break
                if (picked.none { it.name == n.name }) picked.add(n)
            }
        }
        if (picked.size < target) {
            for (n in passed.sortedBy { it.delay }) {
                if (picked.size >= target) break
                if (picked.none { it.name == n.name }) picked.add(n)
            }
        }
        val finalList: List<Node> = picked
        val passedMin = kept.count { it.speed >= minSpeed }
        log(cb, "[5/6] 测速结束：精测 $refined 个，达标 $passedMin 个，顶掉最慢 $topped 次，最终可用 ${finalList.size} 个，用时 ${sec(t0)} 秒")
        prog(cb, 92, "生成订阅")
        log(cb, "[6/6] 结果已写入本地，正在生成订阅…")

        Nodes.save(ctx, finalList)
        val sub = Sub.build(finalList)
        log(cb, "—— 本次小结 ——")
        log(cb, "源 ${texts.size}/${srcs.size} · 原始 $raw 条 · 去重 ${uniq.size} · 端口可达 ${okList.size} · 延迟通过 ${passed.size} · 粗筛有速度 ${roughSorted.size} · 精测 $refined 个 · 达标 $passedMin 个 · 可用 ${finalList.size}")
        log(cb, "总用时 ${sec(t0)} 秒")
        FetchHub.lastSeconds = ((System.currentTimeMillis() - t0) / 1000).toInt()
        // 结果快照：给「获取结果报告」用，只在内存里留一份，App 重启就没了
        val topNode = finalList.maxByOrNull { it.speed }
        FetchHub.report = FetchHub.Report(
            at = System.currentTimeMillis(),
            seconds = FetchHub.lastSeconds,
            srcOk = texts.size,
            srcTotal = srcs.size,
            raw = raw,
            uniq = uniq.size,
            portOk = okList.size,
            delayOk = passed.size,
            rough = roughSorted.size,
            refined = refined,
            passedMin = passedMin,
            finalCount = finalList.size,
            topName = topNode?.name ?: "",
            topSpeed = topNode?.speed ?: 0.0,
            topDelay = topNode?.delay ?: 0,
            avgSpeed = if (finalList.isEmpty()) 0.0 else finalList.map { it.speed }.average(),
            minSpeed = minSpeed,
            maxDelay = maxDelay
        )

        ui.post { cb.finish(finalList, sub) }
    }

    private fun writeFile(f: File, text: String) {
        FileOutputStream(f).use { it.write(text.toByteArray(Charsets.UTF_8)) }
    }

    private fun sec(t0: Long): String = ((System.currentTimeMillis() - t0) / 1000).toString()

    private fun shortUrl(u: String): String {
        val s = u.replace("https://raw.githubusercontent.com/", "")
        return if (s.length > 46) s.substring(0, 46) + "…" else s
    }
}
