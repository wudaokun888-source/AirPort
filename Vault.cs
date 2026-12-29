using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace AirPort
{
    /// <summary>
    /// 本地授权状态的加密仓。
    /// 加解密与校验已整体搬进内核（apxcore.dll）：AES-256-CBC + HMAC-SHA256、主密钥、机器绑定都在 native 里，
    /// 托管层只做「读原文 / 写原文」。这里的托管实现仅用于把 1.66 及以前的老存档读出来一次并迁成新格式。
    /// </summary>
    static class Vault
    {
        const string Magic = "APV1";
        const string RegPath = @"Software\AirPort";
        const string RegName = "vipstate";

        public static string FilePath
        {
            get { return Path.Combine(Core.DataDir, "vip.dat"); }
        }

        static readonly byte[] P1 = new byte[] { 0x6B, 0x2E, 0x91, 0xC4, 0x07, 0x5A, 0xD8, 0x33, 0xAE, 0x1F, 0x74, 0xE2, 0x49, 0x80, 0xBD, 0x12 };
        static readonly byte[] P2 = new byte[] { 0xF3, 0x58, 0x26, 0x9C, 0x61, 0xDA, 0x0B, 0x87, 0x3D, 0xE5, 0x42, 0x7F, 0x18, 0xB4, 0x6D, 0xA9 };
        static readonly byte[] P3 = new byte[] { 0x1C, 0x8F, 0x45, 0xB2, 0x6E, 0x03, 0x97, 0xDA, 0x28, 0x71, 0xCE, 0x36, 0x8B, 0x54, 0xE0, 0x9D };

        static byte[] Master()
        {
            byte[] m = new byte[16];
            for (int i = 0; i < 16; i++) m[i] = (byte)(P1[i] ^ P2[(i * 5) % 16] ^ P3[(i * 11) % 16]);
            return m;
        }

        static string MachineSeed()
        {
            string g = "";
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    if (k != null) g = Convert.ToString(k.GetValue("MachineGuid"));
            }
            catch { }
            string sid = "";
            try { sid = WindowsIdentity.GetCurrent().User.Value; } catch { }
            if (sid == null || sid.Length == 0) sid = Environment.UserName;
            if (g == null) g = "";
            return g + "|" + sid;
        }

        static byte[] Key()
        {
            using (HMACSHA256 h = new HMACSHA256(Master()))
                return h.ComputeHash(Encoding.UTF8.GetBytes("apv1|" + MachineSeed()));
        }

        static byte[] Concat(params byte[][] parts)
        {
            int n = 0;
            foreach (byte[] p in parts) n += p.Length;
            byte[] o = new byte[n];
            int at = 0;
            foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, o, at, p.Length); at += p.Length; }
            return o;
        }

        /// <summary>老格式（1.66 及以前）解包：只在迁移时用一次</summary>
        static bool OpenLegacy(byte[] blob, out byte[] plain)
        {
            plain = null;
            if (blob == null || blob.Length < 4 + 16 + 32 + 1) return false;
            if (Encoding.ASCII.GetString(blob, 0, 4) != Magic) return false;
            byte[] iv = new byte[16];
            Buffer.BlockCopy(blob, 4, iv, 0, 16);
            byte[] tag = new byte[32];
            Buffer.BlockCopy(blob, blob.Length - 32, tag, 0, 32);
            byte[] ct = new byte[blob.Length - 4 - 16 - 32];
            Buffer.BlockCopy(blob, 20, ct, 0, ct.Length);
            byte[] key = Key();
            byte[] want;
            using (HMACSHA256 h = new HMACSHA256(key)) want = h.ComputeHash(Concat(iv, ct));
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= tag[i] ^ want[i];
            if (diff != 0) return false;
            try
            {
                using (Aes aes = Aes.Create())
                {
                    aes.Key = key; aes.IV = iv; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                    using (ICryptoTransform dec = aes.CreateDecryptor())
                        plain = dec.TransformFinalBlock(ct, 0, ct.Length);
                }
                return plain != null && plain.Length > 0;
            }
            catch { return false; }
        }

        /// <summary>读授权状态：以内核为准；内核读不出来时尝试按老格式解一次并迁移成新格式</summary>
        public static byte[] Read()
        {
            ApCore.Init(Core.DataDir);
            byte[] plain = ApCore.StateRead();
            if (plain != null && plain.Length > 0) return plain;

            byte[] a = null, b = null;
            try { if (File.Exists(FilePath)) a = File.ReadAllBytes(FilePath); } catch { }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                    if (k != null) b = k.GetValue(RegName) as byte[];
            }
            catch { }
            byte[] pa = null, pb = null;
            if (!OpenLegacy(a, out pa)) pa = null;
            if (!OpenLegacy(b, out pb)) pb = null;
            byte[] best = (pa != null && pb != null) ? (pa.Length >= pb.Length ? pa : pb) : (pa ?? pb);
            if (best != null)
            {
                // 迁移：老存档原样交给内核重写一遍，之后就只认内核格式
                try { ApCore.StateWrite(best); ApCore.Reload(); } catch { }
                try { Core.Log("[vault] 老格式授权存档已迁移到内核格式"); } catch { }
            }
            return best;
        }

        public static void Write(byte[] plain)
        {
            ApCore.Init(Core.DataDir);
            ApCore.StateWrite(plain);
            ApCore.Reload();
        }

        /// <summary>存档存在但内核校验不过：被改过 / 从别的机器拷来 / 时钟回拨</summary>
        public static bool LooksTampered()
        {
            if (ApCore.Tampered()) return true;
            bool there = false;
            try { there = File.Exists(FilePath); } catch { }
            if (!there)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                        if (k != null && k.GetValue(RegName) != null) there = true;
                }
                catch { }
            }
            return there && Read() == null;
        }
    }
}
