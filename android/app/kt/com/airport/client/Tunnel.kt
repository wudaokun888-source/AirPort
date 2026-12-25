package com.airport.client

/** hev-socks5-tunnel 的 JNI 桥接：TUN 与 SOCKS5 之间的转发 */
object Tunnel {
    init {
        System.loadLibrary("hev-socks5-tunnel")
    }

    external fun TProxyStartService(configPath: String, fd: Int): Boolean
    external fun TProxyStopService(): Boolean
    external fun TProxyIsRunning(): Boolean
    external fun TProxyGetStats(): LongArray
}
