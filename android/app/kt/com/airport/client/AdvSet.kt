package com.airport.client

import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.graphics.drawable.GradientDrawable
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/**
 * 设置页「高级设置」：对齐电脑端的节点筛选 / 启动与更新 / 内核选项 / 日志与诊断。
 * 每一项都是改完即时写入 Prefs，下一次抓取或下一次建连直接生效，不需要再点保存。
 */
object AdvSet {

    private fun dp(c: Context, v: Float): Int = (v * c.resources.displayMetrics.density + 0.5f).toInt()

    private fun txt(c: Context): Int = if (Theme.dark) 0xFFF2F4F8.toInt() else 0xFF101822.toInt()
    private fun sub(c: Context): Int = if (Theme.dark) 0xFF7C8798.toInt() else 0xFF6B7787.toInt()
    private fun cardColor(c: Context): Int = if (Theme.dark) 0xFF151A22.toInt() else 0xFFFFFFFF.toInt()
    private fun card2(c: Context): Int = if (Theme.dark) 0xFF1B212B.toInt() else 0xFFE9EEF5.toInt()
    private fun accent(): Int = 0xFF2F7BFF.toInt()
    private fun green(): Int = 0xFF34C759.toInt()

    /** 统一走 Liquid Glass：卡片是玻璃面、灰底是内嵌、语义色是彩色玻璃 */
    private fun bg(color: Int, radius: Float, c: Context): android.graphics.drawable.Drawable {
        val a = (color ushr 24) and 0xFF
        val kind = when {
            color == cardColor(c) -> 0
            color == card2(c) -> 1
            a < 255 -> 0
            else -> 2
        }
        val tint = if (kind == 0) android.graphics.Color.TRANSPARENT else color
        return GlassFactory.panel(c, tint, kind, radius)
    }

    private fun label(c: Context, s: String, size: Float, color: Int, bold: Boolean = false): TextView {
        val t = TextView(c)
        t.text = s
        // 与主界面同一套阶梯：小于 12.5 的说明字抬到 12.5，其余抬 1sp（设置子页字太小看不清）
        t.textSize = when {
            size <= 11.5f -> 12.5f
            size >= 18f -> size
            else -> size + 1f
        }
        t.setTextColor(color)
        t.includeFontPadding = false
        if (bold) t.setTypeface(null, 1)
        return t
    }

    private fun chip(c: Context, s: String): TextView {
        val t = label(c, s, 12f, txt(c))
        t.gravity = Gravity.CENTER
        t.background = bg(card2(c), 10f, c)
        t.setPadding(dp(c, 10f), dp(c, 6f), dp(c, 10f), dp(c, 6f))
        return t
    }

    /** 一行：左边标题 + 说明，右边控件，最右「默认」 */
    private fun row(c: Context, title: String, hint: String, control: View, def: (() -> Unit)? = null): View {
        val v = LinearLayout(c)
        v.orientation = LinearLayout.HORIZONTAL
        v.gravity = Gravity.CENTER_VERTICAL
        v.setPadding(0, dp(c, 9f), 0, dp(c, 9f))

        val left = LinearLayout(c)
        left.orientation = LinearLayout.VERTICAL
        left.addView(label(c, title, 14f, txt(c)))
        if (hint.isNotEmpty()) {
            val h = label(c, hint, 11f, sub(c))
            h.setPadding(0, dp(c, 3f), dp(c, 10f), 0)
            left.addView(h)
        }
        v.addView(left, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        v.addView(control)
        if (def != null) {
            val d = label(c, "默认", 11f, sub(c))
            d.gravity = Gravity.CENTER
            d.setPadding(dp(c, 9f), dp(c, 6f), 0, dp(c, 6f))
            d.isClickable = true
            d.setOnClickListener { def() }
            v.addView(d)
        }
        return v
    }

    private fun sw(c: Context, value: Boolean, onSet: (Boolean) -> Unit): View {
        val s = IosSwitch(c)
        s.checked = value
        s.onToggle = { v -> onSet(v) }
        return s
    }

    private fun divider(c: Context): View {
        val d = View(c)
        d.setBackgroundColor(if (Theme.dark) 0xFF232A35.toInt() else 0xFFEDF1F6.toInt())
        val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(c, 1f).coerceAtLeast(1))
        lp.topMargin = dp(c, 4f)
        d.layoutParams = lp
        return d
    }

    private fun section(c: Context, title: String, note: String): LinearLayout {
        val box = LinearLayout(c)
        box.orientation = LinearLayout.VERTICAL
        box.addView(label(c, title, 15f, txt(c), true))
        if (note.isNotEmpty()) {
            val n = label(c, note, 11f, sub(c))
            n.setPadding(0, dp(c, 3f), 0, dp(c, 6f))
            box.addView(n)
        }
        return box
    }

    private fun wrap(c: Context, inner: View): View {
        val box = LinearLayout(c)
        box.orientation = LinearLayout.VERTICAL
        box.background = bg(cardColor(c), 16f, c)
        val p = dp(c, 14f)
        box.setPadding(p, p, p, p)
        box.addView(inner)
        val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        lp.topMargin = dp(c, 10f)
        box.layoutParams = lp
        return box
    }

    // ---------------- 输入对话框 ----------------

    private fun numDialog(c: Context, title: String, cur: Int, min: Int, max: Int, unit: String, ok: (Int) -> Unit) {
        val e = EditText(c)
        e.inputType = InputType.TYPE_CLASS_NUMBER
        e.setText(cur.toString())
        e.setSelection(e.text.length)
        e.hint = if (unit.isEmpty()) "$min ~ $max" else "$min ~ $max $unit"
        e.setTextColor(txt(c))
        e.setTextSize(15f)
        val pad = dp(c, 20f)
        e.setPadding(pad, dp(c, 8f), pad, dp(c, 8f))
        val tip = label(c, "范围 $min ~ $max" + (if (unit.isEmpty()) "" else " $unit"), 11f, sub(c))
        tip.setPadding(pad, dp(c, 10f), pad, 0)
        val box = LinearLayout(c)
        box.orientation = LinearLayout.VERTICAL
        box.addView(e)
        box.addView(tip)
        AlertDialog.Builder(c)
            .setTitle(title)
            .setView(box)
            .setNegativeButton("取消", null)
            .setPositiveButton("确定") { _, _ ->
                val v = try {
                    e.text.toString().trim().toInt()
                } catch (t: Throwable) {
                    cur
                }
                ok(v.coerceIn(min, max))
            }
            .show()
    }

    private fun strDialog(c: Context, title: String, cur: String, hint: String, ok: (String) -> Unit) {
        val e = EditText(c)
        e.setText(cur)
        e.setSelection(e.text.length)
        e.hint = hint
        e.setTextColor(txt(c))
        e.setTextSize(14f)
        e.minLines = 2
        val pad = dp(c, 20f)
        e.setPadding(pad, dp(c, 8f), pad, dp(c, 8f))
        val tip = label(c, "留空表示不限制", 11f, sub(c))
        tip.setPadding(pad, dp(c, 10f), pad, 0)
        val box = LinearLayout(c)
        box.orientation = LinearLayout.VERTICAL
        box.addView(e)
        box.addView(tip)
        AlertDialog.Builder(c)
            .setTitle(title)
            .setView(box)
            .setNegativeButton("取消", null)
            .setPositiveButton("确定") { _, _ -> ok(e.text.toString().trim()) }
            .show()
    }

    private fun toast(c: Context, s: String) {
        Toast.makeText(c, s, Toast.LENGTH_SHORT).show()
    }

    private fun copy(c: Context, s: String) {
        val cm = c.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        cm.setPrimaryClip(ClipData.newPlainText("airport", s))
    }

    private fun downloadDir(c: Context): File {
        val d = c.getExternalFilesDir(android.os.Environment.DIRECTORY_DOWNLOADS) ?: File(c.filesDir, "out")
        if (!d.exists()) d.mkdirs()
        return d
    }

    // ---------------- 组装 ----------------

    /** only=-1 全部；0 节点筛选 1 启动与更新 2 内核选项 3 日志与诊断 4 内核状态 */
    fun build(act: MainActivity, only: Int = -1): View {
        val col = LinearLayout(act)
        col.orientation = LinearLayout.VERTICAL

        if (only < 0 || only == 0) {
        // 1 节点筛选
        val s1 = section(act, "节点筛选", "决定哪些节点能进入结果，改完下一次获取就按新口径跑")
        val speedChip = valueChip(act, Prefs.minSpeed(act).toString() + " KB/s") {
            numDialog(act, "速度达标线（KB/s）", Prefs.minSpeed(act), 20, 2000, "KB/s") { v ->
                Prefs.setMinSpeed(act, v)
                act.rebuildSettings()
            }
        }
        s1.addView(row(act, "速度达标线", "下载测速低于这条线的不收录", speedChip) {
            Prefs.setMinSpeed(act, 100)
            act.rebuildSettings()
        })
        s1.addView(row(act, "最大握手延迟", "超过这个握手耗时的节点直接丢掉", valueChip(act, if (Prefs.maxDelay(act) == 0) "不限" else Prefs.maxDelay(act).toString() + " ms") {
            numDialog(act, "最大握手延迟（ms，0 不限）", Prefs.maxDelay(act), 0, 5000, "ms") { v ->
                Prefs.setMaxDelay(act, v)
                act.rebuildSettings()
            }
        }, {
            Prefs.setMaxDelay(act, 0)
            act.rebuildSettings()
        }))
        s1.addView(row(act, "允许的协议", "空表示全部；例 ss,vmess,trojan", valueChip(act, if (Prefs.protocolAllow(act).isEmpty()) "全部" else Prefs.protocolAllow(act)) {
            strDialog(act, "允许的协议", Prefs.protocolAllow(act), "ss,vmess,trojan") { v ->
                Prefs.setProtocolAllow(act, v)
                act.rebuildSettings()
            }
        }, {
            Prefs.setProtocolAllow(act, "")
            act.rebuildSettings()
        }))
        s1.addView(row(act, "排除关键词 / 地区", "节点名或地区里带这些词的不收录，逗号分隔", valueChip(act, if (Prefs.excludeWords(act).isEmpty()) "无" else Prefs.excludeWords(act)) {
            strDialog(act, "排除关键词 / 地区", Prefs.excludeWords(act), "过期,试用,到期日") { v ->
                Prefs.setExcludeWords(act, v)
                act.rebuildSettings()
            }
        }, {
            Prefs.setExcludeWords(act, "")
            act.rebuildSettings()
        }))
        s1.addView(divider(act))
        s1.addView(row(act, "按实测自动调参", "开：阈值/连测次数按现有节点实测延迟自己算；关：用下面手填的值", sw(act, Prefs.autoTune(act)) { v ->
            Prefs.setAutoTune(act, v)
            act.rebuildSettings()
        }))
        s1.addView(row(act, "连续偏低次数", "连续几次检测不达标才切换，防抖动", valueChip(act, Prefs.switchStrikes(act).toString() + " 次") {
            numDialog(act, "连续偏低次数", Prefs.switchStrikes(act), 1, 9, "次") { v ->
                Prefs.setSwitchStrikes(act, v)
                act.rebuildSettings()
            }
        }, {
            Prefs.setSwitchStrikes(act, 2)
            act.rebuildSettings()
        }))
        s1.addView(row(act, "切换策略", "极速：延迟超标就换；稳态：彻底不通才换", modeChips(act), null))
        col.addView(wrap(act, s1))
        }

        if (only < 0 || only == 1) {
        // 2 启动与更新
        val s2 = section(act, "自动获取与更新", "省掉每次手动点获取和连接")
        s2.addView(row(act, "打开应用自动获取节点", "距上次获取超过设定间隔才触发，不会每开一次就刷", sw(act, Prefs.autoFetchOnOpen(act)) { v ->
            Prefs.setAutoFetchOnOpen(act, v)
            if (v) AutoUpdate.touch(act)
        }))
        s2.addView(divider(act))
        s2.addView(row(act, "打开应用自动连接代理", "节点为空时先获取，拿到节点再连", sw(act, Prefs.autoProxyOnOpen(act)) { v ->
            Prefs.setAutoProxyOnOpen(act, v)
        }))
        s2.addView(divider(act))
        s2.addView(row(act, "每 N 小时自动更新", "0 表示关闭；优先于每日整点", valueChip(act, if (Prefs.everyNHours(act) == 0) "关闭" else Prefs.everyNHours(act).toString() + " 小时") {
            numDialog(act, "每 N 小时自动更新（0 关闭）", Prefs.everyNHours(act), 0, 72, "小时") { v ->
                Prefs.setEveryNHours(act, v)
                act.rebuildSettings()
            }
        }, {
            Prefs.setEveryNHours(act, 0)
            act.rebuildSettings()
        }))
        s2.addView(row(act, "每天定时更新", "填整点小时数（0~23），-1 关闭", valueChip(act, if (Prefs.dailyHour(act) < 0) "关闭" else String.format(Locale.ROOT, "%02d:00", Prefs.dailyHour(act))) {
            numDialog(act, "每天定时更新（整点，-1 关闭）", Prefs.dailyHour(act), -1, 23, "点") { v ->
                Prefs.setDailyHour(act, v)
                act.rebuildSettings()
            }
        }, {
            Prefs.setDailyHour(act, -1)
            act.rebuildSettings()
        }))
        s2.addView(row(act, "触发条件", "自动更新只在应用运行或代理开启时检查，不做常驻闹钟，避免被杀后静默失效", space(act, 1f), null))
        col.addView(wrap(act, s2))
        }

        if (only < 0 || only == 2) {
        // 3 内核选项
        val s3 = section(act, "网络与代理", "IPv6、域名嗅探、DNS，改完下一次建立连接生效")
        s3.addView(row(act, "IPv6", "网络支持再开，部分节点开后会变慢", sw(act, Prefs.ipv6(act)) { v ->
            Prefs.setIpv6(act, v)
            Kernel.applyPrefs(act)
            if (AirportService.active) toast(act, "IPv6 已改，重连代理后生效")
        }))
        s3.addView(divider(act))
        s3.addView(row(act, "域名嗅探", "按域名分流更准，个别应用异常时可关", sw(act, Prefs.sniff(act)) { v ->
            Prefs.setSniff(act, v)
            Kernel.applyPrefs(act)
            if (AirportService.active) toast(act, "嗅探已改，重连代理后生效")
        }))
        s3.addView(divider(act))
        s3.addView(row(act, "自定义 DNS", "逗号分隔，留空用内置阿里/腾讯/谷歌", valueChip(act, if (Prefs.dnsList(act).isEmpty()) "内置" else Prefs.dnsList(act)) {
            strDialog(act, "自定义 DNS", Prefs.dnsList(act), "223.5.5.5,119.29.29.29") { v ->
                Prefs.setDnsList(act, v)
                Kernel.applyPrefs(act)
                act.rebuildSettings()
            }
        }, {
            Prefs.setDnsList(act, "")
            Kernel.applyPrefs(act)
            act.rebuildSettings()
        }))
        col.addView(wrap(act, s3))
        }

        if (only < 0 || only == 3) {
        // 4 日志与诊断
        val s4 = section(act, "日志与诊断", "出问题时导出诊断包给作者，比口头描述准")
        s4.addView(row(act, "日志详细程度", "精简只留关键行，详细逐节点", logChips(act), null))
        s4.addView(divider(act))
        val exportBtn = chip(act, "导出配置")
        exportBtn.setOnClickListener {
            try {
                val json = Prefs.dump(act)
                val f = File(downloadDir(act), "airport-config.json")
                f.writeText(json)
                copy(act, json)
                toast(act, "已保存到 " + f.absolutePath + "，并复制到剪贴板")
            } catch (t: Throwable) {
                toast(act, "导出失败：" + t.message)
            }
        }
        val importBtn = chip(act, "粘贴导入")
        importBtn.setOnClickListener {
            try {
                val cm = act.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                val s = cm.primaryClip?.getItemAt(0)?.coerceToText(act)?.toString() ?: ""
                if (!s.contains("{") || !s.contains("}")) {
                    toast(act, "剪贴板里没有配置内容")
                } else {
                    val n = Prefs.restore(act, s)
                    Kernel.applyPrefs(act)
                    toast(act, "已导入 $n 项设置，重连代理后全部生效")
                    act.rebuildSettings()
                }
            } catch (t: Throwable) {
                toast(act, "导入失败：" + (t.message ?: "内容格式不对"))
            }
        }
        val diagBtn = chip(act, "导出诊断包")
        diagBtn.setOnClickListener { exportDiag(act) }
        val toolRow = LinearLayout(act)
        toolRow.orientation = LinearLayout.HORIZONTAL
        toolRow.gravity = Gravity.CENTER_VERTICAL
        toolRow.addView(exportBtn)
        toolRow.addView(space(act, 8f))
        toolRow.addView(importBtn)
        toolRow.addView(space(act, 8f))
        toolRow.addView(diagBtn)
        s4.addView(toolRow)
        col.addView(wrap(act, s4))
        }

        if (only < 0 || only == 4) {
        // 5 内核状态
        val s5 = section(act, "内核状态", "排查“连不上”时看这里")
        s5.addView(kernelInfo(act))
        col.addView(wrap(act, s5))
        }
        return col
    }

    private fun space(c: Context, w: Float): View {
        val v = View(c)
        v.layoutParams = LinearLayout.LayoutParams(dp(c, w), dp(c, 1f))
        return v
    }

    /** 值胶囊：显示当前值，点开改 */
    private fun valueChip(c: Context, text: String, click: () -> Unit): TextView {
        val t = chip(c, if (text.length > 16) text.substring(0, 15) + "…" else text)
        t.setTextColor(accent())
        t.setOnClickListener { click() }
        return t
    }

    private fun modeChips(act: MainActivity): View {
        val box = LinearLayout(act)
        box.orientation = LinearLayout.HORIZONTAL
        val cur = Prefs.switchMode(act)
        for (p in listOf(Pair("fast", "极速"), Pair("failover", "稳态"))) {
            val on = cur == p.first
            val t = chip(act, p.second)
            if (on) {
                t.setTextColor(0xFFFFFFFF.toInt())
                t.background = bg(accent(), 10f, act)
            }
            t.setOnClickListener {
                Prefs.setSwitchMode(act, p.first)
                act.rebuildSettings()
            }
            box.addView(t)
            box.addView(space(act, 6f))
        }
        return box
    }

    private fun logChips(act: MainActivity): View {
        val box = LinearLayout(act)
        box.orientation = LinearLayout.HORIZONTAL
        val cur = Prefs.logLevel(act)
        val names = listOf("精简", "标准", "详细")
        for (i in names.indices) {
            val t = chip(act, names[i])
            if (i == cur) {
                t.setTextColor(0xFFFFFFFF.toInt())
                t.background = bg(accent(), 10f, act)
            }
            t.setOnClickListener {
                Prefs.setLogLevel(act, i)
                act.rebuildSettings()
            }
            box.addView(t)
            box.addView(space(act, 6f))
        }
        return box
    }

    private fun kernelInfo(act: MainActivity): View {
        val lines = ArrayList<String>()
        lines.add(if (AirportService.active) "状态　已连接 · " + AirportService.currentName else "状态　未连接")
        lines.add("混合端口　127.0.0.1:7891 · 控制口 9091")
        val nodes = Nodes.load(act)
        lines.add("节点　" + nodes.size + " 个" + (if (nodes.isEmpty()) "" else " · 最快 " + nodes.maxByOrNull { it.speed }?.name))
        val cfg = File(File(act.filesDir, "run"), "run.yaml")
        // 只报文件名和大小：完整沙盒路径太长，一行放不下会折成两行，看着乱
        lines.add("配置　" + (if (cfg.exists()) "run.yaml · " + cfg.length() + " 字节" else "尚未生成"))
        lines.add("可用源　" + Fetch.usableSources().size + " 个 · 体检 " + (if (Prefs.sourcesOkTime(act) > 0) SimpleDateFormat("MM-dd HH:mm", Locale.CHINA).format(Date(Prefs.sourcesOkTime(act))) else "未做"))
        val t = label(act, lines.joinToString("\n"), 11.5f, sub(act))
        t.setLineSpacing(dp(act, 4f).toFloat(), 1f)
        return t
    }

    private fun exportDiag(act: MainActivity) {
        Thread {
            var path = ""
            var err = ""
            try {
                val d = downloadDir(act)
                val name = "airport-diag-" + SimpleDateFormat("MMdd-HHmm", Locale.CHINA).format(Date()) + ".zip"
                val f = File(d, name)
                ZipOutputStream(f.outputStream().buffered()).use { z ->
                    fun put(entry: String, body: String) {
                        z.putNextEntry(ZipEntry(entry))
                        z.write(body.toByteArray())
                        z.closeEntry()
                    }
                    put("settings.json", Prefs.dump(act))
                    val nodes = Nodes.load(act)
                    put("nodes.txt", nodes.joinToString("\n") { it.name + " | " + it.country + " | " + it.delay + "ms | " + it.speed.toInt() + "KB/s" })
                    put("kernel.txt", "active=" + AirportService.active + " node=" + AirportService.currentName +
                            " sources=" + Fetch.usableSources().size + " minSpeed=" + Prefs.minSpeed(act) +
                            " maxDelay=" + Prefs.maxDelay(act) + " proto=" + Prefs.protocolAllow(act) +
                            " exclude=" + Prefs.excludeWords(act) + " mode=" + Prefs.switchMode(act) +
                            " strikes=" + Prefs.switchStrikes(act) + " dns=" + Prefs.dnsList(act) +
                            " sniff=" + Prefs.sniff(act) + " ipv6=" + Prefs.ipv6(act))
                    val cfg = File(File(act.filesDir, "run"), "run.yaml")
                    if (cfg.exists()) put("clash.yaml", cfg.readText())
                    put("device.txt", "model=" + android.os.Build.MODEL + " sdk=" + android.os.Build.VERSION.SDK_INT +
                            " ver=" + (try {
                        act.packageManager.getPackageInfo(act.packageName, 0).versionName
                    } catch (t: Throwable) {
                        ""
                    }))
                    val log = try {
                        val p = Runtime.getRuntime().exec(arrayOf("logcat", "-d", "-t", "400", "-s", "AirPort-Sources:V", "AirPort:V", "AndroidRuntime:E"))
                        p.inputStream.bufferedReader().readText()
                    } catch (t: Throwable) {
                        ""
                    }
                    if (log.isNotEmpty()) put("logcat.txt", log)
                }
                path = f.absolutePath
            } catch (t: Throwable) {
                err = t.message ?: "打包失败"
            }
            val p2 = path
            val e2 = err
            act.runOnUiThread {
                if (p2.isNotEmpty()) toast(act, "诊断包已保存：" + p2) else toast(act, "诊断包导出失败：" + e2)
            }
        }.apply { isDaemon = true }.start()
    }
}
