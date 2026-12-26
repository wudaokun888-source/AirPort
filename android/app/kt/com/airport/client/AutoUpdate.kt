package com.airport.client

import android.content.Context

/**
 * 启动与定时更新：
 * 安卓没有可靠的常驻闹钟（省电策略随时会掐掉），所以统一在「应用回到前台」和「代理服务运行中」两个时机检查，
 * 到期才触发一次获取，间隔由设置里的「每 N 小时」「每天整点」决定，两者都关就不自动跑。
 */
object AutoUpdate {

    private const val MIN_GAP = 30L * 60L * 1000L   // 最短 30 分钟，避免反复开应用刷节点

    /** 距离下次可以自动更新还有多少毫秒，<=0 表示现在就该跑 */
    fun dueIn(c: Context): Long {
        val last = Prefs.lastAutoMs(c)
        val every = Prefs.everyNHours(c)
        val hour = Prefs.dailyHour(c)
        if (every <= 0 && hour < 0) return Long.MAX_VALUE
        val now = System.currentTimeMillis()
        if (every > 0) {
            val next = last + every * 3600_000L
            return maxOf(next, last + MIN_GAP) - now
        }
        // 每日整点：算出今天该跑的时刻，没跑过就现在跑
        val cal = java.util.Calendar.getInstance()
        cal.set(java.util.Calendar.HOUR_OF_DAY, hour)
        cal.set(java.util.Calendar.MINUTE, 0)
        cal.set(java.util.Calendar.SECOND, 0)
        cal.set(java.util.Calendar.MILLISECOND, 0)
        var target = cal.timeInMillis
        if (target > now) target -= 24 * 3600_000L   // 今天这个点还没到，那最近一次是昨天
        if (last >= target) return (target + 24 * 3600_000L) - now
        return target - now
    }

    fun isDue(c: Context): Boolean = dueIn(c) <= 0

    /** 关掉再打开开关时，从当下重新计时，避免立刻又跑一次 */
    fun touch(c: Context) = Prefs.setLastAutoMs(c, System.currentTimeMillis())

    fun markDone(c: Context) = Prefs.setLastAutoMs(c, System.currentTimeMillis())
}
