package com.airport.seller

import android.app.Activity
import android.app.Dialog
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.Editable
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.Window
import android.view.WindowManager
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale

/**
 * AirPort 商家版 —— iOS 视觉语言
 * 会话：接收买家付款/咨询，回消息、下发激活码（只发纯码）。
 * 记账：客户端激活成功会回报一条 use，收到即自动记 9.9，可按日/周/月/年查看。
 * 导航：顶栏固定（导航条 + 大标题），底部原生风格标签栏；聊天页为固定输入条。
 */
class SellerActivity : Activity() {

    // ---- iOS 系统色 ----
    private val BGC = 0xFFF2F2F7.toInt()      // systemGroupedBackground
    private val CARD = 0xFFFFFFFF.toInt()     // secondarySystemGroupedBackground
    private val LINE = 0x1F3C3C43            // separator（约 12% 不透明）
    private val FILL = 0x14767680            // systemFill
    private val TXT = 0xFF000000.toInt()      // label
    private val SUB = 0xFF8E8E93.toInt()      // secondaryLabel
    private val GREY = 0xFFC7C7CC.toInt()     // chevron / tertiary
    private val BLUE = 0xFF007AFF.toInt()     // systemBlue
    private val GREEN = 0xFF34C759.toInt()    // systemGreen
    private val RED = 0xFFFF3B30.toInt()      // systemRed
    private val ORANGE = 0xFFFF9500.toInt()   // systemOrange
    private val PRICE = 9.9

    private lateinit var ui: Handler
    private lateinit var bar: FrameLayout
    private lateinit var tabWrap: FrameLayout
    private lateinit var tabbar: LinearLayout
    private lateinit var composer: FrameLayout
    private lateinit var chatInput: EditText
    private lateinit var sc: ScrollView
    private lateinit var content: LinearLayout

    private var page = "list"          // list / chat / ledger / me
    private var current: String? = null
    private var period = "day"
    private var pick = -1
    private var online = true
    private var draft = ""

    private val msgs = ArrayList<SMsg>()
    private val ledger = ArrayList<LItem>()
    private var since: Long = 0L
    private val readMark = HashMap<String, Long>()
    private var polling = false
    private var started = false

    private val prefs by lazy { getSharedPreferences("seller", Context.MODE_PRIVATE) }

    private val sbh by lazy {
        val id = resources.getIdentifier("status_bar_height", "dimen", "android")
        if (id > 0) resources.getDimensionPixelSize(id) else dp(24f)
    }

    private val navh by lazy {
        val id = resources.getIdentifier("navigation_bar_height", "dimen", "android")
        if (id > 0) resources.getDimensionPixelSize(id) else 0
    }

    data class SMsg(
        val id: String, val time: Long, val kind: String,
        val device: String, val text: String, val model: String, val from: String
    )

    data class LItem(
        val id: String, val time: Long, val dev: String,
        val code: String, val amt: Double, val src: String
    )

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        ui = Handler(Looper.getMainLooper())
        window.statusBarColor = BGC
        window.navigationBarColor = CARD
        try {
            var f = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
            if (Build.VERSION.SDK_INT >= 26) f = f or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR
            window.decorView.systemUiVisibility = f
        } catch (ignored: Throwable) {
        }
        load()
        buildShell()
        askNotif()
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    override fun onResume() { super.onResume(); started = true; poll() }
    override fun onPause() { super.onPause(); started = false }

    // ================= 存储 =================

    private fun load() {
        msgs.clear(); ledger.clear()
        since = prefs.getLong("since", 0L)
        try {
            val arr = JSONArray(prefs.getString("msgs", "[]"))
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                msgs.add(SMsg(o.optString("id"), o.optLong("t"), o.optString("k"),
                    o.optString("d"), o.optString("m"), o.optString("n"), o.optString("f")))
            }
        } catch (e: Exception) {}
        try {
            val r = JSONObject(prefs.getString("read", "{}"))
            r.keys().forEach { k -> readMark[k] = r.optLong(k) }
        } catch (e: Exception) {}
        try {
            val arr = JSONArray(prefs.getString("ledger", "[]"))
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                ledger.add(LItem(o.optString("id"), o.optLong("t"), o.optString("d"),
                    o.optString("c"), o.optDouble("a", PRICE), o.optString("s", "auto")))
            }
        } catch (e: Exception) {}
        ledger.sortByDescending { it.time }
    }

    private fun save() {
        val arr = JSONArray()
        for (m in msgs) arr.put(JSONObject().put("id", m.id).put("t", m.time).put("k", m.kind)
            .put("d", m.device).put("m", m.text).put("n", m.model).put("f", m.from))
        val r = JSONObject()
        readMark.forEach { (k, v) -> r.put(k, v) }
        val lg = JSONArray()
        for (x in ledger) lg.put(JSONObject().put("id", x.id).put("t", x.time).put("d", x.dev)
            .put("c", x.code).put("a", x.amt).put("s", x.src))
        prefs.edit().putString("msgs", arr.toString()).putString("read", r.toString())
            .putString("ledger", lg.toString()).putLong("since", since).apply()
    }

    // ================= 轮询 =================

    private fun poll() {
        if (polling) return
        polling = true
        Thread {
            val (list, last) = Wire.fetchBuyerBox(since)
            ui.post {
                polling = false
                online = true
                var fresh = 0
                var used = 0
                for (m in list) {
                    if (msgs.any { it.id == m.id }) continue
                    msgs.add(SMsg(m.id, m.time, m.kind, m.device, m.text, m.model, "buyer"))
                    fresh++
                    if (m.kind == Wire.KIND_USE) {
                        if (recordUse(m.device, m.text, m.time)) used++
                    }
                    if (current != m.device) {
                        notify(SMsg(m.id, m.time, m.kind, m.device, m.text, m.model, "buyer"))
                    }
                }
                if (last > since) since = last
                if (fresh > 0) save()
                if (used > 0) toast("已自动记账 ¥" + money(PRICE * used))
                if (fresh > 0) render() else paintBar()
                if (started) ui.postDelayed({ poll() }, 6000)
            }
        }.start()
    }

    private fun notify(m: SMsg) {
        try {
            val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            val ch = "seller"
            if (Build.VERSION.SDK_INT >= 26) {
                if (nm.getNotificationChannel(ch) == null) {
                    val c = NotificationChannel(ch, "订单与咨询", NotificationManager.IMPORTANCE_HIGH)
                    c.enableVibration(true)
                    nm.createNotificationChannel(c)
                }
            }
            val it = Intent(this, SellerActivity::class.java)
            it.putExtra("open", m.device)
            val pi = PendingIntent.getActivity(this, m.device.hashCode(), it,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
            val title = when (m.kind) {
                Wire.KIND_PAY -> "💰 收到付款通知 · " + m.device
                Wire.KIND_USE -> "✅ 会员已开通 · " + m.device + " · 已记账"
                else -> "新消息 · " + m.device
            }
            val body = if (m.text.isEmpty()) m.model else m.text
            val n: Notification = if (Build.VERSION.SDK_INT >= 26) {
                Notification.Builder(this, ch).setSmallIcon(android.R.drawable.stat_notify_chat)
                    .setContentTitle(title).setContentText(body)
                    .setStyle(Notification.BigTextStyle().bigText(body))
                    .setAutoCancel(true).setContentIntent(pi).build()
            } else {
                @Suppress("DEPRECATION")
                Notification.Builder(this).setSmallIcon(android.R.drawable.stat_notify_chat)
                    .setContentTitle(title).setContentText(body)
                    .setAutoCancel(true).setContentIntent(pi).build()
            }
            nm.notify(m.device.hashCode(), n)
        } catch (e: Exception) {}
    }

    private fun askNotif() {
        if (Build.VERSION.SDK_INT >= 33) {
            if (checkSelfPermission("android.permission.POST_NOTIFICATIONS") != PackageManager.PERMISSION_GRANTED) {
                requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 9001)
            }
        }
    }

    // ================= 记账 =================

    private fun recordUse(dev: String, code: String, time: Long): Boolean {
        val key = dev.uppercase() + "|" + code.trim()
        if (ledger.any { it.dev.uppercase() + "|" + it.code.trim() == key }) return false
        ledger.add(0, LItem("L" + time, time, dev.uppercase(), code.trim(), PRICE, "auto"))
        save()
        return true
    }

    private fun recordManual(dev: String, amt: Double) {
        val t = System.currentTimeMillis()
        ledger.add(0, LItem("M$t", t, dev.uppercase(), "", amt, "manual"))
        save()
    }

    private fun sumOf(list: List<LItem>): Double = list.sumOf { it.amt }
    private fun money(v: Double): String {
        val s = String.format(Locale.ROOT, "%.2f", v)
        return when {
            s.endsWith(".00") -> s.substring(0, s.length - 3)
            s.endsWith("0") -> s.substring(0, s.length - 1)
            else -> s
        }
    }

    private fun shift(t: Long, mode: String, n: Int): Long {
        val c = Calendar.getInstance()
        c.timeInMillis = t
        when (mode) {
            "day" -> c.add(Calendar.DAY_OF_MONTH, n)
            "week" -> c.add(Calendar.DAY_OF_MONTH, 7 * n)
            "month" -> c.add(Calendar.MONTH, n)
            else -> c.add(Calendar.YEAR, n)
        }
        return c.timeInMillis
    }

    private fun startOf(t: Long, mode: String): Long {
        val c = Calendar.getInstance()
        c.timeInMillis = t
        c.set(Calendar.HOUR_OF_DAY, 0); c.set(Calendar.MINUTE, 0)
        c.set(Calendar.SECOND, 0); c.set(Calendar.MILLISECOND, 0)
        when (mode) {
            "week" -> {
                val dow = c.get(Calendar.DAY_OF_WEEK)
                c.add(Calendar.DAY_OF_MONTH, -((dow + 5) % 7))
            }
            "month" -> c.set(Calendar.DAY_OF_MONTH, 1)
            "year" -> { c.set(Calendar.DAY_OF_MONTH, 1); c.set(Calendar.MONTH, 0) }
        }
        return c.timeInMillis
    }

    private fun periodCount(mode: String): Int = when (mode) {
        "day" -> 14
        "week" -> 8
        "month" -> 12
        else -> 5
    }

    private fun bucketLabel(start: Long, mode: String): String {
        val c = Calendar.getInstance()
        c.timeInMillis = start
        return when (mode) {
            "day" -> if (startOf(System.currentTimeMillis(), "day") == start) "今天"
                     else "${c.get(Calendar.MONTH) + 1}/${c.get(Calendar.DAY_OF_MONTH)}"
            "week" -> "${c.get(Calendar.MONTH) + 1}/${c.get(Calendar.DAY_OF_MONTH)}"
            "month" -> "${c.get(Calendar.MONTH) + 1}月"
            else -> "${c.get(Calendar.YEAR)}"
        }
    }

    private fun buckets(mode: String): List<Long> {
        val n = periodCount(mode)
        val out = ArrayList<Long>()
        var s = startOf(System.currentTimeMillis(), mode)
        for (i in 0 until n) { out.add(0, s); s = startOf(shift(s, mode, -1), mode) }
        return out
    }

    // ================= 基础绘制 =================

    private fun dp(v: Float): Int = (v * resources.displayMetrics.density + 0.5f).toInt()

    private fun tv(text: String, size: Int, color: Int, bold: Boolean = false): TextView {
        val t = TextView(this)
        t.text = text
        t.setTextSize(size.toFloat())
        t.setTextColor(color)
        if (bold) t.setTypeface(null, Typeface.BOLD)
        t.includeFontPadding = false
        return t
    }

    private fun bg(color: Int, radius: Float): GradientDrawable {
        val g = GradientDrawable()
        g.setColor(color)
        g.cornerRadius = dp(radius).toFloat()
        return g
    }

    private fun bgStroke(color: Int, radius: Float, stroke: Int, w: Float): GradientDrawable {
        val g = bg(color, radius)
        g.setStroke(dp(w), stroke)
        return g
    }

    /** 白色分组卡片（iOS insetGrouped） */
    private fun card(): LinearLayout {
        val c = LinearLayout(this)
        c.orientation = LinearLayout.VERTICAL
        c.background = bg(CARD, 12f)
        return c
    }

    /** 卡片内分隔线，左侧留缩进 */
    private fun sepRow(inset: Float): View {
        val holder = LinearLayout(this)
        holder.orientation = LinearLayout.HORIZONTAL
        val pad = View(this)
        holder.addView(pad, LinearLayout.LayoutParams(dp(inset), 1))
        val v = View(this)
        v.setBackgroundColor(LINE)
        holder.addView(v, LinearLayout.LayoutParams(0, 1, 1f))
        return holder
    }

    private fun chevron(): TextView {
        val c = tv("›", 20, GREY, true)
        c.gravity = Gravity.CENTER_VERTICAL
        c.setPadding(dp(4f), 0, 0, 0)
        return c
    }

    private fun sectionHeader(text: String) {
        val t = tv(text, 12, SUB)
        t.setPadding(dp(6f), dp(18f), dp(6f), dp(7f))
        content.addView(t)
    }

    private fun gap(h: Float) {
        val v = View(this)
        content.addView(v, LinearLayout.LayoutParams(1, dp(h)))
    }

    /** iOS 主色调按钮 */
    private fun primary(text: String): TextView {
        val b = tv(text, 17, Color.WHITE, true)
        b.gravity = Gravity.CENTER
        b.background = bg(BLUE, 12f)
        b.isClickable = true
        return b
    }

    /** iOS 浅色按钮（tinted） */
    private fun tinted(text: String, fg: Int, bgColor: Int): TextView {
        val b = tv(text, 15, fg, true)
        b.gravity = Gravity.CENTER
        b.background = bg(bgColor, 10f)
        b.isClickable = true
        b.setPadding(dp(12f), dp(9f), dp(12f), dp(9f))
        return b
    }

    // ================= 骨架 =================

    private fun buildShell() {
        val frame = FrameLayout(this)
        frame.setBackgroundColor(BGC)

        sc = ScrollView(this)
        sc.isFillViewport = true
        sc.isVerticalScrollBarEnabled = false
        sc.setBackgroundColor(BGC)
        content = LinearLayout(this)
        content.orientation = LinearLayout.VERTICAL
        content.setPadding(dp(16f), dp(2f), dp(16f), dp(28f))
        sc.addView(content)
        frame.addView(sc, FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))

        bar = FrameLayout(this)
        bar.setBackgroundColor(BGC)
        bar.setPadding(0, sbh, 0, 0)
        frame.addView(bar, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, sbh + dp(44f)))

        // 底部标签栏
        tabWrap = FrameLayout(this)
        tabWrap.setBackgroundColor(CARD)
        val tl = View(this)
        tl.setBackgroundColor(LINE)
        tabWrap.addView(tl, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1))
        tabbar = LinearLayout(this)
        tabbar.orientation = LinearLayout.HORIZONTAL
        tabbar.setPadding(0, 1, 0, navh)
        tabbar.background = bg(CARD, 0f)
        tabWrap.addView(tabbar, FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        val tlp = FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(49f) + 1 + navh)
        tlp.gravity = Gravity.BOTTOM
        frame.addView(tabWrap, tlp)

        // 聊天输入条
        composer = FrameLayout(this)
        composer.setBackgroundColor(CARD)
        val cl = View(this)
        cl.setBackgroundColor(LINE)
        composer.addView(cl, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1))
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(dp(12f), dp(8f), dp(12f), dp(8f))
        chatInput = EditText(this)
        chatInput.hint = "回复内容…"
        chatInput.setTextSize(15f)
        chatInput.setTextColor(TXT)
        chatInput.setHintTextColor(SUB)
        chatInput.background = bg(FILL, 18f)
        chatInput.setPadding(dp(14f), dp(9f), dp(14f), dp(9f))
        chatInput.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES
        chatInput.maxLines = 4
        chatInput.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(s: Editable?) { draft = s?.toString() ?: "" }
        })
        row.addView(chatInput, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val send = tv("↑", 18, Color.WHITE, true)
        send.gravity = Gravity.CENTER
        send.background = bg(BLUE, 17f)
        send.isClickable = true
        send.setOnClickListener { sendChat() }
        val slp = LinearLayout.LayoutParams(dp(34f), dp(34f))
        slp.leftMargin = dp(8f)
        row.addView(send, slp)
        val rlp = FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        rlp.topMargin = 1
        composer.addView(row, rlp)
        val clp = FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(56f) + 1 + navh)
        clp.gravity = Gravity.BOTTOM
        frame.addView(composer, clp)

        setContentView(frame)
        render()
        val open = intent?.getStringExtra("open")
        if (!open.isNullOrEmpty()) { current = open; page = "chat"; render() }
    }

    private fun render() {
        buildBar()
        content.removeAllViews()
        when (page) {
            "chat" -> current?.let { renderChat(it) }
            "ledger" -> renderLedger()
            "me" -> renderMe()
            else -> renderList()
        }
        val chatMode = page == "chat"
        composer.visibility = if (chatMode) View.VISIBLE else View.GONE
        tabWrap.visibility = if (chatMode) View.GONE else View.VISIBLE
        val lp = sc.layoutParams as FrameLayout.LayoutParams
        lp.topMargin = sbh + dp(44f)
        lp.bottomMargin = if (chatMode) dp(56f) + 1 + navh else dp(49f) + 1 + navh
        sc.layoutParams = lp
        buildTabs()
        if (chatMode) sc.post { sc.fullScroll(View.FOCUS_DOWN) } else sc.post { sc.scrollTo(0, 0) }
    }

    private fun paintBar() { buildBar() }

    private fun buildBar() {
        bar.removeAllViews()
        val title = when (page) {
            "chat" -> current ?: ""
            "ledger" -> "记账"
            "me" -> "我的"
            else -> ""
        }
        if (title.isNotEmpty()) {
            val t = tv(title, 17, TXT, true)
            t.gravity = Gravity.CENTER
            bar.addView(t, FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        }

        if (page != "list") {
            val back = tv("‹ " + when (page) {
                "chat" -> "会话"
                "ledger" -> "记账"
                else -> "我的"
            }, 17, BLUE)
            back.gravity = Gravity.CENTER_VERTICAL
            back.setPadding(dp(4f), 0, dp(8f), 0)
            back.isClickable = true
            back.setOnClickListener {
                page = "list"
                current = null
                render()
            }
            val lp = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.MATCH_PARENT)
            lp.leftMargin = dp(8f)
            bar.addView(back, lp)
        }

        val right = LinearLayout(this)
        right.orientation = LinearLayout.HORIZONTAL
        right.gravity = Gravity.CENTER_VERTICAL
        val rlp = FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.MATCH_PARENT)
        rlp.gravity = Gravity.END or Gravity.CENTER_VERTICAL
        rlp.rightMargin = dp(12f)
        if (page == "list") {
            val dot = tv("●", 8, if (online) GREEN else RED)
            dot.setPadding(0, 0, dp(4f), 0)
            right.addView(dot)
            val sync = tv("同步", 15, BLUE)
            sync.setPadding(dp(6f), dp(8f), dp(2f), dp(8f))
            sync.isClickable = true
            sync.setOnClickListener {
                sync.text = "同步中"
                Thread { ui.post { poll() } }.start()
                ui.postDelayed({ buildBar() }, 1200)
            }
            right.addView(sync)
        } else if (page == "chat") {
            val cp = tv("复制", 15, BLUE)
            cp.setPadding(dp(8f), dp(8f), dp(2f), dp(8f))
            cp.isClickable = true
            cp.setOnClickListener {
                current?.let {
                    val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                    cm.setPrimaryClip(ClipData.newPlainText("device", it))
                    toast("设备码已复制")
                }
            }
            right.addView(cp)
        } else if (page == "ledger") {
            val add = tv("＋", 24, BLUE)
            add.setPadding(dp(8f), 0, dp(2f), dp(4f))
            add.isClickable = true
            add.setOnClickListener { manualDialog("") }
            right.addView(add)
        }
        bar.addView(right, rlp)
    }

    private fun buildTabs() {
        tabbar.removeAllViews()
        val un = msgs.count { it.from == "buyer" && it.time > (readMark[it.device] ?: 0L) }
        val items = listOf(
            Triple("list", 0, "会话"),
            Triple("ledger", 1, "记账"),
            Triple("me", 2, "我的")
        )
        for ((key, icon, label) in items) {
            val on = (page == key) || (page == "chat" && key == "list")
            val col = LinearLayout(this)
            col.orientation = LinearLayout.VERTICAL
            col.gravity = Gravity.CENTER
            val ico = Ico(icon)
            ico.solid = on
            ico.tint = if (on) BLUE else SUB
            val ilp = LinearLayout.LayoutParams(dp(26f), dp(24f))
            col.addView(ico, ilp)
            val l = tv(label, 10, if (on) BLUE else SUB)
            l.gravity = Gravity.CENTER
            l.setPadding(0, dp(2f), 0, 0)
            col.addView(l)
            if (key == "list" && un > 0) {
                val badge = tv(if (un > 9) "9+" else un.toString(), 9, Color.WHITE, true)
                badge.gravity = Gravity.CENTER
                badge.background = bg(RED, 8f)
                badge.setPadding(dp(4f), dp(1f), dp(4f), dp(1f))
                val blp = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, dp(16f))
                blp.gravity = Gravity.CENTER_HORIZONTAL
                col.addView(badge, blp)
            }
            col.isClickable = true
            col.setOnClickListener { page = key; current = null; render() }
            tabbar.addView(col, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f))
        }
    }

    // ================= 工作台 =================

    private fun devices(): List<String> {
        val set = LinkedHashSet<String>()
        msgs.sortedByDescending { it.time }.forEach { set.add(it.device) }
        return set.toList()
    }

    private fun threadOf(dev: String) = msgs.filter { it.device == dev }.sortedBy { it.time }

    private fun renderList() {
        val big = tv("工作台", 32, TXT, true)
        big.setPadding(dp(2f), dp(2f), 0, 0)
        content.addView(big)
        val sub = tv(
            if (online) "${devices().size} 位客户 · ${msgs.size} 条消息"
            else "连接中断，点右上「同步」重试", 13, if (online) SUB else RED)
        sub.setPadding(dp(2f), dp(4f), 0, dp(4f))
        content.addView(sub)

        // 收入总览
        val moneyCard = card()
        moneyCard.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
        moneyCard.addView(tv("累计收入", 13, SUB))
        val total = tv("¥" + money(totalSum()), 34, TXT, true)
        total.setPadding(0, dp(2f), 0, dp(10f))
        moneyCard.addView(total)
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        var first = true
        fun cell(k: String, v: String) {
            if (!first) {
                val d = View(this)
                d.setBackgroundColor(LINE)
                val dlp = LinearLayout.LayoutParams(1, dp(26f))
                dlp.gravity = Gravity.CENTER_VERTICAL
                row.addView(d, dlp)
            }
            first = false
            val c = LinearLayout(this)
            c.orientation = LinearLayout.VERTICAL
            c.gravity = Gravity.CENTER
            c.addView(tv(k, 12, SUB).also { it.gravity = Gravity.CENTER })
            c.addView(tv(v, 16, TXT, true).also {
                it.gravity = Gravity.CENTER
                it.setPadding(0, dp(2f), 0, 0)
            })
            row.addView(c, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
        cell("今日", "¥" + money(todaySum()))
        cell("本月", "¥" + money(monthSum()))
        cell("成交", ledger.size.toString() + " 笔")
        moneyCard.addView(row)
        moneyCard.isClickable = true
        moneyCard.setOnClickListener { page = "ledger"; render() }
        content.addView(moneyCard)

        val devs = devices()
        val pending = devs.count { d ->
            val l = threadOf(d)
            l.any { it.kind == Wire.KIND_PAY } && l.none { it.kind == Wire.KIND_CODE && it.from == "seller" }
        }
        if (pending > 0) {
            val b = tv("💳  $pending 位客户已付款，点进去发激活码", 14, ORANGE)
            b.background = bg(0x14FF9500, 12f)
            b.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
            val holder = FrameLayout(this)
            holder.addView(b, FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
            val hp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            hp.topMargin = dp(12f)
            content.addView(holder, hp)
        }

        sectionHeader("会话")
        if (devs.isEmpty()) {
            val empty = card()
            empty.setPadding(dp(16f), dp(28f), dp(16f), dp(28f))
            val e = tv("还没有客户消息", 15, TXT, true)
            e.gravity = Gravity.CENTER
            empty.addView(e)
            val e2 = tv("客户在 App「升级会员」里点「我已付款 · 通知作者」后，这里会出现会话。", 13, SUB)
            e2.gravity = Gravity.CENTER
            e2.setPadding(dp(8f), dp(6f), dp(8f), 0)
            empty.addView(e2)
            content.addView(empty)
            return
        }

        val listCard = card()
        devs.forEachIndexed { idx, d ->
            val list = threadOf(d)
            val last = list.last()
            val un = list.count { it.from == "buyer" && it.time > (readMark[d] ?: 0L) }
            val paid = list.any { it.kind == Wire.KIND_PAY }
            val coded = list.any { it.kind == Wire.KIND_CODE && it.from == "seller" }
            val used = list.any { it.kind == Wire.KIND_USE }

            val r = LinearLayout(this)
            r.orientation = LinearLayout.HORIZONTAL
            r.gravity = Gravity.CENTER_VERTICAL
            r.setPadding(dp(14f), dp(11f), dp(12f), dp(11f))

            // 头像：设备码首字
            val av = tv(d.take(1), 17, BLUE, true)
            av.gravity = Gravity.CENTER
            av.background = bg(0x14007AFF, 20f)
            r.addView(av, LinearLayout.LayoutParams(dp(40f), dp(40f)))

            val mid = LinearLayout(this)
            mid.orientation = LinearLayout.VERTICAL
            val nameRow = LinearLayout(this)
            nameRow.orientation = LinearLayout.HORIZONTAL
            nameRow.gravity = Gravity.CENTER_VERTICAL
            nameRow.addView(tv(d, 16, TXT, true))
            val tagText = when {
                used -> "已激活"
                coded -> "已发码"
                paid -> "待发码"
                else -> "咨询中"
            }
            val tag = tv(tagText, 11, when {
                used || coded -> GREEN
                paid -> ORANGE
                else -> SUB
            }, true)
            tag.setPadding(dp(6f), dp(2f), 0, 0)
            nameRow.addView(tag)
            mid.addView(nameRow)

            val model = list.lastOrNull { it.model.isNotEmpty() && it.from == "buyer" }?.model ?: ""
            val prevText = when {
                last.kind == Wire.KIND_USE -> "会员已开通，已记 ¥9.9"
                last.text.isEmpty() -> model.ifEmpty { "（无内容）" }
                last.kind == Wire.KIND_PAY -> last.text
                else -> last.text
            }
            val prev = tv((if (last.from == "seller") "我：" else "") + prevText, 13, SUB)
            prev.maxLines = 1
            prev.setPadding(0, dp(3f), 0, 0)
            mid.addView(prev)

            val mlp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            mlp.leftMargin = dp(11f)
            r.addView(mid, mlp)

            val rightCol = LinearLayout(this)
            rightCol.orientation = LinearLayout.VERTICAL
            rightCol.gravity = Gravity.END
            val t = tv(fmt(last.time), 12, SUB)
            t.gravity = Gravity.END
            rightCol.addView(t)
            if (un > 0) {
                val badge = tv(un.toString(), 10, Color.WHITE, true)
                badge.gravity = Gravity.CENTER
                badge.background = bg(BLUE, 9f)
                val blp = LinearLayout.LayoutParams(dp(18f), dp(18f))
                blp.gravity = Gravity.END
                blp.topMargin = dp(5f)
                rightCol.addView(badge, blp)
            }
            r.addView(rightCol)
            r.addView(chevron())

            r.isClickable = true
            r.setOnClickListener { current = d; page = "chat"; draft = ""; render() }
            listCard.addView(r)
            if (idx != devs.size - 1) listCard.addView(sepRow(65f))
        }
        content.addView(listCard)

        val foot = tv("AirPort 商家助手 · 9.9 元终身会员", 11, SUB)
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(22f), 0, 0)
        content.addView(foot)
    }

    // ================= 会话 =================

    private fun renderChat(dev: String) {
        readMark[dev] = System.currentTimeMillis()
        save()

        val list = threadOf(dev)
        val model = list.lastOrNull { it.model.isNotEmpty() && it.from == "buyer" }?.model ?: ""

        // 快捷操作条
        val chips = HorizontalScrollView(this)
        chips.isHorizontalScrollBarEnabled = false
        val chipRow = LinearLayout(this)
        chipRow.orientation = LinearLayout.HORIZONTAL
        chipRow.setPadding(0, dp(10f), 0, dp(2f))
        fun chip(text: String, fg: Int, bgc: Int, onClick: () -> Unit) {
            val c = tinted(text, fg, bgc)
            val lp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            lp.rightMargin = dp(8f)
            chipRow.addView(c, lp)
            c.setOnClickListener { onClick() }
        }
        chip("发送激活码", BLUE, 0x14007AFF) { confirmSendCode(dev) }
        chip("记一笔 ¥9.9", TXT, 0x11606070) {
            recordManual(dev, PRICE)
            toast("已记入账单 ¥9.9")
            render()
        }
        chip("常用语", TXT, 0x11606070) { quickReplies(dev) }
        chip("撤销会员", RED, 0x14FF3B30) { revokeDialog(dev) }
        chips.addView(chipRow)
        content.addView(chips)

        if (model.isNotEmpty()) {
            val m = tv(model, 12, SUB)
            m.gravity = Gravity.CENTER
            m.setPadding(0, dp(8f), 0, dp(2f))
            content.addView(m)
        }

        if (list.isEmpty()) {
            val e = tv("暂无消息", 13, SUB)
            e.gravity = Gravity.CENTER
            e.setPadding(0, dp(30f), 0, 0)
            content.addView(e)
        } else {
            var lastFrom = ""
            var lastDay = ""
            for (m in list) {
                val day = SimpleDateFormat("MM-dd", Locale.ROOT).format(Date(m.time))
                if (day != lastDay) {
                    val d = tv(dayLabel(m.time), 12, SUB)
                    d.gravity = Gravity.CENTER
                    d.setPadding(0, dp(12f), 0, dp(4f))
                    content.addView(d)
                    lastDay = day
                    lastFrom = ""
                }
                content.addView(bubble(m, lastFrom == m.from))
                lastFrom = m.from
            }
        }
    }

    private fun dayLabel(ms: Long): String {
        val today = startOf(System.currentTimeMillis(), "day")
        val d = startOf(ms, "day")
        return when {
            d == today -> "今天"
            d == startOf(shift(today, "day", -1), "day") -> "昨天"
            else -> SimpleDateFormat("M月d日", Locale.ROOT).format(Date(ms))
        }
    }

    private fun bubble(m: SMsg, continued: Boolean): View {
        val mine = m.from == "seller"
        val holder = LinearLayout(this)
        holder.orientation = LinearLayout.VERTICAL
        holder.gravity = if (mine) Gravity.END else Gravity.START

        val label = when (m.kind) {
            Wire.KIND_PAY -> "付款通知"
            Wire.KIND_CODE -> "激活码"
            Wire.KIND_USE -> "会员已开通 · 自动记账 ¥9.9"
            Wire.KIND_REVOKE -> "撤销会员"
            Wire.KIND_RESTORE -> "恢复开通"
            else -> ""
        }

        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = when {
            mine -> bg(BLUE, 18f)
            m.kind == Wire.KIND_CODE -> bg(CARD, 18f)
            else -> bg(0xFFE9E9EB.toInt(), 18f)
        }
        box.setPadding(dp(13f), dp(9f), dp(13f), dp(9f))

        if (label.isNotEmpty()) {
            val lc = when {
                mine -> 0xCCFFFFFF.toInt()
                m.kind == Wire.KIND_REVOKE -> RED
                m.kind == Wire.KIND_PAY -> ORANGE
                m.kind == Wire.KIND_USE -> BLUE
                else -> BLUE
            }
            val l = tv(label, 11, lc, true)
            l.setPadding(0, 0, 0, dp(3f))
            box.addView(l)
        }

        val bodyText = if (m.text.isEmpty()) "（" + m.model + "）" else m.text
        val body = tv(bodyText, if (m.kind == Wire.KIND_CODE) 16 else 15,
            if (mine) Color.WHITE else TXT)
        if (m.kind == Wire.KIND_CODE) body.setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
        body.setLineSpacing(dp(2f).toFloat(), 1f)
        box.addView(body)

        val time = tv(fmt(m.time), 10, if (mine) 0x99FFFFFF.toInt() else SUB)
        time.setPadding(0, dp(4f), 0, 0)
        time.gravity = Gravity.END
        box.addView(time)

        if (m.kind == Wire.KIND_CODE) {
            box.isClickable = true
            box.setOnClickListener {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("code", m.text))
                toast("激活码已复制")
            }
        }

        val lp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        lp.topMargin = if (continued) dp(3f) else dp(7f)
        lp.leftMargin = if (mine) dp(48f) else 0
        lp.rightMargin = if (mine) 0 else dp(48f)
        holder.addView(box, lp)
        return holder
    }

    private fun sendChat() {
        val dev = current ?: return
        val text = chatInput.text.toString().trim()
        if (text.isEmpty()) return
        chatInput.setText("")
        draft = ""
        push(dev, Wire.KIND_CHAT, text)
    }

    private fun confirmSendCode(dev: String) {
        val code = Pay.makeCode(dev)
        iosAlert("发送激活码", "$dev\n\n$code\n\n只发送这串纯码，客户粘贴进 App 会自动识别并激活。请确认已收到 9.9 元。",
            listOf(
                Triple("取消", false) {},
                Triple("发送", false) { push(dev, Wire.KIND_CODE, code) }
            ))
    }

    private fun revokeDialog(dev: String) {
        iosAlert("撤销 $dev 的会员", "撤销后对方 App 联网即掉会员，重新输入同一激活码也会被拒绝。",
            listOf(
                Triple("取消", false) {},
                Triple("确认撤销", true) {
                    push(dev, Wire.KIND_REVOKE, "作者已撤销本机的终身会员授权。如需恢复，请在会话里联系作者重新开通。")
                }
            ))
    }

    private fun quickReplies(dev: String) {
        val items = listOf(
            "请把「会员」页显示的设备码发我，我按设备码生成激活码。",
            "已收到付款，激活码已发你。在 App「会员」页点「已有激活码 · 去激活」，直接粘贴即可，会自动识别并激活。",
            "9.9 元是终身会员，一次买断，后续版本免费升级。",
            "激活码对设备码一对一，换机需要重新购买。"
        )
        iosSheet("常用语", items) { i -> push(dev, Wire.KIND_CHAT, items[i]) }
    }

    private fun push(dev: String, kind: String, text: String) {
        val m = SMsg("s" + System.currentTimeMillis(), System.currentTimeMillis(), kind, dev, text, "", "seller")
        msgs.add(m)
        save()
        render()
        Thread {
            val ok = Wire.sendToBuyer(dev, kind, text)
            ui.post { if (!ok) toast("发送失败，检查网络") }
        }.start()
    }

    // ================= 记账 =================

    private fun todaySum(): Double {
        val s = startOf(System.currentTimeMillis(), "day")
        return sumOf(ledger.filter { it.time >= s })
    }
    private fun monthSum(): Double {
        val s = startOf(System.currentTimeMillis(), "month")
        return sumOf(ledger.filter { it.time >= s })
    }
    private fun totalSum(): Double = sumOf(ledger)

    private fun renderLedger() {
        val list = buckets(period)
        if (pick < 0 || pick >= list.size) pick = list.size - 1
        val curStart = list[pick]
        val curEnd = if (pick + 1 < list.size) list[pick + 1] else Long.MAX_VALUE
        val inCur = ledger.filter { it.time >= curStart && it.time < curEnd }.sortedByDescending { it.time }
        val sums = list.map { s ->
            val e = if (list.indexOf(s) + 1 < list.size) list[list.indexOf(s) + 1] else Long.MAX_VALUE
            sumOf(ledger.filter { it.time >= s && it.time < e })
        }
        val peak = maxOf(0.01, sums.maxOrNull() ?: 0.0)

        val big = tv("记账", 32, TXT, true)
        big.setPadding(dp(2f), dp(2f), 0, 0)
        content.addView(big)
        val sub = tv("客户激活成功自动记 ¥9.9 · 共 ${ledger.size} 笔", 13, SUB)
        sub.setPadding(dp(2f), dp(4f), 0, dp(2f))
        content.addView(sub)

        // iOS 分段控件
        val segHolder = FrameLayout(this)
        val seg = LinearLayout(this)
        seg.orientation = LinearLayout.HORIZONTAL
        seg.background = bg(0x0F767680, 9f)
        seg.setPadding(dp(2f), dp(2f), dp(2f), dp(2f))
        for ((k, label) in listOf("day" to "日", "week" to "周", "month" to "月", "year" to "年")) {
            val b = tv(label, 13, if (period == k) TXT else TXT, period == k)
            b.gravity = Gravity.CENTER
            b.setPadding(0, dp(6f), 0, dp(6f))
            if (period == k) b.background = bgStroke(CARD, 7f, 0x12000000, 0.5f)
            b.isClickable = true
            b.setOnClickListener { period = k; pick = periodCount(k) - 1; render() }
            seg.addView(b, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
        segHolder.addView(seg)
        val shp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        shp.topMargin = dp(12f)
        content.addView(segHolder, shp)

        // 本期汇总
        val box = card()
        box.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
        box.addView(tv(bucketLabel(curStart, period) + if (pick == list.size - 1) " · 本期" else "", 13, SUB))
        val amt = tv("¥" + money(sumOf(inCur)), 34, TXT, true)
        amt.setPadding(0, dp(2f), 0, dp(10f))
        box.addView(amt)
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        var first = true
        fun cell(k: String, v: String) {
            if (!first) {
                val d = View(this)
                d.setBackgroundColor(LINE)
                val dlp = LinearLayout.LayoutParams(1, dp(26f))
                dlp.gravity = Gravity.CENTER_VERTICAL
                row.addView(d, dlp)
            }
            first = false
            val c = LinearLayout(this)
            c.orientation = LinearLayout.VERTICAL
            c.gravity = Gravity.CENTER
            c.addView(tv(k, 12, SUB).also { it.gravity = Gravity.CENTER })
            c.addView(tv(v, 16, TXT, true).also {
                it.gravity = Gravity.CENTER
                it.setPadding(0, dp(2f), 0, 0)
            })
            row.addView(c, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
        cell("笔数", inCur.size.toString())
        cell("客单价", "¥" + money(if (inCur.isEmpty()) 0.0 else sumOf(inCur) / inCur.size))
        cell("累计", "¥" + money(totalSum()))
        box.addView(row)
        val bp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        bp.topMargin = dp(12f)
        content.addView(box, bp)

        // 趋势
        sectionHeader("趋势")
        val chart = card()
        chart.setPadding(dp(14f), dp(6f), dp(14f), dp(6f))
        for (i in list.indices.reversed()) {
            val s = list[i]
            val rowL = LinearLayout(this)
            rowL.orientation = LinearLayout.HORIZONTAL
            rowL.gravity = Gravity.CENTER_VERTICAL
            rowL.setPadding(0, dp(7f), 0, dp(7f))
            val lab = tv(bucketLabel(s, period), 12, if (i == pick) TXT else SUB, i == pick)
            rowL.addView(lab, LinearLayout.LayoutParams(dp(52f), ViewGroup.LayoutParams.WRAP_CONTENT))
            val track = LinearLayout(this)
            track.orientation = LinearLayout.HORIZONTAL
            track.weightSum = 100f
            track.background = bg(0x0F767680, 3f)
            val w = (sums[i] / peak * 100).toFloat().coerceIn(0f, 100f)
            if (w > 0f) {
                val fill = View(this)
                fill.background = bg(if (i == pick) BLUE else 0x66007AFF, 3f)
                track.addView(fill, LinearLayout.LayoutParams(0, dp(6f), w))
            }
            if (w < 100f) {
                val rest = View(this)
                track.addView(rest, LinearLayout.LayoutParams(0, dp(6f), 100f - w))
            }
            val tlp2 = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            tlp2.leftMargin = dp(8f)
            rowL.addView(track, tlp2)
            val v = tv("¥" + money(sums[i]), 12, if (i == pick) BLUE else SUB, i == pick)
            v.gravity = Gravity.END
            val vlp = LinearLayout.LayoutParams(dp(64f), ViewGroup.LayoutParams.WRAP_CONTENT)
            vlp.leftMargin = dp(8f)
            rowL.addView(v, vlp)
            rowL.isClickable = true
            rowL.setOnClickListener { pick = i; render() }
            chart.addView(rowL)
            if (i != list.indices.first()) chart.addView(sepRow(52f))
        }
        content.addView(chart)

        // 明细
        sectionHeader("明细")
        val det = card()
        if (inCur.isEmpty()) {
            val e = tv("本期还没有收入", 14, SUB)
            e.gravity = Gravity.CENTER
            e.setPadding(0, dp(26f), 0, dp(26f))
            det.addView(e)
        } else {
            inCur.forEachIndexed { idx, x ->
                val r = LinearLayout(this)
                r.orientation = LinearLayout.HORIZONTAL
                r.gravity = Gravity.CENTER_VERTICAL
                r.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
                val badge = tv(if (x.src == "auto") "✓" else "✎", 13,
                    if (x.src == "auto") GREEN else BLUE, true)
                badge.gravity = Gravity.CENTER
                badge.background = bg(if (x.src == "auto") 0x1434C759 else 0x14007AFF, 16f)
                r.addView(badge, LinearLayout.LayoutParams(dp(32f), dp(32f)))
                val col = LinearLayout(this)
                col.orientation = LinearLayout.VERTICAL
                col.addView(tv(x.dev, 15, TXT, true))
                col.addView(tv(fmtFull(x.time) + " · " + if (x.src == "auto") "激活自动记账" else "手动补记", 12, SUB))
                val clp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                clp.leftMargin = dp(10f)
                r.addView(col, clp)
                r.addView(tv("+¥" + money(x.amt), 16, TXT, true))
                det.addView(r)
                if (idx != inCur.size - 1) det.addView(sepRow(56f))
            }
        }
        content.addView(det)

        val foot = tv("账单只保存在本机，卸载 App 会一起清掉", 11, SUB)
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(20f), 0, 0)
        content.addView(foot)
    }

    // ================= 我的 =================

    private fun renderMe() {
        val big = tv("我的", 32, TXT, true)
        big.setPadding(dp(2f), dp(2f), 0, 0)
        content.addView(big)
        val sub = tv("${ledger.size} 笔账单 · ${msgs.map { it.device }.distinct().size} 位客户", 13, SUB)
        sub.setPadding(dp(2f), dp(4f), 0, 0)
        content.addView(sub)

        fun group(title: String, rows: List<Triple<String, String, (() -> Unit)?>>) {
            sectionHeader(title)
            val c = card()
            rows.forEachIndexed { i, (name, value, onClick) ->
                val r = LinearLayout(this)
                r.orientation = LinearLayout.HORIZONTAL
                r.gravity = Gravity.CENTER_VERTICAL
                r.setPadding(dp(14f), dp(0f), dp(12f), dp(0f))
                r.minimumHeight = dp(46f)
                r.addView(tv(name, 16, TXT), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                r.addView(tv(value, 15, SUB))
                if (onClick != null) {
                    r.addView(chevron())
                    r.isClickable = true
                    r.setOnClickListener { onClick() }
                }
                c.addView(r, LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
                if (i != rows.size - 1) c.addView(sepRow(14f))
            }
            content.addView(c)
        }

        group("操作", listOf(
            Triple("手动记一笔", "补录", { manualDialog("") }),
            Triple("立即同步", "刷新", {
                Thread { ui.post { poll() } }.start()
                toast("正在同步…")
            }),
            Triple("已读全部", "清理未读", {
                for (d in devices()) readMark[d] = System.currentTimeMillis()
                save(); render(); toast("未读已清理")
            })
        ))

        group("关于", listOf(
            Triple("版本", "1.3.0", null),
            Triple("会员价格", "¥9.9 / 终身", null),
            Triple("通道状态", if (online) "在线" else "离线", null)
        ))

        val tip = tv("客户在 App 里激活成功的一刻，会自动回报一条 use 消息，本机收到即记一笔 9.9 元。旧版客户端不会回报，可用「手动记一笔」补录。",
            12, SUB)
        tip.setPadding(dp(6f), dp(14f), dp(6f), 0)
        tip.setLineSpacing(dp(2f).toFloat(), 1f)
        content.addView(tip)

        val foot = tv("AirPort 商家助手", 11, GREY)
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(22f), 0, 0)
        content.addView(foot)
    }

    private fun manualDialog(dev: String) {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.setPadding(dp(16f), dp(6f), dp(16f), dp(6f))

        val devIn = fieldEdit("设备码，如 P5UQVSVH", dev)
        box.addView(devIn)
        val amtIn = fieldEdit("金额", PRICE.toString())
        amtIn.inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
        box.addView(amtIn)

        iosCustom("手动记一笔", box, listOf(
            Triple("取消", false) {},
            Triple("记入账单", false) {
                val d = devIn.text.toString().trim().uppercase()
                val a = amtIn.text.toString().trim().toDoubleOrNull() ?: PRICE
                if (d.length < 4) { toast("请输入设备码"); return@Triple }
                if (a <= 0) { toast("金额不对"); return@Triple }
                recordManual(d, a)
                toast("已记入账单 ¥" + money(a))
                render()
            }
        ))
    }

    private fun fieldEdit(hint: String, value: String): EditText {
        val e = EditText(this)
        e.hint = hint
        e.setText(value)
        e.setTextSize(15f)
        e.setTextColor(TXT)
        e.setHintTextColor(SUB)
        e.background = bg(FILL, 10f)
        e.setPadding(dp(12f), dp(10f), dp(12f), dp(10f))
        val lp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        lp.topMargin = dp(8f)
        e.layoutParams = lp
        return e
    }

    // ================= iOS 风格弹窗 =================

    private fun iosAlert(title: String, msg: String, actions: List<Triple<String, Boolean, () -> Unit>>) {
        val dlg = Dialog(this)
        dlg.requestWindowFeature(Window.FEATURE_NO_TITLE)
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.background = bg(CARD, 14f)
        val pad = dp(18f)
        val t = tv(title, 17, TXT, true)
        t.gravity = Gravity.CENTER
        t.setPadding(pad, dp(19f), pad, 0)
        card.addView(t)
        if (msg.isNotEmpty()) {
            val m = tv(msg, 13, TXT)
            m.gravity = Gravity.CENTER
            m.setLineSpacing(dp(2f).toFloat(), 1f)
            m.setPadding(pad, dp(8f), pad, dp(19f))
            card.addView(m)
        } else {
            val sp = View(this)
            card.addView(sp, LinearLayout.LayoutParams(1, dp(19f)))
        }
        actions.forEachIndexed { i, a ->
            card.addView(sepRow(0f))
            val b = tv(a.first, 17, if (a.second) RED else BLUE, a.second)
            b.gravity = Gravity.CENTER
            b.setPadding(pad, dp(14f), pad, dp(14f))
            b.isClickable = true
            b.setOnClickListener { dlg.dismiss(); a.third() }
            card.addView(b)
        }
        dlg.setContentView(card)
        dlg.window?.setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
        dlg.show()
        dlg.window?.setLayout(dp(276f), ViewGroup.LayoutParams.WRAP_CONTENT)
    }

    private fun iosCustom(title: String, body: View,
                          actions: List<Triple<String, Boolean, () -> Unit>>) {
        val dlg = Dialog(this)
        dlg.requestWindowFeature(Window.FEATURE_NO_TITLE)
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.background = bg(CARD, 14f)
        val pad = dp(18f)
        val t = tv(title, 17, TXT, true)
        t.gravity = Gravity.CENTER
        t.setPadding(pad, dp(19f), pad, dp(4f))
        card.addView(t)
        card.addView(body)
        actions.forEachIndexed { i, a ->
            card.addView(sepRow(0f))
            val b = tv(a.first, 17, if (a.second) RED else BLUE, a.second)
            b.gravity = Gravity.CENTER
            b.setPadding(pad, dp(14f), pad, dp(14f))
            b.isClickable = true
            b.setOnClickListener { dlg.dismiss(); a.third() }
            card.addView(b)
        }
        dlg.setContentView(card)
        dlg.window?.setBackgroundDrawable(ColorDrawable(Color.TRANSPARENT))
        dlg.show()
        dlg.window?.setLayout(dp(300f), ViewGroup.LayoutParams.WRAP_CONTENT)
    }

    private fun iosSheet(title: String, items: List<String>, onPick: (Int) -> Unit) {
        val dlg = Dialog(this)
        dlg.requestWindowFeature(Window.FEATURE_NO_TITLE)
        val wrap = LinearLayout(this)
        wrap.orientation = LinearLayout.VERTICAL
        wrap.setPadding(dp(10f), dp(10f), dp(10f), dp(14f))

        if (title.isNotEmpty()) {
            val head = tv(title, 13, SUB)
            head.gravity = Gravity.CENTER
            head.setPadding(dp(10f), dp(4f), dp(10f), dp(8f))
            wrap.addView(head)
        }
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.background = bg(CARD, 14f)
        items.forEachIndexed { i, s ->
            val row = tv(s, 15, BLUE)
            row.setPadding(dp(16f), dp(15f), dp(16f), dp(15f))
            row.isClickable = true
            row.setOnClickListener { dlg.dismiss(); onPick(i) }
            card.addView(row)
            if (i != items.size - 1) card.addView(sepRow(0f))
        }
        wrap.addView(card)

        val cancel = tv("取消", 17, BLUE, true)
        cancel.gravity = Gravity.CENTER
        cancel.setPadding(0, dp(15f), 0, dp(15f))
        cancel.background = bg(CARD, 14f)
        cancel.isClickable = true
        cancel.setOnClickListener { dlg.dismiss() }
        val clp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        clp.topMargin = dp(8f)
        wrap.addView(cancel, clp)

        dlg.setContentView(wrap)
        dlg.window?.setBackgroundDrawable(ColorDrawable(0x66000000))
        dlg.show()
        dlg.window?.setGravity(Gravity.BOTTOM)
        dlg.window?.setLayout(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
    }

    // ================= 图标 =================

    private inner class Ico(private val kind: Int) : View(this@SellerActivity) {
        private val p = Paint(Paint.ANTI_ALIAS_FLAG)
        var solid = false
        var tint: Int = SUB
            set(v) {
                field = v
                invalidate()
            }

        override fun onDraw(canvas: Canvas) {
            val w = width.toFloat()
            val h = height.toFloat()
            val cx = w / 2f
            val cy = h / 2f + dp(1f)
            val s = minOf(w, h) * 0.66f
            p.color = tint
            p.strokeWidth = dp(1.6f).toFloat()
            p.strokeCap = Paint.Cap.ROUND
            p.strokeJoin = Paint.Join.ROUND
            p.style = if (solid) Paint.Style.FILL else Paint.Style.STROKE
            when (kind) {
                0 -> {
                    val r = RectF(cx - s * 0.52f, cy - s * 0.48f, cx + s * 0.52f, cy + s * 0.34f)
                    canvas.drawRoundRect(r, s * 0.30f, s * 0.30f, p)
                    val tail = Path()
                    tail.moveTo(cx - s * 0.18f, r.bottom - s * 0.02f)
                    tail.lineTo(cx - s * 0.20f, r.bottom + s * 0.24f)
                    tail.lineTo(cx + s * 0.10f, r.bottom - s * 0.02f)
                    canvas.drawPath(tail, p)
                }
                1 -> {
                    val bw = s * 0.19f
                    val gap = s * 0.15f
                    val base = cy + s * 0.42f
                    for (i in 0..2) {
                        val hh = s * (0.34f + 0.26f * i)
                        val x = cx - s * 0.44f + i * (bw + gap)
                        canvas.drawRoundRect(RectF(x, base - hh, x + bw, base), bw / 2f, bw / 2f, p)
                    }
                }
                else -> {
                    canvas.drawCircle(cx, cy - s * 0.22f, s * 0.21f, p)
                    val r2 = RectF(cx - s * 0.34f, cy + s * 0.04f, cx + s * 0.34f, cy + s * 0.64f)
                    canvas.drawArc(r2, 180f, 180f, false, p)
                }
            }
        }
    }

    // ================= 工具 =================

    private fun fmt(ms: Long): String {
        if (ms <= 0) return ""
        val now = System.currentTimeMillis()
        val f = if (now - ms < 86400000L) "HH:mm" else "MM-dd HH:mm"
        return SimpleDateFormat(f, Locale.ROOT).format(Date(ms))
    }

    private fun fmtFull(ms: Long): String =
        SimpleDateFormat("MM-dd HH:mm", Locale.ROOT).format(Date(ms))

    private fun toast(s: String) {
        android.widget.Toast.makeText(this, s, android.widget.Toast.LENGTH_SHORT).show()
    }
}
