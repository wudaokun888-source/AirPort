using System;
using System.Drawing;
using System.Drawing.Drawing2D;

// AirPort 标志绘制：白色底 + 单色纸飞机，参考 GitHub iPhone 版图标那种干净风格
// Windows 的 exe 图标、窗口左上角标志、安卓桌面图标共用这一套绘制代码，保证三处完全一致
static class IconArt
{
    public static readonly Color Bg = Color.FromArgb(255, 255, 255);
    public static readonly Color Deep = Color.FromArgb(31, 35, 40);     // 主色：近黑
    public static readonly Color Mid = Color.FromArgb(87, 96, 106);     // 折翼：深灰

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = rad * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>在给定的正方形里画整枚图标（白色圆角底 + 纸飞机）。</summary>
    public static void Draw(Graphics g, RectangleF box)
    {
        float s = Math.Min(box.Width, box.Height);
        float x = box.X + (box.Width - s) / 2f, y = box.Y + (box.Height - s) / 2f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        RectangleF r = new RectangleF(x + s * 0.02f, y + s * 0.02f, s * 0.96f, s * 0.96f);
        using (GraphicsPath p = Round(r, s * 0.235f))
        using (SolidBrush bg = new SolidBrush(Bg))
            g.FillPath(bg, p);

        // 极淡描边，浅色桌面背景上也能看出图标边界
        using (GraphicsPath p = Round(r, s * 0.235f))
        using (Pen pen = new Pen(Color.FromArgb(22, 0, 0, 0), Math.Max(1f, s * 0.010f)))
            g.DrawPath(pen, p);

        Glyph(g, x, y, s);
    }

    /// <summary>只画图形部分（不带白底），用于浅色界面里的小标志。</summary>
    public static void DrawGlyph(Graphics g, RectangleF box)
    {
        float s = Math.Min(box.Width, box.Height);
        float x = box.X + (box.Width - s) / 2f, y = box.Y + (box.Height - s) / 2f;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        Glyph(g, x, y, s);
    }

    // 纸飞机：主翼深色 + 折翼深灰，带一条白色折痕
    static void Glyph(Graphics g, float x, float y, float s)
    {
        PointF a = new PointF(x + s * 0.235f, y + s * 0.565f);  // 机尾
        PointF b = new PointF(x + s * 0.775f, y + s * 0.245f);  // 机头
        PointF c = new PointF(x + s * 0.545f, y + s * 0.775f);  // 机腹
        PointF d = new PointF(x + s * 0.475f, y + s * 0.565f);  // 折点

        using (SolidBrush deep = new SolidBrush(Deep))
            g.FillPolygon(deep, new PointF[] { a, b, c });
        using (SolidBrush mid = new SolidBrush(Mid))
            g.FillPolygon(mid, new PointF[] { d, b, c });

        using (Pen pen = new Pen(Color.White, Math.Max(1f, s * 0.016f)))
            g.DrawLine(pen, a, c);
    }
}
