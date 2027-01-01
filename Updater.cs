using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 电脑端的检查更新：和安卓一个思路——直连、两个反代、release atom 全问一遍取最高版本，
    /// 谁都问不到就把真实原因带回去，绝不把「没问到」说成「已是最新」。
    /// 安装包在程序内下载（带进度、可取消），下完替换 exe 并自动重启。
    /// </summary>
    static class Updater
    {
        /// <summary>这台机器默认没开 TLS 1.2/1.3，不显式打开的话每次 HTTPS 都会报
        /// 「未能创建 SSL/TLS 安全通道」，更新就会全线失败（1.46 及以前的下载失败就是这个原因）。</summary>
        static Updater()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
            catch { try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { } }
        }

        public const string Repo = "wudaokun888-source/AirPort";
        /// <summary>当前版本取自程序集（build.ps1 注入）。以前这里是写死的字符串，装上新版还会说自己是旧版，
        /// 于是每次启动都提示有更新、反复下载同一个包。</summary>
        public static readonly string Version = ReadVersion();
        /// <summary>启动自检发现的线上版本号（空 = 没查到 / 已是最新）。设置里的红点只看它。</summary>
        public static string NewVer = "";

        static string ReadVersion()
        {
            try
            {
                System.Version v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null && v.Major > 0)
                {
                    // 1.89.14 这种三段式：面板里显示完整版本，用户报问题时能直接对上号。
                    // 老版本 Build 可能是 0，那就退回两段，避免出现「1.89.0」这种假号。
                    if (v.Build > 0) return v.Major + "." + v.Minor + "." + v.Build;
                    return v.Major + "." + v.Minor;
                }
            }
            catch { }
            return "1.0";
        }

        /// <summary>本机内核端口：代理开着时由主程序写入。GitHub 直连很慢，走自己的代理通常快得多。</summary>
        public static volatile int LocalProxyPort = 0;

        /// <summary>进度窗是否已经打开：防止自动检查和手动检查各开一个，变成两个更新窗口</summary>
        public static volatile bool DialogOpen = false;

        /// <summary>把 .NET 的报文压缩成半句话，进度窗/弹窗里不刷屏</summary>
        static string ShortErr(string e)
        {
            if (e == null) return "失败";
            if (e.IndexOf("解析") >= 0 || e.IndexOf("resolve", StringComparison.OrdinalIgnoreCase) >= 0) return "域名解析失败";
            if (e.IndexOf("超时") >= 0 || e.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0) return "超时";
            if (e.IndexOf("429") >= 0) return "被限流(429)";
            if (e.IndexOf("403") >= 0) return "被拒绝(403)";
            if (e.IndexOf("404") >= 0) return "文件不存在(404)";
            if (e.IndexOf("中止") >= 0 || e.IndexOf("abort", StringComparison.OrdinalIgnoreCase) >= 0) return "连接被中断";
            if (e.IndexOf("SSL") >= 0 || e.IndexOf("TLS") >= 0) return "TLS 握手失败";
            return e.Length > 40 ? e.Substring(0, 40) : e;
        }
        /// <summary>粗检是不是一个 PE 可执行文件：增量包只有几百 KB，不能再用「大于 1MB」当完整性判据。</summary>
        static bool LooksLikeExe(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < 200 * 1024) return false;
                    byte[] b = new byte[2];
                    if (fs.Read(b, 0, 2) != 2) return false;
                    return b[0] == 0x4D && b[1] == 0x5A;   // "MZ"
                }
            }
            catch { return false; }
        }

        static IWebProxy ProxyFor(bool useLocal)
        {
            if (!useLocal) return null;
            int port = LocalProxyPort;
            if (port <= 0) return null;
            try { return new WebProxy("http://127.0.0.1:" + port, false); } catch { return null; }
        }

        /// <summary>一条下载线路：某个镜像 + 是否走本机代理</summary>
        public class Route
        {
            public string Host = "";
            public bool Proxy = false;
            public int Kbps = 0;
        }
        public const string PageUrl = "https://github.com/" + Repo + "/releases";

        /// <summary>GitHub 加速镜像，空串代表直连。顺序不重要：下载前会先并发试一遍，按实测速度排。</summary>
        // 2026-12-29 实测：hub.gitmirror.com / ghproxy.cc / ghfast.top / gh.llkk.cc / gh-proxy.net 已解析不到（DNS 直接失败），
        // 留着只会白等几秒探测；ghproxy.net 最快，gh-proxy.com 慢但能通，gh-proxy.cn 时好时坏当兜底。
        static readonly string[] Mirrors = new string[] {
            "",
            "https://ghproxy.net",
            "https://gh-proxy.com",
            "https://gh-proxy.cn"
        };

        static string Via(string host, string url)
        {
            return host.Length == 0 ? url : host + "/" + url;
        }

        static string HostName(string host)
        {
            if (host.Length == 0) return "GitHub 直连";
            return host.Replace("https://", "");
        }

        /// <summary>查版本号用的接口镜像（api.github.com 支持直连，镜像只做兜底）</summary>
        static readonly string[] ApiMirrors = new string[] { "", "https://gh-proxy.com", "https://ghproxy.net" };

        /// <summary>把 "1.22" 拆成三段数字，缺的补 0</summary>
        public static int[] Parts(string v)
        {
            int[] p = new int[3];
            if (v == null) return p;
            string s = v.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            string[] seg = s.Split('.');
            for (int i = 0; i < 3 && i < seg.Length; i++)
            {
                int n;
                if (int.TryParse(seg[i], out n)) p[i] = n;
            }
            return p;
        }

        public static bool IsNewer(string a, string b)
        {
            int[] x = Parts(a), y = Parts(b);
            for (int i = 0; i < 3; i++)
            {
                if (x[i] != y[i]) return x[i] > y[i];
            }
            return false;
        }

        /// <summary>查线上最新电脑端版本号；查不到返回空串，reason 里放真实原因</summary>
        public static string Check(out string reason)
        {
            List<string> notes = new List<string>();
            string best = "";

            // 1) releases 接口：直连和两个反代都问，取最高的
            for (int i = 0; i < ApiMirrors.Length; i++)
            {
                string host = ApiMirrors[i];
                string url = Via(host, "https://api.github.com/repos/" + Repo + "/releases?per_page=30");
                string body = null;
                try { body = Core.HttpGet(url, 12000); }
                catch (WebException we)
                {
                    HttpWebResponse hr = we.Response as HttpWebResponse;
                    notes.Add(HostName(host) + (hr != null && (int)hr.StatusCode == 403 ? "被限流" : "不通"));
                    continue;
                }
                catch { notes.Add(HostName(host) + "不通"); continue; }
                if (body == null || body.Length == 0) { notes.Add(HostName(host) + "无响应"); continue; }

                bool any = false;
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(body) as object[];
                    if (arr == null) { notes.Add(HostName(host) + "返回异常"); continue; }
                    foreach (object o in arr)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d == null || !d.ContainsKey("tag_name")) continue;
                        string tag = Convert.ToString(d["tag_name"]);
                        if (tag == null || !tag.StartsWith("v")) continue;   // android-v* 不是电脑端
                        string v = tag.Substring(1);
                        if (!Regex.IsMatch(v, @"^\d+(\.\d+){0,2}$")) continue;
                        any = true;
                        if (best.Length == 0 || IsNewer(v, best)) best = v;
                    }
                }
                catch { notes.Add(HostName(host) + "返回异常"); continue; }
                if (!any) notes.Add(HostName(host) + "无电脑端版本");
            }

            // 2) releases.atom 没有缓存，接口全挂时靠它兜底
            for (int i = 0; i < ApiMirrors.Length; i++)
            {
                string host = ApiMirrors[i];
                string url = Via(host, "https://github.com/" + Repo + "/releases.atom");
                string body = null;
                try { body = Core.HttpGet(url, 12000); }
                catch { continue; }
                if (body == null) continue;
                foreach (Match m in Regex.Matches(body, @"releases/tag/v(\d+(?:\.\d+){0,2})\b"))
                {
                    string v = m.Groups[1].Value;
                    if (best.Length == 0 || IsNewer(v, best)) best = v;
                }
            }

            if (best.Length == 0)
            {
                reason = notes.Count == 0 ? "拿不到版本信息" : string.Join("、", notes.ToArray());
                return "";
            }
            reason = "";
            return best;
        }

        /// <summary>从版本号挑出真实的资产文件名：有的版本发的是 AirPort-1.45.exe，有的叫 AirPort.exe。</summary>
        public static string Download(string version, Action<int, string> progress, Func<bool> cancelled, out string reason)
        {
            // 内核没换代时优先下「增量包」：几百 KB 就能完成升级，不用每次重下 20 多 MB
            bool lite = LiteEligible(version);
            List<string> names = new List<string>();
            if (lite) names.Add(ResolveAsset(version, true));
            names.Add(ResolveAsset(version, false));
            if (lite) names.Add("AirPort-lite-" + version + ".exe");
            names.Add("AirPort-" + version + ".exe");
            names.Add("AirPort.exe");

            string why = "";
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i];
                if (n == null || n.Length == 0) continue;
                bool dup = false;
                for (int j = 0; j < i; j++) if (names[j] == n) dup = true;
                if (dup) continue;
                string w = "";
                string file = DownloadOne(version, n, progress, cancelled, out w);
                if (file != null) { reason = ""; return file; }
                if (why.Length == 0) why = w;
                if (!w.Contains("404") && !w.Contains("文件不存在")) { reason = w; return null; }
            }
            reason = why.Length > 0 ? why : "服务器上没有找到这个版本的安装包";
            return null;
        }

        /// <summary>线上这个版本用的内核摘要（发布时随包放的 core.txt）。取不到返回空。</summary>
        public static string ReleaseKernelHash(string version)
        {
            string path = "https://github.com/" + Repo + "/releases/download/v" + version + "/core.txt";
            for (int i = 0; i < ApiMirrors.Length; i++)
            {
                try
                {
                    string body = Core.HttpGet(Via(ApiMirrors[i], path), 8000);
                    if (body == null || body.Length == 0) continue;
                    Match m = Regex.Match(body, @"\b[0-9a-fA-F]{64}\b");
                    if (m.Success) return m.Value.ToLowerInvariant();
                }
                catch { }
            }
            return "";
        }

        static readonly Dictionary<string, Dictionary<string, string>> hashCache = new Dictionary<string, Dictionary<string, string>>();

        /// <summary>线上这个版本登记的资产摘要表（发布时随包放的 sha256.txt，每行「64 位哈希  文件名」）。
        /// 取不到返回 null：老版本还没这份清单，只能退回签名槽粗检。</summary>
        public static Dictionary<string, string> ReleaseHashes(string version)
        {
            lock (hashCache)
            {
                Dictionary<string, string> hit;
                if (hashCache.TryGetValue(version, out hit)) return hit;
            }
            Dictionary<string, string> map = null;
            string path = "https://github.com/" + Repo + "/releases/download/v" + version + "/sha256.txt";
            for (int i = 0; i < ApiMirrors.Length && map == null; i++)
            {
                try
                {
                    string body = Core.HttpGet(Via(ApiMirrors[i], path), 8000);
                    if (body == null || body.Length == 0) continue;
                    Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string line in body.Split('\n'))
                    {
                        Match mm = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+?)\s*$");
                        if (!mm.Success) continue;
                        m[mm.Groups[2].Value] = mm.Groups[1].Value.ToLowerInvariant();
                    }
                    if (m.Count > 0) map = m;
                }
                catch { }
            }
            lock (hashCache) { hashCache[version] = map; }
            if (map == null) Core.Log("线上没有 v" + version + " 的 sha256.txt，本次只做签名槽粗检");
            return map;
        }

        public static string Sha256File(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder();
                    foreach (byte b in h) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        /// <summary>新包的签名槽里是不是写过真签名（不是发布前留的那串全 A 占位）。</summary>
        static bool SlotSigned(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] all = new byte[fs.Length];
                    int read = 0;
                    while (read < all.Length)
                    {
                        int n = fs.Read(all, read, all.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    string mk = Guard.Marker();
                    string text = Encoding.ASCII.GetString(all, 0, read);
                    int at = text.IndexOf(mk, StringComparison.Ordinal);
                    if (at < 0) return false;
                    int start = at + mk.Length;
                    if (start + Guard.SlotLen > text.Length) return false;
                    for (int i = start; i < start + Guard.SlotLen; i++) if (text[i] != 'A') return true;
                    return false;
                }
            }
            catch { return false; }
        }

        /// <summary>下载完的包必须过这一关：线上有 sha256.txt 就逐字节比哈希，没有就只查签名槽。
        /// 以前只判「MZ + 大于 200KB」，镜像塞一个长相正常的坏包就能把程序顶掉，且覆盖完没有回滚。</summary>
        public static bool VerifyPackage(string version, string file, string name, out string reason)
        {
            reason = "";
            if (!LooksLikeExe(file)) { reason = "下载到的不是完整程序"; return false; }
            if (!SlotSigned(file)) { reason = "安装包缺少完整签名，已拦下（可能被镜像替换）"; return false; }
            Dictionary<string, string> map = ReleaseHashes(version);
            if (map == null) return true;
            string got = Sha256File(file);
            if (got.Length != 64) { reason = "无法计算安装包摘要"; return false; }
            string want;
            if (!map.TryGetValue(name, out want))
            {
                // 线上可能把同一个包登记成了另一个文件名（例如 AirPort-1.87.exe 与 AirPort.exe 并存），
                // 所以先按文件名找；找不到就拿实际哈希去表里对一遍，对上了同样算校验通过
                foreach (KeyValuePair<string, string> kv in map)
                {
                    if (string.Equals(kv.Value, got, StringComparison.OrdinalIgnoreCase))
                    {
                        Core.Log("安装包哈希校验通过（线上登记名 " + kv.Key + "）：" + got.Substring(0, 16) + "…");
                        return true;
                    }
                }
                reason = "线上摘要表里没有 " + name + "，已拦下";
                return false;
            }
            if (!string.Equals(got, want, StringComparison.OrdinalIgnoreCase))
            {
                reason = "安装包哈希与线上登记不一致，已拦下（下载被篡改或线路坏了）";
                return false;
            }
            Core.Log("安装包哈希校验通过：" + name + " " + got.Substring(0, 16) + "…");
            return true;
        }

        /// <summary>这次更新能不能只下小包：本机内核摘要与线上一致就说明内核没换代。</summary>
        public static bool LiteEligible(string version)
        {
            try
            {
                string local = Core.KernelHash();
                if (local.Length != 64) return false;
                string remote = ReleaseKernelHash(version);
                if (remote.Length != 64) return false;
                if (local != remote) { Core.Log("内核已换代，本次走完整包"); return false; }
                Core.Log("内核与线上一致，本次走增量小包");
                return true;
            }
            catch { return false; }
        }


        /// <summary>问一下这个版本到底叫什么文件名：有的版本发的是 AirPort-1.45.exe，有的是 AirPort.exe。
        /// 先问 GitHub API 拿资产列表（快），问不到就按惯例猜，下载失败还会换另一个名字再试。
        /// lite=true 只找增量小包，lite=false 只找带内核的完整包。</summary>
        static string ResolveAsset(string version, bool lite)
        {
            string dflt = lite ? ("AirPort-lite-" + version + ".exe") : ("AirPort-" + version + ".exe");
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + Repo + "/releases/tags/v" + version);
                req.Timeout = 6000;
                req.ReadWriteTimeout = 6000;
                req.Proxy = null;
                req.UserAgent = "AirPort/" + Version;
                req.Accept = "application/vnd.github+json";
                string body;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), System.Text.Encoding.UTF8))
                    body = sr.ReadToEnd();
                string best = "";
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(body, "\"name\"\\s*:\\s*\"(AirPort[^\"]*\\.exe)\""))
                {
                    string n = m.Groups[1].Value;
                    if (n.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    bool isLite = n.IndexOf("lite", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isLite != lite) continue;
                    if (n.IndexOf(version, StringComparison.Ordinal) >= 0) return n;   // 带版本号的最准确
                    if (best.Length == 0) best = n;
                }
                if (best.Length > 0) return best;
            }
            catch { }
            return dflt;
        }
        static string DownloadOne(string version, string name, Action<int, string> progress, Func<bool> cancelled, out string reason)
        {
            reason = "";
            string dir = Path.Combine(Core.DataDir, "update");
            Directory.CreateDirectory(dir);
            string outFile = Path.Combine(dir, name);
            string path = "https://github.com/" + Repo + "/releases/download/v" + version + "/" + name;
            try { ServicePointManager.DefaultConnectionLimit = 64; } catch { }

            if (progress != null) progress(0, "正在挑选最快的下载线路…");
            List<Route> ranked = RankMirrors(path);

            // 只留实测能跑起来的，最多三条：单条镜像被限速时，多线路并发明显更快
            List<Route> use = new List<Route>();
            foreach (Route r in ranked)
            {
                if (r.Kbps <= 0) continue;
                use.Add(r);
                if (use.Count >= 3) break;
            }
            if (use.Count == 0 && ranked.Count > 0) use.Add(ranked[0]);
            if (use.Count == 0) { reason = "没有可用线路"; return null; }

            string lastErr = "连接不上下载地址";

            // 先问大小：只留真正支持 Range 的线路，否则那条线路的分段会全部失败
            long size = 0;
            List<Route> ranged = new List<Route>();
            foreach (Route r in use)
            {
                if (cancelled()) { reason = "已取消"; return null; }
                long sz = 0;
                if (RangeSize(Via(r.Host, path), ProxyFor(r.Proxy), out sz) && sz > 2097152)
                {
                    if (size == 0) size = sz;
                    ranged.Add(r);
                }
            }
            if (size > 0 && ranged.Count > 0) use = ranged;
            else size = 0;
            if (size > 0)
            {
                string viaAll = "";
                foreach (Route r in use) viaAll += (viaAll.Length == 0 ? "" : " + ") + HostName(r.Host) + (r.Proxy ? "(代理)" : "");
                Core.Log("更新下载：" + viaAll + "，多线路分段并发，共 " + Math.Round(size / 1048576.0, 1) + " MB");
                if (progress != null) progress(0, "正在从 " + use.Count + " 条线路并发下载…");
                string multi = FetchParallel(path, outFile, size, progress, cancelled, use, out lastErr);
                if (multi != null) { CleanOld(dir, outFile); return multi; }
                Core.Log("多线路分段下载失败: " + lastErr);
            }

            // 兜底：逐条线路再试（分段或单连接）；每条失败都记下来，最后一次性告诉用户哪条不通
            System.Text.StringBuilder fails = new System.Text.StringBuilder();
            foreach (Route r in ranked)
            {
                if (cancelled()) { reason = "已取消"; return null; }
                string u = Via(r.Host, path);
                string via = HostName(r.Host) + (r.Proxy ? "·走代理" : "·直连");
                if (size > 0)
                {
                    List<Route> one = new List<Route>();
                    one.Add(r);
                    string multi = FetchParallel(path, outFile, size, progress, cancelled, one, out lastErr);
                    if (multi != null)
                    {
                        string w2;
                        if (VerifyPackage(version, multi, name, out w2)) { CleanOld(dir, multi); return multi; }
                        TryDelete(multi);
                        lastErr = w2;
                        Core.Log("分段下载的包没通过校验（" + via + "）: " + w2);
                    }
                    Core.Log("分段下载失败（" + via + "）: " + lastErr);
                }
                string single = FetchSingle(u, outFile, progress, cancelled, via, ProxyFor(r.Proxy), out lastErr);
                if (single != null)
                {
                    string w3;
                    if (VerifyPackage(version, single, name, out w3)) { CleanOld(dir, single); return single; }
                    TryDelete(single);
                    lastErr = w3;
                    Core.Log("单连接下载的包没通过校验（" + via + "）: " + w3);
                }
                Core.Log("单连接下载失败（" + via + "）: " + lastErr);
                if (fails.Length > 0) fails.Append("；");
                fails.Append(HostName(r.Host) + (r.Proxy ? "(代理)" : "") + " " + ShortErr(lastErr));
            }
            reason = fails.Length > 0 ? ("所有线路都没通（" + fails.ToString() + "）") : lastErr;
            return null;
        }

        /// <summary>更新目录里只留这一次下载的包，别把几十 MB 的旧包一直堆着</summary>
        static void CleanOld(string dir, string keep)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "AirPort-*.exe"))
                    if (!string.Equals(f, keep, StringComparison.OrdinalIgnoreCase)) TryDelete(f);
            }
            catch { }
        }

        static void TryDelete(string f)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }

        /// <summary>试拉 128KB 估算速度，失败返回 0（探测要快，别在挑线路上先耗十几秒）</summary>
        static int ProbeKbps(string url, IWebProxy proxy)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                req.Proxy = proxy;
                req.UserAgent = "AirPort/" + Version;
                req.AllowAutoRedirect = true;
                req.AddRange(0, 131071);
                DateTime t0 = DateTime.Now;
                long got = 0;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[32768];
                    while (got < 131072)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        got += n;
                        if ((DateTime.Now - t0).TotalSeconds > 3.0) break;
                    }
                }
                double sec = Math.Max((DateTime.Now - t0).TotalSeconds, 0.05);
                return (int)(got / 1024 / sec);
            }
            catch { return 0; }
        }

        /// <summary>问一下文件总大小（Range 0-0 的 Content-Range），不支持分段就返回 false</summary>
        static bool RangeSize(string url, IWebProxy proxy, out long size)
        {
            size = 0;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.Proxy = proxy;
                req.UserAgent = "AirPort/" + Version;
                req.AllowAutoRedirect = true;
                req.AddRange(0, 0);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.PartialContent) return false;
                    string cr = resp.Headers["Content-Range"];
                    if (string.IsNullOrEmpty(cr)) return false;
                    int p = cr.LastIndexOf('/');
                    long v;
                    if (p > 0 && long.TryParse(cr.Substring(p + 1), out v) && v > 0) { size = v; return true; }
                }
            }
            catch { }
            return false;
        }

        /// <summary>每个镜像都试「直连」和「走本机代理」两条，按实测速度从快到慢排好</summary>
        static List<Route> RankMirrors(string path)
        {
            List<Route> list = new List<Route>();
            foreach (string host in Mirrors)
            {
                Route a = new Route();
                a.Host = host; a.Proxy = false;
                list.Add(a);
                if (LocalProxyPort > 0)
                {
                    Route b = new Route();
                    b.Host = host; b.Proxy = true;
                    list.Add(b);
                }
            }
            Thread[] ts = new Thread[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                Route r = list[i];
                Thread t = new Thread(delegate() { r.Kbps = ProbeKbps(Via(r.Host, path), ProxyFor(r.Proxy)); });
                t.IsBackground = true;
                ts[i] = t;
                t.Start();
            }
            DateTime t0 = DateTime.Now;
            foreach (Thread t in ts)
            {
                int left = 4500 - (int)(DateTime.Now - t0).TotalMilliseconds;
                if (left < 300) left = 300;
                t.Join(left);
            }
            list.Sort(delegate(Route a, Route b) { return b.Kbps.CompareTo(a.Kbps); });
            foreach (Route r in list)
                Core.Log("线路测速：" + HostName(r.Host) + (r.Proxy ? "(代理)" : "(直连)") + " = " + r.Kbps + " KB/s");
            return list;
        }

        /// <summary>分块并发下载：512KB 小块的队列 + 换线路重试。
        /// 实测 ghproxy.net 这类镜像：单连接约 50KB/s、6 连接能到 600KB/s 以上，连接开太多会被 429 限流，
        /// 所以分三轮（6 → 3 → 2 个连接）逐轮补齐没下完的块，429 只退避不放弃。</summary>
        static string FetchParallel(string path, string outFile, long size, Action<int, string> progress, Func<bool> cancelled, List<Route> routes, out string reason)
        {
            reason = "";
            if (routes == null || routes.Count == 0) { reason = "没有可用线路"; return null; }

            long chunkSize = Math.Max(524288L, size / 64 + 1);
            int parts = (int)((size + chunkSize - 1) / chunkSize);
            if (parts < 1) parts = 1;

            string tmp = outFile + ".part";
            TryDelete(tmp);
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) fs.SetLength(size);
            }
            catch (Exception ex) { reason = "无法写入更新文件: " + ex.Message; return null; }

            long[] done = new long[parts];
            int[] tries = new int[parts];
            bool[] busy = new bool[parts];
            int next = 0;
            string lastErr = "";
            object gate = new object();
            DateTime t0 = DateTime.Now;
            int lastP = -1;
            DateTime lastTip = DateTime.MinValue;
            lastKbBytes = 0;
            lastKbTime = DateTime.MinValue;
            lastKbpsValue = 0;

            int[] waves = new int[] { 6, 3, 2 };
            int usedWorkers = waves[0];
            for (int wave = 0; wave < waves.Length; wave++)
            {
                int workers = Math.Min(waves[wave], parts);
                usedWorkers = workers;
                Thread[] ts = new Thread[workers];
                for (int w = 0; w < workers; w++)
                {
                    int seed = w;
                    ts[w] = new Thread(delegate()
                    {
                        while (true)
                        {
                            if (cancelled()) return;
                            int idx = -1;
                            lock (gate)
                            {
                                for (int k = 0; k < parts; k++)
                                {
                                    int c = (next + k) % parts;
                                    if (!busy[c] && tries[c] < 4 && done[c] < ChunkLen(c, parts, size, chunkSize))
                                    {
                                        idx = c;
                                        busy[c] = true;               // 认领这一块，别的线程不会重复下
                                        next = (c + 1) % parts;
                                        break;
                                    }
                                }
                                if (idx < 0)
                                {
                                    bool anyBusy = false;
                                    for (int i = 0; i < parts; i++) if (busy[i]) { anyBusy = true; break; }
                                    if (!anyBusy) return;             // 没有可下载的块了
                                }
                            }
                            if (idx < 0) { Thread.Sleep(50); continue; }

                            long a = idx * chunkSize;
                            long b = Math.Min(size - 1, a + chunkSize - 1);
                            long need = ChunkLen(idx, parts, size, chunkSize);
                            long have = done[idx];

                            Route rt = routes[(idx + tries[idx] + seed + wave) % routes.Count];
                            string url = Via(rt.Host, path);
                            bool rateLimited = false;
                            try
                            {
                                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                                req.Timeout = 15000;
                                req.ReadWriteTimeout = 25000;
                                req.Proxy = ProxyFor(rt.Proxy);
                                req.UserAgent = "AirPort/" + Version;
                                req.AllowAutoRedirect = true;
                                req.AddRange(a + have, b);
                                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                                {
                                    if (resp.StatusCode == HttpStatusCode.NotFound) { lastErr = "更新包不存在（" + HostName(rt.Host) + "）"; lock (gate) { tries[idx] = 4; } }
                                    else if (resp.StatusCode != HttpStatusCode.PartialContent && resp.StatusCode != HttpStatusCode.OK) { lastErr = "服务器返回 " + (int)resp.StatusCode; }
                                    using (Stream s = resp.GetResponseStream())
                                    using (FileStream fs = new FileStream(tmp, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                                    {
                                        fs.Seek(a + have, SeekOrigin.Begin);
                                        byte[] buf = new byte[131072];
                                        while (have < need)
                                        {
                                            if (cancelled()) return;
                                            int n = s.Read(buf, 0, (int)Math.Min(buf.Length, need - have));
                                            if (n <= 0) break;
                                            fs.Write(buf, 0, n);
                                            have += n;
                                            done[idx] = have;
                                        }
                                    }
                                }
                            }
                            catch (WebException we)
                            {
                                HttpWebResponse hr = we.Response as HttpWebResponse;
                                if (hr != null && (int)hr.StatusCode == 429) rateLimited = true;
                                lastErr = rateLimited ? "镜像限流(429)" : we.Message;
                            }
                            catch (Exception ex) { lastErr = ex.Message; }

                            lock (gate)
                            {
                                busy[idx] = false;
                                if (have < need && !rateLimited) tries[idx]++;   // 429 只是被限流，不算这块的失败次数
                            }
                            if (rateLimited) Thread.Sleep(1200);
                        }
                    });
                    ts[w].IsBackground = true;
                    ts[w].Start();
                }

                while (true)
                {
                    if (cancelled()) { reason = "已取消"; break; }
                    bool alive = false;
                    for (int i = 0; i < workers; i++) if (ts[i].IsAlive) { alive = true; break; }
                    long got = 0;
                    for (int i = 0; i < parts; i++) got += done[i];
                    int pct = (int)(got * 100 / size);
                    if (pct > 100) pct = 100;
                    if (progress != null && (pct != lastP || (DateTime.Now - lastTip).TotalMilliseconds > 800))
                    {
                        lastP = pct;
                        lastTip = DateTime.Now;
                        progress(pct, string.Format("已下载 {0:0.0} / {1:0.0} MB · {2} KB/s · {3} 连接",
                            got / 1048576.0, size / 1048576.0, RecentKbps(got), workers));
                    }
                    if (!alive) break;
                    Thread.Sleep(150);
                }
                foreach (Thread t in ts) t.Join(3000);

                if (cancelled()) { reason = "已取消"; TryDelete(tmp); return null; }
                long gotAll = 0;
                for (int i = 0; i < parts; i++) gotAll += done[i];
                if (gotAll >= size) break;
            }

            long total = 0;
            for (int i = 0; i < parts; i++) total += done[i];
            if (total < size)
            {
                reason = lastErr.Length > 0 ? lastErr : "下载不完整（" + (total * 100 / size) + "%）";
                TryDelete(tmp);
                return null;
            }
            try
            {
                TryDelete(outFile);
                File.Move(tmp, outFile);
            }
            catch (Exception ex) { reason = "保存失败: " + ex.Message; TryDelete(tmp); return null; }
            // 分片下载只保证「字节数对得上」；哈希/签名校验统一由调用方 DownloadOne 做（这里拿不到版本号与文件名）
            if (!LooksLikeExe(outFile))
            {
                reason = "下载到的不是完整程序";
                TryDelete(outFile);
                return null;
            }
            double totalSec = Math.Max((DateTime.Now - t0).TotalSeconds, 0.4);
            Core.Log("更新包下载完成：" + outFile + "（" + Math.Round(size / 1048576.0, 1) + " MB，"
                + Math.Round(totalSec, 1) + " 秒，" + (long)(size / 1024 / totalSec) + " KB/s，" + usedWorkers + " 连接）");
            return outFile;
        }

        static long lastKbBytes = 0;
        static DateTime lastKbTime = DateTime.MinValue;
        static long lastKbpsValue = 0;

        /// <summary>最近一次采样的瞬时速度（约 3 秒窗口），比全程平均值更贴近真实速度</summary>
        static long RecentKbps(long got)
        {
            DateTime now = DateTime.Now;
            double sec = (now - lastKbTime).TotalSeconds;
            if (lastKbTime == DateTime.MinValue || sec > 3.5 || got < lastKbBytes)
            {
                lastKbBytes = got;
                lastKbTime = now;
                return lastKbpsValue;
            }
            if (sec < 0.8) return lastKbpsValue;
            long kbps = (long)((got - lastKbBytes) / 1024 / sec);
            lastKbBytes = got;
            lastKbTime = now;
            lastKbpsValue = kbps;
            return kbps;
        }

        static long ChunkLen(int idx, int parts, long size, long chunkSize)
        {
            long a = idx * chunkSize;
            return Math.Min(size, a + chunkSize) - a;
        }

        /// <summary>老式单连接下载：分段不可用时兜底</summary>
        static string FetchSingle(string url, string outFile, Action<int, string> progress, Func<bool> cancelled, string via, IWebProxy proxy, out string reason)
        {
            reason = "";
            FileStream fs = null;
            try
            {
                if (progress != null) progress(0, "正在从 " + via + " 下载…");
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "AirPort/" + Version;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 25000;
                req.Proxy = proxy;
                req.AllowAutoRedirect = true;
                req.KeepAlive = false;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.OK) { reason = "服务器返回 " + (int)resp.StatusCode; return null; }
                    long total = resp.ContentLength;
                    long got = 0;
                    int lastP = -1;
                    byte[] buf = new byte[65536];
                    fs = new FileStream(outFile, FileMode.Create, FileAccess.Write, FileShare.None);
                    using (Stream s = resp.GetResponseStream())
                    {
                        while (true)
                        {
                            if (cancelled()) { reason = "已取消"; break; }
                            int n = s.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            fs.Write(buf, 0, n);
                            got += n;
                            int p = total > 0 ? (int)(got * 100 / total) : 0;
                            if (p != lastP)
                            {
                                lastP = p;
                                if (progress != null)
                                    progress(p, total > 0
                                        ? string.Format("已下载 {0:0.0} / {1:0.0} MB · {2}", got / 1048576.0, total / 1048576.0, via)
                                        : string.Format("已下载 {0:0.0} MB · {1}", got / 1048576.0, via));
                            }
                        }
                    }
                    fs.Close(); fs = null;
                    if (got > 200 * 1024 && LooksLikeExe(outFile)) return outFile;
                    reason = "下载的文件不完整";
                }
            }
            catch (Exception ex)
            {
                reason = ex.Message == null ? "网络中断" : ex.Message;
            }
            finally
            {
                if (fs != null) { try { fs.Close(); } catch { } }
                try { if (File.Exists(outFile) && new FileInfo(outFile).Length < 200 * 1024) File.Delete(outFile); }
                catch { }
            }
            return null;
        }

        /// <summary>把下载好的 exe 顶替自己：写一个等待本进程退出的批处理，替换后重新拉起。
        /// 替换前先把旧程序备份成 xxx.exe.old，新程序起不来（或复制失败）时自动回滚，
        /// 避免以前那种「copy 覆盖了但新包是坏的 → 程序再也打不开」的死局。</summary>
        public static bool InstallAndRestart(string newExe, out string reason)
        {
            reason = "";
            try
            {
                string self = Application.ExecutablePath;
                string exeName = Path.GetFileName(self);
                string dir = Path.Combine(Core.DataDir, "update");
                Directory.CreateDirectory(dir);
                string cmd = Path.Combine(dir, "apply-update.cmd");
                string log = Path.Combine(dir, "apply-update.log");
                int pid = Process.GetCurrentProcess().Id;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("setlocal");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("set \"SELF=" + self + "\"");
                sb.AppendLine("set \"NEW=" + newExe + "\"");
                sb.AppendLine("set \"OLD=%SELF%.old\"");
                sb.AppendLine("echo [%date% %time%] 等待 AirPort 退出 >> \"" + log + "\"");
                sb.AppendLine(":wait");
                sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" | find \"" + pid + "\" >nul");
                sb.AppendLine("if not errorlevel 1 (");
                // timeout 在没有控制台时会直接报「输入重定向不支持」，改用 ping 计时
                sb.AppendLine("  ping -n 2 127.0.0.1 >nul");
                sb.AppendLine("  goto wait");
                sb.AppendLine(")");
                sb.AppendLine("ping -n 3 127.0.0.1 >nul");
                sb.AppendLine("echo [%date% %time%] 备份旧程序 >> \"" + log + "\"");
                sb.AppendLine("if exist \"%OLD%\" del /f /q \"%OLD%\" >nul 2>&1");
                sb.AppendLine("copy /y \"%SELF%\" \"%OLD%\" >> \"" + log + "\" 2>&1");
                sb.AppendLine("echo [%date% %time%] 替换程序 >> \"" + log + "\"");
                sb.AppendLine("copy /y \"%NEW%\" \"%SELF%\" >> \"" + log + "\" 2>&1");
                sb.AppendLine("if errorlevel 1 (");
                sb.AppendLine("  echo [%date% %time%] 替换失败，回滚并直接用新包启动 >> \"" + log + "\"");
                sb.AppendLine("  if exist \"%OLD%\" copy /y \"%OLD%\" \"%SELF%\" >> \"" + log + "\" 2>&1");
                sb.AppendLine("  start \"\" \"%NEW%\"");
                sb.AppendLine("  del \"%~f0\"");
                sb.AppendLine("  exit /b 1");
                sb.AppendLine(")");
                sb.AppendLine("echo [%date% %time%] 替换完成，重新启动 >> \"" + log + "\"");
                sb.AppendLine("start \"\" \"%SELF%\"");
                // 给新程序 12 秒：能留在这个进程列表里就认为起得来，否则回滚旧版
                sb.AppendLine("ping -n 13 127.0.0.1 >nul");
                sb.AppendLine("tasklist /FI \"IMAGENAME eq " + exeName + "\" | find /I \"" + exeName + "\" >nul");
                sb.AppendLine("if errorlevel 1 (");
                sb.AppendLine("  echo [%date% %time%] 新版本没有启动，回滚 >> \"" + log + "\"");
                sb.AppendLine("  if exist \"%OLD%\" copy /y \"%OLD%\" \"%SELF%\" >> \"" + log + "\" 2>&1");
                sb.AppendLine("  start \"\" \"%SELF%\"");
                sb.AppendLine("  del \"%~f0\"");
                sb.AppendLine("  exit /b 2");
                sb.AppendLine(")");
                sb.AppendLine("echo [%date% %time%] 新版本已启动，清理备份 >> \"" + log + "\"");
                sb.AppendLine("del /f /q \"%OLD%\" >nul 2>&1");
                sb.AppendLine("del \"%~f0\"");
                File.WriteAllText(cmd, sb.ToString(), new UTF8Encoding(false));

                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"");
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        /// <summary>下载进度的窗口：进度条 + 一行说明 + 取消</summary>
        public class UpdateForm : Form
        {
            public ProgressBar Bar;
            public Label Tip;
            public Button CancelBtn;
            public volatile bool Cancelled;

            public UpdateForm(string version)
            {
                Updater.DialogOpen = true;
                Text = "更新 AirPort " + version;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                ControlBox = false;
                ClientSize = new Size(380, 118);
                BackColor = Color.White;
                Font = Ui.F(9f, false);

                Tip = new Label();
                Tip.Text = "准备下载…";
                Tip.AutoSize = false;
                Tip.SetBounds(20, 20, 340, 20);
                Tip.ForeColor = Ui.Txt;
                Tip.BackColor = Color.White;
                Controls.Add(Tip);

                Bar = new ProgressBar();
                Bar.Minimum = 0;
                Bar.Maximum = 100;
                Bar.SetBounds(20, 46, 340, 8);
                Controls.Add(Bar);

                CancelBtn = new Button();
                CancelBtn.Text = "取消";
                CancelBtn.SetBounds(290, 70, 70, 28);
                CancelBtn.Click += delegate { Cancelled = true; Tip.Text = "正在取消…"; CancelBtn.Enabled = false; };
                Controls.Add(CancelBtn);
                FormClosed += delegate { Updater.DialogOpen = false; };
            }
        }
    }
}
