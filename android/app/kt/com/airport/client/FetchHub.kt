package com.airport.client

import java.util.concurrent.CopyOnWriteArrayList

/** 获取任务的状态中枢：界面随时可以来去，任务本身在服务里跑 */
object FetchHub {

    interface Sink {
        fun onLog(line: String)
        fun onProgress(pct: Int, stage: String)
        fun onNode(n: Node)
        fun onDone(ok: List<Node>)
    }

    private val sinks = CopyOnWriteArrayList<Sink>()
    private val buf = ArrayList<String>()

    @Volatile
    var pct = 0
    @Volatile
    var stage = "等待开始"
    @Volatile
    var running = false
    @Volatile
    var count = 0
    /** 本轮开始的绝对时间，0 表示没有在跑 */
    @Volatile
    var startedAt = 0L
    /** 上一轮总耗时（秒），0 表示还没跑过 */
    @Volatile
    var lastSeconds = 0

    fun attach(s: Sink) {
        if (!sinks.contains(s)) sinks.add(s)
    }

    fun detach(s: Sink) {
        sinks.remove(s)
    }

    fun logs(): List<String> = synchronized(buf) { ArrayList(buf) }

    fun reset() {
        synchronized(buf) { buf.clear() }
        pct = 0
        stage = "等待开始"
        count = 0
    }

    fun log(line: String) {
        synchronized(buf) {
            buf.add(line)
            while (buf.size > 400) buf.removeAt(0)
        }
        for (s in sinks) s.onLog(line)
    }

    fun progress(p: Int, st: String) {
        pct = p
        stage = st
        for (s in sinks) s.onProgress(p, st)
    }

    fun node(n: Node) {
        count += 1
        for (s in sinks) s.onNode(n)
    }

    fun done(ok: List<Node>) {
        running = false
        for (s in sinks) s.onDone(ok)
    }
}
