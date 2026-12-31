package com.airport.client

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.util.Log

/**
 * 开机 / 系统更新后自启。
 * 以前只有打开 App 才会拉起 ChatWatch，手机重启或系统升级后作者消息就断了；
 * 这里接管 BOOT_COMPLETED（以及部分 ROM 的 QUICKBOOT_POWERON、应用升级后的 MY_PACKAGE_REPLACED），
 * 直接把后台消息守卫拉起来，同时重新排一次心跳闹钟。
 */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent?) {
        val a = i?.action ?: return
        if (a != Intent.ACTION_BOOT_COMPLETED &&
            a != "android.intent.action.QUICKBOOT_POWERON" &&
            a != "android.intent.action.LOCKED_BOOT_COMPLETED" &&
            a != Intent.ACTION_MY_PACKAGE_REPLACED
        ) return
        try {
            ChatWatch.start(c)
        } catch (t: Throwable) {
            Log.w("BootReceiver", "boot start fail: " + t)
        }
        // 开机后立刻排一次心跳，保证后面即使进程被冻住也有闹钟兜底
        try {
            ChatWatch.armHeartbeatIn(c, 5 * 60 * 1000L)
        } catch (t: Throwable) {
            Log.w("BootReceiver", "boot alarm fail: " + t)
        }
    }
}
