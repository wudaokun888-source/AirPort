package com.airport.client

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.graphics.PixelFormat
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.WindowManager
import android.widget.LinearLayout
import android.widget.TextView
import java.util.Locale

/**
 * 桌面小悬浮条：只有一条细长的半透明胶囊，显示实时上下行速度。
 * 未连接代理时显示整机流量（TrafficStats），连接后显示代理通道速度。
 * 可拖动，位置记在 Prefs 里；长按收起并同步关掉设置开关。
 */
object NetFloat {

    private var wm: WindowManager? = null
    private var root: LinearLayout? = null
    private var label: TextView? = null
    private var lp: WindowManager.LayoutParams? = null
    private var app: Context? = null

    private val ui = Handler(Looper.getMainLooper())

    fun showing(): Boolean = root != null

    /** 悬浮条文字可选的几种颜色 */
    val COLORS = intArrayOf(
        0xFFFFFFFF.toInt(), 0xFF7DFFB0.toInt(), 0xFF8FD6FF.toInt(), 0xFFFFE08A.toInt(), 0xFFFF7B72.toInt()
    )

    private fun applyStyle(c: Context) {
        val pill = root ?: return
        val t = label ?: return
        val a = (Prefs.floatAlpha(c).coerceIn(15, 100) * 2.55f).toInt()
        val sc = Prefs.floatScale(c).coerceIn(70, 200) / 100f
        val bg = GradientDrawable()
        bg.shape = GradientDrawable.RECTANGLE
        bg.cornerRadius = dp(c, 100f).toFloat()
        bg.setColor((a shl 24) or 0x0B0F14)
        pill.background = bg
        pill.setPadding(dp(c, 9f * sc), dp(c, 4f * sc), dp(c, 9f * sc), dp(c, 4f * sc))
        val col = COLORS[Prefs.floatColor(c).coerceIn(0, COLORS.size - 1)]
        t.setTextColor(col)
        t.setTextSize(android.util.TypedValue.COMPLEX_UNIT_SP, 11f * sc)
        val dot = pill.getChildAt(0)
        val ds = GradientDrawable()
        ds.shape = GradientDrawable.OVAL
        ds.setColor(col)
        dot?.background = ds
        if (dot != null) {
            val d = dp(c, 5f * sc)
            val dlp = LinearLayout.LayoutParams(d, d)
            dlp.rightMargin = dp(c, 5f * sc)
            dot.layoutParams = dlp
        }
    }

    /** 设置里改了透明度/字色后即时生效 */
    fun restyle() {
        val c = app ?: return
        ui.post {
            applyStyle(c)
            val p = lp
            val v = root
            val m = wm
            if (p != null && v != null && m != null) v.post { snap(c, m, v, p) }
        }
    }

    fun canFloat(c: Context): Boolean =
        Build.VERSION.SDK_INT < 23 || Settings.canDrawOverlays(c)

    @SuppressLint("ClickableViewAccessibility")
    fun show(c: Context): Boolean {
        if (root != null) return true
        if (!canFloat(c)) return false
        val ctx = c.applicationContext
        app = ctx
        val m = ctx.getSystemService(Context.WINDOW_SERVICE) as WindowManager

        val pill = LinearLayout(ctx)
        pill.orientation = LinearLayout.HORIZONTAL
        pill.gravity = Gravity.CENTER_VERTICAL
        val shape = GradientDrawable()
        shape.shape = GradientDrawable.RECTANGLE
        shape.cornerRadius = dp(ctx, 100f).toFloat()
        shape.setColor(0x8C0B0F14.toInt())
        pill.background = shape
        pill.setPadding(dp(ctx, 9f), dp(ctx, 4f), dp(ctx, 9f), dp(ctx, 4f))

        val dot = View(ctx)
        val ds = GradientDrawable()
        ds.shape = GradientDrawable.OVAL
        ds.setColor(0xFF34D058.toInt())
        dot.background = ds
        val dlp = LinearLayout.LayoutParams(dp(ctx, 5f), dp(ctx, 5f))
        dlp.rightMargin = dp(ctx, 5f)
        pill.addView(dot, dlp)

        val t = TextView(ctx)
        t.text = "↓ 0K  ↑ 0K"
        t.setTextSize(11f)
        t.setTextColor(0xF2FFFFFF.toInt())
        t.includeFontPadding = false
        pill.addView(t)

        val p = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            if (Build.VERSION.SDK_INT >= 26) WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY
            else @Suppress("DEPRECATION") WindowManager.LayoutParams.TYPE_PHONE,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                    or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL
                    or WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
            PixelFormat.TRANSLUCENT
        )
        p.gravity = Gravity.TOP or Gravity.START
        p.x = Prefs.floatX(ctx)
        p.y = Prefs.floatY(ctx)

        // 拖动：按下不动就放过点击（本视图无点击事件），移动则更新位置
        var downX = 0f
        var downY = 0f
        var startX = 0
        var startY = 0
        var moved = false
        var downAt = 0L
        pill.setOnTouchListener { _, e ->
            when (e.action) {
                MotionEvent.ACTION_DOWN -> {
                    downX = e.rawX
                    downY = e.rawY
                    startX = p.x
                    startY = p.y
                    moved = false
                    downAt = System.currentTimeMillis()
                    true
                }

                MotionEvent.ACTION_MOVE -> {
                    val dx = e.rawX - downX
                    val dy = e.rawY - downY
                    if (!moved && (Math.abs(dx) > dp(ctx, 6f) || Math.abs(dy) > dp(ctx, 6f))) moved = true
                    if (moved) {
                        p.x = startX + dx.toInt()
                        p.y = startY + dy.toInt()
                        try {
                            m.updateViewLayout(pill, p)
                        } catch (ignored: Throwable) {
                        }
                    }
                    true
                }

                MotionEvent.ACTION_UP -> {
                    if (moved) {
                        snap(ctx, m, pill, p)
                    } else if (System.currentTimeMillis() - downAt > 550) {
                        // 长按收起
                        Prefs.setFloatSpeed(ctx, false)
                        hide()
                    } else {
                        // 轻点：回到 App
                        openApp(ctx)
                    }
                    true
                }

                else -> false
            }
        }

        return try {
            m.addView(pill, p)
            wm = m
            root = pill
            label = t
            lp = p
            app = ctx
            applyStyle(ctx)
            // 首次显示等布局完成后再贴一次边，避免用估的宽度算偏
            pill.post { snap(ctx, m, pill, p) }
            ui.post(tick)
            true
        } catch (e: Throwable) {
            root = null
            wm = null
            label = null
            false
        }
    }

    fun hide() {
        ui.removeCallbacks(tick)
        val v = root
        val w = wm
        root = null
        label = null
        lp = null
        wm = null
        if (v != null && w != null) {
            try {
                w.removeView(v)
            } catch (ignored: Throwable) {
            }
        }
    }

    /** 设置页预览：进入悬浮窗设置就一直显示，退出由 previewEnd 收起 */
    fun previewShow(c: Context) {
        val ctx = c.applicationContext
        ui.post {
            if (!canFloat(ctx)) return@post
            if (!showing()) show(ctx)
        }
    }

    /** 调整样式时保证预览还在 */
    fun previewTouch(c: Context) {
        val ctx = c.applicationContext
        ui.post {
            if (!canFloat(ctx)) return@post
            if (!showing()) show(ctx)
        }
    }

    /** 退出悬浮窗设置：没开代理就收起，开着代理保持显示 */
    fun previewEnd() {
        ui.post {
            if (!AirportService.active) hide()
        }
    }

    /** 代理连上后按开关自动挂出悬浮条 */
    fun attach(c: Context) {
        val ctx = c.applicationContext
        ui.post {
            if (Prefs.floatSpeed(ctx) && !showing()) show(ctx)
        }
    }

    /** 代理断开时收起 */
    fun detach() {
        ui.post { hide() }
    }

    /** 连接/断开后立刻刷新一次 */
    fun kick() {
        if (root != null) ui.post(tick)
    }

    private val tick = object : Runnable {
        override fun run() {
            val t = label ?: return
            t.text = sample()
            ui.postDelayed(this, 1000)
        }
    }

    private fun sample(): String {
        if (!AirportService.active) return "↓ 0K  ↑ 0K"
        return "↓ " + fmt(AirportService.downSpeed) + "  ↑ " + fmt(AirportService.upSpeed)
    }

    private fun fmt(kb: Double): String = when {
        kb >= 1024 -> String.format(Locale.ROOT, "%.1fM", kb / 1024)
        kb >= 100 -> String.format(Locale.ROOT, "%.0fK", kb)
        kb >= 1 -> String.format(Locale.ROOT, "%.0fK", kb)
        else -> "0K"
    }

    /** 松手后自动吸附到左右边缘，纵向夹在屏幕内 */
    private fun snap(c: Context, m: WindowManager, v: View, p: WindowManager.LayoutParams) {
        val dm = c.resources.displayMetrics
        val w = if (v.width > 0) v.width else dp(c, 96f)
        val h = if (v.height > 0) v.height else dp(c, 24f)
        val gap = dp(c, 6f)
        val cx = p.x + w / 2
        p.x = if (cx < dm.widthPixels / 2) gap else (dm.widthPixels - w - gap).coerceAtLeast(gap)
        p.y = p.y.coerceIn(dp(c, 4f), (dm.heightPixels - h - dp(c, 4f)).coerceAtLeast(dp(c, 4f)))
        try {
            m.updateViewLayout(v, p)
        } catch (ignored: Throwable) {
        }
        Prefs.setFloatPos(c, p.x, p.y)
    }

    /** 点一下悬浮条回到 App */
    private fun openApp(c: Context) {
        try {
            val i = Intent(c, MainActivity::class.java)
            i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED)
            c.startActivity(i)
        } catch (ignored: Throwable) {
        }
    }

    private fun dp(c: Context, v: Float): Int = (v * c.resources.displayMetrics.density + 0.5f).toInt()
}
