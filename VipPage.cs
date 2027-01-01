using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AirPort
{
    // ---------------- 会员页：状态 / 两档套餐 / 收款码付款 / 激活码 ----------------
    public partial class MainForm
    {
        Card cardVipStatus, cardVipQr, cardVipBuy, cardVipAct, cardVipHelp;
        Label lbVipTitle, lbVipState, lbVipDev, lbQrCap, lbVipAmt, lbVipAmtCap;
        Panel vipHair;   // 身份卡里的发丝分隔线（非会员时不用）
        Label lbVipPlan, lbVipFlag;
        Label lbBuyCap, lbPlanNote, lbTxnCap, lbTxnHint, lbActCap, lbActHint;
        Label lbVipDisc;
        Label lbVipHelpName, lbVipHelpSub, lbVipHelpState;
        PillButton btnVipCopy, btnPlanYear, btnPlanLife, btnTxn, btnAct, btnVipChat;
        RoundBadge badgeVipHelp;
        // 已开通页下半部分：会员权益卡 + 版本与更新行
        Card cardVipPerk, cardVipVer;
        Label lbPerkHead, lbPerkFoot, lbVerName, lbVerState, lbVerChev;
        RoundBadge[] badgePerk = new RoundBadge[3];
        Label[] lbPerkName = new Label[3], lbPerkFree = new Label[3];
        Panel[] sepPerk = new Panel[2];
        bool dotHelpOn;
        Rectangle dotHelpRect;
        PictureBox picQr;
        FieldBox fieldTxn, fieldCode;
        TextBox txtTxn, txtCode;
        System.Windows.Forms.Timer vipTimer;
        bool vipPolling;
        bool planYear = true;

        void BuildVipPage()
        {
            cardVipStatus = new Card(); cardVipStatus.Radius = 16f;
            Controls.Add(cardVipStatus);
            lbVipTitle = Mk("会员中心", 12f, true, Ui.Txt);
            cardVipStatus.Controls.Add(lbVipTitle);
            // 当前会员状态：大字档位 + 右侧开通状态 + 下方一行明细
            lbVipPlan = Mk("免费版", 15f, true, Ui.Txt);
            cardVipStatus.Controls.Add(lbVipPlan);
            lbVipFlag = Mk("未开通", 9f, false, Ui.Sub);
            lbVipFlag.TextAlign = ContentAlignment.MiddleRight;
            cardVipStatus.Controls.Add(lbVipFlag);
            lbVipState = Mk("免费版", 9f, false, Ui.Sub);
            cardVipStatus.Controls.Add(lbVipState);
            lbVipDev = Mk("设备码 —", 9f, false, Ui.Sub);
            cardVipStatus.Controls.Add(lbVipDev);
            btnVipCopy = new PillButton();
            btnVipCopy.Text = "复制设备码";
            btnVipCopy.Style = PillButton.Kind.Tinted;
            btnVipCopy.Radius = 11f;
            btnVipCopy.Small = true;
            btnVipCopy.Click += delegate
            {
                try { Clipboard.SetText(Vip.DeviceCode); ShowToast("设备码已复制：" + Vip.DeviceCode, Ui.Green); }
                catch { ShowToast("设备码 " + Vip.DeviceCode, Ui.Txt); }
            };
            cardVipStatus.Controls.Add(btnVipCopy);

            // 已开通时，状态卡换成「身份卡」：PRO 小标 → 档位大字 → 有效期 → 发丝线 → 设备码
            vipHair = new Panel();
            vipHair.BackColor = Color.FromArgb(38, 255, 255, 255);
            vipHair.Visible = false;
            cardVipStatus.Controls.Add(vipHair);

            // ---- 左：收款码 ----
            cardVipQr = new Card(); cardVipQr.Radius = 16f;
            Controls.Add(cardVipQr);
            lbQrCap = Mk("微信扫码付款", 9f, false, Ui.Sub);
            cardVipQr.Controls.Add(lbQrCap);
            picQr = new PictureBox();
            picQr.SizeMode = PictureBoxSizeMode.Zoom;
            picQr.BackColor = Color.White;
            Image img = Vip.QrImage();
            if (img != null) picQr.Image = img;
            cardVipQr.Controls.Add(picQr);
            lbVipAmt = Mk("¥19.9", 22f, true, Ui.Accent);
            lbVipAmt.TextAlign = ContentAlignment.MiddleCenter;
            cardVipQr.Controls.Add(lbVipAmt);
            lbVipAmtCap = Mk("年会员 · 365 天", 9f, false, Ui.Sub);
            lbVipAmtCap.TextAlign = ContentAlignment.MiddleCenter;
            cardVipQr.Controls.Add(lbVipAmtCap);

            // ---- 右：套餐 + 交易单号 ----
            cardVipBuy = new Card(); cardVipBuy.Radius = 16f;
            Controls.Add(cardVipBuy);
            lbBuyCap = Mk("选择套餐", 9f, false, Ui.Sub);
            cardVipBuy.Controls.Add(lbBuyCap);

            btnPlanYear = PlanButton("年会员　¥19.9");
            btnPlanYear.Click += delegate { SelectPlan(true); };
            cardVipBuy.Controls.Add(btnPlanYear);

            btnPlanLife = PlanButton("终身会员　¥49.9");
            btnPlanLife.Click += delegate { SelectPlan(false); };
            cardVipBuy.Controls.Add(btnPlanLife);

            lbPlanNote = Mk("年会员 ¥19.9 · 365 天", 9f, false, Ui.Sub);
            cardVipBuy.Controls.Add(lbPlanNote);

            // 免责条款：跟在两档价格下面，说清「虚拟服务 + 公开节点 + 自担风险」
            lbVipDisc = Mk("免责条款：会员为虚拟服务，开通后不支持退款；节点均采集自公开网络，仅供个人学习与技术测试，请在遵守当地法律法规的前提下使用，因使用产生的任何后果由使用者自行承担。", 9f, false, Ui.Sub);
            cardVipBuy.Controls.Add(lbVipDisc);

            lbTxnCap = Mk("付款后提交交易单号", 9f, false, Ui.Sub);
            cardVipBuy.Controls.Add(lbTxnCap);

            fieldTxn = new FieldBox();
            cardVipBuy.Controls.Add(fieldTxn);
            txtTxn = new TextBox();
            txtTxn.BorderStyle = BorderStyle.None;
            txtTxn.BackColor = Color.FromArgb(242, 242, 247);
            txtTxn.ForeColor = Ui.Txt;
            txtTxn.Font = Ui.F(8f, false);
            fieldTxn.Controls.Add(txtTxn);

            btnTxn = new PillButton();
            btnTxn.Text = "已付款 · 通知作者";
            btnTxn.Style = PillButton.Kind.Primary;
            btnTxn.Radius = 12f;
            btnTxn.UseOwnFont = true;
            btnTxn.Font = Ui.F(10f, true);
            btnTxn.Click += delegate { SubmitPay(); };
            cardVipBuy.Controls.Add(btnTxn);

            lbTxnHint = Mk("微信支付凭证里的交易单号，核对后自动开通。", 9f, false, Ui.Sub);
            cardVipBuy.Controls.Add(lbTxnHint);

            // ---- 底部：激活码 ----
            cardVipAct = new Card(); cardVipAct.Radius = 16f;
            Controls.Add(cardVipAct);
            lbActCap = Mk("已有激活码", 9f, false, Ui.Sub);
            cardVipAct.Controls.Add(lbActCap);

            fieldCode = new FieldBox();
            cardVipAct.Controls.Add(fieldCode);
            txtCode = new TextBox();
            txtCode.BorderStyle = BorderStyle.None;
            txtCode.BackColor = Color.FromArgb(242, 242, 247);
            txtCode.ForeColor = Ui.Txt;
            txtCode.Font = Ui.F(9f, false);
            txtCode.TextChanged += delegate { AutoFillCode(); };
            fieldCode.Controls.Add(txtCode);

            btnAct = new PillButton();
            btnAct.Text = "激活会员";
            btnAct.Style = PillButton.Kind.Gray;
            btnAct.Radius = 12f;
            btnAct.UseOwnFont = true;
            btnAct.Font = Ui.F(10f, true);
            btnAct.Click += delegate { ActivateCode(); };
            cardVipAct.Controls.Add(btnAct);

            lbActHint = Mk("粘贴 16 位激活码，带说明文字也能识别。", 9f, false, Ui.Sub);
            cardVipAct.Controls.Add(lbActHint);

            // ---- 联系客服：放在会员页，付款/开通/掉会员都在这一页能直接问作者 ----
            cardVipHelp = new Card(); cardVipHelp.Radius = 16f;
            Controls.Add(cardVipHelp);
            // 未读点直接画在卡片上：不再用子控件，避免被同层的透明 Label 盖掉
            cardVipHelp.Paint += delegate(object s, PaintEventArgs e)
            {
                if (!dotHelpOn) return;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (SolidBrush b = new SolidBrush(Ui.Red))
                    e.Graphics.FillEllipse(b, dotHelpRect);
            };
            badgeVipHelp = new RoundBadge();
            badgeVipHelp.Glyph = "客";
            badgeVipHelp.Fill = Ui.Accent;
            badgeVipHelp.BackColor = Ui.CardBg;
            cardVipHelp.Controls.Add(badgeVipHelp);
            lbVipHelpName = Mk("联系客服", 10f, true, Ui.Txt);
            cardVipHelp.Controls.Add(lbVipHelpName);
            lbVipHelpSub = Mk("Rich · 人工回复，不是机器人", 9f, false, Ui.Sub);
            cardVipHelp.Controls.Add(lbVipHelpSub);
            lbVipHelpState = Mk("在线 · 通常 10 分钟内回复", 9f, false, Ui.Green);
            cardVipHelp.Controls.Add(lbVipHelpState);
            btnVipChat = new PillButton();
            btnVipChat.Text = "开始在线对话";
            btnVipChat.Style = PillButton.Kind.Primary;
            btnVipChat.Radius = 12f;
            btnVipChat.UseOwnFont = true;
            btnVipChat.Font = Ui.F(10f, true);
            btnVipChat.Click += delegate
            {
                try { Core.Log("[vip] 点击开始在线对话"); } catch { }
                try { OpenChat(""); }
                catch (Exception ex) { try { Core.Log("[vip] openchat err: " + ex.Message); } catch { } }
            };
            cardVipHelp.Controls.Add(btnVipChat);

            // ---- 会员权益：已开通页的第二张卡。只写真实存在的三件事，
            //      右边那列灰色小字对照免费版额度，一眼能看出年卡买到了什么 ----
            cardVipPerk = new Card(); cardVipPerk.Radius = 16f;
            Controls.Add(cardVipPerk);
            lbPerkHead = Mk("会员权益", 9f, false, Ui.Sub);
            cardVipPerk.Controls.Add(lbPerkHead);
            string[] perkName = new string[] { "获取节点不限次数", "代理不限时长", "悬浮窗实时速率" };
            string[] perkFree = new string[] { "免费版每天 2 次", "免费版累计 30 分钟", "免费版不提供" };
            for (int i = 0; i < 3; i++)
            {
                RoundBadge b = new RoundBadge();
                b.Glyph = "✓";
                b.Fill = Ui.Green;
                b.BackColor = Ui.CardBg;
                cardVipPerk.Controls.Add(b);
                badgePerk[i] = b;
                Label nm = Mk(perkName[i], 10f, false, Ui.Txt);
                cardVipPerk.Controls.Add(nm);
                lbPerkName[i] = nm;
                Label fr = Mk(perkFree[i], 9f, false, Ui.Sub);
                fr.TextAlign = ContentAlignment.MiddleRight;
                cardVipPerk.Controls.Add(fr);
                lbPerkFree[i] = fr;
            }
            lbPerkFoot = Mk("到期后自动转免费版，已获取的节点与订阅配置全部保留。", 9f, false, Ui.Sub);
            cardVipPerk.Controls.Add(lbPerkFoot);
            for (int i = 0; i < 2; i++)
            {
                Panel sp = new Panel();
                sp.BackColor = Color.FromArgb(242, 242, 247);
                cardVipPerk.Controls.Add(sp);
                sepPerk[i] = sp;
            }

            // ---- 版本与更新：一行状态，整行可点，点开就是更新页 ----
            cardVipVer = new Card(); cardVipVer.Radius = 16f;
            cardVipVer.Cursor = Cursors.Hand;
            Controls.Add(cardVipVer);
            lbVerName = Mk("版本与更新", 10f, false, Ui.Txt);
            cardVipVer.Controls.Add(lbVerName);
            lbVerState = Mk("", 9f, false, Ui.Sub);
            lbVerState.TextAlign = ContentAlignment.MiddleRight;
            cardVipVer.Controls.Add(lbVerState);
            lbVerChev = Mk("›", 12f, false, Color.FromArgb(199, 199, 204));
            lbVerChev.TextAlign = ContentAlignment.MiddleRight;
            cardVipVer.Controls.Add(lbVerChev);
            EventHandler openUpd = delegate
            {
                try { MarkUpdSeen(); } catch { }
                try { UpdatePage.ShowPage(this); } catch { }
            };
            cardVipVer.Click += openUpd;
            lbVerName.Click += openUpd;
            lbVerState.Click += openUpd;
            lbVerChev.Click += openUpd;
            lbVerName.Cursor = Cursors.Hand;
            lbVerState.Cursor = Cursors.Hand;
            lbVerChev.Cursor = Cursors.Hand;
            cardVipVer.Visible = false;
            cardVipPerk.Visible = false;

            vipTimer = new System.Windows.Forms.Timer();
            vipTimer.Interval = 60000;
            vipTimer.Tick += delegate { VipPoll(); };

            SetCue(txtTxn, "粘贴微信交易单号");
            SetCue(txtCode, "0000-XXXX-XXXX-XXXX");

            SelectPlan(true);
            ApplyVipToUI();
        }

        PillButton PlanButton(string text)
        {
            PillButton b = new PillButton();
            b.Text = text;
            b.Style = PillButton.Kind.Tinted;
            b.Radius = 13f;
            b.UseOwnFont = true;
            b.Font = Ui.F(11f, true);
            return b;
        }

        void SelectPlan(bool year)
        {
            planYear = year;
            if (btnPlanYear == null || btnPlanLife == null) return;
            btnPlanYear.Style = year ? PillButton.Kind.Primary : PillButton.Kind.Tinted;
            btnPlanLife.Style = year ? PillButton.Kind.Tinted : PillButton.Kind.Primary;
            btnPlanYear.Invalidate();
            btnPlanLife.Invalidate();
            // 两个档位各一张收款码：年会员 ¥19.9 / 终身会员 ¥49.9
            if (picQr != null)
            {
                Image old = picQr.Image;
                Image q = Vip.QrImage(year);
                if (q != null) picQr.Image = q;
                if (old != null && !ReferenceEquals(old, q))
                {
                    try { old.Dispose(); } catch { }
                }
                picQr.Invalidate();
            }
            if (lbVipAmt != null)
                lbVipAmt.Text = year ? "¥19.9" : "¥49.9";
            if (lbVipAmtCap != null)
                lbVipAmtCap.Text = year ? "年会员 · 365 天" : "终身会员 · 永久有效";
            if (lbPlanNote != null)
                lbPlanNote.Text = year ? "年会员 ¥19.9 · 365 天" : "终身会员 ¥49.9 · 永久有效";
        }

        void ApplyVipToUI()
        {
            if (lbVipState == null) return;
            bool vip = Vip.IsVip;
            bool life = vip && Vip.Plan != null && Vip.Plan.IndexOf("终身") >= 0;
            if (lbVipPlan != null)
            {
                lbVipPlan.Text = vip ? (life ? "终身会员" : (Vip.Plan.Length > 0 ? Vip.Plan : "会员")) : "免费版";
                lbVipPlan.ForeColor = vip ? Ui.Green : Ui.Txt;
            }
            if (lbVipFlag != null)
            {
                lbVipFlag.Text = vip ? "已开通" : "未开通";
                lbVipFlag.ForeColor = vip ? Ui.Green : Ui.Sub;
            }
            if (!vip)
                lbVipState.Text = "代理每天累计 " + Vip.FreeProxyMinutes + " 分钟 · 每天 " + Vip.FreeFetchesPerDay + " 次获取 · 今日还可获取 " + Vip.FetchLeft + " 次";
            else if (life)
                lbVipState.Text = "永久有效 · 不限时长与获取次数";
            else
            {
                long days = (long)Math.Ceiling((Vip.Until - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 86400000.0);
                if (days < 0) days = 0;
                lbVipState.Text = "有效期至 " + Vip.FmtDate(Vip.Until) + " · 剩余 " + days + " 天";
            }
            lbVipDev.Text = "设备码 " + Vip.DeviceCode;
            if (Vip.IsVip)
            {
                btnAct.Text = "已开通";
                lbActHint.Text = "当前已是" + Vip.Plan + " · 有效期至 " + Vip.FmtDate(Vip.Until);
            }
            else
            {
                btnAct.Text = "激活会员";
                lbActHint.Text = "粘贴收到的激活码，格式 0000-XXXX-XXXX-XXXX，前后带说明文字也能识别。";
            }
            StyleVipStatusCard(vip);
            lbVipDev.Invalidate();
        }

        /// <summary>
        /// 会员状态卡的两种形态：已开通是深色金边的「身份卡」（只讲状态，不讲权益），
        /// 未开通是浅色的普通卡（带未开通标记）。
        /// </summary>
        void StyleVipStatusCard(bool vip)
        {
            Color gold = Color.FromArgb(217, 178, 106);
            Color deep = Color.FromArgb(11, 12, 15);
            if (cardVipStatus == null) return;
            cardVipStatus.DarkBg = vip;
            cardVipStatus.BackColor = vip ? deep : Ui.CardBg;

            Color bg = vip ? Color.Transparent : Color.White;   // 深色卡是渐变，标签必须透明才不压出色块
            if (lbVipTitle != null) lbVipTitle.BackColor = bg;
            if (lbVipPlan != null) lbVipPlan.BackColor = bg;
            if (lbVipFlag != null) lbVipFlag.BackColor = bg;
            if (lbVipState != null) lbVipState.BackColor = bg;
            if (lbVipDev != null) lbVipDev.BackColor = bg;

            if (vip)
            {
                lbVipTitle.Text = "PRO   MEMBER";
                lbVipTitle.ForeColor = gold;
                lbVipTitle.Font = Ui.F(9f, true);
                lbVipPlan.ForeColor = Color.White;
                lbVipPlan.Font = Ui.F(20f, true);
                lbVipFlag.ForeColor = gold;
                lbVipState.ForeColor = Color.FromArgb(184, 255, 255, 255);
                lbVipDev.ForeColor = Color.FromArgb(130, 255, 255, 255);
                btnVipCopy.CustomFill = Color.FromArgb(38, 217, 178, 106);
                btnVipCopy.CustomText = gold;
            }
            else
            {
                lbVipTitle.Text = "会员中心";
                lbVipTitle.ForeColor = Ui.Txt;
                lbVipTitle.Font = Ui.F(12f, true);
                lbVipPlan.ForeColor = Ui.Txt;
                lbVipPlan.Font = Ui.F(15f, true);
                lbVipFlag.ForeColor = Ui.Sub;
                lbVipState.ForeColor = Ui.Sub;
                lbVipDev.ForeColor = Ui.Sub;
                btnVipCopy.CustomFill = Color.Empty;
                btnVipCopy.CustomText = Color.Empty;
            }
            if (vipHair != null) vipHair.Visible = false;   // 分隔线改由卡片自绘（渐变上叠 Panel 会出硬边）
            cardVipStatus.Invalidate();
        }

        void AutoFillCode()
        {
            if (txtCode == null) return;
            string raw = txtCode.Text;
            if (raw == null || raw.Length < 16) return;
            string norm = Vip.Normalize(raw);
            if (norm.Length != 16) return;
            string pretty = Vip.Fmt(norm);
            if (raw != pretty)
            {
                int pos = txtCode.SelectionStart;
                txtCode.Text = pretty;
                txtCode.SelectionStart = Math.Min(pretty.Length, Math.Max(0, pos + 1));
            }
        }

        void SubmitPay()
        {
            string txn = txtTxn == null ? "" : txtTxn.Text.Trim();
            if (txn.Length < 6)
            {
                ShowToast("请先填微信交易单号（在微信支付凭证里）", Ui.Orange);
                if (txtTxn != null) txtTxn.Focus();
                return;
            }
            string planName = planYear ? Vip.NameYear : Vip.NameLife;
            double price = planYear ? Vip.PriceYear : Vip.PriceLife;
            string dev = Vip.DeviceCode;
            string text = "电脑端购会员 · " + planName + " ¥" + price.ToString("0.0")
                        + "（Windows）\n设备码 " + dev + "\n微信交易单号 " + txn;
            string txtTxnSnap = txn;
            Vip.LastPayTxn = txn;
            Vip.Save();
            btnTxn.Enabled = false;
            btnTxn.Text = "正在发送…";
            Thread th = new Thread(new ThreadStart(delegate
            {
                bool ok = false;
                try { Wire.Send(dev, "pay", text, "\"p\":\"" + planName + "\",\"a\":" + price.ToString("0.0") + ",\"os\":\"windows\""); ok = true; }
                catch (Exception ex) { try { Core.Log("[vip] 付款通知发送失败: " + ex.Message); } catch { } }
                Safe(delegate
                {
                    btnTxn.Enabled = true;
                    btnTxn.Text = "已付款 · 通知作者";
                    if (ok)
                    {
                        ShowToast("已通知作者，核对到账后自动为你开通", Ui.Green);
                        lbTxnHint.Text = "已提交 " + planName + " ¥" + price.ToString("0.0") + "，等待作者核对开通。";
                        // 付款通知也要落进客服对话，否则用户点完在聊天记录里找不到这句话
                        SupportForm.AppendLocal("pay", "已付款 · " + planName + " ¥" + price.ToString("0.0") + "\n微信交易单号 " + txtTxnSnap + "\n等待作者核对开通", true);
                    }
                    else
                    {
                        ShowToast("发送失败，请稍后重试或到「客服」里说一声", Ui.Red);
                    }
                });
            }));
            th.IsBackground = true;
            th.Start();
        }

        void ActivateCode()
        {
            string raw = txtCode == null ? "" : txtCode.Text;
            string norm = Vip.Normalize(raw);
            if (norm.Length != 16)
            {
                ShowToast("激活码是 16 位，检查一下有没有漏字符", Ui.Orange);
                return;
            }
            if (Vip.RevokedAt > 0)
            {
                ShowToast("本机授权已被作者收回，请联系作者", Ui.Red);
                return;
            }
            // 客户端没有作者私钥：本地算不出、也不该算出会员。
            // 激活码只作为「订单码」提交给作者，会员由作者确认后签名下发。
            string dev = Vip.DeviceCode;
            string pretty = Vip.Fmt(norm);
            ShowToast("正在提交给作者…", Ui.Sub);
            Thread th = new Thread(new ThreadStart(delegate
            {
                bool ok;
                try { ok = Wire.Send(dev, "act", pretty); }
                catch (Exception ex)
                {
                    try { Core.Log("[vip] 激活申请发送失败: " + ex.Message); } catch { }
                    ok = false;
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (ok)
                        {
                            ShowToast("已提交给作者，确认后几秒内自动开通", Ui.Green);
                            if (txtCode != null) txtCode.Text = "";
                            VipPoll();            // 立刻拉一次下行，作者已经在线的秒开
                        }
                        else ShowToast("提交失败，请检查网络后重试", Ui.Red);
                    });
                }
                catch { }
            }));
            th.IsBackground = true;
            th.Start();
        }

        bool freeLimitToastShown;

        /// <summary>「启用代理」下方那行免费版额度：代理开着就走倒计时，没开就写单次时长</summary>
        void UpdateFreeHint()
        {
            if (lbFreeHint == null) return;
            bool free = Vip.EnforceFreeLimits && !Vip.IsVip;
            if (lbFreeHint.Visible != free)
            {
                lbFreeHint.Visible = free;
                LayoutAll();          // 常规提示要跟着上下让位
            }
            if (!free)
            {
                if (lbFreeHint.Text.Length > 0) lbFreeHint.Text = "";
                return;
            }
            string t;
            long leftMs = Vip.ProxyLeftMs;
            long left = leftMs > Vip.FreeProxyMinutes * 60000L ? Vip.FreeProxyMinutes * 60000L : leftMs;
            if (left < 0) left = 0;
            t = "免费版 · 今日剩 " + (left / 60000).ToString("00") + ":" + ((left / 1000) % 60).ToString("00");
            t += " · 今日还可获取 " + Vip.FetchLeft + " 次";
            if (lbFreeHint.Text != t) lbFreeHint.Text = t;
        }

        /// <summary>免费版每天累计 30 分钟：到点自动停，先解释清楚额度规则再给开通入口</summary>
        void CheckFreeProxyLimit()
        {
            UpdateFreeHint();
            if (!Vip.EnforceFreeLimits || Vip.IsVip) return;
            if (!kernelUp) { freeLimitToastShown = false; return; }
            if (Vip.ProxyStartMs <= 0) return;
            if (Vip.ProxyLeftMs > 0) return;
            StopProxy(true);
            if (!freeLimitToastShown)
            {
                freeLimitToastShown = true;
                OfferMember("今日免费额度已用完",
                    "代理时长今天累计 30 分钟、节点获取 2 次，明天 00:00 自动恢复。\n暂停再启动不会重置额度。");
                ApplyVipToUI();
            }
        }

        /// <summary>免费额度用尽时的说明卡：先讲清规则，再问要不要开通会员</summary>
        public void OfferMember(string caption, string body)
        {
            bool go = AlertBox.Confirm(this,
                body + "\n\n开通会员：不限时长、不限次数、最多 200 条节点。",
                caption, "开通会员", "知道了");
            if (go) Safe(delegate { SetPage(4); });
        }

        void VipPoll()
        {
            if (vipPolling) return;
            vipPolling = true;
            string dev = Vip.DeviceCode;
            Thread th = new Thread(new ThreadStart(delegate
            {
                List<WireMsg> got = null;
                try { got = Wire.Fetch(dev, 6); }
                catch { }
                Safe(delegate
                {
                    vipPolling = false;
                    if (got != null && Vip.ApplyMessages(got))
                    {
                        ApplyVipToUI();
                        ShowToast(Vip.IsVip ? "会员已开通：" + Vip.StateLine() : "会员授权已变更", Vip.IsVip ? Ui.Green : Ui.Orange);
                    }
                });
            }));
            th.IsBackground = true;
            th.Start();
        }

        /// <summary>
        /// 有未读时把「联系客服」这张卡自己的说明行改成未读提示：
        /// 卡片里直接写清楚是哪一条未读、要去点哪个按钮，不必先点进去才知道。
        /// 只换文案不增高，避免通知到达时整页跳动。
        /// </summary>
        public void SyncHelpUnread()
        {
            if (lbVipHelpState == null || lbVipHelpSub == null) return;
            bool un = Notif.Unread > 0;
            if (un)
            {
                lbVipHelpSub.Text = "在线 · 人工回复 · 通常 10 分钟内回复";
                lbVipHelpSub.ForeColor = Ui.Sub;
                lbVipHelpState.Text = "作者回复了一条新消息 · 点右侧「开始在线对话」查看";
                lbVipHelpState.ForeColor = Ui.Red;
            }
            else
            {
                lbVipHelpSub.Text = "Rich · 人工回复，不是机器人";
                lbVipHelpSub.ForeColor = Ui.Sub;
                lbVipHelpState.Text = "在线 · 通常 10 分钟内回复";
                lbVipHelpState.ForeColor = Ui.Green;
            }
        }

        /// <summary>已开通会员时的会员页：一张深色身份卡（PRO / 档位 / 有效期 / 设备码）+ 客服卡，没有购买控件。</summary>
        void LayoutVipOwner(int x0, int cw)
        {
            int stH = Z(152);
            cardVipStatus.SetBounds(x0, Z(44), cw, stH);
            int pad = Z(20);
            int innerW = Math.Max(Z(140), cw - pad * 2);
            lbVipTitle.SetBounds(pad, Z(15), Z(240), Z(18));
            if (lbVipFlag != null)
                lbVipFlag.SetBounds(Math.Max(Z(120), cw - pad - Z(96)), Z(14), Z(96), Z(18));
            lbVipPlan.SetBounds(pad, Z(33), Math.Max(Z(120), innerW - Z(96)), Z(42));
            lbVipState.SetBounds(pad, Z(78), innerW, Z(20));
            cardVipStatus.HairRect = new Rectangle(pad, Z(104), innerW, Math.Max(1, (int)(0.7 * Ui.K)));
            lbVipDev.SetBounds(pad, Z(113), Math.Max(Z(120), innerW - Z(124)), Z(20));
            btnVipCopy.SetBounds(cw - pad - Z(104), Z(108), Z(104), Z(30));

            int helpH = Z(92);
            int helpY = Z(44) + stH + Z(12);
            SyncHelpUnread();
            cardVipHelp.SetBounds(x0, helpY, cw, helpH);
            int badgeY = (helpH - Z(34)) / 2;
            badgeVipHelp.SetBounds(Z(18), badgeY, Z(34), Z(34));
            int htx = Z(64);
            int htw = Math.Max(Z(120), cw - Z(64) - Z(18) - Z(140));
            int nameY = (helpH - Z(52)) / 2;
            lbVipHelpSub.SetBounds(htx, nameY + Z(20), Math.Max(Z(80), htw), Z(17));
            lbVipHelpState.SetBounds(htx, nameY + Z(36), Math.Max(Z(80), htw), Z(17));
            int hbtnH = Z(34);
            btnVipChat.SetBounds(cw - Z(18) - Z(128), (helpH - hbtnH) / 2, Z(128), hbtnH);
            // 未读点挂在「联系客服」标题右侧：标题收到文字宽度就停，别把点盖掉
            int dd = Math.Max(6, Z(8));
            Size nsz = TextRenderer.MeasureText(lbVipHelpName.Text, lbVipHelpName.Font);
            lbVipHelpName.SetBounds(htx, nameY, nsz.Width + Z(2), Z(20));
            dotHelpRect = new Rectangle(htx + nsz.Width + Z(6), nameY + (Z(20) - dd) / 2, dd, dd);

            // ---- 会员权益卡：三行勾选 + 一行到期说明（18px 内边距，行高 32 留足呼吸）----
            int perkY = helpY + helpH + Z(12);
            int perkH = Z(166);
            cardVipPerk.SetBounds(x0, perkY, cw, perkH);
            int ppad = Z(18);
            lbPerkHead.SetBounds(ppad, Z(12), cw - ppad * 2, Z(18));
            int rowTop = Z(38);
            int rowH = Z(32);
            int freeW = Z(140);
            for (int i = 0; i < 3; i++)
            {
                int ry = rowTop + i * rowH;
                int bd = Z(20);
                badgePerk[i].SetBounds(ppad, ry + (rowH - bd) / 2, bd, bd);
                lbPerkName[i].SetBounds(ppad + Z(32), ry, Math.Max(Z(120), cw - ppad * 2 - Z(32) - freeW), rowH);
                lbPerkFree[i].SetBounds(cw - ppad - freeW, ry, freeW, rowH);
                // 行间发丝线：从文字起点起画，不切到勾选图标（HIG 分组列表的内缩分隔线）
                if (i < 2)
                {
                    sepPerk[i].SetBounds(ppad + Z(32), ry + rowH - 1, Math.Max(Z(80), cw - ppad * 2 - Z(32)), 1);
                    sepPerk[i].BackColor = Color.FromArgb(242, 242, 247);
                }
            }
            lbPerkFoot.SetBounds(ppad, rowTop + 3 * rowH + Z(6), cw - ppad * 2, Z(18));

            // ---- 版本与更新：一行卡片，右侧灰字 + chevron，整行可点 ----
            int verY = perkY + perkH + Z(12);
            int verH = Z(56);
            cardVipVer.SetBounds(x0, verY, cw, verH);
            int verTxtY = (verH - Z(22)) / 2;
            lbVerName.SetBounds(ppad, verTxtY, cw / 2, Z(22));
            lbVerChev.SetBounds(cw - ppad - Z(16), verTxtY, Z(16), Z(22));
            lbVerState.SetBounds(cw / 2, verTxtY, Math.Max(Z(80), cw - ppad - Z(26) - cw / 2), Z(22));
            string vv = "";
            try { vv = Application.ProductVersion; } catch { }
            if (string.IsNullOrEmpty(vv)) vv = Updater.Version;
            else
            {
                // 1.89.14.0 → 1.89.14：取到第二个点为止（三段式版本号）
                int d1 = vv.IndexOf('.');
                if (d1 > 0)
                {
                    int d2 = vv.IndexOf('.', d1 + 1);
                    if (d2 > 0)
                    {
                        int d3 = vv.IndexOf('.', d2 + 1);
                        vv = d3 > 0 ? vv.Substring(0, d3) : vv;
                    }
                }
            }
            string vs = (Updater.NewVer != null && Updater.NewVer.Length > 0)
                ? vv + " · 可更新到 " + Updater.NewVer
                : vv + " · 已是最新";
            if (lbVerState.Text != vs) lbVerState.Text = vs;

            bool on = page == 4;
            cardVipStatus.Visible = on;
            cardVipHelp.Visible = on;
            cardVipPerk.Visible = on;
            cardVipVer.Visible = on;
            cardVipQr.Visible = false;
            cardVipBuy.Visible = false;
            cardVipAct.Visible = false;
            dotHelpOn = on && Notif.Unread > 0;
            cardVipHelp.Invalidate();
            if (vipTimer != null)
            {
                if (on && !vipTimer.Enabled) vipTimer.Start();
                else if (!on && vipTimer.Enabled) vipTimer.Stop();
            }
        }

        void LayoutVip(int x0, int cw, int h)
        {
            // BuildClash 里 FillCountries 会先触发一次 LayoutAll，那时会员页还没建出来
            if (cardVipStatus == null) return;
            // 已开通：只留一张身份卡 + 客服入口，收款码、套餐、激活码整块收起
            if (Vip.IsVip) { LayoutVipOwner(x0, cw); return; }
            cardVipStatus.HairRect = Rectangle.Empty;
            // 未开通：权益卡与版本行属于「已开通」版式，收起
            if (cardVipPerk != null) cardVipPerk.Visible = false;
            if (cardVipVer != null) cardVipVer.Visible = false;
            // 状态卡（档位大字 + 开通状态 + 明细 + 设备码）
            cardVipStatus.SetBounds(x0, Z(44), cw, Z(124));
            lbVipTitle.SetBounds(Z(18), Z(12), Z(200), Z(22));
            if (lbVipFlag != null) lbVipFlag.SetBounds(Math.Max(Z(140), cw - Z(18) - Z(120)), Z(14), Z(120), Z(20));
            if (lbVipPlan != null) lbVipPlan.SetBounds(Z(18), Z(36), Math.Max(Z(120), cw - Z(36)), Z(26));
            lbVipState.SetBounds(Z(18), Z(64), Math.Max(Z(120), cw - Z(36)), Z(18));
            lbVipDev.SetBounds(Z(18), Z(92), Math.Max(Z(120), cw - Z(36) - Z(120)), Z(18));
            btnVipCopy.SetBounds(cw - Z(18) - Z(104), Z(86), Z(104), Z(30));

            // 窗口拉矮时整页压缩：正常间距 12，紧凑 8；收款码卡、激活码卡、客服卡一起收，
            // 保证最后一张卡完整落在可视区里，任何尺寸都不裁字
            int normalTotal = Z(44) + Z(124) + Z(12) + Z(308) + Z(12) + Z(94) + Z(12) + Z(88);
            bool tight = normalTotal + Z(8) > h;
            int gap = tight ? Z(8) : Z(12);
            int qh = tight ? Z(276) : Z(308);
            int actH = tight ? Z(88) : Z(94);
            int helpH = tight ? Z(76) : Z(88);

            // 左：收款码
            int qw = Math.Min(Z(232), Math.Max(Z(200), cw / 3));
            int qy = Z(44) + Z(124) + gap;
            cardVipQr.SetBounds(x0, qy, qw, qh);
            lbQrCap.SetBounds(Z(16), Z(12), qw - Z(32), Z(20));
            int side = Math.Min(tight ? Z(140) : Z(176), qw - Z(48));
            picQr.SetBounds((qw - side) / 2, tight ? Z(32) : Z(36), side, side);
            int ay = (tight ? Z(32) : Z(36)) + side + Z(6);
            lbVipAmt.SetBounds(Z(16), ay, qw - Z(32), Z(42));
            lbVipAmtCap.SetBounds(Z(16), ay + Z(42), qw - Z(32), Z(18));

            // 右：套餐 + 交易单号
            int rx = x0 + qw + Z(12), rw = cw - qw - Z(12);
            cardVipBuy.SetBounds(rx, qy, rw, qh);
            int inW = rw - Z(36);
            int ry = tight ? Z(8) : Z(10);          // 第一个标题的顶距
            lbBuyCap.SetBounds(Z(18), ry, inW, Z(22));
            int planH = tight ? Z(40) : Z(46);
            int plan1 = ry + Z(22) + Z(2);
            int plan2 = plan1 + planH + (tight ? Z(4) : Z(6));
            btnPlanYear.SetBounds(Z(18), plan1, inW, planH);
            btnPlanLife.SetBounds(Z(18), plan2, inW, planH);
            int noteY = plan2 + planH + (tight ? Z(4) : Z(8));
            lbPlanNote.SetBounds(Z(18), noteY, inW, Z(18));
            int txnCapY = noteY + Z(24);
            lbTxnCap.SetBounds(Z(18), txnCapY, inW, Z(16));
            int fieldY = txnCapY + Z(22);
            int fieldH = tight ? Z(32) : Z(34);
            int btnW = Z(134);
            fieldTxn.SetBounds(Z(18), fieldY, Math.Max(Z(120), inW - btnW - Z(10)), fieldH);
            txtTxn.SetBounds(Z(4), Z(9), Math.Max(Z(60), inW - btnW - Z(38)), Z(17));
            btnTxn.SetBounds(Z(18) + Math.Max(Z(120), inW - btnW - Z(10)) + Z(10), fieldY, btnW, fieldH);
            lbTxnHint.SetBounds(Z(18), fieldY + fieldH + Z(4), inW, Z(22));

            // 免责条款压在这张卡最后一行：不打断「选套餐 → 付款 → 提交单号」的主流程，
            // 又和上面留足 24 的呼吸，不和「付款后提交交易单号」黏在一起
            int discY = fieldY + fieldH + (tight ? Z(36) : Z(40));
            int discH = tight ? Z(38) : Z(44);
            lbVipDisc.SetBounds(Z(18), discY, inW, discH);

            // 底部：激活码
            int actY = qy + qh + gap;
            cardVipAct.SetBounds(x0, actY, cw, actH);
            int aTop = tight ? Z(8) : Z(12);
            lbActCap.SetBounds(Z(18), aTop, Z(200), Z(18));
            int actInW = cw - Z(36);
            int abtnW = Z(110);
            int actFieldY = aTop + Z(18) + Z(6);
            int actFieldH = tight ? Z(32) : Z(34);
            fieldCode.SetBounds(Z(18), actFieldY, Math.Max(Z(120), actInW - abtnW - Z(10)), actFieldH);
            txtCode.SetBounds(Z(10), Z(8), Math.Max(Z(60), actInW - abtnW - Z(38)), Z(17));
            btnAct.SetBounds(Z(18) + Math.Max(Z(120), actInW - abtnW - Z(10)) + Z(10), actFieldY, abtnW, actFieldH);
            lbActHint.SetBounds(Z(18), actFieldY + actFieldH + Z(3), actInW, Z(17));

            // 联系客服卡：徽标 + 两行说明 + 右侧按钮，18px 内边距、同一基线
            SyncHelpUnread();
            int helpY = actY + actH + gap;
            cardVipHelp.SetBounds(x0, helpY, cw, helpH);
            int badgeY = (helpH - Z(34)) / 2;       // 徽标与三行文字整块居中，不偏上
            badgeVipHelp.SetBounds(Z(18), badgeY, Z(34), Z(34));
            int htx = Z(64), htw = cw - Z(64) - Z(18);
            // 说明行不能钻进右侧按钮里：宽度截到按钮左边界前 12px，长文案也不压按钮
            int hTw = Math.Max(Z(120), (cw - Z(18) - Z(128) - Z(12)) - htx);
            if (hTw < htw) htw = hTw;
            int nameY = (helpH - Z(50)) / 2;        // 三行文字（18+16+16）整块垂直居中
            lbVipHelpName.SetBounds(htx, nameY, Math.Max(Z(80), htw - Z(140)), Z(18));
            lbVipHelpSub.SetBounds(htx, nameY + Z(18), Math.Max(Z(80), htw), Z(16));
            lbVipHelpState.SetBounds(htx, nameY + Z(34), Math.Max(Z(80), htw), Z(16));
            int hbtnH = tight ? Z(32) : Z(34);
            btnVipChat.SetBounds(cw - Z(18) - Z(128), (helpH - hbtnH) / 2, Z(128), hbtnH);
            if (true)
            {
                // 未读点挂在「联系客服」标题右侧（HIG：未读指示属于条目本身，不压在操作按钮上）。
                // 标题 Label 收到文字宽度就停：Label 是透明底，铺得太宽会用父级底色把点擦掉。
                int dd = Math.Max(6, Z(8));
                Size nsz = TextRenderer.MeasureText(lbVipHelpName.Text, lbVipHelpName.Font);
                lbVipHelpName.SetBounds(htx, nameY, nsz.Width + Z(2), Z(18));
                int dx = htx + nsz.Width + Z(6);
                int dy = nameY + (Z(18) - dd) / 2;
                dotHelpRect = new Rectangle(dx, dy, dd, dd);
            }

            bool on = page == 4;
            cardVipStatus.Visible = on; cardVipQr.Visible = on; cardVipBuy.Visible = on; cardVipAct.Visible = on;
            cardVipHelp.Visible = on;
            dotHelpOn = on && Notif.Unread > 0;
            cardVipHelp.Invalidate();
            if (vipTimer != null)
            {
                if (on && !vipTimer.Enabled) vipTimer.Start();
                else if (!on && vipTimer.Enabled) vipTimer.Stop();
            }
        }
    }
}
