package com.airport.client

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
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

    /** 日志同时落盘，出问题时可以直接 adb pull 出来定位 */
    @Volatile
    private var logFile: File? = null

    fun bind(ctx: Context) {
        if (logFile != null) return
        // 优先写外部私有目录（/sdcard/Android/data/包名/files/fetch.log）：
        // 这个路径电脑上 adb 能直接 pull，出问题不用连电脑也能定位；拿不到再退回内部目录
        val ext = try {
            ctx.getExternalFilesDir(null)
        } catch (t: Throwable) {
            null
        }
        logFile = if (ext != null) File(ext, "fetch.log") else File(ctx.filesDir, "fetch.log")
    }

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
        try {
            val f = logFile
            if (f != null) {
                if (f.length() > 300_000L) {
                    val keep = f.readLines().takeLast(600)
                    f.writeText(keep.joinToString("\n") + "\n")
                }
                val ts = SimpleDateFormat("HH:mm:ss", Locale.ROOT).format(Date())
                f.appendText(ts + " " + line + "\n")
            }
        } catch (ignored: Throwable) {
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
