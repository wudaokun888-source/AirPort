package com.airport.client

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.os.Build
import android.os.IBinder

/** 获取节点放到前台服务里跑：切页面、退到后台、锁屏都不中断 */
class FetchService : Service(), Fetch.Cb {

    override fun onBind(i: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        if (Build.VERSION.SDK_INT >= 26) {
            val nm = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            val ch = NotificationChannel(CH, "节点获取", NotificationManager.IMPORTANCE_LOW)
            ch.setShowBadge(false)
            nm.createNotificationChannel(ch)
        }
    }

    override fun onStartCommand(i: Intent?, f: Int, s: Int): Int {
        if (Fetch.running) return START_NOT_STICKY
        FetchHub.reset()
        try {
            startForeground(NID, build(0, "准备中…"))
        } catch (ignored: Exception) {
        }
        Fetch.run(applicationContext, this)
        return START_NOT_STICKY
    }

    private fun build(pct: Int, stage: String): Notification {
        val pi = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CH) else Notification.Builder(this)
        b.setContentTitle(if (pct > 0) "正在获取节点 $pct%" else "正在获取节点")
            .setContentText(stage)
            .setSmallIcon(R.drawable.notif)
            .setContentIntent(pi)
            .setOngoing(true)
        if (pct > 0) b.setProgress(100, pct, false)
        return b.build()
    }

    override fun log(msg: String) {
        FetchHub.log(msg)
    }

    override fun progress(pct: Int, stage: String) {
        FetchHub.progress(pct, stage)
        try {
            val nm = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            nm.notify(NID, build(pct, stage))
        } catch (ignored: Exception) {
        }
    }

    override fun node(n: Node) {
        FetchHub.node(n)
    }

    override fun finish(ok: List<Node>, subUrl: String) {
        try {
            if (ok.isNotEmpty()) {
                Nodes.save(this, ok)
                // 测速完成后按模式落选中节点：自动选择模式下直接切到最快的那一个；
                // 手动模式下尽量保留用户原来的选择，只有它已经不在新列表里时才回落到最快
                val old = Prefs.selectedNode(this)
                if (Prefs.autoPick(this) || ok.none { it.name == old }) {
                    Prefs.setSelectedNode(this, ok[0].name)
                }
            }
        } catch (ignored: Exception) {
        }
        FetchHub.done(ok)
        FetchHub.running = false
        try {
            stopForeground(true)
        } catch (ignored: Exception) {
        }
        stopSelf()
    }

    companion object {
        const val CH = "airport_fetch"
        const val NID = 1002
    }
}
