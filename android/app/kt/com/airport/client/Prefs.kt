package com.airport.client

import android.content.Context

object Prefs {
    private fun sp(c: Context) = c.getSharedPreferences("airport", Context.MODE_PRIVATE)

    fun autoSwitch(c: Context) = sp(c).getBoolean("auto_switch", true)
    fun setAutoSwitch(c: Context, v: Boolean) = sp(c).edit().putBoolean("auto_switch", v).apply()

    fun switchBelow(c: Context) = sp(c).getInt("switch_below", 120)
    fun setSwitchBelow(c: Context, v: Int) = sp(c).edit().putInt("switch_below", v).apply()

    fun selectedNode(c: Context) = sp(c).getString("node", "") ?: ""
    fun setSelectedNode(c: Context, name: String) = sp(c).edit().putString("node", name).apply()

    // ---- 优先连接地区 ----
    // 和电脑端一致：只存在内存里，每次打开 App 都回到「不限 · 全球最快」，
    // 避免上次选了某个国家之后下次启动被锁在那个国家里。
    @Volatile var preferRegion: String = ""

    /**
     * 自动选择 / 自动切换 / 启动时可用的候选池：
     * 先剔掉手动忽略的和国外站点打不开的；再按「优先连接地区」收窄。
     * 设了地区但该地区一个能用的都没有时退回全球，不会让用户连不上。
     */
    fun preferPool(nodes: List<Node>, ignored: Set<String>): List<Node> {
        val base = nodes.filter { !ignored.contains(it.key) && it.site != -1 }
        val r = preferRegion
        if (r.isEmpty()) return base
        val sub = base.filter { it.country == r }
        return if (sub.isNotEmpty()) sub else base
    }

    // ---- 保留节点数量（与电脑端一致）----
    fun minNodes(c: Context) = sp(c).getInt("min_nodes", 30).coerceIn(20, 150)
    fun setMinNodes(c: Context, v: Int) = sp(c).edit().putInt("min_nodes", v.coerceIn(20, 150)).apply()
    fun maxNodes(c: Context): Int {
        val mn = minNodes(c)
        return sp(c).getInt("max_nodes", 50).coerceIn(mn, 150)
    }
    fun setMaxNodes(c: Context, v: Int) =
        sp(c).edit().putInt("max_nodes", v.coerceIn(minNodes(c), 150)).apply()

    // ---- 被忽略的节点（不参与自动选择，键是 type|server|port）----
    fun ignored(c: Context): MutableSet<String> =
        HashSet(sp(c).getStringSet("ignored_nodes", HashSet<String>()) ?: HashSet())

    fun setIgnored(c: Context, v: Set<String>) =
        sp(c).edit().putStringSet("ignored_nodes", HashSet(v)).apply()

    // ---- 外观 ----
    fun themeMode(c: Context) = sp(c).getInt("theme_mode", 0)
    fun setThemeMode(c: Context, v: Int) = sp(c).edit().putInt("theme_mode", v).apply()

    // ---- 玻璃透明度（对应 iOS 27 外观里的 Liquid Glass 滑杆）----
    // 0 极致通透 / 1 通透 / 2 标准 / 3 着色 / 4 完全不透
    fun glassLevel(c: Context) = sp(c).getInt("glass_level", 2).coerceIn(0, 4)
    fun setGlassLevel(c: Context, v: Int) = sp(c).edit().putInt("glass_level", v.coerceIn(0, 4)).apply()

    // ---- 分流规则：smart（智能分流）/ global（全部走代理）----
    fun routeMode(c: Context): String =
        sp(c).getString("route_mode", if (sp(c).getBoolean("smart_route", true)) "smart" else "global") ?: "smart"

    fun setRouteMode(c: Context, m: String) =
        sp(c).edit().putString("route_mode", m).putBoolean("smart_route", m == "smart").apply()

    fun smartRoute(c: Context) = routeMode(c) == "smart"
    fun setSmartRoute(c: Context, v: Boolean) = setRouteMode(c, if (v) "smart" else "global")

    fun excludeDomains(c: Context) = sp(c).getString("exclude_domains", "") ?: ""
    fun setExcludeDomains(c: Context, v: String) = sp(c).edit().putString("exclude_domains", v).apply()

    fun excludeApps(c: Context): MutableSet<String> =
        HashSet(sp(c).getStringSet("exclude_apps", HashSet<String>()) ?: HashSet())

    fun setExcludeApps(c: Context, v: Set<String>) =
        sp(c).edit().putStringSet("exclude_apps", HashSet(v)).apply()

    // ---- 订阅地址 ----
    fun subUrl(c: Context) = sp(c).getString("sub_url", "") ?: ""
    fun setSubUrl(c: Context, v: String) = sp(c).edit().putString("sub_url", v).apply()

    // ---- 桌面网速悬浮条 ----
    // 免责声明/用户协议是否已同意
    fun legalOk(c: Context) = sp(c).getBoolean("legal_ok", false)
    fun setLegalOk(c: Context, v: Boolean) = sp(c).edit().putBoolean("legal_ok", v).apply()
    // 首次安装的使用说明是否已看过（只弹一次）
    fun guideOk(c: Context) = sp(c).getBoolean("guide_ok", false)
    fun setGuideOk(c: Context, v: Boolean) = sp(c).edit().putBoolean("guide_ok", v).apply()

    fun floatSpeed(c: Context) = sp(c).getBoolean("float_speed", false)
    fun setFloatSpeed(c: Context, v: Boolean) = sp(c).edit().putBoolean("float_speed", v).apply()
    fun floatX(c: Context) = sp(c).getInt("float_x", 30)
    fun floatY(c: Context) = sp(c).getInt("float_y", 260)
    fun floatAlpha(c: Context) = sp(c).getInt("float_alpha", 55)
    fun setFloatAlpha(c: Context, v: Int) = sp(c).edit().putInt("float_alpha", v).apply()
    fun floatScale(c: Context) = sp(c).getInt("float_scale", 100)
    fun setFloatScale(c: Context, v: Int) = sp(c).edit().putInt("float_scale", v).apply()

    fun floatColor(c: Context) = sp(c).getInt("float_color", 0)
    fun setFloatColor(c: Context, v: Int) = sp(c).edit().putInt("float_color", v).apply()
    fun setFloatPos(c: Context, x: Int, y: Int) = sp(c).edit().putInt("float_x", x).putInt("float_y", y).apply()

    // ---- 自动选择节点 ----
    fun autoPick(c: Context) = sp(c).getBoolean("auto_pick", true)
    fun setAutoPick(c: Context, v: Boolean) = sp(c).edit().putBoolean("auto_pick", v).apply()

    // ---- 会员 / 免费次数（免费版每日 2 次） ----
    private fun today(): String =
        java.text.SimpleDateFormat("yyyyMMdd", java.util.Locale.US).format(java.util.Date())

    fun freeUsed(c: Context): Int {
        if (Vault.tampered || !Vault.clockOk(c)) return 0
        if (Vault.getString(c, "free_day", "") != today()) return 0
        return Vault.getInt(c, "free_used", 0)
    }

    fun addFreeUsed(c: Context) {
        if (Vault.tampered || !Vault.clockOk(c)) return
        val used = if (Vault.getString(c, "free_day", "") == today()) Vault.getInt(c, "free_used", 0) else 0
        Vault.putString(c, "free_day", freeToday())
        Vault.putInt(c, "free_used", used + 1)
    }

    /** 清零当天的试用次数（作者自用维护） */
    fun resetFreeUsed(c: Context) {
        Vault.putString(c, "free_day", freeToday())
        Vault.putInt(c, "free_used", 0)
    }

    /** 客服消息已读到哪个时间点（毫秒），比它新的作者消息才算未读 */
    fun chatSeen(c: Context) = sp(c).getLong("chat_seen", 0L)
    fun setChatSeen(c: Context, v: Long) = sp(c).edit().putLong("chat_seen", v).apply()

    /** 作者回复的未读标记：底部「设置」tab 与设置里的「联系客服」同时亮红点 */
    fun chatUnread(c: Context) = sp(c).getBoolean("chat_unread", false)
    fun setChatUnread(c: Context, v: Boolean) = sp(c).edit().putBoolean("chat_unread", v).apply()

    /** 已看过的新版本号：同电脑端，点过「检查更新」之后这个版本不再亮红点 */
    fun updSeen(c: Context) = sp(c).getString("upd_seen", "") ?: ""
    fun setUpdSeen(c: Context, v: String) = sp(c).edit().putString("upd_seen", v).apply()

    /** 上次静默检查更新的时间（毫秒）：冷启动/回前台时节流用，别每次都去问 GitHub */
    fun updCheckAt(c: Context) = sp(c).getLong("upd_check_at", 0L)
    fun setUpdCheckAt(c: Context, v: Long) = sp(c).edit().putLong("upd_check_at", v).apply()

    /** App 退到后台的时刻：用于判断后台期间消息通道有没有被系统掐断 */
    fun watchLeaveAt(c: Context) = sp(c).getLong("watch_leave_at", 0L)
    fun setWatchLeaveAt(c: Context, v: Long) = sp(c).edit().putLong("watch_leave_at", v).apply()

    /** 后台消息通道被系统限制过（拉取断档），设置页据此给出「省电策略无限制」指引 */
    fun watchStalled(c: Context) = sp(c).getBoolean("watch_stalled", false)
    fun setWatchStalled(c: Context, v: Boolean) = sp(c).edit().putBoolean("watch_stalled", v).apply()

    /** 上次弹「作者回复」通知的时间，同一分钟内只弹一次 */
    fun chatNotifyAt(c: Context) = sp(c).getLong("chat_notify_at", 0L)
    fun setChatNotifyAt(c: Context, v: Long) = sp(c).edit().putLong("chat_notify_at", v).apply()

    /** 免费版单次 30 分钟的计时起点（旧字段，仅保留兼容读取） */
    fun freeStart(c: Context) = Vault.getLong(c, "free_start", 0L)
    fun setFreeStart(c: Context, v: Long) = Vault.putLong(c, "free_start", v)

    // ===== 免费版代理额度：按"每天累计 30 分钟"计，跨暂停/重启累计，跨天 00:00 清零 =====
    private fun freeToday(): String =
        java.text.SimpleDateFormat("yyyyMMdd", java.util.Locale.ROOT).format(java.util.Date())

    private fun freeRoll(c: Context) {
        val d = freeToday()
        if (Vault.getString(c, "free_day", "") != d) {
            Vault.putString(c, "free_day", d)
            Vault.putLong(c, "free_used_sec", 0L)
            Vault.putLong(c, "free_run_at", 0L)
            Vault.putBool(c, "free_expired", false)
        }
    }

    /** 今天已经用掉的秒数（含当前这一轮正在跑的） */
    fun freeUsedSec(c: Context): Long {
        freeRoll(c)
        val used = Vault.getLong(c, "free_used_sec", 0L)
        val run = Vault.getLong(c, "free_run_at", 0L)
        return if (run > 0L) used + (System.currentTimeMillis() - run) / 1000L else used
    }

    /** 今天还剩多少秒 */
    fun freeLeftSec(c: Context): Long = (30L * 60L - freeUsedSec(c)).coerceAtLeast(0L)

    fun freeRunAt(c: Context): Long { freeRoll(c); return Vault.getLong(c, "free_run_at", 0L) }

    /** 代理开始跑：只在没在计时时写入起点，暂停再开不会重置额度 */
    fun freeBegin(c: Context) {
        freeRoll(c)
        if (Vault.getLong(c, "free_run_at", 0L) <= 0L)
            Vault.putLong(c, "free_run_at", System.currentTimeMillis())
    }

    /** 代理停止：把这一轮时长累加进今天已用，再清掉起点 */
    fun freeEnd(c: Context) {
        freeRoll(c)
        val run = Vault.getLong(c, "free_run_at", 0L)
        if (run > 0L) {
            val add = ((System.currentTimeMillis() - run) / 1000L).coerceAtLeast(0L)
            Vault.putLong(c, "free_used_sec", Vault.getLong(c, "free_used_sec", 0L) + add)
            Vault.putLong(c, "free_run_at", 0L)
        }
    }

    fun freeReset(c: Context) {
        Vault.putString(c, "free_day", freeToday())
        Vault.putLong(c, "free_used_sec", 0L)
        Vault.putLong(c, "free_run_at", 0L)
        Vault.putBool(c, "free_expired", false)
    }

    // 免费版单次 30 分钟到期标记（服务到期置位，UI 读取后清掉）
    fun freeExpired(c: Context) = Vault.getBool(c, "free_expired", false)
    fun setFreeExpired(c: Context, v: Boolean) = Vault.putBool(c, "free_expired", v)

    /** 到期时间放在加密仓里：改 XML、拷存档、回拨时间都会被判无效 */
    fun proUntil(c: Context): Long {
        if (Vault.tampered || !Vault.clockOk(c)) return 0L
        return Vault.getLong(c, "pro_until", 0L)
    }
    fun setProUntil(c: Context, v: Long) = Vault.putLong(c, "pro_until", v)

    fun isPro(c: Context): Boolean = proUntil(c) > System.currentTimeMillis()

    /** 当前会员档位：终身码显示终身会员，限时码显示年会员 */
    fun proPlan(c: Context): String = if (proUntil(c) >= Pay.LIFETIME) "终身会员" else "年会员"

    // ---- 会员撤销 ----
    fun revokeSeen(c: Context) = sp(c).getLong("revoke_seen", 0L)
    /** 被作者收回的时间（0 表示未收回），用于让激活码彻底失效 */
    fun revokedAt(c: Context) = Vault.getLong(c, "revoked_at", 0L)
    fun setRevokedAt(c: Context, v: Long) = Vault.putLong(c, "revoked_at", v)
    fun setRevokeSeen(c: Context, v: Long) = sp(c).edit().putLong("revoke_seen", v).apply()

    /** 撤销检查用到的下行游标（服务器时间·秒） */
    fun rvSince(c: Context) = sp(c).getLong("rv_since", 0L)
    fun setRvSince(c: Context, v: Long) = sp(c).edit().putLong("rv_since", v).apply()

    /** 已经向作者回报过「激活成功」的那枚激活码，避免重复记账 */
    fun usedKey(c: Context) = sp(c).getString("used_key", "") ?: ""
    fun setUsedKey(c: Context, v: String) = sp(c).edit().putString("used_key", v).apply()

    /** 设备码：由本机随机种子生成，卸载重装会变 */
    fun deviceCode(c: Context): String {
        val s = sp(c)
        val cached = s.getString("device_code", "")
        if (!cached.isNullOrEmpty()) return cached
        var seed = s.getString("seed", "") ?: ""
        if (seed.isEmpty()) {
            seed = java.util.UUID.randomUUID().toString().replace("-", "")
            s.edit().putString("seed", seed).apply()
        }
        val code = Pay.deviceCodeFrom(seed)
        s.edit().putString("device_code", code).apply()
        return code
    }


    // ---- 高级设置：与电脑端同一套口径 ----
    fun minSpeed(c: Context) = sp(c).getInt("min_speed", 100).coerceIn(20, 2000)
    fun setMinSpeed(c: Context, v: Int) = sp(c).edit().putInt("min_speed", v.coerceIn(20, 2000)).apply()

    fun maxDelay(c: Context) = sp(c).getInt("max_delay", 0).coerceIn(0, 5000)
    fun setMaxDelay(c: Context, v: Int) = sp(c).edit().putInt("max_delay", v.coerceIn(0, 5000)).apply()

    fun protocolAllow(c: Context) = sp(c).getString("protocol_allow", "") ?: ""
    fun setProtocolAllow(c: Context, v: String) = sp(c).edit().putString("protocol_allow", v.trim()).apply()

    fun excludeWords(c: Context) = sp(c).getString("exclude_words", "") ?: ""
    fun setExcludeWords(c: Context, v: String) = sp(c).edit().putString("exclude_words", v.trim()).apply()

    /** 切换参数是否按实测数据自动算（默认开；关掉才用手填的阈值/次数） */
    fun autoTune(c: Context) = sp(c).getBoolean("auto_tune", true)
    fun setAutoTune(c: Context, v: Boolean) = sp(c).edit().putBoolean("auto_tune", v).apply()

    fun switchStrikes(c: Context) = sp(c).getInt("switch_strikes", 2).coerceIn(1, 9)
    fun setSwitchStrikes(c: Context, v: Int) = sp(c).edit().putInt("switch_strikes", v.coerceIn(1, 9)).apply()

    /** fast：延迟一超标就找更快的；failover：当前节点彻底不通才换 */
    fun switchMode(c: Context) = sp(c).getString("switch_mode", "fast") ?: "fast"
    fun setSwitchMode(c: Context, v: String) = sp(c).edit().putString("switch_mode", v).apply()

    fun autoFetchOnOpen(c: Context) = sp(c).getBoolean("auto_fetch", false)
    fun setAutoFetchOnOpen(c: Context, v: Boolean) = sp(c).edit().putBoolean("auto_fetch", v).apply()

    fun autoProxyOnOpen(c: Context) = sp(c).getBoolean("auto_proxy", false)
    fun setAutoProxyOnOpen(c: Context, v: Boolean) = sp(c).edit().putBoolean("auto_proxy", v).apply()

    /** 每天定时更新的整点（-1 表示关闭） */
    fun dailyHour(c: Context) = sp(c).getInt("daily_hour", -1)
    fun setDailyHour(c: Context, v: Int) = sp(c).edit().putInt("daily_hour", v).apply()

    /** 每 N 小时更新一次（0 表示关闭，优先于每日整点） */
    fun everyNHours(c: Context) = sp(c).getInt("every_n_hours", 0).coerceIn(0, 72)
    fun setEveryNHours(c: Context, v: Int) = sp(c).edit().putInt("every_n_hours", v.coerceIn(0, 72)).apply()

    fun lastAutoMs(c: Context) = sp(c).getLong("last_auto_ms", 0L)
    fun setLastAutoMs(c: Context, v: Long) = sp(c).edit().putLong("last_auto_ms", v).apply()

    /** 0 精简 / 1 标准 / 2 详细 */
    fun logLevel(c: Context) = sp(c).getInt("log_level", 1).coerceIn(0, 2)
    fun setLogLevel(c: Context, v: Int) = sp(c).edit().putInt("log_level", v.coerceIn(0, 2)).apply()

    fun ipv6(c: Context) = sp(c).getBoolean("ipv6", false)
    fun setIpv6(c: Context, v: Boolean) = sp(c).edit().putBoolean("ipv6", v).apply()

    fun sniff(c: Context) = sp(c).getBoolean("sniff", true)
    fun setSniff(c: Context, v: Boolean) = sp(c).edit().putBoolean("sniff", v).apply()

    /** 自定义 DNS，逗号或空格分隔，留空用内置 */
    fun dnsList(c: Context) = sp(c).getString("dns_list", "") ?: ""
    fun setDnsList(c: Context, v: String) = sp(c).edit().putString("dns_list", v.trim()).apply()

    fun domesticDirect(c: Context) = sp(c).getBoolean("domestic_direct", true)
    fun setDomesticDirect(c: Context, v: Boolean) = sp(c).edit().putBoolean("domestic_direct", v).apply()

    /** 整套设置导出成一段 JSON，导入时按 key 回填 */
    fun dump(c: Context): String {
        val out = org.json.JSONObject()
        val map = sp(c).all
        for ((k, v) in map) {
            if (k.startsWith("pro_") || k == "revoked_at" || k == "used_key" || k == "seed" ||
                k == "device_code" || k == "rv_since" || k == "revoke_seen" || k == "sources_ok"
            ) continue
            out.put(k, v)
        }
        return out.toString()
    }

    fun restore(c: Context, json: String): Int {
        val o = org.json.JSONObject(json)
        val e = sp(c).edit()
        var n = 0
        val it = o.keys()
        while (it.hasNext()) {
            val k = it.next()
            if (k.startsWith("pro_") || k == "revoked_at" || k == "used_key" || k == "seed" ||
                k == "device_code" || k == "rv_since" || k == "revoke_seen" || k == "sources_ok"
            ) continue
            when (val v = o.get(k)) {
                is Boolean -> e.putBoolean(k, v)
                is Int -> e.putInt(k, v)
                is Long -> e.putLong(k, v)
                is String -> e.putString(k, v)
                is org.json.JSONArray -> {
                    val set = HashSet<String>()
                    for (i in 0 until v.length()) set.add(v.optString(i))
                    e.putStringSet(k, set)
                }
                else -> continue
            }
            n++
        }
        e.apply()
        return n
    }

    // ---- 获取模式：false = 快速筛选（默认），true = 完全筛选 ----
    fun fetchFull(c: Context) = sp(c).getBoolean("fetch_full", false)
    fun setFetchFull(c: Context, v: Boolean) = sp(c).edit().putBoolean("fetch_full", v).apply()

    // ---- 订阅源体检结果（每行一个可用源）----
    fun sourcesOk(c: Context): List<String> {
        val raw = sp(c).getString("sources_ok", "") ?: ""
        if (raw.isEmpty()) return emptyList()
        return raw.split("\n").filter { it.isNotBlank() }
    }

    fun setSourcesOk(c: Context, list: List<String>) =
        sp(c).edit().putString("sources_ok", list.joinToString("\n")).putLong("sources_ok_time", System.currentTimeMillis()).apply()

    fun sourcesOkTime(c: Context) = sp(c).getLong("sources_ok_time", 0L)

    // ---- 匿名装机统计：哪天已经上报过（yyyyMMdd，空=从未上报）----
    fun statDay(c: Context) = sp(c).getString("stat_day", "") ?: ""
    fun setStatDay(c: Context, d: String) = sp(c).edit().putString("stat_day", d).apply()
}
