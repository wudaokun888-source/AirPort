// AirPort 设置页 · 帮助与更新：在线客服、常见问题、本机设备码、系统更新、免责声明
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>圆底字母徽标（HIG：头像 44~48，纯色底 + 白色单字）</summary>
    class RoundBadge : Control
    {
        public string Glyph = "客";
        public Color Fill = Ui.Accent;

        public RoundBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
            int d = Math.Min(Width, Height);
            float s = d / 44f;
            Rectangle r = new Rectangle((Width - d) / 2, (Height - d) / 2, d, d);
            using (SolidBrush b = new SolidBrush(Fill)) g.FillEllipse(b, r);
            using (Font f = new Font(Ui.FontCN, 15f * s * Ui.K, FontStyle.Bold, GraphicsUnit.Point))
            using (SolidBrush b = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Glyph, f, b, r, sf);
            }
        }
    }

    public partial class MainForm
    {
        Label lbHelpTitle, lbHelpName, lbHelpSub, lbHelpState, lbHelpHours;
        RoundBadge badgeHelp;
        Label lbFaqHead, lbDevHead, lbDevVal, lbDevHint, lbHelpNote1;
        Label[] lbFaqQ = new Label[4];
        Label[] lbFaqA = new Label[4];
        PillButton btnChatOpen, btnDevCopy2;
        Label lbUpdHead, lbLegalHead;
        ToggleSwitch swAutoUpd;
        Panel sep1, sep2, sep3, sep4;
        SetRow rowHelp;

        static readonly string[] FaqQ = new string[] { "激活码怎么用？", "付款后多久开通？", "会员突然失效了怎么办？", "节点全部连不上怎么办？" };
        static readonly string[] FaqA = new string[] {
            "会员页点「已有激活码 · 去激活」，粘贴后自动识别。",
            "核对到账后直接为你开通，通常几分钟内完成。",
            "把设备码发给客服，核对后可以恢复授权。",
            "先在节点页点「重新测速」，仍然不行再找客服。"
        };

        Panel Sep()
        {
            Panel p = new Panel();
            p.BackColor = Ui.Line;
            p.Height = 1;
            p.Width = 10;
            return p;
        }

        void OpenChat(string prefill)
        {
            using (SupportForm f = new SupportForm(prefill ?? "")) f.ShowDialog(this);
        }

        void BuildHelpUI()
        {
            badgeHelp = new RoundBadge();
            badgeHelp.Glyph = "客";
            badgeHelp.Fill = Ui.Accent;

            lbHelpTitle = Mk("在线客户服务", 9.5f, true, Ui.Txt);
            lbHelpName = Mk("AirPort 客服", 12.5f, true, Ui.Txt);
            lbHelpSub = Mk("Rich · 人工回复，不是机器人", 9f, false, Ui.Sub);
            lbHelpState = Mk("●  在线 · 通常 10 分钟内回复", 8.6f, false, Ui.Green);
            lbHelpHours = Mk("服务时间 每天 09:00 – 23:00，其余时间留言次日上午回复", 8.2f, false, Ui.Sub2);

            btnChatOpen = new PillButton();
            btnChatOpen.Text = "开始在线对话";
            btnChatOpen.Style = PillButton.Kind.Primary;
            btnChatOpen.Radius = 11f;
            btnChatOpen.Click += delegate { OpenChat(""); };

            lbDevHead = Mk("我的设备码", 9.5f, true, Ui.Txt);
            lbDevVal = Mk(Wire.DeviceCode(), 12f, true, Ui.Accent);
            lbDevHint = Mk("把这串码发给客服，核对到账后可以直接为你开通会员，不用再贴激活码", 8.4f, false, Ui.Sub2);
            lbHelpNote1 = Mk("对话记录只保存在本机；客服不会索要支付密码、短信验证码或远程控制权限", 8.4f, false, Ui.Sub2);

            btnDevCopy2 = new PillButton();
            btnDevCopy2.Text = "复制";
            btnDevCopy2.Style = PillButton.Kind.Gray;
            btnDevCopy2.Small = true;
            btnDevCopy2.Radius = 10f;
            btnDevCopy2.Click += delegate
            {
                try { Clipboard.SetText(Wire.DeviceCode()); Status("设备码已复制：" + Wire.DeviceCode(), Ui.Accent); }
                catch { Status("复制失败，请手动记下设备码", Ui.Orange); }
            };

            lbFaqHead = Mk("常见问题", 9.5f, true, Ui.Txt);
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                Label ql = Mk(FaqQ[i], 9.2f, true, Ui.Txt);
                Label al = Mk(FaqA[i], 8.6f, false, Ui.Sub);
                ql.Cursor = Cursors.Hand;
                al.Cursor = Cursors.Hand;
                ql.Click += delegate { OpenChat(FaqQ[idx]); };
                al.Click += delegate { OpenChat(FaqQ[idx]); };
                lbFaqQ[i] = ql;
                lbFaqA[i] = al;
            }

            sep1 = Sep(); sep2 = Sep(); sep3 = Sep(); sep4 = Sep();

            rowHelp = new SetRow();
            rowHelp.Tab = 5;
            rowHelp.Kind = 4;
            rowHelp.Name = "联系客服";
            rowHelp.Keys = "客服 帮助 反馈 作者 联系 设备码 常见问题 付费 激活码 人工";
            rowHelp.H = Ui.Z(700);
            rowHelp.Extra = new Control[] {
                badgeHelp, lbHelpTitle, lbHelpName, lbHelpSub, lbHelpState, lbHelpHours, btnChatOpen,
                sep1, lbDevHead, lbDevVal, btnDevCopy2, lbDevHint, lbHelpNote1,
                sep2, lbFaqHead,
                lbFaqQ[0], lbFaqA[0], lbFaqQ[1], lbFaqA[1], lbFaqQ[2], lbFaqA[2], lbFaqQ[3], lbFaqA[3],
                sep3
            };
            rowHelp.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                int cy = y;
                lbHelpTitle.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(26);

                badgeHelp.SetBounds(x, cy + Ui.Z(6), Ui.Z(46), Ui.Z(46));
                int tx = x + Ui.Z(58);
                int tw = w - Ui.Z(58);
                lbHelpName.SetBounds(tx, cy, tw, Ui.Z(24));
                lbHelpSub.SetBounds(tx, cy + Ui.Z(27), tw, Ui.Z(18));
                lbHelpState.SetBounds(tx, cy + Ui.Z(52), tw, Ui.Z(18));
                lbHelpHours.SetBounds(tx, cy + Ui.Z(76), tw, Ui.Z(17));
                cy += Ui.Z(100);

                btnChatOpen.SetBounds(x, cy, Math.Min(w, Ui.Z(280)), Ui.Z(40));
                cy += Ui.Z(52);

                sep1.SetBounds(x, cy, w, 1);
                cy += Ui.Z(18);

                lbDevHead.SetBounds(x, cy, w - Ui.Z(76), Ui.Z(24));
                cy += Ui.Z(26);
                lbDevVal.SetBounds(x, cy, w - Ui.Z(76), Ui.Z(24));
                btnDevCopy2.SetBounds(x + w - Ui.Z(66), cy + Ui.Z(0), Ui.Z(66), Ui.Z(26));
                cy += Ui.Z(28);
                lbDevHint.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(18);
                lbHelpNote1.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(28);

                sep2.SetBounds(x, cy, w, 1);
                cy += Ui.Z(18);

                lbFaqHead.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(24);
                for (int i = 0; i < 4; i++)
                {
                    lbFaqQ[i].SetBounds(x, cy, w, Ui.Z(18));
                    lbFaqA[i].SetBounds(x, cy + Ui.Z(18), w, Ui.Z(16));
                    cy += Ui.Z(42);
                }
                cy += Ui.Z(-4);

                sep3.SetBounds(x, cy + Ui.Z(10), w, 1);
                rowHelp.H = (cy + Ui.Z(18)) - y;
            };
            foreach (Control cc in rowHelp.Extra) secPanel.Controls.Add(cc);
            rows.Add(rowHelp);

            // ---------------- 系统更新（原来在「更新与切换」，合并到这一页） ----------------
            lbUpdHead = Mk("系统更新", 9.5f, true, Ui.Txt);
            lbVerUpd = Mk("当前 " + Updater.Version + "（电脑端）", 9f, false, Ui.Sub);
            lbUpdHint = Mk("点「检查更新」打开更新页：版本说明、下载与安装都在这一页", 8.4f, false, Ui.Sub2);

            btnCheckUpd = new PillButton();
            btnCheckUpd.Text = "检查更新";
            btnCheckUpd.Style = PillButton.Kind.Gray;
            btnCheckUpd.Small = true;
            btnCheckUpd.Radius = 10f;
            btnCheckUpd.Click += delegate { UpdatePage.ShowPage(this); };

            Label lbAutoUpd = Mk("启动后自动检查更新", 9.2f, false, Ui.Txt);

            swAutoUpd = new ToggleSwitch();
            swAutoUpd.BackColor = Ui.CardBg;
            swAutoUpd.Checked = set.AutoCheckUpdate;
            swAutoUpd.CheckedChanged += delegate { set.AutoCheckUpdate = swAutoUpd.Checked; AutoApply(); };

            SetRow rowUpd = new SetRow();
            rowUpd.Tab = 5;
            rowUpd.Kind = 4;
            rowUpd.Name = "系统更新";
            rowUpd.Keys = "更新 版本 检查 升级 新版本 下载 系统更新 自动";
            rowUpd.H = Ui.Z(150);
            rowUpd.Extra = new Control[] { lbUpdHead, lbVerUpd, btnCheckUpd, lbUpdHint, lbAutoUpd, swAutoUpd };
            rowUpd.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                int cy = y;
                lbUpdHead.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(22);
                lbVerUpd.SetBounds(x, cy + Ui.Z(7), Math.Max(Ui.Z(120), w - Ui.Z(120)), Ui.Z(22));
                btnCheckUpd.SetBounds(x + w - Ui.Z(110), cy, Ui.Z(110), Ui.Z(32));
                cy += Ui.Z(26);
                lbUpdHint.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(30);

                lbAutoUpd.SetBounds(x, cy + Ui.Z(4), Math.Max(Ui.Z(160), w - Ui.Z(64)), Ui.Z(22));
                swAutoUpd.SetBounds(x + w - Ui.Z(51), cy, Ui.Z(51), Ui.Z(31));
                cy += Ui.Z(38);
                rowUpd.H = cy - y;
            };
            foreach (Control cc in rowUpd.Extra) secPanel.Controls.Add(cc);
            rows.Add(rowUpd);

            // ---------------- 免责声明 ----------------
            lbLegalHead = Mk("免责声明与用户协议", 9.5f, true, Ui.Txt);
            btnLegal = new PillButton();
            btnLegal.Text = "查看全文";
            btnLegal.Style = PillButton.Kind.Gray;
            btnLegal.Small = true;
            btnLegal.Radius = 10f;
            btnLegal.Click += delegate { Legal.View(this); };
            lbLegal = Mk("本地代理工具，节点来自公开免费源；请在法律允许的范围内使用", 8.4f, false, Ui.Sub2);

            SetRow rowLegal = new SetRow();
            rowLegal.Tab = 5;
            rowLegal.Kind = 4;
            rowLegal.Name = "免责声明与用户协议";
            rowLegal.Keys = "免责 声明 条款 协议 法律 合规 授权 用户协议";
            rowLegal.H = Ui.Z(70);
            rowLegal.Extra = new Control[] { sep4, lbLegalHead, btnLegal, lbLegal };
            rowLegal.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                int cy = y;
                sep4.SetBounds(x, cy, w, 1);
                cy += Ui.Z(18);
                lbLegalHead.SetBounds(x, cy, Math.Max(Ui.Z(120), w - Ui.Z(120)), Ui.Z(20));
                btnLegal.SetBounds(x + w - Ui.Z(100), cy + Ui.Z(-1), Ui.Z(100), Ui.Z(28));
                cy += Ui.Z(24);
                lbLegal.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(20);
                rowLegal.H = cy - y;
            };
            foreach (Control cc in rowLegal.Extra) secPanel.Controls.Add(cc);
            rows.Add(rowLegal);
        }
    }
}
