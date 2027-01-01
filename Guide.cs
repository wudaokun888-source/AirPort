// AirPort 使用说明：首次安装、同意免责声明之后弹一次，讲清「自动获取免费节点 → 完全筛选要等多久 → 选节点开代理」
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPort
{
    static class Guide
    {
        const string RegPath = @"Software\AirPort";
        const string RegKey = "GuideSeen";

        public const string Title = "使用说明";
        public const string Sub = "三步上手，第一次自动获取约 6～10 分钟";

        public static readonly string[][] Steps =
        {
            new string[] { "自动获取免费节点", "打开就在扫描公开免费源：先粗筛、再精测，前 12 名再独占带宽复测一轮，只留下真能连上的节点。" },
            new string[] { "完全筛选默认开着", "默认走完全筛选，约 6～10 分钟，留下的可用节点最多；嫌慢可以在获取页切「快速筛选」，40～90 秒。" },
            new string[] { "选节点 · 开代理", "默认「自动选择」跟着最快的节点走、掉速自动切换；点「启用代理」把系统流量交给本地内核。" }
        };

        public const string Foot = "免费版每天 2 次获取、累计 30 分钟代理；会员不限次数时长，还能看悬浮窗实时速率。";

        /// <summary>使用说明是否还没看过（只弹一次）</summary>
        public static bool ShouldShow()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k == null) return true;
                    object v = k.GetValue(RegKey);
                    return v == null || Convert.ToInt32(v) != 1;
                }
            }
            catch { return false; } // 注册表读写异常就别打扰用户
        }

        public static void MarkSeen()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RegPath))
                    if (k != null) k.SetValue(RegKey, 1, RegistryValueKind.DWord);
            }
            catch { }
        }

        /// <summary>弹一次使用说明；返回 true 表示用户要现在就获取节点</summary>
        public static bool Show(IWin32Window owner, bool fetching)
        {
            MarkSeen();
            using (GuideForm f = new GuideForm(fetching))
                return f.ShowDialog(owner) == DialogResult.OK;
        }
    }

    /// <summary>使用说明窗口：与免责声明同一套白底圆角卡片，三步序号 + 主按钮直接开跑</summary>
    class GuideForm : Form
    {
        readonly bool fetching;
        readonly PillButton btnGo, btnLater;

        public GuideForm(bool fetchingNow)
        {
            fetching = fetchingNow;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = Guide.Title;
            Size = new Size(Ui.Z(620), Ui.Z(452));

            btnGo = new PillButton();
            btnGo.Text = fetching ? "查看获取进度" : "开始获取节点";
            btnGo.Style = PillButton.Kind.Primary;
            btnGo.Radius = 17f;   // 34 高的一半：iOS 胶囊
            btnGo.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(btnGo);

            btnLater = new PillButton();
            btnLater.Text = "稍后自己弄";
            btnLater.Style = PillButton.Kind.Gray;
            btnLater.Radius = 17f;
            btnLater.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnLater);

            MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) DragMove(); };

            Resize += delegate { SetRoundRegion(); LayoutChildren(); };
            SetRoundRegion();
            LayoutChildren();
        }

        void SetRoundRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath p = new GraphicsPath())
            {
                float d = Ui.Z(14) * 2f;
                RectangleF r = new RectangleF(0, 0, Width, Height);
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                Region old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Rectangle o = Owner != null ? Owner.Bounds : Screen.PrimaryScreen.WorkingArea;
            Location = new Point(o.X + Math.Max(0, (o.Width - Width) / 2), o.Y + Math.Max(0, (o.Height - Height) / 2));
        }

        void DragMove()
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        void LayoutChildren()
        {
            int pad = Ui.Z(26);
            int btnH = Ui.Z(34);
            int btnW = Ui.Z(140);
            int y = ClientSize.Height - pad - btnH;
            btnGo.SetBounds(ClientSize.Width - pad - btnW, y, btnW, btnH);
            btnLater.SetBounds(ClientSize.Width - pad - btnW * 2 - Ui.Z(10), y, btnW, btnH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int pad = Ui.Z(26);
            int w = ClientSize.Width - pad * 2;
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, ClientRectangle);

            using (Font ft = Ui.F(12f, true))
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString(Guide.Title, ft, sb, pad, pad - Ui.Z(4));

            using (Font fs = Ui.F(8.6f, false))
            using (SolidBrush sb = new SolidBrush(Ui.Sub))
                g.DrawString(Guide.Sub, fs, sb, pad + 1, pad + Ui.Z(28));

            using (Pen p = new Pen(Ui.Line))
                g.DrawLine(p, pad, pad + Ui.Z(54), ClientSize.Width - pad, pad + Ui.Z(54));

            int y = pad + Ui.Z(70);
            int badge = Ui.Z(22);
            int textX = pad + badge + Ui.Z(12);
            int textW = ClientSize.Width - pad - textX;
            foreach (string[] s in Guide.Steps)
            {
                using (SolidBrush fb = new SolidBrush(Ui.Green))
                    g.FillEllipse(fb, pad, y, badge, badge);
                using (Font fn = Ui.F(8.4f, true))
                using (SolidBrush nb = new SolidBrush(Color.White))
                {
                    string n = (Array.IndexOf(Guide.Steps, s) + 1).ToString();
                    SizeF nz = g.MeasureString(n, fn);
                    g.DrawString(n, fn, nb, pad + (badge - nz.Width) / 2f, y + (badge - nz.Height) / 2f + Ui.Z(1));
                }

                using (Font fti = Ui.F(9.6f, true))
                using (SolidBrush tb = new SolidBrush(Ui.Txt))
                    g.DrawString(s[0], fti, tb, textX, y - Ui.Z(2));

                int descTop = y + Ui.Z(22);
                using (Font fd = Ui.F(8.8f, false))
                using (SolidBrush db = new SolidBrush(Ui.Sub))
                {
                    Size need = TextRenderer.MeasureText(g, s[1], fd, new Size(textW, int.MaxValue), TextFormatFlags.WordBreak);
                    g.DrawString(s[1], fd, db, new RectangleF(textX, descTop, textW, need.Height), StringFormat.GenericDefault);
                    y = descTop + need.Height + Ui.Z(16);
                }
            }

            using (Font ff = Ui.F(8.4f, false))
            using (SolidBrush fb2 = new SolidBrush(Ui.Sub))
            {
                Size need = TextRenderer.MeasureText(g, Guide.Foot, ff, new Size(w, int.MaxValue), TextFormatFlags.WordBreak);
                g.DrawString(Guide.Foot, ff, fb2, new RectangleF(pad, y + Ui.Z(8), w, need.Height), StringFormat.GenericDefault);
            }

            base.OnPaint(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }
}
