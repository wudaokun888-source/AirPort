package com.airport.client

import android.content.Context
import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL

/**
 * 分流规则：国内直连、国外走代理；支持自定义排除域名/网段。
 * GEOIP / GEOSITE 需要规则库文件，缺失时自动退到内置域名清单。
 */
object Rules {

    /** 常见国内站点，规则库未就绪时也能把常用国内服务直连 */
    val CN_DOMAINS = listOf(
        "cn", "qq.com", "weixin.qq.com", "wechat.com", "tencent.com", "gtimg.cn",
        "baidu.com", "bdstatic.com", "bdimg.com", "taobao.com", "tmall.com", "alicdn.com",
        "alipay.com", "aliyun.com", "alibaba.com", "jd.com", "360buyimg.com", "163.com",
        "126.net", "126.com", "weibo.com", "sina.com.cn", "sinaimg.cn", "zhihu.com",
        "bilibili.com", "hdslb.com", "douyin.com", "iesdouyin.com", "amemv.com",
        "snssdk.com", "bytedance.com", "toutiao.com", "pinduoduo.com", "yangkeduo.com",
        "meituan.com", "dianping.com", "ele.me", "ctrip.com", "qunar.com", "12306.cn",
        "iqiyi.com", "youku.com", "mgtv.com", "ximalaya.com", "netease.com", "mi.com",
        "xiaomi.com", "huawei.com", "hicloud.com", "oppo.com", "vivo.com", "kuaishou.com",
        "gifshow.com", "douban.com", "jianshu.com", "csdn.net", "gitee.com", "alipayobjects.com",
        "amap.com", "autonavi.com", "didiglobal.com", "kuaidi100.com", "58.com", "anjuke.com",
        "lianjia.com", "ke.com", "zhaopin.com", "51job.com", "qcloud.com", "myqcloud.com",
        "chinacache.com", "kunlun.com", "cmbchina.com", "icbc.com.cn", "ccb.com", "boc.cn",
        "abchina.com", "bankcomm.com", "psbc.com", "cebbank.com", "spdb.com.cn", "cib.com.cn"
    )

    fun geoDir(ctx: Context): File = File(ctx.filesDir, "run").apply { mkdirs() }

    fun geoipFile(ctx: Context): File = File(geoDir(ctx), "geoip.metadb")

    fun geositeFile(ctx: Context): File = File(geoDir(ctx), "geosite.dat")

    /** 首启把内置规则库解压到工作目录，之后无需联网 */
    fun ensure(ctx: Context) {
        val dir = geoDir(ctx)
        extractIfMissing(ctx, "geo/geoip.metadb.gz", File(dir, "geoip.metadb"))
        extractIfMissing(ctx, "geo/geosite.dat.gz", File(dir, "geosite.dat"))
    }

    private fun extractIfMissing(ctx: Context, asset: String, out: File) {
        if (out.length() > 1024) return
        try {
            ctx.assets.open(asset).use { ins ->
                java.util.zip.GZIPInputStream(ins).use { gz ->
                    FileOutputStream(out).use { fos ->
                        val buf = ByteArray(1 shl 16)
                        while (true) {
                            val n = gz.read(buf)
                            if (n <= 0) break
                            fos.write(buf, 0, n)
                        }
                    }
                }
            }
        } catch (t: Throwable) {
        }
    }

    fun geoReady(ctx: Context): Boolean = geoipFile(ctx).length() > 1024

    fun geositeReady(ctx: Context): Boolean = geositeFile(ctx).length() > 1024

    /** 生成规则列表（不含最后的 MATCH） */
    fun build(ctx: Context): List<String> {
        val out = ArrayList<String>()
        // 1. 自定义排除：优先直连
        for (raw in Prefs.excludeDomains(ctx).split("\n", ",")) {
            val s = raw.trim()
            if (s.isEmpty()) continue
            if (s.contains("/") && s.substringBefore("/").count { it == '.' } == 3) {
                out.add("IP-CIDR,$s,DIRECT,no-resolve")
            } else if (s.startsWith("IP-CIDR") || s.startsWith("DOMAIN")) {
                out.add("$s,DIRECT")
            } else {
                out.add("DOMAIN-SUFFIX,$s,DIRECT")
            }
        }
        if (Prefs.routeMode(ctx) == "global") {
            // 全部走代理：除了局域网，其余流量一律经节点（含国内站点）
            out.add("IP-CIDR,192.168.0.0/16,DIRECT,no-resolve")
            out.add("IP-CIDR,10.0.0.0/8,DIRECT,no-resolve")
            out.add("IP-CIDR,172.16.0.0/12,DIRECT,no-resolve")
            out.add("IP-CIDR,127.0.0.0/8,DIRECT,no-resolve")
            // 组播、CGNAT、链路本地不该被代理，否则投屏、DLNA、智能家居会失效
            out.add("IP-CIDR,100.64.0.0/10,DIRECT,no-resolve")
            out.add("IP-CIDR,169.254.0.0/16,DIRECT,no-resolve")
            out.add("IP-CIDR,224.0.0.0/4,DIRECT,no-resolve")
            out.add("DOMAIN-SUFFIX,local,DIRECT")
            out.add("DOMAIN-SUFFIX,lan,DIRECT")
            return out
        }
        // 2. 国内域名直连
        if (geositeReady(ctx)) out.add("GEOSITE,cn,DIRECT")
        for (d in CN_DOMAINS) out.add("DOMAIN-SUFFIX,$d,DIRECT")
        // 3. 国内 IP 直连
        if (geoReady(ctx)) out.add("GEOIP,CN,DIRECT")
        // 4. 局域网直连
        out.add("IP-CIDR,192.168.0.0/16,DIRECT,no-resolve")
        out.add("IP-CIDR,10.0.0.0/8,DIRECT,no-resolve")
        out.add("IP-CIDR,172.16.0.0/12,DIRECT,no-resolve")
        out.add("IP-CIDR,127.0.0.0/8,DIRECT,no-resolve")
        out.add("IP-CIDR,100.64.0.0/10,DIRECT,no-resolve")
        out.add("IP-CIDR,169.254.0.0/16,DIRECT,no-resolve")
        out.add("IP-CIDR,224.0.0.0/4,DIRECT,no-resolve")
        out.add("DOMAIN-SUFFIX,local,DIRECT")
        out.add("DOMAIN-SUFFIX,lan,DIRECT")
        out.add("GEOIP,PRIVATE,DIRECT")
        return out
    }

    /** 下载规则库，成功返回空串，失败返回原因 */
    fun download(ctx: Context): String {
        val dir = geoDir(ctx)
        val g1 = dl(
            "https://cdn.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/geoip.metadb",
            File(dir, "geoip.metadb.tmp")
        )
        if (g1.isNotEmpty()) {
            val g1b = dl(
                "https://raw.githubusercontent.com/MetaCubeX/meta-rules-dat/release/geoip.metadb",
                File(dir, "geoip.metadb.tmp")
            )
            if (g1b.isNotEmpty()) return "GeoIP 下载失败：$g1b"
        }
        File(dir, "geoip.metadb.tmp").renameTo(File(dir, "geoip.metadb"))

        val g2 = dl(
            "https://cdn.jsdelivr.net/gh/MetaCubeX/meta-rules-dat@release/geosite.dat",
            File(dir, "geosite.dat.tmp")
        )
        // 以前这里失败也返回成功，界面显示"规则库已更新"但实际只有 geoip
        if (g2.isNotEmpty()) return "GeoSite 下载失败：$g2"
        File(dir, "geosite.dat.tmp").renameTo(File(dir, "geosite.dat"))
        return ""
    }

    private fun dl(url: String, out: File): String {
        var c: HttpURLConnection? = null
        return try {
            val u = URL(url)
            c = u.openConnection() as HttpURLConnection
            c.connectTimeout = 6000
            c.readTimeout = 20000
            c.instanceFollowRedirects = true
            if (c.responseCode / 100 != 2) return "HTTP " + c.responseCode
            FileOutputStream(out).use { fos ->
                c.inputStream.use { ins ->
                    val buf = ByteArray(65536)
                    while (true) {
                        val n = ins.read(buf)
                        if (n <= 0) break
                        fos.write(buf, 0, n)
                    }
                }
            }
            if (out.length() < 1024) {
                out.delete()
                "文件过小"
            } else ""
        } catch (e: Exception) {
            "网络错误：" + (e.message ?: e.javaClass.simpleName)
        } finally {
            c?.disconnect()
        }
    }
}
