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

    // ---- 保留节点数量（与电脑端一致）----
    fun minNodes(c: Context) = sp(c).getInt("min_nodes", 30).coerceIn(30, 50)
    fun setMinNodes(c: Context, v: Int) = sp(c).edit().putInt("min_nodes", v.coerceIn(30, 50)).apply()
    fun maxNodes(c: Context): Int {
        val mn = minNodes(c)
        return sp(c).getInt("max_nodes", 50).coerceIn(mn, 50)
    }
    fun setMaxNodes(c: Context, v: Int) =
        sp(c).edit().putInt("max_nodes", v.coerceIn(minNodes(c), 50)).apply()

    // ---- 外观 ----
    fun themeMode(c: Context) = sp(c).getInt("theme_mode", 0)
    fun setThemeMode(c: Context, v: Int) = sp(c).edit().putInt("theme_mode", v).apply()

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
        val p = sp(c)
        if (p.getString("free_day", "") != today()) return 0
        return p.getInt("free_used", 0)
    }

    fun addFreeUsed(c: Context) {
        val p = sp(c)
        val used = if (p.getString("free_day", "") == today()) p.getInt("free_used", 0) else 0
        p.edit().putString("free_day", today()).putInt("free_used", used + 1).apply()
    }

    /** 清零当天的试用次数（作者自用维护） */
    fun resetFreeUsed(c: Context) {
        sp(c).edit().putString("free_day", today()).putInt("free_used", 0).apply()
    }

    /** 免费版单次 30 分钟的计时起点（持久化，避免杀进程重连就重新计时） */
    fun freeStart(c: Context) = sp(c).getLong("free_start", 0L)
    fun setFreeStart(c: Context, v: Long) = sp(c).edit().putLong("free_start", v).apply()

    // 免费版单次 30 分钟到期标记（服务到期置位，UI 读取后清掉）
    fun freeExpired(c: Context) = sp(c).getBoolean("free_expired", false)
    fun setFreeExpired(c: Context, v: Boolean) = sp(c).edit().putBoolean("free_expired", v).apply()

    fun proUntil(c: Context) = sp(c).getLong("pro_until", 0L)
    fun setProUntil(c: Context, v: Long) = sp(c).edit().putLong("pro_until", v).apply()

    fun isPro(c: Context): Boolean = proUntil(c) > System.currentTimeMillis()

    // ---- 会员撤销 ----
    fun revokeSeen(c: Context) = sp(c).getLong("revoke_seen", 0L)
    /** 被作者收回的时间（0 表示未收回），用于让激活码彻底失效 */
    fun revokedAt(c: Context) = sp(c).getLong("revoked_at", 0L)
    fun setRevokedAt(c: Context, v: Long) = sp(c).edit().putLong("revoked_at", v).apply()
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

    // ---- 订阅源体检结果（每行一个可用源）----
    fun sourcesOk(c: Context): List<String> {
        val raw = sp(c).getString("sources_ok", "") ?: ""
        if (raw.isEmpty()) return emptyList()
        return raw.split("\n").filter { it.isNotBlank() }
    }

    fun setSourcesOk(c: Context, list: List<String>) =
        sp(c).edit().putString("sources_ok", list.joinToString("\n")).putLong("sources_ok_time", System.currentTimeMillis()).apply()

    fun sourcesOkTime(c: Context) = sp(c).getLong("sources_ok_time", 0L)
}
