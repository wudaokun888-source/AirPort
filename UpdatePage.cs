using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 「检查更新」独立页面：版本信息 + 检查 + 下载安装。
    /// 视觉沿用主界面（无边框圆角卡片、44px 命中区、8px 栅格、蓝色只给主操作按钮）。
    /// </summary>
    class UpdatePage : Form
    {
        const int W = 500, H = 384;

        static UpdatePage open;

        PillButton btnMain, btnPage;
        Label lbKeyVer, lbVer, lbKeyLatest, lbLatest, lbState, lbNote;
        bool laying;                 // 正在排版（改窗口高度会同步触发 Resize，防止递归进自己）
        bool checking, downloading, cancelled;
        string latest = "";
        int percent = -1;
        string tip = "";
        Rectangle closeRect, infoRect, progRect;

        public static void ShowPage(IWin32Window owner)
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return; }
            open = new UpdatePage();
            // ShowPage 的 owner 常常是「设置」里的某个 Control，不是主窗体；CenterParent 就失效，
            // 窗口会跑到屏幕左上角 (0,0)。这里先找出真正的主窗体，再手动居中到它身上。
            Form host = owner as Form;
            Control c = owner as Control;
            if (host == null && c != null) host = c.FindForm();
            if (host != null && !host.IsDisposed)
            {
                open.StartPosition = FormStartPosition.Manual;
                open.Location = new Point(
                    host.Left + Math.Max(0, (host.Width - open.Width) / 2),
                    host.Top + Math.Max(0, (host.Height - open.Height) / 2));
            }
            else
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                open.StartPosition = FormStartPosition.Manual;
                open.Location = new Point(wa.X + (wa.Width - open.Width) / 2, wa.Y + (wa.Height - open.Height) / 2);
            }
            open.Show(owner);
        }

        public UpdatePage()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "检查更新";
            // 这个窗口是独立顶层窗体，会自带一个任务栏按钮；不设 Icon 时系统给的是通用占位方块，
            // 看起来就像还挂着旧图标。显式取程序自身那一枚，任务栏、Alt+Tab 都对得上。
            Icon = Ui.AppIcon;
            Size = new Size(Ui.Z(W), Ui.Z(H));
            MinimumSize = new Size(Ui.Z(430), Ui.Z(330));
            Updater.DialogOpen = true;
            FormClosed += delegate { open = null; Updater.DialogOpen = false; };
            Resize += delegate { LayoutChildren(); };
            KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); };
            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (closeRect.Contains(e.Location)) { Close(); return; }
                if (e.Button == MouseButtons.Left && e.Y < Ui.Z(44)) DragMove();
            };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                Cursor = closeRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            };

            // 版本信息做成「标签 + 值」两栏：键列等宽，值左缘严格对齐，不再是靠全角空格凑出来的假对齐
            // 字号分两层：灰字（键名 / 状态说明，9.5）< 值（11、正文色）。灰字整体压小一档，
            // 画面才有主次；状态说明不许比键名再大一档（用户反馈「这段字太大，要和上下对齐」）
            lbKeyVer = Mk("当前版本", 9.5f, false, Ui.Sub);
            lbVer = Mk(Updater.Version + "（电脑端）", 11f, false, Ui.Txt);
            lbKeyLatest = Mk("线上最新", 9.5f, false, Ui.Sub);
            lbLatest = Mk("—", 11f, false, Ui.Txt);
            lbState = Mk("还没查过。点下面的「检查更新」，会同时问直连、反代和 release 页，取最高版本。", 9.5f, false, Ui.Sub);
            lbNote = Mk("下载完会自动替换并重新启动，节点和设置都会保留。", 9f, false, Ui.Sub2);
            // 单行标签按行高中线对齐：字号压小后还顶对齐会看着往上飘
            lbKeyVer.TextAlign = ContentAlignment.MiddleLeft;
            lbVer.TextAlign = ContentAlignment.MiddleLeft;
            lbKeyLatest.TextAlign = ContentAlignment.MiddleLeft;
            lbLatest.TextAlign = ContentAlignment.MiddleLeft;
            lbNote.TextAlign = ContentAlignment.MiddleLeft;

            // 两个按钮等宽、同高、同字号，只有字重和底色分主次（HIG：成对按钮等宽并列）
            btnMain = new PillButton();
            btnMain.Text = "检查更新";
            btnMain.Style = PillButton.Kind.Primary;
            btnMain.Radius = 11f;
            btnMain.UseOwnFont = true;
            btnMain.Font = Ui.F(11f, true);
            btnMain.Click += delegate { OnMain(); };

            btnPage = new PillButton();
            btnPage.Text = "打开发布页";
            btnPage.Style = PillButton.Kind.Secondary;   // 白底 + 发丝边：浅灰页面上灰底几乎看不见
            btnPage.EdgeColor = Ui.Line;
            btnPage.Radius = 11f;
            btnPage.UseOwnFont = true;
            btnPage.Font = Ui.F(11f, false);
            btnPage.Click += delegate { try { System.Diagnostics.Process.Start(Updater.PageUrl); } catch { } };

            Controls.Add(lbKeyVer);
            Controls.Add(lbVer);
            Controls.Add(lbKeyLatest);
            Controls.Add(lbLatest);
            Controls.Add(lbState);
            Controls.Add(lbNote);
            Controls.Add(btnMain);
            Controls.Add(btnPage);
        }

        static Label Mk(string text, float size, bool bold, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Ui.F(size, bold);
            l.ForeColor = color;
            l.AutoSize = false;
            l.BackColor = Color.Transparent;
            return l;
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
            if (laying) return;
            if (lbState == null || btnMain == null || btnPage == null) return;   // 构造期控件还没建好
            laying = true;
            try
            {
                int pad = Ui.Z(18);
                int w = ClientSize.Width - pad * 2;
                closeRect = new Rectangle(ClientSize.Width - Ui.Z(44), 0, Ui.Z(44), Ui.Z(44));

                int tx = pad + Ui.Z(16);
                int tw = w - Ui.Z(32);

                // 状态文案先按当前文字量出高度，卡片跟着长：三行、四行都不会被裁掉一截
                int stateH = StateHeight(tw);
                infoRect = new Rectangle(pad, Ui.Z(70), w, Ui.Z(76) + stateH + Ui.Z(26) + Ui.Z(12));

                int bh = Ui.Z(40);
                int noteH = Ui.Z(18);
                int btnY = infoRect.Bottom + Ui.Z(12) + noteH + Ui.Z(12);
                int needH = btnY + bh + pad;
                if (ClientSize.Height != needH) ClientSize = new Size(ClientSize.Width, needH);

                // 版本两行做成「键列 + 值列」：键列等宽，值的左缘严格对齐，
                // 不再靠全角空格凑宽度（那个在不同字体下会漂）
                int kw = Ui.Z(76);
                int vx = tx + kw + Ui.Z(8);
                int vw = Math.Max(Ui.Z(60), tw - kw - Ui.Z(8));
                lbKeyVer.SetBounds(tx, infoRect.Y + Ui.Z(12), kw, Ui.Z(20));
                lbVer.SetBounds(vx, infoRect.Y + Ui.Z(12), vw, Ui.Z(20));
                lbKeyLatest.SetBounds(tx, infoRect.Y + Ui.Z(40), kw, Ui.Z(20));
                lbLatest.SetBounds(vx, infoRect.Y + Ui.Z(40), vw, Ui.Z(20));
                lbState.SetBounds(tx, infoRect.Y + Ui.Z(76), tw, stateH);

                // 下载进度留在卡片内底部，恒定占 26px：出现与消失时整页不跳动
                progRect = new Rectangle(tx, infoRect.Y + Ui.Z(76) + stateH + Ui.Z(6), tw, Ui.Z(8));

                lbNote.SetBounds(pad, btnY - Ui.Z(12) - noteH, w, noteH);

                // 主 / 次按钮等宽、同高、同字号：整条按钮带铺满卡片宽度，右边不留空档
                int gap = Ui.Z(12);
                int bw = (w - gap) / 2;
                btnMain.SetBounds(pad, btnY, bw, bh);
                btnPage.SetBounds(pad + bw + gap, btnY, w - bw - gap, bh);

                Invalidate();
            }
            finally { laying = false; }
        }

        /// <summary>状态文案在这个宽度下要占多高（换行交给 Label，这里只量结果）</summary>
        int StateHeight(int tw)
        {
            int h = Ui.Z(22);
            try
            {
                Size sz = TextRenderer.MeasureText(lbState.Text, lbState.Font, new Size(tw, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                h = sz.Height + Ui.Z(2);
            }
            catch { }
            if (h < Ui.Z(22)) h = Ui.Z(22);
            if (h > Ui.Z(120)) h = Ui.Z(120);
            return h;
        }

        void SetButton()
        {
            btnMain.Enabled = !checking && !downloading;
            if (downloading) { btnMain.Text = "正在下载…"; return; }
            if (checking) { btnMain.Text = "正在检查…"; return; }
            if (latest.Length > 0 && Updater.IsNewer(latest, Updater.Version)) { btnMain.Text = "下载并安装 " + latest; return; }
            btnMain.Text = "检查更新";
        }

        void OnMain()
        {
            if (downloading || checking) return;
            if (latest.Length > 0 && Updater.IsNewer(latest, Updater.Version)) { StartDownload(); return; }
            StartCheck();
        }

        void StartCheck()
        {
            checking = true;
            SetButton();
            lbState.Text = "正在检查…";
            Invalidate();
            Thread t = new Thread(delegate()
            {
                string why = "", v = "";
                try { v = Updater.Check(out why); } catch (Exception ex) { why = ex.Message; }
                Safe(delegate
                {
                    checking = false;
                    if (v == null || v.Length == 0)
                    {
                        lbLatest.Text = "—";
                        lbState.Text = "检查失败：" + why + "\n可以点「打开发布页」手动看看。";
                    }
                    else
                    {
                        latest = v;
                        lbLatest.Text = v;
                        lbState.Text = Updater.IsNewer(v, Updater.Version)
                            ? "发现新版本 " + v + "。点左下角「下载并安装」，下完会自动替换并重新启动。"
                            : "已是最新版本。";
                    }
                    SetButton();
                    LayoutChildren();   // 文案行数变了，卡片高度跟着重排
                    Invalidate();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        void StartDownload()
        {
            downloading = true;
            cancelled = false;
            percent = 0;
            tip = "正在挑选最快的下载线路…";
            SetButton();
            lbState.Text = "正在下载 " + latest + "…";
            Invalidate();
            string v = latest;
            Thread t = new Thread(delegate()
            {
                Action<int, string> prog = delegate(int p, string msg)
                {
                    Safe(delegate
                    {
                        percent = Math.Max(0, Math.Min(100, p));
                        tip = msg;
                        Invalidate();
                    });
                };
                Func<bool> canc = delegate { return cancelled; };
                string why = "", file = null;
                try { file = Updater.Download(v, prog, canc, out why); } catch (Exception ex) { why = ex.Message; }
                Safe(delegate
                {
                    downloading = false;
                    if (file == null)
                    {
                        percent = -1;
                        lbState.Text = (why == "已取消" ? "已取消下载。" : "下载失败：" + why) + "\n可以点「打开发布页」手动下载。";
                        SetButton();
                        Invalidate();
                        return;
                    }
                    string err = "";
                    if (!Updater.InstallAndRestart(file, out err))
                    {
                        lbState.Text = "替换程序失败：" + err + "\n新包已经下好：" + file;
                        SetButton();
                        Invalidate();
                        return;
                    }
                    Core.Log("准备重启完成更新（检查更新页）");
                    MainForm.QuitRequested = true;      // 关窗不再缩托盘，替换脚本才等得到退出
                    Application.Exit();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        void Safe(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        /// <summary>自检用：真跑一遍 Check + Download（只下载不安装），把结果写日志</summary>
        internal string LiveProbe(string forcedVer)
        {
            string why = "", v = forcedVer;
            if (v == null || v.Length == 0)
            {
                v = Updater.Check(out why);
                if (v == null || v.Length == 0) return "检查失败：" + why;
            }
            string file = Updater.Download(v, delegate(int p, string m) { }, delegate { return false; }, out why);
            if (file == null) return "v" + v + " 下载失败：" + why;
            long len = 0;
            try { len = new System.IO.FileInfo(file).Length; } catch { }
            return "v" + v + " 下载成功 " + len + " 字节 -> " + file;
        }
        /// <summary>--uishot 自检用：不联网，直接把状态摆成要核对的样式</summary>
        internal void ShotState(string latestTxt, string stateTxt, string ver)
        {
            if (latestTxt != null) lbLatest.Text = latestTxt;
            latest = ver == null ? "" : ver;
            if (stateTxt != null) lbState.Text = stateTxt;
            SetButton();
            LayoutChildren();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush b = new SolidBrush(Ui.Bg)) g.FillRectangle(b, ClientRectangle);

            int pad = Ui.Z(18);
            Font ft = Ui.F(13f, true);
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString("检查更新", ft, sb, pad, Ui.Z(10));
            Font fs = Ui.F(9.5f, false);
            using (SolidBrush sb = new SolidBrush(Ui.Sub2))
                g.DrawString("版本检查与安装 · 下载后自动替换并重启", fs, sb, pad, Ui.Z(38));

            Font fc = Ui.F(11f, false);
            using (SolidBrush sb = new SolidBrush(Ui.Sub))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("✕", fc, sb, new RectangleF(closeRect.X, closeRect.Y, closeRect.Width, closeRect.Height), sf);
            }

            Ui.FillRound(g, infoRect, Ui.Z(14), Color.White);
            Ui.StrokeRound(g, infoRect, Ui.Z(14), Ui.Line, 1f);
            int divY = infoRect.Y + Ui.Z(66);
            using (Pen p = new Pen(Ui.Line)) g.DrawLine(p, infoRect.X + Ui.Z(16), divY, infoRect.Right - Ui.Z(16), divY);

            if (percent >= 0)
            {
                Ui.FillRound(g, progRect, Ui.Z(4), Color.FromArgb(235, 235, 240));
                int pw = (int)(progRect.Width * (Math.Max(0, Math.Min(100, percent)) / 100f));
                if (pw > Ui.Z(4)) Ui.FillRound(g, new Rectangle(progRect.X, progRect.Y, pw, progRect.Height), Ui.Z(4), Ui.Accent);
                string line = Math.Max(0, percent) + "%" + (tip.Length > 0 ? "　" + tip : "");
                Font f = Ui.F(9.5f, false);
                using (SolidBrush sb = new SolidBrush(Ui.Sub))
                using (StringFormat sf = new StringFormat())
                {
                    // 单行 + 省略号：下载线路的说明再长也不会顶到卡片外面
                    sf.FormatFlags = StringFormatFlags.NoWrap;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    g.DrawString(line, f, sb,
                        new RectangleF(progRect.X, progRect.Bottom + Ui.Z(4), progRect.Width, Ui.Z(16)), sf);
                }
            }
        }
    }
}
