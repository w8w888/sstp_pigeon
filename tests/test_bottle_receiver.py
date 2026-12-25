"""Offline tests: a pretend Bottle server on this computer. Nothing leaves it.

Run: python3 tests/test_bottle_receiver.py
"""
import contextlib
import datetime
import functools
import io
import os
import pathlib
import random
import re
import socket
import stat
import sys
import tempfile
import threading
import time
import unittest
from unittest import mock

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent / "src"))
import bottle_core as core
import bottle_receiver as b

LUID = "abc123.DEF" * 8
_real_connect = socket.socket.connect


def _local_only(self, addr):
    if addr[0] not in ("127.0.0.1", "::1"):
        raise AssertionError("test tried to reach " + str(addr))
    return _real_connect(self, addr)


socket.socket.connect = _local_only


def serve(handler):
    """Run handler(conn) for each connection; returns the port."""
    srv = socket.create_server(("127.0.0.1", 0))

    def loop():
        while True:
            try:
                c, _ = srv.accept()
            except OSError:
                return
            threading.Thread(target=run, args=(c,), daemon=True).start()

    def run(c):
        with c:
            handler(c)
    threading.Thread(target=loop, daemon=True).start()
    return srv.getsockname()[1]


def read_http(c):
    data = b""
    while b"\r\n\r\n" not in data:
        data += c.recv(4096)
    head, body = data.split(b"\r\n\r\n", 1)
    n = int([l for l in head.split(b"\r\n") if l.lower().startswith(b"content-length")][0].split(b":")[1])
    while len(body) < n:
        body += c.recv(4096)
    return head.decode(), body.decode("cp932")


class FakeBottle:
    def __init__(self, stream=b"", accept_entry=True, confirm=True, hold=0.3, chunk=None, beat=None):
        self.requests, self.slpp, self.live = [], [], None
        self.stream, self.accept_entry, self.confirm = stream, accept_entry, confirm
        self.hold, self.chunk = hold, chunk
        self.beat = beat                # seconds between blank lines, which the real server sends about once a minute
        self.joined = threading.Event()
        self.cgi = b.Cgi("127.0.0.1", serve(self.on_cgi))
        self.connect = functools.partial(b.connect_slpp, host="127.0.0.1", port=serve(self.on_slpp))

    def on_cgi(self, c):
        head, body = read_http(c)
        self.requests.append((head, body))
        p = b.parse_pairs(body.split("\r\n"))
        cmd, out = b.first(p, "Command"), "Result: OK\r\n"
        if cmd == "getNewId":
            out += "NewID: " + LUID + "\r\n"
        elif cmd == "getChannels":
            out += ("Count: 2\r\nCH1_name: 駅前繁華街\r\nCH1_info: にぎやか\r\nCH1_count: 7\r\n"
                    "CH2_name: 学園街\r\nCH2_count: 3\r\n")
        elif cmd == "setChannels":
            names = p.get("entry", []) if self.accept_entry else [v[0] for k, v in p.items() if k.startswith("ch")]
            if self.confirm and names:
                msg = "channelList\r\nNum: %d\r\n" % len(names) + "".join("Entry: %s (5)\r\n" % n for n in names)
                self.live.sendall((msg + "\r\n").encode("cp932"))
                self.joined.set()
        out = "Command: " + cmd + "\r\n" + out
        c.sendall(b"HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + out.encode("cp932"))

    def on_slpp(self, c):
        self.slpp.append(read_http(c))
        self.live = c
        c.sendall(b"HTTP/1.0 200 OK\r\nContent-Type: text/plain; charset=Shift_JIS\r\n\r\n")
        self.joined.wait(3)
        self.joined.clear()
        step = self.chunk or max(len(self.stream), 1)
        for i in range(0, len(self.stream), step):
            c.sendall(self.stream[i:i + step])
            time.sleep(0.0005)
        end = time.monotonic() + self.hold
        while self.beat and time.monotonic() < end:
            c.sendall(b"\r\n")
            time.sleep(self.beat)
        time.sleep(max(0, end - time.monotonic()))

    def commands(self):
        return [b.first(b.parse_pairs(body.split("\r\n")), "Command") for _, body in self.requests]


class ListSpeaker:
    def __init__(self):
        self.sent = []

    def add(self, r):
        self.sent.append(r.decode("utf-8"))


def sj(*blocks):
    return "".join("\r\n".join(x) + "\r\n\r\n" for x in blocks).encode("cp932")


def receive(fake, wanted=("学園街",), **kw):
    said, sp = [], ListSpeaker()
    r = b.Receiver(fake.cgi, LUID, sp, said.append, fake.connect, **kw)
    with contextlib.suppress(b.Disconnected):
        r.session(lambda ch: list(wanted))
    return r, "\n".join(said), sp.sent


class Scripts(unittest.TestCase):
    def test_allowed(self):
        for s in (r"\t\u\s[10]\h\s[0]こんにちは\w9\n[half]\_sあ\_s\_q\c\n\e", r"\s[-1]\s5\\n \% 100% %username\e"):
            self.assertIsNone(b.prepare_script(s)[1], s)

    def test_forbidden(self):
        for tag in (r"\![open,browser,http://x]", r"\![raise,OnX]", r"\q[a,b]", r"\q0[a][b]", r"\_a[x]\_a", r"\j[http://x]",
                    r"\b[1]", r"\i[1]", r"\_v[a.wav]", r"\8[a]", r"\f[size,99]", r"\_w[9999]", r"\-", r"\+", r"\*", r"\x",
                    r"\0", r"\1", r"\p[2]", r"\m[1,2,3]", r"\n[100]", r"\s[abc]", r"\__c", r"\_b[a.png,1,1]", r"\URL"):
            for s in (r"\h" + tag + r"\e", r"\\" + tag):
                self.assertIsNone(b.prepare_script(s)[0], s)

    def test_escaped_backslash_is_not_a_tag(self):
        self.assertEqual(b.prepare_script(r"\h\\![open,x]\e")[0], r"\h\\![open,x]\e")
        self.assertIsNone(b.prepare_script("\\hあ\\")[0])

    def test_control_characters_and_length(self):
        self.assertIsNone(b.prepare_script("\\hあ\x1b[2J\\e")[0])
        self.assertIsNone(b.prepare_script("あ" * (b.MAX_SCRIPT + 1))[0])

    def test_unknown_percent_is_plain_text(self):
        self.assertEqual(b.prepare_script(r"%property[system.year]\e")[0], r"\%property[system.year]\e")

    def test_end_tag_added(self):
        self.assertEqual(b.prepare_script(r"\hやあ")[0], r"\hやあ\e")
        self.assertEqual(b.prepare_script(r"\hC:\\e")[0], r"\hC:\\e\e")

    def test_links(self):
        s, why, links = b.prepare_script(r"\h見て\URL[http://a.jp/%7Ex]\e")
        self.assertEqual((s, links), (r"\h見て\_q\n{http://a.jp/\%7Ex}\_q\e", ["http://a.jp/%7Ex"]))
        s, why, links = b.prepare_script(r"\URL[やめる][http://a.jp/][板][javascript:x][悪][http://b.jp/][瓶]\e")
        self.assertEqual(links, ["http://a.jp/", "http://b.jp/"])
        self.assertEqual(s, r"\_q\n{http://a.jp/}(板)\n{http://b.jp/}(瓶)\_q\e")

    def test_only_last_link_tag_counts(self):
        s, _, links = b.prepare_script(r"\URL[http://a.jp/]\URL[http://b.jp/]\e")
        self.assertEqual(links, ["http://b.jp/"])
        self.assertNotIn("a.jp", s)

    def test_label_cannot_smuggle_a_tag(self):
        s, _, _ = b.prepare_script(r"\URL[x][http://a.jp/][\\![open,x\]]\e")
        self.assertIn(r"(\\![open,x])", s)

    def test_readable(self):
        self.assertEqual(b.readable(r"\t\u\s[10]\h\s[0]やあ。\w9\n元気？\uおう\e"), "やあ。 / 元気？ / おう")
        self.assertNotIn("\x1b", b.readable("\\h\x1b]0;x\x07あ"))


def as_ghost_reads(script):
    """Every tag Utatane would run, reading a script the way it does: a bracket right after a tag belongs to it."""
    pos, tags = 0, []
    while pos < len(script):
        if script[pos] == "%":
            tags.append(script[pos:pos + 12])
        if script[pos] != "\\":
            pos += 1
            continue
        end = pos + 2 + (script[pos + 1:pos + 2] == "_")
        if script[pos + 1:pos + 2] in "sw" and script[end:end + 1] not in ("", "["):
            end += 1
        elif script[end:end + 1] == "[" and script[pos + 1] not in "\\%":
            close = script.find("]", end)
            end = len(script) if close < 0 else close + 1
        tags.append(script[pos:end])
        pos = end
    return tags


class Hostile(unittest.TestCase):
    ALLOWED = re.compile(r"\\(?:[\\%huetc]|n(?:\[half\])?|_[sq]|w[0-9]|s(?:[0-9]|\[-?[0-9]{1,9}\]))")

    def test_text_cant_turn_into_a_tag(self):
        # E2 96 95 5C is harmless in Shift_JIS, but in UTF-8 it ends with a backslash.
        script = (b"\xe2\x96\x95\x5c![open,browser,http://x.example]").decode("cp932")
        self.assertNotIn("\\", script)
        wire = b.sstp_request(b.prepare_script(script)[0], "Notice", "")
        self.assertIn("Script: " + script, wire.decode("utf-8"))
        self.assertNotIn(b"\\![", wire)

    def test_dropped_tags_dont_join_the_text_around_them(self):
        for script in (r"\n\URL[x][50\]", r"\_s\URL[http://a.b/][0\]", r"\n\URL[http://a.b/][50\]\URL[http://c.d/]"):
            ready = b.prepare_script(script)[0]
            self.assertTrue(all(self.ALLOWED.fullmatch(t) for t in as_ghost_reads(ready)), ready)

    def test_random_scripts_only_run_allowed_tags(self):
        rng = random.Random(9)
        parts = ["\\", "\\\\", "%", "[", "]", "\\]", "\\%", "\\h", "\\u", "\\n", "\\n[half]", "\\_s", "\\_q", "\\s[5]", "\\s[99]", "\\s5", "\\w9", "\\c", "\\t",
                 "\\URL[http://a.b/]", "\\URL[x]", "\\URL[c][http://a.b/][l]", "\\![open,x]", "!", "50", "half", "_", "s", "a", "あ", "表", "\\e", "%month", "property[x]"]
        passed = 0
        for _ in range(20000):
            script = "".join(rng.choice(parts) for _ in range(rng.randint(2, 7)))
            ready, _, _ = b.prepare_script(script)
            for out in (ready, ready and core.only_poses(ready, {0: {0}, 1: {10}})):
                if out:
                    passed += 1
                    for tag in as_ghost_reads(out):
                        self.assertTrue(self.ALLOWED.fullmatch(tag) or b._META.match(tag), (script, out, tag))
        self.assertGreater(passed, 5000)

    def test_slow_patterns(self):
        began = time.monotonic()
        for script in (" " * b.MAX_SCRIPT, "\\URL[" * (b.MAX_SCRIPT // 5), "/ " * (b.MAX_SCRIPT // 2), "\\URL[a]" * (b.MAX_SCRIPT // 7)):
            b.readable(script); b.prepare_script(script); core.shown_rows(script)
        b.head_count(" " * 200000 + "x"); b.head_count("(1" * 100000)
        self.assertLess(time.monotonic() - began, 3)

    def test_numbers(self):
        self.assertEqual([b.number(n) for n in ("12", "", "-1", "①", "９", "9" * 10)], [12, None, None, None, None, None])
        self.assertEqual([b.head_count(e) for e in ("学園街 (12) ", "a(b) (3)", "x (①)", "x")], [("学園街", 12), ("a(b)", 3), ("x (①)", None), ("x", None)])


class Ids(unittest.TestCase):
    def setUp(self):
        t = tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        self.store = b.IdStore(pathlib.Path(t.name) / "data")

    def test_saved_privately_and_reused(self):
        self.assertIsNone(self.store.load())
        fake = FakeBottle()
        self.assertEqual(self.store.create(fake.cgi.new_id), LUID)
        self.assertEqual(self.store.load(), LUID)
        self.assertEqual(stat.S_IMODE(os.stat(self.store.path).st_mode), 0o600)
        self.assertEqual(stat.S_IMODE(os.stat(self.store.folder).st_mode), 0o700)
        self.assertEqual(fake.commands(), ["getNewId"])
        self.assertEqual(os.listdir(self.store.folder), ["luid"])

    def test_damaged_id_stops(self):
        self.store.folder.mkdir()
        for bad in ("", "short", "x" * 50 + "\nLUID: y"):
            self.store.path.write_text(bad)
            with self.assertRaises(b.BottleError):
                self.store.load()

    def test_never_replaces_an_id(self):
        self.store.create(lambda: LUID)
        with self.assertRaises(OSError):
            self.store.create(lambda: "z" * 80)
        self.assertEqual(self.store.load(), LUID)

    def test_unwritable_folder_never_asks(self):
        self.store.folder.mkdir()
        asked = []
        with mock.patch("tempfile.mkstemp", side_effect=PermissionError):
            with self.assertRaises(PermissionError):
                self.store.create(lambda: asked.append(1))
        self.assertEqual(asked, [])

    def test_maintenance_window(self):
        at = lambda d, h: datetime.datetime(2027, 1, d, h, 30, tzinfo=b.JST)
        self.assertEqual([b.in_maintenance(at(*x)) for x in ((4, 4), (4, 3), (4, 5), (5, 4))], [True, False, False, False])
        self.assertTrue(b.in_maintenance(datetime.datetime(2027, 1, 3, 19, 30, tzinfo=datetime.timezone.utc)))


class Sessions(unittest.TestCase):
    MSG = ("broadcastMessage", "Script: \\t\\h\\s[0]表示ソ能。\\w9\\e", "MID: 1", "no colon here", "IfGhost: なる", "Channel: 学園街")

    def test_requests_follow_the_spec(self):
        fake = FakeBottle()
        fake.cgi.new_id()
        receive(fake)
        new, chans, join = [body.split("\r\n") for _, body in fake.requests]
        self.assertEqual(new, ["Command: getNewId", "Agent: " + b.AGENT, ""])
        self.assertIn("LUID: " + LUID, chans)
        self.assertEqual(join[-3:], ["Num: 1", "Entry: 学園街", ""])
        for head, _ in fake.requests:
            self.assertTrue(head.startswith("POST /bottle2.cgi HTTP/1.1"))
        head, body = fake.slpp[0]
        self.assertEqual((head.split("\r\n")[0], body), ("POST / HTTP/1.0", LUID + "\r\n"))

    def test_message_reaches_screen_and_ssp(self):
        r, said, sent = receive(FakeBottle(sj(self.MSG)))
        self.assertIn("Joined: 学園街", said)
        self.assertIn("[学園街] to なる: 表示ソ能。", said)
        self.assertEqual(sent, ["SEND SSTP/1.4\r\nSender: SSTP Bottle / 学園街 / なる\r\nOption: nobreak\r\nScript: \\t\\h\\s[0]表示ソ能。\\w9\\e\r\n"
                                "X-Bottle-IfGhost: なる\r\nCharset: UTF-8\r\n\r\n"])

    def test_one_byte_at_a_time_and_no_repeats(self):
        r, said, sent = receive(FakeBottle(b"\r\n\r\n" + sj(self.MSG, ("allUsers", "Num: 40"), self.MSG), chunk=1))
        self.assertEqual(len(sent), 1)

    def test_admin_notices(self):
        r, said, sent = receive(FakeBottle(sj(
            ("forcebroadcastMessage", "MID: 7", "DialogMessage: サーバを移転します"),
            ("forceBroadcastMessage", "MID: 8", "Script: \\hお知らせ\\e"),
            ("forceBroadcastMessage", "MID: 9"),
            ("forceBroadcastInformation", "Type: Vote", "MID: 1", "Num: 3"))))
        self.assertIn("サーバを移転します", said)
        self.assertEqual((said.count("NOTICE"), len(sent)), (2, 1))

    def test_closed_channel(self):
        r, said, _ = receive(FakeBottle(sj(("closeChannel", "Channel: 学園街")), hold=5))
        self.assertTrue(r.finished)
        self.assertIn("Channel closed by Bottle: 学園街", said)

    def test_bad_tag_shown_but_not_passed_on(self):
        r, said, sent = receive(FakeBottle(sj(("broadcastMessage", "MID: 1", "Channel: 学園街", r"Script: \hやあ\![open,x]\e"))))
        self.assertEqual(sent, [])
        self.assertIn("Not passed to the ghost", said)

    def test_older_join_format_tried_once(self):
        fake = FakeBottle(accept_entry=False, hold=1)
        r, said, _ = receive(fake, confirm_wait=0.2)
        self.assertEqual(fake.commands().count("setChannels"), 2)
        self.assertIn("Ch1: 学園街", fake.requests[-1][1])
        self.assertIn("Joined", said)
        fake = FakeBottle(confirm=False, hold=1)
        fake.joined.set()
        r, said, _ = receive(fake, confirm_wait=0.2)
        self.assertEqual(fake.commands().count("setChannels"), 2)
        self.assertIn("hasn't confirmed", said)

    def test_silence_counts_as_disconnected(self):
        with mock.patch.object(b, "IDLE_LIMIT", 0.3):
            fake = FakeBottle(hold=5)
            r = b.Receiver(fake.cgi, LUID, None, lambda s: None, fake.connect)
            t = time.monotonic()
            with self.assertRaisesRegex(b.Disconnected, "nothing received"):
                r.session(lambda ch: ["学園街"])
            self.assertLess(time.monotonic() - t, 3)

    def test_blank_lines_keep_a_quiet_connection_open(self):
        with mock.patch.object(b, "IDLE_LIMIT", 0.4):
            fake = FakeBottle(hold=1.5, beat=0.1)
            r = b.Receiver(fake.cgi, LUID, None, lambda s: None, fake.connect)
            with self.assertRaisesRegex(b.Disconnected, "server closed"):       # only when the server ends it
                r.session(lambda ch: ["学園街"])

    def test_reconnects_slowly_with_the_same_id_then_gives_up(self):
        fake, waits = FakeBottle(hold=0), []
        r = b.Receiver(fake.cgi, LUID, None, lambda s: None, fake.connect)
        with self.assertRaisesRegex(b.BottleError, "stopped trying"):
            r.run(lambda ch: ["学園街"], waits.append)
        self.assertEqual(len(waits), len(b.RETRY_WAITS))
        self.assertGreaterEqual(min(waits), 60)
        self.assertEqual({body for _, body in fake.slpp}, {LUID + "\r\n"})
        self.assertEqual((fake.commands().count("getNewId"), fake.commands().count("getChannels")), (0, 1))

    def test_rejected_id_does_not_retry(self):
        port = serve(lambda c: (read_http(c), c.sendall(b"HTTP/1.0 403 Forbidden\r\n\r\n")))
        r = b.Receiver(None, LUID, None, lambda s: None, functools.partial(b.connect_slpp, host="127.0.0.1", port=port))
        with self.assertRaisesRegex(b.BottleError, "403"):
            r.run(lambda ch: ["x"], lambda s: self.fail("retried"))

    def test_error_text_hides_the_id(self):
        body = ("Result: Err\r\nExtraMessage: ID " + LUID + " は無効です\r\n").encode("cp932")
        port = serve(lambda c: (read_http(c), c.sendall(b"HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + body)))
        with self.assertRaises(b.BottleError) as e:
            b.Cgi("127.0.0.1", port).channels(LUID)
        self.assertNotIn(LUID, str(e.exception))
        self.assertIn("無効", str(e.exception))


class Ssp(unittest.TestCase):
    def test_waits_while_ghost_is_busy(self):
        replies, got = [b"409 Conflict", b"409 Conflict", b"200 OK"], []

        def ssp(c):
            got.append(c.recv(4096))
            c.sendall(b"SSTP/1.4 " + replies.pop(0) + b"\r\n\r\n")
        said = []
        sp = b.Speaker(said.append, ("127.0.0.1", serve(ssp)), wait=0.01)
        sp.deliver(b"x")
        self.assertEqual((len(got), said), (3, []))

    def test_ssp_not_running(self):
        s = socket.create_server(("127.0.0.1", 0))
        addr = s.getsockname()
        s.close()
        said = []
        sp = b.Speaker(said.append, addr)
        sp.deliver(b"x")
        sp.deliver(b"x")
        self.assertEqual(len(said), 1)

    def test_stuck_ghost_said_once(self):
        port = serve(lambda c: (c.recv(4096), time.sleep(0.3)))
        said = []
        sp = b.Speaker(said.append, ("127.0.0.1", port))
        with mock.patch.object(b.send_sstp, "__defaults__", (b.SSP_ADDR, 0.1)):
            sp.deliver(b"x")
            sp.deliver(b"x")
        self.assertEqual(len(said), 1)
        self.assertIn("isn't responding", said[0])

    def test_no_ghost_on_screen_said_once(self):
        port = serve(lambda c: (c.recv(4096), c.sendall(b"SSTP/1.4 503 Service Unavailable\r\n\r\n")))
        said = []
        sp = b.Speaker(said.append, ("127.0.0.1", port))
        sp.deliver(b"x")
        sp.deliver(b"x")
        self.assertEqual(len(said), 1)
        self.assertIn("no ghost is on screen", said[0])


class WholeProgram(unittest.TestCase):
    def test_first_and_second_run(self):
        with tempfile.TemporaryDirectory() as t:
            fake = FakeBottle(sj(Sessions.MSG, ("closeChannel", "Channel: 学園街")))
            for answers in (["y", "9", "2"], ["2"]):
                out = io.StringIO()
                with mock.patch.object(b, "Cgi", lambda: fake.cgi), \
                     mock.patch.object(b, "IdStore", lambda: store), \
                     mock.patch.object(b, "Receiver", functools.partial(b.Receiver, connect=fake.connect)), \
                     mock.patch("builtins.input", side_effect=answers), \
                     mock.patch("sys.argv", ["x", "--no-ssp"]), contextlib.redirect_stdout(out):
                    store = _Store(t)
                    b.main()
                self.assertIn("表示ソ能。", out.getvalue())
                self.assertNotIn(LUID, out.getvalue())
            self.assertEqual(fake.commands().count("getNewId"), 1)

    def test_saying_no_contacts_nobody(self):
        with tempfile.TemporaryDirectory() as t, mock.patch.object(b, "IdStore", lambda: store), \
             mock.patch("builtins.input", return_value=""), mock.patch("sys.argv", ["x"]), \
             mock.patch.object(b, "in_maintenance", lambda: False), \
             mock.patch.object(b, "Cgi", side_effect=AssertionError), contextlib.redirect_stdout(io.StringIO()):
            store = _Store(t)
            b.main()

    def test_no_sending_code(self):
        src = pathlib.Path(b.__file__).read_text("utf-8")
        for word in ("sendBroadcast", "voteMessage", "fetchlog", "viewlog", "text-archive", "/dyn/"):
            self.assertNotIn(word, src)


_Store = b.IdStore

if __name__ == "__main__":
    unittest.main()
