using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 悬浮速度条：无边框、置顶的小窗，显示代理实时速度。
    /// 用带 Alpha 的分层窗口（UpdateLayeredWindow）绘制，圆角是逐像素抗锯齿的，
    /// 不会再出现一圈台阶式的锯齿。拖动可移动，双击/右键可隐藏。
    /// </summary>
    public class FloatSpeedForm : Form
    {
        double val = 0;
        Color txtColor = Color.White;
        int opacityPct = 100;
        bool dragging = false;
        Point dragAt = Point.Empty;
        Point dragFrom = Point.Empty;

        public event EventHandler DragEnded;
        public event EventHandler HideRequested;
        public event EventHandler SizeChangedByUser;

        int boxW = 0, boxH = 0;      // 用户按 Alt 拖出来的宽高，0=按百分比算
        bool resizing = false;
        int dragW = 0, dragH = 0;

        Bitmap back;                 // 离屏画布，画完再推到分层窗口

        public FloatSpeedForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("隐藏悬浮窗", null, delegate { RaiseHide(); });
            ContextMenuStrip = menu;
            Cursor = Cursors.SizeAll;
        }

        void RaiseHide()
        {
            if (HideRequested != null) HideRequested(this, EventArgs.Empty);
        }

        /// <summary>按设置调整尺寸、透明度和文字颜色。</summary>
        public void ApplyLook(int sizePct, int opacityPct0, Color txt)
        {
            ApplyLook(sizePct, opacityPct0, txt, 0, 0);
        }

        public void ApplyLook(int sizePct, int opacityPct0, Color txt, int fixedW, int fixedH)
        {
            txtColor = txt;
            if (sizePct < 40) sizePct = 40;
            if (sizePct > 160) sizePct = 160;
            double s = sizePct / 100.0;
            int w = (int)Math.Round(Ui.Z(156) * s);
            int h = (int)Math.Round(Ui.Z(62) * s);
            boxW = fixedW; boxH = fixedH;
            if (boxW > 0) w = boxW;
            if (boxH > 0) h = boxH;
            if (w < 60) w = 60;
            if (h < 26) h = 26;
            if (Width != w || Height != h) Size = new Size(w, h);
            int o = opacityPct0;
            if (o < 30) o = 30;
            if (o > 100) o = 100;
            opacityPct = o;
            ClampOnScreen();   // 改完大小别跑出屏幕
            Render();
        }

        public void SetSpeed(double kb)
        {
            if (kb < 0) kb = 0;
            if (Math.Abs(kb - val) < 1 && val != 0) return;
            val = kb;
            Render();
        }

        public static string SpeedText(double kb)
        {
            if (kb >= 1024 * 1024) return (kb / 1024 / 1024).ToString("0.0") + "M";
            if (kb >= 1024) return (kb / 1024).ToString("0.0") + "M";
            return Math.Round(kb).ToString("0");
        }

        // ---------------- 绘制 ----------------

        void Render()
        {
            try
            {
                if (Width <= 0 || Height <= 0) return;
                if (back == null || back.Width != Width || back.Height != Height)
                {
                    if (back != null) back.Dispose();
                    back = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
                }
                using (Graphics g = Graphics.FromImage(back))
                {
                    g.Clear(Color.Transparent);
                    Ui.Smooth(g);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    DrawContent(g);
                }
                PushLayered();
            }
            catch { }
        }

        void DrawContent(Graphics g)
        {
            float rad = Math.Max(5f, Height * 0.22f);
            RectangleF all = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath p = Ui.Round(all, rad))
            {
                // 白底：上白下浅灰的渐变，配一圈淡淡的边，放在任何壁纸上都干净
                using (LinearGradientBrush lg = new LinearGradientBrush(all, Color.FromArgb(255, 255, 255, 255), Color.FromArgb(255, 240, 242, 245), 90f))
                    g.FillPath(lg, p);
                using (Pen pen = new Pen(Color.FromArgb(46, 0, 0, 0), 1f)) g.DrawPath(pen, p);
            }

            // 白底上白字看不见，自动换成深色字（用户选的颜色本身够深就照用）
            Color ink = txtColor;
            int lum = (txtColor.R * 299 + txtColor.G * 587 + txtColor.B * 114) / 1000;
            if (lum > 190) ink = Color.FromArgb(255, 28, 30, 34);

            string num = SpeedText(val);
            string unit = (val >= 1024) ? "MB/s" : "KB/s";
            float bigPt = Math.Max(7f, Height * 0.38f * 0.75f);
            float smallPt = Math.Max(5f, Height * 0.20f * 0.75f);
            using (Font fb = new Font("Microsoft YaHei UI", bigPt, FontStyle.Bold, GraphicsUnit.Point))
            using (Font fs = new Font("Microsoft YaHei UI", smallPt, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush bb = new SolidBrush(ink))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(185, ink)))
            {
                SizeF nb = g.MeasureString(num, fb);
                SizeF ub = g.MeasureString(unit, fs);
                float gap = Math.Max(2f, Height * 0.05f);
                float total = nb.Width + gap + ub.Width;
                float x0 = (Width - total) / 2f;
                if (x0 < 4f) x0 = 4f;
                float ny = (Height - nb.Height) / 2f + Height * 0.02f;
                g.DrawString(num, fb, bb, x0, ny);
                // 单位跟数字底部对齐，读起来是一行「120 KB/s」而不是上下两截
                float uy = ny + nb.Height - ub.Height - Height * 0.10f;
                g.DrawString(unit, fs, sb, x0 + nb.Width + gap, uy);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 画面已经在 Render() 里推到分层窗口，这里不再走 GDI 绘制，免得盖出硬边
            if (back == null) Render();
        }

        // ---------------- 分层窗口 ----------------

        const int ULW_ALPHA = 0x00000002;
        const byte AC_SRC_OVER = 0x00;
        const byte AC_SRC_ALPHA = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx; public int cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);

        void PushLayered()
        {
            if (back == null || !IsHandleCreated) return;
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero;
            try
            {
                hBmp = back.GetHbitmap(Color.FromArgb(0));
                oldBmp = SelectObject(memDc, hBmp);

                POINT dst = new POINT(); dst.X = Left; dst.Y = Top;
                SIZE sz = new SIZE(); sz.cx = Width; sz.cy = Height;
                POINT src = new POINT();
                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.BlendOp = AC_SRC_OVER;
                bf.BlendFlags = 0;
                bf.SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, opacityPct * 255 / 100));
                bf.AlphaFormat = AC_SRC_ALPHA;

                UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, memDc, ref src, 0, ref bf, ULW_ALPHA);
            }
            finally
            {
                if (oldBmp != IntPtr.Zero) SelectObject(memDc, oldBmp);
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Render();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Render();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Render();
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            PushLayered();
        }

        // ---------------- 交互 ----------------

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragAt = Cursor.Position;
                Capture = true;   // 鼠标可能在拖动中跑出小窗，抓住它才不会拖一半就断
                dragFrom = Location;
                // 按住 Alt 拖动 = 调整大小，可以任意改宽窄（跟很多播放器一样）
                if ((ModifierKeys & Keys.Alt) == Keys.Alt)
                {
                    resizing = true;
                    dragW = Width;
                    dragH = Height;
                }
                else
                {
                    dragging = true;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (resizing)
            {
                Point now = Cursor.Position;
                int w = dragW + (now.X - dragAt.X);
                int h = dragH + (now.Y - dragAt.Y);
                if (w < 60) w = 60;
                if (h < 26) h = 26;
                if (w > 900) w = 900;
                if (h > 420) h = 420;
                Size = new Size(w, h);
            }
            else if (dragging)
            {
                Point now = Cursor.Position;
                Location = new Point(dragFrom.X + (now.X - dragAt.X), dragFrom.Y + (now.Y - dragAt.Y));
            }
            base.OnMouseMove(e);
        }

        /// <summary>
        /// 松手时自动贴边：靠屏幕四边一定距离内就吸到边上，并保证整条悬浮窗都在屏幕内。
        /// 拖着走一路不会一抖一抖地跳，只有松手才吸。
        /// </summary>
        /// <summary>只把整窗夹在屏幕内，不吸附（改尺寸、启动时用，免得窗口一半在屏幕外）。</summary>
        public void ClampOnScreen()
        {
            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int x = Left, y = Top;
                if (x + Width > wa.Right) x = wa.Right - Width;
                if (y + Height > wa.Bottom) y = wa.Bottom - Height;
                if (x < wa.Left) x = wa.Left;
                if (y < wa.Top) y = wa.Top;
                if (x != Left || y != Top) Location = new Point(x, y);
            }
            catch { }
        }

        void SnapToEdge()
        {
            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int th = Ui.Z(30);          // 距边 30 以内就吸过去
                int x = Left, y = Top;
                // 吸附就吸到底，和屏幕边严丝合缝，不留空隙
                if (Math.Abs(x - wa.Left) <= th) x = wa.Left;
                if (Math.Abs(wa.Right - (x + Width)) <= th) x = wa.Right - Width;
                if (Math.Abs(y - wa.Top) <= th) y = wa.Top;
                if (Math.Abs(wa.Bottom - (y + Height)) <= th) y = wa.Bottom - Height;
                if (x < wa.Left) x = wa.Left;
                if (y < wa.Top) y = wa.Top;
                if (x + Width > wa.Right) x = wa.Right - Width;
                if (y + Height > wa.Bottom) y = wa.Bottom - Height;
                if (x != Left || y != Top) Location = new Point(x, y);
            }
            catch { }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            Capture = false;
            if (resizing)
            {
                resizing = false;
                boxW = Width;
                boxH = Height;
                SnapToEdge();
                if (SizeChangedByUser != null) SizeChangedByUser(this, EventArgs.Empty);
            }
            if (dragging)
            {
                dragging = false;
                SnapToEdge();
                if (DragEnded != null) DragEnded(this, EventArgs.Empty);
            }
            base.OnMouseUp(e);
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            RaiseHide();
            base.OnDoubleClick(e);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE：点它不抢焦点
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW：不占 Alt+Tab
                cp.ExStyle |= 0x00080000; // WS_EX_LAYERED：逐像素 Alpha，圆角才没有锯齿
                return cp;
            }
        }
    }
}
