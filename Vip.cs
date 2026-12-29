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

        /// <summary>存档里记录过的最大时间戳：用来发现系统时间回拨</summary>
        public static long MaxSeenMs = 0;
        /// <summary>存档校验失败（被改过 / 跨机器拷贝 / 时钟回拨）</summary>
        public static bool Tampered = false;

        static readonly int[] K = new int[]
        {
            141, 43, 218, 32, 96, 10, 144, 210, 214, 59, 145, 92, 123, 221, 66, 165,
            137, 46, 137, 156, 105, 203, 34, 195, 180, 173, 234, 179, 182, 212, 146, 179
        };

        const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        const string DevSeed = "AirPort-2026-Kaidy-Lac";
        const long TimedEpoch = 1767225600000L;   // 2026-01-01 00:00 UTC
        static readonly Regex Pattern = new Regex("([0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})-?([A-Z0-9]{4})");

        static byte[] key;
        static string devCache = "";
        static string legacyDev = "";

        static byte[] Key()
        {
            if (key == null)
            {
                byte[] b = new byte[K.Length];
                for (int i = 0; i < K.Length; i++) b[i] = (byte)(K[i] ^ 0x5A);
                key = b;
            }
            return key;
        }

        static byte[] Hmac(string msg)
        {
            using (HMACSHA256 h = new HMACSHA256(Key()))
                return h.ComputeHash(Encoding.UTF8.GetBytes(msg));
        }

        static string B32(byte[] data, int len)
        {
            StringBuilder sb = new StringBuilder();
            int buf = 0, bits = 0;
            foreach (byte b in data)
            {
                buf = (buf << 8) | (b & 0xFF);
                bits += 8;
                while (bits >= 5 && sb.Length < len)
                {
                    sb.Append(Alphabet[(buf >> (bits - 5)) & 0x1F]);
                    bits -= 5;
                }
                if (sb.Length >= len) break;
            }
            return sb.ToString();
        }

        static string B32Num(int v, int len)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = len - 1; i >= 0; i--) sb.Append(Alphabet[(v >> (i * 5)) & 0x1F]);
            return sb.ToString();
        }

        static int B32Dec(string s)
        {
            int v = 0;
            foreach (char ch in s)
            {
                int i = Alphabet.IndexOf(ch);
                if (i < 0) return -1;
                v = (v << 5) | i;
            }
            return v;
        }

        static string Seed()
        {
            string g = "";
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    if (k != null) g = k.GetValue("MachineGuid") as string;
            }
            catch { }
            if (string.IsNullOrEmpty(g)) g = Environment.MachineName + "|" + Environment.UserName;
            return g;
        }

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

        /// <summary>旧版设备码（1.59 及以前会话里用的算法）：只为兼容已发出的激活码，不再显示</summary>
        public static string LegacyDeviceCode
        {
            get
            {
                if (legacyDev.Length == 0) legacyDev = B32(Hmac("device|" + Seed()), 8);
                return legacyDev;
            }
        }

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

        /// <summary>校验授权码：有效返回到期时间戳，无效返回 0</summary>
        public static long Verify(string code)
        {
            long v = VerifyFor(code, DeviceCode);
            if (v > 0) return v;
            // 老版本设备码发出去过的码继续认，避免升级后已买用户掉会员
            string old = LegacyDeviceCode;
            if (!string.Equals(old, DeviceCode, StringComparison.OrdinalIgnoreCase)) return VerifyFor(code, old);
            return 0;
        }

        static long VerifyFor(string code, string device)
        {
            string c = Normalize(code);
            if (c.Length != 16) return 0;
            string pre = c.Substring(0, 4), sig = c.Substring(4, 12);
            device = device.ToUpper();
            bool digits = true;
            foreach (char ch in pre) if (ch < '0' || ch > '9') { digits = false; break; }
            if (digits)
            {
                // v3：前 4 位是期号 → 终身
                string expect = B32(Hmac("v3|" + device + "|" + pre), 12);
                if (string.Equals(sig, expect, StringComparison.OrdinalIgnoreCase)) return Lifetime;
                return 0;
            }
            // v4：前 4 位是小时数 → 限时（年卡）
            string e2 = B32(Hmac("v4|" + device + "|" + pre), 12);
            if (string.Equals(sig, e2, StringComparison.OrdinalIgnoreCase))
            {
                int h = B32Dec(pre);
                if (h > 0) return TimedEpoch + h * 3600000L;
            }
            return 0;
        }

        public static string FmtDate(long ms)
        {
            if (ms <= 0) return "—";
            if (ms >= Lifetime) return "永久有效";
            return DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("yyyy-MM-dd");
        }

        public static bool IsVip
        {
            // 门禁 1/3：程序完整性 + 有效授权期，两者同时成立才算会员
            get
            {
                if (!Guard.Intact) return false;
                return Until > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
        }

        static string FilePath
        {
            get { return Path.Combine(Core.DataDir, "vip.ini"); }   // 仅迁移旧存档时用到
        }

        public static void Load()
        {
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

        /// <summary>今天还能获取几次（会员不限）</summary>
        public static int FetchLeft
        {
            get
            {
                if (!EnforceFreeLimits || IsVip) return int.MaxValue;
                RefreshDay();
                return Math.Max(0, FreeFetchesPerDay - FetchCount);
            }
        }

        public static void NoteFetch()
        {
            if (!EnforceFreeLimits || IsVip) return;
            RefreshDay();
            FetchCount++;
            Save();
        }

        /// <summary>本次代理已跑了几分钟（会员或没开代理时返回 0）</summary>
        public static double ProxyMinutes
        {
            get
            {
                if (ProxyStartMs <= 0) return 0;
                return (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ProxyStartMs) / 60000.0;
            }
        }

        public static void NoteProxyStart()
        {
            ProxyStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Save();
        }

        public static void NoteProxyStop()
        {
            ProxyStartMs = 0;
            Save();
        }

        public static string StateLine()
        {
            if (IsVip)
                return Plan + " · 有效期至 " + FmtDate(Until);
            return "免费版 · 每天 " + FreeFetchesPerDay + " 次获取、单次代理 " + FreeProxyMinutes + " 分钟";
        }

        /// <summary>
        /// 处理作者端消息里的授权变更，返回是否改动过状态。
        /// 只认作者私钥签过名的报文：明文 grant 一律丢弃，撤销同理（否则知道 topic 的人能踢人下线）。
        /// </summary>
        public static bool ApplyMessages(List<WireMsg> list)
        {
            if (list == null) return false;
            bool changed = false;
            long newestRevoke = RevokedAt;
            string dev = DeviceCode;
            foreach (WireMsg m in list)
            {
                if (m.Kind == "grant" && m.Until > 0)
                {
                    if (!Sig.VerifyGrant(dev, m.Plan, m.Until, m.Time, m.Sig))
                    {
                        try { Core.Log("[sig] 授权报文验签失败，已忽略 until=" + m.Until); } catch { }
                        continue;
                    }
                    if (m.Until <= newestRevoke) continue;
                    SetGrant(m.Plan, m.Until);
                    changed = true;
                }
                else if (m.Kind == "revoke")
                {
                    if (!Sig.VerifyRevoke(dev, m.Time, m.Sig))
                    {
                        try { Core.Log("[sig] 撤销报文验签失败，已忽略"); } catch { }
                        continue;
                    }
                    if (m.Time > newestRevoke) { newestRevoke = m.Time; changed = true; }
                }
                else if (m.Kind == "restore")
                {
                    if (!Sig.VerifyRestore(dev, m.Time, m.Sig)) continue;
                    if (m.Time > RevokedAt)
                    {
                        RevokedAt = 0;
                        Save();
                        changed = true;
                    }
                }
            }
            if (newestRevoke > RevokedAt)
            {
                SetRevoke(newestRevoke);
                changed = true;
            }
            return changed;
        }

        /// <summary>内置收款码图片（编进 exe 的资源）</summary>
        public static Image QrImage()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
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
            try
            {
                string p = Path.Combine(Application.StartupPath, "pay_qr.png");
                if (File.Exists(p)) return Image.FromFile(p);
            }
            catch { }
            return null;
        }
    }
}
