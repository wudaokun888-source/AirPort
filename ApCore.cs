using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AirPort
{
    /// <summary>
    /// 授权内核 apxcore.dll 的托管桥（P/Invoke）。
    /// 密钥、会员判定、免费额度计数、存档加解密、程序完整性校验全部在 native 里，
    /// 托管层只负责转发与显示——反编译 exe 拿不到任何可用来造码/改存档的东西。
    /// </summary>
    static class ApCore
    {
        const string DllName = "apxcore.dll";
        const string ResName = "AirPort.apxcore.dll";

        [DllImport(DllName, CharSet = CharSet.Unicode)]
        static extern int apx_init(string dataDir);

        [DllImport(DllName)] static extern int apx_ready();
        [DllImport(DllName)] static extern int apx_intact();
        [DllImport(DllName)] static extern int apx_hardened();
        [DllImport(DllName)] static extern int apx_tampered();
        [DllImport(DllName)] static extern int apx_gate_ok();
        [DllImport(DllName)] static extern long apx_until();
        [DllImport(DllName)] static extern long apx_revoked_at();
        [DllImport(DllName)] static extern int apx_fetch_left();
        [DllImport(DllName)] static extern int apx_note_fetch();
        [DllImport(DllName)] static extern int apx_proxy_begin();
        [DllImport(DllName)] static extern long apx_proxy_elapsed_ms();
        [DllImport(DllName)] static extern int apx_proxy_end();
        [DllImport(DllName)] static extern int apx_reload();
        [DllImport(DllName)] static extern int apx_self_test();
        [DllImport(DllName)] static extern int apx_state_read(byte[] buf, int cap);
        [DllImport(DllName)] static extern int apx_state_write(byte[] buf, int len);
        [DllImport(DllName)] static extern int apx_plan_name(byte[] buf, int cap);

        [DllImport(DllName, CharSet = CharSet.Ansi)]
        static extern long apx_verify_code(string code, string dev);

        [DllImport(DllName, CharSet = CharSet.Ansi)]
        static extern int apx_verify_sig(byte[] canon, int canonLen, string sigB64);

        static bool ready;
        static bool failed;
        static string lastError = "";

        public static string LastError { get { return lastError; } }
        public static bool Ready { get { return ready; } }

        /// <summary>把内核 dll 释放到程序目录（每次启动按资源重写，dll 被人换掉也会被覆盖回去）</summary>
        static bool Extract()
        {
            try
            {
                string want = Path.Combine(Application.StartupPath, DllName);
                Assembly asm = Assembly.GetExecutingAssembly();
                Stream s = null;
                foreach (string n in asm.GetManifestResourceNames())
                {
                    if (n.EndsWith("apxcore.dll", StringComparison.OrdinalIgnoreCase)) { s = asm.GetManifestResourceStream(n); break; }
                }
                if (s == null) return File.Exists(want);
                byte[] buf;
                using (s) using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    buf = ms.ToArray();
                }
                bool same = false;
                try
                {
                    if (File.Exists(want))
                    {
                        byte[] cur = File.ReadAllBytes(want);
                        same = cur.Length == buf.Length;
                        if (same) for (int i = 0; i < buf.Length; i++) if (cur[i] != buf[i]) { same = false; break; }
                    }
                }
                catch { }
                if (!same)
                {
                    try { File.WriteAllBytes(want, buf); }
                    catch
                    {
                        // 程序目录不可写时退到用户目录，再从那里加载
                        string alt = Path.Combine(Core.DataDir, DllName);
                        Directory.CreateDirectory(Core.DataDir);
                        File.WriteAllBytes(alt, buf);
                        SetDllDirectory(Core.DataDir);
                        return true;
                    }
                }
                return true;
            }
            catch (Exception ex) { lastError = "内核释放失败: " + ex.Message; return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetDllDirectory(string path);

        public static bool Init(string dataDir)
        {
            if (ready) return true;
            if (failed) return false;
            try
            {
                Extract();
                int ok = apx_init(dataDir);
                if (ok == 1 && apx_ready() == 1) { ready = true; return true; }
                lastError = "内核初始化失败";
            }
            catch (Exception ex) { lastError = ex.Message; }
            failed = true;
            try { Core.Log("[native] " + lastError); } catch { }
            return false;
        }

        public static void Reinit()
        {
            ready = false; failed = false;
            Init(Core.DataDir);
        }

        public static bool Intact()
        {
            try { return ready && apx_intact() == 1; } catch { return false; }
        }

        public static bool Hardened()
        {
            try { return ready && apx_hardened() == 1; } catch { return false; }
        }

        public static bool Tampered()
        {
            try { return ready && apx_tampered() == 1; } catch { return false; }
        }

        /// <summary>会员门禁：完整性 + 有效期 + 未被撤销 + 无调试器</summary>
        public static bool GateOk()
        {
            try { return ready && apx_gate_ok() == 1; } catch { return false; }
        }

        public static long Until()
        {
            try { return ready ? apx_until() : 0; } catch { return 0; }
        }

        public static long RevokedAt()
        {
            try { return ready ? apx_revoked_at() : 0; } catch { return 0; }
        }

        public static string PlanName()
        {
            try
            {
                if (!ready) return "";
                byte[] buf = new byte[64];
                int n = apx_plan_name(buf, buf.Length);
                if (n <= 0) return "";
                return Encoding.UTF8.GetString(buf, 0, Math.Min(n, buf.Length));
            }
            catch { return ""; }
        }

        public static long VerifyCode(string code, string dev)
        {
            try { return ready ? apx_verify_code(code ?? "", dev ?? "") : 0; } catch { return 0; }
        }

        public static bool VerifySig(string canonical, string sigB64)
        {
            if (!ready || string.IsNullOrEmpty(canonical) || string.IsNullOrEmpty(sigB64)) return false;
            try
            {
                byte[] c = Encoding.UTF8.GetBytes(canonical);
                return apx_verify_sig(c, c.Length, sigB64) == 1;
            }
            catch { return false; }
        }

        public static byte[] StateRead()
        {
            try
            {
                if (!ready) return null;
                byte[] buf = new byte[8192];
                int n = apx_state_read(buf, buf.Length);
                if (n <= 0) return null;
                byte[] o = new byte[n];
                Buffer.BlockCopy(buf, 0, o, 0, n);
                return o;
            }
            catch { return null; }
        }

        public static bool StateWrite(byte[] plain)
        {
            try
            {
                if (!ready || plain == null) return false;
                return apx_state_write(plain, plain.Length) == 1;
            }
            catch { return false; }
        }

        public static int FetchLeft()
        {
            try { return ready ? apx_fetch_left() : 0; } catch { return 0; }
        }

        public static void NoteFetch()
        {
            try { if (ready) apx_note_fetch(); } catch { }
        }

        /// <summary>开始计时一次代理：返回本次允许的秒数（会员 -1 表示不限）</summary>
        public static int ProxyBegin()
        {
            try { return ready ? apx_proxy_begin() : 0; } catch { return 0; }
        }

        public static long ProxyElapsedMs()
        {
            try { return ready ? apx_proxy_elapsed_ms() : 0; } catch { return 0; }
        }

        public static void ProxyEnd()
        {
            try { if (ready) apx_proxy_end(); } catch { }
        }

        public static void Reload()
        {
            try { if (ready) apx_reload(); } catch { }
        }

        public static bool SelfTest()
        {
            try { return ready && apx_self_test() == 1; } catch { return false; }
        }
    }
}
