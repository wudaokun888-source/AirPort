package com.airport.client

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.view.MotionEvent
import android.view.VelocityTracker
import android.view.View
import android.view.animation.DecelerateInterpolator
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * 仿 iOS 闹钟的滚轮选择器：5 行可见，中间一行高亮并带上下分隔线，
 * 上下两端渐隐，拖动松手后吸附到整格，带惯性滑动。
 */
class WheelPicker(c: Context) : View(c) {

    var min = 0
    var max = 100
    var value = 0
        private set

    /** 值变化回调（只在吸附到整格时触发） */
    var onValue: ((Int) -> Unit)? = null

    /** 文字颜色 */
    var textColor: Int = 0xFFFFFFFF.toInt()
        set(v) { field = v; invalidate() }

    /** 选中行上下分隔线颜色 */
    var lineColor: Int = 0x33FFFFFF.toInt()
        set(v) { field = v; line.color = v; invalidate() }

    private val itemH = dp(38)
    private val visibleRows = 5
    private var indexF = 0f          // 当前滚动位置（浮点索引）
    private var lastY = 0f
    private var dragging = false
    private var vTracker: VelocityTracker? = null
    private var anim: ValueAnimator? = null

    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val line = Paint(Paint.ANTI_ALIAS_FLAG)

    init {
        isClickable = true
        line.color = lineColor
        line.strokeWidth = dp(1).toFloat()
    }

    private fun dp(v: Int) = (v * resources.displayMetrics.density + 0.5f).toInt()
    private fun sp(v: Float) = v * resources.displayMetrics.scaledDensity

    fun setRange(lo: Int, hi: Int, v: Int) {
        min = lo
        max = max(lo, hi)
        value = v.coerceIn(min, max)
        indexF = (value - min).toFloat()
        invalidate()
    }

    fun setValue(v: Int) {
        val nv = v.coerceIn(min, max)
        if (nv == value) return
        value = nv
        animateTo((nv - min).toFloat())
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val w = if (MeasureSpec.getMode(widthMeasureSpec) == MeasureSpec.EXACTLY)
            MeasureSpec.getSize(widthMeasureSpec) else dp(110)
        setMeasuredDimension(w, itemH * visibleRows)
    }

    private fun clampIndex(v: Float): Float = v.coerceIn(-0.35f, (max - min) + 0.35f)

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        val cx = w / 2f
        val centerY = h / 2f

        // 中间选中行的上下分隔线
        val half = itemH / 2f
        canvas.drawLine(cx - w * 0.34f, centerY - half, cx + w * 0.34f, centerY - half, line)
        canvas.drawLine(cx - w * 0.34f, centerY + half, cx + w * 0.34f, centerY + half, line)

        val lo = indexF.roundToInt() - 3
        val hi = indexF.roundToInt() + 3
        for (i in lo..hi) {
            if (i < 0 || i > max - min) continue
            val d = i - indexF
            if (abs(d) > 2.6f) continue
            val y = centerY + d * itemH
            val a = (1f - abs(d) * 0.30f).coerceIn(0.06f, 1f)
            paint.color = textColor
            paint.alpha = (a * 255).toInt()
            paint.textAlign = Paint.Align.CENTER
            paint.isFakeBoldText = abs(d) < 0.5f
            paint.textSize = if (abs(d) < 0.5f) sp(22f) else sp(17f)
            val fm = paint.fontMetrics
            val baseY = y - (fm.ascent + fm.descent) / 2f
            canvas.drawText((min + i).toString(), cx, baseY, paint)
        }

    }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                stopAnim()
                lastY = e.y
                dragging = true
                vTracker?.recycle()
                vTracker = VelocityTracker.obtain()
                vTracker?.addMovement(e)
                parent?.requestDisallowInterceptTouchEvent(true)
                return true
            }
            MotionEvent.ACTION_MOVE -> {
                if (!dragging) return true
                val dy = e.y - lastY
                lastY = e.y
                indexF = clampIndex(indexF - dy / itemH)
                vTracker?.addMovement(e)
                invalidate()
                if (abs(indexF - (value - min)) > 0.5f) {
                    val nv = (min + indexF.roundToInt()).coerceIn(min, max)
                    if (nv != value) {
                        value = nv
                        onValue?.invoke(nv)
                    }
                }
                return true
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                dragging = false
                var extra = 0f
                vTracker?.let {
                    it.addMovement(e)
                    it.computeCurrentVelocity(1000)
                    val vy = it.yVelocity
                    if (abs(vy) > 420f) extra = (-vy / 1000f) * 1.6f
                    it.recycle()
                }
                vTracker = null
                val target = clampIndex(indexF + extra).roundToInt().toFloat()
                animateTo(target)
                return true
            }
        }
        return super.onTouchEvent(e)
    }

    private fun animateTo(target: Float) {
        stopAnim()
        val start = indexF
        if (abs(target - start) < 0.001f) {
            settle(target)
            return
        }
        val a = ValueAnimator.ofFloat(start, target)
        a.duration = 180
        a.interpolator = DecelerateInterpolator()
        a.addUpdateListener {
            indexF = it.animatedValue as Float
            invalidate()
        }
        a.addListener(object : android.animation.AnimatorListenerAdapter() {
            override fun onAnimationEnd(animation: android.animation.Animator) {
                settle(target)
            }
        })
        anim = a
        a.start()
    }

    private fun settle(target: Float) {
        indexF = target
        val nv = (min + target.roundToInt()).coerceIn(min, max)
        val changed = nv != value
        value = nv
        invalidate()
        if (changed) onValue?.invoke(nv)
    }

    private fun stopAnim() {
        anim?.cancel()
        anim = null
    }
}
