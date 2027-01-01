// AirPort 匿名装机统计：一天最多上报一次，只带版本、平台、匿名指纹。
// 指纹是机器码的短哈希，同一台机器每天一致、换机器就变，无法反推回任何个人信息。
using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace AirPort
{
    static class Stats
    {
        const string Host = "https://ntfy.sh";
        // 主题名换成了不可枚举的随机串（旧名照旧被采集端兼容，历史数据不断档）
        const string Topic = "apst-9eff786156af7cdb5cf3";

        public static void Start()
        {
            try
            {
                Thread t = new Thread(Run);
                t.IsBackground = true;
                t.Start();
            }
            catch { }
        }

        static void Run()
        {
            try
            {
                string flag = Path.Combine(Core.DataDir, "stats.day");
                string today = DateTime.Now.ToString("yyyy-MM-dd");
                try
                {
                    if (File.Exists(flag) && File.ReadAllText(flag).Trim() == today) return;   // 今天已经报过
                    File.WriteAllText(flag, today);
                }
                catch { }

                string body = "v=" + Updater.Version + "&p=w&k=" + Finger();
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Host + "/" + Topic);
                req.Method = "POST";
                req.ContentType = "text/plain; charset=utf-8";
                req.UserAgent = "AirPort/" + Updater.Version;
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.ContentLength = bytes.Length;
                using (Stream s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                using (HttpWebResponse r = (HttpWebResponse)req.GetResponse()) { }
                try { Core.Log("[stats] ping ok " + body); } catch { }
            }
            catch (Exception ex)
            {
                try { Core.Log("[stats] ping skipped: " + ex.Message); } catch { }
            }
        }

        static string Finger()
        {
            try
            {
                string raw = null;
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                {
                    if (k != null)
                    {
                        object g = k.GetValue("MachineGuid");
                        if (g != null) raw = g.ToString();
                    }
                }
                if (string.IsNullOrEmpty(raw)) raw = Environment.MachineName;
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(raw + "|airport"));
                    StringBuilder sb = new StringBuilder(10);
                    for (int i = 0; i < 5; i++) sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return "unknown"; }
        }
    }
}
