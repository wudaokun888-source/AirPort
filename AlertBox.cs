using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 和主界面同一套视觉的提示框：白色圆角卡片 + 柔和阴影 + 一个蓝色主按钮。
    /// 用分层窗口（UpdateLayeredWindow）逐像素 Alpha 绘制，圆角没有锯齿；
    /// 不再用系统的灰色 MessageBox，免得和整体风格打架。
    /// </summary>
    class AlertBox : Form
    {
        public enum Kind { Info, Warn, Question }

        string title, message, okText, cancelText;
        Kind kind = Kind.Info;
        Bitmap back;      // 绘制缓冲（非预乘）
        Bitmap layer;     // 预乘副本
        int cardW, cardH, shadow, pad;
        int btnH, btnW, btnY, okX, cancelX;
        int hover = -1;   // 0 = 取消/次按钮，1 = 主按钮
        Font fTitle, fBody, fBtn;
        float msgH;

        public AlertBox(string text, string caption, Kind k, string ok, string cancel)
        {
            message = text == null ? "" : text;
            title = string.IsNullOrEmpty(caption) ? "AirPort" : caption;
            kind = k;
            okText = string.IsNullOrEmpty(ok) ? "好" : ok;
            cancelText = cancel;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.White;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Measure();
        }

        // ---------------- 尺寸 ----------------

        void Measure()
        {
            shadow = Ui.Z(14);
            pad = Ui.Z(22);
            btnH = Ui.Z(36);
            btnW = Ui.Z(92);
            fTitle = Ui.F(12f, true);
            fBody = Ui.F(9.5f, false);
            fBtn = Ui.F(9.5f, true);

            int innerMax = Ui.Z(400);
            float textW = innerMax;
            using (Bitmap mb = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(mb))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                // 先按不折行量一遍：短句就按文字宽度收窄卡片，长句统一用最大宽度，
                // 免得长文案被挤成又高又窄的一条。默认 StringFormat 才会折行，
                // GenericTypographic 不折行，不能拿来量正文。
                SizeF one = g.MeasureString(message.Replace("\r", "").Replace("\n", "  "), fBody);
                bool multi = message.IndexOf('\n') >= 0;
                if (!multi && one.Width + Ui.Z(2) < innerMax) textW = one.Width + Ui.Z(10);
                SizeF sz = g.MeasureString(message, fBody, Math.Max(Ui.Z(120), (int)Math.Ceiling(textW)));
                // 收窄后如果被折成两行，说明宽度卡得太紧，干脆铺满最大宽度，别让短句断得难看
                if (sz.Height > one.Height * 1.45f)
                {
                    textW = innerMax;
                    sz = g.MeasureString(message, fBody, innerMax);
                }
                msgH = sz.Height;
            }

            cardW = (int)Math.Ceiling(textW) + pad * 2;
            if (cardW < Ui.Z(280)) cardW = Ui.Z(280);
            // 标题单行 + 正文 + 按钮行
            cardH = pad + Ui.Z(22) + Ui.Z(8) + (int)Math.Ceiling(msgH) + Ui.Z(20) + btnH + pad;
            Size = new Size(cardW + shadow * 2, cardH + shadow * 2);

            int by = shadow + cardH - pad - btnH;
            btnY = by;
            if (cancelText != null)
            {
                okX = shadow + cardW - pad - btnW;
                cancelX = okX - Ui.Z(10) - btnW;
            }
            else
            {
                okX = shadow + cardW - pad - btnW;
                cancelX = okX;
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------------- 绘制 ----------------

        void Render()
        {
            if (back != null) { back.Dispose(); back = null; }
            back = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(back))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                RectangleF card = new RectangleF(shadow, shadow, cardW, cardH);
                float rad = Ui.Z(14);

                for (int k = Ui.Z(8); k >= 1; k--)
                {
                    RectangleF sr = new RectangleF(card.X - k, card.Y - k + Ui.Z(3), card.Width + k * 2, card.Height + k * 2);
                    using (GraphicsPath sp = RoundRect(sr, rad + k))
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(k <= 2 ? 15 : 8, 0, 0, 0)))
                        g.FillPath(sb, sp);
                }

                using (GraphicsPath cp = RoundRect(card, rad))
                {
                    using (SolidBrush b = new SolidBrush(Color.White)) g.FillPath(b, cp);
                    using (Pen p = new Pen(Color.FromArgb(255, 231, 233, 238), 1f)) g.DrawPath(p, cp);
                }
                using (GraphicsPath hp = RoundRect(new RectangleF(card.X + 1, card.Y + 1, card.Width - 2, card.Height - 2), rad - 1))
                using (Pen p2 = new Pen(Color.FromArgb(140, 255, 255, 255), 1f))
                    g.DrawPath(p2, hp);

                float x = shadow + pad;
                float y = shadow + pad;

                // 标题（左侧一枚状态色小圆点）
                Color dot = kind == Kind.Warn ? Ui.Orange : (kind == Kind.Question ? Ui.Accent : Ui.Green);
                using (SolidBrush db = new SolidBrush(dot))
                    g.FillEllipse(db, x, y + Ui.Z(7), Ui.Z(7), Ui.Z(7));
                using (StringFormat sf = StringFormat.GenericTypographic)
                using (SolidBrush tb = new SolidBrush(Ui.Txt))
                {
                    sf.FormatFlags |= StringFormatFlags.NoWrap;
                    g.DrawString(title, fTitle, tb, x + Ui.Z(14), y);
                }

                // 正文
                RectangleF bodyR = new RectangleF(x, y + Ui.Z(22) + Ui.Z(8), cardW - pad * 2, msgH + Ui.Z(2));
                using (StringFormat bf = new StringFormat())
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(245, 60, 60, 67)))
                {
                    bf.Trimming = StringTrimming.None;
                    bf.FormatFlags = 0;
                    g.DrawString(message, fBody, bb, bodyR, bf);
                }

                // 按钮
                if (cancelText != null)
                    DrawButton(g, cancelX, btnY, btnW, btnH, cancelText, false, hover == 0);
                DrawButton(g, okX, btnY, btnW, btnH, okText, true, hover == 1);
            }

            if (layer != null) { layer.Dispose(); layer = null; }
            layer = Premultiply(back);
            PushLayered();
        }

        void DrawButton(Graphics g, int bx, int by, int bw, int bh, string text, bool primary, bool hot)
        {
            RectangleF r = new RectangleF(bx, by, bw, bh);
            float rad = Ui.Z(10);
            Color fill, fg;
            if (primary)
            {
                fill = hot ? Color.FromArgb(0, 104, 224) : Ui.Accent;
                fg = Color.White;
            }
            else
            {
                fill = hot ? Color.FromArgb(226, 226, 232) : Color.FromArgb(239, 239, 244);
                fg = Color.FromArgb(60, 60, 67);
            }
            using (GraphicsPath p = RoundRect(r, rad))
            using (SolidBrush b = new SolidBrush(fill))
                g.FillPath(b, p);

            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                using (SolidBrush tb = new SolidBrush(fg))
                    g.DrawString(text, fBtn, tb, r, sf);
            }
        }

        static Bitmap Premultiply(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            BitmapData sd = null, dd = null;
            try
            {
                sd = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                dd = dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                int bytes = Math.Abs(sd.Stride) * h;
                byte[] buf = new byte[bytes];
                Marshal.Copy(sd.Scan0, buf, 0, bytes);
                for (int i = 0; i + 3 < bytes; i += 4)
                {
                    int a = buf[i + 3];
                    if (a == 255) continue;
                    if (a == 0) { buf[i] = 0; buf[i + 1] = 0; buf[i + 2] = 0; continue; }
                    buf[i] = (byte)(buf[i] * a / 255);
                    buf[i + 1] = (byte)(buf[i + 1] * a / 255);
                    buf[i + 2] = (byte)(buf[i + 2] * a / 255);
                }
                Marshal.Copy(buf, 0, dd.Scan0, bytes);
            }
            finally
            {
                if (sd != null) src.UnlockBits(sd);
                if (dd != null) dst.UnlockBits(dd);
            }
            return dst;
        }

        // ---------------- 分层窗口 ----------------

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }
        const int AC_SRC_OVER = 0;
        const int AC_SRC_ALPHA = 1;
        const int ULW_ALPHA = 2;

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
            if (layer == null || !IsHandleCreated) return;
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero;
            try
            {
                hBmp = layer.GetHbitmap(Color.FromArgb(0));
                oldBmp = SelectObject(memDc, hBmp);
                POINT dst = new POINT(); dst.X = Left; dst.Y = Top;
                SIZE sz = new SIZE(); sz.cx = Width; sz.cy = Height;
                POINT src = new POINT();
                BLENDFUNCTION bf = new BLENDFUNCTION();
                bf.BlendOp = AC_SRC_OVER; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = AC_SRC_ALPHA;
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, memDc, ref src, 0, ref bf, ULW_ALPHA);
            }
            finally
            {
                if (oldBmp != IntPtr.Zero) SelectObject(memDc, oldBmp);
                if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
                DeleteDC(memDc); ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // 不占 Alt+Tab
                cp.ExStyle |= 0x00080000; // 逐像素 Alpha
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Render();
            Activate();
        }

        protected override void OnPaint(PaintEventArgs e) { /* 全部走分层窗口 */ }

        // ---------------- 交互 ----------------

        int Hit(Point p)
        {
            Rectangle okR = new Rectangle(okX, btnY, btnW, btnH);
            Rectangle cancelR = new Rectangle(cancelX - Ui.Z(8), btnY, btnW + Ui.Z(8), btnH);
            if (okR.Contains(p)) return 1;
            if (cancelText != null && cancelR.Contains(p)) return 0;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h != hover) { hover = h; Render(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hover != -1) { hover = -1; Render(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h == 1) { DialogResult = DialogResult.OK; Close(); return; }
            if (h == 0) { DialogResult = DialogResult.Cancel; Close(); return; }
            base.OnMouseClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { DialogResult = DialogResult.OK; Close(); return; }
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return; }
            base.OnKeyDown(e);
        }

        // ---------------- 对外接口 ----------------

        /// <summary>提示框：只有一个「好」。</summary>
        public static void Show(IWin32Window owner, string text, string caption)
        {
            Show(owner, text, caption, Kind.Info);
        }

        public static void Show(IWin32Window owner, string text, string caption, Kind kind)
        {
            using (AlertBox d = new AlertBox(text, caption, kind, "好", null)) d.ShowDialog(owner);
        }

        /// <summary>确认框：返回 true 表示用户点了主按钮。</summary>
        public static bool Confirm(IWin32Window owner, string text, string caption, string okText, string cancelText)
        {
            using (AlertBox d = new AlertBox(text, caption, Kind.Question,
                okText == null ? "继续" : okText, cancelText == null ? "取消" : cancelText))
                return d.ShowDialog(owner) == DialogResult.OK;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Form owner = Owner;
            if (owner != null)
            {
                Rectangle o = owner.WindowState == FormWindowState.Minimized ? Screen.FromControl(owner).WorkingArea : owner.Bounds;
                Location = new Point(o.X + Math.Max(0, (o.Width - Width) / 2), o.Y + Math.Max(0, (o.Height - Height) / 2));
            }
            else
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
            }
        }
    }
}