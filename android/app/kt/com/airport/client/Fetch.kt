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

    private const val CAP = 900
    private const val TARGET = 15
    private const val MIN_SPEED = 100.0

    @Volatile
    var running = false
        private set

    private val ui = Handler(Looper.getMainLooper())

    private fun sources(): List<String> {
        val n = Guard.sourceCount()
        val out = ArrayList<String>(n)
        for (i in 0 until n) Guard.source(i)?.let { if (it.isNotEmpty()) out.add(it) }
        return out
    }

    private fun mirrors(url: String): List<String> {
        val out = ArrayList<String>()
        val p = "https://raw.githubusercontent.com/"
        if (url.startsWith(p)) {
            // 国内直连 GitHub raw 基本不通，镜像排前面，原始地址只做最后兜底
            val rest = url.substring(p.length)
            out.add("https://cdn.jsdelivr.net/gh/$rest")
            out.add("https://ghfast.top/$url")
            out.add("https://gh-proxy.com/$url")
            out.add(url)
        } else {
            out.add(url)
        }
        return out
    }

    fun get(url: String, timeoutMs: Int): String? {
        var c: HttpURLConnection? = null
        return try {
            c = URL(url).openConnection() as HttpURLConnection
            c.connectTimeout = timeoutMs
            c.readTimeout = timeoutMs
            c.instanceFollowRedirects = true
            c.setRequestProperty("User-Agent", "clash-verge/1.0")
            if (c.responseCode / 100 != 2) return null
            val ins: InputStream = c.inputStream
            val bos = ByteArrayOutputStream()
            val buf = ByteArray(65536)
            var total = 0
            while (true) {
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
            c?.disconnect()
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
        for (u in list) {
            Thread {
                try {
                    val b = get(u, 6000)
                    if (b != null && b.length > 80 && res.compareAndSet(null, b)) latch.countDown()
                } catch (ignored: Throwable) {
                }
            }.start()
        }
        try {
            latch.await(7000, TimeUnit.MILLISECONDS)
        } catch (ignored: InterruptedException) {
        }
        return res.get()
    }

    fun tcpRtt(host: String, port: Int, timeoutMs: Int): Int {
        val s = Socket()
        return try {
            val t0 = System.currentTimeMillis()
            s.connect(InetSocketAddress(host, port), timeoutMs)
            (System.currentTimeMillis() - t0).toInt()
        } catch (e: Exception) {
            -1
        } finally {
            try {
                s.close()
            } catch (ignored: Exception) {
            }
        }
    }

    fun run(ctx: Context, cb: Cb) {
        if (running) {
            cb.log("已有任务在执行，请稍候")
            return
        }
        running = true
        FetchHub.running = true
        // 免费额度在这里扣：任务确实跑起来了才算一次
        try {
            if (!Prefs.isPro(ctx)) Prefs.addFreeUsed(ctx)
        } catch (ignored: Throwable) {
        }
        val t0 = System.currentTimeMillis()
        FetchHub.startedAt = t0
        FetchHub.lastSeconds = 0
        Thread {
            try {
                doRun(ctx, cb, t0)
            } catch (e: Exception) {
                log(cb, "执行出错：$e")
            } finally {
                running = false
                FetchHub.running = false
                ui.post { cb.progress(100, "完成") }
            }
        }.start()
    }

    private fun log(cb: Cb, m: String) {
        // SimpleDateFormat 不是线程安全的，这里在多个工作线程里并发调用，必须每次新建
        val line = SimpleDateFormat("HH:mm:ss", Locale.CHINA).format(Date()) + "  " + m
        ui.post { cb.log(line) }
    }

    private fun prog(cb: Cb, pct: Int, stage: String) {
        ui.post { cb.progress(pct, stage) }
    }

    private fun doRun(ctx: Context, cb: Cb, t0: Long) {
        val srcs = sources()
        prog(cb, 2, "抓取订阅源")
        log(cb, "[1/6] 抓取订阅源：共 ${srcs.size} 个公开源，全量并行")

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
        // 硬截止 9 秒：早返回的源已经拿到，超时的源不再等
        pool.awaitTermination(9, TimeUnit.SECONDS)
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
        // 候选上限：源多时去重后可达数千个，全量预筛会拖到一分钟以上；
        // 随机打散后截取，保留的节点分布不变，可达比例也不变，只是更省时间
        if (all.size > 2600) {
            Collections.shuffle(all)
            all = ArrayList(all.subList(0, 2600))
        }
        log(cb, "[3/6] 端口预筛：${all.size} 个节点，300 线程并发，单点 0.7 秒")
        val okList = Collections.synchronizedList(ArrayList<Node>())
        val tp = Executors.newFixedThreadPool(300)
        val idx = AtomicInteger()
        for (n in all) {
            tp.submit {
                val rtt = tcpRtt(n.server, n.port, 700)
                if (rtt >= 0) {
                    n.tcpMs = rtt
                    okList.add(n)
                }
                val i = idx.incrementAndGet()
                if (i % 400 == 0) prog(cb, 22 + minOf(14, i * 14 / maxOf(1, all.size)), "端口预筛 $i/${all.size}")
            }
        }
        tp.shutdown()
        tp.awaitTermination(180, TimeUnit.SECONDS)
        // 线程池必须彻底回收再起测试内核，否则线程/内存紧张会让内核启动失败
        tp.shutdownNow()
        tp.awaitTermination(5, TimeUnit.SECONDS)
        log(cb, "[3/6] 预筛完成：可达 ${okList.size} 个，用时 ${sec(t0)} 秒")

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
        val main = Kernel(9095, "airport")

        writeFile(cfg, Kernel.buildConfig(cand, "TEST", 7900, 9095, "airport"))
        log(cb, "[4/6] 启动测试内核…")
        if (!main.start(ctx, home, cfg.absolutePath)) {
            log(cb, "[4/6] 测试内核启动失败，请检查内核文件")
            FetchHub.lastSeconds = ((System.currentTimeMillis() - t0) / 1000).toInt()
            cb.finish(ArrayList(), "")
            return
        }

        prog(cb, 38, "握手测延迟")
        log(cb, "[4/6] 握手测延迟：${cand.size} 个候选，200 线程并发")
        val passed = Collections.synchronizedList(ArrayList<Node>())
        val dp = Executors.newFixedThreadPool(200)
        val tested = AtomicInteger()
        for (n in cand) {
            dp.submit {
                if (passed.size >= 80) return@submit
                val d = main.delay(n.name, 1800)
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
        log(cb, "[4/6] 延迟测完：通过 ${passed.size} 个，用时 ${sec(t0)} 秒")

        var byDelay = passed.sortedBy { it.delay }
        if (byDelay.size > 40) byDelay = byDelay.subList(0, 40)

        val cfgs = ArrayList<Pair<Kernel, Int>>()
        cfgs.add(Pair(main, 7900))
        val started = Collections.synchronizedList(ArrayList<Pair<Kernel, Int>>())
        val laneThreads = ArrayList<Thread>()
        for (spec in listOf(Triple(9098, 7902, "lane1"), Triple(9101, 7904, "lane2"), Triple(9102, 7906, "lane3"))) {
            val lk = Kernel(spec.first, "airport")
            val lc = File(home, spec.third + ".yaml")
            writeFile(lc, Kernel.buildConfig(byDelay, "TEST", spec.second, spec.first, "airport"))
            val th = Thread {
                if (lk.start(ctx, File(home, spec.third), lc.absolutePath)) started.add(Pair(lk, spec.second))
            }
            th.start()
            laneThreads.add(th)
        }
        for (th in laneThreads) th.join(12000)
        cfgs.addAll(started)
        log(cb, "[5/6] 真实下载测速：达标线 ${MIN_SPEED.toInt()} KB/s，${cfgs.size} 路并行，每节点 400KB，最多测 ${byDelay.size} 个")

        prog(cb, 60, "真实下载测速")
        val finalOk = Collections.synchronizedList(ArrayList<Node>())
        val si = AtomicInteger()
        val total = byDelay.size
        val doneCnt = AtomicInteger()
        val stopFlag = java.util.concurrent.atomic.AtomicBoolean(false)
        for (pair in cfgs) {
            val k = pair.first
            val port = pair.second
            Thread {
                while (true) {
                    if (stopFlag.get() || finalOk.size >= 40) break
                    val i = si.getAndIncrement()
                    if (i >= total) break
                    val n = byDelay[i]
                    // 切换失败或没真正切过去时，测出来的是上一个节点的速度，
                    // 会把好节点的成绩记到坏节点上，必须跳过
                    if (!k.selectVerified("TEST", n.name)) {
                        n.speed = 0.0
                        doneCnt.incrementAndGet()
                        continue
                    }
                    try {
                        Thread.sleep(60)
                    } catch (ignored: InterruptedException) {
                    }
                    val sp = Kernel.speed(port, 400 * 1024, 4500, MIN_SPEED)
                    n.speed = sp
                    if (sp >= MIN_SPEED) {
                        n.alive = true
                        finalOk.add(n)
                        log(cb, "  ${n.name} ${sp.toInt()} KB/s · ${n.delay} ms · 达标")
                        ui.post { cb.node(n) }
                    } else {
                        log(cb, "  ${n.name} ${sp.toInt()} KB/s · ${n.delay} ms · 偏慢")
                    }
                    if (finalOk.size >= 40) stopFlag.set(true)
                    val doneCount = doneCnt.incrementAndGet()
                    prog(cb, 60 + minOf(30, doneCount * 30 / maxOf(1, total)), "真实下载测速 $doneCount/$total")
                }
            }.start()
        }
        // 达标即停（finalOk 到 40）时会提前 break，这些线程不会再计数；
        // 不能死等计数到 total，必须同时看 stopFlag，并按截止时间兜底
        val dl = System.currentTimeMillis() + 240_000L
        while (!stopFlag.get() && doneCnt.get() < total && System.currentTimeMillis() < dl) {
            try {
                Thread.sleep(120)
            } catch (ignored: InterruptedException) {
                break
            }
        }

        var result = finalOk.sortedByDescending { it.speed }
        if (result.size > 40) result = result.subList(0, 40)

        log(cb, "[5/6] 测速结束：达标 ${result.size} 个，用时 ${sec(t0)} 秒")
        prog(cb, 92, "生成订阅")
        log(cb, "[6/6] 结果已写入本地，正在生成订阅…")

        Nodes.save(ctx, result)
        val sub = Sub.build(result)
        log(cb, "—— 本次小结 ——")
        log(cb, "源 ${texts.size}/${srcs.size} · 原始 $raw 条 · 去重 ${uniq.size} · 端口可达 ${okList.size} · 延迟通过 ${passed.size} · 可用 ${result.size}")
        log(cb, "总用时 ${sec(t0)} 秒")
        FetchHub.lastSeconds = ((System.currentTimeMillis() - t0) / 1000).toInt()

        ui.post { cb.finish(result, sub) }

        main.stop()
        for (p in started) p.first.stop()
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
