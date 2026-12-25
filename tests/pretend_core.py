"""The real core joined to a pretend Bottle and ghost, with its own temporary folder. For check_window.swift."""
import os, pathlib, sys, tempfile, threading, time
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent / "src"))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import test_bottle_core as t
import bottle_core as c

server, ghost = t.Server(), t.Ghost()
with tempfile.TemporaryDirectory() as d:
    if "NEW" not in os.environ.get("PRETEND", ""):
        (pathlib.Path(d) / "luid").write_text(t.LUID)
    app = c.App(d, sys.stdout, server.cgi, server.connect, ghost.addr)
    app.settings.update({"channels": [t.ST, t.SC], "watch": ["手紙"]})

    def chat():
        while not (app.link and app.link.confirmed):
            time.sleep(0.05)
        time.sleep(0.3)
        for i, (g, s) in enumerate([("なる", r"\t\u\s[10]\h\s[0]今日は冷えるね。\w9\nこたつから出られないよ。\w9\w9\uみかん、もう一個どう？\w9\w9\h\n\n\s[5]食べる！\e"),
                                    ("", r"\t\hこのサイトいいよ\URL[http://example.com/]\e"),
                                    ("うみ＆ハナミン", r"\t\u\s[10]\h\s[4]海で瓶を拾ったよ。\w9\w9\u\s[11]手紙が入ってる！\e"),
                                    ("", "\\t\\h<img src=x onerror=alert(1)><b>太字</b>\\e")]):
            server.push(["broadcastMessage", "MID: p%d" % i, "Channel: " + (t.SC if i == 1 else t.ST), "Script: " + s] + (["IfGhost: " + g] if g else []))
        server.push(["allUsers", "Num: 88"], ["forceBroadcastInformation", "Type: Vote", "MID: p0", "Num: 3"])
    threading.Thread(target=chat, daemon=True).start()
    app.run(sys.stdin)
    print("requests: " + " ".join(server.commands()), file=sys.stderr)
