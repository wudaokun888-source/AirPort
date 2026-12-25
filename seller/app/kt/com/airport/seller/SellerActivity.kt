package com.airport.seller

import android.app.Activity
import android.app.AlertDialog
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.graphics.Typeface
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
import android.view.WindowManager
import android.widget.EditText
import android.widget.FrameLayout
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
 * AirPort 商家版
 * 会话：接收买家付款/咨询，回消息、下发激活码（只发纯码）。
 * 记账：客户端激活成功会回报一条 use，收到即自动记 9.9，可按日/周/月/年查看。
 * 导航：顶部栏固定，返回键永远在左上角不动；底部三个页签。
 */
class SellerActivity : Activity() {

    private val BGC = 0xFF0A0C10.toInt()
    private val CARD = 0xFF16181D.toInt()
    private val CARD2 = 0xFF23262D.toInt()
    private val LINE = 0xFF2C2F36.toInt()
    private val TXT = 0xFFF2F4F7.toInt()
    private val SUB = 0xFF8E8E93.toInt()
    private val ACC = 0xFF30D158.toInt()
    private val ACC_D = 0xFF0E3B22.toInt()
    private val BLUE = 0xFF0A84FF.toInt()
    private val WARN = 0xFFFF9F0A.toInt()
    private val RED = 0xFFFF453A.toInt()
    private val PRICE = 9.9

    private lateinit var ui: Handler
    private lateinit var bar: FrameLayout
    private lateinit var tabbar: LinearLayout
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

    /** 状态栏高度：顶栏必须让开，否则右上按钮会被状态栏图标压住 */
    private val sbh by lazy {
        val id = resources.getIdentifier("status_bar_height", "dimen", "android")
        if (id > 0) resources.getDimensionPixelSize(id) else dp(24f)
    }

    /** 底部导航条高度 */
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
        window.navigationBarColor = BGC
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

    // ================= UI 基础 =================

    private fun dp(v: Float): Int = (v * resources.displayMetrics.density + 0.5f).toInt()

    private fun tv(text: String, size: Int, color: Int, bold: Boolean = false): TextView {
        val t = TextView(this)
        t.text = text
        t.setTextSize(size.toFloat())
        t.setTextColor(color)
        if (bold) t.setTypeface(null, Typeface.BOLD)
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

    private fun button(text: String, bgColor: Int, fg: Int): TextView {
        val b = tv(text, 14, fg, true)
        b.gravity = Gravity.CENTER
        b.background = bg(bgColor, 12f)
        b.setPadding(dp(14f), dp(11f), dp(14f), dp(11f))
        b.isClickable = true
        return b
    }

    private fun gap(v: View, h: Float, bottom: Boolean = false): View {
        if (bottom) v.setPadding(0, 0, 0, dp(h)) else v.setPadding(0, dp(h), 0, 0)
        return v
    }

    private fun pill(text: String, bgColor: Int, fg: Int): TextView {
        val t = tv(text, 10, fg, true)
        t.background = bg(bgColor, 6f)
        t.setPadding(dp(6f), dp(2f), dp(6f), dp(2f))
        return t
    }

    private fun buildShell() {
        val frame = FrameLayout(this)
        frame.setBackgroundColor(BGC)

        sc = ScrollView(this)
        sc.isFillViewport = true
        sc.isVerticalScrollBarEnabled = false
        content = LinearLayout(this)
        content.orientation = LinearLayout.VERTICAL
        content.setPadding(dp(16f), dp(10f), dp(16f), dp(20f))
        sc.addView(content)
        frame.addView(sc, FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))

        bar = FrameLayout(this)
        bar.setBackgroundColor(BGC)
        bar.setPadding(0, sbh, 0, 0)
        frame.addView(bar, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, sbh + dp(56f)))

        // 顶栏底部细分割线
        val div = View(this)
        div.setBackgroundColor(LINE)
        val dlp = FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(0.6f))
        dlp.topMargin = sbh + dp(55.4f)
        frame.addView(div, dlp)

        tabbar = LinearLayout(this)
        tabbar.orientation = LinearLayout.HORIZONTAL
        tabbar.setBackgroundColor(0xFF0E1116.toInt())
        tabbar.setPadding(0, 0, 0, navh)
        val tlp = FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(58f) + navh)
        tlp.gravity = Gravity.BOTTOM
        frame.addView(tabbar, tlp)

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
        val lp = sc.layoutParams as FrameLayout.LayoutParams
        lp.topMargin = sbh + dp(57f)
        lp.bottomMargin = if (page == "chat") 0 else dp(58f) + navh
        sc.layoutParams = lp
        buildTabs()
        sc.post { sc.fullScroll(View.FOCUS_DOWN) }
        if (page != "chat") sc.post { sc.fullScroll(View.FOCUS_UP) }
    }

    private fun paintBar() { buildBar() }

    private fun buildBar() {
        bar.removeAllViews()
        val title = when (page) {
            "chat" -> current ?: ""
            "ledger" -> "记账"
            "me" -> "我的"
            else -> "商家助手"
        }
        val t = tv(title, 16, TXT, true)
        t.gravity = Gravity.CENTER
        bar.addView(t, FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))

        // 返回键：固定左上角，不随内容滚动
        if (page == "chat" || page == "ledger" || page == "me") {
            val back = tv("‹ 返回", 14, ACC, true)
            back.background = bgStroke(0x2230D158, 11f, 0x6630D158, 1f)
            back.setPadding(dp(11f), dp(7f), dp(12f), dp(7f))
            back.isClickable = true
            back.setOnClickListener {
                page = if (page == "chat") "list" else "list"
                current = null
                render()
            }
            val lp = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            lp.leftMargin = dp(12f)
            lp.topMargin = dp(9f)
            bar.addView(back, lp)
        }

        val right = FrameLayout(this)
        val rlp = FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        rlp.gravity = Gravity.END or Gravity.CENTER_VERTICAL
        rlp.rightMargin = dp(12f)
        if (page == "list") {
            val refresh = tv("⟳", 17, SUB, true)
            refresh.setPadding(dp(10f), dp(6f), dp(6f), dp(6f))
            refresh.isClickable = true
            refresh.setOnClickListener { refresh.text = "…"; Thread { ui.post { poll() } }.start() }
            right.addView(refresh)
            val st = tv(if (online) "●" else "●", 10, if (online) ACC else RED)
            st.setPadding(dp(4f), 0, dp(2f), 0)
            right.addView(st)
        } else if (page == "chat") {
            val cp = tv("复制", 12, SUB, true)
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
            val add = tv("＋", 20, ACC, true)
            add.setPadding(dp(10f), dp(2f), dp(4f), dp(6f))
            add.isClickable = true
            add.setOnClickListener { manualDialog("") }
            right.addView(add)
        }
        bar.addView(right, rlp)
    }

    private fun buildTabs() {
        tabbar.removeAllViews()
        tabbar.visibility = if (page == "chat") View.GONE else View.VISIBLE
        val un = msgs.count { it.from == "buyer" && it.time > (readMark[it.device] ?: 0L) }
        val items = listOf(
            Triple("list", "⊙", if (un > 0) "会话 $un" else "会话"),
            Triple("ledger", "¥", "记账"),
            Triple("me", "☰", "我的")
        )
        for ((key, icon, label) in items) {
            val col = LinearLayout(this)
            col.orientation = LinearLayout.VERTICAL
            col.gravity = Gravity.CENTER
            val on = (page == key) || (page == "chat" && key == "list")
            val i = tv(icon, 17, if (on) ACC else SUB, true)
            i.gravity = Gravity.CENTER
            val l = tv(label, 10, if (on) ACC else SUB, on)
            l.gravity = Gravity.CENTER
            col.addView(i)
            col.addView(l)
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
        val big = tv("工作台", 26, TXT, true)
        content.addView(big)
        val sub = tv(
            if (online) "通道在线 · " + devices().size + " 位客户 · " + msgs.size + " 条消息"
            else "连接中断，点右上 ⟳ 重试", 12, if (online) SUB else RED)
        sub.setPadding(0, dp(3f), 0, dp(14f))
        content.addView(sub)

        // 收入总览
        val moneyCard = LinearLayout(this)
        moneyCard.orientation = LinearLayout.VERTICAL
        moneyCard.background = bgStroke(0xFF10241A.toInt(), 20f, 0xFF1F4A33.toInt(), 1f)
        moneyCard.setPadding(dp(16f), dp(14f), dp(16f), dp(12f))
        moneyCard.addView(tv("累计收入", 11, 0xFF8FE0AB.toInt(), true))
        val total = tv("¥ " + money(totalSum()), 30, TXT, true)
        total.setPadding(0, dp(4f), 0, dp(10f))
        moneyCard.addView(total)
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        fun cell(k: String, v: String) {
            val c = LinearLayout(this)
            c.orientation = LinearLayout.VERTICAL
            c.gravity = Gravity.CENTER
            c.addView(tv(k, 10, SUB).also { it.gravity = Gravity.CENTER })
            c.addView(tv(v, 14, TXT, true).also { it.gravity = Gravity.CENTER })
            row.addView(c, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
        cell("今日", "¥" + money(todaySum()))
        cell("本月", "¥" + money(monthSum()))
        cell("成交", ledger.size.toString() + " 笔")
        moneyCard.addView(row)
        moneyCard.isClickable = true
        moneyCard.setOnClickListener { page = "ledger"; render() }
        content.addView(gap(moneyCard, 12f, true))

        val devs = devices()
        val pending = devs.count { d ->
            val l = threadOf(d)
            l.any { it.kind == Wire.KIND_PAY } && l.none { it.kind == Wire.KIND_CODE && it.from == "seller" }
        }
        if (pending > 0) {
            val b = tv("💳 $pending 位客户已付款，点进去发激活码", 12, Color.WHITE, true)
            b.background = bgStroke(0xFF3A2410.toInt(), 13f, WARN, 1f)
            b.setPadding(dp(13f), dp(11f), dp(13f), dp(11f))
            content.addView(gap(b, 12f, true))
        }

        if (devs.isEmpty()) {
            val e = tv("还没有客户消息\n客户在 App「升级会员」里点「我已付款 · 通知作者」后，这里会出现会话。",
                13, SUB)
            e.gravity = Gravity.CENTER
            e.setPadding(dp(10f), dp(50f), dp(10f), 0)
            content.addView(e)
            return
        }

        for (d in devs) {
            val list = threadOf(d)
            val last = list.last()
            val un = list.count { it.from == "buyer" && it.time > (readMark[d] ?: 0L) }
            val paid = list.any { it.kind == Wire.KIND_PAY }
            val coded = list.any { it.kind == Wire.KIND_CODE && it.from == "seller" }
            val used = list.any { it.kind == Wire.KIND_USE }

            val card = LinearLayout(this)
            card.orientation = LinearLayout.VERTICAL
            card.background = bgStroke(CARD, 17f, if (un > 0) 0xFF274434.toInt() else LINE, 1f)
            card.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))

            val top = LinearLayout(this)
            top.orientation = LinearLayout.HORIZONTAL
            top.gravity = Gravity.CENTER_VERTICAL
            top.addView(tv(d, 16, TXT, true))
            val tagText = when {
                used -> "已激活 · 已记账"
                coded -> "已发码"
                paid -> "已付款"
                else -> "未付款"
            }
            val tag = pill(tagText, when {
                used -> 0x3330D158
                coded -> 0x3330D158
                paid -> 0x33FF9F0A
                else -> 0x22FFFFFF
            }, when {
                used || coded -> ACC
                paid -> WARN
                else -> SUB
            })
            val tagLp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            tagLp.leftMargin = dp(7f)
            top.addView(tag, tagLp)
            val sp = View(this)
            top.addView(sp, LinearLayout.LayoutParams(0, 1, 1f))
            if (un > 0) {
                val b = pill("$un", ACC, 0xFF04220F.toInt())
                val blp = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
                blp.rightMargin = dp(6f)
                top.addView(b, blp)
            }
            top.addView(tv(fmt(last.time), 10, SUB))
            card.addView(top)

            val model = list.lastOrNull { it.model.isNotEmpty() && it.from == "buyer" }?.model ?: ""
            if (model.isNotEmpty()) {
                val mm = tv(model, 10, SUB)
                mm.setPadding(0, dp(3f), 0, 0)
                card.addView(mm)
            }
            val prevText = when {
                last.kind == Wire.KIND_USE -> "✅ 会员已开通，已记 ¥9.9"
                last.text.isEmpty() -> "（无内容）"
                last.kind == Wire.KIND_PAY -> "💰 " + last.text
                else -> last.text
            }
            val prev = tv((if (last.from == "seller") "我： " else "") + prevText, 12, SUB)
            prev.setPadding(0, dp(6f), 0, 0)
            prev.maxLines = 2
            card.addView(prev)

            card.isClickable = true
            card.setOnClickListener { current = d; page = "chat"; draft = ""; render() }
            content.addView(gap(card, 10f))
        }

        val foot = tv("AirPort 商家助手 · 9.9 元终身会员", 10, 0xFF4A5260.toInt())
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(14f), 0, 0)
        content.addView(foot)
    }

    // ================= 聊天 =================

    private fun renderChat(dev: String) {
        readMark[dev] = System.currentTimeMillis()
        save()

        val list = threadOf(dev)
        val model = list.lastOrNull { it.model.isNotEmpty() && it.from == "buyer" }?.model ?: ""
        if (model.isNotEmpty()) {
            val m = tv(model, 11, SUB)
            m.setPadding(dp(3f), 0, 0, dp(8f))
            content.addView(m)
        }

        for (m in list) content.addView(bubble(m))

        if (list.isEmpty()) {
            val e = tv("暂无消息", 12, SUB)
            e.setPadding(0, dp(20f), 0, 0)
            content.addView(e)
        }

        // 快捷动作
        val acts = LinearLayout(this)
        acts.orientation = LinearLayout.HORIZONTAL
        val pay = button("发送激活码", 0xFF15321F.toInt(), ACC)
        pay.textSize = 13f
        pay.setOnClickListener { confirmSendCode(dev) }
        acts.addView(pay, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val sp = View(this)
        acts.addView(sp, LinearLayout.LayoutParams(dp(8f), 1))
        val rec = button("记一笔 ¥9.9", CARD2, TXT)
        rec.textSize = 13f
        rec.setOnClickListener {
            recordManual(dev, PRICE)
            toast("已记入账单 ¥9.9")
            render()
        }
        acts.addView(rec, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        content.addView(gap(acts, 14f))

        val acts2 = LinearLayout(this)
        acts2.orientation = LinearLayout.HORIZONTAL
        val quick = button("常用语", CARD2, TXT)
        quick.textSize = 12f
        quick.setOnClickListener { quickReplies(dev) }
        acts2.addView(quick, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val sp2 = View(this)
        acts2.addView(sp2, LinearLayout.LayoutParams(dp(8f), 1))
        val rev = button("撤销会员", 0xFF33110F.toInt(), 0xFFFF9A9A.toInt())
        rev.textSize = 12f
        rev.setOnClickListener { revokeDialog(dev) }
        acts2.addView(rev, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        content.addView(gap(acts2, 8f))

        val e = EditText(this)
        e.hint = "回复内容…"
        e.setText(draft)
        e.setTextSize(14f)
        e.setTextColor(TXT)
        e.setHintTextColor(SUB)
        e.background = bg(CARD, 13f)
        e.setPadding(dp(13f), dp(11f), dp(13f), dp(11f))
        e.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
        e.minLines = 1
        e.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(s: Editable?) { draft = s?.toString() ?: "" }
        })
        content.addView(gap(e, 10f))

        val send = button("发送回复", ACC, 0xFF06210F.toInt())
        send.setOnClickListener {
            val text = e.text.toString().trim()
            if (text.isEmpty()) return@setOnClickListener
            e.setText("")
            draft = ""
            push(dev, Wire.KIND_CHAT, text)
        }
        content.addView(gap(send, 8f))

        val tip = tv("激活码只发纯码，客户粘贴进 App 会自动识别并激活；激活成功会自动记账。", 10, SUB)
        tip.setPadding(0, dp(10f), 0, 0)
        content.addView(tip)
    }

    private fun bubble(m: SMsg): View {
        val mine = m.from == "seller"
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = if (mine) Gravity.END else Gravity.START
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = when {
            m.kind == Wire.KIND_CODE -> bgStroke(0xFF15321F.toInt(), 15f, ACC, 1f)
            m.kind == Wire.KIND_USE -> bgStroke(0xFF0E2438.toInt(), 15f, BLUE, 1f)
            m.kind == Wire.KIND_REVOKE -> bgStroke(0xFF3A1512.toInt(), 15f, RED, 1f)
            mine -> bg(0xFF1B3A26.toInt(), 15f)
            else -> bg(CARD, 15f)
        }
        box.setPadding(dp(13f), dp(10f), dp(13f), dp(10f))

        val label = when (m.kind) {
            Wire.KIND_PAY -> "付款通知"
            Wire.KIND_CODE -> "激活码"
            Wire.KIND_USE -> "会员已开通 · 自动记账 ¥9.9"
            Wire.KIND_REVOKE -> "撤销会员"
            Wire.KIND_RESTORE -> "恢复开通"
            else -> ""
        }
        if (label.isNotEmpty()) {
            val color = when (m.kind) {
                Wire.KIND_PAY -> WARN
                Wire.KIND_USE -> BLUE
                Wire.KIND_REVOKE -> RED
                else -> ACC
            }
            box.addView(tv(label, 10, color, true))
        }
        val body = tv(m.text, if (m.kind == Wire.KIND_CODE) 15 else 13, TXT)
        if (m.kind == Wire.KIND_CODE) body.setTypeface(Typeface.MONOSPACE, Typeface.BOLD)
        body.setPadding(0, dp(3f), 0, 0)
        box.addView(body)
        val time = tv(fmt(m.time), 9, SUB)
        time.setPadding(0, dp(5f), 0, 0)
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
        lp.topMargin = dp(7f)
        lp.leftMargin = if (mine) dp(36f) else 0
        lp.rightMargin = if (mine) 0 else dp(36f)
        row.addView(box, lp)
        return row
    }

    private fun confirmSendCode(dev: String) {
        val code = Pay.makeCode(dev)
        AlertDialog.Builder(this)
            .setTitle("给 $dev 发激活码")
            .setMessage("激活码：$code\n\n只发送这串码，客户粘贴进 App 会自动识别并激活。\n确认已收到 9.9 元后再发。")
            .setPositiveButton("发送") { _, _ -> push(dev, Wire.KIND_CODE, code) }
            .setNegativeButton("取消", null)
            .show()
    }

    private fun revokeDialog(dev: String) {
        AlertDialog.Builder(this)
            .setTitle("撤销 $dev 的会员")
            .setMessage("撤销后对方 App 联网即掉会员，重新输入同一激活码也会被拒绝。")
            .setPositiveButton("确认撤销") { _, _ ->
                push(dev, Wire.KIND_REVOKE, "作者已撤销本机的终身会员授权。如需恢复，请在会话里联系作者重新开通。")
            }
            .setNegativeButton("取消", null)
            .show()
    }

    private fun quickReplies(dev: String) {
        val items = arrayOf(
            "请把「会员」页显示的设备码发我，我按设备码生成激活码。",
            "已收到付款，激活码已发你。在 App「会员」页点「已有激活码 · 去激活」，直接粘贴即可，会自动识别并激活。",
            "9.9 元是终身会员，一次买断，后续版本免费升级。",
            "激活码对设备码一对一，换机需要重新购买。"
        )
        AlertDialog.Builder(this)
            .setTitle("常用语")
            .setItems(items) { _, i -> push(dev, Wire.KIND_CHAT, items[i]) }
            .show()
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

    // ================= 记账页 =================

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

        val big = tv("记账", 26, TXT, true)
        content.addView(big)
        val sub = tv("客户激活成功自动记 ¥9.9 · 共 ${ledger.size} 笔", 12, SUB)
        sub.setPadding(0, dp(3f), 0, dp(12f))
        content.addView(sub)

        // 周期切换
        val seg = LinearLayout(this)
        seg.orientation = LinearLayout.HORIZONTAL
        seg.background = bgStroke(CARD, 11f, LINE, 1f)
        seg.setPadding(dp(3f), dp(3f), dp(3f), dp(3f))
        for ((k, label) in listOf("day" to "日", "week" to "周", "month" to "月", "year" to "年")) {
            val b = tv(label, 13, if (period == k) TXT else SUB, period == k)
            b.gravity = Gravity.CENTER
            b.setPadding(0, dp(8f), 0, dp(8f))
            if (period == k) b.background = bg(CARD2, 9f)
            b.isClickable = true
            b.setOnClickListener { period = k; pick = periodCount(k) - 1; render() }
            seg.addView(b, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
        content.addView(gap(seg, 12f, true))

        // 本期汇总
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bgStroke(0xFF10241A.toInt(), 20f, 0xFF1F4A33.toInt(), 1f)
        box.setPadding(dp(16f), dp(14f), dp(16f), dp(12f))
        box.addView(tv(bucketLabel(curStart, period) + if (pick == list.size - 1) "（本期）" else "", 11,
            0xFF8FE0AB.toInt(), true))
        val amt = tv("¥ " + money(sumOf(inCur)), 30, TXT, true)
        amt.setPadding(0, dp(4f), 0, dp(10f))
        box.addView(amt)
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        fun cell(k: String, v: String) {
            val c = LinearLayout(this)
            c.orientation = LinearLayout.VERTICAL
            c.gravity = Gravity.CENTER
            c.addView(tv(k, 10, SUB).also { it.gravity = Gravity.CENTER })
            c.addView(tv(v, 14, TXT, true).also { it.gravity = Gravity.CENTER })
            row.addView(c, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        }
        cell("笔数", inCur.size.toString())
        cell("客单价", "¥" + money(if (inCur.isEmpty()) 0.0 else sumOf(inCur) / inCur.size))
        cell("累计", "¥" + money(totalSum()))
        box.addView(row)
        content.addView(gap(box, 12f, true))

        // 趋势条
        val chart = LinearLayout(this)
        chart.orientation = LinearLayout.VERTICAL
        chart.background = bgStroke(CARD, 16f, LINE, 1f)
        chart.setPadding(dp(12f), dp(10f), dp(12f), dp(8f))
        for (i in list.indices.reversed()) {
            val s = list[i]
            val rowL = LinearLayout(this)
            rowL.orientation = LinearLayout.HORIZONTAL
            rowL.gravity = Gravity.CENTER_VERTICAL
            rowL.setPadding(0, dp(5f), 0, dp(5f))
            val lab = tv(bucketLabel(s, period), 10, if (i == pick) TXT else SUB, i == pick)
            rowL.addView(lab, LinearLayout.LayoutParams(dp(46f), ViewGroup.LayoutParams.WRAP_CONTENT))
            val track = LinearLayout(this)
            track.orientation = LinearLayout.HORIZONTAL
            track.weightSum = 100f
            val w = (sums[i] / peak * 100).toFloat().coerceIn(0f, 100f)
            val fill = View(this)
            fill.setBackgroundColor(if (i == pick) ACC else 0x6630D158)
            if (w > 0f) track.addView(fill, LinearLayout.LayoutParams(0, dp(7f), w))
            if (w < 100f) {
                val rest = View(this)
                track.addView(rest, LinearLayout.LayoutParams(0, dp(7f), 100f - w))
            }
            rowL.addView(track, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            val v = tv("¥" + money(sums[i]), 10, if (i == pick) ACC else SUB, i == pick)
            v.gravity = Gravity.END
            rowL.addView(v, LinearLayout.LayoutParams(dp(58f), ViewGroup.LayoutParams.WRAP_CONTENT))
            rowL.isClickable = true
            rowL.setOnClickListener { pick = i; render() }
            chart.addView(rowL)
        }
        content.addView(gap(chart, 12f, true))

        // 明细
        val det = LinearLayout(this)
        det.orientation = LinearLayout.VERTICAL
        det.background = bgStroke(CARD, 17f, LINE, 1f)
        det.setPadding(dp(14f), dp(4f), dp(14f), dp(4f))
        if (inCur.isEmpty()) {
            val e = tv("本期还没有收入", 12, SUB)
            e.gravity = Gravity.CENTER
            e.setPadding(0, dp(26f), 0, dp(26f))
            det.addView(e)
        } else {
            for (x in inCur) {
                val r = LinearLayout(this)
                r.orientation = LinearLayout.HORIZONTAL
                r.gravity = Gravity.CENTER_VERTICAL
                r.setPadding(0, dp(11f), 0, dp(11f))
                val badge = tv(if (x.src == "auto") "✓" else "✎", 12, ACC, true)
                badge.gravity = Gravity.CENTER
                badge.background = bg(0x1F30D158, 9f)
                r.addView(badge, LinearLayout.LayoutParams(dp(30f), dp(30f)))
                val col = LinearLayout(this)
                col.orientation = LinearLayout.VERTICAL
                col.addView(tv(x.dev, 14, TXT, true))
                col.addView(tv(fmtFull(x.time) + " · " + if (x.src == "auto") "激活自动记账" else "手动补记", 10, SUB))
                val clp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                clp.leftMargin = dp(9f)
                r.addView(col, clp)
                r.addView(tv("+¥" + money(x.amt), 14, 0xFF7FF0A8.toInt(), true))
                det.addView(r)
                val div = View(this)
                div.setBackgroundColor(LINE)
                det.addView(div, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(0.6f)))
            }
        }
        content.addView(det)

        val foot = tv("账单只保存在本机，卸载 App 会一起清掉", 10, 0xFF4A5260.toInt())
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(14f), 0, 0)
        content.addView(foot)
    }

    // ================= 我的 =================

    private fun renderMe() {
        val big = tv("我的", 26, TXT, true)
        content.addView(big)
        val sub = tv("${ledger.size} 笔账单 · ${msgs.map { it.device }.distinct().size} 位客户", 12, SUB)
        sub.setPadding(0, dp(3f), 0, dp(14f))
        content.addView(sub)

        fun line(title: String, value: String, onClick: (() -> Unit)?) {
            val r = LinearLayout(this)
            r.orientation = LinearLayout.HORIZONTAL
            r.gravity = Gravity.CENTER_VERTICAL
            r.background = bgStroke(CARD, 13f, LINE, 1f)
            r.setPadding(dp(14f), dp(14f), dp(14f), dp(14f))
            r.addView(tv(title, 14, TXT), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            r.addView(tv(value, 12, SUB))
            r.isClickable = true
            if (onClick != null) r.setOnClickListener { onClick() }
            content.addView(gap(r, 8f))
        }

        line("手动记一笔", "补录", { manualDialog("") })
        line("立即同步", "刷新", {
            Thread { ui.post { poll() } }.start()
            toast("正在同步…")
        })
        line("已读全部", "清理未读", {
            for (d in devices()) readMark[d] = System.currentTimeMillis()
            save(); render(); toast("未读已清理")
        })
        line("版本", "1.2.0", null)

        val tip = tv("客户在 App 里激活成功的一刻，会自动回报一条 use 消息，本机收到即记一笔 9.9 元。旧版客户端不会回报，可用「记一笔」手动补。",
            10, SUB)
        tip.setPadding(dp(3f), dp(10f), dp(3f), 0)
        content.addView(tip)
        val foot = tv("AirPort 商家助手", 10, 0xFF4A5260.toInt())
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(16f), 0, 0)
        content.addView(foot)
    }

    private fun manualDialog(dev: String) {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.setPadding(dp(18f), dp(8f), dp(18f), 0)
        val devIn = EditText(this)
        devIn.hint = "设备码，如 P5UQVSVH"
        devIn.setText(dev)
        box.addView(devIn)
        val amtIn = EditText(this)
        amtIn.hint = "金额"
        amtIn.setText(PRICE.toString())
        amtIn.inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
        box.addView(amtIn)
        AlertDialog.Builder(this)
            .setTitle("手动记一笔")
            .setView(box)
            .setPositiveButton("记入账单") { _, _ ->
                val d = devIn.text.toString().trim().uppercase()
                val a = amtIn.text.toString().trim().toDoubleOrNull() ?: PRICE
                if (d.length < 4) { toast("请输入设备码"); return@setPositiveButton }
                if (a <= 0) { toast("金额不对"); return@setPositiveButton }
                recordManual(d, a)
                toast("已记入账单 ¥" + money(a))
                render()
            }
            .setNegativeButton("取消", null)
            .show()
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
