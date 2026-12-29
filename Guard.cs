using System;

namespace AirPort
{
    /// <summary>
    /// 自身完整性校验的托管入口：真正的校验在内核（apxcore.dll）里——
    /// 读自身 exe、定位签名槽、哈希、ECDSA 验签、反调试（IsDebuggerPresent / RemoteDebugger / DebugPort）全在 native。
    /// 托管层只保留槽位常量（发布签名工具 signexe.exe 需要按同样规则找槽位写入），不含公钥也不做判定。
    /// </summary>
    static class Guard
    {
        public const string SlotSeed =
            "APXSIG#a91f2c:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        public const int SlotLen = 88;

        static int state = -1;

        public static string Reason { get { return state == 1 ? "" : (ApCore.Ready ? "完整性校验未通过" : "授权内核未加载"); } }

        public static bool Intact
        {
            get
            {
                ApCore.Init(Core.DataDir);
                if (state < 0) state = ApCore.Intact() ? 1 : 0;
                return state == 1;
            }
        }

        public static bool Recheck()
        {
            state = -1;
            ApCore.Reinit();
            return Intact;
        }

        public static string Marker() { return "APXSIG#a91f2c:"; }
    }
}
