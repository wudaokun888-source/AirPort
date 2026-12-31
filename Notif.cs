// AirPort 未读提醒：作者在「联系客服」里回消息，主界面「设置」上出红点，托盘再弹一条通知。
// 红点只是提示，读取状态只存在本机 support.ini，不联网上报。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>小红点：一个纯圆的控件</summary>
    class DotBadge : Control
    {
        public Color Fill = Ui.Red;
        /// <summary>外圈描边色（放在彩色按钮上时用白圈，HIG 要求指示点在任何底色上都清晰）</summary>
        public Color Ring = Color.Transparent;

        public DotBadge()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (Ring.A > 0)
            {
                using (SolidBrush rb = new SolidBrush(Ring))
                    e.Graphics.FillEllipse(rb, 0, 0, Width - 1, Height - 1);
            }
            // 白圈按控件尺寸取比例：写死 1.6 会把 8px 的点吃掉一半，红芯只剩 4.8px（实测看着像粒灰）
            float inset = Ring.A > 0 ? Math.Max(1f, Width * 0.15f) : 0f;
            using (SolidBrush b = new SolidBrush(Fill))
                e.Graphics.FillEllipse(b, inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2);
        }
    }

    static class Notif
    {
        /// <summary>已经看到哪个时间点的消息（毫秒）</summary>
        public static long Seen = 0;
        /// <summary>当前未读条数，0 表示没有红点</summary>
        public static int Unread = 0;
        /// <summary>未读数变化时回调（主界面用来更新红点）</summary>
        public static Action Changed;
        /// <summary>收到新消息时回调（主界面用来弹托盘气泡）</summary>
        public static Action<int> OnArrive;
        /// <summary>正在看对话时静音：不累计未读，免得边看边亮红点</summary>
        public static bool Muted;
        /// <summary>会员授权发生变化时回调（会员页/概览立刻刷新，不用等用户手动重开页面）</summary>
        public static Action OnMemberChanged;

        static Thread listener;
        static Thread poller;
        /// <summary>进程内已处理过的报文时间，防止长连接 + 兜底轮询把同一条消息算两遍</summary>
        static readonly HashSet<long> done = new HashSet<long>();

        /// <summary>最后一条已处理的授权报文时间（撤销/恢复/开通都走它去重）</summary>
        static long lastAuth = 0;

        /// <summary>一条消息到货后的统一处理：授权类当场生效，聊天类计数亮红点</summary>
        static void Handle(WireMsg m)
        {
            if (m == null) return;
            lock (done)
            {
                if (!done.Add(m.Time)) return;
            }
            try { Core.Log("[rt] " + m.Kind + " t=" + m.Time + " len=" + (m.Text == null ? 0 : m.Text.Length)); } catch { }
            if (m.Kind != "chat")
            {
                // 授权类报文（grant / revoke / restore）必须当场生效：
                // 以前这里直接 return，只有"重新打开会员页"才会去拉一次，
                // 用户付完钱看不到会员状态，以为没开通。
                bool changed = false;
                try
                {
                    List<WireMsg> one = new List<WireMsg>();
                    one.Add(m);
                    changed = Vip.ApplyMessages(one);
                }
                catch { }
                if (m.Time > lastAuth) lastAuth = m.Time;
                if (m.Time > Seen) { Seen = m.Time; }
                Unread++; Save(); Fire();
                if (OnArrive != null) { try { OnArrive(Unread); } catch { } }
                if (changed && OnMemberChanged != null) { try { OnMemberChanged(); } catch { } }
                return;
            }
            if (m.Time <= Seen) return;       // 已经看过的不重复计数
            if (Muted) { Seen = m.Time; Save(); return; }   // 正开着对话看，直接算已读
            Unread++;
            Save();
            Fire();
            if (OnArrive != null) { try { OnArrive(Unread); } catch { } }
        }

        /// <summary>
        /// 开一条常驻长连接盯着作者消息，收到就实时计数、亮红点、弹气泡；
        /// 同时挂一条低频兜底轮询——长连接被网络掐断时靠它把授权和回复捞回来，
        /// 不能出现"作者已经开通、客户界面还显示免费版"这种事。
        /// </summary>
        public static void StartListen()
        {
            if (listener != null) return;
            string dev = Wire.DeviceCode();
            listener = Wire.Listen(dev, delegate(WireMsg m) { Handle(m); }, delegate { return true; });

            if (poller != null) return;
            poller = new Thread(delegate()
            {
                while (true)
                {
                    try { Thread.Sleep(45000); } catch { return; }
                    try
                    {
                        List<WireMsg> got = Wire.Fetch(dev, 2);
                        foreach (WireMsg m in got) Handle(m);
                    }
                    catch { }
                }
            });
            poller.IsBackground = true;
            poller.Start();
        }

        static string Path
        {
            get { return System.IO.Path.Combine(Core.DataDir, "support.ini"); }
        }

        public static void Load()
        {
            try
            {
                if (!File.Exists(Path)) return;
                foreach (string line in File.ReadAllLines(Path, System.Text.Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "seen") long.TryParse(v, out Seen);
                    else if (k == "unread") int.TryParse(v, out Unread);
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Core.DataDir);
                File.WriteAllText(Path, "seen=" + Seen + "\r\nunread=" + Unread + "\r\n",
                    new System.Text.UTF8Encoding(false));
            }
            catch { }
        }

        static void Fire()
        {
            if (Changed != null) { try { Changed(); } catch { } }
        }

        /// <summary>打开客服窗口、看到最新消息后调用</summary>
        public static void MarkRead()
        {
            Seen = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Unread = 0;
            Save();
            Fire();
        }

        /// <summary>后台拉一次，只数「作者发来的、没看过的」条数；结果回到 done 里（可能在后台线程）</summary>
        public static void Poll(Action<int> done)
        {
            Thread t = new Thread(delegate()
            {
                int n = -1;
                try
                {
                    string dev = Wire.DeviceCode();
                    List<WireMsg> got = Wire.Fetch(dev, 24);
                    n = 0;
                    foreach (WireMsg m in got)
                    {
                        if (m.Mine) continue;          // 自己发出去的不算
                        if (m.Kind == "pay") continue;  // 付款回执也是自己发的
                        if (m.Time > Seen) n++;
                    }
                }
                catch { }
                if (n >= 0)
                {
                    bool changed = n != Unread;
                    Unread = n;
                    if (changed) { Save(); Fire(); }
                }
                if (done != null) { try { done(n); } catch { } }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
