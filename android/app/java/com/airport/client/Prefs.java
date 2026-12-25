package com.airport.client;

import android.content.Context;
import android.content.SharedPreferences;

public class Prefs {
    static SharedPreferences sp(Context c) {
        return c.getSharedPreferences("airport", Context.MODE_PRIVATE);
    }

    public static boolean autoSwitch(Context c) {
        return sp(c).getBoolean("auto_switch", true);
    }

    public static void setAutoSwitch(Context c, boolean v) {
        sp(c).edit().putBoolean("auto_switch", v).apply();
    }

    public static int switchBelow(Context c) {
        return sp(c).getInt("switch_below", 120);
    }

    public static void setSwitchBelow(Context c, int v) {
        sp(c).edit().putInt("switch_below", v).apply();
    }

    public static String selectedNode(Context c) {
        return sp(c).getString("node", "");
    }

    public static void setSelectedNode(Context c, String name) {
        sp(c).edit().putString("node", name).apply();
    }

    public static String group(Context c) {
        return sp(c).getString("group", "PROXY");
    }

    public static void setGroup(Context c, String g) {
        sp(c).edit().putString("group", g).apply();
    }
}
