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
        public string Plan = "";   // grant 消息里带的档位
        public long Until = 0;     // grant 消息里带的到期时间
        public string Sig = "";    // 作者私钥签名（无签名一律不认）
    }

    static class Wire
    {
        public const string Skey = "AirPort-2026-Kaidy-Lac";
        // 下行（作者 → 用户）走 envs.net 镜像，上行（用户 → 作者）两个都试，哪个通用哪个
        public const string DownHost = "https://ntfy.envs.net";
        public static string LastError = "";
        static readonly string[] UpHosts = new string[] { "https://ntfy.sh", "https://ntfy.envs.net" };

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
        public static bool Send(string dev, string kind, string text)
        {
            return Send(dev, kind, text, "");
        }

        /// <summary>带额外字段的消息（如付款/激活回执里的档位 p、金额 a）</summary>
        public static bool Send(string dev, string kind, string text, string extra)
        {
            string json = "{\"k\":\"" + kind + "\",\"d\":\"" + dev + "\",\"m\":\"" + Esc(text) + "\",\"n\":\"user\",\"t\":"
                        + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                        + (string.IsNullOrEmpty(extra) ? "" : "," + extra) + "}";
            string body = dev + "|" + Seal(dev, json);
            Exception last = null;
            // ntfy.sh 免费额度按 IP 限流，同一个 IP 短时间多发就会 429。发一次失败就丢消息太糟，
            // 这里退避重试：0s / 5s / 12s / 25s 四轮，每轮两个镜像都试。
            int[] waits = new int[] { 0, 5000, 12000, 25000 };
            for (int round = 0; round < waits.Length; round++)
            {
                if (waits[round] > 0) Thread.Sleep(waits[round]);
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
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        try { Core.Log("[support] send err(" + host + ") round" + round + ": " + ex.Message); } catch { }
                    }
                }
            }
            if (last != null) throw last;
            return false;
        }

        /// <summary>拉取作者回复（最近 hours 小时内的缓存）</summary>
        public static List<WireMsg> Fetch(string dev, int hours)
        {
            List<WireMsg> list = new List<WireMsg>();
            LastError = "";
            string[] hosts = new string[] { "https://ntfy.sh", DownHost };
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
                        WireMsg m = DecodeMsg(dev, Field(line, "message"));
                        if (m == null) continue;
                        // 两个镜像都可能回同一条，按 内容+时间 去重，免得气泡重复
                        bool dup = false;
                        foreach (WireMsg x in list)
                            if (x.Text == m.Text && Math.Abs(x.Time - m.Time) < 2000) { dup = true; break; }
                        if (!dup) list.Add(m);
                    }
                }
            }
                catch (Exception ex) { LastError = ex.Message; try { Core.Log("[support] fetch err(" + hosts[h] + "): " + ex.Message); } catch { } }
            }
            return list;
        }

        /// <summary>把一条 ntfy 报文解成本地消息；解不开或空文本返回 null</summary>
        static WireMsg DecodeMsg(string dev, string raw)
        {
            if (raw == null) return null;
            int bar = raw.IndexOf('|');
            if (bar > 0 && bar < 20) raw = raw.Substring(bar + 1);   // 去掉可能的设备码前缀
            string plain = Unseal(dev, raw);
            if (plain.Length == 0 || plain[0] != '{') return null;
            WireMsg m = new WireMsg();
            m.Kind = Field(plain, "k");
            m.Text = Field(plain, "m");
            long t = 0; long.TryParse(Field(plain, "t"), out t);
            m.Time = t;
            m.Sig = Field(plain, "sg");
            // 授权类报文的真正载荷在正文的内层 JSON（外层只有 k/m/t 外壳）：
            // 签名、档位、到期时间都必须从内层取，否则验签永远失败、到期永远 0，
            // 结果就是"作者明明开通了，客户端还显示免费版"。
            string body = m.Text.Trim();
            bool nested = body.Length > 2 && body[0] == '{' && Field(body, "sg").Length > 0;
            if (nested)
            {
                m.Sig = Field(body, "sg");
                long bt = 0;
                if (long.TryParse(Field(body, "t"), out bt) && bt > 0) m.Time = bt;
                // 外层 m 是整段 JSON，真正的正文在内层 m；不换出来气泡里就是一串 JSON
                m.Text = Field(body, "m");
            }
            string payload = nested ? body : plain;
            if (m.Kind == "grant")
            {
                string plan = Field(payload, "p");
                long until = 0; long.TryParse(Field(payload, "u"), out until);
                m.Plan = plan;
                m.Until = until;
                string when = until >= 4102444800000 ? "永久有效" : (until > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(until).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "");
                m.Text = "作者已为你开通会员" + (plan.Length > 0 ? "（" + plan + "）" : "") + (when.Length > 0 ? "\n到期：" + when : "");
            }
            else if (m.Kind == "revoke")
            {
                // 撤销消息常常没有正文，这里补一句，免得被空文本过滤掉
                if (m.Text.Length == 0) m.Text = "作者已收回本机的会员授权。";
            }
            else if (m.Kind == "restore")
            {
                if (m.Text.Length == 0) m.Text = "作者已恢复本机的会员授权。";
            }
            if (m.Text.Length == 0) return null;
            return m;
        }

        /// <summary>
        /// 长连接订阅作者消息（ntfy 的 SSE 推流）：一条常驻连接持续收消息，
        /// 不再靠每 60 秒拉一次——免费实例按 IP 限流，高频拉取会被 429 挡回来后长时间收不到消息。
        /// 断线自动重连，重连时从上次收到的位置续上，不漏消息。
        /// </summary>
        public static Thread Listen(string dev, Action<WireMsg> onMsg, Func<bool> alive)
        {
            Thread t = new Thread(delegate()
            {
                long since = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 120000;
                int backoff = 0;
                int hostTurn = 0;
                while (alive == null || alive())
                {
                    bool got = false;
                    string errMsg = "";
                    try
                    {
                        // 两个镜像轮着用：一边 429 就换另一边，避免整条通道被限流卡死
                        string host = (hostTurn % 2 == 0) ? DownHost : "https://ntfy.sh";
                        string url = host + "/" + DownTopic(dev) + "/sse?since=" + (since / 1000);
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                        req.Timeout = 20000;
                        req.ReadWriteTimeout = 600000;
                        req.Proxy = null;
                        req.KeepAlive = true;
                        req.UserAgent = "AirPort/1.0";
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream s = resp.GetResponseStream())
                        using (StreamReader rd = new StreamReader(s, Encoding.UTF8))
                        {
                            backoff = 0;
                            string line;
                            while ((line = rd.ReadLine()) != null)
                            {
                                if (alive != null && !alive()) break;
                                if (line.Length < 8 || !line.StartsWith("data:")) continue;
                                string json = line.Substring(5).Trim();
                                if (json.Length < 8 || json[0] != '{') continue;   // open / keepalive 之类的控制行
                                if (Field(json, "event") != "message") continue;
                                WireMsg m = null;
                                try { m = DecodeMsg(dev, Field(json, "message")); } catch { }
                                if (m == null) continue;
                                got = true;
                                if (m.Time > since) since = m.Time;
                                try { if (onMsg != null) onMsg(m); } catch { }
                            }
                        }
                    }
                    catch (Exception ex) { errMsg = ex.Message; hostTurn++; try { Core.Log("[support] sse err: " + ex.Message); } catch { } }
                    if (alive != null && !alive()) break;
                    if (!got) backoff = Math.Min(backoff + 1, 6);
                    int wait = 2000 * Math.Max(1, backoff);
                    // 429 是按 IP 限流：退避久一点（60~120 秒），否则越重连越被挡，客户端会一直收不到消息
                    if (errMsg != null && (errMsg.Contains("429") || errMsg.Contains("Too Many")))
                        wait = 60000 + (Math.Min(backoff, 3) * 20000);
                    try { Thread.Sleep(wait); } catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
            return t;
        }
    }
    /// <summary>联系客服窗口：品牌名片 + 对话区 + 快捷短语 + 输入条，按 Apple HIG 排布</summary>
    class SupportForm : Form
    {
        readonly List<WireMsg> msgs = new List<WireMsg>();
        static readonly string[] Quick = new string[] { "发送我的设备码", "付款了，请发激活码", "节点连不上" };
        /// <summary>已打开的客服窗：本机发出的付款/申请也要立刻出现在对话里</summary>
        static SupportForm open;

        /// <summary>
        /// 把本机发出的一条消息写进客服对话（付款通知、激活申请这类非 chat 报文也看得见）。
        /// 之前只发上行、不落本地，用户点完「已付款 · 通知作者」在对话里找不到这句话，以为没发出去。
        /// </summary>
        public static void AppendLocal(string kind, string text, bool mine)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                string dev = Wire.DeviceCode();
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirPort");
                Directory.CreateDirectory(dir);
                string p = System.IO.Path.Combine(dir, "support-" + dev + ".log");
                long t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string line = t + "\t" + kind + "\t" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "\t" + (mine ? "1" : "0");
                File.AppendAllText(p, line + "\r\n", Encoding.UTF8);
            }
            catch { }
            try
            {
                SupportForm f = open;
                if (f != null && !f.IsDisposed)
                {
                    try { f.BeginInvoke(new Action(delegate { f.PushLocal(kind, text, mine); })); } catch { }
                }
            }
            catch { }
        }

        void PushLocal(string kind, string text, bool mine)
        {
            WireMsg m = new WireMsg();
            m.Kind = kind;
            m.Text = text;
            m.Mine = mine;
            m.Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            msgs.Add(m);
            SaveCache();
            ScrollToBottom();
            Invalidate();
        }

        string cachePath;
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
        readonly TextBox input;
        string dev;
        int scroll;
        int skipTicks;
        bool loading;
        string hint = "";
        Rectangle cardRect, msgRect, inputRect, sendRect, closeRect, chipRow;
        readonly Rectangle[] chipRect = new Rectangle[3];
        int hoverChip = -1;
        long lastTime;

        public SupportForm() : this("") { }

        public SupportForm(string prefill)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.Bg;
            DoubleBuffered = true;
            KeyPreview = true;
            Text = "联系客服";
            Size = new Size(Ui.Z(540), Ui.Z(660));
            MinimumSize = new Size(Ui.Z(420), Ui.Z(520));
            dev = Wire.DeviceCode();
            cachePath = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AirPort"), "support-" + dev + ".log");
            LoadCache();

            input = new TextBox();
            input.BorderStyle = BorderStyle.None;
            input.BackColor = Color.White;
            input.ForeColor = Ui.Txt;
            input.Font = Ui.F(10f, false);
            input.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Send(); }
            };
            Controls.Add(input);
            // 输入框有焦点时滚轮事件不会冒泡到窗体，单独接一次，保证鼠标停在输入框上也能翻历史
            input.MouseWheel += delegate(object s, MouseEventArgs e) { ScrollBy(-e.Delta / 120 * Ui.Z(56)); };
            input.TextChanged += delegate { UpdateSendState(); };
            input.HandleCreated += delegate { try { SendMessage(input.Handle, 0x1501, (IntPtr)1, "说点什么…"); } catch { } };
            if (!string.IsNullOrEmpty(prefill)) input.Text = prefill;

            Resize += delegate { LayoutChildren(); };
            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (closeRect.Contains(e.Location)) { Close(); return; }
                if (sendRect.Contains(e.Location)) { if (CanSend()) Send(); return; }
                for (int i = 0; i < 3; i++)
                    if (chipRect[i].Contains(e.Location) && chipRect[i].Width > 0)
                    {
                        input.Text = i == 0 ? Quick[0] + "：" + dev : Quick[i];
                        input.Focus();
                        input.SelectionStart = input.Text.Length;
                        return;
                    }
                if (e.Button == MouseButtons.Left && e.Y < Ui.Z(50) && e.X < ClientSize.Width - Ui.Z(54)) DragMove();
            };
            MouseWheel += delegate(object s, MouseEventArgs e) { ScrollBy(-e.Delta / 120 * Ui.Z(56)); };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                int nh = -1;
                for (int i = 0; i < 3; i++) if (chipRect[i].Contains(e.Location) && chipRect[i].Width > 0) nh = i;
                if (nh != hoverChip)
                {
                    hoverChip = nh;
                    Cursor = (nh >= 0 || sendRect.Contains(e.Location) || closeRect.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
                    Invalidate(chipRow.IsEmpty ? ClientRectangle : new Rectangle(chipRow.X, chipRow.Y, chipRow.Width, chipRow.Height));
                }
            };
            open = this;
            FormClosed += delegate { open = null; poll.Stop(); Notif.Muted = false; Notif.MarkRead(); };
            Shown += delegate { LayoutChildren(); ScrollToBottom(); Notif.Muted = true; Reload(true); Notif.MarkRead(); };

            poll.Interval = 30000;
            poll.Tick += delegate
            {
                if (skipTicks > 0) { skipTicks--; return; }
                Reload(false);
            };
            poll.Start();
        }

        bool CanSend() { return input != null && input.Text != null && input.Text.Trim().Length > 0; }

        void UpdateSendState()
        {
            Invalidate(sendRect);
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
            int w = ClientSize.Width - pad * 2;

            closeRect = new Rectangle(ClientSize.Width - Ui.Z(50), Ui.Z(4), Ui.Z(44), Ui.Z(44));
            cardRect = new Rectangle(pad, Ui.Z(48), w, Ui.Z(96));

            chipRow = new Rectangle(pad, cardRect.Bottom + Ui.Z(10), w, Ui.Z(28));
            int cx = pad;
            for (int i = 0; i < 3; i++)
            {
                int cw = ChipWidth(Quick[i]);
                chipRect[i] = (cx + cw <= pad + w) ? new Rectangle(cx, chipRow.Y, cw, Ui.Z(28)) : new Rectangle(0, 0, 0, 0);
                cx += cw + Ui.Z(8);
            }

            int barH = Ui.Z(46);
            int sendW = Ui.Z(70);
            int barY = ClientSize.Height - Ui.Z(16) - barH;
            sendRect = new Rectangle(ClientSize.Width - pad - sendW, barY, sendW, barH);
            inputRect = new Rectangle(pad, barY, w - sendW - Ui.Z(10), barH);
            int msgTop = chipRow.Bottom + Ui.Z(10);
            msgRect = new Rectangle(pad, msgTop, w, Math.Max(Ui.Z(80), barY - Ui.Z(10) - msgTop));

            input.SetBounds(inputRect.X + Ui.Z(14), inputRect.Y + (inputRect.Height - input.Height) / 2, inputRect.Width - Ui.Z(28), input.Height);
            scroll = Math.Max(0, Math.Min(MaxScroll(), scroll));
            Invalidate();
        }

        int ChipWidth(string s)
        {
            using (Font f = Ui.F(8.5f, false))
            {
                Size sz = TextRenderer.MeasureText(s, f, new Size(int.MaxValue, Ui.Z(30)), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                return sz.Width + Ui.Z(26);
            }
        }

        int MaxScroll() { return Math.Max(0, ContentHeight() - Math.Max(Ui.Z(20), msgRect.Height - Ui.Z(20))); }

        void ScrollToBottom() { scroll = MaxScroll(); Invalidate(); }

        void ScrollBy(int dy)
        {
            scroll = Math.Max(0, Math.Min(MaxScroll(), scroll + dy));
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
            ScrollToBottom();
            string body = t, devCopy = dev;
            Thread th = new Thread(new ThreadStart(delegate
            {
                try { Wire.Send(devCopy, "chat", body); }
                catch (Exception ex)
                {
                    // 网络/限流失败：把内容写回输入框，用户点一下「发送」就能重发，不用重新打字
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if ((input.Text ?? "").Trim().Length == 0) input.Text = body;
                            AddSys("未送达（服务器限流或网络不通），内容已留在输入框，稍后点「发送」重试");
                        }));
                    }
                    catch { }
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
            ScrollToBottom();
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
                        bool atBottom = scroll >= MaxScroll() - Ui.Z(10);   // 用户正在看旧记录时不打断，只有贴底才跟随新消息
                        foreach (WireMsg m in got)
                        {
                            if (m.Time <= lastTime) continue;
                            if (m.Kind == "sys") continue;
                            if (m.Kind == "chat" && msgs.Exists(delegate(WireMsg x) { return x.Mine && x.Text == m.Text && Math.Abs(x.Time - m.Time) < 120000; })) continue;
                            msgs.Add(m);
                            lastTime = Math.Max(lastTime, m.Time);
                            added++;
                        }
                        if (Wire.LastError.IndexOf("429") >= 0) skipTicks = 4;
                        if (added > 0) { SaveCache(); if (first || atBottom) ScrollToBottom(); else Invalidate(); }
                        else if (first) ScrollToBottom();   // 没有新消息也要停在最新一条，不然打开就停在顶部旧记录
                        else Invalidate();
                    }));
                }
                catch { loading = false; }
            }));
            th.IsBackground = true;
            th.Start();
        }

        // ---------------- 绘制 ----------------
        int BubbleMaxW { get { return (int)(msgRect.Width * 0.74f); } }

        int MsgHeight(WireMsg m)
        {
            if (m.Kind == "sys") return Ui.Z(26);
            using (Font f = Ui.F(8.5f, false))
            {
                Size sz = TextRenderer.MeasureText(m.Text, f, new Size(Math.Max(Ui.Z(60), BubbleMaxW - Ui.Z(24)), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                return sz.Height + Ui.Z(18) + Ui.Z(12);
            }
        }

        int ContentHeight()
        {
            int h = Ui.Z(6);
            foreach (WireMsg m in msgs) h += MsgHeight(m);
            if (msgs.Count == 0) h += Ui.Z(120);
            return h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Ui.Smooth(g);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int pad = Ui.Z(18);
            using (SolidBrush b = new SolidBrush(Ui.Bg)) g.FillRectangle(b, ClientRectangle);

            using (Font ft = Ui.F(12f, true))
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString("联系客服", ft, sb, pad, Ui.Z(16));

            // 关闭：44×44 命中区，✕ 画在正中
            {
                float cx = closeRect.X + closeRect.Width / 2f, cy = closeRect.Y + closeRect.Height / 2f, rr = Ui.Z(6.5f);
                using (Pen pen = new Pen(Ui.Sub, 1.6f))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, cx - rr, cy - rr, cx + rr, cy + rr);
                    g.DrawLine(pen, cx - rr, cy + rr, cx + rr, cy - rr);
                }
            }

            // 名片卡
            Ui.FillRound(g, cardRect, Ui.Z(14), Color.White);
            int av = Ui.Z(40);
            Rectangle avr = new Rectangle(cardRect.X + Ui.Z(14), cardRect.Y + (cardRect.Height - av) / 2, av, av);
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
            int tw = cardRect.Right - Ui.Z(12) - tx;
            using (Font fn = Ui.F(11f, true))
            using (SolidBrush sb = new SolidBrush(Ui.Txt))
                g.DrawString("AirPort 客服", fn, sb, new RectangleF(tx, cardRect.Y + Ui.Z(11), tw, Ui.Z(22)));
            using (Font fs = Ui.F(9f, false))
            using (SolidBrush sb = new SolidBrush(Ui.Sub))
                g.DrawString("Rich · 人工回复，不是机器人", fs, sb, new RectangleF(tx, cardRect.Y + Ui.Z(34), tw, Ui.Z(18)));
            {
                using (SolidBrush dot = new SolidBrush(Ui.Green)) g.FillEllipse(dot, tx, cardRect.Y + Ui.Z(59), Ui.Z(5), Ui.Z(5));
                using (Font fs = Ui.F(9f, false))
                using (SolidBrush sb = new SolidBrush(Ui.Green))
                    g.DrawString("在线 · 通常 10 分钟内回复", fs, sb, new RectangleF(tx + Ui.Z(9), cardRect.Y + Ui.Z(54), tw - Ui.Z(9), Ui.Z(18)));
                using (Font fs = Ui.F(8.5f, false))
                using (SolidBrush sb = new SolidBrush(Ui.Sub2))
                    g.DrawString("服务时间 每天 09:00 – 23:00，其余时间留言，次日上午回复", fs, sb, new RectangleF(tx, cardRect.Y + Ui.Z(76), tw, Ui.Z(16)));
            }

            // 快捷短语
            using (Font fc = Ui.F(9f, false))
                for (int i = 0; i < 3; i++)
                {
                    Rectangle cr = chipRect[i];
                    if (cr.Width <= 0) continue;
                    Ui.FillRound(g, cr, Ui.Z(15), hoverChip == i ? Color.FromArgb(242, 242, 247) : Color.White);
                    Ui.StrokeRound(g, cr, Ui.Z(15), Ui.Line, 1f);
                    using (SolidBrush sb = new SolidBrush(Ui.Sub))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        sf.LineAlignment = StringAlignment.Center;
                        g.DrawString(Quick[i], fc, sb, cr, sf);
                    }
                }

            // 消息区
            Ui.FillRound(g, msgRect, Ui.Z(14), Color.White);
            Ui.StrokeRound(g, msgRect, Ui.Z(14), Ui.Line, 1f);
            Region oldClip = g.Clip;
            g.SetClip(new Rectangle(msgRect.X + 1, msgRect.Y + 1, msgRect.Width - 2, msgRect.Height - 2));
            int y = msgRect.Y + Ui.Z(6) - scroll;
            if (msgs.Count == 0)
            {
                using (Font f1 = Ui.F(10f, true))
                using (Font f2 = Ui.F(9f, false))
                using (SolidBrush s1 = new SolidBrush(Ui.Sub))
                using (SolidBrush s2 = new SolidBrush(Ui.Sub2))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    g.DrawString(hint.Length > 0 ? hint : "有问题直接说", f1, s1, new RectangleF(msgRect.X, msgRect.Y + msgRect.Height / 2 - Ui.Z(26), msgRect.Width, Ui.Z(24)), sf);
                    if (hint.Length == 0)
                        g.DrawString("Rich 会在这里回复你，通常 10 分钟内", f2, s2, new RectangleF(msgRect.X, msgRect.Y + msgRect.Height / 2 + Ui.Z(2), msgRect.Width, Ui.Z(22)), sf);
                }
            }
            foreach (WireMsg m in msgs)
            {
                int h = MsgHeight(m);
                if (m.Kind == "sys")
                {
                    using (Font f = Ui.F(8.5f, false))
                    using (SolidBrush sb = new SolidBrush(Ui.Orange))
                    using (StringFormat sf = new StringFormat())
                    {
                        sf.Alignment = StringAlignment.Center;
                        g.DrawString(m.Text, f, sb, new RectangleF(msgRect.X + Ui.Z(20), y + Ui.Z(4), msgRect.Width - Ui.Z(40), Ui.Z(20)), sf);
                    }
                    y += h;
                    continue;
                }
                using (Font f = Ui.F(8.5f, false))
                {
                    int maxw = BubbleMaxW - Ui.Z(24);
                    Size sz = TextRenderer.MeasureText(m.Text, f, new Size(Math.Max(Ui.Z(60), maxw), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                    int bw = Math.Min(maxw, Math.Max(Ui.Z(48), sz.Width)) + Ui.Z(22);
                    int bh = sz.Height + Ui.Z(18);
                    bool mine = m.Mine;
                    bool red = m.Kind == "revoke";
                    int x = mine ? msgRect.Right - Ui.Z(12) - bw : msgRect.X + Ui.Z(12);
                    Rectangle br = new Rectangle(x, y, bw, bh);
                    // TextRenderer 走 GDI，不认 GDI+ 的 SetClip：一旦整体画出去就会糊到上面的名片卡上，
                    // 所以先自己裁到消息区，再按裁剪后的矩形画（气泡文字用同一套度量，不会重排）
                    if (br.Bottom > msgRect.Y + Ui.Z(4) && br.Y < msgRect.Bottom - Ui.Z(4))
                    {
                        Rectangle dr = Rectangle.Intersect(br, new Rectangle(msgRect.X + 2, msgRect.Y + 2, msgRect.Width - 4, msgRect.Height - 4));
                        Color fill = mine ? Ui.Accent : (red ? Color.FromArgb(255, 240, 240) : Color.FromArgb(242, 242, 247));
                        Ui.FillRound(g, br, Ui.Z(16), fill);
                        if (!mine) Ui.StrokeRound(g, br, Ui.Z(16), red ? Ui.Red : Ui.Line, 1f);
                        Color tc = mine ? Color.White : (red ? Ui.Red : Ui.Txt);
                        // 气泡文字必须用 GDI（TextRenderer）画，跟 MeasureText 同一套度量，
                        // 换 GDI+ 的 DrawString 会重新排版，行数变多就把末行压掉了
                        TextRenderer.DrawText(g, m.Text, f, Rectangle.Intersect(new Rectangle(br.X + Ui.Z(11), br.Y + Ui.Z(9), br.Width - Ui.Z(22), br.Height - Ui.Z(14)), dr),
                                              tc, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                    }
                }
                y += h;
            }
            g.Clip = oldClip;

            int total = ContentHeight();
            if (msgs.Count > 0 && total > msgRect.Height)
            {
                int barH = Math.Max(Ui.Z(28), msgRect.Height * msgRect.Height / Math.Max(1, total));
                int max = Math.Max(1, total - msgRect.Height);
                int barY = msgRect.Y + (msgRect.Height - barH) * Math.Min(max, scroll) / max;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(60, 120, 120, 128)))
                    g.FillRectangle(sb, msgRect.Right - Ui.Z(4), barY, Ui.Z(3), barH);
            }

            // 输入条：白底圆角 + 发送按钮
            bool can = CanSend();
            Ui.FillRound(g, inputRect, Ui.Z(23), Color.White);
            Ui.StrokeRound(g, inputRect, Ui.Z(23), Ui.Line, 1f);
            Ui.FillRound(g, sendRect, Ui.Z(23), can ? Ui.Accent : Color.FromArgb(205, 205, 210));
            using (Font fb = Ui.F(10f, true))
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
