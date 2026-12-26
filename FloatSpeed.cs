using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 悬浮速度条：无边框、置顶的小窗，显示代理实时速度。
    /// 拖动可移动，双击或右键可隐藏；透明度、大小、文字颜色由设置页控制。
    /// </summary>
    public class FloatSpeedForm : Form
    {
        double val = 0;
        Color txtColor = Color.White;
        bool dragging = false;
        Point dragAt = Point.Empty;
        Point dragFrom = Point.Empty;

        public event EventHandler DragEnded;
        public event EventHandler HideRequested;
        public event EventHandler SizeChangedByUser;

        int boxW = 0, boxH = 0;      // 用户按 Alt 拖出来的宽高，0=按百分比算
        bool resizing = false;

        public FloatSpeedForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(22, 24, 28);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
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
        public void ApplyLook(int sizePct, int opacityPct, Color txt)
        {
            ApplyLook(sizePct, opacityPct, txt, 0, 0);
        }

        public void ApplyLook(int sizePct, int opacityPct, Color txt, int fixedW, int fixedH)
        {
            txtColor = txt;
            if (sizePct < 70) sizePct = 70;
            if (sizePct > 160) sizePct = 160;
            double s = sizePct / 100.0;
            int w = (int)Math.Round(Ui.Z(156) * s);
            int h = (int)Math.Round(Ui.Z(62) * s);
            boxW = fixedW; boxH = fixedH;
            if (boxW > 0) w = boxW;
            if (boxH > 0) h = boxH;
            if (w < 96) w = 96;
            if (h < 42) h = 42;
            if (Width != w || Height != h) Size = new Size(w, h);
            int o = opacityPct;
            if (o < 30) o = 30;
            if (o > 100) o = 100;
            Opacity = o / 100.0;
            RoundCorners();
            Invalidate();
        }

        void RoundCorners()
        {
            try
            {
                float rad = Math.Max(6f, Height * 0.22f);
                using (GraphicsPath p = Ui.Round(new RectangleF(0, 0, Width, Height), rad))
                    Region = new Region(p);
            }
            catch { }
        }

        public void SetSpeed(double kb)
        {
            if (kb < 0) kb = 0;
            if (Math.Abs(kb - val) < 1 && val != 0) return;
            val = kb;
            Invalidate();
        }

        public static string SpeedText(double kb)
        {
            if (kb >= 1024 * 1024) return (kb / 1024 / 1024).ToString("0.0") + "M";
            if (kb >= 1024) return (kb / 1024).ToString("0.0") + "M";
            return Math.Round(kb).ToString("0");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            RectangleF all = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath p = Ui.Round(all, Math.Max(6f, Height * 0.22f)))
            {
                using (LinearGradientBrush lg = new LinearGradientBrush(all, Color.FromArgb(255, 28, 31, 37), Color.FromArgb(255, 13, 14, 17), 90f))
                    g.FillPath(lg, p);
                using (Pen pen = new Pen(Color.FromArgb(58, 255, 255, 255), 1f)) g.DrawPath(pen, p);
            }

            string num = SpeedText(val);
            string unit = (val >= 1024) ? "MB/s" : "KB/s";
            float bigPt = Math.Max(9f, Height * 0.38f * 0.75f);
            float smallPt = Math.Max(6f, Height * 0.20f * 0.75f);
            using (Font fb = new Font("Microsoft YaHei UI", bigPt, FontStyle.Bold, GraphicsUnit.Point))
            using (Font fs = new Font("Microsoft YaHei UI", smallPt, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush bb = new SolidBrush(txtColor))
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(185, txtColor)))
            {
                SizeF nb = g.MeasureString(num, fb);
                SizeF ub = g.MeasureString(unit, fs);
                float gap = Math.Max(2f, Height * 0.05f);
                float total = nb.Width + gap + ub.Width;
                float x0 = (Width - total) / 2f;
                if (x0 < 8f) x0 = 8f;
                float ny = (Height - nb.Height) / 2f + Height * 0.02f;
                g.DrawString(num, fb, bb, x0, ny);
                // 单位跟数字底部对齐，读起来是一行「120 KB/s」而不是上下两截
                float uy = ny + nb.Height - ub.Height - Height * 0.10f;
                g.DrawString(unit, fs, sb, x0 + nb.Width + gap, uy);
            }
        }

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

        int dragW = 0, dragH = 0;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (resizing)
            {
                Point now = Cursor.Position;
                int w = dragW + (now.X - dragAt.X);
                int h = dragH + (now.Y - dragAt.Y);
                if (w < 96) w = 96;
                if (h < 42) h = 42;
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
        void SnapToEdge()
        {
            try
            {
                Rectangle wa = Screen.FromControl(this).WorkingArea;
                int th = Ui.Z(30);          // 距边 30 以内就吸过去
                int gap = Ui.Z(14);         // 吸附后离边留一点空隙，不贴死
                int x = Left, y = Top;
                if (Math.Abs(x - wa.Left) <= th) x = wa.Left + gap;
                if (Math.Abs(wa.Right - (x + Width)) <= th) x = wa.Right - Width - gap;
                if (Math.Abs(y - wa.Top) <= th) y = wa.Top + gap;
                if (Math.Abs(wa.Bottom - (y + Height)) <= th) y = wa.Bottom - Height - gap;
                if (x < wa.Left + 2) x = wa.Left + 2;
                if (y < wa.Top + 2) y = wa.Top + 2;
                if (x + Width > wa.Right - 2) x = wa.Right - Width - 2;
                if (y + Height > wa.Bottom - 2) y = wa.Bottom - Height - 2;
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
                return cp;
            }
        }
    }
}
