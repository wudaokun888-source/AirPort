package com.airport.client

import android.content.Context
import java.io.File
import java.util.Collections
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

/** 对本地已有节点做整体测速：先批量测延迟，再逐个真实下载测速 */
object SpeedTest {

    interface Sink {
        fun onTestStart(total: Int)
        fun onTesting(name: String, index: Int, total: Int)
        fun onTestResult(n: Node, speedPhase: Boolean)
        fun onTestProgress(pct: Int, stage: String)
        fun onTestDone(list: List<Node>)
    }

    private val sinks = CopyOnWriteArrayList<Sink>()

    @Volatile
    var running = false
    @Volatile
    var pct = 0
    @Volatile
    var stage = ""
    @Volatile
    var total = 0
    @Volatile
    var done = 0
    @Volatile
    var current = ""

    fun attach(s: Sink) {
        if (!sinks.contains(s)) sinks.add(s)
    }

    fun detach(s: Sink) {
        sinks.remove(s)
    }

    private fun progress(p: Int, st: String) {
        pct = p
        stage = st
        for (s in sinks) s.onTestProgress(p, st)
    }

    fun run(ctx: Context) {
        if (running) return
        running = true
        pct = 0
        done = 0
        val list = Nodes.load(ctx)
        total = list.size
        if (list.isEmpty()) {
            for (s in sinks) s.onTestDone(list)
            running = false
            return
        }
        for (s in sinks) s.onTestStart(list.size)

        val home = File(ctx.filesDir, "speed").apply { mkdirs() }
        val cfg = File(home, "speed.yaml")
        val k = Kernel(9096, "airport")
        try {
            cfg.writeText(
                Kernel.buildConfig(list, "SPEED", 7920, 9096, "airport"),
                Charsets.UTF_8
            )
            progress(2, "启动测速内核…")
            if (!k.start(ctx, home, cfg.absolutePath)) {
                progress(0, "测速内核启动失败")
                for (s in sinks) s.onTestDone(list)
                running = false
                return
            }

            // 1) 并行测延迟
            progress(4, "测延迟 0/${list.size}")
            val pool = Executors.newFixedThreadPool(12)
            val dt = AtomicInteger()
            val idx = AtomicInteger()
            var lastReport = 0L
            for (n in list) {
                pool.submit {
                    val d = k.delay(n.name, 2500)
                    n.delay = d
                    n.alive = d > 0
                    if (d <= 0) n.speed = 0.0
                    for (s in sinks) s.onTestResult(n, false)
                    val t = dt.incrementAndGet()
                    val now = System.currentTimeMillis()
                    synchronized(SpeedTest) {
                        if (now - lastReport > 200 || t == list.size) {
                            lastReport = now
                            progress(4 + t * 16 / list.size, "测延迟 $t/${list.size}")
                        }
                    }
                }
            }
            pool.shutdown()
            pool.awaitTermination(180, java.util.concurrent.TimeUnit.SECONDS)

            // 2) 串行真实下载测速
            val ordered = ArrayList<Node>()
            synchronized(list) { ordered.addAll(list) }
            ordered.sortBy { if (it.delay > 0) it.delay else 99999 }
            val n = ordered.size
            for ((i, node) in ordered.withIndex()) {
                current = node.name
                for (s in sinks) s.onTesting(node.name, i + 1, n)
                progress(20 + i * 78 / n, "测速 ${i + 1}/$n · ${node.name}")
                if (node.delay <= 0) {
                    node.speed = 0.0
                    node.alive = false
                    for (s in sinks) s.onTestResult(node, true)
                    continue
                }
                // 切换必须成功且真的生效，否则测到的是上一个节点的速度
                if (!k.selectVerified("SPEED", node.name)) {
                    node.speed = 0.0
                    for (s in sinks) s.onTestResult(node, true)
                    continue
                }
                try {
                    Thread.sleep(80)
                } catch (ignored: InterruptedException) {
                }
                val sp = Kernel.speed(7920, 512 * 1024, 4500, 100.0)
                node.speed = sp
                for (s in sinks) s.onTestResult(node, true)
            }

            progress(99, "保存结果")
            Nodes.save(ctx, ordered)
            progress(100, "测速完成")
            for (s in sinks) s.onTestDone(ordered)
        } catch (t: Throwable) {
            progress(0, "测速异常：$t")
            for (s in sinks) s.onTestDone(list)
        } finally {
            running = false
            current = ""
            try {
                k.stop()
            } catch (ignored: Throwable) {
            }
        }
    }
}
