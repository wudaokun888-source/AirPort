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
        public const string Repo = "wudaokun888-source/AirPort";
        /// <summary>当前版本取自程序集（build.ps1 注入）。以前这里是写死的字符串，装上新版还会说自己是旧版，
        /// 于是每次启动都提示有更新、反复下载同一个包。</summary>
        public static readonly string Version = ReadVersion();

        static string ReadVersion()
        {
            try
            {
                System.Version v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                if (v != null && v.Major > 0) return v.Major + "." + v.Minor;
            }
            catch { }
            return "1.0";
        }

        /// <summary>本机内核端口：代理开着时由主程序写入。GitHub 直连很慢，走自己的代理通常快得多。</summary>
        public static volatile int LocalProxyPort = 0;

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
        static readonly string[] Mirrors = new string[] {
            "https://gh-proxy.cn",
            "https://ghproxy.net",
            "https://gh-proxy.com",
            "https://ghfast.top",
            ""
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

        /// <summary>下载新版本 exe 到数据目录下的 update 文件夹，返回文件路径。
        /// 国内直连 GitHub 太慢：先并发试一遍镜像挑最快线路，再分 8 段并发下载。</summary>
        public static string Download(string version, Action<int, string> progress, Func<bool> cancelled, out string reason)
        {
            reason = "";
            string name = "AirPort-" + version + ".exe";
            string path = "https://github.com/" + Repo + "/releases/download/v" + version + "/" + name;
            string dir = Path.Combine(Core.DataDir, "update");
            Directory.CreateDirectory(dir);
            string outFile = Path.Combine(dir, name);
            try { ServicePointManager.DefaultConnectionLimit = 64; } catch { }

            if (progress != null) progress(0, "正在挑选最快的下载线路…");
            List<Route> routes = RankMirrors(path);
            string lastErr = "连接不上下载地址";

            foreach (Route r in routes)
            {
                if (cancelled()) { reason = "已取消"; return null; }
                string u = Via(r.Host, path);
                string via = HostName(r.Host) + (r.Proxy ? "·走代理" : "·直连");
                long size = 0;
                if (RangeSize(u, ProxyFor(r.Proxy), out size) && size > 2097152)
                {
                    Core.Log("更新下载：" + via + "，16 段并发，共 " + Math.Round(size / 1048576.0, 1) + " MB");
                    string multi = FetchParallel(u, outFile, size, progress, cancelled, via, ProxyFor(r.Proxy), out lastErr);
                    if (multi != null) { CleanOld(dir, outFile); return multi; }
                    Core.Log("分段下载失败（" + via + "）: " + lastErr);
                }
                string one = FetchSingle(u, outFile, progress, cancelled, via, ProxyFor(r.Proxy), out lastErr);
                if (one != null) { CleanOld(dir, outFile); return one; }
                Core.Log("单连接下载失败（" + via + "）: " + lastErr);
            }
            reason = lastErr;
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

        /// <summary>试拉 256KB 估算速度，失败返回 0</summary>
        static int ProbeKbps(string url, IWebProxy proxy)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.Proxy = proxy;
                req.UserAgent = "AirPort/" + Version;
                req.AllowAutoRedirect = true;
                req.AddRange(0, 262143);
                DateTime t0 = DateTime.Now;
                long got = 0;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[32768];
                    while (got < 262144)
                    {
                        int n = s.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        got += n;
                        if ((DateTime.Now - t0).TotalSeconds > 4.5) break;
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
                int left = 9000 - (int)(DateTime.Now - t0).TotalMilliseconds;
                if (left < 300) left = 300;
                t.Join(left);
            }
            list.Sort(delegate(Route a, Route b) { return b.Kbps.CompareTo(a.Kbps); });
            foreach (Route r in list)
                Core.Log("线路测速：" + HostName(r.Host) + (r.Proxy ? "(代理)" : "(直连)") + " = " + r.Kbps + " KB/s");
            return list;
        }

        /// <summary>8 段并发下载（单连接被限速时最有效），下完合并成一个文件</summary>
        static string FetchParallel(string url, string outFile, long size, Action<int, string> progress, Func<bool> cancelled, string via, IWebProxy proxy, out string reason)
        {
            reason = "";
            int parts = 16;
            long chunk = size / parts;
            if (chunk <= 0) { reason = "文件太小"; return null; }
            string tmp = outFile + ".part";
            TryDelete(tmp);
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) fs.SetLength(size);
            }
            catch (Exception ex) { reason = "无法写入更新文件: " + ex.Message; return null; }

            long[] done = new long[parts];
            string lastErr = "";
            bool bad = false;
            Thread[] ts = new Thread[parts];
            for (int i = 0; i < parts; i++)
            {
                int idx = i;
                long a = chunk * i;
                long b = (i == parts - 1) ? size - 1 : a + chunk - 1;
                ts[i] = new Thread(delegate()
                {
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        if (bad || cancelled()) return;
                        long start = a + done[idx];
                        if (start > b) return;
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                            req.Timeout = 15000;
                            req.ReadWriteTimeout = 20000;
                            req.Proxy = proxy;
                            req.UserAgent = "AirPort/" + Version;
                            req.AllowAutoRedirect = true;
                            req.AddRange(start, b);
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                            {
                                if (resp.StatusCode != HttpStatusCode.PartialContent) { lastErr = "服务器不支持分段下载"; bad = true; return; }
                                using (Stream s = resp.GetResponseStream())
                                using (FileStream fs = new FileStream(tmp, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                                {
                                    fs.Seek(start, SeekOrigin.Begin);
                                    byte[] buf = new byte[65536];
                                    while (true)
                                    {
                                        if (cancelled()) return;
                                        int n = s.Read(buf, 0, buf.Length);
                                        if (n <= 0) break;
                                        fs.Write(buf, 0, n);
                                        done[idx] += n;
                                    }
                                }
                            }
                            if (a + done[idx] > b) return;
                        }
                        catch (Exception ex) { lastErr = ex.Message; }
                    }
                });
                ts[i].IsBackground = true;
                ts[i].Start();
            }

            DateTime t0 = DateTime.Now;
            int lastP = -1;
            while (true)
            {
                if (cancelled()) { reason = "已取消"; break; }
                bool alive = false;
                for (int i = 0; i < parts; i++) if (ts[i].IsAlive) { alive = true; break; }
                long got = 0;
                for (int i = 0; i < parts; i++) got += done[i];
                double sec = Math.Max((DateTime.Now - t0).TotalSeconds, 0.4);
                int pct = (int)(got * 100 / size);
                if (pct > 100) pct = 100;
                if (progress != null && pct != lastP)
                {
                    lastP = pct;
                    progress(pct, string.Format("已下载 {0:0.0} / {1:0.0} MB · {2} KB/s · {3} · 16 线程",
                        got / 1048576.0, size / 1048576.0, (long)(got / 1024 / sec), via));
                }
                if (!alive) break;
                Thread.Sleep(150);
            }
            foreach (Thread t in ts) t.Join(3000);

            if (cancelled()) { reason = "已取消"; TryDelete(tmp); return null; }
            if (bad) { reason = lastErr; TryDelete(tmp); return null; }
            long total = 0;
            for (int i = 0; i < parts; i++) total += done[i];
            if (total < size)
            {
                reason = lastErr.Length > 0 ? lastErr : "下载不完整";
                TryDelete(tmp);
                return null;
            }
            try
            {
                TryDelete(outFile);
                File.Move(tmp, outFile);
            }
            catch (Exception ex) { reason = "保存失败: " + ex.Message; TryDelete(tmp); return null; }
            Core.Log("更新包下载完成：" + outFile + "（" + Math.Round(size / 1048576.0, 1) + " MB，线路 " + via + "）");
            return outFile;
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
                    if (got > 1024 * 1024) return outFile;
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
                try { if (File.Exists(outFile) && new FileInfo(outFile).Length < 1024 * 1024) File.Delete(outFile); }
                catch { }
            }
            return null;
        }

        /// <summary>把下载好的 exe 顶替自己：写一个等待本进程退出的批处理，替换后重新拉起</summary>
        public static bool InstallAndRestart(string newExe, out string reason)
        {
            reason = "";
            try
            {
                string self = Application.ExecutablePath;
                string dir = Path.Combine(Core.DataDir, "update");
                Directory.CreateDirectory(dir);
                string cmd = Path.Combine(dir, "apply-update.cmd");
                string log = Path.Combine(dir, "apply-update.log");
                int pid = Process.GetCurrentProcess().Id;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("setlocal");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("echo [%date% %time%] 等待 AirPort 退出 >> \"" + log + "\"");
                sb.AppendLine(":wait");
                sb.AppendLine("tasklist /FI \"PID eq " + pid + "\" | find \"" + pid + "\" >nul");
                sb.AppendLine("if not errorlevel 1 (");
                // timeout 在没有控制台时会直接报「输入重定向不支持」，改用 ping 计时
                sb.AppendLine("  ping -n 2 127.0.0.1 >nul");
                sb.AppendLine("  goto wait");
                sb.AppendLine(")");
                sb.AppendLine("ping -n 3 127.0.0.1 >nul");
                sb.AppendLine("echo [%date% %time%] 替换程序 >> \"" + log + "\"");
                sb.AppendLine("copy /y \"" + newExe + "\" \"" + self + "\" >> \"" + log + "\" 2>&1");
                sb.AppendLine("if errorlevel 1 (");
                sb.AppendLine("  echo [%date% %time%] 替换失败，直接用新包启动 >> \"" + log + "\"");
                sb.AppendLine("  start \"\" \"" + newExe + "\"");
                sb.AppendLine("  del \"%~f0\"");
                sb.AppendLine("  exit /b 1");
                sb.AppendLine(")");
                sb.AppendLine("echo [%date% %time%] 替换完成，重新启动 >> \"" + log + "\"");
                sb.AppendLine("start \"\" \"" + self + "\"");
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
            }
        }
    }
}
