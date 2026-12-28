import io
W='seller/app/kt/com/airport/seller/Wire.kt'
S='seller/app/kt/com/airport/seller/SellerActivity.kt'

def patch(path,pairs):
    s=io.open(path,encoding='utf-8').read()
    for old,new in pairs:
        assert s.count(old)==1,(path,s.count(old),old[:70])
        s=s.replace(old,new,1)
    io.open(path,'w',encoding='utf-8').write(s)
    print('patched',path)

patch(W,[
('data class Msg(val id: String, val time: Long, val kind: String, val device: String, val text: String, val model: String)',
 '''data class Msg(
        val id: String, val time: Long, val kind: String, val device: String,
        val text: String, val model: String,
        /** 付款/开通回执里带的套餐名（年会员 / 终身会员），老客户端为空 */
        val plan: String = "",
        /** 该笔金额（元），老客户端为 0，由商家端按默认价兜底 */
        val amt: Double = 0.0
    )'''),
('''                        jo.optString("n", "")
                    )''',
 '''                        jo.optString("n", ""),
                        jo.optString("p", ""),
                        jo.optDouble("a", 0.0)
                    )'''),
('''                        body.optString("n", "")
                    )''',
 '''                        body.optString("n", ""),
                        body.optString("p", ""),
                        body.optDouble("a", 0.0)
                    )'''),
])

patch(S,[
('    private val PRICE = 9.9', '    /** 默认单价：客户报文没带金额时（老版本客户端）按年会员价兜底 */\n    private val PRICE = 19.9'),
('''    data class LItem(
        val id: String, val time: Long, val dev: String,
        val code: String, val amt: Double, val src: String
    )''',
 '''    data class LItem(
        val id: String, val time: Long, val dev: String,
        val code: String, val amt: Double, val src: String,
        /** 套餐档位：年会员 / 终身会员 / 空（手动补记） */
        val plan: String = ""
    )'''),
('''                ledger.add(LItem(o.optString("id"), o.optLong("t"), o.optString("d"),
                    o.optString("c"), o.optDouble("a", PRICE), o.optString("s", "auto")))''',
 '''                ledger.add(LItem(o.optString("id"), o.optLong("t"), o.optString("d"),
                    o.optString("c"), o.optDouble("a", PRICE), o.optString("s", "auto"),
                    o.optString("p", "")))'''),
('''            .put("c", x.code).put("a", x.amt).put("s", x.src))''',
 '''            .put("c", x.code).put("a", x.amt).put("s", x.src).put("p", x.plan))'''),
('''    private fun recordUse(dev: String, code: String, time: Long): Boolean {
        val key = dev.uppercase() + "|" + code.trim()
        if (ledger.any { it.dev.uppercase() + "|" + it.code.trim() == key }) return false
        ledger.add(0, LItem("L" + time, time, dev.uppercase(), code.trim(), PRICE, "auto"))''',
 '''    private fun recordUse(dev: String, code: String, time: Long, amt: Double = 0.0, plan: String = ""): Boolean {
        val key = dev.uppercase() + "|" + code.trim()
        if (ledger.any { it.dev.uppercase() + "|" + it.code.trim() == key }) return false
        ledger.add(0, LItem("L" + time, time, dev.uppercase(), code.trim(),
            if (amt > 0.0) amt else PRICE, "auto", plan))'''),
('''                    if (m.kind == Wire.KIND_USE) {
                        if (recordUse(m.device, m.text, m.time)) used++
                    }''',
 '''                    if (m.kind == Wire.KIND_USE) {
                        if (recordUse(m.device, m.text, m.time, m.amt, m.plan)) used += m.amt.toInt().coerceAtLeast(1)
                    }'''),
('''                if (used > 0) toast("已自动记账 ¥" + money(PRICE * used))''',
 '''                if (used > 0) toast("已自动记账 " + used + " 笔会员收入")'''),
('''            Wire.KIND_USE -> "会员已开通 · 自动记账 ¥9.9"''',
 '''            Wire.KIND_USE -> "会员已开通 · 自动记账 ¥" + money(if (m.amt > 0.0) m.amt else PRICE)'''),
('''                col.addView(tv(fmtFull(x.time) + " · " + if (x.src == "auto") "激活自动记账" else "手动补记", 12, SUB))''',
 '''                val tag = if (x.src == "auto") "激活自动记账" else "手动补记"
                val planTxt = if (x.plan.isEmpty()) "" else " · " + x.plan
                col.addView(tv(fmtFull(x.time) + " · " + tag + planTxt, 12, SUB))'''),
('''        val plans = listOf(
            Triple("月卡 · 30 天", 30, 9.9),
            Triple("季卡 · 90 天", 90, 25.9),
            Triple("年卡 · 365 天", 365, 69.9),
            Triple("永久会员", 0, 99.0)
        )''',
 '''        val plans = listOf(
            Triple("年会员 · 365 天", 365, 19.9),
            Triple("终身会员 · 永久", 0, 49.9)
        )'''),
('''        iosAlert("发送激活码", "$dev\\n\\n$code\\n\\n只发送这串纯码，客户粘贴进 App 会自动识别并激活。请确认已收到 9.9 元。",''',
 '''        iosAlert("发送激活码", "$dev\\n\\n$code\\n\\n只发送这串纯码，客户粘贴进 App 会自动识别并激活。请先确认已收到对应套餐的款（年会员 19.9 / 终身会员 49.9）。",'''),
('''            "9.9 元是终身会员，一次买断，后续版本免费升级。",''',
 '''            "会员两档：年会员 19.9 元（365 天）、终身会员 49.9 元（一次买断，后续版本免费升级）。",'''),
('''            Triple("会员价格", "¥9.9 / 终身", null),''',
 '''            Triple("会员价格", "年卡¥19.9 / 终身¥49.9", null),'''),
('''        val tip = tv("客户在 App 里激活成功的一刻，会自动回报一条 use 消息，本机收到即记一笔 9.9 元。旧版客户端不会回报，可用「手动记一笔」补录。",''',
 '''        val tip = tv("客户在 App 里激活成功的一刻，会自动回报一条 use 消息，本机按客户买的套餐（年会员 19.9 / 终身会员 49.9）自动记一笔。旧版客户端不会回报，可用「手动记一笔」补录。",'''),
('''        val foot = tv("AirPort 商家助手 · 9.9 元终身会员", 11, SUB)''',
 '''        val foot = tv("AirPort 商家助手 · 年会员 19.9 / 终身会员 49.9", 11, SUB)'''),
('''        chip("记一笔 ¥9.9", TXT, 0x11606070) {
            recordManual(dev, PRICE)
            toast("已记入账单 ¥9.9")''',
 '''        chip("记一笔 ¥19.9", TXT, 0x11606070) {
            recordManual(dev, PRICE)
            toast("已记入账单 ¥" + money(PRICE))'''),
(''' * 记账：客户端激活成功会回报一条 use，收到即自动记 9.9，可按日/周/月/年查看。''',
 ''' * 记账：客户端激活成功会回报一条 use（带套餐与金额），收到即按实际金额记账，可按日/周/月/年查看。'''),
('''        val sub = tv("客户激活成功自动记 ¥9.9 · 共 ${ledger.size} 笔", 13, SUB)''',
 '''        val sub = tv("客户激活成功自动按套餐记账 · 共 ${ledger.size} 笔", 13, SUB)'''),
])
