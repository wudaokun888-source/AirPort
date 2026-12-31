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
import android.graphics.Rect
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.Editable
import android.text.InputFilter
import android.text.InputType
import android.text.TextWatcher
import android.view.Gravity
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.Window
import android.view.WindowInsets
import android.view.WindowManager
import android.view.inputmethod.EditorInfo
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
 * 记账：客户端激活成功会回报一条 use（带套餐与金额），收到即按实际金额记账，可按日/周/月/年查看。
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
    /** 默认单价：客户报文没带金额时（老版本客户端）按年会员价兜底 */
    private val PRICE = 19.9

    private lateinit var ui: Handler
    private lateinit var bar: FrameLayout
    private lateinit var tabWrap: FrameLayout
    private lateinit var tabbar: LinearLayout
    private lateinit var composer: FrameLayout
    private lateinit var chatInput: EditText
    private lateinit var sc: ScrollView
    private lateinit var content: LinearLayout
    /** 会话页常驻操作条：固定在标题栏下方，上下翻聊天记录也不跟着滚走 */
    private lateinit var chatBar: LinearLayout
    private var chatBarH = 0
    /** 侧滑返回手势起点 x / 是否在跟踪 / 是否已进入边缘返回手势 */
    private var swipeX = 0f
    private var swipeY = 0f
    private var swipeOn = false
    private var edgeOn = false

    private var page = "dash"          // dash / customers / chat / ledger / codes / me
    private var query = ""
    private var codeDev = ""
    private var codeOut = ""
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
    @Volatile private var streamOk = false
    private var pollHost = 0
    private var streaming = false
    private var started = false
    /** 当前键盘高度（px），用于把输入条顶到键盘上方 */
    private var imeH = 0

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
        val device: String, val text: String, val model: String, val from: String,
        /** 付款消息里带的档位与金额：商家端据此认出用户买的是年会员还是终身 */
        val plan: String = "", val amt: Double = 0.0
    )

    data class LItem(
        val id: String, val time: Long, val dev: String,
        val code: String, val amt: Double, val src: String,
        /** 套餐档位：年会员 / 终身会员 / 空（手动补记） */
        val plan: String = ""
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

    override fun onResume() { super.onResume(); started = true; streamLoop(); poll() }
    override fun onPause() { super.onPause(); started = false }

    // ================= 存储 =================

    private fun load() {
        msgs.clear(); ledger.clear()
        since = prefs.getLong("since", 0L)
        // 旧版本曾把毫秒写进 since，读到异常大的值就回退到 2 小时前重拉
        val nowSec = System.currentTimeMillis() / 1000
        if (since <= 0 || since > nowSec + 60) since = nowSec - 7200
        try {
            val arr = JSONArray(prefs.getString("msgs", "[]"))
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                msgs.add(SMsg(o.optString("id"), o.optLong("t"), o.optString("k"),
                    o.optString("d"), o.optString("m"), o.optString("n"), o.optString("f"),
                    o.optString("p", ""), o.optDouble("a", 0.0)))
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
                    o.optString("c"), o.optDouble("a", PRICE), o.optString("s", "auto"),
                    o.optString("p", "")))
            }
        } catch (e: Exception) {}
        ledger.sortByDescending { it.time }
    }

    // ---------- 设备授权记录：撤销后要能按原档位恢复，所以开通时就把「档位+到期」记住 ----------
    private fun grantsMap(): JSONObject = try {
        JSONObject(prefs.getString("grants", "{}") ?: "{}")
    } catch (e: Exception) {
        JSONObject()
    }

    private fun saveGrants(o: JSONObject) {
        prefs.edit().putString("grants", o.toString()).apply()
    }

    private fun rememberGrant(dev: String, plan: String, until: Long, state: String = "granted") {
        val o = grantsMap()
        o.put(dev, JSONObject().put("p", plan).put("u", until).put("s", state))
        saveGrants(o)
    }

    private fun markGrantState(dev: String, state: String) {
        val o = grantsMap()
        val d = o.optJSONObject(dev) ?: JSONObject()
        d.put("s", state)
        o.put(dev, d)
        saveGrants(o)
    }

    private fun save() {
        val arr = JSONArray()
        for (m in msgs) arr.put(JSONObject().put("id", m.id).put("t", m.time).put("k", m.kind)
            .put("d", m.device).put("m", m.text).put("n", m.model).put("f", m.from)
            .put("p", m.plan).put("a", m.amt))
        val r = JSONObject()
        readMark.forEach { (k, v) -> r.put(k, v) }
        val lg = JSONArray()
        for (x in ledger) lg.put(JSONObject().put("id", x.id).put("t", x.time).put("d", x.dev)
            .put("c", x.code).put("a", x.amt).put("s", x.src).put("p", x.plan))
        prefs.edit().putString("msgs", arr.toString()).putString("read", r.toString())
            .putString("ledger", lg.toString()).putLong("since", since).apply()
    }

    // ================= 轮询 =================

    /** SSE 常连：一条连接收所有客户消息，断线按退避重连（429 时退得更久，避免越限越重连） */
    private fun streamLoop() {
        if (streaming) return
        streaming = true
        Thread {
            var backoff = 5000L
            while (started) {
                // 上行数据只在 ntfy.sh，连备用镜像永远收不到消息，所以 SSE 固定连主镜像
                val host = Wire.upPrimary()
                try {
                    Wire.streamBuyerBox(host, { started }, { streamOk = true; backoff = 5000L }) { m ->
                        ui.post { onStreamMsg(m) }
                    }
                    streamOk = false
                } catch (t: Throwable) {
                    streamOk = false
                    val msg = t.message ?: ""
                    backoff = if (msg.contains("429")) 120000L else minOf(backoff * 2, 60000L)
                }
                if (!started) break
                try {
                    Thread.sleep(backoff)
                } catch (e: InterruptedException) {
                    break
                }
            }
            streaming = false
        }.start()
    }

    /** SSE 单条到货：与轮询同一套落库/通知逻辑 */
    private fun onStreamMsg(m: Wire.Msg) {
        if (msgs.any { it.id == m.id }) return
        msgs.add(SMsg(m.id, m.time, m.kind, m.device, m.text, m.model, "buyer", m.plan, m.amt))
        if (m.kind == Wire.KIND_USE) {
            if (recordUse(m.device, m.text, m.time, m.amt, m.plan)) toast("已自动记账 1 笔会员收入")
        }
        // since 一律按「服务器时间秒」存，m.time 是毫秒，直接比会把 since 顶到未来导致后续拉取全空
        val sec = m.time / 1000
        if (sec in 1..(System.currentTimeMillis() / 1000 + 60) && sec > since) since = sec
        save()
        if (current != m.device) notify(SMsg(m.id, m.time, m.kind, m.device, m.text, m.model, "buyer"))
        render()
    }

    private fun poll() {
        if (polling) return
        polling = true
        Thread {
            // 每轮必读 ntfy.sh（客户默认发这里），每 4 轮补读一次备用镜像，避免只盯一个镜像漏消息
            val hosts: List<String> = if (pollHost % 4 == 0) Wire.hosts().toList() else listOf(Wire.upPrimary())
            pollHost++
            var last = since
            val list = ArrayList<Wire.Msg>()
            for (h in hosts) {
                val (l, n) = Wire.fetchBuyerBoxOne(h, since)
                for (m in l) if (list.none { it.id == m.id }) list.add(m)
                if (n > last) last = n
            }
            list.sortBy { it.time }
            ui.post {
                polling = false
                online = true
                var fresh = 0
                var used = 0
                for (m in list) {
                    if (msgs.any { it.id == m.id }) continue
                    msgs.add(SMsg(m.id, m.time, m.kind, m.device, m.text, m.model, "buyer", m.plan, m.amt))
                    fresh++
                    if (m.kind == Wire.KIND_USE) {
                        if (recordUse(m.device, m.text, m.time, m.amt, m.plan)) used += m.amt.toInt().coerceAtLeast(1)
                    }
                    if (current != m.device) {
                        notify(SMsg(m.id, m.time, m.kind, m.device, m.text, m.model, "buyer"))
                    }
                }
                if (last > since) since = last
                if (fresh > 0) save()
                if (used > 0) toast("已自动记账 " + used + " 笔会员收入")
                if (fresh > 0) render() else paintBar()
                // ntfy 按 IP 限流，6 秒一拉很容易 429；15 秒一次不影响接单，也不会把配额打满
                if (started) ui.postDelayed({ poll() }, 90000)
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
                Wire.KIND_ACT -> "🔑 开通申请 · " + m.device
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

    private fun recordUse(dev: String, code: String, time: Long, amt: Double = 0.0, plan: String = ""): Boolean {
        val key = dev.uppercase() + "|" + code.trim()
        if (ledger.any { it.dev.uppercase() + "|" + it.code.trim() == key }) return false
        ledger.add(0, LItem("L" + time, time, dev.uppercase(), code.trim(),
            if (amt > 0.0) amt else PRICE, "auto", plan))
        save()
        return true
    }

    private fun recordManual(dev: String, amt: Double, plan: String = "") {
        val t = System.currentTimeMillis()
        ledger.add(0, LItem("M$t", t, dev.uppercase(), "", amt, "manual", plan))
        save()
    }

    // ================= 档位识别 =================

    /**
     * 认出这一单是哪一档：优先用报文里的 p/a，老消息没有 p/a 就从文字里认，
     * 认不出按金额兜底（≥40 视为终身）。认不出档位返回 null。
     */
    private fun readTier(plan: String, amt: Double, text: String): Pair<String, Double>? {
        var name = plan.trim()
        var price = amt
        val t = text
        if (name.isEmpty()) name = when {
            t.contains("终身") -> "终身会员"
            t.contains("年会员") || t.contains("年卡") -> "年会员"
            else -> ""
        }
        if (price <= 0.0) {
            price = Regex("(\\d+(?:\\.\\d+)?)\\s*元").find(t)?.groupValues?.get(1)?.toDoubleOrNull()
                ?: Regex("¥\\s*(\\d+(?:\\.\\d+)?)").find(t)?.groupValues?.get(1)?.toDoubleOrNull()
                ?: 0.0
        }
        if (name.isEmpty() && price <= 0.0) return null
        if (name.isEmpty()) name = if (price >= 40.0) "终身会员" else "年会员"
        if (price <= 0.0) price = if (name.contains("终身")) 49.9 else 19.9
        return Pair(name, price)
    }

    /** 这个客户最近一次付款（档位、金额、时间）；没付过返回 null */
    private fun paidOf(d: String): Triple<String, Double, Long>? {
        val pay = threadOf(d).lastOrNull { it.kind == Wire.KIND_PAY } ?: return null
        val tier = readTier(pay.plan, pay.amt, pay.text) ?: return null
        return Triple(tier.first, tier.second, pay.time)
    }

    /** 付款之后是否已经开通过（发过码或直接开通过） */
    private fun grantedAfter(d: String, t: Long): Boolean =
        threadOf(d).any {
            it.from == "seller" && it.time >= t &&
                (it.kind == Wire.KIND_GRANT || it.kind == Wire.KIND_CODE)
        }

    /** 按对方实际付款的档位一键开通，不用再让他选一次 */
    private fun grantNow(dev: String, pname: String, pamt: Double) {
        val days = if (pname.contains("终身")) 0 else 365
        val until = if (days == 0) Pay.LIFETIME else System.currentTimeMillis() + days * 86400000L
        iosAlert(
            "开通 " + pname,
            "$dev\n\n按对方已付款的 " + pname + " ¥" + money(pamt) + " 开通？\n\n到期：" + Pay.fmtDate(until),
            listOf(
                Triple("确认开通", false) {
                    push(dev, Wire.KIND_GRANT,
                        "已为你开通 " + pname + "，到期 " + Pay.fmtDate(until),
                        Wire.grantBody(dev, pname, until))
                    recordManual(dev, pamt, pname)
                    toast("已开通 " + pname + "，并记一笔 ¥" + money(pamt))
                },
                Triple("取消", true) {}
            ))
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
        // 键盘弹起时把输入条整体顶到键盘上方（Android 15 起强制全屏，adjustResize 不再自动生效）
        if (Build.VERSION.SDK_INT >= 30) {
            frame.setOnApplyWindowInsetsListener { v, ins ->
                val ime = ins.getInsets(WindowInsets.Type.ime()).bottom
                if (ime != imeH) {
                    imeH = ime
                    if (::composer.isInitialized) {
                        composer.translationY = -imeH.toFloat()
                        val lp = sc.layoutParams as FrameLayout.LayoutParams
                        lp.topMargin = sbh + dp(44f) + chatBarH
                        lp.bottomMargin = if (page == "chat") dp(56f) + 1 + navh + imeH
                        else dp(49f) + 1 + navh
                        sc.layoutParams = lp
                        if (ime > 0) sc.post { sc.fullScroll(View.FOCUS_DOWN) }
                    }
                }
                v.onApplyWindowInsets(ins)
                ins
            }
        }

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

        // 会话页常驻功能条（固定在标题栏下面，聊天记录在它下面滚动）
        chatBar = LinearLayout(this)
        chatBar.orientation = LinearLayout.VERTICAL
        chatBar.setBackgroundColor(BGC)
        chatBar.setPadding(dp(16f), dp(8f), dp(16f), 0)
        chatBar.visibility = View.GONE
        val cblp = FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        cblp.topMargin = sbh + dp(44f)
        frame.addView(chatBar, cblp)

        // 底部标签栏
        tabWrap = FrameLayout(this)
        tabWrap.setBackgroundColor(CARD)
        tabWrap.clipChildren = false
        tabWrap.clipToPadding = false
        val tl = View(this)
        tl.setBackgroundColor(LINE)
        tabWrap.addView(tl, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1))
        tabbar = LinearLayout(this)
        tabbar.orientation = LinearLayout.HORIZONTAL
        tabbar.clipChildren = false
        tabbar.clipToPadding = false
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
        // 回车即发送：软键盘右下角变「发送」，物理键盘 Enter 也直接发（Shift+Enter 才是换行）
        chatInput.imeOptions = EditorInfo.IME_ACTION_SEND or EditorInfo.IME_FLAG_NO_EXTRACT_UI
        chatInput.setOnEditorActionListener { _, actionId, ev ->
            val enterDown = ev != null && ev.keyCode == KeyEvent.KEYCODE_ENTER && ev.action == KeyEvent.ACTION_DOWN
            if (actionId == EditorInfo.IME_ACTION_SEND || actionId == EditorInfo.IME_ACTION_DONE || enterDown) {
                sendChat(); true
            } else false
        }
        chatInput.setOnKeyListener { _, keyCode, ev ->
            if (keyCode == KeyEvent.KEYCODE_ENTER && ev.action == KeyEvent.ACTION_DOWN && !ev.isShiftPressed) {
                sendChat(); true
            } else false
        }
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
        // 屏幕左缘这条竖带从系统返回手势里排除，交给本页自己的边缘返回手势处理（Android 10+）
        if (Build.VERSION.SDK_INT >= 29) {
            val dv = window.decorView
            dv.post {
                val ph = resources.displayMetrics.heightPixels
                val eh = kotlin.math.min(dp(200f), ph / 3)
                val top = (ph - eh) / 2
                dv.systemGestureExclusionRects = listOf(Rect(0, top, dp(24f), top + eh))
            }
        }
        render()
        val open = intent?.getStringExtra("open")
        if (!open.isNullOrEmpty()) { current = open; page = "chat"; render() }
    }

    private fun render() {
        buildBar()
        sc.translationX = 0f
        content.removeAllViews()
        (sc.parent as? FrameLayout)?.let { host ->
            var i = host.childCount - 1
            while (i >= 0) { if (host.getChildAt(i).tag == "pinnedPay") host.removeViewAt(i); i-- }
        }
        when (page) {
            "chat" -> current?.let { renderChat(it) }
            "customers" -> renderCustomers()
            "ledger" -> renderLedger()
            "codes" -> renderCodes()
            "me" -> renderMe()
            else -> renderDash()
        }
        val chatMode = page == "chat"
        composer.visibility = if (chatMode) View.VISIBLE else View.GONE
        tabWrap.visibility = if (chatMode) View.GONE else View.VISIBLE
        chatBar.visibility = if (chatMode) View.VISIBLE else View.GONE
        chatBarH = if (chatMode) measureChatBar() else 0
        val lp = sc.layoutParams as FrameLayout.LayoutParams
        lp.topMargin = sbh + dp(44f) + chatBarH
        lp.bottomMargin = if (chatMode) dp(56f) + 1 + navh + imeH else dp(49f) + 1 + navh
        sc.layoutParams = lp
        composer.translationY = -imeH.toFloat()
        buildTabs()
        if (chatMode) sc.post { sc.fullScroll(View.FOCUS_DOWN) } else sc.post { sc.scrollTo(0, 0) }
    }

    private fun paintBar() { buildBar() }

    private fun buildBar() {
        bar.removeAllViews()
        val title = when (page) {
            "chat" -> current ?: ""
            "customers" -> "客户"
            "ledger" -> "记账"
            "codes" -> "发码"
            "me" -> "我的"
            else -> "工作台"
        }
        val t = tv(title, 17, TXT, true)
        t.gravity = Gravity.CENTER
        bar.addView(t, FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))

        if (page == "chat") {
            val back = tv("‹ 客户", 17, BLUE)
            back.gravity = Gravity.CENTER_VERTICAL
            back.setPadding(dp(10f), 0, dp(6f), 0)
            back.isClickable = true
            back.setOnClickListener {
                page = "customers"
                current = null
                render()
            }
            val lp = FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.MATCH_PARENT)
            lp.leftMargin = dp(4f)
            bar.addView(back, lp)
        }

        val right = LinearLayout(this)
        right.orientation = LinearLayout.HORIZONTAL
        right.gravity = Gravity.CENTER_VERTICAL
        val rlp = FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.MATCH_PARENT)
        rlp.gravity = Gravity.END or Gravity.CENTER_VERTICAL
        rlp.rightMargin = dp(14f)
        when (page) {
            "chat" -> {
                val cp = tv("复制", 16, BLUE)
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
            }
            "ledger" -> {
                val add = tv("＋", 24, BLUE)
                add.setPadding(dp(8f), 0, dp(2f), dp(4f))
                add.isClickable = true
                add.setOnClickListener { manualDialog("") }
                right.addView(add)
            }
            "codes" -> {
                // 无操作
            }
            else -> {
                val dot = tv("●", 8, if (online) GREEN else RED)
                dot.setPadding(0, 0, dp(4f), 0)
                right.addView(dot)
                val sync = tv("刷新", 16, BLUE)
                sync.setPadding(dp(6f), dp(8f), dp(2f), dp(8f))
                sync.isClickable = true
                sync.setOnClickListener {
                    sync.text = "刷新中"
                    Thread { ui.post { poll() } }.start()
                    ui.postDelayed({ buildBar() }, 1400)
                }
                right.addView(sync)
            }
        }
        bar.addView(right, rlp)
    }

    private fun buildTabs() {
        tabbar.removeAllViews()
        val un = msgs.filter { it.from == "buyer" && it.time > (readMark[it.device] ?: 0L) }
            .map { it.device }.distinct().size
        val items = listOf(
            Triple("dash", 0, "工作台"),
            Triple("customers", 1, "客户"),
            Triple("ledger", 2, "记账"),
            Triple("codes", 3, "发码"),
            Triple("me", 4, "我的")
        )
        for ((key, icon, label) in items) {
            val on = (page == key) || (page == "chat" && key == "customers")
            val col = LinearLayout(this)
            col.orientation = LinearLayout.VERTICAL
            col.gravity = Gravity.CENTER
            col.clipChildren = false
            col.clipToPadding = false

            // 图标套一层小盒子，红点按 Apple HIG 压在图标右上角（不是掉到文字下面）
            val wrap = FrameLayout(this)
            wrap.clipChildren = false
            wrap.clipToPadding = false
            val ico = Ico(icon)
            ico.solid = on
            ico.tint = if (on) BLUE else SUB
            val ilp = FrameLayout.LayoutParams(dp(26f), dp(24f))
            ilp.gravity = Gravity.CENTER
            wrap.addView(ico, ilp)
            col.addView(wrap, LinearLayout.LayoutParams(dp(40f), dp(26f)))

            val l = tv(label, 10, if (on) BLUE else SUB)
            l.gravity = Gravity.CENTER
            l.setPadding(0, dp(1f), 0, 0)
            col.addView(l)

            if (key == "customers" && un > 0) {
                val badge = tv(if (un > 9) "9+" else un.toString(), 9, Color.WHITE, true)
                badge.gravity = Gravity.CENTER
                badge.background = bg(RED, 8f)
                badge.setPadding(dp(4f), 0, dp(4f), 0)
                badge.minWidth = dp(16f)
                badge.minHeight = dp(16f)
                val blp = FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, dp(16f))
                blp.gravity = Gravity.TOP or Gravity.END
                blp.topMargin = dp(-1f)
                wrap.addView(badge, blp)   // 压在图标右上角，与图标同层级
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

    private fun renderDash() {
        val big = tv("工作台", 32, TXT, true)
        big.setPadding(dp(2f), dp(2f), 0, 0)
        content.addView(big)
        val devs = devices()
        val unread = msgs.count { it.from == "buyer" && it.time > (readMark[it.device] ?: 0L) }
        val sub = tv(
            if (online) "共 ${devs.size} 位客户 · 未读 $unread 条 · ${ledger.size} 笔账单"
            else "连接中断，点右上「刷新」重试", 13, if (online) SUB else RED)
        sub.setPadding(dp(2f), dp(6f), 0, dp(2f))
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
        val mlp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        mlp.topMargin = dp(12f)
        moneyCard.isClickable = true
        moneyCard.setOnClickListener { page = "ledger"; render() }
        content.addView(moneyCard, mlp)

        val pending = devs.count { d ->
            val l = threadOf(d)
            l.any { it.kind == Wire.KIND_PAY } &&
                l.none { (it.kind == Wire.KIND_CODE || it.kind == Wire.KIND_GRANT) && it.from == "seller" }
        }
        if (pending > 0) {
            val b = tv("💳  $pending 位客户已付款，点进去发激活码", 14, ORANGE)
            b.background = bg(0x14FF9500, 12f)
            b.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
            b.isClickable = true
            b.setOnClickListener { page = "customers"; render() }
            val hp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            hp.topMargin = dp(12f)
            content.addView(b, hp)
        }

        if (devs.isNotEmpty()) {
            sectionHeader("最近")
            val card0 = card()
            devs.take(3).forEachIndexed { idx, d ->
                card0.addView(customerRow(d))
                if (idx != minOf(devs.size, 3) - 1) card0.addView(sepRow(74f))
            }
            content.addView(card0)
            val more = tv("查看全部 ${devs.size} 位客户 ›", 14, BLUE)
            more.setPadding(dp(6f), dp(12f), 0, 0)
            more.isClickable = true
            more.setOnClickListener { page = "customers"; render() }
            content.addView(more)
        } else {
            val empty = card()
            empty.setPadding(dp(16f), dp(28f), dp(16f), dp(28f))
            val e = tv("还没有客户消息", 15, TXT, true)
            e.gravity = Gravity.CENTER
            empty.addView(e)
            val e2 = tv("客户在 App「升级会员」里点「我已付款 · 通知作者」后，这里会出现会话。", 13, SUB)
            e2.gravity = Gravity.CENTER
            e2.setPadding(dp(8f), dp(6f), dp(8f), 0)
            empty.addView(e2)
            val elp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            elp.topMargin = dp(12f)
            content.addView(empty, elp)
        }

        val foot = tv("AirPort 商家助手 · 年会员 19.9 / 终身会员 49.9", 11, SUB)
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(22f), 0, 0)
        content.addView(foot)
    }

    // ================= 客户 =================

    private fun renderCustomers() {
        val big = tv("客户", 32, TXT, true)
        big.setPadding(dp(2f), dp(2f), 0, 0)
        content.addView(big)

        val devs = devices()
        val unreadCust = msgs.filter { it.from == "buyer" && it.time > (readMark[it.device] ?: 0L) }
            .map { it.device }.distinct().size
        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        head.setPadding(dp(2f), dp(7f), 0, dp(2f))
        val dot = tv("●", 8, if (online) GREEN else RED)
        dot.setPadding(0, 0, dp(6f), 0)
        head.addView(dot)
        head.addView(tv(
            if (online) "共 ${devs.size} 位 · $unreadCust 位有未读" else "连接中断，点右上「刷新」重试",
            13, if (online) SUB else RED))
        content.addView(head)

        // 搜索
        val search = EditText(this)
        search.hint = "搜索设备码"
        search.setText(query)
        search.setTextSize(15f)
        search.setTextColor(TXT)
        search.setHintTextColor(SUB)
        search.isSingleLine = true
        search.background = bg(FILL, 10f)
        search.setPadding(dp(14f), dp(10f), dp(14f), dp(10f))
        search.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS
        val slp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        slp.topMargin = dp(10f)
        content.addView(search, slp)

        val holder = LinearLayout(this)
        holder.orientation = LinearLayout.VERTICAL
        val hlp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        hlp.topMargin = dp(12f)
        content.addView(holder, hlp)
        fillCustomers(holder)

        search.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(s: Editable?) {
                query = s?.toString() ?: ""
                fillCustomers(holder)
            }
        })

        val foot = tv("点会话进入，长按设备码可复制", 12, SUB)
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(18f), 0, 0)
        content.addView(foot)
    }

    private fun fillCustomers(holder: LinearLayout) {
        holder.removeAllViews()
        val q = query.trim().uppercase()
        val devs = devices().filter { q.isEmpty() || it.contains(q) }
        if (devs.isEmpty()) {
            val empty = card()
            empty.setPadding(dp(16f), dp(26f), dp(16f), dp(26f))
            val e = tv(if (devices().isEmpty()) "还没有客户" else "没有匹配的客户", 15, TXT, true)
            e.gravity = Gravity.CENTER
            empty.addView(e)
            val e2 = tv(
                if (devices().isEmpty()) "客户在 App「升级会员」里点「我已付款 · 通知作者」后，这里会出现会话。"
                else "换个设备码片段再搜一次。", 13, SUB)
            e2.gravity = Gravity.CENTER
            e2.setPadding(dp(8f), dp(6f), dp(8f), 0)
            empty.addView(e2)
            holder.addView(empty)
            return
        }
        val listCard = card()
        devs.forEachIndexed { idx, d ->
            listCard.addView(customerRow(d))
            if (idx != devs.size - 1) listCard.addView(sepRow(74f))
        }
        holder.addView(listCard)
    }

    private fun statusOf(d: String): String {
        val l = threadOf(d)
        val paid = l.any { it.kind == Wire.KIND_PAY }
        val coded = l.any { (it.kind == Wire.KIND_CODE || it.kind == Wire.KIND_GRANT) && it.from == "seller" }
        val used = l.any { it.kind == Wire.KIND_USE }
        return when {
            used -> "已激活"
            coded -> "已发码"
            paid -> "待开通"
            l.isNotEmpty() -> "未付款"
            else -> "咨询中"
        }
    }

    private fun avatarBg(d: String): GradientDrawable {
        val palette = intArrayOf(
            0xFF0A84FF.toInt(), 0xFFAF52DE.toInt(), 0xFF30B0C7.toInt(),
            0xFFFF2D55.toInt(), 0xFFFF9500.toInt(), 0xFF34C759.toInt(), 0xFF5856D6.toInt())
        var h = 7
        for (c in d) h = (h * 31 + c.code) and 0x7FFFFFFF
        val base = palette[h % palette.size]
        val g = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
            intArrayOf(blend(base, Color.WHITE, 0.20f), base))
        g.cornerRadius = dp(13f).toFloat()
        return g
    }

    private fun blend(a: Int, b: Int, f: Float): Int {
        fun ch(sh: Int): Int {
            val x = ((a shr sh) and 0xFF) * (1f - f) + ((b shr sh) and 0xFF) * f
            return x.toInt().coerceIn(0, 255)
        }
        return Color.argb(255, ch(16), ch(8), ch(0))
    }

    private fun chip(text: String, fg: Int, bgc: Int): TextView {
        val c = tv(text, 11, fg, true)
        c.gravity = Gravity.CENTER
        c.background = bg(bgc, 5f)
        c.setPadding(dp(6f), dp(2f), dp(6f), dp(2f))
        return c
    }

    private fun customerRow(d: String): LinearLayout {
        val list = threadOf(d)
        val last = list.lastOrNull()
        val r = LinearLayout(this)
        r.orientation = LinearLayout.HORIZONTAL
        r.gravity = Gravity.CENTER_VERTICAL
        r.setPadding(dp(14f), dp(11f), dp(14f), dp(11f))

        val av = tv(if (d.isEmpty()) "?" else d.take(1), 19, Color.WHITE, true)
        av.gravity = Gravity.CENTER
        av.background = avatarBg(d)
        r.addView(av, LinearLayout.LayoutParams(dp(48f), dp(48f)))

        val mid = LinearLayout(this)
        mid.orientation = LinearLayout.VERTICAL

        val line1 = LinearLayout(this)
        line1.orientation = LinearLayout.HORIZONTAL
        line1.gravity = Gravity.CENTER_VERTICAL
        val code = tv(d, 17, TXT, true)
        line1.addView(code, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        // 未读红点：只给真有未读的客户亮，钉在时间左边，一眼看出是谁发来的
        val unread = list.count { it.from == "buyer" && it.time > (readMark[d] ?: 0L) }
        if (unread > 0) {
            val dot = tv(if (unread > 9) "9+" else unread.toString(), 10, Color.WHITE, true)
            dot.gravity = Gravity.CENTER
            dot.background = bg(RED, 9f)
            dot.setPadding(dp(5f), dp(1f), dp(5f), dp(1f))
            val dlp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, dp(16f))
            dlp.rightMargin = dp(6f)
            line1.addView(dot, dlp)
        }
        val t = tv(if (last != null) fmt(last.time) else "", 12, if (unread > 0) RED else SUB)
        t.gravity = Gravity.END
        line1.addView(t)
        mid.addView(line1)

        val line2 = LinearLayout(this)
        line2.orientation = LinearLayout.HORIZONTAL
        line2.gravity = Gravity.CENTER_VERTICAL
        line2.setPadding(0, dp(5f), 0, 0)
        val st = statusOf(d)
        val fg: Int
        val bgc: Int
        when (st) {
            "已激活", "已发码" -> { fg = GREEN; bgc = 0x2234C759 }
            "待开通" -> { fg = ORANGE; bgc = 0x22FF9500 }
            "未付款" -> { fg = SUB; bgc = 0x14000000 }
            else -> { fg = BLUE; bgc = 0x17007AFF }
        }
        line2.addView(chip(st, fg, bgc))
        // 买的是哪一档：付款信息里的档位直接标出来，不用点进去猜
        val tpaid = paidOf(d)
        if (tpaid != null) {
            val tfg = if (st == "待开通") ORANGE else GREEN
            val tbg = if (st == "待开通") 0x22FF9500 else 0x2234C759
            val tc = chip(tpaid.first + " ¥" + money(tpaid.second), tfg, tbg)
            val tlp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            tlp.leftMargin = dp(6f)
            line2.addView(tc, tlp)
        }

        val model = list.lastOrNull { it.model.isNotEmpty() && it.from == "buyer" }?.model ?: ""
        val prevText = when {
            last == null -> ""
            last.kind == Wire.KIND_USE -> "会员已开通 · 已记账"
            last.kind == Wire.KIND_PAY -> last.text.ifEmpty { "已付款" }
            last.text.isEmpty() -> model.ifEmpty { "（无内容）" }
            else -> last.text
        }
        val prev = tv((if (last?.from == "seller") "我：" else "") + prevText, 13, SUB)
        prev.maxLines = 1
        prev.ellipsize = android.text.TextUtils.TruncateAt.END
        val plp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        plp.leftMargin = dp(7f)
        line2.addView(prev, plp)
        mid.addView(line2)

        val mlp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        mlp.leftMargin = dp(12f)
        r.addView(mid, mlp)

        r.isClickable = true
        r.setOnClickListener { current = d; page = "chat"; draft = ""; render() }
        r.setOnLongClickListener {
            val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("device", d))
            toast("设备码已复制")
            true
        }
        return r
    }

    // ================= 发码 =================

    private fun renderCodes() {
        val big = tv("发码", 32, TXT, true)
        big.setPadding(dp(2f), dp(2f), 0, 0)
        content.addView(big)
        val sub = tv("输入客户设备码，生成终身激活码", 13, SUB)
        sub.setPadding(dp(2f), dp(7f), 0, dp(2f))
        content.addView(sub)

        val box = card()
        box.setPadding(dp(16f), dp(14f), dp(16f), dp(16f))
        box.addView(tv("设备码", 13, SUB))
        val inp = EditText(this)
        inp.hint = "如 P5UQVSVH"
        inp.setText(codeDev)
        inp.setTextSize(18f)
        inp.setTextColor(TXT)
        inp.setHintTextColor(SUB)
        inp.isSingleLine = true
        inp.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS
        inp.filters = arrayOf(InputFilter.AllCaps(), InputFilter.LengthFilter(20))
        inp.background = bg(FILL, 10f)
        inp.setPadding(dp(12f), dp(11f), dp(12f), dp(11f))
        val ilp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        ilp.topMargin = dp(8f)
        box.addView(inp, ilp)

        val btn = primary("生成激活码")
        btn.setTextSize(16f)
        val blp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, dp(46f))
        blp.topMargin = dp(12f)
        btn.setOnClickListener {
            val d = inp.text.toString().trim().uppercase().replace("-", "").replace(" ", "")
            if (d.length < 6) { toast("请填写设备码"); return@setOnClickListener }
            codeDev = d
            codeOut = Pay.makeCode(d)
            render()
            toast("已生成")
        }
        box.addView(btn, blp)
        val clp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        clp.topMargin = dp(12f)
        content.addView(box, clp)

        if (codeOut.isNotEmpty()) {
            val out = card()
            out.setPadding(dp(16f), dp(14f), dp(16f), dp(16f))
            out.addView(tv("激活码 · " + codeDev, 13, SUB))
            val code = tv(codeOut, 21, TXT, true)
            code.setPadding(0, dp(8f), 0, dp(4f))
            code.letterSpacing = 0.04f
            out.addView(code)
            val tip = tv("客户在 App「升级会员」里粘贴即可，永久有效。", 12, SUB)
            out.addView(tip)

            val bar = LinearLayout(this)
            bar.orientation = LinearLayout.HORIZONTAL
            bar.setPadding(0, dp(14f), 0, 0)
            val copy = tinted("复制", BLUE, 0x17007AFF)
            copy.setOnClickListener {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("code", codeOut))
                toast("激活码已复制")
            }
            bar.addView(copy, LinearLayout.LayoutParams(0, dp(42f), 1f))
            val send = tinted("发到会话", GREEN, 0x2234C759)
            send.setOnClickListener {
                push(codeDev, Wire.KIND_CODE, codeOut)
                toast("已发到会话")
            }
            val slp2 = LinearLayout.LayoutParams(0, dp(42f), 1f)
            slp2.leftMargin = dp(10f)
            bar.addView(send, slp2)
            out.addView(bar)
            val olp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            olp.topMargin = dp(12f)
            content.addView(out, olp)
        }

        val sent = msgs.filter { it.kind == Wire.KIND_CODE && it.from == "seller" }
            .sortedByDescending { it.time }.take(10)
        if (sent.isNotEmpty()) {
            sectionHeader("最近发出的码")
            val c2 = card()
            sent.forEachIndexed { idx, m ->
                val r = LinearLayout(this)
                r.orientation = LinearLayout.HORIZONTAL
                r.gravity = Gravity.CENTER_VERTICAL
                r.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
                val col = LinearLayout(this)
                col.orientation = LinearLayout.VERTICAL
                col.addView(tv(m.device, 15, TXT, true))
                col.addView(tv(m.text, 13, SUB).also { it.setPadding(0, dp(3f), 0, 0) })
                r.addView(col, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                r.addView(tv(fmt(m.time), 12, SUB))
                c2.addView(r)
                if (idx != sent.size - 1) c2.addView(sepRow(14f))
            }
            content.addView(c2)
        }

        val tip2 = tv("激活码与设备码一对一；同一设备重新出码会覆盖上一个码。", 12, SUB)
        tip2.setPadding(dp(6f), dp(14f), dp(6f), 0)
        tip2.setLineSpacing(dp(2f).toFloat(), 1f)
        content.addView(tip2)

        val foot = tv("AirPort 商家助手", 11, GREY)
        foot.gravity = Gravity.CENTER
        foot.setPadding(0, dp(20f), 0, 0)
        content.addView(foot)
    }

    // ================= 会话 =================

    /**
     * 会话页常驻功能条：开通会员 / 发送激活码 / 撤销会员 / 恢复会员 / 记一笔 / 常用语。
     * 固定在标题栏下方，聊天记录在它下面的 ScrollView 里滚，功能条不跟着走。
     */
    private fun buildChatBar(dev: String) {
        chatBar.removeAllViews()
        fun row(): LinearLayout {
            val r = LinearLayout(this)
            r.orientation = LinearLayout.HORIZONTAL
            r.setPadding(0, 0, 0, dp(6f))
            chatBar.addView(r)
            return r
        }
        var rr = row()
        fun chip(text: String, fg: Int, bgc: Int, onClick: () -> Unit) {
            val c = tinted(text, fg, bgc)
            c.textSize = 12f
            c.setPadding(dp(11f), dp(7f), dp(11f), dp(7f))
            val lp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            lp.rightMargin = dp(7f)
            rr.addView(c, lp)
            c.setOnClickListener { onClick() }
        }
        chip("开通会员", GREEN, 0x1410B981) { grantDialog(dev) }
        chip("发送激活码", BLUE, 0x14007AFF) { confirmSendCode(dev) }
        chip("撤销会员", RED, 0x14FF3B30) { revokeDialog(dev) }
        chip("恢复会员", GREEN, 0x1410B981) { restoreDialog(dev) }

        rr = row()
        chip("记一笔 ¥19.9", TXT, 0x11606070) {
            recordManual(dev, PRICE)
            toast("已记入账单 ¥" + money(PRICE))
            render()
        }
        chip("常用语", TXT, 0x11606070) { quickReplies(dev) }
        val g = grantsMap().optJSONObject(dev)
        val state = tv(
            if (g != null && g.optString("s") == "revoked") "会员已撤销" else "",
            11, SUB)
        state.gravity = Gravity.CENTER_VERTICAL
        rr.addView(state, LinearLayout.LayoutParams(
            0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

        // 底部发丝分隔线，和下方滚动区分开
        val hair = View(this)
        hair.setBackgroundColor(LINE)
        chatBar.addView(hair, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1))
    }

    /** 常驻条按当前宽度量一次真实高度，好让聊天滚动区正好接在它下面 */
    private fun measureChatBar(): Int {
        val w = resources.displayMetrics.widthPixels
        chatBar.measure(
            View.MeasureSpec.makeMeasureSpec(w, View.MeasureSpec.AT_MOST),
            View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED))
        return chatBar.measuredHeight
    }

    /** 返回上一页：会话 → 客户列表，其他页 → 首页；首页保持不动（不退出程序） */
    private fun goBack() {
        when {
            page == "chat" -> { current = null; page = "customers"; draft = ""; render() }
            page != "dash" -> { page = "dash"; render() }
            else -> {}
        }
    }

    /** 当前是否可以返回上一页（首页不动，不退出程序） */
    private fun canGoBack(): Boolean = page != "dash" || current != null

    /**
     * 屏幕左缘「往内滑」返回上一页（iOS 边缘返回手势）：
     * 只有从左边 24dp 以内按下才算，页面中间随便一拖不会误触发；
     * 拖动时页面跟手右移，松手超过 1/4 屏宽（不足 1/4 时按 72dp）就返回，否则弹回原位。
     */
    override fun dispatchTouchEvent(ev: MotionEvent): Boolean {
        when (ev.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                swipeX = ev.x; swipeY = ev.y
                swipeOn = ev.x <= dp(24f) && canGoBack()
                edgeOn = false
            }
            MotionEvent.ACTION_MOVE -> {
                if (swipeOn) {
                    val dx = ev.x - swipeX
                    val dy = ev.y - swipeY
                    val sw = resources.displayMetrics.widthPixels.toFloat()
                    if (kotlin.math.abs(dy) > dp(16f) && kotlin.math.abs(dy) > kotlin.math.abs(dx)) {
                        // 纵向手势，让列表正常滚动，不再当返回手势
                        swipeOn = false
                        if (edgeOn) { edgeOn = false; sc.translationX = 0f }
                    } else if (dx > dp(6f)) {
                        edgeOn = true
                        sc.translationX = kotlin.math.min(dx, sw * 0.6f)
                        return true
                    }
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                if (edgeOn) {
                    val dx = sc.translationX
                    edgeOn = false; swipeOn = false
                    val th = kotlin.math.max(dp(72f).toFloat(), resources.displayMetrics.widthPixels * 0.25f)
                    if (dx > th) {
                        sc.translationX = 0f
                        goBack()
                    } else {
                        sc.animate().translationX(0f).setDuration(150).start()
                    }
                    return true
                }
                swipeOn = false
            }
        }
        return super.dispatchTouchEvent(ev)
    }

    override fun onBackPressed() {
        if (page == "chat" || page != "dash") { goBack(); return }
        super.onBackPressed()
    }

    private fun renderChat(dev: String) {
        readMark[dev] = System.currentTimeMillis()
        save()

        val list = threadOf(dev)
        val model = list.lastOrNull { it.model.isNotEmpty() && it.from == "buyer" }?.model ?: ""

        // 快捷操作条
        run {
            val paid = paidOf(dev)
            if (paid != null && !grantedAfter(dev, paid.third)) {
                val banner = LinearLayout(this)
                banner.orientation = LinearLayout.HORIZONTAL
                banner.gravity = Gravity.CENTER_VERTICAL
                banner.setPadding(dp(14f), dp(11f), dp(12f), dp(11f))
                val bc = LinearLayout(this)
                bc.orientation = LinearLayout.VERTICAL
                val b1 = tv("待开通 · " + paid.first + " ¥" + money(paid.second), 15, TXT, true)
                val b2 = tv("对方已付款，确认到账后点右侧开通", 12, SUB)
                b2.setPadding(0, dp(3f), 0, 0)
                bc.addView(b1); bc.addView(b2)
                banner.addView(bc, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                val go = tinted("按此档开通", Color.WHITE, GREEN)
                go.textSize = 14f
                go.setOnClickListener { grantNow(dev, paid.first, paid.second) }
                val glp = LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
                glp.leftMargin = dp(12f)
                banner.addView(go, glp)
                banner.background = bg(0xFFFFFFFF.toInt(), 14f)
                banner.elevation = dp(8f).toFloat()
                banner.tag = "pinnedPay"
                val host = sc.parent as? FrameLayout
                val blp = FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
                blp.gravity = Gravity.BOTTOM
                blp.bottomMargin = dp(56f) + 1 + navh + dp(8f)
                blp.leftMargin = dp(12f)
                blp.rightMargin = dp(12f)
                host?.addView(banner, blp)
            }
        }

        // 操作按钮搬进常驻功能条（chatBar），聊天记录滚动时不再消失
        buildChatBar(dev)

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

    private fun dayLabel(ms: Long): String {        val today = startOf(System.currentTimeMillis(), "day")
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
            Wire.KIND_USE -> "会员已开通 · 自动记账"
            Wire.KIND_REVOKE -> "撤销会员"
            Wire.KIND_RESTORE -> "恢复开通"
            Wire.KIND_GRANT -> "直接开通会员"
            Wire.KIND_ACT -> "开通申请 · 待确认"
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

        val payTier = if (m.kind == Wire.KIND_PAY) readTier(m.plan, m.amt, m.text) else null
        if (payTier != null) {
            val head = tv(payTier.first + " · ¥" + money(payTier.second), 15,
                if (mine) Color.WHITE else TXT, true)
            head.setPadding(0, 0, 0, dp(3f))
            box.addView(head)
        }
        val bodyText = when {
            m.kind == Wire.KIND_GRANT -> {
                val t = m.text.trim()
                val jo = try {
                    if (t.startsWith("{")) org.json.JSONObject(t) else null
                } catch (e: Exception) {
                    null
                }
                if (jo == null) t else {
                    val u = jo.optLong("u", 0L)
                    val plan = jo.optString("p", "").orEmpty()
                    "已直接为其开通会员" + (if (plan.isEmpty()) "" else "（" + plan + "）") +
                        "\n到期：" + Pay.fmtDate(u)
                }
            }
            payTier != null -> {
                // 档位已经单列一行，正文只留设备码与交易单号，不重复一遍金额
                m.text.split("\n").filter { it.isNotBlank() && !(it.contains("会员") && (it.contains("¥") || it.contains("元"))) }
                    .joinToString("\n").ifEmpty { m.text }
            }
            m.text.isEmpty() -> "（" + m.model + "）"
            else -> m.text
        }
        val body = tv(bodyText, if (m.kind == Wire.KIND_CODE) 16 else if (payTier != null) 13 else 15,
            if (payTier != null && !mine) SUB else if (mine) Color.WHITE else TXT)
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

    private fun grantDialog(dev: String) {
        val plans = listOf(
            Triple("年会员 · 365 天", 365, 19.9),
            Triple("终身会员 · 永久", 0, 49.9)
        )
        // 对方付过款就把他买的那一档排到第一个上，并标出来，避免开错档
        val paidNow = paidOf(dev)
        val order = if (paidNow != null && paidNow.first.contains("终身")) listOf(1, 0) else listOf(0, 1)
        val labels = order.map { k ->
            val nm = plans[k].first
            if (paidNow != null && nm.startsWith(paidNow.first))
                nm + "（已付 ¥" + money(paidNow.second) + "）"
            else nm
        }
        iosSheet("确认收款 · 直接开通 · " + dev, labels) { oi ->
            val i = order[oi]
            val (name, days, price) = plans[i]
            val until = if (days == 0) Pay.LIFETIME
            else System.currentTimeMillis() + days * 86400000L
            iosAlert(
                "开通 " + name,
                "$dev\n\n确认已收到 ¥" + money(price) +
                    "？开通后对方 App 联网几秒内自动变成会员，不需要再输激活码。\n\n到期：" +
                    Pay.fmtDate(until),
                listOf(
                    Triple("确认开通", false) {
                        run {
                            val planName = name.substringBefore(" ·")
                            push(
                                dev, Wire.KIND_GRANT,
                                "已为你开通 " + name + "，到期 " + Pay.fmtDate(until),
                                Wire.grantBody(dev, planName, until)
                            )
                            rememberGrant(dev, planName, until)
                        }
                        recordManual(dev, price, name.substringBefore(" ·"))
                        toast("已开通 " + name + "，并记一笔 ¥" + money(price))
                    },
                    Triple("取消", true) {}
                )
            )
        }
    }

    private fun confirmSendCode(dev: String) {
        val code = Pay.makeCode(dev)
        iosAlert("发送激活码", "$dev\n\n$code\n\n只发送这串纯码，客户粘贴进 App 会自动识别并激活。请先确认已收到对应套餐的款（年会员 19.9 / 终身会员 49.9）。",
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
                    run {
                        val txt = "作者已撤销本机的会员授权。如需恢复，请在会话里联系作者。"
                        push(dev, Wire.KIND_REVOKE, txt, Wire.revokeBody(dev, txt))
                        markGrantState(dev, "revoked")
                    }
                }
            ))
    }

    /// 恢复会员 = 按原档位重新下发一次带签名的开通报文。
    /// 以前「恢复」只发一个不带档位的 restore，客户端把撤销标记清掉了、可到期时间还是 0，
    /// 所以用户那边看着还是免费版。重新开通一次才是真的恢复。
    private fun restoreDialog(dev: String) {
        val g = grantsMap().optJSONObject(dev)
        // 旧版本开通时没记账（没有 p/u），就从会话里最近一条「直接开通会员」记录推断档位
        var plan = g?.optString("p").orEmpty()
        var until = g?.optLong("u") ?: 0L
        if (plan.isEmpty() || until == 0L) {
            val last = msgs.filter { it.device == dev && it.kind == Wire.KIND_GRANT }.maxByOrNull { it.time }
            if (last != null) {
                if (plan.isEmpty()) plan = if (last.text.contains("终身")) "终身会员" else "年会员"
                if (until == 0L) until = if (plan.contains("终身")) Pay.LIFETIME else System.currentTimeMillis() + 365 * 86400000L
            }
        }
        if (plan.isEmpty()) {
            grantDialog(dev)
            return
        }
        if (until <= System.currentTimeMillis()) {
            until = if (plan.contains("终身")) Pay.LIFETIME else System.currentTimeMillis() + 365 * 86400000L
        }
        iosAlert("恢复 " + dev + " 的会员", "$dev\n\n原档位：" + plan + "\n到期：" + Pay.fmtDate(until) +
            "\n\n恢复后对方 App 联网几秒内自动变回会员，不需要输激活码。",
            listOf(
                Triple("取消", true) {},
                Triple("确认恢复", false) {
                    run {
                        push(
                            dev, Wire.KIND_GRANT,
                            "已为你恢复 " + plan + "，到期 " + Pay.fmtDate(until),
                            Wire.grantBody(dev, plan, until)
                        )
                        rememberGrant(dev, plan, until)
                        toast("已恢复 " + plan)
                    }
                }
            ))
    }

    private fun quickReplies(dev: String) {
        val items = listOf(
            "请把「会员」页显示的设备码发我，我按设备码生成激活码。",
            "已收到付款，激活码已发你。在 App「会员」页点「已有激活码 · 去激活」，直接粘贴即可，会自动识别并激活。",
            "会员两档：年会员 19.9 元（365 天）、终身会员 49.9 元（一次买断，后续版本免费升级）。",
            "激活码对设备码一对一，换机需要重新购买。"
        )
        iosSheet("常用语", items) { i -> push(dev, Wire.KIND_CHAT, items[i]) }
    }

    private fun push(dev: String, kind: String, text: String, wire: String = "") {
        val m = SMsg("s" + System.currentTimeMillis(), System.currentTimeMillis(), kind, dev, text, "", "seller")
        msgs.add(m)
        save()
        render()
        Thread {
            val ok = Wire.sendToBuyer(dev, kind, if (wire.isEmpty()) text else wire)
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
        val sub = tv("客户激活成功自动按套餐记账 · 共 ${ledger.size} 笔", 13, SUB)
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
                val tag = if (x.src == "auto") "激活自动记账" else "手动补记"
                val planTxt = if (x.plan.isEmpty()) "" else " · " + x.plan
                col.addView(tv(fmtFull(x.time) + " · " + tag + planTxt, 12, SUB))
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

    private fun appVersion(): String = try {
        packageManager.getPackageInfo(packageName, 0).versionName ?: ""
    } catch (e: Exception) {
        ""
    }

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
            Triple("版本", appVersion(), null),
            Triple("会员价格", "年卡¥19.9 / 终身¥49.9", null),
            Triple("通道状态", if (online) "在线" else "离线", null)
        ))

        val tip = tv("客户在 App 里激活成功的一刻，会自动回报一条 use 消息，本机按客户买的套餐（年会员 19.9 / 终身会员 49.9）自动记一笔。旧版客户端不会回报，可用「手动记一笔」补录。",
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
                0 -> { // 工作台：同心圆靶心
                    val c0 = p.color
                    canvas.drawCircle(cx, cy, s * 0.46f, p)
                    if (solid) {
                        p.color = 0xFFFFFFFF.toInt()
                        canvas.drawCircle(cx, cy, s * 0.27f, p)
                        p.color = c0
                    }
                    canvas.drawCircle(cx, cy, if (solid) s * 0.12f else s * 0.17f, p)
                }
                1 -> { // 客户：三五条线
                    val lw = s * 0.86f
                    val gap = s * 0.30f
                    for (i in 0..2) {
                        val yy = cy - gap + i * gap
                        val ww = if (i == 0) lw else lw * 0.82f
                        canvas.drawLine(cx - lw / 2f, yy, cx - lw / 2f + ww, yy, p)
                    }
                }
                2 -> { // 记账：¥
                    val hh = s * 0.36f
                    canvas.drawLine(cx - hh, cy - s * 0.40f, cx, cy - s * 0.02f, p)
                    canvas.drawLine(cx + hh, cy - s * 0.40f, cx, cy - s * 0.02f, p)
                    canvas.drawLine(cx, cy - s * 0.02f, cx, cy + s * 0.40f, p)
                    canvas.drawLine(cx - hh, cy - s * 0.06f, cx + hh, cy - s * 0.06f, p)
                    canvas.drawLine(cx - hh, cy + s * 0.12f, cx + hh, cy + s * 0.12f, p)
                }
                3 -> { // 发码：票券
                    val r = RectF(cx - s * 0.50f, cy - s * 0.32f, cx + s * 0.50f, cy + s * 0.32f)
                    canvas.drawRoundRect(r, s * 0.16f, s * 0.16f, p)
                    val c0 = p.color
                    p.style = Paint.Style.STROKE
                    if (solid) p.color = 0xFFFFFFFF.toInt()
                    val dash = s * 0.10f
                    var yy = cy - s * 0.20f
                    while (yy < cy + s * 0.20f) {
                        canvas.drawLine(cx, yy, cx, minOf(yy + dash, cy + s * 0.20f), p)
                        yy += dash * 2f
                    }
                    p.color = c0
                }
                else -> { // 我的：三点
                    for (i in -1..1) {
                        canvas.drawCircle(cx + i * s * 0.30f, cy, s * 0.10f, p)
                    }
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
