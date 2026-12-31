package com.airport.client

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Intent
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.util.Log
import java.io.File

class AirportService : VpnService() {

    private var tun: ParcelFileDescriptor? = null
    private var kernel: Kernel? = null
    private var monitor: Thread? = null
    private var cfgPath: String? = null

    @Volatile
    private var stopping = false

    @Volatile
    private var starting = false

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent != null && ACTION_STOP == intent.action) {
            // 用户主动停止才算一次免费时长结束，异常退出不清起点，重连继续累加
            Prefs.setFreeStart(this, 0L)
            shuttingDown()
            stopSelf()
            return START_NOT_STICKY
        }
        if (intent != null && ACTION_SWITCH == intent.action) {
            // 已连接状态下即时切换节点，不重建 VPN
            val nm = intent.getStringExtra("name") ?: ""
            if (nm.isNotEmpty()) {
                Prefs.setSelectedNode(this, nm)
                if (active && kernel != null) {
                    Thread {
                        try {
                            if (kernel?.select("PROXY", nm) == true) {
                                currentName = nm
                                currentDelay = -1
                                notifyForeground(nm + " · 已切换")
                            }
                        } catch (ignored: Throwable) {
                        }
                    }.start()
                }
            }
            return START_STICKY
        }
        // 主线程只做前台化，避免 establish / waitReady 阻塞导致 ANR
        notifyForeground("正在启动…")
        if (active || starting) return START_STICKY
        starting = true
        startingUp = true
        Thread {
            try {
                startVpn()
            } catch (t: Throwable) {
                lastError = "启动异常：$t"
                Log.e("AirPort", "start fail", t)
                try {
                    shuttingDown()
                } catch (ignored: Exception) {
                }
                stopSelf()
            } finally {
                starting = false
                startingUp = false
            }
        }.start()
        return START_STICKY
    }

    private fun slog(msg: String) {
        try {
            val lf = File(getExternalFilesDir(null) ?: filesDir, "service.log")
            if (lf.length() > 256 * 1024) lf.delete()
            lf.appendText(
                java.text.SimpleDateFormat("HH:mm:ss", java.util.Locale.ROOT).format(java.util.Date()) + " " + msg + "\n"
            )
        } catch (ignored: Exception) {
        }
    }

    private var channelReady = false

    private fun notifyForeground(text: String) {
        val nm = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
        if (!channelReady && Build.VERSION.SDK_INT >= 26) {
            val ch = NotificationChannel(CHANNEL, "AirPort 连接状态", NotificationManager.IMPORTANCE_LOW)
            ch.setShowBadge(false)
            nm.createNotificationChannel(ch)
            channelReady = true
        }
        val pi = PendingIntent.getActivity(
            this, 0, Intent(this, MainActivity::class.java),
            if (Build.VERSION.SDK_INT >= 23) PendingIntent.FLAG_IMMUTABLE else 0
        )
        val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, CHANNEL) else Notification.Builder(this)
        b.setContentTitle("AirPort 已连接")
            .setContentText(text)
            .setSmallIcon(R.drawable.notif)
            .setOngoing(true)
            .setContentIntent(pi)
        // 必须显式声明 specialUse：Android 14+ 强制要求带类型，而 dataSync 在 Android 15 下
        // 24 小时内累计只能跑 6 小时，到点系统会掐断并抛 RemoteServiceException（代理直接掉线）。
        if (Build.VERSION.SDK_INT >= 34) {
            startForeground(NOTIFY_ID, b.build(), android.content.pm.ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)
        } else {
            startForeground(NOTIFY_ID, b.build())
        }
    }

    /** 兜底：万一被系统判定超时，体面收尾，别让进程崩掉把 VPN 一起带走 */
    override fun onTimeout(startId: Int, fgsType: Int) {
        Log.w("AirPort", "onTimeout type=$fgsType startId=$startId")
        try {
            stopSelf()
        } catch (ignored: Throwable) {
        }
    }

    private fun startVpn() {
        if (active) return
        lastError = ""
        try {
            notifyForeground("正在启动…")
            val nodes = Nodes.load(this@AirportService)
            if (nodes.isEmpty()) {
                lastError = "还没有可用节点，请先获取"
                notifyForeground(lastError)
                stopSelf()
                return
            }
            val want = Prefs.selectedNode(this)
            var pick = nodes[0]
            if (Prefs.autoPick(this@AirportService) || want.isEmpty()) {
                val pool = Prefs.preferPool(nodes, Prefs.ignored(this@AirportService))
                val fastest = pool.filter { it.speed > 0 }.maxByOrNull { it.speed }
                val lowest = pool.filter { it.delay > 0 }.minByOrNull { it.delay }
                pick = fastest ?: lowest ?: pool.firstOrNull() ?: nodes[0]
                slog("auto pick=" + pick.name + " region=" + Prefs.preferRegion)
            } else {
                for (n in nodes) if (n.name == want) {
                    pick = n
                    break
                }
            }

            val dir = File(filesDir, "run").apply { mkdirs() }
            val cfg = File(dir, "run.yaml")
            Kernel.applyPrefs(this@AirportService)
            Rules.ensure(this@AirportService)
            val ruleList = Rules.build(this@AirportService)
            slog("rules=" + ruleList.size + " geo=" + Rules.geoReady(this@AirportService))
            cfg.writeText(
                Kernel.buildConfig(nodes, "PROXY", 7891, 9091, "airport", ruleList),
                Charsets.UTF_8
            )

            cfgPath = cfg.absolutePath
            slog("config written, start kernel")
            val k = Kernel(9091, "airport")
            if (!k.start(this, dir, cfg.absolutePath)) {
                lastError = "内核启动失败"
                notifyForeground(lastError)
                stopSelf()
                return
            }
            kernel = k
            // 切换失败时内核会留在组内第一个节点，界面必须反映真实节点
            if (!k.selectVerified("PROXY", pick.name)) {
                val real = k.current("PROXY")
                slog("select " + pick.name + " failed, real=" + real)
                if (real != null && real.isNotEmpty()) pick = nodes.firstOrNull { it.name == real } ?: pick
            }
            currentName = pick.name
            currentDelay = pick.delay

            val builder = Builder()
            builder.setSession("AirPort")
            builder.setMtu(8500)
            builder.addAddress("198.18.0.1", 30)
            builder.addRoute("0.0.0.0", 0)
            builder.addDnsServer("223.5.5.5")
            builder.addDnsServer("119.29.29.29")
            // 隧道只转发 IPv4（hev 侧未配 IPv6 地址）。如果不把 ::/0 收进来，
            // 手机有 IPv6 时 App 会绕过代理直连 v6 地址，属于实打实的泄漏；
            // 收进来后 v6 包在隧道里被丢弃，系统随即回落到 v4，走代理正常。
            try {
                builder.addAddress("fc00::1", 128)
                builder.addRoute("::", 0)
            } catch (t: Throwable) {
                slog("ipv6 capture skipped: " + t)
            }
            try {
                builder.addDisallowedApplication(packageName)
            } catch (ignored: Exception) {
            }
            // 自定义排除的应用：这些 App 的流量不经过 VPN
            for (pkg in Prefs.excludeApps(this@AirportService)) {
                try {
                    builder.addDisallowedApplication(pkg)
                } catch (ignored: Exception) {
                }
            }
            slog("kernel ready, establish vpn")
            tun = builder.establish()
            slog("establish result=" + (tun != null))
            if (tun == null) {
                lastError = "VPN 建立被拒绝"
                k.stop()
                notifyForeground(lastError)
                stopSelf()
                return
            }

            try {
                File(getExternalFilesDir(null) ?: filesDir, "hev.log").takeIf { it.length() > 512 * 1024 }?.delete()
            } catch (ignored: Throwable) {
            }
            val tcfg = File(dir, "tunnel.yaml")
            tcfg.writeText(
                "tunnel:\n  mtu: 8500\n  ipv4: 198.18.0.1\n" +
                        "socks5:\n  port: 7891\n  address: 127.0.0.1\n  udp: 'udp'\n" +
                        "misc:\n  task-stack-size: 20480\n  tcp-buffer-size: 128\n  log-level: error\n  log-file: " +
                        File(getExternalFilesDir(null) ?: filesDir, "hev.log").absolutePath + "\n", Charsets.UTF_8
            )

            // hev 的 TProxyStartService 内部是阻塞式主循环，必须放到独立线程，靠 TProxyIsRunning 判断是否起来
            val tfd = tun!!.fd
            val tpath = tcfg.absolutePath
            var ok = false
            Thread {
                try {
                    val r = Tunnel.TProxyStartService(tpath, tfd)
                    slog("tproxy thread exit=" + r)
                } catch (t: Throwable) {
                    slog("tproxy thread error: " + t)
                }
            }.start()
            for (i in 0 until 50) {
                Thread.sleep(100)
                try {
                    if (Tunnel.TProxyIsRunning()) {
                        ok = true
                        break
                    }
                } catch (t: Throwable) {
                    slog("isRunning error: " + t)
                    break
                }
            }
            slog("tproxy running=" + ok)
            if (!ok) {
                lastError = "隧道启动失败"
                tun?.close()
                k.stop()
                notifyForeground(lastError)
                stopSelf()
                return
            }
            active = true
            connectedAt = System.currentTimeMillis()
            if (!Prefs.isPro(this@AirportService)) {
                // 免费版：每天累计 30 分钟。这里只是把「本轮开始」记上，暂停再开不会重置额度
                if (Prefs.freeLeftSec(this@AirportService) <= 0L) {
                    lastError = "免费版今日 30 分钟已用完"
                    Prefs.setFreeExpired(this@AirportService, true)
                    tun?.close()
                    k.stop()
                    notifyForeground(lastError)
                    stopSelf()
                    return
                }
                Prefs.freeBegin(this@AirportService)
            }
            NetFloat.attach(this)
            slog("vpn up, node=" + pick.name)
            notifyForeground("当前节点 ${pick.name}")
            startMonitor()
        } catch (e: Throwable) {
            lastError = "启动异常：$e"
            Log.e("AirPort", "start fail", e)
            shuttingDown()
            stopSelf()
        }
    }

    private fun startMonitor() {
        monitor = Thread {
            var tick = 0
            var lastRx = -1L
            var lastTx = -1L
            var smooth = 0.0
            var smoothUp = 0.0
            var lastSwitchAt = 0L
            var slowHits = 0
            while (!stopping && active) {
                try {
                    Thread.sleep(1000)
                    tick++
                    if (speedResetReq) {
                        speedResetReq = false
                        smooth = 0.0
                        smoothUp = 0.0
                        downSpeed = 0.0
                        upSpeed = 0.0
                    }
                    try {
                        val st = Tunnel.TProxyGetStats()
                        if (st != null && st.size >= 4) {
                            val tx = st[1]
                            val rx = st[3]
                            if (lastRx >= 0 && rx >= lastRx && tx >= lastTx) {
                                val d = (rx - lastRx).toDouble() / 1024.0
                                val u = (tx - lastTx).toDouble() / 1024.0
                                smooth = smooth * 0.5 + d * 0.5
                                smoothUp = smoothUp * 0.5 + u * 0.5
                                if (smooth < 0.6) smooth = 0.0
                                if (smoothUp < 0.6) smoothUp = 0.0
                            }
                            lastRx = rx
                            lastTx = tx
                            totalDown = rx
                            totalUp = tx
                            downSpeed = smooth
                            upSpeed = smoothUp
                        }
                    } catch (ignored: Throwable) {
                    }

                    // 免费版单次时长上限 30 分钟，到点自动断开
                    if (!Prefs.isPro(this@AirportService) && connectedAt > 0) {
                        val left = Prefs.freeLeftSec(this@AirportService)
                        if (left <= 0L) {
                            slog("free daily 30min used up, shutting down")
                            Prefs.setFreeExpired(this@AirportService, true)
                            Prefs.freeEnd(this@AirportService)
                            shuttingDown()
                            stopSelf()
                            break
                        } else if (left <= 60L && tick % 30 == 0) {
                            notifyForeground("免费版今日剩 1 分钟 · " + speedText())
                        }
                    }

                    // 内核看门狗：mihomo 被系统清理后 VPN 仍在，流量会黑洞，必须自愈
                    if (tick % 5 == 0 && active) {
                        val wk = kernel
                        if (wk != null && !wk.alive()) {
                            var ok = false
                            try {
                                val cp = cfgPath
                                if (cp != null) {
                                    val runDir = File(cp).parentFile
                                    if (runDir != null) ok = wk.start(this@AirportService, runDir, cp)
                                    if (ok && currentName.isNotEmpty()) ok = wk.selectVerified("PROXY", currentName)
                                }
                            } catch (ignored: Throwable) {
                            }
                            slog("kernel watchdog restart=" + ok)
                            if (!ok) {
                                lastError = "内核异常退出，已停止"
                                notifyForeground(lastError)
                                shuttingDown()
                                stopSelf()
                                break
                            }
                        }
                    }

                    if (tick % 30 == 0) {
                        val k = kernel
                        if (k != null) {
                            val cur = k.current("PROXY")
                            if (cur != null) currentName = cur
                            val d = k.delay(currentName, 2500)
                            currentDelay = d
                            if (Prefs.autoSwitch(this@AirportService)) {
                                val now = System.currentTimeMillis()
                                val nodes = Nodes.load(this@AirportService)
                                val ign = Prefs.ignored(this@AirportService)
                                val usable = Prefs.preferPool(nodes, ign)
                                // 阈值不再写死：按现有节点实测延迟的中位数 ×2.2 算，钳在 160~1200ms，
                                // 再和用户手填的值取大者（手填只是保底，不会把阈值压到一抖动就换）
                                val ds = usable.map { it.delay }.filter { it > 0 }.sorted()
                                val median = if (ds.isEmpty()) 0 else ds[ds.size / 2]
                                val autoLimit = if (median > 0) (median * 2.2).toInt().coerceIn(160, 1200) else 0
                                val autoOn = Prefs.autoTune(this@AirportService)
                                val fallback = if (ds.isNotEmpty()) autoLimit else 350
                                val limit = if (autoOn) fallback else Prefs.switchBelow(this@AirportService)
                                // 连续偏低次数：节点多、延迟接近时要求连测 3 次，减少误切
                                val strikes = if (autoOn) (if (ds.size >= 8) 3 else 2)
                                else Prefs.switchStrikes(this@AirportService)
                                // 连续偏低次数：连测几次都不达标才切，单次抖动不换
                                val bad = d < 0 || (limit > 0 && d > limit)
                                if (bad) slowHits++ else slowHits = 0
                                // 故障转移模式只认「彻底不通」，延迟差一点不切
                                val fire = if (Prefs.switchMode(this@AirportService) == "failover") d < 0 else bad
                                // 90 秒冷却，避免每 8 秒抖动式换节点
                                if (fire && slowHits >= strikes && now - lastSwitchAt > 90000) {
                                    var best: Node? = null
                                    for (n in usable) {
                                        if (n.name == currentName) continue
                                        if (n.speed <= 0 || !n.alive) continue
                                        if (best == null || n.speed > best.speed) best = n
                                    }
                                    // 只有明显更优（速度快 30% 以上，或当前节点彻底不通）才切
                                    val curSpeed = nodes.firstOrNull { it.name == currentName }?.speed ?: 0.0
                                    val better = best != null && (d < 0 || best.speed > curSpeed * 1.3)
                                    if (better && k.select("PROXY", best!!.name)) {
                                        currentName = best.name
                                        currentDelay = best.delay
                                        Prefs.setSelectedNode(this@AirportService, best.name)
                                        lastSwitchAt = now
                                        slowHits = 0
                                        slog("auto switch -> ${best.name} (delay=$d limit=$limit 中位=$median)")
                                    }
                                }
                            }
                        }
                    }
                    if (tick % 3 == 0) {
                        notifyForeground(currentName + " · " + speedText())
                    }
                } catch (ie: InterruptedException) {
                    break
                } catch (ignored: Exception) {
                }
            }
        }
        monitor?.start()
    }

    private fun speedText(): String {
        val d = downSpeed
        val u = upSpeed
        val ds = if (d >= 1024) String.format(java.util.Locale.ROOT, "%.1f MB/s", d / 1024) else String.format(java.util.Locale.ROOT, "%.0f KB/s", d)
        val us = if (u >= 1024) String.format(java.util.Locale.ROOT, "%.1f MB/s", u / 1024) else String.format(java.util.Locale.ROOT, "%.0f KB/s", u)
        return "↓ $ds  ↑ $us"
    }

    private fun shuttingDown() {
        try { if (!Prefs.isPro(this)) Prefs.freeEnd(this) } catch (ignored: Throwable) {}
        stopping = true
        active = false
        NetFloat.detach()
        try {
            Tunnel.TProxyStopService()
        } catch (ignored: Throwable) {
        }
        try {
            tun?.close()
        } catch (ignored: Exception) {
        }
        tun = null
        kernel?.stop()
        kernel = null
        monitor?.interrupt()
        stopForeground(true)
    }

    override fun onRevoke() {
        shuttingDown()
        stopSelf()
        super.onRevoke()
    }

    override fun onDestroy() {
        shuttingDown()
        super.onDestroy()
    }

    companion object {
        const val ACTION_START = "com.airport.client.START"
        const val ACTION_STOP = "com.airport.client.STOP"
        const val ACTION_SWITCH = "com.airport.client.SWITCH"
        const val CHANNEL = "airport_vpn"
        const val NOTIFY_ID = 1001

        @Volatile
        var active = false

        @Volatile
        var currentName = ""

        @Volatile
        var currentDelay = -1

        @Volatile
        var currentSpeed = 0.0

        // 测速结束后让 monitor 把平滑值清零，避免几千 KB/s 的测速尾巴拖十几秒
        @Volatile
        var speedResetReq = false

        fun resetSpeedSmooth() { speedResetReq = true }

        @Volatile
        var downSpeed = 0.0

        @Volatile
        var upSpeed = 0.0

        @Volatile
        var totalDown = 0L

        @Volatile
        var totalUp = 0L

        @Volatile
        var connectedAt = 0L

        @Volatile
        var lastError = ""

        @Volatile
        var startingUp = false

        fun consumeError(): String {
            val e = lastError
            lastError = ""
            return e
        }
    }
}
