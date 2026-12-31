using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AirPort
{
    // Clash 风格界面：左侧导航 + 概览 / 节点 / 测速 / 设置 四个栏目
    public partial class MainForm
    {
        PillButton navHome, navNodes, navFetch, navSet, navVip;
        DotBadge dotUnread;
        DotBadge dotUpd;          // 有新版本：侧栏「设置」上的红点
        DotBadge dotUpdRow;       // 同上，下钻到设置页「系统更新」这一行标题右侧
        DotBadge dotUpdTab;       // 同上，再上钻一层：设置页「帮助与更新」分区胶囊右上角
        int unreadBallooned;   // 已经为几条未读弹过托盘通知
        System.Windows.Forms.Timer notifTimer;
        PictureBox logoNav;
        Card cardNav, cardCountry, cardFetch;
        Label lbBrand, lbNavCap, lbCountryCap, lbFetchTip, lbFetchStat, lbPowerHint, lbFetchTitle, lbNavFoot, lbAbout, lbFetchPct, lbFetchTimer;
        Label lbFreeHint;          // 免费版额度：本次剩余时间 + 今日剩余获取次数，贴在「启用代理」下方
        Label lbNavFetch;          // 侧栏常驻的获取进度（哪一页都看得见）
        LineProgress pbNav;
        Label lbPreferCap;
        PillSelect selPrefer;
        bool syncPreferBusy;      // 程序回填下拉时置位，避免被当成用户改地区
        Label lbSubTitle, lbSubNote;
        Card cardSub;
        FieldBox fieldSub;
        TextBox txtSubUrl;
        PillButton btnCopySub, btnRegenSub;
        Card cardSrc;
        Label lbSrcT, lbSrcNote2;
        FieldBox boxSrc;
        TextBox txtSrcEdit;
        PillButton btnSrcApply;
        // 内置免费源（展示 + 可在线更新，不用发新版换源）
        Card cardPool;
        Label lbPoolT, lbPoolSum, lbPoolChips;
        PillButton btnPoolUpd, btnPoolAll;
        Dictionary<string, string> cityOf = new Dictionary<string, string>();
        PillButton btnPower, btnFetchBig;
        PillButton segFetchQuick, segFetchFull;   // 获取节点：快速 / 完全 两种筛选模式
        PillButton btnSpeedTest;   // 概览页「下载测速」：对当前节点跑 30 秒全速下载
        bool speedTesting;         // 测速进行中
        Core.LiveFlag liveFlag;    // 当前这轮测速的停止标志，点「停止测速」立刻收尾
        bool speedHold;            // 结果展示期：这段时间首页大数字保留测速结果，不被实时速度盖掉
        DateTime speedHoldUntil = DateTime.MinValue;
        double lastGoodSpeed = 0;                 // 最近一次下载测速跑出的速度
        DateTime lastGoodSpeedAt = DateTime.MinValue;
        double stCur, stAvg; long stBytes; int stSec, stDelay;
        string stNode = "", stErr = "";
        List<PillButton> chipList = new List<PillButton>();
        string countrySel = "全部";
        string preferredNode = "";
        int page = 0;
        NotifyIcon tray;

        // 侧栏宽度：设计值 164，按 DPI 缩放（K=1 时等于 164）
        static int NAVW { get { return Z(164); } }

        void BuildClash()
        {
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // ---------------- 左侧导航 ----------------
            cardNav = new Card(); cardNav.Radius = 16f; cardNav.UseShadow = false;
            Controls.Add(cardNav);

            logoNav = new PictureBox();
            logoNav.SizeMode = PictureBoxSizeMode.Zoom;
            logoNav.BackColor = Color.Transparent;
            logoNav.Image = LogoBitmap(96);
            cardNav.Controls.Add(logoNav);

            lbBrand = Mk("AirPort", 13f, true, Ui.Txt);
            cardNav.Controls.Add(lbBrand);

            lbNavCap = Mk("免费节点 · 自动筛选", 9.0f, false, Ui.Sub2);
            cardNav.Controls.Add(lbNavCap);

            navHome = Nav("概览"); navHome.Click += delegate { SetPage(0); };
            navNodes = Nav("节点"); navNodes.Click += delegate { SetPage(1); };
            navFetch = Nav("获取"); navFetch.Click += delegate { SetPage(2); };
            navSet = Nav("设置"); navSet.Click += delegate { SetPage(3); };
            navVip = Nav("会员"); navVip.Click += delegate { SetPage(4); };

            // 有新版本时「设置」上亮红点（同一个点在设置页「系统更新」行上再标一次，见 SupportSettings）
            dotUpd = new DotBadge();
            dotUpd.Size = new Size(Z(8), Z(8));
            dotUpd.Visible = false;
            navSet.Controls.Add(dotUpd);
            navSet.Resize += delegate { PlaceDotOn(navSet, dotUpd); };

            // 作者在客服里回消息时：「会员」右上角出红点（客服入口就在会员页），托盘再弹一条通知
            dotUnread = new DotBadge();
            dotUnread.Size = new Size(Z(8), Z(8));
            dotUnread.Visible = false;
            // 挂在「会员」这一项里面，跟着它一起移动，永远不会跑位
            navVip.Controls.Add(dotUnread);
            navVip.Resize += delegate { PlaceDot(); };
            Notif.Changed = delegate { Safe(delegate { UpdateUnreadDot(); ApplyVipToUI(); }); };   // 授权变了会员页立即重画
            StartMsgWatch();                 // 常驻长连接：作者一回复，几秒内就亮红点、弹气泡
            notifTimer = new System.Windows.Forms.Timer();
            notifTimer.Interval = 300000;    // 兜底校对（长连接断了才有用），5 分钟一次，避免免费推送服务按 IP 限流
            notifTimer.Tick += delegate { PollUnread(); };
            notifTimer.Start();
            // 启动 6 秒后先对一次已有未读，不用等满五分钟
            System.Windows.Forms.Timer firstLook = new System.Windows.Forms.Timer();
            firstLook.Interval = 6000;
            firstLook.Tick += delegate { firstLook.Stop(); firstLook.Dispose(); PollUnread(); };
            firstLook.Start();

            lbNavFoot = Mk("节点 0 个 · 自动切换 开", 9.0f, false, Ui.Sub2);
            cardNav.Controls.Add(lbNavFoot);

            // 侧栏底部的获取进度：切到任何一页都能看到百分比
            lbNavFetch = Mk("获取节点 0%", 9.0f, true, Ui.Accent);
            lbNavFetch.Visible = false;
            cardNav.Controls.Add(lbNavFetch);

            pbNav = new LineProgress();
            pbNav.BackColor = Ui.CardBg;
            pbNav.Gradient = true;
            pbNav.Height = Z(6);
            pbNav.Visible = false;
            cardNav.Controls.Add(pbNav);

            // ---------------- 大开关 ----------------
            btnPower = new PillButton();
            btnPower.Style = PillButton.Kind.Primary;
            btnPower.Radius = 16f;
            btnPower.Big = true;
            btnPower.Text = "启用代理";
            btnPower.Click += delegate { PowerClick(); };
            cardHero.Controls.Add(btnPower);

            lbPowerHint = Mk("一键开启本地代理，运行中自动切换最快节点", 9.0f, false, Ui.Sub);
            cardHero.Controls.Add(lbPowerHint);

            // 免费版额度提示：就贴在「启用代理」按钮下方，写着本次剩余分钟和今日剩余次数
            lbFreeHint = Mk("", 9.0f, false, Ui.Orange);
            lbFreeHint.Visible = false;
            cardHero.Controls.Add(lbFreeHint);

            // ---------------- 下载测速（大开关右下方的小胶囊） ----------------
            btnSpeedTest = new PillButton();
            btnSpeedTest.Style = PillButton.Kind.Tinted;
            btnSpeedTest.Small = true;
            btnSpeedTest.UseOwnFont = true;
            btnSpeedTest.Font = Ui.F(9.2f, true);
            btnSpeedTest.Radius = 11f;
            btnSpeedTest.Text = "下载测速";
            btnSpeedTest.Click += delegate { SpeedTestClick(); };
            cardHero.Controls.Add(btnSpeedTest);
            btnSpeedTest.BringToFront();

            // ---------------- 优先连接地区（放在大开关右边） ----------------
            lbPreferCap = Mk("优先连接地区", 8.0f, false, Ui.Sub);
            cardHero.Controls.Add(lbPreferCap);

            selPrefer = new PillSelect();
            foreach (string cd in PreferCodes) selPrefer.Items.Add(PreferLabel(cd));
            selPrefer.SelectedIndex = Math.Max(0, Array.IndexOf(PreferCodes, set.PreferCountry));
            selPrefer.SelectedIndexChanged += delegate
            {
                if (syncPreferBusy) return;
                if (selPrefer.SelectedIndex < 0) return;
                string cd = PreferCodeAt(selPrefer.SelectedIndex);
                if (cd == set.PreferCountry) return;
                set.PreferCountry = cd;
                SaveSet();
                Core.Log("优先连接地区改为: " + (cd.Length == 0 ? "不限" : cd + " " + CnName(cd)));
                ShowToast("优先地区 · " + PreferLabel(cd), Ui.Accent);
                // 列表立刻重排：优先地区的节点排到最前面
                FillList();
                // 正在跑代理就立刻按新地区挑最快节点，不用等下次自动切换
                if (kernelUp) SwitchToPreferRegion(false);
            };
            cardHero.Controls.Add(selPrefer);

            // ---------------- 地区筛选 ----------------
            cardCountry = new Card(); cardCountry.Radius = 14f; cardCountry.UseShadow = false;
            Controls.Add(cardCountry);

            lbCountryCap = Mk("按地区筛选：点国家即刻启用该国最快节点", 8.0f, false, Ui.Sub);
            cardCountry.Controls.Add(lbCountryCap);

            // ---------------- 测速栏 ----------------
            cardFetch = new Card(); cardFetch.Radius = 16f;
            Controls.Add(cardFetch);

            lbFetchTitle = Mk("获取节点", 12f, true, Ui.Txt);
            cardFetch.Controls.Add(lbFetchTitle);

            btnFetchBig = new PillButton();
            btnFetchBig.Text = "获取免费节点";
            btnFetchBig.Style = PillButton.Kind.Primary;
            btnFetchBig.Radius = 14f;
            btnFetchBig.Big = true;
            btnFetchBig.Click += delegate { BeginFetch(); };
            cardFetch.Controls.Add(btnFetchBig);

            lbFetchTip = Mk("从 16 个公开订阅源抓取候选节点，去重后逐个真实握手、真实下载测速，只保留连得上的节点。",
                9f, false, Ui.Sub);
            cardFetch.Controls.Add(lbFetchTip);

            // 筛选模式：快速 / 完全（和安卓端同一套说法），选中态用主色，未选走中性灰
            segFetchQuick = new PillButton();
            segFetchQuick.Text = "快速筛选";
            segFetchQuick.Small = true;
            segFetchQuick.Radius = 13f;
            segFetchQuick.Click += delegate { SetFetchMode(false); };
            cardFetch.Controls.Add(segFetchQuick);

            segFetchFull = new PillButton();
            segFetchFull.Text = "完全筛选";
            segFetchFull.Small = true;
            segFetchFull.Radius = 13f;
            segFetchFull.Click += delegate { SetFetchMode(true); };
            cardFetch.Controls.Add(segFetchFull);
            ApplyFetchMode();

            lbFetchStat = Mk("可用节点 0 · 最快 —", 9.5f, true, Ui.Txt);
            cardFetch.Controls.Add(lbFetchStat);

            // 计时：点「获取免费节点」那一刻开始走，分:秒 显示，跑完停在总用时
            lbFetchTimer = Mk("", 9.5f, true, Ui.Accent);
            lbFetchTimer.TextAlign = ContentAlignment.MiddleRight;
            cardFetch.Controls.Add(lbFetchTimer);

            // 获取完成报告：两行，跑完才出现，下次获取开始时清空

            // 获取进度百分比（大号，跟进度条并排）
            lbFetchPct = Mk("0%", 13f, true, Ui.Txt);
            lbFetchPct.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(lbFetchPct);

            // ---------------- 自定义订阅源（从设置页搬过来，在哪用就在哪改） ----------------
            cardSrc = new Card(); cardSrc.Radius = 16f;
            Controls.Add(cardSrc);

            lbSrcT = Mk("自定义订阅源", 11f, true, Ui.Txt);
            cardSrc.Controls.Add(lbSrcT);

            lbSrcNote2 = Mk("多个 Clash 订阅地址用空格或逗号分隔，会和内置 16 个源一起抓取；留空则只用内置源", 8.0f, false, Ui.Sub);
            cardSrc.Controls.Add(lbSrcNote2);

            boxSrc = new FieldBox();
            cardSrc.Controls.Add(boxSrc);

            txtSrcEdit = new TextBox();
            txtSrcEdit.Multiline = false;              // 和「手机订阅链接」同一个单行输入样式
            txtSrcEdit.Height = Z(20);
            txtSrcEdit.BorderStyle = BorderStyle.None;
            txtSrcEdit.BackColor = Color.FromArgb(242, 242, 247);
            txtSrcEdit.ForeColor = Ui.Txt;
            txtSrcEdit.Font = Ui.F(9f, false);
            txtSrcEdit.TabStop = true;
            boxSrc.Controls.Add(txtSrcEdit);

            btnSrcApply = new PillButton();
            btnSrcApply.Text = "保存源";
            btnSrcApply.Style = PillButton.Kind.Primary;
            btnSrcApply.Radius = 12f;
            btnSrcApply.Small = true;
            btnSrcApply.Click += delegate
            {
                set.CustomSources = txtSrcEdit.Text == null ? "" : txtSrcEdit.Text;
                SaveSet();
                Core.Log("自定义源已保存，共 " + CountSrcLines(set.CustomSources) + " 条");
                ShowToast("自定义源已保存，下次获取生效", Ui.Green);
            };
            cardSrc.Controls.Add(btnSrcApply);

            // ---------------- 内置免费源：界面上能直接看到，并且能在线更新 ----------------
            cardPool = new Card(); cardPool.Radius = 16f;
            Controls.Add(cardPool);

            lbPoolT = Mk("内置免费源", 11f, true, Ui.Txt);
            cardPool.Controls.Add(lbPoolT);

            lbPoolSum = Mk("", 8.0f, false, Ui.Sub);
            cardPool.Controls.Add(lbPoolSum);

            lbPoolChips = Mk("", 8.5f, false, Ui.Txt);
            lbPoolChips.AutoEllipsis = true;
            lbPoolChips.Cursor = Cursors.Hand;
            lbPoolChips.Click += delegate { ShowSourcePool(); };
            cardPool.Controls.Add(lbPoolChips);

            btnPoolUpd = new PillButton();
            btnPoolUpd.Text = "更新源";
            btnPoolUpd.Style = PillButton.Kind.Gray;
            btnPoolUpd.Radius = 12f;
            btnPoolUpd.Small = true;
            btnPoolUpd.Click += delegate { DoUpdateSources(); };
            cardPool.Controls.Add(btnPoolUpd);

            btnPoolAll = new PillButton();
            btnPoolAll.Text = "查看全部";
            btnPoolAll.Style = PillButton.Kind.Gray;
            btnPoolAll.Radius = 12f;
            btnPoolAll.Small = true;
            btnPoolAll.Click += delegate { ShowSourcePool(); };
            cardPool.Controls.Add(btnPoolAll);

            Core.EnsurePools();
            Core.LoadCloudSources();
            RefreshPoolCard();

            // ---------------- 手机订阅链接 ----------------
            cardSub = new Card(); cardSub.Radius = 16f;
            Controls.Add(cardSub);

            lbSubTitle = Mk("手机订阅链接", 11f, true, Ui.Txt);
            cardSub.Controls.Add(lbSubTitle);

            fieldSub = new FieldBox();
            cardSub.Controls.Add(fieldSub);

            txtSubUrl = new TextBox();
            txtSubUrl.ReadOnly = true;
            txtSubUrl.BorderStyle = BorderStyle.None;
            txtSubUrl.BackColor = Color.FromArgb(242, 242, 247);
            txtSubUrl.ForeColor = Ui.Txt;
            txtSubUrl.Font = Ui.F(9f, false);
            txtSubUrl.TabStop = false;
            fieldSub.Controls.Add(txtSubUrl);

            btnCopySub = new PillButton();
            btnCopySub.Text = "复制订阅链接";
            btnCopySub.Style = PillButton.Kind.Primary;
            btnCopySub.Radius = 12f;
            btnCopySub.Enabled = false;
            btnCopySub.Click += delegate { CopySub(); };
            cardSub.Controls.Add(btnCopySub);

            btnRegenSub = new PillButton();
            btnRegenSub.Text = "重新生成";
            btnRegenSub.Style = PillButton.Kind.Gray;
            btnRegenSub.Radius = 12f;
            btnRegenSub.Small = true;
            btnRegenSub.Click += delegate
            {
                if (nodes.Count == 0) { ShowToast("先点「获取免费节点」拿到节点", Ui.Orange); return; }
                lbSubNote.Text = "正在生成订阅链接…";
                Thread t = new Thread(new ThreadStart(PublishSubscription));
                t.IsBackground = true;
                t.Start();
            };
            cardSub.Controls.Add(btnRegenSub);

            lbSubNote = Mk("每次拉取测速完成后会自动生成一条订阅链接，手机上用 Clash 从 URL 导入即可。", 8.0f, false, Ui.Sub);
            cardSub.Controls.Add(lbSubNote);

            // 旧操作条里的按钮已由新界面替代
            btnFetch.Visible = false; btnStart.Visible = false; btnStop.Visible = false;
            btnOpen.Visible = false; btnLog.Visible = false;

            BuildTray();
            FillCountries();
            UpdatePower();

            lbAbout = Mk("内置 mihomo 本地内核 · 退出还原代理", 9.5f, false, Ui.Sub);
            cardSet.Controls.Add(lbAbout);

            BuildVipPage();
        }

        PillButton Nav(string text)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Style = PillButton.Kind.Nav;
            b.Radius = 12f;
            b.BackColor = Color.White;
            b.UseOwnFont = true;
            b.Font = Ui.F(12.2f, true);
            b.TextShiftY = 2f;      // 视觉居中的位置比几何中心略低，字往下压一点更稳
            cardNav.Controls.Add(b);
            return b;
        }

        // 侧栏标志：和 exe 图标、安卓桌面图标同一套绘制
        static Bitmap LogoBitmap(int s)
        {
            Bitmap bmp = new Bitmap(s, s);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                IconArt.Draw(g, new RectangleF(s * 0.06f, s * 0.06f, s * 0.88f, s * 0.88f));
            }
            return bmp;
        }

        /// <summary>未读红点的显示状态</summary>
        /// <summary>
        /// 红点跟着「会员」两个字走，不贴胶囊边缘：以居中排版的文字右边缘为基准往外 5px，
        /// 竖向与文字中心对齐（HIG：指示点属于标签的附属信息，要贴着标签读）
        /// </summary>
        void PlaceDot()
        {
            PlaceDotOn(navVip, dotUnread);
        }

        /// <summary>把一个红点摆到导航项文字右侧（与文字中线同轴），选中/未选中两种字号都重算宽度</summary>
        void PlaceDotOn(PillButton nav, DotBadge dot)
        {
            if (dot == null || nav == null) return;
            int d = Z(8);
            Font nf = Ui.F(10.5f, nav.Style == PillButton.Kind.NavOn);
            Size ts = TextRenderer.MeasureText(nav.Text, nf);
            int textRight = nav.Width / 2 + (int)Math.Ceiling(ts.Width / 2f);
            int left = textRight + Z(5);
            int maxLeft = nav.Width - Z(12) - d;          // 永远留出右侧内边距，不压到胶囊边缘
            if (left > maxLeft) left = maxLeft;
            int top = (nav.Height - d) / 2;               // 与文字中线同轴
            dot.SetBounds(left, top, d, d);
            dot.BringToFront();
        }

        /// <summary>「设置」要不要亮更新红点：查到了更新的版本、且这个版本还没被看过</summary>
        internal bool UpdBadgeOn()
        {
            try
            {
                if (Updater.NewVer == null || Updater.NewVer.Length == 0) return false;
                if (!Updater.IsNewer(Updater.NewVer, Updater.Version)) return false;
                return set.UpdSeen != Updater.NewVer;
            }
            catch { return false; }
        }

        /// <summary>同步两处红点：侧栏「设置」+ 设置页「系统更新」行标题右侧</summary>
        internal void UpdateUpdDot()
        {
            bool on = UpdBadgeOn();
            if (dotUpd != null)
            {
                dotUpd.Visible = on;
                if (on) { PlaceDotOn(navSet, dotUpd); dotUpd.BringToFront(); }
            }
            if (dotUpdRow != null)
            {
                // 行内点只在「帮助与更新」这一页、且「系统更新」行真的显示时才亮：
                // 别的分区里这一行不在屏幕上，点还留着就会飘到别的按钮上面（用户截图反馈过）。
                bool rowOn = on && setTab == 5 && lbUpdHead != null && lbUpdHead.Visible;
                dotUpdRow.Visible = rowOn;
                if (rowOn) dotUpdRow.BringToFront();
            }
            if (dotUpdTab != null) dotUpdTab.Visible = false;   // 已改用胶囊自绘的点，防止旧控件残留
            PillButton ptab = tabPills[TabNames.Length - 1];
            if (ptab != null && ptab.Badge != on) { ptab.Badge = on; ptab.Invalidate(); }
        }

        /// <summary>看过「检查更新」之后这个版本不再亮红点（持久化，重启也不重复提醒）</summary>
        internal void MarkUpdSeen()
        {
            if (Updater.NewVer == null || Updater.NewVer.Length == 0) return;
            set.UpdSeen = Updater.NewVer;
            SaveSet();
            UpdateUpdDot();
        }

        /// <summary>概览页提醒条该不该出现：有未读的作者消息才亮</summary>
        bool ChatAlertOn()
        {
            try { return Notif.Unread > 0; }
            catch { return false; }
        }

        /// <summary>提醒条内部排版：左侧小圆点 + 两行文字 + 右侧箭头，尺寸沿用概览卡片的内边距</summary>
        void LayoutChatAlert(int cw)
        {
            if (cardChatAlert == null) return;
            int pad = Z(16);
            int dw = Z(8);
            if (dotAlert != null) dotAlert.SetBounds(pad, Z(24), dw, dw);
            int tx = pad + dw + Z(10);
            int chevW = Z(14);
            int tw = cw - tx - chevW - Z(16);
            lbAlertT.SetBounds(tx, Z(8), tw, Z(20));
            lbAlertS.SetBounds(tx, Z(29), tw, Z(18));
            lbAlertChev.SetBounds(cw - Z(16) - chevW, Z(17), chevW, Z(22));
        }
        void UpdateUnreadDot()
        {
            if (dotUnread == null) return;
            dotUnread.Visible = Notif.Unread > 0;
            PlaceDot();
            if (dotUnread.Visible)
            {
                dotUnread.BringToFront();
                if (dotUnread.Parent != null) dotUnread.Parent.Invalidate();
            }
            // 会员页「联系客服」上的未读点：跟着会员页的重绘刷新
            if (cardVipHelp != null)
            {
                dotHelpOn = Notif.Unread > 0 && page == 4;
                SyncHelpUnread();
                cardVipHelp.Invalidate();
            }
            if (Notif.Unread == 0) unreadBallooned = 0;
            // 概览页顶部「客服有新消息」提醒条：有未读就出现、读完收起，出现/收起都重新排版让位
            if (cardChatAlert != null)
            {
                bool wantAlert = ChatAlertOn() && page == 0;
                if (cardChatAlert.Visible != wantAlert)
                {
                    cardChatAlert.Visible = wantAlert;
                    LayoutAll();
                    if (wantAlert) cardChatAlert.BringToFront();
                }
            }
        }

        /// <summary>作者来消息时：亮红点＋托盘气泡。常驻长连接实时推，收到就响，不再等下一轮轮询</summary>
        void StartMsgWatch()
        {
            // 自检截图时不去问服务器：否则未读会被真实状态刷掉，红点截不出来
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--uishot") >= 0) return;
            Notif.OnArrive = delegate(int n)
            {
                Safe(delegate
                {
                    UpdateUnreadDot();
                    if (n > 0 && n != unreadBallooned)
                    {
                        unreadBallooned = n;
                        try
                        {
                            if (tray != null)
                                tray.ShowBalloonTip(5000, "AirPort · 有新回复",
                                    "作者回复了你 " + n + " 条消息，点「会员 → 联系客服」查看", ToolTipIcon.Info);
                        }
                        catch { }
                    }
                });
            };
            // 授权报文一到就刷新界面：会员页的状态行、概览的免费次数提示都要跟着变，
            // 不能让用户以为"付了钱没生效"。
            Notif.OnMemberChanged = delegate
            {
                Safe(delegate
                {
                    try { ApplyVipToUI(); } catch { }
                    try { UpdateUnreadDot(); } catch { }
                    try { ShowToast(Vip.IsVip ? "会员已生效：" + Vip.StateLine() : "会员授权已变更",
                        Vip.IsVip ? Ui.Green : Ui.Orange); } catch { }
                });
            };
            Notif.StartListen();
            CatchUpGrant();
        }

        /// <summary>
        /// 启动时补一次：如果作者在用户离线期间开通过会员（或撤销过），
        /// 开机就把授权落库，别等用户点进会员页才发现状态没变。
        /// </summary>
        void CatchUpGrant()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--uishot") >= 0) return;
            Thread th = new Thread(new ThreadStart(delegate
            {
                List<WireMsg> got = null;
                try { got = Wire.Fetch(Wire.DeviceCode(), 20); }
                catch { }
                if (got == null || got.Count == 0) return;
                bool changed = false;
                try { changed = Vip.ApplyMessages(got); } catch { }
                if (!changed) return;
                Safe(delegate
                {
                    try { ApplyVipToUI(); } catch { }
                    try { UpdateUnreadDot(); } catch { }
                    try { ShowToast(Vip.IsVip ? "会员已生效：" + Vip.StateLine() : "会员授权已变更",
                        Vip.IsVip ? Ui.Green : Ui.Orange); } catch { }
                });
            }));
            th.IsBackground = true;
            th.Start();
        }

        /// <summary>兜底：长连接断掉又连不上时，低频拉一次确认未读数（5 分钟一次，不会触发限流）</summary>
        void PollUnread()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--uishot") >= 0) return;
            Notif.Poll(delegate(int n)
            {
                if (n < 0) return;
                Safe(delegate { UpdateUnreadDot(); });
            });
        }

        void BuildTray()
        {
            try
            {
                tray = new NotifyIcon();
                tray.Icon = Icon;
                tray.Text = "AirPort";
                tray.Visible = true;
                ContextMenuStrip m = new ContextMenuStrip();
                m.Items.Add("显示主界面", null, delegate { ShowFromTray(); });
                m.Items.Add("启用代理", null, delegate { if (!kernelUp) StartProxy(); });
                m.Items.Add("停止代理", null, delegate { if (kernelUp) StopProxy(true); });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("退出", null, delegate { ExitApp(); });
                tray.ContextMenuStrip = m;
                tray.DoubleClick += delegate { ShowFromTray(); };
            }
            catch { }
        }

        void ShowFromTray()
        {
            ShowInTaskbar = true;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        void HideToTray()
        {
            Hide();
            ShowInTaskbar = false;
            if (!trayTipShown && tray != null)
            {
                trayTipShown = true;
                try
                {
                    tray.ShowBalloonTip(2500, "AirPort 仍在后台运行",
                        "代理保持连接。双击右下角托盘图标可以重新打开窗口；右键可退出。", ToolTipIcon.Info);
                }
                catch { }
            }
        }

        void ExitApp()
        {
            exiting = true;
            Close();
        }

        void SetPage(int p)
        {
            page = p;
            if (p == 3) { ApplySetToUI(); cardSet.Visible = true; }
            else if (cardSet != null) cardSet.Visible = false;
            if (p == 2 && txtSrcEdit != null)
            {
                // 进获取页时把已保存的自定义源带出来，直接改、直接存
                txtSrcEdit.Text = set.CustomSources == null ? "" : set.CustomSources;
            }
            LayoutAll();
            UpdateUpdDot();
        }

        /// <summary>离线界面截图自检：把四个栏目按两种窗口尺寸各画一遍，方便交付前肉眼核对。</summary>
        public void ShotPages(string dir)
        {
            try { Directory.CreateDirectory(dir); } catch { }
            // 出图时想核对「手动调节」展开后的样子：设 NP_SHOT_MANUAL=1
            if (Environment.GetEnvironmentVariable("NP_SHOT_MANUAL") == "1")
            {
                set.AutoTune = false;
                ApplySetToUI();
            }
            // 出图时想核对「有新版本」的红点：设 NP_SHOT_NEWVER=1.80
            string nv = Environment.GetEnvironmentVariable("NP_SHOT_NEWVER");
            if (!string.IsNullOrEmpty(nv)) { Updater.NewVer = nv; set.UpdSeen = ""; UpdateUpdDot(); }
            ShowInTaskbar = false;
            Location = new Point(-4000, -200);
            Opacity = 1.0;
            Size[] sizes = new Size[] { new Size(Z(1280), Z(800)), new Size(Z(1200), Z(820)), new Size(Z(1120), Z(780)), new Size(Z(980), Z(640)) };
            foreach (Size sz in sizes)
            {
                ClientSize = sz;
                LayoutAll();
                for (int p = 0; p <= 4; p++)
                {
                    SetPage(p);
                    if (p == 0)
                    {
                        // 用"已连接"的真实文案走一遍，专门核对主卡里长文字有没有压在一起
                        lbState.Text = "● 已连接"; lbState.ForeColor = Ui.Green;
                        lbNode.Text = "US-01";
                        lbSub.Text = "美国 · 127.0.0.1:7897 · 系统代理已开启";
                        lbSpeedNum.Text = "384"; lbSpeedCap.Text = "KB/s · 实时速度";
                        Application.DoEvents();
                    }
                    for (int w = 0; w < 26; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }   // 泵消息，等列表淡入动画跑完
                    using (Bitmap bmp = new Bitmap(Width, Height))
                    {
                        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                        bmp.Save(Path.Combine(dir, "page" + p + "_" + sz.Width + "x" + sz.Height + ".png"),
                                 System.Drawing.Imaging.ImageFormat.Png);
                    }
                    // 设置页有五个分区，每个分区单独出一张，交付前逐张核对排版
                    if (p == 3)
                    {
                        for (int t = 0; t < TabNames.Length; t++)
                        {
                            SetTab(t);
                            for (int w = 0; w < 10; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                            using (Bitmap bmp2 = new Bitmap(Width, Height))
                            {
                                DrawToBitmap(bmp2, new Rectangle(0, 0, Width, Height));
                                bmp2.Save(Path.Combine(dir, "set" + t + "_" + sz.Width + "x" + sz.Height + ".png"),
                                          System.Drawing.Imaging.ImageFormat.Png);
                            }
                        }
                        if (sz.Width == Z(1200))
                        {
                            // 再验一次搜索：输入关键词后只剩命中的行，且能自动跳到对应分区
                            txtSearch.Text = "延迟";
                            for (int w = 0; w < 10; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                            using (Bitmap bmp3 = new Bitmap(Width, Height))
                            {
                                DrawToBitmap(bmp3, new Rectangle(0, 0, Width, Height));
                                bmp3.Save(Path.Combine(dir, "set_search.png"), System.Drawing.Imaging.ImageFormat.Png);
                            }
                            txtSearch.Text = "";
                        }
                        // 最矮尺寸下滚动到底再出一张：确认“检查更新 / 诊断按钮”在小窗里也能滚到
                        if (sz.Height == Z(640))
                        {
                            for (int t2 = 3; t2 <= 5; t2++)
                            {
                                SetTab(t2);
                                for (int w = 0; w < 6; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                                if (secPanel != null)
                                {
                                    secPanel.AutoScrollPosition = new Point(0, Math.Max(0, secPanel.DisplayRectangle.Height));
                                    for (int w = 0; w < 6; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                                }
                                using (Bitmap bmp5 = new Bitmap(Width, Height))
                                {
                                    DrawToBitmap(bmp5, new Rectangle(0, 0, Width, Height));
                                    bmp5.Save(Path.Combine(dir, "set" + t2 + "_bottom_" + sz.Width + "x" + sz.Height + ".png"),
                                              System.Drawing.Imaging.ImageFormat.Png);
                                }
                            }
                        }
                        SetTab(0);
                    }
                }
            }
            Directory.CreateDirectory(dir);

            // 优先地区下拉的展开面板单独出一张图，核对圆角、选中态、行距
            if (Environment.GetEnvironmentVariable("NP_SHOT_POPUP") == "1" && selPrefer != null)
            {
                try
                {
                    SetPage(0);
                    ClientSize = new Size(Z(1200), Z(820));
                    LayoutAll();
                    for (int w = 0; w < 6; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                    SelectPopup pop = new SelectPopup(selPrefer);
                    pop.StartPosition = FormStartPosition.Manual;
                    pop.Location = new Point(-4000, -200);
                    pop.Show();
                    for (int w = 0; w < 10; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                    using (Bitmap bmp4 = new Bitmap(pop.Width, pop.Height))
                    {
                        pop.DrawToBitmap(bmp4, new Rectangle(0, 0, pop.Width, pop.Height));
                        bmp4.Save(Path.Combine(dir, "popup_prefer.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    pop.Close();
                    Core.Log("[uishot] 下拉面板高度 " + pop.Height);
                }
                catch (Exception ex) { Core.Log("[uishot] 下拉面板出图失败: " + ex.Message); }
            }

            // 联系客服窗口单独出图：核对名片、气泡、输入条排版
            if (Environment.GetEnvironmentVariable("NP_SHOT_SUPPORT") == "1")
            {
                try
                {
                    using (SupportForm sf = new SupportForm())
                    {
                        sf.StartPosition = FormStartPosition.Manual;
                        sf.Location = new Point(-4000, -200);
                        sf.Show();
                        if (Environment.GetEnvironmentVariable("NP_SHOT_SUPPORT_DEMO") == "1")
                        {
                            sf.ShotInject("付款了，激活码要怎么用？", true);
                            sf.ShotInject("收到付款了。在 App 或本机「会员」页点「已有激活码 · 去激活」，粘贴后会自动识别，不用手动填。", false);
                            sf.ShotInject("好的，谢谢！", true);
                        }
                        for (int w = 0; w < 40; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                        using (Bitmap bmp6 = new Bitmap(sf.Width, sf.Height))
                        {
                            sf.DrawToBitmap(bmp6, new Rectangle(0, 0, sf.Width, sf.Height));
                            bmp6.Save(Path.Combine(dir, "support_chat.png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Core.Log("[uishot] 客服窗口 " + sf.Width + "x" + sf.Height);
                    }
                }
                catch (Exception ex) { Core.Log("[uishot] 客服窗口出图失败: " + ex.Message); }
            }

            // 检查更新页单独出图：核对版本信息卡、状态文案、主/次按钮对齐
            if (Environment.GetEnvironmentVariable("NP_SHOT_UPDATE") == "1")
            {
                try
                {
                    using (UpdatePage up = new UpdatePage())
                    {
                        up.StartPosition = FormStartPosition.Manual;
                        up.Location = new Point(-4000, -200);
                        up.Show();
                        if (Environment.GetEnvironmentVariable("NP_SHOT_UPDATE_LIVE") == "1")
                        {
                            string r = up.LiveProbe(Environment.GetEnvironmentVariable("NP_SHOT_UPDATE_VER"));
                            Core.Log("[uishot] 更新下载实测: " + r);
                            up.ShotState("实测结果", r, null);
                        }
                        else if (Environment.GetEnvironmentVariable("NP_SHOT_UPDATE_SIM") == "latest")
                            up.ShotState("—", "已是最新版本。", null);
                        else up.ShotState("1.48", "发现新版本 1.48。点左下角「下载并安装」，下完会自动替换并重新启动。", "1.48");
                        for (int w = 0; w < 20; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                        using (Bitmap bmpu = new Bitmap(up.Width, up.Height))
                        {
                            up.DrawToBitmap(bmpu, new Rectangle(0, 0, up.Width, up.Height));
                            bmpu.Save(Path.Combine(dir, "update_page.png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        Core.Log("[uishot] 检查更新页 " + up.Width + "x" + up.Height);
                    }
                }
                catch (Exception ex) { Core.Log("[uishot] 检查更新页出图失败: " + ex.Message); }
            }

            // 局域网共用教程弹窗单独出图，核对正文有没有被截断
            if (Environment.GetEnvironmentVariable("NP_SHOT_TUT") == "1")
            {
                try
                {
                    Form tf = BuildLanTutorial();
                    tf.StartPosition = FormStartPosition.Manual;
                    tf.Location = new Point(-4000, -200);
                    tf.Show();
                    for (int w = 0; w < 10; w++) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
                    using (Bitmap bmp5 = new Bitmap(tf.Width, tf.Height))
                    {
                        tf.DrawToBitmap(bmp5, new Rectangle(0, 0, tf.Width, tf.Height));
                        bmp5.Save(Path.Combine(dir, "lan_tutorial.png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    tf.Close();
                    tf.Dispose();
                }
                catch (Exception ex) { Core.Log("[uishot] 教程弹窗出图失败: " + ex.Message); }
            }
        }

        static int CountSrcLines(string s)
        {
            if (s == null) return 0;
            int n = 0;
            foreach (string ln in s.Replace("\r", "").Split(new char[] { '\n', ' ', '\t', ',', '，', ';', '；' }))
                if (ln.Trim().Length > 4) n++;
            return n;
        }

        // ---------------- 大开关 ----------------
        void PowerClick()
        {
            if (proxyStarting) { ShowToast("正在启动代理，请稍候", Ui.Orange); return; }
            if (kernelUp) StopProxy(true);
            else StartProxy();
        }

        // ---------------- 下载测速：30 秒全速窗口，实时跳数字 ----------------
        static string MbText(double kb)
        {
            double mb = kb / 1024.0;
            if (mb >= 100) return mb.ToString("0");
            if (mb >= 10) return mb.ToString("0.0");
            return mb.ToString("0.00");
        }

        static string ByteText(long b)
        {
            double k = b / 1024.0;
            if (k >= 1024 * 1024) return (k / 1024 / 1024).ToString("0.00") + " GB";
            if (k >= 1024) return (k / 1024).ToString("0") + " MB";
            return Math.Round(k).ToString("0") + " KB";
        }

        void SpeedTestClick()
        {
            if (speedTesting) { if (liveFlag != null) { liveFlag.Stop = true; liveFlag.AbortAll(); } return; }   // 计途中再点一次 = 立刻停下看结果
            if (!kernelUp)
            {
                ShowToast("先启用代理再测速", Ui.Orange);
                return;
            }
            speedTesting = true;
            speedHold = false;
            stCur = 0; stAvg = 0; stBytes = 0; stSec = 0; stDelay = -1; stErr = "";
            stNode = currentNode ?? "";
            liveFlag = new Core.LiveFlag();
            btnSpeedTest.Enabled = true;              // 保持可点：再点一下就是「停止测速」
            btnSpeedTest.Text = "停止 15s";
            btnSpeedTest.Invalidate();
            if (lbSpeedRes != null) lbSpeedRes.Text = "";
            lbPowerHint.Text = "测速中：先测延迟，再连续下载 15 秒…";
            lbSpeedNum.Text = "0";
            lbSpeedNum.ForeColor = Ui.Sub;
            lbSpeedCap.Text = "MB/s · 下载测速";
            probingSpeed = true;      // 测速期间不让实时速度盖掉大数字
            int cp = ctrlPort, pp = port;
            string nd = stNode;
            Thread th = new Thread(delegate()
            {
                try
                {
                    stDelay = Core.GetDelay(cp, GROUP, 5000);
                    Safe(delegate { if (speedTesting) lbPowerHint.Text = "测速中：15 秒全速下载…"; });
                    long got; string er;
                    double avg = Core.MeasureSpeedLive(pp, 6, 15000, delegate(double kb, long by, int ms)
                    {
                        stCur = kb; stBytes = by; stSec = ms / 1000;
                        Safe(delegate { RenderSpeedTest(); });
                    }, out got, out er, liveFlag);
                    stAvg = avg; stBytes = got; stErr = er;
                }
                catch (Exception ex) { stErr = ex.Message; }
                finally
                {
                    speedTesting = false;
                    Safe(delegate { FinishSpeedTest(); });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void RenderSpeedTest()
        {
            if (!speedTesting) return;
            lbSpeedNum.Text = MbText(stCur);
            lbSpeedCap.Text = "MB/s · 下载测速 " + stSec + "s / 15s";
            btnSpeedTest.Text = "停止 " + stSec + "s";
            lbPowerHint.Text = "测速中 " + stSec + " 秒 · 已下载 " + ByteText(stBytes) + " · 当前 " + MbText(stCur) + " MB/s";
        }

        void FinishSpeedTest()
        {
            probingSpeed = false;
            btnSpeedTest.Enabled = true;
            btnSpeedTest.Text = "下载测速";
            btnSpeedTest.Invalidate();
            // 测速一结束就把大数字还给实时速度，结果只留一行小字贴在按钮左边
            speedHold = false;
            speedResetPending = true;      // 下一拍按真实流量重算，避免残留几千 KB/s 的测速尾巴
            if (lbSpeedCap != null) lbSpeedCap.Text = "KB/s · 实时速度";
            string nm = Ui.Clean(stNode);
            if (stAvg > 0.5)
            {
                if (lbSpeedRes != null)
                {
                    lbSpeedRes.ForeColor = Ui.Accent;
                    lbSpeedRes.Text = MbText(stAvg) + " MB/s · "
                        + (stDelay > 0 ? stDelay + " ms" : "—");
                }
                lbPowerHint.Text = (nm.Length > 0 ? nm + " 全速 " : "全速 ") + MbText(stAvg) + " MB/s · 延迟 "
                    + (stDelay > 0 ? stDelay + " ms" : "未测到") + " · 下载 " + ByteText(stBytes);
                ShowToast("测速完成 · " + MbText(stAvg) + " MB/s", Ui.Green);
                lastGoodSpeed = stAvg;
                lastGoodSpeedAt = DateTime.Now;      // 刚测过且很快，别马上又判它「偏慢」
            }
            else
            {
                if (lbSpeedRes != null) { lbSpeedRes.ForeColor = Ui.Sub; lbSpeedRes.Text = "测速失败"; }
                lbPowerHint.Text = "测速没跑出速度，可能节点不通或当前网络太差"
                    + (stErr.Length > 0 ? "（" + stErr + "）" : "");
                ShowToast("测速失败", Ui.Orange);
            }
        }

        void UpdatePower()
        {
            Safe(delegate
            {
                if (btnPower == null) return;
                if (proxyStarting)
                {
                    btnPower.Enabled = false;
                    btnPower.Text = "启动中…";
                    btnPower.Style = PillButton.Kind.Gray;
                }
                else if (kernelUp)
                {
                    btnPower.Enabled = true;
                    btnPower.Text = "停止代理";
                    btnPower.Style = PillButton.Kind.Danger;
                    lbPowerHint.Text = "代理已开启 · 运行中自动监测并切换到最快节点";
                }
                else
                {
                    // 抓取/测速时也允许开代理，先用现有节点连上，新节点测完会自动补进来
                    btnPower.Enabled = true;
                    btnPower.Text = "启用代理";
                    btnPower.Style = PillButton.Kind.Primary;
                    speedHold = false;
                    if (lbSpeedCap != null) lbSpeedCap.Text = "KB/s · 实时速度";
                    lbPowerHint.Text = fetching
                        ? "正在获取并测速节点，现在也能开代理 · 先用已测出的最快节点"
                        : "";
                }
                btnPower.Invalidate();
            });
        }

        // ---------------- 手机订阅链接 ----------------
        string RegionOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            foreach (Node n in nodes)
            {
                if (n.Name != name) continue;
                string c = CnName(CountryOf(n));
                string city;
                if (cityOf.TryGetValue(n.Server, out city) && city != null && city.Length > 0 && city != "—")
                    return c + " · " + city;
                return c;
            }
            return "";
        }

        void SetSubUrl(string url, string note)
        {
            if (url == null) url = "";
            subUrl = url;
            subNote = note == null ? "" : note;
            if (txtSubUrl == null) return;
            txtSubUrl.Text = subUrl.Length > 0 ? subUrl : "完成一次拉取后自动生成，可复制到手机 Clash 导入";
            if (btnCopySub != null) btnCopySub.Enabled = subUrl.Length > 0;
            if (lbSubNote != null)
            {
                lbSubNote.Text = subUrl.Length > 0
                    ? (subNote + " · 复制后粘贴到手机 Clash 的「配置 → 从 URL 导入」")
                    : "每次拉取测速完成后会自动生成一条订阅链接，手机上用 Clash 从 URL 导入即可。";
            }
        }

        void CopySub()
        {
            if (subUrl.Length == 0) { ShowToast("还没有订阅链接，先点「获取免费节点」", Ui.Orange); return; }
            try
            {
                Clipboard.SetText(subUrl);
                ShowToast("已复制，手机 Clash 用「从 URL 导入」粘贴", Ui.Green);
            }
            catch (Exception ex) { ShowToast("复制失败：" + ex.Message, Ui.Red); }
        }

        // 用当前可用节点生成一份配置并上传，得到一个手机可导入的订阅链接
        void PublishSubscription()
        {
            try
            {
                if (nodes.Count == 0) return;
                Safe(delegate { if (lbSubNote != null) lbSubNote.Text = "正在生成订阅链接…"; });
                string cfg = SubServer.Build(nodes);
                string sp = Path.Combine(Core.DataDir, "subscribe.yaml");
                File.WriteAllText(sp, cfg, new UTF8Encoding(false));
                string note;
                string url = Core.UploadSubscription(sp, out note);
                if (url.Length == 0)
                {
                    // 公网上传失败时兜底：开本机局域网订阅（手机和电脑同一个 Wi-Fi 就能导入）
                    try
                    {
                        SubServer.SetPayload(cfg);
                        SubServer.Start();
                    }
                    catch (Exception ex) { Core.Log("局域网订阅启动失败: " + ex.Message); }
                    if (SubServer.Running)
                    {
                        url = SubServer.Url;
                        note = "公网链接生成失败，已切到局域网订阅（手机连同一个 Wi-Fi 可导入）";
                    }
                }
                try
                {
                    File.WriteAllText(Path.Combine(Core.DataDir, "subscribe.txt"), url + "\r\n" + note, Encoding.UTF8);
                }
                catch { }
                Safe(delegate
                {
                    SetSubUrl(url, note);
                    if (url.Length > 0) ShowToast("订阅链接已生成，可在「获取」页一键复制", Ui.Green);
                    else ShowToast("订阅链接生成失败，可点「重新生成」再试", Ui.Red);
                });
            }
            catch (Exception ex) { Core.Log("生成订阅链接失败: " + ex.Message); }
        }

        void LoadMeta()
        {
            try
            {
                string f = Path.Combine(Core.DataDir, "last-fetch.txt");
                if (File.Exists(f))
                {
                    DateTime dt;
                    if (DateTime.TryParse(File.ReadAllText(f).Trim(), out dt)) lastFetch = dt;
                }
                string s = Path.Combine(Core.DataDir, "subscribe.txt");
                if (File.Exists(s))
                {
                    string[] ls = File.ReadAllLines(s);
                    string u0 = ls.Length > 0 ? ls[0].Trim() : "";
                    // 局域网订阅地址只在本次运行有效（程序退出服务就没了），而且换 Wi-Fi 后 IP 也会变，
                    // 所以启动时不把这类地址恢复出来，免得显示一条死链接、复制到手机导入必失败
                    if (u0.Length > 8 && !Core.IsLanUrl(u0))
                        SetSubUrl(u0, ls.Length > 1 ? ls[1].Trim() : "");
                    else if (u0.Length > 8)
                        Core.Log("忽略上次的局域网订阅地址（仅程序运行期间有效）: " + u0);
                }
            }
            catch (Exception ex) { Core.Log("读取本地记录失败: " + ex.Message); }
        }

        // ---------------- 优先连接地区 ----------------
        // 只列免费节点里常见的地区：既能覆盖绝大多数线路，又不至于在列表里翻半天
        static readonly string[] PreferCodes = new string[] {
            "", "US", "JP", "SG", "HK", "TW", "KR", "DE", "GB", "NL", "CA", "FR", "AU", "RU", "TR", "IN" };

        static string PreferLabel(string code)
        {
            if (code == null || code.Length == 0) return "不限 · 全球最快";
            return CnName(code);
        }

        static string PreferCodeAt(int idx)
        {
            if (idx < 0 || idx >= PreferCodes.Length) return "";
            return PreferCodes[idx];
        }

        void SyncPreferBox()
        {
            if (selPrefer == null) return;
            int idx = Array.IndexOf(PreferCodes, set.PreferCountry == null ? "" : set.PreferCountry);
            if (idx < 0) idx = 0;
            if (selPrefer.SelectedIndex == idx) return;
            syncPreferBusy = true;
            try { selPrefer.SelectedIndex = idx; }
            finally { syncPreferBusy = false; }
        }

        // 按「优先地区」挑最快节点并切过去；quiet=true 时只切不弹提示（启动自动选择用）
        bool SwitchToPreferRegion(bool quiet)
        {
            string want = set.PreferCountry == null ? "" : set.PreferCountry;
            Node best = null;
            foreach (Node n in nodes)
            {
                if (want.Length > 0 && CountryOf(n) != want) continue;
                if (best == null) { best = n; continue; }
                if (n.SpeedKB > best.SpeedKB) best = n;
                else if (n.SpeedKB == best.SpeedKB && n.Delay > 0 && (best.Delay <= 0 || n.Delay < best.Delay)) best = n;
            }
            if (best == null) return false;
            if (!Core.SwitchNode(ctrlPort, GROUP, best.Name, "np")) return false;
            currentNode = best.Name;
            preferredNode = best.Name;
            string label = want.Length == 0 ? "全球最快" : CnName(want) + " 最快";
            SetHeroNode(best.Name, true, "127.0.0.1:" + port + " · " + label);
            SetDelay(best.Delay);
            if (!quiet)
            {
                Status("已按优先地区切到 " + label + "节点 " + Ui.Clean(best.Name), OK);
                ShowToast("已切到 " + Ui.Clean(best.Name) + " · " + label, Ui.Accent);
            }
            Core.Log("优先地区选择: " + best.Name + "（" + label + "）");
            return true;
        }

        // ---------------- 地区分组 ----------------
        string CountryOf(Node n)
        {
            if (n == null || n.Name == null) return "其他";
            string s = n.Name;
            int i = s.IndexOf('-');
            if (i > 0) s = s.Substring(0, i);
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (char ch in s)
            {
                if (ch < 128) b.Append(ch);
            }
            s = b.ToString().Trim();
            if (s.Length == 0) return "其他";
            if (s.Length == 2 && s[0] >= 'A' && s[0] <= 'Z' && s[1] >= 'A' && s[1] <= 'Z') return s;
            // 名字还没按国家改名前（比如刚拉下来的源），先从名称里的国家关键词认一遍，别一律显示「其他」
            string guess = CountryFromName(n.Name);
            if (guess.Length == 2) return guess;
            return "其他";
        }

        /// <summary>节点城市（ip-api 查到的英文城市名），没有就返回空串</summary>
        string CityOf(Node n)
        {
            if (n == null || n.Server == null) return "";
            string c;
            if (cityOf.TryGetValue(n.Server, out c) && c != null) return c;
            return "";
        }

        static readonly string[,] CNMAP = new string[,] {
            {"DE","德国"},{"US","美国"},{"BR","巴西"},{"NL","荷兰"},{"GB","英国"},{"FR","法国"},
            {"JP","日本"},{"SG","新加坡"},{"HK","香港"},{"TW","台湾"},{"KR","韩国"},{"CA","加拿大"},
            {"AU","澳大利亚"},{"RU","俄罗斯"},{"IN","印度"},{"TR","土耳其"},{"IT","意大利"},
            {"ES","西班牙"},{"SE","瑞典"},{"CH","瑞士"},{"AT","奥地利"},{"PL","波兰"},{"FI","芬兰"},
            {"NO","挪威"},{"DK","丹麦"},{"IE","爱尔兰"},{"BE","比利时"},{"CZ","捷克"},{"UA","乌克兰"},
            {"VN","越南"},{"TH","泰国"},{"MY","马来西亚"},{"ID","印尼"},{"PH","菲律宾"},
            {"AE","阿联酋"},{"IL","以色列"},{"IR","伊朗"},{"MX","墨西哥"},{"AR","阿根廷"},
            {"CL","智利"},{"ZA","南非"},{"EG","埃及"},{"NG","尼日利亚"},{"LT","立陶宛"},
            {"LV","拉脱维亚"},{"EE","爱沙尼亚"},{"RO","罗马尼亚"},{"HU","匈牙利"},{"BG","保加利亚"},
            {"XX","未知地区"},{"其他","其他"}
        };

        static string CnName(string code)
        {
            for (int i = 0; i < CNMAP.GetLength(0); i++)
                if (CNMAP[i, 0] == code) return CNMAP[i, 1];
            return code;
        }

        // 去掉名字里的表情符号/非 ASCII 字符，避免界面出现方框
        static string AsciiName(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (char ch in s)
            {
                if (ch < 128) b.Append(ch);
            }
            string r = b.ToString().Replace("  ", " ").Trim();
            return r.Length == 0 ? s : r;
        }

        List<string> CountryList()
        {
            Dictionary<string, int> map = new Dictionary<string, int>();
            List<string> order = new List<string>();
            foreach (Node n in nodes)
            {
                string c = CountryOf(n);
                if (!map.ContainsKey(c)) { map[c] = 0; order.Add(c); }
                map[c]++;
            }
            order.Sort(delegate(string a, string b) { return map[b].CompareTo(map[a]); });
            return order;
        }

        int CountOf(string code)
        {
            if (code == "全部") return nodes.Count;
            int k = 0;
            foreach (Node n in nodes) if (CountryOf(n) == code) k++;
            return k;
        }

        void FillCountries()
        {
            if (cardCountry == null) return;
            foreach (PillButton b in chipList) { cardCountry.Controls.Remove(b); b.Dispose(); }
            chipList.Clear();

            List<string> list = new List<string>();
            list.Add("全部");
            foreach (string c in CountryList())
            {
                if (list.Count >= 11) break;
                list.Add(c);
            }
            if (countrySel != "全部" && !list.Contains(countrySel)) countrySel = "全部";

            foreach (string c in list)
            {
                string code = c;
                PillButton b = new PillButton();
                b.Small = true;
                b.Radius = 10f;
                b.Text = code == "全部" ? ("全部地区  " + nodes.Count) : (CnName(code) + "  " + CountOf(code));
                b.Style = (code == countrySel) ? PillButton.Kind.Primary : PillButton.Kind.Gray;
                b.Click += delegate { SelectCountry(code); };
                cardCountry.Controls.Add(b);
                chipList.Add(b);
            }
            LayoutAll();
        }

        void SelectCountry(string code)
        {
            countrySel = code;
            FillList();
            UpdateFetchStat();
            AutoPickCountry(code);
        }

        void AutoPickCountry(string code)
        {
            Node best = null;
            foreach (Node n in nodes)
            {
                if (code != "全部" && CountryOf(n) != code) continue;
                if (best == null) { best = n; continue; }
                if (n.SpeedKB > best.SpeedKB) best = n;
                else if (n.SpeedKB == best.SpeedKB && n.Delay > 0 && (best.Delay <= 0 || n.Delay < best.Delay)) best = n;
            }
            if (best == null) return;
            string label = code == "全部" ? "全局最快" : (CnName(code) + " 最快");
            preferredNode = best.Name;
            if (kernelUp)
            {
                if (Core.SwitchNode(ctrlPort, GROUP, best.Name, "np"))
                {
                    currentNode = best.Name;
                    SetHeroNode(best.Name, true, "127.0.0.1:" + port + " · " + label);
                    SetDelay(best.Delay);
                    Status("已切换到 " + label + "节点 " + best.Name, OK);
                    ShowToast("已切换到 " + best.Name + " · " + label, Ui.Accent);
                    Core.Log("按地区切换: " + best.Name + "（" + label + "）");
                    FillList();
                }
            }
            else
            {
                currentNode = best.Name;
                SetHeroNode(best.Name, false, "已选定 " + label + "节点 · 点「启用代理」开始连接");
                SetDelay(best.Delay);
                ShowToast("已选定 " + best.Name + " · " + label, Ui.Accent);
                FillList();
            }
        }

        // ---------------- 手机订阅 ----------------
        void RefreshSub()
        {
            try
            {
                SubServer.SetPayload(SubServer.Build(nodes));
                if (subUrl.Length > 0) { SetSubUrl(subUrl, subNote); return; }
                if (nodes.Count == 0) { SetSubUrl("", "还没有节点"); return; }
                SetSubUrl("", "点「重新生成」上传一条外网订阅链接（72 小时有效）");
            }
            catch (Exception ex) { Core.Log("生成订阅失败: " + ex.Message); }
        }

        // ---------------- 获取计时与完成报告 ----------------
        DateTime fetchStartAt = DateTime.MinValue;   // 点「获取免费节点」那一刻
        int lastFetchSec = 0;                        // 上一轮总用时（秒）
        string fetchReport = "";                     // 上一轮完成的报告（追加进下方日志滚动区）

        static string MmSs(int sec)
        {
            if (sec < 0) sec = 0;
            return (sec / 60).ToString("00") + ":" + (sec % 60).ToString("00");
        }

        /// <summary>每秒刷一次：跑着显示「已用 分:秒」，跑完停在「用时 分:秒」并挂出完成报告。</summary>
        void TickFetchClock()
        {
            try
            {
                if (lbFetchTimer != null && !lbFetchTimer.IsDisposed)
                {
                    if (fetching && fetchStartAt != DateTime.MinValue)
                        lbFetchTimer.Text = "已用 " + MmSs((int)DateTime.Now.Subtract(fetchStartAt).TotalSeconds);
                    else if (lastFetchSec > 0)
                        lbFetchTimer.Text = "用时 " + MmSs(lastFetchSec);
                    else
                        lbFetchTimer.Text = "";
                }
            }
            catch { }
        }

        void UpdateFetchStat()
        {
            if (lbFetchStat == null) return;
            double best = 0;
            Node bn = null;
            foreach (Node n in nodes) if (n.SpeedKB > best) { best = n.SpeedKB; bn = n; }
            string s = "可用节点 " + nodes.Count;
            if (nodes.Count > 0) s += " · " + CountryList().Count + " 个地区";
            s += " · 最快 " + (bn == null ? "—" : Math.Round(best) + " KB/s");
            lbFetchStat.Text = s;
            if (lbNavFoot != null)
                lbNavFoot.Text = "节点 " + nodes.Count + " 个\n自动切换 " + (autoSwitch ? "开" : "关") + (autoFollow ? " · 自动选择" : "");
        }

        // ---------------- 布局 ----------------
        /// <summary>刷新「快速 / 完全」两个胶囊的选中态，并把方案说明写进卡片文案（耗时与产出都说清楚）。</summary>
        /// <summary>切换获取筛选模式（快速 / 完全）。获取或测速进行中直接拒绝：中途切会重建内核，本轮握手几乎全废（实测 375 个候选只剩 1 个）。</summary>
        // ---------------- 内置免费源：卡片摘要 / 在线更新 / 全部列表 ----------------
        void RefreshPoolCard()
        {
            if (lbPoolSum == null) return;
            Core.EnsurePools();
            int ok = 0, tried = 0;
            List<string> okNames = new List<string>();
            foreach (Core.SrcState s in Core.SrcStates)
            {
                if (s.Tried) tried++;
                if (s.Ok)
                {
                    ok++;
                    if (!s.Extra && okNames.Count < 5) okNames.Add(Core.ShortSourceName(s.Url));
                }
            }
            string sum = "内置 " + Core.BuiltinSources.Count + " 个 · 备用 " + Core.ExtraPool.Count + " 个";
            sum += tried > 0 ? (" · 可用 " + ok + " 个") : " · 还没体检";
            if (Core.SrcCheckedAt != "") sum += " · 体检 " + Core.SrcCheckedAt;
            if (Core.SrcCloudAt != "") sum += " · 云端版 " + Core.SrcCloudAt;
            lbPoolSum.Text = sum;
            lbPoolChips.Text = okNames.Count == 0
                ? "还没体检，点「查看全部」看每个源的地址和状态 ›"
                : (string.Join(" · ", okNames.ToArray()) + (ok > okNames.Count ? ("  等 " + ok + " 个可用 ›") : "  ›"));
        }

        void DoUpdateSources()
        {
            if (btnPoolUpd == null || !btnPoolUpd.Enabled) return;
            btnPoolUpd.Enabled = false;
            btnPoolUpd.Text = "更新中";
            lbPoolSum.Text = "正在从云端拉取最新源清单…";
            Thread t = new Thread(new ThreadStart(delegate
            {
                string r = Core.UpdateCloudSources();
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        btnPoolUpd.Enabled = true;
                        btnPoolUpd.Text = "更新源";
                        RefreshPoolCard();
                        ShowToast(r, r.StartsWith("源已更新") ? Ui.Green : Ui.Orange);
                    });
                }
                catch { }
            }));
            t.IsBackground = true;
            t.Start();
        }

        void ShowSourcePool()
        {
            Core.EnsurePools();
            Form f = new Form();
            f.FormBorderStyle = FormBorderStyle.None;
            f.StartPosition = FormStartPosition.CenterParent;
            f.ShowInTaskbar = false;
            f.BackColor = Color.White;
            f.Font = Ui.F(9.5f, false);
            f.ClientSize = new Size(Ui.Z(660), Ui.Z(600));

            Label t = new Label();
            t.AutoSize = false;
            t.Text = "内置免费源";
            t.Font = Ui.F(13f, true);
            t.ForeColor = Ui.Txt;
            t.BackColor = Color.White;
            t.SetBounds(Ui.Z(24), Ui.Z(20), Ui.Z(400), Ui.Z(26));
            f.Controls.Add(t);

            int okN = 0;
            foreach (Core.SrcState s0 in Core.SrcStates) if (s0.Ok) okN++;
            string subTxt = "共 " + (Core.BuiltinSources.Count + Core.ExtraPool.Count) + " 个（内置 " + Core.BuiltinSources.Count
                + " · 备用 " + Core.ExtraPool.Count + "）";
            if (Core.SrcStates.Count > 0) subTxt += " · 本轮可用 " + okN + " 个" + (Core.SrcCheckedAt != "" ? " · 体检 " + Core.SrcCheckedAt : "");
            if (Core.SrcCloudAt != "") subTxt += " · 云端清单 " + Core.SrcCloudAt;
            Label sub = new Label();
            sub.AutoSize = false;
            sub.Text = subTxt;
            sub.Font = Ui.F(9f, false);
            sub.ForeColor = Ui.Sub;
            sub.BackColor = Color.White;
            sub.SetBounds(Ui.Z(24), Ui.Z(48), Ui.Z(610), Ui.Z(18));
            f.Controls.Add(sub);

            ListBox lb = new ListBox();
            lb.BorderStyle = BorderStyle.None;
            lb.DrawMode = DrawMode.OwnerDrawFixed;
            lb.ItemHeight = Ui.Z(36);
            lb.BackColor = Color.White;
            lb.ForeColor = Ui.Txt;
            lb.Font = Ui.F(9.5f, false);
            foreach (Core.SrcState s in Core.SrcStates) lb.Items.Add(s);
            if (lb.Items.Count == 0)
                foreach (string u in Core.BuiltinSources) { Core.SrcState st = new Core.SrcState(); st.Url = u; lb.Items.Add(st); }
            lb.SetBounds(Ui.Z(20), Ui.Z(76), Ui.Z(620), Ui.Z(410));
            lb.DrawItem += delegate (object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= lb.Items.Count) return;
                Core.SrcState s = (Core.SrcState)lb.Items[e.Index];
                bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                using (SolidBrush bg = new SolidBrush(sel ? Color.FromArgb(242, 242, 247) : Color.White))
                    e.Graphics.FillRectangle(bg, e.Bounds);
                Color dot = s.Ok ? Ui.Green : (s.Tried ? Color.FromArgb(198, 198, 200) : Color.FromArgb(214, 214, 216));
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (SolidBrush db = new SolidBrush(dot))
                    e.Graphics.FillEllipse(db, e.Bounds.X + Ui.Z(4), e.Bounds.Y + e.Bounds.Height / 2 - Ui.Z(4), Ui.Z(8), Ui.Z(8));
                string name = Core.ShortSourceName(s.Url);
                string tag = s.Ok ? "可用" : (s.Tried ? "没连上" : "未测");
                int tw = Ui.Z(78);
                Rectangle tr = new Rectangle(e.Bounds.Right - tw - Ui.Z(6), e.Bounds.Y, tw, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, tag, Ui.F(9f, false), tr,
                    s.Ok ? Ui.Green : Ui.Sub, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                Rectangle nr = new Rectangle(e.Bounds.X + Ui.Z(18), e.Bounds.Y, e.Bounds.Width - Ui.Z(18) - tw - Ui.Z(12), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, name + (s.Extra ? "   (备用)" : ""), Ui.F(9.5f, false), nr,
                    Ui.Txt, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                using (Pen pen = new Pen(Color.FromArgb(240, 240, 242)))
                    e.Graphics.DrawLine(pen, e.Bounds.X + Ui.Z(18), e.Bounds.Bottom - 1, e.Bounds.Right - Ui.Z(6), e.Bounds.Bottom - 1);
            };
            f.Controls.Add(lb);

            Label tip = new Label();
            tip.AutoSize = false;
            tip.Text = "清单存在本地 sources-cloud.json，点「更新源」从 GitHub Pages 拉最新清单；换源只改那份 JSON，客户端不用重装。";
            tip.Font = Ui.F(8.5f, false);
            tip.ForeColor = Ui.Sub;
            tip.BackColor = Color.White;
            tip.SetBounds(Ui.Z(24), Ui.Z(494), Ui.Z(612), Ui.Z(34));
            f.Controls.Add(tip);

            PillButton upd = new PillButton();
            upd.Style = PillButton.Kind.Gray;
            upd.Text = "更新源";
            upd.SetBounds(Ui.Z(24), Ui.Z(534), Ui.Z(112), Ui.Z(40));
            upd.Click += delegate
            {
                upd.Enabled = false; upd.Text = "更新中";
                Thread th = new Thread(new ThreadStart(delegate
                {
                    string r = Core.UpdateCloudSources();
                    try
                    {
                        f.BeginInvoke((MethodInvoker)delegate
                        {
                            upd.Enabled = true; upd.Text = "更新源";
                            lb.Items.Clear();
                            foreach (Core.SrcState s in Core.SrcStates) lb.Items.Add(s);
                            if (lb.Items.Count == 0)
                                foreach (string u in Core.BuiltinSources) { Core.SrcState st = new Core.SrcState(); st.Url = u; lb.Items.Add(st); }
                            RefreshPoolCard();
                            ShowToast(r, r.StartsWith("源已更新") ? Ui.Green : Ui.Orange);
                        });
                    }
                    catch { }
                }));
                th.IsBackground = true;
                th.Start();
            };
            f.Controls.Add(upd);

            PillButton close = new PillButton();
            close.Style = PillButton.Kind.Primary;
            close.Text = "关闭";
            close.SetBounds(Ui.Z(524), Ui.Z(534), Ui.Z(112), Ui.Z(40));
            close.Click += delegate { f.Close(); };
            f.Controls.Add(close);

            f.ShowDialog(this);
        }

        void SetFetchMode(bool full)
        {
            if (BusyPublic)
            {
                Core.Log("获取进行中，忽略筛选模式切换（避免打断本轮测速）");
                ShowToast("获取进行中，本轮完成后才能切换筛选模式", Ui.Orange);
                return;
            }
            if (set.FetchFull == full) return;
            set.FetchFull = full; SaveSet(); ApplyFetchMode();
            Core.Log(full ? "获取模式切换为：完全筛选" : "获取模式切换为：快速筛选");
            ShowToast(full ? "完全筛选 · 约 6～10 分钟，可用节点留得更多" : "快速筛选 · 约 1 分钟出结果", Ui.Accent);
        }

        void ApplyFetchMode()
        {
            bool full = set.FetchFull;
            if (segFetchQuick != null)
            {
                segFetchQuick.Style = full ? PillButton.Kind.Gray : PillButton.Kind.Primary;
                segFetchQuick.Invalidate();
            }
            if (segFetchFull != null)
            {
                segFetchFull.Style = full ? PillButton.Kind.Primary : PillButton.Kind.Gray;
                segFetchFull.Invalidate();
            }
            if (lbFetchTip != null)
            {
                lbFetchTip.Text = full
                    ? "完全筛选（默认）：候选池 1800 个，端口复测 2.2 秒、粗筛 1.5 MB、精测 3 路并行 2 条连接 6 MB，前 12 名再独占带宽复测一轮，并逐个验证网页能否打开。通常 6～10 分钟，可用节点留得更多。"
                    : "快速筛选：候选池 900 个，端口 1.5 秒、粗筛 1 MB、精测 4 MB，通常 1～2 分钟出结果，适合马上要能用的节点。";
            }
        }

        void LayoutClash(int w, int h)
        {
            int pad = Z(14);
            int cw0 = w - pad;

            // 窗口按钮
            int bwid = Z(46), bhei = Z(32);
            btnWinClose.SetBounds(w - bwid, Z(0), bwid, bhei);
            btnWinMax.SetBounds(w - bwid * 2, Z(0), bwid, bhei);
            btnWinMin.SetBounds(w - bwid * 3, Z(0), bwid, bhei);
            btnWinClose.BringToFront(); btnWinMax.BringToFront(); btnWinMin.BringToFront();

            // 侧边导航
            cardNav.SetBounds(pad, Z(44), NAVW, h - Z(44) - pad);
            // logo 与「免费节点 · 自动筛选」原本压在一起：logo 缩到 36 并上移，标语单独占一行 14px
            logoNav.SetBounds(Z(14), Z(11), Z(36), Z(36));
            lbBrand.SetBounds(Z(58), Z(13), NAVW - Z(68), Z(26));
            lbNavCap.SetBounds(Z(14), Z(52), NAVW - Z(10), Z(20));
            int ny = Z(72), nw = NAVW - Z(24), nh = Z(42);
            navHome.SetBounds(Z(12), ny, nw, nh);
            navNodes.SetBounds(Z(12), ny + Z(50), nw, nh);
            navFetch.SetBounds(Z(12), ny + Z(100), nw, nh);
            navSet.SetBounds(Z(12), ny + Z(150), nw, nh);
            navVip.SetBounds(Z(12), ny + Z(200), nw, nh);
            PlaceDot();
            lbNavFoot.SetBounds(Z(16), cardNav.Height - Z(58), NAVW - Z(28), Z(44));
            lbNavFetch.SetBounds(Z(16), cardNav.Height - Z(96), NAVW - Z(28), Z(20));
            pbNav.SetBounds(Z(16), cardNav.Height - Z(72), NAVW - Z(28), Z(6));
            navHome.Style = page == 0 ? PillButton.Kind.NavOn : PillButton.Kind.Nav;
            navNodes.Style = page == 1 ? PillButton.Kind.NavOn : PillButton.Kind.Nav;
            navFetch.Style = page == 2 ? PillButton.Kind.NavOn : PillButton.Kind.Nav;
            navSet.Style = page == 3 ? PillButton.Kind.NavOn : PillButton.Kind.Nav;
            navVip.Style = page == 4 ? PillButton.Kind.NavOn : PillButton.Kind.Nav;
            PlaceDot();   // 选中/未选中字号不同，文字宽度会变，红点跟着重算

            int x0 = pad + NAVW + Z(12);
            int cw = w - x0 - pad;
            if (cw < 260) return;

            bool p0 = page == 0, p1 = page == 1, p2 = page == 2, p3 = page == 3, p4 = page == 4;

            // 各页可见性
            cardHero.Visible = p0;
            cardS1.Visible = p0; cardS2.Visible = p0; cardS3.Visible = p0;
            cardCountry.Visible = p1;
            cardList.Visible = p0 || p1;
            cardFetch.Visible = p2;
            cardSub.Visible = p2;
            cardSrc.Visible = p2;   // 以前漏了这句：不在获取页时这张卡还留在左上角，压着侧栏
            if (cardPool != null) cardPool.Visible = p2;   // 同一类漏项：内置免费源卡也只在获取页出现
            cardBar.Visible = p3;
            lbStatus.Visible = p2; pb.Visible = p2; lbProgress.Visible = p2; lbFetchPct.Visible = p2;
            cardLog.Visible = p2;
            cardInv.Visible = invOpen && (p0 || p1);
            if (cardChatAlert != null) cardChatAlert.Visible = p0 && ChatAlertOn();

            if (p0)
            {
                int topY = Z(44);
                if (cardChatAlert != null && cardChatAlert.Visible)
                {
                    cardChatAlert.SetBounds(x0, Z(44), cw, Z(56));
                    LayoutChatAlert(cw);
                    topY = Z(44) + Z(56) + Z(12);
                }
                cardHero.SetBounds(x0, topY, cw, Z(224));   // 底部多留 8px：测速按钮不再贴着卡片下边缘
                chipState.SetBounds(Z(24), Z(16), Z(96), Z(26));
                // 节点名按实际字体量高度往下排，避免高 DPI 或长名字时和下面那行地区信息压在一起
                int nameH = Math.Max(Z(34), TextRenderer.MeasureText("US-01 国", lbNode.Font).Height + Z(6));
                lbNode.SetBounds(Z(24), Z(46), cw - Z(330), nameH);
                int sy = Z(46) + nameH + Z(2);
                lbSub.SetBounds(Z(24), sy, cw - Z(330), Z(18));
                int by = sy + Z(18) + Z(12);
                btnPower.SetBounds(Z(24), by, Z(236), Z(56));
                // 免费版：按钮正下方一行就是额度（本次剩多少、今天还能获取几次），
                // 常规提示顺延到下一行，两行都留够行高，不挤在一起
                bool freeRow = Vip.EnforceFreeLimits && !Vip.IsVip;
                lbFreeHint.Visible = freeRow;
                lbFreeHint.SetBounds(Z(24), by + Z(62), cw - Z(60), Z(18));
                lbPowerHint.SetBounds(Z(24), freeRow ? by + Z(80) : by + Z(62), cw - Z(60), Z(18));
                // 优先地区下拉放在大开关右边，标签与按钮顶部对齐、输入框与按钮底部对齐
                int pfx = Z(24) + Z(236) + Z(28);
                int pfw = Math.Min(Z(190), Math.Max(Z(132), cw - Z(292) - pfx - Z(12)));
                lbPreferCap.SetBounds(pfx, by + Z(2), pfw, Z(18));
                selPrefer.SetBounds(pfx, by + Z(23), pfw, Z(31));
                // 窗口拉窄时，速度块整体右移，避免被「优先连接地区」下拉压住
                int sx = Math.Max(cw - Z(292), pfx + pfw + Z(14));
                int sw2 = Math.Max(Z(150), cw - sx - Z(24));   // 右侧和左边 24px 内边距对齐，大数字与按钮不再贴着卡片边缘
                lbSpeedNum.SetBounds(sx, Z(8), sw2, Z(64));
                lbSpeedCap.SetBounds(sx, Z(74), sw2, Z(16));
                lbSparkCap.SetBounds(sx, Z(84), sw2, Z(18));
                lbSparkCap.Visible = false;
                // 曲线压到 74 高，下面 10px 间隔放「下载测速」，和速度大数字同一条视觉轴
                spark.SetBounds(sx, Z(94), sw2, Z(74));
                // 「下载测速」收成右侧小胶囊，左边留给测速结果；大数字只显示实时速度
                int sbw = Math.Min(Z(104), sw2);
                btnSpeedTest.SetBounds(sx + sw2 - sbw, Z(174), sbw, Z(30));
                btnSpeedTest.BringToFront();
                lbSpeedRes.SetBounds(sx, Z(174), Math.Max(Z(60), sw2 - sbw - Z(10)), Z(30));
                lbSpeedRes.BringToFront();

                int gap = Z(12);
                int gy = topY + Z(224) + Z(12);
                int gw = (cw - gap * 2) / 3;
                cardS1.SetBounds(x0, gy, gw, Z(86));
                cardS2.SetBounds(x0 + gw + gap, gy, gw, Z(86));
                cardS3.SetBounds(x0 + (gw + gap) * 2, gy, gw, Z(86));
                for (int i = 0; i < 3; i++)
                {
                    Card c = i == 0 ? cardS1 : (i == 1 ? cardS2 : cardS3);
                    Label cap = i == 0 ? lbS1Cap : (i == 1 ? lbS2Cap : lbS3Cap);
                    Label val = i == 0 ? lbS1Val : (i == 1 ? lbS2Val : lbS3Val);
                    cap.SetBounds(Z(18), Z(12), gw - Z(36), Z(20));
                    val.SetBounds(Z(18), Z(34), gw - Z(36), Z(34));
                    c.Invalidate();
                }

                int lt = gy + Z(86) + Z(12);
                cardList.SetBounds(x0, lt, cw, Math.Max(Z(160), h - pad - lt));
                LayoutListInner(cw);
            }
            else if (p1)
            {
                cardCountry.SetBounds(x0, Z(44), cw, Z(104));
                LayoutChips(cw);
                int lt = Z(156);
                cardList.SetBounds(x0, lt, cw, Math.Max(Z(160), h - pad - lt));
                LayoutListInner(cw);
            }
            else if (p2)
            {
                // 获取页三张卡（获取 / 手机订阅 / 自定义源）统一 18px 内边距、统一 12px 间距，从左到右对齐
                cardFetch.SetBounds(x0, Z(44), cw, Z(216));
                lbFetchTitle.SetBounds(Z(18), Z(16), Z(260), Z(26));
                btnFetchBig.SetBounds(Z(18), Z(52), Z(210), Z(58));
                lbFetchTip.SetBounds(Z(246), Z(56), cw - Z(264), Z(54));
                lbFetchStat.SetBounds(Z(18), Z(114), cw - Z(36) - Z(112), Z(24));
                lbFetchTimer.SetBounds(cw - Z(18) - Z(104), Z(114), Z(104), Z(24));
                
                // 模式胶囊贴在卡片标题行右端，和标题同一基线
                int segW = Math.Max(Z(74), Z(78));
                segFetchFull.SetBounds(cw - Z(18) - segW, Z(14), segW, Z(26));
                segFetchQuick.SetBounds(cw - Z(18) - segW * 2 - Z(8), Z(14), segW, Z(26));
                pb.Gradient = true;
                pb.SetBounds(x0 + Z(18), Z(44) + Z(150), cw - Z(36) - Z(78), Z(12));
                lbFetchPct.SetBounds(x0 + cw - Z(18) - Z(68), Z(44) + Z(140), Z(68), Z(30));
                lbFetchPct.BackColor = Color.White;
                lbStatus.SetBounds(x0 + Z(18), Z(44) + Z(166), cw - Z(36), Z(22));
                lbProgress.SetBounds(x0 + Z(18), Z(44) + Z(188), cw - Z(36), Z(28));
                lbStatus.BackColor = Color.White;
                lbProgress.BackColor = Color.White;
                pb.BackColor = Color.White;

                cardSub.SetBounds(x0, Z(272), cw, Z(120));
                lbSubTitle.SetBounds(Z(18), Z(12), Z(320), Z(24));
                fieldSub.SetBounds(Z(18), Z(42), cw - Z(36) - Z(152), Z(34));
                txtSubUrl.SetBounds(Z(10), Z(9), Math.Max(Z(40), cw - Z(36) - Z(152) - Z(20)), Z(20));
                btnCopySub.SetBounds(cw - Z(18) - Z(140), Z(42), Z(140), Z(34));
                btnRegenSub.SetBounds(cw - Z(18) - Z(140), Z(82), Z(140), Z(28));
                lbSubNote.SetBounds(Z(18), Z(84), Math.Max(Z(120), cw - Z(36) - Z(152)), Z(26));

                cardSrc.SetBounds(x0, Z(404), cw, Z(104));
                lbSrcT.SetBounds(Z(18), Z(12), Z(220), Z(24));
                lbSrcNote2.SetBounds(Z(18), Z(36), Math.Max(Z(120), cw - Z(36)), Z(18));
                boxSrc.SetBounds(Z(18), Z(58), Math.Max(Z(80), cw - Z(36) - Z(96)), Z(34));
                txtSrcEdit.SetBounds(Z(10), Z(8), Math.Max(Z(40), cw - Z(36) - Z(96) - Z(20)), Z(18));
                btnSrcApply.SetBounds(cw - Z(18) - Z(88), Z(58), Z(88), Z(34));

                // 内置免费源：紧跟订阅源卡片，一行标题 + 一行统计 + 一行源名，右侧两个小胶囊
                cardPool.SetBounds(x0, Z(520), cw, Z(80));
                int pwAll = Z(92), pwUpd = Z(80);
                lbPoolT.SetBounds(Z(18), Z(10), Math.Max(Z(80), cw - Z(36) - pwAll - pwUpd - Z(16)), Z(24));
                btnPoolAll.SetBounds(cw - Z(18) - pwAll, Z(9), pwAll, Z(28));
                btnPoolUpd.SetBounds(cw - Z(18) - pwAll - Z(8) - pwUpd, Z(9), pwUpd, Z(28));
                lbPoolSum.SetBounds(Z(18), Z(36), cw - Z(36), Z(16));
                lbPoolChips.SetBounds(Z(18), Z(54), cw - Z(36), Z(18));

                int logY = Z(612);   // 四张卡按 216/120/104/80 + 12 间距依次排下来，日志卡从 612 起
                cardLog.SetBounds(x0, logY, cw, Math.Max(Z(96), h - pad - logY));
                txtLog.SetBounds(Z(18), Z(12), Math.Max(Z(10), cw - Z(36)), Math.Max(Z(30), h - pad - logY - Z(24)));
            }
            else if (p3)
            {
                int barH = Z(84);
                cardBar.SetBounds(x0, h - pad - barH, cw, barH);
                // 一律「文字按实测宽度 → 6px → 开关 → 24px」排，四组间距完全相同，不会出现某一格贴到上一个开关上
                int x = Z(18);
                int barY = Z(26), barHh = Z(30);
                lbPortTag.SetBounds(x, barY, Z(46), barHh); x += Z(50);
                fieldBox.SetBounds(x, barY, Z(78), barHh);
                txtPort.SetBounds(Z(9), Z(6), Z(60), Z(20));
                x += Z(96);
                Func<Label, int> lw = delegate (Label lb)
                {
                    if (lb == null) return Z(72);
                    return TextRenderer.MeasureText(lb.Text, lb.Font).Width + Z(2);
                };
                int wA = lw(labelAuto);
                labelAuto.SetBounds(x, barY, wA, barHh); x += wA + Z(6);
                swAuto.SetBounds(x, barY + Z(4), Z(50), Z(22)); x += Z(50) + Z(18);
                int wS = lw(labelSys);
                labelSys.SetBounds(x, barY, wS, barHh); x += wS + Z(6);
                swSys.SetBounds(x, barY + Z(4), Z(50), Z(22)); x += Z(50) + Z(18);
                if (labelBoot != null) { int wB = lw(labelBoot); labelBoot.SetBounds(x, barY, wB, barHh); x += wB + Z(6); }
                if (swBoot != null) swBoot.SetBounds(x, barY + Z(4), Z(50), Z(22));
            }

            // 会员页（第 5 页）排版在自己的 LayoutVip 里，这里统一调用：切走时它会把自己那几张卡收起来
            LayoutVip(x0, cw, h);

            toast.SetBounds((w - Z(380)) / 2, h - Z(128), Z(380), Z(48));
            toast.BringToFront();

            LayoutInventory();
            LayoutSettings();
            UpdateUpdDot();
            Invalidate();
        }

        void LayoutListInner(int cw)
        {
            // 工具栏按可用宽度从右往左排，窗口拉窄时先去掉「自动切换」文字、再压缩标题，不会互相压住
            // 首行所有控件的竖直中心统一到 Z(22)（排序胶囊 8+28/2），开关与文字才不会各偏一截
            int rowMid = Z(8) + Z(28) / 2;
            int right = cw - Z(22);
            if (btnRetest != null) { right -= Z(96); btnRetest.SetBounds(right, Z(8), Z(96), Z(28)); right -= Z(16); }
            btnSortSpeed.SetBounds(right - Z(74), Z(8), Z(74), Z(28)); right -= Z(74) + Z(8);
            btnSortDelay.SetBounds(right - Z(74), Z(8), Z(74), Z(28)); right -= Z(74) + Z(20);
            int swW = Z(44), swH = Z(19), lbW = Z(74);
            int switchX = right - swW;
            if (switchX < Z(210)) switchX = Z(210);
            if (swAutoList != null) swAutoList.SetBounds(switchX, rowMid - swH / 2, swW, swH);
            // 只有标题和「自动切换」都还有位置时才显示这行字，避免文字挤到开关上
            bool showLabel = (switchX - Z(8) - lbW) - Z(22) >= Z(120);
            if (labelAutoList != null)
            {
                labelAutoList.Visible = showLabel;
                if (showLabel) labelAutoList.SetBounds(switchX - Z(8) - lbW, Z(8), lbW, Z(28));
            }
            // 标题的右边界严格止于「自动切换」或开关左侧 12px，永不与开关重叠
            int titleRight = (showLabel ? switchX - Z(8) - lbW : switchX) - Z(12);
            int cntW = Math.Max(Z(90), titleRight - Z(22));
            // HIG typography › Conveying hierarchy：一张列表只需要一行主标题。
            // 标题只留「范围 + 节点数」，其余状态降到下面一行小字，标题就不会被省略成「…」。
            lbListCount.AutoEllipsis = true;      // 窗口被拉到极窄时保底，正常宽度下不会触发
            lbListCount.SetBounds(Z(22), Z(7), cntW, Z(22));
            if (lbListHint != null)
            {
                lbListHint.Visible = lbListHint.Text != null && lbListHint.Text.Length > 0;
                lbListHint.TextAlign = ContentAlignment.MiddleLeft;
                lbListHint.SetBounds(Z(22), Z(38), cw - Z(56), Z(18));
            }
            int lh = cardList.Height;
            nodeList.SetBounds(Z(8), Z(62), cw - Z(16), Math.Max(Z(60), lh - Z(72)));
        }

        void LayoutChips(int cw)
        {
            lbCountryCap.SetBounds(Z(18), Z(10), cw - Z(36), Z(20));
            int x = Z(18), y = Z(36), maxW = cw - Z(36), rowH = Z(34);
            foreach (PillButton b in chipList)
            {
                Size sz = TextRenderer.MeasureText(b.Text, b.Font);
                int bw = sz.Width + 26;
                if (x + bw > maxW && x > 18) { x = 18; y += rowH; }
                b.SetBounds(x, y, bw, Z(30));
                x += bw + 8;
            }
        }
    }
}






