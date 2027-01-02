using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AirPort
{
    public partial class MainForm
    {
        // ---------------- 设置数据 ----------------
        public class Settings
        {
            public int MinSpeed = 120;        // 入选最低速度 KB/s
            public int TargetCount = 30;      // 保底可用节点数
            public int MaxKeep = 50;          // 最多保留节点数
            public bool FetchFull = true;     // 获取节点模式：true=完全筛选（更细，慢），false=快速筛选（快）

            /// <summary>实际生效的节点上限：免费版硬顶 10 条（设置里调多高都不越界），会员按设置走</summary>
            public int KeepLimit
            {
                get
                {
                    if (Vip.IsVip || !Vip.EnforceFreeLimits) return MaxKeep;
                    return MaxKeep < 10 ? MaxKeep : 10;
                }
            }
            /// <summary>免费版保底数也不能超过 10 条</summary>
            public int TargetLimit
            {
                get
                {
                    if (Vip.IsVip || !Vip.EnforceFreeLimits) return TargetCount;
                    return TargetCount < 10 ? TargetCount : 10;
                }
            }

            public int SwitchBelow = 130;     // 低于该速度就切换
            public int CheckSec = 12;         // 监测间隔（秒）
            public bool RemoveDead = true;    // 自动剔除失效节点
            public bool AutoFetch = false;    // 启动时自动拉取
            public bool AutoProxy = false;    // 启动时自动开代理
            public bool CloseToTray = true;   // 点关闭按钮最小化到托盘（默认开启）
            public string CustomSources = ""; // 自定义订阅源，一行一个（已移到「获取」页）
            public int Port = 7897;           // 本地代理端口
            /// <summary>Liquid Glass 透明度档位：0 极致通透 → 4 完全不透（对应 iOS 27 外观里的滑杆）</summary>
            public int GlassLevel = 2;
            /// <summary>界面缩放百分比：70–150，100 = 按屏幕自适应，改完下次启动生效</summary>
            public int UIScale = 100;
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
            public bool TakeSystemProxy = true; // 启用代理时接管 Windows 系统代理（关掉就只开本地端口）
            public bool Ipv6 = false;         // 允许内核走 IPv6
            // ---- 筛选细化 ----
            public string ProtocolAllow = ""; // 允许的协议，逗号分隔，空=全部（ss,vmess,trojan,hysteria2…）
            public string ExcludeWords = "";  // 排除关键词/国家，一行一个，命中名称即丢弃
            public int MaxDelay = 0;          // 最大握手延迟 ms，0=不限
            public int SwitchStrikes = 2;     // 连续低于阈值多少次才切换
            public string SwitchMode = "fast"; // fast 最快优先 / failover 故障转移
            // ---- 更新 ----
            public int UpdateEveryH = 0;      // 每 N 小时自动更新节点，0=只用每日定时
            public bool AutoCheckUpdate = true; // 启动后自动检查新版本
            public string UpdSeen = "";         // 红点用：已经看过的更新版本号（看过后不再亮）
            // ---- 选节点偏好 ----
            public string PreferCountry = "";   // 优先连接地区：空=不限（全球最快），否则填 US/JP/HK 这类两位代码
            // ---- 悬浮速度窗 ----
            public bool FloatSpeed = false;     // 显示悬浮速度窗
            public int FloatOpacity = 88;       // 悬浮窗透明度 %
            public int FloatSize = 100;         // 悬浮窗大小 %
            public string FloatColor = "#FFFFFF"; // 悬浮窗文字颜色
            public int FloatX = -10000;         // 上次位置（-10000 = 没存过）
            public int FloatY = -10000;
            public int FloatW = 0;              // Alt+拖动改过宽高后记下来，0 = 按大小百分比算
            public int FloatH = 0;
            public bool AutoTune = true;       // 切换参数自动调节：开=用推荐值（阈值/间隔/连续次数/握手上限由程序定）
            // ---- 诊断 ----
            public int LogLevel = 2;          // 1 精简 / 2 标准 / 3 详细（带毫秒）
            public int LogDays = 7;           // 日志文件保留天数
        }

        Settings set = new Settings();

        // ---------------- 设置页的行模型 ----------------
        // 原来每一项都是一串独立字段 + 手写 y 坐标，加一项就要改三处坐标和两处读写。
        // 现在每一项都是一行「描述 + 取值委托 + 控件」，读、写、摆位、搜索、单项重置全部走同一套循环。
        class SetRow
        {
            public int Tab;
            public int Kind;              // 0 数字 1 开关 2 单行文本 3 多行文本 4 自定义块
            public string Name = "";      // 显示文字
            public string Keys = "";      // 搜索关键词（标题里没有的同义词）
            public Label Lb, Unit;
            public FieldBox Box;
            public TextBox Txt;
            public ToggleSwitch Sw;
            public PillButton Rst;
            public Control[] Extra;
            public bool InAuto;           // 属于「自动调节」管辖，自动开启时收起
            public bool OnlyAuto;         // 只在自动开启时显示（自动参数说明行）
            public int H = Ui.Z(32);
            public int Di; public string Ds = ""; public bool Db;
            public Func<int> GetI; public Action<int> SetI; public int Min, Max;
            public Func<bool> GetB; public Action<bool> SetB;
            public Func<string> GetS; public Action<string> SetS;
            public Action<int, int, int> CustomLayout;
            public Control[] Owns { get { return Extra; } }
        }

        static readonly string[] TabNames = new string[] { "节点筛选", "分流规则", "网络与代理", "更新与切换", "悬浮窗与诊断", "帮助与更新" };

        Card cardSet, secPanel;
        Label lbSetTitle, lbSetSub, lbSetEmpty;
        bool searchCueDone = false;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        // 输入框为空时显示灰色提示（系统原生 cue banner，不会被输入框盖住）
        static void SetCue(TextBox tb, string hint)
        {
            try { SendMessage(tb.Handle, 0x1501, (IntPtr)1, hint); }
            catch { }
        }
        FieldBox boxSearch;
        TextBox txtSearch;
        PillButton btnSetSave, btnSetReset, btnSetClose, btnSetCheck;
        PillButton[] tabPills = new PillButton[6];
        List<SetRow> rows = new List<SetRow>();
        int setTab = 0;
        bool applying = false;
        bool setOpen = false;

        // 分流规则块
        PillButton btnModeRule, btnModeGlobal, btnModeDirect, btnGeoUpdate;
        Label lbModeHint;
        ToggleSwitch swDomestic;          // uicheck 阶段 8 直接引用它

        // 网络块
        Label lbLanAddr;
        PillButton btnLanCopy;
        PillButton btnLanTut;
        ToggleSwitch swLan;
        bool lanTutShown = false;

        // 高级块
        PillButton btnLog1, btnLog2, btnLog3;
        PillButton btnDiag, btnLogDir, btnExpCfg, btnImpCfg;
        Label lbKernel;

        // 与底部「端口」输入框同步用的引用
        TextBox txtPortSet;

        void BuildSettingsUI()
        {
            cardSet = new Card();
            cardSet.Radius = 20f;
            cardSet.Visible = false;
            Controls.Add(cardSet);

            lbSetTitle = Mk("设置", 12f, true, Ui.Txt);
            cardSet.Controls.Add(lbSetTitle);

            lbSetSub = Mk("筛选、分流、网络、更新与诊断都在这里", 9.5f, false, Ui.Sub);
            cardSet.Controls.Add(lbSetSub);

            btnSetClose = new PillButton();
            btnSetClose.Text = "完成";
            btnSetClose.Style = PillButton.Kind.Plain;
            btnSetClose.Small = true;
            btnSetClose.UseOwnFont = true;
            btnSetClose.Font = Ui.F(10f, false);
            btnSetClose.Radius = 10f;
            btnSetClose.Click += delegate { SetPage(0); };
            cardSet.Controls.Add(btnSetClose);

            // 搜索框：设置项多了以后靠翻页找太慢，直接搜
            boxSearch = new FieldBox();
            cardSet.Controls.Add(boxSearch);
            txtSearch = new TextBox();
            txtSearch.BorderStyle = BorderStyle.None;
            txtSearch.BackColor = Color.FromArgb(242, 242, 247);
            txtSearch.ForeColor = Ui.Txt;
            txtSearch.Font = Ui.F(10f, false);
            txtSearch.TextChanged += delegate { ApplySearch(); };
            boxSearch.Controls.Add(txtSearch);

            for (int i = 0; i < tabPills.Length; i++)
            {
                int idx = i;
                PillButton b = new PillButton();
                b.Text = TabNames[i];
                b.Style = PillButton.Kind.Gray;
                b.Small = true;
                b.UseOwnFont = true;
                b.Font = Ui.F(10.5f, false);
                b.Radius = 10f;
                b.Click += delegate { SetTab(idx); };
                cardSet.Controls.Add(b);
                tabPills[i] = b;
            }


            secPanel = new Card();
            secPanel.Radius = 14f;
            secPanel.UseShadow = false;
            secPanel.AutoScroll = true;     // 窗口变矮时内容可滚动，别把下面的行直接裁掉
            cardSet.Controls.Add(secPanel);

            lbSetEmpty = Mk("没有匹配的设置项", 9f, false, Ui.Sub2);
            lbSetEmpty.Visible = false;
            secPanel.Controls.Add(lbSetEmpty);

            BuildRows();
            BuildHelpUI();

            btnSetSave = new PillButton();
            btnSetSave.Text = "应用并关闭";
            btnSetSave.Style = PillButton.Kind.Primary;
            btnSetSave.Radius = 11f;
            btnSetSave.UseOwnFont = true; btnSetSave.Font = Ui.F(10.5f, true);
            btnSetSave.Click += delegate { ApplySetFromUI(); };
            cardSet.Controls.Add(btnSetSave);

            btnSetReset = new PillButton();
            btnSetReset.Text = "恢复默认值";
            btnSetReset.Style = PillButton.Kind.Gray;
            btnSetReset.Radius = 11f;
            btnSetReset.UseOwnFont = true; btnSetReset.Font = Ui.F(10.5f, false);
            btnSetReset.Click += delegate
            {
                set = new Settings();
                ApplySetToUI();
                SaveSet();
                Status("已恢复默认设置", SUB);
            };
            cardSet.Controls.Add(btnSetReset);

            btnSetCheck = new PillButton();
            btnSetCheck.Text = "清理失效节点";
            btnSetCheck.Style = PillButton.Kind.Tinted;
            btnSetCheck.Radius = 11f;
            btnSetCheck.UseOwnFont = true; btnSetCheck.Font = Ui.F(10.5f, false);
            btnSetCheck.Click += delegate
            {
                if (!kernelUp) { ShowToast("请先启动代理再体检", Ui.Orange); return; }
                Thread t = new Thread(new ThreadStart(HealthCheck));
                t.IsBackground = true;
                t.Start();
            };
            cardSet.Controls.Add(btnSetCheck);

            SetTab(0);
        }

        // ---------------- 行的构造 ----------------
        Label RowLabel(string text)
        {
            Label l = Mk(text, 9.5f, false, Ui.Txt);
            return l;
        }

        FieldBox NumBox(TextBox txt)
        {
            FieldBox b = new FieldBox();
            txt.BorderStyle = BorderStyle.None;
            txt.TextAlign = HorizontalAlignment.Center;
            txt.BackColor = Color.FromArgb(242, 242, 247);
            txt.ForeColor = Ui.Txt;
            txt.Font = Ui.F(9.5f, false);
            b.Controls.Add(txt);
            return b;
        }

        TextBox PlainBox()
        {
            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.None;
            t.BackColor = Color.FromArgb(242, 242, 247);
            t.ForeColor = Ui.Txt;
            t.Font = Ui.F(9f, false);
            return t;
        }

        PillButton ResetButton()
        {
            PillButton b = new PillButton();
            b.Text = "默认";
            b.Style = PillButton.Kind.Plain;
            b.Small = true;
            b.Radius = 8f;
            b.UseOwnFont = true;
            b.Font = Ui.F(8f, false);
            return b;
        }

        // 数量/阈值类设置用滑块调，比手敲数字直观；右边跟数值+单位，末尾留「默认」
        class NumSlider
        {
            public HSlider Sl;
            public Label Val;
            public string Unit = "";
            public Func<int> Get;
        }

        void AddSliderNum(int tab, string name, string unit, int def, int min, int max,
                          Func<int> get, Action<int> set, string keys, bool inAuto = false)
        {
            Label cap = RowLabel(name);
            Label val = Mk("", 9f, true, Ui.Txt);
            // 数值列右对齐：三行「120 KB/s / 100 个 / 150 个」的右边缘落在同一条竖线上
            val.TextAlign = ContentAlignment.MiddleRight;
            HSlider sl = new HSlider();
            sl.Min = min; sl.Max = max;
            int cur = get();
            if (cur < min) cur = min;
            if (cur > max) cur = max;
            sl.SetValueSilent(cur);
            val.Text = cur + (unit == null || unit.Length == 0 ? "" : " " + unit);
            sl.ValueChanged += delegate
            {
                set(sl.Value);
                AutoApply();
                // 有些项会被别的约束修正（比如「上限」不能小于「保底」），
                // 存完再回头对一次，界面数字和真实生效值保持一致
                int real = get();
                if (real < min) real = min;
                if (real > max) real = max;
                if (real != sl.Value) sl.SetValueSilent(real);
                val.Text = real + (unit == null || unit.Length == 0 ? "" : " " + unit);
            };
            PillButton rst = ResetButton();
            rst.Click += delegate
            {
                sl.Value = def;
                ShowToast("已恢复「" + name + "」的默认值", Ui.Accent);
            };
            AddCustom(tab, name, 38, delegate(int x, int y, int w)
            {
                int resetW = Z(34);
                cap.SetBounds(x, y + Z(6), Z(150), Z(24));
                int sx = x + Z(154);
                int spW = w - Z(154) - Z(104) - resetW - Z(8);
                if (spW < Z(90)) spW = Z(90);
                sl.SetBounds(sx, y + Z(4), spW, Z(28));
                val.SetBounds(sx + spW + Z(8), y + Z(6), Z(96), Z(24));
                rst.SetBounds(x + w - resetW, y + Z(2), resetW, Z(26));
            }, keys, cap, sl, val, rst);
            if (inAuto && rows.Count > 0) rows[rows.Count - 1].InAuto = true;
            NumSlider ns = new NumSlider();
            ns.Sl = sl; ns.Val = val; ns.Unit = unit == null ? "" : unit; ns.Get = get;
            numSliders.Add(ns);
        }

        void AddNum(int tab, string name, string unit, int def, int min, int max,
                    Func<int> get, Action<int> set, string keys)
        {
            SetRow r = new SetRow();
            r.Tab = tab; r.Kind = 0; r.Name = name; r.Keys = keys == null ? "" : keys;
            r.Di = def; r.Min = min; r.Max = max; r.GetI = get; r.SetI = set;
            r.Lb = RowLabel(name);
            r.Unit = Mk(unit, 8f, false, Ui.Sub);
            r.Txt = new TextBox();
            r.Box = NumBox(r.Txt);
            r.Rst = ResetButton();
            r.Rst.Click += delegate { ResetRow(r); };
            r.Txt.Leave += delegate { AutoApply(); };
            secPanel.Controls.Add(r.Lb); secPanel.Controls.Add(r.Unit);
            secPanel.Controls.Add(r.Box); secPanel.Controls.Add(r.Rst);
            rows.Add(r);
        }

        void AddSw(int tab, string name, bool def, Func<bool> get, Action<bool> set, string keys)
        {
            SetRow r = new SetRow();
            r.Tab = tab; r.Kind = 1; r.Name = name; r.Keys = keys == null ? "" : keys;
            r.Db = def; r.GetB = get; r.SetB = set;
            r.Lb = RowLabel(name);
            r.Sw = new ToggleSwitch();
            r.Sw.CheckedChanged += delegate { AutoApply(); };
            r.Rst = ResetButton();
            r.Rst.Click += delegate { ResetRow(r); };
            secPanel.Controls.Add(r.Lb); secPanel.Controls.Add(r.Sw); secPanel.Controls.Add(r.Rst);
            rows.Add(r);
        }

        void AddText(int tab, string name, string def, Func<string> get, Action<string> set, string keys)
        {
            SetRow r = new SetRow();
            r.Tab = tab; r.Kind = 2; r.Name = name; r.Keys = keys == null ? "" : keys;
            r.Ds = def == null ? "" : def; r.GetS = get; r.SetS = set;
            r.Lb = RowLabel(name);
            r.H = Ui.Z(64);          // 单行输入改成「标题一行 + 输入框整行」，和下面的多行框左边缘对齐
            r.Txt = PlainBox();
            r.Box = new FieldBox();
            r.Box.Controls.Add(r.Txt);
            r.Rst = ResetButton();
            r.Rst.Click += delegate { ResetRow(r); };
            r.Txt.Leave += delegate { AutoApply(); };
            secPanel.Controls.Add(r.Lb); secPanel.Controls.Add(r.Box); secPanel.Controls.Add(r.Rst);
            rows.Add(r);
        }

        void AddMulti(int tab, string name, string hint, int h, string def, Func<string> get, Action<string> set, string keys)
        {
            SetRow r = new SetRow();
            r.Tab = tab; r.Kind = 3; r.Name = name; r.Keys = keys == null ? "" : keys;
            r.Ds = def == null ? "" : def; r.GetS = get; r.SetS = set; r.H = Ui.Z(h);
            r.Lb = RowLabel(name);
            r.Txt = PlainBox();
            r.Txt.Multiline = true;
            r.Txt.ScrollBars = ScrollBars.None;   // 圆角浅灰框里嵌原生滚动条很突兀，靠滚轮/光标滚动
            r.Txt.Font = Ui.F(8.5f, false);   // 和多行输入一样用界面字体，避免中文回退成宋体被拉宽
            r.Txt.Leave += delegate { AutoApply(); };
            r.Box = new FieldBox();
            r.Box.Controls.Add(r.Txt);
            r.Rst = ResetButton();
            r.Rst.Click += delegate { ResetRow(r); };
            Label hintLb = Mk(hint, 8f, false, Ui.Sub);
            r.Unit = hintLb;
            secPanel.Controls.Add(r.Lb); secPanel.Controls.Add(hintLb);
            secPanel.Controls.Add(r.Box); secPanel.Controls.Add(r.Rst);
            rows.Add(r);
        }

        SetRow AddCustom(int tab, string name, int h, Action<int, int, int> layout, string keys, params Control[] ctrls)
        {
            SetRow r = new SetRow();
            r.Tab = tab; r.Kind = 4; r.Name = name; r.Keys = keys == null ? "" : keys;
            r.H = Ui.Z(h); r.CustomLayout = layout; r.Extra = ctrls;
            foreach (Control c in ctrls) secPanel.Controls.Add(c);
            rows.Add(r);
            return r;
        }

        void BuildRows()
        {
            // ================= 0 节点筛选 =================
            AddSliderNum(0, "最低速度门槛", "KB/s", 120, 10, 2000, delegate { return set.MinSpeed; }, delegate(int v) { set.MinSpeed = v; }, "速度 达标 测速");
            AddSliderNum(0, "保底可用节点", "个", 30, 30, 200, delegate { return set.TargetCount; }, delegate(int v) { set.TargetCount = v; }, "数量 目标 保底");
            AddSliderNum(0, "最多保留节点", "个", 50, 10, 200, delegate { return set.MaxKeep; }, delegate(int v) { set.MaxKeep = v; }, "上限 保留");
            // 切换相关的四个细项平时不用碰：合成一个「自动调节」开关，关掉才展开逐项手调
            AddSw(0, "自动调节切换参数（推荐）", true,
                  delegate { return set.AutoTune; }, delegate(bool v) { SetAutoTune(v); },
                  "自动 推荐 阈值 间隔 抖动 误判 握手 调参");

            lbAutoTune = Mk("", 8.0f, false, Ui.Sub);
            AddCustom(0, "自动参数说明", 28, delegate(int x, int y, int w)
            {
                lbAutoTune.SetBounds(x, y, w, Z(22));
            }, "自动 参数 阈值 间隔 连续 握手 说明", lbAutoTune);
            if (rows.Count > 0) rows[rows.Count - 1].OnlyAuto = true;

            AddSliderNum(0, "自动切换阈值", "KB/s", 399, 20, 2000, delegate { return set.SwitchBelow; }, delegate(int v) { set.SwitchBelow = v; }, "掉速 切换 阈值", true);
            AddSliderNum(0, "检测间隔", "秒", 12, 5, 120, delegate { return set.CheckSec; }, delegate(int v) { set.CheckSec = v; }, "监测 间隔 频率", true);
            AddSliderNum(0, "连续偏低次数", "次", 2, 1, 10, delegate { return set.SwitchStrikes; }, delegate(int v) { set.SwitchStrikes = v; }, "抖 连续 误判 切换", true);
            AddSliderNum(0, "最大握手延迟", "ms", 0, 0, 3000, delegate { return set.MaxDelay; }, delegate(int v) { set.MaxDelay = v; }, "延迟 上限 0 不限", true);
            AddText(0, "允许的协议（空=全部，例 ss,vmess,trojan）", "", delegate { return set.ProtocolAllow; }, delegate(string v) { set.ProtocolAllow = v; }, "协议 ss vmess trojan hysteria2 vless 白名单");
            AddMulti(0, "排除关键词 / 国家", "一行一个，节点名称里命中就直接丢弃（例：香港、剩余流量、官网）", 74, "",
                     delegate { return set.ExcludeWords; }, delegate(string v) { set.ExcludeWords = v; }, "排除 屏蔽 过滤 国家 关键词 黑名单");
            AddSw(0, "自动剔除失效节点", true, delegate { return set.RemoveDead; }, delegate(bool v) { set.RemoveDead = v; }, "失效 剔除 清理");

            // ================= 1 分流规则 =================
            btnModeRule = ModePill("规则分流");
            btnModeGlobal = ModePill("全局代理");
            btnModeDirect = ModePill("全部直连");
            lbModeHint = Mk("规则分流：国内直连、国外走节点，日常用这个", 8.0f, false, Ui.Sub);
            AddCustom(1, "代理模式", 56, delegate(int x, int y, int w)
            {
                int pw = Math.Max(70, (w - 16) / 3);
                btnModeRule.SetBounds(x, y, pw, Z(30));
                btnModeGlobal.SetBounds(x + pw + Z(8), y, pw, Z(30));
                btnModeDirect.SetBounds(x + (pw + Z(8)) * 2, y, pw, Z(30));
                lbModeHint.SetBounds(x, y + Z(34), w, Z(18));
            }, "模式 全局 直连 规则 分流", btnModeRule, btnModeGlobal, btnModeDirect, lbModeHint);

            swDomestic = new ToggleSwitch();
            swDomestic.CheckedChanged += delegate { AutoApply(); };
            SetRow rDom = new SetRow();
            rDom.Tab = 1; rDom.Kind = 1; rDom.Name = "国内直连（国内网站与 App 不走代理）"; rDom.Keys = "国内 直连 大陆 cn";
            rDom.Db = true;
            rDom.GetB = delegate { return set.DomesticDirect; };
            rDom.SetB = delegate(bool v) { set.DomesticDirect = v; };
            rDom.Lb = RowLabel(rDom.Name); rDom.Sw = swDomestic; rDom.Rst = ResetButton();
            rDom.Rst.Click += delegate { ResetRow(rDom); };
            secPanel.Controls.Add(rDom.Lb); secPanel.Controls.Add(rDom.Sw); secPanel.Controls.Add(rDom.Rst);
            rows.Add(rDom);

            AddText(1, "DNS 服务器", "223.5.5.5,119.29.29.29", delegate { return set.Dns; }, delegate(string v) { set.Dns = v; }, "dns 解析 服务器");

            ToggleSwitch swSniff = new ToggleSwitch();
            swSniff.CheckedChanged += delegate { AutoApply(); };
            SetRow rSn = new SetRow();
            rSn.Tab = 1; rSn.Kind = 1; rSn.Name = "协议嗅探（让纯 IP 连接也能命中域名规则）"; rSn.Keys = "嗅探 sniffer ip 域名";
            rSn.Db = true;
            rSn.GetB = delegate { return set.Sniffer; };
            rSn.SetB = delegate(bool v) { set.Sniffer = v; };
            rSn.Lb = RowLabel(rSn.Name); rSn.Sw = swSniff; rSn.Rst = ResetButton();
            rSn.Rst.Click += delegate { ResetRow(rSn); };
            secPanel.Controls.Add(rSn.Lb); secPanel.Controls.Add(rSn.Sw); secPanel.Controls.Add(rSn.Rst);
            rows.Add(rSn);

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
                    Safe(delegate { ShowToast(msg, Ui.Green); Status(msg, OK); UpdateKernelInfo(); });
                }));
                t.IsBackground = true;
                t.Start();
            };
            Label lbGeo = Mk("分流规则库（GEOSITE / GEOIP）", 9f, false, Ui.Txt);
            AddCustom(1, "分流规则库", 34, delegate(int x, int y, int w)
            {
                lbGeo.SetBounds(x, y + Z(5), Math.Max(Z(80), w - Z(120)), Z(24));
                btnGeoUpdate.SetBounds(x + w - Z(104), y, Z(104), Z(30));
            }, "分流库 geo geosite geoip 更新", lbGeo, btnGeoUpdate);

            AddMulti(1, "自定义规则", "一行一条，例：DOMAIN-SUFFIX,example.com,DIRECT ／ IP-CIDR,10.0.0.0/8,DIRECT", 122, "",
                     delegate { return set.CustomRules; }, delegate(string v) { set.CustomRules = v; }, "规则 自定义 domain ip-cidr");

            // ================= 2 网络与代理 =================
            AddNum(2, "代理端口", "号", 7897, 1, 65535, delegate { return set.Port; }, delegate(int v) { set.Port = v; }, "端口 port 7897");
            foreach (SetRow rp in rows) if (rp.Name == "代理端口") txtPortSet = rp.Txt;   // 底部那条端口输入框要跟这里同步
            AddSw(2, "接管 Windows 系统代理", true, delegate { return set.TakeSystemProxy; }, delegate(bool v) { set.TakeSystemProxy = v; }, "系统代理 注册表 接管");
            // Liquid Glass 那套材质已按用户要求撤掉，滑杆一并隐藏（Glass.Flat=true，界面回到旧版实心卡片）
            // AddSliderNum(2, "Liquid Glass 玻璃透明度", "", 2, 0, 4, delegate { return set.GlassLevel; }, delegate(int v) { set.GlassLevel = v; Glass.Level = v; Glass.RefreshAll(this); }, "外观 玻璃 透明 材质 liquid glass");
            AddSliderNum(2, "界面缩放", "%", 100, 70, 150, delegate { return set.UIScale; }, delegate(int v) { set.UIScale = v; ShowToast("界面缩放下次启动生效", Ui.Accent); }, "界面 缩放 字体 大小 dpi 分辨率 太大 太小 模糊");
            AddSw(2, "允许局域网共用（手机 / 车机同 Wi-Fi 可用）", false, delegate { return set.AllowLan; }, delegate(bool v) { set.AllowLan = v; }, "局域网 lan 手机 车机 共享");
            swLan = rows[rows.Count - 1].Sw;
            // 第一次打开时自动把用法教程摆到眼前，以后靠右边的「用法教程」按钮随时再看
            swLan.CheckedChanged += delegate
            {
                if (applying || !swLan.Checked || lanTutShown) return;
                lanTutShown = true;
                BeginInvoke((Action)delegate { ShowLanTutorial(); });
            };
            lbLanAddr = Mk("", 9f, false, Ui.Accent);
            btnLanCopy = new PillButton();
            btnLanCopy.Text = "复制地址";
            btnLanCopy.Style = PillButton.Kind.Gray;
            btnLanCopy.Small = true;
            btnLanCopy.Radius = 10f;
            btnLanCopy.Click += delegate
            {
                try { Clipboard.SetText(LanAddress()); ShowToast("已复制 " + LanAddress(), Ui.Green); }
                catch { ShowToast("复制失败，请手动选中地址", Ui.Orange); }
            };
            btnLanTut = new PillButton();
            btnLanTut.Text = "用法教程";
            btnLanTut.Style = PillButton.Kind.Tinted;
            btnLanTut.Small = true;
            btnLanTut.Radius = 10f;
            btnLanTut.Click += delegate { ShowLanTutorial(); };
            AddCustom(2, "局域网地址", 34, delegate(int x, int y, int w)
            {
                btnLanTut.SetBounds(x + w - Z(96), y, Z(96), Z(30));
                btnLanCopy.SetBounds(x + w - Z(200), y, Z(96), Z(30));
                lbLanAddr.SetBounds(x, y + Z(6), Math.Max(Z(80), w - Z(208)), Z(24));
            }, "局域网 地址 ip 手机 填 教程", lbLanAddr, btnLanCopy, btnLanTut);
            AddSw(2, "允许内核走 IPv6", false, delegate { return set.Ipv6; }, delegate(bool v) { set.Ipv6 = v; }, "ipv6 协议 地址");
            AddSw(2, "开机自动启动 AirPort", false, delegate { return set.AutoStart; }, delegate(bool v) { set.AutoStart = v; }, "自启 开机 启动");

            // ================= 3 更新与切换 =================
            AddSw(3, "启动时自动拉取并测速", false, delegate { return set.AutoFetch; }, delegate(bool v) { set.AutoFetch = v; }, "启动 自动 拉取 获取");
            AddSw(3, "启动时自动开代理", false, delegate { return set.AutoProxy; }, delegate(bool v) { set.AutoProxy = v; }, "启动 自动 代理");
            AddSw(3, "每天定时更新节点", true, delegate { return set.DailyFetch; }, delegate(bool v) { set.DailyFetch = v; }, "每天 定时 更新");
            AddNum(3, "定时更新时刻", "点", 20, 0, 23, delegate { return set.DailyHour; }, delegate(int v) { set.DailyHour = v; }, "时刻 小时 每天");
            AddNum(3, "每 N 小时更新", "小时", 0, 0, 72, delegate { return set.UpdateEveryH; }, delegate(int v) { set.UpdateEveryH = v; }, "间隔 小时 循环 更新 0");

            btnSMMode1 = ModeStylePill("最快优先");
            btnSMMode2 = ModeStylePill("故障转移");
            lbSwitchHint = Mk("最快优先：速度掉下来就换更快的；故障转移：只在当前节点彻底不通时才换", 9.0f, false, Ui.Sub);
            btnSMMode1.Click += delegate { SetSwitchMode("fast"); };
            btnSMMode2.Click += delegate { SetSwitchMode("failover"); };
            AddCustom(3, "切换策略", 56, delegate(int x, int y, int w)
            {
                int pw = Math.Max(80, (w - 8) / 2);
                if (pw > 180) pw = 180;
                btnSMMode1.SetBounds(x, y, pw, Z(30));
                btnSMMode2.SetBounds(x + pw + Z(8), y, pw, Z(30));
                lbSwitchHint.SetBounds(x, y + Z(34), w, Z(18));
            }, "切换 策略 最快 故障转移 failover", btnSMMode1, btnSMMode2, lbSwitchHint);

            // ================= 4 高级与诊断 =================
            // 窗口/托盘行为放这一组（原来挂在「网络与代理」里，和端口、系统代理混在一起不对）
            AddSw(4, "关闭按钮最小化到托盘", true, delegate { return set.CloseToTray; }, delegate(bool v) { set.CloseToTray = v; }, "关闭 托盘 最小化 退出 窗口");
            // ---- 悬浮速度窗 ----
            AddSw(4, "悬浮速度窗（置顶小窗显示实时速度）", false,
                  delegate { return set.FloatSpeed; }, delegate(bool v) { set.FloatSpeed = v; },
                  "悬浮 悬浮窗 速度 实时 小窗 浮条");

            lbFloatOp = Mk("88%", 9f, true, Ui.Txt);
            lbFloatOp.TextAlign = ContentAlignment.MiddleRight;
            slFloatOp = new HSlider();
            slFloatOp.Min = 30; slFloatOp.Max = 100;
            slFloatOp.ValueChanged += delegate
            {
                lbFloatOp.Text = slFloatOp.Value + "%";
                set.FloatOpacity = slFloatOp.Value;
                AutoApply();
            };
            Label lbFloatOpCap = Mk("透明度", 9f, false, Ui.Txt);
            AddCustom(4, "悬浮窗透明度", 34, delegate(int x, int y, int w)
            {
                // 左边写明这个滑块调的是什么，滑块固定中等长度，百分比紧跟在滑块右边
                lbFloatOpCap.SetBounds(x, y + Z(5), Z(72), Z(24));
                int sw = Math.Min(Z(180), Math.Max(Z(110), w - Z(72) - Z(64)));
                slFloatOp.SetBounds(x + Z(76), y, sw, Z(30));
                lbFloatOp.SetBounds(x + Z(76) + sw + Z(6), y + Z(3), Z(56), Z(24));
            }, "透明度 悬浮 不透明 变淡 滑块", slFloatOp, lbFloatOp, lbFloatOpCap);

            lbFloatSz = Mk("100%", 9f, true, Ui.Txt);
            lbFloatSz.TextAlign = ContentAlignment.MiddleRight;
            slFloatSz = new HSlider();
            slFloatSz.Min = 40; slFloatSz.Max = 160;
            slFloatSz.ValueChanged += delegate
            {
                lbFloatSz.Text = slFloatSz.Value + "%";
                set.FloatSize = slFloatSz.Value;
                set.FloatW = 0; set.FloatH = 0;    // 改了大小时清掉手动拖出来的宽高
                AutoApply();
            };
            Label lbFloatSzCap = Mk("大小", 9f, false, Ui.Txt);
            AddCustom(4, "悬浮窗大小", 34, delegate(int x, int y, int w)
            {
                lbFloatSzCap.SetBounds(x, y + Z(5), Z(72), Z(24));
                int sw = Math.Min(Z(180), Math.Max(Z(110), w - Z(72) - Z(64)));
                slFloatSz.SetBounds(x + Z(76), y, sw, Z(30));
                lbFloatSz.SetBounds(x + Z(76) + sw + Z(6), y + Z(3), Z(56), Z(24));
            }, "大小 缩放 悬浮 尺寸 滑块", slFloatSz, lbFloatSz, lbFloatSzCap);


            btnFloatC1 = FloatColorPill("白", "#FFFFFF");
            btnFloatC2 = FloatColorPill("蓝", "#4DA3FF");
            btnFloatC3 = FloatColorPill("绿", "#34C759");
            btnFloatC4 = FloatColorPill("橙", "#FF9F0A");
            btnFloatC5 = FloatColorPill("黑", "#1C1C1E");
            Label lbFloatC = Mk("文字颜色", 9f, false, Ui.Txt);
            AddCustom(4, "悬浮窗文字颜色", 34, delegate(int x, int y, int w)
            {
                lbFloatC.SetBounds(x, y + Z(5), Z(84), Z(24));
                int pw = 58;
                btnFloatC1.SetBounds(x + Z(88), y, pw, Z(30));
                btnFloatC2.SetBounds(x + Z(88) + (pw + Z(8)), y, pw, Z(30));
                btnFloatC3.SetBounds(x + Z(88) + (pw + Z(8)) * 2, y, pw, Z(30));
                btnFloatC4.SetBounds(x + Z(88) + (pw + Z(8)) * 3, y, pw, Z(30));
                btnFloatC5.SetBounds(x + Z(88) + (pw + Z(8)) * 4, y, pw, Z(30));
            }, "颜色 文字 悬浮 白色 蓝色 绿色", lbFloatC, btnFloatC1, btnFloatC2, btnFloatC3, btnFloatC4, btnFloatC5);

            btnLog1 = ModeStylePill("精简");
            btnLog2 = ModeStylePill("标准");
            btnLog3 = ModeStylePill("详细");
            btnLog1.Click += delegate { SetLogLevel(1); };
            btnLog2.Click += delegate { SetLogLevel(2); };
            btnLog3.Click += delegate { SetLogLevel(3); };
            Label lbLogLv = Mk("日志级别", 9f, false, Ui.Txt);
            AddCustom(4, "日志级别", 34, delegate(int x, int y, int w)
            {
                lbLogLv.SetBounds(x, y + Z(5), Z(84), Z(24));
                int pw = 72;
                btnLog1.SetBounds(x + Z(88), y, pw, Z(30));
                btnLog2.SetBounds(x + Z(88) + pw + Z(8), y, pw, Z(30));
                btnLog3.SetBounds(x + Z(88) + (pw + Z(8)) * 2, y, pw, Z(30));
            }, "日志 级别 详细 精简", lbLogLv, btnLog1, btnLog2, btnLog3);
            AddNum(4, "日志保留天数", "天", 7, 1, 90, delegate { return set.LogDays; }, delegate(int v) { set.LogDays = v; }, "日志 保留 天数 清理");

            btnDiag = new PillButton();
            btnDiag.Text = "导出诊断包";
            btnDiag.Style = PillButton.Kind.Tinted;
            btnDiag.Small = true;
            btnDiag.Radius = 10f;
            btnDiag.Click += delegate { ExportDiagnostic(); };

            btnLogDir = new PillButton();
            btnLogDir.Text = "打开日志目录";
            btnLogDir.Style = PillButton.Kind.Gray;
            btnLogDir.Small = true;
            btnLogDir.Radius = 10f;
            btnLogDir.Click += delegate
            {
                try { System.Diagnostics.Process.Start("explorer.exe", Core.DataDir); }
                catch (Exception ex) { ShowToast("打开目录失败: " + ex.Message, Ui.Orange); }
            };

            btnExpCfg = new PillButton();
            btnExpCfg.Text = "导出配置";
            btnExpCfg.Style = PillButton.Kind.Gray;
            btnExpCfg.Small = true;
            btnExpCfg.Radius = 10f;
            btnExpCfg.Click += delegate { ExportConfig(); };

            btnImpCfg = new PillButton();
            btnImpCfg.Text = "导入配置";
            btnImpCfg.Style = PillButton.Kind.Gray;
            btnImpCfg.Small = true;
            btnImpCfg.Radius = 10f;
            btnImpCfg.Click += delegate { ImportConfig(); };

            AddCustom(4, "诊断与配置", 76, delegate(int x, int y, int w)
            {
                int bw = Math.Max(96, (w - 8) / 2);
                bw = Math.Min(bw, 150);
                btnDiag.SetBounds(x, y, bw, Z(32));
                btnLogDir.SetBounds(x + bw + Z(8), y, bw, Z(32));
                btnExpCfg.SetBounds(x, y + Z(40), bw, Z(32));
                btnImpCfg.SetBounds(x + bw + Z(8), y + Z(40), bw, Z(32));
            }, "诊断 日志 目录 导出 导入 配置 备份", btnDiag, btnLogDir, btnExpCfg, btnImpCfg);

            lbKernel = Mk("", 8.0f, false, Ui.Sub);
            AddCustom(4, "内核状态", 92, delegate(int x, int y, int w)
            {
                lbKernel.SetBounds(x, y, w, Z(90));
            }, "内核 内核版本 配置 路径 状态 运行", lbKernel);

            // 版本与更新、免责声明：已并入「帮助与更新」页（见 SupportSettings.cs），这里不再重复
            HookSecWheel();
        }

        // ---------------- 检查更新 ----------------
        Label lbVerUpd, lbUpdHint;
        PillButton btnCheckUpd;
        PillButton btnLegal;
        Label lbLegal;
        bool checkingUpdate = false;

        bool updatingNow = false;

        void CheckUpdateClicked()
        {
            if (checkingUpdate || updatingNow) { ShowToast("正在处理更新，稍等一下", Ui.Orange); return; }
            checkingUpdate = true;
            btnCheckUpd.Enabled = false;
            lbVerUpd.Text = "正在检查…";
            Core.Log("==== 检查更新 ====");
            Thread t = new Thread(delegate()
            {
                string why = "";
                string v = "";
                try { v = Updater.Check(out why); }
                catch (Exception ex) { why = ex.Message; }
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        checkingUpdate = false;
                        btnCheckUpd.Enabled = true;
                        if (v.Length == 0)
                        {
                            Core.Log("检查更新失败：" + why);
                            lbVerUpd.Text = "检查失败：" + why;
                            if (AlertBox.Confirm(this, "检查更新失败：" + why + "\n\n要打开发布页手动看看吗？", "检查更新", "打开", "稍后"))
                            {
                                try { System.Diagnostics.Process.Start(Updater.PageUrl); } catch { }
                            }
                            return;
                        }
                        Core.Log("线上最新电脑端版本：" + v + "，当前 " + Updater.Version);
                        if (!Updater.IsNewer(v, Updater.Version))
                        {
                            lbVerUpd.Text = "已是最新（线上 " + v + "）";
                            ShowToast("已是最新版本 " + Updater.Version, Ui.Green);
                            return;
                        }
                        lbVerUpd.Text = "发现新版本 " + v;
                        // 不再先弹确认框：确认框 + 进度窗就是用户看到的「两个更新窗口」，现在只留进度窗一个
                        RunUpdateDownload(v);
                    });
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void RunUpdateDownload(string v)
        {
            if (updatingNow || Updater.DialogOpen) { ShowToast("更新窗口已经打开了", Ui.Orange); return; }
            updatingNow = true;
            Updater.UpdateForm f = new Updater.UpdateForm(v);
            Thread t = new Thread(delegate()
            {
                Action<int, string> prog = delegate(int p, string msg)
                {
                    try
                    {
                        f.BeginInvoke((Action)delegate
                        {
                            f.Bar.Value = Math.Max(0, Math.Min(100, p));
                            f.Tip.Text = msg;
                        });
                    }
                    catch { }
                };
                Func<bool> canc = delegate { return f.Cancelled; };
                string why = "";
                string file = null;
                try { file = Updater.Download(v, prog, canc, out why); }
                catch (Exception ex) { why = ex.Message; }
                try
                {
                    f.BeginInvoke((Action)delegate
                    {
                        updatingNow = false;
                        try { f.DialogResult = DialogResult.OK; f.Close(); } catch { }
                        if (file == null)
                        {
                            if (why == "已取消")
                            {
                                lbVerUpd.Text = "已取消更新";
                                return;
                            }
                            Core.Log("下载新版本失败：" + why);
                            lbVerUpd.Text = "下载失败：" + why;
                            if (AlertBox.Confirm(this, "下载失败：" + why + "\n\n要打开发布页手动下载吗？", "下载更新", "打开", "稍后"))
                            {
                                try { System.Diagnostics.Process.Start(Updater.PageUrl); } catch { }
                            }
                            return;
                        }
                        string err = "";
                        if (!Updater.InstallAndRestart(file, out err))
                        {
                            lbVerUpd.Text = "更新失败：" + err;
                            AlertBox.Show(this, "替换程序失败：" + err + "\n\n新版本已经下到：" + file + "\n可以手动拷过去覆盖。", "更新失败", AlertBox.Kind.Warn);
                            return;
                        }
                        Core.Log("准备重启完成更新到 " + v);
                        MainForm.QuitRequested = true;      // 关窗不再缩托盘，替换脚本才等得到退出
                        Application.Exit();
                    });
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
            f.ShowDialog(this);
        }

        PillButton btnSMMode1, btnSMMode2;
        Label lbSwitchHint;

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

        PillButton ModeStylePill(string text)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Style = PillButton.Kind.Gray;
            b.Radius = 11f;
            b.Small = true;
            return b;
        }

        // ---- 悬浮窗文字颜色 ----
        PillButton btnFloatC1, btnFloatC2, btnFloatC3, btnFloatC4, btnFloatC5;
        HSlider slFloatOp, slFloatSz;
        List<NumSlider> numSliders = new List<NumSlider>();
        Label lbFloatOp, lbFloatSz;

        PillButton FloatColorPill(string text, string hex)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Style = PillButton.Kind.Gray;
            b.Radius = 10f;
            b.Small = true;
            b.Click += delegate
            {
                set.FloatColor = hex;
                UpdateFloatColorButtons();
                AutoApply();
            };
            return b;
        }

        void UpdateFloatColorButtons()
        {
            if (btnFloatC1 == null) return;
            string c = set.FloatColor == null ? "#FFFFFF" : set.FloatColor.ToUpperInvariant();
            btnFloatC1.Style = c == "#FFFFFF" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnFloatC2.Style = c == "#4DA3FF" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnFloatC3.Style = c == "#34C759" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnFloatC4.Style = c == "#FF9F0A" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnFloatC5.Style = c == "#1C1C1E" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
        }

        // ---------------- 摆位 ----------------
        // ---------------- 分区内容滚动（窗口变矮时不丢按钮） ----------------
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowScrollBar(IntPtr hWnd, int wBar, bool bShow);

        bool secWheelHooked = false;

        void HookSecWheel()
        {
            if (secWheelHooked || secPanel == null) return;
            secWheelHooked = true;
            secPanel.MouseWheel += SecWheel;
            HookSecKids(secPanel);
        }

        void HookSecKids(Control p)
        {
            foreach (Control c in p.Controls)
            {
                c.MouseWheel += SecWheel;
                if (c.Controls.Count > 0) HookSecKids(c);
            }
        }

        void SecWheel(object s, MouseEventArgs e)
        {
            if (secPanel == null) return;
            int max = MaxSecScroll();
            if (max <= 0) return;
            int y = -secPanel.AutoScrollPosition.Y - e.Delta / 2;   // 滚一格约 60 像素
            if (y < 0) y = 0;
            if (y > max) y = max;
            secPanel.AutoScrollPosition = new Point(0, y);
        }

        int MaxSecScroll()
        {
            if (secPanel == null) return 0;
            int max = secPanel.DisplayRectangle.Height - secPanel.ClientSize.Height;
            return max < 0 ? 0 : max;
        }

        // 隐藏系统滚动条（自绘卡片里塞一条灰色滚动条太丑），滚轮照样能滚
        void HideSecBars()
        {
            if (secPanel == null || !secPanel.IsHandleCreated) return;
            ShowScrollBar(secPanel.Handle, 1, false);   // SB_VERT
            ShowScrollBar(secPanel.Handle, 0, false);   // SB_HORZ
        }

        void LayoutSettings()
        {
            if (cardSet == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w < 200) return;
            int SW = Math.Min(w - Z(60), Z(900));
            int SH = Math.Min(h - Z(110), Z(640));
            if (SW < Z(520)) SW = w - Z(40);
            if (SH < Z(380)) SH = h - Z(90);
            if (page == 3 && w > 700)
            {
                int side = Z(152), pd = Z(14);
                int x0 = pd + side + 12;
                SW = w - x0 - pd;
                SH = h - Z(44) - pd - Z(100);
                if (SH < Z(300)) SH = Z(300);
                cardSet.SetBounds(x0, Z(44), SW, SH);
            }
            else
            {
                cardSet.SetBounds((w - SW) / 2, (h - SH) / 2, SW, SH);
            }

            int padX = Z(22), top = Z(14);
            lbSetTitle.SetBounds(padX, top, Z(180), Z(26));
            btnSetClose.SetBounds(SW - padX - Z(70), top + Z(2), Z(70), Z(32));
            lbSetSub.SetBounds(padX, top + Z(30), Math.Max(Z(160), SW - padX * 2 - Z(310)), Z(20));
            boxSearch.SetBounds(SW - padX - Z(78) - Z(216), top + Z(3), Z(216), Z(30));
            txtSearch.SetBounds(Z(10), Z(6), Z(196), Z(18));
            if (!searchCueDone)
            {
                SetCue(txtSearch, "搜索设置项…");
                searchCueDone = true;
            }

            // 五个分区胶囊：一页一块，找东西不用上下滚
            int tabsY = top + Z(60);
            int tgap = Z(8);
            // 六个分区胶囊等宽铺满（原来右端还塞了个「检查更新」，容易被当成第七个 tab）
            int nTab = TabNames.Length;
            int tw = (SW - padX * 2 - tgap * nTab) / nTab;
            for (int i = 0; i < tabPills.Length; i++)
                tabPills[i].SetBounds(padX + i * (tw + tgap), tabsY, tw, Z(32));

            // 有更新没看时，红点挂在「帮助与更新」这几个字右侧（由胶囊自己画，不留方块底）

            int by = SH - Z(48);
            int py = tabsY + Z(42);
            int ph = Math.Max(Z(120), by - Z(10) - py);
            secPanel.SetBounds(padX, py, SW - padX * 2, ph);

            // 行按顺序往下排，被搜索过滤掉的行不占位（不留空档）
            int x = Z(14), cw = secPanel.Width - Z(28);
            int y = Z(12);
            int shown = 0;
            int resetW = Z(34), gap = Z(8);
            foreach (SetRow r in rows)
            {
                bool vis = r.Tab == setTab && RowVisible(r);
                SetRowVisible(r, vis);
                if (!vis) continue;
                shown++;
                switch (r.Kind)
                {
                    case 0:
                        {
                            int unitW = Z(54), boxW = Z(64);
                            r.Lb.SetBounds(x, y + Z(3), Math.Max(Z(60), cw - resetW - gap - unitW - boxW - gap * 2), Z(26));
                            r.Box.SetBounds(x + cw - resetW - gap - unitW - boxW - gap, y + Z(1), boxW, Z(26));
                            r.Txt.SetBounds(Z(6), Z(4), boxW - Z(12), Z(18));
                            r.Unit.SetBounds(x + cw - resetW - gap - unitW, y + Z(4), unitW, Z(20));
                            r.Rst.SetBounds(x + cw - resetW, y + Z(1), resetW, Z(26));
                            y += r.H;
                        }
                        break;
                    case 1:
                        {
                            r.Lb.SetBounds(x, y + Z(3), Math.Max(Z(60), cw - resetW - gap - Z(33) - gap), Z(26));
                            r.Sw.SetBounds(x + cw - resetW - gap - Z(33), y + Z(6), Z(33), Z(20));
                            r.Rst.SetBounds(x + cw - resetW, y + Z(2), resetW, Z(26));
                            y += r.H;
                        }
                        break;
                    case 2:
                        {
                            // 标题一行、输入框整行，左边缘和下面多行输入框对齐，不再缩在右边半宽处
                            int bw = Math.Max(Z(120), cw - resetW - gap);
                            r.Lb.SetBounds(x, y, bw, Z(20));
                            r.Box.SetBounds(x, y + Z(24), bw, Z(30));
                            r.Txt.SetBounds(Z(9), Z(6), bw - Z(18), Z(18));
                            r.Rst.SetBounds(x + cw - resetW, y, resetW, Z(24));
                            y += r.H;
                        }
                        break;
                    case 3:
                        {
                            r.Lb.SetBounds(x, y, Math.Max(Z(60), cw - resetW - gap), Z(20));
                            r.Unit.SetBounds(x, y + Z(20), Math.Max(Z(60), cw - resetW - gap), Z(16));
                            int bh = Math.Max(Z(34), r.H - Z(40));
                            r.Box.SetBounds(x, y + Z(38), cw - resetW - gap, bh);
                            r.Txt.SetBounds(Z(8), Z(6), cw - resetW - gap - Z(18), Math.Max(Z(24), bh - Z(12)));
                            r.Rst.SetBounds(x + cw - resetW, y, resetW, Z(24));
                            y += r.H;
                        }
                        break;
                    default:
                        if (r.CustomLayout != null) r.CustomLayout(x, y, cw);
                        y += r.H;
                        break;
                }
                if (r.Kind != 3) y += Z(2);
            }

            if (lbAutoTune != null) lbAutoTune.Text = AutoTuneText();
            lbSetEmpty.Visible = shown == 0;
            if (shown == 0) lbSetEmpty.SetBounds(Z(16), Z(16), cw, Z(30));

            // 分区里的内容不多时把卡片收到内容高度，别留一大片空白
            int needH = y + Z(8);
            if (needH < Z(80)) needH = Z(80);
            if (needH < secPanel.Height) secPanel.Height = needH;
            // 内容比可视区高就让它滚动：先把滚动区内缩回顶部，再把系统滚动条藏起来
            if (secPanel.AutoScroll && needH > secPanel.ClientSize.Height)
                secPanel.AutoScrollPosition = new Point(0, 0);
            HideSecBars();

            btnSetSave.SetBounds(padX, by, Z(122), Z(34));
            btnSetReset.SetBounds(padX + Z(130), by, Z(112), Z(34));
            btnSetCheck.SetBounds(padX + Z(250), by, Z(126), Z(34));
            if (lbAbout != null) lbAbout.SetBounds(padX + Z(408), by + Z(10), Math.Max(Z(120), SW - padX * 2 - Z(408)), Z(20));

            UpdateModeButtons();
            UpdateLanAddr();
            UpdateKernelInfo();
            UpdateUpdDot();      // 换分区后重算两处红点：「系统更新」行的点不该跟到别的分区去
        }

        bool MatchRow(SetRow r, string q)
        {
            if (q.Length == 0) return true;
            string hay = (r.Name + " " + r.Keys).ToLower();
            return hay.IndexOf(q) >= 0;
        }

        string curQuery = "";

        Label lbAutoTune;

        // 自动调节：有实测数据就按数据算，没数据先给一组保守的起步值
        void ApplyAutoTuneValues()
        {
            if (nodes != null && nodes.Count > 0) { AutoTuneFromData(true); return; }
            set.SwitchBelow = 399;
            set.CheckSec = 12;
            set.SwitchStrikes = 2;
            set.MaxDelay = 0;
        }

        void SetAutoTune(bool v)
        {
            set.AutoTune = v;
            if (v) ApplyAutoTuneValues();
            if (applying) return;            // 批量回填界面时不在这里重排，避免重入
            // 这里既不能 AutoApply（会递归回自己），也不能马上 ApplySetToUI：
            // 那样会把用户刚改的其他开关又按旧值写回去。等这一轮读值结束再刷新界面。
            if (!IsHandleCreated) return;
            BeginInvoke(new Action(delegate
            {
                ApplySetToUI();              // 滑块和说明文字跟上新值
                LayoutSettings();            // 手调项该展开就展开、该收起就收起
            }));
        }

        string AutoTuneText()
        {
            string curTxt = autoCurKB > 0 ? Math.Round(autoCurKB).ToString() : "未连接";
            string basis = autoBestKB > 0
                ? "按实测：当前 " + curTxt + " / 最快 " + Math.Round(autoBestKB) + " KB/s"
                : "还没有测速数据，先用保守值";
            return basis + " → 低于 " + set.SwitchBelow + " KB/s 才换 · 每 " + set.CheckSec + " 秒探测 · 连续 "
                 + set.SwitchStrikes + " 次偏低才动作 · 握手" + (set.MaxDelay <= 0 ? "不限" : set.MaxDelay + " ms");
        }

        bool RowVisible(SetRow r)
        {
            bool searching = curQuery != null && curQuery.Length > 0;
            if (!searching)
            {
                if (r.InAuto && set.AutoTune) return false;        // 自动开着就收起四个细项
                if (r.OnlyAuto && !set.AutoTune) return false;      // 手调模式下不显示自动说明
            }
            return MatchRow(r, curQuery);
        }

        void SetRowVisible(SetRow r, bool v)
        {
            if (r.Lb != null) r.Lb.Visible = v;
            if (r.Unit != null) r.Unit.Visible = v;
            if (r.Box != null) r.Box.Visible = v;
            if (r.Rst != null) r.Rst.Visible = v;
            if (r.Sw != null) r.Sw.Visible = v;
            if (r.Extra != null) foreach (Control c in r.Extra) if (c != null) c.Visible = v;
        }

        void ApplySearch()
        {
            curQuery = (txtSearch.Text == null ? "" : txtSearch.Text.Trim().ToLower());
            if (curQuery.Length > 0)
            {
                // 当前分区没命中、别的分区有，就自动跳过去，省得用户一个个点
                bool here = false;
                foreach (SetRow r in rows) if (r.Tab == setTab && MatchRow(r, curQuery)) { here = true; break; }
                if (!here)
                {
                    for (int t = 0; t < TabNames.Length; t++)
                    {
                        foreach (SetRow r in rows) if (r.Tab == t && MatchRow(r, curQuery)) { SetTab(t); return; }
                    }
                }
            }
            LayoutSettings();
        }

        void SetTab(int t)
        {
            if (t < 0 || t >= TabNames.Length) t = 0;
            setTab = t;
            for (int i = 0; i < tabPills.Length; i++)
            {
                if (tabPills[i] == null) continue;
                tabPills[i].Style = i == t ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
                tabPills[i].Invalidate();
            }
            LayoutSettings();
        }

        // ---------------- 读写 ----------------
        void ResetRow(SetRow r)
        {
            applying = true;
            try
            {
                if (r.Kind == 0 && r.Txt != null) r.Txt.Text = r.Di.ToString();
                else if (r.Kind == 1 && r.Sw != null) r.Sw.Checked = r.Db;
                else if ((r.Kind == 2 || r.Kind == 3) && r.Txt != null) r.Txt.Text = r.Ds;
            }
            finally { applying = false; }
            AutoApply();
            ShowToast("已恢复「" + r.Name + "」的默认值", Ui.Accent);
        }

        void ToggleSettings()
        {
            SetPage(page == 3 ? 0 : 3);
        }

        void ShowSettings()
        {
            setOpen = true;
            if (set.AutoTune) AutoTuneFromData(true);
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
        string switchSel = "fast";
        int logSel = 2;

        void ApplySetToUI()
        {
            applying = true;
            try
            {
                foreach (SetRow r in rows)
                {
                    if (r.Kind == 0 && r.Txt != null && r.GetI != null) r.Txt.Text = r.GetI().ToString();
                    else if (r.Kind == 1 && r.Sw != null && r.GetB != null) r.Sw.Checked = r.GetB();
                    else if ((r.Kind == 2 || r.Kind == 3) && r.Txt != null && r.GetS != null) r.Txt.Text = r.GetS() == null ? "" : r.GetS();
                }
                modeSel = set.Mode == null || set.Mode.Length == 0 ? "rule" : set.Mode;
                switchSel = set.SwitchMode == "failover" ? "failover" : "fast";
                logSel = set.LogLevel < 1 ? 2 : (set.LogLevel > 3 ? 3 : set.LogLevel);
                UpdateModeButtons();
                UpdateSwitchButtons();
                UpdateLogButtons();
                UpdateFloatColorButtons();
                SyncPreferBox();   // 首页「优先连接地区」跟着设置走，别开机又显示成「不限」
                if (slFloatOp != null) slFloatOp.SetValueSilent(set.FloatOpacity);
                if (lbFloatOp != null) lbFloatOp.Text = set.FloatOpacity + "%";
                if (slFloatSz != null) slFloatSz.SetValueSilent(set.FloatSize);
                if (lbFloatSz != null) lbFloatSz.Text = set.FloatSize + "%";
                foreach (NumSlider ns in numSliders)
                {
                    int v = ns.Get();
                    ns.Sl.SetValueSilent(v);
                    ns.Val.Text = v + (ns.Unit.Length == 0 ? "" : " " + ns.Unit);
                }
                UpdateLanAddr();
                UpdateKernelInfo();
                if (swBoot != null && swBoot.Checked != set.AutoStart) swBoot.Checked = set.AutoStart;
            }
            finally { applying = false; }
        }

        void SetMode(string m)
        {
            modeSel = m;
            UpdateModeButtons();
            AutoApply();
        }

        void SetSwitchMode(string m)
        {
            switchSel = m == "failover" ? "failover" : "fast";
            UpdateSwitchButtons();
            AutoApply();
        }

        void SetLogLevel(int v)
        {
            logSel = v < 1 ? 1 : (v > 3 ? 3 : v);
            UpdateLogButtons();
            AutoApply();
        }

        void UpdateSwitchButtons()
        {
            if (btnSMMode1 == null) return;
            btnSMMode1.Style = switchSel == "fast" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnSMMode2.Style = switchSel == "failover" ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnSMMode1.Invalidate(); btnSMMode2.Invalidate();
        }

        void UpdateLogButtons()
        {
            if (btnLog1 == null) return;
            btnLog1.Style = logSel == 1 ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnLog2.Style = logSel == 2 ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnLog3.Style = logSel == 3 ? PillButton.Kind.Tinted : PillButton.Kind.Gray;
            btnLog1.Invalidate(); btnLog2.Invalidate(); btnLog3.Invalidate();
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

        /// <summary>本机在局域网里的地址，手机 / 车机填这个。</summary>
        string LanAddress()
        {
            string ip = "";
            try
            {
                foreach (IPAddress a in Dns.GetHostAddresses(Dns.GetHostName()))
                {
                    if (a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                    string s = a.ToString();
                    if (s.StartsWith("127.")) continue;
                    ip = s;
                    break;
                }
            }
            catch { }
            if (ip.Length == 0) ip = "127.0.0.1";
            return ip + ":" + set.Port;
        }

        void UpdateLanAddr()
        {
            if (lbLanAddr == null) return;
            lbLanAddr.Text = set.AllowLan
                ? "手机 / 车机填 " + LanAddress()
                : "未开启局域网共用（开启后这里显示可用地址）";
            lbLanAddr.ForeColor = set.AllowLan ? Ui.Accent : Ui.Sub;
            if (btnLanCopy != null) btnLanCopy.Visible = set.AllowLan;
        }

        /// <summary>局域网共用的用法教程：开关第一次打开时自动弹出，之后随时点「用法教程」再看</summary>
        void ShowLanTutorial()
        {
            Form f = BuildLanTutorial();
            f.StartPosition = FormStartPosition.CenterParent;
            f.ShowDialog(this);
            f.Dispose();
        }

        // 单独抽出来，自检/截图和正常打开用的是同一套界面
        Form BuildLanTutorial()
        {
            Form f = new Form();
            f.Text = "局域网共用 · 用法教程";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.ShowIcon = false;
            f.ClientSize = new Size(560, 468);
            f.BackColor = Color.White;
            f.Font = Ui.F(9.5f, false);

            Label t = Mk("让手机 / 车机共用这台电脑的代理", 11f, true, Ui.Txt);
            t.SetBounds(Z(20), Z(16), Z(520), Z(26));
            f.Controls.Add(t);

            Label sub = Mk("同 Wi-Fi 下照这 8 步做即可", 8.0f, false, Ui.Sub);
            sub.SetBounds(Z(20), Z(44), Z(520), Z(18));
            f.Controls.Add(sub);

            string txt =
                "① 前提" + Environment.NewLine +
                "手机 / 车机和这台电脑连同一个 Wi-Fi（同一路由器、同一网段，比如都是 192.168.1.x）。" +
                "别用路由器的「访客网络」，它一般开了设备隔离，隔着就连不上。" + Environment.NewLine + Environment.NewLine +
                "② 地址" + Environment.NewLine +
                "「局域网地址」显示的那串就是要填的地址，现在是 " + LanAddress() + "，点「复制地址」直接拷走。" + Environment.NewLine + Environment.NewLine +
                "③ 放行防火墙（连不上九成卡在这）" + Environment.NewLine +
                "第一次开启会弹「是否允许访问网络」，勾「专用网络」再点允许；" +
                "如果之前点过取消，就到 控制面板 → Windows Defender 防火墙 → 允许应用通过防火墙，" +
                "把 AirPort 和 mihomo 都勾上「专用」。" + Environment.NewLine + Environment.NewLine +
                "④ 手机只想借这台电脑上网" + Environment.NewLine +
                "Clash 类客户端里新建一个 HTTP 类型的节点：服务器填 IP，端口填端口。" +
                "iPhone / 安卓也可以直接在 Wi-Fi 设置里配「HTTP 代理 → 手动」，填同样两项。" + Environment.NewLine + Environment.NewLine +
                "⑤ 手机想用和电脑一样的节点与分流" + Environment.NewLine +
                "把「获取」页生成的订阅地址（形如 http://本机IP:订阅端口/airport.yaml）在手机 Clash 里「从 URL 导入」，" +
                "节点列表和国内外分流规则与电脑端一致。" + Environment.NewLine + Environment.NewLine +
                "⑥ 车机 / 手机热点" + Environment.NewLine +
                "车机连手机热点时，电脑也连同一个热点，网段会变（常见 192.168.43.x），回来看一眼新地址再填。" + Environment.NewLine + Environment.NewLine +
                "⑦ 验证" + Environment.NewLine +
                "手机浏览器打开 ip-api.com/json，出口 IP 显示为节点所在地就通了；国内网站能正常打开，说明分流没问题。" + Environment.NewLine + Environment.NewLine +
                "⑧ 安全" + Environment.NewLine +
                "开启期间同网段的任何设备都能借你的电脑上网，家里用没问题，咖啡厅、公司、酒店这类公共 Wi-Fi 用完记得关掉这个开关。";

            TextBox body = new TextBox();
            body.Multiline = true;
            body.ReadOnly = true;
            body.ScrollBars = ScrollBars.Vertical;
            body.BorderStyle = BorderStyle.FixedSingle;
            body.BackColor = Color.White;
            body.ForeColor = Ui.Txt;
            body.Font = Ui.F(9.5f, false);
            body.SetBounds(Z(20), Z(68), Z(520), Z(330));
            body.Text = txt.Replace("\n", Environment.NewLine);
            body.TabStop = false;              // 只读正文，别让光标一进来就整段选中
            body.Select(0, 0);
            f.Controls.Add(body);

            PillButton copy = new PillButton();
            copy.Text = "复制地址";
            copy.Style = PillButton.Kind.Gray;
            copy.Small = true;
            copy.Radius = 10f;
            copy.SetBounds(Z(20), Z(412), Z(110), Z(34));
            copy.Click += delegate
            {
                try { Clipboard.SetText(LanAddress()); copy.Text = "已复制"; }
                catch { copy.Text = "复制失败"; }
            };
            f.Controls.Add(copy);

            PillButton ok = new PillButton();
            ok.Text = "知道了";
            ok.Style = PillButton.Kind.Tinted;
            ok.Small = true;
            ok.Radius = 10f;
            ok.SetBounds(Z(430), Z(412), Z(110), Z(34));
            ok.Click += delegate { f.Close(); };
            f.Controls.Add(ok);

            return f;
        }

        void UpdateKernelInfo()
        {
            if (lbKernel == null) return;
            string cfg = Path.Combine(Core.DataDir, "clash.yaml");
            string geo1 = Path.Combine(Core.DataDir, "Country.mmdb");
            string geo2 = Path.Combine(Core.DataDir, "geosite.dat");
            string g1 = File.Exists(geo1) ? (new FileInfo(geo1).Length / 1024).ToString() + " KB" : "缺失";
            string g2 = File.Exists(geo2) ? (new FileInfo(geo2).Length / 1024).ToString() + " KB" : "缺失";
            string sb = "内核    " + (kernelUp ? ("运行中 · 控制端口 127.0.0.1:" + ctrlPort + " · 代理端口 " + port) : "未运行") + "\r\n"
                      + "配置    " + cfg + "\r\n"
                      + "分流库  Country.mmdb " + g1 + " · geosite.dat " + g2 + "\r\n"
                      + "节点    " + nodes.Count + " 个" + (currentNode.Length > 0 ? " · 当前 " + Ui.Clean(currentNode) : "");
            lbKernel.Text = sb;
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
            int oldLogLevel = set.LogLevel;

            // 两个数量项互相约束：上限不能小于保底
            int targetParsed = set.TargetCount;
            foreach (SetRow r in rows)
            {
                if (r.Kind != 0 || r.Txt == null || r.SetI == null) continue;
                int v = ParseInt(r.Txt.Text, r.Di, r.Min, r.Max);
                r.SetI(v);
                if (r.Name == "保底可用节点") targetParsed = v;
            }
            if (set.MaxKeep < targetParsed) set.MaxKeep = targetParsed;
            foreach (SetRow r in rows)
            {
                if (r.Kind == 1 && r.Sw != null && r.SetB != null) r.SetB(r.Sw.Checked);
                else if ((r.Kind == 2 || r.Kind == 3) && r.Txt != null && r.SetS != null)
                    r.SetS(r.Txt.Text == null ? "" : (r.Kind == 2 ? r.Txt.Text.Trim() : r.Txt.Text));
            }
            set.Mode = modeSel;
            set.SwitchMode = switchSel;
            set.LogLevel = logSel;
            Core.LogLevel = set.LogLevel;
            Core.LogDays = set.LogDays;

            ApplyAutoStart();
            if (quiet)
            {
                if (oldPort != set.Port) Core.Log("代理端口改为 " + set.Port + "（下次启用代理生效）");
                if (oldDomestic != set.DomesticDirect) Core.Log("国内直连: " + (set.DomesticDirect ? "开" : "关"));
            }
            SaveSet();
            ApplyFloatUi();
            // 关掉「接管系统代理」就把顶栏那个开关一起关掉并还原注册表，别留着代理停了还断网
            if (swSys != null && !set.TakeSystemProxy && swSys.Checked) swSys.Checked = false;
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
            if (oldLogLevel != set.LogLevel) Core.Log("日志级别改为 " + set.LogLevel + "（1 精简 / 2 标准 / 3 详细）");
            if (!quiet)
            {
                ApplySetToUI();
                SetPage(0);          // 别只把卡片藏起来、页面还停在“设置”，那样看着就是一片空白
                Status("设置已保存 · 门槛 " + set.MinSpeed + " KB/s，保底 " + set.TargetCount + " 个", OK);
            }
            else if (lbSetSub != null)
            {
                lbSetSub.Text = "已自动保存 " + DateTime.Now.ToString("HH:mm:ss") + " · 改动立即生效，无需再点保存";
            }
            UpdateLanAddr();
            Core.Log((quiet ? "设置自动保存: " : "设置已保存: ") + "门槛 " + set.MinSpeed + " 保底 " + set.TargetCount
                     + " 上限 " + set.MaxKeep + " 切换阈值 " + set.SwitchBelow + " 间隔 " + set.CheckSec + "s 剔除=" + set.RemoveDead
                     + " 连续次数=" + set.SwitchStrikes + " 最大延迟=" + set.MaxDelay + " 协议=" + (set.ProtocolAllow == null ? "" : set.ProtocolAllow)
                     + " 排除=" + CountLines(set.ExcludeWords) + "条 自动拉取=" + set.AutoFetch + " 自动代理=" + set.AutoProxy + " 模式=" + set.Mode
                     + " 切换策略=" + set.SwitchMode + " 国内直连=" + set.DomesticDirect + " 局域网=" + set.AllowLan + " 接管系统代理=" + set.TakeSystemProxy
                     + " 自启=" + set.AutoStart + " 每日更新=" + set.DailyFetch + "@" + set.DailyHour + " 每N小时=" + set.UpdateEveryH
                     + " 端口=" + set.Port + " 日志=" + set.LogLevel + "/" + set.LogDays + "天");
        }

        int CountLines(string s)
        {
            if (s == null) return 0;
            int n = 0;
            foreach (string ln in s.Replace("\r", "").Split('\n')) if (ln.Trim().Length > 0) n++;
            return n;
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
            o.Ipv6 = set.Ipv6;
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
                if (set.TargetCount > 200) set.TargetCount = 200;
                if (set.MaxKeep < set.TargetCount) set.MaxKeep = set.TargetCount;
                if (set.AutoTune) ApplyAutoTuneValues();
                if (set.MaxKeep > 200) set.MaxKeep = 200;
                if (set.SwitchStrikes < 1) set.SwitchStrikes = 1;
                if (set.SwitchStrikes > 10) set.SwitchStrikes = 10;
                if (set.LogLevel < 1) set.LogLevel = 2;
                if (set.LogLevel > 3) set.LogLevel = 3;
                if (set.LogDays < 1) set.LogDays = 7;
                if (set.LogDays > 90) set.LogDays = 90;
                if (set.FloatOpacity < 30) set.FloatOpacity = 30;
                if (set.FloatOpacity > 100) set.FloatOpacity = 100;
                if (set.FloatSize < 40) set.FloatSize = 40;
                if (set.FloatSize > 160) set.FloatSize = 160;
                if (set.UIScale < 70 || set.UIScale > 150) set.UIScale = 100;
                if (set.FloatColor == null || set.FloatColor.Length == 0) set.FloatColor = "#FFFFFF";
                Core.LogLevel = set.LogLevel;
                Glass.Level = set.GlassLevel < 0 ? 0 : (set.GlassLevel > 4 ? 4 : set.GlassLevel);
                Core.LogDays = set.LogDays;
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

        // ---------------- 导入 / 导出 / 诊断 ----------------
        void ExportConfig()
        {
            try
            {
                SaveFileDialog d = new SaveFileDialog();
                d.Title = "导出 AirPort 配置";
                d.Filter = "配置文件 (*.json)|*.json";
                d.FileName = "airport-settings.json";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(d.FileName, ser.Serialize(set), new UTF8Encoding(false));
                Core.Log("配置已导出: " + d.FileName);
                ShowToast("配置已导出", Ui.Green);
            }
            catch (Exception ex) { ShowToast("导出失败: " + ex.Message, Ui.Red); Core.Log("导出配置失败: " + ex.Message); }
        }

        void ImportConfig()
        {
            try
            {
                OpenFileDialog d = new OpenFileDialog();
                d.Title = "导入 AirPort 配置";
                d.Filter = "配置文件 (*.json)|*.json|所有文件 (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string js = File.ReadAllText(d.FileName, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Settings s = ser.Deserialize<Settings>(js);
                if (s == null) { ShowToast("文件里没有可用的配置", Ui.Orange); return; }
                set = s;
                if (set.TargetCount < 30) set.TargetCount = 30;
                if (set.TargetCount > 200) set.TargetCount = 200;
                if (set.MaxKeep < set.TargetCount) set.MaxKeep = set.TargetCount;
                ApplySetToUI();
                SaveSet();
                ApplyAutoStart();
                Core.Log("配置已导入: " + d.FileName);
                ShowToast("配置已导入并生效", Ui.Green);
                Status("配置已导入", OK);
            }
            catch (Exception ex) { ShowToast("导入失败: " + ex.Message, Ui.Red); Core.Log("导入配置失败: " + ex.Message); }
        }

        /// <summary>把日志、配置、环境信息打成一个文本包，出问题直接发给我看。</summary>
        void ExportDiagnostic()
        {
            try
            {
                SaveFileDialog d = new SaveFileDialog();
                d.Title = "导出诊断包";
                d.Filter = "诊断包 (*.txt)|*.txt";
                d.FileName = "airport-diag-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
                if (d.ShowDialog(this) != DialogResult.OK) return;

                Core.LogFlush();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("==== AirPort 诊断包 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====");
                sb.AppendLine("版本        " + Application.ProductVersion);
                sb.AppendLine("系统        " + Environment.OSVersion + "  " + (Environment.Is64BitOperatingSystem ? "x64" : "x86"));
                sb.AppendLine("处理器      " + Environment.ProcessorCount + " 核 · 机器名 " + Environment.MachineName);
                sb.AppendLine("代理状态    " + (kernelUp ? "运行中" : "未运行") + " · 端口 " + port + " · 控制端口 " + ctrlPort);
                sb.AppendLine("当前节点    " + currentNode + " · 列表 " + nodes.Count + " 个");
                sb.AppendLine("数据目录    " + Core.DataDir);
                sb.AppendLine();
                sb.AppendLine("---- 设置 ----");
                JavaScriptSerializer ser = new JavaScriptSerializer();
                sb.AppendLine(ser.Serialize(set));
                sb.AppendLine();
                sb.AppendLine("---- clash.yaml ----");
                try
                {
                    string cfg = Path.Combine(Core.DataDir, "clash.yaml");
                    if (File.Exists(cfg)) sb.AppendLine(File.ReadAllText(cfg, Encoding.UTF8));
                    else sb.AppendLine("（未生成）");
                }
                catch (Exception ex) { sb.AppendLine("读取配置失败: " + ex.Message); }
                sb.AppendLine();
                sb.AppendLine("---- 运行日志（末尾 1500 行） ----");
                try
                {
                    string lg = Core.LogPath;
                    if (File.Exists(lg))
                    {
                        string[] lines = File.ReadAllLines(lg, Encoding.UTF8);
                        int from = Math.Max(0, lines.Length - 1500);
                        for (int i = from; i < lines.Length; i++) sb.AppendLine(lines[i]);
                        sb.AppendLine("（共 " + lines.Length + " 行，已附末尾 " + (lines.Length - from) + " 行）");
                    }
                    else sb.AppendLine("（无日志文件）");
                }
                catch (Exception ex) { sb.AppendLine("读取日志失败: " + ex.Message); }

                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(false));
                Core.Log("诊断包已导出: " + d.FileName);
                ShowToast("诊断包已导出", Ui.Green);
            }
            catch (Exception ex) { ShowToast("导出诊断包失败: " + ex.Message, Ui.Red); Core.Log("导出诊断包失败: " + ex.Message); }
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
