using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AirPort
{
    public partial class MainForm
    {
        // ---------------- 首页新增控件 ----------------
        Spark spark;
        Label lbSparkCap;
        Card cardS1, cardS2, cardS3;
        Label lbS1Cap, lbS1Val, lbS2Cap, lbS2Val, lbS3Cap, lbS3Val;
        PillButton btnSortSpeed, btnSortDelay, btnRetest;
        System.Windows.Forms.Timer uiTimer;

        // 节点清单（程序内）
        Card cardInv;
        NodeList invList;
        Label lbInvTitle, lbInvHint;
        PillButton btnInvSpeed, btnInvDelay, btnInvExport, btnInvClose, btnInvRetest;
        bool invOpen = false;

        List<float> hist = new List<float>();
        int sortMode = 0;              // 0 按速度  1 按延迟
        DateTime connectAt = DateTime.MinValue;
        int curDelay = 0;

        void BuildHome()
        {
            spark = new Spark();
            cardHero.Controls.Add(spark);

            lbSparkCap = Mk("最近 60 秒实时速度", 9f, false, Ui.Sub2);
            cardHero.Controls.Add(lbSparkCap);

            cardS1 = new Card(); cardS1.Radius = 14f; cardS1.UseShadow = false;
            cardS2 = new Card(); cardS2.Radius = 14f; cardS2.UseShadow = false;
            cardS3 = new Card(); cardS3.Radius = 14f; cardS3.UseShadow = false;
            Controls.Add(cardS1); Controls.Add(cardS2); Controls.Add(cardS3);

            lbS1Cap = Mk("当前延迟", 8.0f, false, Ui.Sub); lbS1Val = Mk("未连接", 18f, true, Ui.Sub2);
            lbS2Cap = Mk("已连接时长", 8.0f, false, Ui.Sub); lbS2Val = Mk("未连接", 18f, true, Ui.Sub2);
            lbS3Cap = Mk("可用节点", 8.0f, false, Ui.Sub); lbS3Val = Mk("0", 18f, true, Ui.Txt);
            cardS1.Controls.Add(lbS1Cap); cardS1.Controls.Add(lbS1Val);
            cardS2.Controls.Add(lbS2Cap); cardS2.Controls.Add(lbS2Val);
            cardS3.Controls.Add(lbS3Cap); cardS3.Controls.Add(lbS3Val);

            btnSortSpeed = new PillButton(); btnSortSpeed.Text = "按速度"; btnSortSpeed.Small = true; btnSortSpeed.Radius = 9f;
            btnSortSpeed.Style = PillButton.Kind.Tinted;
            btnSortSpeed.Click += delegate { sortMode = 0; FillList(); };
            cardList.Controls.Add(btnSortSpeed);

            btnSortDelay = new PillButton(); btnSortDelay.Text = "按延迟"; btnSortDelay.Small = true; btnSortDelay.Radius = 9f;
            btnSortDelay.Style = PillButton.Kind.Plain;
            btnSortDelay.Click += delegate { sortMode = 1; FillList(); };
            cardList.Controls.Add(btnSortDelay);

            btnRetest = new PillButton(); btnRetest.Text = "重新测速"; btnRetest.Small = true; btnRetest.Style = PillButton.Kind.Gray;
            btnRetest.Style = PillButton.Kind.Gray;
            btnRetest.Click += delegate { BeginRetest(); };
            cardList.Controls.Add(btnRetest);

            BuildInventory();

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { TickStats(); TickFetchClock(); };
            uiTimer.Start();
        }

        void BuildInventory()
        {
            cardInv = new Card();
            cardInv.Radius = 20f;
            cardInv.Visible = false;
            Controls.Add(cardInv);

            lbInvTitle = Mk("节点清单", 12f, true, Ui.Txt);
            cardInv.Controls.Add(lbInvTitle);

            lbInvHint = Mk("双击任意节点即可切换；点表头按钮调整排序", 8.0f, false, Ui.Sub);
            cardInv.Controls.Add(lbInvHint);

            btnInvSpeed = new PillButton(); btnInvSpeed.Text = "按速度排序"; btnInvSpeed.Style = PillButton.Kind.Tinted; btnInvSpeed.Small = true; btnInvSpeed.Radius = 9f;
            btnInvSpeed.Click += delegate { sortMode = 0; FillList(); };
            cardInv.Controls.Add(btnInvSpeed);

            btnInvDelay = new PillButton(); btnInvDelay.Text = "按延迟排序"; btnInvDelay.Style = PillButton.Kind.Plain; btnInvDelay.Small = true; btnInvDelay.Radius = 9f;
            btnInvDelay.Click += delegate { sortMode = 1; FillList(); };
            cardInv.Controls.Add(btnInvDelay);

            btnInvExport = new PillButton(); btnInvExport.Text = "导出 CSV"; btnInvExport.Style = PillButton.Kind.Plain; btnInvExport.Small = true; btnInvExport.Radius = 9f;
            btnInvExport.Click += delegate { ExportCsv(); };
            cardInv.Controls.Add(btnInvExport);

            btnInvRetest = new PillButton(); btnInvRetest.Text = "重新测速"; btnInvRetest.Style = PillButton.Kind.Gray; btnInvRetest.Small = true;
            btnInvRetest.Click += delegate { BeginRetest(); };
            cardInv.Controls.Add(btnInvRetest);

            btnInvClose = new PillButton(); btnInvClose.Text = "关闭"; btnInvClose.Style = PillButton.Kind.Gray; btnInvClose.Small = true; btnInvClose.Radius = 9f;
            btnInvClose.Click += delegate { HideInventory(); };
            cardInv.Controls.Add(btnInvClose);

            invList = new NodeList();
            invList.RowActivated += delegate { ManualSwitchFromInventory(); };
            cardInv.Controls.Add(invList);
        }

        void TickStats()
        {
            if (kernelUp && connectAt != DateTime.MinValue)
            {
                TimeSpan ts = DateTime.Now.Subtract(connectAt);
                lbS2Val.Text = ts.TotalHours >= 1
                    ? ((int)ts.TotalHours).ToString("00") + ":" + ts.Minutes.ToString("00") + ":" + ts.Seconds.ToString("00")
                    : ((int)ts.TotalMinutes).ToString("00") + ":" + ts.Seconds.ToString("00");
                lbS2Val.ForeColor = Ui.Txt;
                if (curDelay > 0) { lbS1Val.Text = curDelay + " ms"; lbS1Val.ForeColor = Ui.Txt; }
                else { lbS1Val.Text = "检测中"; lbS1Val.ForeColor = Ui.Sub; }
            }
            else
            {
                lbS2Val.Text = "未连接";
                lbS2Val.ForeColor = Ui.Sub2;
                lbS1Val.Text = "未连接";
                lbS1Val.ForeColor = Ui.Sub2;
            }
            lbS3Val.Text = nodes.Count.ToString();
        }

        void PushSpeed(double sp)
        {
            Safe(delegate
            {
                if (hist.Count >= 40) hist.RemoveAt(0);
                hist.Add((float)Math.Max(0, sp));
                spark.Values = hist.ToArray();
                spark.Invalidate();
            });
        }

        void SetDelay(int ms)
        {
            curDelay = ms;
            Safe(delegate
            {
                if (ms > 0) { lbS1Val.Text = ms + " ms"; lbS1Val.ForeColor = Ui.Txt; }
                else if (kernelUp) { lbS1Val.Text = "检测中"; lbS1Val.ForeColor = Ui.Sub; }
                else { lbS1Val.Text = "未连接"; lbS1Val.ForeColor = Ui.Sub2; }
            });
        }

        List<Node> SortedNodes()
        {
            List<Node> copy = new List<Node>();
            foreach (Node n in nodes)
            {
                if (countrySel == "全部" || CountryOf(n) == countrySel) copy.Add(n);
            }
            // 设了「优先连接地区」就把该地区的节点顶到最前面，地区内再按当前排序方式排；
            // 其余节点照常排在后面，不影响查看全部。
            string prefer = (set == null || set.PreferCountry == null) ? "" : set.PreferCountry;
            if (prefer.Length > 0)
            {
                if (sortMode == 0)
                    copy.Sort(delegate(Node a, Node b)
                    {
                        // 先按「能不能用」分层：网页打不开 / 被右键忽略的统一沉到列表底部
                        int ta = RankOf(a), tb = RankOf(b);
                        if (ta != tb) return ta.CompareTo(tb);
                        int pa = CountryOf(a) == prefer ? 0 : 1;
                        int pb = CountryOf(b) == prefer ? 0 : 1;
                        if (pa != pb) return pa.CompareTo(pb);
                        return b.SpeedKB.CompareTo(a.SpeedKB);
                    });
                else
                    copy.Sort(delegate(Node a, Node b)
                    {
                        int ta = RankOf(a), tb = RankOf(b);
                        if (ta != tb) return ta.CompareTo(tb);
                        int pa = CountryOf(a) == prefer ? 0 : 1;
                        int pb = CountryOf(b) == prefer ? 0 : 1;
                        if (pa != pb) return pa.CompareTo(pb);
                        int da = a.Delay <= 0 ? 99999 : a.Delay;
                        int db = b.Delay <= 0 ? 99999 : b.Delay;
                        return da.CompareTo(db);
                    });
                return copy;
            }
            if (sortMode == 0)
                copy.Sort(delegate(Node a, Node b)
                {
                    int ta = RankOf(a), tb = RankOf(b);
                    if (ta != tb) return ta.CompareTo(tb);
                    return b.SpeedKB.CompareTo(a.SpeedKB);
                });
            else
                copy.Sort(delegate(Node a, Node b)
                {
                    int ta = RankOf(a), tb = RankOf(b);
                    if (ta != tb) return ta.CompareTo(tb);
                    int da = a.Delay <= 0 ? 99999 : a.Delay;
                    int db = b.Delay <= 0 ? 99999 : b.Delay;
                    return da.CompareTo(db);
                });
            return copy;
        }

        void ShowInventory()
        {
            if (nodes.Count == 0) { ShowToast("还没有节点，先点「获取免费节点」", Ui.Orange); return; }
            invOpen = true;
            cardInv.Visible = true;
            cardInv.BringToFront();
            FillList();
            LayoutInventory();
            btnSortSpeed.Style = sortMode == 0 ? PillButton.Kind.Tinted : PillButton.Kind.Plain;
            btnSortDelay.Style = sortMode == 1 ? PillButton.Kind.Tinted : PillButton.Kind.Plain;
        }

        void HideInventory()
        {
            invOpen = false;
            cardInv.Visible = false;
        }

        void LayoutInventory()
        {
            if (cardInv == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            int IW = Math.Min(w - 60, 860);
            int IH = Math.Min(h - 110, 560);
            cardInv.SetBounds((w - IW) / 2, (h - IH) / 2, IW, IH);

            lbInvTitle.SetBounds(Z(24), Z(18), Z(300), Z(26));
            lbInvHint.SetBounds(Z(24), Z(44), IW - Z(300), Z(20));
            btnInvClose.SetBounds(IW - Z(24) - Z(60), Z(16), Z(60), Z(30));
            btnInvExport.SetBounds(IW - Z(24) - Z(60) - Z(82), Z(16), Z(82), Z(30));
            btnInvSpeed.SetBounds(IW - Z(24) - Z(60) - Z(82) - Z(88), Z(16), Z(88), Z(30));
            btnInvDelay.SetBounds(IW - Z(24) - Z(60) - Z(82) - Z(88) - Z(92), Z(16), Z(92), Z(30));
            if (btnInvRetest != null) btnInvRetest.SetBounds(IW - Z(24) - Z(60) - Z(82) - Z(88) - Z(92) - Z(100), Z(16), Z(96), Z(30));
            invList.SetBounds(Z(10), Z(78), IW - Z(20), IH - Z(96));
        }

        void ManualSwitchFromInventory()
        {
            NodeList.Row sel = invList.SelectedRow;
            if (sel == null) return;
            if (!kernelUp)
            {
                // 代理没开也能先选：记下选择，启用代理时用它
                preferredNode = sel.Name;
                currentNode = sel.Name;
                SetHeroNode(sel.Name, false, "已选中 · 点「启用代理」就用它");
                Status("已选中 " + sel.Name + "，启用代理后使用该节点", OK);
                ShowToast("已选中 " + sel.Name + "，点「启用代理」就会用它", Ui.Accent);
                FillList();
                Core.Log("预选节点（代理未启动）: " + sel.Name);
                return;
            }
            if (Core.SwitchNode(ctrlPort, GROUP, sel.Name, "np"))
            {
                currentNode = sel.Name;
                SetHeroNode(sel.Name, true, "127.0.0.1:" + port + " · 已手动切换");
                Status("已手动切换到 " + sel.Name, OK);
                ShowToast("已切换到 " + sel.Name, Ui.Accent);
                Core.Log("手动切换: " + sel.Name);
                FillList();
            }
        }

        void ExportCsv()
        {
            try
            {
                string p = Path.Combine(Core.DataDir, "nodes.csv");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("节点,协议,服务器,端口,实测速度KBps,延迟ms");
                foreach (Node n in SortedNodes())
                    sb.AppendLine(n.Name + "," + n.Type + "," + n.Server + "," + n.Port + "," + Math.Round(n.SpeedKB) + "," + n.Delay);
                File.WriteAllText(p, sb.ToString(), new UTF8Encoding(true));
                ShowToast("已导出到 " + p, Ui.Green);
                Core.Log("导出节点清单: " + p);
            }
            catch (Exception ex) { ShowToast("导出失败: " + ex.Message, Ui.Red); }
        }
    }
}

