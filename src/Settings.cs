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
            public string CustomSources = ""; // 自定义订阅源，一行一个
            public int Port = 7897;           // 本地代理端口
            public bool DailyFetch = true;    // 每天固定时间自动更新节点
            public int DailyHour = 20;        // 自动更新时刻（0-23）
        }

        Settings set = new Settings();

        Card cardSet;
        Label lbSetTitle, lbSetSub, lbSrcTitle, lbSrcHint;
        PillButton btnSetSave, btnSetReset, btnSetClose, btnSetCheck;
        Label[] setLabels;
        FieldBox[] setBoxes;
        TextBox[] setTexts;
        Label[] setUnits;
        Label[] swLabels;
        ToggleSwitch[] swBoxes;
        FieldBox srcBox;
        TextBox txtSrc;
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

            string[] names = new string[] { "最低速度门槛", "保底可用节点", "最多保留节点", "自动切换阈值", "检测间隔" };
            string[] units = new string[] { "KB/s", "个", "个", "KB/s", "秒" };
            setLabels = new Label[names.Length];
            setBoxes = new FieldBox[names.Length];
            setTexts = new TextBox[names.Length];
            setUnits = new Label[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                setLabels[i] = Mk(names[i], 9.5f, false, Ui.Txt);
                cardSet.Controls.Add(setLabels[i]);

                setBoxes[i] = new FieldBox();
                cardSet.Controls.Add(setBoxes[i]);

                setTexts[i] = new TextBox();
                setTexts[i].BorderStyle = BorderStyle.None;
                setTexts[i].TextAlign = HorizontalAlignment.Center;
                setTexts[i].BackColor = Color.FromArgb(242, 242, 247);
                setTexts[i].ForeColor = Ui.Txt;
                setTexts[i].Font = Ui.F(9.5f, false);
                setBoxes[i].Controls.Add(setTexts[i]);

                setUnits[i] = Mk(units[i], 8.5f, false, Ui.Sub);
                cardSet.Controls.Add(setUnits[i]);
            }

            string[] swNames = new string[] { "自动剔除失效节点", "启动时自动拉取测速", "启动时自动开代理", "关闭按钮最小化到托盘" };
            swLabels = new Label[4];
            swBoxes = new ToggleSwitch[4];
            for (int i = 0; i < 4; i++)
            {
                swLabels[i] = Mk(swNames[i], 9.5f, false, Ui.Txt);
                cardSet.Controls.Add(swLabels[i]);
                swBoxes[i] = new ToggleSwitch();
                cardSet.Controls.Add(swBoxes[i]);
            }
            swBoxes[0].Checked = set.RemoveDead;
            swBoxes[1].Checked = set.AutoFetch;
            swBoxes[2].Checked = set.AutoProxy;
            swBoxes[3].Checked = set.CloseToTray;

            lbSrcTitle = Mk("自定义订阅源", 10f, true, Ui.Txt);
            cardSet.Controls.Add(lbSrcTitle);

            lbSrcHint = Mk("一行一个 Clash 订阅地址，会与内置 16 个源一起抓取", 8.5f, false, Ui.Sub);
            cardSet.Controls.Add(lbSrcHint);

            srcBox = new FieldBox();
            cardSet.Controls.Add(srcBox);

            txtSrc = new TextBox();
            txtSrc.Multiline = true;
            txtSrc.ScrollBars = ScrollBars.Vertical;
            txtSrc.BorderStyle = BorderStyle.None;
            txtSrc.BackColor = Color.FromArgb(242, 242, 247);
            txtSrc.ForeColor = Ui.Txt;
            txtSrc.Font = new Font("Consolas", 8.5F);
            srcBox.Controls.Add(txtSrc);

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

            int padX = 26, top = 20;
            lbSetTitle.SetBounds(padX, top, 200, 28);
            lbSetSub.SetBounds(padX, top + 28, 340, 20);
            btnSetClose.SetBounds(SW - padX - 66, top + 4, 66, 30);

            int leftW = (int)((SW - padX * 2) * 0.47);
            int y = top + 66;
            for (int i = 0; i < setLabels.Length; i++)
            {
                setLabels[i].SetBounds(padX, y, leftW - 108, 30);
                setBoxes[i].SetBounds(padX + leftW - 104, y + 2, 62, 28);
                setTexts[i].SetBounds(6, 5, 50, 18);
                setUnits[i].SetBounds(padX + leftW - 36, y + 2, 40, 28);
                y += 36;
            }
            for (int i = 0; i < swBoxes.Length; i++)
            {
                swLabels[i].SetBounds(padX, y + 2, leftW - 68, 30);
                swBoxes[i].SetBounds(padX + leftW - 51, y + 2, 51, 31);
                y += 40;
            }

            int rx = padX + leftW + 24;
            int rw = SW - padX - rx;
            int by = SH - 56;
            lbSrcTitle.SetBounds(rx, top + 66, rw, 24);
            lbSrcHint.SetBounds(rx, top + 90, rw, 18);
            int boxH = by - (top + 112) - 10;
            if (boxH < 90) boxH = 90;
            srcBox.SetBounds(rx, top + 112, rw, boxH);
            txtSrc.SetBounds(10, 8, Math.Max(20, rw - 24), Math.Max(20, boxH - 16));

            btnSetSave.SetBounds(rx, by, 108, 40);
            btnSetCheck.SetBounds(rx + 116, by, 116, 40);
            btnSetReset.SetBounds(rx + 240, by, 96, 40);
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

        void ApplySetToUI()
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
            txtSrc.Text = set.CustomSources == null ? "" : set.CustomSources;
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
            set.MinSpeed = ParseInt(setTexts[0].Text, 120, 10, 5000);
            set.TargetCount = ParseInt(setTexts[1].Text, 30, 30, 50);
            set.MaxKeep = ParseInt(setTexts[2].Text, 50, set.TargetCount, 50);
            set.SwitchBelow = ParseInt(setTexts[3].Text, 130, 20, 5000);
            set.CheckSec = ParseInt(setTexts[4].Text, 12, 5, 600);
            set.RemoveDead = swBoxes[0].Checked;
            set.AutoFetch = swBoxes[1].Checked;
            set.AutoProxy = swBoxes[2].Checked;
            set.CloseToTray = swBoxes[3].Checked;
            set.CustomSources = txtSrc.Text;
            set.Port = ParseInt(txtPort.Text, 7897, 1, 65535);
            ApplySetToUI();
            SaveSet();
            HideSettings();
            Status("设置已保存 · 门槛 " + set.MinSpeed + " KB/s，保底 " + set.TargetCount + " 个", OK);
            Core.Log("设置已保存: 门槛 " + set.MinSpeed + " 保底 " + set.TargetCount + " 上限 " + set.MaxKeep
                     + " 切换阈值 " + set.SwitchBelow + " 间隔 " + set.CheckSec + "s 剔除=" + set.RemoveDead
                     + " 自动拉取=" + set.AutoFetch + " 自动代理=" + set.AutoProxy);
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
