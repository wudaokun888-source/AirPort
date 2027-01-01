package com.airport.client

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.view.View

/**
 * 「获取免费节点」按钮。
 * 平时是蓝底白字；点下去开始获取后，整个按钮变成灰色空槽，按百分比从左往右灌满蓝色，
 * 文字同时变成「获取中 45%」——进度直接长在按钮背景框上，不再另占一条进度条。
 */
class FillButton(ctx: Context) : View(ctx) {

    private val bg = Paint(Paint.ANTI_ALIAS_FLAG)
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val stroke = Paint(Paint.ANTI_ALIAS_FLAG)
    private val txt = Paint(Paint.ANTI_ALIAS_FLAG)
    private val rect = RectF()
    private val path = Path()

    var label: String = "获取免费节点"
    var accent: Int = 0xFF007AFF.toInt()
    var emptyColor: Int = 0xFFE5E5EA.toInt()
    // iOS 胶囊：给到远超半高，drawRoundRect 会夹到半高，两端就是真半圆
    var radiusDp: Float = 99f
    var textSizeSp: Float = 17f

    private var busyFlag = false
    private var p = 0

    var busy: Boolean
        get() = busyFlag
        set(v) { busyFlag = v; invalidate() }

    var progress: Int
        get() = p
        set(v) {
            val n = if (v < 0) 0 else if (v > 100) 100 else v
            if (n != p) { p = n; invalidate() }
        }

    init {
        txt.textAlign = Paint.Align.CENTER
        txt.isFakeBoldText = true
        stroke.style = Paint.Style.STROKE
        stroke.strokeWidth = resources.displayMetrics.density
        setWillNotDraw(false)
    }

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        if (w <= 0f || h <= 0f) return
        val rad = radiusDp * resources.displayMetrics.density

        if (busyFlag) {
            // 空槽
            rect.set(0f, 0f, w, h)
            bg.color = emptyColor
            canvas.drawRoundRect(rect, rad, rad, bg)

            // 按百分比灌满
            val fw = w * p / 100f
            if (fw > 1f) {
                path.reset()
                path.addRoundRect(rect, rad, rad, Path.Direction.CW)
                canvas.save()
                canvas.clipPath(path)
                fill.color = accent
                canvas.drawRect(0f, 0f, fw, h, fill)
                canvas.restore()
            }

            rect.set(0.5f, 0.5f, w - 0.5f, h - 0.5f)
            stroke.color = 0x1F000000
            canvas.drawRoundRect(rect, rad, rad, stroke)
        } else {
            rect.set(0f, 0f, w, h)
            bg.color = if (isEnabled) accent else 0xFFD9DCE3.toInt()
            canvas.drawRoundRect(rect, rad, rad, bg)
        }

        val s = if (busyFlag) "获取中 $p%" else label
        txt.textSize = textSizeSp * resources.displayMetrics.scaledDensity
        val baseY = h / 2f - (txt.descent() + txt.ascent()) / 2f

        if (busyFlag) {
            // 已灌满的部分白字，没到的部分深灰字
            txt.color = 0xFF60646E.toInt()
            canvas.drawText(s, w / 2f, baseY, txt)
            val fw = w * p / 100f
            if (fw > 2f) {
                canvas.save()
                canvas.clipRect(0f, 0f, fw, h)
                txt.color = Color.WHITE
                canvas.drawText(s, w / 2f, baseY, txt)
                canvas.restore()
            }
        } else {
            txt.color = if (isEnabled) Color.WHITE else 0xFF9AA0AA.toInt()
            canvas.drawText(s, w / 2f, baseY, txt)
        }
    }
}
