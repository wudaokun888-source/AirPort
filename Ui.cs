using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;
using System.Windows.Forms;

namespace AirPort
{
    // ---------------- 主题与绘制工具（iOS 浅色系统风） ----------------
    static class Ui
    {
        public static readonly Color Bg = Color.FromArgb(242, 242, 247);      // systemGroupedBackground
        public static readonly Color CardBg = Color.White;
        public static readonly Color Line = Color.FromArgb(229, 229, 234);    // separator
        public static readonly Color Txt = Color.FromArgb(0, 0, 0);          // label（iOS 纯黑）
        public static readonly Color Sub = Color.FromArgb(142, 142, 147);
        public static readonly Color Sub2 = Color.FromArgb(174, 174, 178);
        public static readonly Color Accent = Color.FromArgb(0, 122, 255);    // systemBlue
        public static readonly Color Green = Color.FromArgb(52, 199, 89);
        public static readonly Color Orange = Color.FromArgb(255, 159, 10);
        public static readonly Color Red = Color.FromArgb(255, 59, 48);
        public static readonly Color Fill1 = Color.FromArgb(120, 120, 128);

        public static readonly string FontCN = "Segoe UI";   // 拉丁字母走 Segoe UI，中文由系统自动回退

        // ---------------- 窗口图标 ----------------
        // 会单独出现在任务栏的窗口（检查更新、下载进度、首次免责声明）如果不显式给图标，
        // 系统会塞一个通用方块占位，看着就是旧图标那味。这里统一取 exe 自带的那一枚。
        static Icon appIcon;
        public static Icon AppIcon
        {
            get
            {
                if (appIcon == null)
                {
                    try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                    catch { }
                }
                return appIcon;
            }
        }

        // ---------------- 高 DPI 缩放 ----------------
        // 整个界面用的是手工像素坐标，所以这里统一给一个缩放系数 K：
        // 96 DPI（100%）= 1，144 DPI（150%）= 1.5 …… 字体和所有尺寸一起放大，
        // 高分辨率屏上不再糊成一团或者小得看不清。K=1 时与旧版完全一致。
        public static float K = 1f;
        // 设置里的「界面缩放」百分比：在自适应基准上再乘一遍，100 = 不动
        public static int UserScalePct = 100;

        public static int Z(float v) { return (int)Math.Round(v * K); }
        public static float Zf(float v) { return v * K; }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern uint GetDpiForSystem();

        public static void InitScale()
        {
            float k = 1f;
            try
            {
                string env = Environment.GetEnvironmentVariable("AIRPORT_SCALE");
                float v = 0f;
                if (!string.IsNullOrEmpty(env) &&
                    float.TryParse(env, System.Globalization.NumberStyles.Float,
                                   System.Globalization.CultureInfo.InvariantCulture, out v) && v >= 0.8f && v <= 3f)
                {
                    k = v;
                }
                else
                {
                    uint dpi = 0;
                    try { dpi = GetDpiForSystem(); } catch { dpi = 0; }
                    if (dpi == 0)
                    {
                        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = (uint)Math.Round(g.DpiX);
                    }
                    if (dpi >= 100) k = dpi / 96f;
                }
            }
            catch { }
            if (k <= 0f) k = 1f;
            // 自适应屏幕：设计尺寸 1200×820，屏幕装不下就整体等比缩小（字号、间距一起缩），
            // 小屏 / 高缩放下不再出现「字大得像放大镜、边缘还被切掉」的情况。
            try
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                float fitW = (wa.Width - 48f) / (1200f * k);
                float fitH = (wa.Height * 0.90f) / (820f * k);
                float fit = Math.Min(fitW, fitH);
                if (fit < 1f) k *= fit;
            }
            catch { }
            if (UserScalePct >= 70 && UserScalePct <= 150) k *= UserScalePct / 100f;
            if (k < 0.65f) k = 0.65f;
            if (k > 2.5f) k = 2.5f;
            K = k;
            ResetFontCache();   // 缩放开度变了，缓存里的字号全部作废
        }

        /// <summary>按设置项的百分比重算缩放（必须在主窗口创建之前调用）</summary>
        public static void ApplyUserScale(int pct)
        {
            if (pct >= 70 && pct <= 150) UserScalePct = pct;
            InitScale();
        }

        // 字体缓存：F() 会被 OnPaint 每帧调用（进度环 16ms 重绘一次），
        // 原来每次 new Font 都会新建一个 GDI 句柄且从不释放，句柄数攒到 1 万就抛
        // GDI+ 的 OutOfMemoryException（崩溃栈落在 DrawArc 里），所以这里必须复用。
        static readonly Dictionary<int, Font> fontCache = new Dictionary<int, Font>();

        public static void ResetFontCache()
        {
            lock (fontCache)
            {
                foreach (Font f in fontCache.Values) { try { f.Dispose(); } catch { } }
                fontCache.Clear();
            }
            lock (monoCache)
            {
                foreach (Font f in monoCache.Values) { try { f.Dispose(); } catch { } }
                monoCache.Clear();
            }
        }

        public static Font F(float size, bool bold)
        {
            // 小字号统一上浮：原来正文 8~9.5pt 在大卡片里偏小，读起来发费劲
            if (size <= 9.2f) size *= 1.12f;
            else if (size <= 10.2f) size *= 1.06f;
            // 字号一律按「像素」算：Point 单位会跟着屏幕 DPI 一起放大（125% 下字胖 25%），
            // 而卡片、行高只按 K 缩，两边比例一错，字就会互相压住、被卡片裁掉。
            // 1.3333 = 96/72，等价于把原来的 pt 换算成 96 DPI 下的像素，所以 100% 屏上观感和以前完全一致。
            float px = size * K * 1.3333f;
            int key = (int)Math.Round(px * 100f) * 2 + (bold ? 1 : 0);
            lock (fontCache)
            {
                Font cached;
                if (fontCache.TryGetValue(key, out cached)) return cached;
                Font f = new Font(FontCN, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                fontCache[key] = f;
                return f;
            }
        }

        // 等宽字体（运行日志、订阅地址这类需要上下对齐的内容）。
        // 和 Ui.F 一样必须按「像素」建：Point 单位会跟着屏幕 DPI 再放大一遍，
        // 125% / 150% 缩放下 Consolas 会被横向拉宽，看起来又胖又变形，和卡片、行高也对不上。
        static readonly Dictionary<int, Font> monoCache = new Dictionary<int, Font>();

        public static Font Mono(float size)
        {
            if (size <= 9.2f) size *= 1.12f;
            float px = size * K * 1.3333f;
            int key = (int)Math.Round(px * 100f);
            lock (monoCache)
            {
                Font cached;
                if (monoCache.TryGetValue(key, out cached)) return cached;
                Font f;
                try { f = new Font("Consolas", px, FontStyle.Regular, GraphicsUnit.Pixel); }
                catch { f = new Font(FontFamily.GenericMonospace, px, FontStyle.Regular, GraphicsUnit.Pixel); }
                monoCache[key] = f;
                return f;
            }
        }

        // Apple 的圆角是「连续曲率」（squircle），不是四分之一圆。
        // 用超椭圆（|dx|^n + |dy|^n = r^n，n≈4）逐点采样，视觉上就是 iOS 卡片那种平顺过渡的圆角。
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            if (rad <= 0.1f) { p.AddRectangle(r); return p; }
            float max = Math.Min(r.Width, r.Height) / 2f;
            if (rad > max) rad = max;

            // 胶囊（round 到半高）：两端是真正的半圆，超椭圆在这里会把两头压平、看着像"橄榄球"
            if (rad * 2f >= Math.Min(r.Width, r.Height) - 0.8f)
            {
                float d = Math.Min(r.Width, r.Height);
                if (r.Width >= r.Height)
                {
                    p.AddArc(r.X, r.Y, d, d, 90f, 180f);
                    p.AddArc(r.Right - d, r.Y, d, d, 270f, 180f);
                }
                else
                {
                    p.AddArc(r.X, r.Y, d, d, 180f, 180f);
                    p.AddArc(r.X, r.Bottom - d, d, d, 0f, 180f);
                }
                p.CloseFigure();
                return p;
            }

            const float N = 4.0f;                 // 超椭圆指数：越大越接近方角，4 接近 iOS 观感
            const int STEPS = 24;                 // 每个角采样段数
            float ex = 2f / N;
            List<PointF> pts = new List<PointF>(4 * (STEPS + 1));

            // 顺时针走一圈：左上(左→上)、右上(上→右)、右下(右→下)、左下(下→左)
            float[][] corners = new float[][] {
                new float[] { r.X + rad,     r.Y + rad,      -1f, -1f,  1f }, // 左上
                new float[] { r.Right - rad, r.Y + rad,       1f, -1f, -1f }, // 右上
                new float[] { r.Right - rad, r.Bottom - rad,  1f,  1f,  1f }, // 右下
                new float[] { r.X + rad,     r.Bottom - rad, -1f,  1f, -1f }  // 左下
            };

            for (int c = 0; c < 4; c++)
            {
                float cx = corners[c][0], cy = corners[c][1], sx = corners[c][2], sy = corners[c][3], dir = corners[c][4];
                for (int k = 0; k <= STEPS; k++)
                {
                    int i = dir > 0 ? k : (STEPS - k);
                    float phi = (float)(Math.PI / 2.0) * i / STEPS;
                    double cs = Math.Cos(phi); if (cs < 0) cs = 0;
                    double sn = Math.Sin(phi); if (sn < 0) sn = 0;
                    float dx = rad * (float)Math.Pow(cs, ex);
                    float dy = rad * (float)Math.Pow(sn, ex);
                    pts.Add(new PointF(cx + sx * dx, cy + sy * dy));
                }
            }
            p.AddPolygon(pts.ToArray());
            return p;
        }

        /// <summary>
        /// 圆角填充。白色面与浅灰面一律走 Liquid Glass（玻璃面 / 内嵌），
        /// 其它颜色（进度条、语义色、遮罩）保持实心——玻璃只换材质，不改变语义。
        /// </summary>
        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            if (c.A == 255 && (c.R == 255 && c.G == 255 && c.B == 255))
            {
                Glass.Fill(g, r, rad, Color.Empty, 0);
                return;
            }
            if (c.A == 255 && c.R == 242 && c.G == 242 && c.B == 247)
            {
                Glass.Fill(g, r, rad, Color.Empty, 1);
                return;
            }
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
            {
                Smooth(g);
                g.FillPath(b, p);
            }
        }

        public static void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (GraphicsPath p = Round(r, rad))
            using (Pen pen = new Pen(c, w))
            {
                Smooth(g);
                g.DrawPath(pen, p);
            }
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        // 卡片阴影：叠几层低透明度圆角矩形，轻、干净
        public static void Shadow(Graphics g, RectangleF r, float rad)
        {
            Smooth(g);
            for (int i = 3; i >= 1; i--)
            {
                RectangleF rr = new RectangleF(r.X - i, r.Y - i + 1.5f, r.Width + i * 2, r.Height + i * 2);
                using (GraphicsPath p = Round(rr, rad + i))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(6, 0, 0, 0)))
                    g.FillPath(b, p);
            }
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static float EaseOut(float t) { return 1f - (float)Math.Pow(1f - t, 3); }
        public static float EaseInOut(float t) { return t < 0.5f ? 4f * t * t * t : 1f - (float)Math.Pow(-2f * t + 2f, 3) / 2f; }

        // 去掉 emoji 旗帜等非 BMP 字符（Windows 字体没有国旗字形，会显示成方框）
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (char.IsSurrogate(s[i])) { i++; continue; }
                if (s[i] == '\uFE0F' || s[i] == '\u200D') continue;
                sb.Append(s[i]);
            }
            return sb.ToString().Trim();
        }
        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c))
                g.DrawString(s, f, b, x, y);
        }

        public static void TextRight(Graphics g, string s, Font f, Color c, float right, float y)
        {
            SizeF sz = g.MeasureString(s, f);
            using (SolidBrush b = new SolidBrush(c))
                g.DrawString(s, f, b, right - sz.Width, y);
        }

        public static void TextCenter(Graphics g, string s, Font f, Color c, RectangleF r)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                using (SolidBrush b = new SolidBrush(c))
                    g.DrawString(s, f, b, r, sf);
            }
        }
    }

    // ---------------- 白色卡片容器 ----------------
    class Card : Panel
    {
        public float Radius = 14f;
        public bool UseShadow = true;
        // 深色渐变卡（会员身份卡）：近黑底 + 金色细边，和安卓端是同一套观感
        public bool DarkBg = false;
        public Color DarkFrom = Color.FromArgb(45, 41, 35);
        public Color DarkMid = Color.FromArgb(24, 25, 30);
        public Color DarkTo = Color.FromArgb(10, 11, 14);
        public Color DarkEdge = Color.FromArgb(89, 217, 178, 106);
        // 卡片内部的一条发丝线（身份卡分隔用），由卡片自己画，避免用 Panel 盖住渐变
        public Rectangle HairRect = Rectangle.Empty;
        public Color HairColor = Color.FromArgb(38, 255, 255, 255);

        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            // 卡片是玻璃：子控件取 Parent.BackColor 作底，必须拿到玻璃的平均观感色，
            // 否则按钮、胶囊的方底会在圆角外露出页面灰，看着像多了一圈方块。
            BackColor = Glass.Surface;
            // 玻璃是透的：卡片里的普通控件把底色交出去，才能看见玻璃的体积色与边缘，
            // 否则每个 Label 都自带一块纯白底，玻璃上就贴满白补丁。
            ControlAdded += delegate(object s, ControlEventArgs ce) { Glass.Clear(ce.Control); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            // 玻璃要透出身下的东西：先把父容器在这一块重画一遍（底景或上一层玻璃），再叠玻璃本体
            Glass.PaintParentUnder(this, g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            if (UseShadow) Ui.Shadow(g, r, Radius);
            if (!DarkBg) Glass.Fill(g, r, Radius, Color.Empty, 0);
            else
            {
                using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(r, Radius))
                {
                    RectangleF gr = new RectangleF(0, 0, Math.Max(2, Width), Math.Max(2, Height));
                    using (System.Drawing.Drawing2D.LinearGradientBrush br =
                        new System.Drawing.Drawing2D.LinearGradientBrush(gr, DarkFrom, DarkTo, 45f))
                    {
                        br.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend
                        {
                            Colors = new Color[] { DarkFrom, DarkMid, DarkTo },
                            Positions = new float[] { 0f, 0.55f, 1f }
                        };
                        g.FillPath(br, p);
                    }
                    using (Pen pen = new Pen(DarkEdge, 1f)) g.DrawPath(pen, p);
                }
            }
            if (HairRect.Width > 0)
                using (SolidBrush hb = new SolidBrush(HairColor))
                    g.FillRectangle(hb, HairRect);
            base.OnPaint(e);
        }
    }

    // ---------------- 圆角输入框底座（iOS 搜索框样式） ----------------
    class FieldBox : Control
    {
        public FieldBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            // 输入框是"挖进玻璃里"的一格：先把卡片玻璃重画一遍，再压一层内嵌
            Glass.PaintParentUnder(this, g);
            Glass.Fill(g, new RectangleF(0, 0, Width - 1, Height - 1), 8f, Color.Empty, 1);
        }
    }
    // ---------------- 速度曲线（迷你折线） ----------------
    class Spark : Control
    {
        public float[] Values = new float[0];
        public Color Line = Color.FromArgb(0, 122, 255);
        public string Caption = "最近 60 秒实时速度";

        public Spark()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            Glass.PaintParentUnder(this, g);

            RectangleF box = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Glass.Fill(g, box, 12f, Color.Empty, 1);

            float padL = 14f, padR = 14f, padT = 30f, padB = 12f;
            float cw = Width - padL - padR, ch = Height - padT - padB;
            if (cw < 8 || ch < 8) return;

            if (Caption != null && Caption.Length > 0)
                Ui.Text(g, Caption, Ui.F(9f, false), Ui.Sub2, padL, 8f);

            if (Values != null && Values.Length >= 2)
            using (Pen grid = new Pen(Color.FromArgb(18, 60, 60, 67), 1f))
            {
                g.DrawLine(grid, padL, padT + ch * 0.02f, padL + cw, padT + ch * 0.02f);
                g.DrawLine(grid, padL, padT + ch * 0.5f, padL + cw, padT + ch * 0.5f);
                g.DrawLine(grid, padL, padT + ch, padL + cw, padT + ch);
            }

            if (Values == null || Values.Length < 2)
            {
                Ui.TextCenter(g, "连接后显示实时速度曲线", Ui.F(9f, false), Color.FromArgb(198, 198, 203),
                    new RectangleF(padL, padT, cw, ch));
                return;
            }

            float max = 1f;
            foreach (float v in Values) if (v > max) max = v;
            max = max * 1.18f;

            PointF[] pts = new PointF[Values.Length];
            for (int i = 0; i < Values.Length; i++)
            {
                float x = padL + cw * i / (Values.Length - 1);
                float y = padT + ch - (ch * Values[i] / max);
                pts[i] = new PointF(x, y);
            }

            GraphicsPath area = new GraphicsPath();
            area.AddLines(pts);
            area.AddLine(pts[pts.Length - 1].X, padT + ch, pts[0].X, padT + ch);
            area.CloseFigure();
            using (LinearGradientBrush lb = new LinearGradientBrush(
                new RectangleF(0, padT, Math.Max(2, Width), Math.Max(2, ch)),
                Color.FromArgb(46, Line), Color.FromArgb(0, Line), 90f))
                g.FillPath(lb, area);

            using (Pen pen = new Pen(Line, 1.7f))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLines(pen, pts);
            }
            using (SolidBrush dot = new SolidBrush(Color.White))
                g.FillEllipse(dot, pts[pts.Length - 1].X - 3.4f, pts[pts.Length - 1].Y - 3.4f, 6.8f, 6.8f);
            using (Pen ring = new Pen(Line, 1.7f))
                g.DrawEllipse(ring, pts[pts.Length - 1].X - 3.4f, pts[pts.Length - 1].Y - 3.4f, 6.8f, 6.8f);
        }
    }

    // ---------------- 状态胶囊（圆角底色 + 圆点 + 文本） ----------------
    class StatusChip : Control
    {
        string text = "";
        Color accent = Ui.Sub2;

        public StatusChip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
        }

        public new string Text { get { return text; } set { text = value == null ? "" : value; Invalidate(); } }

        public Color Accent { get { return accent; } set { accent = value; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            Glass.PaintParentUnder(this, g);

            RectangleF box = new RectangleF(0.5f, 2.5f, Width - 1.5f, Height - 5f);
            Glass.Fill(g, box, box.Height / 2f, Color.FromArgb(30, accent), 3);
            using (SolidBrush dot = new SolidBrush(accent))
                g.FillEllipse(dot, 11f, box.Y + box.Height / 2f - 3.2f, 6.4f, 6.4f);
            using (SolidBrush tb = new SolidBrush(accent))
            {
                Font f = Ui.F(9f, true);
                StringFormat sf = new StringFormat();
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, tb, new RectangleF(24f, box.Y, Width - 30f, box.Height), sf);
            }
        }
    }

    // ---------------- Windows 风格窗口按钮（最小化 / 最大化 / 关闭） ----------------
    class WinButton : Control
    {
        public int Kind = 0;          // 0 最小化  1 最大化/还原  2 关闭
        public bool Maximized = false;
        bool hover = false, pressed = false;

        public WinButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);

            bool close = Kind == 2;
            if (hover)
            {
                Color hb = close ? Color.FromArgb(232, 17, 35) : Color.FromArgb(229, 229, 234);
                if (pressed) hb = close ? Color.FromArgb(196, 43, 28) : Color.FromArgb(209, 209, 214);
                using (SolidBrush b = new SolidBrush(hb)) g.FillRectangle(b, ClientRectangle);
            }

            Color ink = (hover && close) ? Color.White : Ui.Txt;
            float cx = Width / 2f, cy = Height / 2f;
            using (Pen p = new Pen(ink, 1.15f))
            {
                p.StartCap = LineCap.Flat; p.EndCap = LineCap.Flat;
                if (Kind == 0)
                {
                    g.DrawLine(p, cx - 5f, cy + 0.5f, cx + 5f, cy + 0.5f);
                }
                else if (Kind == 1)
                {
                    if (!Maximized)
                    {
                        g.DrawRectangle(p, cx - 4.5f, cy - 4.5f, 9f, 9f);
                    }
                    else
                    {
                        g.DrawRectangle(p, cx - 4.5f, cy - 2.5f, 7f, 7f);
                        g.DrawLine(p, cx - 2.5f, cy - 2.5f, cx - 2.5f, cy - 5.5f);
                        g.DrawLine(p, cx - 2.5f, cy - 5.5f, cx + 4.5f, cy - 5.5f);
                        g.DrawLine(p, cx + 4.5f, cy - 5.5f, cx + 4.5f, cy + 1.5f);
                    }
                }
                else
                {
                    g.DrawLine(p, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                    g.DrawLine(p, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
                }
            }
        }
    }

    // 顶部圆形图标按钮（齿轮等）
    class IconButton : Control
    {
        public int Kind = 0;   // 0 齿轮设置
        bool hover = false, pressed = false;

        public IconButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);

            float cx = Width / 2f, cy = Height / 2f;
            if (hover)
            {
                Color hb = pressed ? Color.FromArgb(209, 209, 214) : Color.FromArgb(229, 229, 234);
                Ui.FillRound(g, new RectangleF(cx - 13f, cy - 13f, 26f, 26f), 8f, hb);
            }

            Color ink = hover ? Ui.Txt : Ui.Sub;
            using (Pen p = new Pen(ink, 1.3f))
            {
                // 齿轮：一圈小齿 + 中心孔
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    float x1 = cx + (float)Math.Cos(a) * 5.4f, y1 = cy + (float)Math.Sin(a) * 5.4f;
                    float x2 = cx + (float)Math.Cos(a) * 8.2f, y2 = cy + (float)Math.Sin(a) * 8.2f;
                    g.DrawLine(p, x1, y1, x2, y2);
                }
                g.DrawEllipse(p, cx - 5.4f, cy - 5.4f, 10.8f, 10.8f);
                g.DrawEllipse(p, cx - 2.2f, cy - 2.2f, 4.4f, 4.4f);
            }
        }
    }
    // ---------------- 胶囊按钮 ----------------
    class PillButton : Control
    {
        public enum Kind { Primary, Tinted, Gray, Secondary, Plain, Danger, Nav, NavOn }

        Kind kind = Kind.Gray;
        float hover = 0f, press = 0f;
        bool hoverOn = false, pressOn = false;
        Timer anim;

        public Kind Style { get { return kind; } set { kind = value; Invalidate(); } }
        float radius = 10f;
        /// <summary>圆角半径；改半径同时剪一下控件外形，否则方形的底色会在四个角露出来。</summary>
        public float Radius { get { return radius; } set { radius = value; ApplyShape(); Invalidate(); } }
        bool square = false;
        public bool Square { get { return square; } set { square = value; ApplyShape(); Invalidate(); } }   // true：直角矩形（不留圆角）
        public bool Small = false;
        public bool Big = false;
        // 深色卡上用的自定义配色（会员身份卡里的胶囊）：为空时按 Kind 走原来的配色
        public Color CustomFill = Color.Empty;
        public Color CustomText = Color.Empty;
        /// <summary>可选的一圈发丝边（浅灰页面上放白底次级按钮时用，不然按钮会和背景糊在一起）</summary>
        public Color EdgeColor = Color.Empty;
        public bool UseOwnFont = false;   // true：用控件自己的 Font，不再按 Kind 强制字号
        /// <summary>未读/更新指示点：由按钮自己画，紧贴文字右缘、与文字中线同轴。
        /// 不用独立子控件叠在自绘按钮上——那会在点周围留下不透明方块底（看着像小旗子）。</summary>
        public bool Badge = false;
        public Color BadgeColor = Color.FromArgb(255, 59, 48);   // systemRed
        public float TextShiftY = 0f;     // 文字整体下移的像素数（侧栏导航用它把字压到视觉中心）
        public float Progress = -1f;   // 0~1：进度（文字百分比 + 边框进度环）
        public bool Busy = false;      // 进度环：沿边框按进度顺时针填充，红 → 绿
        float shownP = 0f;             // 平滑后的显示进度
        Timer busyTimer;

        public PillButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
            ForeColor = Ui.Txt;
            Cursor = Cursors.Hand;
            Font = Ui.F(9.5f, false);
            anim = new Timer();
            anim.Interval = 15;
            anim.Tick += delegate { Step(); };

            busyTimer = new Timer();
            busyTimer.Interval = 16;
            busyTimer.Tick += delegate
            {
                float target = Busy ? Math.Max(0f, Math.Min(1f, Progress)) : 0f;
                float diff = target - shownP;
                if (Math.Abs(diff) > 0.0015f) shownP += diff * 0.28f;
                else shownP = target;
                Invalidate();
                if (!Busy && shownP <= 0.0015f) { shownP = 0f; busyTimer.Stop(); }
            };
        }

        /// <summary>
        /// 不再用 Region 硬裁外形：Region 是没有抗锯齿的二进制裁剪，圆角处会留锯齿和残留色块。
        /// 现在统一「先铺父容器底色，再画抗锯齿圆角」，四角就干净了。
        /// </summary>
        void ApplyShape()
        {
            Region = null;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyShape(); }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ApplyShape(); }

        void Step()
        {
            bool need = false;
            float targetH = (hoverOn && Enabled) ? 1f : 0f;
            float targetP = (pressOn && Enabled) ? 1f : 0f;
            if (Math.Abs(hover - targetH) > 0.02f) { hover += (targetH - hover) * 0.35f; need = true; }
            else hover = targetH;
            if (Math.Abs(press - targetP) > 0.02f) { press += (targetP - press) * 0.45f; need = true; }
            else press = targetP;
            Invalidate();
            if (!need) anim.Stop();
        }

        void Kick() { if (!anim.Enabled) anim.Start(); }

        protected override void OnMouseEnter(EventArgs e) { hoverOn = true; Kick(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverOn = false; pressOn = false; Kick(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressOn = true; Kick(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressOn = false; Kick(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Kick(); base.OnEnabledChanged(e); }

        Color BaseColor()
        {
            if (kind == Kind.Primary) return Ui.Accent;
            if (kind == Kind.Tinted) return Color.FromArgb(230, 240, 255);
            if (kind == Kind.Gray) return Color.FromArgb(118, 118, 128);
            if (kind == Kind.Secondary) return Color.White;
            if (kind == Kind.Danger) return Color.FromArgb(232, 60, 55);
            return Color.Transparent;
        }

        // 保底：绘制异常不允许把整个程序带崩（GDI+ 句柄吃紧时 DrawArc 会抛 OutOfMemoryException，
        // 以前会一路冒到界面线程兜底，弹「程序遇到异常已中止」）
        protected override void OnPaint(PaintEventArgs e)
        {
            try { PaintCore(e); }
            catch (Exception ex) { try { Core.Log("胶囊按钮绘制失败：" + ex.Message); } catch { } }
        }

        // 父容器重绘的防重入标记：每个子控件都请父容器重画一遍，父容器若也在自绘子控件，
        // 会形成「子→父→子」的递归放大，句柄和 CPU 都会被打爆
        [ThreadStatic] static bool inParentPaint;

        void PaintCore(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            // 圆角外侧不猜颜色：直接请父容器把这一块重画一遍（卡片是自绘的白色，BackColor 可能是页面灰，
            // 只按 BackColor 铺底就会在四个角露出生硬的灰块）
            if (Parent != null && !inParentPaint)
            {
                System.Drawing.Drawing2D.GraphicsState st = g.Save();
                g.TranslateTransform(-Left, -Top);
                Rectangle pr = new Rectangle(Left, Top, Width, Height);
                PaintEventArgs pe = new PaintEventArgs(g, pr);
                inParentPaint = true;
                try
                {
                    InvokePaintBackground(Parent, pe);
                    InvokePaint(Parent, pe);
                }
                finally { inParentPaint = false; }
                g.Restore(st);
            }
            else
            {
                using (SolidBrush bg = new SolidBrush(BackColor)) g.FillRectangle(bg, ClientRectangle);
            }

            float pad = 1f + press * 1f;
            RectangleF r = new RectangleF(pad, pad, Width - pad * 2, Height - pad * 2);
            // 全端胶囊：圆角半径恒等于半高（iOS 的 capsule），Radius 只作为极窄按钮的上限保护
            float rad = Square ? 0f : Math.Min(r.Height / 2f, r.Width / 2f);

            Color fill, text;
            if (kind == Kind.Primary)
            {
                fill = Ui.Lerp(Ui.Accent, Color.FromArgb(0, 100, 220), hover * 0.55f);
                fill = Ui.Lerp(fill, Color.FromArgb(0, 88, 195), press * 0.5f);
                text = Color.White;
            }
            else if (kind == Kind.Tinted)
            {
                fill = Ui.Lerp(Color.FromArgb(219, 234, 254), Color.FromArgb(206, 225, 251), hover * 0.85f);
                fill = Ui.Lerp(fill, Color.FromArgb(191, 216, 249), press * 0.85f);
                text = Ui.Accent;
            }
            else if (kind == Kind.Gray)
            {
                // iOS 的 gray 按钮：systemGray6 填充、无描边，与 Tinted 蓝胶囊成对出现时像分段控件
                fill = Ui.Lerp(Color.FromArgb(242, 242, 247), Color.FromArgb(232, 232, 238), hover * 0.9f);
                fill = Ui.Lerp(fill, Color.FromArgb(223, 223, 230), press * 0.85f);
                text = Color.FromArgb(60, 60, 67);   // secondaryLabel
            }
            else if (kind == Kind.Secondary)
            {
                // 白底 + 发丝边：浅灰页面上和蓝色主按钮成对出现时，主次要一眼分清；
                // 用中性深灰字而不是蓝字，免得两个按钮都在抢注意力
                fill = Ui.Lerp(Color.White, Color.FromArgb(246, 246, 249), hover * 0.9f);
                fill = Ui.Lerp(fill, Color.FromArgb(236, 236, 241), press * 0.85f);
                text = Color.FromArgb(60, 60, 67);
            }
            else if (kind == Kind.Danger)
            {
                fill = Ui.Lerp(Color.FromArgb(238, 86, 80), Color.FromArgb(214, 48, 44), hover * 0.75f);
                fill = Ui.Lerp(fill, Color.FromArgb(190, 36, 33), press * 0.6f);
                text = Color.White;
            }
            else if (kind == Kind.Nav)
            {
                // 未选中：透明底，只在悬停/按下时铺一层很淡的灰（macOS 侧栏的做法）
                int ha = (int)(hover * 26 + press * 34);
                fill = Color.FromArgb(Math.Min(90, ha), 0, 0, 0);
                text = Color.FromArgb(58, 62, 70);
            }
            else if (kind == Kind.NavOn)
            {
                // 选中：淡蓝底 + 系统蓝文字，不再是整块高亮蓝（太重、像网页）
                fill = Ui.Lerp(Color.FromArgb(226, 238, 255), Color.FromArgb(213, 230, 253), hover * 0.9f);
                fill = Ui.Lerp(fill, Color.FromArgb(200, 222, 250), press * 0.9f);
                text = Ui.Accent;
            }
            else
            {
                fill = Ui.Lerp(Ui.Bg, Color.FromArgb(232, 232, 237), hover * 0.9f);
                text = Ui.Accent;
            }

            // 禁用态：iOS 的做法是灰底灰字，而不是把蓝底冲淡成浅蓝
            if (!Enabled) { fill = Color.FromArgb(242, 242, 247); text = Color.FromArgb(174, 174, 178); }
            else if (CustomFill.A > 0) { fill = CustomFill; if (CustomText.A > 0) text = CustomText; }

            if (fill.A > 0)
            {
                if (kind == Kind.Gray || kind == Kind.Secondary) Glass.Fill(g, r, rad, fill, 0);
                else if (kind == Kind.Nav) Ui.FillRound(g, r, rad, fill);
                else Glass.Fill(g, r, rad, fill, 2);
            }

            Font f = UseOwnFont ? Font : (Big ? Ui.F(12f, true) : (Small ? Ui.F(9f, false) : (kind == Kind.Nav || kind == Kind.NavOn ? Ui.F(10.5f, kind == Kind.NavOn) : Ui.F(9.5f, kind == Kind.Primary))));
            RectangleF tr = TextShiftY == 0f ? r : new RectangleF(r.X, r.Y + TextShiftY, r.Width, r.Height);
            Ui.TextCenter(g, Text, f, text, tr);

            // 未读/更新点：画在文字右缘 6px、与文字中线同轴（和设置页行内那颗点同一套规则）
            if (Badge && Text != null && Text.Length > 0)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int d = Ui.Z(8);
                SizeF ms = g.MeasureString(Text, f);
                int bx = (int)(tr.X + (tr.Width - ms.Width) / 2f + ms.Width + Ui.Z(6));
                if (bx + d > Width - Ui.Z(4)) bx = Width - Ui.Z(4) - d;   // 窄按钮里收回来，不越界
                int by = (int)(tr.Y + (tr.Height - d) / 2f);
                using (SolidBrush bd = new SolidBrush(BadgeColor))
                    g.FillEllipse(bd, bx, by, d, d);
            }

            // 边框进度环：从正上方起顺时针按进度填充，颜色随进度由红渐变到绿
            if (Busy || shownP > 0.002f)
            {
                if (!busyTimer.Enabled) busyTimer.Start();
                DrawRing(g, Math.Max(0f, Math.Min(1f, shownP)));
            }
            else if (busyTimer.Enabled) busyTimer.Stop();
        }

        // 直角按钮：进度就是一圈笔直的四条边，任何缩放下都不会有锯齿
        void DrawRingRect(Graphics g, float p)
        {
            float x = 1.5f, y = 1.5f;
            float w = Width - 3f, h = Height - 3f;
            if (w <= 5f || h <= 5f) return;

            if (p <= 0.002f) return;

            float left = 2f * (w + h) * Math.Min(1f, p);
            Color arc = ColorFromHsv(2f + 150f * p, 0.78f, 0.93f - 0.21f * p);

            using (Pen pen = new Pen(arc, 2f))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Flat;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Flat;
                pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Miter;

                float take = Math.Min(left, w);
                if (take > 0f) g.DrawLine(pen, x, y, x + take, y);          // 上边 →
                left -= take;
                if (left > 0f)
                {
                    take = Math.Min(left, h);
                    g.DrawLine(pen, x + w, y, x + w, y + take);             // 右边 ↓
                    left -= take;
                }
                if (left > 0f)
                {
                    take = Math.Min(left, w);
                    g.DrawLine(pen, x + w, y + h, x + w - take, y + h);     // 下边 ←
                    left -= take;
                }
                if (left > 0f)
                {
                    take = Math.Min(left, h);
                    g.DrawLine(pen, x, y + h, x, y + h - take);             // 左边 ↑
                    left -= take;
                }

                // 四个角用同色小方块补一下，接缝干净
                using (SolidBrush cb = new SolidBrush(arc))
                {
                    g.FillRectangle(cb, x - 1f, y - 1f, 2f, 2f);
                    if (p > 0.26f) g.FillRectangle(cb, x + w - 1f, y - 1f, 2f, 2f);
                    if (p > 0.51f) g.FillRectangle(cb, x + w - 1f, y + h - 1f, 2f, 2f);
                    if (p > 0.76f) g.FillRectangle(cb, x - 1f, y + h - 1f, 2f, 2f);
                }
            }
        }

        void DrawRing(Graphics g, float p)
        {
            if (Square) { DrawRingRect(g, p); return; }

            float inset = 1f;
            RectangleF pr = new RectangleF(inset, inset, Width - inset * 2f, Height - inset * 2f);
            if (pr.Width <= 7f || pr.Height <= 7f) return;
            float rad = Math.Min(pr.Height / 2f, pr.Width / 2f);

            // 底槽：极淡一圈，只在未填充部分留一点边界感
            using (GraphicsPath track = Ui.Round(pr, rad))
            using (Pen bp = new Pen(Color.FromArgb(40, 60, 60, 67), 1.2f))
                g.DrawPath(bp, track);

            if (p <= 0.002f) return;

            float halfTop = Math.Max(0.5f, pr.Width / 2f - rad);
            float side = Math.Max(0.5f, pr.Height - rad * 2f);
            float quarter = (float)(Math.PI * rad / 2.0);
            float[] seg = new float[] { halfTop, quarter, side, quarter, halfTop * 2f, quarter, side, quarter, halfTop };

            float total = 0f;
            for (int i = 0; i < seg.Length; i++) total += seg[i];
            if (total <= 2f) return;

            float left = total * Math.Min(1f, p);

            // 红 → 橙 → 黄绿 → 绿（走色相，不经过发灰的过渡色）
            Color arc = ColorFromHsv(2f + 150f * p, 0.78f, 0.93f - 0.21f * p);
            Color arcHead = Ui.Lerp(arc, Color.White, 0.12f);
            System.Drawing.Drawing2D.LineCap cap = System.Drawing.Drawing2D.LineCap.Round;

            float x0 = pr.X, y0 = pr.Y, w = pr.Width, h = pr.Height;
            float cx = x0 + w / 2f;
            float r2 = rad * 2f;
            float headX = cx, headY = y0;

            using (Pen pen = new Pen(arc, 2.0f))
            {
                pen.StartCap = cap; pen.EndCap = cap;
                pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;

                for (int i = 0; i < seg.Length; i++)
                {
                    if (left <= 0.0004f) break;
                    float take = Math.Min(left, seg[i]);
                    float t = seg[i] <= 0.0001f ? 0f : take / seg[i];
                    float adeg, hcx, hcy;

                    switch (i)
                    {
                        case 0:   // 上边：中心 → 右上
                            g.DrawLine(pen, cx, y0, cx + halfTop * t, y0);
                            headX = cx + halfTop * t; headY = y0;
                            break;
                        case 1:   // 右上圆角
                            g.DrawArc(pen, x0 + w - r2, y0, r2, r2, 270f, 90f * t);
                            adeg = 270f + 90f * t;
                            hcx = x0 + w - rad; hcy = y0 + rad;
                            headX = hcx + rad * (float)Math.Cos(adeg * Math.PI / 180.0);
                            headY = hcy + rad * (float)Math.Sin(adeg * Math.PI / 180.0);
                            break;
                        case 2:   // 右边：向下
                            g.DrawLine(pen, x0 + w, y0 + rad, x0 + w, y0 + rad + side * t);
                            headX = x0 + w; headY = y0 + rad + side * t;
                            break;
                        case 3:   // 右下圆角
                            g.DrawArc(pen, x0 + w - r2, y0 + h - r2, r2, r2, 0f, 90f * t);
                            adeg = 90f * t;
                            hcx = x0 + w - rad; hcy = y0 + h - rad;
                            headX = hcx + rad * (float)Math.Cos(adeg * Math.PI / 180.0);
                            headY = hcy + rad * (float)Math.Sin(adeg * Math.PI / 180.0);
                            break;
                        case 4:   // 下边：右 → 左
                            g.DrawLine(pen, x0 + w - rad, y0 + h, x0 + w - rad - halfTop * 2f * t, y0 + h);
                            headX = x0 + w - rad - halfTop * 2f * t; headY = y0 + h;
                            break;
                        case 5:   // 左下圆角
                            g.DrawArc(pen, x0, y0 + h - r2, r2, r2, 90f, 90f * t);
                            adeg = 90f + 90f * t;
                            hcx = x0 + rad; hcy = y0 + h - rad;
                            headX = hcx + rad * (float)Math.Cos(adeg * Math.PI / 180.0);
                            headY = hcy + rad * (float)Math.Sin(adeg * Math.PI / 180.0);
                            break;
                        case 6:   // 左边：向上
                            g.DrawLine(pen, x0, y0 + h - rad, x0, y0 + h - rad - side * t);
                            headX = x0; headY = y0 + h - rad - side * t;
                            break;
                        case 7:   // 左上圆角
                            g.DrawArc(pen, x0, y0, r2, r2, 180f, 90f * t);
                            adeg = 180f + 90f * t;
                            hcx = x0 + rad; hcy = y0 + rad;
                            headX = hcx + rad * (float)Math.Cos(adeg * Math.PI / 180.0);
                            headY = hcy + rad * (float)Math.Sin(adeg * Math.PI / 180.0);
                            break;
                        default:  // 上边：左上 → 中心
                            g.DrawLine(pen, x0 + rad, y0, x0 + rad + halfTop * t, y0);
                            headX = x0 + rad + halfTop * t; headY = y0;
                            break;
                    }
                    left -= take;
                }
            }

            // 进度头部一点点柔光，指示推进方向（接近满环时不再画，避免出现亮缺口）
            if (p > 0.02f && p < 0.92f)
            {
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(34, arcHead)))
                    g.FillEllipse(gb, headX - 2.8f, headY - 2.8f, 5.6f, 5.6f);
            }
        }

        static Color ColorFromHsv(float h, float s, float v)
        {
            h = ((h % 360f) + 360f) % 360f;
            float c = v * s;
            float x = c * (1f - Math.Abs((h / 60f) % 2f - 1f));
            float m = v - c;
            float r = 0f, gg = 0f, b = 0f;
            int seg = (int)(h / 60f);
            if (seg <= 0) { r = c; gg = x; }
            else if (seg == 1) { r = x; gg = c; }
            else if (seg == 2) { gg = c; b = x; }
            else if (seg == 3) { gg = x; b = c; }
            else if (seg == 4) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromArgb(255,
                (int)((r + m) * 255f + 0.5f),
                (int)((gg + m) * 255f + 0.5f),
                (int)((b + m) * 255f + 0.5f));
        }
    }

    // ---------------- iOS 开关 ----------------
    class ToggleSwitch : Control
    {
        bool on = false, hoverOn = false;
        float t = 0f, hover = 0f;
        Timer anim;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                if (!anim.Enabled) anim.Start();
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
            Size = new Size(33, 20);   // 全界面统一这一档：按 iOS UISwitch 等比（51:31 → 33:20），行里更轻
            Cursor = Cursors.Hand;
            t = 0f;
            anim = new Timer();
            anim.Interval = 15;
            anim.Tick += delegate
            {
                float target = on ? 1f : 0f;
                float targetH = hoverOn ? 1f : 0f;
                if (Math.Abs(t - target) > 0.01f) t += (target - t) * 0.32f; else t = target;
                if (Math.Abs(hover - targetH) > 0.02f) hover += (targetH - hover) * 0.3f; else hover = targetH;
                Invalidate();
                if (t == target && hover == targetH) anim.Stop();
            };
        }

        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { hoverOn = true; if (!anim.Enabled) anim.Start(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hoverOn = false; if (!anim.Enabled) anim.Start(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);

            // 按 iOS 原生 UISwitch 等比还原：轨道 51×31、两端真半圆、滑块是正圆（直径 27），
            // 关=浅灰轨道 #E9E9EB，开=系统绿 #34C759。形状严格等比，控件被拉宽也只在中间居中，不会被压成扁药丸。
            float h = Math.Max(10f, Height);
            float w = Math.Min(Width, (float)Math.Round(h * 51f / 31f));
            float x0 = (Width - w) / 2f;
            float y0 = (Height - h) / 2f;
            RectangleF track = new RectangleF(x0, y0, w, h);

            Color onColor = Ui.Lerp(Color.FromArgb(52, 199, 89), Color.FromArgb(43, 181, 80), hover * 0.30f);
            Color offColor = Color.FromArgb(233, 233, 235);
            Color trackColor = Ui.Lerp(offColor, onColor, t);
            using (GraphicsPath tp = Ui.Round(track, h / 2f))
            using (SolidBrush tb = new SolidBrush(trackColor))
                g.FillPath(tb, tp);

            // 滑块：正圆，两侧各留 2/31 的边（iOS 那 2pt 内缩）
            float pad = h * 2f / 31f;
            float d = h - pad * 2f;
            float leftX = track.X + pad;
            float rightX = track.Right - pad - d;
            float kx = leftX + (rightX - leftX) * t;
            RectangleF knob = new RectangleF(kx, track.Y + pad, d, d);

            // 滑块软投影：只向下一线、极淡的一点扩散，浅色卡片上有「浮起来」的层次，又不会在灰轨道上拖出尾巴
            using (GraphicsPath sp = new GraphicsPath())
            {
                sp.AddEllipse(new RectangleF(knob.X - d * 0.02f, knob.Y + d * 0.035f, knob.Width + d * 0.04f, knob.Height + d * 0.07f));
                using (PathGradientBrush pg = new PathGradientBrush(sp))
                {
                    pg.CenterColor = Color.FromArgb(30, 0, 0, 0);
                    pg.SurroundColors = new Color[] { Color.FromArgb(0, 0, 0, 0) };
                    g.FillPath(pg, sp);
                }
            }
            using (GraphicsPath kp = new GraphicsPath())
            {
                kp.AddEllipse(knob);
                using (SolidBrush kb = new SolidBrush(Color.White)) g.FillPath(kb, kp);
                using (Pen bp = new Pen(Color.FromArgb(16, 0, 0, 0), Math.Max(0.5f, h * 0.025f)))
                    g.DrawPath(bp, kp);
            }
        }

        /// <summary>真·胶囊：两端是半径 = 高度/2 的圆弧，不是超椭圆圆角</summary>
        static void Pill(Graphics g, RectangleF r, Color c)
        {
            float d = Math.Min(r.Height, r.Width);
            if (d < 1f) return;
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddArc(r.X, r.Y, d, d, 90, 180);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
                p.CloseFigure();
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
            }
        }
    }

    // ---------------- 音量式滑块 ----------------
    [System.ComponentModel.DesignerCategory("Code")]
    class HSlider : Control
    {
        int min = 0, max = 100, val = 50;
        bool drag = false;

        public event EventHandler ValueChanged;

        public int Min { get { return min; } set { min = value; Invalidate(); } }
        public int Max { get { return max; } set { max = value; Invalidate(); } }

        public int Value
        {
            get { return val; }
            set
            {
                int v = value;
                if (v < min) v = min;
                if (v > max) v = max;
                if (v == val) { Invalidate(); return; }
                val = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        /// 程序回填当前值用：只改位置，不触发 ValueChanged，
        /// 否则会把用户原来的 88% / 100% 当成一次「用户改动」，一路写回设置文件
        public void SetValueSilent(int v)
        {
            if (v < min) v = min;
            if (v > max) v = max;
            val = v;
            Invalidate();
        }

        public HSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
            Height = Ui.Z(30);
            Cursor = Cursors.Hand;
        }

        float KnobR { get { return Math.Max(7f, Height * 0.30f); } }

        void SetFromX(int x)
        {
            float r = KnobR;
            float span = Width - r * 2;
            if (span <= 1f) return;
            float t = (x - r) / span;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            Value = (int)Math.Round(min + (max - min) * t);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            drag = true;
            SetFromX(e.X);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag) SetFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            drag = false;
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);

            float r = KnobR;
            float cy = Height / 2f;
            float x0 = r, x1 = Width - r;
            float t = max == min ? 0f : (float)(val - min) / (max - min);

            RectangleF bg = new RectangleF(x0, cy - 2.5f, x1 - x0, 5f);
            Ui.FillRound(g, bg, 2.5f, Color.FromArgb(229, 229, 234));

            RectangleF fg = new RectangleF(x0, cy - 2.5f, Math.Max(5f, (x1 - x0) * t), 5f);
            Ui.FillRound(g, fg, 2.5f, Ui.Accent);

            float kx = x0 + (x1 - x0) * t;
            RectangleF kr = new RectangleF(kx - r, cy - r, r * 2, r * 2);
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(30, 0, 0, 0)))
                g.FillEllipse(sh, kr.X, kr.Y + 1.4f, kr.Width, kr.Height);
            using (SolidBrush wb = new SolidBrush(Color.White)) g.FillEllipse(wb, kr);
            using (Pen pen = new Pen(Color.FromArgb(224, 224, 228), 1f)) g.DrawEllipse(pen, kr);
        }
    }

    // ---------------- 细进度条 ----------------
    class LineProgress : Control
    {
        float shown = 0f, target = 0f;
        Timer anim;

        public LineProgress()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
            Height = 6;
            anim = new Timer();
            anim.Interval = 15;
            anim.Tick += delegate
            {
                float d = target - shown;
                if (Math.Abs(d) < 0.4f) { shown = target; anim.Stop(); }
                else shown += d * 0.22f;
                Invalidate();
            };
        }

        public int Value
        {
            get { return (int)Math.Round(target); }
            set
            {
                target = Math.Max(0, Math.Min(100, value));
                if (!anim.Enabled) anim.Start();
            }
        }

        // 不确定进度：来回滑动
        public bool Indeterminate = false;

        // 进度条上直接写的文字（百分比）
        public string PctText = "";

        // 渐变填充（蓝→绿），用于获取页的主进度条
        public bool Gradient = false;
        float phase = 0f;

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
            RectangleF track = new RectangleF(0, 0, Width, Height);
            Ui.FillRound(g, track, Height / 2f, Color.FromArgb(233, 233, 237));
            float w = 0f;
            if (target <= 0 && !Indeterminate) { DrawPct(g, 0f); return; }
            w = Math.Max(Height, Width * (shown / 100f));
            if (Indeterminate)
            {
                phase += 0.06f;
                float pos = (float)((Math.Sin(phase) + 1) / 2) * (Width - Width * 0.35f);
                w = Width * 0.35f;
                RectangleF ir = new RectangleF(pos, 0, w, Height);
                Ui.FillRound(g, ir, Height / 2f, Ui.Accent);
            }
            else if (Gradient)
            {
                RectangleF fr = new RectangleF(0, 0, Math.Max(1f, w), Height);
                RectangleF full = new RectangleF(0, 0, Math.Max(2f, Width), Height);
                using (GraphicsPath rp = Ui.Round(fr, Height / 2f))
                using (System.Drawing.Drawing2D.LinearGradientBrush gb =
                       new System.Drawing.Drawing2D.LinearGradientBrush(full, Ui.Accent, Ui.Green, 0f))
                    g.FillPath(gb, rp);
            }
            else
            {
                Ui.FillRound(g, new RectangleF(0, 0, w, Height), Height / 2f, Ui.Accent);
            }
            DrawPct(g, Indeterminate ? 0f : w);
        }

        // 百分比直接写在进度条上：填充区外灰字，填充区内白字
        void DrawPct(Graphics g, float filled)
        {
            if (string.IsNullOrEmpty(PctText) || Height < 14) return;
            Font f = Ui.F(9f, true);
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                RectangleF box = new RectangleF(0, 0, Width, Height);
                using (SolidBrush dark = new SolidBrush(Color.FromArgb(255, 108, 112, 122)))
                    g.DrawString(PctText, f, dark, box, sf);
                if (filled > 2f)
                {
                    Region old = g.Clip;
                    g.SetClip(new RectangleF(0, 0, Math.Min(Width, filled), Height));
                    using (SolidBrush white = new SolidBrush(Color.White))
                        g.DrawString(PctText, f, white, box, sf);
                    g.Clip = old;
                }
            }
        }
    }

    // ---------------- 自绘节点列表 ----------------
    class NodeList : Control
    {
        public class Row
        {
            public string Name, Type, Server, Region, City;
            public int Port, Delay;
            public double Speed;
            public bool Current;
            public int State;      // 0 正常 · 1 正在测速 · 2 失效
            public bool Auto;      // 自动选择（虚拟行，跟随最快节点）
            public bool Ignored;   // 被用户右键忽略：不参与自动选择
            public int WebOK = -1; // 网页连通性：>0 能打开常见站点，0 打不开
        }

        List<Row> rows = new List<Row>();
        int hoverRow = -1, selected = -1, scroll = 0;
        float appearT = 1f;
        Timer anim;
        public event EventHandler RowActivated;
        public event EventHandler RowRightClicked;   // 右键某一行（忽略/删除节点）

        public int RowHeight = 56;

        // HIG typography：同一行里字体大小不同的文字必须按基线对齐，否则视觉上就是「没对齐」
        static float Ascent(Font f)
        {
            FontFamily ff = f.FontFamily;
            return ff.GetCellAscent(f.Style) * f.Size / ff.GetEmHeight(f.Style);
        }

        static float TopOf(Font f, float baseline) { return baseline - Ascent(f); }

        public NodeList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.CardBg;
            anim = new Timer();
            anim.Interval = 15;
            anim.Tick += delegate
            {
                if (appearT < 1f) appearT = Math.Min(1f, appearT + 0.09f);
                else anim.Stop();
                Invalidate();
            };
        }

        public void SetRows(List<Row> list, bool animate)
        {
            rows = list;
            selected = -1;
            if (scroll > Math.Max(0, rows.Count * RowHeight - Height)) scroll = Math.Max(0, rows.Count * RowHeight - Height);
            if (animate) { appearT = 0f; if (!anim.Enabled) anim.Start(); }
            Invalidate();
        }

        public Row SelectedRow { get { return selected >= 0 && selected < rows.Count ? rows[selected] : null; } }

        public void SelectRow(int index)
        {
            if (index < 0 || index >= rows.Count) return;
            selected = index;
            Invalidate();
        }
        public int Count { get { return rows.Count; } }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = (e.Y + scroll) / RowHeight;
            int nh = (idx >= 0 && idx < rows.Count) ? idx : -1;
            if (nh != hoverRow) { hoverRow = nh; Invalidate(); }
            Cursor = nh >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverRow = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int idx = (e.Y + scroll) / RowHeight;
            if (e.Button == MouseButtons.Right)
            {
                if (idx >= 0 && idx < rows.Count && !rows[idx].Auto)
                {
                    selected = idx;
                    Invalidate();
                    if (RowRightClicked != null) RowRightClicked(this, EventArgs.Empty);
                }
                return;
            }
            if (idx >= 0 && idx < rows.Count && rows[idx].Auto)
            {
                selected = idx;
                Invalidate();
                if (RowActivated != null) RowActivated(this, EventArgs.Empty);
                base.OnMouseDown(e);
                return;
            }
            if (idx >= 0 && idx < rows.Count) { selected = idx; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            int idx = (e.Y + scroll) / RowHeight;
            if (idx >= 0 && idx < rows.Count) { selected = idx; Invalidate(); if (RowActivated != null) RowActivated(this, EventArgs.Empty); }
            base.OnMouseDoubleClick(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int total = rows.Count * RowHeight;
            int max = Math.Max(0, total - Height);
            scroll -= e.Delta / 2;
            if (scroll < 0) scroll = 0;
            if (scroll > max) scroll = max;
            Invalidate();
            base.OnMouseWheel(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush bg = new SolidBrush(Ui.CardBg)) g.FillRectangle(bg, ClientRectangle);

            if (rows.Count == 0)
            {
                Ui.TextCenter(g, "还没有节点 · 点上方「获取免费节点」", Ui.F(9.5f, false), Ui.Sub2, ClientRectangle);
                return;
            }

            Font fName = Ui.F(9.5f, true);
            Font fRegion = Ui.F(10.5f, true);
            Font fSub = Ui.F(9f, false);
            Font fSpeed = Ui.F(10.5f, true);
            Font fUnit = Ui.F(9f, false);
            Font fCity = Ui.F(9f, false);

            for (int i = 0; i < rows.Count; i++)
            {
                int y = i * RowHeight - scroll;
                if (y > Height || y + RowHeight < 0) continue;
                Row r = rows[i];
                RectangleF rowRect = new RectangleF(8, y + 2, Width - 16, RowHeight - 4);

                // 出现动画：每行稍作延迟
                float rowT = appearT * 1.4f - i * 0.05f;
                rowT = Math.Max(0f, Math.Min(1f, rowT));
                int alpha = (int)(255 * Ui.EaseOut(rowT));
                // 行间发丝线（iOS 列表分隔线）：只在两条真实节点之间画，距左 28、距右 14
                if (i > 0 && !r.Auto && !rows[i - 1].Auto)
                    using (Pen sep = new Pen(Color.FromArgb((int)(210 * rowT), 205, 205, 211), 1f))
                        g.DrawLine(sep, 28, y + 0.5f, Width - 14, y + 0.5f);

                if (r.Auto)
                {
                    Ui.FillRound(g, rowRect, 10f, Color.FromArgb((int)(24 * rowT), Ui.Accent));
                    // 一行里三种字号（标题 9.5 / 说明 9 / 右侧标记 9）统一压在同一条基线上
                    float ab = y + 25f;
                    using (SolidBrush abr = new SolidBrush(Color.FromArgb((int)(255 * rowT), Ui.Accent)))
                        g.FillEllipse(abr, rowRect.X + 12, ab - 7f, 7f, 7f);
                    Ui.Text(g, "自动选择", fName, Color.FromArgb(alpha, Ui.Accent), rowRect.X + 28, TopOf(fName, ab));
                    float anw = g.MeasureString("自动选择", fName).Width;
                    Ui.Text(g, "跟随最快节点 · 掉速自动切换", fSub,
                        Color.FromArgb((int)(alpha * 0.8f), Ui.Accent), rowRect.X + 28 + anw + 8, TopOf(fSub, ab));
                    Ui.TextRight(g, "自动", fSub, Color.FromArgb((int)(alpha * 0.9f), Ui.Accent), rowRect.Right - 14, TopOf(fSub, ab));
                    if (i < rows.Count - 1)
                        using (Pen ap = new Pen(Color.FromArgb((int)(110 * rowT), Ui.Line), 1f))
                            g.DrawLine(ap, rowRect.X + 28, y + RowHeight - 1, rowRect.Right - 12, y + RowHeight - 1);
                    continue;
                }

                if (r.Current)
                    Ui.FillRound(g, rowRect, 10f, Color.FromArgb((int)(40 * rowT), Ui.Green));
                else if (i == selected)
                    Ui.FillRound(g, rowRect, 10f, Color.FromArgb((int)(26 * rowT), Ui.Accent));
                else if (i == hoverRow)
                    Ui.FillRound(g, rowRect, 10f, Color.FromArgb((int)(18 * rowT), 120, 120, 128));

                // 两行共用两条基线：左列（国家·城市·代号 / 类型·地址）与右列（速度 / 延迟）必须压在同一基线上
                float b1 = y + 26f, b2 = y + 45f;

                // 左侧状态点
                float cy = y + RowHeight / 2f;
                Color dot;
                if (r.State == 2) dot = Ui.Red;
                else if (r.State == 1) dot = Ui.Accent;
                else dot = r.Current ? Ui.Green : (r.Speed >= 300 ? Ui.Accent : Ui.Sub2);
                using (SolidBrush db = new SolidBrush(Color.FromArgb((int)(255 * rowT), dot)))
                    g.FillEllipse(db, rowRect.X + 12, cy - 3f, 6f, 6f);

                float tx = rowRect.X + 28;
                Color nameCol = r.State == 2 ? Color.FromArgb((int)(alpha * 0.55f), Ui.Txt) : Color.FromArgb(alpha, Ui.Txt);
                if (r.Ignored) nameCol = Color.FromArgb((int)(alpha * 0.42f), 130, 134, 142);
                // 国家（大字加粗）> 城市（小一号浅色）> 节点代号（浅灰），三级层次一眼能分出主次
                if (r.Region != null && r.Region.Length > 0)
                {
                    Ui.Text(g, r.Region, fRegion, nameCol, tx, TopOf(fRegion, b1));
                    float rw2 = g.MeasureString(r.Region, fRegion).Width;
                    float nx = tx + rw2 + 7;
                    if (r.City != null && r.City.Length > 0)
                    {
                        Ui.Text(g, Ui.Clean(r.City), fCity, Color.FromArgb((int)(alpha * 0.75f), Ui.Sub), nx, TopOf(fCity, b1));
                        nx += g.MeasureString(Ui.Clean(r.City), fCity).Width + 8;
                    }
                    Ui.Text(g, Ui.Clean(r.Name), fName, Color.FromArgb((int)(alpha * 0.5f), 122, 126, 134), nx, TopOf(fName, b1));
                }
                else
                {
                    Ui.Text(g, Ui.Clean(r.Name), fName, nameCol, tx, TopOf(fName, b1));
                }
                Ui.Text(g, r.Type + " · " + r.Server + ":" + r.Port, fSub,
                    Color.FromArgb(alpha, Ui.Sub), tx, TopOf(fSub, b2));

                // 状态小标签：已忽略（不参与自动选择）/ 网页打不开（测速再快也不用）
                if (r.Ignored || r.WebOK == 0)
                {
                    string tag = r.Ignored ? "已忽略" : "网页打不开";
                    Color tc = r.Ignored ? Ui.Sub2 : Ui.Red;
                    float sw0 = g.MeasureString(r.Type + " · " + r.Server + ":" + r.Port, fSub).Width;
                    float cw = g.MeasureString(tag, fSub).Width + 10;
                    RectangleF chip = new RectangleF(tx + sw0 + 9, b2 - Ascent(fSub) - 3, cw, 16);
                    if (chip.Right < rowRect.Right - 110)
                    {
                        Ui.FillRound(g, chip, 4f, Color.FromArgb((int)(alpha * (r.Ignored ? 0.10f : 0.13f)), tc));
                        Ui.Text(g, tag, fSub, Color.FromArgb((int)(alpha * 0.95f), tc), chip.X + 5, TopOf(fSub, b2));
                    }
                }

                // 右侧速度 / 测速中 / 失效：单位列固定贴右，数字右对齐到单位左侧，间距恒定
                float right = rowRect.Right - 14;
                if (r.State == 1)
                {
                    Ui.TextRight(g, "测速中…", fSub, Color.FromArgb(alpha, Ui.Accent), right, TopOf(fSub, b1));
                    Ui.TextRight(g, "—", fSub, Color.FromArgb(alpha, Ui.Sub2), right, TopOf(fSub, b2));
                }
                else if (r.State == 2)
                {
                    Ui.TextRight(g, "失效", fName, Color.FromArgb(alpha, Ui.Red), right, TopOf(fName, b1));
                    Ui.TextRight(g, "连不上", fSub, Color.FromArgb((int)(alpha * 0.8f), Ui.Red), right, TopOf(fSub, b2));
                }
                else
                {
                    string sp = r.Speed > 0 ? Math.Round(r.Speed).ToString() : "握手可用";
                    Font fSp = r.Speed > 0 ? fSpeed : fSub;
                    Color spc = r.Speed >= 300 ? Ui.Accent : (r.Speed >= 120 ? Ui.Txt : Ui.Sub);
                    if (r.Speed > 0)
                    {
                        float unitW = g.MeasureString("KB/s", fUnit).Width;
                        float unitX = right - unitW;
                        float numW = g.MeasureString(sp, fSp).Width;
                        Ui.Text(g, sp, fSp, Color.FromArgb(alpha, spc), unitX - 4 - numW, TopOf(fSp, b1));
                        Ui.Text(g, "KB/s", fUnit, Color.FromArgb(alpha, Ui.Sub), unitX, TopOf(fUnit, b1));
                    }
                    else
                    {
                        Ui.TextRight(g, sp, fSp, Color.FromArgb(alpha, Ui.Sub2), right, TopOf(fSp, b1));
                    }

                    string dl = r.Delay > 0 ? r.Delay + " ms" : "—";
                    Ui.TextRight(g, dl, fSub, Color.FromArgb(alpha, Ui.Sub2), right, TopOf(fSub, b2));
                }

                // 分隔线
                if (i < rows.Count - 1)
                    using (Pen p = new Pen(Color.FromArgb((int)(120 * rowT), Ui.Line), 1f))
                        g.DrawLine(p, tx, y + RowHeight - 1, rowRect.Right - 12, y + RowHeight - 1);
            }

            if (rows.Count <= 1)
                Ui.Text(g, "还没有节点 · 点上方「获取免费节点」", fSub, Ui.Sub2, 34, RowHeight + 12);

            // 细滚动条
            int total = rows.Count * RowHeight;
            if (total > Height)
            {
                int barH = Math.Max(28, Height * Height / total);
                int barY = (int)((float)(Height - barH) * scroll / Math.Max(1, total - Height));
                Ui.FillRound(g, new RectangleF(Width - 4, barY, 3, barH), 1.5f, Color.FromArgb(60, 60, 60, 67));
            }
        }
    }

    // ---------------- 顶部浮层提示（滑入 + 淡出） ----------------
    class Toast : Control
    {
        Timer anim;
        float t = 0f;
        bool showing = false;
        string msg = "";
        Color tint = Ui.Txt;

        public Toast()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Visible = false;
            anim = new Timer();
            anim.Interval = 15;
            anim.Tick += delegate
            {
                if (showing)
                {
                    if (t < 1f) t = Math.Min(1f, t + 0.12f);
                    else if (t >= 1f)
                    {
                        // 停留后由 Rested 计时关闭
                    }
                }
                else
                {
                    t -= 0.1f;
                    if (t <= 0f) { t = 0f; Visible = false; anim.Stop(); }
                }
                Invalidate();
            };
        }

        public void Show(string text, Color tintColor, int holdMs)
        {
            msg = text; tint = tintColor; showing = true; t = 0f;
            Visible = true;
            if (!anim.Enabled) anim.Start();
            Timer hold = new Timer();
            hold.Interval = holdMs;
            hold.Tick += delegate
            {
                hold.Stop();
                hold.Dispose();
                showing = false;
                if (!anim.Enabled) anim.Start();
            };
            hold.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            float ease = Ui.EaseOut(Math.Max(0f, Math.Min(1f, t)));
            int alpha = (int)(235 * ease);
            float y = -22 + 22 * ease;
            RectangleF r = new RectangleF(8, y, Width - 16, Height - 8);
            Ui.Shadow(g, r, 12f);
            Ui.FillRound(g, r, 12f, Color.FromArgb(alpha, 30, 32, 36));
            using (SolidBrush db = new SolidBrush(Color.FromArgb(alpha, tint)))
                g.FillEllipse(db, r.X + 14, r.Y + r.Height / 2f - 3f, 6f, 6f);
            Ui.Text(g, Ui.Clean(msg), Ui.F(9.5f, false), Color.FromArgb(alpha, Color.White), r.X + 28, r.Y + (r.Height - 18) / 2f - 1);
        }
    }
    // ---------------- 圆角下拉选择（比系统 ComboBox 更贴合整页风格） ----------------
    class PillSelect : Control
    {
        public List<string> Items = new List<string>();
        int sel = 0;
        bool hover;
        SelectPopup pop;
        int closedAt = 0;

        public event EventHandler SelectedIndexChanged;

        public PillSelect()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
            Cursor = Cursors.Hand;
        }

        public int SelectedIndex
        {
            get { return sel; }
            set
            {
                if (Items.Count == 0) { sel = 0; return; }
                if (value < 0) value = 0;
                if (value > Items.Count - 1) value = Items.Count - 1;
                if (value == sel) return;
                sel = value;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public string SelectedText { get { return (sel >= 0 && sel < Items.Count) ? Items[sel] : ""; } }

        internal SelectPopup Popup { get { return pop; } set { pop = value; Invalidate(); } }
        internal bool IsOpen { get { return pop != null; } }

        // 面板关闭时回填，顺便记住关闭时刻，免得「点一下关掉又立刻打开」
        internal void NotifyClosed()
        {
            pop = null;
            closedAt = Environment.TickCount;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (pop != null) { pop.CloseNow(); return; }
            if (Environment.TickCount - closedAt < 200) return;
            if (Items.Count == 0) return;
            SelectPopup p = new SelectPopup(this);
            p.ShowPopup();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color bg = pop != null ? Color.FromArgb(231, 231, 237)
                     : (hover ? Color.FromArgb(235, 235, 241) : Color.FromArgb(242, 242, 247));
            Ui.FillRound(g, r, 9f, bg);

            TextRenderer.DrawText(g, SelectedText, Ui.F(9.5f, false),
                new Rectangle(Ui.Z(12), 0, Width - Ui.Z(40), Height), Ui.Txt,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            float cx = Width - Ui.Z(18), cy = Height / 2f + Ui.Z(1);
            float k = Math.Max(1f, Ui.K);
            using (Pen p = new Pen(Color.FromArgb(142, 142, 147), 1.6f * k))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - 4.4f * k, cy - 1.8f * k, cx, cy + 2.4f * k);
                g.DrawLine(p, cx, cy + 2.4f * k, cx + 4.4f * k, cy - 1.8f * k);
            }
        }
    }

    // 下拉面板：无边框小窗，圆角 + 轻投影，点外面自动收起
    class SelectPopup : Form
    {
        PillSelect owner;
        int rowH, padY, hot = -1;

        public SelectPopup(PillSelect o)
        {
            owner = o;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            DoubleBuffered = true;
            KeyPreview = true;
            rowH = Ui.Z(32);
            padY = Ui.Z(8);
            ClientSize = new Size(o.Width, rowH * o.Items.Count + padY * 2);
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }   // 投影
        }

        public void ShowPopup()
        {
            Point at = owner.PointToScreen(new Point(0, owner.Height + Ui.Z(6)));
            Rectangle wa = Screen.FromControl(owner).WorkingArea;
            // 屏幕放不下就按可用高度截断，避免弹出到屏幕外面
            if (Height > wa.Height - Ui.Z(60))
                ClientSize = new Size(Width, Math.Max(rowH * 4, wa.Height - Ui.Z(60)));
            if (at.Y + Height > wa.Bottom) at = new Point(at.X, owner.PointToScreen(new Point(0, 0)).Y - Height - Ui.Z(6));
            if (at.Y < wa.Top) at = new Point(at.X, wa.Top + Ui.Z(8));
            if (at.X + Width > wa.Right) at = new Point(wa.Right - Width, at.Y);
            Location = at;
            // 弹层同样不硬裁：交给 DWM 的圆角（Win11 抗锯齿），Win10 退回直角也不会出锯齿
            try { int pref = 2; DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)); } catch { }
            owner.Popup = this;
            Show(owner.FindForm());
            Activate();
        }

        public void CloseNow()
        {
            if (owner != null) owner.NotifyClosed();
            Close();
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); CloseNow(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { CloseNow(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, ClientRectangle);
            using (GraphicsPath p = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Ui.Z(12)))
            using (Pen pen = new Pen(Color.FromArgb(228, 228, 234), 1f))
                g.DrawPath(pen, p);

            for (int i = 0; i < owner.Items.Count; i++)
            {
                Rectangle rr = new Rectangle(Ui.Z(6), padY + i * rowH, Width - Ui.Z(12), rowH);
                bool sel = i == owner.SelectedIndex;
                if (sel) Ui.FillRound(g, rr, 8f, Color.FromArgb(24, Ui.Accent));
                else if (i == hot) Ui.FillRound(g, rr, 8f, Color.FromArgb(16, 60, 60, 67));
                TextRenderer.DrawText(g, owner.Items[i], Ui.F(9.5f, sel),
                    new Rectangle(rr.X + Ui.Z(10), rr.Y, rr.Width - Ui.Z(20), rr.Height),
                    sel ? Ui.Accent : Ui.Txt,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = (e.Y - padY) / rowH;
            if (idx < 0 || idx >= owner.Items.Count) idx = -1;
            if (idx != hot) { hot = idx; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int idx = (e.Y - padY) / rowH;
            if (idx >= 0 && idx < owner.Items.Count)
            {
                owner.SelectedIndex = idx;
                CloseNow();
            }
        }
    }
}
