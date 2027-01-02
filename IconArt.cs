using System;
using System.Drawing;
using System.Drawing.Drawing2D;

// AirPort 标志绘制（2027-01 重做）
// 设计口径按 Apple 图标规范：
//   · 满幅超椭圆（squircle，n≈4.8），不是普通的四段圆角矩形
//   · 斜向双色渐变底，顶部一层极淡受光，外圈 1px 内白边
//   · 单一白色符号：一个节点圆点 + 三道同心的加速弧，居中留白约 30%
//   · 小尺寸（≤36px）自动简化成「点 + 两道更粗的弧」，16px 下也不糊
// Windows 的 exe 图标、窗口左上角标志、托盘、安卓桌面图标共用这一套绘制代码
static class IconArt
{
    // 底色：左上亮蓝 → 右下深靛蓝（和界面里的主按钮同色系）
    public static readonly Color BlueTop = Color.FromArgb(58, 116, 255);
    public static readonly Color BlueBottom = Color.FromArgb(15, 52, 190);
    public static readonly Color Deep = Color.FromArgb(24, 52, 128);   // 浅色界面里的单色标志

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

    /// <summary>在给定的正方形里画整枚图标（超椭圆渐变底 + 白色节点波束）。</summary>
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
            // 1) 斜向渐变底
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new RectangleF(x - s * 0.2f, y - s * 0.2f, s * 1.4f, s * 1.4f), BlueTop, BlueBottom, 55f))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Colors = new Color[] { Color.FromArgb(96, 160, 255), BlueTop, BlueBottom };
                cb.Positions = new float[] { 0f, 0.42f, 1f };
                bg.InterpolationColors = cb;
                g.FillPath(bg, p);
            }
            // 2) 顶部极淡受光（苹果图标那种“有一点光”的立体感，但不要玻璃高光）
            using (LinearGradientBrush sheen = new LinearGradientBrush(
                new RectangleF(x, y - s * 0.1f, s, s * 1.1f),
                Color.FromArgb(52, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillPath(sheen, p);
            // 3) 边缘一道极细内白边，深色桌面上也能看出轮廓
            using (Pen rim = new Pen(Color.FromArgb(34, 255, 255, 255), Math.Max(1f, s * 0.008f)))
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

    // 节点波束：左下一点 + 三道同心加速弧（开口朝左下、弧向右上扩散）
    static void Glyph(Graphics g, float x, float y, float s, Color color)
    {
        float px = x + s * 0.296f, py = y + s * 0.700f;   // 节点圆点圆心
        bool tiny = s < 36f;                              // 小尺寸简化，避免三道弧糊成一团

        float dotR = s * (tiny ? 0.104f : 0.080f);
        using (SolidBrush b = new SolidBrush(color))
            g.FillEllipse(b, px - dotR, py - dotR, dotR * 2f, dotR * 2f);

        float[] radii = tiny ? new float[] { 0.250f, 0.470f } : new float[] { 0.195f, 0.320f, 0.445f };
        float[] widths = tiny ? new float[] { 0.072f, 0.092f } : new float[] { 0.037f, 0.048f, 0.059f };
        float startA = -15f;       // 下端略低于水平
        float sweepA = tiny ? 100f : 95f;

        for (int i = 0; i < radii.Length; i++)
        {
            float rr = s * radii[i];
            float w = Math.Max(tiny ? 1.8f : 1f, s * widths[i]);
            using (Pen pen = new Pen(color, w))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, px - rr, py - rr, rr * 2f, rr * 2f, startA, sweepA);
            }
        }
    }
}
