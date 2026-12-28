import io
def rd(p):
    return io.open(p, encoding='utf-8').read()
def wr(p, s):
    io.open(p, 'w', encoding='utf-8').write(s)
def rep(s, old, new, tag):
    assert s.count(old) == 1, (tag, s.count(old))
    return s.replace(old, new)

# ---------- Prefs: 已读时间 + 通知节流 ----------
p = 'android/app/kt/com/airport/client/Prefs.kt'
s = rd(p)
anchor = "    /** 免费版单次 30 分钟的计时起点（持久化，避免杀进程重连就重新计时） */\n    fun freeStart(c: Context) = sp(c).getLong(\"free_start\", 0L)"
add = '''    /** 客服消息已读到哪个时间点（毫秒），比它新的作者消息才算未读 */
    fun chatSeen(c: Context) = sp(c).getLong("chat_seen", 0L)
    fun setChatSeen(c: Context, v: Long) = sp(c).edit().putLong("chat_seen", v).apply()

    /** 上次弹「作者回复」通知的时间，同一分钟内只弹一次 */
    fun chatNotifyAt(c: Context) = sp(c).getLong("chat_notify_at", 0L)
    fun setChatNotifyAt(c: Context, v: Long) = sp(c).edit().putLong("chat_notify_at", v).apply()

'''
s = rep(s, anchor, add + anchor, 'prefs')
wr(p, s)

# ---------- TabIcon: 未读红点 ----------
p = 'android/app/kt/com/airport/client/TabIcon.kt'
s = rd(p)
old = '''    /** 选中态：线更粗一点，配合主色，视觉重量接近 iOS 的实心图标 */
    var emphasized = false
        set(v) {
            field = v
            invalidate()
        }
'''
new = old + '''
    /** 未读红点：作者在客服里回了新消息 */
    var badge = false
        set(v) {
            field = v
            invalidate()
        }
'''
s = rep(s, old, new, 'tabfield')
old2 = '''            else -> {
                // 齿轮：外圈 + 内圈 + 八根齿'''
assert s.count(old2) == 1
# 在 onDraw 结尾统一画红点：找到 when 块结束后的两个收尾括号
tail = '''        }
    }
}
'''
assert s.endswith(tail), s[-60:]
s = s[:-len(tail)] + '''        }

        if (badge) {
            p.style = Paint.Style.FILL
            p.color = 0xFFE5484D.toInt()
            canvas.drawCircle(w * 0.80f, h * 0.20f, 3.1f * d, p)
        }
    }
}
'''
wr(p, s)

# ---------- MainActivity ----------
p = 'android/app/kt/com/airport/client/MainActivity.kt'
s = rd(p)

# 1) 启动代理时给免费用户明确提示（时长 + 今日剩余次数）
old = '''        if (nodes.isEmpty()) {
            toast("还没有节点，先去「获取」拉取")
            switchPage(2)
            return
        }
        val prep = VpnService.prepare(this)'''
new = '''        if (nodes.isEmpty()) {
            toast("还没有节点，先去「获取」拉取")
            switchPage(2)
            return
        }
        if (!Prefs.isPro(this)) {
            val left = (2 - Prefs.freeUsed(this)).coerceAtLeast(0)
            toast("免费版单次 30 分钟 · 今日还可获取 $left 次")
        }
        val prep = VpnService.prepare(this)'''
s = rep(s, old, new, 'freehint')

# 2) 心跳里顺便算作者的新回复
old = '''                val evs = msgs.filter {
                    it.kind == Wire.KIND_REVOKE || it.kind == Wire.KIND_RESTORE || it.kind == Wire.KIND_GRANT
                }.sortedBy { it.time }'''
new = '''                // 作者在客服里回了新消息：tab 出红点 + 一条系统通知
                val seenChat = Prefs.chatSeen(this)
                val fresh = msgs.filter {
                    it.kind == Wire.KIND_CHAT && it.from != "me" && it.time > seenChat
                }
                if (fresh.isNotEmpty() && !chatOpen) ui.post { markUnread(fresh.last().text) }
                val evs = msgs.filter {
                    it.kind == Wire.KIND_REVOKE || it.kind == Wire.KIND_RESTORE || it.kind == Wire.KIND_GRANT
                }.sortedBy { it.time }'''
s = rep(s, old, new, 'heartbeat')

# 3) 未读处理方法 + 通知，挂在 checkRevoke 之后
old = '''    override fun onPause() {
        pollAlive = false'''
new = '''    /** 作者有新回复：设置 tab 上点红点，再发一条系统通知（同一分钟只发一次） */
    private fun markUnread(text: String) {
        tabIcons.getOrNull(3)?.badge = true
        val now = System.currentTimeMillis()
        if (now - Prefs.chatNotifyAt(this) < 60_000L) return
        Prefs.setChatNotifyAt(this, now)
        try {
            val nm = getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
            if (Build.VERSION.SDK_INT >= 26) {
                nm.createNotificationChannel(
                    NotificationChannel("chat", "作者回复", NotificationManager.IMPORTANCE_DEFAULT)
                )
            }
            val body = if (text.length > 48) text.substring(0, 48) + "…" else text
            val open = Intent(this, MainActivity::class.java).apply {
                flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
            }
            val pi = PendingIntent.getActivity(
                this, 911, open,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            val b = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, "chat")
            else @Suppress("DEPRECATION") Notification.Builder(this)
            b.setSmallIcon(android.R.drawable.stat_notify_chat)
                .setContentTitle("AirPort 客服回复了你")
                .setContentText(body)
                .setStyle(Notification.BigTextStyle().bigText(body))
                .setAutoCancel(true)
                .setContentIntent(pi)
            nm.notify(911, b.build())
        } catch (ignored: Throwable) {
        }
    }

    override fun onPause() {
        pollAlive = false'''
s = rep(s, old, new, 'markunread')

# 4) 打开客服即视为已读
old = '''    private fun openChat(prefill: String? = null) {
        loadChatHist()
        chatOpen = true'''
new = '''    private fun openChat(prefill: String? = null) {
        loadChatHist()
        chatOpen = true
        Prefs.setChatSeen(this, System.currentTimeMillis())
        tabIcons.getOrNull(3)?.badge = false
        try {
            (getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager).cancel(911)
        } catch (ignored: Throwable) {
        }'''
s = rep(s, old, new, 'seenonopen')
wr(p, s)
print('p4 ok')
