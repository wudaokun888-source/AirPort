package com.airport.client

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.view.MotionEvent
import android.view.View
import android.view.animation.DecelerateInterpolator

/** 仿 iOS 系统开关：51x31dp 圆角轨道 + 白色圆钮 */
class IosSwitch(c: Context) : View(c) {

    var checked: Boolean = false
        set(v) {
            field = v
            t = if (v) 1f else 0f
            invalidate()
        }

    var onToggle: ((Boolean) -> Unit)? = null

    private var t = 0f
    private val track = Paint(Paint.ANTI_ALIAS_FLAG)
    private val knob = Paint(Paint.ANTI_ALIAS_FLAG)
    private val shadow = Paint(Paint.ANTI_ALIAS_FLAG)
    private val onColor = 0xFF34C759.toInt()
    private val offColor = 0xFFE4E4E9.toInt()

    init {
        knob.color = Color.WHITE
        shadow.color = 0x2E000000
        isClickable = true
    }

    private fun dp(v: Int) = (v * resources.displayMetrics.density + 0.5f).toInt()

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        setMeasuredDimension(dp(51), dp(31))
    }

    override fun onDraw(canvas: Canvas) {
        val h = height.toFloat()
        val w = width.toFloat()
        val r = h / 2f
        track.color = blend(offColor, onColor, t)
        canvas.drawRoundRect(RectF(0f, 0f, w, h), r, r, track)

        val pad = dp(2).toFloat()
        val d = h - pad * 2
        val x = pad + (w - pad * 2 - d) * t
        canvas.drawCircle(x + d / 2, h / 2 + dp(1).toFloat(), d / 2 + dp(1).toFloat(), shadow)
        canvas.drawCircle(x + d / 2, h / 2, d / 2, knob)
    }

    private fun blend(a: Int, b: Int, f: Float): Int {
        val ar = (a shr 16) and 0xFF
        val ag = (a shr 8) and 0xFF
        val ab = a and 0xFF
        val br = (b shr 16) and 0xFF
        val bg = (b shr 8) and 0xFF
        val bb = b and 0xFF
        return Color.rgb(
            (ar + (br - ar) * f).toInt(),
            (ag + (bg - ag) * f).toInt(),
            (ab + (bb - ab) * f).toInt()
        )
    }

    private fun animateTo(v: Boolean) {
        val from = t
        val to = if (v) 1f else 0f
        ValueAnimator.ofFloat(from, to).apply {
            duration = 170
            interpolator = DecelerateInterpolator()
            addUpdateListener {
                t = it.animatedValue as Float
                invalidate()
            }
            start()
        }
        checked = v
    }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.action) {
            MotionEvent.ACTION_DOWN -> return true
            MotionEvent.ACTION_UP -> {
                if (e.x >= 0 && e.x <= width && e.y >= 0 && e.y <= height) {
                    animateTo(!checked)
                    onToggle?.invoke(checked)
                }
                performClick()
                return true
            }
        }
        return super.onTouchEvent(e)
    }

    override fun performClick(): Boolean {
        super.performClick()
        return true
    }
}
