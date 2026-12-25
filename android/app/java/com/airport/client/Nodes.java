package com.airport.client;

import android.content.Context;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStreamReader;
import java.util.ArrayList;
import java.util.List;

public class Nodes {

    static File file(Context ctx) {
        return new File(ctx.getFilesDir(), "nodes.json");
    }

    public static void save(Context ctx, List<Node> list) {
        try {
            JSONArray arr = new JSONArray();
            for (Node n : list) {
                JSONObject o = new JSONObject();
                o.put("name", n.name);
                o.put("type", n.type);
                o.put("server", n.server);
                o.put("port", n.port);
                o.put("country", n.country);
                o.put("delay", n.delay);
                o.put("speed", n.speed);
                o.put("block", n.block);
                arr.put(o);
            }
            FileOutputStream fo = new FileOutputStream(file(ctx));
            fo.write(arr.toString().getBytes("UTF-8"));
            fo.close();
        } catch (Exception ignored) {
        }
    }

    public static List<Node> load(Context ctx) {
        List<Node> out = new ArrayList<>();
        try {
            File f = file(ctx);
            if (!f.exists()) return out;
            FileInputStream in = new FileInputStream(f);
            BufferedReader br = new BufferedReader(new InputStreamReader(in, "UTF-8"));
            StringBuilder sb = new StringBuilder();
            String l;
            while ((l = br.readLine()) != null) sb.append(l);
            br.close();
            JSONArray arr = new JSONArray(sb.toString());
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.getJSONObject(i);
                Node n = new Node();
                n.name = o.optString("name");
                n.type = o.optString("type");
                n.server = o.optString("server");
                n.port = o.optInt("port");
                n.country = o.optString("country");
                n.delay = o.optInt("delay", -1);
                n.speed = o.optDouble("speed", 0);
                n.block = o.optString("block");
                n.alive = true;
                out.add(n);
            }
        } catch (Exception ignored) {
        }
        return out;
    }
}
