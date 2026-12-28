// AirPort 设置页 · 帮助与客服：客服入口、常见问题、本机设备码
using System;
using System.Drawing;
using System.Windows.Forms;

namespace AirPort
{
    public partial class MainForm
    {
        Label lbHelpName, lbHelpSub, lbHelpState, lbFaqHead, lbDevHead, lbDevVal, lbHelpNote1, lbHelpNote2;
        Label[] lbFaqQ = new Label[4];
        Label[] lbFaqA = new Label[4];
        PillButton btnChatOpen, btnDevCopy2;
        SetRow rowHelp;

        void BuildHelpUI()
        {
            lbHelpName = Mk("AirPort 客服", 12.5f, true, Ui.Txt);
            lbHelpSub = Mk("凯迪小拉克 · 人工回复，不是机器人", 9f, false, Ui.Sub);
            lbHelpState = Mk("●  在线 · 通常 10 分钟内回复", 9f, false, Ui.Green);
            secPanel.Controls.Add(lbHelpName);
            secPanel.Controls.Add(lbHelpSub);
            secPanel.Controls.Add(lbHelpState);

            lbFaqHead = Mk("常见问题", 9.5f, true, Ui.Sub);
            secPanel.Controls.Add(lbFaqHead);

            btnChatOpen = new PillButton();
            btnChatOpen.Text = "开始在线对话";
            btnChatOpen.Style = PillButton.Kind.Primary;
            btnChatOpen.Radius = 11f;
            btnChatOpen.Click += delegate
            {
                using (SupportForm f = new SupportForm()) f.ShowDialog(this);
            };
            secPanel.Controls.Add(btnChatOpen);

            string[] q = new string[] { "激活码怎么用？", "付款后多久开通？", "会员突然失效了怎么办？", "节点全部连不上怎么办？" };
            string[] a = new string[] {
                "会员页点「已有激活码 · 去激活」，粘贴后自动识别。",
                "核对到账后直接为你开通，通常几分钟内完成。",
                "把设备码发给客服，核对后可以恢复授权。",
                "先在节点页点「重新测速」，仍然不行再找客服。"
            };
            for (int i = 0; i < 4; i++)
            {
                Label ql = Mk(q[i], 9.5f, true, Ui.Txt);
                Label al = Mk(a[i], 8.6f, false, Ui.Sub);
                lbFaqQ[i] = ql;
                lbFaqA[i] = al;
                secPanel.Controls.Add(ql);
                secPanel.Controls.Add(al);
            }

            lbDevHead = Mk("我的设备码", 9.5f, true, Ui.Txt);
            lbDevVal = Mk(Wire.DeviceCode(), 10f, true, Ui.Accent);
            lbHelpNote1 = Mk("对话记录只保存在本机。客服不会向你索要支付密码、短信验证码或远程控制权限。", 8.6f, false, Ui.Sub2);
            lbHelpNote2 = Mk("每天 09:00 – 23:00 在线，其余时间留言，次日上午回复。", 8.6f, false, Ui.Sub2);
            secPanel.Controls.Add(lbDevHead);
            secPanel.Controls.Add(lbDevVal);
            secPanel.Controls.Add(lbHelpNote1);
            secPanel.Controls.Add(lbHelpNote2);

            btnDevCopy2 = new PillButton();
            btnDevCopy2.Text = "复制";
            btnDevCopy2.Style = PillButton.Kind.Tinted;
            btnDevCopy2.Radius = 10f;
            btnDevCopy2.Click += delegate
            {
                try { Clipboard.SetText(Wire.DeviceCode()); Status("设备码已复制：" + Wire.DeviceCode(), Ui.Accent); }
                catch { Status("复制失败，请手动记下设备码", Ui.Orange); }
            };
            secPanel.Controls.Add(btnDevCopy2);

            rowHelp = new SetRow();
            rowHelp.Tab = 5;
            rowHelp.Kind = 4;
            rowHelp.Name = "联系客服";
            rowHelp.Keys = "客服 帮助 反馈 作者 联系 设备码 常见问题 付费 激活码";
            rowHelp.H = Ui.Z(400);
            rowHelp.Extra = new Control[] {
                lbHelpName, lbHelpSub, lbHelpState, btnChatOpen, lbFaqHead,
                lbFaqQ[0], lbFaqA[0], lbFaqQ[1], lbFaqA[1], lbFaqQ[2], lbFaqA[2], lbFaqQ[3], lbFaqA[3],
                lbDevHead, lbDevVal, btnDevCopy2, lbHelpNote1, lbHelpNote2
            };
            rowHelp.CustomLayout = delegate(int x, int y, int cw)
            {
                int w = Math.Max(Ui.Z(220), cw);
                lbHelpName.SetBounds(x, y, w, Ui.Z(24));
                lbHelpSub.SetBounds(x, y + Ui.Z(25), w, Ui.Z(18));
                lbHelpState.SetBounds(x, y + Ui.Z(47), w, Ui.Z(18));
                btnChatOpen.SetBounds(x, y + Ui.Z(78), Math.Min(w, Ui.Z(240)), Ui.Z(38));

                lbFaqHead.SetBounds(x, y + Ui.Z(132), w, Ui.Z(18));
                int fy = y + Ui.Z(158);
                for (int i = 0; i < 4; i++)
                {
                    lbFaqQ[i].SetBounds(x, fy, w, Ui.Z(18));
                    lbFaqA[i].SetBounds(x, fy + Ui.Z(20), w, Ui.Z(17));
                    fy += Ui.Z(46);
                }

                int dy = fy + Ui.Z(16);
                lbDevHead.SetBounds(x, dy, w, Ui.Z(18));
                lbDevVal.SetBounds(x, dy + Ui.Z(20), Math.Max(Ui.Z(90), w - Ui.Z(76)), Ui.Z(22));
                btnDevCopy2.SetBounds(x + w - Ui.Z(62), dy + Ui.Z(18), Ui.Z(62), Ui.Z(26));
                int ny = dy + Ui.Z(52);
                lbHelpNote1.SetBounds(x, ny, w, Ui.Z(17));
                lbHelpNote2.SetBounds(x, ny + Ui.Z(18), w, Ui.Z(17));

                rowHelp.H = ny + Ui.Z(40) - y;
            };
            rows.Add(rowHelp);
        }
    }
}
