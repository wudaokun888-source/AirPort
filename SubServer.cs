using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace AirPort
{
    // 本机局域网订阅服务：把筛选后的节点发布成一条手机 Clash 可导入的订阅链接
    // 用裸 TcpListener 实现 HTTP/1.1，而不是 HttpListener：
    // HttpListener 绑非 127.0.0.1 的地址属于「URL 保留」，普通用户身份下 netsh http add urlacl
    // 需要管理员，注册不上就必然抛「拒绝访问」，之前 8765–8795 整段被 catch{} 吞掉，
    // 结果局域网订阅从来没真正起来过。TcpListener 直接开端口，不受 urlacl 限制。
    public static class SubServer
    {
        static TcpListener listener;
        static Thread worker;
        static volatile bool running = false;
        static byte[] payload = Encoding.UTF8.GetBytes("# AirPort: 还没有可用节点\nproxies: []\n");
        static string hostIp = "127.0.0.1";
        static int port = 0;

        public static bool Running { get { return running; } }

        public static int Port { get { return port; } }

        public static string Url
        {
            get { return port <= 0 ? "" : "http://" + hostIp + ":" + port + "/airport.yaml"; }
        }

        public static string Build(List<Node> nodes)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# AirPort 订阅 · 生成于 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · 共 " + nodes.Count + " 个可用节点");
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
                TcpListener l = null;
                try
                {
                    l = new TcpListener(IPAddress.Any, p);
                    l.Start();
                    listener = l;
                    port = p;
                    running = true;
                }
                catch (Exception ex)
                {
                    if (l != null) { try { l.Stop(); } catch { } }
                    if (p == 8795) Core.Log("订阅服务启动失败（8765–8795 全部不可用）: " + ex.Message);
                }
            }
            if (!running) return;
            TcpListener own = listener;
            worker = new Thread(delegate() { Loop(own); });
            worker.IsBackground = true;
            worker.Start();
            Core.Log("订阅服务已启动: " + Url);
            Core.Log("手机导入提示：手机需与电脑同一 Wi-Fi；iOS/安卓 Clash 用「从 URL 导入」。若手机打不开，"
                + "请在 Windows 防火墙允许 AirPort 入站（专用网络与公用网络都要允许）");
        }

        public static void Stop()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch { }
            listener = null;
            try { if (worker != null) worker.Join(500); } catch { }
            worker = null;
        }

        static void Loop(TcpListener l)
        {
            while (running && l != null)
            {
                TcpClient c = null;
                try { c = l.AcceptTcpClient(); }
                catch { if (!running) return; else { try { Thread.Sleep(50); } catch { } continue; } }
                try { Serve(c); }
                catch (Exception ex) { Core.Log("订阅请求处理失败: " + ex.Message); }
                finally { try { c.Close(); } catch { } }
            }
        }

        // 单连接服务：读一行请求行 + 头部，回一个 yaml 文件
        static void Serve(TcpClient c)
        {
            try { c.ReceiveTimeout = 5000; c.SendTimeout = 5000; } catch { }
            NetworkStream ns = c.GetStream();
            string head = "";
            byte[] buf = new byte[1024];
            int total = 0;
            while (total < 8192)
            {
                int n;
                try { n = ns.Read(buf, 0, buf.Length); }
                catch { return; }
                if (n <= 0) break;
                total += n;
                head += Encoding.ASCII.GetString(buf, 0, n);
                if (head.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) break;
            }
            if (head.Length == 0) return;
            int eol = head.IndexOf("\r\n", StringComparison.Ordinal);
            string reqLine = eol > 0 ? head.Substring(0, eol) : head;
            string[] parts = reqLine.Split(' ');
            string path = parts.Length >= 2 ? parts[1] : "/";
            if (path.IndexOf("favicon", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Write(ns, "HTTP/1.1 404 Not Found", null, new byte[0]);
                return;
            }
            byte[] body = payload;
            Write(ns, "HTTP/1.1 200 OK", body.Length, body);
            Core.Log("手机拉取订阅: " + SafeRemote(c) + " " + path + " (" + body.Length + " 字节)");
        }

        static void Write(NetworkStream ns, string status, int? len, byte[] body)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(status).Append("\r\n");
            if (len.HasValue)
            {
                sb.Append("Content-Type: text/yaml; charset=utf-8\r\n");
                sb.Append("Content-Disposition: attachment; filename=\"airport.yaml\"\r\n");
                sb.Append("Profile-Update-Interval: 12\r\n");
                sb.Append("Content-Length: ").Append(len.Value).Append("\r\n");
            }
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("Connection: close\r\n\r\n");
            byte[] h = Encoding.ASCII.GetBytes(sb.ToString());
            ns.Write(h, 0, h.Length);
            if (body != null && body.Length > 0) ns.Write(body, 0, body.Length);
            try { ns.Flush(); } catch { }
        }

        static string SafeRemote(TcpClient c)
        {
            try
            {
                IPEndPoint ep = c.Client.RemoteEndPoint as IPEndPoint;
                return ep == null ? "?" : ep.Address.ToString();
            }
            catch { return "?"; }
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
