"""Offline tests for the app's working part, against a pretend Bottle and a pretend ghost.

Run: python3 tests/test_bottle_core.py      Nothing leaves this computer.
"""
import contextlib
import fcntl
import io
import json
import os
import pathlib
import re
import socket
import sqlite3
import stat
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent / "src"))
import bottle_receiver as b
import bottle_core as c
from test_bottle_receiver import LUID, FakeBottle, read_http, serve, sj     # also blocks outside connections

ST, SC, RO = "駅前繁華街", "学園街", "更新情報"


class Server(FakeBottle):
    """A pretend Bottle that also takes posts and votes, and can push messages at any time."""

    def __init__(self):
        super().__init__(hold=0)
        self.echo, self.answer, self.votes, self.gone = True, "ok", 3, threading.Event()
        self.slow = 0                                   # how long joining takes
        self.n, self.drops, self.beat = 0, 0, 1        # beat: seconds between blank lines; keep it longer than Link.TICK, as on the real server

    def on_slpp(self, conn):
        self.slpp.append(read_http(conn))
        self.gone = gone = threading.Event()
        self.live = conn
        conn.sendall(b"HTTP/1.0 200 OK\r\n\r\n")
        end = time.monotonic() + 30
        while time.monotonic() < end and not gone.wait(self.beat or 0.2):
            if self.beat:
                try:
                    conn.sendall(b"\r\n")
                except OSError:
                    return

    def push(self, *blocks):
        self.live.sendall(sj(*blocks))

    def on_cgi(self, conn):
        head, body = read_http(conn)
        self.requests.append((head, body))
        p = b.parse_pairs(body.split("\r\n"))
        cmd, out, code = b.first(p, "Command"), "Result: OK\r\n", 200
        if cmd == "getNewId":
            out += "NewID: " + LUID + "\r\n"
        elif cmd == "getChannels":
            if self.drops:
                self.drops -= 1
                code = 503
            out += "Count: 3\r\n" + "".join("CH%d_name: %s\r\nCH%d_count: %d\r\nCH%d_nopost: %d\r\n" % (
                i, n, i, i, i, n == RO) for i, n in enumerate((ST, SC, RO), 1))
        elif cmd == "setChannels":
            names = p.get("entry", [])
            if self.slow:
                self.push(["channelUsers", "Channel: " + ST, "Num: 7"])
                time.sleep(self.slow)
            self.push(["channelList", "Num: %d" % len(names)] + ["Entry: %s (5)" % n for n in names])
        elif cmd == "sendBroadcast":
            if self.answer == "refuse":
                out = "Result: Err\r\nExtraMessage: だめ " + LUID + "\r\n"
            else:
                self.n += 1
                if self.echo:
                    self.push(["broadcastMessage", "MID: own%d" % self.n, "Channel: " + b.first(p, "Channel"),
                               "Script: " + b.first(p, "Talk")] + (["IfGhost: " + b.first(p, "Ghost")] if p.get("ghost") else []))
                    time.sleep(0.1)
                if self.answer == "hang up":
                    return
                out += "Channel: %s\r\nNum: 42\r\n" % b.first(p, "Channel")
        elif cmd == "voteMessage":
            if self.answer == "refuse":
                out = "Result: Err\r\nExtraMessage: 投票済み\r\n"
            else:
                self.votes += 1
                out += "Votes: %d\r\n" % self.votes
        conn.sendall(b"HTTP/1.1 %d X\r\nConnection: close\r\n\r\n" % code + ("Command: " + cmd + "\r\n" + out).encode("cp932"))

    def sent(self, cmd="sendBroadcast"):
        return [body for _, body in self.requests if "Command: " + cmd + "\r\n" in body]


class Window(io.StringIO):
    def __init__(self):
        super().__init__()
        self.events, self.cond = [], threading.Condition()

    def write(self, line):
        with self.cond:
            self.events.append(json.loads(line))
            self.cond.notify_all()

    def wait(self, what, test=lambda e: True, since=0, limit=6):
        end = time.monotonic() + limit
        with self.cond:
            while True:
                for e in self.events[since:]:
                    if e["event"] == what and test(e):
                        return e
                if not self.cond.wait(max(0, end - time.monotonic())):
                    raise AssertionError("no %s; got %s" % (what, self.events[-6:]))


class Ghost:
    """A pretend Utatane."""
    def __init__(self, name="Sakura"):
        self.name, self.heard, self.shell = name, [], None
        self.addr = ("127.0.0.1", serve(self.on))

    def on(self, conn):
        t = conn.recv(8192)
        if b"Command: GetName" in t:
            conn.sendall(("SSTP/1.4 200 OK\r\nCharset: UTF-8\r\n\r\n%s,x\r\n\r\n" % self.name).encode())
        elif b"Command: GetProperty[currentghost.shelllist.current.path]" in t:
            conn.sendall(("SSTP/1.4 200 OK\r\nCharset: UTF-8\r\n\r\n%s\r\n\r\n" % self.shell).encode()
                         if self.shell else b"SSTP/1.4 404 Not Found\r\n\r\n")
        else:
            self.heard.append(t.decode("utf-8"))
            conn.sendall(b"SSTP/1.4 204 No Content\r\n\r\n")


class Base(unittest.TestCase):
    def setUp(self):
        t = tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        self.dir = pathlib.Path(t.name) / "data"
        self.server, self.ghost = Server(), Ghost()
        p = mock.patch.object(b, "RETRY_WAITS", [0.2] * 8)
        p.start(); self.addCleanup(p.stop)
        p = mock.patch.object(c.random, "uniform", lambda *a: 0)
        p.start(); self.addCleanup(p.stop)

    def app(self, has_id=True, **settings):
        if has_id:
            self.dir.mkdir(exist_ok=True)
            (self.dir / "luid").write_text(LUID)
        self.win = Window()
        a = c.App(self.dir, self.win, self.server.cgi, self.server.connect, self.ghost.addr)
        a.settings.update(settings)
        threading.Thread(target=a.stage.run, daemon=True).start()
        threading.Thread(target=a.work, daemon=True).start()
        self.addCleanup(self.shut, a)
        self.a = a
        return a

    def shut(self, a):
        if a.link:
            a.link.close()
            a.thread.join(3)
        self.server.gone.set()

    def online(self, *channels, **settings):
        a = self.app(channels=list(channels or (ST,)), **settings)
        a.command({"do": "hello"})
        self.win.wait("channels", lambda e: any(x["joined"] for x in e["list"]))
        return a

    def post(self, script=r"\t\hやあ\e", channel=ST, ghost="", **kw):
        n = len(self.win.events)
        self.a.command(dict({"do": "post", "channel": channel, "script": script, "ghost": ghost}, **kw))
        return self.win.wait("posted", since=n)

    def rows(self, view="all"):
        return self.a.log.page(view=view)[0]


class Scripts(unittest.TestCase):
    def ok(self, s):
        ready, problems, _ = c.check_script(s)
        self.assertEqual(problems, [], s)
        return ready

    def test_dialogue_becomes_a_normal_script(self):
        s = c.from_rows([{"who": 0, "face": 5, "text": "やあ\n元気？"}, {"who": 1, "face": 10, "text": "おう"},
                         {"who": 0, "face": 5, "text": "100%"}, {"who": 0, "text": " "}])
        self.assertEqual(s, r"\t\u\s[10]\h\s[0]\s[5]やあ\n元気？\w9\w9\uおう\w9\w9\h\n\n100\%\e")
        self.assertEqual(self.ok(s), s)

    def test_dialogue_round_trip(self):
        rows = [{"who": 0, "face": 0, "text": "[笑]\n[half]です\n100点 100%"}, {"who": 1, "face": 11, "text": r"C:\new \![open,x]"},
                {"who": 1, "face": 11, "text": "[a"}, {"who": 0, "face": 2, "text": "%username"}]
        s = self.ok(c.from_rows(rows))
        rows[1]["text"] += "\n\n" + rows.pop(2)["text"]      # one speaker twice in a row is one speech bubble
        self.assertEqual(c.to_rows(s), rows)
        self.assertIsNone(b.prepare_script(s)[1])

    def test_digits_after_a_line_break(self):
        self.assertEqual(c.to_rows(r"\hあ\n100\%\w95\e")[0]["text"], "あ\n100%5")

    def test_every_tag_bottle_forbids_is_blocked(self):
        for tag in (r"\![raise,OnX]", r"\q[a,b]", r"\_a[x]", r"\j[http://x]", r"\b[1]", r"\i[1]", r"\_v[a]", r"\8[a]", r"\f[size,9]",
                    r"\_w[99]", r"\-", r"\+", r"\*", r"\x", r"\0", r"\1", r"\p[2]", r"\n[100]", r"\s[abc]", r"\__c", r"\_b[a]", r"\URL"):
            self.assertTrue(c.check_script(r"\hあ" + tag + r"\e")[1], tag)

    def test_line_breaks_cannot_add_commands(self):
        self.assertNotRegex(self.ok("\\hあ\r\nLUID: x\r\nCommand: getNewId"), r"[\r\n]")

    def test_links(self):
        self.ok(r"\h見て\URL[http://a.jp/]\e")
        self.ok(r"\h見て\URL[やめる][http://a.jp/][板]\e")
        for bad in (r"\URL[https://a.jp/]", r"\URL[javascript:x]", r"\URL[x][http://a.jp/]", r"\URL[http://a/]\URL[http://b/]"):
            self.assertTrue(c.check_script(r"\hあ" + bad + r"\e")[1], bad)

    def test_percent_emoji_length_empty(self):
        self.assertEqual(self.ok(r"\t\h100%です%username\e"), r"\t\h100\%です%username\e")
        self.assertEqual(self.ok(self.ok(r"\h5%")), r"\h5\%\e")
        self.assertIn("😀", c.check_script("\\hあ😀")[1][0])
        self.assertTrue(c.check_script("\\h" + "あ" * 2500)[1])
        self.assertTrue(c.check_script("\\h" + "あ" * 500)[2])
        for s in ("", r"\t\h\s[0]\e", "  "):
            self.assertTrue(c.check_script(s)[1], s)

    def test_mac_wave_dash_survives(self):
        self.assertEqual(self.ok("\\h〜−").encode("cp932").decode("cp932"), "\\h～－\\e")

    def test_what_dialogue_cannot_hold(self):
        self.assertEqual(c.not_in_rows(r"\hあ\_sい\_s\URL[http://a/]%username\\c\%m\e"), [r"\_s", r"\URL", "%username"])
        self.assertEqual(c.not_in_rows(c.from_rows([{"who": 1, "text": r"%m \c"}])), [])


class Sending(Base):
    def test_format_and_log(self):
        self.online()
        e = self.post(r"\t\hやあ\e", ghost="なる")
        self.assertEqual((e["ok"], e["text"]), (True, "Sent to 42 people."))
        self.assertEqual(self.server.sent(), ["Command: sendBroadcast\r\nAgent: %s\r\nLUID: %s\r\nChannel: %s\r\nGhost: なる\r\nTalk: \\t\\hやあ\\e\r\n"
                                              % (self.server.cgi.agent, LUID, ST)])
        self.win.wait("change", lambda e: e["item"]["mid"] == "own1")
        r = self.rows("sent")
        self.assertEqual([(x["mid"], x["people"], x["note"], x["ghost"]) for x in r], [("own1", 42, "", "なる")])
        self.assertEqual([x for x in self.rows() if x["kind"] == "message"], [], "own message must not appear twice")

    def test_no_ghost_line_when_blank(self):
        self.online()
        self.post()
        self.assertNotIn("Ghost:", self.server.sent()[0])

    def test_dialogue_rows(self):
        self.online()
        n = len(self.win.events)
        self.a.command({"do": "post", "channel": ST, "rows": [{"who": 0, "face": 0, "text": "やあ"}]})
        self.assertTrue(self.win.wait("posted", since=n)["ok"])
        self.assertIn(r"Talk: \t\u\s[10]\h\s[0]やあ\e", self.server.sent()[0])

    def test_blocked_before_leaving(self):
        self.online(ST, RO)
        for kw in ({"script": r"\h\![open,x]\e"}, {"script": ""}, {"channel": SC}, {"channel": RO}, {"channel": "ない"},
                   {"channel": ST + "\r\nCommand: x"}, {"ghost": "😀"}):
            self.assertFalse(self.post(**kw)["ok"], kw)
        self.assertEqual(self.server.sent(), [])

    def test_ghost_name_cannot_add_lines(self):
        self.online()
        self.post(ghost="な\r\nTalk: x")
        self.assertIn("Ghost: なTalk: x\r\n", self.server.sent()[0])

    def test_not_connected(self):
        a = self.app(autoconnect=False)
        a.command({"do": "hello"})
        self.assertFalse(self.post()["ok"])
        self.assertEqual(self.server.requests, [])

    def test_same_message_twice(self):
        self.online()
        self.assertTrue(self.post()["ok"])
        self.assertFalse(self.post()["ok"])
        self.assertEqual(len(self.server.sent()), 1)

    def test_refused_then_allowed_again(self):
        self.online()
        self.server.answer = "refuse"
        e = self.post()
        self.assertFalse(e["ok"] or e["unsure"])
        self.assertIn("だめ", e["text"])
        self.assertIn("Not sent", self.rows("sent")[0]["note"])
        self.assertEqual(len(self.server.sent()), 1, "never resent by itself")
        self.server.answer = "ok"
        self.assertTrue(self.post()["ok"])

    def test_no_answer_is_reported_as_unsure(self):
        self.online()
        self.server.answer, self.server.echo = "hang up", False
        e = self.post()
        self.assertEqual((e["ok"], e["unsure"]), (False, True))
        self.assertIn("may or may not", self.rows("sent")[0]["note"])
        self.assertEqual(len(self.server.sent()), 1)
        self.assertFalse(self.post()["ok"], "the same message is held back")
        self.assertEqual(len(self.server.sent()), 1)
        self.server.push(["broadcastMessage", "MID: late", "Channel: " + ST, r"Script: \t\hやあ\e"])
        self.win.wait("change", lambda e: e["item"]["mid"] == "late" and not e["item"]["note"])

    def test_no_answer_but_it_came_back(self):
        self.online()
        self.server.answer = "hang up"
        self.assertTrue(self.post()["ok"])

    def test_server_unreachable_means_not_sent(self):
        self.online()
        s = socket.create_server(("127.0.0.1", 0)); port = s.getsockname()[1]; s.close()
        self.a.cgi.port = port
        e = self.post()
        self.assertFalse(e["ok"] or e["unsure"])

    def test_channel_closed_by_bottle(self):
        self.online()
        n = len(self.win.events)
        self.server.push(["closeChannel", "Channel: " + ST])
        self.win.wait("channels", lambda e: all(x["name"] != ST for x in e["list"]), since=n)
        self.assertFalse(self.post()["ok"])
        self.assertEqual(self.server.sent(), [])


class Receiving(Base):
    def msg(self, mid, text, *more):
        self.server.push(["broadcastMessage", "MID: " + mid, "Channel: " + ST, "Script: \\h" + text + "\\e", *more])
        return self.win.wait("entry", lambda e: e["item"]["mid"] == mid)

    def heard(self, n):
        end = time.monotonic() + 4
        while len(self.ghost.heard) < n and time.monotonic() < end:
            time.sleep(0.02)
        return self.ghost.heard

    def test_shown_logged_performed(self):
        self.online()
        e = self.msg("m1", "やあ", "IfGhost: なる")
        self.assertTrue(e["new"])
        self.assertEqual(e["item"]["rows"], [{"who": 0, "face": 0, "text": "やあ"}])
        self.assertIn(r"Script: \hやあ\e", self.heard(1)[0])

    def test_play_choices(self):
        self.online(play="own")
        self.msg("m1", "ひとつ", "IfGhost: なる"); self.msg("m2", "みっつ"); self.msg("m3", "ふたつ", "IfGhost: sakura")
        self.a.stage.q.join()
        self.assertEqual([re.search("ひとつ|ふたつ|みっつ", h).group() for h in self.heard(1)], ["ふたつ"])
        self.a.command({"do": "settings", "data": {"play": "none"}})
        self.msg("m4", "よっつ")
        self.a.stage.q.join()
        self.a.command({"do": "play", "id": self.a.log.by_mid("m1")["id"]})
        self.assertIn("ひとつ", self.heard(2)[1])

    def test_hostile_messages_dont_break_the_log_or_the_connection(self):
        self.online()
        e = self.msg("m1", "x" + "\\s[" + "9" * 5000 + "]y")
        self.assertLessEqual(max(r["face"] for r in e["item"]["rows"]), 99999)
        self.assertIn("Not passed to the ghost", e["item"]["note"])
        e = self.msg("m2", "\\ha\\ub" * 1000)
        self.assertEqual((len(e["item"]["rows"]), e["item"]["rows"][-1]["text"].count("\n")), (c.MAX_ROWS, 1900))
        self.assertLessEqual(len(self.msg("m3", "あ" * 60000, "IfGhost: " + "な" * 999)["item"]["script"]), b.MAX_SCRIPT + 1)
        self.server.push(["allUsers", "Num: ①"], ["channelUsers", "Channel: " + ST, "Num: ②"],
                         ["forceBroadcastInformation", "Type: Vote", "MID: m1", "Num: " + "9" * 30])
        self.msg("m3b", "ここまで読んだ")
        with mock.patch.object(self.a.link, "handle", side_effect=RuntimeError):
            self.server.push(["broadcastMessage", "MID: m4", "Channel: " + ST, "Script: z"])
            self.win.wait("entry", lambda e: "couldn't be read" in e["item"]["text"])
        self.msg("m5", "まだつながっている")
        self.assertEqual(self.a.now["status"], "on")
        self.assertEqual([r["mid"] for r in self.rows("all") if r["mid"]], ["m1", "m2", "m3", "m3b", "m5"])

    def shell(self, text="", *files):
        folder = self.dir.parent / "影 shell, 1"
        folder.mkdir(exist_ok=True)
        for f in files:
            (folder / f).parent.mkdir(exist_ok=True)
            (folder / f).touch()
        (folder / "surfaces.txt").write_bytes(text.encode("cp932"))
        return folder

    def test_poses_in_a_shell(self):
        folder = self.shell("""descript
{
version,1
}
surface0
{
collision0,1,2,3,4,頭
}
surface3,surface20-23,!21 {
element0,base,Parts\\a.png,0,0  // a comment
}
surface23
{
element1,overlay,gone.png,0,0
}
surface30
{
}
surface.append30,31
{
animation0.pattern0,overlay,100,50,97,104
}
surface40
{
collision0,1,2,3,4,x
}
surface50-4000000000
{
}
kero.surface.alias
{
14,[10]
15,[10,99]
smile,[3]
}""", "surface0.png", "surface0005.PNG", "surface10.png", "surface10.pna", "surfacex.png", "parts/a.png")
        self.assertEqual(c.poses_in(folder), {0: {0, 3, 5, 10, 20, 22, 30}, 1: {0, 3, 5, 10, 14, 20, 22, 30}})
        self.assertIsNone(c.poses_in(folder / "none"))
        self.assertIsNone(c.poses_in(self.dir.parent))

    def test_only_poses(self):
        poses = {0: {0, 5}, 1: {10}}
        for script, want in ((r"\h\s[0]a\s[15]b\s5\s4\u\s[10]c\s[5]d\h\s[5]\e", r"\h\s[0]ab\s5\u\s[10]cd\h\s[5]\e"),
                             (r"\s[-1]\s[05]\_s\\s[15]\\\s[15]", r"\s[-1]\s[05]\_s\\s[15]\\")):
            self.assertEqual(c.only_poses(script, poses), want)

    def test_missing_poses_never_reach_the_ghost(self):
        self.online()
        script = r"\h\s[5]あ\s[23]い\u\s[15]う\s[10]え\e"
        self.a.stage.add((script, "x", "なる", False))              # its poses can't be found out
        self.assertIn(r"Script: \h\s[5]あい\uう\s[10]え\e", self.heard(1)[0])
        self.a.stage.add((script, "x", "sakura", False))            # written for the ghost on screen
        self.assertIn("Script: " + script, self.heard(2)[1])
        self.ghost.shell = self.shell("", "surface10.png", "surface23.png")
        for asked in (False, True):                                 # now they can
            self.a.stage.add((script, "x", "sakura", asked))
        for request in self.heard(4)[2:]:
            self.assertIn(r"Script: \hあ\s[23]い\uう\s[10]え\e", request)

    def test_preview_never_reaches_bottle(self):
        self.online()
        self.a.command({"do": "try", "script": r"\t\hためし\e", "ghost": ""})
        self.assertIn(r"Script: \hためし\e", self.heard(1)[0])
        self.assertEqual(self.server.sent(), [])

    def test_watch_words(self):
        self.online(watch=["ぼとる", "Bottle"])
        self.assertEqual(self.msg("m0", "BOTTLE")["item"]["watch"], 1)
        self.assertEqual(self.msg("m1", "ﾎﾞﾄﾙとぼとる")["item"]["watch"], 1)
        self.assertEqual(self.msg("m2", "こんにちは")["item"]["watch"], 0)
        self.assertEqual([r["mid"] for r in self.rows("watch")], ["m0", "m1"])

    def test_forbidden_script_shown_not_performed(self):
        self.online()
        self.assertIn("Not passed", self.msg("m1", r"\![open,x]あ")["item"]["note"])
        self.a.stage.q.join()
        self.assertEqual(self.ghost.heard, [])

    def test_counts_and_votes(self):
        self.online()
        i = self.msg("m1", "やあ")["item"]["id"]
        self.server.push(["allUsers", "Num: 88"], ["channelUsers", "Channel: " + ST, "Num: 31"],
                         ["forceBroadcastInformation", "Type: Vote", "MID: m1", "Num: 2"],
                         ["forceBroadcastInformation", "Type: Agree", "MID: m1", "Num: 6"])
        self.assertEqual(self.win.wait("people")["total"], 88)
        self.win.wait("channels", lambda e: e["list"][0]["users"] == "31")
        self.win.wait("change", lambda e: (e["item"]["votes"], e["item"]["agrees"]) == (2, 6))
        self.a.command({"do": "vote", "id": i, "kind": "Vote"})
        self.win.wait("change", lambda e: (e["item"]["votes"], e["item"]["voted"]) == (4, 1))
        self.a.command({"do": "vote", "id": i, "kind": "Vote"})
        self.a.jobs.join()
        self.assertEqual(self.server.sent("voteMessage"), ["Command: voteMessage\r\nAgent: %s\r\nLUID: %s\r\nMID: m1\r\nVoteType: Vote\r\n"
                                                          % (self.server.cgi.agent, LUID)])
        self.server.answer = "refuse"
        self.a.command({"do": "vote", "id": i, "kind": "Agree"})
        self.assertIn("投票済み", self.win.wait("toast", lambda e: e["bad"])["text"])
        self.assertEqual(self.a.log.get(i)["agreed"], 0)

    def test_admin_notice(self):
        self.online()
        self.server.push(["forceBroadcastMessage", "MID: n1", "DialogMessage: 停止します"])
        e = self.win.wait("entry", lambda e: e["item"]["kind"] == "notice")
        self.assertEqual(e["item"]["text"], "停止します")


class Connection(Base):
    def test_reconnects_rejoins_and_skips_repeats(self):
        self.online(ST, SC)
        m = ["broadcastMessage", "MID: m1", "Channel: " + ST, r"Script: \hやあ\e"]
        self.server.push(m)
        self.win.wait("entry", lambda e: e["item"]["mid"] == "m1")
        self.server.drops = 1                   # and the first retry meets a server error
        n = len(self.win.events)
        self.server.gone.set()
        self.win.wait("state", lambda e: e["status"] == "waiting", since=n)
        self.win.wait("channels", lambda e: sum(x["joined"] for x in e["list"]) == 2, since=n)
        self.server.push(m, ["broadcastMessage", "MID: m2", "Channel: " + ST, r"Script: \hま\e"])
        self.win.wait("entry", lambda e: e["item"]["mid"] == "m2")
        self.assertEqual([r["mid"] for r in self.rows() if r["kind"] == "message"], ["m1", "m2"])

    def test_quiet_is_not_disconnected(self):
        with mock.patch.object(b, "IDLE_LIMIT", 0.7), mock.patch.object(c.Link, "TICK", 0.05):
            self.a = self.app(channels=[ST])
            self.server.beat = 0.2
            self.a.command({"do": "hello"})
            self.win.wait("state", lambda e: e["status"] == "on")
            time.sleep(2)
            self.assertEqual((self.a.now["status"], len(self.server.slpp)), ("on", 1))
            self.server.beat = None             # now it really is dead
            self.assertIn("nothing received", self.win.wait("state", lambda e: e["status"] == "waiting")["text"])

    def test_changing_channels(self):
        self.online(ST)
        for name, on in ((ST, False), (SC, True), ("ない", True), (SC, True)):
            self.a.command({"do": "join", "name": name, "on": on})
        self.win.wait("channels", lambda e: [x["joined"] for x in e["list"]] == [False, True, False])
        self.assertIn("Num: 1\r\nEntry: 学園街", self.server.sent("setChannels")[-1])
        self.assertEqual(c.Settings(self.dir).data["channels"], ["ない", SC])
        n = len(self.win.events)
        self.a.command({"do": "join", "name": SC, "on": False})
        self.win.wait("channels", lambda e: not any(x["joined"] or x["wanted"] for x in e["list"]), since=n)

    def test_quick_clicks_while_bottle_is_slow(self):
        self.online(ST)
        self.server.slow = 0.4
        n = len(self.win.events)
        for name in (SC, RO):                       # news about the first arrives after the second is clicked
            self.a.command({"do": "join", "name": name, "on": True})
            time.sleep(0.45)
        self.win.wait("channels", lambda e: all(x["joined"] for x in e["list"]), since=n)
        lists = [{x["name"]: x for x in e["list"]} for e in self.win.events[n:] if e["event"] == "channels"]
        for name in (ST, SC, RO):
            told = [e[name]["wanted"] for e in lists]
            self.assertEqual(told, sorted(told), "unticked itself: " + name)
        self.assertTrue(all(e[ST]["joined"] and e[ST]["open"] for e in lists), "looked as if we'd left")
        self.assertEqual(c.Settings(self.dir).data["channels"], [ST, SC, RO])

    def test_after_sleep(self):
        with mock.patch.object(c, "random", mock.Mock(uniform=lambda *a: 0)):
            self.online()
            n = len(self.win.events)
            self.a.command({"do": "woke"})
            self.assertIn("asleep", self.win.wait("state", lambda e: e["status"] == "waiting", since=n)["text"])
            self.a.command({"do": "woke"})      # a second wake while waiting tries at once, and stays on
            self.win.wait("channels", lambda e: any(x["joined"] for x in e["list"]), since=n)
            time.sleep(1)
            self.assertEqual(self.a.now["status"], "on")

    def test_disconnect_frees_the_id_and_reconnects(self):
        self.online()
        with open(self.dir / "lock", "w") as f:
            with self.assertRaises(OSError):
                fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)
            self.a.command({"do": "disconnect"})
            self.win.wait("state", lambda e: e["status"] == "off")
            fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)
        n = len(self.win.events)
        self.a.command({"do": "connect"})
        self.win.wait("state", lambda e: e["status"] == "on", since=n)

    def test_terminal_version_running(self):
        self.dir.mkdir()
        with open(self.dir / "lock", "w") as f:
            fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)
            self.app().command({"do": "hello"})
            self.assertIn("Another copy", self.win.wait("state", lambda e: e["status"] == "error")["text"])
        self.assertEqual(self.server.requests + self.server.slpp, [])

    def test_gives_up_then_tries_after_wake(self):
        with mock.patch.object(b, "RETRY_WAITS", [0.05]):
            self.server.drops = 2
            self.app(channels=[ST]).command({"do": "hello"})
            self.win.wait("state", lambda e: e["status"] == "error")
            self.a.thread.join(3)
            self.a.command({"do": "woke"})
            self.win.wait("state", lambda e: e["status"] == "on" and not e["text"], since=len(self.win.events) - 1)
            self.win.wait("channels", lambda e: any(x["joined"] for x in e["list"]))

    def test_new_id_only_when_asked(self):
        a = self.app(has_id=False)
        a.command({"do": "hello"})
        self.win.wait("state", lambda e: e["status"] == "needs_id")
        self.assertEqual(self.server.requests, [])
        with mock.patch.object(b, "in_maintenance", lambda: False):
            a.command({"do": "get_id"})
            a.command({"do": "get_id"})
        self.win.wait("state", lambda e: e["status"] == "on")
        self.assertEqual(self.server.commands().count("getNewId"), 1)

    def test_id_never_shown_or_logged(self):
        self.online()
        self.server.answer = "refuse"
        self.post()
        self.a.command({"do": "export", "path": str(self.dir / "out.tsv")})
        self.assertNotIn(LUID, json.dumps(self.win.events))
        for p in self.dir.iterdir():
            if p.name != "luid":
                self.assertNotIn(LUID.encode(), p.read_bytes(), p.name)


class Saved(Base):
    def test_id_is_only_shown_when_asked(self):
        a = self.app()
        a.command({"do": "hello"})
        a.command({"do": "search"})
        self.assertNotIn(LUID, json.dumps(self.win.events))
        a.command({"do": "show_id"})
        self.assertEqual(self.win.events[-1], {"event": "id", "id": LUID})
        self.assertEqual(json.dumps(self.win.events).count(LUID), 1)

    def test_moving_an_id_to_another_computer(self):
        a, file = self.app(), str(self.dir.parent / "My ID.hatoid")
        self.addCleanup(lambda: os.path.exists(file) and os.unlink(file))
        a.log.add("message", mid="m1", channel=ST, script=r"\hひみつ\e", text="ひみつ")
        a.command({"do": "export_id", "path": file})
        self.assertIn("was exported", self.win.wait("toast")["text"])
        text = open(file, "rb").read()
        self.assertEqual(text.decode("ascii"), b.ID_FILE % LUID)        # the ID and nothing else
        self.assertEqual(os.stat(file).st_mode & 0o777, 0o600)
        other, win = tempfile.TemporaryDirectory(), Window()
        self.addCleanup(other.cleanup)
        folder = pathlib.Path(other.name)
        new = c.App(folder, win, self.server.cgi, self.server.connect, self.ghost.addr)
        new.command({"do": "hello"})
        win.wait("state", lambda e: e["status"] == "needs_id")
        new.command({"do": "import_id", "path": file})
        win.wait("state", lambda e: e["status"] == "off")
        self.assertEqual(new.store.load(), LUID)
        self.assertEqual(new.log.page()[0], [])
        self.assertEqual(sorted(p.name for p in folder.iterdir() if p.name.startswith("luid")), ["luid"])
        self.assertEqual(self.server.requests + self.server.slpp, [])    # and it doesn't connect by itself
        self.assertNotIn(LUID, json.dumps(win.events + self.win.events))
        new.command({"do": "import_id", "path": file})
        self.assertIn("already has that ID", win.wait("toast", lambda e: "already" in e["text"])["text"])

    def test_importing_over_another_id_asks_first(self):
        self.online()
        new, file = "zyx987.CBA" * 8, str(self.dir / "their file")
        pathlib.Path(file).write_bytes(b"\xef\xbb\xbf" + (b.ID_FILE % new).replace("\n", "\r\n").encode())     # as Notepad might save it
        self.a.command({"do": "import_id", "path": file})
        self.assertEqual(self.win.events[-1], {"event": "replace_id", "path": file})
        self.assertEqual((self.a.store.load(), self.a.now["status"]), (LUID, "on"))
        n = len(self.server.slpp)
        self.a.command({"do": "import_id", "path": file, "replace": True})
        self.assertEqual((self.a.store.load(), self.a.now["status"]), (new, "off"))
        kept = [p for p in self.dir.iterdir() if p.name.startswith("luid-replaced-")]
        self.assertEqual([p.read_text().strip() for p in kept], [LUID])
        self.assertEqual(kept[0].stat().st_mode & 0o777, 0o600)
        self.assertIn(kept[0].name, self.win.events[-1]["text"])
        self.a.command({"do": "woke"})
        self.assertEqual(len(self.server.slpp), n)
        self.a.command({"do": "connect"})
        self.win.wait("state", lambda e: e["status"] == "on", since=len(self.win.events) - 1)
        self.assertEqual(self.server.slpp[-1][1], new + "\r\n")

    def test_files_that_are_not_an_id(self):
        a, file = self.app(has_id=False), self.dir / "x"
        for bad in ("", "hello", b.ID_FILE % "short", b.ID_FILE % (LUID + "\nID: " + LUID), b.ID_FILE % (LUID + " x"),
                    "ID: " + LUID, LUID + "\n" + LUID, "Hato ID\n", "x" * 9000, "\0" * 50):
            file.write_text(bad)
            a.command({"do": "import_id", "path": str(file)})
            self.assertIn("isn't a Hato ID file", self.win.events[-1]["text"], bad)
        a.command({"do": "import_id", "path": str(self.dir / "gone")})
        self.assertIn("couldn't be read", self.win.events[-1]["text"])
        self.assertIsNone(a.store.load())
        a.command({"do": "export_id", "path": str(file)})
        self.assertIn("no ID on this Mac", self.win.events[-1]["text"])
        file.write_text(LUID + "\n")                    # a plain copy of the file Hato keeps
        a.command({"do": "import_id", "path": str(file)})
        self.assertEqual(a.store.load(), LUID)
        a.command({"do": "export_id", "path": str(self.dir / "luid")})
        self.assertIn("somewhere else", self.win.events[-1]["text"])
        self.assertEqual(a.store.load(), LUID)

    def test_a_damaged_id_can_be_replaced(self):
        a, file = self.app(), self.dir / "x"
        a.store.path.write_text("dam")
        file.write_text(b.ID_FILE % LUID)
        a.command({"do": "import_id", "path": str(file)})
        self.assertEqual(self.win.events[-1]["event"], "replace_id")
        a.command({"do": "import_id", "path": str(file), "replace": True})
        self.assertEqual(a.store.load(), LUID)

    def test_import_while_another_copy_is_connected(self):
        a, file = self.app(has_id=False), self.dir / "x"
        file.write_text(b.ID_FILE % LUID)
        with open(self.dir / "lock", "w") as f:
            fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)
            a.command({"do": "import_id", "path": str(file)})
        self.assertIn("Another copy", self.win.events[-1]["text"])
        self.assertIsNone(a.store.load())

    def test_no_id_to_show(self):
        a = self.app(has_id=False)
        a.command({"do": "show_id"})
        self.assertEqual(self.win.events[-1], {"event": "id", "id": ""})
        self.assertFalse((self.dir / "luid").exists())

    def test_export_has_no_formulas(self):
        self.app()
        self.a.log.add("message", mid="m1", channel="x", ghost="@SUM(1)", script='=HYPERLINK("http://x.example")\\e', text="x")
        self.a.log.export(self.dir / "out.tsv")
        row = (self.dir / "out.tsv").read_text("utf-8").splitlines()[1].split("\t")
        self.assertEqual((row[3], row[7]), ("'@SUM(1)", "'=HYPERLINK(\"http://x.example\")\\e"))

    def test_search_pages_export_clear(self):
        a = self.app(autoconnect=False)
        for i in range(250):
            a.log.add("message", mid="m%d" % i, channel=ST, ghost="なる", script=r"\h%d\e" % i, text="no%d 100%%_" % i)
        a.log.add("event", text="Disconnected no5")
        page, more = a.log.page()
        self.assertEqual((len(page), more, page[-1]["kind"]), (100, True, "event"))
        older, more = a.log.page(before=page[0]["id"])
        self.assertEqual((len(older), more, older[-1]["id"]), (100, True, page[0]["id"] - 1))
        self.assertEqual([r["mid"] for r in a.log.page("no249 %_")[0]], ["m249"])
        self.assertEqual(a.log.page("%%%")[0], [])
        self.assertEqual(len(a.log.page("なる")[0]), 100)
        a.log.add("sent", script="a\tb", text="a\tb")
        out = self.dir / "x.tsv"
        self.assertEqual(a.log.export(out), 251)
        lines = out.read_text("utf-8").splitlines()
        self.assertEqual((len(lines), {l.count("\t") for l in lines}), (252, {8}))
        a.command({"do": "clear_log"})
        self.assertEqual(a.log.page()[0], [])

    def on_disk(self):
        with contextlib.closing(sqlite3.connect(str(self.dir / "log.sqlite3"))) as db:
            return [r[0] for r in db.execute("SELECT mid FROM log ORDER BY id")]

    def test_defaults(self):
        self.dir.mkdir()
        d = c.Settings(self.dir).data
        self.assertEqual((d["watch"], d["persist"], d["notify"]), ([], True, True))

    def test_persistent_logs_off(self):
        a = self.app()
        a.log.add("message", mid="old", text="old")
        a.command({"do": "settings", "data": {"persist": False}})
        a.log.add("message", mid="new", text="new")
        a.log.change(1, votes=9)
        self.assertEqual([r["mid"] for r in self.rows()], ["old", "new"])
        self.assertIsNone(a.log.add("message", mid="old"))          # repeats are still noticed
        self.assertEqual(self.on_disk(), ["old"])
        again = c.App(self.dir, self.win, self.server.cgi, self.server.connect, self.ghost.addr)     # the next start
        self.assertFalse(again.log.kept)
        self.assertEqual([(r["mid"], r["votes"]) for r in again.log.page()[0]], [("old", 0)])

    def test_persistent_logs_on_again_saves_the_session(self):
        a = self.app()
        a.log.add("message", mid="old", text="old")
        a.command({"do": "settings", "data": {"persist": False}})
        row = a.log.add("message", mid="new", text="new")
        a.command({"do": "settings", "data": {"persist": True}})
        a.log.change(row["id"], votes=2)
        a.log.add("message", mid="newer", text="newer")
        self.assertEqual(self.on_disk(), ["old", "new", "newer"])
        self.assertEqual([r["votes"] for r in c.Log(self.dir).page()[0]], [0, 2, 0])

    def test_never_persistent_writes_no_log(self):
        self.dir.mkdir()
        c.Settings(self.dir).update({"persist": False})
        a = self.app()
        a.log.add("message", mid="m", text="secret")
        a.command({"do": "clear_log"})
        self.assertFalse((self.dir / "log.sqlite3").exists())

    def test_deleting_the_log_while_off_empties_the_disk(self):
        a = self.app()
        a.log.add("message", mid="old", text="old")
        a.command({"do": "settings", "data": {"persist": False}})
        a.command({"do": "clear_log"})
        self.assertEqual((self.rows(), self.on_disk()), ([], []))

    def test_persistent_logs_that_cannot_be_saved(self):
        a = self.app()
        a.command({"do": "settings", "data": {"persist": False}})
        a.log.add("message", mid="m", text="m")
        with mock.patch.object(a.log, "_open", side_effect=OSError("disk full")):
            a.command({"do": "settings", "data": {"persist": True, "sound": False}})
        self.win.wait("toast", lambda e: "disk full" in e["text"])
        self.assertEqual((a.settings.data["persist"], a.settings.data["sound"], len(self.rows())), (False, False, 1))

    def test_private_files_and_damaged_settings(self):
        a = self.app(autoconnect=False)
        a.command({"do": "settings", "data": {"draft": {"mode": "rows"}, "play": "bogus", "nonsense": 1}})
        for n in ("log.sqlite3", "settings.json"):
            self.assertEqual(stat.S_IMODE(os.stat(self.dir / n).st_mode), 0o600, n)
        self.assertEqual((a.settings.data["play"], "nonsense" in a.settings.data), ("all", False))
        for bad in ("{", "[]", '{"play": [1], "channels": 5}'):
            (self.dir / "settings.json").write_text(bad)
            self.assertEqual(c.Settings(self.dir).data["play"], "all")

    def test_bad_commands_do_no_harm(self):
        a = self.app(autoconnect=False)
        a.run(["nonsense", "[]", "5", '{"do":"zzz"}', '{"do":"play","id":99}', '{"do":"post"}', '{"do":"check","script":"あ","seq":4}'])
        self.assertEqual(self.win.wait("checked")["seq"], 4)


if __name__ == "__main__":
    unittest.main()
