#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
AirPort 商家助手 · 云端推微信（GitHub Actions 定时任务版，跑一次就退出）
------------------------------------------------------------------
和 apx_watch.py 同一套协议（ntfy.sh 上行 topic + 本地解密），区别是：
不常驻，每次 workflow 起来只拉一次、推一次、把游标写回 .state 目录，
由 actions/cache 在两次运行之间保存这个游标，所以不会重复推、也不会漏推。
"""
import base64, hashlib, hmac, json, os, sys, time, urllib.parse, urllib.request

SKEY = os.environ.get("APX_SKEY", "")  # 仓库是公开的，密钥只从 Actions secret 注入
UP_SALT = "apx-up-2026"
UP_HOST = "https://ntfy.sh"
SHEET = "https://4mqm40jpsakgf.doubao.link/app/app_17mnkb6k9qu"

HERE = os.path.dirname(os.path.abspath(__file__))
STATE = os.path.join(HERE, "..", ".state", "apx_watch_state.json")
STATE = os.path.normpath(STATE)


def enc(s):
    return s.encode("utf-8")


def up_topic():
    return "apx" + hashlib.sha256(enc(UP_SALT + "|" + SKEY)).hexdigest()[:14]


def mask_key(dev):
    return hmac.new(enc(SKEY), enc("mask|" + dev.upper()), hashlib.sha256).digest()


def unseal(dev, b64):
    try:
        raw = base64.b64decode(b64)
    except Exception:
        return None
    key = mask_key(dev)
    out = bytes(b ^ key[i % len(key)] for i, b in enumerate(raw))
    try:
        return out.decode("utf-8")
    except Exception:
        return None


def http_get(url, timeout=20):
    req = urllib.request.Request(url, headers={"User-Agent": "AirPort-Watcher/2.0"})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return r.read().decode("utf-8", "replace")


def load_state():
    try:
        with open(STATE, "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        # 第一次跑（或者缓存被清）：只回溯 20 分钟，避免把陈年消息全推一遍
        return {"since": int(time.time()) - 1200, "seen": []}


def save_state(st):
    st["seen"] = st.get("seen", [])[-400:]
    os.makedirs(os.path.dirname(STATE), exist_ok=True)
    with open(STATE, "w", encoding="utf-8") as f:
        json.dump(st, f, ensure_ascii=False)


def parse_msg(raw):
    cut = raw.find("|")
    if cut <= 0:
        return None
    dev = raw[:cut].strip()
    body = raw[cut + 1:]
    if not dev or not body:
        return None
    txt = unseal(dev, body)
    if not txt:
        return None
    try:
        j = json.loads(txt)
    except Exception:
        return None
    if not isinstance(j, dict) or not j.get("d"):
        return None
    return j


def push_wx(token, title, body):
    e = urllib.parse.quote
    url = ("https://www.pushplus.plus/send?token=%s&title=%s&content=%s&template=txt"
           % (e(token), e(title), e(body)))
    try:
        print("[push]", http_get(url)[:160], flush=True)
    except Exception as ex:
        print("[push-fail]", ex, flush=True)


def main():
    global SKEY
    token = os.environ.get("PUSHPLUS_TOKEN", "").strip()
    if not SKEY or not token:
        print("[fatal] 缺 APX_SKEY 或 PUSHPLUS_TOKEN")
        sys.exit(1)

    st = load_state()
    print("poll start, since =", st.get("since"), "topic =", up_topic(), flush=True)
    since = st["since"] if st.get("since") else "all"
    url = "%s/%s/json?poll=1&since=%s" % (UP_HOST, up_topic(), since)

    batch = []
    try:
        text = http_get(url)
    except Exception as ex:
        print("[loop-err]", ex, flush=True)
        sys.exit(0)  # 网络抖动不算失败，下一轮再来

    for line in text.splitlines():
        line = line.strip()
        if not line:
            continue
        try:
            o = json.loads(line)
        except Exception:
            continue
        if o.get("event") != "message":
            continue
        msg = parse_msg(o.get("message", ""))
        if not msg:
            continue
        mid = o.get("id") or str(o.get("time"))
        if mid in st.setdefault("seen", []):
            continue
        st["seen"].append(mid)
        if int(o.get("time") or 0) > int(st.get("since") or 0):
            st["since"] = int(o["time"])
        batch.append(msg)

    if batch:
        pays = [m for m in batch if m.get("k") == "pay"]
        title = "💰 有客户付款了" if pays else "💬 客户来消息了"
        lines = []
        for m in batch[-3:]:
            tag = "【付款】" if m.get("k") == "pay" else "【消息】"
            lines.append("%s%s%s：%s" % (tag, m.get("d"), (" · " + m["n"]) if m.get("n") else "", m.get("m", "")))
        body = "\n".join(lines)
        print("[new]", body.replace("\n", " | "), flush=True)
        push_wx(token, title, body + "\n\n打开商家助手处理：" + SHEET)
    else:
        print("[idle] 没有新消息", flush=True)

    save_state(st)


if __name__ == "__main__":
    main()
