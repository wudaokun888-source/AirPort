import io
def patch(path, pairs):
    s=io.open(path,encoding='utf-8').read()
    for old,new in pairs:
        assert s.count(old)==1, (path, s.count(old), old[:70])
        s=s.replace(old,new,1)
    io.open(path,'w',encoding='utf-8').write(s)
    print('patched', path)

patch('android/app/kt/com/airport/client/Prefs.kt', [(
'''    fun isPro(c: Context): Boolean = proUntil(c) > System.currentTimeMillis()''',
'''    fun isPro(c: Context): Boolean = proUntil(c) > System.currentTimeMillis()

    /** 当前会员档位：终身码显示终身会员，限时码显示年会员 */
    fun proPlan(c: Context): String = if (proUntil(c) >= Pay.LIFETIME) "终身会员" else "年会员"''')])

patch('android/app/kt/com/airport/client/Wire.kt', [
('''    fun sendToSeller(device: String, kind: String, text: String, model: String = ""): Boolean {''',
 '''    fun sendToSeller(device: String, kind: String, text: String, model: String = "", extra: String = ""): Boolean {'''),
('''            if (postOnce(device, kind, text, model, UP_HOST)) return true
            if (postOnce(device, kind, text, model, UP_FALLBACK)) return true''',
 '''            if (postOnce(device, kind, text, model, UP_HOST, extra)) return true
            if (postOnce(device, kind, text, model, UP_FALLBACK, extra)) return true'''),
('''    private fun postOnce(device: String, kind: String, text: String, model: String, host: String): Boolean = try {
        val body = JSONObject()
            .put("k", kind)
            .put("d", device)
            .put("m", text)
            .put("n", model)
            .put("t", System.currentTimeMillis())
            .toString()''',
 '''    private fun postOnce(device: String, kind: String, text: String, model: String, host: String,
                         extra: String = ""): Boolean = try {
        val jo = JSONObject()
            .put("k", kind)
            .put("d", device)
            .put("m", text)
            .put("n", model)
            .put("t", System.currentTimeMillis())
        // 附加字段：pay/use 带上套餐 p 与金额 a，商家端按此记账并显示档位
        if (extra.isNotEmpty()) try {
            val ex = JSONObject(extra)
            ex.keys().forEach { k -> jo.put(k, ex.get(k)) }
        } catch (ignored: Throwable) {
        }
        val body = jo.toString()'''),
])
