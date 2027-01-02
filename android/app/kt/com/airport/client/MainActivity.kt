package com.airport.client

import android.app.Activity
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.text.Editable
import android.text.TextWatcher
import android.net.Uri
import android.net.VpnService
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.os.Handler
import android.os.Looper
import android.text.InputType
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.widget.CheckBox
import android.widget.EditText
import android.widget.ImageView
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class MainActivity : Activity(), FetchHub.Sink, SpeedTest.Sink {

    private var content: LinearLayout? = null
    /** 全屏底景（Liquid Glass 的可折射层），切深浅色时重画 */
    private var backdrop: GlassBackdrop? = null
    private var navBar: View? = null
    private var navItems: Array<TextView> = arrayOf()
    private var tabIcons: Array<TabIcon> = arrayOf()
    /** 设置页「联系客服」那一行的未读红点（页面重建后重新绑定） */
    private var serviceDot: View? = null
    /** 设置页「检查更新」标题右缘的红点（有新版本没看过才亮，页面重建后重新绑定） */
    private var updDotCard: View? = null
    private var page = 0
    private var chatOpen = false
    /** 启动免责声明门槛窗口（gate），随 Activity 销毁一起收掉 */
    private var legalDlg: android.app.Dialog? = null
    private var pollAlive = false
    private var chatList: LinearLayout? = null
    private var chatSince: Long = 0L
    private val chatMsgs = ArrayList<Wire.Msg>()
    private var subOpen = false
    private var inFloatPage = false

    private var floatPreview: LinearLayout? = null
    private var previewText: TextView? = null
    private var previewDot: View? = null
    private var ovState: TextView? = null
    private var ovNode: TextView? = null
    private var ovMeta: TextView? = null
    private var ovSpeed: TextView? = null
    private var ovDur: TextView? = null
    private var ovDown: TextView? = null
    private var ovUp: TextView? = null
    private var ovInfo: TextView? = null
    private var ovSummary: TextView? = null
    private var ovTestBtn: TextView? = null
    private var ovTestPanel: LinearLayout? = null
    private var ovTestNum: TextView? = null
    private var ovTestSub: TextView? = null
    private var ovTestFill: View? = null
    private var ovTestRest: View? = null
    private var ovTestRes: TextView? = null
    private var speedTesting = false
    @Volatile private var speedStopReq = false
    private var speedStopAt = 0
    private var btnToggle: TextView? = null
    private var ovQuota: TextView? = null   // 免费版额度：贴在「启动代理」下面一行
    private var regionHost: LinearLayout? = null

    private var nodeList: LinearLayout? = null
    private var nodeHead: TextView? = null
    private var testBtn: TextView? = null
    private var testBar: ProgressBar? = null
    private var testPct: TextView? = null
    private var testStage: TextView? = null
    private var progBox: View? = null
    private val rowSpeed = HashMap<String, TextView>()
    private val rowDelay = HashMap<String, TextView>()
    private val rowBox = HashMap<String, View>()

    private var bar: FillButton? = null
    private var fetchBtn: FillButton? = null
    private var headState: TextView? = null
    private var fetchGuide: View? = null
    private var guideHolder: LinearLayout? = null
    private var fetchLogWrap: View? = null
    private var fetchProgRow: View? = null
    private var fetchStageView: View? = null
    private var fetchPct: TextView? = null
    private var fetchStage: TextView? = null
    private var logBox: LinearLayout? = null
    private var logScroll: ScrollView? = null
    private var curPct = 0
    private var curStage = "等待开始"
    private var fetchTime: TextView? = null
    /** 获取页「筛选模式」下面那段两模式说明：开始获取后整段收回，按钮上移，把屏幕让给进度和日志 */
    private var fetchModeHint: TextView? = null

    /** 秒数转 分:秒（00:00），全程统一这个格式 */
    private fun mmss(sec: Int): String {
        val s = if (sec < 0) 0 else sec
        return String.format(Locale.ROOT, "%02d:%02d", s / 60, s % 60)
    }

    /** 获取页的计时：点按钮那一刻就开始走，按 分:秒 显示；跑完停在总用时 */
    private val fetchTick = object : Runnable {
        override fun run() {
            val v = fetchTime ?: return
            if (!v.isAttachedToWindow) {
                fetchTime = null
                return
            }
            if (FetchHub.running) {
                val st = FetchHub.startedAt
                val s = if (st > 0) ((System.currentTimeMillis() - st) / 1000).toInt() else 0
                v.text = "已用 " + mmss(s)
            } else if (FetchHub.lastSeconds > 0) {
                v.text = "用时 " + mmss(FetchHub.lastSeconds)
            } else {
                v.text = ""
            }
            // 常驻轮询：点击获取时由构建函数重建这一页，若计时器在空闲态就停掉，开跑后就不会再走
            ui.postDelayed(this, 500)
        }
    }

    private var subLink: EditText? = null
    private var usageView: TextView? = null

    private var nodes: MutableList<Node> = ArrayList()
    private val ui = Handler(Looper.getMainLooper())
    private var bannerView: TextView? = null
    private var bannerHide: Runnable? = null

    private var sortSpeed = true
    private var regionSig = ""
    private var hl = ""
    private var groupBy = false
    private val speedDone = HashSet<String>()
    private val delayDone = HashSet<String>()

    // ---------------- 主题色 ----------------
    // ---- 对齐 iOS HIG 系统语义色（浅色 / 深色两套） ----
    private val TAG_CHAT_ALERT = "chatAlertBar"
    private val BG: Int get() = if (Theme.dark) 0xFF000000.toInt() else 0xFFF2F2F7.toInt()        // systemGroupedBackground
    private val CARD: Int get() = if (Theme.dark) 0xFF1C1C1E.toInt() else 0xFFFFFFFF.toInt()      // secondarySystemGroupedBackground
    private val CARD2: Int get() = if (Theme.dark) 0xFF3A3A3C.toInt() else 0xFFE5E5EA.toInt()     // systemGray5（填充灰）
    private val TXT: Int get() = if (Theme.dark) 0xFFFFFFFF.toInt() else 0xFF000000.toInt()       // label
    private val SUB: Int get() = if (Theme.dark) 0xFF98989F.toInt() else 0xFF8A8A8E.toInt()       // secondaryLabel
    private val ACCENT: Int get() = if (Theme.dark) 0xFF0A84FF.toInt() else 0xFF007AFF.toInt()    // systemBlue
    private val GREEN: Int get() = if (Theme.dark) 0xFF30D158.toInt() else 0xFF34C759.toInt()     // systemGreen
    private val RED: Int get() = if (Theme.dark) 0xFFFF453A.toInt() else 0xFFFF3B30.toInt()       // systemRed
    private val ORANGE: Int get() = if (Theme.dark) 0xFFFF9F0A.toInt() else 0xFFFF9500.toInt()    // systemOrange
    private val WARN: Int get() = if (Theme.dark) 0xFFFF9F0A.toInt() else 0xFFC93400.toInt()      // systemOrange/深橙
    private val LINE: Int get() = if (Theme.dark) 0xFF38383A.toInt() else 0xFFC6C6C8.toInt()      // separator
    private val NAVBG: Int get() = if (Theme.dark) 0xFF1C1C1E.toInt() else 0xFFF9F9F9.toInt()     // barBackground
    private val LOGBG: Int get() = if (Theme.dark) 0xFF1C1C1E.toInt() else 0xFFF2F2F7.toInt()
    private val DISABLED: Int get() = if (Theme.dark) 0xFF2C2C2E.toInt() else 0xFFE5E5EA.toInt()  // systemGray5
    private val DISABLED_TXT: Int get() = if (Theme.dark) 0xFF8E8E93.toInt() else 0xFFAEAEB2.toInt()

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        Theme.apply(this)
        try {
            window.statusBarColor = BG
            window.navigationBarColor = BG
            if (!Theme.dark) window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
        } catch (ignored: Exception) {
        }
        FetchHub.attach(this)
        SpeedTest.attach(this)
        // 后台守护进程（ChatWatch）应用了开通 / 撤销 / 恢复之后广播一声，这里立刻重画
        try {
            val f = android.content.IntentFilter(Auth.ACTION_AUTH)
            if (android.os.Build.VERSION.SDK_INT >= 33)
                registerReceiver(authRx, f, Context.RECEIVER_NOT_EXPORTED)
            else
                registerReceiver(authRx, f)
        } catch (ignored: Throwable) {
        }
        // 内核选项（DNS / 嗅探 / IPv6）跟着设置走，抓取与建连都用最新值
        Kernel.applyPrefs(this)
        nodes = Nodes.load(this)
        Thread {
            try {
                Rules.ensure(this)
            } catch (ignored: Throwable) {
            }
        }.start()
        // 启动体检订阅源：内置源挂了自动从补充池补齐，保证抓取时手里有 16~20 个可用源
        Fetch.loadUsable(this)
        Thread {
            try {
                val note = Fetch.checkSources(this) { msg -> android.util.Log.i("AirPort-Sources", msg) }
                android.util.Log.i("AirPort-Sources", "源体检结果：$note")
                if (Fetch.usableSources().size < Fetch.SRC_MIN) {
                    runOnUiThread { android.widget.Toast.makeText(this, "可用订阅源 ${Fetch.usableSources().size} 个，补充池已试完", android.widget.Toast.LENGTH_LONG).show() }
                }
            } catch (ignored: Throwable) {
            }
        }.apply { isDaemon = true }.start()
        buildUi()
        // 每次启动都要求阅读并同意免责声明：只有点了「同意并继续」才放行，
        // 点「不同意并退出」不算同意，下次再点图标进来仍然要弹。
        if (!legalAccepted) showLegal(true)
        refreshOverview()
        renderNodes()
        startTicker()
        checkRevoke()
        if (Prefs.floatSpeed(this) && AirportService.active && !NetFloat.showing()) {
            if (NetFloat.canFloat(this)) NetFloat.show(this) else Prefs.setFloatSpeed(this, false)
        }
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 2001)
            } catch (ignored: Exception) {
            }
        }
        // 后台消息守卫：App 不在前台时，作者回复也能弹通知、并留下未读红点
        ChatWatch.start(this)
        if (intent?.getBooleanExtra("openChat", false) == true) {
            intent.removeExtra("openChat")
            legalAccepted.let { if (it) openChat() }
        }
    }

    /** 点通知进来时进程通常还活着，singleTask 走这里而不是 onCreate；不接就会只停在概览 */
    override fun onNewIntent(intent: Intent?) {
        super.onNewIntent(intent)
        if (intent != null) setIntent(intent)
        if (intent?.getBooleanExtra("openChat", false) == true) {
            intent.removeExtra("openChat")
            if (legalAccepted) ui.postDelayed({ openChat() }, 350L)
        }
    }

    override fun onResume() {
        super.onResume()
        ChatWatch.appVisible = true
        pollAlive = true
        checkRevoke()
        ui.removeCallbacks(rvTick)
        if (pollAlive) ui.postDelayed(rvTick, 15000L)
        runAutoTasks()
        checkUpdateSilent()      // 有新版本：tab 与设置页亮红点（6 小时最多问一次）
        syncKeepAwake()
        resumeInstallIfGranted()
        checkWatchHealth()
        if (AirportService.active) {
            if (Prefs.floatSpeed(this) && NetFloat.canFloat(this) && !NetFloat.showing()) NetFloat.show(this)
        } else if (NetFloat.showing() && !inFloatPage) {
            NetFloat.hide()
        }
    }

    /**
     * 后台消息自检：看守护进程最近一次拉取时间。
     * 若 App 在后台待了很久而拉取记录没更新，说明系统把进程冻住了，
     * 设置页就地给出「省电策略改为无限制」的可执行指引。
     */
    private fun checkWatchHealth() {
        try {
            val sp = getSharedPreferences("chatwatch", MODE_PRIVATE)
            val last = sp.getLong("lastPoll", 0L)
            if (last <= 0L) return
            val gap = System.currentTimeMillis() - last
            val bgAt = Prefs.watchLeaveAt(this)
            val stayed = if (bgAt > 0L) System.currentTimeMillis() - bgAt else 0L
            if (stayed > 3 * 60_000L && gap > 3 * 60_000L) Prefs.setWatchStalled(this, true)
            if (gap < 60_000L) Prefs.setWatchStalled(this, false)
        } catch (t: Throwable) {
        }
    }

    private fun watchHealth(): Pair<Boolean, String> {
        val stalled = Prefs.watchStalled(this)
        val sp = getSharedPreferences("chatwatch", MODE_PRIVATE)
        val last = sp.getLong("lastPoll", 0L)
        val mins = if (last > 0L) (System.currentTimeMillis() - last) / 60_000L else -1L
        val tail = when {
            mins in 0..1 -> "刚刚同步过"
            mins in 0..120 -> "最近一次同步 " + mins + " 分钟前"
            else -> "尚未同步"
        }
        return if (stalled) Pair(false, "可能被系统限流 \u00b7 " + tail) else Pair(true, "正常 \u00b7 " + tail)
    }

    /** 从下行报文里取字段（授权/撤销都带作者签名） */
    private fun sigField(text: String, k: String): String {
        return try {
            val s = text.trim()
            if (!s.startsWith("{")) "" else org.json.JSONObject(s).optString(k, "")
        } catch (e: Exception) {
            ""
        }
    }

    /** 商家端「撤销会员」指令：真正的校验与落库在 Auth 里，前台后台共用一套 */
    private fun applyRevoke(ts: Long, text: String) {
        if (!Auth.revoke(this, text)) return
        toast("会员授权已被作者撤销")
        try {
            refreshOverview()
            if (!subOpen) switchPage(page)
        } catch (ignored: Throwable) {
        }
    }

    /** 作者恢复开通：解除撤销标记，真正的开通以随后到达的签名授权为准 */
    private fun applyRestore(ts: Long, text: String) {
        if (!Auth.restore(this, text)) return
        toast("作者已解除撤销，正在为你开通会员…")
        try {
            refreshOverview()
            if (!subOpen) switchPage(page)
        } catch (ignored: Throwable) {
        }
    }

    /** 作者「确认收款 · 直接开通」：只认作者私钥签名的授权，明文一律不认 */
    private fun applyGrant(text: String) {
        if (!Auth.grant(this, text)) return
        val until = Prefs.proUntil(this)
        toast("作者已为你开通会员 · " + Pay.fmtDate(until))
        try {
            refreshOverview()
            if (!subOpen) switchPage(page)
        } catch (ignored: Throwable) {
        }
    }

    /** 提交激活申请后立刻盯一次下行，作者开通后几秒内自动变会员 */
    private fun startGrantWatch() {
        checkRevoke()
    }

    /** 后台把授权指令应用完了：把概览 / 会员页就地刷新，不用等用户退出重进 */
    private val authRx = object : android.content.BroadcastReceiver() {
        override fun onReceive(c: Context?, i: Intent?) {
            runOnUiThread {
                try {
                    refreshOverview()
                    if (!subOpen) switchPage(page)
                } catch (ignored: Throwable) {
                }
            }
        }
    }

    private val rvBusy = java.util.concurrent.atomic.AtomicBoolean(false)

    /** 前台常驻心跳：每 15 秒看一次下行的授权/撤销指令，作者一操作就实时生效 */
    private val rvTick = object : Runnable {
        override fun run() {
            if (isFinishing || isDestroyed) return
            checkRevoke()
            ui.postDelayed(this, 15000L)
        }
    }

    /** 静默拉一次下行消息，只看有没有撤销指令（聊天页之外也能生效） */
    private fun checkRevoke() {
        if (rvBusy.getAndSet(true)) return
        val dev = Prefs.deviceCode(this)
        Thread {
            try {
                val since = Prefs.rvSince(this)
                val (msgs, last) = Wire.fetchFromSeller(dev, since)
                if (last > since) Prefs.setRvSince(this, last)
                // 作者在客服里回了新消息：tab 出红点 + 一条系统通知
                val seenChat = Prefs.chatSeen(this)
                val fresh = msgs.filter {
                    it.kind == Wire.KIND_CHAT && it.from != "me" && it.time > seenChat
                }
                if (fresh.isNotEmpty() && !chatOpen) ui.post { markUnread(fresh.last().text) }
                val evs = msgs.filter {
                    it.kind == Wire.KIND_REVOKE || it.kind == Wire.KIND_RESTORE || it.kind == Wire.KIND_GRANT
                }.sortedBy { it.time }
                if (evs.isNotEmpty()) ui.post {
                    for (e in evs) when (e.kind) {
                        Wire.KIND_REVOKE -> applyRevoke(e.time, e.text)
                        Wire.KIND_RESTORE -> applyRestore(e.time, e.text)
                        Wire.KIND_GRANT -> applyGrant(e.text)
                    }
                }
            } catch (ignored: Throwable) {
            } finally {
                rvBusy.set(false)
            }
        }.start()
    }

    /** 作者有新回复：设置 tab 上点红点，再发一条系统通知（同一分钟只发一次） */
    private fun markUnread(text: String) {
        tabIcons.getOrNull(3)?.badge = true
        Prefs.setChatUnread(this, true)
        // 正在看设置目录时，把「联系客服」那一行的红点就地补上（不重建整页，避免列表跳回顶部）
        if (page == 3) serviceDot?.visibility = View.VISIBLE
        // 停在概览页时，把首屏提醒条补到最上面（只插一条，不整页重建）
        if (page == 0) ui.post { overviewAlertUp() }
        val now = System.currentTimeMillis()
        if (now - Prefs.chatNotifyAt(this) < 60_000L) return
        Prefs.setChatNotifyAt(this, now)
        try {
            val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            if (Build.VERSION.SDK_INT >= 26) {
                nm.createNotificationChannel(
                    NotificationChannel("chat", "作者回复", NotificationManager.IMPORTANCE_DEFAULT)
                )
            }
            val body = if (text.length > 48) text.substring(0, 48) + "…" else text
            val open = Intent(this, MainActivity::class.java).apply {
                flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
            }
            val pi = PendingIntent.getActivity(
                this, 911, open,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, "chat")
            else @Suppress("DEPRECATION") Notification.Builder(this)
            b.setSmallIcon(android.R.drawable.stat_notify_chat)
                .setContentTitle("AirPort 客服回复了你")
                .setContentText(body)
                .setStyle(Notification.BigTextStyle().bigText(body))
                .setAutoCancel(true)
                .setContentIntent(pi)
            nm.notify(911, b.build())
        } catch (ignored: Throwable) {
        }
    }

    override fun onPause() {
        Prefs.setWatchLeaveAt(this, System.currentTimeMillis())
        ChatWatch.appVisible = false
        pollAlive = false
        ui.removeCallbacks(rvTick)
        super.onPause()
    }

    override fun onDestroy() {
        try { unregisterReceiver(authRx) } catch (ignored: Throwable) {
        }
        pollAlive = false
        ui.removeCallbacks(rvTick)

        FetchHub.detach(this)
        SpeedTest.detach(this)
        // ticker 是无限自 post 的 runnable，不在这里清掉会一直持有 Activity 造成泄漏
        ui.removeCallbacksAndMessages(null)
        chatOpen = false
        // 旋转/重建时把门槛窗口收掉，新 Activity 会按 legalAccepted 重新判断是否再弹
        try {
            val d = legalDlg
            if (d != null && d.isShowing) d.dismiss()
        } catch (ignored: Throwable) {
        }
        legalDlg = null
        super.onDestroy()
    }

    override fun onBackPressed() {
        // 设置二级页先退回目录
        if (page == 3 && setSub != 0) {
            setSub = 0
            switchPage(3)
            return
        }
        if (subOpen) {
            subOpen = false
            switchPage(3)
            return
        }
        super.onBackPressed()
    }

    // ---------------- 绘制工具 ----------------

    private fun dp(v: Float): Int = (v * resources.displayMetrics.density + 0.5f).toInt()

    /**
     * 全端唯一的底面工厂：颜色语义不变，材质统一换成 Liquid Glass。
     * 传进来的 CARD 是"玻璃面"、CARD2 是"内嵌灰底"、带透明度的色是"着色玻璃"、
     * 不透明语义色（系统蓝/红/白）是"彩色实心玻璃"——同一套光照，不同的体积色。
     */
    private fun bg(color: Int, radius: Float): android.graphics.drawable.Drawable {
        val a = (color ushr 24) and 0xFF
        val kind = when {
            color == Color.TRANSPARENT && a == 0 -> 3
            color == CARD -> 0
            color == CARD2 -> 1
            a < 255 -> 0
            else -> 2
        }
        val tint = if (kind == 0) Color.TRANSPARENT else color
        return GlassFactory.panel(this, tint, kind, radius)
    }

    private fun bgStroke(color: Int, radius: Float, stroke: Int, w: Float): android.graphics.drawable.Drawable {
        val a = (color ushr 24) and 0xFF
        val kind = if (a < 255 || color == CARD) 0 else if (color == CARD2) 1 else 2
        val tint = if (kind == 0) Color.TRANSPARENT else color
        return PanelDrawable(tint, kind, dp(radius).toFloat(), stroke, dp(w).toFloat())
    }

    private fun tv(text: String, size: Int, color: Int, bold: Boolean = false, exact: Float = 0f): TextView {
        val t = TextView(this)
        t.text = text
        // 字号阶梯（HIG）：整端抬一档 —— 说明字不能低于 12.5，正文 15→16，标题 17→18；
        // 18 以上已经够大，不再往上顶，避免大标题把卡片撑开
        val s = if (exact > 0f) exact else when {
            size <= 11 -> 12.5f
            size >= 18 -> size.toFloat()
            else -> (size + 1).toFloat()
        }
        t.textSize = s
        t.setTextColor(color)
        if (bold) t.setTypeface(null, 1)
        return t
    }

    private fun lp(w: Int, h: Int): LinearLayout.LayoutParams = LinearLayout.LayoutParams(w, h)

    /** 列表用的单行文字：按绝对基线摆放（TextView 各自居中会让不同字号的上下两行错开几像素） */
    private fun nodeLine(text: String, size: Int, color: Int, bold: Boolean, baseLocal: Float, h: Float, end: Boolean): TextView {
        val t = tv(text, size, color, bold)
        t.includeFontPadding = false
        t.maxLines = 1
        t.ellipsize = android.text.TextUtils.TruncateAt.END
        val pad = (dp(baseLocal) + t.paint.fontMetrics.ascent).toInt()
        t.setPadding(0, if (pad > 0) pad else 0, 0, 0)
        t.gravity = (if (end) Gravity.END else Gravity.START) or Gravity.TOP
        t.layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(h))
        return t
    }

    /** 页首大标题：iOS Large Title，34pt Bold + 轻微负字距 */
    private fun pageTitle(text: String): TextView {
        val t = tv(text, 34, TXT, true)
        t.letterSpacing = -0.015f
        t.setPadding(0, dp(2f), 0, dp(10f))
        return t
    }

    /** 分组小标题：13pt 次要色，iOS grouped 列表的分隔标题 */
    private fun sectionHeader(text: String): TextView {
        val t = tv(text, 13, SUB)
        t.setPadding(dp(2f), dp(14f), dp(2f), dp(8f))
        return t
    }

    /** 0.5dp 发丝分隔线 */
    private fun hairline(leftInset: Float = 0f): View {
        val v = View(this)
        v.setBackgroundColor(LINE)
        val h = Math.max(1, dp(0.5f))
        val lp = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, h)
        lp.leftMargin = dp(leftInset)
        v.layoutParams = lp
        return v
    }

    /** 把语义色按比例叠到底色上，做出 iOS 的淡色 tint 底 */
    private fun tintOn(base: Int, color: Int, a: Float): Int {
        val br = (base shr 16) and 0xFF
        val bg2 = (base shr 8) and 0xFF
        val bb = base and 0xFF
        val cr = (color shr 16) and 0xFF
        val cg = (color shr 8) and 0xFF
        val cb = color and 0xFF
        val r = (cr * a + br * (1 - a)).toInt()
        val g = (cg * a + bg2 * (1 - a)).toInt()
        val b = (cb * a + bb * (1 - a)).toInt()
        return (0xFF shl 24) or (r shl 16) or (g shl 8) or b
    }

    /** 按下即反馈：0.97 缩放 + 100ms 减速曲线，松手回弹（iOS 手感，不等抬手才响应） */
    private fun pressable(v: View) {
        v.setOnTouchListener { view, e ->
            when (e.actionMasked) {
                MotionEvent.ACTION_DOWN -> view.animate().scaleX(0.97f).scaleY(0.97f)
                    .setDuration(110)
                    .setInterpolator(android.view.animation.DecelerateInterpolator()).start()

                MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> view.animate().scaleX(1f).scaleY(1f)
                    .setDuration(170)
                    .setInterpolator(android.view.animation.DecelerateInterpolator()).start()
            }
            false
        }
    }

    private fun button(text: String, bgColor: Int, textColor: Int): TextView {
        val t = tv(text, 16, textColor, true)
        t.gravity = Gravity.CENTER
        t.includeFontPadding = false
        // iOS 胶囊：圆角给到远超半高，GradientDrawable 会夹到控件半高，两端就是真半圆
        t.background = bg(bgColor, 99f)
        t.setPadding(dp(16f), dp(13f), dp(16f), dp(13f))
        t.minHeight = dp(44f)
        pressable(t)
        return t
    }

    private fun smallBtn(text: String, bgColor: Int, textColor: Int): TextView {
        val t = tv(text, 13, textColor, true)
        t.gravity = Gravity.CENTER
        t.background = bg(bgColor, 99f)
        // HIG accessibility.md / buttons.md：可点控件命中区至少 44x44 pt
        t.minimumHeight = dp(44f)
        t.minimumWidth = dp(44f)
        t.setPadding(dp(14f), 0, dp(14f), 0)
        pressable(t)
        return t
    }

    /** 二级页里的可点条目：左标题（可带一行小字），右「›」，和设置首页的行样式统一 */
    private class Entry(val root: View, val sub: TextView?)

    private fun entry(title: String, sub: String?, onTap: () -> Unit): Entry {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(0, dp(6f), 0, dp(6f))
        row.minimumHeight = dp(44f)          // HIG：行级命中区 ≥44pt
        val colv = LinearLayout(this)
        colv.orientation = LinearLayout.VERTICAL
        colv.addView(tv(title, 15, TXT, true))
        val s: TextView? = if (sub == null) null else tv(sub, 11, SUB)
        if (s != null) {
            s.setPadding(0, dp(3f), 0, 0)
            colv.addView(s)
        }
        row.addView(colv, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(tv("\u203a", 22, SUB, true))
        row.setOnClickListener { onTap() }
        pressable(row)
        return Entry(row, s)
    }

    private fun card(inner: View, pad: Float): View {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bg(CARD, 16f)
        val p = dp(pad)
        box.setPadding(p, p, p, p)
        box.addView(inner)
        return box
    }

    private fun scroll(inner: View): ScrollView {
        val s = ScrollView(this)
        s.isVerticalScrollBarEnabled = false
        s.addView(inner)
        return s
    }

    private fun gap(v: View, top: Float = 10f): View {
        val p = lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        p.topMargin = dp(top)
        v.layoutParams = p
        return v
    }

    private fun edit(hint: String, multiline: Boolean = false): EditText {
        val e = EditText(this)
        e.hint = hint
        e.textSize = 14f
        e.setTextColor(TXT)
        e.setHintTextColor(SUB)
        e.background = bgStroke(CARD2, 10f, LINE, 1f)
        e.setPadding(dp(12f), dp(10f), dp(12f), dp(10f))
        e.inputType = if (multiline)
            InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE
        else InputType.TYPE_CLASS_TEXT
        if (multiline) e.minLines = 3
        return e
    }

    // ---------------- 主框架 ----------------

    private fun buildUi() {
        val root = LinearLayout(this)
        root.orientation = LinearLayout.VERTICAL
        root.setBackgroundColor(Color.TRANSPARENT)   // 底色交给 GlassBackdrop，玻璃才透得出东西
        root.fitsSystemWindows = true

        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        head.setPadding(dp(16f), dp(12f), dp(16f), dp(4f))
        // 左上角标志：和电脑端、桌面图标同一枚（深空墨蓝 squircle + 白色节点脉冲）
        val logo = android.widget.ImageView(this)
        logo.setImageResource(R.mipmap.ic_launcher_fg)
        logo.scaleType = android.widget.ImageView.ScaleType.FIT_CENTER
        val logoLp = LinearLayout.LayoutParams(dp(30f), dp(30f))
        logoLp.rightMargin = dp(8f)
        head.addView(logo, logoLp)
        head.addView(tv("AirPort", 17, TXT, true), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        // 右上角「获取中 xx%」胶囊：点一下回到获取页看进度
        val hs = tv("", 12, Color.WHITE, true)
        hs.gravity = Gravity.CENTER
        hs.setPadding(dp(10f), dp(5f), dp(10f), dp(5f))
        hs.visibility = View.GONE
        hs.background = bg(ACCENT, 9f)
        hs.setOnClickListener {
            if (page != 2) switchPage(2)
        }
        headState = hs
        val hsLp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        hsLp.rightMargin = dp(10f)
        head.addView(hs, hsLp)
        val verName = try { packageManager.getPackageInfo(packageName, 0).versionName ?: "" } catch (e: Exception) { "" }
        val verTv = tv(verName, 12, SUB)
        // HIG accessibility.md：任何可点目标命中区不小于 44x44 pt。
        // 版本号是连点七下才进隐藏设置，但仍然是可点控件，撑到 44dp、文字居中，视觉位置不动。
        verTv.gravity = Gravity.CENTER
        verTv.minimumHeight = dp(44f)
        verTv.setPadding(dp(8f), 0, dp(8f), 0)
        var verTaps = 0
        var verLast = 0L
        verTv.setOnClickListener {
            val now = System.currentTimeMillis()
            if (now - verLast > 1200) verTaps = 0
            verLast = now
            verTaps++
            if (verTaps >= 7) {
                verTaps = 0
                Prefs.resetFreeUsed(this)
                Prefs.setFreeExpired(this, false)
                usageView?.text = usageLine()
                toast("今日试用次数已重置")
            }
        }
        head.addView(verTv)
        root.addView(head)

        val c = LinearLayout(this)
        c.orientation = LinearLayout.VERTICAL
        root.addView(c, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        content = c

        // 底部工具栏：照 iOS「文件」App 的浮起胶囊工具栏做
        // 外层透明留白（左右 16dp、底部 10dp）；内层是一枚浮起的胶囊容器，
        // 四个子项等分铺满，选中项在容器内用灰色药丸子高亮，图标在上、文字在下
        val navWrap = LinearLayout(this)
        navWrap.orientation = LinearLayout.VERTICAL
        navWrap.setBackgroundColor(Color.TRANSPARENT)
        navWrap.setPadding(dp(16f), dp(2f), dp(16f), dp(10f))
        val nav = LinearLayout(this)
        nav.orientation = LinearLayout.HORIZONTAL
        nav.gravity = Gravity.CENTER_VERTICAL
        nav.setPadding(dp(6f), dp(6f), dp(6f), dp(6f))
        nav.background = bg(CARD, 99f)
        nav.clipToOutline = true
        nav.elevation = dp(8f).toFloat()
        navWrap.addView(nav, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(56f)))
        val tabs = arrayOf("概览", "节点", "获取", "设置")
        tabIcons = Array(tabs.size) { i -> TabIcon(this, i) }
        refreshUpdBadges()   // 客服未读与「有新版本」合并成一个点
        navItems = Array(tabs.size) { i ->
            val item = LinearLayout(this)
            item.orientation = LinearLayout.VERTICAL
            item.gravity = Gravity.CENTER
            // 整块 >=44dp 命中区，等分铺满容器
            item.minimumHeight = dp(44f)
            item.addView(tabIcons[i], LinearLayout.LayoutParams(dp(24f), dp(24f)))
            val t = tv(tabs[i], 10, SUB)
            t.gravity = Gravity.CENTER
            t.setPadding(0, dp(2f), 0, 0)
            item.addView(t)
            item.setOnClickListener {
                // 在设置二级页里再点「设置」，回到目录
                if (i == 3 && page == 3 && setSub != 0) {
                    setSub = 0
                    switchPage(3)
                } else {
                    switchPage(i)
                }
            }
            // tab 不缩放，按 iOS 惯例按下变淡
            item.setOnTouchListener { v, e ->
                when (e.actionMasked) {
                    MotionEvent.ACTION_DOWN -> v.alpha = 0.45f
                    MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> v.alpha = 1f
                }
                false
            }
            val lp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f)
            lp.setMargins(dp(3f), 0, dp(3f), 0)
            nav.addView(item, lp)
            t
        }
        root.addView(navWrap)
        navBar = navWrap
        val stage = FrameLayout(this)
        stage.addView(GlassBackdrop(this), FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        stage.addView(root, FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        backdrop = stage.getChildAt(0) as GlassBackdrop
        setContentView(stage)
        switchPage(if (lastPage in 0..3) lastPage else 0)
    }

    /** 底部工具栏上色：选中项在容器内浮出一枚灰色药丸，图标与文字用系统蓝；未选中透明 + 灰 */
    private fun paintTabs(sel: Int) {
        navItems.forEachIndexed { k, t ->
            val on = k == sel
            t.setTextColor(if (on) ACCENT else SUB)
            t.setTypeface(null, if (on) 1 else 0)
            t.isSelected = on
            val ic = tabIcons.getOrNull(k)
            if (ic != null) {
                ic.tint = if (on) ACCENT else SUB
                ic.emphasized = on
            }
            // 选中药丸挂在子项这一层的背景上（药丸圆角 = 子项半高，两端真半圆）
            val item = t.parent as? View
            if (item != null) item.background = if (on) tabPill() else null
        }
    }

    /** 选中态灰色药丸：深色模式用 20% 白、浅色模式用 8% 黑，圆角恒等子项半高（两端真半圆） */
    private fun tabPill(): android.graphics.drawable.Drawable {
        val g = GradientDrawable()
        g.cornerRadius = dp(22f).toFloat()
        g.setColor(if (Theme.dark) 0x33FFFFFF else 0x14000000)
        return g
    }

    private fun switchPage(i: Int) {
        if (inFloatPage) {
            inFloatPage = false
            NetFloat.previewEnd()
        }
        page = i
        lastPage = i
        subOpen = false
        navBar?.visibility = View.VISIBLE
        paintTabs(i)
        clearRows()
        val c = content ?: return
        c.removeAllViews()
        when (i) {
            0 -> {
                c.addView(pageOverview())
                refreshOverview()
            }

            1 -> {
                c.addView(pageNodes())
                renderNodes()
            }

            2 -> c.addView(pageFetch())
            else -> c.addView(pageSettings())
        }
        // 切页动效：淡入 + 8dp 上浮，iOS 减速曲线，220ms
        c.alpha = 0f
        c.translationY = dp(8f).toFloat()
        c.animate().alpha(1f).translationY(0f).setDuration(220)
            .setInterpolator(android.view.animation.PathInterpolator(0.32f, 0.72f, 0f, 1f))
            .start()
        syncFetchBtn()
    }

    private fun clearRows() {
        rowSpeed.clear()
        rowDelay.clear()
        rowBox.clear()
        ovState = null
        ovNode = null
        ovMeta = null
        ovSpeed = null
        ovDur = null
        ovDown = null
        ovUp = null
        ovInfo = null
        ovSummary = null
        ovTestBtn = null
        ovTestPanel = null
        ovTestNum = null
        ovTestSub = null
        ovTestFill = null
        ovTestRest = null
        ovTestRes = null
        btnToggle = null
        ovQuota = null
        regionHost = null
        nodeList = null
        nodeHead = null
        testBtn = null
        testBar = null
        testPct = null
        testStage = null
        progBox = null
        bar = null
        fetchBtn = null
        fetchPct = null
        fetchStage = null
        logBox = null
        logScroll = null
        logJump = null
        logLines.clear()
        subLink = null
        regionSig = ""
    }

    private fun openSub(title: String, body: View) {
        subOpen = true
        navBar?.visibility = View.GONE
        paintTabs(-1)
        val c = content ?: return
        c.removeAllViews()
        c.addView(subHead(title))
        c.addView(scroll(body), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
    }

    /** 二级页：body 自己管滚动（聊天页用，输入框要钉在底部） */
    private fun openSubFixed(title: String, body: View) {
        subOpen = true
        navBar?.visibility = View.GONE
        paintTabs(-1)
        val c = content ?: return
        c.removeAllViews()
        c.addView(subHead(title))
        c.addView(body, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
    }

    private fun subHead(title: String): View {
        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        head.setPadding(dp(16f), dp(12f), dp(16f), dp(10f))
        val back = tv("‹ 返回", 15, ACCENT, true)
        back.setPadding(0, dp(6f), dp(16f), dp(6f))
        back.setOnClickListener {
            subOpen = false
            switchPage(3)
        }
        head.addView(back)
        head.addView(tv(title, 17, TXT, true))
        return head
    }

    private fun hideKb() {
        try {
            val imm = getSystemService(Context.INPUT_METHOD_SERVICE) as android.view.inputmethod.InputMethodManager
            val v = currentFocus ?: return
            imm.hideSoftInputFromWindow(v.windowToken, 0)
        } catch (ignored: Exception) {
        }
    }

    // ---------------- 概览 ----------------

    /** 概览首屏的「客服有新消息」提醒条：一次性构建，页面初始渲染和后台补插都用它 */
    private fun chatAlertBar(): View {
        val alert = LinearLayout(this)
        alert.orientation = LinearLayout.HORIZONTAL
        alert.gravity = Gravity.CENTER_VERTICAL
        alert.background = bg(CARD, 14f)
        alert.setPadding(dp(14f), dp(13f), dp(12f), dp(13f))
        alert.minimumHeight = dp(56f)
        alert.tag = TAG_CHAT_ALERT
        val dot = View(this)
        dot.background = bg(0xFFE5484D.toInt(), 4f)
        alert.addView(dot, LinearLayout.LayoutParams(dp(8f), dp(8f)))
        val txt = LinearLayout(this)
        txt.orientation = LinearLayout.VERTICAL
        val t1 = tv("客服有新消息", 15, TXT, true)
        val t2 = tv("点这里查看作者回复", 12, SUB)
        t2.setPadding(0, dp(3f), 0, 0)
        txt.addView(t1)
        txt.addView(t2)
        val tlp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        tlp.leftMargin = dp(10f)
        alert.addView(txt, tlp)
        alert.addView(tv("\u203a", 18, SUB, true))
        alert.setOnClickListener { openChat() }
        pressable(alert)
        return alert
    }

    private fun alertLp(): LinearLayout.LayoutParams {
        val alp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        alp.bottomMargin = dp(10f)
        return alp
    }

    /** 已经在概览页时收到新消息：把提醒条直接插到首屏顶部，不整页重建、不跳位置 */
    private fun overviewAlertUp() {
        if (page != 0) return
        val col = content?.getChildAt(0) as? LinearLayout ?: return
        if (col.findViewWithTag<View>(TAG_CHAT_ALERT) != null) return
        col.addView(chatAlertBar(), 0, alertLp())
    }

    private fun pageOverview(): View {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        // 概览页不再显示「概览」大标题：首屏直接给状态主卡，少一行字更清爽
        col.setPadding(dp(16f), dp(10f), dp(16f), dp(16f))

        // 首页消息提醒：客服有未读时，概览首屏第一条就是它，点一下直达对话
        if (Prefs.chatUnread(this)) col.addView(chatAlertBar(), alertLp())


        // 主卡：左边是状态 + 当前节点，右边直接挂「连接时长 / 累计下行 / 累计上行」，
        // 原来单独一块的统计卡挪进来，首屏少一块卡片，节点和用量一眼同屏
        val hero = LinearLayout(this)
        hero.orientation = LinearLayout.HORIZONTAL
        hero.gravity = Gravity.CENTER_VERTICAL
        hero.background = bg(CARD, 16f)
        hero.setPadding(dp(18f), dp(16f), dp(18f), dp(16f))

        val heroLeft = LinearLayout(this)
        heroLeft.orientation = LinearLayout.VERTICAL
        val st = tv("○ 未连接", 13, SUB)
        val nm = tv("—", 25, TXT, true)
        nm.setPadding(0, dp(6f), 0, dp(2f))
        val meta = tv("点击下方按钮开始代理", 12, SUB)
        heroLeft.addView(st)
        heroLeft.addView(nm)
        heroLeft.addView(meta)
        hero.addView(heroLeft, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

        val stats = LinearLayout(this)
        stats.orientation = LinearLayout.VERTICAL
        stats.gravity = Gravity.END
        ovDur = statCell(stats, "连接时长")
        ovDown = statCell(stats, "累计下行")
        ovUp = statCell(stats, "累计上行")
        hero.addView(stats,
            LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        ovState = st
        ovNode = nm
        ovMeta = meta
        col.addView(hero)

        val spRow = LinearLayout(this)
        spRow.orientation = LinearLayout.HORIZONTAL
        spRow.gravity = Gravity.CENTER_VERTICAL
        val sp = tv("↓ 0 KB/s  ↑ 0 KB/s", 15, TXT, true)
        sp.setPadding(0, 0, 0, 0)                         // 不留内边距，三组内容共用一条基线
        sp.maxLines = 1                                   // 下行/上行永远一行，不换行
        sp.ellipsize = android.text.TextUtils.TruncateAt.END
        sp.isSingleLine = true
        ovSpeed = sp
        val spLp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        spLp.rightMargin = dp(8f)
        spRow.addView(sp, spLp)

        // 测速结果：和速度同一行、贴在按钮左边，单行小字，只占按钮旁边一点位置
        val res = tv("", 13, TXT, false)
        res.visibility = View.GONE
        res.isSingleLine = true
        res.maxLines = 1
        val resLp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT
        )
        resLp.rightMargin = dp(8f)
        ovTestRes = res
        spRow.addView(res, resLp)

        // 当前节点的「全速下载测速」：走本地混合端口多连接下载，测的就是这个节点本身的速度
        // 测速结束后的结果：不再占整块面板，直接贴在按钮左边，一眼能看到就行
        val tbtn = smallBtn("测速", CARD2, TXT)
        tbtn.minimumHeight = dp(44f)          // HIG buttons.md：命中区至少 44x44 pt
        tbtn.minimumWidth = dp(80f)           // 文案在「测速 / 停止 15s」间切换时宽度不变
        tbtn.gravity = Gravity.CENTER
        tbtn.setPadding(dp(12f), 0, dp(12f), 0)
        tbtn.setOnClickListener { runSpeedTest() }
        ovTestBtn = tbtn
        val tlp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT
        )
        spRow.addView(tbtn, tlp)
        // 与上方卡片的留白放在整行上，行内三组内容严格同一条基线
        val spRowLp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT
        )
        spRowLp.topMargin = dp(16f)
        col.addView(spRow, spRowLp)


        // 下载测速面板：苹果测速 App 的版式——大数字 + 单位、一行说明、一条细进度条。
        // 平时收起，点「下载测速」才展开；30 秒窗口里边测边刷新。
        val panel = LinearLayout(this)
        panel.orientation = LinearLayout.VERTICAL
        panel.background = bg(CARD, 16f)
        panel.setPadding(dp(16f), dp(13f), dp(16f), dp(15f))
        panel.visibility = View.GONE
        val ptlp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        ptlp.topMargin = dp(12f)

        val capRow = LinearLayout(this)
        capRow.orientation = LinearLayout.HORIZONTAL
        capRow.gravity = Gravity.CENTER_VERTICAL
        val cap = tv("下载测速", 12, SUB)
        capRow.addView(cap, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val badge = tv("15 秒 · 当前节点", 11, SUB)
        capRow.addView(badge)
        panel.addView(capRow)

        val numRow = LinearLayout(this)
        numRow.orientation = LinearLayout.HORIZONTAL
        numRow.gravity = Gravity.BOTTOM
        numRow.setPadding(0, dp(4f), 0, 0)
        val num = tv("0.0", 38, TXT, true)
        num.includeFontPadding = false
        val unit = tv(" MB/s", 13, SUB)
        unit.setPadding(0, 0, 0, dp(7f))
        numRow.addView(num)
        numRow.addView(unit)
        panel.addView(numRow)

        val sub = tv("", 11, SUB)
        sub.setPadding(0, dp(3f), 0, dp(11f))
        panel.addView(sub)

        // 细进度条：两层都按 weight 分配，进度变化时只改 weight，不用手算像素
        val track = LinearLayout(this)
        track.orientation = LinearLayout.HORIZONTAL
        track.background = bg(CARD2, 3f)
        val fill = View(this)
        fill.background = bg(ACCENT, 3f)
        val rest = View(this)
        track.addView(fill, LinearLayout.LayoutParams(0, dp(6f), 0f))
        track.addView(rest, LinearLayout.LayoutParams(0, dp(6f), 1f))
        panel.addView(track, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(6f)))

        ovTestPanel = panel
        ovTestNum = num
        ovTestSub = sub
        ovTestFill = fill
        ovTestRest = rest
        col.addView(panel, ptlp)

        val info = tv("SOCKS5 198.18.0.1:7891 · MTU 8500", 11, SUB)
        info.setPadding(0, dp(4f), 0, 0)
        ovInfo = info
        col.addView(info)

        val toggle = button("启动代理", ACCENT, Color.WHITE)
        toggle.textSize = 17f
        toggle.background = bg(ACCENT, 99f)
        toggle.setPadding(dp(16f), dp(16f), dp(16f), dp(16f))
        toggle.minHeight = dp(52f)
        toggle.setOnClickListener { toggleProxy() }
        btnToggle = toggle
        col.addView(gap(toggle, 12f))

        // 免费版额度：就在「启动代理」正下方一行，运行中逐秒倒计时
        val quota = tv("", 11, ORANGE)
        quota.setPadding(dp(4f), dp(8f), dp(4f), 0)
        quota.visibility = View.GONE
        ovQuota = quota
        col.addView(quota)

        col.addView(gap(preferRow(), 14f))

        val headRow = LinearLayout(this)
        headRow.orientation = LinearLayout.HORIZONTAL
        headRow.gravity = Gravity.CENTER_VERTICAL
        headRow.addView(tv("按地区选择节点", 13, SUB), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val sortBtn = smallBtn("速度优先", CARD2, TXT)
        sortBtn.setOnClickListener {
            sortSpeed = !sortSpeed
            sortBtn.text = if (sortSpeed) "速度优先" else "延迟优先"
            fillRegions()
        }
        headRow.addView(sortBtn)
        col.addView(gap(headRow, 18f))

        val host = LinearLayout(this)
        host.orientation = LinearLayout.VERTICAL
        regionHost = host
        col.addView(gap(host, 8f))

        val sum = tv("", 11, SUB)
        sum.setPadding(dp(2f), dp(14f), dp(2f), 0)
        ovSummary = sum
        col.addView(sum)
        fillRegions()
        return scroll(col)
    }

    /** 主卡右侧的一行用量：左边是小标签，右边是数值，整列靠右对齐 */
    private fun statCell(parent: LinearLayout, label: String): TextView {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        val l = tv(label, 11, SUB)
        val v = tv("—", 12, TXT, true)
        v.gravity = Gravity.END
        v.setPadding(dp(8f), 0, 0, 0)
        row.addView(l)
        row.addView(v)
        val p = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT
        )
        p.topMargin = dp(3f)
        row.layoutParams = p
        parent.addView(row)
        return v
    }

    /** 首页「优先连接地区」：和电脑端一致，一栏胶囊选择器，默认「不限 · 全球最快」 */
    private fun preferRow(): View {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.background = bg(CARD, 12f)
        row.setPadding(dp(16f), dp(12f), dp(16f), dp(12f))
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.addView(tv("优先连接地区", 13, TXT, true))
        val sm = tv(preferSummary(), 11, SUB)
        sm.setPadding(0, dp(3f), 0, 0)
        sm.maxLines = 1
        sm.ellipsize = android.text.TextUtils.TruncateAt.END
        preferSm = sm
        box.addView(sm)
        val blp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        blp.rightMargin = dp(10f)
        row.addView(box, blp)
        val pill = LinearLayout(this)
        pill.orientation = LinearLayout.HORIZONTAL
        pill.gravity = Gravity.CENTER_VERTICAL
        pill.background = bgStroke(CARD2, 10f, LINE, 1f)
        pill.minimumHeight = dp(44f)          // HIG：命中区 ≥44pt
        pill.setPadding(dp(12f), 0, dp(10f), 0)
        val lab = tv(regionLabel(), 12, if (Prefs.preferRegion.isEmpty()) TXT else ACCENT, true)
        preferPill = lab
        pill.addView(lab)
        pill.addView(tv(" \u2304", 12, SUB))
        pill.setOnClickListener { openRegionSheet() }
        row.addView(pill)
        return row
    }

    private var preferPill: android.widget.TextView? = null
    private var preferSm: android.widget.TextView? = null

    private fun syncPreferRow() {
        preferPill?.let {
            it.text = regionLabel()
            it.setTextColor(if (Prefs.preferRegion.isEmpty()) TXT else ACCENT)
        }
        preferSm?.let { it.text = preferSummary() }
    }

    private fun regionLabel(): String =
        if (Prefs.preferRegion.isEmpty()) "不限 · 全球最快" else Parse.cnName(Prefs.preferRegion)

    private fun preferSummary(): String {
        if (Prefs.preferRegion.isEmpty()) return "自动挑选全球实测最快的节点"
        val cnt = nodes.count { it.country == Prefs.preferRegion }
        return "只在 " + regionLabel() + " 内挑最快（" + cnt + " 个）· 无可用时退回全球"
    }

    /** 地区选择弹层：不限 + 现有节点覆盖的国家，附带节点数与最快速度，方便直接判断选哪个 */
    private fun openRegionSheet() {
        val dlg = android.app.Dialog(this)
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bg(CARD, 18f)
        box.setPadding(dp(6f), dp(12f), dp(6f), dp(8f))
        box.addView(tv("优先连接地区", 15, TXT, true).also { it.setPadding(dp(14f), 0, dp(14f), dp(2f)) })
        box.addView(tv("选一个地区后，只在这个地区里挑最快节点", 11, SUB).also {
            it.setPadding(dp(14f), 0, dp(14f), dp(8f))
        })

        val scroll = ScrollView(this)
        scroll.isVerticalScrollBarEnabled = false
        val inner = LinearLayout(this)
        inner.orientation = LinearLayout.VERTICAL
        scroll.addView(inner)

        fun rowItem(code: String, title: String, desc: String, selected: Boolean) {
            val r = LinearLayout(this)
            r.orientation = LinearLayout.HORIZONTAL
            r.gravity = Gravity.CENTER_VERTICAL
            r.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
            r.background = if (selected) bgStroke(CARD2, 10f, ACCENT, 1.5f)
            else bgStroke(CARD, 10f, Color.TRANSPARENT, 1f)
            val col = LinearLayout(this)
            col.orientation = LinearLayout.VERTICAL
            col.addView(tv(title, 14, if (selected) ACCENT else TXT, true))
            if (desc.isNotEmpty()) {
                val d = tv(desc, 11, SUB)
                d.setPadding(0, dp(2f), 0, 0)
                col.addView(d)
            }
            r.addView(col, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            if (selected) r.addView(tv("✓", 15, ACCENT, true))
            r.setOnClickListener {
                try {
                    dlg.dismiss()
                } catch (ignored: Exception) {
                }
                pickRegion(code)
            }
            val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            lp.setMargins(dp(8f), dp(3f), dp(8f), dp(3f))
            inner.addView(r, lp)
        }

        rowItem("", "不限 · 全球最快", "在所有节点里挑实测最快的那个", Prefs.preferRegion.isEmpty())
        val byCountry = nodes.groupBy { it.country }.entries
            .filter { it.key.isNotEmpty() }
            .sortedByDescending { e -> e.value.maxOfOrNull { it.speed } ?: 0.0 }
        for (e in byCountry) {
            val best = e.value.maxByOrNull { it.speed }
            val sp = best?.speed ?: 0.0
            rowItem(
                e.key, Parse.cnName(e.key),
                e.value.size.toString() + " 个节点 · 最快 " + (if (sp >= 1) sp.toInt().toString() + " KB/s" else "未测速"),
                Prefs.preferRegion == e.key
            )
        }
        val wrap = LinearLayout(this)
        wrap.orientation = LinearLayout.VERTICAL
        wrap.addView(scroll, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        val cancel = tv("取消", 15, SUB, true)
        cancel.gravity = Gravity.CENTER
        cancel.setPadding(0, dp(14f), 0, dp(10f))
        cancel.setOnClickListener { dlg.dismiss() }
        wrap.addView(cancel)
        box.addView(wrap, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(420f)))

        dlg.setContentView(box)
        val win = dlg.window
        if (win != null) {
            win.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(Color.TRANSPARENT))
            win.setGravity(Gravity.BOTTOM)
            win.addFlags(android.view.WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            win.setDimAmount(0.45f)
        }
        dlg.show()
        val w2 = dlg.window
        if (w2 != null) {
            val lp = w2.attributes
            lp.width = resources.displayMetrics.widthPixels - dp(28f)
            w2.attributes = lp
        }
    }

    /** 选地区：立即切到该地区最快的节点；已连接就热切换，没连接就记下选择 */
    private fun pickRegion(code: String) {
        Prefs.preferRegion = code
        Prefs.setAutoPick(this, true)
        val pool = Prefs.preferPool(nodes, Prefs.ignored(this))
        val best = pool.filter { it.speed > 0 }.maxByOrNull { it.speed }
            ?: pool.filter { it.delay > 0 }.minByOrNull { it.delay }
        if (best == null) {
            toast("还没有可用节点，先去「获取」页拉取")
        } else {
            Prefs.setSelectedNode(this, best.name)
            if (AirportService.active) {
                val i = Intent(this, AirportService::class.java)
                i.action = AirportService.ACTION_SWITCH
                i.putExtra("name", best.name)
                try {
                    startService(i)
                } catch (ignored: Exception) {
                }
            }
            toast(if (code.isEmpty()) "已切到全球最快 " + dispName(best) else "已切到 " + regionLabel() + " 最快 " + dispName(best))
        }
        regionSig = ""
        renderNodes()
        refreshOverview()
    }

    /** 首页地区列表：竖向排列，可切换速度/延迟排序 */
    private fun fillRegions() {
        val host = regionHost ?: return
        val curName = if (AirportService.active && AirportService.currentName.isNotEmpty()) AirportService.currentName else Prefs.selectedNode(this)
        val sig = nodes.joinToString("|") { it.name + ":" + it.speed.toInt() + ":" + it.delay } +
                "#" + curName + "#" + sortSpeed + "#" + AirportService.active + "#" + Prefs.preferRegion
        if (sig == regionSig && host.childCount > 0) return
        regionSig = sig
        host.removeAllViews()

        val best = LinkedHashMap<String, Node>()
        for (n in nodes) {
            val c = if (n.country.isEmpty()) "XX" else n.country
            val cur = best[c]
            if (cur == null) best[c] = n
            else if (sortSpeed) {
                if (n.speed > cur.speed) best[c] = n
            } else {
                if ((n.delay in 1..99999) && (cur.delay <= 0 || n.delay < cur.delay)) best[c] = n
            }
        }
        if (best.isEmpty()) {
            host.addView(tv("还没有节点，去「获取」页拉取", 12, SUB))
            ovSummary?.text = "还没有节点数据"
            return
        }
        val list = ArrayList(best.entries)
        if (sortSpeed) list.sortByDescending { it.value.speed }
        else list.sortBy { if (it.value.delay > 0) it.value.delay else 99999 }
        // 设了「优先连接地区」就把该地区排到最前面，跟节点页顺序一致
        if (Prefs.preferRegion.isNotEmpty()) {
            val picked = list.filter { it.key == Prefs.preferRegion }
            if (picked.isNotEmpty()) {
                list.removeAll(picked)
                list.addAll(0, picked)
            }
        }

        host.addView(autoNodeRow())
        host.addView(gap(LinearLayout(this), 6f))
        for ((k, n) in list) {
            val sel = n.name == curName
            val row = LinearLayout(this)
            row.orientation = LinearLayout.HORIZONTAL
            row.gravity = Gravity.CENTER_VERTICAL
            row.setPadding(dp(12f), dp(11f), dp(12f), dp(11f))
            row.background = if (sel)
                bg(tintOn(CARD, if (AirportService.active) GREEN else ACCENT, 0.10f), 12f)
            else bg(CARD, 12f)

            val tag = tv(Parse.cnName(k), 12, if (sel) (if (AirportService.active) GREEN else ACCENT) else TXT, true)
            tag.width = dp(58f)
            tag.maxLines = 1
            tag.ellipsize = android.text.TextUtils.TruncateAt.END
            row.addView(tag)

            val mid = LinearLayout(this)
            mid.orientation = LinearLayout.VERTICAL
            mid.addView(tv(if (sel) "${dispName(n)} · 使用中" else dispName(n), 13, if (sel) ACCENT else TXT))
            mid.addView(tv(n.type, 11, SUB))
            row.addView(mid, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

            val right = LinearLayout(this)
            right.orientation = LinearLayout.VERTICAL
            val spv = tv(
                if (SpeedTest.running && n.speed <= 0) "…" else "${n.speed.toInt()} KB/s",
                12, if (n.speed >= 100) GREEN else SUB, true
            )
            spv.gravity = Gravity.END
            val dlv = tv(if (n.delay > 0) "${n.delay} ms" else "—", 11, SUB)
            dlv.gravity = Gravity.END
            right.addView(spv)
            right.addView(dlv)
            row.addView(right)

            val rp = lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            rp.bottomMargin = dp(6f)
            row.setOnClickListener { pickNode(n) }
            host.addView(row, rp)
        }

        val top = list.maxByOrNull { it.value.speed }
        ovSummary?.text =
            "共 ${nodes.size} 个节点 · ${best.size} 个地区 · 最快 ${top?.value?.speed?.toInt() ?: 0} KB/s"
    }

    // ---------------- 启动行为 / 定时更新 ----------------

    private var autoTasksDone = false

    private fun runAutoTasks() {
        try {
            if (!autoTasksDone) {
                autoTasksDone = true
                // 冷启动：按设置决定要不要自动拉节点、自动连代理
                if (Prefs.autoFetchOnOpen(this) && !FetchHub.running && !Fetch.running &&
                    (nodes.isEmpty() || AutoUpdate.isDue(this))
                ) {
                    autoFetchNow("已按设置自动获取节点")
                }
                if (Prefs.autoProxyOnOpen(this)) {
                    ui.postDelayed({ autoProxyIfNeeded() }, 1200)
                }
            } else if (!FetchHub.running && !Fetch.running && AutoUpdate.isDue(this)) {
                autoFetchNow("到点自动更新节点")
            }
        } catch (ignored: Throwable) {
        }
    }

    /** 自动获取：没有任务在跑才触发，触发即把计时推到当下 */
    fun autoFetchNow(why: String) {
        if (FetchHub.running || Fetch.running) return
        if (!canFetch(false)) return
        AutoUpdate.markDone(this)
        FetchHub.reset()
        curPct = 0
        curStage = why
        clearLog()
        bar?.progress = 0
        bar?.busy = true
        fetchStage?.text = why
        startFetchService()
        toast(why)
    }

    private fun autoProxyIfNeeded() {
        if (AirportService.active || AirportService.startingUp) return
        if (nodes.isEmpty()) return
        val prep = VpnService.prepare(this)
        if (prep == null) sendAction(AirportService.ACTION_START)
    }

    /** 设置页改完一项原地重建，避免“改了没反应”的错觉；重建后保持原来的滚动位置，不会跳回顶部 */
    fun rebuildSettings() {
        if (page != 3) return
        val oldY = (content?.getChildAt(0) as? android.widget.ScrollView)?.scrollY ?: 0
        switchPage(3)
        if (oldY <= 0) return
        val ns = (content?.getChildAt(0) as? android.widget.ScrollView) ?: return
        ns.post { ns.scrollTo(0, oldY) }
    }

    private fun toggleProxy() {
        if (AirportService.startingUp) return
        if (AirportService.active) {
            sendAction(AirportService.ACTION_STOP)
            ui.postDelayed({ refreshOverview() }, 900)
            return
        }
        if (nodes.isEmpty()) {
            toast("还没有节点，先去「获取」拉取")
            switchPage(2)
            return
        }
        if (!Prefs.isPro(this) && Prefs.freeLeftSec(this) <= 0L) { freeWall("time"); return }
        val prep = VpnService.prepare(this)
        if (prep != null) startActivityForResult(prep, REQ_VPN)
        else sendAction(AirportService.ACTION_START)
    }

    override fun onActivityResult(req: Int, res: Int, data: Intent?) {
        super.onActivityResult(req, res, data)
        if (req == REQ_VPN) {
            if (res == RESULT_OK) sendAction(AirportService.ACTION_START)
            else toast("未授权 VPN 权限")
        }
        if (req == REQ_OVERLAY) {
            if (NetFloat.canFloat(this)) {
                Prefs.setFloatSpeed(this, true)
                if (AirportService.active) {
                    NetFloat.show(this)
                    toast("悬浮窗已开启，可拖动位置")
                } else {
                    toast("已开启，启动代理后自动显示")
                }
            } else {
                Prefs.setFloatSpeed(this, false)
                toast("未授予「显示在其他应用上层」权限")
            }
            if (page == 3) switchPage(3)
        }
    }

    private fun sendAction(action: String) {
        val i = Intent(this, AirportService::class.java)
        i.action = action
        if (Build.VERSION.SDK_INT >= 26) startForegroundService(i) else startService(i)
        ui.postDelayed({ refreshOverview() }, 1000)
    }

    /** 进度条：只改两层 weight，避免手算像素 */
    private fun setTestFill(pct: Float) {
        val f = ovTestFill ?: return
        val r = ovTestRest ?: return
        var p = pct
        if (p < 0f) p = 0f
        if (p > 1f) p = 1f
        (f.layoutParams as? LinearLayout.LayoutParams)?.let { it.weight = p; f.layoutParams = it }
        (r.layoutParams as? LinearLayout.LayoutParams)?.let { it.weight = 1f - p; r.layoutParams = it }
        f.requestLayout()
    }

    /**
     * 首页「下载测速」：测当前正在用的这个节点。
     * 延迟走内核的 delay 接口（和自动切换用的是同一套判定）；
     * 速度用 30 秒窗口 + 100MB 级大样本多连接持续下载，边测边把瞬时速度刷到面板上，
     * 这样既有真实带宽量级，也能看到速度随时间的变化。
     */
    private fun runSpeedTest() {
        if (speedTesting) { speedStopReq = true; return }   // 测速中再点一次 = 立刻收尾看结果
        if (!AirportService.active) {
            toast("先启动代理再测速")
            return
        }
        var name = AirportService.currentName
        if (name.isEmpty()) name = Prefs.selectedNode(this)
        if (name.isEmpty()) {
            toast("当前没有选中的节点")
            return
        }
        val btn = ovTestBtn ?: return
        val panel = ovTestPanel ?: return
        val num = ovTestNum ?: return
        val sub = ovTestSub ?: return
        val node = name
        speedTesting = true
        speedStopReq = false
        speedStopAt = 0
        btn.isEnabled = true                       // 保持可点：再点一下就是「停止测速」
        btn.alpha = 1f
        btn.text = "停止"
        panel.visibility = View.VISIBLE
        ovTestRes?.let { it.visibility = View.GONE }
        num.setTextColor(TXT)
        num.text = "0.0"
        sub.text = "正在测延迟…"
        setTestFill(0f)
        Thread {
            var ms = -1
            try {
                ms = Kernel(9091, "airport").delay(node, 5000)
            } catch (ignored: Throwable) {
            }
            val rMs = ms
            ui.post {
                if (speedTesting) sub.text = if (rMs > 0) "延迟 " + rMs + " ms · 正在全速下载…" else "正在全速下载…"
            }
            var avg = 0.0
            try {
                avg = Kernel.speedLive(7891, 6, 15000, { kb, bytes, elapsed ->
                    ui.post {
                        if (!speedTesting) return@post
                        val mb = kb / 1024.0
                        num.text = if (mb >= 10) String.format(java.util.Locale.US, "%.0f", mb)
                        else String.format(java.util.Locale.US, "%.1f", mb)
                        val sec = elapsed / 1000
                        btn.text = "停止 " + sec + "s"
                        val dl = if (rMs > 0) "延迟 " + rMs + " ms · " else ""
                        sub.text = dl + "已下载 " + fmtBytes(bytes) + " · " + sec + "s / 15s"
                        setTestFill(elapsed / 15000f)
                    }
                }, { speedStopReq })
            } catch (ignored: Throwable) {
            }
            val rAvg = avg
            val early = speedStopReq
            ui.post {
                speedTesting = false
                btn.isEnabled = true
                btn.alpha = 1f
                btn.text = "测速"
                setTestFill(1f)
                var nm = node
                for (n in nodes) if (n.name == node) { nm = dispName(n); break }
                if (nm.length > 16) nm = nm.substring(0, 16) + "…"
                if (rAvg <= 0.0) {
                    num.setTextColor(SUB)
                    num.text = "0.0"
                    sub.text = "没跑出速度，可能节点不通或当前网络太差"
                } else {
                    val mb = rAvg / 1024.0
                    num.setTextColor(TXT)
                    num.text = if (mb >= 10) String.format(java.util.Locale.US, "%.0f", mb)
                    else String.format(java.util.Locale.US, "%.1f", mb)
                    val dl = if (rMs > 0) "延迟 " + rMs + " ms" else "延迟未测到"
                    sub.text = nm + (if (early) " · 中途停止 · 平均 · " else " · 15 秒平均 · ") + dl
                }
                // 测完就把大面板收起来，只在「下载测速」旁边留一行结果
                panel.visibility = View.GONE
                ovTestRes?.let { rv ->
                    rv.visibility = View.VISIBLE
                    if (rAvg <= 0.0) {
                        rv.setTextColor(SUB)
                        rv.text = "测速失败"
                    } else {
                        val mbs = rAvg / 1024.0
                        val txt = if (mbs >= 100) String.format(java.util.Locale.US, "%.0f MB/s", mbs)
                        else if (mbs >= 10) String.format(java.util.Locale.US, "%.1f MB/s", mbs)
                        else String.format(java.util.Locale.US, "%.2f MB/s", mbs)
                        rv.setTextColor(ACCENT)
                        rv.text = if (rMs > 0) txt + " · " + rMs + " ms" else txt
                    }
                }
                AirportService.resetSpeedSmooth()   // 实时速度重新起算，不留测速尾巴
            }
        }.start()
    }

    /** 免费版额度一行：代理跑着就倒计时本次剩余，没跑就写单次时长 + 今日剩余获取次数 */
    private fun updateQuotaLine() {
        val q = ovQuota ?: return
        if (Prefs.isPro(this)) { q.visibility = View.GONE; return }
        q.visibility = View.VISIBLE
        val left = (2 - Prefs.freeUsed(this)).coerceAtLeast(0)
        val remain = Prefs.freeLeftSec(this)
        val head = String.format(Locale.ROOT, "免费版 · 今日剩 %02d:%02d", remain / 60, remain % 60)
        q.text = "$head · 今日还可获取 $left 次"
        q.setTextColor(if (remain <= 5 * 60L) 0xFFE5484D.toInt() else ORANGE)
    }

    private fun refreshOverview() {
        val st = ovState ?: return
        syncPreferRow()
        val err = AirportService.consumeError()
        if (err.isNotEmpty() && !AirportService.active) toast(err)
        val on = AirportService.active
        val busy = AirportService.startingUp
        st.text = when {
            on -> "● 已连接"
            busy -> "● 正在建立连接…"
            else -> "○ 未连接"
        }
        st.setTextColor(
            when {
                on -> GREEN
                busy -> ACCENT
                else -> SUB
            }
        )
        var cur = if (AirportService.active) AirportService.currentName else ""
        if (cur.isEmpty()) cur = Prefs.selectedNode(this)
        if (cur.isEmpty()) cur = if (nodes.isEmpty()) "—" else nodes[0].name
        var d = if (AirportService.active) AirportService.currentDelay else -1
        var found: Node? = null
        for (n in nodes) if (n.name == cur) found = n
        if (found != null) d = found.delay
        ovNode?.text = if (found != null) dispName(found) else cur
        val country = found?.country ?: ""
        val cnName = Parse.cnName(country)
        val titleTxt = (ovNode?.text ?: "").toString()
        val dTxt = if (d > 0) "延迟 $d ms" else "延迟 —"
        ovMeta?.text =
            if (country.isEmpty()) "点击下方按钮开始代理"
            else if (titleTxt.contains(cnName)) dTxt        // 名称里已经有国家，副标题只在补延迟，不重复
            else "$cnName · $dTxt"
        btnToggle?.text = when {
            on -> "停止代理"
            busy -> "正在连接…"
            else -> "启动代理"
        }
        btnToggle?.background = bg(
            when {
                on -> RED
                busy -> CARD2
                else -> ACCENT
            }, 99f
        )
        btnToggle?.setTextColor(if (busy && !on) SUB else Color.WHITE)
        ovDur?.text = if (on) upTime() else "—"
        ovDown?.text = if (on) fmtBytes(AirportService.totalDown) else "0 B"
        ovUp?.text = if (on) fmtBytes(AirportService.totalUp) else "0 B"
        updateQuotaLine()
        ovInfo?.text = "SOCKS5 198.18.0.1:7891 · MTU 8500 · 分流 " +
                if (Prefs.smartRoute(this)) "智能" else "全局"
        fillRegions()
        if (Prefs.freeExpired(this)) {
            Prefs.setFreeExpired(this, false)
            ui.postDelayed({ freeWall("time") }, 400)
        }
    }

    private fun fmtBytes(b: Long): String {
        if (b >= 1073741824L) return String.format(Locale.ROOT, "%.2f GB", b / 1073741824.0)
        if (b >= 1048576L) return String.format(Locale.ROOT, "%.1f MB", b / 1048576.0)
        if (b >= 1024L) return String.format(Locale.ROOT, "%.0f KB", b / 1024.0)
        return "$b B"
    }

    private fun fmtSpeed(kb: Double): String =
        if (kb >= 1024) String.format(Locale.ROOT, "%.1f MB/s", kb / 1024)
        else String.format(Locale.ROOT, "%.0f KB/s", kb)

    private fun speedLine(): String {
        if (!AirportService.active) return "↓ 0 KB/s  ↑ 0 KB/s"
        return "↓ " + fmtSpeed(AirportService.downSpeed) + "  ↑ " + fmtSpeed(AirportService.upSpeed)
    }

    private fun upTime(): String {
        val t = AirportService.connectedAt
        if (t <= 0L) return "00:00"
        val sec = ((System.currentTimeMillis() - t) / 1000).coerceAtLeast(0)
        val h = sec / 3600
        val mnt = (sec % 3600) / 60
        val sc = sec % 60
        return if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d", h, mnt, sc)
        else String.format(Locale.ROOT, "%02d:%02d", mnt, sc)
    }

    private var tickN = 0

    private fun startTicker() {
        ui.postDelayed(object : Runnable {
            override fun run() {
                tickN++
                if (tickN % 40 == 0) checkRevoke()
                if (page == 0 && !subOpen) {
                    ovSpeed?.text = speedLine()
                    refreshOverview()
                }
                ui.postDelayed(this, 1500)
            }
        }, 800)
    }

    // ---------------- 节点 ----------------

    private fun pageNodes(): View {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(2f), dp(16f), dp(8f))
        col.addView(pageTitle("节点"))

        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        val hd = tv("可用节点 ${nodes.size}", 13, SUB)
        nodeHead = hd
        head.addView(hd, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

        val sort = smallBtn(if (sortSpeed) "速度↓" else "延迟↑", CARD2, TXT)
        sort.setOnClickListener {
            sortSpeed = !sortSpeed
            sort.text = if (sortSpeed) "速度↓" else "延迟↑"
            sortNow()
        }
        head.addView(sort)
        val grp = smallBtn(if (groupBy) "分组✓" else "分组", if (groupBy) ACCENT else CARD2, if (groupBy) Color.WHITE else TXT)
        grp.setOnClickListener {
            groupBy = !groupBy
            grp.text = if (groupBy) "分组✓" else "分组"
            grp.background = bg(if (groupBy) ACCENT else CARD2, 10f)
            grp.setTextColor(if (groupBy) Color.WHITE else TXT)
            renderNodes()
        }
        val glp = lp(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        glp.leftMargin = dp(6f)
        head.addView(grp, glp)
        val tb = smallBtn(if (SpeedTest.running) "测速中…" else "测速", ACCENT, Color.WHITE)
        tb.setPadding(dp(14f), dp(7f), dp(14f), dp(7f))
        tb.setOnClickListener { startSpeedTest() }
        testBtn = tb
        val tlp = lp(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        tlp.leftMargin = dp(8f)
        head.addView(tb, tlp)
        val hlp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        hlp.bottomMargin = dp(10f)
        col.addView(head, hlp)

        val prog = LinearLayout(this)
        prog.orientation = LinearLayout.VERTICAL
        prog.setPadding(0, dp(10f), 0, 0)
        val prow = LinearLayout(this)
        prow.orientation = LinearLayout.HORIZONTAL
        prow.gravity = Gravity.CENTER_VERTICAL
        val pb = ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal)
        pb.max = 100
        pb.progress = SpeedTest.pct
        pb.progressTintList = android.content.res.ColorStateList.valueOf(ACCENT)
        pb.progressBackgroundTintList = android.content.res.ColorStateList.valueOf(CARD2)
        testBar = pb
        prow.addView(pb, LinearLayout.LayoutParams(0, dp(6f), 1f))
        val pct = tv(if (SpeedTest.running) "${SpeedTest.pct}%" else "", 12, ACCENT, true)
        pct.setPadding(dp(10f), 0, 0, 0)
        testPct = pct
        prow.addView(pct)
        prog.addView(prow)
        val stage = tv(if (SpeedTest.running) SpeedTest.stage else "", 11, SUB)
        stage.setPadding(0, dp(6f), 0, 0)
        testStage = stage
        prog.addView(stage)
        prog.visibility = if (SpeedTest.running) View.VISIBLE else View.GONE
        progBox = prog
        col.addView(prog)

        val sc = ScrollView(this)
        sc.isVerticalScrollBarEnabled = false
        val list = LinearLayout(this)
        list.orientation = LinearLayout.VERTICAL
        list.setPadding(0, dp(2f), 0, dp(6f))
        nodeList = list
        sc.addView(list)
        col.addView(sc, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        return col
    }

    private fun sortNow() {
        if (sortSpeed) nodes.sortByDescending { it.speed }
        else nodes.sortBy { if (it.delay > 0) it.delay else 99999 }
        renderNodes()
    }

    private fun countryOf(n: Node): String = if (n.country.isEmpty()) "未知地区" else Parse.cnName(n.country)

    /** 节点展示名：把 KR-03 这类代号换成 韩国-03 */
    private fun dispName(n: Node): String {
        val tag = n.name
        val code = n.country
        if (code.isEmpty() || tag.isEmpty()) return tag
        val cn = Parse.cnName(code)
        if (cn.isEmpty() || cn == code) return tag
        return if (tag.startsWith(code)) cn + tag.substring(code.length) else "$cn-$tag"
    }

    /** 一行「项目名 + 短滑块 + 数值」：滑块不再拉满整行，左侧永远写着在调什么 */
    private fun sliderRow(
        title: String, min: Int, max: Int, cur: Int, unit: String,
        onChange: (Int) -> Unit
    ): LinearLayout {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.addView(tv(title, 12, SUB), LinearLayout.LayoutParams(dp(58f), ViewGroup.LayoutParams.WRAP_CONTENT))
        val sb = android.widget.SeekBar(this)
        sb.max = (max - min).coerceAtLeast(1)
        sb.progress = (cur - min).coerceIn(0, max - min)
        sb.progressTintList = android.content.res.ColorStateList.valueOf(ACCENT)
        sb.thumbTintList = android.content.res.ColorStateList.valueOf(ACCENT)
        val valTv = tv(cur.toString() + unit, 12, ACCENT, true)
        valTv.gravity = Gravity.END or Gravity.CENTER_VERTICAL
        sb.setOnSeekBarChangeListener(object : android.widget.SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(bar: android.widget.SeekBar?, progress: Int, fromUser: Boolean) {
                val v = min + progress
                valTv.text = v.toString() + unit
                onChange(v)
            }

            override fun onStartTrackingTouch(bar: android.widget.SeekBar?) {}
            override fun onStopTrackingTouch(bar: android.widget.SeekBar?) {}
        })
        val lp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        lp.rightMargin = dp(10f)
        row.addView(sb, lp)
        row.addView(valTv, LinearLayout.LayoutParams(dp(46f), ViewGroup.LayoutParams.WRAP_CONTENT))
        return row
    }

    private fun autoSwitchBasis(): String {
        val ds = nodes.map { it.delay }.filter { it > 0 }.sorted()
        if (ds.isEmpty()) return "按实测延迟自动定阈值 · 连续偏低才换 · 90 秒冷却"
        val median = ds[ds.size / 2]
        val auto = (median * 2.2).toInt().coerceIn(160, 1200)
        val limit = if (Prefs.autoTune(this)) auto else Prefs.switchBelow(this)
        val strikes = if (Prefs.autoTune(this)) (if (ds.size >= 8) 3 else 2) else Prefs.switchStrikes(this)
        return "按实测：延迟中位 " + median + " ms → 超过 " + limit + " ms 才换 · 连续 " + strikes + " 次 · 90 秒冷却"
    }

    private fun speedLabel(n: Node): String {
        val tested = speedDone.contains(n.name)
        return when {
            n.speed >= 1 -> "${n.speed.toInt()} KB/s"
            tested && n.delay <= 0 -> "失效"
            tested -> "0 KB/s"
            SpeedTest.running -> "…"
            else -> "—"
        }
    }

    private fun speedColorOf(n: Node): Int {
        val tested = speedDone.contains(n.name)
        return when {
            n.speed >= 1 -> if (n.speed >= 100) GREEN else TXT
            tested && n.delay <= 0 -> RED
            tested -> RED
            else -> SUB
        }
    }

    private fun delayLabel(n: Node): String {
        if (n.delay in 1..99999) return "${n.delay} ms"
        // 延迟没探到但速度测出来了：节点是活的，只是不响应探测地址
        if (n.speed >= 1) return "延迟未知"
        val known = delayDone.contains(n.name) || speedDone.contains(n.name)
        return if (known) "超时" else "…"
    }

    private fun groupTitle(name: String, count: Int, best: Double): View {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(dp(2f), dp(12f), dp(2f), dp(6f))
        row.addView(tv("$name · $count 个", 13, SUB, true), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        if (best > 0) row.addView(tv("最快 ${best.toInt()} KB/s", 11, SUB))
        return row
    }

    private fun renderNodes() {
        val list = nodeList ?: return
        rowSpeed.clear()
        rowDelay.clear()
        rowBox.clear()
        list.removeAllViews()
        nodeHead?.text = "可用节点 ${nodes.size}"
        val curName = when {
            AirportService.active && AirportService.currentName.isNotEmpty() -> AirportService.currentName
            else -> Prefs.selectedNode(this)
        }

        val addRow = fun(n: Node) {
            val isCur = n.name == curName
            val row = LinearLayout(this)
            row.orientation = LinearLayout.HORIZONTAL
            row.gravity = Gravity.TOP
            row.setPadding(dp(12f), dp(8f), dp(12f), dp(8f))
            row.background = if (isCur)
                bg(tintOn(CARD, if (AirportService.active) GREEN else ACCENT, 0.10f), 12f)
            else bg(CARD, 12f)

            val left = LinearLayout(this)
            left.orientation = LinearLayout.VERTICAL
            val title = (if (isCur) "● " else "") + dispName(n)
            // 两列压同一组基线：第一行基线 16dp、第二行 33dp（相对行顶）。字号不同也不会一高一低
            left.addView(nodeLine(title, 15, if (isCur) (if (AirportService.active) GREEN else ACCENT) else TXT, true, 16f, 22f, false))
            val line2 = "${n.type} · ${n.server}" + if (n.site == -1) "  ·  国外站点打不开" else ""
            left.addView(nodeLine(line2, 11, if (n.site == -1) RED else SUB, false, 11f, 17f, false))
            row.addView(left, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

            val right = LinearLayout(this)
            right.orientation = LinearLayout.VERTICAL
            right.gravity = Gravity.END
            val spv = nodeLine(speedLabel(n), 13, speedColorOf(n), true, 16f, 22f, true)
            val dlv = nodeLine(delayLabel(n), 11, if (delayLabel(n) == "超时") RED else SUB, false, 11f, 17f, true)
            right.addView(spv)
            right.addView(dlv)
            row.addView(right, LinearLayout.LayoutParams(dp(104f), ViewGroup.LayoutParams.WRAP_CONTENT))

            rowSpeed[n.name] = spv
            rowDelay[n.name] = dlv
            rowBox[n.name] = row

            val rp = lp(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            rp.bottomMargin = dp(8f)
            row.setOnClickListener { pickNode(n) }
            row.setOnLongClickListener {
                nodeMenu(n)
                true
            }
            list.addView(row, rp)
        }

        val autoRow = autoNodeRow()
        list.addView(autoRow)
        val autoGap = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(8f))
        list.addView(LinearLayout(this), autoGap)
        // 优先连接地区：该地区的节点整体提到最前面，并按速度从快到慢
        val ordered = if (Prefs.preferRegion.isEmpty()) nodes else {
            val pref = nodes.filter { it.country == Prefs.preferRegion }.sortedByDescending { it.speed }
            pref + nodes.filter { it.country != Prefs.preferRegion }
        }
        if (groupBy) {
            val groups = ordered.groupBy { countryOf(it) }.toList()
                .sortedByDescending { e -> e.second.maxOfOrNull { it.speed } ?: 0.0 }
            for ((c, arr) in groups) {
                list.addView(groupTitle(c, arr.size, arr.maxOfOrNull { it.speed } ?: 0.0))
                for (n in arr) addRow(n)
            }
        } else {
            for (n in ordered) addRow(n)
        }

        if (nodes.isEmpty()) {
            val t = tv("还没有节点，去「获取」页点击获取免费节点", 13, SUB)
            t.setPadding(dp(4f), dp(20f), dp(4f), dp(20f))
            list.addView(t)
        }
        if (SpeedTest.running) applyTestState()
    }

    /** 自动选择行：概览页与节点页共用 */
    private fun autoNodeRow(): View {
        val sel = Prefs.autoPick(this)
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(dp(12f), dp(12f), dp(12f), dp(12f))
        row.background = if (sel) bg(tintOn(CARD, if (AirportService.active) GREEN else ACCENT, 0.10f), 12f)
        else bg(CARD, 12f)
        val ico = tv("⚡", 16, if (sel) ACCENT else SUB, true)
        ico.setPadding(0, 0, dp(8f), dp(2f))
        row.addView(ico)
        val mid = LinearLayout(this)
        mid.orientation = LinearLayout.VERTICAL
        mid.addView(nodeLine(if (sel) "自动选择 · 使用中" else "自动选择", 13, if (sel) ACCENT else TXT, true, 16f, 22f, false))
        mid.addView(nodeLine("按实测速度自动挑最快的可用节点", 11, SUB, false, 11f, 17f, false))
        row.addView(mid, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        if (sel) row.addView(tv("✓", 16, ACCENT, true))
        row.setOnClickListener { pickAuto() }
        return row
    }

    private fun pickAuto() {
        Prefs.setAutoPick(this, true)
        Prefs.setSelectedNode(this, "")
        val usable = Prefs.preferPool(nodes, Prefs.ignored(this))
        val best = usable.filter { it.speed > 0 }.maxByOrNull { it.speed }
            ?: usable.filter { it.delay > 0 }.minByOrNull { it.delay }
        if (AirportService.active && best != null) {
            val i = Intent(this, AirportService::class.java)
            i.action = AirportService.ACTION_SWITCH
            i.putExtra("name", best.name)
            try {
                startService(i)
            } catch (ignored: Exception) {
            }
            toast("自动选择已开，已切到 " + dispName(best))
        } else {
            toast("自动选择已开：启动代理时自动用最快节点")
        }
        renderNodes()
        refreshOverview()
    }

    /** 选节点：已连接则热切换，未连接只记录选择 */
    /** 节点长按菜单：自绘白色圆角面板，跟主界面同一套视觉（不用系统 AlertDialog 的灰底大字） */
    private fun nodeMenu(n: Node) {
        val key = n.key
        val ign = Prefs.ignored(this).contains(key)
        val dlg = android.app.Dialog(this)
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bg(CARD, 18f)
        box.setPadding(dp(6f), dp(10f), dp(6f), dp(10f))

        val name = tv(dispName(n), 15, TXT, true)
        name.setPadding(dp(14f), dp(4f), dp(14f), dp(2f))
        box.addView(name)
        val sub = tv(n.type + " · " + n.server + ":" + n.port, 11, SUB)
        sub.setPadding(dp(14f), 0, dp(14f), dp(8f))
        box.addView(sub)

        fun item(text: String, color: Int, run: () -> Unit) {
            val t = tv(text, 15, color)
            t.setPadding(dp(14f), dp(13f), dp(14f), dp(13f))
            t.background = bgStroke(if (Theme.dark) 0xFF1B2230.toInt() else 0xFFF6F8FB.toInt(), 10f, LINE, 1f)
            t.setOnClickListener {
                try {
                    dlg.dismiss()
                } catch (e: Exception) {
                }
                run()
            }
            val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            lp.setMargins(dp(8f), dp(4f), dp(8f), 0)
            box.addView(t, lp)
        }

        item(if (ign) "取消忽略，让它重新参与自动选择" else "忽略这个节点，自动选择跳过它", TXT) {
            val set = Prefs.ignored(this)
            val nowIgnored = if (!set.remove(key)) {
                set.add(key)
                true
            } else false
            Prefs.setIgnored(this, set)
            toast(if (nowIgnored) "已忽略 " + dispName(n) else "已恢复 " + dispName(n))
            renderNodes()
            refreshOverview()
        }
        item("重新测速（只测这一个）", TXT) { testOneNode(n) }
        item("复制节点名称", TXT) {
            val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("node", n.name))
            toast("已复制节点名称")
        }
        item("删除这个节点", RED) {
            nodes.remove(n)
            Nodes.save(this, nodes)
            renderNodes()
            refreshOverview()
            toast("已删除 " + dispName(n))
        }

        val cancel = tv("取消", 15, SUB, true)
        cancel.gravity = Gravity.CENTER
        cancel.setPadding(0, dp(14f), 0, dp(10f))
        cancel.setOnClickListener { dlg.dismiss() }
        box.addView(cancel, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))

        dlg.setContentView(box)
        val win = dlg.window
        if (win != null) {
            win.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(Color.TRANSPARENT))
            win.setGravity(Gravity.BOTTOM)
            win.addFlags(android.view.WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            win.setDimAmount(0.45f)
        }
        dlg.show()
        val w2 = dlg.window
        if (w2 != null) {
            val lp = w2.attributes
            lp.width = resources.displayMetrics.widthPixels - dp(28f)
            w2.attributes = lp
        }
    }

    /** 单个节点重测：单独起一个内核只放它，测延迟 + 真实下载，成了就撤销失效 */
    private fun testOneNode(n: Node) {
        if (SpeedTest.running) {
            toast("整体测速进行中，稍后再试")
            return
        }
        toast("正在重测 " + dispName(n))
        Thread {
            val home = java.io.File(filesDir, "speed").apply { mkdirs() }
            val cfg = java.io.File(home, "one.yaml")
            val k = Kernel(9097, "airport")
            try {
                cfg.writeText(
                    Kernel.buildConfig(listOf(n), "ONE", 7921, 9097, "airport"),
                    Charsets.UTF_8
                )
                if (!k.start(this, home, cfg.absolutePath)) {
                    runOnUiThread { toast("内核启动失败，测不了这个节点") }
                    return@Thread
                }
                val d = k.delay(n.name, 4000)
                var sp = 0.0
                if (k.selectVerified("ONE", n.name)) {
                    Thread.sleep(80)
                    sp = Kernel.speed(7921, 512 * 1024, 5000, 80.0)
                }
                val dd = d
                val ss = sp
                n.delay = if (dd > 0) dd else n.delay
                if (ss > 0) n.speed = ss
                n.alive = ss > 0 || dd > 0
                Nodes.save(this, nodes)
                runOnUiThread {
                    renderNodes()
                    refreshOverview()
                    toast(
                        dispName(n) + " · " + (if (ss > 0) ss.toInt().toString() + " KB/s" else "测不到速度") +
                                " · " + (if (dd > 0) dd.toString() + " ms" else "延迟未知")
                    )
                }
            } catch (t: Throwable) {
                runOnUiThread { toast("重测失败：" + (t.message ?: "未知错误")) }
            } finally {
                try {
                    k.stop()
                } catch (ignored: Throwable) {
                }
            }
        }.apply { isDaemon = true }.start()
    }

    private fun pickNode(n: Node) {
        Prefs.setAutoPick(this, false)
        Prefs.setSelectedNode(this, n.name)
        if (AirportService.active) {
            val i = Intent(this, AirportService::class.java)
            i.action = AirportService.ACTION_SWITCH
            i.putExtra("name", n.name)
            try {
                startService(i)
            } catch (ignored: Exception) {
            }
            toast("正在切换到 ${dispName(n)}")
            renderNodes()
            ui.postDelayed({
                refreshOverview()
                renderNodes()
            }, 900)
        } else {
            toast("已选择 ${dispName(n)}，回概览页启动代理")
            renderNodes()
            refreshOverview()
        }
    }

    // ---------------- 测速 ----------------

    private fun startSpeedTest() {
        if (SpeedTest.running) {
            toast("正在测速中…")
            return
        }
        if (nodes.isEmpty()) {
            toast("还没有节点")
            return
        }
        try {
            val i = Intent(this, SpeedTestService::class.java)
            if (Build.VERSION.SDK_INT >= 26) startForegroundService(i) else startService(i)
            testBtn?.text = "测速中…"
            testBtn?.background = bg(DISABLED, 10f)
            testBtn?.setTextColor(DISABLED_TXT)
            progBox?.visibility = View.VISIBLE
        } catch (e: Exception) {
            toast("测速启动失败：$e")
        }
    }

    private fun applyTestState() {
        val c = SpeedTest.current
        if (c.isEmpty()) return
        hl = c
        rowSpeed[c]?.text = "测速中…"
        rowSpeed[c]?.setTextColor(ACCENT)
        rowBox[c]?.background = bgStroke(CARD2, 12f, ACCENT, 1.5f)
    }

    override fun onTestStart(total: Int) {
        ui.post {
            speedDone.clear()
            delayDone.clear()
            for (n in nodes) {
                n.speed = 0.0
            }
            regionSig = ""
            fillRegions()
            renderNodes()
            progBox?.visibility = View.VISIBLE
            testBar?.progress = 0
            testPct?.text = "0%"
            testStage?.text = "共 $total 个节点，先测延迟…"
            for (k in rowSpeed.keys) {
                rowSpeed[k]?.text = "…"
                rowSpeed[k]?.setTextColor(SUB)
                rowDelay[k]?.text = "…"
                rowDelay[k]?.setTextColor(SUB)
            }
        }
    }

    override fun onTesting(name: String, index: Int, total: Int) {
        ui.post {
            testStage?.text = "测速 $index/$total · " + (nodes.firstOrNull { it.name == name }?.let { dispName(it) } ?: name)
            // 测速期间：已测完的按测速顺序留在上面，正在测的接在它们后面依次往下排
            val lv = nodeList
            if (lv != null) {
                val row = rowBox[name]
                if (row != null && row.parent === lv) {
                    val lp = row.layoutParams
                    lv.removeView(row)
                    val idx = (1 + speedDone.size).coerceAtMost(lv.childCount)
                    lv.addView(row, idx, lp)
                }
            }
            if (hl.isNotEmpty() && hl != name) {
                val old = nodes.firstOrNull { it.name == hl }
                rowBox[hl]?.background = bg(CARD, 12f)
                if (old != null) {
                    rowSpeed[hl]?.text = speedLabel(old)
                    rowSpeed[hl]?.setTextColor(speedColorOf(old))
                    rowDelay[hl]?.text = delayLabel(old)
                    rowDelay[hl]?.setTextColor(if (delayLabel(old) == "超时") RED else SUB)
                }
            }
            hl = name
            rowSpeed[name]?.text = "测速中…"
            rowSpeed[name]?.setTextColor(ACCENT)
            rowBox[name]?.background = bgStroke(CARD2, 12f, ACCENT, 1.5f)
        }
    }

    override fun onTestResult(n: Node, speedPhase: Boolean) {
        ui.post {
            val idx = nodes.indexOfFirst { it.name == n.name }
            if (idx >= 0) nodes[idx] = n
            if (!speedPhase) {
                delayDone.add(n.name)
                rowDelay[n.name]?.text = delayLabel(n)
                rowDelay[n.name]?.setTextColor(if (n.delay <= 0) RED else SUB)
            } else {
                speedDone.add(n.name)
                rowSpeed[n.name]?.text = speedLabel(n)
                rowSpeed[n.name]?.setTextColor(speedColorOf(n))
                rowDelay[n.name]?.text = delayLabel(n)
                rowDelay[n.name]?.setTextColor(if (n.delay <= 0) RED else SUB)
            }
            regionSig = ""
            fillRegions()
        }
    }

    override fun onTestProgress(pct: Int, stage: String) {
        ui.post {
            testBar?.progress = pct
            testPct?.text = "$pct%"
            testStage?.text = Regex("\\b([A-Z]{2})-(\\d+)").replace(stage) { m ->
                val cn = Parse.cnName(m.groupValues[1])
                if (cn.isEmpty()) m.value else cn + "-" + m.groupValues[2]
            }
        }
    }

    override fun onTestDone(list: List<Node>) {
        ui.post {
            syncKeepAwake()
            hl = ""
            if (list.isNotEmpty()) nodes = ArrayList(list)
            for (n in nodes) if (!speedDone.contains(n.name)) speedDone.add(n.name)
            sortNow()
            regionSig = ""
            fillRegions()
            progBox?.visibility = View.GONE
            testBtn?.text = "测速"
            testBtn?.background = bg(ACCENT, 10f)
            testBtn?.setTextColor(Color.WHITE)
            refreshOverview()
            toast("测速完成，共 ${nodes.size} 个节点")
        }
    }

    // ---------------- 获取 ----------------

    private fun pageFetch(): View {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(2f), dp(16f), dp(8f))
        col.addView(pageTitle("获取"))

        // 筛选模式：快速（默认）/ 完全。两枚胶囊 + 一行说明，时间预期直接写在下面，别让用户猜
        val modeCard = LinearLayout(this)
        modeCard.orientation = LinearLayout.VERTICAL
        modeCard.background = bg(CARD, 14f)
        modeCard.setPadding(dp(12f), dp(10f), dp(12f), dp(10f))

        val modeTitle = tv("筛选模式", 11, SUB)
        modeCard.addView(modeTitle)

        val segWrap = LinearLayout(this)
        segWrap.orientation = LinearLayout.HORIZONTAL
        segWrap.setPadding(0, dp(8f), 0, 0)

        val chipFast = LinearLayout(this)
        val chipFull = LinearLayout(this)
        val txtFast = tv("快速筛选", 13, TXT, true)
        val txtFull = tv("完全筛选", 13, SUB, true)
        txtFast.gravity = Gravity.CENTER
        txtFull.gravity = Gravity.CENTER
        chipFast.addView(txtFast, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, dp(36f)))
        chipFull.addView(txtFull, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, dp(36f)))
        segWrap.addView(chipFast, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val segGap = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        segGap.leftMargin = dp(8f)
        segWrap.addView(chipFull, segGap)
        modeCard.addView(segWrap)

        val modeHint = tv("", 11, SUB)
        modeHint.setLineSpacing(dp(2f).toFloat(), 1f)
        val mlp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        mlp.topMargin = dp(8f)
        modeCard.addView(modeHint, mlp)

        fun paintMode() {
            val full = Prefs.fetchFull(this)
            chipFast.background = if (full) bgStroke(CARD2, 12f, LINE, 1f) else bgStroke(0xFFEAF2FF.toInt(), 12f, ACCENT, 1.5f)
            chipFull.background = if (full) bgStroke(0xFFEAF2FF.toInt(), 12f, ACCENT, 1.5f) else bgStroke(CARD2, 12f, LINE, 1f)
            txtFast.setTextColor(if (full) SUB else ACCENT)
            txtFull.setTextColor(if (full) ACCENT else SUB)
            modeHint.text = if (full)
                "完全筛选 · 约 8–13 分钟\n全部候选都做真实握手（端口复测 2.4 秒，失败的再补一次），握手通过的节点全部用 3 路并行、每路 3 条连接 6 MB 做真实测速，前 12 名再独占带宽复核一次；不做小样本粗筛，不会把「首包慢但能跑」的节点误杀，可用节点留得最多。"
            else
                "快速筛选 · 约 40–90 秒\n只把最有希望的十几个候选做真实测速，拿到能立刻用的 5–10 条。日常刷网页、看视频够用；嫌不够稳就点「完全筛选」再跑一次。"
        }
        paintMode()
        fetchModeHint = modeHint
        // 已经在获取中（切页回来）就直接收起说明，别让进度被一大段说明顶到屏幕外
        modeHint.visibility = if (FetchHub.running || Fetch.running) View.GONE else View.VISIBLE
        chipFast.setOnClickListener { Prefs.setFetchFull(this, false); paintMode() }
        chipFull.setOnClickListener { Prefs.setFetchFull(this, true); paintMode() }

        col.addView(modeCard, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        val mclp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        mclp.bottomMargin = dp(10f)
        col.addView(gap(View(this), 0f), LinearLayout.LayoutParams(1, dp(10f)))

        if (FetchHub.running) {
            curPct = FetchHub.pct
            curStage = FetchHub.stage
        }

        val btn = FillButton(this)
        btn.label = "获取免费节点"
        btn.accent = ACCENT
        btn.textSizeSp = 17f
        btn.setOnClickListener {
            if (FetchHub.running || Fetch.running) {
                toast("正在获取中…")
                return@setOnClickListener
            }
            if (!canFetch(true)) return@setOnClickListener
            // 开始前只清掉已判定失效的节点，其余可用节点先留着照常能用；
            // 等这一批全部筛完再由 FetchService 整体替换（中途出错也不会把可用节点弄丢）
            // 只有运行期被重测明确判死的节点（alive=false）才清，没测过的一律保留
            val dead = nodes.filter { !it.alive }
            if (dead.isNotEmpty()) {
                nodes.removeAll(dead)
                renderNodes()
                appendLog("清掉 ${dead.size} 个已确认失效的节点，保留 ${nodes.size} 个可用节点继续使用")
            }
            // 扣次数放到真正开始抓取时（Fetch.run），避免服务没起来也白白用掉一次
            FetchHub.reset()
            // 点击即开始计时（服务真正起来会沿用这个起点），而不是等抓取启动才算
            FetchHub.startedAt = System.currentTimeMillis()
            FetchHub.report = null
            curPct = 0
            curStage = "等待开始"
            clearLog()
            bar?.progress = 0
            bar?.busy = true
            fetchStage?.text = "等待开始"
            startFetchService()
            usageView?.text = usageLine()
            syncFetchBtn()
        }
        fetchBtn = btn
        col.addView(btn, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, dp(56f)))

        val left = tv(usageLine(), 11, SUB)
        left.setPadding(dp(4f), dp(10f), 0, 0)
        usageView = left
        col.addView(left)

        bar = btn

        val stageRow = LinearLayout(this)
        stageRow.orientation = LinearLayout.HORIZONTAL
        stageRow.gravity = Gravity.CENTER_VERTICAL
        val stage = tv(curStage, 12, SUB)
        stageRow.addView(stage, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val ftv = tv(
            if (FetchHub.running && FetchHub.startedAt > 0)
                "已用 " + mmss(((System.currentTimeMillis() - FetchHub.startedAt) / 1000).toInt())
            else if (FetchHub.lastSeconds > 0) "用时 " + mmss(FetchHub.lastSeconds) else "",
            12, ACCENT, true
        )
        fetchTime = ftv
        stageRow.addView(ftv)
        fetchStage = stage
        fetchStageView = stage
        col.addView(stageRow)
        ui.removeCallbacks(fetchTick)
        ui.post(fetchTick)

        col.addView(gap(buildSubCard(), 12f))

        // 内容区：获取中显示进度日志，空闲时显示使用说明。
        // 两块都占满内容区、互斥显示，所以用 FrameLayout 叠放——用 LinearLayout 会各自占满高度、下面那块被挤出屏幕
        val content = FrameLayout(this)

        // 一行一个 TextView，按行追加：整段 TextView 一旦重设 text 就会先跳回开头再滚到底（看起来就是乱跳），
        // 按行追加天然不会回顶，也不用为了控制长度整段重排
        val sc = ScrollView(this)
        sc.setBackgroundColor(Color.TRANSPARENT)
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.setPadding(dp(10f), dp(8f), dp(10f), dp(8f))
        box.background = bg(LOGBG, 10f)
        sc.addView(box, android.widget.FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        logBox = box
        logScroll = sc
        logLines.clear()
        logPlaceholder = null
        logFollow = true
        val initLog = FetchHub.logs()
        if (initLog.isEmpty()) showLogPlaceholder()
        else for (l in initLog.takeLast(300)) addLogLine(l)
        // 内容高度一变（新日志进来、老行被裁掉）就贴到最底：放在 layout 回调里做，
        // 滚动和重绘在同一帧完成，不会出现「先到顶再到底」的闪跳
        box.addOnLayoutChangeListener { _, _, _, _, bottom, _, _, _, oldBottom ->
            if (bottom == oldBottom) return@addOnLayoutChangeListener
            if (!logFollow) return@addOnLayoutChangeListener
            val max = maxOf(0, bottom - sc.height)
            if (sc.scrollY != max) sc.scrollTo(0, max)
        }
        // 翻上去之后右下角浮一个「回到最新」，点一下回到实时日志并恢复跟随
        val logWrap = FrameLayout(this)
        logWrap.addView(sc, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        val jump = tv("回到最新 ↓", 11, Color.WHITE, true)
        jump.setPadding(dp(12f), dp(6f), dp(12f), dp(6f))
        jump.background = bg(ACCENT, 99f)
        val jlp = FrameLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        jlp.gravity = Gravity.BOTTOM or Gravity.END
        jlp.rightMargin = dp(12f)
        jlp.bottomMargin = dp(12f)
        jump.visibility = View.GONE
        jump.setOnClickListener {
            logFollow = true
            jump.visibility = View.GONE
            scrollLogToBottom()
        }
        logWrap.addView(jump, jlp)
        logJump = jump
        // 用户自己往上翻 = 想回头看前面的日志，这时停止跟随、右下角给「回到最新」，别把人拽回去
        sc.setOnScrollChangeListener { _, _, y, _, _ ->
            val max = maxOf(0, box.height - sc.height)
            val atBottom = y >= max - dp(24f)
            if (atBottom == logFollow) return@setOnScrollChangeListener
            logFollow = atBottom
            logJump?.visibility = if (atBottom) View.GONE else View.VISIBLE
        }
        sc.post { scrollLogToBottom() }
        content.addView(logWrap, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))

        val guideSc = ScrollView(this)
        guideSc.setBackgroundColor(Color.TRANSPARENT)
        val guideCol = LinearLayout(this)
        guideCol.orientation = LinearLayout.VERTICAL
        guideCol.setPadding(0, dp(8f), 0, dp(6f))
        guideHolder = guideCol
        buildGuide(guideCol)
        guideSc.addView(guideCol)
        content.addView(guideSc, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        fetchGuide = guideSc
        fetchLogWrap = sc

        col.addView(content, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        syncFetchBtn()
        return col
    }

    /** 获取页空闲时显示的说明卡（获取中隐藏，完成后重新出现） */
    private fun buildGuide(c: LinearLayout) {
        // 刚跑完一轮获取：内容区先给这份结果报告，保留到下次获取或重开 App
        val rep = FetchHub.report
        if (rep != null) { buildReport(c, rep); return }
        val n = nodes.size
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.background = bg(CARD, 16f)
        card.setPadding(dp(16f), dp(14f), dp(16f), dp(16f))

        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        val t1 = tv("使用说明", 15, TXT, true)
        head.addView(t1, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val chip = tv(if (n > 0) "已有 $n 个节点" else "暂无节点", 11, if (n > 0) GREEN else SUB)
        chip.background = bg(CARD2, 8f)
        chip.setPadding(dp(8f), dp(4f), dp(8f), dp(4f))
        head.addView(chip)
        card.addView(head)

        val intro = tv("AirPort 只做一件事：把公开渠道里还能用的免费节点挑出来，测完真实速度排给你。", 12, SUB)
        intro.setPadding(0, dp(8f), 0, dp(4f))
        card.addView(intro)

        fun item(no: String, title: String, desc: String) {
            val row = LinearLayout(this)
            row.orientation = LinearLayout.VERTICAL
            row.setPadding(0, dp(10f), 0, 0)
            val t = tv(no + "  " + title, 13, TXT, true)
            row.addView(t)
            val d = tv(desc, 12, SUB)
            d.setPadding(0, dp(3f), 0, 0)
            row.addView(d)
            card.addView(row)
        }

        item("1", "获取节点", "点上方按钮，自动抓取公开订阅并逐个真实握手测速，只留下能连通的。获取中可以随意切页面，不会中断。")
        item("2", "连接节点", "「节点」页点任意一行即可切换；顶部可切换按速度 / 延迟排序，也可以按国家分组、单独测速。")
        item("3", "开启代理", "回到「概览」打开大开关才真正接管流量，第一次会弹系统 VPN 授权，点允许即可。")
        item("4", "分流规则", "设置里开启「国内直连」后，国内 App 和网站不走代理，只有国外流量才绕出去；也可以手动排除指定 App。")
        item("5", "多设备用", "本页上方的「手机订阅」可把最近一次筛选出的全部可用节点打包成一个地址，导入 Clash / Shadowrocket，电脑和别的设备也能用同一批节点。")
        item("6", "会员", "免费版每天可获取 2 次节点、单次代理最长 30 分钟；年会员 19.9 元（365 天）、终身会员 49.9 元，不限次数不限时长，保留全部历史节点。")
        c.addView(gap(card, 6f))

        val tipCard = LinearLayout(this)
        tipCard.orientation = LinearLayout.VERTICAL
        tipCard.background = bg(CARD, 16f)
        tipCard.setPadding(dp(16f), dp(12f), dp(16f), dp(14f))
        tipCard.addView(tv("小提示", 13, TXT, true))
        val tips = tv(
            "· 免费节点来自公开渠道，随时可能失效，重新获取即可换一批\n" +
                    "· 节点变慢或掉线时，先点「测速」，不行再重新获取\n" +
                    "· 银行、支付、重要账号建议直连，不要走免费节点",
            12, SUB
        )
        tips.setPadding(0, dp(6f), 0, 0)
        tipCard.addView(tips)
        c.addView(gap(tipCard, 8f))

        val about = tv("AirPort · 免费节点自动筛选工具　作者 Rich", 11, SUB)
        about.gravity = Gravity.CENTER
        c.addView(gap(about, 10f))
    }

    /** 获取结果报告：一轮抓取的漏斗与最快节点，重开 App 后自动回到使用说明 */
    private fun buildReport(c: LinearLayout, r: FetchHub.Report) {
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.background = bg(CARD, 16f)
        card.setPadding(dp(16f), dp(14f), dp(16f), dp(16f))

        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        head.addView(tv("获取完成报告", 15, TXT, true),
            LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val tm = tv(SimpleDateFormat("HH:mm", Locale.ROOT).format(Date(r.at)), 11, SUB)
        tm.background = bg(CARD2, 8f)
        tm.setPadding(dp(8f), dp(4f), dp(8f), dp(4f))
        head.addView(tm)
        card.addView(head)

        val big = tv("可用 ${r.finalCount} 个", 22, TXT, true)
        big.setPadding(0, dp(10f), 0, 0)
        card.addView(big)
        val sub = tv("本轮用时 " + mmss(r.seconds) + " · 来源 ${r.srcOk}/${r.srcTotal} 个订阅源", 12, SUB)
        sub.setPadding(0, dp(3f), 0, dp(6f))
        card.addView(sub)

        // 漏斗：每一步往下筛掉多少
        fun step(label: String, value: String, strong: Boolean = false) {
            val row = LinearLayout(this)
            row.orientation = LinearLayout.HORIZONTAL
            row.gravity = Gravity.CENTER_VERTICAL
            row.setPadding(0, dp(7f), 0, dp(7f))
            row.addView(tv(label, 12, SUB), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            row.addView(tv(value, if (strong) 14 else 13, if (strong) ACCENT else TXT, strong))
            card.addView(row)
            val div = View(this)
            div.setBackgroundColor(LINE)
            card.addView(div, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(0.6f)))
        }
        step("原始解析", "${r.raw} 条")
        step("去重后", "${r.uniq} 个")
        step("端口可达", "${r.portOk} 个")
        step("握手通过", "${r.delayOk} 个")
        step("粗筛有速度", "${r.rough} 个")
        step("进入精测", "${r.refined} 个")
        step("达标", "${r.passedMin} 个")
        step("最终保留", "${r.finalCount} 个", true)

        if (r.finalCount > 0) {
            val best = LinearLayout(this)
            best.orientation = LinearLayout.VERTICAL
            best.background = bg(CARD2, 12f)
            best.setPadding(dp(12f), dp(10f), dp(12f), dp(10f))
            best.addView(tv("本轮最快", 11, SUB))
            val nm = tv(r.topName, 14, TXT, true)
            nm.setPadding(0, dp(3f), 0, 0)
            nm.maxLines = 1
            best.addView(nm)
            val sp = tv("${r.topSpeed.toInt()} KB/s · ${r.topDelay} ms · 平均 ${r.avgSpeed.toInt()} KB/s", 12, GREEN)
            sp.setPadding(0, dp(2f), 0, 0)
            best.addView(sp)
            c.addView(gap(card, 6f))
            c.addView(gap(best, 6f))
        } else {
            val none = tv("这一轮没有筛出可用节点，建议再点一次获取；连续为空可以在设置里放宽协议或延迟上限。", 12, SUB)
            none.setPadding(0, dp(10f), 0, 0)
            card.addView(none)
            c.addView(gap(card, 6f))
        }

        val rule = tv("达标线 ${r.minSpeed.toInt()} KB/s · 延迟上限 " +
                (if (r.maxDelay > 0) "${r.maxDelay} ms" else "不限") +
                "\n报告只保留到下次获取；重启 App 后这里恢复使用说明", 11, SUB)
        rule.setPadding(dp(4f), dp(4f), dp(4f), 0)
        c.addView(rule)
    }

    private fun usageLine(): String {
        return if (Prefs.isPro(this)) {
            "终身会员 · 无限获取"
        } else {
            val left = 2 - Prefs.freeUsed(this)
            "免费版每日 2 次 · 代理每天累计 30 分钟 · 今日已用 ${Prefs.freeUsed(this)}/2 次" +
                    if (left > 0) "，今日剩余 $left 次" else "，明天恢复，或开通会员"
        }
    }

    /** 是否可以发起获取；次数用完直接进会员页 */
    private fun canFetch(showWall: Boolean): Boolean {
        if (Prefs.isPro(this)) return true
        if (Prefs.freeUsed(this) < 2) return true
        if (showWall) freeWall("fetch")
        return false
    }

    /**
     * 免费额度用完的说明卡：先说清楚「额度是多少、什么时候恢复」，再给开通入口。
     * 以前是直接跳充值页，用户根本不知道自己是哪种额度用完了。
     */
    private fun freeWall(kind: String) {
        val title: String
        val body: String
        when (kind) {
            "fetch" -> {
                title = "今日获取次数已用完"
                body = "免费版每天可以获取 2 次节点，明天 00:00 自动恢复。已获取到的节点仍然可用，不受影响。"
            }
            "time" -> {
                title = "今日代理时长已用完"
                body = "免费版每天累计 30 分钟，明天 00:00 自动恢复。暂停再启动不会重置额度。"
            }
            else -> {
                title = "会员功能"
                body = "「" + kind + "」是会员功能，开通后立即可用。"
            }
        }
        cardDlg(
            title = title,
            sub = body,
            primaryText = "开通会员 · 不限次数不限时长",
            onPrimary = { openMember() },
            secondText = "知道了",
            onSecond = { },
            cancelText = null
        )
    }

    /**
     * 获取节点 / 测速期间不让屏幕休眠：这两个任务都要人盯着进度，
     * 中途黑屏再亮起来还得解锁，体验很差。用窗口标志 KEEP_SCREEN_ON 实现，
     * 不需要任何运行时权限，也不会像 WakeLock 那样在后台偷电。
     */
    private fun syncKeepAwake() {
        val busy = FetchHub.running || Fetch.running || SpeedTest.running
        if (busy) window.addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        else window.clearFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    private fun syncFetchBtn() {
        val on = FetchHub.running || Fetch.running
        val b = fetchBtn ?: return
        b.isClickable = !on
        b.busy = on
        b.progress = curPct
        b.invalidate()
        fetchGuide?.visibility = if (on) View.GONE else View.VISIBLE
        fetchLogWrap?.visibility = if (on) View.VISIBLE else View.GONE
        fetchStageView?.visibility = if (on) View.VISIBLE else View.GONE
        // 获取中把「两种筛选模式」那段说明收起来：按钮跟着上移，进度和日志多留出几行
        fetchModeHint?.visibility = if (on) View.GONE else View.VISIBLE
        val hs = headState ?: return
        if (on) {
            hs.text = "获取中 $curPct% ›"
            hs.visibility = View.VISIBLE
        } else {
            hs.visibility = View.GONE
        }
        syncKeepAwake()
    }

    private fun startFetchService() {
        // 新一轮获取：手里这批可用节点先照常留着用，不清空；
        // 等整批筛完由 finish/onDone 一次性整体替换成新拿到的节点。
        speedDone.clear()
        hl = ""
        regionSig = ""
        renderNodes()
        guideHolder?.let { gh -> gh.removeAllViews(); buildGuide(gh) }
        val i = Intent(this, FetchService::class.java)
        try {
            if (Build.VERSION.SDK_INT >= 26) startForegroundService(i) else startService(i)
        } catch (e: Exception) {
            toast("启动获取失败：$e")
        }
    }

    // 日志按批刷新：内核/服务在后台线程一行一行地写，这里先攒起来，每 150 毫秒统一追加一次，
    // 避免几百行日志把主线程压满
    private val logBuf = StringBuilder()
    private var logScheduled = false
    private val logHandler = android.os.Handler(android.os.Looper.getMainLooper())
    private val logFlushTask = Runnable { flushLog() }

    private val logLines = ArrayList<TextView>()
    private var logPlaceholder: TextView? = null
    private var logFollow = true
    private var logJump: View? = null

    private fun appendLog(s: String) {
        if (logBox == null) return
        // 后台线程（内核/服务）也会往这里写，StringBuilder 不是线程安全的，串一下防止日志串行错乱
        synchronized(logBuf) { logBuf.append(s).append('\n') }
        if (logBuf.length > 8000) { flushLog(); return }
        if (!logScheduled) {
            logScheduled = true
            logHandler.postDelayed(logFlushTask, 150)
        }
    }

    private fun flushLog() {
        logScheduled = false
        if (logBox == null) { synchronized(logBuf) { logBuf.setLength(0) }; return }
        val add = synchronized(logBuf) {
            val t = logBuf.toString()
            logBuf.setLength(0)
            t
        }
        if (add.isEmpty()) return
        for (line in add.split('\n')) if (line.isNotEmpty()) addLogLine(line)
    }

    private fun showLogPlaceholder() {
        val box = logBox ?: return
        if (logPlaceholder != null) return
        val t = tv("进度日志会显示在这里：几点几分、做到哪一步、耗时多久", 11, SUB)
        box.addView(t)
        logPlaceholder = t
    }

    private fun clearLog() {
        val box = logBox ?: return
        box.removeAllViews()
        logLines.clear()
        logPlaceholder = null
        logFollow = true
        logJump?.visibility = View.GONE
        showLogPlaceholder()
    }

    private fun addLogLine(line: String) {
        val box = logBox ?: return
        logPlaceholder?.let { box.removeView(it); logPlaceholder = null }
        val t = tv(line, 11, SUB)
        t.setPadding(0, dp(2f), 0, dp(2f))
        box.addView(t)
        logLines.add(t)
        // 只留最近 400 行：旧日志还在 FetchHub 的日志文件里，界面不会被无限撑大也不会整段重排
        while (logLines.size > 400) box.removeView(logLines.removeAt(0))
    }

    /** 贴底跟随：只在用户本来就停在底部时往下跟，避免把正在往回看的人拽走 */
    private fun scrollLogToBottom() {
        val sc = logScroll ?: return
        val box = logBox ?: return
        if (!logFollow) return
        val max = maxOf(0, box.height - sc.height)
        if (sc.scrollY != max) sc.scrollTo(0, max)
    }

    // ---------------- 设置 ----------------

    private fun buildFloatPreview(): View {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bg(0xFF23282F.toInt(), 14f)
        box.gravity = Gravity.CENTER
        box.setPadding(dp(12f), dp(20f), dp(12f), dp(20f))

        val pill = LinearLayout(this)
        pill.orientation = LinearLayout.HORIZONTAL
        pill.gravity = Gravity.CENTER_VERTICAL

        val dot = View(this)
        pill.addView(dot, LinearLayout.LayoutParams(dp(5f), dp(5f)))

        val t = TextView(this)
        t.text = "↓ 1.2M  ↑ 86K"
        t.includeFontPadding = false
        pill.addView(t)

        // 胶囊按内容自适应宽度，并水平居中，模拟真实悬浮条
        box.gravity = Gravity.CENTER
        box.addView(
            pill,
            LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        )
        val tip = tv("预览：真实桌面上的样子", 11, 0xFF9AA6B6.toInt())
        tip.setPadding(0, dp(10f), 0, 0)
        box.addView(tip)

        floatPreview = pill
        previewDot = dot
        previewText = t
        applyPreview()
        return box
    }

    private fun applyPreview() {
        val pill = floatPreview ?: return
        val sc = Prefs.floatScale(this).coerceIn(40, 260) / 100f
        val a = (Prefs.floatAlpha(this).coerceIn(20, 100) * 2.55f).toInt()
        val shape = GradientDrawable()
        shape.shape = GradientDrawable.RECTANGLE
        shape.cornerRadius = dp(100f).toFloat()
        shape.setColor((a shl 24) or 0x0B0F14)
        pill.background = shape
        pill.setPadding(dp(9f * sc), dp(4f * sc), dp(9f * sc), dp(4f * sc))
        val col = NetFloat.COLORS[Prefs.floatColor(this).coerceIn(0, NetFloat.COLORS.size - 1)]
        previewText?.let {
            it.setTextColor(col)
            it.setTextSize(android.util.TypedValue.COMPLEX_UNIT_SP, 11f * sc)
        }
        previewDot?.let {
            val d = dp(5f * sc)
            val lpp = LinearLayout.LayoutParams(d, d)
            lpp.rightMargin = dp(5f * sc)
            it.layoutParams = lpp
            val ds = GradientDrawable()
            ds.shape = GradientDrawable.OVAL
            ds.setColor(col)
            it.background = ds
        }
    }

    /** 设置一级目录：功能一项没少，按类归到二级页，先看目录再进细节 */
    private var setSub = 0
    /** 一次只跑一个安装包下载 */
    private var downloading = false
    /** 后台线程用它判断要不要停 */
    @Volatile
    private var dlCancel = false
    /** 已下好、等着装的包；用户去系统设置开权限回来时靠它接着装，不重复下载 */
    private var pendingApk: java.io.File? = null
    private var pendingApkPage: String = ""
    /** 因为缺「安装未知应用」权限被打断的动作，授权回来后自动接着做 */
    private var pendingAfterGrant: (() -> Unit)? = null

    private fun pageSettings(): View {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(6f), dp(16f), dp(16f))
        val vn = try {
            packageManager.getPackageInfo(packageName, 0).versionName
        } catch (t: Throwable) {
            ""
        }

        if (setSub == 0) {
        col.addView(pageTitle("设置"))
        val pro = Prefs.isPro(this)
        if (pro) {
            // 已开通：换成深色金边「会员卡」，把状态做成一张身份卡，而不是一行设置项
            col.addView(proCard())
        } else {
            val m = LinearLayout(this)
            m.orientation = LinearLayout.VERTICAL
            val mHead = LinearLayout(this)
            mHead.orientation = LinearLayout.HORIZONTAL
            mHead.gravity = Gravity.CENTER_VERTICAL
            val mt = LinearLayout(this)
            mt.orientation = LinearLayout.VERTICAL
            mt.addView(tv("升级会员", 18, TXT, true))
            mt.addView(tv("年会员 ¥19.9 · 终身会员 ¥49.9", 12, SUB))
            mHead.addView(mt, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            val price = tv("¥19.9 起", 22, ACCENT, true)
            price.gravity = Gravity.CENTER_VERTICAL
            mHead.addView(price)
            m.addView(mHead)

            // 免费版：把权益摊开讲清楚，直接给出开通入口
            val perks = arrayOf(
                "不限次数、不限时长使用（免费版每日 2 次 · 代理每天累计 30 分钟）",
                "节点源每日维护，失效线路自动剔除补充",
                "解锁悬浮窗网速、手机订阅导出等全部功能",
                "永久有效 · 换机可用同一设备码找作者迁移"
            )
            for (t in perks) {
                val row = tv("✓  " + t, 12, TXT)
                row.setPadding(0, dp(9f), 0, 0)
                m.addView(row)
            }
            val mgo = button("选择套餐开通", ACCENT, Color.WHITE)
            mgo.textSize = 15f
            mgo.gravity = Gravity.CENTER
            mgo.includeFontPadding = false
            mgo.setPadding(dp(16f), 0, dp(16f), 0)
            val mlp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(52f))
            mlp.topMargin = dp(14f)
            mgo.layoutParams = mlp
            mgo.setOnClickListener { openMember() }
            m.addView(mgo)
            col.addView(card(m, 16f))
        }
            col.addView(updateCard(vn ?: ""))
            col.addView(entryCard())
            col.addView(serviceEntryCard())
            col.addView(legalCard())
            col.addView(gap(card(powerCard(), 14f)))
        val about = tv("AirPort " + vn + " · 免费节点自动获取、分流与智能切换\n节点来自公开订阅源，仅用于学习与网络调试", 11, SUB)
        about.setPadding(0, dp(18f), 0, 0)
        col.addView(about)
            return scroll(col)
        }

        col.addView(subHead())
        when (setSub) {
            8 -> col.addView(servicePage())
            // 1 节点筛选：和电脑端「设置 → 节点筛选」一一对应，节点数量也归在这里
            1 -> {
                col.addView(AdvSet.build(this, 0))
                val np = LinearLayout(this)
                np.orientation = LinearLayout.HORIZONTAL
                np.gravity = Gravity.CENTER_VERTICAL
                np.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
                val npCol = LinearLayout(this)
                npCol.orientation = LinearLayout.VERTICAL
                npCol.addView(tv("节点数量", 15, TXT, true))
                val npSum = tv(nodeCountSummary(), 11, SUB)
                npCol.addView(npSum)
                np.addView(npCol, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                np.addView(tv("\u203a", 22, SUB, true))
                np.setOnClickListener { nodeCountDialog(npSum) }
                col.addView(gap(card(np, 0f)))
            }
            // 2 分流规则
            2 -> {
                val rp = LinearLayout(this)
                rp.orientation = LinearLayout.VERTICAL
                val rt = LinearLayout(this)
                rt.orientation = LinearLayout.VERTICAL
                rt.addView(tv("分流规则", 15, TXT, true))
                val rDesc = tv(if (Prefs.smartRoute(this)) "国内网站/App 直连，国外走代理" else "所有流量都走代理节点（局域网除外）", 11, SUB)
                rt.addView(rDesc)
                rp.addView(rt)
                val seg = LinearLayout(this)
                seg.orientation = LinearLayout.HORIZONTAL
                val segSmart = tv("智能分流", 13, SUB, true)
                val segGlobal = tv("全部走代理", 13, SUB, true)
                for (sb in arrayOf(segSmart, segGlobal)) {
                    sb.gravity = Gravity.CENTER
                    sb.setPadding(dp(6f), dp(11f), dp(6f), dp(11f))
                    val slp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                    slp.setMargins(dp(0f), dp(10f), dp(6f), 0)
                    seg.addView(sb, slp)
                }
                val repaintSeg = {
                    val smart = Prefs.smartRoute(this)
                    segSmart.background = bg(if (smart) ACCENT else CARD2, 12f)
                    segSmart.setTextColor(if (smart) Color.WHITE else SUB)
                    segGlobal.background = bg(if (smart) CARD2 else ACCENT, 12f)
                    segGlobal.setTextColor(if (smart) SUB else Color.WHITE)
                    rDesc.text = if (smart) "国内网站/App 直连，国外走代理" else "所有流量都走代理节点（局域网除外）"
                }
                repaintSeg()
                segSmart.setOnClickListener {
                    Prefs.setRouteMode(this, "smart")
                    repaintSeg()
                    resetConn()
                }
                segGlobal.setOnClickListener {
                    Prefs.setRouteMode(this, "global")
                    repaintSeg()
                    resetConn()
                }
                rp.addView(seg)
                val ruleRow = entry("自定义排除 / 规则详情", "规则库、自定义排除域名、当前生效规则") { openRules() }
                rp.addView(gap(ruleRow.root, 6f))
                val appRow = entry("排除的应用", appSummary()) { openApps() }
                rp.addView(gap(appRow.root, 2f))
                col.addView(gap(card(rp, 14f)))
            }
            // 3 网络与代理：内核选项（IPv6 / 嗅探 / DNS）
            3 -> col.addView(AdvSet.build(this, 2))
            // 4 更新与切换：自动获取的时机 + 自动切换最快节点
            4 -> {
                col.addView(AdvSet.build(this, 1))
                val c1 = LinearLayout(this)
                c1.orientation = LinearLayout.HORIZONTAL
                c1.gravity = Gravity.CENTER_VERTICAL
                val txt = LinearLayout(this)
                txt.orientation = LinearLayout.VERTICAL
                txt.addView(tv("自动切换最快节点", 15, TXT, true))
                txt.addView(tv(autoSwitchBasis(), 11, SUB))
                c1.addView(txt, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                val isOn = Prefs.autoSwitch(this)
                val pro = Prefs.isPro(this)
                val asw = tv(
                    if (!pro) "会员" else if (isOn) "开" else "关",
                    14, if (pro && isOn) GREEN else SUB, true
                )
                asw.background = bg(CARD2, 10f)
                asw.setPadding(dp(14f), dp(8f), dp(14f), dp(8f))
                asw.setOnClickListener {
                    if (!Prefs.isPro(this)) { freeWall("自动切换最快节点"); return@setOnClickListener }
                    val v = !Prefs.autoSwitch(this)
                    Prefs.setAutoSwitch(this, v)
                    asw.text = if (v) "开" else "关"
                    asw.setTextColor(if (v) GREEN else SUB)
                }
                c1.addView(asw)
                col.addView(gap(card(c1, 14f)))
            }
            // 5 悬浮窗与诊断：悬浮窗网速 + 日志导出 + 内核状态
            5 -> {
                val fEntry = LinearLayout(this)
                fEntry.orientation = LinearLayout.HORIZONTAL
                fEntry.gravity = Gravity.CENTER_VERTICAL
                fEntry.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
                val fel = LinearLayout(this)
                fel.orientation = LinearLayout.VERTICAL
                fel.addView(tv("悬浮窗网速", 15, TXT, true))
                fel.addView(tv(floatSummary(), 11, SUB))
                fEntry.addView(fel, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                fEntry.addView(tv("\u203a", 22, SUB, true))
                fEntry.setOnClickListener { openFloatPage() }
                col.addView(gap(card(fEntry, 0f)))
                col.addView(AdvSet.build(this, 3))
                col.addView(AdvSet.build(this, 4))
            }
            // 6 外观与显示：主题（安卓独有，电脑端跟随系统）
            6 -> {
                val ap = LinearLayout(this)
                ap.orientation = LinearLayout.VERTICAL
                ap.addView(tv("外观", 15, TXT, true))
                ap.addView(tv("深色、浅色或跟随系统", 11, SUB))
                val themeRow = LinearLayout(this)
                themeRow.orientation = LinearLayout.HORIZONTAL
                themeRow.setPadding(0, dp(10f), 0, 0)
                for (mo in intArrayOf(0, 1, 2)) {
                    val on = Prefs.themeMode(this) == mo
                    val chip = tv(Theme.label(mo), 12, if (on) Color.WHITE else TXT, on)
                    chip.gravity = Gravity.CENTER
                    chip.background = if (on) bg(ACCENT, 10f) else bgStroke(CARD2, 10f, LINE, 1f)
                    chip.setPadding(dp(10f), dp(8f), dp(10f), dp(8f))
                    chip.setOnClickListener {
                        Prefs.setThemeMode(this, mo)
                        Theme.apply(this)
                        backdrop?.refresh()
                        recreate()
                    }
                    val lp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                    lp.rightMargin = dp(8f)
                    themeRow.addView(chip, lp)
                }
                ap.addView(themeRow)

                // 玻璃透明度：对应 iOS 27 外观里的 Liquid Glass 滑杆（极致通透 → 完全不透）
                ap.addView(gap(hairline(0f), 12f))
                val glassRow = LinearLayout(this)
                glassRow.orientation = LinearLayout.HORIZONTAL
                glassRow.gravity = Gravity.CENTER_VERTICAL
                glassRow.minimumHeight = dp(44f)
                val glassCol = LinearLayout(this)
                glassCol.orientation = LinearLayout.VERTICAL
                glassCol.addView(tv("玻璃透明度", 15, TXT, true))
                val gs = tv(Glass.levelLabel(Prefs.glassLevel(this)), 11, SUB)
                gs.setPadding(0, dp(3f), 0, 0)
                glassCol.addView(gs)
                glassRow.addView(glassCol, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
                glassRow.addView(tv("\u203a", 22, SUB, true))
                glassRow.setOnClickListener {
                    var dlg: android.app.Dialog? = null
                    val box = LinearLayout(this)
                    box.orientation = LinearLayout.VERTICAL
                    val cur = Prefs.glassLevel(this)
                    for (i in 0..4) {
                        val label = Glass.levelLabel(i) + if (i == cur) "  \u2713" else ""
                        val row = tv(label, 15, if (i == cur) ACCENT else TXT, i == cur)
                        row.minimumHeight = dp(44f)
                        row.gravity = Gravity.CENTER_VERTICAL
                        row.setPadding(0, dp(6f), 0, dp(6f))
                        row.setOnClickListener {
                            Prefs.setGlassLevel(this, i)
                            Theme.apply(this)
                            dlg?.dismiss()
                            recreate()
                        }
                        box.addView(row)
                    }
                    dlg = cardDlg("玻璃透明度", "同 iOS 27：从极致通透到完全不透", box, cancelText = "取消")
                }
                ap.addView(glassRow)
                col.addView(gap(card(ap, 14f)))
            }
            // 7 权限与后台
            else -> {
                val c4 = LinearLayout(this)
                c4.orientation = LinearLayout.VERTICAL
                // 后台消息通道状态：被系统限流时就地给动作，而不是等用户发现收不到消息
                val wh = watchHealth()
                val watchRow = entry("后台消息提醒", wh.second) { openAppDetail() }
                watchRow.sub?.setTextColor(if (wh.first) GREEN else WARN)
                c4.addView(gap(watchRow.root, 2f))
                if (!wh.first) {
                    val tip = tv(
                        "打开下面「自启动 / 省电策略」，把省电策略改为「无限制」，后台才会实时收到作者回复。",
                        11, SUB
                    )
                    tip.setPadding(dp(16f), dp(2f), dp(16f), dp(10f))
                    c4.addView(tip)
                }
                var permSub: TextView? = null
                val permRow = entry("通知权限", notifSummary()) {
                    requestRuntimePerms()
                    permSub?.text = notifSummary()
                }
                permSub = permRow.sub
                c4.addView(gap(permRow.root, 2f))
                val bgRow = entry("电池白名单", "允许后台常驻，锁屏或切走后不被系统清掉") { askBattery() }
                c4.addView(gap(bgRow.root, 2f))
                val miRow = entry("自启动 / 省电策略", "MIUI、澎湃系统里给 AirPort 放开后台限制") { openMiui() }
                c4.addView(gap(miRow.root, 2f))
                col.addView(gap(card(c4, 14f)))
            }
        }
        return scroll(col)
    }

    /** 未读小红点：直径 8dp，紧贴前面的文字 6dp */
    private fun unreadDot(): View {
        val d = View(this)
        d.background = bg(0xFFE5484D.toInt(), 4f)
        val lp = LinearLayout.LayoutParams(dp(8f), dp(8f))
        lp.leftMargin = dp(6f)
        d.layoutParams = lp
        return d
    }

    /** 一级入口卡片：联系客服 */
    private fun serviceEntryCard(): View {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(dp(12f), dp(13f), dp(12f), dp(13f))
        row.minimumHeight = dp(56f)          // HIG：行级命中区 ≥44pt
        val colv = LinearLayout(this)
        colv.orientation = LinearLayout.VERTICAL
        // 标题 + 未读红点：红点紧跟文字（HIG：未读指示属于条目本身）
        val titleRow = LinearLayout(this)
        titleRow.orientation = LinearLayout.HORIZONTAL
        titleRow.gravity = Gravity.CENTER_VERTICAL
        titleRow.addView(tv("联系客服", 15, TXT, true))
        val sDot = unreadDot()
        sDot.visibility = if (Prefs.chatUnread(this)) View.VISIBLE else View.GONE
        titleRow.addView(sDot)
        serviceDot = sDot
        colv.addView(titleRow)
        val sub = tv("在线对话 · 常见问题 · 我的设备码", 11, SUB)
        sub.setPadding(0, dp(3f), 0, 0)
        colv.addView(sub)
        row.addView(colv, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(tv("\u203a", 20, SUB, true))
        row.setOnClickListener {
            setSub = 8
            switchPage(3)
        }
        pressable(row)
        box.addView(row)
        return gap(card(box, 4f))
    }

    /** 二级页：联系客服（HIG：分组卡片、单一主操作、44dp 命中区） */
    private fun servicePage(): View {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(2f), dp(16f), dp(16f))

        // 名片 + 主操作
        val hero = LinearLayout(this)
        hero.orientation = LinearLayout.VERTICAL
        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        val avatar = TextView(this)
        avatar.text = "客"
        avatar.textSize = 17f
        avatar.setTextColor(Color.WHITE)
        avatar.gravity = Gravity.CENTER
        avatar.background = bg(ACCENT, 22f)
        head.addView(avatar, LinearLayout.LayoutParams(dp(44f), dp(44f)))
        val info = LinearLayout(this)
        info.orientation = LinearLayout.VERTICAL
        info.addView(tv("AirPort 客服", 15, TXT, true))
        info.addView(tv("Rich · 人工回复，不是机器人", 11, SUB))
        val ilp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
        ilp.leftMargin = dp(12f)
        head.addView(info, ilp)
        hero.addView(head)

        val stat = LinearLayout(this)
        stat.orientation = LinearLayout.HORIZONTAL
        stat.gravity = Gravity.CENTER_VERTICAL
        stat.setPadding(0, dp(12f), 0, 0)
        val dot = View(this)
        dot.background = bg(GREEN, 4f)
        stat.addView(dot, LinearLayout.LayoutParams(dp(8f), dp(8f)))
        val st = tv("在线 · 通常 10 分钟内回复", 11, GREEN, true)
        st.setPadding(dp(6f), 0, 0, 0)
        stat.addView(st)
        hero.addView(stat)
        val hours = tv("服务时间 09:00–23:00，其余时间留言次日上午回复", 11, SUB)
        hours.setPadding(0, dp(4f), 0, 0)
        hero.addView(hours)
        if (Prefs.chatUnread(this)) {
            val un = tv("作者回复了一条新消息，点下面开始对话查看", 11, 0xFFE5484D.toInt(), true)
            un.setPadding(0, dp(8f), 0, 0)
            hero.addView(un)
        }

        val go = button("开始在线对话", ACCENT, Color.WHITE)
        go.textSize = 16f
        go.gravity = Gravity.CENTER
        go.includeFontPadding = false
        val glp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(52f))
        glp.topMargin = dp(14f)
        go.layoutParams = glp
        go.setOnClickListener { openChat() }
        hero.addView(go)
        col.addView(card(hero, 16f))

        // 常见问题：点一条直接带着问题进对话
        val faq = LinearLayout(this)
        faq.orientation = LinearLayout.VERTICAL
        faq.addView(tv("常见问题", 13, SUB, true))
        val qs = arrayOf(
            "激活码怎么用？",
            "付款后多久开通？",
            "会员突然失效了怎么办？",
            "节点全部连不上怎么办？"
        )
        val as_ = arrayOf(
            "会员页点「已有激活码 · 去激活」，粘贴后自动识别",
            "核对到账后直接为你开通，通常几分钟内完成",
            "把设备码发给客服，核对后可以恢复授权",
            "先在节点页点「重新测速」，仍然不行再找客服"
        )
        for (i in qs.indices) {
            if (i > 0) {
                val ln = View(this)
                ln.setBackgroundColor(LINE)
                val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1)
                lp.leftMargin = dp(12f)
                lp.rightMargin = dp(12f)
                faq.addView(ln, lp)
            }
            val r = LinearLayout(this)
            r.orientation = LinearLayout.HORIZONTAL
            r.gravity = Gravity.CENTER_VERTICAL
            r.setPadding(dp(12f), dp(12f), dp(12f), dp(12f))
            r.minimumHeight = dp(56f)
            val txt = LinearLayout(this)
            txt.orientation = LinearLayout.VERTICAL
            txt.addView(tv(qs[i], 15, TXT, true))
            val an = tv(as_[i], 11, SUB)
            an.setPadding(0, dp(3f), 0, 0)
            txt.addView(an)
            r.addView(txt, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            r.addView(tv("\u203a", 20, SUB, true))
            val q = qs[i]
            r.setOnClickListener { openChat(q) }
            pressable(r)
            faq.addView(r)
        }
        val faqGap = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        faqGap.topMargin = dp(14f)
        col.addView(gap(card(faq, 4f), 0f), faqGap)

        // 我的设备码：报给客服最快
        val dc = LinearLayout(this)
        dc.orientation = LinearLayout.HORIZONTAL
        dc.gravity = Gravity.CENTER_VERTICAL
        val dcol = LinearLayout(this)
        dcol.orientation = LinearLayout.VERTICAL
        dcol.addView(tv("我的设备码", 15, TXT, true))
        val dev = Prefs.deviceCode(this)
        val dv = tv(dev, 13, SUB)
        dv.setPadding(0, dp(3f), 0, 0)
        dcol.addView(dv)
        dc.addView(dcol, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val cp = smallBtn("复制", CARD2, TXT)
        cp.textSize = 13f
        cp.setOnClickListener {
            copy(dev)
            toast("设备码已复制：" + dev)
        }
        dc.addView(cp)
        val dcGap = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        dcGap.topMargin = dp(14f)
        col.addView(gap(card(dc, 14f), 0f), dcGap)

        val note = tv("对话记录只保存在本机。客服不会向你索要支付密码、短信验证码或远程控制权限。", 11, SUB)
        note.setPadding(0, dp(14f), 0, 0)
        col.addView(note)
        return col
    }

    /** 二级页顶部：返回 + 标题 */
    private fun subHead(): View {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(0, 0, 0, dp(8f))
        val back = tv("\u2039 设置", 14, ACCENT, true)
        back.setPadding(0, dp(10f), dp(14f), dp(10f))
        back.setOnClickListener {
            setSub = 0
            switchPage(3)
        }
        row.addView(back)
        val titles = arrayOf("", "节点筛选", "分流规则", "网络与代理", "更新与切换", "悬浮窗与诊断", "外观与显示", "权限与后台", "联系客服")
        val t = tv(titles.getOrElse(setSub) { "" }, 16, TXT, true)
        t.setPadding(0, dp(10f), 0, dp(10f))
        row.addView(t)
        if (setSub == 8 && Prefs.chatUnread(this)) row.addView(unreadDot())
        return row
    }

    /** 免责声明与用户协议全文 */
    private val LEGAL = """一、软件性质
AirPort 是一款本地网络调试与代理客户端工具，只在你自己的设备上运行。软件本身不提供、不销售、不运营任何网络线路、服务器或通信服务，也不代理、不转发、不存储任何用户的上网内容。

二、节点来源
软件内置的订阅地址均来自互联网上公开可访问的第三方免费分享源。这些节点的来源、质量、合法性由第三方负责，作者无法核实也不作任何保证；你可以自行添加、删除或关闭这些源。

三、合规使用
你应当在所在国家或地区法律法规允许的范围内使用本软件，并对自己的全部使用行为负责。不得利用本软件从事任何违法活动，包括但不限于：传播违法或侵权信息、侵犯他人隐私、攻击他人网络与系统、绕过依法应当遵守的网络管理措施。在中国大陆，未经电信主管部门批准擅自建立或使用跨境通信通道可能违反相关法律法规，是否使用、如何使用由你自行判断并承担全部后果。

四、会员费用
软件内的会员费用是软件技术服务费（对应本地加速、自动优选、分流规则、无限测速与技术支持等功能），不是任何网络接入服务、线路或流量的对价。

五、无担保与责任限制
本软件按“现状”提供，不对可用性、连续性、稳定性、适用性作任何明示或默示担保。因使用或无法使用本软件导致的任何直接或间接损失（含数据丢失、业务中断、第三方索赔），作者不承担赔偿责任。

六、其他
作者有权在不另行通知的情况下调整、暂停或终止软件的任何功能。若你不同意上述任一条款，请立即停止使用并卸载本软件。"""

    /** 设置页里的「免责声明」入口 */
    private fun legalCard(): View {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        head.addView(tv("免责声明与用户协议", 15, TXT, true), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val b = smallBtn("查看全文", CARD2, TXT)
        b.textSize = 13f
        head.addView(b)
        box.addView(head)
        val sub = tv("本地代理工具，节点来自公开免费源；请在法律允许的范围内使用", 11, SUB)
        sub.setPadding(0, dp(4f), 0, 0)
        box.addView(sub)
        val click = View.OnClickListener { showLegal(false) }
        box.setOnClickListener(click)
        b.setOnClickListener(click)
        return gap(card(box, 14f))
    }

    private fun appVer(): String = try {
        packageManager.getPackageInfo(packageName, 0).versionName ?: ""
    } catch (t: Throwable) {
        ""
    }

    /** 免责声明窗口：gate=true 时是启动时的同意门槛，不同意就退出 App */
    private fun showLegal(gate: Boolean) {
        val dlg = android.app.Dialog(this)
        if (gate) legalDlg = dlg
        val root = LinearLayout(this)
        root.orientation = LinearLayout.VERTICAL
        root.background = bg(0xFFFFFFFF.toInt(), 20f)
        root.setPadding(dp(18f), dp(18f), dp(18f), 0)

        val title = tv("免责声明与用户协议", 17, 0xFF101822.toInt(), true)
        root.addView(title)
        val tip = tv(
            if (gate) "使用前请阅读并同意以下条款" else "Rich · AirPort " + appVer(),
            11, 0xFF8A8F98.toInt()
        )
        tip.setPadding(0, dp(4f), 0, dp(10f))
        root.addView(tip)

        val sv = ScrollView(this)
        sv.isFillViewport = true
        val body = tv(LEGAL, 12, 0xFF2C3138.toInt())
        body.setLineSpacing(dp(4f).toFloat(), 1f)
        body.setPadding(0, 0, dp(6f), 0)
        sv.addView(body)
        val slp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f)
        slp.bottomMargin = dp(8f)
        root.addView(sv, slp)

        val bar = LinearLayout(this)
        bar.orientation = LinearLayout.HORIZONTAL
        val vline = View(this)
        vline.setBackgroundColor(0xFFE9E9EE.toInt())
        if (gate) {
            val no = tv("不同意并退出", 15, 0xFF8A8F98.toInt())
            no.gravity = Gravity.CENTER
            val yes = tv("同意并继续", 15, ACCENT, true)
            yes.gravity = Gravity.CENTER
            bar.addView(no, LinearLayout.LayoutParams(0, dp(52f), 1f))
            bar.addView(vline, LinearLayout.LayoutParams(dp(0.6f), dp(30f)))
            bar.addView(yes, LinearLayout.LayoutParams(0, dp(52f), 1f))
            no.setOnClickListener {
                // 不同意：不写任何「已同意」状态，退出后下次进来还要重新弹
                legalAccepted = false
                dlg.dismiss()
                finishAffinity()
            }
            yes.setOnClickListener {
                legalAccepted = true
                Prefs.setLegalOk(this, true)
                dlg.dismiss()
                // 首次安装：同意免责声明后紧接着弹一次使用说明（看过就记下来，不再打扰）
                if (!Prefs.guideOk(this)) ui.postDelayed({ showGuide() }, 260L)
            }
        } else {
            val ok = tv("关闭", 15, ACCENT, true)
            ok.gravity = Gravity.CENTER
            bar.addView(ok, LinearLayout.LayoutParams(0, dp(52f), 1f))
            ok.setOnClickListener { dlg.dismiss() }
        }
        root.addView(bar)

        dlg.setContentView(root)
        dlg.window?.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(Color.TRANSPARENT))
        dlg.setCanceledOnTouchOutside(!gate)
        // 门槛窗口不允许返回键直接关掉，否则绕开同意就进主界面了
        dlg.setCancelable(!gate)
        if (gate) {
            dlg.setOnKeyListener { _, keyCode, event ->
                if (keyCode == android.view.KeyEvent.KEYCODE_BACK && event.action == android.view.KeyEvent.ACTION_UP) {
                    legalAccepted = false
                    dlg.dismiss()
                    finishAffinity()
                    true
                } else false
            }
        }
        dlg.show()
        val w = (resources.displayMetrics.widthPixels * 0.9f).toInt()
        val h = (resources.displayMetrics.heightPixels * 0.74f).toInt()
        dlg.window?.setLayout(w, h)
    }

    /**
     * 首次安装的使用说明：先讲清「打开就自动抓免费节点 → 两种筛选 → 选节点开代理」，
     * 主按钮直接把人送到获取页并开始抓，省掉「进来一脸懵」的一段。
     */
    private fun showGuide() {
        val dlg = android.app.Dialog(this)
        val wrap = android.widget.FrameLayout(this)
        val cardL = LinearLayout(this)
        cardL.orientation = LinearLayout.VERTICAL
        cardL.background = bg(CARD, 20f)
        cardL.setPadding(dp(20f), dp(20f), dp(20f), dp(16f))

        cardL.addView(tv("使用说明", 17, TXT, true))
        val sub = tv("三步上手，第一次自动获取约 40～90 秒", 11, SUB)
        sub.setPadding(0, dp(5f), 0, 0)
        cardL.addView(sub)

        val line = View(this)
        line.setBackgroundColor(LINE)
        val llp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(0.6f))
        llp.topMargin = dp(14f)
        cardL.addView(line, llp)

        guideStep(cardL, 1, "自动获取免费节点",
            "打开就在扫描公开免费源：先粗筛、再精测，前 12 名再独占带宽复测一轮，只留下真能连上的节点")
        guideStep(cardL, 2, "筛选模式可以二选一",
            "默认走快速筛选，约 40～90 秒，日常够用；想要更多可用节点，在获取页切「完全筛选」，约 8～13 分钟")
        guideStep(cardL, 3, "选节点 · 开代理",
            "默认「自动选择」跟着最快的节点走、掉速自动切换；点「启动代理」把系统流量交给本地内核")

        val foot = tv("免费版每天 2 次获取、累计 30 分钟代理；会员不限次数时长，还能看悬浮窗实时速率。", 11, SUB)
        foot.setLineSpacing(dp(3f).toFloat(), 1f)
        val flp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        flp.topMargin = dp(14f)
        cardL.addView(foot, flp)

        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        val later = tv("稍后自己弄", 15, TXT, true)
        later.gravity = Gravity.CENTER
        later.background = bg(CARD2, 99f)
        later.setOnClickListener {
            Prefs.setGuideOk(this, true)
            dismissQuiet(dlg)
        }
        val go = tv("开始获取节点", 15, Color.WHITE, true)
        go.gravity = Gravity.CENTER
        go.background = bg(ACCENT, 99f)
        go.setOnClickListener {
            Prefs.setGuideOk(this, true)
            dismissQuiet(dlg)
            switchPage(2)
            ui.postDelayed({
                if (!FetchHub.running && !Fetch.running) autoFetchNow("首次启动：自动获取免费节点")
            }, 420L)
        }
        val lp1 = LinearLayout.LayoutParams(0, dp(48f), 1f)
        lp1.rightMargin = dp(10f)
        row.addView(later, lp1)
        row.addView(go, LinearLayout.LayoutParams(0, dp(48f), 1f))
        val rlp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        rlp.topMargin = dp(18f)
        cardL.addView(row, rlp)

        wrap.addView(
            cardL, android.widget.FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER
            )
        )
        dlg.setContentView(wrap)
        dlg.setCancelable(true)
        // 按返回键关掉也算看过，不要下次进来又弹一遍
        dlg.setOnDismissListener { Prefs.setGuideOk(this, true) }
        val w0 = dlg.window
        if (w0 != null) {
            w0.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(Color.TRANSPARENT))
            w0.addFlags(android.view.WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            w0.setDimAmount(0.5f)
        }
        dlg.show()
        val w1 = dlg.window
        if (w1 != null) {
            val at = w1.attributes
            at.width = resources.displayMetrics.widthPixels - dp(56f)
            w1.attributes = at
        }
    }

    /** 使用说明里的一步：绿色实心序号圆 + 标题 + 说明，行距按 8pt 栅格留白 */
    private fun guideStep(parent: LinearLayout, num: Int, title: String, desc: String) {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        val badge = tv(num.toString(), 10, Color.WHITE, true)
        badge.gravity = Gravity.CENTER
        badge.includeFontPadding = false
        badge.background = bg(GREEN, 99f)
        val blp = LinearLayout.LayoutParams(dp(18f), dp(18f))
        blp.topMargin = dp(2f)
        row.addView(badge, blp)
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(10f), 0, 0, 0)
        col.addView(tv(title, 14, TXT, true))
        val d = tv(desc, 11, SUB)
        d.setLineSpacing(dp(3f).toFloat(), 1f)
        d.setPadding(0, dp(3f), 0, 0)
        col.addView(d)
        row.addView(col, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val rlp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        rlp.topMargin = dp(14f)
        parent.addView(row, rlp)
    }

    /** 有新版本还没看过：底部「设置」tab 与设置页「检查更新」标题同时亮红点（和电脑端同一规则） */
    private fun updBadgeOn(): Boolean {
        val nv = Updater.newVer
        if (nv.isEmpty()) return false
        val vn = try {
            packageManager.getPackageInfo(packageName, 0).versionName ?: ""
        } catch (t: Throwable) {
            ""
        }
        return Updater.isNewer(nv, vn) && Prefs.updSeen(this) != nv
    }

    /** 两处红点一起刷新：tab 图标（与客服未读合并成一个点）＋「检查更新」标题右缘 */
    private fun refreshUpdBadges() {
        val on = updBadgeOn()
        tabIcons.getOrNull(3)?.badge = on || Prefs.chatUnread(this)
        updDotCard?.visibility = if (on) View.VISIBLE else View.GONE
    }

    /**
     * 静默检查更新：6 小时最多问一次，查到新版本只点红点、不弹窗。
     * 冷启动和回到前台都会走这里，保证「启动时会自动检查一次」这句文案是真的。
     */
    private fun checkUpdateSilent() {
        val now = System.currentTimeMillis()
        if (now - Prefs.updCheckAt(this) < 6 * 3600_000L) {
            refreshUpdBadges()
            return
        }
        Prefs.setUpdCheckAt(this, now)
        val vn = try {
            packageManager.getPackageInfo(packageName, 0).versionName ?: ""
        } catch (t: Throwable) {
            ""
        }
        Thread {
            try {
                val info = Updater.latest(vn)
                if (info != null && Updater.isNewer(info.version, vn)) {
                    Updater.newVer = info.version
                    runOnUiThread { refreshUpdBadges() }
                }
                // 这一次检查本身就说明「有台设备在跑」：顺手打一个匿名点（每台设备每天最多一次）
                Stats.ping(this, vn, "a")
            } catch (t: Throwable) {
            }
        }.apply { isDaemon = true }.start()
    }

    /** 一级菜单里的「检查更新」：不用再钻进「启动与更新」里找 */
    private fun updateCard(vn: String): View {
        val cu = LinearLayout(this)
        cu.orientation = LinearLayout.VERTICAL
        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        // 标题 + 更新点合成一组：点紧贴「检查更新」文字右缘、与文字中线同轴，
        // 和电脑端、以及设置行里的红点同一套规则（不是给整行加角标）
        val titleGrp = LinearLayout(this)
        titleGrp.orientation = LinearLayout.HORIZONTAL
        titleGrp.gravity = Gravity.CENTER_VERTICAL
        titleGrp.addView(tv("检查更新", 15, TXT, true))
        val updDot = View(this)
        updDot.background = bg(0xFFE5484D.toInt(), 4f)
        val dlp = LinearLayout.LayoutParams(dp(8f), dp(8f))
        dlp.leftMargin = dp(6f)
        titleGrp.addView(updDot, dlp)
        updDot.visibility = if (updBadgeOn()) View.VISIBLE else View.GONE
        updDotCard = updDot
        head.addView(titleGrp, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val upBtn = smallBtn("检查更新", CARD2, TXT)
        upBtn.textSize = 13f
        head.addView(upBtn)
        cu.addView(head)
        val verLine = tv("当前版本 AirPort " + vn + " · 启动时会自动检查一次", 11, SUB)
        verLine.setPadding(0, dp(4f), 0, 0)
        cu.addView(verLine)
        upBtn.setOnClickListener {
            // 点开就算看过了：tab 与这一行的红点立即熄灭，并记住这个版本
            if (Updater.newVer.isNotEmpty()) Prefs.setUpdSeen(this, Updater.newVer)
            refreshUpdBadges()
            checkUpdate(upBtn, verLine, vn)
        }
        return gap(card(cu, 14f))
    }

    /** 一级目录：七组入口（前五组与电脑端设置分类一致），右侧小字是当前状态摘要 */
    private fun entryCard(): View {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        val titles = arrayOf("节点筛选", "分流规则", "网络与代理", "更新与切换", "悬浮窗与诊断", "外观与显示", "权限与后台")
        for (i in titles.indices) {
            if (i > 0) {
                val ln = View(this)
                ln.setBackgroundColor(LINE)
                val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1)
                lp.leftMargin = dp(12f)
                lp.rightMargin = dp(12f)
                box.addView(ln, lp)
            }
            box.addView(entryRow(titles[i], subSummary(i + 1), i + 1))
        }
        return gap(card(box, 4f))
    }

    private fun entryRow(title: String, summary: String, sub: Int): View {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(dp(12f), dp(13f), dp(12f), dp(13f))
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.addView(tv(title, 15, TXT, true))
        val sm = tv(summary, 11, SUB)
        sm.setPadding(0, dp(3f), dp(8f), 0)
        box.addView(sm)
        row.addView(box, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(tv("\u203a", 20, SUB, true))
        row.setOnClickListener {
            setSub = sub
            switchPage(3)
        }
        return row
    }

    private fun subSummary(i: Int): String = when (i) {
        1 -> Prefs.minSpeed(this).toString() + " KB/s 达标 \u00b7 延迟 " +
                (if (Prefs.maxDelay(this) == 0) "不限" else Prefs.maxDelay(this).toString() + " ms") +
                " \u00b7 " + nodeCountSummary()
        2 -> (if (Prefs.smartRoute(this)) "智能分流" else "全部走代理") + " \u00b7 自定规则 " +
                Rules.build(this).size + " 条 \u00b7 排除应用 " + appSummary()
        3 -> "IPv6 " + (if (Prefs.ipv6(this)) "开" else "关") + " \u00b7 嗅探 " +
                (if (Prefs.sniff(this)) "开" else "关") + " \u00b7 DNS " +
                (if (Prefs.dnsList(this).isEmpty()) "内置" else "自定义")
        4 -> "自动获取 " + (if (Prefs.autoFetchOnOpen(this)) "开" else "关") +
                " \u00b7 " + (if (Prefs.dailyHour(this) < 0) "定时关" else String.format(Locale.ROOT, "每天 %02d:00", Prefs.dailyHour(this))) +
                " \u00b7 自动切换 " + (if (!Prefs.isPro(this)) "会员功能" else if (Prefs.autoSwitch(this)) "开" else "关")
        5 -> floatSummary() + " \u00b7 日志 " +
                arrayOf("精简", "标准", "详细")[Prefs.logLevel(this).coerceIn(0, 2)]
        6 -> Theme.label(Prefs.themeMode(this))
        else -> permSummary()
    }

    /** 首页底部状态卡：连没连、几个节点、几个可用源 */
    private fun powerCard(): View {
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.addView(tv("运行状态", 15, TXT, true))
        val state = if (AirportService.active) "已连接 \u00b7 " + AirportService.currentName else "未连接"
        val nodes = Nodes.load(this)
        val lines = ArrayList<String>()
        lines.add("代理　" + state)
        lines.add("节点　" + nodes.size + " 个" + (if (nodes.isEmpty()) "" else " \u00b7 最快 " + nodes.maxByOrNull { it.speed }?.name))
        lines.add("源　" + Fetch.usableSources().size + " 个可用" + (if (Prefs.sourcesOkTime(this) > 0) " \u00b7 体检 " + SimpleDateFormat("MM-dd HH:mm", Locale.CHINA).format(Date(Prefs.sourcesOkTime(this))) else ""))
        val t = tv(lines.joinToString("\n"), 12, SUB)
        t.setPadding(0, dp(8f), 0, 0)
        t.setLineSpacing(dp(4f).toFloat(), 1f)
        box.addView(t)
        return box
    }

    // ---------------- 检查更新 ----------------
    private fun openUrl(u: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(u)))
        } catch (t: Throwable) {
            toast("没有可用的浏览器")
        }
    }

    /**
     * 自绘圆角卡弹窗：白卡 + 20 圆角 + 蓝色主按钮，和主界面、地区选择面板同一套视觉。
     * 系统 AlertDialog 的灰底、全大写按钮、直角阴影跟本 App 完全不搭，所以更新流程一律走这里。
     */
    private fun cardDlg(
        title: String,
        sub: String = "",
        content: View? = null,
        primaryText: String? = null,
        onPrimary: (() -> Unit)? = null,
        secondText: String? = null,
        onSecond: (() -> Unit)? = null,
        cancelText: String? = "稍后",
        cancelable: Boolean = true,
        onCancel: (() -> Unit)? = null
    ): android.app.Dialog {
        val dlg = android.app.Dialog(this)
        val wrap = android.widget.FrameLayout(this)
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.background = bg(CARD, 20f)
        card.setPadding(dp(20f), dp(18f), dp(20f), dp(12f))

        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        val badge = tv("↑", 18, Color.WHITE, true)
        badge.gravity = Gravity.CENTER
        badge.background = bg(ACCENT, 12f)
        head.addView(badge, LinearLayout.LayoutParams(dp(38f), dp(38f)))
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(12f), 0, 0, 0)
        col.addView(tv(title, 16, TXT, true))
        if (sub.isNotEmpty()) {
            val st = tv(sub, 12, SUB)
            st.setPadding(0, dp(3f), 0, 0)
            col.addView(st)
        }
        head.addView(col, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        card.addView(head)

        if (content != null) {
            val clp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            clp.topMargin = dp(14f)
            card.addView(content, clp)
        }

        if (primaryText != null) {
            val pv = tv(primaryText, 15, Color.WHITE, true)
            pv.gravity = Gravity.CENTER
            pv.background = bg(ACCENT, 99f)
            pv.setOnClickListener {
                dismissQuiet(dlg)
                onPrimary?.invoke()
            }
            val plp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(48f))
            plp.topMargin = dp(18f)
            card.addView(pv, plp)
        }
        if (secondText != null) {
            val sv = tv(secondText, 14, TXT, true)
            sv.gravity = Gravity.CENTER
            sv.background = bg(CARD2, 99f)
            sv.setOnClickListener {
                dismissQuiet(dlg)
                onSecond?.invoke()
            }
            val slp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(44f))
            slp.topMargin = dp(8f)
            card.addView(sv, slp)
        }
        if (cancelText != null) {
            val cv = tv(cancelText, 14, SUB, true)
            cv.gravity = Gravity.CENTER
            cv.setPadding(0, dp(14f), 0, dp(6f))
            cv.setOnClickListener {
                dismissQuiet(dlg)
                onCancel?.invoke()
            }
            card.addView(cv, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        }

        wrap.addView(
            card, android.widget.FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER
            )
        )
        dlg.setContentView(wrap)
        dlg.setCancelable(cancelable)
        val win0 = dlg.window
        if (win0 != null) {
            win0.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(Color.TRANSPARENT))
            win0.addFlags(android.view.WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            win0.setDimAmount(0.5f)
        }
        dlg.show()
        val w2 = dlg.window
        if (w2 != null) {
            val lp = w2.attributes
            lp.width = resources.displayMetrics.widthPixels - dp(56f)
            w2.attributes = lp
        }
        return dlg
    }

    private fun dismissQuiet(d: android.app.Dialog?) {
        try {
            d?.dismiss()
        } catch (ignored: Throwable) {
        }
    }

    /** 弹窗正文：13 号灰字、行距放宽一点，长句更好读 */
    private fun cardText(s: String): TextView {
        val t = tv(s, 13, SUB)
        t.setLineSpacing(dp(3f).toFloat(), 1f)
        return t
    }

    /** 版本对比条：当前版本 → 最新版本 */
    private fun verRow(from: String, to: String): View {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.background = bg(CARD2, 14f)
        row.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
        fun cell(label: String, value: String, accent: Boolean): LinearLayout {
            val c = LinearLayout(this)
            c.orientation = LinearLayout.VERTICAL
            c.addView(tv(label, 11, SUB))
            val v = tv(value, 16, if (accent) ACCENT else TXT, true)
            v.setPadding(0, dp(2f), 0, 0)
            c.addView(v)
            return c
        }
        row.addView(cell("当前版本", from, false), LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(tv("→", 16, SUB, true))
        val right = cell("最新版本", to, true)
        right.gravity = Gravity.END
        row.addView(right, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        return row
    }

    private fun checkUpdate(btn: android.widget.TextView, line: android.widget.TextView, vnAny: String?) {
        val vn = vnAny ?: "0.0.0"
        val old = btn.text
        btn.isEnabled = false
        btn.text = "正在检查…"
        Thread {
            var info: Updater.Info? = null
            var err = ""
            try {
                info = Updater.latest(vn)
                // 手动点「检查更新」也算一次真实活跃：顺手打一个匿名点（每天最多一次）
                Stats.ping(this, vn, "a")
            } catch (t: Throwable) {
                err = t.message ?: "网络异常"
            }
            val got = info
            runOnUiThread {
                btn.isEnabled = true
                btn.text = old
                if (got == null) {
                    val why = if (err.isNotEmpty()) err else Updater.diag
                    if (why.isEmpty() || why == "已是最新") {
                        line.text = "当前版本 AirPort " + vn + " · 已是最新"
                        toast("已是最新版本 $vn")
                    } else {
                        // 网络不通、接口限流都如实说出来，不再一律当「已是最新」
                        line.text = "检查失败：" + why + "（可点按钮重试）"
                        cardDlg(
                            title = "检查更新失败",
                            sub = "当前版本 " + vn,
                            content = cardText(why + "。可以稍后重试，也可以直接打开发布页手动下载。"),
                            primaryText = "打开发布页",
                            onPrimary = { openUrl(Updater.PAGE) },
                            cancelText = "知道了"
                        )
                    }
                    return@runOnUiThread
                }
                line.text = "发现新版本 v" + got.version + "（当前 " + vn + "）"
                // 记住这个新版本：用户点「稍后」不装，下次进来设置里仍然有红点提示
                Updater.newVer = got.version
                refreshUpdBadges()
                val ready = cachedApk(got.version, got.apkSize)
                cardDlg(
                    title = "发现新版本",
                    sub = if (ready != null) "AirPort " + got.version + " · 安装包已下载（" + mb(ready.length()) + " MB），直接安装即可"
                    else "AirPort " + got.version + " · 可直接在应用内更新",
                    content = verRow(vn, got.version),
                    primaryText = if (ready != null) "立即安装" else "下载并安装",
                    onPrimary = {
                        if (ready != null) askInstall(ready, got.pageUrl)
                        else downloadApk(got.apkUrl, got.pageUrl, got.version, got.apkSize)
                    },
                    secondText = "打开发布页",
                    onSecond = { openUrl(got.pageUrl) },
                    cancelText = "稍后"
                )
            }
        }.apply { isDaemon = true }.start()
    }

    /** 安卓 8 起装外部包要先授权「安装未知应用」，没授权时安卓会在最后一步打断流程 */
    private fun needsUnknownSource(): Boolean =
        android.os.Build.VERSION.SDK_INT >= 26 && !packageManager.canRequestPackageInstalls()

    /** 安装包存放目录：应用外部私有目录，卸载才清，安卓 10+ 无需存储权限 */
    private fun apkDir(): java.io.File = java.io.File(getExternalFilesDir(null), "apk").apply { mkdirs() }

    /**
     * 找已经下好的包：大小必须和 release 里登记的字节数完全一致才算完整，
     * 避免把上次中断留下的半截文件当成品去装。
     */
    private fun cachedApk(version: String, expectSize: Long): java.io.File? {
        val f = java.io.File(apkDir(), "AirPort-" + version + ".apk")
        if (!f.exists()) return null
        val len = f.length()
        if (expectSize > 0 && len != expectSize) {
            f.delete()
            return null
        }
        if (len < 1048576L) {
            f.delete()
            return null
        }
        return f
    }

    /** 引导去开「安装未知应用」；开完回来 onResume 会自动接着装 */
    private fun askUnknownSource(apk: java.io.File?, pageUrl: String) {
        cardDlg(
            title = "先允许安装应用",
            sub = "系统权限 · 只需一次",
            content = cardText("系统还没允许 AirPort 安装应用。打开开关后返回 AirPort，会自动接着安装，不用重新下载。"),
            primaryText = "去开启",
            onPrimary = {
                try {
                    startActivity(
                        Intent(
                            android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                            Uri.parse("package:" + packageName)
                        )
                    )
                } catch (ignored: Throwable) {
                    toast("请到系统设置里允许 AirPort 安装应用")
                }
            },
            cancelText = "取消"
        )
    }

    /** 用户从系统设置回来：权限已开就继续刚才被打断的安装 / 下载 */
    private fun resumeInstallIfGranted() {
        if (needsUnknownSource()) return
        val f = pendingApk
        if (f != null) {
            pendingApk = null
            val page = pendingApkPage
            if (f.exists()) {
                ui.postDelayed({
                    if (isFinishing || isDestroyed) return@postDelayed
                    askInstall(f, page)
                }, 400)
            }
        }
        val next = pendingAfterGrant
        if (next != null) {
            pendingAfterGrant = null
            ui.postDelayed({
                if (isFinishing || isDestroyed) return@postDelayed
                next()
            }, 400)
        }
    }

    /** 程序内下载安装包：自己拉流、就在界面上显示进度，下载完直接拉起系统安装器 */
    private fun downloadApk(apkUrl: String?, pageUrl: String, version: String, expectSize: Long = 0L) {
        if (apkUrl == null || apkUrl.isEmpty()) {
            toast("这个版本没有安装包资产，去发布页下载")
            openUrl(pageUrl)
            return
        }
        if (downloading) {
            toast("正在下载，等这次下完")
            return
        }
        // 上次已经下好了、只是没装成（比如权限被打断、装完没点确定）：直接复用，不再下一次
        val have = cachedApk(version, expectSize)
        if (have != null) {
            askInstall(have, pageUrl)
            return
        }
        // 先要权限再下载：这样下载完能一口气装完，不会最后一步被打断、白下一次
        if (needsUnknownSource()) {
            pendingAfterGrant = { downloadApk(apkUrl, pageUrl, version, expectSize) }
            askUnknownSource(null, pageUrl)
            return
        }
        downloading = true
        val path = apkUrl
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        val tip = tv("正在连接下载地址…", 13, SUB)
        val bar = android.widget.ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal)
        bar.max = 100
        bar.progress = 0
        bar.progressTintList = android.content.res.ColorStateList.valueOf(ACCENT)
        bar.progressBackgroundTintList = android.content.res.ColorStateList.valueOf(CARD2)
        box.addView(tip, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        val blp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(6f))
        blp.topMargin = dp(12f)
        box.addView(bar, blp)
        val cancelBtn = tv("取消下载", 14, SUB, true)
        cancelBtn.gravity = Gravity.CENTER
        cancelBtn.background = bg(CARD2, 99f)
        val clp2 = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(44f))
        clp2.topMargin = dp(16f)
        box.addView(cancelBtn, clp2)
        dlCancel = false
        tip.text = "正在连接下载地址…"
        cancelBtn.setOnClickListener {
            if (dlCancel) return@setOnClickListener
            dlCancel = true
            tip.text = "正在取消…"
            cancelBtn.text = "取消中…"
        }
        val dlg = cardDlg(
            title = "正在下载更新",
            sub = "AirPort " + version,
            content = box,
            cancelText = null,
            cancelable = false
        )

        Thread {
            fun ui(p: Int, msg: String) = runOnUiThread { bar.progress = p; tip.text = msg }
            // 先并行探一遍出口，挑最快的那个分块多连接下载（单连接在国内反代上只有几十 KB/s）
            val urls = ArrayList<String>()
            if (Updater.mirror.isNotEmpty()) urls.add(Updater.mirror + "/" + path)
            for (h in Updater.HOSTS) if (h.isNotEmpty()) urls.add(h + "/" + path)
            urls.add(path)
            val dir = apkDir()
            val out = java.io.File(dir, "AirPort-" + version + ".apk")
            // 先落到 .part，整包下完再改名：中途断掉不会留下一个看着像成品的半截包
            val part = java.io.File(dir, "AirPort-" + version + ".apk.part")
            part.delete()
            var ok = false
            var err = "连接不上下载地址"
            try {
                ok = Updater.download(urls, part, { p, msg -> ui(p, msg) }, { dlCancel })
                if (!ok && !dlCancel) err = "所有下载出口都没下完整"
            } catch (t: Throwable) {
                err = if (dlCancel) "已取消" else (t.message ?: "网络中断").take(40)
            }
            runningOnUi {
                downloading = false
                try {
                    dlg.dismiss()
                } catch (ignored: Throwable) {
                }
                if (dlCancel) {
                    toast("已取消下载")
                    return@runningOnUi
                }
                if (!ok) {
                    try {
                        part.delete()
                    } catch (ignored: Throwable) {
                    }
                    toast("下载失败：" + err)
                    openUrl(pageUrl)
                    return@runningOnUi
                }
                // 整包到手才改名为正式文件，之后无论装没装成都能直接复用
                val renamed = try {
                    out.delete()
                    part.renameTo(out)
                } catch (ignored: Throwable) {
                    false
                }
                if (!renamed) {
                    toast("安装包保存失败，请重试")
                    return@runningOnUi
                }
                // 下完先验包名、版本、签名：对不上就删掉重来，别让用户点了安装才发现装不上
                val bad = Updater.verifyApk(this, out, version)
                if (bad != null) {
                    try {
                        out.delete()
                    } catch (ignored: Throwable) {
                    }
                    toast("安装包校验未通过：" + bad)
                    openUrl(pageUrl)
                    return@runningOnUi
                }
                // 旧版本的包留着占地方，顺手清掉
                try {
                    dir.listFiles()?.forEach { f ->
                        if (f.name != out.name && f.name.endsWith(".apk", true)) f.delete()
                    }
                } catch (ignored: Throwable) {
                }
                askInstall(out, pageUrl)
            }
        }.apply { isDaemon = true }.start()
    }

    private fun mb(v: Long): String = String.format(java.util.Locale.US, "%.1f", v / 1048576.0)

    private fun runningOnUi(f: () -> Unit) = runOnUiThread(f)

    /** 下载完先问一句再装，装不了就把原因说清楚 */
    private fun askInstall(f: java.io.File, pageUrl: String) {
        cardDlg(
            title = "安装包已就绪",
            sub = mb(f.length()) + " MB · 已下载，不会重新下载",
            content = cardText("安装时如果系统提示「未知来源」或「风险应用」，选允许继续即可。"),
            primaryText = "立即安装",
            onPrimary = { installApkFile(f, pageUrl) },
            cancelText = "稍后"
        )
    }

    private fun installApkFile(f: java.io.File, pageUrl: String) {
        try {
            if (needsUnknownSource()) {
                // 记住这个包：用户去开权限、回到 App 后自动接着装，安装包不用重下
                pendingApk = f
                pendingApkPage = pageUrl
                askUnknownSource(f, pageUrl)
                return
            }
            val uri = Uri.parse("content://" + ApkProvider.AUTHORITY + "/" + f.name)
            val it = Intent(Intent.ACTION_VIEW)
            it.setDataAndType(uri, "application/vnd.android.package-archive")
            it.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            startActivity(it)
        } catch (t: Throwable) {
            toast("拉起安装器失败：" + (t.message ?: "未知原因"))
            openUrl(pageUrl)
        }
    }

    /** 非会员展示：网址中间打码 */
    private fun maskUrl(u: String): String {
        if (u.isEmpty()) return "会员专属地址 · 升级后可生成"
        val core = u.replace("https://", "").replace("http://", "")
        if (core.length <= 14) return core.take(4) + "••••••"
        return "https://" + core.take(11) + "••••••••" + core.takeLast(4)
    }

    private fun appSummary(): String {
        val n = Prefs.excludeApps(this).size
        return if (n == 0) "未设置" else "$n 个"
    }

    private fun resetConn() {
        if (AirportService.active) {
            sendAction(AirportService.ACTION_STOP)
            ui.postDelayed({ sendAction(AirportService.ACTION_START) }, 900)
        }
    }

    // ---------------- 二级页：规则 ----------------

    private fun openRules() {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(4f), dp(16f), dp(20f))

        col.addView(tv("规则库", 14, TXT, true))
        val st = tv(geoText(), 11, SUB)
        st.setPadding(0, dp(6f), 0, 0)
        col.addView(st)
        val dl = button("下载 / 更新规则库", CARD2, TXT)
        dl.textSize = 14f
        dl.setOnClickListener {
            dl.text = "正在下载…"
            dl.isEnabled = false
            Thread {
                val err = Rules.download(this)
                ui.post {
                    dl.text = "下载 / 更新规则库"
                    dl.isEnabled = true
                    st.text = geoText()
                    toast(if (err.isEmpty()) "规则库已更新，重连后生效" else err)
                }
            }.start()
        }
        col.addView(gap(dl))

        col.addView(gap(tv("自定义排除（每行一个，域名或 IP 段）", 14, TXT, true), 18f))
        col.addView(tv("例如 qq.com / 192.168.1.0/24，这些目标始终直连", 11, SUB))
        val box = edit("每行一个", true)
        box.setText(Prefs.excludeDomains(this))
        col.addView(gap(box, 8f))
        val save = button("保存排除规则", ACCENT, Color.WHITE)
        save.textSize = 14f
        save.setOnClickListener {
            Prefs.setExcludeDomains(this, box.text.toString())
            toast("已保存，重连后生效")
            resetConn()
        }
        col.addView(gap(save))

        col.addView(gap(tv("当前生效规则（${Rules.build(this).size} 条）", 14, TXT, true), 18f))
        val preview = tv(Rules.build(this).take(14).joinToString("\n") + "\n…", 11, SUB)
        preview.background = bg(LOGBG, 10f)
        preview.setPadding(dp(10f), dp(10f), dp(10f), dp(10f))
        col.addView(gap(preview, 8f))
        openSub("分流规则", col)
    }

    private fun geoText(): String {
        val geo = if (Rules.geoReady(this)) "已就绪" else "未下载"
        val site = if (Rules.geositeReady(this)) "已就绪" else "未下载"
        return "GeoIP：$geo · GeoSite：$site（未下载时用内置国内域名清单）"
    }

    // ---------------- 二级页：排除应用 ----------------

    private fun openApps() {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(2f), dp(16f), dp(8f))

        val picked = Prefs.excludeApps(this)
        val pm = packageManager
        val intent = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        val resolved = try {
            pm.queryIntentActivities(intent, 0)
        } catch (e: Exception) {
            emptyList()
        }
        val entries = resolved.map { it.activityInfo.packageName }.distinct()
            .filter { it != packageName }
            .mapNotNull { p ->
                try {
                    val ai = pm.getApplicationInfo(p, 0)
                    Triple(p, pm.getApplicationLabel(ai).toString(), ai)
                } catch (e: Exception) {
                    null
                }
            }
            .sortedBy { it.second.lowercase(Locale.ROOT) }

        val headRow = LinearLayout(this)
        headRow.orientation = LinearLayout.HORIZONTAL
        headRow.gravity = Gravity.CENTER_VERTICAL
        val countTv = tv("已选 ${picked.size} 个应用", 13, ACCENT, true)
        headRow.addView(countTv, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val clearTv = tv("清空", 12, SUB)
        clearTv.setPadding(dp(10f), dp(4f), dp(2f), dp(4f))
        headRow.addView(clearTv)
        col.addView(headRow)

        val hint = tv("勾选的 App 只走本地直连，不经过代理；修改后重新连接代理生效", 11, SUB)
        hint.setPadding(0, dp(4f), 0, dp(10f))
        col.addView(hint)

        val search = edit("搜索应用名或包名")
        search.inputType = InputType.TYPE_CLASS_TEXT
        col.addView(gap(search, 10f))

        val list = LinearLayout(this)
        list.orientation = LinearLayout.VERTICAL
        val sc = ScrollView(this)
        sc.isVerticalScrollBarEnabled = false
        sc.addView(list)
        col.addView(sc, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))

        fun restyle(selected: Boolean, row: LinearLayout) {
            row.background = if (selected) bgStroke(CARD, 12f, ACCENT, 1.4f) else bgStroke(CARD, 12f, LINE, 1f)
        }

        fun render(kw: String) {
            list.removeAllViews()
            var shown = 0
            for ((p, label, ai) in entries) {
                if (kw.isNotEmpty() &&
                    !label.lowercase(Locale.ROOT).contains(kw) &&
                    !p.lowercase(Locale.ROOT).contains(kw)
                ) continue
                shown++
                val row = LinearLayout(this)
                row.orientation = LinearLayout.HORIZONTAL
                row.gravity = Gravity.CENTER_VERTICAL
                row.setPadding(dp(12f), dp(10f), dp(12f), dp(10f))
                restyle(picked.contains(p), row)

                val icon = ImageView(this)
                try {
                    icon.setImageDrawable(ai.loadIcon(pm))
                } catch (e: Exception) {
                }
                icon.scaleType = ImageView.ScaleType.FIT_CENTER
                row.addView(icon, LinearLayout.LayoutParams(dp(34f), dp(34f)))

                val mid = LinearLayout(this)
                mid.orientation = LinearLayout.VERTICAL
                val mp = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
                mp.leftMargin = dp(12f)
                mid.addView(tv(label, 14, TXT, true))
                mid.addView(tv(p, 11, SUB))
                row.addView(mid, mp)

                val cb = CheckBox(this)
                cb.isChecked = picked.contains(p)
                cb.buttonTintList = android.content.res.ColorStateList.valueOf(ACCENT)
                cb.setOnCheckedChangeListener { _, checked ->
                    if (checked) picked.add(p) else picked.remove(p)
                    Prefs.setExcludeApps(this, picked)
                    countTv.text = "已选 ${picked.size} 个应用"
                    restyle(checked, row)
                }
                row.addView(cb)

                row.setOnClickListener {
                    cb.isChecked = !cb.isChecked
                }

                val rp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
                rp.bottomMargin = dp(8f)
                list.addView(row, rp)
            }
            if (shown == 0) {
                val empty = tv(if (entries.isEmpty()) "没有读取到已安装应用，请检查权限" else "没有匹配的应用", 13, SUB)
                empty.setPadding(dp(6f), dp(24f), dp(6f), dp(24f))
                list.addView(empty)
            }
        }

        search.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(s: Editable?) {
                render(s?.toString()?.trim()?.lowercase(Locale.ROOT) ?: "")
            }
        })

        clearTv.setOnClickListener {
            picked.clear()
            Prefs.setExcludeApps(this, picked)
            countTv.text = "已选 0 个应用"
            render(search.text.toString().trim().lowercase(Locale.ROOT))
        }

        render("")
        openSub("排除的应用", col)
    }

    // ---------------- 二级页：会员 ----------------

    private fun qrFile(): java.io.File = java.io.File(filesDir, "pay_qr.png")

    /** 按档位取内置收款码：年会员 ¥19.9 与终身会员 ¥49.9 各一张 */
    private fun loadQr(annually: Boolean = true): android.graphics.Bitmap? {
        // 内置码优先；旧版本用户自己存过的 pay_qr.png 直接清掉，避免乱码/错码
        val legacy = qrFile()
        if (legacy.exists()) legacy.delete()
        val pick = if (annually) "pay_qr_year.png" else "pay_qr_life.png"
        return qrFromAsset(pick) ?: qrFromAsset("pay_qr.png")
    }

    /** 内置在 APK 里的收款码（assets/pay_qr_year.png / pay_qr_life.png） */
    private fun qrFromAsset(name: String = "pay_qr.png"): android.graphics.Bitmap? = try {
        assets.open(name).use { android.graphics.BitmapFactory.decodeStream(it) }
    } catch (e: Exception) {
        null
    }

    // ---------------- 二级页：会员（购买闭环） ----------------

    private var memberAnnual = true

    /** 套餐卡：选中描蓝边 + 勾选；终身档带「最划算」角标，整卡可点（命中区 72dp） */
    private fun planCard(title: String, sub: String, price: String, unit: String, badge: String,
                         on: Boolean, tap: () -> Unit): View {
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.background = if (on)
            bgStroke(if (Theme.dark) 0xFF0B2B4A.toInt() else 0xFFEAF3FF.toInt(), 14f, ACCENT, 2f)
        else bgStroke(CARD, 14f, LINE, 1f)
        row.setPadding(dp(16f), dp(12f), dp(14f), dp(12f))
        row.minimumHeight = dp(72f)

        val left = LinearLayout(this)
        left.orientation = LinearLayout.VERTICAL
        left.addView(tv(title, 15, TXT, true))
        val s2 = tv(sub, 11, SUB)
        s2.setPadding(0, dp(4f), 0, 0)
        left.addView(s2)
        row.addView(left, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

        val right = LinearLayout(this)
        right.orientation = LinearLayout.VERTICAL
        right.gravity = Gravity.END
        val pv = tv(price, 20, if (on) ACCENT else TXT, true)
        pv.gravity = Gravity.END
        right.addView(pv)
        val uv = tv(unit, 11, SUB)
        uv.gravity = Gravity.END
        uv.setPadding(0, dp(2f), 0, 0)
        right.addView(uv)
        row.addView(right)

        if (on) {
            val ck = tv("\u2713", 16, ACCENT, true)
            ck.setPadding(dp(8f), 0, 0, 0)
            row.addView(ck)
        } else if (badge.isNotEmpty()) {
            val b = tv(badge, 10, Color.WHITE, true)
            b.background = bg(GREEN, 6f)
            b.setPadding(dp(6f), dp(2f), dp(6f), dp(2f))
            val bl = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            bl.leftMargin = dp(8f)
            row.addView(b, bl)
        }
        pressable(row)
        row.setOnClickListener { tap() }
        return row
    }

    /**
     * 会员页：一屏走完「看状态 → 选套餐 → 扫码付款 → 填单号通知作者」。
     * 以前是「会员页 → 支付页」两级来回跳，档位和二维码各在一页，用户要反复进出才能换档；
     * 现在档位切换就地重绘二维码，和电脑端会员页是同一套结构。
     */
    /**
     * 已开通会员的身份卡：深色对角渐变 + 金色细边，标题用 Large Title 的尺度，
     * 副标题只留档位与有效期，底部一条金色「管理会员」入口（48dp 命中区）。
     * 对比度：金 #D9B26A 与白字在 #0B0C0F 底上均 > 7:1，符合 HIG 的可读性要求。
     */
    private fun proCard(): View {
        val gold = 0xFFD9B26A.toInt()
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        val g = GradientDrawable(
            GradientDrawable.Orientation.TL_BR,
            intArrayOf(0xFF2E2A24.toInt(), 0xFF191A1F.toInt(), 0xFF0B0C0F.toInt())
        )
        g.cornerRadius = dp(20f).toFloat()
        g.setStroke(Math.max(1, dp(0.8f)), 0x59D9B26A)
        box.background = g
        box.setPadding(dp(20f), dp(18f), dp(20f), dp(6f))

        val badge = LinearLayout(this)
        badge.orientation = LinearLayout.HORIZONTAL
        badge.gravity = Gravity.CENTER_VERTICAL
        val dot = View(this)
        val dd = dp(6f)
        val dg = GradientDrawable()
        dg.shape = GradientDrawable.OVAL
        dg.setColor(gold)
        dot.background = dg
        badge.addView(dot, LinearLayout.LayoutParams(dd, dd))
        val bt = tv("PRO MEMBER", 10, gold, true, exact = 11.5f)   // 角标小字，比正文小一档
        bt.letterSpacing = 0.18f
        bt.includeFontPadding = false
        val blp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        blp.leftMargin = dp(7f)
        badge.addView(bt, blp)
        box.addView(badge)

        val title = tv("会员已开通", 26, Color.WHITE, true, exact = 24f)
        title.letterSpacing = -0.01f
        title.setPadding(0, dp(10f), 0, 0)
        box.addView(title)

        val sub = tv(proStatusLine(), 13, 0xB3FFFFFF.toInt(), exact = 13f)
        sub.setPadding(0, dp(6f), 0, 0)
        box.addView(sub)

        val line = View(this)
        line.setBackgroundColor(0x1FFFFFFF)
        val llp = LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT, Math.max(1, dp(0.5f)))
        llp.topMargin = dp(16f)
        line.layoutParams = llp
        box.addView(line)

        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.minimumHeight = dp(48f)
        row.addView(tv("管理会员", 14, gold, true, exact = 14f),
            LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(tv("\u203a", 20, gold, true))
        row.setOnClickListener { openMember() }
        pressable(row)
        box.addView(row)
        return box
    }

    /** 会员权益清单：和设置页那张卡同一套口径，这里把每一项摊开，避免两处说法不一致 */
    private fun perkCard(): View {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.addView(tv("会员权益", 13, TXT, true))
        val items = arrayOf(
            "获取节点不限次数（免费版每天 2 次）",
            "代理不限时长（免费版每天累计 30 分钟）",
            "悬浮窗实时网速 · 桌面小条常驻",
            "手机订阅导出 · 节点可导入其他客户端",
            "历史节点全部保留，不受上限清理影响"
        )
        for (t in items) {
            val row = LinearLayout(this)
            row.orientation = LinearLayout.HORIZONTAL
            val ok = tv("✓", 12, GREEN, true)
            ok.includeFontPadding = false
            row.addView(ok, LinearLayout.LayoutParams(dp(16f), ViewGroup.LayoutParams.WRAP_CONTENT))
            val tx = tv(t, 12, TXT)
            tx.setLineSpacing(dp(2f).toFloat(), 1f)
            row.addView(tx, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
            val rl = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            rl.topMargin = dp(9f)
            col.addView(row, rl)
        }
        val foot = tv("到期后自动回到免费版，已获取的节点照常可用；换机用同一设备码找作者迁移，不用重新买。", 11, SUB)
        foot.setLineSpacing(dp(3f).toFloat(), 1f)
        val fl = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        fl.topMargin = dp(12f)
        col.addView(foot, fl)
        return card(col, 16f)
    }

    /** 会员状态一行话：终身写「永久有效」，年会员写到期日与剩余天数。 */
    private fun proStatusLine(): String {
        val until = Prefs.proUntil(this)
        if (until >= Pay.LIFETIME) return "终身会员 · 永久有效"
        val left = ((until - System.currentTimeMillis()) / 86400000L).toInt() + 1
        val base = "年会员 · 有效期至 " + Pay.fmtDate(until)
        return if (left <= 7) base + "（剩余 " + left + " 天）" else base
    }

    private fun openMember() {
        val pro = Prefs.isPro(this)
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(4f), dp(16f), dp(28f))

        // ① 当前状态：会员中心 / 档位 / 明细 / 设备码
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bgStroke(CARD, 16f, if (pro) GREEN else LINE, 1f)
        box.setPadding(dp(18f), dp(14f), dp(18f), dp(8f))
        box.addView(tv("会员中心", 12, SUB, exact = 12.5f))
        if (pro) {
            // 已是会员：档位 + 有效期，一行说清
            val big = tv(Prefs.proPlan(this), 22, GREEN, true)
            big.setPadding(0, dp(6f), 0, 0)
            box.addView(big)
            val dv = tv("有效期至 " + Pay.fmtDate(Prefs.proUntil(this)) + " · 不限次数、不限时长", 11, SUB)
            dv.setPadding(0, dp(6f), 0, 0)
            box.addView(dv)
        } else {
            // 免费版：这一页只干「选套餐 + 付款」一件事，不要再摆一块「免费版/单次代理 30 分钟」的说明占位置
            val one = tv("选择下方套餐，付款后立即开通", 13, TXT)
            one.setPadding(0, dp(6f), 0, 0)
            box.addView(one)
        }

        val sep = View(this)
        sep.setBackgroundColor(LINE)
        val sepLp = lp(ViewGroup.LayoutParams.MATCH_PARENT, dp(0.5f))
        sepLp.topMargin = dp(12f)
        sep.layoutParams = sepLp
        box.addView(sep)

        val code = Prefs.deviceCode(this)
        val codeRow = LinearLayout(this)
        codeRow.orientation = LinearLayout.HORIZONTAL
        codeRow.gravity = Gravity.CENTER_VERTICAL
        codeRow.minimumHeight = dp(44f)
        codeRow.addView(tv("设备码 " + code, 11, SUB),
            LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        codeRow.addView(tv("复制", 13, ACCENT, true))
        codeRow.setOnClickListener {
            copy(code)
            toast("设备码已复制")
        }
        pressable(codeRow)
        box.addView(codeRow)
        col.addView(box)

        // ② 会员权益清单：买了到底多什么，一次讲清，不用再去设置页翻
        col.addView(gap(perkCard(), 14f))

        col.addView(gap(tv(if (pro) "续费套餐" else "选择套餐", 13, TXT, true), 22f))

        // ② 套餐 + ③ 支付：切档就地重绘，不再跳二级页
        val area = LinearLayout(this)
        area.orientation = LinearLayout.VERTICAL
        col.addView(area)

        fun render() {
            area.removeAllViews()
            area.addView(planCard("年会员", "365 天 · 折合每天约 ¥0.05", "19.9", "元 / 年", "",
                memberAnnual) { memberAnnual = true; render() })
            area.addView(gap(planCard("终身会员", "永久有效 · 一次买断，后续版本免费升级", "49.9", "元 / 买断",
                "最划算", !memberAnnual) { memberAnnual = false; render() }, 8f))

            // 免责条款：紧跟在两档套餐下面，10sp 中性灰，讲清楚"虚拟服务 + 公开节点 + 自担风险"
            val disc = tv(
                "免责条款：会员为虚拟服务，开通后不支持退款；节点均采集自公开网络，仅供个人学习与技术测试，" +
                    "请在遵守当地法律法规的前提下使用，因使用产生的任何后果由使用者自行承担。",
                10, SUB
            )
            disc.setLineSpacing(dp(2f).toFloat(), 1f)
            val dlp = LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            dlp.topMargin = dp(10f)
            disc.setPadding(dp(2f), 0, dp(2f), 0)
            area.addView(disc, dlp)

            val priceTxt = if (memberAnnual) "¥19.9" else "¥49.9"
            val priceNum = if (memberAnnual) "19.9" else "49.9"
            val planName = if (memberAnnual) "年会员" else "终身会员"

            val wrap = LinearLayout(this)
            wrap.orientation = LinearLayout.VERTICAL
            wrap.background = bg(CARD, 16f)
            wrap.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
            val head = tv("微信扫码支付 · " + priceTxt + "（" + planName + "）", 12, SUB)
            head.gravity = Gravity.CENTER
            wrap.addView(head)

            val qrCard = LinearLayout(this)
            qrCard.orientation = LinearLayout.VERTICAL
            qrCard.gravity = Gravity.CENTER
            qrCard.background = bg(Color.WHITE, 16f)
            qrCard.setPadding(dp(10f), dp(10f), dp(10f), dp(10f))
            val bmp = loadQr(memberAnnual)
            if (bmp != null) {
                val iv = ImageView(this)
                iv.setImageBitmap(bmp)
                iv.scaleType = ImageView.ScaleType.FIT_CENTER
                qrCard.addView(iv, LinearLayout.LayoutParams(dp(176f), dp(176f)))
            } else {
                val ph = tv("收款码加载失败，点下方「联系作者」", 12, Color.parseColor("#666666"))
                ph.gravity = Gravity.CENTER
                ph.setPadding(dp(24f), dp(60f), dp(24f), dp(60f))
                qrCard.addView(ph)
            }
            val qrLp = lp(dp(200f), ViewGroup.LayoutParams.WRAP_CONTENT)
            qrLp.gravity = Gravity.CENTER_HORIZONTAL
            qrLp.topMargin = dp(12f)
            wrap.addView(qrCard, qrLp)

            if (bmp != null) {
                val pay = button("保存收款码并打开微信", 0xFF1F9E52.toInt(), Color.WHITE)
                pay.textSize = 16f
                pay.setOnClickListener { wxScanWithQr(memberAnnual) }
                wrap.addView(gap(pay, 14f))
            }
            val steps = tv("① 扫码付款　② 回来填交易单号　③ 点「已付款 · 通知作者」", 11, SUB)
            steps.gravity = Gravity.CENTER
            wrap.addView(gap(steps, 10f))
            area.addView(gap(wrap, 14f))

            val payBox = LinearLayout(this)
            payBox.orientation = LinearLayout.VERTICAL
            payBox.background = bg(CARD, 16f)
            payBox.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
            payBox.addView(tv("微信支付交易单号", 13, TXT, true))
            val tip2 = tv("微信 → 我 → 服务 → 钱包 → 账单 → 这笔订单 → 复制交易单号", 11, SUB)
            tip2.setPadding(0, dp(4f), 0, 0)
            payBox.addView(tip2)

            val txn = edit("粘贴交易单号")
            txn.setTextSize(14f)
            txn.minHeight = dp(48f)
            txn.background = bgStroke(CARD2, 12f, LINE, 1f)
            txn.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
            payBox.addView(gap(txn, 10f))

            val notify = button("已付款 · 通知作者", ACCENT, Color.WHITE)
            notify.textSize = 15f
            notify.setOnClickListener {
                val tx = txn.text.toString().replace(" ", "").trim()
                if (tx.length < 10) {
                    txn.background = bgStroke(CARD2, 12f, RED, 2f)
                    txn.requestFocus()
                    if (tx.isEmpty()) toast("请先填写微信支付交易单号（钱包-账单-这笔订单详情里可复制）")
                    else toast("交易单号位数不对，请检查后重新粘贴")
                    return@setOnClickListener
                }
                notify.isEnabled = false
                notify.text = "正在通知作者…"
                val dev = Prefs.deviceCode(this)
                val model = Build.MANUFACTURER + " " + Build.MODEL
                val payMsg = "微信支付交易号：" + tx + " 我已付款（" + priceNum + " 元 · " + planName + "），请发激活码"
                Thread {
                    val ok = Wire.sendToSeller(dev, Wire.KIND_PAY, payMsg, model,
                        "{\"p\":\"" + planName + "\",\"a\":" + priceNum + ",\"os\":\"android\"}")
                    ui.post {
                        notify.isEnabled = true
                        notify.text = "已付款 · 通知作者"
                        toast(if (ok) "已通知作者，等作者回复激活码" else "网络不通，请稍后重试")
                        if (ok) {
                            appendChatMsg(
                                Wire.Msg(
                                    "me" + System.currentTimeMillis(), System.currentTimeMillis(),
                                    Wire.KIND_PAY, dev, payMsg, model, "me"
                                )
                            )
                            openChat()
                        }
                    }
                }.start()
            }
            payBox.addView(gap(notify, 10f))
            area.addView(gap(payBox, 12f))
        }
        render()

        // ④ 次要入口：激活码兑换、联系作者
        val more = LinearLayout(this)
        more.orientation = LinearLayout.VERTICAL
        more.background = bg(CARD, 16f)
        more.setPadding(dp(16f), dp(0f), dp(16f), dp(0f))
        val e1 = entry("已有激活码 · 去兑换", "激活码与设备码绑定，粘贴后自动识别") { openActivate() }
        more.addView(e1.root)
        val line = View(this)
        line.setBackgroundColor(LINE)
        line.layoutParams = lp(ViewGroup.LayoutParams.MATCH_PARENT, dp(0.5f))
        more.addView(line)
        val e2 = entry("联系作者 · 在线对话", "付款、激活、节点问题都可以直接问") { openChat() }
        more.addView(e2.root)
        col.addView(gap(more, 20f))

        col.addView(gap(tv(
            "· 付款后一般几分钟内开通：作者确认到账后可直接为你开通，也能回复激活码\n" +
                    "· 年会员 19.9 元 / 365 天，终身会员 49.9 元一次买断，两档都不限次数与时长\n" +
                    "· 激活码与本机设备码绑定，撤销后失效；换机请联系作者迁移授权",
            11, SUB
        ), 18f))

        openSub("会员", col)
    }

    // ---------------- 二级页：支付 ----------------

    private fun openPay(annually: Boolean = true) {
        val planName = if (annually) "年会员" else "终身会员"
        val priceTxt = if (annually) "¥19.9" else "¥49.9"
        val priceNum = if (annually) "19.9" else "49.9"
        val planSub = if (annually) "365 天 · 到期自动降级为免费版" else "一次买断 · 永久有效"
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(4f), dp(16f), dp(20f))

        val amount = tv(priceTxt, 28, TXT, true)
        amount.gravity = Gravity.CENTER
        col.addView(amount)
        val tip = tv(planName + " · " + planSub, 12, SUB)
        tip.gravity = Gravity.CENTER
        col.addView(gap(tip, 6f))

        // 白色二维码卡片（二维码必须白底，深色模式下也保持白卡）
        val card = LinearLayout(this)
        card.orientation = LinearLayout.VERTICAL
        card.gravity = Gravity.CENTER
        card.background = bg(Color.WHITE, 20f)
        card.setPadding(dp(12f), dp(12f), dp(12f), dp(12f))
        val bmp = loadQr(annually)
        if (bmp != null) {
            val iv = ImageView(this)
            iv.setImageBitmap(bmp)
            iv.scaleType = ImageView.ScaleType.FIT_CENTER
            card.addView(iv, LinearLayout.LayoutParams(dp(186f), dp(186f)))
            val lab = tv("微信扫码支付 " + priceTxt, 12, Color.parseColor("#1A1A1A"))
            lab.gravity = Gravity.CENTER
            lab.setPadding(0, dp(10f), 0, 0)
            card.addView(lab)
        } else {
            val ph = tv("收款码加载失败，点下方「联系作者」", 12, Color.parseColor("#666666"))
            ph.gravity = Gravity.CENTER
            ph.setPadding(dp(40f), dp(70f), dp(40f), dp(70f))
            card.addView(ph)
        }
        col.addView(gap(card, 12f))

        if (bmp != null) {
            val payBtn = button("一键付款 · 存码并打开微信", 0xFF1F9E52.toInt(), Color.WHITE)
            payBtn.textSize = 16f
            payBtn.setOnClickListener { wxScanWithQr(annually) }
            col.addView(gap(payBtn, 10f))
            val hint = tv("微信：+ → 扫一扫 → 右上角「相册」→ 选第 1 张 → 付 " + priceNum, 11, SUB)
            hint.gravity = Gravity.CENTER
            col.addView(gap(hint, 6f))
        }

        // 设备码
        val devHead = tv("本机设备码", 13, TXT, true)
        col.addView(gap(devHead, 22f))
        val code = Prefs.deviceCode(this)
        val codeView = tv(code, 22, ACCENT, true)
        codeView.background = bg(CARD2, 12f)
        codeView.setPadding(dp(14f), dp(14f), dp(14f), dp(14f))
        codeView.gravity = Gravity.CENTER
        codeView.setOnClickListener {
            copy(code)
            toast("设备码已复制")
        }
        col.addView(gap(codeView, 10f))

        val txnHead = tv("微信支付交易单号（必填）", 13, TXT, true)
        col.addView(gap(txnHead, 18f))
        val txn = EditText(this)
        txn.hint = "粘贴微信支付账单里的交易单号"
        txn.setTextSize(14f)
        txn.setTextColor(TXT)
        txn.setHintTextColor(if (Theme.dark) 0xFF909BAA.toInt() else 0xFF8A94A6.toInt())
        txn.isSingleLine = true
        txn.minHeight = dp(54f)
        txn.background = bgStroke(CARD, 14f, LINE, 1.5f)
        txn.setPadding(dp(16f), dp(14f), dp(16f), dp(14f))
        txn.setOnFocusChangeListener { v, has ->
            v.background = bgStroke(CARD, 14f, if (has) ACCENT else LINE, if (has) 2f else 1.5f)
        }
        txn.addTextChangedListener(object : android.text.TextWatcher {
            override fun beforeTextChanged(cs: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(cs: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(cs: android.text.Editable?) {
                if (cs != null && cs.toString().replace(" ", "").trim().length >= 10)
                    txn.background = bgStroke(CARD, 14f, LINE, 1.5f)
            }
        })
        col.addView(gap(txn, 10f))

        val notify = button("我已付款 · 通知作者", ACCENT, Color.WHITE)
        notify.textSize = 15f
        notify.setOnClickListener {
            val tx = txn.text.toString().replace(" ", "").trim()
            if (tx.length < 10) {
                txn.background = bgStroke(CARD, 14f, RED, 2f)
                txn.requestFocus()
                if (tx.isEmpty()) toast("请先填写微信支付交易单号（钱包-账单-这笔订单详情里可复制）")
                else toast("交易单号位数不对，请检查后重新粘贴")
                return@setOnClickListener
            }
            notify.isEnabled = false
            notify.text = "正在通知作者…"
            val dev = Prefs.deviceCode(this)
            val model = Build.MANUFACTURER + " " + Build.MODEL
            val payMsg = "微信支付交易号：" + tx + " 我已付款（" + priceNum + " 元 · " + planName + "），请发激活码"
            Thread {
                val ok = Wire.sendToSeller(dev, Wire.KIND_PAY, payMsg, model,
                        "{\"p\":\"" + planName + "\",\"a\":" + priceNum + ",\"os\":\"android\"}")
                ui.post {
                    notify.isEnabled = true
                    notify.text = "我已付款 · 通知作者"
                    toast(if (ok) "已通知作者，等作者回复激活码" else "网络不通，请稍后重试")
                    if (ok) {
                        appendChatMsg(
                            Wire.Msg(
                                "me" + System.currentTimeMillis(), System.currentTimeMillis(),
                                Wire.KIND_PAY, dev, payMsg, model, "me"
                            )
                        )
                        openChat()
                    }
                }
            }.start()
        }
        col.addView(gap(notify, 8f))

        val chatBtn = button("联系作者（在线对话）", CARD2, TXT)
        chatBtn.textSize = 14f
        chatBtn.setOnClickListener { openChat() }
        col.addView(gap(chatBtn, 8f))

        val gotoAct = button("已有激活码 · 去激活", CARD2, TXT)
        gotoAct.textSize = 14f
        gotoAct.setOnClickListener { openActivate() }
        col.addView(gap(gotoAct, 22f))

        col.addView(
            tv(
                "交易单号是核对到账的凭证，必须填写才能通知作者；收到激活码后在「去激活」里填入即可解锁。",
                11, SUB
            )
        )
        openSub("开通会员", col)
    }

    /** 一键付款：把内置收款码存进相册，再打开微信（微信里从相册选图扫码） */
    private fun wxScanWithQr(annually: Boolean = true) {
        val bmp = loadQr(annually)
        val saved = if (bmp != null) saveQrToGallery(bmp) else false
        val pkg = "com.tencent.mm"
        val installed = try {
            packageManager.getPackageInfo(pkg, 0); true
        } catch (e: Exception) {
            false
        }
        if (!installed) {
            toast("没检测到微信，请用别的手机扫屏幕上这枚码")
            return
        }
        // 直接用包名拉起微信主界面：weixin:// 这类 scheme 在部分机型会被系统拦掉或静默无效
        val opened = try {
            val li = packageManager.getLaunchIntentForPackage(pkg)
            if (li != null) {
                li.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                startActivity(li)
                true
            } else false
        } catch (e: Exception) {
            false
        }
        if (saved && opened) toast("已存相册：微信右上角 + → 扫一扫 → 相册 → 选第 1 张")
        else if (saved) toast("已存相册，请手动打开微信 → 扫一扫 → 相册")
        else if (opened) toast("请在微信右上角 + → 扫一扫 → 相册，选刚才保存的码")
        else toast("打开微信失败，请手动打开微信扫码")
    }

    /** 把收款码存进系统相册，方便微信「扫一扫 → 相册」直接选 */
    private fun saveQrToGallery(bmp: android.graphics.Bitmap): Boolean {
        return try {
            val name = "AirPort收款码_" + System.currentTimeMillis() + ".png"
            val values = android.content.ContentValues()
            values.put(android.provider.MediaStore.Images.Media.DISPLAY_NAME, name)
            values.put(android.provider.MediaStore.Images.Media.MIME_TYPE, "image/png")
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                values.put(android.provider.MediaStore.Images.Media.RELATIVE_PATH, "Pictures/AirPort")
                values.put(android.provider.MediaStore.Images.Media.IS_PENDING, 1)
            }
            val uri = contentResolver.insert(android.provider.MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values)
            if (uri == null) {
                toast("保存失败：无法写入相册")
                false
            } else {
                contentResolver.openOutputStream(uri)?.use { out ->
                    bmp.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, out)
                }
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    values.clear()
                    values.put(android.provider.MediaStore.Images.Media.IS_PENDING, 0)
                    contentResolver.update(uri, values, null, null)
                }
                true
            }
        } catch (e: Exception) {
            toast("保存失败：" + e.message)
            false
        }
    }

    // ---------------- 二级页：和作者对话 ----------------

    private fun chatStoreKey() = "hist_" + Prefs.deviceCode(this)

    /** 文本里二进制垃圾占比过高就判为不可显示，直接丢弃（老版本留下的乱码气泡） */
    private fun readableText(s: String): Boolean {
        if (s.isEmpty()) return false
        var bad = 0
        for (ch in s) {
            val c = ch.code
            if (c < 0x20 && ch != '\n' && ch != '\t') bad++
            else if (ch == '\uFFFD' || c in 0xE000..0xF8FF) bad++
        }
        return bad * 10 <= s.length
    }

    private fun loadChatHist() {
        chatMsgs.clear()
        val raw = getSharedPreferences("chat", Context.MODE_PRIVATE).getString(chatStoreKey(), "") ?: ""
        if (raw.isEmpty()) return
        try {
            val arr = org.json.JSONArray(raw)
            for (i in 0 until arr.length()) {
                val o = arr.getJSONObject(i)
                if (!readableText(o.optString("m"))) continue
                val id = o.optString("id")
                var t = o.optLong("t")
                // 老数据里作者回复存的是秒，统一成毫秒，否则排序会跑到最上面
                if (t in 1..100000000000L) t *= 1000
                val from = if (o.has("f")) o.optString("f", "author")
                else if (id.startsWith("me")) "me" else "author"
                val m = Wire.Msg(id, t, o.optString("k"), o.optString("d"), o.optString("m"), o.optString("n"), from)
                val dup = chatMsgs.any { it.from == m.from && it.text == m.text && Math.abs(it.time - m.time) < 5000 }
                if (!dup) chatMsgs.add(m)
            }
        } catch (e: Exception) {
        }
    }

    private fun appendChatMsg(m: Wire.Msg) {
        val raw = getSharedPreferences("chat", Context.MODE_PRIVATE).getString(chatStoreKey(), "") ?: ""
        val arr = try {
            if (raw.isEmpty()) org.json.JSONArray() else org.json.JSONArray(raw)
        } catch (e: Exception) {
            org.json.JSONArray()
        }
        arr.put(
            org.json.JSONObject().put("id", m.id).put("t", m.time)
                .put("k", m.kind).put("d", m.device).put("m", m.text).put("n", m.model)
                .put("f", m.from)
        )
        getSharedPreferences("chat", Context.MODE_PRIVATE).edit().putString(chatStoreKey(), arr.toString()).apply()
    }

    private fun saveChatHist() {
        val arr = org.json.JSONArray()
        for (m in chatMsgs) {
            arr.put(
                org.json.JSONObject().put("id", m.id).put("t", m.time)
                    .put("k", m.kind).put("d", m.device).put("m", m.text).put("n", m.model)
            )
        }
        getSharedPreferences("chat", Context.MODE_PRIVATE).edit().putString(chatStoreKey(), arr.toString()).apply()
    }

    private fun bubble(m: Wire.Msg): View {
        val revoked = m.kind == Wire.KIND_REVOKE
        val mine = m.from != "author" && m.kind != Wire.KIND_CODE && !revoked
        val row = LinearLayout(this)
        row.orientation = LinearLayout.VERTICAL
        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = when {
            revoked -> bgStroke(CARD, 14f, RED, 1.2f)
            mine -> bg(ACCENT, 14f)
            else -> bgStroke(CARD, 14f, LINE, 1f)
        }
        box.setPadding(dp(11f), dp(9f), dp(11f), dp(9f))
        if (revoked) {
            val lab = tv("会员已撤销", 10, RED, true, exact = 11.5f)
            box.addView(lab)
        }
        val show = if (m.kind == Wire.KIND_REVOKE || m.kind == Wire.KIND_RESTORE) {
            val jo = try {
                if (m.text.trim().startsWith("{")) org.json.JSONObject(m.text.trim()) else null
            } catch (e: Exception) {
                null
            }
            jo?.optString("m", "").orEmpty().ifEmpty { m.text }
        } else if (m.kind == Wire.KIND_GRANT) {
            val jo = try {
                if (m.text.trim().startsWith("{")) org.json.JSONObject(m.text.trim()) else null
            } catch (e: Exception) {
                null
            }
            val u = jo?.optLong("u", 0L) ?: m.text.trim().toLongOrNull() ?: 0L
            val plan = jo?.optString("p", "").orEmpty()
            "作者已为你开通会员" + (if (plan.isEmpty()) "" else "（" + plan + "）") + "\n到期：" + Pay.fmtDate(u)
        } else m.text
        // 对话正文按 HIG 正文尺寸走（iOS 17pt ≈ 安卓 16sp）；原来 12sp 在手机上确实偏小
        val t = tv(show, 15, if (mine) Color.WHITE else TXT, exact = 15f)
        t.setLineSpacing(dp(2f).toFloat(), 1f)   // 正文 16sp 配一点行距，长段落不挤
        box.addView(t)
        if (m.kind == Wire.KIND_CODE) {
            val hint = tv("点按复制激活码", 10, SUB, exact = 11.5f)
            hint.setPadding(0, dp(4f), 0, 0)
            box.addView(hint)
            box.setOnClickListener {
                copy(m.text)
                toast("激活码已复制")
            }
        }
        row.gravity = if (mine) Gravity.END else Gravity.START
        row.addView(box, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        val wrap = LinearLayout(this)
        wrap.orientation = LinearLayout.VERTICAL
        wrap.setPadding(0, dp(4f), 0, dp(4f))
        if (!mine && !revoked) {
            // 作者消息统一左对齐并标一下是谁说的，免得和自己的混在一起
            val who = tv("作者", 10, SUB, exact = 11.5f)
            who.setPadding(dp(2f), 0, 0, dp(2f))
            wrap.addView(who)
        }
        wrap.addView(row, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        return wrap
    }

    private fun renderChat() {
        val list = chatList ?: return
        list.removeAllViews()
        if (chatMsgs.isEmpty()) {
            val e = tv("还没有对话，发一句试试。作者回复会显示在这里。", 11, SUB)
            e.setPadding(dp(4f), dp(20f), dp(4f), 0)
            list.addView(e)
            return
        }
        for (m in chatMsgs.sortedBy { it.time }) list.addView(bubble(m))
        scrollChatBottom()
    }

    private fun addChat(m: Wire.Msg) {
        if (chatMsgs.any { it.id == m.id }) return
        // ntfy 偶尔会把同一条重投一次（id 不同、内容相同），5 秒内的同向同文只留一条
        if (chatMsgs.any { it.from == m.from && it.text == m.text && Math.abs(it.time - m.time) < 5000 }) return
        if (m.kind == Wire.KIND_REVOKE) applyRevoke(m.time, m.text)
        if (m.kind == Wire.KIND_RESTORE) applyRestore(m.time, m.text)
        if (m.kind == Wire.KIND_GRANT) applyGrant(m.text)
        chatMsgs.add(m)
        saveChatHist()
        renderChat()
    }

    private fun pollChat(loop: Boolean) {
        val dev = Prefs.deviceCode(this)
        Thread {
            val (msgs, last) = Wire.fetchFromSeller(dev, chatSince)
            ui.post {
                if (msgs.isNotEmpty()) {
                    chatSince = last
                    msgs.forEach { addChat(it) }
                } else if (last > chatSince) chatSince = last
                // ntfy 免费实例按 IP 限流，5 秒一拉会被 429 打死，20 秒一次足够人工客服的节奏
                if (loop && chatOpen) ui.postDelayed({ pollChat(true) }, 20000)
            }
        }.start()
    }

    private fun openChat(prefill: String? = null) {
        loadChatHist()
        chatOpen = true
        Prefs.setChatSeen(this, System.currentTimeMillis())
        Prefs.setChatUnread(this, false)
        refreshUpdBadges()   // 客服清掉了，但如果还有没看过的新版本，点要继续亮
        serviceDot?.visibility = View.GONE
        try {
            (getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager).cancel(911)
        } catch (ignored: Throwable) {
        }
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(2f), dp(16f), dp(8f))

        val top = LinearLayout(this)
        top.orientation = LinearLayout.VERTICAL
        top.setPadding(0, dp(2f), 0, dp(8f))
        top.addView(tv("作者回复会推到这里，激活码可直接点按复制", 11, SUB, exact = 12f))
        col.addView(top)

        val list = LinearLayout(this)
        list.orientation = LinearLayout.VERTICAL
        list.setPadding(0, dp(4f), 0, dp(10f))
        chatList = list
        val sc = ScrollView(this)
        sc.isVerticalScrollBarEnabled = false
        sc.setOnTouchListener { _, e ->
            if (e.action == MotionEvent.ACTION_DOWN) hideKb()
            false
        }
        sc.addView(list)
        sc.setBackgroundColor(Color.TRANSPARENT)
        col.addView(sc, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))

        // 发送一条文本：本地先上屏，再异步投递（发送失败会提示）
        fun sendText(text: String) {
            val t = text.trim()
            if (t.isEmpty()) return
            val dev = Prefs.deviceCode(this)
            val model = Build.MANUFACTURER + " " + Build.MODEL
            val me = Wire.Msg(
                "me" + System.currentTimeMillis(), System.currentTimeMillis(),
                Wire.KIND_CHAT, dev, t, model, "me"
            )
            addChat(me)
            Thread {
                val ok = Wire.sendToSeller(dev, Wire.KIND_CHAT, t, model)
                ui.post { if (!ok) toast("发送失败，检查网络后重试") }
            }.start()
        }

        // 常用短语：点一下直接发出。HIG：命中区 44dp、胶囊圆角、次级灰底不抢视觉
        val chipScroll = android.widget.HorizontalScrollView(this)
        chipScroll.isHorizontalScrollBarEnabled = false
        chipScroll.setPadding(0, dp(4f), 0, dp(2f))
        chipScroll.clipToPadding = false
        val chipRow = LinearLayout(this)
        chipRow.orientation = LinearLayout.HORIZONTAL
        chipScroll.addView(chipRow, ViewGroup.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT))

        fun chip(label: String, payload: () -> String) {
            val c = TextView(this)
            c.text = label
            c.textSize = 13f
            c.setTextColor(TXT)
            c.gravity = Gravity.CENTER
            c.minimumHeight = dp(44f)
            c.minWidth = dp(44f)
            c.setPadding(dp(14f), 0, dp(14f), 0)
            c.background = bg(CARD2, 22f)
            c.isClickable = true
            c.setOnClickListener { sendText(payload()) }
            val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
            lp.rightMargin = dp(8f)
            chipRow.addView(c, lp)
        }

        chip("发送我的设备码") {
            val d = Prefs.deviceCode(this)
            toast("已发送设备码 " + d)
            d
        }
        chip("付款了，请发激活码") { "我已付款（年会员 19.9 / 终身会员 49.9），请发激活码" }
        chip("节点连不上") { "节点连不上，一直显示未连接，怎么办？" }
        chip("怎么用？") { "这个软件怎么用？有使用教程吗？" }
        chip("在吗") { "在吗" }
        col.addView(chipScroll)

        // 输入区：钉在底部，键盘弹出时随窗口上移，始终可见
        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.gravity = Gravity.CENTER_VERTICAL
        row.setPadding(0, dp(6f), 0, dp(2f))

        val input = edit("说点什么…")
        if (!prefill.isNullOrBlank()) input.setText(prefill)
        input.setSingleLine(true)
        input.imeOptions = EditorInfo.IME_ACTION_SEND or EditorInfo.IME_FLAG_NO_EXTRACT_UI
        row.addView(input, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))

        fun doSend() {
            val text = input.text.toString().trim()
            if (text.isEmpty()) return
            input.setText("")
            sendText(text)
        }

        input.setOnEditorActionListener { _, actionId, event ->
            val enter = event != null && event.keyCode == android.view.KeyEvent.KEYCODE_ENTER &&
                    event.action == android.view.KeyEvent.ACTION_DOWN
            if (actionId == EditorInfo.IME_ACTION_SEND || actionId == EditorInfo.IME_ACTION_DONE || enter) {
                doSend()
                // 回车 / 输入法「发送」键：发完就收键盘，方便看刚才发的消息
                hideKb()
                true
            } else false
        }

        val send = button("发送", ACCENT, Color.WHITE)
        send.textSize = 15f
        send.setOnClickListener {
            // 点按钮发送：保留键盘，方便连着说几句
            doSend()
            input.requestFocus()
        }
        val lp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        lp.leftMargin = dp(8f)
        row.addView(send, lp)
        col.addView(row)

        top.setOnClickListener { hideKb() }
        renderChat()
        pollChat(true)
        openSubFixed("联系作者", col)
        // 列表首帧高度可能还没算完，分两拍贴底，避免最后一条被下面的快捷短语压住
        ui.postDelayed({ scrollChatBottom() }, 60)
        ui.postDelayed({ scrollChatBottom() }, 320)
    }

    private fun scrollChatBottom() {
        val sc = (chatList?.parent as? ScrollView) ?: return
        sc.post { sc.fullScroll(View.FOCUS_DOWN) }
    }

    // ---------------- 二级页：激活 ----------------

    // ---------------- 节点数量 ----------------
    private fun nodeCountSummary(): String =
        if (Prefs.isPro(this))
            "最低保留 " + Prefs.minNodes(this) + " 条 · 最多 " + Prefs.maxNodes(this) + " 条"
        else
            "免费版最多 10 条可用节点 · 当前保留 " + minOf(Prefs.maxNodes(this), 10) + " 条"

    private fun nodeCountDialog(sum: TextView) {
        // 白底圆角的弹窗 + 两个 iOS 滚轮：左边最低保留，右边最多保留
        val dlg = android.app.Dialog(this)
        val root = LinearLayout(this)
        root.orientation = LinearLayout.VERTICAL
        root.background = bg(0xFFFFFFFF.toInt(), 20f)
        root.setPadding(dp(18f), dp(18f), dp(18f), 0)

        val title = tv("节点数量", 17, 0xFF101822.toInt(), true)
        title.gravity = Gravity.CENTER
        root.addView(title)

        val tip = tv("每次获取后保留的可用节点数量", 11, 0xFF8A8F98.toInt())
        tip.gravity = Gravity.CENTER
        tip.setPadding(0, dp(6f), 0, dp(4f))
        root.addView(tip)

        val heads = LinearLayout(this)
        heads.orientation = LinearLayout.HORIZONTAL
        val hMin = tv("最低保留", 12, 0xFF8A8F98.toInt())
        hMin.gravity = Gravity.CENTER
        val hMax = tv("最多保留", 12, 0xFF8A8F98.toInt())
        hMax.gravity = Gravity.CENTER
        heads.addView(hMin, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        heads.addView(hMax, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        root.addView(heads)

        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        val wMin = WheelPicker(this)
        val wMax = WheelPicker(this)
        for (w in arrayOf(wMin, wMax)) {
            w.textColor = 0xFF101822.toInt()
            w.lineColor = 0x1C000000
        }
        row.addView(wMin, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        row.addView(wMax, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        root.addView(row)

        val units = LinearLayout(this)
        units.orientation = LinearLayout.HORIZONTAL
        val u1 = tv("条", 11, 0xFF8A8F98.toInt())
        u1.gravity = Gravity.CENTER
        val u2 = tv("条", 11, 0xFF8A8F98.toInt())
        u2.gravity = Gravity.CENTER
        units.addView(u1, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        units.addView(u2, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        units.setPadding(0, dp(2f), 0, dp(10f))
        root.addView(units)

        var mn = Prefs.minNodes(this)
        var mx = Prefs.maxNodes(this)
        val topN = if (Prefs.isPro(this)) 150 else 10
        val lowN = if (Prefs.isPro(this)) 20 else 1
        if (mn > topN) mn = topN
        if (mx > topN) mx = topN
        wMin.setRange(lowN, topN, mn)
        wMax.setRange(lowN, topN, mx)
        wMin.onValue = { v ->
            mn = v
            if (mx < v) { mx = v; wMax.setValue(v) }
        }
        wMax.onValue = { v ->
            mx = v
            if (mn > v) { mn = v; wMin.setValue(v) }
        }

        val bar = LinearLayout(this)
        bar.orientation = LinearLayout.HORIZONTAL
        val cancel = tv("取消", 16, ACCENT)
        cancel.gravity = Gravity.CENTER
        val save = tv("保存", 16, ACCENT, true)
        save.gravity = Gravity.CENTER
        val vline = View(this)
        vline.setBackgroundColor(0xFFE9E9EE.toInt())
        bar.addView(cancel, LinearLayout.LayoutParams(0, dp(52f), 1f))
        bar.addView(vline, LinearLayout.LayoutParams(dp(0.6f), dp(30f)))
        bar.addView(save, LinearLayout.LayoutParams(0, dp(52f), 1f))
        root.addView(bar)

        cancel.setOnClickListener { dlg.dismiss() }
        save.setOnClickListener {
            val capN = if (Prefs.isPro(this)) 150 else 10
            val a = mn.coerceIn(if (Prefs.isPro(this)) 20 else 1, capN)
            val b = mx.coerceIn(a, capN)
            Prefs.setMinNodes(this, a)
            Prefs.setMaxNodes(this, b)
            sum.text = nodeCountSummary()
            toast("已保存：最低 " + a + " 条，最多 " + b + " 条，下次获取生效")
            dlg.dismiss()
        }

        dlg.setContentView(root)
        dlg.window?.setBackgroundDrawable(android.graphics.drawable.ColorDrawable(Color.TRANSPARENT))
        dlg.setCanceledOnTouchOutside(true)
        dlg.show()
        val w = (resources.displayMetrics.widthPixels * 0.86f).toInt()
        dlg.window?.setLayout(w, ViewGroup.LayoutParams.WRAP_CONTENT)
    }

    private fun floatSummary(): String {
        if (!Prefs.floatSpeed(this)) return "已关闭 · 启动代理后不显示"
        val names = arrayOf("墨", "绿", "蓝", "金", "红")
        val cn = names[Prefs.floatColor(this).coerceIn(0, 4)]
        return "已开启 · 透明度 " + Prefs.floatAlpha(this) + "% · 大小 " + Prefs.floatScale(this) + "% · " + cn + "字"
    }

    private fun openFloatPage() {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(14f), dp(6f), dp(14f), dp(24f))
        val fp = LinearLayout(this)
        fp.orientation = LinearLayout.HORIZONTAL
        fp.gravity = Gravity.CENTER_VERTICAL
        val ft = LinearLayout(this)
        ft.orientation = LinearLayout.VERTICAL
        ft.addView(tv("悬浮窗显示网速", 15, TXT, true))
        ft.addView(tv("启动代理后显示桌面小条：上下行速度，可拖动", 11, SUB))
        fp.addView(ft, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val fOn = Prefs.floatSpeed(this)
        val fsw = IosSwitch(this)
        fsw.checked = fOn
        fsw.onToggle = { on ->
            if (on && !Prefs.isPro(this)) {
                fsw.checked = false
                freeWall("悬浮窗网速")
            } else if (!on) {
                Prefs.setFloatSpeed(this, false)
                NetFloat.hide()
                openFloatPage()
            } else if (!NetFloat.canFloat(this)) {
                fsw.checked = false
                toast("请允许「显示在其他应用上层」")
                try {
                    startActivityForResult(
                        Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")),
                        REQ_OVERLAY
                    )
                } catch (e: Exception) {
                    toast("请到系统设置里手动开启悬浮窗权限")
                }
            } else {
                Prefs.setFloatSpeed(this, true)
                if (AirportService.active) {
                    NetFloat.show(this)
                    toast("悬浮窗已开启，可拖动位置")
                } else {
                    toast("已开启，启动代理后自动显示")
                }
                openFloatPage()
            }
        }
        fp.addView(fsw)
        col.addView(gap(fp, 12f))

        // 悬浮条样式：透明度 + 文字颜色（跟着开关一起用）
        val st = LinearLayout(this)
        st.orientation = LinearLayout.VERTICAL
        st.addView(tv("悬浮条样式", 15, TXT, true))
        st.addView(tv("进入本页即显示真实悬浮条：可直接拖动、调透明度和大小看效果；退出本页自动收起，代理运行中则一直显示", 11, SUB))

        st.addView(gap(sliderRow("透明度", 20, 100, Prefs.floatAlpha(this), "%") { v ->
            Prefs.setFloatAlpha(this, v)
            NetFloat.restyle()
            NetFloat.previewTouch(this)
        }, 10f))
        st.addView(gap(sliderRow("大小", 40, 260, Prefs.floatScale(this), "%") { v ->
            Prefs.setFloatScale(this, v)
            NetFloat.restyle()
            NetFloat.previewTouch(this)
        }, 12f))

        st.addView(gap(tv("文字颜色", 12, SUB), 12f))
        val cRow = LinearLayout(this)
        cRow.orientation = LinearLayout.HORIZONTAL
        val names = arrayOf("墨", "绿", "蓝", "金", "红")
        for (i in names.indices) {
            val on = Prefs.floatColor(this) == i
            val col = NetFloat.COLORS[i]
            val chip = tv(names[i], 12, if (on) col else SUB, on)
            chip.gravity = Gravity.CENTER
            chip.background = if (on) bgStroke(CARD2, 10f, col, 1.5f) else bgStroke(CARD2, 10f, LINE, 1f)
            chip.setPadding(dp(8f), dp(8f), dp(8f), dp(8f))
            chip.setOnClickListener {
                Prefs.setFloatColor(this, i)
                NetFloat.restyle()
                NetFloat.previewTouch(this)
                openFloatPage()
            }
            val lp2 = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            lp2.rightMargin = dp(8f)
            cRow.addView(chip, lp2)
        }
        st.addView(cRow)
        col.addView(gap(st, 12f))
        openSub("悬浮窗网速", col)
        inFloatPage = true
        NetFloat.previewShow(this)
    }

    private fun openActivate() {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(4f), dp(16f), dp(20f))
        val pro = Prefs.isPro(this)

        val box = LinearLayout(this)
        box.orientation = LinearLayout.VERTICAL
        box.background = bgStroke(CARD, 16f, if (pro) GREEN else LINE, 1.2f)
        box.setPadding(dp(16f), dp(16f), dp(16f), dp(16f))
        box.addView(tv(if (pro) "当前已开通终身会员" else "输入激活码", 16, TXT, true))
        box.addView(tv(if (pro) "如需换机，输入新的激活码可重新绑定" else "激活码与下方设备码一一对应", 11, SUB))

        // 输入框直接放在标题下面，做得醒目一些：大字号、居中、描边带聚焦高亮
        val codeInput = EditText(this)
        codeInput.hint = "XXXX-XXXX-XXXX-XXXX"
        codeInput.textSize = 17f
        codeInput.setTextColor(TXT)
        codeInput.setHintTextColor(SUB)
        codeInput.gravity = Gravity.CENTER
        codeInput.setSingleLine(true)
        codeInput.letterSpacing = 0.08f
        codeInput.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS
        codeInput.minHeight = dp(58f)
        codeInput.background = bgStroke(CARD2, 12f, LINE, 1.6f)
        codeInput.setPadding(dp(14f), dp(14f), dp(14f), dp(14f))
        codeInput.setOnFocusChangeListener { _, has ->
            codeInput.background = if (has) bgStroke(CARD2, 12f, ACCENT, 2f) else bgStroke(CARD2, 12f, LINE, 1.6f)
        }
        val inpLp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
        inpLp.topMargin = dp(12f)
        box.addView(codeInput, inpLp)
        col.addView(box)

        col.addView(gap(tv("本机设备码", 13, TXT, true), 18f))
        val code = Prefs.deviceCode(this)
        val codeView = tv(code, 20, ACCENT, true)
        codeView.background = bg(CARD2, 12f)
        codeView.setPadding(dp(14f), dp(12f), dp(14f), dp(12f))
        codeView.gravity = Gravity.CENTER
        codeView.setOnClickListener {
            copy(code)
            toast("设备码已复制")
        }
        col.addView(gap(codeView, 14f))


        val act = button("激活会员", ACCENT, Color.WHITE)
        act.textSize = 15f
        var busy = false

        fun doActivate() {
            val c = Pay.normalize(codeInput.text.toString())
            if (c.length != 16) {
                toast("请输入 16 位激活码")
                return
            }
            // 激活码不再能自己「算」出会员：客户端没有作者私钥，本地验码最多只是个格式检查。
            // 这里只把码连同设备码提交给作者，会员由作者确认后签名下发。
            if (Prefs.revokedAt(this) > 0L) {
                toast("该设备的授权已被作者收回，请联系作者")
                return
            }
            if (busy) return
            busy = true
            act.isEnabled = false
            act.text = "提交中…"
            val devNow = Prefs.deviceCode(this)
            val model = android.os.Build.MANUFACTURER + " " + android.os.Build.MODEL
            Thread {
                val ok = Wire.sendToSeller(devNow, Wire.KIND_ACT, Pay.fmt(c), model)
                ui.post {
                    busy = false
                    act.isEnabled = true
                    act.text = "激活会员"
                    if (ok) {
                        toast("已提交给作者，确认收款后几秒内自动开通")
                        codeInput.setText("")
                        // 提交后立刻开始盯着下行，作者一开就自动变会员
                        startGrantWatch()
                    } else {
                        toast("提交失败，请检查网络后重试")
                    }
                }
            }.start()
        }

        act.setOnClickListener { doActivate() }

        // 粘贴整段聊天记录也能用：自动挑出 16 位激活码、规范成 0000-XXXX-XXXX-XXXX 并直接激活
        codeInput.addTextChangedListener(object : TextWatcher {
            private var self = false
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) {
                if (self) return
                val raw = s?.toString() ?: return
                val norm = Pay.normalize(raw)
                if (norm.length != 16) return
                val pretty = Pay.fmt(norm)
                if (raw != pretty) {
                    self = true
                    codeInput.setText(pretty)
                    codeInput.setSelection(pretty.length)
                    self = false
                }
                if (codeInput.hasFocus()) {
                    codeInput.clearFocus()
                    ui.postDelayed({ if (!Prefs.isPro(this@MainActivity)) doActivate() }, 260)
                }
            }
        })
        col.addView(gap(act, 12f))

        val help = tv("激活码是 16 位字母数字，中间带短横线，复制粘贴即可", 11, SUB)
        col.addView(gap(help, 4f))
        openSub("激活会员", col)
    }

    // ---------------- 权限 ----------------

    /** 二级页「通知权限」的副标题 */
    private fun notifSummary(): String {
        return if (hasNotif()) "已允许，节点失效与获取结果会通知你" else "未允许，收不到节点失效提醒"
    }

    /** 设置首页「权限与后台」的副标题 */
    private fun permSummary(): String {
        val n = if (hasNotif()) "通知已允许" else "通知未允许"
        val b = if (isIgnoringBattery()) "电池已豁免" else "电池受限制"
        return "$n \u00b7 $b"
    }

    private fun hasNotif(): Boolean {
        if (Build.VERSION.SDK_INT < 33) return true
        return checkSelfPermission("android.permission.POST_NOTIFICATIONS") == 0
    }

    private fun isIgnoringBattery(): Boolean {
        return try {
            val pm = getSystemService(POWER_SERVICE) as android.os.PowerManager
            pm.isIgnoringBatteryOptimizations(packageName)
        } catch (e: Exception) {
            false
        }
    }

    private fun requestRuntimePerms() {
        try {
            if (Build.VERSION.SDK_INT >= 33 && !hasNotif()) {
                requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 2001)
            } else {
                toast("通知权限已就绪")
            }
        } catch (ignored: Exception) {
        }
    }

    private fun askBattery() {
        if (isIgnoringBattery()) {
            toast("已在电池优化白名单")
            return
        }
        try {
            val i = Intent(android.provider.Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS)
            i.data = android.net.Uri.parse("package:$packageName")
            startActivity(i)
        } catch (ignored: Exception) {
            try {
                startActivity(Intent(android.provider.Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS))
            } catch (e2: Exception) {
                toast("请到系统设置中允许后台运行")
            }
        }
    }

    /** 直达本应用的系统详情页（里面有「省电策略」「自启动」「通知管理」） */
    private fun openAppDetail() {
        try {
            startActivity(
                Intent(
                    android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    android.net.Uri.parse("package:$packageName")
                )
            )
        } catch (ignored: Exception) {
            toast("请到系统设置 → 应用管理 → AirPort 里设置")
        }
    }

    private fun openMiui() {
        val cands = arrayOf(
            "com.miui.securitycenter/com.miui.permcenter.autostart.AutoStartManagementActivity",
            "com.miui.securitycenter/com.miui.powercenter.PowerSettings",
            "com.miui.securitycenter/.MainActivity"
        )
        for (c in cands) {
            try {
                val i = Intent()
                i.setClassName(c.substringBefore("/"), c.substringAfter("/"))
                i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                startActivity(i)
                return
            } catch (ignored: Exception) {
            }
        }
        try {
            startActivity(
                Intent(
                    android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    android.net.Uri.parse("package:$packageName")
                )
            )
        } catch (ignored: Exception) {
            toast("请手动在系统设置中允许自启动")
        }
    }

    /** 获取页的「手机订阅」卡：打包最近一次筛选出的全部可用节点成一个地址 */
    private fun buildSubCard(): View {
        val pro = Prefs.isPro(this)
        val c = LinearLayout(this)
        c.orientation = LinearLayout.VERTICAL

        val head = LinearLayout(this)
        head.orientation = LinearLayout.HORIZONTAL
        head.gravity = Gravity.CENTER_VERTICAL
        val txt = LinearLayout(this)
        txt.orientation = LinearLayout.VERTICAL
        txt.addView(tv("手机订阅", 14, TXT, true))
        txt.addView(
            tv(
                if (!pro) "会员功能 · 升级后可生成"
                else "把最近一次筛选出的全部可用节点打包成订阅地址",
                11, if (!pro) ACCENT else SUB
            )
        )
        head.addView(txt, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        c.addView(head)

        val row = LinearLayout(this)
        row.orientation = LinearLayout.HORIZONTAL
        row.setPadding(0, dp(10f), 0, 0)
        val gen = button(if (pro) "生成订阅地址" else "升级会员后可用", CARD2, if (pro) TXT else SUB)
        gen.textSize = 14f
        gen.setOnClickListener {
            if (!Prefs.isPro(this)) {
                freeWall("手机订阅导出")
                openMember()
                return@setOnClickListener
            }
            buildSub(gen)
        }
        row.addView(gen, LinearLayout.LayoutParams(0, dp(42f), 1f))

        val cp = button("复制", CARD2, if (pro) TXT else SUB)
        cp.textSize = 14f
        cp.setOnClickListener {
            if (!Prefs.isPro(this)) {
                freeWall("手机订阅导出")
                openMember()
                return@setOnClickListener
            }
            val u = subLink?.text?.toString() ?: ""
            if (u.isEmpty()) toast("先点左边按钮生成") else {
                copy(u)
                toast("已复制")
            }
        }
        val clp = LinearLayout.LayoutParams(dp(76f), dp(42f))
        clp.leftMargin = dp(8f)
        row.addView(cp, clp)
        c.addView(row)

        val link = edit("生成后这里显示订阅地址")
        link.textSize = 12.5f
        link.setText(if (pro) Prefs.subUrl(this) else maskUrl(Prefs.subUrl(this)))
        if (!pro) {
            link.isEnabled = false
            link.isLongClickable = false
            link.setTextIsSelectable(false)
            link.setOnClickListener {
                freeWall("手机订阅导出")
                openMember()
            }
        }
        link.visibility = if (link.text.isEmpty()) View.GONE else View.VISIBLE
        subLink = link
        c.addView(gap(link, 8f))
        return card(c, 12f)
    }

    private fun buildSub(btn: TextView) {
        if (nodes.isEmpty()) {
            toast("还没有节点")
            return
        }
        btn.text = "正在生成…"
        Thread {
            val yaml = Sub.build(nodes)
            val n = nodes.size
            val f = Sub.save(filesDir, yaml)
            val up = Sub.uploadEx(f)
            ui.post {
                btn.text = "生成订阅地址"
                if (up.url.startsWith("http")) {
                    Prefs.setSubUrl(this, up.url)
                    subLink?.visibility = View.VISIBLE
                    subLink?.setText(up.url)
                    copy(up.url)
                    toast("已打包 " + n + " 个节点并复制地址")
                } else {
                    copy(yaml)
                    toast("上传失败（" + up.detail + "），已复制订阅内容")
                }
            }
        }.start()
    }

    private fun copy(s: String) {
        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        cm.setPrimaryClip(ClipData.newPlainText("airport", s))
    }

    /** 顶部浮条提示：放在状态栏下方，不挡底部操作区 */
    private fun toast(s: String) {
        try {
            val decor = window?.decorView as? android.view.ViewGroup ?: return
            var v = bannerView
            if (v == null) {
                val t = TextView(this)
                t.setTextSize(13f)
                t.setTextColor(Color.WHITE)
                t.maxWidth = dp(320f)
                t.setPadding(dp(16f), dp(11f), dp(16f), dp(11f))
                t.background = bg(0xF01F2733.toInt(), 16f)
                val lp = android.widget.FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT
                )
                lp.gravity = Gravity.TOP or Gravity.CENTER_HORIZONTAL
                lp.topMargin = statusBarHeight() + dp(10f)
                t.layoutParams = lp
                t.visibility = View.GONE
                decor.addView(t)
                bannerView = t
                v = t
            }
            v.text = s
            bannerHide?.let { ui.removeCallbacks(it) }
            v.visibility = View.VISIBLE
            v.alpha = 0f
            v.animate().alpha(1f).setDuration(160).start()
            val h = Runnable {
                v.animate().alpha(0f).setDuration(200).withEndAction {
                    v.visibility = View.GONE
                }.start()
            }
            bannerHide = h
            ui.postDelayed(h, 2600)
        } catch (e: Exception) {
            Toast.makeText(this, s, Toast.LENGTH_SHORT).show()
        }
    }

    private fun statusBarHeight(): Int = try {
        val id = resources.getIdentifier("status_bar_height", "dimen", "android")
        if (id > 0) resources.getDimensionPixelSize(id) else dp(28f)
    } catch (e: Exception) {
        dp(28f)
    }

    // ---------------- 获取回调 ----------------

    override fun onLog(line: String) {
        ui.post { appendLog(line) }
    }

    override fun onProgress(pct: Int, stage: String) {
        ui.post {
            syncKeepAwake()
            curPct = pct
            curStage = stage
            bar?.busy = true
            bar?.progress = pct
            fetchStage?.text = stage
            syncFetchBtn()
        }
    }

    override fun onNode(n: Node) {
        ui.post {
            // 获取过程中不往列表里塞半成品节点：现有可用节点原样保留，等整批筛完一次性替换
            nodeHead?.text = "可用节点 ${nodes.size} · 本次已筛出 ${FetchHub.count}"
        }
    }

    override fun onDone(ok: List<Node>) {
        ui.post {
            syncKeepAwake()
            // 服务里已经把这一次的结果整批写盘（不是和历史合在一起），这里重新读一遍；
            // 如果这次一个都没拿到，就把原来的列表读回来，别让用户白丢一批可用节点
            val fresh = Nodes.load(this)
            if (fresh.isNotEmpty()) nodes = fresh
            else if (nodes.isEmpty()) nodes = fresh
            renderNodes()
            refreshOverview()
            appendLog("完成，共 ${nodes.size} 个节点（本次新获取）")
            curPct = 100
            curStage = "完成"
            bar?.progress = 100
            fetchStage?.text = "完成 · 共 ${nodes.size} 个节点"
            if (FetchHub.lastSeconds > 0) fetchTime?.text = "用时 " + mmss(FetchHub.lastSeconds)
            // 说明卡上的节点数要跟着刷新，否则会一直显示上一批的数量
            guideHolder?.let { gh -> gh.removeAllViews(); buildGuide(gh) }
            ui.postDelayed({ syncFetchBtn() }, 300)
        }
    }

    companion object {
        private const val REQ_VPN = 1001
        private const val REQ_OVERLAY = 1002
        private var lastPage = 0
        /** 只有真正点了「同意并继续」才置 true；每次冷启动前会被进程重置 */
        private var legalAccepted = false
    }
}
