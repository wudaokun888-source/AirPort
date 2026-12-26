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
        public const string Version = "1.24";
        public const string PageUrl = "https://github.com/" + Repo + "/releases";

        static readonly string[] Mirrors = new string[] { "", "https://gh-proxy.com", "https://ghproxy.net" };

        static string Via(string host, string url)
        {
            return host.Length == 0 ? url : host + "/" + url;
        }

        static string HostName(string host)
        {
            if (host.Length == 0) return "GitHub 直连";
            return host.Replace("https://", "");
        }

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
            for (int i = 0; i < Mirrors.Length; i++)
            {
                string host = Mirrors[i];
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
            for (int i = 0; i < Mirrors.Length; i++)
            {
                string host = Mirrors[i];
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

        /// <summary>下载新版本 exe 到数据目录下的 update 文件夹，返回文件路径</summary>
        public static string Download(string version, Action<int, string> progress, Func<bool> cancelled, out string reason)
        {
            reason = "";
            string name = "AirPort-" + version + ".exe";
            string path = "https://github.com/" + Repo + "/releases/download/v" + version + "/" + name;
            string dir = Path.Combine(Core.DataDir, "update");
            Directory.CreateDirectory(dir);
            string outFile = Path.Combine(dir, name);

            // 反代在前、直连兜底：反代拿到的是缓存 CDN，国内往往更快
            List<string> urls = new List<string>();
            for (int i = 1; i < Mirrors.Length; i++) urls.Add(Via(Mirrors[i], path));
            urls.Add(path);

            string lastErr = "连接不上下载地址";
            foreach (string u in urls)
            {
                if (cancelled()) { reason = "已取消"; return null; }
                FileStream fs = null;
                try
                {
                    if (progress != null) progress(0, "正在连接 " + new Uri(u).Host + "…");
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(u);
                    req.UserAgent = "AirPort/" + Version;
                    req.Timeout = 15000;
                    req.ReadWriteTimeout = 25000;
                    req.Proxy = null;
                    req.AllowAutoRedirect = true;
                    req.KeepAlive = false;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        if (resp.StatusCode != HttpStatusCode.OK) { lastErr = "服务器返回 " + (int)resp.StatusCode; continue; }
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
                                            ? string.Format("已下载 {0:0.0} / {1:0.0} MB", got / 1048576.0, total / 1048576.0)
                                            : string.Format("已下载 {0:0.0} MB", got / 1048576.0));
                                }
                            }
                        }
                        fs.Close(); fs = null;
                        if (got > 1024 * 1024) return outFile;   // 正常一个 exe 二十多兆，一兆以下是错误页
                        lastErr = "下载的文件不完整";
                    }
                }
                catch (Exception ex)
                {
                    lastErr = ex.Message == null ? "网络中断" : ex.Message;
                }
                finally
                {
                    if (fs != null) { try { fs.Close(); } catch { } }
                    try { if (File.Exists(outFile) && new FileInfo(outFile).Length < 1024 * 1024) File.Delete(outFile); }
                    catch { }
                }
            }
            reason = lastErr;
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
                string cmd = Path.Combine(dir, "apply-update.cmd");
                string log = Path.Combine(dir, "apply-update.log");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("setlocal");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("echo [%date% %time%] 等待 AirPort 退出 >> \"" + log + "\"");
                sb.AppendLine(":wait");
                sb.AppendLine("tasklist /FI \"PID eq " + Process.GetCurrentProcess().Id + "\" | find \"" + Process.GetCurrentProcess().Id + "\" >nul");
                sb.AppendLine("if not errorlevel 1 (");
                sb.AppendLine("  timeout /t 1 /nobreak >nul");
                sb.AppendLine("  goto wait");
                sb.AppendLine(")");
                sb.AppendLine("echo [%date% %time%] 替换程序 >> \"" + log + "\"");
                sb.AppendLine("copy /y \"" + newExe + "\" \"" + self + "\" >> \"" + log + "\" 2>&1");
                sb.AppendLine("if errorlevel 1 (");
                sb.AppendLine("  echo [%date% %time%] 替换失败，可能没有写权限 >> \"" + log + "\"");
                sb.AppendLine("  start \"\" \"" + newExe + "\"");
                sb.AppendLine(") else (");
                sb.AppendLine("  echo [%date% %time%] 替换完成，重新启动 >> \"" + log + "\"");
                sb.AppendLine("  start \"\" \"" + self + "\"");
                sb.AppendLine(")");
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
