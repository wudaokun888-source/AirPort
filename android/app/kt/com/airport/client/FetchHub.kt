package com.airport.client

import android.content.Context
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.CopyOnWriteArrayList

/** 获取任务的状态中枢：界面随时可以来去，任务本身在服务里跑 */
object FetchHub {

    /** 一轮获取结束后的结果快照：只放在内存里，App 重启即清空（回到使用说明） */
    data class Report(
        val at: Long,
        val seconds: Int,
        val srcOk: Int,
        val srcTotal: Int,
        val raw: Int,
        val uniq: Int,
        val portOk: Int,
        val delayOk: Int,
        val rough: Int,
        val refined: Int,
        val passedMin: Int,
        val finalCount: Int,
        val topName: String,
        val topSpeed: Double,
        val topDelay: Int,
        val avgSpeed: Double,
        val minSpeed: Double,
        val maxDelay: Int
    )

    @Volatile
    var report: Report? = null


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
        closeWriter()
        pct = 0
        stage = "等待开始"
        count = 0
    }

    fun log(line: String) {
        synchronized(buf) {
            buf.add(line)
            while (buf.size > 400) buf.removeAt(0)
        }
        // 落盘改成常开缓冲流：原来每写一行都要打开、写入、关闭一次文件，
        // 测速阶段几百行日志就是几百次文件系统往返，和抓取线程抢 IO；
        // 超过 300 KB 时还要把整份日志读进内存再重写一遍，越跑越慢。
        try {
            writeLine(line)
        } catch (ignored: Throwable) {
        }
        for (s in sinks) s.onLog(line)
    }

    private var writer: java.io.BufferedWriter? = null
    private var unflushed = 0

    private fun writeLine(line: String) {
        val f = logFile ?: return
        var w = writer
        if (w == null) {
            f.parentFile?.mkdirs()
            w = java.io.BufferedWriter(java.io.OutputStreamWriter(java.io.FileOutputStream(f, true), Charsets.UTF_8), 8192)
            writer = w
        }
        val ts = SimpleDateFormat("HH:mm:ss", Locale.ROOT).format(Date())
        w.write(ts)
        w.write(" ")
        w.write(line)
        w.newLine()
        unflushed++
        if (unflushed >= 8) {
            w.flush()
            unflushed = 0
        }
        // 滚动：先落盘拿到真实长度，关掉句柄后再重写，避免同一个文件两头开句柄
        if (unflushed == 0 && f.length() > 300_000L) {
            closeWriter()
            val keep = f.readLines().takeLast(600)
            f.writeText(keep.joinToString("\n") + "\n")
        }
    }

    @Synchronized
    private fun closeWriter() {
        try {
            writer?.flush()
            writer?.close()
        } catch (ignored: Throwable) {
        }
        writer = null
        unflushed = 0
    }

    /** 进程退出前把没刷的部分写完，免得最后几行日志丢在缓冲区里。 */
    fun flushLog() {
        closeWriter()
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
        flushLog()
        for (s in sinks) s.onDone(ok)
    }
}
