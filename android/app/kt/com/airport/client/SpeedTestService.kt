package com.airport.client

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.os.Build
import android.os.IBinder

/** 节点测速放到前台服务里跑：切到别的页面、退到后台都不会中断 */
class SpeedTestService : Service(), SpeedTest.Sink {

    override fun onBind(i: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        if (Build.VERSION.SDK_INT >= 26) {
            val nm = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            val ch = NotificationChannel(CH, "节点测速", NotificationManager.IMPORTANCE_LOW)
            ch.setShowBadge(false)
            nm.createNotificationChannel(ch)
        }
        SpeedTest.attach(this)
    }

    override fun onDestroy() {
        SpeedTest.detach(this)
        super.onDestroy()
    }

    override fun onStartCommand(i: Intent?, f: Int, s: Int): Int {
        try {
            startForeground(NID, build(0, "准备中…"))
        } catch (ignored: Exception) {
        }
        Thread {
            SpeedTest.run(applicationContext)
        }.start()
        return START_NOT_STICKY
    }

    private fun build(pct: Int, text: String): Notification {
        val pi = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CH) else Notification.Builder(this)
        b.setContentTitle(if (pct > 0) "节点测速 $pct%" else "节点测速")
            .setContentText(text)
            .setSmallIcon(R.drawable.notif)
            .setContentIntent(pi)
            .setOngoing(true)
        if (pct > 0) b.setProgress(100, pct, false)
        return b.build()
    }

    override fun onTestStart(total: Int) {
        notify(0, "共 $total 个节点")
    }

    override fun onTesting(name: String, index: Int, total: Int) {
        notify(0, "正在测 $name（$index/$total）")
    }

    override fun onTestResult(n: Node, speedPhase: Boolean) {}

    override fun onTestProgress(pct: Int, stage: String) {
        notify(pct, stage)
    }

    override fun onTestDone(list: List<Node>) {
        try {
            stopForeground(true)
        } catch (ignored: Exception) {
        }
        stopSelf()
    }

    private fun notify(pct: Int, text: String) {
        try {
            val nm = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            nm.notify(NID, build(pct, text))
        } catch (ignored: Exception) {
        }
    }

    companion object {
        const val CH = "airport_speed"
        const val NID = 1003
    }
}
