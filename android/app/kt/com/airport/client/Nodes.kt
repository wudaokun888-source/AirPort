package com.airport.client

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** 本地节点缓存 */
object Nodes {

    private fun file(ctx: Context): File = File(ctx.filesDir, "nodes.json")

    fun save(ctx: Context, list: List<Node>) {
        try {
            val arr = JSONArray()
            for (n in list) {
                val o = JSONObject()
                o.put("name", n.name)
                o.put("type", n.type)
                o.put("server", n.server)
                o.put("port", n.port)
                o.put("country", n.country)
                o.put("delay", n.delay)
                o.put("speed", n.speed)
                o.put("block", n.block)
                o.put("site", n.site)
                arr.put(o)
            }
            file(ctx).writeText(arr.toString(), Charsets.UTF_8)
        } catch (ignored: Exception) {
        }
    }

    fun load(ctx: Context): MutableList<Node> {        val out = ArrayList<Node>()
        try {
            val f = file(ctx)
            if (!f.exists()) return out
            val arr = JSONArray(f.readText(Charsets.UTF_8))
            for (i in 0 until arr.length()) {
                val o = arr.getJSONObject(i)
                val n = Node()
                n.name = o.optString("name")
                n.type = o.optString("type")
                n.server = o.optString("server")
                n.port = o.optInt("port")
                n.country = o.optString("country")
                n.delay = o.optInt("delay", -1)
                n.speed = o.optDouble("speed", 0.0)
                n.block = o.optString("block")
                n.site = o.optInt("site", 0)
                n.alive = true
                out.add(n)
            }
        } catch (ignored: Exception) {
        }
        // 免费版只放出前 10 条（按存档顺序即速度序），会员不受限。硬顶放在读取这一层，
        // 这样首页、节点页、代理内核看到的是同一份列表，改界面也绕不过去。
        if (!Prefs.isPro(ctx) && out.size > 10) return ArrayList(out.subList(0, 10))
        return out
    }

    /**
     * 合并保存：新抓到的节点补充/更新历史记录，不会把之前的节点丢掉。
     * 同名（同 key）的用新数据覆盖，其余保留；总数上限 400，优先保留速度高的。
     */
    fun merge(ctx: Context, fresh: List<Node>): MutableList<Node> {
        val old = load(ctx)
        val map = LinkedHashMap<String, Node>()
        for (n in old) map[n.key] = n
        for (n in fresh) {
            val prev = map[n.key]
            if (prev != null) {
                // 名称沿用历史名，测速与延迟用最新值
                n.name = prev.name
                map[n.key] = n
            } else {
                map[n.key] = n
            }
        }
        var list = ArrayList(map.values)
        // 重名去重（不同服务器可能被标成同一个 tag）
        val seen = HashMap<String, Node>()
        val out = ArrayList<Node>()
        for (n in list) {
            val dup = seen[n.name]
            if (dup == null) {
                seen[n.name] = n
                out.add(n)
            } else if (n.speed > dup.speed) {
                out[out.indexOf(dup)] = n
                seen[n.name] = n
            }
        }
        if (out.size > 400) {
            out.sortByDescending { it.speed }
            list = ArrayList(out.subList(0, 400))
        } else {
            list = out
        }
        list.sortByDescending { it.speed }
        save(ctx, list)
        return list
    }
}
