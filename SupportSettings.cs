// AirPort 设置页 · 帮助与更新：在线客服、常见问题、本机设备码、系统更新、免责声明
// 版式全部按 Apple HIG 的字阶与栅格：分组标题 13pt 次级灰、正文 15pt、名字 17pt、
// 次要说明 13pt 次级灰且允许两行不裁切、行距 8pt 栅格、同一行的元素同基线。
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
            using (Font f = new Font(Ui.FontCN, 15f * s * Ui.K * 1.3333f, FontStyle.Bold, GraphicsUnit.Pixel))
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
        // ---- macOS 字阶（HIG typography）：11 分组标题 / 13 正文 / 15 主名与设备码 / 11 说明 / 12 控件 ----
        const float FS_HDR = 9.5f;     // 分组标题，与其他功能页的小标题同级
        const float FS_BODY = 9.5f;    // 正文，与「更新与切换」等页的行文字一致
        const float FS_SUB = 9f;       // 次要说明，与其他页的灰色提示一致
        const float FS_NAME = 11f;     // 卡片主名，比正文略大一号即可
        const float FS_CODE = 11f;     // 设备码，与主名同级
        const float FS_BTN = 9.5f;     // 按钮，与正文同级

        static readonly Color HdrColor = Color.FromArgb(110, 110, 115);   // secondaryLabel
        static readonly Color SubColor = Color.FromArgb(142, 142, 147);   // secondaryLabel 深一档
        static readonly Color ChevColor = Color.FromArgb(199, 199, 204);

        Label lbHelpTitle, lbHelpName, lbHelpSub, lbHelpState, lbHelpHours;
        RoundBadge badgeHelp;
        Label lbFaqHead, lbDevHead, lbDevVal, lbDevHint, lbHelpNote1;
        Label[] lbFaqQ = new Label[4];
        Label[] lbFaqA = new Label[4];
        Label[] lbFaqChev = new Label[4];
        PillButton btnChatOpen, btnDevCopy2;
        Label lbUpdHead, lbLegalHead;
        ToggleSwitch swAutoUpd;
        Panel[] sepFaq = new Panel[3];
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

        /// <summary>次级文字用的按钮（灰底胶囊）：32 高，与相邻文字同一中线。</summary>
        PillButton Chip(string text, int w)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Style = PillButton.Kind.Gray;
            b.Radius = 9f;
            b.UseOwnFont = true;
            b.Font = Ui.F(9.5f, false);
            b.Tag = w;
            return b;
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

            lbHelpTitle = Mk("在线客户服务", FS_HDR, false, HdrColor);
            lbHelpName = Mk("AirPort 客服", FS_NAME, true, Ui.Txt);
            lbHelpSub = Mk("Rich · 人工回复，不是机器人", FS_SUB, false, SubColor);
            lbHelpState = Mk("在线 · 通常 10 分钟内回复", FS_SUB, false, Color.FromArgb(36, 138, 61));
            lbHelpHours = Mk("每天 09:00 – 23:00，其余时间留言次日上午回复", FS_SUB, false, SubColor);

            btnChatOpen = new PillButton();
            btnChatOpen.Text = "开始在线对话";
            btnChatOpen.Style = PillButton.Kind.Primary;
            btnChatOpen.Radius = 12f;
            btnChatOpen.UseOwnFont = true;
            btnChatOpen.Font = Ui.F(FS_BTN, true);
            btnChatOpen.Click += delegate { OpenChat(""); };

            lbDevHead = Mk("我的设备码", FS_HDR, false, HdrColor);
            lbDevVal = Mk(Wire.DeviceCode(), FS_CODE, true, Ui.Txt);
            lbDevHint = Mk("把这串码发给客服，核对到账后可以直接为你开通会员，不用再贴激活码", FS_SUB, false, SubColor);
            lbHelpNote1 = Mk("对话记录只保存在本机；客服不会索要支付密码、短信验证码或远程控制权限", FS_SUB, false, SubColor);

            btnDevCopy2 = Chip("复制", 72);

            lbFaqHead = Mk("常见问题", FS_HDR, false, HdrColor);
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                Label ql = Mk(FaqQ[i], FS_BODY, false, Ui.Txt);
                Label al = Mk(FaqA[i], FS_SUB, false, SubColor);
                Label cl = Mk("›", FS_BODY, false, ChevColor);
                cl.TextAlign = ContentAlignment.TopRight;
                ql.Cursor = Cursors.Hand;
                al.Cursor = Cursors.Hand;
                cl.Cursor = Cursors.Hand;
                ql.Click += delegate { OpenChat(FaqQ[idx]); };
                al.Click += delegate { OpenChat(FaqQ[idx]); };
                cl.Click += delegate { OpenChat(FaqQ[idx]); };
                lbFaqQ[i] = ql;
                lbFaqA[i] = al;
                lbFaqChev[i] = cl;
            }
            for (int i = 0; i < 3; i++) sepFaq[i] = Sep();

            rowHelp = new SetRow();
            rowHelp.Tab = 5;
            rowHelp.Kind = 4;
            rowHelp.Name = "联系客服";
            rowHelp.Keys = "客服 帮助 反馈 作者 联系 设备码 常见问题 付费 激活码 人工";
            rowHelp.H = Ui.Z(700);
            rowHelp.Extra = new Control[] {
                badgeHelp, lbHelpTitle, lbHelpName, lbHelpSub, lbHelpState, lbHelpHours, btnChatOpen,
                lbDevHead, lbDevVal, btnDevCopy2, lbDevHint, lbHelpNote1,
                lbFaqHead,
                lbFaqQ[0], lbFaqA[0], lbFaqChev[0], sepFaq[0],
                lbFaqQ[1], lbFaqA[1], lbFaqChev[1], sepFaq[1],
                lbFaqQ[2], lbFaqA[2], lbFaqChev[2], sepFaq[2],
                lbFaqQ[3], lbFaqA[3], lbFaqChev[3]
            };
            rowHelp.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                int cy = y;

                // ---- 在线客户服务 ----
                lbHelpTitle.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(22);
                badgeHelp.SetBounds(x, cy + Ui.Z(1), Ui.Z(40), Ui.Z(40));
                int tx = x + Ui.Z(52);
                int tw = w - Ui.Z(52);
                lbHelpName.SetBounds(tx, cy, tw, Ui.Z(20));
                lbHelpSub.SetBounds(tx, cy + Ui.Z(19), tw, Ui.Z(17));
                lbHelpState.SetBounds(tx, cy + Ui.Z(36), tw, Ui.Z(17));
                lbHelpHours.SetBounds(tx, cy + Ui.Z(53), tw, Ui.Z(17));
                cy += Ui.Z(70);

                btnChatOpen.SetBounds(x, cy, Math.Min(w, Ui.Z(150)), Ui.Z(30));
                cy += Ui.Z(30 + 22);

                // ---- 我的设备码 ----
                lbDevHead.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(21);
                lbDevVal.SetBounds(x, cy, w - Ui.Z(84), Ui.Z(20));
                btnDevCopy2.SetBounds(x + w - Ui.Z(60), cy - Ui.Z(3), Ui.Z(60), Ui.Z(26));
                cy += Ui.Z(23);
                lbDevHint.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(19);
                lbHelpNote1.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(17 + 22);

                // ---- 常见问题 ----
                lbFaqHead.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(21);
                for (int i = 0; i < 4; i++)
                {
                    lbFaqQ[i].SetBounds(x, cy, w - Ui.Z(28), Ui.Z(20));
                    lbFaqChev[i].SetBounds(x + w - Ui.Z(18), cy, Ui.Z(18), Ui.Z(20));
                    lbFaqA[i].SetBounds(x, cy + Ui.Z(21), w, Ui.Z(17));
                    if (i < 3) sepFaq[i].SetBounds(x, cy + Ui.Z(44), w, 1);
                    cy += Ui.Z(50);
                }
                cy += Ui.Z(32);
                rowHelp.H = (cy - y);
            };
            // 客服入口已整体搬到「会员」页（会员页底部的「联系客服」卡）：
            // 设置页不再重复放一份，避免两处设备码不一致、红点指不到具体按钮。
            // 上面这些控件保留构建但不挂到设置页，供后续复用。

            // ---------------- 系统更新 ----------------
            lbUpdHead = Mk("系统更新", FS_HDR, false, HdrColor);
            // 行内红点：和侧栏「设置」上的点同源，贴在「系统更新」标题右缘 —— 不点进来也知道是哪一项要处理
            dotUpdRow = new DotBadge();
            dotUpdRow.Size = new Size(Ui.Z(8), Ui.Z(8));
            dotUpdRow.Visible = false;
            dotUpdRow.BackColor = Ui.CardBg;
            secPanel.Controls.Add(dotUpdRow);
            lbVerUpd = Mk("当前版本 " + Updater.Version + "（电脑端）", FS_BODY, false, Ui.Txt);
            lbUpdHint = Mk("点「检查更新」打开更新页：版本说明、下载与安装都在这一页", FS_SUB, false, SubColor);

            btnCheckUpd = Chip("检查更新", 108);
            btnCheckUpd.Style = PillButton.Kind.Gray;
            btnCheckUpd.Click += delegate { MarkUpdSeen(); UpdatePage.ShowPage(this); };

            Label lbAutoUpd = Mk("启动后自动检查更新", FS_BODY, false, Ui.Txt);

            swAutoUpd = new ToggleSwitch();
            swAutoUpd.BackColor = Ui.CardBg;
            swAutoUpd.Checked = set.AutoCheckUpdate;
            swAutoUpd.CheckedChanged += delegate { set.AutoCheckUpdate = swAutoUpd.Checked; AutoApply(); };

            SetRow rowUpd = new SetRow();
            rowUpd.Tab = 5;
            rowUpd.Kind = 4;
            rowUpd.Name = "系统更新";
            rowUpd.Keys = "更新 版本 检查 升级 新版本 下载 系统更新 自动";
            rowUpd.H = Ui.Z(160);
            rowUpd.Extra = new Control[] { lbUpdHead, lbVerUpd, btnCheckUpd, lbUpdHint, lbAutoUpd, swAutoUpd };
            rowUpd.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                int cy = y;
                lbUpdHead.SetBounds(x, cy, w, Ui.Z(18));
                if (dotUpdRow != null)
                {
                    // 红点跟着标题文字右缘走，与标题中线同轴（HIG：指示点属于标签的附属信息）
                    Size hs = TextRenderer.MeasureText(lbUpdHead.Text, lbUpdHead.Font);
                    dotUpdRow.SetBounds(x + hs.Width + Ui.Z(3), cy + (Ui.Z(18) - Ui.Z(8)) / 2, Ui.Z(8), Ui.Z(8));
                    dotUpdRow.BringToFront();   // 标题 Label 铺满整行，红点必须压在它上面才看得见
                }
                cy += Ui.Z(21);

                // 版本号与按钮同一中线：文字 20 高、按钮 26 高，中心都对到 cy+13
                lbVerUpd.SetBounds(x, cy + Ui.Z(3), Math.Max(Ui.Z(120), w - Ui.Z(112)), Ui.Z(20));
                btnCheckUpd.SetBounds(x + w - Ui.Z(96), cy, Ui.Z(96), Ui.Z(26));
                cy += Ui.Z(32);

                lbUpdHint.SetBounds(x, cy, w, Ui.Z(17));
                cy += Ui.Z(21);

                lbAutoUpd.SetBounds(x, cy + Ui.Z(4), Math.Max(Ui.Z(160), w - Ui.Z(60)), Ui.Z(20));
                swAutoUpd.SetBounds(x + w - Ui.Z(33), cy + Ui.Z(4), Ui.Z(33), Ui.Z(20));
                cy += Ui.Z(36);
                rowUpd.H = cy - y;
            };
            foreach (Control cc in rowUpd.Extra) secPanel.Controls.Add(cc);
            rows.Add(rowUpd);

            // ---------------- 免责声明 ----------------
            lbLegalHead = Mk("免责声明与用户协议", FS_HDR, false, HdrColor);
            btnLegal = Chip("查看全文", 96);
            btnLegal.Click += delegate { Legal.View(this); };
            lbLegal = Mk("本地代理工具，节点来自公开免费源；请在法律允许的范围内使用", FS_SUB, false, SubColor);

            SetRow rowLegal = new SetRow();
            rowLegal.Tab = 5;
            rowLegal.Kind = 4;
            rowLegal.Name = "免责声明与用户协议";
            rowLegal.Keys = "免责 声明 条款 协议 法律 合规 授权 用户协议";
            rowLegal.H = Ui.Z(70);
            rowLegal.Extra = new Control[] { lbLegalHead, btnLegal, lbLegal };
            rowLegal.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                int cy = y;
                lbLegalHead.SetBounds(x, cy + Ui.Z(5), Math.Max(Ui.Z(120), w - Ui.Z(106)), Ui.Z(18));
                btnLegal.SetBounds(x + w - Ui.Z(90), cy, Ui.Z(90), Ui.Z(28));
                cy += Ui.Z(32);
                lbLegal.SetBounds(x, cy, w, Ui.Z(18));
                cy += Ui.Z(22);
                rowLegal.H = cy - y;
            };
            foreach (Control cc in rowLegal.Extra) secPanel.Controls.Add(cc);
            rows.Add(rowLegal);
        }
    }
}
