using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AirPort
{
    public class Node
    {
        public string Name = "";
        public string Type = "";
        public string Server = "";
        public int Port = 0;
        public string Block = "";      // 规范化后的 YAML 节点块（name 会被重写）
        public int Delay = -1;
        public double SpeedKB = 0;
        public bool Alive = false;
        public int TcpMs = 0;      // TCP 建连耗时（端口预筛时测到，用来优先测最可能活的节点）
        public int WebOK = -1;     // 网页连通性校验：>0 能打开常见站点，0 打不开（测速再快也没用），-1 未测
        public int SiteOK = -1;    // 国外知名网站（YouTube / Google / X / Instagram）可打开个数，-1 未测

        public string Key { get { return Type + "|" + Server + "|" + Port; } }
    }

    public static class Core
    {
        public static readonly object LogLock = new object();
        public static string AppDir;
        public static string DataDir;
        public static string LogPath;
        public static Action<string> OnLog;

        // 日志文件常开、攒几行再刷盘：原来每写一行开关一次文件，测速时几千行日志要开关几千次，
        // 反而把抓取线程拖慢。文件超过 LogMaxBytes 就滚成 app-时间.log，按保留天数清理，避免无限长。
        const long LogMaxBytes = 4L * 1024 * 1024;
        static StreamWriter logWriter;
        static long logBytes;
        static int logPendingLines;
        static int logLastFlushTick;
        public static int LogLevel = 2;   // 1 精简（只留关键行）/ 2 标准 / 3 详细（时间带毫秒）
        public static int LogDays = 7;    // 日志文件保留天数

        public static void Init(string appDir)
        {
            AppDir = appDir;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DataDir = Path.Combine(local, "AirPort");
            MigrateDataDir(Path.Combine(local, "NodePilot"), DataDir);
            Directory.CreateDirectory(DataDir);
            LoadActiveSources();
            LogPath = Path.Combine(DataDir, "app.log");
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
                ServicePointManager.DefaultConnectionLimit = 64;
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
            // 进程正常退出时把最后几行日志落盘（自检、命令行模式跑完直接返回，不经过窗体关闭流程）
            try { AppDomain.CurrentDomain.ProcessExit += delegate { LogFlush(); }; } catch { }
        }

        /// <summary>
        /// 旧版本把数据放在 %LOCALAPPDATA%\NodePilot，现在换成 AirPort。
        /// 第一次跑新版本时把旧目录的东西整体搬过来（设置、节点、分流库、日志），旧目录留着当备份，
        /// 用户升级后不用重新拉节点、也不用重新配一遍。
        /// </summary>
        static void MigrateDataDir(string oldDir, string newDir)
        {
            try
            {
                if (!Directory.Exists(oldDir)) return;
                if (File.Exists(Path.Combine(newDir, "settings.json"))) return;   // 新目录已经有配置，不覆盖
                Directory.CreateDirectory(newDir);
                foreach (string f in Directory.GetFiles(oldDir))
                {
                    try
                    {
                        string to = Path.Combine(newDir, Path.GetFileName(f));
                        if (!File.Exists(to)) File.Copy(f, to, false);
                    }
                    catch { }
                }
                foreach (string d in Directory.GetDirectories(oldDir))
                {
                    string name = Path.GetFileName(d);
                    if (name.StartsWith("uishot", StringComparison.OrdinalIgnoreCase)) continue;  // 截图不值钱，不搬
                    try
                    {
                        string to = Path.Combine(newDir, name);
                        if (!Directory.Exists(to)) Directory.CreateDirectory(to);
                        foreach (string f in Directory.GetFiles(d))
                        {
                            try
                            {
                                string tf = Path.Combine(to, Path.GetFileName(f));
                                if (!File.Exists(tf)) File.Copy(f, tf, false);
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // ---------------- 手机订阅上传 ----------------
        // 依次尝试 envs.sh（0x0 系，长期有效）→ litterbox（72 小时），成功返回可直接导入的 URL
        // paste.rs 2026-12 起对任何 POST 都返回 400 Bad Request，已从候选里移除
        public static string UploadSubscription(string yamlPath, out string note)
        {
            note = "";
            try
            {
                string u = PostFileForm("https://envs.sh", yamlPath, "file", "airport.yaml");
                if (OkUrl(u)) { note = "长期有效，Clash 从 URL 导入"; Log("订阅上传成功(envs.sh): " + u.Trim()); return u.Trim(); }
                Log("envs.sh 上传失败: " + (u == null ? "无返回" : Snip(u)));
            }
            catch (Exception ex) { Log("envs.sh 异常: " + ex.Message); }

            try
            {
                string u = PostFile("https://litterbox.catbox.moe/resources/internals/api.php", yamlPath, true);
                if (OkUrl(u)) { note = "链接 72 小时内有效"; Log("订阅上传成功(litterbox): " + u.Trim()); return u.Trim(); }
                Log("litterbox 上传失败: " + (u == null ? "无返回" : Snip(u)));
            }
            catch (Exception ex) { Log("litterbox 异常: " + ex.Message); }

            note = "上传失败，请检查网络后点「重新生成」";
            return "";
        }

        static bool OkUrl(string s)
        {
            return s != null && s.Trim().StartsWith("http", StringComparison.OrdinalIgnoreCase) && s.Trim().Length > 12;
        }

        /// <summary>是不是本机局域网地址：这种订阅链接只在程序运行期间、且手机与电脑同网段时有效</summary>
        public static bool IsLanUrl(string url)
        {
            try
            {
                Uri u;
                if (url == null || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out u)) return false;
                string h = u.Host;
                if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
                System.Net.IPAddress ip;
                if (!System.Net.IPAddress.TryParse(h, out ip)) return false;
                byte[] b = ip.GetAddressBytes();
                if (b.Length != 4) return false;
                if (b[0] == 127) return true;
                if (b[0] == 10) return true;
                if (b[0] == 192 && b[1] == 168) return true;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                return false;
            }
            catch { return false; }
        }

        static string Snip(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ");
            return s.Length > 120 ? s.Substring(0, 120) : s;
        }

        static string PostFile(string url, string path, bool asMultipart)
        {
            byte[] data = File.ReadAllBytes(path);
            string boundary = "----np" + DateTime.Now.Ticks.ToString("x");
            byte[] body;
            if (asMultipart)
            {
                System.IO.MemoryStream ms = new System.IO.MemoryStream();
                Action<string> w = delegate(string s)
                {
                    byte[] b = Encoding.UTF8.GetBytes(s);
                    ms.Write(b, 0, b.Length);
                };
                w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"reqtype\"\r\n\r\nfileupload\r\n");
                w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"time\"\r\n\r\n72h\r\n");
                w("--" + boundary + "\r\nContent-Disposition: form-data; name=\"fileToUpload\"; filename=\"np.yaml\"\r\nContent-Type: text/yaml\r\n\r\n");
                ms.Write(data, 0, data.Length);
                w("\r\n--" + boundary + "--\r\n");
                body = ms.ToArray();
            }
            else
            {
                body = data;
            }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Proxy = null;
            req.Timeout = 40000;
            req.ReadWriteTimeout = 40000;
            req.UserAgent = "AirPort/1.22";
            if (asMultipart) req.ContentType = "multipart/form-data; boundary=" + boundary;
            else req.ContentType = "text/plain";
            req.ContentLength = body.Length;
            using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        // 通用的单文件 multipart POST（等价于 curl -F "field=@file"），envs.sh / 0x0 这类服务要这个格式
        static string PostFileForm(string url, string path, string field, string fileName)
        {
            byte[] data = File.ReadAllBytes(path);
            string boundary = "----np" + DateTime.Now.Ticks.ToString("x");
            System.IO.MemoryStream ms = new System.IO.MemoryStream();
            Action<string> w = delegate(string s)
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                ms.Write(b, 0, b.Length);
            };
            w("--" + boundary + "\r\n");
            w("Content-Disposition: form-data; name=\"" + field + "\"; filename=\"" + fileName + "\"\r\n");
            w("Content-Type: text/yaml\r\n\r\n");
            ms.Write(data, 0, data.Length);
            w("\r\n--" + boundary + "--\r\n");
            byte[] body = ms.ToArray();

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.Proxy = null;
            req.Timeout = 40000;
            req.ReadWriteTimeout = 40000;
            req.UserAgent = "curl/8.4.0";
            req.ContentType = "multipart/form-data; boundary=" + boundary;
            req.ContentLength = body.Length;
            using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static void Log(string msg)
        {
            // 精简模式把逐节点明细（缩进两格的行、候选探测行）挡掉，日志只留关键节点，
            // 几百个节点的抓取过程从几千行降到几十行，排查时不用翻半天。
            if (LogLevel <= 1)
            {
                bool detail = msg != null && (msg.StartsWith("  ") || msg.StartsWith("   "));
                bool key = msg != null && (msg.IndexOf("失败") >= 0 || msg.IndexOf("异常") >= 0 || msg.IndexOf("错误") >= 0
                          || msg.IndexOf("已切换") >= 0 || msg.IndexOf("已剔除") >= 0 || msg.IndexOf("========") >= 0);
                if (detail && !key) return;
            }
            string line = (LogLevel >= 3 ? DateTime.Now.ToString("HH:mm:ss.fff") : DateTime.Now.ToString("HH:mm:ss")) + "  " + msg;
            lock (LogLock)
            {
                try
                {
                    if (logWriter == null)
                    {
                        try { logBytes = File.Exists(LogPath) ? new FileInfo(LogPath).Length : 0; } catch { logBytes = 0; }
                        logWriter = new StreamWriter(new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));
                        logLastFlushTick = Environment.TickCount;
                    }
                    logWriter.WriteLine(line);
                    logBytes += line.Length + 1;
                    // 攒够 16 行、或距上次刷盘超过 0.4 秒就落盘：进程被强制结束时最多丢最近 0.4 秒的日志
                    int nowTick = Environment.TickCount;
                    if (++logPendingLines >= 16 || nowTick - logLastFlushTick > 400)
                    {
                        logWriter.Flush();
                        logPendingLines = 0;
                        logLastFlushTick = nowTick;
                    }
                    if (logBytes > LogMaxBytes) RotateLogLocked();
                }
                catch
                {
                    // 文件写不了（被占用、盘满）不能影响主流程：关掉句柄，下次重新打开
                    try { if (logWriter != null) logWriter.Dispose(); } catch { }
                    logWriter = null;
                    logPendingLines = 0;
                }
            }
            if (OnLog != null) { try { OnLog(line); } catch { } }
        }

        /// <summary>把攒着还没落盘的日志刷进去（退出前、读取日志前调）。</summary>
        public static void LogFlush()
        {
            lock (LogLock)
            {
                try
                {
                    if (logWriter != null) { logWriter.Flush(); logPendingLines = 0; }
                }
                catch { }
            }
        }

        static void RotateLogLocked()
        {
            try
            {
                if (logWriter != null) { logWriter.Flush(); logWriter.Dispose(); }
            }
            catch { }
            logWriter = null;
            logPendingLines = 0;
            try
            {
                // 滚动文件名带时间戳，配合「日志保留天数」按天清理；原来固定 app.1.log 只能留一份
                string old = Path.Combine(DataDir, "app-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                if (File.Exists(LogPath))
                {
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(LogPath, old);
                }
                CleanOldLogs();
            }
            catch { }
            logBytes = 0;
        }

        /// <summary>按「日志保留天数」清掉过期的滚动日志，避免数据目录越来越大。</summary>
        public static void CleanOldLogs()
        {
            try
            {
                if (!Directory.Exists(DataDir)) return;
                int days = LogDays < 1 ? 7 : LogDays;
                DateTime limit = DateTime.Now.AddDays(-days);
                foreach (string f in Directory.GetFiles(DataDir, "app-*.log"))
                {
                    try
                    {
                        if (File.GetLastWriteTime(f) < limit) File.Delete(f);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // ---------------- 内核 ----------------
        // 内核（mihomo）编译在 exe 内部，运行时解压到数据目录的 core 子目录，
        // 不再依赖本机是否安装过 Clash Verge。
        public static string BundledKernelPath
        {
            get { return Path.Combine(DataDir, "core", "mihomo.exe"); }
        }

        static string ExtractBundledKernel()
        {
            string exe = BundledKernelPath;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string res = null;
                foreach (string n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith("mihomo.exe.gz", StringComparison.OrdinalIgnoreCase)) { res = n; break; }
                }
                // 增量包（发布时不含内核）：直接用数据目录里已经解压好的内核
                if (res == null) return File.Exists(exe) ? exe : null;

                using (Stream st = asm.GetManifestResourceStream(res))
                {
                    if (st == null) return File.Exists(exe) ? exe : null;

                    // 内核换代时要重写：只有资源和上次解压的是同一份才跳过，避免换了新内核还跑老版本
                    string dir0 = Path.GetDirectoryName(exe);
                    Directory.CreateDirectory(dir0);
                    string stamp = Path.Combine(dir0, "kernel.gzhash");
                    string gzHash = "";
                    using (SHA256 sha = SHA256.Create())
                        gzHash = BitConverter.ToString(sha.ComputeHash(st)).Replace("-", "").ToLowerInvariant();
                    if (gzHash.Length > 0 && File.Exists(stamp) && File.Exists(exe) && new FileInfo(exe).Length > 10 * 1024 * 1024)
                    {
                        try { if (File.ReadAllText(stamp).Trim() == gzHash) return exe; } catch { }
                    }

                    st.Position = 0;
                    string dir = dir0;
                    string tmp = exe + ".tmp";
                    using (GZipStream gz = new GZipStream(st, CompressionMode.Decompress))
                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                    {
                        gz.CopyTo(fs);
                    }
                    if (File.Exists(exe)) File.Delete(exe);
                    File.Move(tmp, exe);
                    try { File.WriteAllText(stamp, gzHash); } catch { }
                    try { File.Delete(Path.Combine(dir, "mihomo.sha256")); } catch { }   // 内核换了，摘要缓存作废
                    Log("内置内核已释放：" + exe);
                }
                return File.Exists(exe) ? exe : null;
            }
            catch (Exception ex)
            {
                Log("释放内置内核失败：" + ex.Message);
                return File.Exists(exe) ? exe : null;
            }
        }

        /// <summary>本机内核文件的 SHA256（首次算完缓存成 mihomo.sha256，之后直接读）。</summary>
        public static string KernelHash()
        {
            try
            {
                string exe = BundledKernelPath;
                if (!File.Exists(exe) || new FileInfo(exe).Length < 1024 * 1024) return "";
                string stamp = Path.Combine(Path.GetDirectoryName(exe), "mihomo.sha256");
                if (File.Exists(stamp))
                {
                    try
                    {
                        string s = File.ReadAllText(stamp).Trim();
                        if (s.Length == 64) return s.ToLowerInvariant();
                    }
                    catch { }
                }
                string h;
                using (SHA256 sha = SHA256.Create())
                using (FileStream fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    h = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                try { File.WriteAllText(stamp, h); } catch { }
                return h;
            }
            catch { return ""; }
        }

        public static string FindKernel()
        {
            // 优先用自家内置的内核
            string bundled = ExtractBundledKernel();
            if (bundled != null) return bundled;

            string[] cand = new string[] {
                Path.Combine(AppDir, "kernel", "mihomo.exe"),
                Path.Combine(AppDir, "kernel", "verge-mihomo.exe"),
                Path.Combine(AppDir, "verge-mihomo.exe"),
                @"C:\Program Files\Clash Verge\verge-mihomo.exe",
                @"C:\Program Files\Clash Verge\mihomo.exe"
            };
            foreach (string c in cand) if (File.Exists(c)) return c;
            return null;
        }

        public static void EnsureGeo()
        {
            string verge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                        "io.github.clash-verge-rev.clash-verge-rev");
            string[] files = new string[] { "Country.mmdb", "geosite.dat", "geoip.dat" };
            foreach (string f in files)
            {
                string dst = Path.Combine(DataDir, f);
                if (File.Exists(dst)) continue;
                string src = Path.Combine(verge, f);
                if (File.Exists(src)) { try { File.Copy(src, dst, true); } catch { } }
            }
        }

        public static bool HasGeo()
        {
            return File.Exists(Path.Combine(DataDir, "geosite.dat")) && File.Exists(Path.Combine(DataDir, "Country.mmdb"));
        }

        /// <summary>缺分流库就在后台补齐（国内 CDN 优先），返回补齐后是否可用。</summary>
        public static bool FetchGeoIfMissing()
        {
            if (HasGeo()) return true;
            Log("缺少分流库，开始后台下载（国内 CDN 优先）");
            try { UpdateGeo(); } catch (Exception ex) { Log("分流库补齐异常: " + ex.Message); }
            bool ok = HasGeo();
            Log("分流库补齐结果: " + (ok ? "已就绪" : "仍缺失，国内直连继续降级"));
            return ok;
        }

        /// <summary>读内核累计流量（字节），用两次差值算实时速度。</summary>
        public static bool TrafficTotals(int ctrlPort, out long down, out long up)
        {
            down = 0; up = 0;
            try
            {
                string r = Rest("http://127.0.0.1:" + ctrlPort + "/connections", "GET", null, "np", 1200);
                if (r == null || r.Length < 10) return false;
                Match md = Regex.Match(r, "\"downloadTotal\"\\s*:\\s*(\\d+)");
                if (!md.Success) return false;
                Match mu = Regex.Match(r, "\"uploadTotal\"\\s*:\\s*(\\d+)");
                down = long.Parse(md.Groups[1].Value);
                up = mu.Success ? long.Parse(mu.Groups[1].Value) : 0;
                return true;
            }
            catch { return false; }
        }

        /// <summary>下载一个二进制文件，按候选地址依次试，成功返回地址，全失败返回 null。</summary>
        static string DownloadFirst(string[] urls, string dst, long minBytes)
        {
            foreach (string u in urls)
            {
                string tmp = dst + ".tmp";
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AirPort/1.22";
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;
                    req.Proxy = null;
                    req.KeepAlive = false;
                    req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream s = resp.GetResponseStream())
                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                        s.CopyTo(fs);
                    long len = new FileInfo(tmp).Length;
                    if (len < minBytes) { try { File.Delete(tmp); } catch { } continue; }
                    if (File.Exists(dst)) File.Delete(dst);
                    File.Move(tmp, dst);
                    Log("分流库已更新: " + Path.GetFileName(dst) + "  " + (len / 1024) + " KB");
                    return u;
                }
                catch (Exception ex)
                {
                    Log("分流库下载失败(" + u + "): " + ex.Message);
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
            return null;
        }

        /// <summary>在线更新分流数据库（IP 库 + 站点库），失败不动旧文件。</summary>
        public static string UpdateGeo()
        {
            string[] mmdb = new string[] {
                "https://cdn.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/country.mmdb",
                "https://fastly.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/country.mmdb",
                "https://gcore.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/country.mmdb",
                "https://gh-proxy.cn/https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/country.mmdb",
                "https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/country.mmdb",
                "https://ghproxy.net/https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/country.mmdb" };
            string[] site = new string[] {
                "https://cdn.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/geosite.dat",
                "https://fastly.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/geosite.dat",
                "https://gcore.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/geosite.dat",
                "https://gh-proxy.cn/https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/geosite.dat",
                "https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/geosite.dat",
                "https://ghproxy.net/https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/geosite.dat" };
            string a = DownloadFirst(mmdb, Path.Combine(DataDir, "Country.mmdb"), 200 * 1024);
            string b = DownloadFirst(site, Path.Combine(DataDir, "geosite.dat"), 200 * 1024);
            if (a == null && b == null) return "分流库更新失败：三个下载地址都不通，继续用旧数据";
            return "分流库已更新 · IP 库" + (a == null ? "沿用旧版" : "已换新") + " · 站点库" + (b == null ? "沿用旧版" : "已换新");
        }

        // ---------------- 抓取 ----------------
        public static readonly string[] Sources = new string[] {
            // —— 与安卓端对齐的分享链接大合集（vmess/vless/ss/trojan 纯链接列表，靠 ParseShareLinks 解析） ——
            // 放在最前面：体检只取前 20 个可用源，这几份是节点量最大、最值得进池的
            "https://raw.githubusercontent.com/barry-far/V2ray-Configs/main/All_Configs_Sub.txt",
            "https://raw.githubusercontent.com/Epodonios/v2ray-configs/main/All_Configs_Sub.txt",
            "https://raw.githubusercontent.com/mahdibland/V2RayAggregator/master/sub/sub_merge.txt",
            "https://raw.githubusercontent.com/ALIILAPRO/v2rayNG-Config/main/sub.txt",
            // —— 内置 16 个公开 Clash 订阅源（均已实测可抓取） ——
            "https://raw.githubusercontent.com/haiwanai/free-nodes/main/sub.yaml",
            "https://raw.githubusercontent.com/awesome-vpn/awesome-vpn/master/clash.yaml",
            "https://raw.githubusercontent.com/free18/v2ray/main/c.yaml",
            "https://raw.githubusercontent.com/snakem982/proxypool/main/source/clash-meta-2.yaml",
            "https://raw.githubusercontent.com/ermaozi/get_subscribe/main/subscribe/clash.yml",
            "https://raw.githubusercontent.com/ripaojiedian/freenode/main/clash",
            "https://raw.githubusercontent.com/anaer/Sub/main/clash.yaml",
            "https://raw.githubusercontent.com/Barabama/FreeNodes/main/nodes/clashmeta.yaml",
            "https://raw.githubusercontent.com/peasoft/NoMoreWalls/master/list.yml",
            "https://raw.githubusercontent.com/mahdibland/V2RayAggregator/master/sub/sub_merge_yaml.yml",
            "https://raw.githubusercontent.com/ermaozi01/free_clash_vpn/main/subscribe/clash.yml",
            "https://raw.githubusercontent.com/mahdibland/ShadowsocksAggregator/master/Eternity.yml",
            "https://raw.githubusercontent.com/ts-sf/fly/main/clash",
            "https://raw.githubusercontent.com/chengaopan/AutoMergePublicNodes/master/list.yml",
            "https://raw.githubusercontent.com/zhangkaiitugithub/passcro/main/speednodes.yaml",
            "https://raw.githubusercontent.com/pojiezhiyuanjun/freev2/master/0528clash.yml",
            "https://raw.githubusercontent.com/free18/v2ray/main/v.txt",
            "https://raw.githubusercontent.com/vveg26/get_proxy/main/dist/clash.config.yaml",
            "https://raw.githubusercontent.com/openrunner/clash-freenode/main/clash.yaml"        };

        // 备用源池：内置源挂了从这里补。启动时会先体检内置源，不够 16 个可用就从这里往下试，
        // 补齐到 16~20 个可用源为止；查出来的结果存在 sources.json，抓取时直接用这批。
        public static readonly string[] ExtraSources = new string[] {
            "https://raw.githubusercontent.com/aiboboxx/clashfree/main/clash.yml",
            "https://raw.githubusercontent.com/aiboboxx/v2rayfree/main/v2",
            "https://raw.githubusercontent.com/learnhard-cn/free_proxy_ss/main/clash/config.yaml",
            "https://raw.githubusercontent.com/w1770946466/Auto_proxy/main/Long_term_subscription_num",
            "https://raw.githubusercontent.com/mfuu/v2ray/master/clash.yaml",
            "https://raw.githubusercontent.com/mfuu/v2ray/master/v2ray",
            "https://raw.githubusercontent.com/Pawdroid/Free-servers/main/sub",
            "https://raw.githubusercontent.com/Flik6/getNode/main/v2ray.txt",
            "https://raw.githubusercontent.com/vpei/Free-Node-Merge/main/o.txt",
            "https://raw.githubusercontent.com/freefq/free/master/v2",
            "https://raw.githubusercontent.com/Leon406/SubCrawler/main/sub/share/all",
            "https://raw.githubusercontent.com/Leon406/SubCrawler/main/sub/share/v2",
            "https://raw.githubusercontent.com/ermaozi01/free_clash_vpn/main/subscribe/v2ray.txt",
            "https://raw.githubusercontent.com/anaer/Sub/main/clash.yaml",
            "https://raw.githubusercontent.com/ts-sf/fly/main/v2",
            "https://raw.githubusercontent.com/zhangkaiitugithub/passcro/main/speednodes.yaml",
            "https://raw.githubusercontent.com/tbbatbb/Proxy/master/dist/v2ray.config.txt",
            "https://raw.githubusercontent.com/peasoft/NoMoreWalls/master/source/yaml/clash.yaml",
            "https://raw.githubusercontent.com/ripaojiedian/freenode/main/sub",
            "https://raw.githubusercontent.com/snakem982/proxypool/main/source/clash-meta.yaml",
            "https://raw.githubusercontent.com/Barabama/FreeNodes/main/nodes/nodefree.yaml",
            "https://raw.githubusercontent.com/chengaopan/AutoMergePublicNodes/master/list.yml" };

        public const int SourcesMin = 16;   // 至少保留这么多个可用源
        public const int SourcesMax = 20;   // 体检时补到这个数就停

        /// <summary>体检后可用的源列表。空表示还没体检过，抓取时退回内置 16 个。</summary>
        public static List<string> ActiveSources = new List<string>();

        // ---------------- 内置免费源：可被云端清单覆盖，界面直接展示 ----------------
        /// <summary>当前生效的内置源（默认取 Sources，拉到云端清单后被覆盖）。</summary>
        public static List<string> BuiltinSources = new List<string>();
        /// <summary>当前生效的备用池（内置源不够数时从这里补）。</summary>
        public static List<string> ExtraPool = new List<string>();

        /// <summary>界面用的逐源状态（体检后填充）。</summary>
        public class SrcState
        {
            public string Url = "";
            public bool Tried = false;   // 本轮是否试过
            public bool Ok = false;      // 是否可用
            public bool Extra = false;   // 是否来自备用池
        }
        public static List<SrcState> SrcStates = new List<SrcState>();
        public static string SrcCheckedAt = "";     // 最近一次体检时间
        public static string SrcCloudAt = "";       // 云端清单更新时间（空=用的内置清单）

        /// <summary>云端源清单地址：改了它两端都能在线更新免费源，不用发新版本。</summary>
        public const string SourcesCloudUrl = "https://wudaokun888-source.github.io/AirPort/sources.json";

        static string CloudSourcesFile() { return Path.Combine(DataDir, "sources-cloud.json"); }

        /// <summary>第一次用的时候把内置清单灌进可编辑的池子。</summary>
        public static void EnsurePools()
        {
            if (BuiltinSources.Count == 0)
                foreach (string u in Sources)
                    if (!string.IsNullOrEmpty(u) && u.Trim().Length > 8 && !BuiltinSources.Contains(u.Trim())) BuiltinSources.Add(u.Trim());
            if (ExtraPool.Count == 0)
                foreach (string u in ExtraSources)
                    if (!string.IsNullOrEmpty(u) && u.Trim().Length > 8 && !ExtraPool.Contains(u.Trim())) ExtraPool.Add(u.Trim());
        }

        /// <summary>读上次拉下来的云端清单（启动时调用，有就用）。</summary>
        public static void LoadCloudSources()
        {
            EnsurePools();
            try
            {
                if (!File.Exists(CloudSourcesFile())) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.DeserializeObject(File.ReadAllText(CloudSourcesFile())) as Dictionary<string, object>;
                if (d == null) return;
                List<string> bi = new List<string>(), ex = new List<string>();
                object v;
                if (d.TryGetValue("builtin", out v) && v is object[])
                    foreach (object o in (object[])v) if (o != null && o.ToString().Trim().Length > 8) bi.Add(o.ToString().Trim());
                if (d.TryGetValue("extra", out v) && v is object[])
                    foreach (object o in (object[])v) if (o != null && o.ToString().Trim().Length > 8) ex.Add(o.ToString().Trim());
                if (bi.Count < 4) return;   // 太少当作坏清单，继续用内置
                BuiltinSources = bi;
                if (ex.Count > 0) ExtraPool = ex;
                if (d.TryGetValue("updated", out v) && v != null) SrcCloudAt = v.ToString();
                Log("云端源清单已载入：内置 " + BuiltinSources.Count + " 个 · 备用 " + ExtraPool.Count + " 个");
            }
            catch (Exception ex2) { Log("读云端源清单失败: " + ex2.Message); }
        }

        /// <summary>从云端拉最新源清单并立即生效。返回给界面看的一句话结果。</summary>
        public static string UpdateCloudSources()
        {
            EnsurePools();
            try
            {
                string txt = HttpGet(SourcesCloudUrl + "?t=" + DateTime.Now.Ticks, 15000);
                if (txt == null || txt.Trim().Length < 20) return "更新失败：云端清单没取到";
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.DeserializeObject(txt) as Dictionary<string, object>;
                if (d == null) return "更新失败：清单格式不对";
                List<string> bi = new List<string>(), ex = new List<string>();
                object v;
                if (d.TryGetValue("builtin", out v) && v is object[])
                    foreach (object o in (object[])v) if (o != null && o.ToString().Trim().Length > 8) bi.Add(o.ToString().Trim());
                if (d.TryGetValue("extra", out v) && v is object[])
                    foreach (object o in (object[])v) if (o != null && o.ToString().Trim().Length > 8) ex.Add(o.ToString().Trim());
                if (bi.Count < 4) return "更新失败：清单里可用源太少";
                BuiltinSources = bi;
                if (ex.Count > 0) ExtraPool = ex;
                object up; SrcCloudAt = (d.TryGetValue("updated", out up) && up != null) ? up.ToString() : DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                File.WriteAllText(CloudSourcesFile(), txt, Encoding.UTF8);
                Log("云端源清单已更新：内置 " + BuiltinSources.Count + " 个 · 备用 " + ExtraPool.Count + " 个 · " + SrcCloudAt);
                return "源已更新：" + BuiltinSources.Count + " 个内置 + " + ExtraPool.Count + " 个备用";
            }
            catch (Exception ex2)
            {
                Log("更新源清单失败: " + ex2.Message);
                return "更新失败：" + ex2.Message;
            }
        }

        /// <summary>界面展示用：源的短名（github 仓库或域名）。</summary>
        public static string ShortSourceName(string url)
        {
            try
            {
                Uri u = new Uri(url);
                string host = u.Host;
                string[] seg = u.AbsolutePath.Trim('/').Split('/');
                if (host.IndexOf("githubusercontent", StringComparison.OrdinalIgnoreCase) >= 0 && seg.Length >= 2)
                    return seg[0] + "/" + seg[1];
                if (host.StartsWith("raw.", StringComparison.OrdinalIgnoreCase) || host.StartsWith("cdn.", StringComparison.OrdinalIgnoreCase))
                    return seg.Length >= 2 ? seg[0] + "/" + seg[1] : host;
                return host;
            }
            catch { return url.Length > 40 ? url.Substring(0, 40) : url; }
        }

        static string SourcesFile() { return Path.Combine(DataDir, "sources.json"); }

        /// <summary>读上次体检出来的可用源（只用来在第一次抓取前兜底，启动时仍会重新体检）。</summary>
        public static void LoadActiveSources()
        {
            try
            {
                if (!File.Exists(SourcesFile())) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> d = ser.DeserializeObject(File.ReadAllText(SourcesFile())) as Dictionary<string, object>;
                if (d == null) return;
                object arr;
                if (!d.TryGetValue("ok", out arr)) return;
                object[] list = arr as object[];
                if (list == null) return;
                List<string> ok = new List<string>();
                foreach (object o in list) if (o != null && o.ToString().Trim().Length > 8) ok.Add(o.ToString().Trim());
                ActiveSources = ok;
            }
            catch { }
        }

        static void SaveActiveSources()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"time\":\"" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\",\"ok\":[");
                for (int i = 0; i < ActiveSources.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append(Quote(ActiveSources[i]));
                }
                sb.Append("]}");
                File.WriteAllText(SourcesFile(), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) { Log("保存源列表失败: " + ex.Message); }
        }

        static string Quote(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') { }
                else sb.Append(c);
            }
            return sb.Append("\"").ToString();
        }

        /// <summary>
        /// 启动体检：并行试每个源，把能拿到内容的留下来；内置源不够 16 个就从备用池补，
        /// 凑到 20 个就停（池子试完还不够 16 个也认了，日志里写明）。
        /// 返回 "可用 N 个（内置 a + 补充 b）" 这样的说明，写给日志和界面。
        /// </summary>
        public static string CheckSources(Action<int, int> progress)
        {
            EnsurePools();
            List<string> candidates = new List<string>();
            foreach (string u in BuiltinSources) if (u != null && u.Trim().Length > 8 && !candidates.Contains(u.Trim())) candidates.Add(u.Trim());
            List<string> extraPool = new List<string>();
            foreach (string u in ExtraPool) if (u != null && u.Trim().Length > 8 && !candidates.Contains(u.Trim())) extraPool.Add(u.Trim());

            // 界面用：整池逐源状态，试过之后回填是否可用
            SrcStates = new List<SrcState>();
            foreach (string u in candidates) SrcStates.Add(new SrcState { Url = u, Extra = false });
            foreach (string u in extraPool) SrcStates.Add(new SrcState { Url = u, Extra = true });
            SrcCheckedAt = "";

            List<string> okList = new List<string>();
            int okBuiltin = 0;
            object gate = new object();
            int cursor = -1;
            int total = candidates.Count + extraPool.Count;
            int done = 0;

            Action probe = delegate
            {
                while (true)
                {
                    int idx;
                    lock (gate)
                    {
                        if (okList.Count >= SourcesMax) return;          // 够 20 个，剩下的不必再试
                        idx = ++cursor;
                        if (idx >= total) return;
                    }
                    string url = idx < candidates.Count ? candidates[idx] : extraPool[idx - candidates.Count];
                    bool ok = false;
                    try
                    {
                        string txt = FetchSource(url);
                        ok = txt != null && txt.Length > 512;
                    }
                    catch { }
                    lock (gate)
                    {
                        done++;
                        if (idx < SrcStates.Count) { SrcStates[idx].Tried = true; SrcStates[idx].Ok = ok; }
                        if (progress != null) { try { progress(done, total); } catch { } }
                        if (!ok) continue;
                        if (okList.Contains(url)) continue;
                        okList.Add(url);
                        if (idx < candidates.Count) okBuiltin++;
                    }
                    if (ok) Log("  源可用 " + Short(url));
                }
            };

            List<Thread> ths = new List<Thread>();
            for (int i = 0; i < 8; i++)
            {
                Thread t = new Thread(new ThreadStart(probe));
                t.IsBackground = true;
                t.Start();
                ths.Add(t);
            }
            foreach (Thread t in ths) t.Join(120000);

            if (okList.Count > 0)
            {
                ActiveSources = okList;
                SaveActiveSources();
            }
            int extra = okList.Count - okBuiltin;
            SrcCheckedAt = DateTime.Now.ToString("MM-dd HH:mm");
            string note = "可用 " + okList.Count + " 个（内置 " + okBuiltin + " + 补充 " + extra + "）";
            if (okList.Count < SourcesMin) note += " · 不足 " + SourcesMin + " 个，已把备用池试完";
            return note;
        }

        /// <summary>抓取用的源列表：体检结果优先，没有结果就退回内置 16 个。</summary>
        public static List<string> FetchSources()
        {
            EnsurePools();
            List<string> r = new List<string>();
            IEnumerable<string> src = (ActiveSources != null && ActiveSources.Count >= SourcesMin) ? (IEnumerable<string>)ActiveSources : BuiltinSources;
            foreach (string u in src) if (u != null && u.Trim().Length > 8 && !r.Contains(u.Trim())) r.Add(u.Trim());
            return r;
        }

        public static string HttpGet(string url, int timeoutMs)
        {
            return HttpGet(url, timeoutMs, null);
        }

        /// <summary>
        /// [publish] 非空时在建好请求、还没发出去之前交出去，调用方留着可以在别人先成功时 Abort 掉它。
        /// </summary>
        static string HttpGet(string url, int timeoutMs, Action<HttpWebRequest> publish)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AirPort/1.22";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            req.KeepAlive = false;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (publish != null) publish(req);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        static string MirrorOf(string url, int which)
        {
            Match m = Regex.Match(url, @"^https://raw\.githubusercontent\.com/([^/]+)/([^/]+)/([^/]+)/(.+)$");
            if (!m.Success) return null;
            string o = m.Groups[1].Value, r = m.Groups[2].Value, b = m.Groups[3].Value, p = m.Groups[4].Value;
            if (which == 0) return "https://ghproxy.net/" + url;
            if (which == 1) return "https://gh-proxy.com/" + url;
            if (which == 2) return "https://cdn.jsdelivr.net/gh/" + o + "/" + r + "@" + b + "/" + p;
            return null;
        }

        public static string FetchSource(string url)
        {
            // 镜像与原址同时竞速：谁先返回有效内容用谁，不再串行等超时。
            // 原来靠每 100 毫秒轮询一次判断谁先回来，抢到之后另外两路还挂着跑满 8 秒；
            // 改成事件通知 + 主动 Abort：16 个源并行抓取整体从 7 秒降到 1 秒左右，也不留下一堆空转线程。
            string[] tries = new string[] { MirrorOf(url, 0), MirrorOf(url, 1), MirrorOf(url, 2), url };
            List<string> cand = new List<string>();
            foreach (string u in tries) if (!string.IsNullOrEmpty(u)) cand.Add(u);
            if (cand.Count == 0) return null;

            object gate = new object();
            string winner = null;
            int pending = cand.Count;
            List<HttpWebRequest> inflight = new List<HttpWebRequest>();
            ManualResetEvent settled = new ManualResetEvent(false);
            foreach (string u in cand)
            {
                string uu = u;
                Thread t = new Thread(delegate()
                {
                    try
                    {
                        string txt = HttpGet(uu, 8000, delegate(HttpWebRequest r)
                        {
                            lock (gate) { if (winner == null) inflight.Add(r); else { try { r.Abort(); } catch { } } }
                        });
                        if (txt != null && txt.Length > 200)
                        {
                            bool first = false;
                            lock (gate) { if (winner == null) { winner = txt; first = true; } }
                            if (first)
                            {
                                AbortAll(gate, inflight);
                                settled.Set();      // 有人抢到了就不用等剩下两路
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        bool last;
                        lock (gate) { pending--; last = pending <= 0; }
                        if (last) settled.Set();
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            settled.WaitOne(9000, false);
            string got;
            lock (gate) { got = winner; }
            // 还没回来的那几路不用等了：掐掉，线程自己会退
            AbortAll(gate, inflight);
            if (got == null) Log("  源全失败 " + Short(url));
            return got;
        }

        static void AbortAll(object gate, List<HttpWebRequest> inflight)
        {
            HttpWebRequest[] snapshot;
            lock (gate) { snapshot = inflight.ToArray(); }
            foreach (HttpWebRequest r in snapshot)
            {
                if (r == null) continue;
                try { r.Abort(); } catch { }
            }
        }

        public static string Short(string url)
        {
            if (url == null) return "";
            if (url.Length <= 60) return url;
            return url.Substring(0, 57) + "...";
        }

        // 从 Clash 配置里抽出 proxies 段
        public static List<string> ExtractBlocks(string text)
        {
            List<string> res = new List<string>();
            if (string.IsNullOrEmpty(text)) return res;
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int start = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (Regex.IsMatch(lines[i], @"^proxies:\s*$")) { start = i + 1; break; }
            }
            if (start < 0) return res;

            List<string> block = new List<string>();
            for (int i = start; i < lines.Length; i++)
            {
                string ln = lines[i];
                if (Regex.IsMatch(ln, @"^[A-Za-z][\w-]*:")) break;   // 段结束
                if (Regex.IsMatch(ln, @"^\s{0,3}-\s"))              // 新节点
                {
                    if (block.Count > 0) res.Add(Normalize(block));
                    block = new List<string>();
                    block.Add(ln);
                    continue;
                }
                if (block.Count > 0) block.Add(ln);
            }
            if (block.Count > 0) res.Add(Normalize(block));
            return res;
        }

        // 把跨行的 {a: 1 \n b: 2} 收拢成一行；把 - {..} 展开成块
        static string Normalize(List<string> lines)
        {
            List<string> outp = new List<string>();
            int i = 0;
            while (i < lines.Count)
            {
                string ln = lines[i];
                Match mi = Regex.Match(ln, @"^(\s*)-\s*\{(.*)$");
                if (mi.Success)
                {
                    string ind = mi.Groups[1].Value;
                    string body = mi.Groups[2].Value;
                    while (body.IndexOf('}') < 0 && i + 1 < lines.Count) { i++; body += " " + lines[i].Trim(); }
                    int cut = body.LastIndexOf('}');
                    if (cut >= 0) body = body.Substring(0, cut);
                    string[] parts = SplitTop(body, ',');
                    bool first = true;
                    foreach (string p in parts)
                    {
                        string[] kv = SplitKey(p);
                        if (kv == null) continue;
                        outp.Add((first ? ind + "- " : ind + "  ") + kv[0] + ": " + kv[1]);
                        first = false;
                    }
                    i++;
                    continue;
                }
                Match mk = Regex.Match(ln, @"^(\s*)([A-Za-z0-9_-]+):\s*\{(.*)$");
                if (mk.Success && mk.Groups[3].Value.IndexOf('}') < 0)
                {
                    string ind = mk.Groups[1].Value, key = mk.Groups[2].Value;
                    string body = mk.Groups[3].Value;
                    while (body.IndexOf('}') < 0 && i + 1 < lines.Count) { i++; body += " " + lines[i].Trim(); }
                    int cut = body.LastIndexOf('}');
                    if (cut >= 0) body = body.Substring(0, cut);
                    outp.Add(ind + key + ": {" + body.Trim() + "}");
                    i++;
                    continue;
                }
                outp.Add(ln);
                i++;
            }
            return string.Join("\n", outp.ToArray()).TrimEnd();
        }

        static string[] SplitTop(string s, char sep)
        {
            List<string> r = new List<string>();
            bool q = false; int depth = 0; StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"') q = !q;
                if (!q)
                {
                    if (c == '{' || c == '[') depth++;
                    if (c == '}' || c == ']') depth--;
                    if (c == sep && depth == 0) { r.Add(sb.ToString()); sb.Length = 0; continue; }
                }
                sb.Append(c);
            }
            if (sb.Length > 0) r.Add(sb.ToString());
            return r.ToArray();
        }

        static string[] SplitKey(string kv)
        {
            bool q = false;
            for (int i = 0; i < kv.Length; i++)
            {
                char c = kv[i];
                if (c == '"') q = !q;
                if (c == ':' && !q)
                {
                    string k = kv.Substring(0, i).Trim();
                    string v = kv.Substring(i + 1).Trim();
                    if (k.Length == 0) return null;
                    return new string[] { k, v };
                }
            }
            return null;
        }

        // 统一缩进：列表项固定在行首 "- "，其下字段缩进 2 空格
        // 强制把块的首行 name 改成指定名字，保证 proxies 里的名字和 proxy-groups 引用完全一致
        public static string ForceName(string block, string name)
        {
            string safe = (name == null ? "" : name).Replace("\\", "").Replace("\"", "").Trim();
            if (safe.Length == 0) safe = "node";
            string[] lines = block.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].TrimStart();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                string body = t.StartsWith("-") ? t.Substring(1).Trim() : t;
                int dash = lines[i].IndexOf('-');
                string prefix;
                if (dash >= 0 && dash <= 2) prefix = new string(' ', dash) + "- ";
                else if (dash < 0) prefix = "  ";
                else continue;
                if (body.StartsWith("name:"))
                {
                    lines[i] = prefix + "name: \"" + safe + "\"";
                    // 丢掉块内重复的 name 行，避免 YAML 出现重复键
                    List<string> keep = new List<string>();
                    for (int j = 0; j < lines.Length; j++)
                    {
                        if (j != i)
                        {
                            string t2 = lines[j].TrimStart();
                            string b2 = t2.StartsWith("-") ? t2.Substring(1).Trim() : t2;
                            int ind2 = lines[j].Length - t2.Length;
                            if (b2.StartsWith("name:") && ind2 <= 2) continue;
                        }
                        keep.Add(lines[j]);
                    }
                    return string.Join("\n", keep.ToArray());
                }
                break; // 首行不是 name，走下面的插入逻辑
            }
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].TrimStart();
                if (t.Length == 0) continue;
                int dash = lines[i].IndexOf('-');
                string ind = dash >= 0 && dash <= 2 ? new string(' ', dash) : "";
                string body = t.StartsWith("-") ? t.Substring(1).Trim() : t;
                lines[i] = ind + "- name: \"" + safe + "\"\n" + ind + "  " + body;
                return string.Join("\n", lines);
            }
            return "- name: \"" + safe + "\"";
        }

        public static string BlockForYaml(string block)
        {
            Match m = Regex.Match(block, @"^([ \t]*)-");
            if (!m.Success)
            {
                // 没有列表前缀的块，补成单条列表项，避免粘到上一个节点上
                string[] raw = block.Replace("\r\n", "\n").Split('\n');
                StringBuilder sb2 = new StringBuilder();
                for (int i = 0; i < raw.Length; i++)
                {
                    string l = raw[i].TrimEnd();
                    if (l.Trim().Length == 0) continue;
                    if (sb2.Length == 0) sb2.Append("- ").Append(l.TrimStart());
                    else sb2.Append("\n").Append("  ").Append(l.TrimStart());
                }
                return sb2.ToString();
            }
            string ind = m.Groups[1].Value;
            string[] lines = block.Replace("\r\n", "\n").Split('\n');
            StringBuilder sb = new StringBuilder();
            sb.Append(lines[0].Substring(ind.Length));
            for (int i = 1; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.Trim().Length == 0) continue;
                if (l.StartsWith(ind) && l.Length > ind.Length)
                {
                    l = l.Substring(ind.Length);
                    if (!l.StartsWith(" ")) l = "  " + l;
                }
                else if (!l.StartsWith(" "))
                {
                    l = "  " + l;
                }
                sb.Append("\n").Append(l);
            }
            return sb.ToString();
        }

        public static string Field(string block, string key)
        {
            Match m = Regex.Match(block, @"(?m)^\s*" + Regex.Escape(key) + @"\s*:\s*(.+?)\s*$");
            if (!m.Success) return null;
            return m.Groups[1].Value.Trim().Trim('"').Trim('\'');
        }

        public static string NodeName(string block)
        {
            Match m = Regex.Match(block, @"(?m)^\s*-\s*name\s*:\s*""?([^""\r\n]+)""?");
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        public static string RetagBlock(string block, string newName)
        {
            string safe = newName.Replace("\\", "").Replace("\"", "");
            string[] lines = block.Replace("\r", "").Split('\n');
            StringBuilder sb = new StringBuilder();
            bool renamed = false;
            int nameIndent = -1;
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd();
                Match mk = Regex.Match(line, @"^(\s*)(-\s*)?name\s*:");
                if (mk.Success && !renamed)
                {
                    nameIndent = mk.Groups[1].Value.Length + mk.Groups[2].Value.Length;
                    sb.AppendLine(mk.Groups[1].Value + (mk.Groups[2].Success ? mk.Groups[2].Value : "") + "name: \"" + safe + "\"");
                    renamed = true;
                    continue;
                }
                if (mk.Success && (mk.Groups[1].Value.Length + mk.Groups[2].Value.Length) == nameIndent) continue;
                sb.AppendLine(line);
            }
            return sb.ToString().TrimEnd();
        }

        // 结构体检：不启动内核，检查必备字段与重复键（重复 name 会让整份 YAML 非法）
        static bool StructuralOk(string block)
        {
            string[] lines = block.Replace("\r", "").Split('\n');
            List<int> inds = new List<int>();
            List<string> keys = new List<string>();
            foreach (string raw in lines)
            {
                Match m = Regex.Match(raw, @"^(\s*)(-\s*)?([A-Za-z][A-Za-z0-9_\-]*)\s*:");
                if (!m.Success) continue;
                int ind = m.Groups[1].Value.Length + m.Groups[2].Value.Length;
                inds.Add(ind);
                keys.Add(m.Groups[3].Value);
            }
            if (inds.Count == 0) return false;
            int minInd = inds[0];
            foreach (int i in inds) if (i < minInd) minInd = i;
            HashSet<string> seen = new HashSet<string>();
            for (int i = 0; i < inds.Count; i++)
            {
                if (inds[i] != minInd) continue;
                if (!seen.Add(keys[i])) return false;
            }
            return seen.Contains("type") && seen.Contains("server") && seen.Contains("port") && seen.Contains("name");
        }


        // ---- 分享链接解析（vmess / vless / trojan / ss）----
        // 公开源里有一半左右是「链接列表」或 base64 订阅，只认 Clash YAML 会把这几份源整份丢掉，
        // 候选池因此少一大半（实测：20 个源只能解析出 1.1 万条，其中大量源一条都没进）。
        // 这里把链接转成 Clash 节点块，和 YAML 源一起参与握手与测速。
        static string YamlQ(string v)
        {
            if (v == null) v = "";
            return "\"" + v.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        static string B64Text(string s)
        {
            try
            {
                string t = (s == null ? "" : s).Replace("\r", "").Replace("\n", "").Replace(" ", "").Trim();
                if (t.Length < 8) return null;
                int pad = t.Length % 4;
                if (pad == 2) t += "==";
                else if (pad == 3) t += "=";
                else if (pad == 1) return null;
                byte[] b = Convert.FromBase64String(t);
                if (b == null || b.Length == 0) return null;
                return Encoding.UTF8.GetString(b);
            }
            catch { return null; }
        }

        // 整份订阅是 base64 时先解开（解出来要么是链接列表，要么是 YAML）
        public static string UnwrapB64(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (text.Contains("proxies:") || text.Contains("://")) return text;
            string d = B64Text(text);
            if (d == null) return text;
            if (d.Contains("://") || d.Contains("proxies:")) return d;
            return text;
        }

        static bool LinkSplitHostPort(string hp, out string host, out string port)
        {
            host = null; port = null;
            int i = hp.LastIndexOf(':');
            if (i < 0) return false;
            host = hp.Substring(0, i).Trim();
            port = hp.Substring(i + 1).Trim();
            if (host.StartsWith("[") && host.EndsWith("]")) host = host.Substring(1, host.Length - 2);
            if (host.Length == 0 || port.Length == 0) return false;
            int p;
            return int.TryParse(port, out p) && p > 0 && p < 65536;
        }

        static string FragName(string s, string fallback)
        {
            int i = s.IndexOf('#');
            if (i < 0) return fallback;
            try { return Uri.UnescapeDataString(s.Substring(i + 1)); } catch { return fallback; }
        }

        static Dictionary<string, string> UrlQuery(string s)
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            int q = s.IndexOf('?');
            if (q < 0) return m;
            string rest = s.Substring(q + 1);
            int h = rest.IndexOf('#');
            if (h >= 0) rest = rest.Substring(0, h);
            foreach (string kv in rest.Split('&'))
            {
                int e = kv.IndexOf('=');
                if (e <= 0) continue;
                try { m[kv.Substring(0, e)] = Uri.UnescapeDataString(kv.Substring(e + 1)); } catch { }
            }
            return m;
        }

        static string Q(Dictionary<string, string> d, string k)
        {
            string v;
            return d.TryGetValue(k, out v) ? v : null;
        }

        static string WsOpts(string path, string host)
        {
            if (string.IsNullOrEmpty(path)) path = "/";
            StringBuilder sb = new StringBuilder();
            sb.Append("  ws-opts:\n    path: ").Append(YamlQ(path)).Append("\n");
            if (!string.IsNullOrEmpty(host))
            {
                string h = host.Split(',')[0].Replace("\"", "").Replace(" ", "").Trim();
                if (h.Length > 0) sb.Append("    headers:\n      Host: ").Append(YamlQ(h)).Append("\n");
            }
            return sb.ToString();
        }

        static Node LinkNode(string type, string server, int port, string name, string block)
        {
            Node n = new Node();
            n.Type = type; n.Server = server; n.Port = port;
            n.Name = (name == null ? "" : name).Trim();
            if (n.Name.Length == 0) n.Name = type + "-" + server;
            n.Block = block.Trim();
            return n;
        }

        static Node LinkVmess(string b64)
        {
            string dec = B64Text(b64);
            if (dec == null) return null;
            Dictionary<string, object> o;
            try { o = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(dec); }
            catch { return null; }
            if (o == null) return null;
            Func<string, string> g = delegate(string k)
            {
                object v;
                if (!o.TryGetValue(k, out v) || v == null) return null;
                return Convert.ToString(v);
            };
            string add = g("add");
            string portS = g("port");
            int port;
            if (string.IsNullOrEmpty(add) || !int.TryParse(portS, out port) || port <= 0 || port > 65535) return null;
            string ps = g("ps");
            if (string.IsNullOrEmpty(ps)) ps = add;
            string net = g("net");
            if (string.IsNullOrEmpty(net)) net = "tcp";
            string host = g("host");
            string path = g("path");
            string scy = g("scy");
            if (string.IsNullOrEmpty(scy)) scy = "auto";
            StringBuilder sb = new StringBuilder();
            sb.Append("- name: ").Append(YamlQ(ps)).Append("\n");
            sb.Append("  type: vmess\n");
            sb.Append("  server: ").Append(add).Append("\n");
            sb.Append("  port: ").Append(port).Append("\n");
            sb.Append("  uuid: ").Append(YamlQ(g("id"))).Append("\n");
            sb.Append("  alterId: ").Append(string.IsNullOrEmpty(g("aid")) ? "0" : g("aid")).Append("\n");
            sb.Append("  cipher: ").Append(YamlQ(scy)).Append("\n");
            sb.Append("  network: ").Append(net).Append("\n");
            if (g("tls") == "tls") sb.Append("  tls: true\n");
            if (!string.IsNullOrEmpty(host)) sb.Append("  servername: ").Append(YamlQ(host)).Append("\n");
            if (net == "ws") sb.Append(WsOpts(path, host));
            else if (net == "grpc") sb.Append("  grpc-opts:\n    grpc-service-name: ").Append(YamlQ(path)).Append("\n");
            return LinkNode("vmess", add, port, ps, sb.ToString());
        }

        static Node LinkVless(string s)
        {
            string body = s.Substring(8);
            int at = body.IndexOf('@');
            if (at < 0) return null;
            string uuid = body.Substring(0, at);
            string hostPart = body.Substring(at + 1);
            int qi = hostPart.IndexOf('?');
            int hi = hostPart.IndexOf('#');
            string hp = hostPart;
            if (qi >= 0) hp = hostPart.Substring(0, qi);
            else if (hi >= 0) hp = hostPart.Substring(0, hi);
            string host, portS;
            if (!LinkSplitHostPort(hp, out host, out portS)) return null;
            int port = int.Parse(portS);
            Dictionary<string, string> p = UrlQuery(s);
            string name = FragName(s, host);
            string net = Q(p, "type");
            if (string.IsNullOrEmpty(net)) net = "tcp";
            string security = Q(p, "security");
            if (string.IsNullOrEmpty(security)) security = "none";
            StringBuilder sb = new StringBuilder();
            sb.Append("- name: ").Append(YamlQ(name)).Append("\n");
            sb.Append("  type: vless\n");
            sb.Append("  server: ").Append(host).Append("\n");
            sb.Append("  port: ").Append(port).Append("\n");
            sb.Append("  uuid: ").Append(YamlQ(uuid)).Append("\n");
            if (security == "tls" || security == "reality")
            {
                sb.Append("  tls: true\n");
                if (!string.IsNullOrEmpty(Q(p, "sni"))) sb.Append("  servername: ").Append(YamlQ(Q(p, "sni"))).Append("\n");
                if (security == "reality")
                {
                    sb.Append("  reality-opts:\n");
                    if (!string.IsNullOrEmpty(Q(p, "pbk"))) sb.Append("    public-key: ").Append(YamlQ(Q(p, "pbk"))).Append("\n");
                    if (!string.IsNullOrEmpty(Q(p, "sid"))) sb.Append("    short-id: ").Append(YamlQ(Q(p, "sid"))).Append("\n");
                }
            }
            sb.Append("  network: ").Append(net).Append("\n");
            if (net == "ws") sb.Append(WsOpts(Q(p, "path"), Q(p, "host")));
            else if (net == "grpc") sb.Append("  grpc-opts:\n    grpc-service-name: ").Append(YamlQ(Q(p, "serviceName"))).Append("\n");
            return LinkNode("vless", host, port, name, sb.ToString());
        }

        static Node LinkTrojan(string s)
        {
            string body = s.Substring(9);
            int at = body.IndexOf('@');
            if (at < 0) return null;
            string pass = body.Substring(0, at);
            string hostPart = body.Substring(at + 1);
            int qi = hostPart.IndexOf('?');
            int hi = hostPart.IndexOf('#');
            string hp = hostPart;
            if (qi >= 0) hp = hostPart.Substring(0, qi);
            else if (hi >= 0) hp = hostPart.Substring(0, hi);
            string host, portS;
            if (!LinkSplitHostPort(hp, out host, out portS)) return null;
            int port = int.Parse(portS);
            Dictionary<string, string> p = UrlQuery(s);
            string name = FragName(s, host);
            StringBuilder sb = new StringBuilder();
            sb.Append("- name: ").Append(YamlQ(name)).Append("\n");
            sb.Append("  type: trojan\n");
            sb.Append("  server: ").Append(host).Append("\n");
            sb.Append("  port: ").Append(port).Append("\n");
            sb.Append("  password: ").Append(YamlQ(pass)).Append("\n");
            if (!string.IsNullOrEmpty(Q(p, "sni"))) sb.Append("  sni: ").Append(YamlQ(Q(p, "sni"))).Append("\n");
            if (p.ContainsKey("allowInsecure")) sb.Append("  skip-cert-verify: true\n");
            if (Q(p, "type") == "ws")
                sb.Append("  network: ws\n").Append(WsOpts(Q(p, "path"), Q(p, "host")));
            return LinkNode("trojan", host, port, name, sb.ToString());
        }

        static Node LinkSs(string s)
        {
            string body = s.Substring(5);
            string name = FragName(body, "");
            int hash = body.IndexOf('#');
            if (hash >= 0) body = body.Substring(0, hash);
            string host, portS, cred;
            if (body.IndexOf('@') >= 0)
            {
                int at = body.LastIndexOf('@');
                cred = body.Substring(0, at);
                string hp = body.Substring(at + 1);
                int q = hp.IndexOf('?');
                if (q >= 0) hp = hp.Substring(0, q);
                if (!LinkSplitHostPort(hp, out host, out portS)) return null;
                if (cred.IndexOf(':') < 0)
                {
                    string dc = B64Text(cred);
                    if (dc != null) cred = dc;
                }
            }
            else
            {
                string dec = B64Text(body);
                if (dec == null) return null;
                int at = dec.LastIndexOf('@');
                if (at < 0) return null;
                cred = dec.Substring(0, at);
                if (!LinkSplitHostPort(dec.Substring(at + 1), out host, out portS)) return null;
            }
            int c = cred.IndexOf(':');
            if (c < 0) return null;
            string method = cred.Substring(0, c);
            string pass = cred.Substring(c + 1);
            int port = int.Parse(portS);
            if (name.Length == 0) name = host;
            StringBuilder sb = new StringBuilder();
            sb.Append("- name: ").Append(YamlQ(name)).Append("\n");
            sb.Append("  type: ss\n");
            sb.Append("  server: ").Append(host).Append("\n");
            sb.Append("  port: ").Append(port).Append("\n");
            sb.Append("  cipher: ").Append(YamlQ(method)).Append("\n");
            sb.Append("  password: ").Append(YamlQ(pass)).Append("\n");
            sb.Append("  udp: true\n");
            return LinkNode("ss", host, port, name, sb.ToString());
        }

        static List<Node> ParseShareLinks(string body, ref int raw)
        {
            List<Node> outList = new List<Node>();
            foreach (string rawLine in body.Replace("\r", "").Split('\n'))
            {
                string s = rawLine.Trim();
                if (s.Length < 12) continue;
                Node n = null;
                try
                {
                    if (s.StartsWith("vmess://")) { raw++; n = LinkVmess(s.Substring(8)); }
                    else if (s.StartsWith("vless://")) { raw++; n = LinkVless(s); }
                    else if (s.StartsWith("trojan://")) { raw++; n = LinkTrojan(s); }
                    else if (s.StartsWith("ss://")) { raw++; n = LinkSs(s); }
                }
                catch { n = null; }
                if (n != null) outList.Add(n);
            }
            return outList;
        }

        // 解析所有源 -> 节点（去重）
        public static List<Node> BuildNodes(List<string> texts, out int raw, out int dup)
        {
            raw = 0; dup = 0;
            List<Node> list = new List<Node>();
            HashSet<string> seen = new HashSet<string>();
            foreach (string t0 in texts)
            {
                if (string.IsNullOrEmpty(t0)) continue;
                // base64 订阅先解开；解出来是链接列表就走链接解析，否则按 YAML 处理
                string t = UnwrapB64(t0);
                bool looksLinks = t.Contains("vmess://") || t.Contains("ss://") ||
                                  t.Contains("trojan://") || t.Contains("vless://");
                if (looksLinks && !t.Contains("proxies:"))
                {
                    foreach (Node ln in ParseShareLinks(t, ref raw))
                    {
                        if (ln.Server.Contains(" ")) continue;
                        if (!seen.Add(ln.Key)) { dup++; continue; }
                        list.Add(ln);
                    }
                    continue;
                }
                foreach (string b in ExtractBlocks(t))
                {
                    raw++;
                    string srv = Field(b, "server");
                    string portS = Field(b, "port");
                    string ty = Field(b, "type");
                    if (string.IsNullOrEmpty(srv) || string.IsNullOrEmpty(portS) || string.IsNullOrEmpty(ty)) continue;
                    int port;
                    if (!int.TryParse(portS.Trim(), out port) || port <= 0 || port > 65535) continue;
                    if (srv.Contains(" ")) continue;
                    if (!IsCleanBlock(b)) continue;
                    Node n = new Node();
                    n.Type = ty; n.Server = srv; n.Port = port;
                    n.Name = NodeName(b);
                    if (n.Name.Length == 0) n.Name = ty + "-" + srv;
                    n.Block = b;
                    if (!seen.Add(n.Key)) { dup++; continue; }
                    list.Add(n);
                }
            }
            return list;
        }

        // TCP 端口预筛：全并发、不用线程。建连是纯等待（等的是内核网络栈），拿线程去等纯属浪费：
        // 原来固定开 384 个线程轮询，线程栈加上下文切换本身就要吃掉预筛一半时间。
        // 与安卓端 tcpPrescreen 同一套做法：限并发（512 个同时在飞）+ 按轮给足总预算。
        // 之前是一次性把几千个 socket 全打出去，本机临时端口和半开连接队列被打爆，
        // 大量「其实能通」的节点被误判成不可达（实测通过率只有 8.7%，安卓是 28%）。
        sealed class ProbeSlot
        {
            public Socket Sock;
            public Node Node;
            public Stopwatch Sw;
            public volatile bool Done;
            public volatile bool Connected;
        }

        public const int PrescreenConc = 512;

        public static bool IsIpLiteral(string host)
        {
            if (host == null) return false;
            int dots = 0;
            foreach (char c in host)
            {
                if (c == '.') dots++;
                else if (c < '0' || c > '9') return false;
            }
            return dots == 3;
        }

        // 免费源里大批节点写的是域名，逐条同步解析会把预筛拖死：先用线程池批量解析成 IP
        public static Dictionary<string, string> ResolveHosts(List<Node> all, int threads, int budgetMs)
        {
            Dictionary<string, string> map = new Dictionary<string, string>();
            if (all == null || all.Count == 0) return map;
            HashSet<string> hosts = new HashSet<string>();
            foreach (Node n in all)
            {
                if (n.Server == null || n.Server.Length == 0) continue;
                if (IsIpLiteral(n.Server)) continue;
                hosts.Add(n.Server);
            }
            if (hosts.Count == 0) return map;
            object lk = new object();
            int cursor = -1;
            List<string> list = new List<string>(hosts);
            List<Thread> ths = new List<Thread>();
            for (int i = 0; i < threads; i++)
            {
                Thread th = new Thread(delegate()
                {
                    while (true)
                    {
                        int idx;
                        lock (lk) { cursor++; idx = cursor; }
                        if (idx >= list.Count) return;
                        try
                        {
                            IPAddress[] ips = Dns.GetHostAddresses(list[idx]);
                            foreach (IPAddress ip in ips)
                            {
                                if (ip.AddressFamily == AddressFamily.InterNetwork)
                                {
                                    lock (lk) map[list[idx]] = ip.ToString();
                                    break;
                                }
                            }
                        }
                        catch { }
                    }
                });
                th.IsBackground = true;
                ths.Add(th);
                th.Start();
            }
            int endAt = Environment.TickCount + budgetMs;
            foreach (Thread th in ths)
            {
                int left = endAt - Environment.TickCount;
                if (left > 0) th.Join(left);
            }
            return map;
        }

        public static List<Node> TcpFilter(List<Node> nodes, int timeoutMs)
        {
            return TcpFilter(nodes, timeoutMs, null, false);
        }

        // ipMap：域名 -> IP 的批量解析结果；skipUnresolved：没解析出 IP 的域名节点直接跳过（快速筛选用，别在选择循环里做 DNS）
        public static List<Node> TcpFilter(List<Node> nodes, int timeoutMs, Dictionary<string, string> ipMap, bool skipUnresolved)
        {
            List<Node> ok = new List<Node>();
            if (nodes == null || nodes.Count == 0) return ok;

            object lk = new object();
            List<ProbeSlot> inflight = new List<ProbeSlot>();
            int next = 0, skipped = 0;
            // 每个候选都要真被探一次：轮数 = 候选数/并发数，按轮给够预算，不能固定「超时+几秒」
            int waves = (nodes.Count + PrescreenConc - 1) / PrescreenConc;
            long hardEnd = Environment.TickCount + (long)(waves + 2) * (timeoutMs + 600L) + 5000L;

            while (true)
            {
                while (next < nodes.Count && inflight.Count < PrescreenConc)
                {
                    Node n = nodes[next++];
                    string host = n.Server;
                    string ip;
                    if (ipMap != null && host != null && ipMap.TryGetValue(host, out ip) && ip != null && ip.Length > 0) host = ip;
                    else if (skipUnresolved && !IsIpLiteral(n.Server)) { skipped++; continue; }
                    try
                    {
                        Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                        s.NoDelay = true;
                        ProbeSlot slot = new ProbeSlot();
                        slot.Sock = s;
                        slot.Node = n;
                        slot.Sw = Stopwatch.StartNew();
                        inflight.Add(slot);
                        s.BeginConnect(host, n.Port, delegate(IAsyncResult ar)
                        {
                            ProbeSlot sl = (ProbeSlot)ar.AsyncState;
                            try { if (sl.Sock.Connected) sl.Connected = true; } catch { }
                            sl.Done = true;
                        }, slot);
                    }
                    catch { skipped++; }
                }
                if (inflight.Count == 0 && next >= nodes.Count) break;

                Thread.Sleep(40);
                List<ProbeSlot> finished = new List<ProbeSlot>();
                foreach (ProbeSlot sl in inflight)
                {
                    if (sl.Done || sl.Sw.ElapsedMilliseconds > timeoutMs) finished.Add(sl);
                }
                foreach (ProbeSlot sl in finished)
                {
                    inflight.Remove(sl);
                    if (sl.Connected)
                    {
                        sl.Node.TcpMs = (int)Math.Max(1, sl.Sw.ElapsedMilliseconds);
                        ok.Add(sl.Node);
                    }
                    try { sl.Sock.Close(); } catch { }
                }
                if (Environment.TickCount > hardEnd) break;
            }
            foreach (ProbeSlot sl in inflight) { try { sl.Sock.Close(); } catch { } }
            inflight.Clear();
            if (skipped > 0) Log("  预筛跳过非法/未解析地址 " + skipped + " 个");
            ok.Sort(delegate(Node a, Node b) { return a.TcpMs.CompareTo(b.TcpMs); });
            return ok;
        }

        // 返回建连毫秒数，失败返回 0
        public static int TcpRtt(string host, int port, int timeoutMs)
        {
            try
            {
                Stopwatch sw = Stopwatch.StartNew();
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(host, port, null, null);
                    bool done;
                    try { done = ar.AsyncWaitHandle.WaitOne(timeoutMs); }
                    finally { ar.AsyncWaitHandle.Close(); }      // 不关就是每测一个节点漏一个内核句柄
                    if (!done) return 0;
                    c.EndConnect(ar);
                    if (!c.Connected) return 0;
                    return (int)Math.Max(1, sw.ElapsedMilliseconds);
                }
            }
            catch { return 0; }
        }

        public static bool TcpOk(string host, int port, int timeoutMs)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(host, port, null, null);
                    bool done;
                    try { done = ar.AsyncWaitHandle.WaitOne(timeoutMs); }
                    finally { ar.AsyncWaitHandle.Close(); }      // 同上：句柄必须关
                    if (!done) return false;
                    c.EndConnect(ar);
                    return c.Connected;
                }
            }
            catch { return false; }
        }

        // ---------------- 内核进程 ----------------
        public static Process KernelProc;
        public static int CtrlPort = 9099;

        public static int FreePort()
        {
            for (int i = 0; i < 30; i++)
            {
                try
                {
                    TcpListener l = new TcpListener(IPAddress.Loopback, 0);
                    l.Start();
                    int p = ((IPEndPoint)l.LocalEndpoint).Port;
                    l.Stop();
                    if (p > 1024) return p;
                }
                catch { }
            }
            Random r = new Random();
            return 20000 + r.Next(0, 20000);
        }

        // 清掉上次异常退出留下的自家内核（命令行里带本程序数据目录的）
        public static void KillStaleKernels()
        {
            // 先按进程名快速判断：本机压根没有内核进程时直接返回，
            // 不加这一步每次启动都要走一次 WMI 查询（首次可达数十秒）
            try
            {
                Process[] quick = Process.GetProcessesByName("mihomo");
                if (quick.Length == 0) quick = Process.GetProcessesByName("verge-mihomo");
                if (quick.Length == 0) return;
            }
            catch { }
            try
            {
                HashSet<int> keep = new HashSet<int>();
                try { if (KernelProc != null && !KernelProc.HasExited) keep.Add(KernelProc.Id); } catch { }
                foreach (Process p in ExtraKernels) { try { if (p != null && !p.HasExited) keep.Add(p.Id); } catch { } }

                System.Management.ManagementObjectSearcher searcher =
                    new System.Management.ManagementObjectSearcher(
                        "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='mihomo.exe' OR Name='verge-mihomo.exe'");
                foreach (System.Management.ManagementObject mo in searcher.Get())
                {
                    string cmd = mo["CommandLine"] as string;
                    if (cmd == null || !cmd.Contains(DataDir)) continue;
                    int pid = Convert.ToInt32(mo["ProcessId"]);
                    if (keep.Contains(pid)) continue;       // 正在用的内核不能误杀
                    try { Process.GetProcessById(pid).Kill(); Log("清理残留内核 pid=" + pid); } catch { }
                }
            }
            catch (Exception ex) { Log("清理残留内核失败: " + ex.Message); }
        }

        // 给内核注入内存上限与回收策略（Go 运行时参数），并把进程压到低优先级避免抢界面
        static void TuneKernel(ProcessStartInfo psi, bool lowPriority)
        {
            try { psi.EnvironmentVariables["GOMEMLIMIT"] = "256MiB"; } catch { }
            try { psi.EnvironmentVariables["GODEBUG"] = "madvdontneed=1"; } catch { }
            if (lowPriority) { try { psi.EnvironmentVariables["NP_LOW"] = "1"; } catch { } }
        }

        // 每个附加内核用独立工作目录，只共享 geo 数据，避免多个进程抢同一个 cache.db
        public static string ExtraWorkDir(int idx)
        {
            string d = Path.Combine(DataDir, "wk" + idx);
            try { Directory.CreateDirectory(d); } catch { }
            string[] files = new string[] { "Country.mmdb", "geosite.dat", "geoip.dat", "geoip.metadb", "GeoSite.dat", "GeoIP.dat", "ASN.mmdb" };
            foreach (string f in files)
            {
                string src = Path.Combine(DataDir, f);
                string dst = Path.Combine(d, f);
                if (!File.Exists(src) || File.Exists(dst)) continue;
                try { File.Copy(src, dst, false); } catch { }
            }
            return d;
        }

        // 单块 YAML 合法性检查：任何一行不是 key: value（含行内映射/列表）就直接丢弃整块
        public static bool IsCleanBlock(string block)
        {
            if (string.IsNullOrEmpty(block)) return false;
            bool hasName = false;
            string[] lines = block.Replace("\r\n", "\n").Split('\n');
            foreach (string raw in lines)
            {
                string l = raw.TrimEnd();
                if (l.Trim().Length == 0) continue;
                if (l.IndexOf('\t') >= 0) return false;
                string t = l.TrimStart();
                if (t.StartsWith("#")) continue;
                if (t.StartsWith("-"))
                {
                    t = t.Substring(1).Trim();
                    if (t.Length == 0) return false;
                }
                if (t.StartsWith("#")) continue;
                int ci = -1; bool q = false;
                for (int i = 0; i < t.Length; i++)
                {
                    char c = t[i];
                    if (c == '"') q = !q;
                    else if (c == ':' && !q) { ci = i; break; }
                }
                if (ci <= 0) return false;                      // 形如 "- http/1.1" 这类非法行
                string k = t.Substring(0, ci).Trim();
                string v = t.Substring(ci + 1).Trim();
                if (k.Length == 0 || k.IndexOf(' ') >= 0) return false;
                if (k == "name") hasName = true;
                if (v.Length == 0) continue;
                bool quoted = v[0] == '"' || v[0] == '\'';
                if (!quoted)
                {
                    if (v.IndexOf(": ") >= 0) return false;      // 未加引号的值里出现 ": " 会让 YAML 报错
                    if (v.IndexOf(" #") >= 0) return false;
                    if (v[0] == '{' || v[0] == '[')
                    {
                        int op = 0, cl = 0;
                        foreach (char c in v) { if (c == '{' || c == '[') op++; else if (c == '}' || c == ']') cl++; }
                        if (op != cl) return false;
                        if (v.IndexOf("xhttp") >= 0) return false;
                    }
                }
            }
            return hasName;
        }

        // 用内核自身做配置体检（-t），能拦住 YAML 结构错误导致的启动失败
        public static bool ValidateConfig(string cfgPath, out string msg)
        {
            msg = "";
            string exe = FindKernel();
            if (exe == null) { msg = "找不到内核"; return false; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe);
                psi.Arguments = "-d \"" + DataDir + "\" -f \"" + cfgPath + "\" -t";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;
                StringBuilder eb = new StringBuilder();
                StringBuilder ob = new StringBuilder();
                using (Process p = Process.Start(psi))
                {
                    // 两个流都要异步读，先同步读一边会在缓冲区写满时互相等死
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (eb) eb.AppendLine(e.Data); };
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (ob) ob.AppendLine(e.Data); };
                    p.BeginErrorReadLine();
                    p.BeginOutputReadLine();
                    if (!p.WaitForExit(12000))
                    {
                        try { p.Kill(); } catch { }
                        msg = "校验超时";
                        return false;
                    }
                    p.WaitForExit();                        // 等异步读回调收尾，避免拿到半截输出
                    lock (eb) lock (ob) msg = (eb.ToString() + ob.ToString()).Trim();
                    return p.ExitCode == 0 && msg.IndexOf("test failed") < 0
                        && msg.IndexOf("level=error") < 0 && msg.IndexOf("level=fatal") < 0;
                }
            }
            catch (Exception ex) { msg = ex.Message; return false; }
        }

        // 逐个节点体检，剔除会让整份配置报错的坏节点
        public static List<Node> FilterValidNodes(List<Node> nodes, string groupName)
        {
            List<Node> ok = new List<Node>();
            foreach (Node n in nodes)
            {
                n.Name = "p0";
                n.Block = RetagBlock(n.Block, n.Name);
                if (StructuralOk(n.Block)) ok.Add(n);
                else Log("剔除坏节点 " + n.Type + " " + n.Server + ":" + n.Port + " -> 结构非法");
            }
            Log("结构体检后剩余 " + ok.Count + " / " + nodes.Count);
            return ok;
        }
        public static bool StartKernel(string cfgPath, int ctrlPort)
        {
            string exe = FindKernel();
            if (exe == null) { Log("内核解压失败且本机没有可用的内核文件"); return false; }
            StopMainKernel();          // 只停代理内核：抓取/测速用的附加内核继续跑，代理和测速可以同时进行
            KillStaleKernels();
            ProcessStartInfo psi = new ProcessStartInfo(exe);
            psi.Arguments = "-d \"" + DataDir + "\" -f \"" + cfgPath + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            try
            {
                TuneKernel(psi, false);
                KernelProc = Process.Start(psi);
                KernelProc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (!string.IsNullOrEmpty(e.Data)) Log("内核: " + e.Data); };
                KernelProc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                KernelProc.BeginErrorReadLine();
                KernelProc.BeginOutputReadLine();
            }
            catch (Exception ex) { Log("内核启动失败: " + ex.Message); return false; }
            CtrlPort = ctrlPort;
            return true;
        }

        // 并行测速时额外开的内核（不互相杀）
        public static List<Process> ExtraKernels = new List<Process>();

        public static bool StartKernelExtra(string cfgPath, int ctrlPort)
        {
            return StartKernelExtra(cfgPath, ctrlPort, DataDir);
        }

        public static bool StartKernelExtra(string cfgPath, int ctrlPort, string workDir)
        {
            string exe = FindKernel();
            if (exe == null) { Log("内核解压失败且本机没有可用的内核文件"); return false; }
            ProcessStartInfo psi = new ProcessStartInfo(exe);
            psi.Arguments = "-d \"" + workDir + "\" -f \"" + cfgPath + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardOutput = true;
            try
            {
                TuneKernel(psi, true);
                Process p = Process.Start(psi);
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                ExtraKernels.Add(p);
                return true;
            }
            catch (Exception ex) { Log("附加内核启动失败: " + ex.Message); return false; }
        }

        public static void StopExtraKernels()
        {
            foreach (Process p in ExtraKernels)
            {
                try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(2000); } } catch { }
            }
            ExtraKernels.Clear();
        }

        public static void StopKernel()
        {
            StopMainKernel();
            StopExtraKernels();
        }

        /// <summary>只停代理主内核，不动抓取/测速的附加内核</summary>
        public static void StopMainKernel()
        {
            try
            {
                if (KernelProc != null && !KernelProc.HasExited)
                {
                    KernelProc.Kill();
                    KernelProc.WaitForExit(3000);
                }
            }
            catch { }
            KernelProc = null;
        }

        public static bool WaitKernel(int ctrlPort, int ms)
        {
            int waited = 0;
            while (waited < ms)
            {
                try
                {
                    string r = Rest("http://127.0.0.1:" + ctrlPort + "/version", "GET", null, "np", 800);
                    if (r != null) return true;
                }
                catch { }
                Thread.Sleep(80); waited += 80;     // 80ms 轮询，内核就绪即可返回，平均省 200ms 以上
            }
            return false;
        }

        public static bool KernelAlive()
        {
            try { return KernelProc != null && !KernelProc.HasExited; } catch { return false; }
        }

        // 内核异常退出后的统一恢复动作：重启内核并把节点选回去，失败重试一次
        public static bool RestartKernel(string cfgPath, int ctrlPort, string group, string nodeName)
        {
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    if (StartKernel(cfgPath, ctrlPort) && WaitKernel(ctrlPort, 12000))
                    {
                        if (string.IsNullOrEmpty(nodeName) || SwitchNode(ctrlPort, group, nodeName, "np")) return true;
                    }
                }
                catch (Exception ex) { Log("重启内核异常: " + ex.Message); }
                Thread.Sleep(1200);
            }
            return false;
        }

        public static void KillKernelForTest()
        {
            try { if (KernelProc != null && !KernelProc.HasExited) KernelProc.Kill(); } catch { }
        }

        // 读取组当前选中的节点，用于避免"切换没生效却按新节点记速度"
        public static string NowNode(int ctrlPort, string group, string secret)
        {
            try
            {
                string r = Rest("http://127.0.0.1:" + ctrlPort + "/proxies/" + Uri.EscapeDataString(group), "GET", null, secret, 3000);
                Match m = Regex.Match(r, "\"now\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (m.Success) return Regex.Unescape(m.Groups[1].Value);
            }
            catch { }
            return null;
        }

        // ---------------- REST ----------------
        public static string Rest(string url, string method, string body, string secret, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Proxy = null;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = false;
            if (!string.IsNullOrEmpty(secret)) req.Headers["Authorization"] = "Bearer " + secret;
            if (body != null)
            {
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentType = "application/json";
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static bool SwitchNode(int ctrlPort, string group, string nodeName, string secret)
        {
            try
            {
                string body = "{\"name\":\"" + nodeName.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";
                Rest("http://127.0.0.1:" + ctrlPort + "/proxies/" + Uri.EscapeDataString(group), "PUT", body, secret, 4000);
                return true;
            }
            catch (Exception ex)
            {
                string body = "";
                try
                {
                    WebException we = ex as WebException;
                    if (we != null && we.Response != null)
                        using (Stream rs = we.Response.GetResponseStream())
                        using (StreamReader rr = new StreamReader(rs, Encoding.UTF8))
                            body = rr.ReadToEnd().Replace("\r", " ").Replace("\n", " ");
                }
                catch { }
                if (body.Length > 200) body = body.Substring(0, 200);
                Log("切换节点失败: " + ex.Message + (body.Length > 0 ? " | " + body : "") + " · 目标=" + nodeName + " · 组=" + group);
                return false;
            }
        }

        public static int GetDelay(int ctrlPort, string group, int timeoutMs)
        {
            try
            {
                string url = "http://127.0.0.1:" + ctrlPort + "/proxies/" + Uri.EscapeDataString(group) +
                             "/delay?timeout=" + timeoutMs + "&url=" + Uri.EscapeDataString("https://www.gstatic.com/generate_204");
                string r = Rest(url, "GET", null, "np", timeoutMs + 2000);
                Match m = Regex.Match(r, "\"delay\"\\s*:\\s*(\\d+)");
                if (m.Success) return int.Parse(m.Groups[1].Value);
            }
            catch { }
            return -1;
        }

        // 直接测某个节点（不切换组），可多线程并发
        public static int DelayOf(int ctrlPort, string nodeName, int timeoutMs)
        {
            // 只问 gstatic 会误判：有些节点（尤其 ss/中转）访问 gstatic 被墙或被调度到死路上，
            // 但 YouTube/Cloudflare 都正常。所以依次换两个探测地址，只要有一个通就算可达。
            string[] probes = new string[] {
                "https://www.gstatic.com/generate_204",
                "https://cp.cloudflare.com/generate_204"
            };
            foreach (string probe in probes)
            {
                int d = DelayOfOne(ctrlPort, nodeName, timeoutMs, probe);
                if (d >= 0) return d;
            }
            return -1;
        }

        static int DelayOfOne(int ctrlPort, string nodeName, int timeoutMs, string probeUrl)
        {
            try
            {
                string url = "http://127.0.0.1:" + ctrlPort + "/proxies/" + Uri.EscapeDataString(nodeName) +
                             "/delay?timeout=" + timeoutMs + "&url=" + Uri.EscapeDataString(probeUrl);
                string r = Rest(url, "GET", null, "np", timeoutMs + 2500);
                Match m = Regex.Match(r, "\"delay\"\\s*:\\s*(\\d+)");
                if (m.Success) return int.Parse(m.Groups[1].Value);
            }
            catch { }
            return -1;
        }
        // ---------------- 网页连通性（能打开网站才算真可用） ----------------
        // 有些节点 CDN 大文件能跑满速，普通网站却打不开（上游半通/证书错/分流坏），
        // 只看测速会把它排成第一。这里拿三个 generate_204 各探一次，通一个就算能上网。
        public static int MeasureWeb(int proxyPort, int timeoutMs)
        {
            string[] urls = new string[] {
                "https://www.gstatic.com/generate_204",
                "https://cp.cloudflare.com/generate_204",
                "https://www.youtube.com/generate_204"
            };
            int ok = 0;
            Stopwatch all = Stopwatch.StartNew();
            foreach (string u in urls)
            {
                if (all.ElapsedMilliseconds >= timeoutMs) break;
                int left = (int)Math.Max(1200, timeoutMs - all.ElapsedMilliseconds);
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                    req.Proxy = new WebProxy("http://127.0.0.1:" + proxyPort);
                    req.Timeout = Math.Min(left, 2600);
                    req.ReadWriteTimeout = Math.Min(left, 2600);
                    req.UserAgent = "Mozilla/5.0 AirPort/1.22";
                    req.KeepAlive = false;
                    req.AllowAutoRedirect = false;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        int sc = (int)resp.StatusCode;
                        if (sc >= 200 && sc < 400) ok++;
                    }
                }
                catch (WebException we)
                {
                    // 403/404 也说明「能出网」，只是那个域名被挡
                    HttpWebResponse he = we.Response as HttpWebResponse;
                    if (he != null) { try { if ((int)he.StatusCode > 0) ok++; } catch { } }
                }
                catch { }
            }
            return ok;
        }

        // 实效校验：直接打开几个「国外知名网站」的真实页面。
        // generate_204 这种小探针能通、真站点却打不开的节点是有的（证书/SNI/上游半通），
        // 所以对最快的几个节点再用真站点确认一遍。返回能打开的个数（0..4）。
        public static int MeasureRealSites(int proxyPort, int timeoutMs)
        {
            string[] urls = new string[] {
                "https://www.youtube.com/",
                "https://x.com/",
                "https://www.google.com/generate_204",
                "https://www.instagram.com/"
            };
            int ok = 0;
            Stopwatch all = Stopwatch.StartNew();
            foreach (string u in urls)
            {
                if (all.ElapsedMilliseconds >= timeoutMs) break;
                int left = (int)Math.Max(1500, timeoutMs - all.ElapsedMilliseconds);
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                    req.Proxy = new WebProxy("http://127.0.0.1:" + proxyPort);
                    req.Timeout = Math.Min(left, 4500);
                    req.ReadWriteTimeout = Math.Min(left, 4500);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0 Safari/537.36";
                    req.Accept = "text/html,application/xhtml+xml,*/*";
                    req.KeepAlive = false;
                    req.AllowAutoRedirect = true;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        int sc = (int)resp.StatusCode;
                        if (sc >= 200 && sc < 400) ok++;
                    }
                }
                catch (WebException we)
                {
                    // 有 HTTP 响应就说明这个域名确实到了（403 是被站点按地区/风控挡，不是连不上）
                    HttpWebResponse he = we.Response as HttpWebResponse;
                    if (he != null) { try { if ((int)he.StatusCode > 0) ok++; } catch { } }
                }
                catch { }
            }
            return ok;
        }

        // 国外知名网站连通性：直接问内核这个节点能不能打开 YouTube / Google / X / Instagram，
        // 不切换组、不占带宽，返回能打开的站点数（0..4）。精测算的是「能跑多少流量」，
        // 这里算的是「真正想访问的站能不能打开」——跑分很高但 YouTube 打不开的节点靠这一步剔掉。
        public static readonly string[] ForeignSites = new string[] {
            "https://www.youtube.com/generate_204",
            "https://www.google.com/generate_204",
            "https://x.com/",
            "https://www.instagram.com/"
        };

        public static int ForeignSitesOK(int ctrlPort, string nodeName, int timeoutMs)
        {
            int ok = 0;
            foreach (string probe in ForeignSites)
            {
                if (DelayOfOne(ctrlPort, nodeName, timeoutMs, probe) >= 0) ok++;
            }
            return ok;
        }

        // ---------------- 测速 ----------------
        public static double MeasureSpeed(int proxyPort, long bytes, int timeoutMs, out string err)
        {
            return MeasureSpeed(proxyPort, bytes, timeoutMs, out err, 120);
        }

        // passKBps：达标线。明显快（>2 倍达标线）的节点 1.5 秒就够判定，慢速节点 2.5 秒仍拿不到 60KB 也能提前放弃，
        // 这样大量节点不必各自耗满 8 秒预算，总耗时下降但判据仍是真实下载吞吐
        public static double MeasureSpeed(int proxyPort, long bytes, int timeoutMs, out string err, int passKBps)
        {
            err = "";
            string[] urls = new string[] {
                // HTTP 优先：不少免费节点过 TLS 时握手被干扰，HTTP 还能跑，先试它命中率最高
                "http://speed.cloudflare.com/__down?bytes=" + bytes.ToString(),
                "https://speed.cloudflare.com/__down?bytes=" + bytes.ToString(),
                "https://cachefly.cachefly.net/3mb.test",
                "http://cachefly.cachefly.net/3mb.test"
            };
            Stopwatch all = Stopwatch.StartNew();
            foreach (string u in urls)
            {
                if (all.ElapsedMilliseconds >= timeoutMs) break;      // 整个节点的预算用完就不再试下一个镜像
                int left = (int)Math.Max(1500, timeoutMs - all.ElapsedMilliseconds);
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                    req.Proxy = new WebProxy("http://127.0.0.1:" + proxyPort);
                    // Timeout 只覆盖"建连 + 拿到响应头"，死节点 3.5 秒就放弃，不必耗满整个预算
                    req.Timeout = Math.Min(left, 4500);
                    req.ReadWriteTimeout = left;
                    req.UserAgent = "Mozilla/5.0 AirPort/1.22";
                    req.KeepAlive = false;
                    req.ServicePoint.ConnectionLimit = 64;
                    Stopwatch sw = Stopwatch.StartNew();
                    long total = 0;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream s = resp.GetResponseStream())
                    {
                        byte[] buf = new byte[65536];
                        while (true)
                        {
                            int n = s.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            total += n;
                            if (total >= bytes || sw.ElapsedMilliseconds > left) break;
                            double el = sw.Elapsed.TotalSeconds;
                            // 只对「明显死慢」的提前放弃；不再按达标线提前收尾，否则 700 KB/s 以上的节点会被压到同一个数，
                            // 排序就看不出谁真的快（这是之前「测不出高速节点」的直接原因之一）
                            if (el > 2.5 && total < 61440) break;
                        }
                    }
                    sw.Stop();
                    if (total <= 0) continue;
                    double kb = total / 1024.0;
                    double sec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
                    return kb / sec;
                }
                catch (Exception ex) { err = ex.Message; }
            }
            return 0;
        }

        // —— 与安卓端 Kernel.speed / speedMulti 同一套测速实现 ——
        // 安卓端：每条连接自己计时、自己算速率，样本从 6 个 100MB 级大站里轮换，
        // 一条连接失败就换下一个样本，首块数据 1.2 秒还没到就判死。
        // 电脑端原来用「全局墙钟 + 全线程共享 6MB + 只有 cloudflare 源」，
        // 换源后被前面耗掉的时间算进本条连接的分母，403 错误页那几 KB 也被当成「已经跑出流量」，
        // 结果同一节点电脑端测 1–3 KB/s、安卓端测 1500 KB/s。这里改成与安卓逐条连接对齐。
        // 样本按「HTTP 优先、多站轮换」排：免费节点里大量线路的 TLS 会被干扰（实测 SOCKS 节点
        // 走 HTTPS 直接 SSL 报错、走 HTTP 能跑），先试 HTTP 大样本才测得动。
        // 实测（2027-01-02，笔记本 + 小米14 同网）：经节点下载时，各样本站可用性差别极大——
        // proof.ovh.net、cachefly(https)、thinkbroadband 基本都能跑；cloudflare 对代理出口直接 403；
        // tele2 多数节点 502；cachefly(http) 常回一个 11 字节的空响应。
        // 所以顺序按「经节点实测可用率」重排，不可用的丢到末尾兜底。
        static readonly string[] SpeedUrls = new string[] {
            "https://proof.ovh.net/files/100Mb.dat",
            "https://cachefly.cachefly.net/100mb.test",
            "http://ipv4.download.thinkbroadband.com/100MB.zip",
            "https://lg-sin.fdcservers.net/100MBtest.zip",
            "https://sgp-ping.vultr.com/vultr.com.100MB.bin",
            "https://speed.cloudflare.com/__down?bytes=",
            "http://cachefly.cachefly.net/100mb.test",
            "http://speedtest.tele2.net/100MB.zip"
        };

        // 本轮筛选中第一个跑出流量的样本，后续节点优先用它，省掉每个节点都要试错的那 1~2 秒
        static volatile string SpeedHintBest = "";

        static string SpeedUrlKey(string u)
        {
            int i = u.IndexOf("&r=");
            return i > 0 ? u.Substring(0, i) : u;
        }

        static double SpeedOne(int proxyPort, string url, long capBytes, int windowMs, double earlyKBps, double abortKBps, out string err)
        {
            err = "";
            double result = 0;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Proxy = new WebProxy("http://127.0.0.1:" + proxyPort);
                req.Timeout = 6000;
                req.ReadWriteTimeout = windowMs + 2000;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AirPort/1.24";
                req.KeepAlive = false;
                Stopwatch sw = Stopwatch.StartNew();
                long total = 0;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] first = new byte[32768];
                    int[] holder = new int[1];
                    holder[0] = -2;
                    Stream ss = s;
                    Thread rt = new Thread(delegate()
                    {
                        try { holder[0] = ss.Read(first, 0, first.Length); }
                        catch { holder[0] = -1; }
                    });
                    rt.IsBackground = true;
                    rt.Start();
                    rt.Join(1200);
                    int n = holder[0];
                    if (n <= 0) { try { req.Abort(); } catch { } return 0; }
                    total += n;
                    byte[] buf = new byte[65536];
                    while (true)
                    {
                        long el = sw.ElapsedMilliseconds;
                        if (el > windowMs) break;
                        if (total >= capBytes) break;
                        if (earlyKBps > 0 && el > 2000 && total / 1024.0 / (el / 1000.0) < earlyKBps / 3.0) break;
                        if (abortKBps > 0 && el > 1800 && total / 1024.0 / (el / 1000.0) < abortKBps * 0.5) break;
                        int m = s.Read(buf, 0, buf.Length);
                        if (m <= 0) break;
                        total += m;
                    }
                }
                long dt = sw.ElapsedMilliseconds;
                if (dt < 50) dt = 50;
                result = total / 1024.0 / (dt / 1000.0);
            }
            catch (Exception ex) { err = ex.Message; result = 0; }
            return result;
        }

        // 多连接吞吐：真实带宽经常跑不满单条 TCP，用几条连接同时下载、统计各自的速率再相加。
        // bytesPerConn：每条连接最多下载多少字节；windowMs：每条连接的时间窗。
        public static double MeasureSpeedMulti(int proxyPort, int conns, long bytesPerConn, int windowMs, out string err)
        {
            return MeasureSpeedMulti(proxyPort, conns, bytesPerConn, windowMs, 0, 0, out err);
        }

        // earlyKBps：达标线。任一条连接跑到 2 秒时还不到达标线的三分之一，就判它跑不动、提前收尾。
        // abortKBps：保留名单最慢速度的 0.95。跑到 1.8 秒还不到它的一半，直接中断，不再白等整窗。
        public static double MeasureSpeedMulti(int proxyPort, int conns, long bytesPerConn, int windowMs, double earlyKBps, double abortKBps, out string err)
        {
            err = "";
            if (conns < 1) conns = 1;
            long cap = Math.Max(256 * 1024, bytesPerConn);
            double perEarly = earlyKBps > 0 ? earlyKBps / conns : 0;
            double perAbort = abortKBps > 0 ? abortKBps / conns : 0;
            double[] res = new double[conns];
            string[] errs = new string[conns];
            Thread[] ths = new Thread[conns];
            for (int i = 0; i < conns; i++)
            {
                int slot = i;
                Thread t = new Thread(delegate()
                {
                    double best = 0;
                    Stopwatch connSw = Stopwatch.StartNew();
                    long hardEnd = windowMs + 6000;
                    string hint = SpeedHintBest;
                    // 先试本轮已验证能跑的样本；不行再按顺序把剩下的样本全部试一遍（原来只给 3 次机会，
                    // 3 条连接里通常有 2 条落在 403/502 的空源上，等于只有 1 条连接在测，速度自然只有真实的 1/3）
                    for (int k = 0; k <= SpeedUrls.Length; k++)
                    {
                        string u;
                        if (k == 0 && !string.IsNullOrEmpty(hint)) u = hint;
                        else u = SpeedUrls[(slot + k) % SpeedUrls.Length];
                        if (u.IndexOf("__down") >= 0) u += cap.ToString() + "&r=" + Guid.NewGuid().ToString("N");
                        string oneErr;
                        double v = SpeedOne(proxyPort, u, cap, windowMs, perEarly, perAbort, out oneErr);
                        if (v > best) best = v;
                        if (!string.IsNullOrEmpty(oneErr)) errs[slot] = oneErr;
                        if (v > 0)
                        {
                            string key = SpeedUrlKey(u);
                            if (key != SpeedHintBest) SpeedHintBest = key;
                            break;                       // 这条连接已经跑出速度，不再换样本
                        }
                        if (connSw.ElapsedMilliseconds + 1200 > hardEnd) break;
                        if (connSw.ElapsedMilliseconds > windowMs) break;
                    }
                    res[slot] = best;
                });
                t.IsBackground = true;
                ths[i] = t;
                t.Start();
            }
            foreach (Thread t in ths) t.Join(windowMs + 8000);
            double sum = 0;
            foreach (double v in res) sum += v;
            foreach (string e in errs) if (!string.IsNullOrEmpty(e)) err = e;
            return sum;
        }
        // 首页「下载测速」用：30 秒全速窗口，边下边回报瞬时速度。
        // 样本都是 100MB 级真样本（cloudflare 的 __down 现在对国内 IP 直接 403，已弃用），
        // 每条连接读完就接着开下一个，窗口内始终有流量，才压得出线路真实带宽。
        public class LiveFlag
        {
            public volatile bool Stop;
            readonly List<HttpWebRequest> reqs = new List<HttpWebRequest>();
            public void Track(HttpWebRequest r) { lock (reqs) reqs.Add(r); }
            public void Untrack(HttpWebRequest r) { lock (reqs) reqs.Remove(r); }
            // 停止时把所有在途请求直接掐断，否则读流最多要等 ReadWriteTimeout 才返回
            public void AbortAll()
            {
                HttpWebRequest[] arr;
                lock (reqs) { arr = reqs.ToArray(); reqs.Clear(); }
                foreach (HttpWebRequest r in arr) { try { r.Abort(); } catch { } }
            }
        }

        static readonly string[] LiveSamples = new string[] {
            "https://proof.ovh.net/files/100Mb.dat",
            "https://cachefly.cachefly.net/100mb.test",
            "http://ipv4.download.thinkbroadband.com/100MB.zip",
            "https://lg-sin.fdcservers.net/100MBtest.zip",
            "https://sgp-ping.vultr.com/vultr.com.100MB.bin",
            "https://speed.cloudflare.com/__down?bytes=104857600"
        };

        public static double MeasureSpeedLive(int proxyPort, int conns, int windowMs, Action<double, long, int> tick, out long gotBytes, out string err, LiveFlag stopper = null)
        {
            err = ""; gotBytes = 0;
            if (conns < 1) conns = 1;
            long total = 0;
            LiveFlag flag = stopper != null ? stopper : new LiveFlag();
            string lastErr = "";
            Stopwatch wall = Stopwatch.StartNew();
            List<Thread> ts = new List<Thread>();
            try { ServicePointManager.DefaultConnectionLimit = Math.Max(64, conns * 8); } catch { }
            int cn = conns;
            for (int i = 0; i < cn; i++)
            {
                int slot = i;
                Thread t = new Thread(delegate()
                {
                    int idx = slot;
                    while (!flag.Stop)
                    {
                        string u = LiveSamples[idx % LiveSamples.Length];
                        idx++;
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                            req.Proxy = new WebProxy("http://127.0.0.1:" + proxyPort);
                            req.Timeout = 8000;
                            req.ReadWriteTimeout = 5000;
                            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
                            req.KeepAlive = false;
                            req.ServicePoint.ConnectionLimit = Math.Max(64, cn * 8);
                            flag.Track(req);
                            try
                            {
                                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                                using (Stream s = resp.GetResponseStream())
                                {
                                    byte[] buf = new byte[262144];
                                    while (!flag.Stop && (stopper == null || !stopper.Stop))
                                    {
                                        int n = s.Read(buf, 0, buf.Length);
                                        if (n <= 0) break;          // 这个样本下完了，接着开下一个
                                        Interlocked.Add(ref total, n);
                                    }
                                }
                            }
                            finally { flag.Untrack(req); }
                        }
                        catch (Exception ex)
                        {
                            lock (flag) { lastErr = ex.Message; }
                            Thread.Sleep(250);
                        }
                    }
                });
                t.IsBackground = true; ts.Add(t); t.Start();
            }
            long lastB = 0, lastT = 0, firstMs = -1;
            while (wall.ElapsedMilliseconds < windowMs && (stopper == null || !stopper.Stop))
            {
                Thread.Sleep(400);
                long cur = Interlocked.Read(ref total);
                long now = wall.ElapsedMilliseconds;
                if (cur > 0 && firstMs < 0) firstMs = now;
                double kb = 0;
                if (lastT > 0)
                {
                    double sec = Math.Max(0.15, (now - lastT) / 1000.0);
                    kb = Math.Max(0, cur - lastB) / 1024.0 / sec;
                }
                lastB = cur; lastT = now;
                if (tick != null) { try { tick(kb, cur, (int)now); } catch { } }
            }
            flag.Stop = true;
            flag.AbortAll();                       // 立刻掐断在途连接，点「停止」要即时生效
            foreach (Thread t in ts) { try { t.Join(2500); } catch { } }
            long got = Interlocked.Read(ref total);
            gotBytes = got;
            err = lastErr;
            if (got <= 0) return 0;
            // 平均速度按「首个字节到达 → 窗口结束」算，扣掉 TLS/首包握手的那一两秒，数字更贴近真实带宽
            double span = (wall.ElapsedMilliseconds - (firstMs < 0 ? 0 : firstMs)) / 1000.0;
            if (span < 1.0) span = Math.Max(1.0, wall.Elapsed.TotalSeconds);
            return (got / 1024.0) / span;
        }

        public static void SaveNodes(string path, List<Node> nodes)
        {
            StringBuilder sb = new StringBuilder();
            foreach (Node n in nodes)
            {
                sb.AppendLine("###NODE " + n.Type + " " + n.Server + " " + n.Port + " "
                    + Math.Round(n.SpeedKB) + " " + n.Delay);
                sb.AppendLine(n.Block);
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static List<Node> LoadNodes(string path)
        {
            List<Node> list = new List<Node>();
            if (!File.Exists(path)) return list;
            string[] lines = File.ReadAllLines(path);
            Node cur = null;
            StringBuilder blk = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.StartsWith("###NODE "))
                {
                    if (cur != null && blk != null)
                    {
                        cur.Block = blk.ToString().TrimEnd();
                        if (cur.Block.Length > 0) list.Add(cur);
                    }
                    string[] p = l.Substring(8).Split(' ');
                    cur = new Node();
                    cur.Type = p.Length > 0 ? p[0] : "";
                    cur.Server = p.Length > 1 ? p[1] : "";
                    int port = 0; if (p.Length > 2) int.TryParse(p[2], out port);
                    cur.Port = port;
                    double sp = 0; if (p.Length > 3) double.TryParse(p[3], out sp);
                    cur.SpeedKB = sp;
                    int dl = 0; if (p.Length > 4) int.TryParse(p[4], out dl);
                    cur.Delay = dl;
                    blk = new StringBuilder();
                    continue;
                }
                if (blk != null) blk.AppendLine(l);
            }
            if (cur != null && blk != null)
            {
                cur.Block = blk.ToString().TrimEnd();
                if (cur.Block.Length > 0) list.Add(cur);
            }
            foreach (Node n in list)
            {
                string nm = NodeName(n.Block);
                n.Name = nm.Length > 0 ? nm : n.Type + "-" + n.Server;
            }
            return list;
        }

        // ---------------- 配置生成 ----------------
        /// <summary>分流相关的可调项，设置页改动直接反映到生成的配置里。</summary>
        public class RouteOpts
        {
            public string Mode = "rule";                     // rule / global / direct
            public bool DomesticDirect = true;               // 国内直连
            public string Dns = "223.5.5.5,119.29.29.29";    // DNS 列表，逗号分隔
            public bool Sniffer = true;                      // 协议嗅探
            public bool AllowLan = false;                    // 允许局域网共用
            public string CustomRules = "";                  // 自定义规则，一行一条
            public bool Ipv6 = false;                        // 允许内核走 IPv6
        }

        public static string BuildConfig(List<Node> nodes, string groupName, List<string> groupMembers,
                                        int mixedPort, int ctrlPort, bool withGeo)
        {
            return BuildConfig(nodes, groupName, groupMembers, mixedPort, ctrlPort, withGeo, null);
        }

        public static string BuildConfig(List<Node> nodes, string groupName, List<string> groupMembers,
                                        int mixedPort, int ctrlPort, bool withGeo, RouteOpts opt)
        {
            if (opt == null) opt = new RouteOpts();
            string dnsList = "[\"" + (opt.Dns == null ? "" : opt.Dns)
                .Replace("，", ",").Replace(" ", "")
                .Replace(",", "\", \"") + "\"]";
            if (dnsList.Length <= 5) dnsList = "[\"223.5.5.5\", \"119.29.29.29\"]";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("mixed-port: " + mixedPort);
            sb.AppendLine("allow-lan: " + (opt.AllowLan ? "true" : "false"));
            if (opt.AllowLan) sb.AppendLine("bind-address: \"*\"");
            sb.AppendLine("mode: " + (opt.Mode == "global" ? "global" : (opt.Mode == "direct" ? "direct" : "rule")));
            sb.AppendLine("log-level: warning");                 // 运行期只记告警，减少磁盘与 UI 开销
            sb.AppendLine("ipv6: " + (opt.Ipv6 ? "true" : "false"));
            sb.AppendLine("unified-delay: true");
            sb.AppendLine("tcp-concurrent: true");                 // 多 IP 并发建连，首包更快
            sb.AppendLine("find-process-mode: off");              // 不再逐连接枚举进程
            sb.AppendLine("geo-auto-update: false");
            sb.AppendLine("keep-alive-interval: 30");
            sb.AppendLine("keep-alive-idle: 600");
            sb.AppendLine("external-controller: 127.0.0.1:" + ctrlPort);
            sb.AppendLine("secret: \"np\"");
            sb.AppendLine("profile:");
            sb.AppendLine("  store-selected: false");
            sb.AppendLine("  store-fakeip: false");
            sb.AppendLine("dns:");
            sb.AppendLine("  enable: true");
            sb.AppendLine("  ipv6: " + (opt.Ipv6 ? "true" : "false"));
            sb.AppendLine("  enhanced-mode: fake-ip");
            sb.AppendLine("  fake-ip-range: 198.18.0.1/16");
            sb.AppendLine("  use-hosts: false");
            sb.AppendLine("  nameserver: " + dnsList);
            sb.AppendLine("  proxy-server-nameserver: " + dnsList);
            sb.AppendLine("  fake-ip-filter:");
            sb.AppendLine("    - \"*.lan\"");
            sb.AppendLine("    - \"*.local\"");
            sb.AppendLine("    - \"+.msftconnecttest.com\"");
            sb.AppendLine("    - \"+.msftncsi.com\"");
            sb.AppendLine("    - \"localhost.ptlogin2.qq.com\"");
            sb.AppendLine("    - \"+.stun.*.*\"");
            // 协议嗅探：让走 IP 的连接也能命中域名规则，回流直连更准
            sb.AppendLine("sniffer:");
            sb.AppendLine("  enable: " + (opt.Sniffer ? "true" : "false"));
            sb.AppendLine("  parse-pure-ip: true");
            sb.AppendLine("  override-destination: true");
            sb.AppendLine("  sniff:");
            sb.AppendLine("    TLS:");
            sb.AppendLine("      ports: [443, 8443]");
            sb.AppendLine("    HTTP:");
            sb.AppendLine("      ports: [80, 8080-8880]");
            sb.AppendLine("    QUIC:");
            sb.AppendLine("      ports: [443, 8443]");
            sb.AppendLine("  force-domain:");
            sb.AppendLine("    - \"+.v2ex.com\"");
            sb.AppendLine("  skip-domain:");
            sb.AppendLine("    - \"Mijia Cloud\"");
            sb.AppendLine("    - \"dlg.io.mi.com\"");
            sb.AppendLine("proxies:");
            HashSet<string> used = new HashSet<string>();
            List<string> names = new List<string>();
            foreach (Node n in nodes)
            {
                string nm = n.Name == null ? "" : n.Name.Trim();
                if (nm.Length == 0) nm = n.Type + "-" + n.Server;
                string baseName = nm;
                int k = 2;
                while (!used.Add(nm)) { nm = baseName + " #" + k; k++; }
                n.Name = nm;
                names.Add(nm);
                sb.AppendLine(BlockForYaml(RetagBlock(n.Block, nm)));
            }
            if (groupMembers == null || groupMembers.Count != nodes.Count) groupMembers = names;
            sb.AppendLine("proxy-groups:");
            sb.AppendLine("  - name: \"" + groupName + "\"");
            sb.AppendLine("    type: select");
            sb.AppendLine("    proxies:");
            foreach (string g in names) sb.AppendLine("      - \"" + g.Replace("\"", "") + "\"");
            sb.AppendLine("rules:");
            // 自定义规则放最前面，用户写的规则优先级最高
            if (opt.CustomRules != null)
            {
                foreach (string raw in opt.CustomRules.Replace("\r", "").Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length < 5) continue;
                    if (line.StartsWith("#") || line.StartsWith("//")) continue;
                    if (line.StartsWith("-")) line = line.Substring(1).Trim();
                    // 只接受「类型,值[,策略]」这种写法，防止把半截 YAML 塞进配置里把内核带崩
                    if (line.IndexOf(',') < 0) continue;
                    sb.AppendLine("  - " + line);
                }
            }
            if (opt.DomesticDirect)
            {
                sb.AppendLine("  - DOMAIN-SUFFIX,cn,DIRECT");
                if (withGeo)
                {
                    sb.AppendLine("  - GEOSITE,cn,DIRECT");
                    sb.AppendLine("  - GEOIP,LAN,DIRECT,no-resolve");
                    sb.AppendLine("  - GEOIP,CN,DIRECT");
                }
            }
            sb.AppendLine("  - MATCH," + groupName);
            return sb.ToString();
        }

        // ---------------- 系统代理 ----------------
        [System.Runtime.InteropServices.DllImport("wininet.dll", SetLastError = true)]
        static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        const string INET_KEY = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

        static string ProxyBakPath { get { return Path.Combine(DataDir, "proxy-backup.bak"); } }

        static string B64(string s)
        {
            if (s == null) return "~";
            return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s));
        }

        static string UnB64(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Trim() == "~") return null;
            try { return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(s.Trim())); }
            catch { return null; }
        }

        /// 首次改写系统代理前，把用户原本的设置整份留底（含 PAC 地址），退出时原样回写
        public static void BackupSystemProxy()
        {
            try
            {
                if (File.Exists(ProxyBakPath)) return;
                string en = "", sv = null, ov = null, ac = null;
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, false))
                {
                    if (k != null)
                    {
                        object o = k.GetValue("ProxyEnable");
                        en = o == null ? "0" : o.ToString();
                        o = k.GetValue("ProxyServer"); sv = o == null ? null : o.ToString();
                        o = k.GetValue("ProxyOverride"); ov = o == null ? null : o.ToString();
                        o = k.GetValue("AutoConfigURL"); ac = o == null ? null : o.ToString();
                    }
                }
                File.WriteAllText(ProxyBakPath, en + "\n" + B64(sv) + "\n" + B64(ov) + "\n" + B64(ac), System.Text.Encoding.UTF8);
                Log("已备份系统代理原始设置");
            }
            catch (Exception ex) { Log("备份系统代理失败: " + ex.Message); }
        }

        public static void SetSystemProxy(bool enable, string server)
        {
            if (!enable) { RestoreSystemProxy(); return; }
            try
            {
                BackupSystemProxy();
                string ov = null;
                try
                {
                    using (Microsoft.Win32.RegistryKey kb = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, false))
                    {
                        if (kb != null) { object o = kb.GetValue("ProxyOverride"); ov = o == null ? null : o.ToString(); }
                    }
                }
                catch { }
                if (string.IsNullOrEmpty(ov)) ov = "localhost;127.*;10.*;172.16.*;192.168.*;<local>";
                else if (ov.IndexOf("<local>") < 0) ov = ov + ";<local>";
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, true))
                {
                    if (key == null) { Log("系统代理设置失败：无注册表写入权限"); return; }
                    key.SetValue("ProxyEnable", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    key.SetValue("ProxyServer", server, Microsoft.Win32.RegistryValueKind.String);
                    key.SetValue("ProxyOverride", ov, Microsoft.Win32.RegistryValueKind.String);
                    // 关键：系统里如果还留着 PAC 脚本地址，WinINET / Chrome 会优先按 PAC 走（PAC 里没写代理就等于直连），
                    // 表现就是「界面显示系统代理已开启，浏览器却打不开国外站点」。PAC 原值上面已经备份，退出时原样回写。
                    try
                    {
                        object ac = key.GetValue("AutoConfigURL");
                        if (ac != null)
                        {
                            key.DeleteValue("AutoConfigURL", false);
                            Log("系统里原有 PAC 脚本，已临时摘除（还原系统代理时会写回）");
                        }
                    }
                    catch { }
                }
                InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                Log("系统代理已指向 " + server);
            }
            catch (Exception ex) { Log("系统代理设置失败: " + ex.Message); }
        }

        /// 还原用户原始代理设置（没有备份时退回直连），并把备份清掉
        public static void RestoreSystemProxy()
        {
            try
            {
                bool restored = false;
                if (File.Exists(ProxyBakPath))
                {
                    string[] lines = File.ReadAllLines(ProxyBakPath, System.Text.Encoding.UTF8);
                    if (lines.Length >= 4)
                    {
                        string en = lines[0].Trim();
                        string sv = UnB64(lines[1]);
                        // 备份里存的本来就是本机代理地址，说明那是上一次运行留下的残值，
                        // 再写回去就成了"永远清不掉的 127.0.0.1:789x"，360 会一直报浏览器代理配置异常
                        if (sv != null && (sv.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0
                                           || sv.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0)) sv = null;
                        string ov = UnB64(lines[2]);
                        string ac = UnB64(lines[3]);
                        using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, true))
                        {
                            if (key != null)
                            {
                                if (en == "1") key.SetValue("ProxyEnable", 1, Microsoft.Win32.RegistryValueKind.DWord);
                                else key.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);

                                if (sv == null) { try { key.DeleteValue("ProxyServer", false); } catch { } }
                                else key.SetValue("ProxyServer", sv, Microsoft.Win32.RegistryValueKind.String);

                                if (ov == null) { try { key.DeleteValue("ProxyOverride", false); } catch { } }
                                else key.SetValue("ProxyOverride", ov, Microsoft.Win32.RegistryValueKind.String);

                                if (ac == null) { try { key.DeleteValue("AutoConfigURL", false); } catch { } }
                                else key.SetValue("AutoConfigURL", ac, Microsoft.Win32.RegistryValueKind.String);
                                restored = true;
                            }
                        }
                    }
                }
                if (!restored)
                {
                    using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, true))
                    {
                        if (key != null) key.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                }
                InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                try { File.Delete(ProxyBakPath); } catch { }
                Log("系统代理已还原" + (restored ? "（原始设置已回写）" : "（无备份，已切直连）"));
            }
            catch (Exception ex) { Log("还原系统代理失败: " + ex.Message); }
        }

        /// 当前系统代理是否指向本机回环（即本程序写进去的那种形态）
        public static bool SystemProxyPointsToLocal(out string server)
        {
            server = null;
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, false))
                {
                    if (k == null) return false;
                    object o = k.GetValue("ProxyEnable");
                    if (o == null || o.ToString() != "1") return false;
                    o = k.GetValue("ProxyServer");
                    if (o == null) return false;
                    server = o.ToString();
                    return server.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0
                        || server.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// 残留清理：ProxyEnable 已经关了，但 ProxyServer 还指着 127.0.0.1:789x。
        /// 这种残留不影响上网，可 360 断网急救箱会把「浏览器配置」判成异常；顺手清掉，别让用户被弹窗吓到。
        /// </summary>
        public static bool CleanProxyLeftover()
        {
            try
            {
                string srv;
                if (SystemProxyPointsToLocal(out srv)) return false;   // 代理还开着，不动
                bool cleaned = false;
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(INET_KEY, true))
                {
                    if (k != null)
                    {
                        object o = k.GetValue("ProxyServer");
                        string v = o == null ? null : o.ToString();
                        if (v != null && (v.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0
                                          || v.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            try { k.DeleteValue("ProxyServer", false); cleaned = true; } catch { }
                            try { if (k.GetValue("ProxyOverride") != null) k.DeleteValue("ProxyOverride", false); } catch { }
                        }
                    }
                }
                if (cleaned)
                {
                    InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                    InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                    Log("清理了系统代理残留项（ProxyEnable 已关，ProxyServer 仍指向本机），避免安全软件报浏览器代理异常");
                }
                return cleaned;
            }
            catch { return false; }
        }

        /// 启动自愈：上次退出/被强杀把系统代理留在了本机端口，开机就整机断网。
        /// 这里只要发现系统代理指着本机回环，就一律先还原——本实例还没开代理，没有接管的理由；
        /// 就算那个端口上还挂着一个孤儿内核（上次被强杀没收拾掉），它跑的是旧配置、旧节点，
        /// 系统代理指着它只会出现「能上网但国外站点打不开」这种更隐蔽的假连接。
        public static bool HealStaleSystemProxy(int fallbackPort)
        {
            try
            {
                string srv;
                if (!SystemProxyPointsToLocal(out srv)) return false;
                int p = fallbackPort;
                int idx = srv.LastIndexOf(':');
                if (idx > 0)
                {
                    int q;
                    if (int.TryParse(srv.Substring(idx + 1).Trim(), out q) && q > 0) p = q;
                }
                bool alive = PortListening(p);
                Log("发现系统代理残留指向本机 " + p + (alive ? "（端口上还有孤儿内核）" : "（端口已无监听）") + "，启动即还原");
                RestoreSystemProxy();
                return true;
            }
            catch { return false; }
        }

        // ---------------- 系统代理守护进程 ----------------
        // 主程序被强杀 / 崩溃 / 被安全软件结束进程时，进程退出事件根本来不及执行，
        // 系统代理就永久停在 127.0.0.1:7896 这个已经没人监听的端口上——浏览器全部 ERR_PROXY_CONNECTION_FAILED，
        // 360 断网急救箱也会一直报「浏览器配置异常」。所以代理一开就拉一个独立的小守护进程，
        // 它只做一件事：盯着主进程，主进程一没，立刻把系统代理还原成原样。
        static System.Diagnostics.Process guardProc = null;

        public static bool PortListening(int port)
        {
            try
            {
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect("127.0.0.1", port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(300) && c.Connected;
                    try { c.EndConnect(ar); } catch { }
                    return ok;
                }
            }
            catch { return false; }
        }

        public static void SpawnProxyGuard(int parentPid, int port)
        {
            try
            {
                if (guardProc != null)
                {
                    try { if (!guardProc.HasExited) return; } catch { }
                }
                string exe = System.Windows.Forms.Application.ExecutablePath;
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe,
                    "--guard " + parentPid + " " + port);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = System.IO.Path.GetDirectoryName(exe);
                guardProc = System.Diagnostics.Process.Start(psi);
                Log("[guard] 系统代理守护进程已启动 pid=" + guardProc.Id + " 盯 " + parentPid + " 端口 " + port);
            }
            catch (Exception ex) { Log("[guard] 守护进程启动失败: " + ex.Message); }
        }

        public static void StopProxyGuard()
        {
            try { if (guardProc != null && !guardProc.HasExited) guardProc.Kill(); } catch { }
            guardProc = null;
        }

        /// 守护进程主体：主进程活着就一直等；主进程没了就检查系统代理并还原
        public static int GuardLoop(int parentPid, int port)
        {
            Log("[guard] 守护进程运行中，监控主进程 " + parentPid + " / 端口 " + port);
            DateTime deadline = DateTime.Now.AddHours(12);
            while (DateTime.Now < deadline)
            {
                Thread.Sleep(1200);
                bool alive = false;
                try
                {
                    System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(parentPid);
                    alive = !p.HasExited && p.ProcessName.ToLower().IndexOf("airport") >= 0;
                }
                catch { alive = false; }
                if (alive) continue;

                // 关键：旧实例被杀/崩溃后立刻又起了新实例时，旧守护不能把新实例刚设好的系统代理还原掉，
                // 否则会出现「刚开代理又变直连 / 关掉某个选项才联网」这种怪现象。
                bool otherAlive = false;
                try
                {
                    foreach (System.Diagnostics.Process q in System.Diagnostics.Process.GetProcessesByName("AirPort"))
                        if (q.Id != System.Diagnostics.Process.GetCurrentProcess().Id) { otherAlive = true; break; }
                }
                catch { }
                if (otherAlive)
                {
                    Log("[guard] 检测到还有 AirPort 实例在运行，跳过系统代理还原");
                    return 0;
                }
                Thread.Sleep(1500);   // 给刚起来的实例一点时间把内核端口拉起来
                string srv;
                bool points = SystemProxyPointsToLocal(out srv);
                Log("[guard] 主进程已退出，系统代理指向本机=" + points + " server=" + (srv == null ? "" : srv));
                if (points && !PortListening(port))
                {
                    RestoreSystemProxy();
                    CleanProxyLeftover();
                    Log("[guard] 已还原系统代理，避免整机断网");
                }
                return 0;
            }
            return 0;
        }

        public static void SaveSettings(string json)
        {
            try { File.WriteAllText(Path.Combine(DataDir, "settings.json"), json, Encoding.UTF8); } catch { }
        }

        public static string LoadSettings()
        {
            try
            {
                string p = Path.Combine(DataDir, "settings.json");
                if (File.Exists(p)) return File.ReadAllText(p, Encoding.UTF8);
            }
            catch { }
            return null;
        }
    }
}
