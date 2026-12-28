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
        const int W = 500, H = 386;

        static UpdatePage open;

        PillButton btnMain, btnPage;
        Label lbVer, lbLatest, lbState, lbNote;
        bool checking, downloading, cancelled;
        string latest = "";
        int percent = -1;
        string tip = "";
        Rectangle closeRect, infoRect, progRect, btnsRect;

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

            lbVer = Mk("当前版本　" + Updater.Version + "（电脑端）", 13f, false, Ui.Txt);
            lbLatest = Mk("线上最新　—", 13f, false, Ui.Sub);
            lbState = Mk("还没查过。点下面的「检查更新」，会同时问直连、反代和 release 页，取最高版本。", 13f, false, Ui.Sub);
            lbNote = Mk("下载完会自动替换并重新启动，节点和设置都会保留。", 11f, false, Ui.Sub);

            btnMain = new PillButton();
            btnMain.Text = "检查更新";
            btnMain.Style = PillButton.Kind.Primary;
            btnMain.Radius = 11f;
            btnMain.Click += delegate { OnMain(); };

            btnPage = new PillButton();
            btnPage.Text = "打开发布页";
            btnPage.Style = PillButton.Kind.Gray;
            btnPage.Radius = 11f;
            btnPage.Click += delegate { try { System.Diagnostics.Process.Start(Updater.PageUrl); } catch { } };

            Controls.Add(lbVer);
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
            int pad = Ui.Z(18);
            int w = ClientSize.Width - pad * 2;
            closeRect = new Rectangle(ClientSize.Width - Ui.Z(44), 0, Ui.Z(44), Ui.Z(44));
            infoRect = new Rectangle(pad, Ui.Z(70), w, Ui.Z(168));
            progRect = new Rectangle(pad + Ui.Z(16), infoRect.Bottom + Ui.Z(12), w - Ui.Z(32), Ui.Z(8));
            int bh = Ui.Z(32);
            btnsRect = new Rectangle(pad, ClientSize.Height - pad - bh, w, bh);
            int w1 = Math.Min(Ui.Z(170), (w - Ui.Z(10)) / 2), w2 = Math.Min(Ui.Z(120), w - Ui.Z(10) - w1);
            btnMain.SetBounds(btnsRect.X, btnsRect.Y, w1, bh);
            btnPage.SetBounds(btnsRect.X + w1 + Ui.Z(10), btnsRect.Y, w2, bh);

            int tx = infoRect.X + Ui.Z(16);
            int tw = infoRect.Width - Ui.Z(32);
            lbVer.SetBounds(tx, infoRect.Y + Ui.Z(12), tw, Ui.Z(20));
            lbLatest.SetBounds(tx, infoRect.Y + Ui.Z(40), tw, Ui.Z(20));
            int st = infoRect.Y + Ui.Z(76);
            lbState.SetBounds(tx, st, tw, infoRect.Bottom - st - Ui.Z(10));
            lbNote.SetBounds(pad, btnsRect.Y - Ui.Z(30), w, Ui.Z(18));
            Invalidate();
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
                        lbLatest.Text = "线上最新　—";
                        lbState.Text = "检查失败：" + why + "\n可以点「打开发布页」手动看看。";
                    }
                    else
                    {
                        latest = v;
                        lbLatest.Text = "线上最新　" + v;
                        lbState.Text = Updater.IsNewer(v, Updater.Version)
                            ? "发现新版本 " + v + "。点左下角「下载并安装」，下完会自动替换并重新启动。"
                            : "已是最新版本。";
                    }
                    SetButton();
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
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush b = new SolidBrush(Ui.Bg)) g.FillRectangle(b, ClientRectangle);

            int pad = Ui.Z(18);
            using (Font ft = Ui.F(15f, true))
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString("检查更新", ft, sb, pad, Ui.Z(10));
            using (Font fs = Ui.F(11f, false))
            using (SolidBrush sb = new SolidBrush(Ui.Sub2))
                g.DrawString("版本检查与安装 · 下载后自动替换并重启", fs, sb, pad, Ui.Z(38));

            using (Font fc = Ui.F(12f, false))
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
                using (Font f = Ui.F(11f, false))
                using (SolidBrush sb = new SolidBrush(Ui.Sub))
                    g.DrawString(Math.Max(0, percent) + "%　" + tip, f, sb, progRect.X, progRect.Bottom + Ui.Z(4));
            }
        }
    }
}
