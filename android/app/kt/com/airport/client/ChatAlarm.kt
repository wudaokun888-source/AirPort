package com.airport.client

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/**
 * 闹钟心跳：系统每 5 分钟叫醒一次，补拉作者消息、重排下一次闹钟。
 * 有些定制系统（MIUI/澎湃）会把后台进程冻住，普通轮询停摆，靠这个兜底不丢消息。
 */
class ChatAlarm : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent?) {
        try {
            ChatWatch.start(c)
        } catch (t: Throwable) {
        }
    }
}
