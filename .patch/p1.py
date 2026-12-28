import io,sys
p='/home/user/airport_repo/android/app/kt/com/airport/client/MainActivity.kt'
s=io.open(p,encoding='utf-8').read()
def rep(old,new,cnt=1):
    global s
    assert s.count(old)==cnt, (s.count(old), old[:80])
    s=s.replace(old,new,1)

# 1) 左侧菜单里会员项文案：改成两档价格
rep('9.9 元买断后不限次数不限时长，保留全部历史节点。',
    '年会员 19.9 元（365 天）、终身会员 49.9 元，不限次数不限时长，保留全部历史节点。')

# 2) 概览页会员卡：价格与按钮文案
rep('            val price = tv("¥9.9", 24, ACCENT, true)',
    '            val price = tv("¥19.9 起", 22, ACCENT, true)')
rep('val mgo = button(if (pro) "查看会员权益" else "立即开通 · ¥9.9", ACCENT, Color.WHITE)',
    'val mgo = button(if (pro) "查看会员权益" else "选择套餐开通", ACCENT, Color.WHITE)')
rep('mt.addView(tv(if (pro) "会员已开通" else "升级终身会员", 18, TXT, true))',
    'mt.addView(tv(if (pro) "会员已开通" else "升级会员", 18, TXT, true))')
rep('"一次付费，永久使用 · 不用按月续费",',
    '"年会员 ¥19.9 · 终身会员 ¥49.9",')

# 3) 会员页：标题、价格、说明、权益、两个开通按钮
rep('box.addView(tv(if (pro) "终身会员 · 已开通" else "升级终身会员", 19, TXT, true))',
    'box.addView(tv(if (pro) "会员 · 已开通" else "升级会员", 19, TXT, true))')
rep('val priceTv = tv(if (pro) "永久有效，感谢支持" else "¥9.9 一次买断 · 不限次数", 14, if (pro) GREEN else ACCENT, true)',
    'val priceTv = tv(if (pro) Prefs.proPlan(this) + " · 有效期至 " + Pay.fmtDate(Prefs.proUntil(this)) else "年会员 ¥19.9 · 终身会员 ¥49.9", 14, if (pro) GREEN else ACCENT, true)')
rep('''            else "免费版每天 2 次、单次 30 分钟（今日剩余 " + (2 - Prefs.freeUsed(this)).coerceAtLeast(0) +
                    " 次），开通后不限次数、不限时长、永久可用",''',
    '''            else "免费版每天 2 次、单次 30 分钟（今日剩余 " + (2 - Prefs.freeUsed(this)).coerceAtLeast(0) +
                    " 次）。年会员 365 天，终身会员一次买断永久有效，两档都不限次数、不限时长",''')
rep('''                    "· 终身授权，一次付费不再续费，换机可迁移",''',
    '''                    "· 两档可选：年会员 365 天，终身会员一次买断永久有效\\n" +
                    "· 换机可用同一设备码找作者迁移授权",''')
rep('''            val buy = button("立即开通终身会员 · ¥9.9", ACCENT, Color.WHITE)
            buy.textSize = 17f
            buy.gravity = Gravity.CENTER
            buy.includeFontPadding = false
            buy.setPadding(dp(16f), 0, dp(16f), 0)
            val blp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(54f))
            blp.topMargin = dp(22f)
            buy.layoutParams = blp
            buy.setOnClickListener { openPay() }
            col.addView(buy)''',
    '''            val buyYear = button("开通年会员 · ¥19.9（365 天）", ACCENT, Color.WHITE)
            buyYear.textSize = 16f
            buyYear.gravity = Gravity.CENTER
            buyYear.includeFontPadding = false
            buyYear.setPadding(dp(16f), 0, dp(16f), 0)
            val byLp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(52f))
            byLp.topMargin = dp(20f)
            buyYear.layoutParams = byLp
            buyYear.setOnClickListener { openPay(true) }
            col.addView(buyYear)

            val buyLife = button("开通终身会员 · ¥49.9（永久）", CARD2, TXT)
            buyLife.textSize = 15f
            buyLife.gravity = Gravity.CENTER
            buyLife.includeFontPadding = false
            val blLp = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(50f))
            blLp.topMargin = dp(10f)
            buyLife.layoutParams = blLp
            buyLife.setOnClickListener { openPay(false) }
            col.addView(buyLife)''')

# 4) 支付页：按套餐参数化
rep('''    private fun openPay() {
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(4f), dp(16f), dp(20f))

        val amount = tv("¥9.9", 28, TXT, true)
        amount.gravity = Gravity.CENTER
        col.addView(amount)
        val tip = tv("终身会员 · 一次买断 · 永久有效", 12, SUB)''',
    '''    private fun openPay(annually: Boolean = true) {
        val planName = if (annually) "年会员" else "终身会员"
        val priceTxt = if (annually) "¥19.9" else "¥49.9"
        val priceNum = if (annually) "19.9" else "49.9"
        val planSub = if (annually) "365 天 · 到期自动降级为免费版" else "一次买断 · 永久有效"
        val col = LinearLayout(this)
        col.orientation = LinearLayout.VERTICAL
        col.setPadding(dp(16f), dp(4f), dp(16f), dp(20f))

        val amount = tv(priceTxt, 28, TXT, true)
        amount.gravity = Gravity.CENTER
        col.addView(amount)
        val tip = tv(planName + " · " + planSub, 12, SUB)''')
rep('val lab = tv("微信扫码支付 ¥9.9", 12, Color.parseColor("#1A1A1A"))',
    'val lab = tv("微信扫码支付 " + priceTxt, 12, Color.parseColor("#1A1A1A"))')
rep('val hint = tv("微信：+ → 扫一扫 → 右上角「相册」→ 选第 1 张 → 付 9.9", 11, SUB)',
    'val hint = tv("微信：+ → 扫一扫 → 右上角「相册」→ 选第 1 张 → 付 " + priceNum, 11, SUB)')
rep('val payMsg = "微信支付交易号：" + tx + " 我已付款（9.9 元），请发激活码"',
    'val payMsg = "微信支付交易号：" + tx + " 我已付款（" + priceNum + " 元 · " + planName + "），请发激活码"')
rep('val ok = Wire.sendToSeller(dev, Wire.KIND_PAY, payMsg, model)',
    'val ok = Wire.sendToSeller(dev, Wire.KIND_PAY, payMsg, model,\n                        "{\\"p\\":\\"" + planName + "\\",\\"a\\":" + priceNum + ",\\"os\\":\\"android\\"}")')

# 5) 激活回执带套餐与金额
rep('''                            val ok = Wire.sendToSeller(devCode, Wire.KIND_USE, prettyCode, m)''',
    '''                            val isLife = until >= Pay.LIFETIME
                            val usePlan = if (isLife) "终身会员" else "年会员"
                            val useAmt = if (isLife) "49.9" else "19.9"
                            val ok = Wire.sendToSeller(devCode, Wire.KIND_USE, prettyCode, m,
                                "{\\"p\\":\\"" + usePlan + "\\",\\"a\\":" + useAmt + "}")''')
io.open(p,'w',encoding='utf-8').write(s)
print('MainActivity patched')
