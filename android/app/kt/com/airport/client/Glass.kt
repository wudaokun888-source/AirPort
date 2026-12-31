package com.airport.client

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.drawable.Drawable
import android.graphics.drawable.StateListDrawable
import android.os.Build
import android.view.View

/**
 * Liquid Glass（对应 iOS 27 的同名材质）。
 *
 * 一块玻璃 = 底景雾化 + 体积渐变 + 左上镜面高光 + 上亮下暗的边缘 + 底部内阴影。
 * 少任何一层都会退化成"半透明灰膜"，所以统一走 PanelDrawable，页面里不要再手搓半透明色块。
 */
object Glass {

    /** 与 Theme.dark 同步，决定这套材质走深色还是浅色配方 */
    @Volatile
    var dark = true

    /** 透明度档位 0..4（设置里的滑杆），2 为标准 */
    @Volatile
    var level = 2

    /** 体积/高光层的 alpha 系数；rim 与内阴影不随档位变，那是厚度 */
    val alphaK: Float
        get() = when (level) {
            0 -> 0.55f
            1 -> 0.78f
            2 -> 1.00f
            3 -> 1.35f
            else -> 1.85f
        }

    fun levelLabel(v: Int) = when (v) {
        0 -> "极致通透"
        1 -> "通透"
        2 -> "标准"
        3 -> "着色"
        else -> "完全不透"
    }

    fun a(base: Int, alpha: Float): Int {
        val x = (alpha * 255f).toInt().coerceIn(0, 255)
        return (x shl 24) or (base and 0x00FFFFFF)
    }

    fun mix(c1: Int, c2: Int, t: Float): Int {
        val r = ((c1 shr 16 and 0xFF) * (1 - t) + (c2 shr 16 and 0xFF) * t).toInt()
        val g = ((c1 shr 8 and 0xFF) * (1 - t) + (c2 shr 8 and 0xFF) * t).toInt()
        val b = ((c1 and 0xFF) * (1 - t) + (c2 and 0xFF) * t).toInt()
        return (0xFF shl 24) or (r shl 16) or (g shl 8) or b
    }

    /** 连续曲率圆角：半径足够大时自动变真圆弧（胶囊），否则用三次贝塞尔收角 */
    fun shape(rect: RectF, r0: Float): Path {
        val r = Math.min(r0, Math.min(rect.width(), rect.height()) / 2f)
        val p = Path()
        if (r <= 0.01f) {
            p.addRect(rect, Path.Direction.CW)
            return p
        }
        // 半径≈高的一半 → 胶囊，两端必须是真半圆
        val capsule = Math.abs(r - rect.height() / 2f) < 0.75f
        if (capsule) {
            p.addRoundRect(rect, r, r, Path.Direction.CW)
            return p
        }
        val c = r * 0.5f      // 连续曲率的控制点，比 addRoundRect 更接近苹果的"平顺角"
        val l = rect.left
        val t = rect.top
        val rr = rect.right
        val b = rect.bottom
        p.moveTo(l + r, t)
        p.lineTo(rr - r, t)
        p.cubicTo(rr - c, t, rr, t + c, rr, t + r)
        p.lineTo(rr, b - r)
        p.cubicTo(rr, b - c, rr - c, b, rr - r, b)
        p.lineTo(l + r, b)
        p.cubicTo(l + c, b, l, b - c, l, b - r)
        p.lineTo(l, t + r)
        p.cubicTo(l, t + c, l + c, t, l + r, t)
        p.close()
        return p
    }
}

/**
 * 玻璃面板。kind：
 * 0 玻璃面（卡片、面板） 1 内嵌灰底（输入框、空槽） 2 彩色实心（主按钮、语义色） 3 纯透明
 */
class PanelDrawable(
    private val tint: Int,
    private val kind: Int,
    radiusPx: Float,
    private val strokeColor: Int = 0,
    private val strokePx: Float = 0f
) : Drawable() {

    private val density = 1f
    var radius: Float = radiusPx
        private set

    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val rim = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val spec = Paint(Paint.ANTI_ALIAS_FLAG)
    private val shade = Paint(Paint.ANTI_ALIAS_FLAG)
    private val solid = Paint(Paint.ANTI_ALIAS_FLAG)
    private val rect = RectF()
    private val path = Path()

    fun radiusPx(v: Float) { radius = v; invalidateSelf() }

    override fun onBoundsChange(bounds: android.graphics.Rect) { super.onBoundsChange(bounds); invalidateSelf() }

    override fun getOutline(outline: android.graphics.Outline) {
        val r = radiusOf(rectOf())
        outline.setRoundRect(bounds, r)
    }

    private fun rectOf(): RectF {
        val half = strokePx / 2f
        rect.set(bounds.left + half, bounds.top + half, bounds.right - half, bounds.bottom - half)
        return rect
    }

    private fun radiusOf(r: RectF): Float = Math.min(radius, Math.min(r.width(), r.height()) / 2f)

    override fun draw(canvas: Canvas) {
        val r = rectOf()
        if (r.width() <= 0f || r.height() <= 0f) return
        val rad = radiusOf(r)
        path.reset()
        path.set(Glass.shape(r, rad))

        val dark = Glass.dark
        val k = Glass.alphaK
        val h = r.height()
        val w = r.width()

        when (kind) {
            3 -> return

            1 -> {   // 内嵌：比周围暗，顶边压一点暗影，看起来是"挖进去"的
                val base = if (dark) 0xFF2C2C2E.toInt() else 0xFFEDEDF2.toInt()
                fill.shader = LinearGradient(
                    0f, r.top, 0f, r.bottom,
                    Glass.a(base, if (dark) 0.72f else 0.82f),
                    Glass.a(base, if (dark) 0.55f else 0.68f), Shader.TileMode.CLAMP
                )
                canvas.drawPath(path, fill)
                rim.strokeWidth = strokePx.coerceAtLeast(1f)
                rim.shader = LinearGradient(
                    0f, r.top, 0f, r.bottom,
                    Glass.a(Color.BLACK, if (dark) 0.20f else 0.07f),
                    Glass.a(Color.WHITE, if (dark) 0.06f else 0.55f), Shader.TileMode.CLAMP
                )
                canvas.drawPath(path, rim)
                // 顶部内阴影，强调凹陷
                shade.shader = LinearGradient(
                    0f, r.top, 0f, r.top + h * 0.16f,
                    Glass.a(Color.BLACK, if (dark) 0.22f else 0.06f), Color.TRANSPARENT, Shader.TileMode.CLAMP
                )
                canvas.save(); canvas.clipPath(path)
                canvas.drawRect(r.left, r.top, r.right, r.top + h * 0.16f, shade)
                canvas.restore()
                return
            }

            2 -> {   // 彩色：本色打底，顶部加一层白，底部压一点暗，跟玻璃同一套光照
                fill.shader = LinearGradient(
                    0f, r.top, 0f, r.bottom,
                    Glass.a(tint, 0.98f),
                    Glass.a(Glass.mix(tint, 0xFF000000.toInt(), 0.16f), 0.96f), Shader.TileMode.CLAMP
                )
                canvas.drawPath(path, fill)
                spec.shader = LinearGradient(
                    0f, r.top, 0f, r.bottom,
                    Glass.a(Color.WHITE, 0.20f * Math.min(1f, k)), Color.TRANSPARENT, Shader.TileMode.CLAMP
                )
                canvas.save(); canvas.clipPath(path)
                canvas.drawRect(r, spec)
                canvas.restore()
            }

            else -> {   // 玻璃面
                val topA = if (dark) 0.24f else 0.80f
                val botA = if (dark) 0.08f else 0.64f
                val top = if (dark) Color.WHITE else 0xFFF7FBFF.toInt()
                val bot = if (dark) Color.WHITE else 0xFFEEF3FB.toInt()
                if (tint != Color.TRANSPARENT) {
                    val tt = if (dark) Glass.mix(tint, Color.WHITE, 0.06f) else tint
                    fill.shader = LinearGradient(
                        0f, r.top, 0f, r.bottom,
                        Glass.a(tt, Math.min(1f, topA * k + 0.10f)),
                        Glass.a(tt, Math.min(1f, botA * k)), Shader.TileMode.CLAMP
                    )
                } else {
                    fill.shader = LinearGradient(
                        0f, r.top, 0f, r.bottom,
                        Glass.a(top, Math.min(1f, topA * k)),
                        Glass.a(bot, Math.min(1f, botA * k)), Shader.TileMode.CLAMP
                    )
                }
                canvas.drawPath(path, fill)
            }
        }

        // 镜面高光：左上受光，椭圆（用纵向压扁的径向渐变模拟），是"玻璃感"的关键
        canvas.save()
        canvas.clipPath(path)
        val cx = r.left + w * 0.20f
        val cy = r.top + h * 0.02f
        val rrad = w * 0.62f
        spec.shader = RadialGradient(
            cx, cy, rrad,
            intArrayOf(
                Glass.a(Color.WHITE, (if (dark) 0.20f else 0.34f) * Math.min(1f, k)),
                Glass.a(Color.WHITE, (if (dark) 0.05f else 0.10f) * Math.min(1f, k)),
                Color.TRANSPARENT
            ),
            floatArrayOf(0f, 0.42f, 1f),
            Shader.TileMode.CLAMP
        )
        canvas.save()
        canvas.scale(1f, 0.55f, cx, cy)
        canvas.drawCircle(cx, cy, rrad, spec)
        canvas.restore()

        // 底部内阴影：玻璃压在内容上的暗边
        val sh = Math.max(h * 0.10f, 3f)
        shade.shader = LinearGradient(
            0f, r.bottom - sh, 0f, r.bottom,
            Color.TRANSPARENT, Glass.a(Color.BLACK, if (dark) 0.18f else 0.09f), Shader.TileMode.CLAMP
        )
        canvas.drawRect(r.left, r.bottom - sh, r.right, r.bottom, shade)
        canvas.restore()

        // 边缘 rim：上亮下暗，做出厚度
        rim.strokeWidth = Math.max(1f, strokePx)
        rim.shader = LinearGradient(
            0f, r.top, 0f, r.bottom,
            intArrayOf(
                Glass.a(Color.WHITE, if (dark) 0.55f else 0.95f),
                Glass.a(Color.WHITE, if (dark) 0.14f else 0.45f),
                Glass.a(Color.BLACK, if (dark) 0.22f else 0.07f)
            ),
            floatArrayOf(0f, 0.45f, 1f),
            Shader.TileMode.CLAMP
        )
        canvas.drawPath(path, rim)

        // 调用方额外指定的描边色（比如错误态红框、分隔用的发丝线）
        if (strokeColor != 0 && strokePx > 0f) {
            rim.shader = null
            rim.color = strokeColor
            rim.strokeWidth = strokePx
            canvas.drawPath(path, rim)
        }
    }

    override fun setAlpha(alpha: Int) {}
    override fun setColorFilter(cf: android.graphics.ColorFilter?) {}
    @Deprecated("Deprecated in Java")
    override fun getOpacity(): Int = android.graphics.PixelFormat.TRANSLUCENT
}

/**
 * 全屏底景：一层底色 + 几团彩色光斑，整体再雾化。
 * 玻璃没有可折射的东西就是一块灰膜，所以这层必须存在。
 */
class GlassBackdrop(ctx: Context) : View(ctx) {

    private val base = Paint(Paint.ANTI_ALIAS_FLAG)
    private val blob = Paint(Paint.ANTI_ALIAS_FLAG)
    private val vig = Paint(Paint.ANTI_ALIAS_FLAG)

    init {
        setWillNotDraw(false)
    }

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        if (w <= 0f || h <= 0f) return
        val dark = Glass.dark
        base.color = if (dark) 0xFF08080C.toInt() else 0xFFF4F6FB.toInt()
        canvas.drawRect(0f, 0f, w, h, base)

        fun spot(fx: Float, fy: Float, fr: Float, color: Int, a: Float) {
            blob.shader = RadialGradient(
                w * fx, h * fy, Math.max(w, h) * fr, color, Color.TRANSPARENT, Shader.TileMode.CLAMP
            )
            blob.alpha = (a * 255).toInt().coerceIn(0, 255)
            canvas.drawCircle(w * fx, h * fy, Math.max(w, h) * fr, blob)
        }

        if (dark) {
            spot(0.10f, 0.06f, 0.62f, 0xFF0A84FF.toInt(), 0.55f)   // 蓝
            spot(0.92f, 0.16f, 0.50f, 0xFF5E5CE6.toInt(), 0.50f)   // 紫
            spot(0.18f, 0.96f, 0.55f, 0xFF30D158.toInt(), 0.22f)   // 青绿
            spot(0.86f, 0.88f, 0.46f, 0xFFFF9F0A.toInt(), 0.22f)   // 暖橙
            spot(0.50f, 0.52f, 0.70f, 0xFF1B1B2A.toInt(), 0.55f)   // 中心压暗
        } else {
            spot(0.08f, 0.04f, 0.60f, 0xFFCFE3FF.toInt(), 0.85f)
            spot(0.94f, 0.10f, 0.52f, 0xFFE3D9FF.toInt(), 0.75f)
            spot(0.16f, 0.94f, 0.55f, 0xFFD6F5E3.toInt(), 0.55f)
            spot(0.90f, 0.90f, 0.48f, 0xFFFFE2CC.toInt(), 0.50f)
        }

        // 四周压暗一点，让玻璃有"浮起来"的参照
        vig.shader = RadialGradient(
            w * 0.5f, h * 0.42f, Math.max(w, h) * 0.85f,
            Color.TRANSPARENT, Glass.a(Color.BLACK, if (dark) 0.35f else 0.10f), Shader.TileMode.CLAMP
        )
        canvas.drawRect(0f, 0f, w, h, vig)

        // Android 12 起直接用 GPU 模糊这层，得到 iOS 那种雾化底景
        if (Build.VERSION.SDK_INT >= 31 && !blurred) {
            try {
                val d = resources.displayMetrics.density
                setRenderEffect(android.graphics.RenderEffect.createBlurEffect(48f * d, 48f * d, Shader.TileMode.CLAMP))
                blurred = true
            } catch (e: Throwable) {
            }
        }
    }

    private var blurred = false

    fun refresh() { invalidate() }
}

/** 交给页面用的工厂：拿到的都是玻璃材质，颜色语义照旧 */
object GlassFactory {

    fun panel(ctx: Context, tint: Int, kind: Int, radiusDp: Float): Drawable {
        val d = PanelDrawable(tint, kind, radiusDp * ctx.resources.displayMetrics.density, 0, 0f)
        return d
    }

    /** 带按下态：压下去亮一点、体积感更足（等同于原生玻璃被指腹压住） */
    fun pressable(panel: Drawable): Drawable {
        val d = StateListDrawable()
        val pressed = (panel as? PanelDrawable)?.let {
            PanelDrawable(Color.WHITE, 0, it.radius)
        }
        if (pressed != null) {
            pressed.radiusPx(panel.radius)
            d.addState(intArrayOf(android.R.attr.state_pressed), pressed)
        }
        d.addState(intArrayOf(), panel)
        return d
    }
}
