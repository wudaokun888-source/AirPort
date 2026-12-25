using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NodePilot
{
    // 本机局域网订阅服务：把筛选后的节点发布成一条手机 Clash 可导入的订阅链接
    public static class SubServer
    {
        static HttpListener listener;
        static Thread worker;
        static volatile bool running = false;
        static byte[] payload = Encoding.UTF8.GetBytes("# NodePilot: 还没有可用节点\nproxies: []\n");
        static string hostIp = "127.0.0.1";
        static int port = 0;

        public static bool Running { get { return running; } }

        public static int Port { get { return port; } }

        public static string Url
        {
            get { return port <= 0 ? "" : "http://" + hostIp + ":" + port + "/nodepilot.yaml"; }
        }

        public static string Build(List<Node> nodes)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# NodePilot 订阅 · 生成于 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · 共 " + nodes.Count + " 个可用节点");
            sb.AppendLine("mixed-port: 7890");
            sb.AppendLine("allow-lan: false");
            sb.AppendLine("mode: rule");
            sb.AppendLine("log-level: warning");
            sb.AppendLine("ipv6: false");
            sb.AppendLine("unified-delay: true");
            sb.AppendLine("tcp-concurrent: true");
            sb.AppendLine("proxies:");

            List<string> names = new List<string>();
            HashSet<string> used = new HashSet<string>();
            foreach (Node n in nodes)
            {
                string nm = n.Name == null ? "" : n.Name.Trim();
                if (nm.Length == 0) nm = n.Type + "-" + n.Server;
                string baseName = nm;
                int k = 2;
                while (!used.Add(nm)) { nm = baseName + " #" + k; k++; }
                names.Add(nm);
                sb.AppendLine(Core.BlockForYaml(Core.RetagBlock(n.Block, nm)));
            }

            sb.AppendLine("proxy-groups:");
            sb.AppendLine("  - name: \"🚀 节点选择\"");
            sb.AppendLine("    type: select");
            sb.AppendLine("    proxies:");
            sb.AppendLine("      - \"♻️ 自动选择\"");
            foreach (string g in names) sb.AppendLine("      - \"" + g.Replace("\"", "") + "\"");
            sb.AppendLine("  - name: \"♻️ 自动选择\"");
            sb.AppendLine("    type: url-test");
            sb.AppendLine("    url: \"http://www.gstatic.com/generate_204\"");
            sb.AppendLine("    interval: 300");
            sb.AppendLine("    tolerance: 60");
            sb.AppendLine("    proxies:");
            foreach (string g in names) sb.AppendLine("      - \"" + g.Replace("\"", "") + "\"");

            sb.AppendLine("rules:");
            sb.AppendLine("  - DOMAIN-SUFFIX,cn,DIRECT");
            sb.AppendLine("  - GEOSITE,cn,DIRECT");
            sb.AppendLine("  - GEOIP,LAN,DIRECT,no-resolve");
            sb.AppendLine("  - GEOIP,CN,DIRECT");
            sb.AppendLine("  - MATCH,🚀 节点选择");
            return sb.ToString();
        }

        public static void SetPayload(string yaml)
        {
            payload = Encoding.UTF8.GetBytes(yaml == null ? "" : yaml);
        }

        public static void Start()
        {
            if (running) return;
            hostIp = LanIp();
            for (int p = 8765; p <= 8795 && !running; p++)
            {
                try
                {
                    HttpListener l = new HttpListener();
                    l.Prefixes.Add("http://" + hostIp + ":" + p + "/");
                    l.Start();
                    listener = l;
                    port = p;
                    running = true;
                }
                catch { }
            }
            if (!running) return;
            HttpListener own = listener;
            worker = new Thread(delegate() { Loop(own); });
            worker.IsBackground = true;
            worker.Start();
            Core.Log("订阅服务已启动: " + Url);
        }

        public static void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            try { if (listener != null) listener.Close(); } catch { }
            listener = null;
            try { if (worker != null) worker.Join(800); } catch { }
            worker = null;
        }

        static void Loop(HttpListener l)
        {
            // 用本次启动的 listener，避免重启后新旧线程抢同一个监听器
            while (running && l != null)
            {
                HttpListenerContext ctx = null;
                try { ctx = l.GetContext(); }
                catch { if (!running) return; else continue; }

                try
                {
                    HttpListenerRequest req = ctx.Request;
                    HttpListenerResponse res = ctx.Response;
                    if (req.Url.AbsolutePath.IndexOf("favicon", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        res.StatusCode = 404;
                        res.Close();
                        continue;
                    }
                    byte[] body = payload;
                    res.StatusCode = 200;
                    res.ContentType = "text/yaml; charset=utf-8";
                    res.AddHeader("Content-Disposition", "attachment; filename=\"nodepilot.yaml\"");
                    res.AddHeader("Profile-Update-Interval", "12");
                    res.ContentLength64 = body.Length;
                    res.OutputStream.Write(body, 0, body.Length);
                    res.OutputStream.Close();
                    Core.Log("手机拉取订阅: " + req.RemoteEndPoint + " " + req.Url.AbsolutePath + " (" + body.Length + " 字节)");
                }
                catch (Exception ex) { Core.Log("订阅请求处理失败: " + ex.Message); }
                finally { try { ctx.Response.Close(); } catch { } }
            }
        }

        // 取当前联网的局域网 IPv4
        public static string LanIp()
        {
            string fallback = "127.0.0.1";
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface ni in nics)
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;
                        return ip;
                    }
                }
            }
            catch { }
            return fallback;
        }
    }
}
