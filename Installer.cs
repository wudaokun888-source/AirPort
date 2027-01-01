// AirPort 安装程序：单文件安装包，内置主程序，安装到用户目录并注册卸载信息
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPortSetup
{
    static class Info
    {
        public const string App = "AirPort";
        public const string Version = "1.23";
        public const string Author = "Rich";
        public const string Desc = "免费节点 · 自动筛选 · 本地代理";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AirPort";
        public const string DataDir = @"AirPort";
        public const string PayloadName = "payload.bin";
    }

    // 自绘控件先铺一层“父容器底色”，圆角外侧才不会有控件自身底色的方块
    static class Bk
    {
        public static Color ParentBk(Control c)
        {
            Control p = c == null ? null : c.Parent;
            if (p == null) return S.Bg;
            return p.BackColor;
        }
    }
    static class S
    {
        public static Color Bg = Color.FromArgb(242, 242, 247);
        public static Color Card = Color.White;
        public static Color Txt = Color.FromArgb(28, 28, 30);
        public static Color Sub = Color.FromArgb(142, 142, 147);
        public static Color Sub2 = Color.FromArgb(174, 174, 178);
        public static Color Accent = Color.FromArgb(0, 122, 255);
        public static Color Line = Color.FromArgb(232, 232, 237);
        public static Color Green = Color.FromArgb(52, 199, 89);

        public static float K = 1f;
        public static int Z(float v) { return (int)Math.Round(v * K); }

        [DllImport("user32.dll")]
        static extern int GetDpiForSystem();

        public static void InitDpi()
        {
            try
            {
                float d = GetDpiForSystem() / 96f;
                if (d < 1f) d = 1f;
                if (d > 2.5f) d = 2.5f;
                K = d;
            }
            catch { K = 1f; }
        }

        public static Font F(float size, bool bold)
        {
            float px = size * K;
            if (px < 1f) px = 1f;
            try { return new Font("Microsoft YaHei UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
            catch { return new Font(FontFamily.GenericSansSerif, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        }

        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = rad * 2f;
            if (rad <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }
    }

    // 圆角胶囊按钮
    class Pill : Control
    {
        public string Kind = "primary";   // primary 蓝底白字 / gray 浅灰 / plain 透明
        bool hover, down;
        public bool Busy = false;

        public Pill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = S.Card;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            S.Smooth(g);
            using (SolidBrush b = new SolidBrush(Bk.ParentBk(this))) g.FillRectangle(b, ClientRectangle);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill, fg;
            if (Kind == "primary") { fill = Enabled ? (down ? Color.FromArgb(10, 132, 255) : S.Accent) : Color.FromArgb(180, 200, 235); fg = Color.White; }
            else if (Kind == "gray") { fill = down ? Color.FromArgb(224, 224, 229) : (hover ? Color.FromArgb(236, 236, 241) : Color.FromArgb(242, 242, 247)); fg = S.Txt; }
            else { fill = hover ? Color.FromArgb(240, 240, 245) : S.Card; fg = Enabled ? S.Txt : S.Sub2; }
            S.FillRound(g, r, Math.Min(r.Height / 2f, r.Width / 2f), fill);
            TextRenderer.DrawText(g, Text, S.F(11.5f, Kind == "primary"),
                new Rectangle(0, 0, Width, Height), fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // 自绘复选框
    class Chk : Control
    {
        bool on;
        public bool Checked { get { return on; } set { on = value; Invalidate(); } }

        public Chk()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = S.Card;
            Cursor = Cursors.Hand;
        }

        protected override void OnClick(EventArgs e) { on = !on; Invalidate(); base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            S.Smooth(g);
            using (SolidBrush b = new SolidBrush(Bk.ParentBk(this))) g.FillRectangle(b, ClientRectangle);
            int box = S.Z(20);
            int y = (Height - box) / 2;
            RectangleF r = new RectangleF(1, y, box, box);
            if (on) S.FillRound(g, r, S.Z(6), S.Accent);
            else
            {
                S.FillRound(g, r, S.Z(6), Color.White);
                using (GraphicsPath p = S.Round(r, S.Z(6)))
                using (Pen pen = new Pen(Color.FromArgb(200, 200, 206), Math.Max(1f, 1.2f * S.K)))
                    g.DrawPath(pen, p);
            }
            if (on)
            {
                using (Pen pen = new Pen(Color.White, Math.Max(1.6f, 1.8f * S.K)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, r.X + box * 0.26f, r.Y + box * 0.52f, r.X + box * 0.44f, r.Y + box * 0.70f);
                    g.DrawLine(pen, r.X + box * 0.44f, r.Y + box * 0.70f, r.X + box * 0.76f, r.Y + box * 0.30f);
                }
            }
            TextRenderer.DrawText(g, Text, S.F(10.5f, false),
                new Rectangle(box + S.Z(11), 0, Width - box - S.Z(11), Height), S.Txt,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // 圆角输入底座
    class Field : Control
    {
        public readonly TextBox Box;

        public Field()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = S.Card;
            Box = new TextBox();
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = S.Bg;
            Box.ForeColor = S.Txt;
            Box.Font = S.F(10.5f, false);
            Controls.Add(Box);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Box.SetBounds(S.Z(10), (Height - Box.PreferredHeight) / 2, Math.Max(10, Width - S.Z(20)), Box.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            S.Smooth(g);
            using (SolidBrush b = new SolidBrush(Bk.ParentBk(this))) g.FillRectangle(b, ClientRectangle);
            S.FillRound(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S.Z(9), S.Bg);
        }
    }

    // 细进度条
    class Bar : Control
    {
        public int Value = 0;
        public Bar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = S.Card;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            S.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
            S.FillRound(g, new RectangleF(0, 0, Width, Height), Height / 2f, Color.FromArgb(233, 233, 237));
            int w = (int)(Width * Math.Max(0, Math.Min(100, Value)) / 100f);
            if (w > 2) S.FillRound(g, new RectangleF(0, 0, w, Height), Height / 2f, S.Accent);
        }
    }

    // 程序图标（右上角小叉）
    class CloseBtn : Control
    {
        bool hover;
        public CloseBtn()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = S.Bg;
            Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            S.Smooth(g);
            using (SolidBrush b = new SolidBrush(Bk.ParentBk(this))) g.FillRectangle(b, ClientRectangle);
            if (hover) S.FillRound(g, new RectangleF(0, 0, Width, Height), Width / 2f, Color.FromArgb(20, 60, 60, 67));
            using (Pen p = new Pen(hover ? S.Txt : S.Sub, Math.Max(1.2f, 1.4f * S.K)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                float cx = Width / 2f, cy = Height / 2f, s = S.Z(5);
                g.DrawLine(p, cx - s, cy - s, cx + s, cy + s);
                g.DrawLine(p, cx + s, cy - s, cx - s, cy + s);
            }
        }
    }

    static class Shortcuts
    {
        public static void Create(string lnkPath, string target, string workDir, string icon)
        {
            object sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            object sc = sh.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
            Type t = sc.GetType();
            t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { icon });
            t.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { Info.App + " · " + Info.Desc });
            t.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        public static string DesktopLnk()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Info.App + ".lnk");
        }

        public static string StartLnk()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Info.App + ".lnk");
        }
    }

    static class Setup
    {
        public static string DefaultDir()
        {
            string old = InstalledDir();
            if (old != null && old.Length > 0 && Directory.Exists(old)) return old;
            string per = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\" + Info.App);
            return per;
        }

        public static string DataDir()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Info.DataDir);
        }

        public static string InstalledDir()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Info.UninstallKey))
                {
                    if (k == null) return "";
                    object v = k.GetValue("InstallLocation");
                    return v == null ? "" : v.ToString();
                }
            }
            catch { return ""; }
        }

        public static string InstalledVersion()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Info.UninstallKey))
                {
                    if (k == null) return "";
                    object v = k.GetValue("DisplayVersion");
                    return v == null ? "" : v.ToString();
                }
            }
            catch { return ""; }
        }

        // 内置主程序本体
        public static Stream Payload()
        {
            Assembly a = Assembly.GetExecutingAssembly();
            foreach (string n in a.GetManifestResourceNames())
                if (n.EndsWith(Info.PayloadName, StringComparison.OrdinalIgnoreCase))
                    return a.GetManifestResourceStream(n);
            return null;
        }

        public static void KillRunning()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName(Info.App))
                {
                    try { p.Kill(); p.WaitForExit(4000); } catch { }
                }
                Thread.Sleep(400);
            }
            catch { }
        }

        static void TryDelete(string path)
        {
            for (int i = 0; i < 5; i++)
            {
                try { if (File.Exists(path)) File.Delete(path); return; }
                catch { Thread.Sleep(200); }
            }
        }

        // 真正写文件：返回错误信息，成功返回 null
        public static string Install(string dir, bool desktop, bool startMenu, Action<int, string> progress)
        {
            try
            {
                if (dir == null || dir.Trim().Length == 0) return "安装目录不能为空";
                dir = dir.Trim().TrimEnd('\\');
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                string exe = Path.Combine(dir, Info.App + ".exe");
                KillRunning();
                TryDelete(exe);

                if (progress != null) progress(2, "正在释放程序文件…");
                Stream src = Payload();
                if (src == null) return "安装包损坏：找不到内置程序";
                long total = src.Length;
                using (src)
                using (FileStream fs = new FileStream(exe, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[1024 * 256];
                    long done = 0;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, n);
                        done += n;
                        if (progress != null) progress((int)(2 + 88.0 * done / Math.Max(1, total)), "正在释放程序文件…");
                    }
                }
                if (progress != null) progress(92, "正在创建快捷方式…");

                string icon = exe + ",0";
                if (desktop)
                {
                    try { Shortcuts.Create(Shortcuts.DesktopLnk(), exe, dir, icon); } catch { }
                }
                if (startMenu)
                {
                    try { Shortcuts.Create(Shortcuts.StartLnk(), exe, dir, icon); } catch { }
                }

                if (progress != null) progress(95, "正在注册卸载信息…");

                long size = 0;
                try { size = new FileInfo(exe).Length; } catch { }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Info.UninstallKey))
                {
                    k.SetValue("DisplayName", Info.App + " " + Info.Version);
                    k.SetValue("DisplayVersion", Info.Version);
                    k.SetValue("Publisher", Info.Author);
                    k.SetValue("DisplayIcon", icon);
                    k.SetValue("InstallLocation", dir);
                    k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                    k.SetValue("EstimatedSize", (int)((size + 20 * 1024 * 1024) / 1024));
                    k.SetValue("UninstallString", "\"" + exe + "\" /uninstall");   // 交给主程序自己卸载，安装器不再自我复制

                    k.SetValue("NoModify", 1);
                    k.SetValue("NoRepair", 1);
                }

                if (progress != null) progress(100, "安装完成");
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return "没有写入权限，请换一个目录（推荐默认的用户目录）";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static string Uninstall(bool removeData, Action<int, string> progress)
        {
            try
            {
                string dir = InstalledDir();
                KillRunning();
                if (progress != null) progress(20, "正在删除快捷方式…");
                try { if (File.Exists(Shortcuts.DesktopLnk())) File.Delete(Shortcuts.DesktopLnk()); } catch { }
                try { if (File.Exists(Shortcuts.StartLnk())) File.Delete(Shortcuts.StartLnk()); } catch { }

                if (progress != null) progress(45, "正在清理注册表…");
                try { Registry.CurrentUser.DeleteSubKeyTree(Info.UninstallKey, false); } catch { }
                try
                {
                    using (RegistryKey run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                        if (run != null && run.GetValue(Info.App) != null) run.DeleteValue(Info.App, false);
                }
                catch { }

                if (progress != null) progress(65, "正在删除程序文件…");
                if (dir != null && dir.Length > 0 && Directory.Exists(dir))
                {
                    string self = Application.ExecutablePath;
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        if (string.Equals(f, self, StringComparison.OrdinalIgnoreCase)) continue;
                        TryDelete(f);
                    }
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(dir)) Directory.Delete(sub, true);
                    }
                    catch { }
                    try { Directory.Delete(dir, false); } catch { }
                }

                if (removeData)
                {
                    if (progress != null) progress(85, "正在删除设置与节点数据…");
                    try
                    {
                        string d = DataDir();
                        if (Directory.Exists(d)) Directory.Delete(d, true);
                    }
                    catch { }
                }

                // 自身是 unins000.exe，退出后再删自己
                string me = Application.ExecutablePath;
                if (string.Equals(Path.GetFileName(me), "unins000.exe", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo("cmd.exe",
                            "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + me + "\" & rmdir \"" + Path.GetDirectoryName(me) + "\" 2>nul")
                        { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                    }
                    catch { }
                }
                if (progress != null) progress(100, "已卸载");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    // 自绘圆角卡片：圆角用 GraphicsPath 抗锯齿填充，边缘不会毛刺
    class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = S.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            S.Smooth(g);
            using (SolidBrush bg = new SolidBrush(S.Bg)) g.FillRectangle(bg, ClientRectangle);
            using (GraphicsPath p = S.Round(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), S.Z(16)))
            using (SolidBrush b = new SolidBrush(S.Card))
                g.FillPath(b, p);
        }
    }
    class SetupForm : Form
    {
        readonly bool silent;
        readonly string silentDir;
        readonly bool uninstallMode;

        Label lbTitle, lbSub, lbPath, lbHint, lbStatus, lbProg;
        Field fieldDir;
        Pill btnBrowse, btnMain, btnCancel;
        Chk ckDesk, ckStart, ckLaunch, ckData;
        Bar bar;
        CloseBtn close;
        bool working = false;
        string installedBefore = "";

        public SetupForm(string dir, bool silentMode, bool uninstall)
        {
            silent = silentMode;
            silentDir = dir;
            uninstallMode = uninstall;
            installedBefore = Setup.InstalledVersion();

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = S.Bg;
            ClientSize = new Size(S.Z(600), S.Z(500));
            ShowInTaskbar = true;
            KeyPreview = true;
            DoubleBuffered = true;
            Text = Info.App + (uninstallMode ? " 卸载程序" : " 安装程序");
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildUi();
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // 无边框窗口也要有系统投影
        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Win11 由 DWM 给抗锯齿圆角；Win10 上这次调用会失败，无害
            try { int pref = 2; DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int)); } catch { }
        }

        void BuildUi()
        {
            // 白色卡片：自绘圆角（抗锯齿），不用 Region 硬裁，否则四角全是锯齿
            Card card = new Card();
            card.SetBounds(S.Z(14), S.Z(14), S.Z(572), S.Z(402));
            Controls.Add(card);

            PictureBox logo = new PictureBox();
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            try { logo.Image = Icon.ToBitmap(); } catch { }
            logo.SetBounds(S.Z(24), S.Z(20), S.Z(40), S.Z(40));
            logo.BackColor = S.Card;
            card.Controls.Add(logo);

            lbTitle = Lbl(card, uninstallMode ? "卸载 " + Info.App : "安装 " + Info.App, 17f, true, S.Txt);
            lbTitle.SetBounds(S.Z(76), S.Z(16), S.Z(360), S.Z(30));
            lbSub = Lbl(card, uninstallMode ? ("版本 " + Info.Version + " · " + Info.Author) : ("版本 " + Info.Version + " · " + Info.Author + " · 单机安装，无需管理员权限"), 9.5f, false, S.Sub);
            lbSub.SetBounds(S.Z(76), S.Z(48), S.Z(470), S.Z(20));

            if (!uninstallMode)
            {
                lbPath = Lbl(card, "安装位置", 10.5f, true, S.Txt);
                lbPath.SetBounds(S.Z(24), S.Z(100), S.Z(200), S.Z(22));

                fieldDir = new Field();
                fieldDir.SetBounds(S.Z(24), S.Z(128), S.Z(392), S.Z(42));
                fieldDir.BackColor = S.Card;
                fieldDir.Box.Text = (silentDir != null && silentDir.Length > 0) ? silentDir : Setup.DefaultDir();
                card.Controls.Add(fieldDir);

                btnBrowse = new Pill();
                btnBrowse.Kind = "gray";
                btnBrowse.Text = "浏览…";
                btnBrowse.SetBounds(S.Z(424), S.Z(128), S.Z(124), S.Z(42));
                btnBrowse.Click += delegate { Browse(); };
                card.Controls.Add(btnBrowse);

                ckDesk = new Chk();
                ckDesk.Text = "创建桌面快捷方式";
                ckDesk.Checked = true;
                ckDesk.SetBounds(S.Z(24), S.Z(182), S.Z(250), S.Z(26));
                card.Controls.Add(ckDesk);

                ckStart = new Chk();
                ckStart.Text = "添加到开始菜单";
                ckStart.Checked = true;
                ckStart.SetBounds(S.Z(300), S.Z(182), S.Z(250), S.Z(26));
                card.Controls.Add(ckStart);

                ckLaunch = new Chk();
                ckLaunch.Text = "安装完成后启动 AirPort";
                ckLaunch.Checked = true;
                ckLaunch.SetBounds(S.Z(24), S.Z(214), S.Z(330), S.Z(26));
                card.Controls.Add(ckLaunch);

                string oldV = Setup.InstalledVersion();
                lbHint = Lbl(card, oldV.Length > 0 && oldV != Info.Version
                        ? ("已安装 " + oldV + "，本次将原地升级到 " + Info.Version + "，设置与节点都会保留")
                        : ("装到 " + Setup.DefaultDir()),
                        9.5f, false, oldV.Length > 0 && oldV != Info.Version ? S.Accent : S.Sub);
                lbHint.SetBounds(S.Z(24), S.Z(278), S.Z(524), S.Z(20));
            }
            else
            {
                Label t = Lbl(card, "将删除以下位置的程序文件：", 10.5f, true, S.Txt);
                t.SetBounds(S.Z(24), S.Z(100), S.Z(300), S.Z(22));
                string dir = Setup.InstalledDir();
                Label d = Lbl(card, dir.Length > 0 ? dir : "（未检测到已安装的 AirPort）", 10f, false, S.Sub);
                d.SetBounds(S.Z(24), S.Z(128), S.Z(524), S.Z(24));

                ckData = new Chk();
                ckData.Text = "同时删除设置、节点与日志数据（" + Setup.DataDir() + "）";
                ckData.Checked = false;
                ckData.SetBounds(S.Z(24), S.Z(176), S.Z(524), S.Z(26));
                card.Controls.Add(ckData);

                Label tip = Lbl(card, "不勾选则保留配置，以后重装可以直接接着用。", 9.5f, false, S.Sub);
                tip.SetBounds(S.Z(24), S.Z(212), S.Z(524), S.Z(20));
            }

            bar = new Bar();
            bar.Value = 0;
            bar.SetBounds(S.Z(24), S.Z(312), S.Z(524), S.Z(6));
            card.Controls.Add(bar);

            lbStatus = Lbl(card, "", 9.5f, false, S.Sub);
            lbStatus.SetBounds(S.Z(24), S.Z(326), S.Z(360), S.Z(20));
            card.Controls.Add(lbStatus);

            lbProg = Lbl(card, "", 9.5f, false, S.Sub2);
            lbProg.SetBounds(S.Z(392), S.Z(326), S.Z(156), S.Z(20));
            lbProg.TextAlign = ContentAlignment.MiddleRight;
            card.Controls.Add(lbProg);

            Label foot = Lbl(card, uninstallMode ? "卸载后如需重装，重新运行安装包即可。" : "安装包内置主程序，离线可装；升级不需要先卸载旧版本。",
                9.5f, false, S.Sub2);
            foot.SetBounds(S.Z(24), S.Z(362), S.Z(524), S.Z(20));
            card.Controls.Add(foot);

            btnCancel = new Pill();
            btnCancel.Kind = "gray";
            btnCancel.Text = "取消";
            btnCancel.SetBounds(S.Z(306), S.Z(436), S.Z(110), S.Z(46));
            btnCancel.Click += delegate { Close(); };
            Controls.Add(btnCancel);

            btnMain = new Pill();
            btnMain.Kind = "primary";
            btnMain.Text = uninstallMode ? "卸载" : "安装";
            btnMain.SetBounds(S.Z(428), S.Z(436), S.Z(158), S.Z(46));
            btnMain.Click += delegate { Go(); };
            Controls.Add(btnMain);

            close = new CloseBtn();
            close.SetBounds(S.Z(558), S.Z(26), S.Z(22), S.Z(22));
            close.Click += delegate { Close(); };
            Controls.Add(close);
            close.BringToFront();

            MouseDown += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { lastPoint = e.Location; dragging = true; } };
            MouseMove += delegate (object s, MouseEventArgs e) { if (dragging) { Left += e.X - lastPoint.X; Top += e.Y - lastPoint.Y; } };
            MouseUp += delegate { dragging = false; };
        }
        Point lastPoint;
        bool dragging;

        Label Lbl(Control parent, string text, float size, bool bold, Color c)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = S.F(size, bold);
            l.ForeColor = c;
            l.BackColor = parent.BackColor;
            l.AutoSize = false;
            parent.Controls.Add(l);
            return l;
        }

        void Browse()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "选择 AirPort 的安装目录";
                d.SelectedPath = fieldDir.Box.Text;
                if (d.ShowDialog(this) == DialogResult.OK) fieldDir.Box.Text = d.SelectedPath;
            }
        }

        void Go()
        {
            if (working) return;
            working = true;
            btnMain.Enabled = false;
            btnCancel.Enabled = false;
            btnMain.Text = uninstallMode ? "正在卸载…" : "正在安装…";
            if (fieldDir != null) fieldDir.Enabled = false;
            if (btnBrowse != null) btnBrowse.Enabled = false;
            if (ckDesk != null) ckDesk.Enabled = false;
            if (ckStart != null) ckStart.Enabled = false;
            if (ckLaunch != null) ckLaunch.Enabled = false;
            if (ckData != null) ckData.Enabled = false;

            string dir = uninstallMode ? "" : fieldDir.Box.Text;
            bool desk = ckDesk == null || ckDesk.Checked;
            bool start = ckStart == null || ckStart.Checked;
            bool launch = ckLaunch != null && ckLaunch.Checked;
            bool data = ckData != null && ckData.Checked;

            Thread t = new Thread(delegate ()
            {
                Action<int, string> prog = delegate (int p, string msg)
                {
                    try
                    {
                        BeginInvoke((Action)delegate
                        {
                            bar.Value = Math.Max(0, Math.Min(100, p));
                            bar.Invalidate();
                            lbStatus.Text = msg;
                            lbProg.Text = p + "%";
                        });
                    }
                    catch { }
                };

                string err = uninstallMode ? Setup.Uninstall(data, prog) : Setup.Install(dir, desk, start, prog);
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        working = false;
                        if (err != null)
                        {
                            lbStatus.ForeColor = Color.FromArgb(214, 60, 60);
                            lbStatus.Text = "失败：" + err;
                            btnMain.Enabled = true;
                            btnMain.Text = uninstallMode ? "重试卸载" : "重试安装";
                            btnCancel.Enabled = true;
                            if (fieldDir != null) fieldDir.Enabled = true;
                            if (btnBrowse != null) btnBrowse.Enabled = true;
                            return;
                        }

                        if (uninstallMode)
                        {
                            bar.Value = 100; bar.Invalidate();
                            lbStatus.ForeColor = S.Txt;
                            lbStatus.Text = "AirPort 已卸载";
                            btnMain.Text = "关闭";
                            btnMain.Enabled = true;
                            btnMain.Click -= null;
                            btnMain.Click += delegate { Close(); };
                            btnCancel.Visible = false;
                            return;
                        }

                        bar.Value = 100; bar.Invalidate();
                        lbStatus.ForeColor = S.Green;
                        lbStatus.Text = "安装完成 · 已在开始菜单与桌面创建入口";
                        lbProg.Text = "100%";
                        btnMain.Text = "完成";
                        btnMain.Enabled = true;
                        btnMain.Click += delegate { Close(); };
                        btnCancel.Visible = false;
                        if (launch)
                        {
                            try
                            {
                                string exe = Path.Combine(dir, Info.App + ".exe");
                                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir });
                            }
                            catch { }
                        }
                    });
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    class UninstallDialogGuard { }

    static class Program
    {
        [DllImport("shcore.dll")]
        static extern int SetProcessDpiAwareness(int value);

        [STAThread]
        static int Main(string[] args)
        {
            try { SetProcessDpiAwareness(1); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            S.InitDpi();

            bool silent = false;
            bool uninstall = false;
            bool noSc = false;
            string dir = "";
            foreach (string a in args)
            {
                string x = a.Trim();
                if (x.Equals("/S", StringComparison.OrdinalIgnoreCase)) silent = true;
                else if (x.Equals("/noshortcut", StringComparison.OrdinalIgnoreCase)) noSc = true;   // 自测用：不碰桌面与开始菜单
                else if (x.Equals("/uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
                else if (x.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) dir = x.Substring(3).Trim('"');
            }
            // 卸载统一交给已安装的主程序：AirPort.exe /uninstall
            if (uninstall)
            {
                string d0 = Setup.InstalledDir();
                if (d0.Length > 0 && File.Exists(Path.Combine(d0, Info.App + ".exe")))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Path.Combine(d0, Info.App + ".exe"), "/uninstall")
                        { WorkingDirectory = d0 });
                        return 0;
                    }
                    catch { }
                }
                MessageBox.Show("没有找到已安装的 AirPort，可能已经卸载了。", Info.App,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            if (silent)
            {
                if (uninstall)
                {
                    string err = Setup.Uninstall(false, null);
                    return err == null ? 0 : 1;
                }
                string e2 = Setup.Install(dir.Length > 0 ? dir : Setup.DefaultDir(), !noSc, !noSc, null);
                return e2 == null ? 0 : 1;
            }

            Application.Run(new SetupForm(dir, false, uninstall));
            return 0;
        }
    }
}
