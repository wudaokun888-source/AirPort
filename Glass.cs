using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// Liquid Glass（对应 iOS 27 的同名材质）。
    /// 一块玻璃 = 底景（被折射的内容）+ 体积渐变 + 左上镜面高光 + 上亮下暗的边缘 + 底部内阴影。
    /// 少一层就是一块"半透明灰膜"，所以卡片、按钮、面板统一走这里，页面里不要再自己搓 FillRound(白)。
    /// </summary>
    static class Glass
    {
        /// <summary>透明度档位 0..4（设置里的滑杆），2 为标准</summary>
        public static int Level = 2;

        /// <summary>
        /// 平铺模式：关掉 Liquid Glass，回到旧版的实心白卡片材质（几何、圆角、布局全部不变）。
        /// 默认开启——玻璃那套用户已否决，只留代码以备将来换皮。
        /// </summary>
        public static bool Flat = true;

        /// <summary>体积/高光层的 alpha 系数；rim 与内阴影不随档位变，那是厚度</summary>
        public static float AlphaK
        {
            get
            {
                switch (Level)
                {
                    case 0: return 0.55f;
                    case 1: return 0.78f;
                    case 2: return 1f;
                    case 3: return 1.35f;
                    default: return 1.85f;
                }
            }
        }

        public static string LevelLabel(int v)
        {
            switch (v)
            {
                case 0: return "极致通透";
                case 1: return "通透";
                case 2: return "标准";
                case 3: return "着色";
                default: return "完全不透";
            }
        }

        /// <summary>玻璃的平均观感色：给子控件当 BackColor 用（玻璃本身是半透明的，子控件底必须接近它）</summary>
        public static Color Surface
        {
            get { return Flat ? Color.White : Color.FromArgb(252, 253, 255); }
        }

        static Color A(Color c, float a)
        {
            int x = (int)(a * 255f);
            if (x < 0) x = 0; if (x > 255) x = 255;
            return Color.FromArgb(x, c.R, c.G, c.B);
        }

        // ---------------- 底景：雾化的彩色光斑 ----------------

        /// <summary>先画在窗体的最底层，玻璃才有东西可折射</summary>
        public static void Backdrop(Graphics g, RectangleF r)
        {
            Ui.Smooth(g);
            if (Flat)
            {
                using (SolidBrush b0 = new SolidBrush(Ui.Bg)) g.FillRectangle(b0, r);
                return;
            }
            using (SolidBrush b = new SolidBrush(Color.FromArgb(242, 244, 249))) g.FillRectangle(b, r);

            float w = r.Width, h = r.Height;
            float rr = Math.Max(w, h);
            Blob(g, r.X + w * 0.10f, r.Y + h * 0.04f, rr * 0.62f, Color.FromArgb(120, 168, 232), 0.34f);
            Blob(g, r.X + w * 0.94f, r.Y + h * 0.14f, rr * 0.50f, Color.FromArgb(186, 168, 240), 0.30f);
            Blob(g, r.X + w * 0.16f, r.Y + h * 0.96f, rr * 0.55f, Color.FromArgb(150, 222, 190), 0.22f);
            Blob(g, r.X + w * 0.90f, r.Y + h * 0.90f, rr * 0.46f, Color.FromArgb(255, 214, 176), 0.20f);

            // 四周轻微压暗，玻璃才有"浮起来"的参照
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(r.X + w * 0.5f - rr * 0.85f, r.Y + h * 0.42f - rr * 0.85f, rr * 1.7f, rr * 1.7f);
                using (PathGradientBrush pb = new PathGradientBrush(p))
                {
                    pb.CenterColor = Color.Transparent;
                    pb.SurroundColors = new Color[] { Color.FromArgb(26, 0, 0, 0) };
                    pb.FocusScales = new PointF(0.55f, 0.55f);
                    g.FillRectangle(pb, r);
                }
            }
        }

        /// <summary>柔和光斑：同心圆叠 alpha，GDI+ 没有模糊就用这个逼近</summary>
        static void Blob(Graphics g, float cx, float cy, float rad, Color c, float strength)
        {
            int steps = 14;
            for (int i = 0; i < steps; i++)
            {
                float t = 1f - i / (float)steps;          // 外圈淡、内圈浓
                float rr2 = rad * t;
                int a = (int)(strength * 16 * (1f - t * 0.55f));
                if (a <= 0) continue;
                using (SolidBrush b = new SolidBrush(Color.FromArgb(a, c.R, c.G, c.B)))
                    g.FillEllipse(b, cx - rr2, cy - rr2, rr2 * 2, rr2 * 2);
            }
        }

        // ---------------- 玻璃本体 ----------------

        /// <summary>把父容器在自身位置重画一遍（玻璃必须透出下面的东西）</summary>
        public static void PaintParentUnder(Control c, Graphics g)
        {
            if (Flat) return;
            GlassBridge.PaintUnder(c, g);
        }

        /// <summary>
        /// 画一块玻璃。kind：0 玻璃面 / 1 内嵌（输入框、空槽） / 2 彩色实心（主按钮、语义色）
        /// 调用前必须已经把身下的东西画好（PaintParentUnder 或父级自绘）。
        /// </summary>
        public static void Fill(Graphics g, RectangleF r, float rad, Color tint, int kind)
        {
            if (r.Width <= 2f || r.Height <= 2f) return;
            if (Flat) { FlatFill(g, r, rad, tint, kind); return; }
            Ui.Smooth(g);
            float k = AlphaK;
            float w = r.Width, h = r.Height;

            using (GraphicsPath p = Ui.Round(r, rad))
            {
                GraphicsState saved = g.Save();
                g.SetClip(p, CombineMode.Intersect);

                if (kind == 1)
                {
                    // 内嵌：比周围暗，顶边压一点暗影，看起来是"挖进去"的
                    Color basec = Color.FromArgb(237, 238, 243);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y - 1, w, h + 2), A(basec, 0.92f), A(basec, 0.76f), 90f))
                        g.FillRectangle(b, r);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y - 1, w, Math.Max(6f, h * 0.18f) + 2), Color.FromArgb(56, 0, 0, 0), Color.Transparent, 90f))
                        g.FillRectangle(b, r.X, r.Y, w, Math.Max(6f, h * 0.18f));
                }
                else if (kind == 2)
                {
                    // 彩色：本色打底，顶部加一层白，底部压暗，跟玻璃同一套光照
                    Color top = Lerp(tint, Color.White, 0.10f);
                    Color bot = Lerp(tint, Color.Black, 0.16f);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y - 1, w, h + 2), top, bot, 90f))
                        g.FillRectangle(b, r);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y - 1, w, Math.Max(8f, h * 0.55f) + 2), A(Color.White, 0.20f * Math.Min(1f, k)), Color.Transparent, 90f))
                        g.FillRectangle(b, r.X, r.Y, w, Math.Max(8f, h * 0.55f));
                }
                else if (kind == 3)
                {
                    // 着色玻璃：tint 自带 alpha 决定浓度（状态胶囊、选中行）
                    float baseA = (tint.A / 255f) * Math.Min(1.35f, Math.Max(0.6f, k));
                    Color topc = Lerp(tint, Color.White, 0.12f);
                    Color botc = Lerp(tint, Color.Black, 0.08f);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y - 1, w, h + 2), A(topc, Math.Min(1f, baseA)), A(botc, Math.Min(1f, baseA * 0.82f)), 90f))
                        g.FillRectangle(b, r);
                }
                else
                {
                    // 玻璃面：白色体积渐变（浅色系统里就是白玻璃，深色底靠 tint 着色）
                    Color topc = tint.A == 0 ? Color.White : Lerp(tint, Color.White, 0.06f);
                    Color botc = tint.A == 0 ? Color.FromArgb(238, 243, 251) : tint;
                    float ta = Math.Min(1f, 0.80f * k), ba = Math.Min(1f, 0.63f * k);
                    using (LinearGradientBrush b = new LinearGradientBrush(
                        new RectangleF(r.X, r.Y - 1, w, h + 2), A(topc, ta), A(botc, ba), 90f))
                        g.FillRectangle(b, r);
                }

                // 镜面高光：左上受光，椭圆（径向渐变），这是"玻璃感"的关键
                using (GraphicsPath hp = new GraphicsPath())
                {
                    float hr = w * 0.62f;
                    hp.AddEllipse(r.X + w * 0.20f - hr, r.Y + h * 0.02f - hr * 0.55f, hr * 2, hr * 1.1f);
                    using (PathGradientBrush pb = new PathGradientBrush(hp))
                    {
                        pb.CenterPoint = new PointF(r.X + w * 0.20f, r.Y + h * 0.02f);
                        pb.CenterColor = A(Color.White, (kind == 2 ? 0.18f : 0.34f) * Math.Min(1f, k));
                        pb.SurroundColors = new Color[] { Color.Transparent };
                        pb.FocusScales = new PointF(0.35f, 0.35f);
                        g.FillPath(pb, hp);
                    }
                }

                // 底部内阴影：玻璃压在内容上的暗边
                float sh = Math.Max(3f, h * 0.12f);
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new RectangleF(r.X, r.Bottom - sh, w, sh + 1), Color.Transparent, Color.FromArgb(46, 0, 0, 0), 90f))
                    g.FillRectangle(b, r.X, r.Bottom - sh, w, sh);

                g.Restore(saved);

                // 边缘 rim：上亮下暗，做出厚度（1px，不能跟着滑杆变）
                using (Pen pen = new Pen(Color.FromArgb(225, 255, 255, 255), 1.2f))
                    g.DrawPath(pen, p);
                GraphicsState s2 = g.Save();
                g.SetClip(new RectangleF(r.X - 2, r.Y + h * 0.5f, w + 4, h * 0.5f + 2));
                using (Pen pen = new Pen(Color.FromArgb(76, 0, 0, 0), 1.2f))
                    g.DrawPath(pen, p);
                g.Restore(s2);
            }
        }

        /// <summary>平铺材质：实心面 + 一条发丝描边，不透明、不放光，就是旧版的样子</summary>
        static void FlatFill(Graphics g, RectangleF r, float rad, Color tint, int kind)
        {
            Ui.Smooth(g);
            using (GraphicsPath p = Ui.Round(r, rad))
            {
                Color c;
                if (kind == 1) c = Color.FromArgb(242, 242, 247);          // 内嵌：浅灰凹陷
                else if (kind == 3) c = tint;                               // 着色面（状态胶囊、选中行）
                else if (kind == 2) c = tint;                               // 语义色（主按钮、开关轨道）
                else c = tint.A > 0 ? tint : Color.White;                    // 白面卡片
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(kind == 1 ? 14 : 9, 0, 0, 0), 1f)) g.DrawPath(pen, p);
            }
        }

        /// <summary>
        /// 普通控件在玻璃上要"透明底"：只清 Label / Panel 这类能自己让出背景的，
        /// 输入框、列表、进度条这类依赖自身底色的控件保持原样。
        /// </summary>
        public static void Clear(Control c)
        {
            if (c == null) return;
            if (c is TextBox || c is TextBoxBase || c is ListBox || c is ComboBox ||
                c is ProgressBar || c is ScrollBar || c is NumericUpDown) return;
            try { c.BackColor = Color.Transparent; } catch { }
        }

        /// <summary>改透明度档位后整窗重画（玻璃的体积层是按档位算的，必须重画）</summary>
        public static void RefreshAll(Control root)
        {
            if (root == null) return;
            foreach (Control c in root.Controls) RefreshAll(c);
            root.Invalidate(true);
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
    }

    /// <summary>
    /// 只有 Control 的派生类才能调用 InvokePaint / InvokePaintBackground（它们是 protected），
    /// 所以借这层壳把父容器的绘制请到玻璃控件的画布上。
    /// </summary>
    class GlassBridge : Control
    {
        public static void PaintUnder(Control self, Graphics g)
        {
            if (self.Parent == null) return;
            GraphicsState st = g.Save();
            g.TranslateTransform(-self.Left, -self.Top);
            Rectangle pr = new Rectangle(self.Left, self.Top, self.Width, self.Height);
            PaintEventArgs pe = new PaintEventArgs(g, pr);
            new GlassBridge().Repaint(self.Parent, pe);
            g.Restore(st);
        }

        void Repaint(Control p, PaintEventArgs pe)
        {
            InvokePaintBackground(p, pe);
            InvokePaint(p, pe);
        }
    }
}
