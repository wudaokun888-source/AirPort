using System;

namespace AirPort
{
    /// <summary>
    /// 授权签名校验（ECDSA P-256）。作者端用私钥对「设备码 + 档位 + 到期时间 + 时间戳」签名，
    /// 公钥与验签实现都在内核（apxcore.dll）里——托管层连公钥都没有，
    /// 反编译 exe 既拿不到公钥也改不了验签结果，只能改返回值，而返回值一改完整性校验就挂。
    /// 签名格式统一 IEEE P1363（r||s 各 32 字节），与安卓端、商家端一致。
    /// </summary>
    static class Sig
    {
        static bool Check(string canonical, string sigB64)
        {
            if (string.IsNullOrEmpty(sigB64)) return false;
            ApCore.Init(Core.DataDir);
            bool ok = ApCore.VerifySig(canonical, sigB64.Trim());
            return ok;
        }

        /// <summary>供完整性校验复用同一把公钥（验签在内核里）</summary>
        public static bool VerifyCanonical(string canonical, string sigB64)
        {
            return Check(canonical, sigB64);
        }

        public static string GrantCanonical(string dev, string plan, long until, long t)
        {
            return "GR|" + (dev ?? "").ToUpperInvariant() + "|" + (plan ?? "") + "|" + until + "|" + t;
        }

        public static string RevokeCanonical(string dev, long t)
        {
            return "RV|" + (dev ?? "").ToUpperInvariant() + "|" + t;
        }

        public static string RestoreCanonical(string dev, long t)
        {
            return "RS|" + (dev ?? "").ToUpperInvariant() + "|" + t;
        }

        public static bool VerifyGrant(string dev, string plan, long until, long t, string sig)
        {
            if (until <= 0 || t <= 0) return false;
            if (until > Vip.Lifetime) return false;
            return Check(GrantCanonical(dev, plan, until, t), sig);
        }

        public static bool VerifyRevoke(string dev, long t, string sig)
        {
            if (t <= 0) return false;
            return Check(RevokeCanonical(dev, t), sig);
        }

        public static bool VerifyRestore(string dev, long t, string sig)
        {
            if (t <= 0) return false;
            return Check(RestoreCanonical(dev, t), sig);
        }

        /// <summary>自检：内核验一遍固定向量，确认 CNG 与公钥都正常</summary>
        public static bool SelfTest()
        {
            ApCore.Init(Core.DataDir);
            bool ok = ApCore.SelfTest();
            try { Core.Log("[sig] selftest=" + ok); } catch { }
            return ok;
        }
    }
}
