// AirPort 联系客服：与安卓端同一套通道（ntfy 密文），作者人工回复
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPort
{
    class WireMsg
    {
        public long Time;
        public string Kind = "";
        public string Text = "";
        public bool Mine;      // 本机发出去的
    }

    static class Wire
    {
        public const string Skey = "AirPort-2026-Kaidy-Lac";
        // 下行（作者 → 用户）走 envs.net 镜像，上行（用户 → 作者）两个都试，哪个通用哪个
        public const string DownHost = "https://ntfy.envs.net";
        public static string LastError = "";
        static readonly string[] UpHosts = new string[] { "https://ntfy.envs.net", "https://ntfy.sh" };

        static Wire()
        {
            // ntfy 只认 TLS1.2 以上；.NET Framework 默认还是老协议，不设就会「未能创建 SSL/TLS 安全通道」
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
        }

        static string Hex(byte[] b)
        {
            StringBuilder sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        static byte[] Sha(string s)
        {
            using (SHA256 h = SHA256.Create()) return h.ComputeHash(Encoding.UTF8.GetBytes(s));
        }

        public static string UpTopic() { return "apx" + Hex(Sha("apx-up-2026|" + Skey)).Substring(0, 14); }

        public static string DownTopic(string dev) { return "apx" + Hex(Sha("dn|" + dev.ToUpper() + "|" + Skey)).Substring(0, 14); }

        static byte[] Mask(string dev)
        {
            using (HMACSHA256 h = new HMACSHA256(Encoding.UTF8.GetBytes(Skey)))
                return h.ComputeHash(Encoding.UTF8.GetBytes("mask|" + dev.ToUpper()));
        }

        public static string Seal(string dev, string json)
        {
            byte[] d = Encoding.UTF8.GetBytes(json);
            byte[] m = Mask(dev);
            byte[] o = new byte[d.Length];
            for (int i = 0; i < d.Length; i++) o[i] = (byte)(d[i] ^ m[i % m.Length]);
            return Convert.ToBase64String(o);
        }

        public static string Unseal(string dev, string b64)
        {
            try
            {
                byte[] d = Convert.FromBase64String(b64.Trim());
                byte[] m = Mask(dev);
                byte[] o = new byte[d.Length];
                for (int i = 0; i < d.Length; i++) o[i] = (byte)(d[i] ^ m[i % m.Length]);
                return Encoding.UTF8.GetString(o);
            }
            catch { return ""; }
        }

        /// <summary>本机设备码：8 位大写字母数字，跟安卓端同一观感，用来给客服对账</summary>
        public static string DeviceCode()
        {
            string seed = "";
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    if (k != null) seed = Convert.ToString(k.GetValue("MachineGuid"));
            }
            catch { }
            if (string.IsNullOrEmpty(seed)) seed = Environment.MachineName + Environment.UserName;
            byte[] h = Sha("apxwin|" + seed);
            const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // 去掉容易看错的 I O 0 1
            StringBuilder sb = new StringBuilder(8);
            for (int i = 0; i < 8; i++) sb.Append(abc[h[i] % abc.Length]);
            return sb.ToString();
        }

        // ---------------- 极简 JSON 取值（只处理本协议用到的扁平对象） ----------------
        public static string Field(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return "";
            string pat = "\"" + key + "\":";
            int i = json.IndexOf(pat);
            if (i < 0) { pat = "\"" + key + "\" :"; i = json.IndexOf(pat); }
            if (i < 0) return "";
            i += pat.Length;
            while (i < json.Length && json[i] == ' ') i++;
            if (i >= json.Length) return "";
            if (json[i] == '"')
            {
                i++;
                StringBuilder sb = new StringBuilder();
                while (i < json.Length && json[i] != '"')
                {
                    if (json[i] == '\\' && i + 1 < json.Length)
                    {
                        char c = json[i + 1];
                        if (c == 'n') sb.Append('\n');
                        else if (c == 't') sb.Append('\t');
                        else if (c == 'r') sb.Append('\r');
                        else if (c == 'u' && i + 5 < json.Length)
                        {
                            try { sb.Append((char)Convert.ToInt32(json.Substring(i + 2, 4), 16)); i += 4; }
                            catch { }
                        }
                        else sb.Append(c);
                        i += 2;
                        continue;
                    }
                    sb.Append(json[i]);
                    i++;
                }
                return sb.ToString();
            }
            int j = i;
            while (j < json.Length && json[j] != ',' && json[j] != '}') j++;
            return json.Substring(i, j - i).Trim();
        }

        static string Esc(string s)
        {
            if (s == null) s = "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>给作者发一条聊天消息</summary>
        public static void Send(string dev, string kind, string text)
        {
            string json = "{\"k\":\"" + kind + "\",\"d\":\"" + dev + "\",\"m\":\"" + Esc(text) + "\",\"n\":\"user\",\"t\":"
                        + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "}";
            string body = dev + "|" + Seal(dev, json);
            Exception last = null;
            foreach (string host in UpHosts)
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(host + "/" + UpTopic());
                    req.Method = "POST";
                    req.ContentType = "text/plain; charset=utf-8";
                    req.Timeout = 12000;
                    req.ReadWriteTimeout = 12000;
                    req.Proxy = null;
                    req.Headers.Add("Title", "AirPort");
                    req.Headers.Add("Priority", "high");
                    req.Headers.Add("Cache", "yes");
                    byte[] data = Encoding.UTF8.GetBytes(body);
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        using (Stream rs = resp.GetResponseStream()) { byte[] buf = new byte[512]; rs.Read(buf, 0, buf.Length); }
                        return;
                    }
                }
                catch (Exception ex) { last = ex; }
            }
            if (last != null) throw last;
        }

        /// <summary>拉取作者回复（最近 hours 小时内的缓存）</summary>
        public static List<WireMsg> Fetch(string dev, int hours)
        {
            List<WireMsg> list = new List<WireMsg>();
            LastError = "";
            string[] hosts = new string[] { DownHost, "https://ntfy.sh" };
            for (int h = 0; h < hosts.Length; h++)
            {
                string url = hosts[h] + "/" + DownTopic(dev) + "/json?poll=1&since=" + hours + "h";
                try
                {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 12000;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader rd = new StreamReader(s, Encoding.UTF8))
                {
                    string line;
                    while ((line = rd.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.Length < 2 || line[0] != '{') continue;
                        if (Field(line, "event") != "message") continue;
                        string raw = Field(line, "message");
                        int bar = raw.IndexOf('|');
                        if (bar > 0 && bar < 20) raw = raw.Substring(bar + 1);   // 去掉可能的设备码前缀
                        string plain = Unseal(dev, raw);
                        if (plain.Length == 0 || plain[0] != '{') continue;
                        WireMsg m = new WireMsg();
                        m.Kind = Field(plain, "k");
                        m.Text = Field(plain, "m");
                        long t = 0; long.TryParse(Field(plain, "t"), out t);
                        m.Time = t;
                        if (m.Kind == "grant")
                        {
                            string plan = Field(plain, "p");
                            long until = 0; long.TryParse(Field(plain, "u"), out until);
                            string when = until >= 4102444800000 ? "永久有效" : (until > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(until).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "");
                            m.Text = "作者已为你开通会员" + (plan.Length > 0 ? "（" + plan + "）" : "") + (when.Length > 0 ? "\n到期：" + when : "");
                        }
                        else if (m.Kind == "restore")
                        {
                            m.Text = "作者已恢复本机的会员授权。";
                        }
                        if (m.Text.Length == 0) continue;
                        list.Add(m);
                    }
                }
            }
                catch (Exception ex) { LastError = ex.Message; try { Core.Log("[support] fetch err(" + hosts[h] + "): " + ex.Message); } catch { } }
            }
            return list;
        }
    }

    /// <summary>联系客服窗口：名片 + 对话 + 输入，视觉沿用主界面的圆角卡片</summary>
    class SupportForm : Form
    {
        readonly List<WireMsg> msgs = new List<WireMsg>();
        string cachePath;
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
        readonly TextBox input;
        string dev;
        int scroll;
        int skipTicks;
        bool loading;
        string hint = "";
        Rectangle msgRect, inputRect, sendRect, closeRect;
        long lastTime;

        public SupportForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "联系客服";
            Size = new Size(Ui.Z(520), Ui.Z(620));
            MinimumSize = new Size(Ui.Z(420), Ui.Z(460));
            dev = Wire.DeviceCode();
            cachePath = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirPort"), "support-" + dev + ".log");
            LoadCache();

            input = new TextBox();
            input.BorderStyle = BorderStyle.None;
            input.BackColor = Color.FromArgb(242, 242, 247);
            input.ForeColor = Ui.Txt;
            input.Font = Ui.F(9.5f, false);
            input.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Send(); }
            };
            Controls.Add(input);
            input.TextChanged += delegate { Invalidate(sendRect); };
            input.HandleCreated += delegate { try { SendMessage(input.Handle, 0x1501, (IntPtr)1, "说点什么…"); } catch { } };

            Resize += delegate { LayoutChildren(); };
            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (closeRect.Contains(e.Location)) { Close(); return; }
                if (sendRect.Contains(e.Location)) { Send(); return; }
                if (e.Button == MouseButtons.Left && e.Y < Ui.Z(44)) DragMove();
            };
            MouseWheel += delegate(object s, MouseEventArgs e) { ScrollBy(-e.Delta / 120 * Ui.Z(56)); };
            FormClosed += delegate { poll.Stop(); };
            Shown += delegate { LayoutChildren(); Reload(true); };

            poll.Interval = 20000;
            poll.Tick += delegate
            {
                if (skipTicks > 0) { skipTicks--; return; }
                Reload(false);
            };
            poll.Start();
        }

        void DragMove()
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        void LayoutChildren()
        {
            if (input == null || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            int pad = Ui.Z(18);
            int barY = ClientSize.Height - pad - Ui.Z(44);
            int sendW = Ui.Z(64);
            inputRect = new Rectangle(pad + Ui.Z(12), barY, ClientSize.Width - pad * 2 - sendW - Ui.Z(50), Ui.Z(44));
            sendRect = new Rectangle(ClientSize.Width - pad - sendW, barY, sendW, Ui.Z(44));
            closeRect = new Rectangle(ClientSize.Width - Ui.Z(44), 0, Ui.Z(44), Ui.Z(44));
            int msgTop = Ui.Z(150);
            msgRect = new Rectangle(pad, msgTop, ClientSize.Width - pad * 2, Math.Max(Ui.Z(80), barY - Ui.Z(10) - msgTop));
            input.SetBounds(inputRect.X + Ui.Z(10), inputRect.Y + (inputRect.Height - input.Height) / 2, inputRect.Width - Ui.Z(20), input.Height);
            Invalidate();
        }



        void ScrollBy(int dy)
        {
            int max = Math.Max(0, ContentHeight() - msgRect.Height);
            scroll = Math.Max(0, Math.Min(max, scroll + dy));
            Invalidate();
        }

        void Send()
        {
            string t = (input.Text ?? "").Trim();
            if (t.Length == 0) return;
            input.Text = "";
            WireMsg m = new WireMsg();
            m.Kind = "chat";
            m.Text = t;
            m.Mine = true;
            m.Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            msgs.Add(m);
            scroll = int.MaxValue / 4;
            Invalidate();
            string body = t, devCopy = dev;
            Thread th = new Thread(new ThreadStart(delegate
            {
                try { Wire.Send(devCopy, "chat", body); }
                catch (Exception ex)
                {
                    try { BeginInvoke(new Action(delegate { AddSys("发送失败：" + ex.Message); })); } catch { }
                }
            }));
            th.IsBackground = true;
            th.Start();
        }

        /// <summary>仅截图自检用：塞两条示例气泡核对方位与换行</summary>
        internal void ShotInject(string text, bool mine)
        {
            WireMsg m = new WireMsg();
            m.Kind = "chat";
            m.Text = text;
            m.Mine = mine;
            m.Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            msgs.Add(m);
            Invalidate();
        }

        void AddSys(string s)
        {
            WireMsg m = new WireMsg();
            m.Kind = "sys";
            m.Text = s;
            m.Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            msgs.Add(m);
            scroll = int.MaxValue / 4;
            Invalidate();
        }

        void LoadCache()
        {
            try
            {
                if (!File.Exists(cachePath)) return;
                foreach (string ln in File.ReadAllLines(cachePath, Encoding.UTF8))
                {
                    string[] p = ln.Split('\t');
                    if (p.Length < 3) continue;
                    long t = 0; long.TryParse(p[0], out t);
                    String s = "";
                    try { s = Encoding.UTF8.GetString(Convert.FromBase64String(p[2])); } catch { continue; }
                    if (s.Length == 0) continue;
                    WireMsg m = new WireMsg();
                    m.Time = t; m.Kind = p[1]; m.Text = s; m.Mine = (p.Length > 3 && p[3] == "1");
                    msgs.Add(m);
                    lastTime = Math.Max(lastTime, t);
                }
                msgs.Sort(delegate(WireMsg a, WireMsg b) { return a.Time.CompareTo(b.Time); });
            }
            catch { }
        }

        void SaveCache()
        {
            try
            {
                List<string> lines = new List<string>();
                int from = Math.Max(0, msgs.Count - 200);
                for (int i = from; i < msgs.Count; i++)
                {
                    WireMsg m = msgs[i];
                    if (m.Text.Length == 0) continue;
                    lines.Add(m.Time + "\t" + m.Kind + "\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(m.Text)) + "\t" + (m.Mine ? "1" : "0"));
                }
                File.WriteAllLines(cachePath, lines, Encoding.UTF8);
            }
            catch { }
        }
        void Reload(bool first)
        {
            if (loading) return;
            loading = true;
            if (first) { hint = "正在连接…"; Invalidate(); }
            string devCopy = dev;
            Thread th = new Thread(new ThreadStart(delegate
            {
                List<WireMsg> got = Wire.Fetch(devCopy, 12);
                try { Core.Log("[support] " + devCopy + " fetch=" + got.Count); } catch { }
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        loading = false;
                        hint = "";
                        int added = 0;
                        foreach (WireMsg m in got)
                        {
                            if (m.Time <= lastTime) continue;
                            if (m.Kind == "sys") continue;
                            msgs.Add(m);
                            lastTime = Math.Max(lastTime, m.Time);
                            added++;
                        }
                        if (Wire.LastError.IndexOf("429") >= 0) skipTicks = 3;
                        if (added > 0) { scroll = int.MaxValue / 4; SaveCache(); }
                        Invalidate();
                    }));
                }
                catch { loading = false; }
            }));
            th.IsBackground = true;
            th.Start();
        }

        // ---------------- 绘制 ----------------
        Font FTitle { get { return Ui.F(15f, true); } }
        Font FName { get { return Ui.F(12.5f, true); } }
        Font FSub { get { return Ui.F(8.8f, false); } }
        Font FBody { get { return Ui.F(9.5f, false); } }

        int BubbleMaxW { get { return (int)(msgRect.Width * 0.72f) - Ui.Z(20); } }

        int MsgHeight(WireMsg m)
        {
            using (Font f = FBody)
            {
                Size sz = TextRenderer.MeasureText(m.Text, f, new Size(Math.Max(Ui.Z(60), BubbleMaxW), int.MaxValue), TextFormatFlags.WordBreak);
                return sz.Height + Ui.Z(18) + Ui.Z(10);
            }
        }

        int ContentHeight()
        {
            int h = 0;
            foreach (WireMsg m in msgs) h += MsgHeight(m);
            return h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int pad = Ui.Z(18);

            using (SolidBrush b = new SolidBrush(Ui.Bg)) g.FillRectangle(b, ClientRectangle);

            // 标题栏
            using (Font ft = FTitle)
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString("联系客服", ft, sb, pad, Ui.Z(14));
            using (Font fs = FSub)
            using (SolidBrush sb = new SolidBrush(Ui.Sub))
                g.DrawString("作者人工回复，不是机器人 · 对话记录只保存在本机", fs, sb, pad, Ui.Z(38));
            {
                float cx = closeRect.X + closeRect.Width / 2f, cy = closeRect.Y + closeRect.Height / 2f, rr = Ui.Z(7);
                using (Pen pen = new Pen(Ui.Sub2, 1.7f))
                {
                    g.DrawLine(pen, cx - rr, cy - rr, cx + rr, cy + rr);
                    g.DrawLine(pen, cx - rr, cy + rr, cx + rr, cy - rr);
                }
            }

            // 名片卡
            Rectangle card = new Rectangle(pad, Ui.Z(62), ClientSize.Width - pad * 2, Ui.Z(74));
            Ui.FillRound(g, card, Ui.Z(14), Color.White);
            int av = Ui.Z(42);
            Rectangle avr = new Rectangle(card.X + Ui.Z(14), card.Y + (card.Height - av) / 2, av, av);
            using (SolidBrush b = new SolidBrush(Ui.Accent)) g.FillEllipse(b, avr);
            using (Font fa = Ui.F(13f, true))
            using (SolidBrush b = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("客", fa, b, avr, sf);
            }
            int tx = avr.Right + Ui.Z(12);
            using (Font fn = FName)
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString("AirPort 客服", fn, sb, tx, card.Y + Ui.Z(12));
            using (Font fs = FSub)
            using (SolidBrush sb = new SolidBrush(Ui.Sub))
            {
                g.DrawString("凯迪小拉克 · 人工回复，不是机器人", fs, sb, tx, card.Y + Ui.Z(34));
                g.DrawString("每天 09:00 – 23:00，其余时间留言次日上午回复", fs, sb, tx, card.Y + Ui.Z(50));
            }

            // 消息区
            Ui.FillRound(g, msgRect, Ui.Z(14), Color.FromArgb(247, 247, 250));
            Region oldClip = g.Clip;
            g.SetClip(msgRect);
            int y = msgRect.Y + Ui.Z(8) - scroll;
            if (msgs.Count == 0)
            {
                using (Font f = FSub)
                using (SolidBrush sb = new SolidBrush(Ui.Sub2))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(hint.Length > 0 ? hint : "有问题直接说，作者会在这里回复你", f, sb, msgRect, sf);
                }
            }
            foreach (WireMsg m in msgs)
            {
                int h = MsgHeight(m);
                bool mine = m.Mine;
                bool red = m.Kind == "revoke";
                using (Font f = FBody)
                {
                    Size sz = TextRenderer.MeasureText(m.Text, f, new Size(Math.Max(Ui.Z(60), BubbleMaxW), int.MaxValue), TextFormatFlags.WordBreak);
                    int bw = sz.Width + Ui.Z(20), bh = sz.Height + Ui.Z(16);
                    if (bw > msgRect.Width - Ui.Z(24)) bw = msgRect.Width - Ui.Z(24);
                    int x = mine ? msgRect.Right - Ui.Z(12) - bw : msgRect.X + Ui.Z(12);
                    Rectangle br = new Rectangle(x, y, bw, bh);
                    if (br.Bottom > msgRect.Y - 4 && br.Y < msgRect.Bottom + 4)
                    {
                        Color fill = mine ? Ui.Accent : (red ? Color.FromArgb(255, 240, 240) : Color.White);
                        Ui.FillRound(g, br, Ui.Z(14), fill);
                        if (!mine) Ui.StrokeRound(g, br, Ui.Z(14), red ? Ui.Red : Ui.Line, 1f);
                        Color tc = mine ? Color.White : (red ? Ui.Red : Ui.Txt);
                        using (SolidBrush sb = new SolidBrush(tc))
                        using (StringFormat sf = new StringFormat())
                        {
                            sf.Trimming = StringTrimming.None;
                            g.DrawString(m.Text, f, sb, new RectangleF(br.X + Ui.Z(10), br.Y + Ui.Z(8), br.Width - Ui.Z(20), br.Height), sf);
                        }
                    }
                }
                y += h;
            }
            g.Clip = oldClip;
            if (msgs.Count > 0 && ContentHeight() > msgRect.Height)
            {
                int total = ContentHeight();
                int barH = Math.Max(Ui.Z(28), msgRect.Height * msgRect.Height / Math.Max(1, total));
                int max = Math.Max(1, total - msgRect.Height);
                int barY = msgRect.Y + (msgRect.Height - barH) * Math.Min(max, scroll) / max;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(60, 120, 120, 128)))
                    g.FillRectangle(sb, msgRect.Right - Ui.Z(3), barY, Ui.Z(3), barH);
            }

            // 输入条
            Ui.FillRound(g, inputRect, Ui.Z(22), Color.White);
            Ui.StrokeRound(g, inputRect, Ui.Z(22), Ui.Line, 1f);
            bool hasText = input.Text != null && input.Text.Trim().Length > 0;
            Ui.FillRound(g, sendRect, Ui.Z(22), hasText ? Ui.Accent : Color.FromArgb(196, 196, 201));
            using (Font fb = Ui.F(10.5f, true))
            using (SolidBrush sb = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString("发送", fb, sb, sendRect, sf);
            }
            base.OnPaint(e);
        }



        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutChildren(); }
    }
}
