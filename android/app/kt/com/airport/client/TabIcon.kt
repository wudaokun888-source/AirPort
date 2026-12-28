package com.airport.client

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.view.View
import kotlin.math.cos
import kotlin.math.sin

/**
 * 底部 tab 的矢量图标，按 iOS 的做法用描边绘制：
 * 0 概览（速度表）· 1 节点（列表）· 2 获取（下载）· 3 设置（齿轮）
 */
class TabIcon(ctx: Context, private val kind: Int) : View(ctx) {

    var tint: Int = 0xFF8A8A8E.toInt()
        set(v) {
            field = v
            invalidate()
        }

    /** 选中态：线更粗一点，配合主色，视觉重量接近 iOS 的实心图标 */
    var emphasized = false
        set(v) {
            field = v
            invalidate()
        }

    /** 未读红点：作者在客服里回了新消息 */
    var badge = false
        set(v) {
            field = v
            invalidate()
        }

    private val p = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }

    override fun onDraw(canvas: Canvas) {
        val d = resources.displayMetrics.density
        val w = width.toFloat()
        val h = height.toFloat()
        if (w <= 0f || h <= 0f) return
        val cx = w / 2f
        val cy = h / 2f
        val r = Math.min(w, h) / 2f - 3f * d

        p.color = tint
        p.strokeWidth = (if (emphasized) 2.1f else 1.7f) * d
        p.style = Paint.Style.STROKE

        when (kind) {
            0 -> {
                // 速度表：开口圆弧 + 指针 + 中心点
                val rect = RectF(cx - r, cy - r, cx + r, cy + r)
                canvas.drawArc(rect, 150f, 240f, false, p)
                canvas.drawLine(cx, cy, cx + r * 0.52f, cy - r * 0.52f, p)
                p.style = Paint.Style.FILL
                canvas.drawCircle(cx, cy, 1.7f * d, p)
                p.style = Paint.Style.STROKE
            }

            1 -> {
                // 列表：三行「小点 + 横线」
                val gap = r * 0.78f
                var y = cy - gap
                repeat(3) {
                    p.style = Paint.Style.FILL
                    canvas.drawCircle(cx - r * 0.72f, y, 1.5f * d, p)
                    p.style = Paint.Style.STROKE
                    canvas.drawLine(cx - r * 0.34f, y, cx + r * 0.86f, y, p)
                    y += gap
                }
            }

            2 -> {
                // 下载：向下箭头 + 底部托线
                canvas.drawLine(cx, cy - r * 0.9f, cx, cy + r * 0.24f, p)
                canvas.drawLine(cx - r * 0.5f, cy - r * 0.2f, cx, cy + r * 0.3f, p)
                canvas.drawLine(cx + r * 0.5f, cy - r * 0.2f, cx, cy + r * 0.3f, p)
                canvas.drawLine(cx - r * 0.82f, cy + r * 0.8f, cx + r * 0.82f, cy + r * 0.8f, p)
            }

            else -> {
                // 齿轮：外圈 + 内圈 + 八根齿
                canvas.drawCircle(cx, cy, r * 0.56f, p)
                canvas.drawCircle(cx, cy, r * 0.2f, p)
                for (i in 0 until 8) {
                    val a = Math.toRadians(i * 45.0)
                    val c = cos(a).toFloat()
                    val sn = sin(a).toFloat()
                    canvas.drawLine(
                        cx + c * r * 0.63f, cy + sn * r * 0.63f,
                        cx + c * r * 0.92f, cy + sn * r * 0.92f, p
                    )
                }
            }
        }

        if (badge) {
            p.style = Paint.Style.FILL
            p.color = 0xFFE5484D.toInt()
            canvas.drawCircle(w * 0.80f, h * 0.20f, 3.1f * d, p)
        }
    }
}
