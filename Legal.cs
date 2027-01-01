// AirPort 免责声明 / 用户协议：首次启动必须同意，设置页可随时再看
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPort
{
    static class Legal
    {
        const string RegPath = @"Software\AirPort";
        const string RegKey = "LegalAccepted";

        public const string Title = "免责声明与用户协议";

        public const string Body =
            "一、软件性质\n" +
            "AirPort 是一款本地网络调试与代理客户端工具，只在你自己的电脑上运行。软件本身不提供、不销售、不运营任何网络线路、服务器或通信服务，也不代理、不转发、不存储任何用户的上网内容。\n\n" +
            "二、节点来源\n" +
            "软件内置的订阅地址均来自互联网上公开可访问的第三方免费分享源。这些节点的来源、质量、合法性由第三方负责，作者无法核实也不作任何保证；你可以自行添加、删除或关闭这些源。\n\n" +
            "三、合规使用\n" +
            "你应当在所在国家或地区法律法规允许的范围内使用本软件，并对自己的全部使用行为负责。不得利用本软件从事任何违法活动，包括但不限于：传播违法或侵权信息、侵犯他人隐私、攻击他人网络与系统、绕过依法应当遵守的网络管理措施。在中国大陆，未经电信主管部门批准擅自建立或使用跨境通信通道可能违反相关法律法规，是否使用、如何使用由你自行判断并承担全部后果。\n\n" +
            "四、会员费用\n" +
            "软件内的会员费用是软件技术服务费（对应本地加速、自动优选、分流规则、无限测速与技术支持等功能），不是任何网络接入服务、线路或流量的对价。\n\n" +
            "五、无担保与责任限制\n" +
            "本软件按“现状”提供，不对可用性、连续性、稳定性、适用性作任何明示或默示担保。因使用或无法使用本软件导致的任何直接或间接损失（含数据丢失、业务中断、第三方索赔），作者不承担赔偿责任。\n\n" +
            "六、其他\n" +
            "作者有权在不另行通知的情况下调整、暂停或终止软件的任何功能。若你不同意上述任一条款，请立即停止使用并卸载本软件。";

        public const string Summary =
            "本软件是本地网络调试与代理客户端工具，不提供也不销售任何网络线路或通信服务；节点全部来自互联网公开的第三方免费源，作者不作任何保证。\n\n" +
            "请在法律法规允许的范围内使用，并对自己的使用行为负责；会员费为软件技术服务费。\n\n" +
            "继续使用即表示你已阅读并同意完整的免责声明与用户协议。";

        public static bool Accepted
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                    {
                        if (k == null) return false;
                        object v = k.GetValue(RegKey);
                        return v != null && Convert.ToInt32(v) == 1;
                    }
                }
                catch { return true; } // 读不到注册表就别拦着用户
            }
        }

        public static void Accept()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RegPath))
                    if (k != null) k.SetValue(RegKey, 1, RegistryValueKind.DWord);
            }
            catch { }
        }

        /// <summary>看全文（只读模式）</summary>
        public static void View(IWin32Window owner)
        {
            using (LegalForm f = new LegalForm(false)) f.ShowDialog(owner);
        }

        /// <summary>每次启动都要弹一次同意门槛；不同意就直接退出程序</summary>
        static bool gateShown;

        /// <summary>
        /// 启动阶段的同意门槛：在创建主窗口之前单独显示。
        /// 这样它自己就是任务栏里的那个窗口（有图标、能最小化），
        /// 不会出现「模态窗口把主窗口禁用→主窗口在任务栏的图标整个消失」的问题。
        /// </summary>
        public static bool EnsureBeforeMain()
        {
            if (gateShown) return true;
            gateShown = true;
            using (LegalForm f = new LegalForm(true))
            {
                if (f.ShowDialog() == DialogResult.OK)
                {
                    Accept();
                    return true;
                }
            }
            return false;
        }

        public static bool Ensure(IWin32Window owner)
        {
            if (gateShown) return true;
            gateShown = true;
            using (LegalForm f = new LegalForm(true))
            {
                if (f.ShowDialog(owner) == DialogResult.OK)
                {
                    Accept();
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>免责声明阅读窗口：与主界面同一套圆角卡片视觉，正文可滚动</summary>
    class LegalForm : Form
    {
        readonly bool gate;
        readonly RichTextBox pane;
        readonly PillButton btnOk, btnNo;

        public LegalForm(bool gateMode)
        {
            gate = gateMode;
            FormBorderStyle = FormBorderStyle.None;
            // 启动门槛独立显示在任务栏里：标题用程序名，任务栏显示的就是「AirPort」
            ShowInTaskbar = gateMode;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.White;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = gateMode ? "AirPort" : Legal.Title;
            // 任务栏/标题栏要用程序自己的图标，否则显示 WinForms 默认的红黄蓝窗格图标
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size = new Size(Ui.Z(gate ? 700 : 660), Ui.Z(gate ? 520 : 560));

            pane = new RichTextBox();
            pane.BorderStyle = BorderStyle.None;
            pane.ReadOnly = true;
            pane.BackColor = Color.White;
            pane.ForeColor = Ui.Txt;
            pane.Font = Ui.F(9.2f, false);
            pane.ScrollBars = RichTextBoxScrollBars.Vertical;
            pane.DetectUrls = false;
            pane.TabStop = false;
            pane.Text = Legal.Body;
            Controls.Add(pane);

            btnOk = new PillButton();
            btnOk.Text = gate ? "同意并继续" : "关闭";
            btnOk.Style = PillButton.Kind.Primary;
            btnOk.Radius = 10f;
            btnOk.Click += delegate
            {
                DialogResult = gate ? DialogResult.OK : DialogResult.Cancel;
                Close();
            };
            Controls.Add(btnOk);

            if (gate)
            {
                btnNo = new PillButton();
                btnNo.Text = "不同意并退出";
                btnNo.Style = PillButton.Kind.Gray;
                btnNo.Radius = 10f;
                btnNo.Click += delegate
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                };
                Controls.Add(btnNo);
            }

            // 无边框窗口：按住顶部拖走
            MouseDown += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) DragMove(); };


            Resize += delegate { SetRoundRegion(); LayoutChildren(); };
            SetRoundRegion();
            LayoutChildren();
        }

        // 无边框窗口默认没有 WS_MINIMIZEBOX，任务栏里的最小化会失效；这里在建窗阶段就带上
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_MINIMIZEBOX 必须配 WS_SYSMENU 才生效，否则任务栏点图标要点两下才最小化
                cp.Style |= 0x00080000 | 0x00020000 | 0x00010000;   // WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX
                return cp;
            }
        }

        /// <summary>无边框窗口也要圆角，否则白色方块太硬</summary>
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
            // 主窗口位置在启动阶段还没定好，CenterParent 会偏，这里自己算一遍
            Rectangle o = Owner != null ? Owner.Bounds : Screen.PrimaryScreen.WorkingArea;
            Location = new Point(o.X + Math.Max(0, (o.Width - Width) / 2), o.Y + Math.Max(0, (o.Height - Height) / 2));
        }

        void DragMove()
        {            ReleaseCapture();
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
            int btnW = Ui.Z(132);
            int bodyTop = pad + Ui.Z(68);
            int y = ClientSize.Height - pad - btnH;
            int bodyH = y - Ui.Z(12) - bodyTop;
            pane.SetBounds(pad, bodyTop, ClientSize.Width - pad * 2, Math.Max(Ui.Z(80), bodyH));
            if (gate)
            {
                btnOk.SetBounds(ClientSize.Width - pad - btnW, y, btnW, btnH);
                btnNo.SetBounds(ClientSize.Width - pad - btnW * 2 - Ui.Z(10), y, btnW, btnH);
            }
            else
            {
                btnOk.SetBounds(ClientSize.Width - pad - btnW, y, btnW, btnH);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int pad = Ui.Z(26);
            using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, ClientRectangle);

            Font ft = Ui.F(12f, true);
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString(Legal.Title, ft, sb, pad, pad - Ui.Z(4));

            Font fs = Ui.F(8.6f, false);
            using (SolidBrush sb = new SolidBrush(Ui.Sub))
                g.DrawString(gate ? "使用前请阅读并同意以下条款" : "Rich · AirPort " + Updater.Version, fs, sb, pad + 1, pad + Ui.Z(28));

            using (Pen p = new Pen(Ui.Line))
                g.DrawLine(p, pad, pad + Ui.Z(54), ClientSize.Width - pad, pad + Ui.Z(54));

            base.OnPaint(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = gate ? DialogResult.Cancel : DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    /// <summary>会滚动的正文区域</summary>
    class TextPane : Control
    {
        string text = "";
        int scroll;

        public TextPane()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        public void SetText(string t) { text = t == null ? "" : t; Invalidate(); }

        Font Body { get { return Ui.F(9.2f, false); } }   // 已由 Ui 缓存复用，调用方不要再 Dispose

        int TotalHeight(int w)
        {
            Font f = Body;
            return TextRenderer.MeasureText(text, f, new Size(Math.Max(40, w), int.MaxValue), TextFormatFlags.WordBreak).Height;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int max = Math.Max(0, TotalHeight(Width) - Height);
            scroll = Math.Max(0, Math.Min(max, scroll - e.Delta / 120 * Ui.Z(48)));
            Invalidate();
            base.OnMouseWheel(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, ClientRectangle);
            Font f = Body;
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
            using (StringFormat sf = new StringFormat())
            {
                sf.Trimming = StringTrimming.None;
                sf.FormatFlags = StringFormatFlags.LineLimit;
                Region old = g.Clip;
                g.SetClip(new Rectangle(0, 0, Width, Height));
                g.TranslateTransform(0, -scroll);
                g.DrawString(text, f, sb, new RectangleF(0, 0, Width, Math.Max(Height, TotalHeight(Width))), sf);
                g.ResetTransform();
                g.Clip = old;
            }

            // 滚动条：只画一条细线，不抢视线
            int max = Math.Max(0, TotalHeight(Width) - Height);
            if (max > 0)
            {
                int barH = Math.Max(Ui.Z(30), Height * Height / Math.Max(1, TotalHeight(Width)));
                int barY = (Height - barH) * scroll / max;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(60, 120, 120, 128)))
                    g.FillRectangle(sb, Width - Ui.Z(3), barY, Ui.Z(3), barH);
            }
        }
    }
}









