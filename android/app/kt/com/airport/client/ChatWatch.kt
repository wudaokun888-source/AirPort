package com.airport.client

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.IBinder
import android.util.Log
import java.util.concurrent.atomic.AtomicBoolean

/**
 * 后台消息守卫。
 * App 不在前台时，作者（商家端）发来的回复/开通/撤销也能第一时间弹出系统通知，
 * 并把「未读」标记落盘：下次打开 App，概览页第一条、设置里的「联系客服」和底部页签都会亮红点。
 * 前台服务常驻一条低优先级通知，避免被系统清理；不联网时不耗电。
 */
class ChatWatch : Service() {

    companion object {
        private const val CH_SVC = "watch2"
        private const val CH_CHAT = "chat"
        private const val NID = 1207
        private const val NID_CHAT = 911

        /** App 是否在前台（MainActivity 维护），前台时不重复弹通知 */
        @Volatile var appVisible = false

        /** 排下一次心跳闹钟。服务、闹钟广播、超时兜底都用这一份逻辑，避免三处各写一遍又不同步 */
        fun armHeartbeatIn(c: Context, delayMs: Long) {
            val am = try {
                c.getSystemService(Context.ALARM_SERVICE) as android.app.AlarmManager
            } catch (t: Throwable) {
                Log.w("ChatWatch", "alarm service unavailable: $t")
                return
            }
            val pi = PendingIntent.getBroadcast(
                c, 31, Intent(c, ChatAlarm::class.java),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            val at = System.currentTimeMillis() + delayMs
            // 以前只调 setExactAndAllowWhileIdle，而清单里没有 SCHEDULE_EXACT_ALARM，
            // Android 12+ 每次都抛 SecurityException 又被 catch 吞掉 —— 闹钟心跳其实从来没生效过。
            val exactOk = if (Build.VERSION.SDK_INT >= 31) {
                try {
                    am.canScheduleExactAlarms()
                } catch (t: Throwable) {
                    false
                }
            } else true
            if (exactOk) {
                try {
                    if (Build.VERSION.SDK_INT >= 23) {
                        am.setExactAndAllowWhileIdle(android.app.AlarmManager.RTC_WAKEUP, at, pi)
                    } else {
                        am.setExact(android.app.AlarmManager.RTC_WAKEUP, at, pi)
                    }
                    return
                } catch (t: Throwable) {
                    Log.w("ChatWatch", "exact alarm rejected: $t")
                }
            }
            try {
                // 降级：不精确但允许在 Doze 里触发，不需要任何特殊权限
                if (Build.VERSION.SDK_INT >= 23) {
                    am.setAndAllowWhileIdle(android.app.AlarmManager.RTC_WAKEUP, at, pi)
                } else {
                    am.set(android.app.AlarmManager.RTC_WAKEUP, at, pi)
                }
            } catch (t: Throwable) {
                Log.w("ChatWatch", "alarm arm failed: $t")
            }
        }

        fun start(c: Context) {
            try {
                val i = Intent(c, ChatWatch::class.java)
                if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i) else c.startService(i)
            } catch (t: Throwable) {
                Log.w("ChatWatch", "poll fail: " + t)
            }
        }

        fun stop(c: Context) {
            try {
                c.stopService(Intent(c, ChatWatch::class.java))
            } catch (ignored: Throwable) {
            }
        }
    }

    private val alive = AtomicBoolean(true)

    /** SSE 是否在线（在线时轮询降频，省 ntfy 配额） */
    @Volatile private var streamAlive = false

    /** 静音音频轨道：MIUI 不会冻结正在播放音频的进程，用它把后台消息进程钉住 */
    private var keep: android.media.AudioTrack? = null
    private val sp by lazy { getSharedPreferences("chatwatch", Context.MODE_PRIVATE) }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        // 显式只报 mediaPlayback 一种类型：Android 15 下 dataSync 前台服务 24 小时里只能用 6 小时，
        // 到点会被系统掐断（Fatal: did not stop within its timeout），保活就白做了。
        if (Build.VERSION.SDK_INT >= 29) {
            startForeground(NID, ongoing(), android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK)
        } else {
            startForeground(NID, ongoing())
        }
        Thread { loop() }.start()
        Thread { streamLoop() }.start()
        armHeartbeat()
        startKeepAlive()
        Thread { keepAliveDog() }.start()
    }

    /** 看门狗：轨道被系统静默回收（MIUI 常见）时立即重建，保持「正在播放」状态 */
    private fun keepAliveDog() {
        while (alive.get()) {
            try {
                Thread.sleep(15_000L)
            } catch (t: Throwable) {
                return
            }
            if (!alive.get()) return
            val cur = keep
            val ok = cur != null && cur.playState == android.media.AudioTrack.PLAYSTATE_PLAYING
            if (!ok) {
                try {
                    cur?.release()
                } catch (ignored: Throwable) {
                }
                keep = null
                startKeepAlive()
            }
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        // 闹钟/系统叫醒时立刻拉一次，别等 25 秒轮询（被冻结的进程往往只被放开几秒）
        Thread { oneShot() }.start()
        armHeartbeat()
        return START_STICKY
    }

    /** 立刻拉一次作者消息 */
    private fun oneShot() {
        try {
            val dev = Prefs.deviceCode(this)
            val since = sp.getLong("since", System.currentTimeMillis() / 1000 - 5)
            val (list, next) = Wire.fetchFromSeller(dev, since)
            if (next > since) sp.edit().putLong("since", next).apply()
            sp.edit().putLong("lastPoll", System.currentTimeMillis()).apply()
            for (m in list) onIncoming(m)
        } catch (t: Throwable) {
        }
    }

    override fun onDestroy() {
        alive.set(false)
        try {
            keep?.stop()
            keep?.release()
        } catch (ignored: Throwable) {
        }
        keep = null
        super.onDestroy()
    }

    private fun channels() {
        val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        if (Build.VERSION.SDK_INT >= 26) {
            nm.createNotificationChannel(
                NotificationChannel(CH_SVC, "消息提醒常驻", NotificationManager.IMPORTANCE_LOW).apply {
                    setShowBadge(false)
                    setSound(null, null)
                }
            )
            nm.createNotificationChannel(
                NotificationChannel(CH_CHAT, "作者回复", NotificationManager.IMPORTANCE_DEFAULT)
            )
        }
    }

    private fun ongoing(): Notification {
        channels()
        val pi = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CH_SVC)
        else Notification.Builder(this)
        return b.setContentTitle("AirPort")
            .setContentText("作者回复会即时提醒")
            .setSmallIcon(android.R.drawable.stat_sys_download_done)
            .setContentIntent(pi)
            .setOngoing(true)
            .setShowWhen(false)
            .build()
    }

    private fun notifyChat(m: Wire.Msg) {
        channels()
        val pi = PendingIntent.getActivity(
            this, 1, Intent(this, MainActivity::class.java)
                .putExtra("openChat", true),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
        )
        val head = when (m.kind) {
            Wire.KIND_GRANT -> "会员已开通"
            Wire.KIND_REVOKE -> "会员授权有变动"
            Wire.KIND_RESTORE -> "会员授权已恢复"
            else -> "作者回复了你"
        }
        val body = m.text.replace("\n", " ").let { if (it.length > 60) it.substring(0, 60) + "…" else it }
        val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CH_CHAT)
        else Notification.Builder(this)
        val n = b.setContentTitle(head)
            .setContentText(body)
            .setSmallIcon(android.R.drawable.stat_notify_chat)
            .setContentIntent(pi)
            .setAutoCancel(true)
            .setWhen(m.time)
            .setShowWhen(true)
            .build()
        try {
            (getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager).notify(NID_CHAT, n)
            Log.i("ChatWatch", "notified: " + head + " / " + body)
        } catch (t: Throwable) {
            Log.w("ChatWatch", "notify fail: " + t)
        }
    }

    /** 同一条消息既可能来自 SSE、也可能来自轮询，这里做去重，避免重复提醒 */
    private val lastKey = java.util.concurrent.atomic.AtomicLong(0L)

    /** 收到一条作者消息后的统一处理：落未读 + 需要时弹通知 */
    private fun onIncoming(m: Wire.Msg) {
        if (m.time <= lastKey.get()) return
        lastKey.set(m.time)
        if (m.time / 1000 > sp.getLong("since", 0L)) sp.edit().putLong("since", m.time / 1000).apply()
        // 授权类报文当场生效：作者在商家端点了撤销/开通，App 在后台也要立刻掉会员或变会员，
        // 不能等用户回前台、也不能等进入对话页才处理。处理完广播给界面刷新。
        if (m.kind != Wire.KIND_CHAT) {
            try {
                Auth.apply(this, m.kind, m.text)
            } catch (ignored: Throwable) {
            }
        }
        val seen = Prefs.chatSeen(this)
        if (m.time <= seen) return
        Prefs.setChatUnread(this, true)
        if (!appVisible) notifyChat(m)
    }

    /** SSE 常连：作者一发就收到；429（ntfy 按 IP 限流）时退避 2 分钟，别越限越重连 */
    private fun streamLoop() {
        while (alive.get()) {
            var wait = 5000L
            try {
                val dev = Prefs.deviceCode(this)
                val since = sp.getLong("since", System.currentTimeMillis() / 1000 - 5)
                streamAlive = true
                Wire.streamFromSeller(dev, since, { alive.get() }) { m -> onIncoming(m) }
            } catch (t: Throwable) {
                val msg = t.message ?: ""
                if (msg.contains("429")) wait = 120000L

                streamAlive = false
            } finally {
                streamAlive = false
            }
            if (!alive.get()) return
            try {
                Thread.sleep(wait)
            } catch (ignored: InterruptedException) {
                return
            }
        }
    }

    /** 播放 0 音量的静音流，让系统认为本应用在出声，从而不再冻结后台进程 */
    private fun startKeepAlive() {
        try {
            if (keep != null) return
            val sr = 8000
            val fmt = android.media.AudioFormat.CHANNEL_OUT_MONO
            val enc = android.media.AudioFormat.ENCODING_PCM_16BIT
            var min = android.media.AudioTrack.getMinBufferSize(sr, fmt, enc)
            if (min < 8192) min = 8192
            val at: android.media.AudioTrack = if (Build.VERSION.SDK_INT >= 23) {
                android.media.AudioTrack.Builder()
                    .setAudioAttributes(
                        android.media.AudioAttributes.Builder()
                            .setUsage(android.media.AudioAttributes.USAGE_MEDIA)
                            .setContentType(android.media.AudioAttributes.CONTENT_TYPE_MUSIC)
                            .build()
                    )
                    .setAudioFormat(
                        android.media.AudioFormat.Builder()
                            .setEncoding(enc).setSampleRate(sr).setChannelMask(fmt).build()
                    )
                    .setBufferSizeInBytes(min)
                    .setTransferMode(android.media.AudioTrack.MODE_STREAM)
                    .build()
            } else {
                @Suppress("DEPRECATION")
                android.media.AudioTrack(
                    android.media.AudioManager.STREAM_MUSIC, sr, fmt, enc, min,
                    android.media.AudioTrack.MODE_STREAM
                )
            }
            at.setVolume(1f)
            at.play()
            keep = at
            Thread {
                val buf = ByteArray(min)
                while (alive.get() && keep === at) {
                    try {
                        val n = at.write(buf, 0, buf.size)
                        if (n < 0) break
                    } catch (t: Throwable) {
                        break
                    }
                }
                // 写入断了说明轨道被系统收走，稍后自动重建
                try {
                    at.stop(); at.release()
                } catch (ignored: Throwable) {
                }
                if (keep === at) keep = null
            }.start()
        } catch (t: Throwable) {
        }
    }

    /** 系统级闹钟心跳：MIUI 把进程冻结时，闹钟广播仍能把它叫醒去拉一次消息 */
    private fun armHeartbeat() {
        armHeartbeatIn(this, 5 * 60 * 1000L)
    }

    /** Android 15 起 dataSync 类前台服务超时会回调这里；这里只报 mediaPlayback，理论上不会走到 */
    override fun onTimeout(startId: Int, fgsType: Int) {
        Log.w("ChatWatch", "onTimeout type=$fgsType startId=$startId")
        // 被系统判超时后先补一次闹钟，1 分钟后由广播把服务重新拉起，不然就一直断着了
        try {
            armHeartbeatIn(this, 60 * 1000L)
        } catch (ignored: Throwable) {
        }
        try {
            stopSelf()
        } catch (ignored: Throwable) {
        }
    }

    private fun loop() {
        // 首次启动只从「现在」开始盯，避免把历史消息一次性当新消息弹出来
        if (!sp.contains("since")) {
            sp.edit().putLong("since", System.currentTimeMillis() / 1000 - 5).apply()
        }
        while (alive.get()) {
            // SSE 通着就不必勤轮询，避免把 ntfy 免费实例的按 IP 配额打满
            var wait = if (streamAlive) 180_000L else 25_000L
            try {
                if (streamAlive) {
                    try {
                        Thread.sleep(wait)
                    } catch (ignored: InterruptedException) {
                        return
                    }
                    continue
                }
                val dev = Prefs.deviceCode(this)
                val since = sp.getLong("since", System.currentTimeMillis() / 1000 - 5)
                val (list, next) = Wire.fetchFromSeller(dev, since)
                if (next > since) sp.edit().putLong("since", next).apply()
                sp.edit().putLong("lastPoll", System.currentTimeMillis()).apply()
                for (m in list) onIncoming(m)
            } catch (ignored: Throwable) {
            }
            try {
                Thread.sleep(wait)
            } catch (ignored: InterruptedException) {
                return
            }
        }
    }
}
