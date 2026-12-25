using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NodePilot
{
    public partial class MainForm
    {
        // ---------------- 设置数据 ----------------
        public class Settings
        {
            public int MinSpeed = 120;        // 入选最低速度 KB/s
            public int TargetCount = 30;      // 保底可用节点数
            public int MaxKeep = 50;          // 最多保留节点数
            public int SwitchBelow = 130;     // 低于该速度就切换
            public int CheckSec = 12;         // 监测间隔（秒）
            public bool RemoveDead = true;    // 自动剔除失效节点
            public bool AutoFetch = false;    // 启动时自动拉取
            public bool AutoProxy = false;    // 启动时自动开代理
            public bool CloseToTray = true;    // 点关闭按钮最小化到托盘（默认开启）
            public string CustomSources = ""; // 自定义订阅源，一行一个（已移到「获取」页）
            public int Port = 7897;           // 本地代理端口
            public bool DailyFetch = true;    // 每天固定时间自动更新节点
            public int DailyHour = 20;        // 自动更新时刻（0-23）
            // ---- 分流规则 ----
            public string Mode = "rule";      // rule 规则分流 / global 全局走节点 / direct 全部直连
            public bool DomesticDirect = true; // 国内直连：国内站点与 App 不走代理
            public string Dns = "223.5.5.5,119.29.29.29"; // DNS 服务器，逗号分隔
            public bool Sniffer = true;       // 协议嗅探：让纯 IP 连接也能命中域名规则
            public string CustomRules = "";   // 自定义规则，一行一条，支持 DOMAIN-SUFFIX/DOMAIN/IP-CIDR 等
            // ---- 通用 ----
            public bool AllowLan = false;     // 允许局域网内的手机/车机共用本机代理
            public bool AutoStart = false;    // 开机自动启动
        }

        Settings set = new Settings();

        Card cardSet, secFilter, secRoute, secMisc;
        Label lbSetTitle, lbSetSub, lbSrcTitle, lbSrcHint;
        Label lbSecFilter, lbSecRoute, lbSecMisc;
        PillButton btnSetSave, btnSetReset, btnSetClose, btnSetCheck;
        PillButton btnModeRule, btnModeGlobal, btnModeDirect, btnGeoUpdate;
        Label[] setLabels;
        FieldBox[] setBoxes;
        TextBox[] setTexts;
        Label[] setUnits;
        Label[] swLabels;
        ToggleSwitch[] swBoxes;
        Label lbModeTitle, lbModeHint, lbDnsTitle, lbRulesTitle, lbRulesHint, lbPortHint, lbDailyTitle;
        Label lbDomestic, lbSniffer, lbLan, lbBoot, lbDaily;
        ToggleSwitch swDomestic, swSniffer, swLan, swAutoStart, swDaily, swAutoProxy, swCloseTray, swRemoveDead, swAutoFetch;
        FieldBox boxDns, boxRules, boxPort, boxDailyHour;
        TextBox txtDns, txtRules, txtPortSet, txtDailyHour;
        bool setOpen = false;

        void BuildSettingsUI()
        {
            cardSet = new Card();
            cardSet.Radius = 20f;
            cardSet.Visible = false;
            Controls.Add(cardSet);

            lbSetTitle = Mk("设置", 16f, true, Ui.Txt);
            cardSet.Controls.Add(lbSetTitle);

            lbSetSub = Mk("筛选门槛、自动切换与节点来源 · 每天 20:00 自动更新节点", 9f, false, Ui.Sub);
            cardSet.Controls.Add(lbSetSub);

            btnSetClose = new PillButton();
            btnSetClose.Text = "完成";
            btnSetClose.Style = PillButton.Kind.Plain;
            btnSetClose.Small = true;
            btnSetClose.Radius = 10f;
            btnSetClose.Click += delegate { SetPage(0); };
            cardSet.Controls.Add(btnSetClose);

            // 三个分区卡片，把原来一长串控件按用途分开放，找一项不用来回扫
            secFilter = new Card(); secFilter.Radius = 14f; cardSet.Controls.Add(secFilter);
            secRoute = new Card(); secRoute.Radius = 14f; cardSet.Controls.Add(secRoute);
            secMisc = new Card(); secMisc.Radius = 14f; cardSet.Controls.Add(secMisc);

            lbSecFilter = Mk("节点筛选", 10.5f, true, Ui.Txt); secFilter.Controls.Add(lbSecFilter);
            lbSecRoute = Mk("分流规则", 10.5f, true, Ui.Txt); secRoute.Controls.Add(lbSecRoute);
            lbSecMisc = Mk("通用", 10.5f, true, Ui.Txt); secMisc.Controls.Add(lbSecMisc);

            string[] names = new string[] { "最低速度门槛", "保底可用节点", "最多保留节点", "自动切换阈值", "检测间隔" };
            string[] units = new string[] { "KB/s", "个", "个", "KB/s", "秒" };
            setLabels = new Label[names.Length];
            setBoxes = new FieldBox[names.Length];
            setTexts = new TextBox[names.Length];
            setUnits = new Label[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                setLabels[i] = Mk(names[i], 9f, false, Ui.Txt);
                secFilter.Controls.Add(setLabels[i]);

                setBoxes[i] = new FieldBox();
                secFilter.Controls.Add(setBoxes[i]);

                setTexts[i] = new TextBox();
                setTexts[i].BorderStyle = BorderStyle.None;
                setTexts[i].TextAlign = HorizontalAlignment.Center;
                setTexts[i].BackColor = Color.FromArgb(242, 242, 247);
                setTexts[i].ForeColor = Ui.Txt;
                setTexts[i].Font = Ui.F(9.5f, false);
                setBoxes[i].Controls.Add(setTexts[i]);

                setUnits[i] = Mk(units[i], 8f, false, Ui.Sub);
                secFilter.Controls.Add(setUnits[i]);
            }

            string[] swNames = new string[] { "自动剔除失效节点", "启动时自动拉取测速", "启动时自动开代理", "关闭按钮最小化到托盘" };
            swLabels = new Label[4];
            swBoxes = new ToggleSwitch[4];
            for (int i = 0; i < 4; i++)
            {
                swLabels[i] = Mk(swNames[i], 9f, false, Ui.Txt);
                (i < 2 ? secFilter : secMisc).Controls.Add(swLabels[i]);
                swBoxes[i] = new ToggleSwitch();
                (i < 2 ? secFilter : secMisc).Controls.Add(swBoxes[i]);
            }
            swBoxes[0].Checked = set.RemoveDead;
            swBoxes[1].Checked = set.AutoFetch;
            swBoxes[2].Checked = set.AutoProxy;
            swBoxes[3].Checked = set.CloseToTray;

            // ---------------- 分流规则 ----------------
            lbModeTitle = Mk("代理模式", 9f, true, Ui.Txt);
            secRoute.Controls.Add(lbModeTitle);

            btnModeRule = ModePill("规则分流");
            btnModeGlobal = ModePill("全局代理");
            btnModeDirect = ModePill("全部直连");
            secRoute.Controls.Add(btnModeRule); secRoute.Controls.Add(btnModeGlobal); secRoute.Controls.Add(btnModeDirect);

            lbModeHint = Mk("规则分流：国内直连、国外走节点，日常用这个", 8.5f, false, Ui.Sub);
            secRoute.Controls.Add(lbModeHint);

            Label lbDomestic = Mk("国内直连", 9f, false, Ui.Txt);
            lbDomestic.Text = "国内直连（国内网站与 App 不走代理）";
            secRoute.Controls.Add(lbDomestic);
            this.lbDomestic = lbDomestic;
            swDomestic = new ToggleSwitch();
            secRoute.Controls.Add(swDomestic);

            Label lbDns = Mk("DNS 服务器", 9f, false, Ui.Txt);
            lbDns.Text = "DNS 服务器（逗号分隔，默认阿里 + 腾讯）";
            secRoute.Controls.Add(lbDns);
            lbDnsTitle = lbDns;

            boxDns = new FieldBox(); secRoute.Controls.Add(boxDns);
            txtDns = new TextBox();
            txtDns.BorderStyle = BorderStyle.None;
            txtDns.BackColor = Color.FromArgb(242, 242, 247);
            txtDns.ForeColor = Ui.Txt;
            txtDns.Font = Ui.F(9f, false);
            boxDns.Controls.Add(txtDns);

            Label lbSniffer = Mk("协议嗅探", 9f, false, Ui.Txt);
            lbSniffer.Text = "协议嗅探（让纯 IP 连接也能命中域名规则）";
            secRoute.Controls.Add(lbSniffer);
            this.lbSniffer = lbSniffer;
            swSniffer = new ToggleSwitch();
            secRoute.Controls.Add(swSniffer);

            lbRulesTitle = Mk("自定义规则", 9f, true, Ui.Txt);
            secRoute.Controls.Add(lbRulesTitle);

            btnGeoUpdate = new PillButton();
            btnGeoUpdate.Text = "更新分流库";
            btnGeoUpdate.Style = PillButton.Kind.Gray;
            btnGeoUpdate.Small = true;
            btnGeoUpdate.Radius = 10f;
            btnGeoUpdate.Click += delegate
            {
                ShowToast("正在后台更新分流数据库…", Ui.Accent);
                Thread t = new Thread(new ThreadStart(delegate
                {
                    string msg = Core.UpdateGeo();
                    Safe(delegate { ShowToast(msg, Ui.Green); Status(msg, OK); });
                }));
                t.IsBackground = true;
                t.Start();
            };
            secRoute.Controls.Add(btnGeoUpdate);

            lbRulesHint = Mk("一行一条，例：DOMAIN-SUFFIX,example.com,DIRECT ／ IP-CIDR,10.0.0.0/8,DIRECT", 8f, false, Ui.Sub);
            secRoute.Controls.Add(lbRulesHint);

            boxRules = new FieldBox(); secRoute.Controls.Add(boxRules);
            txtRules = new TextBox();
            txtRules.Multiline = true;
            txtRules.ScrollBars = ScrollBars.Vertical;
            txtRules.BorderStyle = BorderStyle.None;
            txtRules.BackColor = Color.FromArgb(242, 242, 247);
            txtRules.ForeColor = Ui.Txt;
            txtRules.Font = new Font("Consolas", 8.5F);
            txtRules.Leave += delegate { AutoApply(); };
            boxRules.Controls.Add(txtRules);

            // ---------------- 通用 ----------------
            lbPortHint = Mk("代理端口", 9f, false, Ui.Txt);
            secMisc.Controls.Add(lbPortHint);

            boxPort = new FieldBox(); secMisc.Controls.Add(boxPort);
            txtPortSet = new TextBox();
            txtPortSet.BorderStyle = BorderStyle.None;
            txtPortSet.TextAlign = HorizontalAlignment.Center;
            txtPortSet.BackColor = Color.FromArgb(242, 242, 247);
            txtPortSet.ForeColor = Ui.Txt;
            txtPortSet.Font = Ui.F(9.5f, false);
            txtPortSet.Leave += delegate { AutoApply(); };
            boxPort.Controls.Add(txtPortSet);

            Label lbLan = Mk("局域网共用", 9f, false, Ui.Txt);
            lbLan.Text = "允许局域网共用（手机/车机同 Wi-Fi 可用）";
            secMisc.Controls.Add(lbLan);
            this.lbLan = lbLan;
            swLan = new ToggleSwitch(); secMisc.Controls.Add(swLan);

            Label lbBoot = Mk("开机自启", 9f, false, Ui.Txt);
            lbBoot.Text = "开机自动启动 AirPort";
            secMisc.Controls.Add(lbBoot);
            this.lbBoot = lbBoot;
            swAutoStart = new ToggleSwitch(); secMisc.Controls.Add(swAutoStart);

            lbDailyTitle = Mk("每日自动更新", 9f, false, Ui.Txt);
            lbDailyTitle.Text = "每天定时更新节点";
            secMisc.Controls.Add(lbDailyTitle);
            lbDaily = lbDailyTitle;
            swDaily = new ToggleSwitch(); secMisc.Controls.Add(swDaily);

            boxDailyHour = new FieldBox(); secMisc.Controls.Add(boxDailyHour);
            txtDailyHour = new TextBox();
            txtDailyHour.BorderStyle = BorderStyle.None;
            txtDailyHour.TextAlign = HorizontalAlignment.Center;
            txtDailyHour.BackColor = Color.FromArgb(242, 242, 247);
            txtDailyHour.ForeColor = Ui.Txt;
            txtDailyHour.Font = Ui.F(9.5f, false);
            txtDailyHour.Leave += delegate { AutoApply(); };
            boxDailyHour.Controls.Add(txtDailyHour);

            btnSetSave = new PillButton();
            btnSetSave.Text = "保存设置";
            btnSetSave.Style = PillButton.Kind.Primary;
            btnSetSave.Radius = 11f;
            btnSetSave.Click += delegate { ApplySetFromUI(); };
            cardSet.Controls.Add(btnSetSave);

            btnSetReset = new PillButton();
            btnSetReset.Text = "恢复默认";
            btnSetReset.Style = PillButton.Kind.Gray;
            btnSetReset.Radius = 11f;
            btnSetReset.Click += delegate
            {
                set = new Settings();
                ApplySetToUI();
                SaveSet();
                Status("已恢复默认设置", SUB);
            };
            cardSet.Controls.Add(btnSetReset);

            btnSetCheck = new PillButton();
            btnSetCheck.Text = "体检并清理";
            btnSetCheck.Style = PillButton.Kind.Tinted;
            btnSetCheck.Radius = 11f;
            btnSetCheck.Click += delegate
            {
                if (!kernelUp) { ShowToast("请先启动代理再体检", Ui.Orange); return; }
                Thread t = new Thread(new ThreadStart(HealthCheck));
                t.IsBackground = true;
                t.Start();
            };
            cardSet.Controls.Add(btnSetCheck);

            // 任何一项改动立刻写盘：不用再关心有没有按到保存按钮，点关闭缩托盘也不会丢
            swDomestic.CheckedChanged += delegate { AutoApply(); };
            swSniffer.CheckedChanged += delegate { AutoApply(); };
            swLan.CheckedChanged += delegate { AutoApply(); };
            swAutoStart.CheckedChanged += delegate { AutoApply(); };
            swDaily.CheckedChanged += delegate { AutoApply(); };
            for (int i = 0; i < 4; i++) swBoxes[i].CheckedChanged += delegate { AutoApply(); };
            for (int i = 0; i < setTexts.Length; i++) setTexts[i].Leave += delegate { AutoApply(); };
        }

        PillButton ModePill(string text)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Style = PillButton.Kind.Gray;
            b.Radius = 11f;
            b.Small = true;
            b.Click += delegate { SetMode(text == "规则分流" ? "rule" : (text == "全局代理" ? "global" : "direct")); };
            return b;
        }

        void LayoutSettings()
        {
            if (cardSet == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w < 200) return;
            int SW = Math.Min(w - 60, 900);
            int SH = Math.Min(h - 110, 486);
            if (SW < 520) SW = w - 40;
            if (SH < 380) SH = h - 90;
            if (page == 3 && w > 700)
            {
                int side = 152, pd = 14;
                int x0 = pd + side + 12;
                SW = w - x0 - pd;
                SH = h - 44 - pd - 100;
                if (SH < 300) SH = 300;
                cardSet.SetBounds(x0, 44, SW, SH);
            }
            else
            {
                cardSet.SetBounds((w - SW) / 2, (h - SH) / 2, SW, SH);
            }

            int padX = 22, top = 16;
            lbSetTitle.SetBounds(padX, top, 180, 30);
            lbSetSub.SetBounds(padX, top + 30, Math.Max(160, SW - padX * 2 - 90), 20);
            btnSetClose.SetBounds(SW - padX - 70, top + 2, 70, 32);

            int by = SH - 48;
            int gap = 12;
            int y0 = top + 62;
            int leftW = (int)((SW - padX * 2 - gap) * 0.43);
            int rx = padX + leftW + gap;
            int rightW = SW - padX - rx;

            int filterH = 34 + 5 * 32 + 2 * 32 + 6;
            if (y0 + filterH + gap + 205 > by - 8) filterH = Math.Max(190, by - 8 - gap - 205 - y0);
            secFilter.SetBounds(padX, y0, leftW, filterH);
            secMisc.SetBounds(padX, y0 + filterH + gap, leftW, Math.Max(150, by - 8 - (y0 + filterH + gap)));
            secRoute.SetBounds(rx, y0, rightW, Math.Max(220, by - 8 - y0));

            // 节点筛选
            int fw = leftW;
            lbSecFilter.SetBounds(14, 8, 160, 22);
            int y = 34;
            for (int i = 0; i < setLabels.Length; i++)
            {
                setLabels[i].SetBounds(14, y, Math.Max(60, fw - 158), 28);
                setBoxes[i].SetBounds(fw - 140, y + 1, 64, 26);
                setTexts[i].SetBounds(6, 4, 52, 18);
                setUnits[i].SetBounds(fw - 72, y + 4, 60, 22);
                y += 32;
            }
            for (int i = 0; i < 2; i++)
            {
                swLabels[i].SetBounds(14, y + 4, Math.Max(60, fw - 92), 24);
                swBoxes[i].SetBounds(fw - 14 - 51, y + 1, 51, 29);
                y += 32;
            }

            // 通用
            int mw = leftW;
            lbSecMisc.SetBounds(14, 8, 120, 22);
            lbPortHint.SetBounds(14, 32, Math.Max(60, mw - 130), 26);
            boxPort.SetBounds(mw - 14 - 78, 32, 78, 26);
            txtPortSet.SetBounds(8, 4, 62, 18);
            int my = 62;
            SetRow(lbLan, swLan, 14, my, mw); my += 30;
            SetRow(lbBoot, swAutoStart, 14, my, mw); my += 30;
            SetRow(lbDaily, swDaily, 14, my, mw);
            // 时刻输入框摆在开关左边，别压住开关
            boxDailyHour.SetBounds(mw - 14 - 51 - 8 - 58, my + 2, 58, 24);
            txtDailyHour.SetBounds(6, 3, 44, 18);
            if (lbDaily != null) lbDaily.SetBounds(14, my + 4, Math.Max(40, mw - 92 - 66), 24);
            my += 30;
            SetRow(swLabels[2], swBoxes[2], 14, my, mw); my += 30;
            SetRow(swLabels[3], swBoxes[3], 14, my, mw); my += 30;

            // 分流规则
            int rw = rightW;
            lbSecRoute.SetBounds(14, 8, 160, 22);
            lbModeTitle.SetBounds(14, 36, 140, 22);
            int mx = 14;
            int pw = Math.Max(70, (rw - 28 - 16) / 3);
            btnModeRule.SetBounds(mx, 60, pw, 30);
            btnModeGlobal.SetBounds(mx + pw + 8, 60, pw, 30);
            btnModeDirect.SetBounds(mx + (pw + 8) * 2, 60, pw, 30);
            lbModeHint.SetBounds(14, 94, Math.Max(80, rw - 28), 18);

            int ry = 118;
            SetRow(lbDomestic, swDomestic, 14, ry, rw);
            lbDnsTitle.SetBounds(14, ry + 36, Math.Max(80, rw - 28), 22);
            boxDns.SetBounds(14, ry + 58, Math.Max(80, rw - 28), 28);
            txtDns.SetBounds(8, 5, Math.Max(40, rw - 28 - 18), 18);
            SetRow(lbSniffer, swSniffer, 14, ry + 92, rw);
            lbRulesTitle.SetBounds(14, ry + 130, 140, 22);
            btnGeoUpdate.SetBounds(rw - 14 - 104, ry + 126, 104, 28);
            lbRulesHint.SetBounds(14, ry + 152, Math.Max(80, rw - 28), 18);
            int rulesH = Math.Max(60, secRoute.Height - (ry + 176) - 14);
            boxRules.SetBounds(14, ry + 176, Math.Max(80, rw - 28), rulesH);
            txtRules.SetBounds(8, 6, Math.Max(40, rw - 28 - 18), Math.Max(30, rulesH - 12));

            btnSetSave.SetBounds(padX, by, 118, 38);
            btnSetReset.SetBounds(padX + 126, by, 96, 38);
            btnSetCheck.SetBounds(padX + 230, by, 112, 38);
            if (lbAbout != null) lbAbout.SetBounds(padX + 356, by + 1, Math.Max(120, SW - padX * 2 - 356), 36);

            UpdateModeButtons();
        }

        void SetRow(Label lb, ToggleSwitch sw, int x, int y, int w)
        {
            if (lb != null) lb.SetBounds(x, y + 3, Math.Max(60, w - 92), 26);
            sw.SetBounds(x + w - 14 - 51, y, 51, 31);
        }

        void ToggleSettings()
        {
            SetPage(page == 3 ? 0 : 3);
        }

        void ShowSettings()
        {
            setOpen = true;
            ApplySetToUI();
            cardSet.Visible = true;
            cardSet.BringToFront();
            LayoutSettings();
            btnGear.Invalidate();
        }

        void HideSettings()
        {
            setOpen = false;
            cardSet.Visible = false;
            btnGear.Invalidate();
        }

        string modeSel = "rule";
        bool applying = false;

        void ApplySetToUI()
        {
            applying = true;
            try
            {
                setTexts[0].Text = set.MinSpeed.ToString();
                setTexts[1].Text = set.TargetCount.ToString();
                setTexts[2].Text = set.MaxKeep.ToString();
                setTexts[3].Text = set.SwitchBelow.ToString();
                setTexts[4].Text = set.CheckSec.ToString();
                swBoxes[0].Checked = set.RemoveDead;
                swBoxes[1].Checked = set.AutoFetch;
                swBoxes[2].Checked = set.AutoProxy;
                swBoxes[3].Checked = set.CloseToTray;
                swDomestic.Checked = set.DomesticDirect;
                swSniffer.Checked = set.Sniffer;
                swLan.Checked = set.AllowLan;
                swAutoStart.Checked = set.AutoStart;
                swDaily.Checked = set.DailyFetch;
                txtDns.Text = set.Dns == null ? "" : set.Dns;
                txtRules.Text = set.CustomRules == null ? "" : set.CustomRules;
                txtPortSet.Text = set.Port.ToString();
                txtDailyHour.Text = set.DailyHour.ToString();
                modeSel = set.Mode == null || set.Mode.Length == 0 ? "rule" : set.Mode;
                UpdateModeButtons();
            }
            finally { applying = false; }
        }

        void SetMode(string m)
        {
            modeSel = m;
            UpdateModeButtons();
            AutoApply();
        }

        void UpdateModeButtons()
        {
            if (btnModeRule == null) return;
            btnModeRule.Style = modeSel == "rule" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnModeGlobal.Style = modeSel == "global" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnModeDirect.Style = modeSel == "direct" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            if (lbModeHint != null)
            {
                lbModeHint.Text = modeSel == "global"
                    ? "全局代理：所有流量都走节点，国外网站最顺，国内网站会变慢"
                    : (modeSel == "direct" ? "全部直连：只停用分流，等于关掉代理效果" : "规则分流：国内直连、国外走节点，日常用这个");
            }
            btnModeRule.Invalidate(); btnModeGlobal.Invalidate(); btnModeDirect.Invalidate();
        }

        /// <summary>改一项就落盘：不再依赖「保存设置」按钮，点关闭缩到托盘也不会丢配置。</summary>
        void AutoApply()
        {
            if (applying) return;
            ApplySetFromUI(true);
        }

        int ParseInt(string s, int def, int min, int max)
        {
            int v;
            if (!int.TryParse((s == null ? "" : s).Trim(), out v)) return def;
            if (v < min) v = min;
            if (v > max) v = max;
            return v;
        }

        void ApplySetFromUI()
        {
            ApplySetFromUI(false);
        }

        void ApplySetFromUI(bool quiet)
        {
            int oldPort = set.Port;
            string oldMode = set.Mode;
            bool oldDomestic = set.DomesticDirect;
            bool oldSniffer = set.Sniffer;
            bool oldLan = set.AllowLan;
            string oldDns = set.Dns;
            string oldRules = set.CustomRules;
            set.MinSpeed = ParseInt(setTexts[0].Text, 120, 10, 5000);
            set.TargetCount = ParseInt(setTexts[1].Text, 30, 30, 50);
            set.MaxKeep = ParseInt(setTexts[2].Text, 50, set.TargetCount, 50);
            set.SwitchBelow = ParseInt(setTexts[3].Text, 130, 20, 5000);
            set.CheckSec = ParseInt(setTexts[4].Text, 12, 5, 600);
            set.RemoveDead = swBoxes[0].Checked;
            set.AutoFetch = swBoxes[1].Checked;
            set.AutoProxy = swBoxes[2].Checked;
            set.CloseToTray = swBoxes[3].Checked;
            set.Mode = modeSel;
            set.DomesticDirect = swDomestic.Checked;
            set.Sniffer = swSniffer.Checked;
            set.AllowLan = swLan.Checked;
            set.AutoStart = swAutoStart.Checked;
            set.DailyFetch = swDaily.Checked;
            set.DailyHour = ParseInt(txtDailyHour.Text, 20, 0, 23);
            set.Dns = (txtDns.Text == null ? "" : txtDns.Text.Trim());
            set.CustomRules = txtRules.Text == null ? "" : txtRules.Text;
            set.Port = ParseInt(txtPortSet.Text, oldPort, 1, 65535);
            ApplyAutoStart();
            if (quiet)
            {
                if (oldPort != set.Port) Core.Log("代理端口改为 " + set.Port + "（下次启用代理生效）");
                if (oldDomestic != set.DomesticDirect) Core.Log("国内直连: " + (set.DomesticDirect ? "开" : "关"));
            }
            SaveSet();
            // 分流相关的改动立刻热重载内核，不用重新拉节点、也不用手动停开代理
            bool routeChanged = oldMode != set.Mode || oldDomestic != set.DomesticDirect
                                || oldSniffer != set.Sniffer || oldLan != set.AllowLan
                                || (oldDns == null ? "" : oldDns) != (set.Dns == null ? "" : set.Dns)
                                || (oldRules == null ? "" : oldRules) != (set.CustomRules == null ? "" : set.CustomRules);
            if (routeChanged && kernelUp && !busy)
            {
                string keepNode = currentNode;
                Thread rt = new Thread(new ThreadStart(delegate
                {
                    try
                    {
                        SaveAliveFile();
                        string cfgPath2 = Path.Combine(Core.DataDir, "clash.yaml");
                        if (Core.RestartKernel(cfgPath2, ctrlPort, GROUP, keepNode))
                        {
                            Core.Log("分流配置已热重载");
                            Safe(delegate { Status("分流规则已生效（内核已按新配置重载）", OK); });
                        }
                    }
                    catch (Exception ex) { Core.Log("热重载分流失败: " + ex.Message); }
                }));
                rt.IsBackground = true;
                rt.Start();
            }
            if (!quiet)
            {
                ApplySetToUI();
                HideSettings();
                Status("设置已保存 · 门槛 " + set.MinSpeed + " KB/s，保底 " + set.TargetCount + " 个", OK);
            }
            else if (lbSetSub != null)
            {
                lbSetSub.Text = "已自动保存 " + DateTime.Now.ToString("HH:mm:ss") + " · 改动立即生效，无需再点保存";
            }
            Core.Log((quiet ? "设置自动保存: " : "设置已保存: ") + "门槛 " + set.MinSpeed + " 保底 " + set.TargetCount
                     + " 上限 " + set.MaxKeep + " 切换阈值 " + set.SwitchBelow + " 间隔 " + set.CheckSec + "s 剔除=" + set.RemoveDead
                     + " 自动拉取=" + set.AutoFetch + " 自动代理=" + set.AutoProxy + " 模式=" + set.Mode
                     + " 国内直连=" + set.DomesticDirect + " 局域网=" + set.AllowLan + " 自启=" + set.AutoStart
                     + " 每日更新=" + set.DailyFetch + "@" + set.DailyHour + " 端口=" + set.Port);
        }

        /// <summary>把设置页里的分流项打包给 Core 生成配置用。</summary>
        Core.RouteOpts CurRoute()
        {
            Core.RouteOpts o = new Core.RouteOpts();
            o.Mode = set.Mode == null || set.Mode.Length == 0 ? "rule" : set.Mode;
            o.DomesticDirect = set.DomesticDirect;
            o.Dns = set.Dns;
            o.Sniffer = set.Sniffer;
            o.AllowLan = set.AllowLan;
            o.CustomRules = set.CustomRules;
            return o;
        }

        /// <summary>开机自启写注册表 Run 项；写失败只记日志，不影响其它设置。</summary>
        void ApplyAutoStart()
        {
            try
            {
                Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true);
                if (k == null) return;
                if (set.AutoStart)
                {
                    string exe = Application.ExecutablePath;
                    k.SetValue("AirPort", "\"" + exe + "\" --tray");
                }
                else if (k.GetValue("AirPort") != null)
                {
                    k.DeleteValue("AirPort", false);
                }
                k.Close();
            }
            catch (Exception ex) { Core.Log("设置开机自启失败: " + ex.Message); }
        }

        void LoadSet()
        {
            try
            {
                string js = Core.LoadSettings();
                if (js == null || js.Trim().Length < 3) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Settings s = ser.Deserialize<Settings>(js);
                if (s == null) return;
                set = s;
                if (set.TargetCount < 30) set.TargetCount = 30;
                if (set.TargetCount > 50) set.TargetCount = 50;
                if (set.MaxKeep < set.TargetCount) set.MaxKeep = set.TargetCount;
                if (set.MaxKeep > 50) set.MaxKeep = 50;
                Core.Log("载入设置: 门槛 " + set.MinSpeed + " 保底 " + set.TargetCount + " 上限 " + set.MaxKeep);
            }
            catch (Exception ex) { Core.Log("载入设置失败: " + ex.Message); }
        }

        void SaveSet()
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Core.SaveSettings(ser.Serialize(set));
            }
            catch (Exception ex) { Core.Log("保存设置失败: " + ex.Message); }
        }

        // ---------------- 体检：把现有列表里连不上的节点清掉 ----------------
        void HealthCheck()
        {
            if (busy) { ShowToast("正在处理其它任务，请稍候", Ui.Orange); return; }
            busy = true;
            try
            {
                Safe(delegate { Status("正在逐个体检现有节点…", TXT); });
                List<Node> alive = new List<Node>();
                List<Node> dead = new List<Node>();
                int i = 0;
                foreach (Node n in new List<Node>(nodes))
                {
                    i++;
                    if (!kernelUp) break;
                    if (!Core.SwitchNode(ctrlPort, GROUP, n.Name, "np")) { dead.Add(n); continue; }
                    string err;
                    double sp = Core.MeasureSpeed(port, 400 * 1024, 8000, out err);
                    if (sp > 0) { n.SpeedKB = sp; alive.Add(n); }
                    else dead.Add(n);
                    int pct = i * 100 / Math.Max(1, nodes.Count);
                    Safe(delegate { Report("体检 " + pct + "%  存活 " + alive.Count + "  失效 " + dead.Count, pct); });
                }

                if (kernelUp && currentNode.Length > 0)
                {
                    bool curAlive = false;
                    foreach (Node n in alive) if (n.Name == currentNode) curAlive = true;
                    if (!curAlive && alive.Count > 0)
                    {
                        Core.SwitchNode(ctrlPort, GROUP, alive[0].Name, "np");
                        currentNode = alive[0].Name;
                        SetHeroNode(currentNode, true, "127.0.0.1:" + port + " · 体检后切换");
                    }
                }

                nodes = alive;
                Safe(delegate
                {
                    FillList();
                    SaveAliveFile();
                    Status("体检完成：存活 " + nodes.Count + " 个，已清理 " + dead.Count + " 个失效节点", OK);
                });
                Core.Log("体检清理: 存活 " + nodes.Count + "  失效 " + dead.Count);
                ShowToast("已清理 " + dead.Count + " 个失效节点，剩余 " + nodes.Count + " 个", dead.Count > 0 ? Ui.Green : Ui.Accent);
            }
            catch (Exception ex)
            {
                Core.Log("体检异常: " + ex.Message);
            }
            finally
            {
                Safe(delegate { busy = false; pb.Value = 0; });
            }
        }
    }
}
