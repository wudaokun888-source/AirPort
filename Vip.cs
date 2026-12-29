using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPort
{
    /// <summary>
    /// 会员：本机授权状态 + 激活码校验。
    /// 和设备码、激活码算法与安卓端完全一致（v3 终身码 / v4 限时码），
    /// 商家端按设备码发码，两端通用；会员状态只落本地文件，不联网校验。
    /// </summary>
    static class Vip
    {
        /// <summary>终身授权时间戳上限（2100-01-01）</summary>
        public const long Lifetime = 4102444800000L;

        public static long Until = 0;
        public static string Plan = "";
        public static long RevokedAt = 0;
        public static string LastUseCode = "";
        public static string LastPayTxn = "";

        /// <summary>上一次报错的撤销报文时间，同一条只记一次日志</summary>
        static long lastBadRevoke = 0;
        /// <summary>上一次报错的开通报文时间，同一条只记一次日志</summary>
        static long lastBadGrant = 0;

        // 两档价格（与安卓端、商家端一致）
        public const double PriceYear = 19.9;
        public const double PriceLife = 49.9;
        public const string NameYear = "年会员";
        public const string NameLife = "终身会员";

        /// <summary>免费用户按安卓端的规则限量：每天 2 次获取、单次代理 30 分钟</summary>
        public const bool EnforceFreeLimits = true;
        public const int FreeFetchesPerDay = 2;
        public const int FreeProxyMinutes = 30;

        // 默认就是今天：界面在 Vip.Load() 之前就会读 FetchLeft，DayKey 为空会被当成"跨天"而把当天已用次数清零
        public static string DayKey = DateTime.Now.ToString("yyyyMMdd");
        public static int FetchCount = 0;
        public static long ProxyStartMs = 0;

        /// <summary>今天累计已用掉的代理时长（毫秒）。暂停再开只接着累计，不清零</summary>
        public static long ProxyUsedMs = 0;
        /// <summary>累计时长属于哪一天（yyyyMMdd），跨天 00:00 自动清零</summary>
        public static string ProxyDay = DateTime.Now.ToString("yyyyMMdd");

        /// <summary>存档里记录过的最大时间戳：用来发现系统时间回拨</summary>
        public static long MaxSeenMs = 0;
        /// <summary>存档校验失败（被改过 / 跨机器拷贝 / 时钟回拨）</summary>
        public static bool Tampered = false;

        const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        const long TimedEpoch = 1767225600000L;   // 2026-01-01 00:00 UTC
        static readonly Regex Pattern = new Regex("([0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})");

        static string devCache = "";

        /// <summary>
        /// 本机设备码（发给商家端核对、发码用，换机才变）。
        /// 与「联系客服」里显示的那一串必须是同一个值，否则客户给客服发的码和商家端发码用的码对不上。
        /// </summary>
        public static string DeviceCode
        {
            get
            {
                if (devCache.Length == 0) devCache = Wire.DeviceCode();
                return devCache;
            }
        }

        /// <summary>旧版设备码已停用：老算法连同密钥一起搬进了内核，不再在托管层保留</summary>
        public static string LegacyDeviceCode { get { return ""; } }

        public static string Normalize(string input)
        {
            string up = (input == null ? "" : input).ToUpper();
            Match m = Pattern.Match(up);
            if (m.Success)
                return m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value;
            StringBuilder sb = new StringBuilder();
            foreach (char ch in up)
            {
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) sb.Append(ch);
                if (sb.Length == 16) break;
            }
            return sb.ToString();
        }

        public static string Fmt(string raw)
        {
            string s = Normalize(raw);
            if (s.Length != 16) return raw == null ? "" : raw;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>校验授权码：有效返回到期时间戳，无效返回 0（签名与密钥都在内核里算）</summary>
        public static long Verify(string code)
        {
            string c = Normalize(code);
            if (c.Length != 16) return 0;
            ApCore.Init(Core.DataDir);
            return ApCore.VerifyCode(c, DeviceCode);
        }

        public static string FmtDate(long ms)
        {
            if (ms <= 0) return "—";
            if (ms >= Lifetime) return "永久有效";
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd");
        }

        public static bool IsVip
        {
            // 门禁判定全部在内核里：完整性 + 有效期 + 未被撤销 + 无调试器
            get { return ApCore.GateOk(); }
        }

        static string FilePath
        {
            get { return Path.Combine(Core.DataDir, "vip.ini"); }   // 仅迁移旧存档时用到
        }

        public static void Load()
        {
            ApCore.Init(Core.DataDir);
            try
            {
                byte[] plain = Vault.Read();
                if (plain == null)
                {
                    // 存档校验失败：被改过 / 从别的机器拷来的 / 被时钟回滚过 → 一律按免费版处理
                    if (Vault.LooksTampered())
                    {
                        Tampered = true;
                        Until = 0; Plan = ""; RevokedAt = 0;
                        try { Core.Log("[vip] 授权存档校验失败，已按免费版处理"); } catch { }
                        return;
                    }
                    TryMigrateLegacyIni();
                    return;
                }
                string body = Encoding.UTF8.GetString(plain);
                foreach (string line in body.Split('\n'))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "until") long.TryParse(v, out Until);
                    else if (k == "plan") Plan = v;
                    else if (k == "rev") long.TryParse(v, out RevokedAt);
                    else if (k == "usecode") LastUseCode = v;
                    else if (k == "paytxn") LastPayTxn = v;
                    else if (k == "day") DayKey = v;
                    else if (k == "fetches") int.TryParse(v, out FetchCount);
                    else if (k == "proxystart") long.TryParse(v, out ProxyStartMs);
                    else if (k == "proxyused") long.TryParse(v, out ProxyUsedMs);
                    else if (k == "proxyday") ProxyDay = v;
                    else if (k == "maxseen") long.TryParse(v, out MaxSeenMs);
                }
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                // 时钟回拨检测：把系统时间往回调去续免费额度是很常见的破解手法
                if (MaxSeenMs > now + 86400000L)
                {
                    Tampered = true;
                    Until = 0; Plan = ""; FetchCount = FreeFetchesPerDay; ProxyStartMs = 0;
                    try { Core.Log("[vip] 检测到系统时间回拨，已按免费额度用尽处理"); } catch { }
                    return;
                }
                if (now > MaxSeenMs) MaxSeenMs = now;
                if (Until > 0 && Until <= now) Until = 0;
                if (Until == 0) Plan = "";
                // 以内核解析结果为准（存档加解密、回拨检测、撤销标记都在内核里）
                long nu = ApCore.Until();
                if (nu > Until) Until = nu;
                string np = ApCore.PlanName();
                if (!string.IsNullOrEmpty(np)) Plan = np;
                if (ApCore.Tampered()) Tampered = true;
                DayKey = DateTime.Now.ToString("yyyyMMdd");
                if (!IsVip) FetchCount = Math.Max(0, FreeFetchesPerDay - ApCore.FetchLeft());
                try { Core.Log("[vip] load ok day=" + DayKey + " fetches=" + FetchCount + " until=" + Until); } catch { }
            }
            catch (Exception ex) { try { Core.Log("[vip] 会员状态读取失败: " + ex.Message); } catch { } }
        }

        /// <summary>
        /// 老版本把授权明写在 vip.ini 里，升级后一次性搬进加密仓并删掉明文文件。
        /// 只搬一次：搬完 ini 就不存在了，之后谁再造一个 ini 也不会被读。
        /// </summary>
        static void TryMigrateLegacyIni()
        {
            string ini = Path.Combine(Core.DataDir, "vip.ini");
            try
            {
                if (!File.Exists(ini)) return;
                long u = 0; string plan = "", day = ""; int fetches = 0; long px = 0, rev = 0;
                foreach (string line in File.ReadAllLines(ini, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "until") long.TryParse(v, out u);
                    else if (k == "plan") plan = v;
                    else if (k == "day") day = v;
                    else if (k == "fetches") int.TryParse(v, out fetches);
                    else if (k == "proxystart") long.TryParse(v, out px);
                    else if (k == "rev") long.TryParse(v, out rev);
                }
                Until = u; Plan = plan; RevokedAt = rev;
                if (day.Length > 0) DayKey = day;
                FetchCount = fetches; ProxyStartMs = px;
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                MaxSeenMs = now;
                if (Until > 0 && Until <= now) { Until = 0; Plan = ""; }
                Save();
                try { File.Delete(ini); } catch { }
                try { Core.Log("[vip] 旧版明文授权已迁入加密仓"); } catch { }
            }
            catch (Exception ex) { try { Core.Log("[vip] 迁移旧授权失败: " + ex.Message); } catch { } }
        }

        public static void Save()
        {
            try
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (now > MaxSeenMs) MaxSeenMs = now;
                StringBuilder sb = new StringBuilder();
                sb.Append("until=").Append(Until).Append('\n');
                sb.Append("plan=").Append(Plan == null ? "" : Plan).Append('\n');
                sb.Append("rev=").Append(RevokedAt).Append('\n');
                sb.Append("usecode=").Append(LastUseCode == null ? "" : LastUseCode).Append('\n');
                sb.Append("paytxn=").Append(LastPayTxn == null ? "" : LastPayTxn).Append('\n');
                sb.Append("day=").Append(DayKey).Append('\n');
                sb.Append("fetches=").Append(FetchCount).Append('\n');
                sb.Append("proxystart=").Append(ProxyStartMs).Append('\n');
                sb.Append("proxyused=").Append(ProxyUsedMs).Append('\n');
                sb.Append("proxyday=").Append(ProxyDay).Append('\n');
                sb.Append("maxseen=").Append(MaxSeenMs).Append('\n');
                Vault.Write(Encoding.UTF8.GetBytes(sb.ToString()));
            }
            catch { }
        }

        public static void SetGrant(string plan, long until)
        {
            if (until <= 0) return;
            if (plan == null) plan = "";
            Plan = plan;
            Until = until;
            RevokedAt = 0;
            Save();
        }

        public static void SetRevoke(long at)
        {
            RevokedAt = at;
            Until = 0;
            Plan = "";
            Save();
        }

        static void RefreshDay()
        {
            string d = DateTime.Now.ToString("yyyyMMdd");
            if (d != DayKey) { DayKey = d; FetchCount = 0; Save(); }
        }

        /// <summary>今天还能获取几次（会员不限）；计数在内核里，改存档改不动</summary>
        public static int FetchLeft
        {
            get
            {
                if (!EnforceFreeLimits || IsVip) return int.MaxValue;
                return Math.Max(0, ApCore.FetchLeft());
            }
        }

        public static void NoteFetch()
        {
            if (!EnforceFreeLimits || IsVip) return;
            ApCore.NoteFetch();
            DayKey = DateTime.Now.ToString("yyyyMMdd");
            FetchCount = Math.Max(0, FreeFetchesPerDay - ApCore.FetchLeft());
        }

        /// <summary>免费额度按天算：日期变了就把今天已用时长清零（次数在内核里同样按天算）</summary>
        static void RefreshProxyDay()
        {
            string d = DateTime.Now.ToString("yyyyMMdd");
            if (ProxyDay != d)
            {
                ProxyDay = d;
                ProxyUsedMs = 0;
            }
        }

        /// <summary>今天已经用掉的代理时长（毫秒，含当前正在跑的这一轮）</summary>
        public static long ProxyUsedMsNow()
        {
            RefreshProxyDay();
            long used = ProxyUsedMs;
            if (ProxyStartMs > 0)
            {
                long d = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ProxyStartMs;
                if (d > 0) used += d;
            }
            return used;
        }

        /// <summary>今天还剩多少毫秒可用（会员不受限，返回一个很大的数）</summary>
        public static long ProxyLeftMs
        {
            get
            {
                if (IsVip || !EnforceFreeLimits) return long.MaxValue / 2;
                long left = FreeProxyMinutes * 60000L - ProxyUsedMsNow();
                return left < 0 ? 0 : left;
            }
        }

        /// <summary>今天代理已跑了几分钟（会员或没开代理时返回 0）</summary>
        public static double ProxyMinutes
        {
            get { return ProxyUsedMsNow() / 60000.0; }
        }

        /// <summary>开始一次代理：返回今天还剩的秒数（会员返回 -1 表示不限）</summary>
        public static int ProxyAllowMinutes()
        {
            RefreshProxyDay();
            ApCore.ProxyBegin();
            if (ProxyStartMs <= 0) ProxyStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Save();
            if (IsVip || !EnforceFreeLimits) return -1;
            return (int)(ProxyLeftMs / 1000L);
        }

        /// <summary>免费版今天的代理时长是否已用尽（会员或关闭限制时恒为 false）</summary>
        public static bool FreeProxyExpired()
        {
            if (!EnforceFreeLimits || IsVip) return false;
            return ProxyLeftMs <= 0;
        }

        /// <summary>代理开始跑：已经在计时就不动起点，暂停再开不会重置额度</summary>
        public static void NoteProxyStart()
        {
            RefreshProxyDay();
            ApCore.ProxyBegin();          // 内核那边继续保留自己的计时（只做交叉校验，不再决定额度）
            if (ProxyStartMs <= 0) ProxyStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Save();
        }

        /// <summary>代理停止：把这一轮的时长累加进今天已用，再清掉起点</summary>
        public static void NoteProxyStop()
        {
            ApCore.ProxyEnd();
            if (ProxyStartMs > 0)
            {
                long d = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ProxyStartMs;
                if (d > 0) ProxyUsedMs += d;
                ProxyStartMs = 0;
            }
            Save();
        }

        public static string StateLine()
        {
            if (IsVip)
                return Plan + " · 有效期至 " + FmtDate(Until);
            return "免费版 · 每天 " + FreeFetchesPerDay + " 次获取、累计代理 " + FreeProxyMinutes + " 分钟";
        }

        /// <summary>
        /// 处理作者端消息里的授权变更，返回是否改动过状态。
        /// 只认作者私钥签过名的报文：明文 grant 一律丢弃，撤销同理（否则知道 topic 的人能踢人下线）。
        /// </summary>
        public static bool ApplyMessages(List<WireMsg> list)
        {
            if (list == null) return false;
            string dev = DeviceCode;
            // 先挑出验签通过的授权事件，再按发生时间从早到晚重放。
            // 以前是「边遍历边改 + 末尾统一 SetRevoke」，一次拉回几个月历史报文时，
            // 老撤销会把刚生效的开通又盖掉，用户就成了"明明开通了还是免费版"。
            List<WireMsg> ev = new List<WireMsg>();
            foreach (WireMsg m in list)
            {
                if (m.Kind == "grant" && m.Until > 0)
                {
                    if (!Sig.VerifyGrant(dev, m.Plan, m.Until, m.Time, m.Sig))
                    {
                        if (m.Time != lastBadGrant)
                        {
                            lastBadGrant = m.Time;
                            try { Core.Log("[sig] 开通报文验签失败，已忽略 t=" + m.Time + " until=" + m.Until); } catch { }
                        }
                        continue;
                    }
                }
                else if (m.Kind == "revoke")
                {
                    if (!Sig.VerifyRevoke(dev, m.Time, m.Sig))
                    {
                        // 同一条坏报文只记一次：轮询会反复拉到它，逐条刷屏会把真问题埋掉
                        if (m.Time != lastBadRevoke)
                        {
                            lastBadRevoke = m.Time;
                            try
                            {
                                Core.Log("[sig] 撤销报文验签失败（无签名或签名不符），已忽略 t=" + m.Time
                                    + " sigLen=" + (m.Sig == null ? 0 : m.Sig.Length));
                            }
                            catch { }
                        }
                        continue;
                    }
                }
                else if (m.Kind == "restore")
                {
                    if (!Sig.VerifyRestore(dev, m.Time, m.Sig)) continue;
                }
                else continue;
                ev.Add(m);
            }
            if (ev.Count == 0) return false;

            long until0 = Until, rev0 = RevokedAt;
            string plan0 = Plan;
            ev.Sort(delegate(WireMsg a, WireMsg b) { return a.Time.CompareTo(b.Time); });
            foreach (WireMsg m in ev)
            {
                if (m.Kind == "grant") { Plan = m.Plan; Until = m.Until; RevokedAt = 0; }
                else if (m.Kind == "revoke") { RevokedAt = m.Time; Until = 0; Plan = ""; }
                else if (m.Kind == "restore") { RevokedAt = 0; }
            }
            if (Until == until0 && RevokedAt == rev0 && Plan == plan0) return false;
            Save();
            return true;
        }

        /// <summary>年会员档位的收款码</summary>
        public static Image QrImage()
        {
            return QrImage(true);
        }

        /// <summary>按档位取内置收款码（年会员 ¥19.9 / 终身会员 ¥49.9 各一张，编进 exe 资源）</summary>
        public static Image QrImage(bool year)
        {
            string want = year ? "pay_qr_year.png" : "pay_qr_life.png";
            Assembly asm = null;
            try { asm = Assembly.GetExecutingAssembly(); }
            catch { }
            if (asm != null)
            {
                try
                {
                    foreach (string name in asm.GetManifestResourceNames())
                    {
                        if (name.EndsWith(want, StringComparison.OrdinalIgnoreCase))
                        {
                            using (Stream s = asm.GetManifestResourceStream(name))
                                if (s != null) return Image.FromStream(s);
                        }
                    }
                    // 兜底：旧版单张收款码
                    foreach (string name in asm.GetManifestResourceNames())
                    {
                        if (name.EndsWith("pay_qr.png", StringComparison.OrdinalIgnoreCase))
                        {
                            using (Stream s = asm.GetManifestResourceStream(name))
                                if (s != null) return Image.FromStream(s);
                        }
                    }
                }
                catch { }
            }
            try
            {
                string p = Path.Combine(Application.StartupPath, want);
                if (File.Exists(p)) return Image.FromFile(p);
                p = Path.Combine(Application.StartupPath, "pay_qr.png");
                if (File.Exists(p)) return Image.FromFile(p);
            }
            catch { }
            return null;
        }
    }
}
