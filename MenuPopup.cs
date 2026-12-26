using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 和主界面同一套视觉的右键菜单：白色圆角卡片 + 柔和阴影 + 强调色悬停。
    /// 用分层窗口（UpdateLayeredWindow）逐像素 Alpha 绘制，圆角没有锯齿，
    /// 不用系统自带的灰色 ContextMenuStrip，免得和整体风格打架。
    /// </summary>
    class MenuPopup : Form
    {
        class Item
        {
            public string Text;
            public string Note;        // 右侧浅色说明，如「不参与自动选择」
            public bool Sep;
            public bool Danger;        // 删除这类不可逆操作，悬停用红色
            public Color Dot = Color.Empty;
            public EventHandler OnClick;
        }

        List<Item> items = new List<Item>();
        Bitmap back;      // 绘制缓冲（非预乘 ARGB，GDI+ 文字/阴影都正常）
        Bitmap layer;     // 交给 UpdateLayeredWindow 的预乘副本，否则半透明像素被再亮一次，字就发虚
        int hover = -1;
        int itemH, cardW, cardH, shadow, padL, padR, padT, sepH;
        Font fMain, fNote;

        public MenuPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.White;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        public MenuPopup Add(string text, EventHandler onClick)
        {
            Item it = new Item(); it.Text = text; it.OnClick = onClick; items.Add(it); return this;
        }

        public MenuPopup Add(string text, string note, Color dot, bool danger, EventHandler onClick)
        {
            Item it = new Item();
            it.Text = text; it.Note = note; it.Dot = dot; it.Danger = danger; it.OnClick = onClick;
            items.Add(it);
            return this;
        }

        public MenuPopup Sep()
        {
            Item it = new Item(); it.Sep = true; items.Add(it); return this;
        }

        // ---------------- 尺寸与布局 ----------------

        void Measure()
        {
            shadow = Ui.Z(10);
            padT = Ui.Z(6);
            padL = Ui.Z(14);
            padR = Ui.Z(14);
            itemH = Ui.Z(34);
            sepH = Ui.Z(9);
            fMain = Ui.F(10.2f, true);
            fNote = Ui.F(8.6f, false);

            float w = 0;
            int h = padT * 2;
            using (Bitmap mb = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(mb))
            using (StringFormat sf = StringFormat.GenericTypographic)
            {
                foreach (Item it in items)
                {
                    if (it.Sep) { h += sepH; continue; }
                    float tw = g.MeasureString(it.Text, fMain, 4000, sf).Width + Ui.Z(10);
                    if (it.Dot != Color.Empty) tw += Ui.Z(16);
                    float nw = string.IsNullOrEmpty(it.Note) ? 0f : g.MeasureString(it.Note, fNote, 4000, sf).Width + Ui.Z(18);
                    if (tw + nw > w) w = tw + nw;
                    h += itemH;
                }
            }
            cardW = (int)Math.Ceiling(w) + padL + padR;
            if (cardW < Ui.Z(190)) cardW = Ui.Z(190);
            cardH = h;
            Size = new Size(cardW + shadow * 2, cardH + shadow * 2);
        }

        // ---------------- 绘制 ----------------

        static GraphicsPath Round(RectangleF r, float rad)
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

        void Render()
        {
            if (cardW <= 0) Measure();
            if (back != null) { back.Dispose(); back = null; }
            back = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(back))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                RectangleF card = new RectangleF(shadow, shadow, cardW, cardH);
                float rad = Ui.Z(12);

                // 阴影：往外叠几层半透明圆角矩形，近似高斯模糊
                for (int k = Ui.Z(7); k >= 1; k--)
                {
                    RectangleF sr = new RectangleF(card.X - k, card.Y - k + Ui.Z(2), card.Width + k * 2, card.Height + k * 2);
                    using (GraphicsPath sp = Round(sr, rad + k))
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(k <= 2 ? 12 : 7, 0, 0, 0)))
                        g.FillPath(sb, sp);
                }

                using (GraphicsPath cp = Round(card, rad))
                {
                    using (SolidBrush b = new SolidBrush(Color.White)) g.FillPath(b, cp);
                    using (Pen p = new Pen(Color.FromArgb(255, 232, 234, 239), 1f)) g.DrawPath(p, cp);
                }

                // 细高光边，让白卡不那么平
                using (GraphicsPath hp = Round(new RectangleF(card.X + 1, card.Y + 1, card.Width - 2, card.Height - 2), rad - 1))
                using (Pen p2 = new Pen(Color.FromArgb(140, 255, 255, 255), 1f))
                    g.DrawPath(p2, hp);

                float y = shadow + padT;
                for (int i = 0; i < items.Count; i++)
                {
                    Item it = items[i];
                    if (it.Sep)
                    {
                        using (Pen p = new Pen(Color.FromArgb(255, 236, 237, 242), 1f))
                            g.DrawLine(p, card.X + Ui.Z(10), y + sepH / 2f, card.Right - Ui.Z(10), y + sepH / 2f);
                        y += sepH;
                        continue;
                    }

                    RectangleF row = new RectangleF(card.X + Ui.Z(5), y, card.Width - Ui.Z(10), itemH);
                    if (i == hover)
                    {
                        Color tint = it.Danger ? Ui.Red : Ui.Accent;
                        using (GraphicsPath rp = Round(row, Ui.Z(8)))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(it.Danger ? 20 : 24, tint)))
                            g.FillPath(b, rp);
                    }

                    Color fg = i == hover ? (it.Danger ? Ui.Red : Ui.Accent) : Ui.Txt;
                    float tx = row.X + Ui.Z(11);
                    if (it.Dot != Color.Empty)
                    {
                        using (SolidBrush db = new SolidBrush(it.Dot))
                            g.FillEllipse(db, tx, y + itemH / 2f - Ui.Z(3), Ui.Z(6), Ui.Z(6));
                        tx += Ui.Z(14);
                    }
                    // 文字用 GDI+ 画（和主界面 Ui.Text 同一套抗锯齿），预乘位图上边缘的 Alpha 才正确，
                    // 不会像 GDI 那样在分层窗口里发虚
                    using (StringFormat sf = StringFormat.GenericTypographic)
                    using (SolidBrush fb = new SolidBrush(fg))
                    {
                        sf.FormatFlags |= StringFormatFlags.NoWrap;
                        float th = g.MeasureString(it.Text, fMain, 4000, sf).Height;
                        g.DrawString(it.Text, fMain, fb, tx, y + (itemH - th) / 2f);
                    }

                    if (!string.IsNullOrEmpty(it.Note))
                    {
                        using (StringFormat nf = StringFormat.GenericTypographic)
                        using (SolidBrush nb = new SolidBrush(Color.FromArgb(235, Ui.Sub)))
                        {
                            nf.FormatFlags |= StringFormatFlags.NoWrap;
                            SizeF ns = g.MeasureString(it.Note, fNote, 4000, nf);
                            g.DrawString(it.Note, fNote, nb,
                                row.Right - Ui.Z(12) - ns.Width, y + (itemH - ns.Height) / 2f);
                        }
                    }
                    y += itemH;
                }
            }
            layer = Premultiply(back);
            PushLayered();
        }

        /// <summary>ARGB → 预乘 ARGB。UpdateLayeredWindow 按预乘解释像素，
        /// 直接喂非预乘位图时文字边缘会被再亮一遍，看起来发虚发糊。</summary>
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
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW：不占 Alt+Tab
                cp.ExStyle |= 0x00080000; // WS_EX_LAYERED：逐像素 Alpha，圆角才没有锯齿
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (back != null) PushLayered();
        }

        protected override void OnPaint(PaintEventArgs e) { /* 全部走分层窗口 */ }

        // ---------------- 交互 ----------------

        int IndexAt(int y)
        {
            float cur = shadow + padT;
            for (int i = 0; i < items.Count; i++)
            {
                float h = items[i].Sep ? sepH : itemH;
                if (!items[i].Sep && y >= cur && y < cur + h) return i;
                cur += h;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = IndexAt(e.Y);
            if (idx != hover) { hover = idx; Render(); }
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hover != -1) { hover = -1; Render(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            int idx = IndexAt(e.Y);
            if (e.Button == MouseButtons.Left && idx >= 0 && idx < items.Count)
            {
                EventHandler h = items[idx].OnClick;
                Close();
                if (h != null) { try { h(this, EventArgs.Empty); } catch { } }
                return;
            }
            if (e.Button == MouseButtons.Right) { Close(); return; }
            base.OnMouseUp(e);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            Close();       // 点到别处自动收起
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (back != null) { back.Dispose(); back = null; }
                if (layer != null) { layer.Dispose(); layer = null; }
            }
            base.Dispose(disposing);
        }

        /// <summary>在屏幕坐标 pt 处弹出（会自动避开屏幕边缘）</summary>
        public void ShowAt(Point pt)
        {
            Measure();
            Point p = pt;
            if (IsHandleCreated && p == Location) { }
            Location = p;
            Render();
            // 先摆好位置再显示：分层窗口在 move 之后要重推一次位图，否则会先闪在旧位置
            Rectangle scr = Screen.FromPoint(pt).WorkingArea;
            int x = pt.X, y = pt.Y;
            if (x + Width > scr.Right) x = scr.Right - Width;
            if (y + Height > scr.Bottom) y = scr.Bottom - Height;
            if (x < scr.Left) x = scr.Left;
            if (y < scr.Top) y = scr.Top;
            Location = new Point(x, y);
            Show();
            Activate();
            PushLayered();
        }
    }
}
