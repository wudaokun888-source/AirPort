package com.airport.client

/** 节点实体 */
class Node {
    var name: String = ""
    var type: String = ""
    var server: String = ""
    var port: Int = 0
    var block: String = ""
    var country: String = ""
    var delay: Int = -1
    var tcpMs: Int = 0
    var speed: Double = 0.0
    var alive: Boolean = false

    val key: String
        get() = "$type|$server|$port"
}
