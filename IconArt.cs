using System;
using System.Drawing;
using System.Drawing.Drawing2D;

// AirPort 标志绘制（2027-01 重做 · 深空墨蓝 + 非对称加速弧）
// 设计口径按 Apple 图标规范：
//   · 满幅超椭圆（squircle，n≈4.8），不是普通的四段圆角矩形
//   · 深空墨蓝斜向三段渐变底，外圈一道极细内白边（不加受光，保持平）
//   · 单一白色符号：一颗节点圆点 + 两条不等长的弧——内弧短且半透明、外弧长且实白，
//     读作「一次脉冲向外扩散」，刻意避开等距同心弧那种 Wi-Fi 观感
//   · 布局按符号包围盒自动几何居中；小尺寸自动降级：<36px 双弧加粗，<24px 只留「点 + 一段弧」
// Windows 的 exe 图标、窗口左上角标志、托盘、安卓桌面图标共用这一套绘制代码
static class IconArt
{
    // 深空墨蓝三段（左上略亮 → 右下近黑）
    static readonly Color Sky0 = Color.FromArgb(52, 72, 140);
    static readonly Color Sky1 = Color.FromArgb(34, 48, 100);
    static readonly Color Sky2 = Color.FromArgb(6, 8, 16);
    public static readonly Color Deep = Color.FromArgb(28, 42, 96);   // 浅色界面里的单色标志

    /// <summary>超椭圆：iOS 图标轮廓，比普通圆角矩形更「鼓」一点</summary>
    public static GraphicsPath Squircle(RectangleF r)
    {
        GraphicsPath p = new GraphicsPath();
        int steps = 288;
        float a = r.Width / 2f, b = r.Height / 2f;
        float cx = r.X + a, cy = r.Y + b;
        double n = 4.8;                       // 4.8 接近 iOS 图标实测轮廓
        PointF[] pts = new PointF[steps];
        for (int i = 0; i < steps; i++)
        {
            double t = Math.PI * 2 * i / steps;
            double ct = Math.Cos(t), st = Math.Sin(t);
            float x = cx + a * (float)(Math.Sign(ct) * Math.Pow(Math.Abs(ct), 2.0 / n));
            float y = cy + b * (float)(Math.Sign(st) * Math.Pow(Math.Abs(st), 2.0 / n));
            pts[i] = new PointF(x, y);
        }
        p.AddPolygon(pts);
        p.CloseFigure();
        return p;
    }

    /// <summary>在给定的正方形里画整枚图标（深空底 + 白色节点脉冲）。</summary>
    public static void Draw(Graphics g, RectangleF box)
    {
        float s = Math.Min(box.Width, box.Height);
        float x = box.X + (box.Width - s) / 2f, y = box.Y + (box.Height - s) / 2f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        RectangleF r = new RectangleF(x, y, s, s);
        using (GraphicsPath p = Squircle(r))
        {
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new RectangleF(x - s * 0.25f, y - s * 0.25f, s * 1.5f, s * 1.5f), Sky0, Sky2, 58f))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Colors = new Color[] { Sky0, Sky1, Sky2 };
                cb.Positions = new float[] { 0f, 0.46f, 1f };
                bg.InterpolationColors = cb;
                g.FillPath(bg, p);
            }
            // 边缘一道极细内白边，深色桌面上也能看出轮廓
            using (Pen rim = new Pen(Color.FromArgb(20, 255, 255, 255), Math.Max(1f, s * 0.006f)))
                g.DrawPath(rim, p);
        }

        Glyph(g, x, y, s, Color.White);
    }

    /// <summary>只画图形部分（不带底），用于浅色界面里的小标志。</summary>
    public static void DrawGlyph(Graphics g, RectangleF box)
    {
        DrawGlyph(g, box, Deep);
    }

    /// <summary>指定颜色的图形：透明底的前景层（安卓自适应图标）用白色。</summary>
    public static void DrawGlyph(Graphics g, RectangleF box, Color color)
    {
        float s = Math.Min(box.Width, box.Height);
        float x = box.X + (box.Width - s) / 2f, y = box.Y + (box.Height - s) / 2f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Glyph(g, x, y, s, color);
    }

    // 节点脉冲：左下一点 + 短内弧（半透明）+ 长外弧（实白），非等距同心
    static void Glyph(Graphics g, float x, float y, float s, Color color)
    {
        bool micro = s < 24f;
        bool tiny = s < 36f;

        float dotR;
        float[] radii, widths, starts, sweeps, alphas;

        if (micro)
        {
            dotR = 0.095f;
            radii = new float[] { 0.360f }; widths = new float[] { 0.130f };
            starts = new float[] { -34f }; sweeps = new float[] { 80f };
            alphas = new float[] { 1f };
        }
        else if (tiny)
        {
            dotR = 0.100f;
            radii = new float[] { 0.430f, 0.240f }; widths = new float[] { 0.098f, 0.078f };
            starts = new float[] { -30f, -44f }; sweeps = new float[] { 106f, 56f };
            alphas = new float[] { 1f, 1f };
        }
        else
        {
            dotR = 0.076f;
            radii = new float[] { 0.435f, 0.235f }; widths = new float[] { 0.062f, 0.046f };
            starts = new float[] { -30f, -46f }; sweeps = new float[] { 112f, 52f };
            alphas = new float[] { 1f, 0.66f };
        }

        // 按包围盒（含线宽与圆头）把整个符号几何居中
        float minX = -dotR * s, maxX = dotR * s, minY = -dotR * s, maxY = dotR * s;
        for (int i = 0; i < radii.Length; i++)
        {
            float rr = s * radii[i], hw = s * widths[i] * 0.5f;
            for (int k = 0; k <= 48; k++)
            {
                double a = (starts[i] + sweeps[i] * k / 48.0) * Math.PI / 180.0;
                float ax = (float)(rr * Math.Cos(a)), ay = (float)(rr * Math.Sin(a));
                if (ax - hw < minX) minX = ax - hw;
                if (ax + hw > maxX) maxX = ax + hw;
                if (ay - hw < minY) minY = ay - hw;
                if (ay + hw > maxY) maxY = ay + hw;
            }
        }
        float bcx = (minX + maxX) / 2f, bcy = (minY + maxY) / 2f;
        float px = x + s / 2f - bcx, py = y + s / 2f - bcy;

        using (SolidBrush b = new SolidBrush(color))
            g.FillEllipse(b, px - dotR * s, py - dotR * s, dotR * s * 2f, dotR * s * 2f);

        for (int i = 0; i < radii.Length; i++)
        {
            float rr = s * radii[i];
            int alpha = (int)Math.Round(color.A * alphas[i]);
            using (Pen pen = new Pen(Color.FromArgb(alpha, color.R, color.G, color.B),
                Math.Max(tiny ? 1.8f : 1f, s * widths[i])))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, px - rr, py - rr, rr * 2f, rr * 2f, starts[i], sweeps[i]);
            }
        }
    }
}
