using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace AirPort
{
    // 窗口左上角红黄绿圆点
    class WinDot : Control
    {
        public Color Fill = Color.Gray;
        public int Symbol = 0; // 1 减 2 加 3 叉
        bool hover = false;

        public WinDot()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Size = new Size(13, 13);
            Cursor = Cursors.Hand;
            BackColor = Ui.Bg;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
            Color c = hover ? Ui.Lerp(Fill, Color.Black, 0.08f) : Fill;
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (hover)
            {
                using (Pen p = new Pen(Color.FromArgb(80, 0, 0, 0), 1.2f))
                {
                    float cx = Width / 2f, cy = Height / 2f, s = 2.6f;
                    if (Symbol == 1) g.DrawLine(p, cx - s, cy, cx + s, cy);
                    else if (Symbol == 2) { g.DrawLine(p, cx - s, cy, cx + s, cy); g.DrawLine(p, cx, cy - s, cx, cy + s); }
                    else if (Symbol == 3) { g.DrawLine(p, cx - s, cy - s, cx + s, cy + s); g.DrawLine(p, cx + s, cy - s, cx - s, cy + s); }
                }
            }
        }
    }

    public partial class MainForm : Form
    {
        // 兼容旧逻辑里的颜色名
        static readonly Color BG = Ui.Bg;
        static readonly Color CARD = Ui.CardBg;
        static readonly Color LINE = Ui.Line;
        static readonly Color TXT = Ui.Txt;
        static readonly Color SUB = Ui.Sub;
        static readonly Color ACC = Ui.Accent;
        static readonly Color OK = Ui.Green;
        static readonly Color WARN = Ui.Orange;

        List<Node> nodes = new List<Node>();
        string currentNode = "";
        bool kernelUp = false;
        bool busy = false;
        volatile bool proxyStarting = false;
        bool autoSwitch = true;
        bool autoFollow = false;   // 「自动选择」模式：始终跟随最快节点
        Thread monitor;
        volatile bool monitorRun = false;        DateTime cooldownUntil = DateTime.MinValue;
        int noBetterBackoff = 120;                 // 没有更好节点时先 2 分钟、再 5 分钟、最多 10 分钟再看一次
        DateTime lastQuietHint = DateTime.MinValue; // 同类提示 10 分钟内只弹一次，不刷屏
        int port = 7897;
        int ctrlPort = 9099;
        int testPort = 17890;
        int testCtrl = 17891;
        const string GROUP = "PROXY";

        Label lbState, lbNode, lbSub, lbSpeedNum, lbSpeedCap, lbSpeedRes, lbStatus, lbProgress,
              lbListCount, lbListHint, lbListAge, lbPortTag, labelAuto, labelSys, labelAutoList, labelBoot;
        StatusChip chipState;
        bool exiting = false;
        /// <summary>更新替换前要求进程真退出：置位后关闭不再缩托盘，避免替换脚本一直等不到退出。</summary>
        public static bool QuitRequested = false;
        bool trayTipShown = false;
        PillButton btnFetch, btnStart, btnStop, btnOpen, btnLog;
        ToggleSwitch swAuto, swSys, swAutoList, swBoot;
        FieldBox fieldBox;
        TextBox txtPort, txtLog;
        NodeList nodeList;
        LineProgress pb;
        Card cardHero, cardBar, cardList, cardLog;
        Card cardChatAlert;                     // 概览页顶部「客服有新消息」提醒条
        Label lbAlertT, lbAlertS, lbAlertChev;
        DotBadge dotAlert;
        Toast toast;
        WinButton btnWinMin, btnWinMax, btnWinClose;
        IconButton btnGear;
        bool maxed = false;
        int lastFails = 0;
        int tickCount = 0;
        Rectangle restoreRect;
        System.Windows.Forms.Timer fadeTimer, logTimer, dailyTimer, logFlushTimer;
        System.Windows.Forms.Timer animTimer;   // 窗口最大化/还原/最小化的补间动画
        readonly List<string> logPending = new List<string>();   // 待刷进日志框的行（见 AppendLog）

        bool logOpen = false;
        float logH = 0f;

        DateTime lastFetch = DateTime.MinValue;
        volatile bool fetching = false;
        volatile bool fetchCancel = false;
        volatile bool retesting = false;
        HashSet<string> retestLive = new HashSet<string>();   // 正在测的节点
        HashSet<string> retestFail = new HashSet<string>();   // 测完连不上的节点
        bool quietList = false;
        bool cancelPending = false;
        string subUrl = "";
        string subNote = "";

        void CheckCancel()
        {
            if (fetchCancel) throw new Exception("__cancel__");
        }

        public MainForm()
        {
            Text = "AirPort";
            // 不设 Icon 的话任务栏和 Alt+Tab 会用 WinForms 的默认图标（那个红黄蓝小窗格），不是我们的作品图标
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            ClientSize = new Size(Ui.Z(1200), Ui.Z(820));
            MinimumSize = new Size(Ui.Z(900), Ui.Z(620));   // 允许拖到更小：900x620
            BackColor = BG;
            ForeColor = Ui.Txt;
            Font = Ui.F(9f, false);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.None;
            DoubleBuffered = true;
            KeyPreview = true;
            // 无边框窗口也必须带最小化/最大化框样式位，否则点任务栏图标系统不会下发「最小化」
            MinimizeBox = true;
            MaximizeBox = true;

            // 窗口按钮：Windows 风格，右上角
            btnWinMin = new WinButton(); btnWinMin.Kind = 0;
            // 无边框窗口交给系统做最小化没有收缩动画，这里自己补一段「缩小+淡出」的补间
            btnWinMin.Click += delegate { MinWindow(); };
            Controls.Add(btnWinMin);

            btnWinMax = new WinButton(); btnWinMax.Kind = 1;
            btnWinMax.Click += delegate { ToggleMax(); };
            Controls.Add(btnWinMax);

            btnWinClose = new WinButton(); btnWinClose.Kind = 2;
            btnWinClose.Click += delegate { Close(); };
            Controls.Add(btnWinClose);

            btnGear = new IconButton();
            btnGear.Click += delegate { ToggleSettings(); };
            Controls.Add(btnGear);
            BuildSettingsUI();

            // 主信息卡
            // 概览页第一条：客服有新消息就在首屏顶上亮一条，点进直接到对话
            cardChatAlert = new Card();
            cardChatAlert.Radius = 14f;
            cardChatAlert.UseShadow = false;
            cardChatAlert.Visible = false;
            cardChatAlert.Cursor = Cursors.Hand;
            Controls.Add(cardChatAlert);
            dotAlert = new DotBadge();
            dotAlert.Size = new Size(Z(8), Z(8));
            cardChatAlert.Controls.Add(dotAlert);
            lbAlertT = Mk("客服有新消息", 11f, true, Ui.Txt);
            lbAlertT.Cursor = Cursors.Hand;
            cardChatAlert.Controls.Add(lbAlertT);
            lbAlertS = Mk("点这里查看作者回复", 9f, false, Ui.Sub);
            lbAlertS.Cursor = Cursors.Hand;
            cardChatAlert.Controls.Add(lbAlertS);
            lbAlertChev = Mk("›", 12f, false, Ui.Sub2);
            lbAlertChev.Cursor = Cursors.Hand;
            cardChatAlert.Controls.Add(lbAlertChev);
            EventHandler alertGo = delegate { SetPage(4); };
            cardChatAlert.Click += alertGo;
            lbAlertT.Click += alertGo;
            lbAlertS.Click += alertGo;
            lbAlertChev.Click += alertGo;
            cardHero = new Card(); cardHero.Radius = 18f;
            Controls.Add(cardHero);

            lbState = Mk("●  未连接", 9.0f, true, Ui.Sub);
            lbState.Visible = false;
            cardHero.Controls.Add(lbState);

            chipState = new StatusChip();
            chipState.Text = "未连接";
            chipState.Accent = Ui.Sub2;
            cardHero.Controls.Add(chipState);

            lbNode = Mk("未启动代理", 17f, true, Ui.Txt);
            lbNode.AutoEllipsis = true;
            cardHero.Controls.Add(lbNode);

            lbSub = Mk("", 9.0f, false, Ui.Sub);
            cardHero.Controls.Add(lbSub);

            lbSpeedNum = Mk("0", 34f, true, Ui.Sub);
            lbSpeedNum.TextAlign = ContentAlignment.MiddleRight;
            cardHero.Controls.Add(lbSpeedNum);

            lbSpeedCap = Mk("KB/s · 实时速度", 9.5f, false, Ui.Sub);
            lbSpeedCap.TextAlign = ContentAlignment.MiddleRight;
            cardHero.Controls.Add(lbSpeedCap);

            // 下载测速的简短结果，贴在按钮左边，不占大数字（大数字永远是实时速度）
            lbSpeedRes = Mk("", 9.0f, true, Ui.Accent);
            lbSpeedRes.TextAlign = ContentAlignment.MiddleRight;
            cardHero.Controls.Add(lbSpeedRes);

            // 操作卡
            cardBar = new Card(); cardBar.Radius = 16f;
            Controls.Add(cardBar);

            btnFetch = new PillButton(); btnFetch.Text = "获取免费节点"; btnFetch.Style = PillButton.Kind.Primary; btnFetch.Radius = 11f;
            btnFetch.SetBounds(18, 18, 128, 42);
            btnFetch.Click += delegate { BeginFetch(); };
            cardBar.Controls.Add(btnFetch);

            btnStart = new PillButton(); btnStart.Text = "启动代理"; btnStart.Style = PillButton.Kind.Tinted; btnStart.Radius = 11f;
            btnStart.SetBounds(154, 18, 100, 42);
            btnStart.Click += delegate { StartProxy(); };
            cardBar.Controls.Add(btnStart);

            btnStop = new PillButton(); btnStop.Text = "停止"; btnStop.Style = PillButton.Kind.Gray; btnStop.Radius = 11f;
            btnStop.SetBounds(262, 18, 72, 42);
            btnStop.Click += delegate { StopProxy(true); };
            cardBar.Controls.Add(btnStop);

            btnOpen = new PillButton(); btnOpen.Text = "节点清单"; btnOpen.Style = PillButton.Kind.Plain; btnOpen.Radius = 11f; btnOpen.Small = true;
            btnOpen.SetBounds(342, 18, 84, 42);
            btnOpen.Click += delegate { ShowInventory(); };
            cardBar.Controls.Add(btnOpen);

            btnLog = new PillButton(); btnLog.Text = "运行日志"; btnLog.Style = PillButton.Kind.Plain; btnLog.Radius = 11f; btnLog.Small = true;
            btnLog.SetBounds(434, 18, 84, 42);
            btnLog.Click += delegate { ToggleLog(); };
            cardBar.Controls.Add(btnLog);

            swAuto = new ToggleSwitch(); swAuto.Checked = true;
            swAuto.CheckedChanged += delegate
            {
                autoSwitch = swAuto.Checked;
                if (swAutoList != null && swAutoList.Checked != autoSwitch) swAutoList.Checked = autoSwitch;
                UpdateFetchStat();
            };
            cardBar.Controls.Add(swAuto);

            swSys = new ToggleSwitch(); swSys.Checked = true;
            // 勾掉开关必须立刻还原系统代理，否则代理已停但注册表还指着本机端口＝整机断网
            swSys.CheckedChanged += delegate
            {
                try
                {
                    if (swSys.Checked)
                    {
                        // 设置里关掉「接管系统代理」时，顶栏手动打开就算明确授权：同步把设置项打开
                        if (!set.TakeSystemProxy)
                        {
                            set.TakeSystemProxy = true;
                            SaveSet();
                            ApplySetToUI();
                            Core.Log("顶栏打开系统代理，已同步开启「接管 Windows 系统代理」");
                        }
                        if (kernelUp) Core.SetSystemProxy(true, "127.0.0.1:" + port);
                    }
                    else
                    {
                        // 手动关掉顶栏开关就是明确不接管：写回设置，下次「启用代理」不再偷偷接管
                        if (set.TakeSystemProxy)
                        {
                            set.TakeSystemProxy = false;
                            SaveSet();
                        }
                        Core.RestoreSystemProxy();
                    }
                    Core.Log("系统代理: " + (swSys.Checked ? "开" : "关（已还原系统网络设置）"));
                }
                catch (Exception ex) { Core.Log("切换系统代理失败: " + ex.Message); }
            };
            cardBar.Controls.Add(swSys);

            labelAuto = Mk("自动切换", 10f, false, Ui.Txt); labelAuto.TextAlign = ContentAlignment.MiddleRight;
            cardBar.Controls.Add(labelAuto);

            labelSys = Mk("系统代理", 10f, false, Ui.Txt); labelSys.TextAlign = ContentAlignment.MiddleRight;
            cardBar.Controls.Add(labelSys);

            // 开机自启：底部常驻一格，不用进设置页翻
            swBoot = new ToggleSwitch();
            swBoot.CheckedChanged += delegate
            {
                if (set.AutoStart == swBoot.Checked) return;
                set.AutoStart = swBoot.Checked;
                SaveSet();
                ApplyAutoStart();
                ApplySetToUI();
                ShowToast(swBoot.Checked ? "已开启开机自启" : "已关闭开机自启", swBoot.Checked ? Ui.Green : Ui.Sub);
            };
            cardBar.Controls.Add(swBoot);

            labelBoot = Mk("开机自启", 10f, false, Ui.Txt); labelBoot.TextAlign = ContentAlignment.MiddleRight;
            cardBar.Controls.Add(labelBoot);

            lbPortTag = Mk("端口", 10f, false, Ui.Sub); lbPortTag.TextAlign = ContentAlignment.MiddleRight;
            cardBar.Controls.Add(lbPortTag);

            txtPort = new TextBox();
            txtPort.Text = "7897";
            txtPort.BorderStyle = BorderStyle.None;
            txtPort.TextAlign = HorizontalAlignment.Center;
            txtPort.BackColor = Color.FromArgb(242, 242, 247);
            txtPort.ForeColor = Ui.Txt;
            txtPort.Font = Ui.F(10f, false);
            fieldBox = new FieldBox();
            cardBar.Controls.Add(fieldBox);
            fieldBox.Controls.Add(txtPort);

            // 底部这条「端口」也要像设置页一样改完就存，不然改完点关闭缩到托盘就白改
            txtPort.Leave += delegate
            {
                int np;
                if (!int.TryParse((txtPort.Text ?? "").Trim(), out np) || np < 1 || np > 65535)
                {
                    txtPort.Text = set.Port.ToString();
                    return;
                }
                if (np == set.Port) return;
                set.Port = np;
                SaveSet();
                if (txtPortSet != null) txtPortSet.Text = np.ToString();
                Core.Log("代理端口改为 " + np + "（下次启用代理生效）");
                ShowToast("端口已保存为 " + np + "，下次启用代理生效", Ui.Green);
            };

            // 状态 + 进度
            lbStatus = Mk("就绪 · 点「获取免费节点」开始", 9.5f, false, Ui.Sub);
            lbStatus.BackColor = BG;
            Controls.Add(lbStatus);

            pb = new LineProgress();
            pb.BackColor = BG;
            Controls.Add(pb);

            lbProgress = Mk("", 9.0f, false, Ui.Sub2);
            lbProgress.BackColor = BG;
            Controls.Add(lbProgress);

            // 节点卡
            cardList = new Card(); cardList.Radius = 16f;
            Controls.Add(cardList);

            lbListCount = Mk("可用节点", 11f, true, Ui.Txt);
            cardList.Controls.Add(lbListCount);

            lbListHint = Mk("双击节点可手动切换", 9.0f, false, Ui.Sub);
            lbListHint.TextAlign = ContentAlignment.MiddleRight;
            lbListHint.Visible = false;
            cardList.Controls.Add(lbListHint);

            // 获取时间：和手机端一样，超过一天就换成醒目的提醒色，提示重新获取
            lbListAge = Mk("", 8.5f, false, Ui.Sub2);
            lbListAge.TextAlign = ContentAlignment.MiddleRight;
            lbListAge.AutoEllipsis = true;
            lbListAge.Visible = false;
            cardList.Controls.Add(lbListAge);

            labelAutoList = Mk("自动切换", 9f, false, Ui.Sub);
            labelAutoList.TextAlign = ContentAlignment.MiddleRight;
            cardList.Controls.Add(labelAutoList);

            swAutoList = new ToggleSwitch(); swAutoList.Checked = true;
            swAutoList.CheckedChanged += delegate
            {
                autoSwitch = swAutoList.Checked;
                if (swAuto != null && swAuto.Checked != autoSwitch) swAuto.Checked = autoSwitch;
                Core.Log("自动切换: " + (autoSwitch ? "开" : "关"));
                UpdateFetchStat();
            };
            cardList.Controls.Add(swAutoList);

            nodeList = new NodeList();
            nodeList.RowActivated += delegate { ManualSwitch(); };
            nodeList.RowRightClicked += delegate { ShowNodeMenu(); };
            cardList.Controls.Add(nodeList);

            // 日志卡
            cardLog = new Card(); cardLog.Radius = 16f;
            Controls.Add(cardLog);

            txtLog = new TextBox();
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.White;
            txtLog.ForeColor = Color.FromArgb(120, 120, 128);
            txtLog.BorderStyle = BorderStyle.None;
            // 日志和正文用同一套界面字体（像素单位 + 同字号）：原来用 Consolas 等宽，中文没有字形会回退成宋体，
        // 小字号下中文字被拉宽、和英文不在一个节奏上，看着就是「变形」。数字靠界面字体自带的等宽数字对齐。
        txtLog.Font = Ui.F(8f, false);
            cardLog.Controls.Add(txtLog);

            // 日志卡头：左边标题（运行日志 / 获取完成报告），右上一个胶囊在两种视图间切换
            lbLogTitle = Mk("运行日志", 11f, true, Ui.Txt);
            cardLog.Controls.Add(lbLogTitle);

            btnLogSwitch = new PillButton();
            btnLogSwitch.Text = "看报告";
            btnLogSwitch.Style = PillButton.Kind.Tinted;
            btnLogSwitch.Radius = 12f;
            btnLogSwitch.Small = true;
            btnLogSwitch.Visible = false;
            btnLogSwitch.Click += delegate { SetShowReport(!showReport); };
            cardLog.Controls.Add(btnLogSwitch);

            // 报告视图：和日志共用同一块区域，内容高了自带滚动条
            panelRep = new Panel();
            panelRep.BackColor = Color.White;
            panelRep.AutoScroll = true;
            panelRep.Visible = false;
            cardLog.Controls.Add(panelRep);

            repView = new RepView();
            repView.Visible = false;
            panelRep.Controls.Add(repView);

            BuildHome();

            toast = new Toast();
            Controls.Add(toast);

            BuildClash();

            Core.OnLog = delegate(string s) { AppendLog(s); };
            LoadRecentLog();
            FormClosing += delegate(object s0, FormClosingEventArgs e0)
            {
                if (!exiting && !QuitRequested && set.CloseToTray)
                {
                    e0.Cancel = true;
                    HideToTray();
                    return;
                }
                monitorRun = false;
                try { Core.RestoreSystemProxy(); } catch { }
                try { Core.StopKernel(); } catch { }
                try { Core.LogFlush(); } catch { }      // 日志是攒着写的，关窗前把最后几行落盘
                try { if (tray != null) tray.Visible = false; } catch { }
            };

            logTimer = new System.Windows.Forms.Timer(); logTimer.Interval = 15;
            logTimer.Tick += delegate
            {
                float target = logOpen ? 158f : 0f;
                float d = target - logH;
                if (Math.Abs(d) < 2f) { logH = target; logTimer.Stop(); }
                else logH += d * 0.28f;
                LayoutAll();
            };

            logFlushTimer = new System.Windows.Forms.Timer(); logFlushTimer.Interval = 200;
            logFlushTimer.Tick += delegate { FlushLogBox(); CheckFreeProxyLimit(); SysProxyWatchdog(); };
            logFlushTimer.Start();

            fadeTimer = new System.Windows.Forms.Timer(); fadeTimer.Interval = 15;
            fadeTimer.Tick += delegate
            {
                Opacity += 0.09;
                if (Opacity >= 1.0) { Opacity = 1.0; fadeTimer.Stop(); }
            };

            Load += delegate
            {
                LayoutAll();
                Opacity = 0.2;
                fadeTimer.Start();
                LoadIgnoreSet();              // 右键忽略过的节点，跨启动记住
                LoadLastResult();
                LoadSet();
                Vip.Load();                   // 本机会员授权（离线，只读本地文件）
                Stats.Start();                // 匿名装机统计：一天最多报一次，失败静默
            try { Core.Log("[core] ready=" + ApCore.Ready + " intact=" + Guard.Intact + " hardened=" + ApCore.Hardened() + " selftest=" + ApCore.SelfTest() + " vip=" + Vip.IsVip + " fetchLeft=" + Vip.FetchLeft); } catch { }
                Notif.Load();                 // 客服未读状态（红点用）
                UpdateUnreadDot();            // 启动就把红点亮出来，别等下一轮轮询
                ApplyVipToUI();
                if (dotUnread != null) dotUnread.Visible = Notif.Unread > 0;   // 上次没看完的未读，开机就挂着红点
                // 截图核对用：直接用某一页启动（NP_START_PAGE=4 就是会员页）
                string sp = Environment.GetEnvironmentVariable("NP_START_PAGE");
                int spn = 0;
                if (!string.IsNullOrEmpty(sp) && int.TryParse(sp, out spn) && spn >= 0 && spn <= 4) SetPage(spn);
                // 自测用：NP_SET_TAB=1 直接落到设置页的第 2 个分区（核对红点是否跟着分区走）
                string stb = Environment.GetEnvironmentVariable("NP_SET_TAB");
                int stbn = 0;
                if (!string.IsNullOrEmpty(stb) && int.TryParse(stb, out stbn) && stbn >= 0 && stbn <= 5)
                {
                    try { SetTab(stbn); } catch { }
                }
                // 自动化核对用：NP_AUTO_FETCH=1 时启动后自动跑一次获取（不影响正常使用）
                if (Environment.GetEnvironmentVariable("NP_AUTO_FETCH") == "1")
                {
                    System.Windows.Forms.Timer autoT = new System.Windows.Forms.Timer();
                    autoT.Interval = 2500;
                    autoT.Tick += delegate
                    {
                        autoT.Stop();
                        autoT.Dispose();
                        try { BeginFetch(); } catch { }
                    };
                    autoT.Start();
                }
                // 自测用：NP_TEST_SETMODE=quick/full 启动后按设定时刻调用一次模式切换（验证「获取中禁止切换」的逻辑）
                string tm = Environment.GetEnvironmentVariable("NP_TEST_SETMODE");
                if (!string.IsNullOrEmpty(tm))
                {
                    int delay = 3000;
                    int.TryParse(Environment.GetEnvironmentVariable("NP_TEST_SETMODE_DELAY") ?? "", out delay);
                    if (delay < 0) delay = 3000;
                    System.Windows.Forms.Timer tmT = new System.Windows.Forms.Timer();
                    tmT.Interval = delay;
                    tmT.Tick += delegate
                    {
                        tmT.Stop(); tmT.Dispose();
                        Core.Log("[selftest] 触发模式切换：" + tm);
                        try { SetFetchMode(string.Equals(tm, "full", StringComparison.OrdinalIgnoreCase)); } catch (Exception ex) { Core.Log("[selftest] 异常 " + ex.Message); }
                    };
                    tmT.Start();
                }
                // 「优先连接地区」不跨启动保留：每次打开都回到第一项「不限 · 全球最快」
                set.PreferCountry = "";
                // 设置读进来后要把界面同步一遍，再按「优先连接地区」重排节点列表，
                // 否则开机第一屏的优先地区、置顶顺序都还是默认值
                ApplySetToUI();
                FillList();
                Core.CleanOldLogs();          // 按「日志保留天数」清掉过期的滚动日志
                // 程序可能被挪过位置（换安装目录、从旧目录升级），开机自启的注册表项要跟着刷新，
                // 否则自启指向一个已经不存在的 exe，用户以为开了自启却没反应
                if (set.AutoStart) ApplyAutoStart();

                // 启动体检订阅源：内置源挂了要能自己找新的补上，保证抓取时手里有 16~20 个可用源。
                // 放后台线程做，不挡界面；体检结果写进 sources.json，下次启动也能直接拿来用。
                bool uiCheckModeStartup = Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--uicheck";
                if (!uiCheckModeStartup)
                {
                    Thread chk = new Thread(new ThreadStart(delegate
                    {
                        try
                        {
                            Core.Log("====== 订阅源体检开始（目标 16~20 个可用）======");
                            string note = Core.CheckSources(delegate(int done, int total)
                            {
                                Safe(delegate { Status("正在体检订阅源 " + done + "/" + total, TXT); });
                            });
                            Core.Log("订阅源体检结果：" + note);
                            Safe(delegate
                            {
                                Status("订阅源：" + note, TXT);
                            });
                            if (Core.ActiveSources.Count < Core.SourcesMin)
                                Safe(delegate { ShowToast("可用订阅源只有 " + Core.ActiveSources.Count + " 个，已把备用池试完", Ui.Orange); });
                        }
                        catch (Exception ex) { Core.Log("订阅源体检异常: " + ex.Message); }
                    }));
                    chk.IsBackground = true;
                    chk.Start();
                }
                LoadMeta();
                RefreshSub();
                txtPort.Text = set.Port.ToString();
                ApplyFloatUi();               // 上次开着悬浮速度窗就自动还原，位置也照上次
                if (!Core.HasGeo())
                {
                    // 分流库缺失会让「国内直连」规则降级，启动就在后台补，补上后下次启用代理即生效
                    ShowToast("正在后台下载分流库（国内直连需要它）", Ui.Orange);
                    Thread gt = new Thread(new ThreadStart(delegate { Core.FetchGeoIfMissing(); }));
                    gt.IsBackground = true;
                    gt.Start();
                }
                // 「启动时自动开代理」原先只把顶栏系统代理开关点亮，代理其实没开：用户以为勾上就自动连，
                // 开机后浏览器依旧直连，表现就是国外站点打不开。这里真的按设置把代理拉起来。
                if (set.AutoProxy)
                {
                    swSys.Checked = true;
                    bool freeOut = Vip.EnforceFreeLimits && !Vip.IsVip && Vip.ProxyLeftMs <= 0;
                    if (!kernelUp && nodes.Count > 0 && !freeOut && !fetching)
                    {
                        Core.Log("设置里开着「启动时自动开代理」，启动后自动启用");
                        StartProxy();
                    }
                }
                // 启动后自动检查新版本：只查不装，发现新版本先问用户
                AutoCheckUpdateOnce();
                if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--uitextcheck")
                {
                    try
                    {
                        LayoutAll();
                        Application.DoEvents();
                        DumpTextOverflow();
                    }
                    catch { }
                    Environment.Exit(0);
                }
                if (Environment.GetCommandLineArgs().Length > 1 && Environment.GetCommandLineArgs()[1] == "--uicheck")
                {
                    // 界面链路自检。之前这套代码在启动流程里被单实例闸门挡住：已经有实例在跑时，
                    // --uicheck 直接 return 0 退出，一条日志都不写，看着像"通过"，其实什么都没测。
                    // 现在：--uicheck 绕过单实例闸门（见 Main），并且自己写 uicheck.log、用退出码表示结果。
                    bool pass = true;
                    Action<string> ck = delegate(string line)
                    {
                        Core.Log("[uicheck] " + line);
                        try { File.AppendAllText(Path.Combine(Core.DataDir, "uicheck.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + line + "\r\n"); }
                        catch { }
                    };
                    try { File.WriteAllText(Path.Combine(Core.DataDir, "uicheck.log"), ""); } catch { }
                    Func<bool> proxyAlive = delegate
                    {
                        try
                        {
                            HttpWebRequest r = (HttpWebRequest)WebRequest.Create("https://www.gstatic.com/generate_204");
                            r.Proxy = new WebProxy("127.0.0.1:" + set.Port);
                            r.Timeout = 6000;
                            r.ReadWriteTimeout = 6000;
                            using (HttpWebResponse resp = (HttpWebResponse)r.GetResponse())
                            {
                                return (int)resp.StatusCode == 204;
                            }
                        }
                        catch { return false; }
                    };

                    System.Windows.Forms.Timer st = new System.Windows.Forms.Timer();
                    st.Interval = 2500;
                    st.Tick += delegate(object s1, EventArgs e1)
                    {
                        st.Stop();
                        ck("阶段1 初始 autoSwitch=" + autoSwitch + " 列表开关=" + (swAutoList != null && swAutoList.Checked));
                        ApplyAutoSelect();
                        ck("阶段2 自动选择后 autoSwitch=" + autoSwitch + " 列表开关=" + (swAutoList != null && swAutoList.Checked) + " 设置页开关=" + (swAuto != null && swAuto.Checked));
                        if (!autoSwitch) pass = false;
                        PowerClick();
                        ck("阶段3 已调用启用代理");
                        System.Windows.Forms.Timer st2 = new System.Windows.Forms.Timer();
                        st2.Interval = 22000;
                        st2.Tick += delegate(object s2, EventArgs e2)
                        {
                            st2.Stop();
                            bool alive = proxyAlive();
                            ck("阶段4 kernelUp=" + kernelUp + " 当前节点=" + currentNode + " 代理 204=" + alive);
                            if (!kernelUp || !alive) pass = false;
                            nodeList.SelectRow(1);
                            ManualSwitch();
                            ck("阶段5 切节点后 autoSwitch=" + autoSwitch + " 列表开关=" + (swAutoList != null && swAutoList.Checked) + " 设置页开关=" + (swAuto != null && swAuto.Checked));
                            PowerClick();
                            ck("阶段6 已调用停止代理");
                            System.Windows.Forms.Timer st3 = new System.Windows.Forms.Timer();
                            st3.Interval = 9000;
                            st3.Tick += delegate(object s3, EventArgs e3)
                            {
                                st3.Stop();
                                string srv;
                                bool pointLocal = Core.SystemProxyPointsToLocal(out srv);
                                bool kernelGone = true;
                                try
                                {
                                    foreach (System.Diagnostics.Process pr in System.Diagnostics.Process.GetProcessesByName("mihomo")) kernelGone = false;
                                }
                                catch { }
                                ck("阶段7 停止后 系统代理仍指向本机=" + pointLocal + " server=" + srv + " 内核已退出=" + kernelGone);
                                if (pointLocal || !kernelGone) pass = false;

                                // 阶段8：设置项必须改完立刻落盘，并且真的影响到生成的配置
                                // （以前必须点「保存设置」，点关闭直接缩托盘，改动等于白改）
                                bool oldDomestic = set.DomesticDirect;
                                ApplySetToUI();
                                swDomestic.Checked = !oldDomestic;
                                System.Threading.Thread.Sleep(600);
                                string js2 = Core.LoadSettings();
                                bool savedNow = js2 != null && js2.IndexOf("\"DomesticDirect\":" + (!oldDomestic ? "true" : "false")) >= 0;
                                ck("阶段8 切换国内直连开关后 settings.json 立即落盘=" + savedNow);
                                if (!savedNow) pass = false;
                                SaveAliveFile();
                                string yaml = "";
                                try { yaml = File.ReadAllText(Path.Combine(Core.DataDir, "clash.yaml")); } catch { }
                                bool hasGeo = yaml.IndexOf("GEOSITE,cn") >= 0;
                                bool expectGeo = !oldDomestic;   // 切换后若国内直连被打开，配置里才有 GEOSITE,cn
                                ck("阶段8 生成的 clash.yaml 国内直连生效=" + (hasGeo == expectGeo) + "（含 GEOSITE,cn=" + hasGeo + "）");
                                if (hasGeo != expectGeo) pass = false;
                                // 复原，别把用户的设置改坏
                                swDomestic.Checked = oldDomestic;
                                System.Threading.Thread.Sleep(400);
                                SaveAliveFile();
                                ck("阶段8 已复原国内直连=" + set.DomesticDirect);

                                // 阶段9：1.18 新增的设置项必须真的生效，不是摆着好看的开关
                                // 9a 端口占用避让：占住一个端口，必须换到别的空闲端口
                                int busyPort = 0;
                                System.Net.Sockets.TcpListener blocker = null;
                                try
                                {
                                    for (int bp = 38000; bp < 38100 && blocker == null; bp++)
                                    {
                                        try
                                        {
                                            blocker = new System.Net.Sockets.TcpListener(IPAddress.Any, bp);
                                            blocker.Start();
                                            busyPort = bp;
                                        }
                                        catch { blocker = null; }
                                    }
                                    int alt = busyPort > 0 ? EnsurePortFree(busyPort) : -1;
                                    bool okPort = busyPort > 0 && alt != busyPort && !PortFree(busyPort) && PortFree(alt);
                                    ck("阶段9a 端口占用避让：占住 " + busyPort + " → 自动改用 " + alt + " 可用=" + okPort);
                                    if (!okPort) pass = false;
                                }
                                catch (Exception ex) { ck("阶段9a 异常 " + ex.Message); pass = false; }
                                finally { if (blocker != null) { try { blocker.Stop(); } catch { } } }

                                // 9b 协议白名单 + 排除关键词必须真的筛掉节点
                                string oldAllow = set.ProtocolAllow, oldEx = set.ExcludeWords;
                                try
                                {
                                    List<Node> fake = new List<Node>();
                                    fake.Add(new Node()); fake[0].Name = "US-01"; fake[0].Type = "ss"; fake[0].Server = "1.1.1.1";
                                    fake.Add(new Node()); fake[1].Name = "HK-02"; fake[1].Type = "vmess"; fake[1].Server = "2.2.2.2";
                                    fake.Add(new Node()); fake[2].Name = "剩余流量-HK"; fake[2].Type = "ss"; fake[2].Server = "3.3.3.3";
                                    set.ProtocolAllow = "ss";
                                    set.ExcludeWords = "剩余流量";
                                    int drop;
                                    List<Node> kept = FilterNodes(fake, out drop);
                                    bool okFilter = kept.Count == 1 && kept[0].Name == "US-01" && drop == 2;
                                    ck("阶段9b 协议白名单 ss + 排除「剩余流量」：剩 " + kept.Count + " 个（US-01）、滤掉 " + drop + " 个 → " + okFilter);
                                    if (!okFilter) pass = false;
                                }
                                catch (Exception ex) { ck("阶段9b 异常 " + ex.Message); pass = false; }
                                finally { set.ProtocolAllow = oldAllow; set.ExcludeWords = oldEx; }

                                // 9c 新增设置项要能落盘并被下次启动读到
                                try
                                {
                                    int oldLv = set.LogLevel, oldDays = set.LogDays, oldStrikes = set.SwitchStrikes;
                                    string oldSm = set.SwitchMode;
                                    set.LogLevel = 3; set.LogDays = 9; set.SwitchStrikes = 3; set.SwitchMode = "failover";
                                    SaveSet();
                                    string js3 = Core.LoadSettings();
                                    bool okSave = js3 != null && js3.IndexOf("\"LogLevel\":3") >= 0 && js3.IndexOf("\"LogDays\":9") >= 0
                                                  && js3.IndexOf("\"SwitchStrikes\":3") >= 0 && js3.IndexOf("\"failover\"") >= 0;
                                    ck("阶段9c 新增设置项落盘（日志级别/保留天数/连续次数/切换策略）=" + okSave);
                                    if (!okSave) pass = false;
                                    set.LogLevel = oldLv; set.LogDays = oldDays; set.SwitchStrikes = oldStrikes; set.SwitchMode = oldSm;
                                    SaveSet();
                                }
                                catch (Exception ex) { ck("阶段9c 异常 " + ex.Message); pass = false; }

                                ck("结论=" + (pass ? "通过" : "失败"));
                                Core.LogFlush();
                                Environment.Exit(pass ? 0 : 1);
                            };
                            st3.Start();
                        };
                        st2.Start();
                    };
                    st.Start();
                }

                // 结果超过 12 小时就在后台自动更新一次（旧节点先可用，点启用代理会立即放弃更新）
                // --uicheck 自检期间不自动抓取：抓取会占住测速内核，把「启用代理」这一步搅黄，
                // 以前因此出现假失败（阶段4 kernelUp=False），跟真实功能无关。
                string modeArg = Environment.GetCommandLineArgs().Length > 1
                    ? Environment.GetCommandLineArgs()[1] : "";
                bool uiCheckMode = modeArg == "--uicheck" || modeArg == "--shot";
                bool stale = lastFetch == DateTime.MinValue || DateTime.Now.Subtract(lastFetch).TotalHours >= 12;
                // 首次安装（磁盘上还没有 settings.json）打开就先自动抓一轮免费节点，并明确提示用户，
                // 省得第一次进来看到空列表不知道要点哪里
                bool firstRun = Core.LoadSettings() == null;
                if (uiCheckMode) { }
                else if (firstRun)
                {
                    Status("第一次使用 · 正在自动获取免费节点…", WARN);
                    ShowToast("首次使用：已开始自动获取免费节点，筛完自动选最快的一个", Ui.Accent);
                    Core.Log("首次启动：自动获取免费节点");
                    BeginFetch();
                }
                else if (set.AutoFetch) { BeginFetch(); }
                else if (stale)
                {
                    string tip = lastFetch == DateTime.MinValue ? "还没有可用节点，正在自动抓取并筛选…"
                        : "上次筛选已超过 12 小时，正在后台更新节点（现有 " + nodes.Count + " 个仍可用）";
                    Status(tip, WARN);
                    ShowToast("节点结果已过期，后台自动更新中", Ui.Accent);
                    BeginFetch();
                }
            };
            Resize += delegate { LayoutAll(); };
        }

        // 布局缩放：设计像素 → 实际像素。K=1 时原样返回，高 DPI 屏上整体等比放大
        static int Z(float v) { return Ui.Z(v); }
        static float Zf(float v) { return Ui.Zf(v); }

        Label Mk(string text, float size, bool bold, Color c)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = c;
            l.BackColor = Color.White;
            l.Font = Ui.F(size, bold);
            l.AutoSize = false;
            return l;
        }

        // ---------------- 文字溢出自检（--uitextcheck） ----------------
        // 用户反馈过「文字显示不全」：布局算完之后，把每个控件里文本实际需要的宽高
        // 和控件拿到的宽高比一遍，溢出的写进 uitextcheck.log，不用靠肉眼一页页翻。
        void TextOverflowWalk(Control parent, StringBuilder sb)
        {
            foreach (Control c in parent.Controls)
            {
                string t = c.Text;
                // 只看真正显示出来的控件：隐藏页面/旧面板里的控件没有布局过，
                // 报出来是假报警，会把真问题淹掉
                if (!string.IsNullOrEmpty(t) && c.Visible && !(c is TextBox) && !(c is ComboBox))
                {
                    try
                    {
                        Size need = TextRenderer.MeasureText(t, c.Font);
                        int availW = c.ClientSize.Width;
                        int availH = c.ClientSize.Height;
                        string flat = t.Replace("\r", " ").Replace("\n", " ");
                        if (availW > 0 && need.Width > availW + 2)
                            sb.AppendLine("宽溢出  " + c.GetType().Name + "  控件=" + availW + "px  需要=" + need.Width + "px  文字=" + flat);
                        else if (availH > 0 && need.Height > availH + 3 && c is Label)
                            sb.AppendLine("高溢出  " + c.GetType().Name + "  控件=" + availH + "px  需要=" + need.Height + "px  文字=" + flat);
                    }
                    catch { }
                }
                TextOverflowWalk(c, sb);
            }
        }

        void DumpTextOverflow()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("AirPort UI 文字溢出检查 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            // 四个栏目分开扫：每页控件都是切页时才真正布局的；设置页还要按五个分区各扫一遍
            string[] nm = new string[] { "概览", "节点", "获取", "设置", "会员" };
            for (int p = 0; p < nm.Length; p++)
            {
                try
                {
                    SetPage(p);
                    Application.DoEvents();
                    sb.AppendLine("---- 第" + (p + 1) + "页 · " + nm[p] + " ----");
                    TextOverflowWalk(this, sb);
                    if (p == 3)
                    {
                        for (int t = 0; t < TabNames.Length; t++)
                        {
                            SetTab(t);
                            Application.DoEvents();
                            sb.AppendLine("---- 设置 · " + TabNames[t] + " ----");
                            TextOverflowWalk(this, sb);
                        }
                    }
                }
                catch (Exception ex) { sb.AppendLine("第" + (p + 1) + "页异常: " + ex.Message); }
            }
            try { File.WriteAllText(Path.Combine(Core.DataDir, "uitextcheck.log"), sb.ToString(), Encoding.UTF8); } catch { }
        }

        // ---------------- 窗口外壳 ----------------
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // 关键：WinForms 会在建窗和后续样式重算时按 FormBorderStyle 覆盖 Style，
        // 所以光在 OnHandleCreated 里 SetWindowLong 补 WS_MINIMIZEBOX 会被抹掉。
        // 必须在 CreateParams 这一层就把这两位带上，任务栏点图标才会真的最小化。
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_MINIMIZEBOX 只有在同时带 WS_SYSMENU 时才真正生效：
                // 缺了 WS_SYSMENU，任务栏点程序图标第一次点不会最小化（要点两下）。
                cp.Style |= 0x00080000 | 0x00020000 | 0x00010000;   // WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int pref = 2;
                DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
            }
            catch { }
            // 补上最小化/最大化框样式：无边框窗口默认没有这两位，任务栏里的窗口按钮（最小化）会失效
            try
            {
                int st = GetWinLong(Handle, -16);
                SetWinLong(Handle, -16, st | 0x00020000 | 0x00010000);   // WS_MINIMIZEBOX | WS_MAXIMIZEBOX
            }
            catch { }
        }

        FormWindowState lastLogState = FormWindowState.Normal;
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { Core.Log("[win] shown state=" + WindowState + " rect=" + Bounds.X + "," + Bounds.Y + " " + Bounds.Width + "x" + Bounds.Height); } catch { }
            // 兜底：从「免责声明」门槛窗交接到主窗口时，个别机器上系统会把新窗口以最小化状态显示出来
            // （用户看到的就是「启动后程序不见了」）。这里强制拉回正常状态并抢到前台。
            try
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    WindowState = FormWindowState.Normal;
                    try { Core.Log("[win] 启动时被系统置为最小化，已拉回正常"); } catch { }
                }
                Activate();
                BringToFront();
            }
            catch { }
        }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState != lastLogState)
            {
                lastLogState = WindowState;
                try { Core.Log("[win] state -> " + WindowState); } catch { }
            }
        }

        const int WM_NCHITTEST = 0x84;
        const int WM_SYSCOMMAND = 0x0112;
        const int WM_GETMINMAXINFO = 0x0024;
        const int WM_SIZE = 0x0005;
        const int SC_MINIMIZE = 0xF020;
        const int SC_MAXIMIZE = 0xF030;
        const int SC_RESTORE = 0xF120;

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int GetWinLong(IntPtr h, int idx);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        static extern int SetWinLong(IntPtr h, int idx, int val);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        static extern bool PostMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct NMPOINT { public int X; public int Y; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MINMAXINFO
        {
            public NMPOINT ptReserved;
            public NMPOINT ptMaxSize;
            public NMPOINT ptMaxPosition;
            public NMPOINT ptMinTrackSize;
            public NMPOINT ptMaxTrackSize;
        }

        // ---------- 窗口动画 ----------
        // Windows 默认的最大化/最小化动画是 DWM 拿一张「快照」整体缩放，本身不重画窗口内容，所以很顺。
        // 无边框窗口自己逐帧改 Bounds 会把每一帧的界面重画一遍（一套界面画一次要几十毫秒），必然掉帧。
        // 这里照样做：先抓一张当前画面，用无边框「影子窗」逐帧缩放这张图，动画结束再落到真窗口。

        /// <summary>抓窗口当前画面（物理像素）。</summary>
        Bitmap SnapWindow()
        {
            try
            {
                Rectangle r = Bounds;
                if (r.Width < 16 || r.Height < 16) return null;
                Bitmap b = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(b))
                    g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(r.Width, r.Height), CopyPixelOperation.SourceCopy);
                return b;
            }
            catch { return null; }
        }

        void GhostAnim(Bitmap snap, Rectangle from, Rectangle to, int ms, bool fade, Action applyEnd, Action done)
        {
            if (animTimer == null) { animTimer = new System.Windows.Forms.Timer(); animTimer.Interval = 15; }
            animTimer.Stop();
            GhostSnap ghost = null;
            if (snap != null)
            {
                try
                {
                    ghost = new GhostSnap(snap);
                    ghost.SetBounds(from.X, from.Y, Math.Max(16, from.Width), Math.Max(16, from.Height));
                    ghost.Show();
                    ghost.Update();
                }
                catch { try { if (ghost != null) ghost.Dispose(); } catch { } ghost = null; }
            }
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            EventHandler step = null;
            step = delegate
            {
                float t = Math.Min(1f, (float)sw.ElapsedMilliseconds / Math.Max(1, ms));
                float e = 1f - (1f - t) * (1f - t) * (1f - t);   // ease-out cubic，和系统动画一样先快后缓
                if (ghost != null && t < 1f)
                {
                    int x = from.X + (int)Math.Round((to.X - from.X) * e);
                    int y = from.Y + (int)Math.Round((to.Y - from.Y) * e);
                    int w = from.Width + (int)Math.Round((to.Width - from.Width) * e);
                    int h = from.Height + (int)Math.Round((to.Height - from.Height) * e);
                    try
                    {
                        ghost.SetBounds(x, y, Math.Max(24, w), Math.Max(20, h));
                        if (fade) { try { ghost.Opacity = 1.0 - 0.92 * e; } catch { } }
                        ghost.Invalidate();
                        ghost.Update();
                    }
                    catch { }
                }
                if (t >= 1f)
                {
                    animTimer.Tick -= step;
                    animTimer.Stop();
                    if (applyEnd != null) { try { applyEnd(); } catch { } }
                    // 真窗口先在影子后面画好，再撤影子，中间不会露一帧空白
                    if (applyEnd != null) { try { Update(); } catch { } }
                    if (ghost != null)
                    {
                        try { ghost.Hide(); } catch { }
                        try { ghost.Dispose(); } catch { }
                    }
                    if (done != null) { try { done(); } catch { } }
                }
            };
            animTimer.Tick += step;
            animTimer.Start();
        }

        /// <summary>最小化：直接交给系统，走 Windows 自己的最小化动画（DWM 收进任务栏那个效果）。</summary>
        void MinWindow()
        {
            if (WindowState == FormWindowState.Minimized) return;
            try { WindowState = FormWindowState.Minimized; } catch { }
        }

        /// <summary>影子窗：只有一张图，逐帧缩放绘制，开销基本等于一次 DrawImage，所以能跑满帧。</summary>
        class GhostSnap : Form
        {
            readonly Bitmap src;
            public GhostSnap(Bitmap b)
            {
                src = b;
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                TopMost = true;
                DoubleBuffered = true;
                BackColor = Color.Black;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE：动画期间不抢焦点
                    cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW：不进 Alt+Tab
                    return cp;
                }
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (src == null) return;
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                e.Graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                e.Graphics.DrawImage(src, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            }
            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing && src != null) { try { src.Dispose(); } catch { } }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x8001)   // 第二个实例发来的「把窗口叫出来」
            {
                try { ShowFromTray(); } catch { }
                return;
            }
            // 无边框窗口最大化时，系统默认按整块屏幕算尺寸，会把任务栏一起盖住；
            // 这里按「工作区」收一下，最大化后和普通窗口一样留出任务栏。
            if (m.Msg == WM_GETMINMAXINFO)
            {
                try
                {
                    Screen sc = Screen.FromHandle(Handle);
                    Rectangle wa = sc.WorkingArea, mb = sc.Bounds;
                    MINMAXINFO mmi = (MINMAXINFO)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
                    mmi.ptMaxPosition.X = wa.Left - mb.Left;
                    mmi.ptMaxPosition.Y = wa.Top - mb.Top;
                    mmi.ptMaxSize.X = wa.Width;
                    mmi.ptMaxSize.Y = wa.Height;
                    System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, m.LParam, false);
                }
                catch { }
            }
            // 系统真的最大化/还原时同步按钮图标，并重新排版一次
            if (m.Msg == WM_SIZE)
            {
                try
                {
                    bool isMax = WindowState == FormWindowState.Maximized;
                    if (isMax != maxed)
                    {
                        maxed = isMax;
                        if (btnWinMax != null) { btnWinMax.Maximized = maxed; btnWinMax.Invalidate(); }
                    }
                    if (WindowState != FormWindowState.Minimized) { LayoutAll(); }
                }
                catch { }
            }
            // 双击标题栏 = 最大化/还原（无边框窗口要让系统走我们自己的补间）
            if (m.Msg == 0x00A3 && m.WParam.ToInt32() == 2)
            {
                ToggleMax();
                return;
            }
            // 鼠标命中判定自己算，不看 base 的返回值（无边框窗口 base 有时给 HTNOWHERE，整套拖拽/缩放就废了）
            if (m.Msg == WM_NCHITTEST)
            {
                long lp0 = m.LParam.ToInt64();
                Point sp = new Point(unchecked((short)(lp0 & 0xFFFF)), unchecked((short)((lp0 >> 16) & 0xFFFF)));
                Rectangle b = Bounds;
                int edge = 6;
                if (!maxed)
                {
                    bool L = sp.X <= b.Left + edge, R = sp.X >= b.Right - edge, T = sp.Y <= b.Top + edge, B2 = sp.Y >= b.Bottom - edge;
                    int hit = 0;
                    if (T && L) hit = 13; else if (T && R) hit = 14;
                    else if (B2 && L) hit = 16; else if (B2 && R) hit = 17;
                    else if (L) hit = 10; else if (R) hit = 11;
                    else if (T) hit = 12; else if (B2) hit = 15;
                    if (hit != 0) { m.Result = (IntPtr)hit; return; }
                }
                // 三个窗口按钮占的地方必须交回客户区，否则系统按「标题栏」处理，按钮永远点不动
                if (btnWinMin != null && btnWinMin.Visible && btnWinMax != null && btnWinClose != null)
                {
                    Rectangle u = RectangleToScreen(btnWinMin.Bounds);
                    u = Rectangle.Union(u, RectangleToScreen(btnWinMax.Bounds));
                    u = Rectangle.Union(u, RectangleToScreen(btnWinClose.Bounds));
                    u.Inflate(2, 2);
                    if (u.Contains(sp)) { m.Result = (IntPtr)1; return; }
                }
                if (sp.Y <= b.Top + Ui.Z(52)) { m.Result = (IntPtr)2; return; }   // 标题栏空白：按住可拖动，双击=最大化
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        void ToggleMax()
        {
            if (WindowState == FormWindowState.Minimized) return;
            // 最大化/还原也交给系统：和记事本、资源管理器一样由 Windows 自己处理窗口状态
            if (maxed || WindowState == FormWindowState.Maximized)
            {
                try { WindowState = FormWindowState.Normal; } catch { }
                maxed = false;
            }
            else
            {
                restoreRect = Bounds;
                try { WindowState = FormWindowState.Maximized; } catch { }
                maxed = true;
            }
            if (btnWinMax != null) { btnWinMax.Maximized = maxed; btnWinMax.Invalidate(); }
            try { LayoutAll(); Invalidate(); } catch { }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            // 底景：雾化的彩色光斑，Liquid Glass 就浮在这上面
            Glass.Backdrop(g, new RectangleF(0, 0, ClientSize.Width, ClientSize.Height));
            Ui.Text(g, "AirPort", Ui.F(9.5f, true), Ui.Txt, 20, 12);
            base.OnPaint(e);
        }

        void LayoutAll()
        {
            if (WindowState == FormWindowState.Minimized) return;   // 最小化时客户区是 0×0，别拿它去排版
            int w = ClientSize.Width, h = ClientSize.Height;
            btnGear.Visible = false;
            LayoutClash(w, h);
            return;
#if false
            int pad = 22, cw = w - pad * 2;
            if (cw < 200) return;

            int bwid = 46, bhei = 32;
            btnWinClose.SetBounds(w - bwid, 0, bwid, bhei);
            btnWinMax.SetBounds(w - bwid * 2, 0, bwid, bhei);
            btnWinMin.SetBounds(w - bwid * 3, 0, bwid, bhei);
            btnGear.SetBounds(w - bwid * 3 - 36, 2, 30, 28);
            btnWinClose.BringToFront(); btnWinMax.BringToFront(); btnWinMin.BringToFront(); btnGear.BringToFront();

            // ---- 主卡：状态 + 节点 + 速度 + 曲线 ----
            int heroH = 176;
            cardHero.SetBounds(pad, 48, cw, heroH);
            lbState.SetBounds(26, 18, 220, 20);
            lbNode.SetBounds(26, 40, cw - 320, 36);
            lbSub.SetBounds(26, 78, cw - 320, 22);
            lbSpeedNum.SetBounds(cw - 276, 26, 250, 48);
            lbSpeedCap.SetBounds(cw - 276, 74, 250, 20);
            lbSparkCap.SetBounds(26, 104, 220, 18);
            spark.SetBounds(24, 122, cw - 48, heroH - 136);

            // ---- 三块小指标卡 ----
            int gy = 48 + heroH + 12;
            int gGap = 12;
            int gw = (cw - gGap * 2) / 3;
            cardS1.SetBounds(pad, gy, gw, 84);
            cardS2.SetBounds(pad + gw + gGap, gy, gw, 84);
            cardS3.SetBounds(pad + (gw + gGap) * 2, gy, gw, 84);
            for (int i = 0; i < 3; i++)
            {
                Card c = i == 0 ? cardS1 : (i == 1 ? cardS2 : cardS3);
                Label cap = i == 0 ? lbS1Cap : (i == 1 ? lbS2Cap : lbS3Cap);
                Label val = i == 0 ? lbS1Val : (i == 1 ? lbS2Val : lbS3Val);
                cap.SetBounds(18, 14, gw - 36, 20);
                val.SetBounds(18, 36, gw - 36, 32);
                c.Invalidate();
            }

            // ---- 操作条 ----
            int barY = gy + 96;
            cardBar.SetBounds(pad, barY, cw, 78);
            int right = cw - 12;
            int x = right - 398;
            lbPortTag.SetBounds(x, 24, 38, 30); x += 42;
            fieldBox.SetBounds(x, 24, 78, 30);
            txtPort.SetBounds(9, 6, 60, 20);
            x += 84;
            labelAuto.SetBounds(x, 22, 76, 34); x += 78;
            swAuto.SetBounds(x, 24, 51, 31); x += 65;
            labelSys.SetBounds(x, 22, 76, 34); x += 78;
            swSys.SetBounds(x, 24, 51, 31);

            // ---- 状态 + 进度 ----
            int stY = barY + 92;
            lbStatus.SetBounds(pad + 2, stY, cw - 4, 20);
            pb.SetBounds(pad + 2, stY + 26, cw - 4, 6);
            lbProgress.SetBounds(pad + 2, stY + 38, cw - 4, 18);

            // ---- 节点列表 ----
            int top = stY + 62;
            int gap = logH > 1f ? 8 : 0;
            int listH = h - pad - (int)logH - gap - top;
            if (listH < 150) listH = 150;
            cardList.SetBounds(pad, top, cw, listH);
            lbListCount.SetBounds(22, 12, 392, 22);
            if (labelAutoList != null) labelAutoList.SetBounds(420, 12, 62, 22);
            if (swAutoList != null) swAutoList.SetBounds(488, 13, 33, 20);
            btnSortDelay.SetBounds(cw - 22 - 74, 8, 74, 28);
            btnSortSpeed.SetBounds(cw - 22 - 74 - 8 - 74, 8, 74, 28);
            lbListHint.SetBounds(cw - 22 - 74 - 8 - 74 - 8 - 240, 12, 236, 22);
            nodeList.SetBounds(8, 44, cw - 16, listH - 56);

            cardLog.SetBounds(pad, top + listH + 8, cw, (int)logH);
            cardLog.Visible = logH > 4f;
            txtLog.SetBounds(18, 12, Math.Max(10, cw - 36), Math.Max(10, (int)logH - 24));

            toast.SetBounds((w - 380) / 2, 60, 380, 48);
            toast.BringToFront();

            LayoutSettings();
            LayoutInventory();
            Invalidate();
#endif
        }

        // 启动后自动查一次新版本（设置里可关）。只提示不偷偷装，点确认才走更新流程。
        void AutoCheckUpdateOnce()
        {
            // 桌面自检用：AIRPORT_NEWVER=1.80 直接当「查到了新版本」，走真实的红点链路
            string forced = Environment.GetEnvironmentVariable("AIRPORT_NEWVER");
            if (!string.IsNullOrEmpty(forced))
            {
                Updater.NewVer = forced;
                Safe(delegate { if (lbVerUpd != null) lbVerUpd.Text = "发现新版本 " + forced; UpdateUpdDot(); });
                return;
            }
            if (!set.AutoCheckUpdate) return;
            if (Environment.GetCommandLineArgs().Length > 1) return;   // 自检 / 截图模式不联网查版本
            Thread t = new Thread(new ThreadStart(delegate
            {
                Thread.Sleep(9000);
                string why = "", v = "";
                try { v = Updater.Check(out why); }
                catch (Exception ex) { why = ex.Message; }
                if (v == null || v.Length == 0) { Core.Log("自动检查更新失败：" + why); return; }
                if (!Updater.IsNewer(v, Updater.Version)) { Core.Log("自动检查更新：已是最新版 " + v); return; }
                Core.Log("自动检查更新：发现新版本 " + v + "（当前 " + Updater.Version + "）");
                // 启动时只提示，不弹窗、不自动装：更新一律由用户自己点「检查更新」触发
                Safe(delegate
                {
                    Updater.NewVer = v;      // 设置入口的红点跟着它亮，读到具体「检查更新」那一行
                    if (lbVerUpd != null) lbVerUpd.Text = "发现新版本 " + v;
                    UpdateUpdDot();
                    Status("发现新版本 " + v + "（当前 " + Updater.Version + "），点设置里的「检查更新」可升级", Ui.Orange);
                    ShowToast("发现新版本 " + v + "，可在设置 › 系统更新里升级", Ui.Orange);
                });
            }));
            t.IsBackground = true;
            t.Start();
        }

        void ToggleLog()
        {
            logOpen = !logOpen;
            btnLog.Text = logOpen ? "收起日志" : "运行日志";
            logTimer.Start();

            // 每天固定时刻自动更新节点（默认 20:00），常驻托盘也会执行
            dailyTimer = new System.Windows.Forms.Timer();
            dailyTimer.Interval = 60000;
            string dailyDone = "";
            dailyTimer.Tick += delegate
            {
                DateTime dn = DateTime.Now;
                // 每 N 小时一轮（0 = 不用这条），按上次抓取时间算，切换设置后立刻按新周期判断
                if (set.UpdateEveryH > 0)
                {
                    DateTime last = lastFetch;
                    if (last == DateTime.MinValue) last = DateTime.Now;
                    if (dn.Subtract(last).TotalHours < set.UpdateEveryH) return;
                    if (fetching || busy) return;
                    Core.Log("已到定时更新周期（每 " + set.UpdateEveryH + " 小时），开始更新节点");
                    BeginFetch();
                    return;
                }
                if (!set.DailyFetch) return;
                if (dn.Hour != set.DailyHour) return;
                string key = dn.ToString("yyyy-MM-dd");
                if (dailyDone == key) return;
                if (fetching || busy) return;
                dailyDone = key;
                Core.Log("已到每日自动更新时间（" + set.DailyHour + ":00），开始更新节点");
                BeginFetch();
            };
            dailyTimer.Start();
        }

        // ---------------- 旧逻辑依赖的小工具 ----------------
        // 启动时把最近 40 行历史日志灌进日志框，方便回看上一次都做了什么
        void LoadRecentLog()
        {
            try
            {
                if (!File.Exists(Core.LogPath)) return;
                string[] all = File.ReadAllLines(Core.LogPath, Encoding.UTF8);
                if (all.Length == 0) return;
                int start = Math.Max(0, all.Length - 40);
                StringBuilder sb2 = new StringBuilder();
                for (int i = start; i < all.Length; i++) sb2.AppendLine(all[i]);
                txtLog.Text = sb2.ToString();
                txtLog.SelectionStart = txtLog.TextLength;
                txtLog.ScrollToCaret();
            }
            catch { }
        }

        static string Elapsed(DateTime t0)
        {
            double sec = DateTime.Now.Subtract(t0).TotalSeconds;
            if (sec < 1) return "不到 1 秒";
            if (sec < 60) return ((int)sec) + " 秒";
            return ((int)(sec / 60)) + " 分 " + ((int)(sec % 60)) + " 秒";
        }

        // 候选太多要截断时先打散：源里节点是按地区成段排的，直接砍前 N 个会整段丢掉某些地区
        static void ShuffleNodes(List<Node> list)
        {
            Random rnd = new Random();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                Node t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
        }

        void Safe(Action a)
        {
            if (InvokeRequired) BeginInvoke(a); else a();
        }

        void AppendLog(string s)
        {
            // 日志可能每秒几百行（每个节点都要记一条）：一行一次 AppendText + ScrollToCaret 是整段文本重排，
            // 界面会明显发卡。先攒起来，由 logFlushTimer 每 200 毫秒整批刷一次。
            lock (logPending)
            {
                logPending.Add(s);
                if (logPending.Count > 4000) logPending.RemoveRange(0, logPending.Count - 4000);
            }
        }

        void FlushLogBox()
        {
            string batch = null;
            lock (logPending)
            {
                if (logPending.Count == 0) return;
                batch = string.Join("\r\n", logPending.ToArray());
                logPending.Clear();
            }
            if (txtLog == null || txtLog.IsDisposed) return;
            if (txtLog.TextLength > 60000) txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 30000);
            txtLog.AppendText(batch + "\r\n");
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        void Status(string s, Color? c)
        {
            Safe(delegate
            {
                lbStatus.Text = s;
                lbStatus.ForeColor = c.HasValue ? c.Value : Ui.Sub;
            });
        }

        void SetHeroNode(string name, bool connected, string sub)
        {
            Safe(delegate
            {
                // 节点名前面带上国家，下面一行给城市 + 地址，主次分明
                string region = RegionOf(name);          // 形如「美国 · Los Angeles」
                string country = "", city = "";
                if (region.Length > 0)
                {
                    int p = region.IndexOf(" · ");
                    if (p > 0) { country = region.Substring(0, p); city = region.Substring(p + 3); }
                    else country = region;
                }
                lbNode.Text = (country.Length > 0 && country != "其他")
                    ? country + " · " + Ui.Clean(name)
                    : Ui.Clean(name);
                lbSub.Text = city.Length > 0 ? (city + " · " + sub) : sub;
                lbState.Text = connected ? "●  已连接" : "●  未连接";
                lbState.ForeColor = connected ? Ui.Green : Ui.Sub;
                if (chipState != null)
                {
                    chipState.Text = connected ? "已连接" : "未连接";
                    chipState.Accent = connected ? Ui.Green : Ui.Sub;
                }
            });
        }

        void SetHeroSpeed(string text, Color c)
        {
            Safe(delegate
            {
                // 测速在跑的时候，大数字只归测速面板管，实时速度一律不写，避免两个来源打架
                if (speedTesting) return;
                lbSpeedNum.Text = text;
                lbSpeedNum.ForeColor = c;
            });
        }

        /// <summary>实时速度：超过 1024 KB/s 就换成 MB/s，别再让人读「5030 KB/s」这种五位数</summary>
        void SetHeroSpeedKb(double kb)
        {
            string num;
            string unit;
            if (kb >= 1024.0)
            {
                double mb = kb / 1024.0;
                num = mb >= 100 ? mb.ToString("0") : (mb >= 10 ? mb.ToString("0.0") : mb.ToString("0.00"));
                unit = "MB/s";
            }
            else
            {
                num = Math.Round(kb).ToString("0");
                unit = "KB/s";
            }
            Safe(delegate
            {
                if (speedTesting) return;
                lbSpeedNum.Text = num;
                lbSpeedNum.ForeColor = SpeedColor(kb);
                if (lbSpeedCap != null)
                {
                    string cap = unit + " · 实时速度";
                    if (lbSpeedCap.Text != cap) lbSpeedCap.Text = cap;
                }
            });
        }

        // ---------------- 实时速度：直接读内核流量，0.4 秒一跳，没有测速延迟 ----------------
        volatile bool speedRun = false;
        volatile bool probingSpeed = false;
        volatile bool speedResetPending = false;   // 测速结束：下一拍实时速度按真实流量重算，别留测速尾巴
        double lastLiveSpeed = 0;
        double lastProbeKB = 0;   // 当前节点最近一次探测吞吐，切换时用来比较「有没有明显更快的」
        FloatSpeedForm floatForm;

        static Color SpeedColor(double kb)
        {
            if (kb < 1) return Ui.Sub;
            if (kb < 60) return Ui.Orange;
            return Ui.Txt;
        }

        void SpeedLoop()
        {
            long lastD = -1, lastU = -1;
            DateTime lastT = DateTime.Now;
            double shown = 0;
            int chartTick = 0;
            while (speedRun)
            {
                long d, u;
                if (Core.TrafficTotals(ctrlPort, out d, out u))
                {
                    DateTime now = DateTime.Now;
                    if (lastD >= 0)
                    {
                        long dd = d - lastD, du = u - lastU;
                        if (dd < 0) dd = 0;
                        if (du < 0) du = 0;
                        double sec = now.Subtract(lastT).TotalSeconds;
                        if (sec < 0.05) sec = 0.05;
                        double kb = (dd + du) / 1024.0 / sec;
                        // 测速刚结束：平滑值里还留着测速的尾巴（几千 KB/s），直接从当前真实流量重新起算
                        if (speedResetPending) { speedResetPending = false; shown = kb; }
                        else shown = shown * 0.25 + kb * 0.75;   // 轻微平滑，数字不至于乱跳
                        // 浮窗跟着真实流量走，测速期间也要跳动（测速时用测速线程的实时值，比内核统计更直接）
                        if (floatForm != null && floatForm.Visible)
                            floatForm.SetSpeed(speedTesting ? stCur : shown);
                        if (!probingSpeed && !speedTesting)
                        {
                            lastLiveSpeed = shown;
                            // 下载测速刚结束的十几秒内，大数字保留测速结果，别被实时速度立刻盖掉
                            bool hold = speedHold && DateTime.Now < speedHoldUntil;
                            if (!hold)
                            {
                                if (speedHold)
                                {
                                    speedHold = false;
                                    Safe(delegate { if (lbSpeedCap != null) lbSpeedCap.Text = "实时速度"; });
                                }
                                double v = shown;
                                Safe(delegate { SetHeroSpeedKb(v); });
                            }
                            if (floatForm != null && floatForm.Visible) floatForm.SetSpeed(shown);
                        }
                        // 每 2 秒往首页曲线上推一个采样点，30 个点正好覆盖最近 60 秒
                        chartTick++;
                        if (chartTick >= 5)
                        {
                            chartTick = 0;
                            double cv = shown;
                            Safe(delegate { PushPoint(cv); });
                        }
                    }
                    lastD = d; lastU = u; lastT = now;
                }
                Thread.Sleep(400);
            }
            lastLiveSpeed = 0;
        }

        /// <summary>给首页速度曲线追加一个采样点（只追加，不重排布局）</summary>
        void PushPoint(double kb)
        {
            if (hist.Count >= 30) hist.RemoveAt(0);
            hist.Add((float)Math.Max(0, kb));
            spark.Values = hist.ToArray();
            spark.Invalidate();
        }

        void StartSpeedLoop()
        {
            speedRun = true;
            Thread t = new Thread(new ThreadStart(SpeedLoop));
            t.IsBackground = true;
            t.Start();
        }

        static Color ParseColor(string s, Color def)
        {
            try
            {
                if (s == null) return def;
                s = s.Trim();
                if (s.StartsWith("#") && s.Length == 7)
                    return Color.FromArgb(Convert.ToInt32(s.Substring(1, 2), 16),
                                          Convert.ToInt32(s.Substring(3, 2), 16),
                                          Convert.ToInt32(s.Substring(5, 2), 16));
            }
            catch { }
            return def;
        }

        /// <summary>按设置显示/隐藏悬浮速度窗，并把透明度、大小、颜色应用上去。</summary>
        void ApplyFloatUi()
        {
            if (set.FloatSpeed && !Vip.IsVip && Vip.EnforceFreeLimits)
            {
                // 悬浮窗是会员功能：免费版一律不显示
                set.FloatSpeed = false;
                SaveSet();
            }
            if (set.FloatSpeed)
            {
                if (floatForm == null || floatForm.IsDisposed)
                {
                    floatForm = new FloatSpeedForm();
                    floatForm.DragEnded += delegate
                    {
                        if (set != null)
                        {
                            set.FloatX = floatForm.Left;
                            set.FloatY = floatForm.Top;
                            SaveSet();
                        }
                    };
                    floatForm.HideRequested += delegate
                    {
                        set.FloatSpeed = false;
                        SaveSet();
                        ApplyFloatUi();
                        ApplySetToUI();
                    };
                    floatForm.SizeChangedByUser += delegate
                    {
                        set.FloatW = floatForm.Width;
                        set.FloatH = floatForm.Height;
                        set.FloatX = floatForm.Left;
                        set.FloatY = floatForm.Top;
                        SaveSet();
                    };
                }
                floatForm.ApplyLook(set.FloatSize, set.FloatOpacity, ParseColor(set.FloatColor, Color.White), set.FloatW, set.FloatH);
                Point want = new Point(set.FloatX, set.FloatY);
                bool bad = (set.FloatX == 0 && set.FloatY == 0)   // 从没拖过：默认摆右上角，别压在桌面图标上
                           || want.X <= -5000 || want.Y <= -5000 || want.X < -Width || want.Y > Screen.PrimaryScreen.WorkingArea.Bottom - 20
                           || want.X > Screen.PrimaryScreen.WorkingArea.Right - 20 || want.Y < -40;
                if (bad)
                {
                    Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                    want = new Point(wa.Right - floatForm.Width - Ui.Z(24), wa.Top + Ui.Z(24));
                }
                floatForm.Location = want;
                floatForm.ClampOnScreen();   // 换过尺寸后别一半在屏幕外
                if (!floatForm.Visible) floatForm.Show();
                floatForm.SetSpeed(lastLiveSpeed);
                floatForm.BringToFront();
            }
            else if (floatForm != null && !floatForm.IsDisposed)
            {
                floatForm.Hide();
            }
        }

        void ShowToast(string s, Color kind)
        {
            Safe(delegate { toast.Show(s, kind, 2400); });
        }

        void LoadLastResult()
        {
            try
            {
                LoadCities();     // 上次查到的城市缓存，列表里直接能显示城市
                List<Node> last = Core.LoadNodes(Path.Combine(Core.DataDir, "saved-nodes.txt"));
                if (last.Count == 0) return;
                foreach (Node n in last)
                {
                    string clean = AsciiName(n.Name);
                    if (clean != n.Name) { n.Name = clean; n.Block = Core.RetagBlock(n.Block, clean); }
                }
                nodes = last;
                FillList();
                Status("已载入上次筛选的 " + nodes.Count + " 个节点，点「启用代理」即可连上最快节点", Sub4());
                Core.Log("载入上次结果 " + nodes.Count + " 个节点");
            }
            catch (Exception ex) { Core.Log("载入上次结果失败: " + ex.Message); }
        }

        static Color Sub4() { return Ui.Sub; }

        // ---------------- 抓取 + 测速 ----------------
        // 供自动化自测使用的公开入口
        public void BeginFetchPublic() { BeginFetch(); }
        public void SetPagePublic(int p) { SetPage(p); }
        public void StartProxyPublic() { StartProxy(); }
        public void StopProxyPublic() { StopProxy(false); }
        public bool BusyPublic { get { return busy || fetching; } }
        public int NodeCountPublic { get { return nodes == null ? 0 : nodes.Count; } }

        /// <summary>按「允许的协议」和「排除关键词 / 国家」先筛一遍：省掉后续预筛与测速的时间，也避免不想要的节点混进来。</summary>
        List<Node> FilterNodes(List<Node> src, out int dropped)
        {
            dropped = 0;
            List<string> allow = new List<string>();
            if (set.ProtocolAllow != null)
            {
                foreach (string t in set.ProtocolAllow.Replace("，", ",").Replace(" ", "").Split(','))
                {
                    string s = t.Trim().ToLower();
                    if (s.Length > 0) allow.Add(s);
                }
            }
            List<string> bad = new List<string>();
            if (set.ExcludeWords != null)
            {
                foreach (string ln in set.ExcludeWords.Replace("\r", "").Split('\n'))
                {
                    string s = ln.Trim().ToLower();
                    if (s.Length > 0) bad.Add(s);
                }
            }
            if (allow.Count == 0 && bad.Count == 0) return src;

            List<Node> keep = new List<Node>();
            foreach (Node n in src)
            {
                string type = (n.Type == null ? "" : n.Type).ToLower();
                if (allow.Count > 0)
                {
                    bool okType = false;
                    foreach (string a in allow) if (type == a || type.StartsWith(a)) { okType = true; break; }
                    if (!okType) { dropped++; continue; }
                }
                if (bad.Count > 0)
                {
                    string hay = ((n.Name == null ? "" : n.Name) + " " + type + " " + (n.Server == null ? "" : n.Server)).ToLower();
                    bool hit = false;
                    foreach (string b in bad) if (hay.IndexOf(b) >= 0) { hit = true; break; }
                    if (hit) { dropped++; continue; }
                }
                keep.Add(n);
            }
            return keep;
        }

        void BeginFetch()
        {
            if (busy) { AppendLog("正在处理中，请稍候"); return; }
            if (Vip.FetchLeft <= 0)
            {
                ShowToast("免费版每天 " + Vip.FreeFetchesPerDay + " 次获取，开通会员不限次数", Ui.Orange);
                AppendLog("免费版今日获取次数已用完（" + Vip.FreeFetchesPerDay + " 次），可在「会员」页开通");
                return;
            }
            Vip.NoteFetch();
            // 开始前只清掉「已判定失效」的节点，其余可用节点先留在列表里照常能用；
            // 等新一批全部筛完再整体替换（中途失败/取消也不会把可用的节点弄丢）
            try
            {
                if (nodes != null && nodes.Count > 0 && retestFail.Count > 0)
                {
                    int dead = 0;
                    List<Node> keepAlive = new List<Node>();
                    foreach (Node n in nodes)
                    {
                        if (retestFail.Contains(n.Name)) { dead++; continue; }
                        keepAlive.Add(n);
                    }
                    if (dead > 0)
                    {
                        nodes = keepAlive;
                        FillList();
                        AppendLog("清掉 " + dead + " 个已失效节点，保留 " + nodes.Count + " 个可用节点继续在使用");
                    }
                }
            }
            catch (Exception ex) { Core.Log("清理失效节点失败: " + ex.Message); }
            busy = true;
            fetching = true;
            fetchCancel = false;
            // 计时从点按钮这一刻开始算（不是从后台线程真正跑起来算）
            fetchStartAt = DateTime.Now;
            lastFetchSec = 0;
            fetchReport = "";
            if (lbFetchTimer != null) lbFetchTimer.Text = "已用 00:00";

            btnFetch.Enabled = false;
            if (btnFetchBig != null) { btnFetchBig.Enabled = false; btnFetchBig.Text = "获取节点中…"; btnFetchBig.Invalidate(); }
            UpdatePower();
            pb.Value = 0;
            pb.PctText = "0%";
            NavProgress(0, "获取节点");
            Thread t = new Thread(new ThreadStart(FetchAndTest));
            t.IsBackground = true;
            t.Start();
        }

        static int fetchGate = 0;

        void FetchAndTest()
        {
            if (Interlocked.CompareExchange(ref fetchGate, 1, 0) != 0)
            {
                Core.Log("已有获取任务在运行，本次请求已忽略");
                return;
            }
            DateTime t0 = DateTime.Now;
            bool fullMode = set.FetchFull;
            try
            {
                Core.Log("======== 开始获取免费节点（" + (fullMode ? "完全筛选，精细体检" : "快速筛选") + "）========");
                Status("正在并行抓取全网免费订阅源…", TXT);

                List<string> urls = new List<string>();
                foreach (string u in Core.FetchSources()) if (u != null && u.Trim().Length > 8) urls.Add(u.Trim());
                if (set.CustomSources != null)
                {
                    // 单行输入框里多个源可用换行、空格或逗号分隔
                    foreach (string ln in set.CustomSources.Replace("\r", "").Split(new char[] { '\n', ' ', '\t', ',', '，', ';', '；' }))
                        if (ln.Trim().Length > 8 && ln.Trim().StartsWith("http")) urls.Add(ln.Trim());
                }
                Core.Log("[1/6] 抓取订阅源：共 " + urls.Count + " 个可用源（启动体检过的），16 线程并行抓取");

                int total = urls.Count;
                string[] texts = new string[total];
                int okSrc = 0, cursor = -1;
                object gate = new object();
                List<Thread> ths = new List<Thread>();
                for (int w = 0; w < 16; w++)
                {
                    Thread th = new Thread(delegate()
                    {
                        while (true)
                        {
                            int i;
                            lock (gate) { cursor++; i = cursor; }
                            if (i >= total) return;
                            if (fetchCancel) return;
                            try
                            {
                                string txt = null;
                                // 与安卓同口径：单源失败重试 2 次（SSL 重置 / 首包超时多半是偶发，不重试会整源丢掉）
                                for (int tr = 0; tr < 3 && txt == null && !fetchCancel; tr++)
                                {
                                    if (tr > 0) Thread.Sleep(600 * tr);
                                    try { txt = Core.FetchSource(urls[i]); }
                                    catch (Exception ex0)
                                    {
                                        if (tr == 2) throw ex0;
                                        txt = null;
                                    }
                                }
                                if (txt != null)
                                {
                                    lock (gate) { texts[i] = txt; okSrc++; }
                                    Core.Log("  源有效 " + Core.Short(urls[i]) + "  " + txt.Length + " 字节");
                                }
                                else Core.Log("  源无内容 " + Core.Short(urls[i]));
                            }
                            catch (Exception ex) { Core.Log("源异常 " + Core.Short(urls[i]) + " " + ex.Message); }
                        }
                    });
                    th.IsBackground = true;
                    ths.Add(th);
                    th.Start();
                }
                foreach (Thread th in ths) th.Join();
                CheckCancel();
                Core.Log("[1/6] 抓取结束：源可用 " + okSrc + "/" + total + "，用时 " + Elapsed(t0));
                if (okSrc == 0) { Status("一个源都没抓到，请检查网络后重试", WARN); return; }

                List<string> list = new List<string>();
                foreach (string s in texts) if (s != null) list.Add(s);

                int raw, dup;
                List<Node> all = Core.BuildNodes(list, out raw, out dup);
                Core.Log("[2/6] 解析与去重：原始 " + raw + " 条，重复 " + dup + " 条，剩 " + all.Count + " 个");
                int fdrop;
                all = FilterNodes(all, out fdrop);
                if (fdrop > 0) Core.Log("[2/6] 按「允许的协议 / 排除关键词」滤掉 " + fdrop + " 个，剩 " + all.Count + " 个");
                if (all.Count == 0)
                {
                    Status("全部节点都被「允许的协议 / 排除关键词」过滤掉了，请放宽设置后重试", WARN);
                    return;
                }
                Status("共 " + all.Count + " 个节点，正在做端口连通性预筛…", TXT);

                // 与安卓同口径：候选太多时先随机打散截断，可达比例不变、时间更省
                if (all.Count > 12000)
                {
                    ShuffleNodes(all);
                    all = all.GetRange(0, 12000);
                    Core.Log("[3/6] 候选打散后截到 12000 个（与安卓同口径）");
                }
                else if (!fullMode && all.Count > 700)
                {
                    ShuffleNodes(all);
                    all = all.GetRange(0, 700);
                    Core.Log("[3/6] 快速筛选：候选打散后截到 700 个（与安卓同口径）");
                }
                // 域名先批量解析成 IP：逐条同步解析会把预筛拖死，命中率也低
                Dictionary<string, string> hostIps = Core.ResolveHosts(all, 48, 12000);
                if (hostIps.Count > 0)
                    Core.Log("[3/6] 域名解析：解析到 IP " + hostIps.Count + " 个");

                // 第一轮：限并发 512、完全 3.5 秒 / 快速 1.6 秒（与安卓同口径）
                List<Node> alive = Core.TcpFilter(all, fullMode ? 3500 : 1600, hostIps, !fullMode);
                CheckCancel();
                int firstOk = alive.Count;
                Core.Log("[3/6] 端口预筛完成：可达 " + alive.Count + " 个，用时 " + Elapsed(t0));

                // 第二轮补筛（与安卓端同一套口径）：第一轮被超时收掉的节点里常有一大批其实通得了，
                // 只是首包慢 / 域名解析慢。剩下的全部再给一次更长超时。
                // 可达数已经远超目标时这轮对结果没有增益，直接跳过。
                int enoughAlive = Math.Max(fullMode ? 1200 : 260, (fullMode ? 6 : 3) * Math.Max(1, set.TargetCount));
                if (!fetchCancel && alive.Count < all.Count && alive.Count < enoughAlive)
                {
                    HashSet<string> ok0 = new HashSet<string>();
                    foreach (Node a0 in alive) ok0.Add(a0.Type + "|" + a0.Server + "|" + a0.Port);
                    List<Node> rest = new List<Node>();
                    foreach (Node a1 in all) if (!ok0.Contains(a1.Type + "|" + a1.Server + "|" + a1.Port)) rest.Add(a1);
                    int chunk = 1500;
                    for (int c0 = 0; c0 < rest.Count; c0 += chunk)
                    {
                        if (fetchCancel) break;
                        List<Node> part = rest.GetRange(c0, Math.Min(chunk, rest.Count - c0));
                        List<Node> again = Core.TcpFilter(part, fullMode ? 5500 : 2600, hostIps, !fullMode);
                        alive.AddRange(again);
                    }
                    alive.Sort(delegate(Node a2, Node b2) { return a2.TcpMs.CompareTo(b2.TcpMs); });
                    Core.Log("[3/6] 补筛完成：第一轮 " + firstOk + " 个，合计可达 " + alive.Count + " 个，用时 " + Elapsed(t0));
                }
                // 建连时间只用来排序（快的排在前面先测），不再当门槛砍节点：
                // 免费节点大量卡在首包上，按建连时间砍掉会连带砍掉一批其实能用的节点（手机端也是这么做的）
                if (set.MaxDelay > 0)
                    Core.Log("[3/6] 「最大握手延迟 " + set.MaxDelay + " ms」只用于切换判断，不再用于筛节点");
                int portOk = alive.Count;

                // 把上一次实测可用且仍在线的节点并入候选池，避免好节点被源波动冲掉
                try
                {
                    List<Node> old = Core.LoadNodes(Path.Combine(Core.DataDir, "saved-nodes.txt"));
                    HashSet<string> have = new HashSet<string>();
                    foreach (Node a in alive) have.Add(a.Type + "|" + a.Server + "|" + a.Port);
                    List<Node> extra = new List<Node>();
                    foreach (Node o in old)
                    {
                        string k2 = o.Type + "|" + o.Server + "|" + o.Port;
                        if (have.Contains(k2)) continue;
                        have.Add(k2);
                        extra.Add(o);
                    }
                    int added = 0;
                    if (extra.Count > 0)
                    {
                        // 并发探测历史节点，别再一个个串行等 1.2 秒
                        foreach (Node o in Core.TcpFilter(extra, 1200)) { alive.Add(o); added++; }
                    }
                    Core.Log("[3/6] 并入历史可用节点 " + added + " 个，候选池 " + alive.Count);
                }
                catch (Exception ex) { Core.Log("并入历史节点失败 " + ex.Message); }
                if (alive.Count == 0) { Status("端口预筛后无可用节点，请稍后重试", WARN); return; }

                // 按 TCP 建连耗时从快到慢排队：先测最可能活的节点，明显省时间且不降低命中率
                alive.Sort(delegate(Node a, Node b) { return a.TcpMs.CompareTo(b.TcpMs); });
                int cap = fullMode ? 12000 : 700;
                if (alive.Count > cap) { alive = alive.GetRange(0, cap); Core.Log("[3/6] 候选排序后取最快建连的 " + cap + " 个进入握手测延迟"); }

                Status("正在并行测延迟（" + alive.Count + " 个节点，600 线程）…", TXT);
                Core.Log("[4/6] 真实握手测延迟：候选 " + alive.Count + " 个，600 线程并发，单个超时 8 秒（失败再给 8 秒补一次，与安卓同口径）");
                currentNodeCache = alive;
                // 先识别国家/城市再起测速内核：测速期间节点列表就能显示真实国家（有城市显示城市），
                // 而且名字从此固定，测完不再改名，用户中途开代理也不会出现组名对不上
                Status("正在识别节点所属国家/地区（" + alive.Count + " 个）…", TXT);
                LabelCountries(alive);
                CheckCancel();
                if (!EnsureTestKernel()) return;

                List<Node> delayOk = new List<Node>();
                object dg = new object();
                int di = -1, finished = 0;
                // 与安卓同口径：快速 4.2 秒首包 + 3 秒补一次；完全 8 秒 + 8 秒
                int hsTo = fullMode ? 8000 : 4200;
                int hsToRetry = fullMode ? 8000 : 3000;
                List<Thread> dts = new List<Thread>();
                for (int w2 = 0; w2 < 600; w2++)
                {
                    Thread dt = new Thread(delegate()
                    {
                        while (true)
                        {
                            if (fetchCancel) return;
                            int i2;
                            lock (dg)
                            {
                                if (delayOk.Count >= (fullMode ? 900 : 260)) return;   // 与安卓同口径：快速 260 / 完全 900 就不再往下握
                                di++; i2 = di;
                            }
                            if (i2 >= alive.Count) return;
                            Node node = alive[i2];
                            int d = Core.DelayOf(testCtrl, node.Name, hsTo);
                            if (d <= 0 && !fetchCancel) d = Core.DelayOf(testCtrl, node.Name, hsToRetry);   // 一次抖动不算死，给第二次机会（首包慢的节点也能捞回来）
                            node.Delay = d;
                            int doneNow = 0, okNow = 0;
                            lock (dg)
                            {
                                if (d > 0) delayOk.Add(node);      // 只要握手拿到回应就算可用：慢一点也是真能用，交给后面测速排序
                                finished++;
                                doneNow = finished;
                                okNow = delayOk.Count;
                            }
                            if (doneNow % 20 == 0) Report("测延迟 " + doneNow + "/" + alive.Count + "  已通过 " + okNow, doneNow * 60 / Math.Max(1, alive.Count));
                        }
                    });
                    dt.IsBackground = true;
                    dts.Add(dt);
                    dt.Start();
                }
                foreach (Thread dt in dts) dt.Join();
                CheckCancel();
                Core.Log("[4/6] 延迟测完：通过 " + delayOk.Count + " 个 / 共测 " + finished + " 个，用时 " + Elapsed(t0));

                delayOk.Sort(delegate(Node a, Node b) { return a.Delay.CompareTo(b.Delay); });

                int target = set.TargetCount; if (target < 30) target = 30; if (target > 200) target = 200;
                int speedCap = delayOk.Count;
                if (!fullMode) speedCap = Math.Min(speedCap, 56);
                if (Environment.GetEnvironmentVariable("AIRPORT_QUICK") == "1") speedCap = Math.Min(speedCap, 24);
                // 与安卓 1.1.75 同口径：完全筛选多留 60 个候选进精测；快速筛选不做粗筛，握手通过的前 56 个全部直接精测
                int wantPrecise = fullMode ? Math.Min(speedCap, target + 60) : speedCap;
                // 完全筛选且候选不多时直接全测：安卓端就是这么干的，粗筛的小样本会把「首包慢、其实能跑」的节点误杀
                if (fullMode && speedCap <= 360) wantPrecise = speedCap;
                if (Environment.GetEnvironmentVariable("AIRPORT_QUICK") == "1") wantPrecise = Math.Min(wantPrecise, 6);
                Status(fullMode ? "第一轮粗筛测速（候选 " + speedCap + " 个，多路并发）…" : "准备精测（候选 " + speedCap + " 个，5 路并行）…", TXT);
                Core.Log(fullMode
                    ? "[5/6] 第一轮粗筛：" + speedCap + " 个候选，多路并发只判有没有吞吐，速度值不作最终依据"
                    : "[5/6] 快速筛选：跳过粗筛，握手通过里按延迟取前 " + speedCap + " 个直接精测（5 路 × 2 连接 × 6MB / 7 秒）");

                List<Node> rough = new List<Node>();
                object slk = new object();
                if (!fullMode) rough.AddRange(delayOk.GetRange(0, Math.Min(speedCap, delayOk.Count)));

                // ---- 第一轮：主测试内核 + 若干附加内核，多路并发粗筛（快而糙，只用来挑出前 N 个候选） ----
                int extraWant = Math.Max(2, Math.Min(6, Environment.ProcessorCount / 2));
                List<int> spPorts = new List<int>(); spPorts.Add(testPort);
                List<int> spCtrls = new List<int>(); spCtrls.Add(testCtrl);
                List<Thread> booters = new List<Thread>();
                List<int> exPorts = new List<int>(); List<int> exCtrls = new List<int>();
                object bootLock = new object();
                for (int k = 1; k <= extraWant; k++)
                {
                    int kk = k;
                    Thread bt = new Thread(delegate()
                    {
                        try
                        {
                            int pp = Core.FreePort(); int cc = Core.FreePort();
                            if (cc == pp) { cc = Core.FreePort(); if (cc == pp) cc = pp + 1; }
                            List<Node> copy = new List<Node>(currentNodeCache);
                            string cfg2 = Core.BuildConfig(copy, "SEL", NamesOf(copy), pp, cc, false);
                            string f2 = Path.Combine(Core.DataDir, "test_par" + kk + ".yaml");
                            File.WriteAllText(f2, cfg2, new UTF8Encoding(false));
                            string wd = Core.ExtraWorkDir(kk);
                            if (Core.StartKernelExtra(f2, cc, wd) && Core.WaitKernel(cc, 20000))
                            {
                                lock (bootLock) { exPorts.Add(pp); exCtrls.Add(cc); }
                            }
                            else Core.Log("附加测速内核 " + kk + " 未就绪，已跳过");
                        }
                        catch (Exception ex) { Core.Log("附加测速内核异常: " + ex.Message); }
                    });
                    bt.IsBackground = true; booters.Add(bt); bt.Start();
                }
                foreach (Thread bt in booters) bt.Join();
                spPorts.AddRange(exPorts); spCtrls.AddRange(exCtrls);
                int lanes = spPorts.Count;
                Core.Log("[5/6] 粗筛并发：" + lanes + " 路同时下载（附加内核 " + exPorts.Count + "/" + extraWant + "）");
                int cursor2 = -1, done2 = 0;
                List<Thread> sts = new List<Thread>();
                if (fullMode)
                for (int w2 = 0; w2 < lanes; w2++)
                {
                    int lane = w2;
                    Thread st = new Thread(delegate()
                    {
                        while (true)
                        {
                            if (fetchCancel) return;
                            int i2;
                            lock (slk)
                            {
                                if (DateTime.Now.Subtract(t0).TotalSeconds > 330) return;   // 与安卓同口径：粗筛总限时 330 秒
                                i2 = ++cursor2;
                            }
                            if (i2 >= speedCap) return;
                            Node n = delayOk[i2];
                            if (!Core.SwitchNode(spCtrls[lane], "SEL", n.Name, "np")) { continue; }
                            string now = Core.NowNode(spCtrls[lane], "SEL", "np");
                            if (now != null && now != n.Name)
                            {
                                // 切换没生效就先补一次，仍不一致则跳过，绝不把上一个节点的速度记到这个节点上
                                Core.SwitchNode(spCtrls[lane], "SEL", n.Name, "np");
                                now = Core.NowNode(spCtrls[lane], "SEL", "np");
                                if (now != null && now != n.Name)
                                {
                                    Core.Log("  跳过 " + Ui.Clean(n.Name) + "：内核切换未生效（当前 " + now + "）");
                                    lock (slk) { done2++; }
                                    continue;
                                }
                            }
                            string err2;
                            double sp = Core.MeasureSpeed(spPorts[lane], 300 * 1024, 3500, out err2, 1);
                            int doneNow, roughNow;
                            lock (slk)
                            {
                                if (sp > 0) { n.SpeedKB = sp; rough.Add(n); }
                                done2++; doneNow = done2; roughNow = rough.Count;
                            }
                            Report("粗筛 " + doneNow + "/" + speedCap + "  有吞吐 " + roughNow, 40 + doneNow * 30 / Math.Max(1, speedCap));
                            if (i2 < 3 || (i2 + 1) % 10 == 0)
                                Core.Log("  粗筛 " + (i2 + 1) + "/" + speedCap + " " + Ui.Clean(n.Name) + "：" + Math.Round(sp) + " KB/s");
                        }
                    });
                    st.IsBackground = true; sts.Add(st); st.Start();
                }
                foreach (Thread st in sts) st.Join();
                CheckCancel();
                if (fullMode)
                {
                    rough.Sort(delegate(Node a, Node b) { return b.SpeedKB.CompareTo(a.SpeedKB); });
                    Core.Log("[5/6] 粗筛完成：有吞吐 " + rough.Count + " 个，取前 " + Math.Min(wantPrecise, rough.Count) + " 个进精确复测，用时 " + Elapsed(t0));
                    if (rough.Count > wantPrecise) rough = rough.GetRange(0, wantPrecise);
                }

                // 粗筛过的一律是「真能下载」的节点，先整体留下让用户马上可用；
                // 精测只是在这个基础上一轮轮把更快的顶上来、把最慢的挤下去。
                // 快速筛选没有粗筛成绩，不能预填（预填会把没测过的节点当 0 KB/s 塞进列表），全部交给精测。
                List<Node> kept = new List<Node>();
                HashSet<string> keepKeys = new HashSet<string>();
                if (fullMode)
                foreach (Node n in rough)
                {
                    if (kept.Count >= set.KeepLimit) break;
                    if (!keepKeys.Add(n.Type + "|" + n.Server + "|" + n.Port)) continue;
                    kept.Add(n);
                }
                kept.Sort(delegate(Node a, Node b) { return b.SpeedKB.CompareTo(a.SpeedKB); });
                if (kept.Count > 0) LivePushSpeed(new List<Node>(kept));

                // ---- 第二轮：精确复测。3 路并行，每路 2 条连接同时下载、一个节点独占一路，
                //      既不互相挤满带宽，也不会像全串行那样一个节点等 10 秒、一百个节点要测十几分钟。 ----
                List<Node> precise = new List<Node>();
                object pLock = new object();
                if (rough.Count > 0)
                {
                    int laneCount = Math.Min(fullMode ? 6 : 5, Math.Min(spCtrls.Count, spPorts.Count));
                    Status("第二轮精确复测（" + rough.Count + " 个，" + laneCount + " 路并行）…", TXT);
                    Core.Log("[5/6] 第二轮精测：" + rough.Count + " 个，" + laneCount + " 路并行，每路 " + (fullMode ? 3 : 2)
                        + " 条连接同时下载，样本 6 MB / 窗口 " + (fullMode ? "6" : "7") + " 秒，达标线 " + set.MinSpeed + " KB/s（与安卓同口径）");
                    int pIdx = -1;
                    int piDone = 0;
                    DateTime precStart = DateTime.Now;
                    List<Thread> pths = new List<Thread>();
                    for (int li = 0; li < laneCount; li++)
                    {
                        int lane = li;
                        Thread pt = new Thread(delegate()
                        {
                            while (true)
                            {
                                if (fetchCancel) return;
                                int idx = System.Threading.Interlocked.Increment(ref pIdx);
                                if (idx >= rough.Count) return;
                                Node n = rough[idx];
                                if (!Core.SwitchNode(spCtrls[lane], "SEL", n.Name, "np")) continue;
                                string now2 = Core.NowNode(spCtrls[lane], "SEL", "np");
                                if (now2 != null && now2 != n.Name)
                                {
                                    Core.SwitchNode(spCtrls[lane], "SEL", n.Name, "np");
                                    now2 = Core.NowNode(spCtrls[lane], "SEL", "np");
                                    if (now2 != null && now2 != n.Name)
                                    {
                                        Core.Log("  精测跳过 " + Ui.Clean(n.Name) + "：内核切换未生效");
                                        continue;
                                    }
                                }
                                string err3;
                                // 提前收尾的判据：已达达标线就停，比保留名单最慢的还差就中断（与安卓 speedMulti 的 earlyMin/abortBelow 同口径）
                                double abortKB = 0;
                                lock (pLock)
                                {
                                    if (kept.Count >= set.KeepLimit && kept.Count > 0 && kept[kept.Count - 1].SpeedKB > 0)
                                        abortKB = kept[kept.Count - 1].SpeedKB * 0.95;
                                }
                                double sp2 = Core.MeasureSpeedMulti(spPorts[lane], fullMode ? 3 : 2, 6 * 1024 * 1024,
                                    fullMode ? 6000 : 7000, set.MinSpeed, abortKB, out err3);
                                if (sp2 > 0)
                                {
                                    n.SpeedKB = sp2;
                                    // 完全筛选再验一次「网页真能打开」：只测速会出现「速度最高但网站打不开」的假好节点
                                    // （快速筛选为了和安卓一样的耗时，不做这一步）
                                    if (fullMode)
                                    {
                                        int wok = Core.MeasureWeb(spPorts[lane], 3000);
                                        n.WebOK = wok > 0 ? wok : 0;
                                        if (wok == 0) Core.Log("  精测 " + Ui.Clean(n.Name) + "：" + Math.Round(sp2) + " KB/s 但网页打不开（自动选择会跳过）");
                                    }
                                }
                                lock (pLock)
                                {
                                    piDone++;
                                    precise.Add(n);
                                    // 精测结果只要有吞吐就收下（达标与否另行标记），比保留名单里最慢的还快就顶掉它；与安卓同口径
                                    bool kicked = false;
                                    if (sp2 > 0)
                                    {
                                        string nk = n.Type + "|" + n.Server + "|" + n.Port;
                                        if (keepKeys.Contains(nk)) { /* 已在列表里，速度已就地更新 */ }
                                        else if (kept.Count < set.KeepLimit)
                                        {
                                            keepKeys.Add(nk); kept.Add(n);
                                        }
                                        else if (kept.Count > 0 && sp2 > kept[kept.Count - 1].SpeedKB)
                                        {
                                            Node worst = kept[kept.Count - 1];
                                            keepKeys.Remove(worst.Type + "|" + worst.Server + "|" + worst.Port);
                                            kept.RemoveAt(kept.Count - 1);
                                            keepKeys.Add(nk); kept.Add(n);
                                            kicked = true;
                                        }
                                        kept.Sort(delegate(Node a, Node b) { return b.SpeedKB.CompareTo(a.SpeedKB); });
                                    }
                                    // 进度带上剩余时间估算，免得卡在 7x% 看着像死掉了
                                    int leftCnt = Math.Max(0, rough.Count - piDone);
                                    string etaTxt = "";
                                    if (leftCnt > 0)
                                    {
                                        double avg = DateTime.Now.Subtract(precStart).TotalSeconds / Math.Max(1, piDone);
                                        int eta = (int)Math.Round(avg * leftCnt);
                                        etaTxt = "  剩约 " + (eta >= 60 ? (eta / 60) + " 分 " + (eta % 60) + " 秒" : eta + " 秒");
                                    }
                                    Report("精测 " + piDone + "/" + rough.Count + "  " + Math.Round(sp2) + " KB/s" + etaTxt,
                                           72 + (int)Math.Round(piDone * 26.0 / Math.Max(1, rough.Count)));
                                    if (piDone <= 3 || piDone % 5 == 0)
                                        Core.Log("  精测 " + piDone + "/" + rough.Count + " " + Ui.Clean(n.Name) + "：" + Math.Round(sp2) + " KB/s · " + n.Delay + " ms" + (kicked ? " · 已顶掉最慢节点" : ""));
                                    if (piDone % 3 == 0 && kept.Count > 0)
                                        LivePushSpeed(new List<Node>(kept));   // 边测边刷新：快的往上顶，慢的掉出列表
                                }
                            }
                        });
                        pt.IsBackground = true;
                        pths.Add(pt);
                        pt.Start();
                    }
                    foreach (Thread pt in pths) pt.Join();
                    Core.Log("[5/6] 第二轮精测结束：测了 " + precise.Count + " 个，用时 " + Elapsed(t0));
                }
                if (fetchCancel) throw new Exception("__cancel__");

                // 完全筛选：对排在最前面的若干个节点再逐个独占带宽复测一次，取两次里较好的值，
                // 避免一次采样抖动让快节点掉队、慢节点侥幸上榜
                if (fullMode && kept.Count > 0)
                {
                    int reN = Math.Min(12, kept.Count);
                    Status("完全筛选 · 前 " + reN + " 名二次复测（独占带宽）…", TXT);
                    Core.Log("[5/6] 二次复测：" + reN + " 个，单车道 3 连接，结果取两次中较好的值");
                    for (int ri = 0; ri < reN; ri++)
                    {
                        if (fetchCancel) break;
                        Node rn = kept[ri];
                        if (!Core.SwitchNode(spCtrls[0], "SEL", rn.Name, "np")) continue;
                        string now3 = Core.NowNode(spCtrls[0], "SEL", "np");
                        if (now3 != null && now3 != rn.Name) continue;
                        string err4;
                        double sp4 = Core.MeasureSpeedMulti(spPorts[0], 3, 8 * 1024 * 1024, 6000, out err4);
                        if (sp4 > rn.SpeedKB) rn.SpeedKB = sp4;
                        Report("二次复测 " + (ri + 1) + "/" + reN + "  " + Math.Round(rn.SpeedKB) + " KB/s", 98);
                        if (ri < 3 || (ri + 1) % 4 == 0)
                            Core.Log("  复测 " + (ri + 1) + "/" + reN + " " + Ui.Clean(rn.Name) + "：" + Math.Round(sp4) + " KB/s（保留 " + Math.Round(rn.SpeedKB) + "）");
                    }
                    kept.Sort(delegate(Node a, Node b) { return b.SpeedKB.CompareTo(a.SpeedKB); });
                    Core.Log("[5/6] 二次复测结束，用时 " + Elapsed(t0));
                }

                // 补测：粗筛的小样本窗口短，慢启动 / 被共享带宽拖住的节点容易被判死。
                // 有吞吐的节点不足设置的目标数时，把握手通过但没轮到粗筛的节点逐个补测一遍
                //（2 连接 4MB / 9 秒），捞回真能用但一次没测出来的节点，避免只给几十个。
                int needMore = Math.Min(target, set.KeepLimit);
                // 与安卓同口径：只有完全筛选才做这一轮补测（安卓叫 rescue）。快速筛选追求「几十秒出结果」，
                // 逐个 2 连接 4MB / 9 秒补过来会把这轮拖到十几分钟，反而违背快速筛选的意义。
                if (fullMode && kept.Count < needMore && !fetchCancel)
                {
                    Core.Log("[5/6] 补测：粗筛只留下 " + kept.Count + " 个，对握手通过的其余节点补测到 " + needMore + " 个");
                    Status("补测未覆盖的节点（凑够 " + needMore + " 个）…", TXT);
                    int fill = 0;
                    foreach (Node n in delayOk)
                    {
                        if (fetchCancel) break;
                        if (kept.Count >= needMore) break;
                        string nk2 = n.Type + "|" + n.Server + "|" + n.Port;
                        if (keepKeys.Contains(nk2)) continue;
                        if (!Core.SwitchNode(spCtrls[0], "SEL", n.Name, "np")) continue;
                        string now4 = Core.NowNode(spCtrls[0], "SEL", "np");
                        if (now4 != null && now4 != n.Name) continue;
                        string err5;
                        double sp5 = Core.MeasureSpeedMulti(spPorts[0], 2, 4 * 1024 * 1024, 9000, out err5);
                        if (sp5 <= 0) continue;
                        n.SpeedKB = sp5;
                        keepKeys.Add(nk2);
                        kept.Add(n);
                        kept.Sort(delegate(Node a, Node b) { return b.SpeedKB.CompareTo(a.SpeedKB); });
                        fill++;
                        Report("补测 " + kept.Count + "/" + needMore + "  " + Math.Round(sp5) + " KB/s", 96);
                        if (fill <= 3 || fill % 5 == 0)
                            Core.Log("  补测 " + fill + " " + Ui.Clean(n.Name) + "：" + Math.Round(sp5) + " KB/s");
                    }
                    Core.Log("[5/6] 补测完成：新增 " + fill + " 个，共 " + kept.Count + " 个");
                }

                // 测速内核先留着：紧接着要做外网站点连通性校验，校验完再一起停
                Core.Log("[5/6] 测速结束：精测 " + precise.Count + " 个，用时 " + Elapsed(t0));

                // 最终以精测后的保留列表为准；不足设置里的目标数量时，用粗筛 / 仅握手可用的节点补到目标数
                List<Node> fast = new List<Node>(kept);
                HashSet<string> picked = new HashSet<string>(keepKeys);
                int lowCnt = 0;
                // 只在完全筛选里补位：快速筛选的候选全都真测过，不能拿没测过的节点（0 KB/s）凑数
                if (fullMode && fast.Count < target)
                {
                    foreach (Node n in rough)
                    {
                        if (fast.Count >= target) break;
                        if (!picked.Add(n.Type + "|" + n.Server + "|" + n.Port)) continue;
                        fast.Add(n); lowCnt++;
                    }
                    foreach (Node n in delayOk)
                    {
                        if (fast.Count >= target) break;
                        if (!picked.Add(n.Type + "|" + n.Server + "|" + n.Port)) continue;
                        fast.Add(n); lowCnt++;
                    }
                }
                if (lowCnt > 0) Core.Log("快节点不足 " + target + " 个，补入次快/仅握手可用节点 " + lowCnt + " 个，共 " + fast.Count + " 个");
                if (fast.Count == 0) { Status("没有节点通过真实测速，请稍后重试", WARN); return; }
                // 排序：能打开网页/未验证的在前 → 打不开的沉底；同一档里按速度。右键忽略的排最后。
                fast.Sort(delegate(Node a, Node b)
                {
                    int ra = RankOf(a), rb = RankOf(b);
                    if (ra != rb) return ra.CompareTo(rb);
                    return b.SpeedKB.CompareTo(a.SpeedKB);
                });
                if (fast.Count > set.KeepLimit) fast.RemoveRange(set.KeepLimit, fast.Count - set.KeepLimit);

                // ---- 外网站点连通性：YouTube / Google / X / Instagram 至少通两个才算真能用 ----
                // 精测只证明「能跑流量」；跑分很高但 YouTube、X 打不开的节点（证书/SNI/上游半通）一律不留在列表里。
                // 走内核的 /delay 接口逐个站问一次，不切换组、不占带宽，几百个节点也是几十秒内跑完。
                int siteTotal = 0, sitePass = 0, siteDrop = 0;
                if (fast.Count > 0 && !fetchCancel)
                {
                    Status("正在校验能否打开 YouTube 等国外网站（" + fast.Count + " 个节点）…", TXT);
                    Core.Log("[6/7] 外网站点连通性：逐节点直连 youtube / google / x / instagram 探测，至少通 2 个才保留");
                    siteTotal = fast.Count;
                    int siteTimeout = fullMode ? 4000 : 3000;
                    object sg = new object();
                    int sidx = -1, sdone = 0, sok = 0;
                    List<Thread> sths = new List<Thread>();
                    int siteLanes = Math.Max(8, Math.Min(160, fast.Count * 2));
                    for (int w3 = 0; w3 < siteLanes; w3++)
                    {
                        Thread sth = new Thread(delegate()
                        {
                            while (true)
                            {
                                if (fetchCancel) return;
                                int i3;
                                lock (sg) { i3 = ++sidx; }
                                if (i3 >= fast.Count) return;
                                Node n3 = fast[i3];
                                int hit = Core.ForeignSitesOK(spCtrls[0], n3.Name, siteTimeout);
                                n3.SiteOK = hit;
                                int d3 = 0, p3 = 0;
                                lock (sg)
                                {
                                    sdone++; d3 = sdone;
                                    if (hit >= 2) { sok++; p3 = sok; }
                                }
                                if (d3 % 5 == 0 || d3 == fast.Count)
                                    Report("外网站点 " + d3 + "/" + fast.Count + "  可通 " + p3, 95);
                            }
                        });
                        sth.IsBackground = true; sths.Add(sth); sth.Start();
                    }
                    foreach (Thread sth in sths) sth.Join();
                    CheckCancel();
                    List<Node> siteKeep = new List<Node>();
                    List<string> siteDead = new List<string>();
                    foreach (Node n3 in fast)
                    {
                        if (n3.SiteOK >= 2) siteKeep.Add(n3);
                        else siteDead.Add(Ui.Clean(n3.Name));
                    }
                    if (siteKeep.Count == 0)
                    {
                        // 全都打不开就不要把列表清空（可能是探测链路临时出事），保留节点但全部标成外网未通，
                        // 自动选择会绕开它们，用户也能一眼看出这批节点不能用来上 YouTube
                        foreach (Node n3 in fast) n3.WebOK = 0;
                        Core.Log("[6/7] 外网站点校验：全部 " + siteTotal + " 个都没能打开 YouTube 等站点，本次保留原列表并全部标记外网未通");
                    }
                    else
                    {
                        sitePass = siteKeep.Count;
                        siteDrop = fast.Count - siteKeep.Count;
                        if (siteDrop > 0)
                            foreach (Node n3 in siteKeep) if (n3.WebOK <= 0) n3.WebOK = n3.SiteOK;
                        fast = siteKeep;
                        Core.Log("[6/7] 外网站点校验完成：可通 " + sitePass + "/" + siteTotal + "，已剔除 " + siteDrop + " 个打不开 YouTube 等站点的节点"
                            + (siteDead.Count > 0 ? "（" + string.Join("、", siteDead.ToArray()) + "）" : ""));
                    }
                }

                Core.StopExtraKernels();     // 只停测速内核，别把用户已开启的代理一起停掉
                // 节点名在开测之前就按国家打过标（测速内核里用的也是这套名字），这里只把号码收拢成 01、02…，
                // 不然会留下 US-362 这种在 1200 个候选里编出来的大号
                AssignNames(fast);
                nodes = fast;

                // 用户在抓取过程中就把代理开起来了：内核里还是旧名字，用新的节点表重启一次，保证界面/内核一致
                if (kernelUp)
                {
                    try
                    {
                        SaveAliveFile();
                        string keepName = nodes[0].Name;
                        foreach (Node nn in nodes) if (nn.Name == currentNode) { keepName = nn.Name; break; }
                        if (Core.RestartKernel(Path.Combine(Core.DataDir, "clash.yaml"), ctrlPort, GROUP, keepName))
                        {
                            currentNode = keepName;
                            Core.Log("代理内核已按新的节点表重启，当前节点 " + keepName);
                        }
                        else Core.Log("代理内核按新节点表重启失败，可手动点一次停止/启用");
                    }
                    catch (Exception ex) { Core.Log("重启代理内核失败: " + ex.Message); }
                }
                FillList();
                string msg = "完成 · " + nodes.Count + " 个可用节点，最快 " + Math.Round(nodes[0].SpeedKB) + " KB/s";
                if (nodes.Count < target) msg += "（未达 " + target + " 个，可再点一次补测）";
                Status(msg, nodes.Count >= target ? OK : WARN);
                Core.Log(msg + "  用时 " + Math.Round(DateTime.Now.Subtract(t0).TotalMinutes, 1) + " 分钟");
                // 自动选择模式（含「优先连接地区」）：测速一结束就直接切到/选定最快的那个节点
                try
                {
                    if (AutoSwitchOn && nodes.Count > 0)
                    {
                        ApplyAutoSelect();
                        Core.Log("测速完成后已自动选择最快节点（自动选择模式）");
                    }
                }
                catch (Exception ex) { Core.Log("测速后自动选择失败: " + ex.Message); }
                // 外网站点连通性在获取过程中已经逐个节点验过（见 [6/7]），这里不再单独跑「前 5 名复查」
                Core.Log("[6/6] 结果已写入本地，正在生成手机订阅并上传…");
                SaveAliveFile();
                lastFetch = DateTime.Now;
                try { File.WriteAllText(Path.Combine(Core.DataDir, "last-fetch.txt"), lastFetch.ToString("yyyy-MM-dd HH:mm:ss")); } catch { }
                RefreshSub();
                PublishSubscription();
                Core.Log("—— 本次小结 ——");
                Core.Log("源 " + okSrc + "/" + total + " · 原始 " + raw + " 条 · 去重后 " + all.Count + " 个 · 端口可达 " + portOk + " 个 · 延迟通过 " + delayOk.Count + " 个 · 外网站点可通 " + (sitePass > 0 ? sitePass : siteTotal) + "/" + siteTotal + " · 最终可用 " + nodes.Count + " 个");
                for (int q = 0; q < nodes.Count && q < 3; q++)
                    Core.Log("第 " + (q + 1) + " 快：" + Ui.Clean(nodes[q].Name) + "  " + Math.Round(nodes[q].SpeedKB) + " KB/s · " + nodes[q].Delay + " ms");
                Core.Log("全部完成，总用时 " + Elapsed(t0) + "；订阅链接已刷新");
                // 获取完成报告：跑完追加到下方日志滚动区末尾（不占卡片版面）
                lastFetchSec = (int)DateTime.Now.Subtract(fetchStartAt).TotalSeconds;
                double bestSp = 0;
                foreach (Node bn2 in nodes) if (bn2.SpeedKB > bestSp) bestSp = bn2.SpeedKB;
                int regionN = 0;
                try
                {
                    System.Collections.Generic.HashSet<string> regs = new System.Collections.Generic.HashSet<string>();
                    foreach (Node rn in nodes) regs.Add(CountryOf(rn));
                    regionN = regs.Count;
                }
                catch { }
                fetchReport = "获取完成报告 · 用时 " + MmSs(lastFetchSec) + " · 可用 " + nodes.Count + " 个";
                // 报告卡片：和手机端一样，跑完直接给一份完整漏斗报告（日志卡切成报告视图，可再切回日志）
                try
                {
                    FetchReportData rep = new FetchReportData();
                    rep.At = DateTime.Now;
                    rep.Seconds = lastFetchSec;
                    rep.SrcOk = okSrc;
                    rep.SrcTotal = total;
                    rep.Raw = raw;
                    rep.Uniq = all.Count;
                    rep.PortOk = portOk;
                    rep.DelayOk = delayOk.Count;
                    rep.Rough = rough.Count;
                    rep.Refined = precise.Count;
                    rep.Passed = kept.Count;
                    rep.Final = nodes.Count;
                    rep.SiteTotal = siteTotal;
                    rep.SitePass = sitePass > 0 ? sitePass : siteTotal;
                    rep.SiteDrop = siteDrop;
                    rep.Regions = regionN;
                    rep.MinSpeed = set.MinSpeed;
                    rep.MaxDelay = set.MaxDelay;
                    rep.TopSpeed = bestSp;
                    double spSum = 0;
                    foreach (Node an0 in nodes) spSum += an0.SpeedKB;
                    rep.AvgSpeed = nodes.Count > 0 ? spSum / nodes.Count : 0;
                    if (nodes.Count > 0) { rep.TopName = Ui.Clean(nodes[0].Name); rep.TopDelay = nodes[0].Delay; }
                    lastReport = rep;
                    Safe(delegate { SetShowReport(true); });
                }
                catch (Exception exR) { Core.Log("生成获取报告失败: " + exR.Message); }
                Core.Log("———————— 获取完成报告 ————————");
                Core.Log("用时 " + MmSs(lastFetchSec) + " · 最终可用 " + nodes.Count + " 个 · " + regionN + " 个地区 · 最快 " + Math.Round(bestSp) + " KB/s");
                Core.Log("漏斗：源 " + okSrc + "/" + total + " · 原始 " + raw + " 条 · 去重 " + all.Count + " · 端口可达 " + portOk + " · 握手通过 " + delayOk.Count);
                Core.Log("外网站点：" + (sitePass > 0 ? sitePass : siteTotal) + "/" + siteTotal + " 个节点能打开 YouTube 等站点，剔除 " + siteDrop + " 个");
            }
            catch (Exception ex)
            {
                if (ex.Message == "__cancel__")
                {
                    Core.Log("用户取消本次抓取");
                    Status("已取消后台更新，继续使用现有 " + nodes.Count + " 个节点", WARN);
                }
                else
                {
                    Core.Log("异常: " + ex);
                    Status("出错: " + ex.Message, WARN);
                }
            }
            finally
            {
                fetching = false;
                Interlocked.Exchange(ref fetchGate, 0);
                // 不管正常结束、取消还是抛异常，抓取用的测速/校验内核都要收掉，避免后台残留
                try { Core.StopExtraKernels(); } catch { }
                Safe(delegate
                {
                    busy = false; btnFetch.Enabled = true; pb.Value = 0;
                    NavProgress(-1, null);
                    if (btnFetchBig != null) { btnFetchBig.Enabled = true; btnFetchBig.Text = nodes.Count > 0 ? "重新获取免费节点" : "获取免费节点"; }
                    UpdatePower();
                    UpdateFetchStat();
                    FillCountries();
                });
            }
        }

        // ---------------- 概览/节点页：一键重测延迟与速度 ----------------
        void BeginRetest()
        {
            if (retesting) return;
            if (busy || fetching)
            {
                ShowToast("正在拉取或测速中，稍等一下", Ui.Orange);
                return;
            }
            if (nodes.Count == 0)
            {
                ShowToast("还没有节点，先去「测速」页拉取", Ui.Orange);
                return;
            }
            busy = true;
            retesting = true;
            fetchCancel = false;
            Safe(delegate
            {
                if (btnRetest != null) { btnRetest.Enabled = false; btnRetest.Busy = true; btnRetest.Text = "测速中 0%"; btnRetest.Invalidate(); }
                if (btnInvRetest != null) { btnInvRetest.Enabled = false; btnInvRetest.Busy = true; btnInvRetest.Text = "测速中 0%"; btnInvRetest.Invalidate(); }
                // 全部节点先清空速度，统一显示「测速中」
                retestLive.Clear();
                retestFail.Clear();
                // 不再开测前就把速度和延迟清零：万一某个节点这次探测超时（线路正被下载占满、
                // 或刚好被上游限速），旧数据一清就变成「失效」，看起来像节点废了。
                foreach (Node n in nodes) { retestLive.Add(n.Name); }
                RefreshListLive();
                Status("正在逐个重测延迟与速度（" + nodes.Count + " 个节点）…", TXT);
                AppendLog("开始重测 " + nodes.Count + " 个节点的延迟与速度");
            });
            Thread t = new Thread(new ThreadStart(RetestWorker));
            t.IsBackground = true;
            t.Start();
        }

        // 按钮外圈进度（红→绿）
        void SetRetestProgress(float p, string txt)
        {
            Safe(delegate
            {
                // 按钮里只放百分比：96px 的胶囊塞「测速中 71%」会贴边挤字
                string bt = txt != null ? txt.Replace("测速中", "").Trim() : "";
                if (btnRetest != null) { btnRetest.Progress = p; btnRetest.Text = bt; btnRetest.Invalidate(); }
                if (btnInvRetest != null) { btnInvRetest.Progress = p; btnInvRetest.Text = bt; btnInvRetest.Invalidate(); }
            });
        }

        // 当前正在使用的节点只要有实时流量，就证明它确实能上网：
        // 这时候探测超时只能说明「线路忙/抓不到 3 秒内响应」，不能判它失效。
        bool IsServingNow(Node n)
        {
            if (n == null) return false;
            if (n.Name != currentNode) return false;
            return kernelUp && lastLiveSpeed > 1;
        }

        void RetestWorker()
        {
            DateTime t0 = DateTime.Now;
            int total = 0, fail = 0;
            try
            {
                Core.Log("======== 重测延迟与速度 ========");
                List<Node> copy = new List<Node>(nodes);
                total = copy.Count;
                currentNodeCache = copy;
                if (!EnsureTestKernel()) return;

                // 一、延迟（6 线程并发）
                int idx = -1, done = 0;
                object g = new object();
                List<Node> okList = new List<Node>();      // 延迟探到的（先测）
                List<Node> delayMiss = new List<Node>();   // 延迟没探到，但还要实测速度才知道真假
                List<Thread> ths = new List<Thread>();
                for (int w = 0; w < 6; w++)
                {
                    Thread th = new Thread(delegate()
                    {
                        while (true)
                        {
                            if (fetchCancel) return;
                            int i;
                            lock (g) { idx++; i = idx; }
                            if (i >= copy.Count) return;
                            Node n = copy[i];
                            // 探两次：3 秒超时在「线路正被下载占满」的时候太容易误判，
                            // 第一次不通就换 5.5 秒再试，两次都不通才算连不上
                            int d = 0;
                            try { d = Core.DelayOf(testCtrl, n.Name, 3000); } catch { d = 0; }
                            if (d <= 0 && !fetchCancel) { try { d = Core.DelayOf(testCtrl, n.Name, 5500); } catch { d = 0; } }
                            if (d > 0) n.Delay = d;      // 没探到就保留上一次的值，不要清成「—」
                            int dn, okc;
                            lock (g)
                            {
                                done++;
                                if (d > 0) { okList.Add(n); }
                                else { fail++; if (!delayMiss.Contains(n)) delayMiss.Add(n); }
                                dn = done; okc = okList.Count;
                            }
                            if (d <= 0)
                            {
                                Node nd = n;
                                Safe(delegate
                                {
                                    retestLive.Remove(nd.Name);
                                    // 正在给你跑流量的当前节点不判失效：它能连上网，是探测超时而已
                                    if (IsServingNow(nd)) retestFail.Remove(nd.Name);
                                    else retestFail.Add(nd.Name);
                                    RefreshListLive();
                                });
                            }
                            if (dn % 5 == 0) Report("重测延迟 " + dn + "/" + copy.Count + "  可达 " + okc, dn * 40 / Math.Max(1, copy.Count));
                            SetRetestProgress(0.4f * dn / Math.Max(1, copy.Count), "测速中 " + (int)(0.4f * dn / Math.Max(1, copy.Count) * 100) + "%");
                        }
                    });
                    th.IsBackground = true;
                    ths.Add(th);
                    th.Start();
                }
                foreach (Thread th in ths) th.Join();
                CheckCancel();
                Core.Log("重测延迟：可达 " + okList.Count + "/" + copy.Count + "，延迟没探到的 " + delayMiss.Count + " 个继续实测速度");

                // 二、速度（多路并发，每路一个独立内核，互不抢带宽）
                List<int> rPorts = new List<int>(); rPorts.Add(testPort);
                List<int> rCtrls = new List<int>(); rCtrls.Add(testCtrl);
                int rLanesWant = Math.Max(2, Math.Min(6, Environment.ProcessorCount / 2));
                List<Thread> rb = new List<Thread>();
                object rbl = new object();
                List<int> rpp = new List<int>(); List<int> rcc = new List<int>();
                for (int k = 1; k <= rLanesWant; k++)
                {
                    int kk = k;
                    Thread bt = new Thread(delegate()
                    {
                        try
                        {
                            int pp2 = Core.FreePort(); int cc2 = Core.FreePort();
                            string cfg2 = Core.BuildConfig(copy, "SEL", NamesOf(copy), pp2, cc2, false);
                            string f2 = Path.Combine(Core.DataDir, "retest_par" + kk + ".yaml");
                            File.WriteAllText(f2, cfg2, new UTF8Encoding(false));
                            if (Core.StartKernelExtra(f2, cc2, Core.ExtraWorkDir(10 + kk)) && Core.WaitKernel(cc2, 20000))
                            {
                                lock (rbl) { rpp.Add(pp2); rcc.Add(cc2); }
                            }
                        }
                        catch (Exception ex) { Core.Log("重测附加内核异常: " + ex.Message); }
                    });
                    bt.IsBackground = true; rb.Add(bt); bt.Start();
                }
                foreach (Thread bt in rb) bt.Join();
                rPorts.AddRange(rpp); rCtrls.AddRange(rcc);
                Core.Log("重测并发：" + rPorts.Count + " 路同时下载");

                List<Node> speedList = new List<Node>(okList);
                foreach (Node n in delayMiss) if (!speedList.Contains(n)) speedList.Add(n);
                if (speedList.Count == 0) { Core.Log("没有可测速度的节点"); }
                int ri = -1, si = 0;
                List<Thread> rts = new List<Thread>();
                for (int w3 = 0; w3 < rPorts.Count; w3++)
                {
                    int lane3 = w3;
                    Thread rt = new Thread(delegate()
                    {
                        while (true)
                        {
                            if (fetchCancel) return;
                            int i3;
                            lock (g) { if (ri + 1 >= speedList.Count) return; ri++; i3 = ri; }
                            Node n = speedList[i3];
                            Safe(delegate { retestLive.Add(n.Name); retestFail.Remove(n.Name); RefreshListLive(); });
                            int myNo;
                            lock (g) { si++; myNo = si; }
                            try
                            {
                                if (Core.SwitchNode(rCtrls[lane3], "SEL", n.Name, "np"))
                                {
                                    string err;
                                    double sp = Core.MeasureSpeed(rPorts[lane3], 700 * 1024, 8000, out err, 0);
                                    // 一次下不到不代表节点坏：很可能线路正被别的下载占满。
                                    // 换个更小的样本、给更长的时间再试一次，别急着判死。
                                    if (sp <= 0 && !fetchCancel) sp = Core.MeasureSpeed(rPorts[lane3], 400 * 1024, 11000, out err, 0);
                                    if (sp > 0) n.SpeedKB = sp;
                                    if (sp <= 0) { lock (g) { fail++; } }
                                }
                                else n.SpeedKB = 0;
                            }
                            catch (Exception ex)
                            {
                                n.SpeedKB = 0;
                                lock (g) { fail++; }
                                Core.Log("重测 " + n.Name + " 失败: " + ex.Message);
                            }
                            Node nodeNow = n;
                            Safe(delegate
                            {
                                retestLive.Remove(nodeNow.Name);
                                if (nodeNow.SpeedKB <= 0 && !IsServingNow(nodeNow)) retestFail.Add(nodeNow.Name);
                                else retestFail.Remove(nodeNow.Name);
                                RefreshListLive();
                            });
                            float pp = 0.4f + 0.6f * myNo / Math.Max(1, speedList.Count);
                            SetRetestProgress(pp, "测速中 " + (int)(pp * 100) + "%");
                            Report("重测速度 " + myNo + "/" + speedList.Count, 40 + myNo * 60 / Math.Max(1, speedList.Count));
                        }
                    });
                    rt.IsBackground = true; rts.Add(rt); rt.Start();
                }
                foreach (Thread rt in rts) rt.Join();
                Core.StopExtraKernels();
                Core.Log("重测完成：可用 " + (total - fail) + "/" + total + "，用时 " + Math.Round(DateTime.Now.Subtract(t0).TotalSeconds) + " 秒");
            }
            catch (Exception ex) { Core.Log("重测异常: " + ex.Message); }
            finally
            {
                try { Core.StopExtraKernels(); } catch { }
                Safe(delegate { FinishRetest(total, fail); });
            }
        }

        void FinishRetest(int total, int fail)
        {
            retesting = false;
            NavProgress(-1, null);
            busy = false;
            if (btnRetest != null) { btnRetest.Enabled = true; btnRetest.Busy = false; btnRetest.Progress = -1f; btnRetest.Text = "重新测速"; btnRetest.Invalidate(); }
            if (btnInvRetest != null) { btnInvRetest.Enabled = true; btnInvRetest.Busy = false; btnInvRetest.Progress = -1f; btnInvRetest.Text = "重新测速"; btnInvRetest.Invalidate(); }

            if (total <= 0) { pb.Value = 0; UpdatePower(); return; }

            // 失效节点不删除，保留在列表里用红色「失效」标记出来，方便看出来源质量
            retestLive.Clear();

            FillList();
            UpdateFetchStat();
            RefreshSub();
            PublishSubscription();
            SaveAliveFile();
            pb.Value = 0;
            UpdatePower();

            int alive = total - fail;
            double ratio = (double)fail / (double)total;
            Core.Log("重测小结：可用 " + alive + "/" + total + "，失败率 " + Math.Round(ratio * 100) + "%");

            if (fetching || busy) return;

            if (ratio > 0.5)
            {
                Status("可用率仅 " + Math.Round((1 - ratio) * 100) + "%，正在后台重新抓取筛选新节点…", WARN);
                ShowToast("可用节点不足一半，已自动后台重新拉取筛选", Ui.Orange);
                Core.Log("失败率超过 50%，触发自动重新抓取");
                BeginFetch();
            }
            else
            {
                Status("重测完成 · " + alive + "/" + total + " 个节点可连通", alive > 0 ? OK : WARN);
                ShowToast("重测完成，可用 " + alive + "/" + total + " 个", alive > 0 ? Ui.Green : Ui.Red);
            }
        }

        // 侧栏常驻进度：不管当前在概览/节点/获取/设置哪一页，都能看到获取百分比
        void NavProgress(int pct, string tip)
        {
            if (lbNavFetch == null) return;
            bool on = pct >= 0;
            lbNavFetch.Visible = on;
            if (pbNav != null)
            {
                pbNav.Visible = on;
                pbNav.Value = on ? pct : 0;
                pbNav.Invalidate();
            }
            if (on) lbNavFetch.Text = (tip == null ? "获取节点" : tip) + " " + pct + "%";
        }

        void Report(string s, int pct)
        {
            Safe(delegate
            {
                lbProgress.Text = s;
                if (pct >= 0 && pct <= 100) { pb.Value = pct; pb.PctText = pct + "%"; pb.Invalidate(); if (lbFetchPct != null) lbFetchPct.Text = pct + "%"; }
                NavProgress(pct, null);   // 侧栏常驻进度，切页也看得见
            });
        }

        bool EnsureTestKernel()
        {
            testPort = Core.FreePort();
            testCtrl = Core.FreePort();
            List<Node> all = new List<Node>();
            // 用一个临时列表把所有候选塞进 SEL 组，供逐节点切换
            foreach (Node n in currentNodeCache) all.Add(n);
            string p = Path.Combine(Core.DataDir, "test.yaml");
            string cfg = Core.BuildConfig(all, "SEL", NamesOf(all), testPort, testCtrl, false);
            File.WriteAllText(p, cfg, new UTF8Encoding(false));
            string msg;
            if (!Core.ValidateConfig(p, out msg))
            {
                Core.Log("测试配置体检不通过: " + msg);
                Status("配置里有坏节点，正在逐个剔除…", WARN);
                all = Core.FilterValidNodes(all, "SEL");
                Core.Log("剔除后剩余 " + all.Count + " 个");
                currentNodeCache = all;
                if (all.Count == 0) { Status("没有可用节点", WARN); return false; }
                testPort = Core.FreePort();
                testCtrl = Core.FreePort();
                cfg = Core.BuildConfig(all, "SEL", NamesOf(all), testPort, testCtrl, false);
                File.WriteAllText(p, cfg, new UTF8Encoding(false));
                if (!Core.ValidateConfig(p, out msg)) { Core.Log("剔除后仍不合法: " + msg); }
            }
            // 测速用「附加内核」：和用户手动开启的代理内核互不干扰，抓取过程中也能正常开代理
            Core.StartKernelExtra(p, testCtrl, Core.ExtraWorkDir(31));
            if (!Core.WaitKernel(testCtrl, 20000)) { Core.Log("测试内核启动失败（端口 " + testCtrl + "）"); Status("测速内核起不来，请重试或查看日志", WARN); return false; }
            return true;
        }

        List<Node> currentNodeCache = new List<Node>();

        static List<string> NamesOf(List<Node> ns)
        {
            List<string> r = new List<string>();
            foreach (Node n in ns) r.Add(n.Name);
            return r;
        }

        // 已经查过的 IP 归属：反复拉取/重测时不用重复联网，也让名字保持稳定
        Dictionary<string, string> ccOf = new Dictionary<string, string>();

        void LabelCountries(List<Node> ns)
        {
            // 批量查归属国，生成 US-01 / JP-03 这样的名字。
            // ip-api 的 batch 一次最多 100 个 IP，这里分批全查完——只查前 90 个会让剩下的全变成「其他」。
            List<string> ips = new List<string>();
            foreach (Node n in ns)
                if (!ccOf.ContainsKey(n.Server) && !ips.Contains(n.Server)) ips.Add(n.Server);

            const int step = 90;
            int batch = 0;
            for (int off = 0; off < ips.Count; off += step)
            {
                batch++;
                int cnt = Math.Min(step, ips.Count - off);
                List<string> part = ips.GetRange(off, cnt);
                bool okBatch = false;
                string lastErr = "";
                for (int attempt = 0; attempt < 2 && !okBatch; attempt++)
                {
                    try { QueryCountries(part); okBatch = true; }
                    catch (Exception ex)
                    {
                        lastErr = ex.Message;
                        // 第一次失败大多是接口抖动/限流，静默重试一次就好，不往日志里抛红字
                        if (attempt == 0) Thread.Sleep(3000);
                    }
                }
                if (!okBatch)
                {
                    Core.Log("归属查询失败（第 " + batch + " 批 / 共 " + cnt + " 个）: " + lastErr);
                    foreach (string ip in part) if (!ccOf.ContainsKey(ip)) ccOf[ip] = "";
                }
                if (batch == 1)
                {
                    AssignNames(ns);
                    Safe(delegate { FillList(); });     // 第一批回来就先把国家显示出来，别让用户干等
                }
                if (off + step < ips.Count) Thread.Sleep(350);   // 接口限制 15 次/分钟，别打太快
            }
            AssignNames(ns);
            SaveCities();
        }

        /// <summary>把 IP→城市 缓存落盘，重启后节点列表照样能显示城市</summary>
        void SaveCities()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, string> kv in cityOf) sb.AppendLine(kv.Key + "|" + kv.Value);
                File.WriteAllText(Path.Combine(Core.DataDir, "cities.txt"), sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        void LoadCities()
        {
            try
            {
                string p = Path.Combine(Core.DataDir, "cities.txt");
                if (!File.Exists(p)) return;
                foreach (string ln in File.ReadAllLines(p))
                {
                    int i = ln.IndexOf('|');
                    if (i <= 0) continue;
                    cityOf[ln.Substring(0, i)] = ln.Substring(i + 1);
                }
            }
            catch { }
        }

        /// <summary>按已查到的归属国给节点编号：同一国家按 01、02 顺序排</summary>
        void AssignNames(List<Node> ns)
        {
            Dictionary<string, int> seq = new Dictionary<string, int>();
            foreach (Node n in ns)
            {
                string cc = "";
                if (ccOf.ContainsKey(n.Server)) cc = ccOf[n.Server];
                if (cc == null || cc.Length != 2) cc = CountryFromName(n.Name);   // 查不到就按节点名里的国家关键词兜底
                string tag = cc.Length == 2 ? cc : "XX";
                int k = seq.ContainsKey(tag) ? seq[tag] + 1 : 1;
                seq[tag] = k;
                n.Name = tag + "-" + k.ToString("00");
                n.Block = Core.RetagBlock(n.Block, n.Name);
            }
        }

        /// <summary>查一批 IP 的国家代码与城市，写进 ccOf / cityOf 缓存</summary>
        void QueryCountries(List<string> ips)
        {
            if (ips.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            sb.Append("[");
            for (int i = 0; i < ips.Count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("{\"query\":\"" + ips[i] + "\",\"fields\":\"countryCode,city\"}");
            }
            sb.Append("]");

            System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://ip-api.com/batch?fields=countryCode,city");
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Proxy = null;
            req.Timeout = 15000;
            byte[] data = Encoding.UTF8.GetBytes(sb.ToString());
            req.ContentLength = data.Length;
            using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            string resp;
            using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                resp = sr.ReadToEnd();
            object[] arr = (object[])js.DeserializeObject(resp);
            if (arr == null || arr.Length == 0) throw new Exception("接口没返回，可能被限流");
            int okCnt = 0;
            for (int i = 0; i < ips.Count && i < arr.Length; i++)
            {
                Dictionary<string, object> o = arr[i] as Dictionary<string, object>;
                if (o == null) continue;
                if (o.ContainsKey("status") && Convert.ToString(o["status"]) == "fail") continue;
                if (o.ContainsKey("countryCode") && o["countryCode"] != null)
                {
                    string cc = o["countryCode"].ToString();
                    if (cc.Length == 2) { ccOf[ips[i]] = cc; okCnt++; }
                }
                if (o.ContainsKey("city") && o["city"] != null && o["city"].ToString().Length > 0)
                    cityOf[ips[i]] = o["city"].ToString();
            }
            if (okCnt == 0) throw new Exception("整批都没有国家代码，多半被限流了");
        }

        // 从原始名称里猜国家代码（离线兜底，不用联网）
        static string CountryFromName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = name.ToUpper();
            string[,] m = {
                {"香港","HK"},{"台湾","TW"},{"日本","JP"},{"韩国","KR"},{"新加坡","SG"},{"美国","US"},
                {"美国","US"},{"德国","DE"},{"英国","GB"},{"法国","FR"},{"荷兰","NL"},{"俄罗斯","RU"},
                {"加拿大","CA"},{"澳大利亚","AU"},{"澳洲","AU"},{"印度","IN"},{"土耳其","TR"},{"巴西","BR"},
                {"越南","VN"},{"泰国","TH"},{"马来西亚","MY"},{"印尼","ID"},{"菲律宾","PH"},{"阿根廷","AR"},
                {"意大利","IT"},{"西班牙","ES"},{"波兰","PL"},{"瑞典","SE"},{"瑞士","CH"},{"芬兰","FI"},
                {"挪威","NO"},{"丹麦","DK"},{"爱尔兰","IE"},{"奥地利","AT"},{"罗马尼亚","RO"},{"乌克兰","UA"}
            };
            for (int i = 0; i < m.GetLength(0); i++)
                if (name.IndexOf(m[i, 0]) >= 0) return m[i, 1];
            for (int i = 0; i < m.GetLength(0); i++)
            {
                string cc = m[i, 1];
                if (s.IndexOf(cc) >= 0 && (s.IndexOf(cc + "-") >= 0 || s.IndexOf(cc + "_") >= 0
                    || s.IndexOf("| " + cc) >= 0 || s.IndexOf(" " + cc + " ") >= 0)) return cc;
            }
            return "";
        }

        static string Flag(string cc)
        {
            if (string.IsNullOrEmpty(cc) || cc.Length != 2) return "🏳️";
            int a = 0x1F1E6 + (cc[0] - 'A');
            int b = 0x1F1E6 + (cc[1] - 'A');
            return char.ConvertFromUtf32(a) + char.ConvertFromUtf32(b);
        }

        // ---------------- 忽略节点（右键）与网页可用性排序 ----------------
        // 有些节点测速能跑很高，但网页根本打不开（CDN 大文件能下去、普通站点被墙/证书错/上游半通）。
        // 自动选择只认速度就会挑到这种，所以：① 自动给出「网页打不开」标记，② 允许右键手动忽略，
        // 两者都不再参与自动选择，排序时也沉到列表底部。
        readonly HashSet<string> ignoredKeys = new HashSet<string>();

        static string KeyOf(Node n) { return n.Type + "|" + n.Server + "|" + n.Port; }

        string IgnoreFile() { return Path.Combine(Core.DataDir, "ignored.txt"); }

        void LoadIgnoreSet()
        {
            try
            {
                ignoredKeys.Clear();
                string p = IgnoreFile();
                if (!File.Exists(p)) return;
                foreach (string s in File.ReadAllLines(p))
                {
                    string t = s.Trim();
                    if (t.Length > 0 && !t.StartsWith("#")) ignoredKeys.Add(t);
                }
                Core.Log("载入忽略节点 " + ignoredKeys.Count + " 个");
            }
            catch (Exception ex) { Core.Log("载入忽略列表失败: " + ex.Message); }
        }

        void SaveIgnoreSet()
        {
            try
            {
                List<string> all = new List<string>(ignoredKeys);
                all.Sort();
                File.WriteAllLines(IgnoreFile(), all.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception ex) { Core.Log("写入忽略列表失败: " + ex.Message); }
        }

        // 排序权重：能上网的在前，被忽略/上不了网的沉底（0 正常 · 1 已忽略 · 2 网页打不开 · 3 既忽略又打不开）
        int RankOf(Node n)
        {
            bool ign = ignoredKeys.Contains(KeyOf(n));
            if (n.WebOK == 0) return ign ? 3 : 2;
            return ign ? 1 : 0;
        }

        void ShowNodeMenu()
        {
            NodeList.Row row = nodeList.SelectedRow;
            if (row == null || row.Auto) return;
            Node nd = null;
            foreach (Node n in nodes)
                if (n.Type == row.Type && n.Server == row.Server && n.Port == row.Port) { nd = n; break; }
            if (nd == null) return;

            string key = KeyOf(nd);
            bool ign = ignoredKeys.Contains(key);
            Node target = nd;
            MenuPopup m = new MenuPopup();
            m.Add(ign ? "取消忽略" : "忽略这个节点",
                  ign ? "恢复参与自动选择" : "不参与自动选择",
                  ign ? Ui.Sub2 : Ui.Orange, false,
                  delegate
                  {
                      if (ignoredKeys.Contains(key)) ignoredKeys.Remove(key);
                      else ignoredKeys.Add(key);
                      SaveIgnoreSet();
                      FillList();
                      if (AutoSwitchOn) ApplyAutoSelect();
                      ShowToast(ignoredKeys.Contains(key) ? "已忽略 " + Ui.Clean(target.Name) : "已恢复 " + Ui.Clean(target.Name), Ui.Accent);
                  });
            m.Add("重新测速", "单测速度+网页", Ui.Accent, false,
                  delegate { TestOneNode(target); });
            m.Sep();
            m.Add("复制节点名称", null, Color.Empty, false,
                  delegate
                  {
                      try { Clipboard.SetText(target.Name); ShowToast("已复制 " + Ui.Clean(target.Name), Ui.Accent); }
                      catch { }
                  });
            m.Add("删除这个节点", null, Color.Empty, true,
                  delegate
                  {
                      nodes.Remove(target);
                      ignoredKeys.Remove(key);
                      SaveIgnoreSet();
                      SaveAliveFile();
                      FillList();
                      ShowToast("已删除 " + Ui.Clean(target.Name), Ui.Sub);
                  });
            m.ShowAt(Cursor.Position);
        }

        // 右键「重新测一次」：单独起一个内核只放这个节点，测速 + 网页连通性，结果直接写回列表
        void TestOneNode(Node nd)
        {
            if (busy || fetching) { ShowToast("正在获取/测速中，稍后再试", Ui.Orange); return; }
            Thread th = new Thread(new ThreadStart(delegate
            {
                try
                {
                    List<Node> one = new List<Node>(); one.Add(nd);
                    int pp = Core.FreePort(); int cc = Core.FreePort();
                    string cfg = Core.BuildConfig(one, "SEL", NamesOf(one), pp, cc, false);
                    string f = Path.Combine(Core.DataDir, "retest_one.yaml");
                    File.WriteAllText(f, cfg, new UTF8Encoding(false));
                    if (!Core.StartKernelExtra(f, cc, Core.ExtraWorkDir(41)) || !Core.WaitKernel(cc, 20000))
                    {
                        Safe(delegate { ShowToast("内核启动失败，测不了这个节点", Ui.Red); });
                        return;
                    }
                    string err;
                    double sp = Core.MeasureSpeedMulti(pp, 2, 6 * 1024 * 1024, 6500, out err);
                    int wok = Core.MeasureWeb(pp, 3000);
                    Safe(delegate
                    {
                        if (sp > 0) nd.SpeedKB = sp;
                        nd.WebOK = wok > 0 ? wok : 0;
                        if (wok > 0) nd.Alive = true;
                        if (sp > 0 || wok > 0) retestFail.Remove(nd.Name);
                        FillList();
                        string txt = Math.Round(sp) + " KB/s · " + (wok > 0 ? "网页正常" : "网页打不开");
                        ShowToast(Ui.Clean(nd.Name) + " · " + txt, wok > 0 ? Ui.Accent : Ui.Red);
                        Status("重测 " + Ui.Clean(nd.Name) + "：" + txt, wok > 0 ? TXT : WARN);
                        Core.Log("手动重测 " + Ui.Clean(nd.Name) + "：" + txt);
                    });
                }
                catch (Exception ex) { Core.Log("重测节点失败: " + ex.Message); }
                finally { try { Core.StopExtraKernels(); } catch { } }
            }));
            th.IsBackground = true;
            th.Start();
        }

        // 获取完之后，把最快的 5 个节点在后台再验一次「真实网站打不打得开」。
        // 只看测速会挑到「跑分很高、YouTube/推特打不开」的节点，这种直接放弃：
        // 标成网页打不开、沉到列表底部，自动选择也不会再用它。
        void StartTopValidate(List<Node> src)
        {
            List<Node> top = new List<Node>();
            foreach (Node n in src)
            {
                if (top.Count >= 5) break;
                if (ignoredKeys.Contains(KeyOf(n))) continue;
                if (n.WebOK == 0) continue;
                top.Add(n);
            }
            if (top.Count == 0) return;
            Thread th = new Thread(new ThreadStart(delegate
            {
                try
                {
                    Safe(delegate { Status("正在校验前 " + top.Count + " 名能否打开 YouTube / 推特…", TXT); });
                    int pp = Core.FreePort(); int cc = Core.FreePort();
                    string cfg = Core.BuildConfig(top, "SEL", NamesOf(top), pp, cc, false);
                    string f = Path.Combine(Core.DataDir, "topcheck.yaml");
                    File.WriteAllText(f, cfg, new UTF8Encoding(false));
                    if (!Core.StartKernelExtra(f, cc, Core.ExtraWorkDir(42)) || !Core.WaitKernel(cc, 20000))
                    {
                        Core.Log("前 5 名实效校验：内核起不来，本次跳过");
                        return;
                    }
                    int dropped = 0;
                    List<string> deadNames = new List<string>();
                    for (int i = 0; i < top.Count; i++)
                    {
                        if (fetchCancel) break;
                        Node n = top[i];
                        if (!Core.SwitchNode(cc, "SEL", n.Name, "np")) continue;
                        int ok = Core.MeasureRealSites(pp, 15000);
                        Core.Log("  实效校验 " + Ui.Clean(n.Name) + "：" + ok + "/4 个知名网站可打开");
                        if (ok <= 1)
                        {
                            n.WebOK = 0;
                            dropped++;
                            deadNames.Add(Ui.Clean(n.Name));
                        }
                        else if (n.WebOK <= 0) n.WebOK = ok;
                        Safe(delegate { FillList(); });
                    }
                    if (dropped > 0)
                    {
                        // 判死的沉底，列表和订阅都跟着变
                        Safe(delegate
                        {
                            nodes.Sort(delegate(Node a, Node b)
                            {
                                int ra = RankOf(a), rb = RankOf(b);
                                if (ra != rb) return ra.CompareTo(rb);
                                return b.SpeedKB.CompareTo(a.SpeedKB);
                            });
                            FillList();
                            SaveAliveFile();
                            ShowToast("已放弃 " + dropped + " 个「打不开外网」的节点", Ui.Orange);
                        });
                        Core.Log("实效校验放弃 " + dropped + " 个节点：" + string.Join("、", deadNames.ToArray()));
                        bool curDead = false;
                        foreach (Node n in nodes) if (n.Name == currentNode && n.WebOK == 0) curDead = true;
                        if (AutoSwitchOn && curDead) Safe(delegate { ApplyAutoSelect(); });
                    }
                    else Core.Log("实效校验通过：前 " + top.Count + " 名都能打开国外网站");
                    Safe(delegate
                    {
                        RefreshSub();
                        Status("实效校验完成" + (dropped > 0 ? "，放弃 " + dropped + " 个打不开外网的节点" : "，前 " + top.Count + " 名均可访问外网"), dropped > 0 ? WARN : OK);
                    });
                }
                catch (Exception ex) { Core.Log("实效校验出错: " + ex.Message); }
                finally { try { Core.StopExtraKernels(); } catch { } }
            }));
            th.IsBackground = true;
            th.Start();
        }

        void FillList()
        {

            Safe(delegate
            {
                SyncPreferBox();   // 列表一刷新就把「优先连接地区」的显示对齐，别显示成不限
                List<Node> sorted = SortedNodes();
                List<NodeList.Row> rows = new List<NodeList.Row>();
                NodeList.Row autoRow = new NodeList.Row();
                autoRow.Auto = true;
                autoRow.Name = "自动选择";
                autoRow.Region = "跟随最快节点";
                autoRow.Current = autoFollow;
                rows.Add(autoRow);
                int dsum = 0, dcnt = 0;
                foreach (Node n in sorted)
                {
                    NodeList.Row r = new NodeList.Row();
                    r.Name = n.Name;
                    r.Type = n.Type;
                    r.Server = n.Server;
                    r.Port = n.Port;
                    r.Speed = n.SpeedKB;
                    r.Delay = n.Delay;
                    r.Region = CnName(CountryOf(n));
                    r.City = CityOf(n);
                    r.Current = (n.Name == currentNode);
                    r.Ignored = ignoredKeys.Contains(KeyOf(n));
                    r.WebOK = n.WebOK;
                    if (retestLive.Contains(n.Name)) r.State = 1;
                    else if (retestFail.Contains(n.Name)) r.State = 2;
                    rows.Add(r);
                    if (n.Delay > 0) { dsum += n.Delay; dcnt++; }
                }
                nodeList.SetRows(rows, !quietList);

                int avg = dcnt > 0 ? dsum / dcnt : 0;
                int alive = AliveCount();
                string zone = countrySel == "全部" ? ("全部地区 · " + CountryList().Count + " 国") : (CnName(countrySel) + " · 已选最快");
                string preferCc = set == null || set.PreferCountry == null ? "" : set.PreferCountry;
                // 标题只放「范围 + 节点数」，长度可控、不会被省略成「…」；
                // 可用数 / 优先地区 / 平均延迟 / 双击提示这些状态统一放第二行小字。
                lbListCount.Text = zone + " · " + rows.Count + " 节点";
                string hint = "";
                if (alive < rows.Count) hint = "可用 " + alive;
                if (countrySel == "全部" && preferCc.Length > 0) hint += (hint.Length > 0 ? " · " : "") + "优先 " + CnName(preferCc);
                if (avg > 0) hint += (hint.Length > 0 ? " · " : "") + "平均 " + avg + " ms";
                if (rows.Count > 1) hint += (hint.Length > 0 ? " · " : "") + "双击节点切换";
                lbListHint.Text = hint;
                btnSortSpeed.Style = sortMode == 0 ? PillButton.Kind.Tinted : PillButton.Kind.Plain;
                btnSortDelay.Style = sortMode == 1 ? PillButton.Kind.Tinted : PillButton.Kind.Plain;
                btnSortSpeed.Invalidate(); btnSortDelay.Invalidate();
                lbS3Val.Text = alive.ToString();
                UpdateFetchStat();

                if (invList != null)
                {
                    List<NodeList.Row> rows2 = new List<NodeList.Row>();
                    foreach (NodeList.Row r0 in rows)
                    {
                        NodeList.Row c = new NodeList.Row();
                        c.Name = r0.Name; c.Type = r0.Type; c.Server = r0.Server; c.Port = r0.Port;
                        c.Speed = r0.Speed; c.Delay = r0.Delay; c.Current = r0.Current;
                        c.Region = r0.Region;
                        c.City = r0.City;
                        c.Auto = r0.Auto;
                        c.Ignored = r0.Ignored;
                        c.WebOK = r0.WebOK;
                        rows2.Add(c);
                    }
                    invList.SetRows(rows2, false);
                    if (invOpen)
                    {
                        lbInvTitle.Text = "节点清单  " + rows.Count;
                        btnInvSpeed.Style = sortMode == 0 ? PillButton.Kind.Tinted : PillButton.Kind.Plain;
                        btnInvDelay.Style = sortMode == 1 ? PillButton.Kind.Tinted : PillButton.Kind.Plain;
                        btnInvSpeed.Invalidate(); btnInvDelay.Invalidate();
                        LayoutInventory();
                    }
                }
                try { BeginInvoke((MethodInvoker)delegate { FillCountries(); }); } catch { }
            });
        }

        int AliveCount()
        {
            int c = 0;
            foreach (Node n in nodes) if (n.Delay > 0 || n.SpeedKB > 0) c++;
            return c;
        }

        // 获取过程中：不再把「刚测完的少数节点」直接顶到列表上。
        // 用户要求获取期间不清空现有可用节点，等全部筛完再一次性整体替换，
        // 否则列表会从 90 多个突然缩成几个，看着像被清空了。
        void LivePushSpeed(List<Node> src)
        {
        }

        // 测速过程中刷新列表（不做入场动画，避免闪烁）
        void RefreshListLive()
        {
            quietList = true;
            try { FillList(); }
            finally { quietList = false; }
        }

        void SaveAliveFile()        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("节点,协议,服务器,端口,实测速度KBps,延迟ms");
                foreach (Node n in nodes)
                    sb.AppendLine(n.Name + "," + n.Type + "," + n.Server + "," + n.Port + "," + Math.Round(n.SpeedKB) + "," + n.Delay);
                File.WriteAllText(Path.Combine(Core.DataDir, "nodes.csv"), sb.ToString(), new UTF8Encoding(true));

                List<string> members = NamesOf(nodes);
                string cfg = Core.BuildConfig(nodes, GROUP, members, port, ctrlPort, Core.HasGeo(), CurRoute());
                File.WriteAllText(Path.Combine(Core.DataDir, "clash.yaml"), cfg, new UTF8Encoding(false));
                Core.SaveNodes(Path.Combine(Core.DataDir, "saved-nodes.txt"), nodes);
            }
            catch (Exception ex) { Core.Log("写入文件失败: " + ex.Message); }
        }

        void OpenListFile()
        {
            try
            {
                string p = Path.Combine(Core.DataDir, "nodes.csv");
                if (File.Exists(p)) System.Diagnostics.Process.Start(p);
                else AlertBox.Show(this, "还没有节点清单，先点「获取」页的「获取免费节点」，拉一次节点清单。", "节点清单为空");
            }
            catch (Exception ex) { AlertBox.Show(this, ex.Message, "打开失败", AlertBox.Kind.Warn); }
        }

        // ---------------- 启动 / 停止代理 ----------------
        // ---------------- 启动 / 停止代理 ----------------
        static bool PortFree(int p)
        {
            if (p < 1 || p > 65535) return false;
            System.Net.Sockets.TcpListener l = null;
            try
            {
                l = new System.Net.Sockets.TcpListener(IPAddress.Any, p);
                l.Start();
                return true;
            }
            catch { return false; }
            finally { if (l != null) { try { l.Stop(); } catch { } } }
        }

        /// <summary>端口被占用时上下各找 40 个，挑第一个空闲的；找不到就原样返回（后面自然报错）。</summary>
        public static int EnsurePortFree(int p)
        {
            if (PortFree(p)) return p;
            for (int i = 1; i <= 40; i++)
            {
                int up = p + i;
                if (up <= 65535 && PortFree(up)) return up;
                int dn = p - i;
                if (dn >= 1024 && PortFree(dn)) return dn;
            }
            return p;
        }

        /// <summary>自动切换是会员功能：免费版即使存档里是「开」也不生效</summary>
        bool AutoSwitchOn { get { return autoSwitch && (Vip.IsVip || !Vip.EnforceFreeLimits); } }

        void StartProxy()
        {
            if (kernelUp) { ShowToast("代理已在运行", Ui.Accent); return; }

            // 免费版今天的累计时长已经用完了：先说明额度规则，不启动代理
            if (Vip.EnforceFreeLimits && !Vip.IsVip && Vip.ProxyLeftMs <= 0)
            {
                OfferMember("今日免费额度已用完",
                    "代理时长今天累计 30 分钟、节点获取 2 次，明天 00:00 自动恢复。\n暂停再启动不会重置额度。");
                return;
            }

            // 后台正在自动更新节点时，优先满足「马上要用」：先取消更新，再用现有节点启动
            if (fetching)
            {
                fetchCancel = true;
                if (!cancelPending)
                {
                    cancelPending = true;
                    Status("正在停止后台更新，用现有节点启动代理…", WARN);
                    Thread w = new Thread(delegate()
                    {
                        for (int i = 0; i < 120 && fetching; i++) Thread.Sleep(200);
                        Safe(delegate { cancelPending = false; StartProxy(); });
                    });
                    w.IsBackground = true;
                    w.Start();
                }
                return;
            }

            if (nodes.Count == 0) { ShowToast("请先点「获取免费节点」，拿到可用节点再启动", Ui.Orange); return; }
            int p;
            if (!int.TryParse(txtPort.Text.Trim(), out p) || p < 1 || p > 65535) { ShowToast("端口不合法", Ui.Orange); return; }
            // 端口被别的程序占着（迅雷、其它代理客户端很常见）原先会静默启动失败，这里自动换一个空闲端口
            int freePort = EnsurePortFree(p);
            if (freePort != p)
            {
                Core.Log("端口 " + p + " 已被占用，自动改用 " + freePort);
                p = freePort;
                set.Port = p;
                SaveSet();
                if (txtPort != null) txtPort.Text = p.ToString();
                if (txtPortSet != null) txtPortSet.Text = p.ToString();
                ShowToast("端口 " + set.Port + " 被占用，已自动改用 " + freePort, Ui.Accent);
            }
            // 抓取节点时也允许开代理：测速用的是附加内核，和代理内核互不影响
            if (proxyStarting) { ShowToast("正在启动代理，请稍候", Ui.Orange); return; }
            proxyStarting = true;
            port = p;
            if (btnStart != null) btnStart.Enabled = false;
            UpdatePower();
            Status("正在启动代理…", TXT);
            Thread t = new Thread(new ThreadStart(StartProxyWorker));
            t.IsBackground = true;
            t.Start();
        }

        void StartProxyWorker()
        {
            try
            {
                ctrlPort = Core.FreePort();
                Core.EnsureGeo();
                bool geo = Core.HasGeo();
                SaveAliveFile();
                string cfgPath = Path.Combine(Core.DataDir, "clash.yaml");
                Core.Log("启动内核，端口 " + port + "，节点 " + nodes.Count + " 个");
                string emsg;
                if (!Core.ValidateConfig(cfgPath, out emsg))
                {
                    Core.Log("生产配置体检不通过: " + emsg);
                    List<Node> good = Core.FilterValidNodes(nodes, GROUP);
                    Core.Log("剔除坏节点后剩余 " + good.Count + " 个");
                    if (good.Count == 0)
                    {
                        Safe(delegate { ShowToast("现有节点都不可用，请重新拉取", Ui.Red); Status("启动失败：节点都不可用", WARN); });
                        return;
                    }
                    nodes = good;
                    SaveAliveFile();
                    if (!Core.ValidateConfig(cfgPath, out emsg)) Core.Log("再次体检仍异常: " + emsg);
                }
                if (!Core.StartKernel(cfgPath, ctrlPort))
                {
                    Safe(delegate { Status("启动失败：内核没能起来，详见日志", WARN); ShowToast("内核启动失败", Ui.Red); });
                    return;
                }
                if (!Core.WaitKernel(ctrlPort, 15000))
                {
                    Core.Log("内核未就绪");
                    Core.StopMainKernel();
                    Safe(delegate { Status("启动失败：内核没有就绪", WARN); ShowToast("内核没有就绪，详见日志", Ui.Red); });
                    return;
                }

                string best = nodes[0].Name;
                string prefer = set.PreferCountry == null ? "" : set.PreferCountry;
                if (preferredNode.Length > 0)
                {
                    foreach (Node pn in nodes) if (pn.Name == preferredNode) { best = pn.Name; break; }
                }
                else
                {
                    // 没指定节点时按「优先连接地区」挑：该地区没节点才退回原来的第一个
                    Node pbest = BestIn(prefer);
                    if (pbest != null) best = pbest.Name;
                }
                Core.SwitchNode(ctrlPort, GROUP, best, "np");
                currentNode = best;
                kernelUp = true;
                connectAt = DateTime.Now;
                Vip.NoteProxyStart();
                hist.Clear();

                Node bestNode = null;
                foreach (Node n in nodes) if (n.Name == best) { bestNode = n; break; }

                Safe(delegate
                {
                    if (btnStart != null) btnStart.Enabled = false;
                    if (btnStop != null) btnStop.Enabled = true;
                    UpdatePower();
                    FillList();
                    // 免费版：代理起来就明确说清楚「今天还剩多久、今天还能获取几次」，到点是真会断的
                    if (!Vip.IsVip && Vip.EnforceFreeLimits)
                    {
                        long lf = Vip.ProxyLeftMs;
                        ShowToast("免费版 · 今日剩 " + (lf / 60000).ToString("00") + ":" + ((lf / 1000) % 60).ToString("00")
                                  + " · 今日还可获取 " + Vip.FetchLeft + " 次", Ui.Orange);
                    }
                });
                Updater.LocalProxyPort = port;   // 更新下载优先走自己的代理，别再裸连 GitHub
                // 点「启用代理」就是要能上网：设置里「接管 Windows 系统代理」若以前被关过、而顶栏开关还开着，
                // 就以顶栏为准同步打开。否则内核起来了、界面显示已连接，浏览器却还在直连（表现就是 YouTube 打不开）
                if (swSys.Checked && !set.TakeSystemProxy)
                {
                    set.TakeSystemProxy = true;
                    SaveSet();
                    Core.Log("启用代理：已同步开启「接管 Windows 系统代理」");
                }
                bool sysTaken = swSys.Checked && set.TakeSystemProxy;
                SetHeroNode(best, true, "127.0.0.1:" + port + (sysTaken ? " · 系统代理已开启" : " · 仅本机代理"));
                SetDelay(bestNode != null ? bestNode.Delay : 0);
                if (sysTaken && !TakeSystemProxyNow())
                {
                    // 本地端口没在听就别把系统代理指过去，否则整机直接断网（比"打不开 YouTube"更糟）
                    sysTaken = false;
                    SetHeroNode(best, true, "127.0.0.1:" + port + " · 仅本机代理");
                }
                if (sysTaken)
                {
                    // 自愈：上一条实例的守护进程可能刚好在还原系统代理，3 秒内再核一次，被改回直连就重新接管
                    Thread tHeal = new Thread(delegate()
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            Thread.Sleep(1500);
                            string srvHeal;
                            if (!Core.SystemProxyPointsToLocal(out srvHeal) && kernelUp)
                            {
                                Core.SetSystemProxy(true, "127.0.0.1:" + port);
                                Core.Log("系统代理被外部还原，已自动重新接管");
                            }
                        }
                    });
                    tHeal.IsBackground = true;
                    tHeal.Start();
                    // 系统代理一开就上守护进程：主程序被强杀/崩溃时由它把代理还原，避免整机断网
                    Core.SpawnProxyGuard(System.Diagnostics.Process.GetCurrentProcess().Id, port);
                }
                Status(sysTaken ? ("代理已启动 · " + best) : ("代理已启动 · " + best + " · 仅本机代理，浏览器未走代理"), sysTaken ? OK : WARN);
                Core.Log("代理已启动: " + best + (sysTaken ? " · 系统代理已接管" : " · 未接管系统代理（仅本机端口）"));

                monitorRun = true;
                monitor = new Thread(new ThreadStart(MonitorLoop));
                monitor.IsBackground = true;
                monitor.Start();

                speedRun = false;
                StartSpeedLoop();
            }
            catch (Exception ex)
            {
                Core.Log("启动异常: " + ex);
                Safe(delegate { Status("启动出错: " + ex.Message, WARN); });
            }
            finally
            {
                proxyStarting = false;
                UpdatePower();
            }
        }

        // 接管系统代理前先确认本地端口真的在听：内核没起来就把系统代理指过去＝整机断网
        bool TakeSystemProxyNow()
        {
            if (!Core.PortListening(port))
            {
                Core.Log("系统代理未接管：本地端口 " + port + " 没有监听，先不写注册表");
                return false;
            }
            Core.SetSystemProxy(true, "127.0.0.1:" + port);
            return true;
        }

        // 巡检：安全软件 / 别的代理客户端退出时会把系统代理改回直连，程序只核 3 秒就再也不管了，
        // 界面一直写「系统代理已开启」实际却在直连——这就是「看着已连接，YouTube 打不开」的另一种成因
        DateTime lastSysCheck = DateTime.MinValue;
        void SysProxyWatchdog()
        {
            if (!kernelUp || !swSys.Checked || !set.TakeSystemProxy) return;
            if ((DateTime.Now - lastSysCheck).TotalMilliseconds < 5000) return;
            lastSysCheck = DateTime.Now;
            string srv;
            if (Core.SystemProxyPointsToLocal(out srv)) return;
            if (!Core.PortListening(port)) return;
            Core.SetSystemProxy(true, "127.0.0.1:" + port);
            Core.Log("巡检：系统代理被外部改回直连，已重新接管 → 127.0.0.1:" + port);
        }

        void StopProxy(bool notify)
        {
            monitorRun = false;
            speedRun = false;
            if (!kernelUp) { try { Core.StopMainKernel(); } catch { } if (floatForm != null && floatForm.Visible) floatForm.SetSpeed(0); return; }

            // 界面立刻回到未连接状态，内核在后台收尾，点击零等待
            bool wasSys = swSys.Checked;
            kernelUp = false;
            Vip.NoteProxyStop();
            Updater.LocalProxyPort = 0;      // 代理停了，更新下载就别再往死端口上撞
            connectAt = DateTime.MinValue;
            currentNode = "";
            SetHeroNode("未启动代理", false, "");
            SetHeroSpeed("0", Ui.Sub);
            SetDelay(0);
            if (floatForm != null && floatForm.Visible) floatForm.SetSpeed(0);
            Safe(delegate { if (btnStart != null) btnStart.Enabled = true; UpdatePower(); FillList(); });
            Status("已停止", SUB);

            // 不管之前勾没勾，只要系统代理还指着本机就还原，避免"停了代理就上不了网"
            try { Core.RestoreSystemProxy(); } catch { }
            try { Core.StopProxyGuard(); } catch { }
            Thread t = new Thread(delegate()
            {
                try { Core.StopMainKernel(); } catch { }
                Core.Log("代理已停止");
            });
            t.IsBackground = true;
            t.Start();
            if (notify) FillList();
        }

        // ---------------- 监控 + 智能切换 ----------------
        // 内核看门狗：进程被杀/崩溃后自动拉起来，避免"界面显示已连接但流量全黑洞"
        bool ReviveKernel()
        {
            Core.Log("看门狗：检测到内核进程已退出，开始自动恢复");
            Safe(delegate { Status("内核异常退出，正在自动恢复…", WARN); });
            string cfgPath = Path.Combine(Core.DataDir, "clash.yaml");
            if (!File.Exists(cfgPath)) { Core.Log("看门狗：找不到配置文件，放弃恢复"); return false; }
            string target = currentNode;
            if (target.Length == 0 && nodes.Count > 0) target = nodes[0].Name;
            if (Core.RestartKernel(cfgPath, ctrlPort, GROUP, target))
            {
                currentNode = target;
                if (swSys.Checked && set.TakeSystemProxy && TakeSystemProxyNow())
                {
                    // 系统代理一开就上守护进程：主程序被强杀/崩溃时由它把代理还原，避免整机断网
                    Core.SpawnProxyGuard(System.Diagnostics.Process.GetCurrentProcess().Id, port);
                }
                hist.Clear();
                Node tn = null;
                foreach (Node n in nodes) if (n.Name == currentNode) { tn = n; break; }
                SetHeroNode(currentNode.Length > 0 ? currentNode : "已连接", true, "127.0.0.1:" + port + " · 内核已自动恢复");
                SetDelay(tn != null ? tn.Delay : 0);
                Core.Log("看门狗：内核已恢复，当前节点 " + currentNode);
                ShowToast("内核异常退出，已自动恢复", Ui.Green);
                return true;
            }
            Core.Log("看门狗：连续重试后仍未恢复，停止代理");
            return false;
        }

        // 自动切换判定：不再只看一个测速接口的一次结果，避免把「正在流畅看视频」误判成卡顿
        //   1) 用户真实流量已经够快（≥ 切换阈值）→ 判定节点没问题，跳过探测、判定清零，绝不抢带宽；
        //   2) 需要探测时只用 260KB 小样本，别把正在看的视频挤卡；
        //   3) 探测为 0 时再用三个 generate_204 复核：能出网只是没吞吐，算「慢」不算「死」；
        //   4) 连续 N 次「真的慢」才换，换完冷却 3 分钟，期间不再动；
        //   5) 10 分钟内连换 3 次仍没起色 → 判定本地网络拥塞，暂停自动切换 10 分钟。
        // ---- 自动调节：参数按现有节点的实测数据来算，不写死 ----
        double autoBestKB = 0, autoCurKB = 0;
        DateTime autoTuneAt = DateTime.MinValue;

        void AutoTuneFromData(bool force)
        {
            if (!set.AutoTune) return;
            if (!force && (DateTime.Now - autoTuneAt).TotalSeconds < 25) return;
            autoTuneAt = DateTime.Now;

            double best = 0, cur = 0;
            List<int> delays = new List<int>();
            foreach (Node n in nodes)
            {
                if (n.SpeedKB > best) best = n.SpeedKB;
                if (n.Name == currentNode) cur = n.SpeedKB;
                if (n.Delay > 0) delays.Add(n.Delay);
            }
            if (cur <= 0) cur = Math.Max(lastProbeKB, lastLiveSpeed);
            autoBestKB = best; autoCurKB = cur;

            // 阈值：只能掉到最快节点的三成才算「偏慢」，但不低于入选门槛、也不低于 80 KB/s
            double refBest = Math.Max(best, Math.Max(cur, set.MinSpeed));
            int below = (int)Math.Round(refBest * 0.30);
            if (below < set.MinSpeed) below = set.MinSpeed;
            if (below < 80) below = 80;
            if (below > 900) below = 900;

            // 探测间隔：贴着阈值就盯紧点，离得远就放宽，小水管本身别太频繁
            int sec = 15;
            if (cur <= 0) sec = 12;
            else if (cur < below * 1.4) sec = 8;
            if (below <= 150 && sec < 12) sec = 12;
            if (sec < 5) sec = 5;
            if (sec > 30) sec = 30;

            // 连续次数：和最快的差距一大，才值得为一次抖动就换
            int strikes = 2;
            if (cur > 0 && refBest / Math.Max(cur, 1) < 1.8) strikes = 3;

            // 握手上限：按现有节点的延迟中位数放大 2.5 倍，节点太少就不设限，免得把好节点也筛没
            int maxDelay = 0;
            if (delays.Count >= 8)
            {
                delays.Sort();
                int med = delays[delays.Count / 2];
                maxDelay = (int)Math.Round(med * 2.5);
                if (maxDelay < 300) maxDelay = 300;
                if (maxDelay > 1500) maxDelay = 1500;
            }

            bool changed = below != set.SwitchBelow || sec != set.CheckSec
                           || strikes != set.SwitchStrikes || maxDelay != set.MaxDelay;
            set.SwitchBelow = below;
            set.CheckSec = sec;
            set.SwitchStrikes = strikes;
            set.MaxDelay = maxDelay;
            if (changed)
                Core.Log("自动调参：当前 " + Math.Round(cur) + " / 最快 " + Math.Round(best) + " KB/s → 阈值 " + below
                         + " KB/s 间隔 " + sec + "s 连续 " + strikes + " 次 握手 " + (maxDelay <= 0 ? "不限" : maxDelay + "ms"));
        }

        void MonitorLoop()
        {
            int fails = 0;
            int slowHits = 0;
            List<DateTime> switchLog = new List<DateTime>();
            while (monitorRun && kernelUp)
            {
                // 免费版今日累计时长到点：真的断开，不是只弹个提示（计时写进加密存档，改界面改不动）
                if (Vip.FreeProxyExpired())
                {
                    monitorRun = false;
                    Safe(delegate
                    {
                        ShowToast("免费版今日 30 分钟已用完，代理已断开", Ui.Orange);
                        AppendLog("免费版今日累计 " + Vip.FreeProxyMinutes + " 分钟已用完，代理已自动断开；明天 00:00 恢复，开通会员可无限时长");
                    });
                    Safe(delegate { StopProxy(false); });
                    Safe(delegate { OfferMember("今日免费额度已用完",
                        "代理时长今天累计 30 分钟、节点获取 2 次，明天 00:00 自动恢复。"); });
                    return;
                }
                if (!Core.KernelAlive())
                {
                    if (!ReviveKernel())
                    {
                        Safe(delegate
                        {
                            Status("内核反复异常退出，代理已停止", WARN);
                            ShowToast("内核异常退出，已停止代理", Ui.Red);
                        });
                        monitorRun = false;
                        Safe(delegate { StopProxy(false); });
                        return;
                    }
                    fails = 0;
                }

                if (set.AutoTune) AutoTuneFromData(false);     // 参数跟着节点实测数据走

                double live = lastLiveSpeed;                  // 内核实时流量（不含探测），代表用户真实体验
                double sp = 0;
                int webOk = -1;
                bool userFine = live >= set.SwitchBelow;      // 用户这条线已经跑得比阈值快，没什么可救的

                if (userFine)
                {
                    sp = live;
                    fails = 0;
                    slowHits = 0;
                }
                else
                {
                    string err;
                    probingSpeed = true;
                    try
                    {
                        sp = Core.MeasureSpeed(port, 260 * 1024, 7000, out err, 0);
                        if (sp <= 0) webOk = Core.MeasureWeb(port, 2400);   // 复核：站点能不能打开
                    }
                    finally { probingSpeed = false; }
                    lastProbeKB = sp;
                    // 「慢」的判据不能只看绝对阈值：节点卡片上已知它能跑 2.5 MB/s 时，
                    // 单连接小样本探到 600 KB/s 多半是探测噪声，不该当成节点退化去换。
                    double known = 0;
                    foreach (Node nn in nodes) if (nn.Name == currentNode) { known = nn.SpeedKB; break; }
                    bool degraded = sp > 0 && known > 0 && sp < known * 0.4;
                    if (sp > 0)
                    {
                        fails = 0;
                        if (sp < set.SwitchBelow && (known <= 0 || degraded)) slowHits++;
                        else slowHits = 0;
                    }
                    else if (webOk > 0)
                    {
                        fails = 0;          // 能出网，只是没吞吐，不当死节点
                        slowHits++;
                    }
                    else
                    {
                        fails++;
                        slowHits++;
                    }
                }

                // 曲线现在由实时采样线程逐点喂，这里不再重复写，避免测速那一秒顶出一根尖刺
                lastFails = fails;
                tickCount++;
                if (tickCount % 3 == 0 && kernelUp)
                {
                    int d = Core.GetDelay(ctrlPort, GROUP, 2000);
                    if (d > 0)
                    {
                        SetDelay(d);
                        foreach (Node nn in nodes) if (nn.Name == currentNode) { nn.Delay = d; break; }
                    }
                }

                bool dead = fails >= 2;
                // 刚做过下载测速且速度不慢：以用户亲眼看到的实测为准，别再说它「偏慢」
                if (lastGoodSpeed >= set.SwitchBelow && DateTime.Now.Subtract(lastGoodSpeedAt).TotalMinutes < 10)
                {
                    slowHits = 0;
                    fails = 0;
                }
                // 最快优先：连续 N 次真的偏低才换；故障转移：只有彻底不通才换。
                bool slowNow = slowHits >= Math.Max(1, set.SwitchStrikes) && live < set.SwitchBelow;
                bool slow = set.SwitchMode == "failover" ? dead : (slowNow || dead);
                if (Environment.GetEnvironmentVariable("NP_FORCE_SLOW") == "1") slow = true;

                DateTime nowT = DateTime.Now;
                if (!dead && switchLog.Count > 0 && nowT.Subtract(switchLog[switchLog.Count - 1]).TotalSeconds < 180)
                    slow = false;                                        // 刚换过：先给新节点 3 分钟（真死不等）
                switchLog.RemoveAll(delegate(DateTime t) { return nowT.Subtract(t).TotalSeconds > 600; });
                if (AutoSwitchOn && slow && switchLog.Count >= 3 && !dead)
                {
                    Core.Log("10 分钟内已连续切换 " + switchLog.Count + " 次，判定为线路整体拥塞，暂停自动切换 10 分钟");
                    QuietHint("网络整体拥塞，已暂停自动切换 10 分钟", WARN);
                    switchLog.Clear();
                    switchLog.Add(nowT.AddSeconds(600));                  // 占位，10 分钟后再评估
                    slow = false;
                }

                if (AutoSwitchOn && slow && (dead || DateTime.Now > cooldownUntil))
                {
                    Core.Log("检测到当前节点偏慢(" + Math.Round(sp) + "KB/s，实时 " + Math.Round(live) + " KB/s，连续 " + slowHits + " 次)，尝试切换…");
                    if (TryAutoSwitch())
                    {
                        switchLog.Add(nowT);
                        slowHits = 0;
                        fails = 0;
                        cooldownUntil = nowT.AddSeconds(180);
                    }
                }
                for (int i = 0; i < set.CheckSec && monitorRun; i++) Thread.Sleep(1000);
            }
        }

        // 「节点偏慢」这类提示只作一次性气泡：不占获取页状态行，同类信息 10 分钟内只弹一次
        void QuietHint(string text, Color col)
        {
            Core.Log("[提示] " + text);
            if (DateTime.Now.Subtract(lastQuietHint).TotalSeconds < 600) return;
            lastQuietHint = DateTime.Now;
            Safe(delegate { ShowToast(text, col); });
        }

        // 挑替补：先按上次实测速度排队（不拿用户当测试机），最多验 4 个、每个只下 420KB；
        // 必须明显更快才换（≥ 阈值 1.2 倍、且 ≥ 当前 1.5 倍），否则保持原节点，恢复原设置。
        bool TryAutoSwitch()
        {
            string oldName = currentNode;
            int oldFails = lastFails;
            string want = set.PreferCountry == null ? "" : set.PreferCountry;
            double oldSp = Math.Max(0, lastProbeKB);

            List<Node> ordered = new List<Node>(nodes);
            ordered.Sort(delegate(Node a, Node b)
            {
                int ra = RankOf(a), rb = RankOf(b);
                if (ra != rb) return ra.CompareTo(rb);
                if (Math.Abs(b.SpeedKB - a.SpeedKB) > 0.5) return b.SpeedKB.CompareTo(a.SpeedKB);
                return a.Delay.CompareTo(b.Delay);
            });

            List<Node> cand = new List<Node>();
            foreach (Node n in ordered)
            {
                if (n.Name == currentNode) continue;
                if (want.Length > 0 && CountryOf(n) != want) continue;
                if (RankOf(n) >= 2) continue;                 // 打不开网页的节点不进候选
                cand.Add(n);
                if (cand.Count >= 4) break;
            }
            if (cand.Count == 0)                              // 指定地区凑不出就放开到全部
            {
                foreach (Node n in ordered)
                {
                    if (n.Name == currentNode) continue;
                    cand.Add(n);
                    if (cand.Count >= 4) break;
                }
            }
            if (cand.Count == 0)
            {
                QuietHint("没有其它候选节点，请在「设置」里调低门槛后重新拉取", WARN);
                cooldownUntil = DateTime.Now.AddSeconds(noBetterBackoff);
                noBetterBackoff = Math.Min(noBetterBackoff * 2, 600);
                return false;
            }

            double accept = Math.Max(Math.Max(set.SwitchBelow * 1.2, oldSp * 1.5), 150);
            Node best = null;
            double bestSp = 0;
            foreach (Node c in cand)
            {
                if (!monitorRun) break;
                if (!Core.SwitchNode(ctrlPort, GROUP, c.Name, "np")) { Core.Log("  候选 " + c.Name + " 切换失败，跳过"); continue; }
                string nowC = Core.NowNode(ctrlPort, GROUP, "np");
                if (nowC != null && nowC != c.Name) { Core.Log("  候选 " + c.Name + " 未生效（当前 " + nowC + "），跳过"); continue; }
                double sp = 0;
                string err;
                probingSpeed = true;
                try { sp = Core.MeasureSpeed(port, 420 * 1024, 6000, out err, 0); }
                finally { probingSpeed = false; }
                Core.Log("  候选 " + c.Name + " → " + Math.Round(sp) + " KB/s");
                if (sp > bestSp) { bestSp = sp; best = c; }
                if (bestSp >= accept && bestSp >= oldSp * 1.8) break;      // 已经明显更好，别再多测
            }

            if (best != null && bestSp >= accept)
            {
                Core.SwitchNode(ctrlPort, GROUP, best.Name, "np");
                currentNode = best.Name;
                lastProbeKB = bestSp;
                cooldownUntil = DateTime.Now.AddSeconds(180);
                noBetterBackoff = 120;
                Core.Log("已切换到 " + best.Name + "（" + Math.Round(bestSp) + " KB/s，原 " + Math.Round(oldSp) + " KB/s）");
                Safe(delegate
                {
                    Status("已自动切换到 " + currentNode + " · " + Math.Round(bestSp) + " KB/s", OK);
                });
                SetHeroNode(currentNode, true, "127.0.0.1:" + port + " · 已自动切换");
                SetHeroSpeed(Math.Round(bestSp).ToString(), Ui.Txt);
                ShowToast("已自动切换到 " + currentNode + " · " + Math.Round(bestSp) + " KB/s", Ui.Green);

                // 老节点连续不通才判定失效，直接从列表清掉
                if (set.RemoveDead && oldFails >= 2 && oldName.Length > 0 && oldName != currentNode)
                {
                    Node dead = null;
                    foreach (Node n in nodes) if (n.Name == oldName) { dead = n; break; }
                    if (dead != null && nodes.Count > 1)
                    {
                        nodes.Remove(dead);
                        Core.Log("已剔除失效节点 " + oldName);
                        ShowToast("已剔除失效节点 " + oldName, Ui.Accent);
                        Safe(delegate { SaveAliveFile(); });
                    }
                }
                FillList();
                return true;
            }

            Core.SwitchNode(ctrlPort, GROUP, currentNode, "np");
            if (bestSp > 0) Core.Log("没有明显更快的节点（最好 " + Math.Round(bestSp) + " KB/s，要求 ≥ " + Math.Round(accept) + "），保持当前节点");
            else Core.Log("候选都没有吞吐，保持当前节点");
            cooldownUntil = DateTime.Now.AddSeconds(noBetterBackoff);
            // 没有更快的替代节点就安静地继续用当前的：不弹任何「节点偏慢」提示（实际体验没受影响，提示只会误导）
            noBetterBackoff = Math.Min(noBetterBackoff * 2, 600);
            return false;
        }

        void ManualSwitch()
        {
            NodeList.Row sel = nodeList.SelectedRow;
            if (sel == null) return;
            if (sel.Auto) { ApplyAutoSelect(); return; }
            if (!kernelUp)
            {
                // 代理没开也能先选节点：记下选择，启用代理时直接用这个节点，不再自动挑最快的
                autoFollow = false;
                if (autoSwitch || (swAutoList != null && swAutoList.Checked))
                {
                    autoSwitch = false;
                    if (swAutoList != null) swAutoList.Checked = false;
                    if (swAuto != null) swAuto.Checked = false;
                    UpdateFetchStat();
                    Core.Log("已关闭自动切换（手动指定节点）");
                }
                preferredNode = sel.Name;
                currentNode = sel.Name;
                SetHeroNode(sel.Name, false, "已选中 · 点「启用代理」就用它");
                Status("已选中 " + Ui.Clean(sel.Name) + "，启用代理后使用该节点", OK);
                ShowToast("已选中 " + Ui.Clean(sel.Name) + "，点「启用代理」就会用它", Ui.Accent);
                FillList();
                Core.Log("预选节点（代理未启动）: " + Ui.Clean(sel.Name));
                return;
            }
            autoFollow = false;
            preferredNode = sel.Name;
            if (autoSwitch || (swAutoList != null && swAutoList.Checked))
            {
                autoSwitch = false;
                if (swAutoList != null) swAutoList.Checked = false;
                if (swAuto != null) swAuto.Checked = false;
                UpdateFetchStat();
                Core.Log("已关闭自动切换（手动指定节点）");
            }
            string name = sel.Name;
            if (!Core.SwitchNode(ctrlPort, GROUP, name, "np"))
            {
                Status("切换到 " + Ui.Clean(name) + " 失败", WARN);
                ShowToast("切换失败，请稍后再试", Ui.Red);
                Core.Log("手动切换失败: " + Ui.Clean(name));
                return;
            }
            string real = Core.NowNode(ctrlPort, GROUP, "np");
            if (real != null && real != name)
            {
                Core.SwitchNode(ctrlPort, GROUP, name, "np");
                real = Core.NowNode(ctrlPort, GROUP, "np");
                if (real != null && real != name)
                {
                    Status("内核未接受切换（当前 " + Ui.Clean(real) + "）", WARN);
                    ShowToast("该节点暂时无法切换，请换一个试试", Ui.Orange);
                    Core.Log("手动切换未生效: 期望 " + Ui.Clean(name) + " 实际 " + Ui.Clean(real));
                    FillList();
                    return;
                }
            }
            currentNode = name;
            // 手动切过去能成，就说明这个节点是活的：把「失效」标记撤掉
            if (retestFail.Remove(name)) Core.Log("手动切换成功，撤销 " + Ui.Clean(name) + " 的失效标记");
            foreach (Node nn in nodes) if (nn.Name == name) { SetDelay(nn.Delay); break; }
            SetHeroNode(name, true, "127.0.0.1:" + port + " · 已手动切换");
            Status("已手动切换到 " + name, OK);
            ShowToast("已切换到 " + name, Ui.Accent);
            FillList();
            Core.Log("手动切换: " + name);
        }

        // ---------------- 自动选择（跟随最快节点） ----------------
        Node AutoBestNode()
        {
            // 列表页点了某个地区就听那个；没点就按「优先连接地区」的设置来
            string want = countrySel != "全部" ? countrySel : (set.PreferCountry == null ? "" : set.PreferCountry);
            Node best = BestIn(want);
            // 该地区暂时没有可用节点：退回全局最快，不能傻等着连不上
            if (best == null && want.Length > 0) best = BestIn("");
            return best;
        }

        Node BestIn(string code)
        {
            Node best = null;
            foreach (Node n in nodes)
            {
                if (code.Length > 0 && CountryOf(n) != code) continue;
                if (ignoredKeys.Contains(KeyOf(n))) continue;      // 右键忽略的不参与自动选择
                if (best == null) { best = n; continue; }
                // 先看「网页能不能打开」：打不开的节点速度再高也不该被自动选中
                int rn = n.WebOK == 0 ? 1 : 0, rb = best.WebOK == 0 ? 1 : 0;
                if (rn != rb) { if (rn < rb) best = n; continue; }
                if (n.SpeedKB > best.SpeedKB) best = n;
                else if (n.SpeedKB == best.SpeedKB && n.Delay > 0 && (best.Delay <= 0 || n.Delay < best.Delay)) best = n;
            }
            return best;
        }

        void ApplyAutoSelect()
        {
            Node best = AutoBestNode();
            if (best == null)
            {
                ShowToast("还没有可用节点，先点「获取免费节点」", Ui.Orange);
                Status("没有可用节点，请先获取", WARN);
                return;
            }
            autoFollow = true;
            preferredNode = "";
            autoSwitch = true;
            if (swAuto != null) swAuto.Checked = true;
            if (swAutoList != null) swAutoList.Checked = true;
            if (kernelUp)
            {
                if (Core.SwitchNode(ctrlPort, GROUP, best.Name, "np"))
                {
                    currentNode = best.Name;
                    SetHeroNode(best.Name, true, "127.0.0.1:" + port + " · 自动选择");
                    SetDelay(best.Delay);
                    Status("自动选择：已切到最快的 " + best.Name, OK);
                    ShowToast("自动选择 · 已切到 " + best.Name, Ui.Accent);
                    Core.Log("自动选择: " + best.Name + "（" + Math.Round(best.SpeedKB) + " KB/s）");
                }
                else
                {
                    ShowToast("切换到 " + Ui.Clean(best.Name) + " 失败", Ui.Red);
                    Core.Log("自动选择切换失败: " + Ui.Clean(best.Name));
                }
            }
            else
            {
                currentNode = best.Name;
                SetHeroNode(best.Name, false, "已选定最快节点 · 点「启用代理」开始连接");
                SetDelay(best.Delay);
                Status("自动选择：" + best.Name + "（启用代理后保持跟随最快）", OK);
                ShowToast("自动选择 · " + best.Name, Ui.Accent);
                Core.Log("自动选择（未连接）: " + best.Name);
            }
            FillList();
        }
    }

    static class Program
    {
        // 单实例锁：进程存活期间一直持有，避免开两份互相清对方内核
        static System.Threading.Mutex InstanceMutex;

        // 通知中心里显示的应用名由 AUMID 决定。不显式注册的话，托盘气泡被系统转成
        // toast 后会显示成「NotifyIconGeneratedAumid_数字」这种内部标识，又长又没法看。
        public const string AppId = "Wudaokun.AirPort";

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, PreserveSig = false)]
        static extern void SetCurrentProcessExplicitAppUserModelID(
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string appID);

        // 注册通知中心用的应用标识：DisplayName 是通知里显示的名字，IconUri 是图标，
        // 每次启动都写一次，程序被挪到别的目录时图标路径跟着更新
        static void RegisterAppId()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    @"Software\Classes\AppUserModelId\" + AppId))
                {
                    if (k != null)
                    {
                        k.SetValue("DisplayName", "AirPort", Microsoft.Win32.RegistryValueKind.String);
                        k.SetValue("IconUri", Application.ExecutablePath, Microsoft.Win32.RegistryValueKind.String);
                        k.SetValue("IconBackgroundColor", "0xFF101A38", Microsoft.Win32.RegistryValueKind.String);
                    }
                }
            }
            catch { }
            try { SetCurrentProcessExplicitAppUserModelID(AppId); } catch { }
        }

        // --notiftest：与正式通知同一套写法弹一条气泡，用来核对通知中心显示的应用名
        static int NotifNameTest()
        {
            using (NotifyIcon ni = new NotifyIcon())
            {
                try { ni.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                ni.Text = "AirPort";
                ni.Visible = true;
                ni.ShowBalloonTip(12000, "AirPort · 通知名称自检",
                    "这条消息用来核对通知中心里显示的应用名是不是 AirPort。", ToolTipIcon.None);
                DateTime t0 = DateTime.Now;
                while (DateTime.Now.Subtract(t0).TotalSeconds < 14)
                {
                    Application.DoEvents();
                    Thread.Sleep(100);
                }
                ni.Visible = false;
            }
            return 0;
        }

        // 只为了让反序列化顺手取一个字段：设置里的界面缩放（%）
        class UiScaleProbe { public int UIScale = 100; }

        // 1 = PROCESS_SYSTEM_DPI_AWARE，让窗口按真实 DPI 绘制，不再被系统位图拉伸
        [System.Runtime.InteropServices.DllImport("shcore.dll")]
        static extern int SetProcessDpiAwareness(int value);

        [STAThread]
        static int Main(string[] args)
        {
            Core.Init(AppDomain.CurrentDomain.BaseDirectory);
            // 通知中心显示的应用名（托盘气泡、更新完成提示都靠它），要在任何窗口之前设好
            RegisterAppId();
            if (args.Length > 0 && args[0] == "--notiftest")
                return NotifNameTest();
            if (args.Length > 0 && string.Equals(args[0], "/uninstall", StringComparison.OrdinalIgnoreCase))
                return UninstallFlow();
            if (args.Length > 0 && args[0] == "--fetch")
                return FetchTest();
            if (args.Length > 0 && args[0] == "--selftest")
                return SelfTest();
            if (args.Length > 0 && args[0] == "--proxycheck")
                return ProxyCheck();
            if (args.Length > 0 && args[0] == "--subcheck")
                return SubCheck();
            if (args.Length > 0 && args[0] == "--watchdog")
                return WatchdogTest();
            if (args.Length > 1 && args[0] == "--dlcheck")
                return DownloadCheck(args[1]);
            // --updcheck [次数]：只跑「检查更新」，量一下出结果要多久（发布前自测用）
            if (args.Length > 0 && args[0] == "--updcheck")
            {
                int times = args.Length > 1 ? Math.Max(1, int.Parse(args[1])) : 2;
                for (int k = 1; k <= times; k++)
                {
                    DateTime u0 = DateTime.Now;
                    string why2;
                    string v2 = Updater.Check(out why2);
                    Core.Log("[updcheck] 第 " + k + " 次：" + (v2.Length > 0 ? "最新 v" + v2 : "失败(" + why2 + ")")
                        + "，耗时 " + Math.Round(DateTime.Now.Subtract(u0).TotalSeconds, 2) + " 秒");
                }
                return 0;
            }
            // --liveprobe [版本号]：真跑一遍检查+下载（不安装），结果写 liveprobe.txt，供发布前自测
            if (args.Length > 0 && args[0] == "--liveprobe")
                return LiveProbe(args.Length > 1 ? args[1] : "");
            if (args.Length > 0 && args[0] == "--proxyfetch")
                return ProxyDuringFetchTest();
            // --shot <png路径>：把主界面渲染成截图（发布前核验材质用，不联网、不抓节点、不动系统代理）
            if (args.Length > 1 && args[0] == "--shot")
                return ShotMode(args[1]);
            // --guard <主进程pid> <端口>：系统代理守护进程，主进程被强杀时负责还原代理
            if (args.Length > 2 && args[0] == "--guard")
            {
                int gpid = 0, gport = 0;
                int.TryParse(args[1], out gpid);
                int.TryParse(args[2], out gport);
                if (gpid > 0 && gport > 0) return Core.GuardLoop(gpid, gport);
                return 0;
            }

            // 单实例：两个 AirPort 同时跑会互相把对方的测速内核当「残留」杀掉，测速必然全失败
            if (args.Length == 0)
            {
                bool createdNew;
                InstanceMutex = new System.Threading.Mutex(true, "AirPort.SingleInstance.v1", out createdNew);
                if (!createdNew)
                {
                    // 这条路在主界面创建之前就走，缩放系数还没算，这里补一次，弹窗才和高 DPI 屏对得上
                    try { SetProcessDpiAwareness(1); } catch { }
                    Ui.InitScale();
                    AlertBox.Show(null, "AirPort 已经在运行了，到任务栏托盘里点一下图标就能打开主界面。", "AirPort 已在运行");
                    return 0;
                }
            }

            // 高 DPI：先声明系统 DPI 感知，再按真实 DPI 算出统一的界面缩放系数（K），
            // 否则 4K / 2K 屏上要么被 Windows 拉成糊的位图，要么小得看不清
            try { SetProcessDpiAwareness(1); } catch { }
            Ui.InitScale();
            // 用户手调的界面缩放：主窗口创建之前先读一遍，窗口才会按这个比例画出来
            try
            {
                string jsUi = Core.LoadSettings();
                if (!string.IsNullOrEmpty(jsUi))
                {
                    UiScaleProbe up = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<UiScaleProbe>(jsUi);
                    if (up != null) Ui.ApplyUserScale(up.UIScale);
                }
            }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 崩溃或被强杀时也必须把系统代理还原，否则整机断网（用户反馈过的现象）
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object es, System.Threading.ThreadExceptionEventArgs ee)
            {
                Core.Log("界面线程异常: " + ee.Exception);
                // 纯绘制异常（GDI+ 句柄吃紧时会以 OutOfMemoryException 的形式抛出）不该判程序死亡：
                // 界面下一帧会自己重画，这里只记日志，不弹「程序已中止」、也绝不还原用户的代理设置
                bool paintOnly = ee.Exception is OutOfMemoryException
                    && (ee.Exception.StackTrace != null && ee.Exception.StackTrace.IndexOf("System.Drawing", StringComparison.Ordinal) >= 0
                        || ee.Exception.StackTrace != null && ee.Exception.StackTrace.IndexOf(".OnPaint", StringComparison.Ordinal) >= 0);
                if (paintOnly)
                {
                    Core.Log("绘制异常已忽略（界面会自行重画）");
                    try { Ui.ResetFontCache(); } catch { }   // 顺手把字体缓存重建，缓解句柄吃紧
                    return;
                }
                try { Core.RestoreSystemProxy(); } catch { }
                MessageBox.Show("程序遇到异常已中止：\n" + ee.Exception.Message + "\n\n网络设置已自动还原，可以直接上网。", "AirPort",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object es, UnhandledExceptionEventArgs ee)
            {
                Core.Log("未处理异常: " + ee.ExceptionObject);
                try { Core.RestoreSystemProxy(); } catch { }
            };
            AppDomain.CurrentDomain.ProcessExit += delegate { try { Core.RestoreSystemProxy(); } catch { } };
            Application.ApplicationExit += delegate { try { Core.RestoreSystemProxy(); } catch { } };
            // 关机 / 注销 / 重启：进程会被系统直接结束，ProcessExit 不一定来得及跑，注册表就会留在 127.0.0.1:7896，
            // 下次开机整机没网（只能等程序自己启动才自愈）。这里提前把系统代理还原干净。
            try
            {
                Microsoft.Win32.SystemEvents.SessionEnding += delegate
                {
                    try { Core.Log("[系统] 收到关机/注销事件，先还原系统代理"); } catch { }
                    try { Core.RestoreSystemProxy(); } catch { }
                    try { Core.StopProxyGuard(); } catch { }
                    try { Core.StopMainKernel(); } catch { }
                    try { Core.LogFlush(); } catch { }
                };
            }
            catch { }

            // 上次异常退出可能把系统代理留在了死端口：启动即自愈，避免"装了就连不上网"
            try { Core.HealStaleSystemProxy(7897); } catch { }
            // 代理早关了但 ProxyServer 还写着 127.0.0.1:xxxx，360 之类的安全软件会报「浏览器代理配置异常」，
            // 这类残留本身不影响上网，顺手清干净，别让用户每次被弹窗吓一跳
            try { Core.CleanProxyLeftover(); } catch { }
            // 上次被强杀时可能留下孤儿内核，开机先收掉，免得端口被占、代理连到死的那个
            try { Core.KillStaleKernels(); } catch { }

            // 单实例：已经在托盘里运行时，再次双击 exe 直接把窗口叫出来
            // --uicheck 例外：它是无人值守的界面自检，必须能独立跑（否则会被已在运行的实例挡回去、
            // 返回 0 却不写任何日志，等于假通过）。
            bool guiCheck = args.Length > 0 && args[0] == "--uicheck";
            bool uiShot = args.Length > 0 && args[0] == "--uishot";
            bool uiText = args.Length > 0 && args[0] == "--uitextcheck";
            System.Threading.Mutex one = null;
            bool created = true;
            if (!guiCheck && !uiShot && !uiText)
            {
                one = new System.Threading.Mutex(true, "AirPort_Single_71C4", out created);
                if (!created)
                {
                    IntPtr h = FindWindow(null, "AirPort");
                    if (h != IntPtr.Zero)
                    {
                        PostMessage(h, 0x8001, IntPtr.Zero, IntPtr.Zero);
                        ShowWindow(h, 9);
                        SetForegroundWindow(h);
                    }
                    return 0;
                }

                // 双保险：同目录已有实例在跑就直接唤回并退出，避免两个实例同时抓取互相踩内核
                try
                {
                    foreach (System.Diagnostics.Process pr in System.Diagnostics.Process.GetProcessesByName("AirPort"))
                    {
                        if (pr.Id == System.Diagnostics.Process.GetCurrentProcess().Id) continue;
                        IntPtr h2 = FindWindow(null, "AirPort");
                        if (h2 != IntPtr.Zero)
                        {
                            PostMessage(h2, 0x8001, IntPtr.Zero, IntPtr.Zero);
                            ShowWindow(h2, 9);
                            SetForegroundWindow(h2);
                        }
                        return 0;
                    }
                }
                catch { }
            }

            Core.Log("==== 启动 AirPort ====");
            if (uiShot)
            {
                MainForm mf = new MainForm();
                mf.Show();
                Application.DoEvents();
                string dir = Path.Combine(Core.DataDir, "uishot");
                mf.ShotPages(dir);
                Core.Log("[uishot] 截图输出到 " + dir);
                mf.Close();
                GC.KeepAlive(one);
                return 0;
            }
            // 启动门槛放在主窗口之前单独显示：它自己是任务栏里的窗口（有图标、可最小化），
            // 不会再把主窗口禁用掉而导致任务栏里没有 AirPort 图标
            if (!Legal.EnsureBeforeMain()) return 0;

            MainForm mf0 = new MainForm();
            mf0.Shown += delegate
            {
                // 首次安装再弹一次使用说明，讲清自动获取、完全筛选和开代理，
                // 主按钮直接把用户送到获取页（已经在抓就直接看进度）
                mf0.BeginInvoke((MethodInvoker)delegate
                {
                    if (Guide.ShouldShow())
                    {
                        bool go = Guide.Show(mf0, mf0.BusyPublic);
                        if (go)
                        {
                            mf0.SetPagePublic(2);
                            if (!mf0.BusyPublic) mf0.BeginFetchPublic();
                        }
                    }
                });
            };
            Application.Run(mf0);
            GC.KeepAlive(one);
            return 0;
        }

        // ===== 卸载流程：安装包在「应用和功能」里注册的入口就是 AirPort.exe /uninstall =====
        // 这样安装时不需要把安装器自己复制成一个 unins000.exe（那正是安全软件重点盯的行为）
        static int UninstallFlow()
        {
            try { SetProcessDpiAwareness(1); } catch { }
            try { Ui.InitScale(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string data = Core.DataDir;
            bool removeData = false;

            using (Form f = new Form())
            {
                f.Text = "卸载 AirPort";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MaximizeBox = false;
                f.MinimizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.BackColor = Ui.Bg;
                f.Font = Ui.F(9.5f, false);
                f.ClientSize = new Size(Ui.Z(500), Ui.Z(312));

                Label t = new Label();
                t.AutoSize = false;
                t.Text = "卸载 AirPort";
                t.Font = Ui.F(12f, true);
                t.ForeColor = Ui.Txt;
                t.BackColor = Ui.Bg;
                t.SetBounds(Ui.Z(26), Ui.Z(22), Ui.Z(400), Ui.Z(26));
                f.Controls.Add(t);

                Label sub = new Label();
                sub.AutoSize = false;
                sub.Text = "版本 " + Updater.Version + " · 将删除下面的程序目录";
                sub.Font = Ui.F(9f, false);
                sub.ForeColor = Ui.Sub;
                sub.BackColor = Ui.Bg;
                sub.SetBounds(Ui.Z(26), Ui.Z(50), Ui.Z(440), Ui.Z(18));
                f.Controls.Add(sub);

                Label p = new Label();
                p.AutoSize = false;
                p.Text = dir;
                p.Font = Ui.F(9f, false);
                p.ForeColor = Ui.Txt;
                p.BackColor = Ui.Bg;
                p.SetBounds(Ui.Z(26), Ui.Z(72), Ui.Z(448), Ui.Z(20));
                f.Controls.Add(p);

                CheckBox ck = new CheckBox();
                ck.Text = "同时删除设置、节点与日志数据";
                ck.Font = Ui.F(9.5f, false);
                ck.ForeColor = Ui.Txt;
                ck.BackColor = Ui.Bg;
                ck.FlatStyle = FlatStyle.Flat;
                ck.SetBounds(Ui.Z(26), Ui.Z(110), Ui.Z(430), Ui.Z(24));
                f.Controls.Add(ck);

                Label hint = new Label();
                hint.AutoSize = false;
                hint.Text = "数据目录：" + data + "\n不勾选就保留配置，之后重装可以直接接着用；卸载时会自动还原系统代理。";
                hint.Font = Ui.F(9f, false);
                hint.ForeColor = Ui.Sub;
                hint.BackColor = Ui.Bg;
                hint.SetBounds(Ui.Z(26), Ui.Z(140), Ui.Z(448), Ui.Z(58));
                f.Controls.Add(hint);

                PillButton cancel = new PillButton();
                cancel.Style = PillButton.Kind.Gray;
                cancel.Text = "取消";
                cancel.SetBounds(Ui.Z(252), Ui.Z(244), Ui.Z(100), Ui.Z(44));
                cancel.Click += delegate { f.DialogResult = DialogResult.Cancel; f.Close(); };
                f.Controls.Add(cancel);

                PillButton go = new PillButton();
                go.Style = PillButton.Kind.Danger;
                go.Text = "卸载";
                go.SetBounds(Ui.Z(364), Ui.Z(244), Ui.Z(112), Ui.Z(44));
                go.Click += delegate { removeData = ck.Checked; f.DialogResult = DialogResult.OK; f.Close(); };
                f.Controls.Add(go);

                if (f.ShowDialog() != DialogResult.OK) return 0;
            }

            // 别把系统代理留在死端口上
            try { Core.RestoreSystemProxy(); } catch { }

            string self = Application.ExecutablePath;
            Core.Log("[卸载] 程序目录=" + dir + " 数据目录=" + data + " 删数据=" + removeData);

            // 只动真正装着本程序的目录，且绝不碰数据目录与盘符根
            bool safeDir = File.Exists(Path.Combine(dir, "AirPort.exe"))
                && !string.Equals(dir.TrimEnd('\\'), data.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                && dir.TrimEnd('\\').Length > 3;
            if (!safeDir)
            {
                Core.Log("[卸载] 目录校验不通过，已中止删除文件：" + dir);
                MessageBox.Show("这个位置不像是 AirPort 的安装目录，为安全起见没有删除任何文件。\n\n" + dir,
                    "AirPort", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 0;
            }

            try
            {
                foreach (string file in Directory.GetFiles(dir))
                    if (!string.Equals(file, self, StringComparison.OrdinalIgnoreCase)) SafeKill(file);
                foreach (string sub2 in Directory.GetDirectories(dir))
                {
                    try { Directory.Delete(sub2, true); } catch { }
                }
            }
            catch { }

            SafeKill(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "AirPort.lnk"));
            SafeKill(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "AirPort.lnk"));

            try
            {
                Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall\AirPort", false);
            }
            catch { }
            try
            {
                using (Microsoft.Win32.RegistryKey run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (run != null && run.GetValue("AirPort") != null) run.DeleteValue("AirPort", false);
                }
            }
            catch { }

            if (removeData)
            {
                try
                {
                    if (Directory.Exists(data) && !string.Equals(data.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.Delete(data, true);
                        Core.Log("[卸载] 已删除数据目录 " + data);
                    }
                }
                catch (Exception ex) { Core.Log("[卸载] 数据目录删除失败：" + ex.Message); }
            }

            // 自己正跑在这个目录里，交给一个隐藏的 cmd 等进程退出后再删
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                    "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + self + "\" & rmdir \"" + dir + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                });
            }
            catch { }

            return 0;
        }

        static void SafeKill(string path)
        {
            for (int i = 0; i < 4; i++)
            {
                try { if (File.Exists(path)) File.Delete(path); return; }
                catch { System.Threading.Thread.Sleep(180); }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr h, int cmd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr h);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // 无界面自检：抓 3 个源 → 抽节点 → 端口筛 → 测延迟/测速 → 起生产内核 → 验证 204
        // 看门狗实测：启动内核 -> 强杀进程 -> 自动恢复 -> 校验节点是否选回

        /// <summary>只测「检查更新」的下载链路：镜像竞速 + 多线程分段下载，日志里能看到每条线路的实测速度</summary>
        /// <summary>自检：真跑一遍「检查 + 下载」，把结论写 liveprobe.txt。用来验证增量包这条链路。</summary>
        static int LiveProbe(string ver)
        {
            string outFile = System.IO.Path.Combine(Core.DataDir, "liveprobe.txt");
            try
            {
                string why = "", v = ver;
                if (v == null || v.Length == 0)
                {
                    v = Updater.Check(out why);
                    if (string.IsNullOrEmpty(v)) { Core.Log("[liveprobe] 检查失败：" + why); return 1; }
                }
                bool lite = Updater.LiteEligible(v);
                string liteIp = lite ? "走" : "不走";
                string file = Updater.Download(v, delegate(int p, string m) { }, delegate() { return false; }, out why);
                string line;
                if (file == null)
                {
                    line = "v" + v + " 下载失败：" + why;
                    Core.Log("[liveprobe] " + line);
                    System.IO.File.WriteAllText(outFile, line);
                    return 1;
                }
                long len = new FileInfo(file).Length;
                line = "v" + v + " 下载成功 " + len + " 字节 -> " + file + "（增量包 " + liteIp + "）";
                Core.Log("[liveprobe] " + line);
                System.IO.File.WriteAllText(outFile, line + Environment.NewLine
                    + "本机内核摘要 " + Core.KernelHash() + Environment.NewLine
                    + "线上内核摘要 " + Updater.ReleaseKernelHash(v));
                return 0;
            }
            catch (Exception ex)
            {
                Core.Log("[liveprobe] 异常: " + ex.Message);
                try { System.IO.File.WriteAllText(outFile, "异常: " + ex.Message); } catch { }
                return 1;
            }
        }

        /// <summary>
        /// 截图核验：把主界面按真实绘制流程渲染成 PNG。
        /// 只用于发布前看材质有没有画错，不抓节点、不改系统代理、不写用户设置。
        /// </summary>
        static int ShotMode(string outPath)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm f = new MainForm();
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(0, 0);
                f.Show();
                // 自检时可以直接指定拍哪一页：--shot <png> [页号 0..4] [report 拍报告视图]
                try
                {
                    string[] a2 = Environment.GetCommandLineArgs();
                    int pg;
                    if (a2.Length > 3 && int.TryParse(a2[3], out pg)) f.ShotSetPage(pg);
                    if (a2.Length > 4 && a2[4] == "report") f.DebugShowReport();
                }
                catch { }
                DateTime end = DateTime.Now.AddSeconds(5);
                while (DateTime.Now < end)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(40);
                }
                using (Bitmap b = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
                    b.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
                }
                f.Close();
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(outPath + ".err", ex.ToString()); } catch { }
                return 1;
            }
        }

        /// <summary>自检：局域网订阅服务真起一遍，并用本机 HTTP 请求把它自己拉一遍（验证 TcpListener 方案在非管理员下可用）</summary>
        static int SubCheck()
        {
            string outFile = System.IO.Path.Combine(Core.DataDir, "subcheck.txt");
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int code = 0;
            string body = "";
            try
            {
                SubServer.SetPayload("# AirPort subcheck\nproxies: []\n");
                SubServer.Start();
                Thread.Sleep(400);
                sb.AppendLine("running=" + (SubServer.Running ? "1" : "0") + " port=" + SubServer.Port + " url=" + SubServer.Url);
                if (SubServer.Running && SubServer.Url.Length > 10)
                {
                    System.Net.HttpWebRequest req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(SubServer.Url);
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    req.Proxy = null;
                    req.UserAgent = "AirPort/" + Updater.Version;
                    using (System.Net.HttpWebResponse resp = (System.Net.HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), System.Text.Encoding.UTF8))
                    {
                        code = (int)resp.StatusCode;
                        body = sr.ReadToEnd();
                    }
                    sb.AppendLine("http=" + code + " bytes=" + body.Length);
                    sb.AppendLine("head=" + (body.Length > 60 ? body.Substring(0, 60) : body).Replace("\r", "").Replace("\n", "|"));
                }
                SubServer.Stop();
                sb.AppendLine("stopped=" + (SubServer.Running ? "0" : "1"));
                Core.Log("[subcheck] " + sb.ToString().Replace("\r", "").Replace("\n", " | "));
                System.IO.File.WriteAllText(outFile, sb.ToString(), new System.Text.UTF8Encoding(false));
                return (code == 200 && body.Length > 0) ? 0 : 1;
            }
            catch (Exception ex)
            {
                sb.AppendLine("err=" + ex.Message);
                try { SubServer.Stop(); } catch { }
                Core.Log("[subcheck] 异常: " + ex.Message);
                try { System.IO.File.WriteAllText(outFile, sb.ToString(), new System.Text.UTF8Encoding(false)); } catch { }
                return 1;
            }
        }

        static int DownloadCheck(string ver)
        {
            try
            {
                Core.Log("---- 更新下载自检 v" + ver + " ----");
                DateTime t0 = DateTime.Now;
                string reason;
                string f = Updater.Download(ver, delegate(int p, string s) { if (p % 20 == 0) Core.Log("[dlcheck] " + p + "% " + s); },
                    delegate() { return false; }, out reason);
                if (f == null) { Core.Log("[dlcheck] 失败: " + reason); return 1; }
                long len = new FileInfo(f).Length;
                double sec = Math.Max(DateTime.Now.Subtract(t0).TotalSeconds, 0.1);
                Core.Log("[dlcheck] 成功 " + f + "，" + len + " 字节，耗时 " + Math.Round(sec, 1) + " 秒，平均 " + Math.Round(len / 1024.0 / sec, 0) + " KB/s");
                return 0;
            }
            catch (Exception ex) { Core.Log("[dlcheck] 异常: " + ex.Message); return 1; }
        }

        /// <summary>自检：抓取过程中点「启用代理」，代理内核要能起来，测速内核不能被杀</summary>
        static int ProxyDuringFetchTest()
        {
            try
            {
                try { SetProcessDpiAwareness(1); } catch { }
                try { Ui.InitScale(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                MainForm mf = new MainForm();
                mf.Show();
                Application.DoEvents();
                Core.Log("---- 抓取中开代理 自检开始 ----");
                mf.BeginFetchPublic();
                DateTime t0 = DateTime.Now;
                while (DateTime.Now.Subtract(t0).TotalSeconds < 8) { Application.DoEvents(); Thread.Sleep(120); }
                Core.Log("[proxyfetch] 抓取已开始，点启用代理；代理内核=" + Core.KernelAlive());
                mf.StartProxyPublic();

                // 代理先起来，后面测速内核才起：等测速内核出现，确认它不会被代理启动/停止误杀
                bool proxyUp = false;
                int extrasAfter = 0;
                t0 = DateTime.Now;
                while (DateTime.Now.Subtract(t0).TotalSeconds < 200)
                {
                    Application.DoEvents();
                    Thread.Sleep(200);
                    proxyUp = Core.KernelAlive();
                    extrasAfter = 0;
                    foreach (Process p in Core.ExtraKernels) { try { if (!p.HasExited) extrasAfter++; } catch { } }
                    if (extrasAfter > 0 && proxyUp) break;
                }
                Core.Log("[proxyfetch] 并行阶段：代理内核存活=" + proxyUp + "，测速内核存活=" + extrasAfter);
                bool ok = proxyUp && extrasAfter > 0;

                mf.StopProxyPublic();
                t0 = DateTime.Now;
                while (DateTime.Now.Subtract(t0).TotalSeconds < 3) { Application.DoEvents(); Thread.Sleep(120); }
                int extrasAfterStop = 0;
                foreach (Process p in Core.ExtraKernels) { try { if (!p.HasExited) extrasAfterStop++; } catch { } }
                Core.Log("[proxyfetch] 停代理后：代理内核=" + Core.KernelAlive() + "，测速内核=" + extrasAfterStop + "（抓取应继续）");
                Core.Log("[proxyfetch] 结论=" + (ok ? "通过" : "失败"));
                mf.Close();
                return ok ? 0 : 1;
            }
            catch (Exception ex) { Core.Log("[proxyfetch] 异常: " + ex); return 1; }
        }

        static int WatchdogTest()
        {
            try
            {
                Core.Log("---- 看门狗测试开始 ----");
                string cfgPath = Path.Combine(Core.DataDir, "clash.yaml");
                if (!File.Exists(cfgPath)) { Core.Log("没有 clash.yaml，请先完成一次获取"); return 5; }
                int ctrl = Core.FreePort();
                // clash.yaml 里写死了 external-controller 端口，测试必须用配置里的端口，否则永远等不到就绪
                try
                {
                    foreach (string ln in File.ReadAllLines(cfgPath))
                    {
                        string t = ln.Trim();
                        if (!t.StartsWith("external-controller:")) continue;
                        string v = t.Substring(t.LastIndexOf(':') + 1).Trim();
                        int pv;
                        if (int.TryParse(v, out pv) && pv > 0) ctrl = pv;
                        break;
                    }
                }
                catch { }
                Core.Log("使用配置内控制端口 " + ctrl);
                if (!Core.StartKernel(cfgPath, ctrl) || !Core.WaitKernel(ctrl, 15000)) { Core.Log("初次启动失败"); return 6; }
                string before = Core.NowNode(ctrl, "PROXY", "np");
                Core.Log("内核已启动，节点 = " + before + "，pid = " + Core.KernelProc.Id);
                Core.KillKernelForTest();
                Thread.Sleep(1000);
                bool alive = Core.KernelAlive();
                Core.Log("已强杀内核进程，KernelAlive = " + alive + "（期望 False）");
                if (alive) { Core.Log("看门狗测试失败：内核仍存活"); return 7; }
                Stopwatch sw = Stopwatch.StartNew();
                bool ok = Core.RestartKernel(cfgPath, ctrl, "PROXY", before);
                sw.Stop();
                string after = ok ? Core.NowNode(ctrl, "PROXY", "np") : null;
                Core.Log("恢复结果 = " + ok + "，耗时 " + sw.ElapsedMilliseconds + " ms，恢复后节点 = " + after + "（期望 " + before + "）");
                Core.StopKernel();
                bool pass = ok && after != null && after == before;
                Core.Log(pass ? "看门狗测试通过" : "看门狗测试未通过");
                Core.Log("---- 看门狗测试结束 ----");
                return pass ? 0 : 8;
            }
            catch (Exception ex) { Core.Log("看门狗测试异常: " + ex); return 9; }
        }

        static int SelfTest()
        {
            try
            {
                Core.Log("---- 自检开始 ----");
                List<string> texts = new List<string>();
                for (int i = 0; i < 4 && i < Core.Sources.Length; i++)
                {
                    string t = Core.FetchSource(Core.Sources[i]);
                    Core.Log("源 " + i + " -> " + (t == null ? "失败" : t.Length + " 字节"));
                    if (t != null) texts.Add(t);
                }
                int raw, dup;
                List<Node> all = Core.BuildNodes(texts, out raw, out dup);
                Core.Log("原始 " + raw + " 去重 " + all.Count);
                List<Node> alive = Core.TcpFilter(all, 1500);
                Core.Log("端口可达 " + alive.Count);
                if (alive.Count > 12) alive = alive.GetRange(0, 12);

                List<string> names = new List<string>();
                for (int i = 0; i < alive.Count; i++) { alive[i].Name = "t" + i; alive[i].Block = Core.RetagBlock(alive[i].Block, alive[i].Name); names.Add(alive[i].Name); }
                int testPort = Core.FreePort();
                int testCtrl = Core.FreePort();
                string cfg = Core.BuildConfig(alive, "SEL", names, testPort, testCtrl, false);
                string p = Path.Combine(Core.DataDir, "selftest.yaml");
                File.WriteAllText(p, cfg, new UTF8Encoding(false));
                Core.StartKernel(p, testCtrl);
                bool ready = Core.WaitKernel(testCtrl, 15000);
                Core.Log("内核就绪: " + ready);
                if (!ready) { Core.StopKernel(); Core.Log("自检失败: 内核未就绪"); return 2; }

                int okDelay = 0, fast = 0;
                foreach (Node n in alive)
                {
                    Core.SwitchNode(testCtrl, "SEL", n.Name, "np");
                    int d = Core.GetDelay(testCtrl, "SEL", 2000);
                    string err;
                    double sp = d > 0 ? Core.MeasureSpeed(testPort, 1024 * 1024, 8000, out err) : 0;
                    if (d > 0) okDelay++;
                    if (sp >= 120) fast++;
                    Core.Log("  " + n.Type + " " + n.Server + ":" + n.Port + " delay=" + d + " speed=" + Math.Round(sp) + "KB/s");
                }
                Core.StopKernel();
                Core.Log("自检小结: 延迟可用 " + okDelay + "/" + alive.Count + "，达标 " + fast + " 个");
                Core.Log("---- 自检结束 ----");
                return fast > 0 ? 0 : 3;
            }
            catch (Exception ex)
            {
                Core.Log("自检异常: " + ex);
                return 4;
            }
        }

        // 无界面自检：真实读写系统代理注册表，验证"设置→备份→还原"整条链路
        static int ProxyCheck()
        {
            Core.Log("[proxycheck] ===== 开始系统代理链路自检 =====");
            bool pass = false;
            try
            {
                string bak = Path.Combine(Core.DataDir, "proxy-backup.bak");
                string srv0;
                bool local0 = Core.SystemProxyPointsToLocal(out srv0);
                Core.Log("[proxycheck] 初始：指向本机=" + local0 + " server=" + srv0 + " 备份存在=" + File.Exists(bak));

                Core.SetSystemProxy(true, "127.0.0.1:7897");
                string srv1;
                bool local1 = Core.SystemProxyPointsToLocal(out srv1);
                bool bakOk = File.Exists(bak);
                Core.Log("[proxycheck] 设置后：指向本机=" + local1 + " server=" + srv1 + " 备份已建=" + bakOk);

                Core.RestoreSystemProxy();
                string srv2;
                bool local2 = Core.SystemProxyPointsToLocal(out srv2);
                bool bakGone = !File.Exists(bak);
                int en = -1;
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Internet Settings", false))
                    {
                        if (k != null) { object o = k.GetValue("ProxyEnable"); en = o == null ? 0 : Convert.ToInt32(o); }
                    }
                }
                catch { }
                Core.Log("[proxycheck] 还原后：指向本机=" + local2 + " ProxyEnable=" + en + " 备份已清=" + bakGone);

                pass = local1 && bakOk && !local2 && en == 0 && bakGone;
            }
            catch (Exception ex)
            {
                Core.Log("[proxycheck] 异常: " + ex);
            }
            finally
            {
                // 无论如何不把机器留在代理状态
                try { Core.RestoreSystemProxy(); } catch { }
            }
            Core.Log("[proxycheck] " + (pass ? "PASS" : "FAIL"));
            return pass ? 0 : 9;
        }

        // 无界面自动化入口：真实跑一遍完整获取+测速流水线，用于自测耗时与结果
        static int FetchTest()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm f = new MainForm();
            f.Show();
            f.BeginFetchPublic();
            DateTime t0 = DateTime.Now;
            int guard = 0;
            while (f.BusyPublic && guard++ < 9000)
            {
                Application.DoEvents();
                Thread.Sleep(100);
            }
            Application.DoEvents();
            int n = f.NodeCountPublic;
            double sec = (DateTime.Now - t0).TotalSeconds;
            Core.Log("[fetchtest] 结束 节点数=" + n + " 用时=" + sec.ToString("F1") + "s");
            f.Close();
            return n > 0 ? 0 : 7;
        }

    }

}



