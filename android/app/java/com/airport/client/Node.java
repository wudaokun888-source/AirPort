package com.airport.client;

public class Node {
    public String name = "";
    public String type = "";
    public String server = "";
    public int port = 0;
    public String block = "";      // 原始 YAML 条目（name 已改写）
    public String country = "";
    public int delay = -1;
    public int tcpMs = 0;
    public double speed = 0;
    public boolean alive = false;

    public String key() {
        return type + "|" + server + "|" + port;
    }
}
