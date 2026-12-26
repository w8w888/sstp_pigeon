#!/usr/bin/env python3
"""Bottle Receiver: a small, receive-only Terminal client for SSTP Bottle.

Follows http://bottle.mikage.to/doc/inside/slpp.html (SLPP 2.0).
It shows incoming messages and passes them to SSP on this computer.
It has no code for posting, voting or downloading logs. The Mac app builds on
this file and adds the first two in bottle_core.py.
Needs only Python 3.9 or later.
"""
import argparse
import datetime
import fcntl
import http.client
import os
import queue
import random
import re
import socket
import sys
import tempfile
import threading
import time
from collections import deque
from pathlib import Path

AGENT = "Bottle Receiver ver 0.1 (receive-only; macOS)"
BOTTLE_HOST = "bottle.mikage.to"
SLPP_PORT = 9871
CGI_PORT = 80
CGI_PATH = "/bottle2.cgi"
SSP_ADDR = ("127.0.0.1", 9801)
DATA_DIR = Path.home() / "Library" / "Application Support" / "Bottle Receiver"

ENC = "cp932"               # Windows Shift_JIS, as Bottle uses
IDLE_LIMIT = 3 * 60         # the server sends at least a blank line about once a minute
RETRY_WAITS = [60, 120, 240, 480, 900, 900, 900, 900]
STABLE_AFTER = 10 * 60      # a connection this long resets the retry count
MAX_COMMAND = 256 * 1024
MAX_SCRIPT = 20000
LUID_RE = re.compile(r"[A-Za-z0-9.]{20,200}")
JST = datetime.timezone(datetime.timedelta(hours=9))


class BottleError(Exception):
    """Something to tell the user; retrying won't help."""
    refused = False         # True when Bottle clearly said no, so nothing was done


class Disconnected(Exception):
    """The connection dropped; reconnecting may help."""
    never_sent = False      # True when the request can't have reached Bottle


class Quiet(Disconnected):
    """Nothing arrived within the socket's time limit."""


# ---------------------------------------------------------------- text safety

_UNSAFE = re.compile("[\x00-\x1f\x7f-\x9f\u061c\u200e\u200f\u2028-\u202e\u2066-\u2069]")


def clean(text):
    """Remove control characters, so a message can't affect the Terminal."""
    return _UNSAFE.sub("", text)


# ------------------------------------------------------------ protocol parsing

def parse_pairs(lines):
    """'Key: Value' lines -> {lowercase key: [values]}. Other lines are ignored."""
    out = {}
    for line in lines:
        m = re.match(r"^(.+?):\s+(.+)$", line)
        if m:
            out.setdefault(m.group(1).lower(), []).append(m.group(2))
    return out


def first(pairs, key, default=""):
    return pairs.get(key.lower(), [default])[0]


def number(text):
    """A plain count, or None. int() alone fails on some digits (such as a circled 1) and takes huge ones."""
    return int(text) if re.fullmatch(r"[0-9]{1,9}", text) else None


def head_count(entry):
    """'name (number of people)' -> (name, number or None)."""
    m = re.search(r"\(([0-9]{1,9})\)$", entry.rstrip())
    return (entry[:m.start()].rstrip(), int(m[1])) if m else (entry, None)


class BlockReader:
    """Splits the server's stream into blocks separated by blank lines."""

    def __init__(self, sock):
        self.sock = sock
        self.buf = b""
        self.lines = []
        self.size = 0
        self.heard = time.monotonic()   # when anything last arrived, even a blank line

    def next_block(self):
        while True:
            while b"\n" in self.buf:
                raw, self.buf = self.buf.split(b"\n", 1)
                raw = raw.rstrip(b"\r")
                if raw:
                    self.size += len(raw)
                    self.lines.append(raw.decode(ENC, "replace"))
                elif self.lines:
                    block, self.lines, self.size = self.lines, [], 0
                    return block
            if self.size + len(self.buf) > MAX_COMMAND:
                raise Disconnected("the server sent an oversized message")
            try:
                data = self.sock.recv(8192)
            except socket.timeout:
                raise Quiet("nothing received for 3 minutes")
            except OSError as e:
                raise Disconnected(str(e))
            if not data:
                raise Disconnected("the server closed the connection")
            self.heard = time.monotonic()
            self.buf += data


# ------------------------------------------------- script checks and conversion
# Mirrors tagpat.txt from SSTP Bottle Client 2.75: a tag is allowed only if listed.

_ARG = r"\[((?:\\.|[^\]\\]){0,2000})\]"      # the limits here keep a hostile message from being slow to read
_TAG = re.compile(
    r"\\(?:"
    r"(?P<esc>[\\%\]])"
    r"|(?P<url>URL(?:" + _ARG.replace("(", "(?:", 1) + r")+)"
    r"|s\[-?[0-9]{1,9}\]|s[0-9]"
    r"|n\[half\]|n(?!\[)"
    r"|w[0-9]"
    r"|_[sq](?!\[)"
    r"|[huetc](?!\[)"
    r")"
)
_META = re.compile(
    r"%(?:selfname2?|keroname|username|screenwidth|screenheight|month|day|hour|minute"
    r"|second|wronghour|songname|exh|by|bm|bd|et|ms|mz|ml|mc|mh|mt|me|mp|m\?|dms|c|0|1)"
)


def _as_text(s):
    """Text that a ghost should show literally, not run as a tag."""
    return s.replace("\\", "\\\\").replace("%", "\\%")


def _url_to_text(tag):
    """Show a \\URL tag's links as plain text, like the client's 'no choices' setting."""
    args = [re.sub(r"\\(.)", r"\1", a) for a in re.findall(_ARG, tag)]
    if len(args) == 1:
        pairs = [(args[0], "")]
    else:                                   # [cancel][url1][label1][url2][label2]...
        rest = args[1:]
        pairs = [(rest[i], rest[i + 1] if i + 1 < len(rest) else "")
                 for i in range(0, len(rest), 2)][:7]
    pairs = [(u, l) for u, l in pairs if re.match(r"https?://\S+$", u)]
    text = "".join("\\n{%s}" % _as_text(u) + ("(%s)" % _as_text(l) if l else "")
                   for u, l in pairs)
    return ("\\_q" + text + "\\_q" if text else ""), [u for u, _ in pairs]


def apart(script, end):
    """What to leave where a tag was dropped: a tiny pause if a bracket follows, or it would join the tag before."""
    return "\\w1" if script[end:end + 1] == "[" else ""


def prepare_script(script):
    """Check a script and convert it for SSP.

    Returns (script or None, reason it was refused or None, links).
    """
    if len(script) > MAX_SCRIPT:
        return None, "it is too long", []
    if _UNSAFE.search(script):
        return None, "it contains control characters", []
    out, links, url_at, pos = [], [], None, 0
    while pos < len(script):
        ch = script[pos]
        if ch == "\\":
            m = _TAG.match(script, pos)
            if not m:
                return None, "it uses a tag Bottle doesn't allow: " + script[pos:pos + 12], []
            if m.group("url"):
                text, links = _url_to_text(m.group("url"))
                if url_at is not None:
                    out[url_at] = ""        # only the last \URL counts
                url_at = len(out)
                out += [text, apart(script, m.end())]
            elif m.group("esc") == "]":
                out.append("]")
            else:
                out.append(m.group(0))
            pos = m.end()
        elif ch == "%":
            m = _META.match(script, pos)
            out.append(m.group(0) if m else "\\%")
            pos = m.end() if m else pos + 1
        else:
            out.append(ch)
            pos += 1
    result = "".join(out)
    if not re.search(r"(?<!\\)(?:\\\\)*\\e", result):
        result += "\\e"
    return result, None, links


def readable(script):
    """A script as plain text for the Terminal."""
    t = re.sub(r"\\URL(?:" + _ARG.replace("(", "(?:", 1) + r")+", "", script)
    t = re.sub(r"\\n(?:\[half\])?|\\[hu]", " / ", t)
    t = re.sub(r"\\(?:s\[-?\d+\]|s\d|w\d|_[sq]|[etc])", "", t)
    t = re.sub(r"\\(.)", r"\1", t)
    return " / ".join(p.strip() for p in clean(t).split("/") if p.strip())


# ------------------------------------------------------------- passing on to SSP

def sstp_request(script, channel, ghost):
    # UTF-8, because Utatane tries that first whatever Charset says. Some Shift_JIS text is also valid
    # UTF-8 with a backslash in a new place, so a tag that was never checked could appear.
    sender = "SSTP Bottle / " + clean(channel) + (" / " + clean(ghost) if ghost else "")
    # nobreak: let the ghost finish the previous message first.
    lines = ["SEND SSTP/1.4", "Sender: " + sender, "Option: nobreak", "Script: " + script]
    if ghost:
        lines.append("X-Bottle-IfGhost: " + clean(ghost))
    lines += ["Charset: UTF-8", "", ""]
    return "\r\n".join(lines).encode("utf-8", "replace")


def send_sstp(request, addr=SSP_ADDR, timeout=30):
    """Send to SSP and return its status code."""
    with socket.create_connection(addr, 5) as s:
        s.settimeout(timeout)
        s.sendall(request)
        reply = s.recv(4096).decode(ENC, "replace")
    m = re.match(r"SSTP/\d\.\d (\d{3})", reply)
    return int(m.group(1)) if m else 0


class Speaker(threading.Thread):
    """Passes messages to SSP in order, trying again while the ghost is busy."""

    def __init__(self, say, addr=SSP_ADDR, wait=5, tries=60):
        super().__init__(daemon=True)
        self.say, self.addr, self.wait, self.tries = say, addr, wait, tries
        self.q = queue.Queue(maxsize=100)
        self.down = False

    def add(self, request):
        try:
            self.q.put_nowait(request)
        except queue.Full:
            self.say("(The ghost is too far behind; this message is only shown here.)")

    def run(self):
        while True:
            request = self.q.get()
            try:
                self.deliver(request)
            except Exception as e:          # one bad message mustn't stop the rest
                self.say("(Couldn't pass a message to the ghost: %s)" % type(e).__name__)
            finally:
                self.q.task_done()

    def deliver(self, request):
        for _ in range(self.tries):
            try:
                code = send_sstp(request, self.addr)
            except socket.timeout:          # it's open, but stuck
                if not self.down:
                    self.say("(The ghost isn't responding. If its program is showing an error box, close it. "
                             "Messages will only be shown here until then.)")
                self.down = True
                return
            except OSError:
                code = None
            if code in (None, 503):         # 503: the program is open, but no ghost is
                if not self.down:
                    self.say("(%s Messages will only be shown here until one is.)" % (
                        "The ghost program is open, but no ghost is on screen." if code
                        else "No ghost program is running."))
                self.down = True
                return
            self.down = False
            if code != 409:                 # 409 Conflict: the ghost is still talking
                if not 200 <= code < 300:
                    self.say("(The ghost program didn't accept a message: code %s.)" % code)
                return
            time.sleep(self.wait)
        self.say("(The ghost stayed busy, so one message was only shown here.)")


# -------------------------------------------------------------- the anonymous ID

def in_maintenance(now=None):
    """Around 4-5 a.m. Japan time on the 4th, the server doesn't give out IDs."""
    now = (now or datetime.datetime.now(JST)).astimezone(JST)
    return now.day == 4 and now.hour == 4


class IdStore:
    """Keeps the private ID in a file only this user can read."""

    def __init__(self, folder=DATA_DIR):
        self.folder = Path(folder)
        self.path = self.folder / "luid"

    def load(self):
        try:
            luid = self.path.read_text("ascii").strip()
        except FileNotFoundError:
            return None
        except (OSError, UnicodeError):
            raise BottleError("Your saved ID couldn't be read. Hato hasn't changed it "
                              "or asked for a new one. File: %s" % self.path)
        if not LUID_RE.fullmatch(luid):
            raise BottleError("Your saved ID looks damaged. Hato hasn't changed it "
                              "or asked for a new one. File: %s" % self.path)
        os.chmod(self.path, 0o600)
        return luid

    def create(self, fetch):
        """Check the file can be written before asking, so an ID is never wasted."""
        self.folder.mkdir(parents=True, exist_ok=True)
        os.chmod(self.folder, 0o700)
        fd, tmp = tempfile.mkstemp(dir=self.folder)     # created with mode 600
        try:
            with os.fdopen(fd, "w", encoding="ascii") as f:
                luid = fetch()
                f.write(luid + "\n")
                f.flush()
                os.fsync(f.fileno())
            os.link(tmp, self.path)                     # never replaces an existing ID
        finally:
            os.unlink(tmp)
        return luid

    def replace(self, luid):
        """Puts in an ID you already had. The one that was here is kept beside it; returns that file's name."""
        self.folder.mkdir(parents=True, exist_ok=True)
        os.chmod(self.folder, 0o700)
        kept = None
        fd, tmp = tempfile.mkstemp(dir=self.folder)
        try:
            with os.fdopen(fd, "w", encoding="ascii") as f:
                f.write(luid + "\n")
                f.flush()
                os.fsync(f.fileno())
            if self.path.exists():
                stamp, n = time.strftime("luid-replaced-%Y%m%d-%H%M%S"), 1
                kept = self.folder / stamp
                while kept.exists():
                    n += 1
                    kept = self.folder / ("%s-%d" % (stamp, n))
                os.link(self.path, kept)
            os.replace(tmp, self.path)
        except BaseException:
            os.unlink(tmp)
            raise
        return kept and kept.name


# An ID file moves your ID to another computer. It holds the ID and nothing else: no log, because messages belong to
# the people who wrote them. The Windows version (windows/src/Bottle.cs) reads and writes the same thing.
ID_FILE = """Hato ID, version 1

This is a private ID for SSTP Bottle. It works like a password, so don't share it.
To use it, choose Import ID in Hato's File menu.

ID: %s
"""


def write_id_file(path, luid):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="ascii") as f:
        os.chmod(path, 0o600)                           # also when it replaces an older file
        f.write(ID_FILE % luid)


def read_id_file(path):
    """The ID in a file made by Export ID, or in a plain copy of the file Hato keeps it in."""
    try:
        with open(path, "rb") as f:
            raw = f.read(5000)
    except OSError as e:
        raise BottleError("That file couldn't be read (%s)." % e.strerror)
    text = raw.decode("utf-8-sig", "replace").strip()
    found = [text]
    if text.startswith("Hato ID"):
        found = [line.strip()[3:].strip() for line in text.split("\n") if line.strip().startswith("ID:")]
    if len(found) != 1 or not LUID_RE.fullmatch(found[0]):
        raise BottleError("That isn't a Hato ID file, or it's damaged. Nothing was changed.")
    return found[0]


# -------------------------------------------------------------- talking to Bottle

class Cgi:
    """The three commands a receiver needs: getNewId, getChannels, setChannels."""

    def __init__(self, host=BOTTLE_HOST, port=CGI_PORT, agent=AGENT):
        self.host, self.port, self.agent = host, port, agent

    def call(self, command, luid=None, extra=()):
        lines = ["Command: " + command, "Agent: " + self.agent]
        if luid:
            lines.append("LUID: " + luid)
        lines += ["%s: %s" % kv for kv in extra]
        body = ("\r\n".join(lines) + "\r\n").encode(ENC)
        conn = http.client.HTTPConnection(self.host, self.port, timeout=30)
        try:
            conn.connect()
        except OSError as e:
            conn.close()
            problem = Disconnected("no answer from Bottle (%s)" % (e or type(e).__name__))
            problem.never_sent = True
            raise problem
        try:
            # The body is 'Key: Value' lines, not form data. The type is what
            # the official client's HTTP library sends by default.
            conn.request("POST", CGI_PATH, body, {
                "User-Agent": self.agent, "Content-Type": "application/x-www-form-urlencoded"})
            r = conn.getresponse()
            status, data = r.status, r.read(1024 * 1024)
        except (OSError, http.client.HTTPException) as e:
            raise Disconnected("no answer from Bottle (%s)" % (e or type(e).__name__))
        finally:
            conn.close()
        if status != 200:
            kind = Disconnected if status >= 500 else BottleError       # a server error may pass
            raise kind("Bottle answered with HTTP code %d" % status)
        pairs = parse_pairs(data.decode(ENC, "replace").splitlines())
        if first(pairs, "Result").strip().upper() != "OK":
            why = clean(first(pairs, "ExtraMessage")) or "no reason given"
            if luid:
                why = why.replace(luid, "(your ID)")
            problem = BottleError("Bottle refused the request: " + why)
            problem.refused = first(pairs, "Result").strip().upper() == "ERR"
            raise problem
        return pairs

    def new_id(self):
        luid = first(self.call("getNewId"), "NewID").strip()
        if not LUID_RE.fullmatch(luid):
            raise BottleError("Bottle's reply didn't contain a usable ID.")
        return luid

    def channels(self, luid):
        p = self.call("getChannels", luid)
        count = min(number(first(p, "Count").strip()) or 0, 200)
        return [{"name": first(p, "CH%d_name" % i), "info": clean(first(p, "CH%d_info" % i)),
                 "users": clean(first(p, "CH%d_count" % i, "?")),
                 "ghost": clean(first(p, "CH%d_ghost" % i)),
                 "warnpost": first(p, "CH%d_warnpost" % i).strip() == "1",
                 "nopost": first(p, "CH%d_nopost" % i).strip() == "1"}
                for i in range(1, count + 1) if first(p, "CH%d_name" % i)]

    def join(self, luid, names, numbered=False):
        """Join exactly these channels. The spec uses 'Entry'; client 2.75 uses 'Ch1', 'Ch2'."""
        extra = [("Num", len(names))]
        extra += [("Ch%d" % i if numbered else "Entry", n) for i, n in enumerate(names, 1)]
        self.call("setChannels", luid, extra)


def connect_slpp(luid, host=BOTTLE_HOST, port=SLPP_PORT):
    try:
        s = socket.create_connection((host, port), 30)
    except OSError as e:
        raise Disconnected("couldn't connect to Bottle (%s)" % e)
    try:
        s.settimeout(IDLE_LIMIT)
        s.setsockopt(socket.SOL_SOCKET, socket.SO_KEEPALIVE, 1)
        body = (luid + "\r\n").encode("ascii")
        s.sendall(b"POST / HTTP/1.0\r\nContent-Length: %d\r\nConnection: close\r\n\r\n" % len(body) + body)
        reader = BlockReader(s)
        head = reader.next_block()
        if not re.match(r"HTTP/1\.[01] 200\b", head[0]):
            raise BottleError("Bottle didn't accept the connection: " + clean(head[0])[:100])
        return s, reader
    except OSError as e:
        s.close()
        raise Disconnected(str(e))
    except (BottleError, Disconnected):
        s.close()
        raise


# -------------------------------------------------------------------- the client

class Receiver:
    def __init__(self, cgi, luid, speaker=None, say=print, connect=connect_slpp, confirm_wait=15):
        self.cgi, self.luid, self.speaker, self.say = cgi, luid, speaker, say
        self.connect, self.confirm_wait = connect, confirm_wait
        self.wanted = []                # channels the user chose
        self.confirmed = []             # channels the server says we're in
        self.tried_numbered = False
        self.join_deadline = None
        self.seen = deque(maxlen=500)   # message IDs, so nothing repeats after a reconnect
        self.finished = False

    def join(self, numbered=False):
        self.tried_numbered = numbered
        self.confirmed = [c for c in self.confirmed if c in self.wanted]        # we're still in the ones we're keeping
        self.cgi.join(self.luid, self.wanted, numbered)
        self.join_deadline = time.monotonic() + self.confirm_wait

    def check_join(self):
        """If the server hasn't confirmed our channels, try the older format once."""
        if self.join_deadline is None or time.monotonic() < self.join_deadline:
            return
        self.join_deadline = None
        if set(self.confirmed) >= set(self.wanted):
            return
        if not self.tried_numbered:
            self.join(numbered=True)
        else:
            self.say("Bottle hasn't confirmed your channels. Messages may not arrive.")

    def handle(self, block):
        cmd, p = block[0].strip().lower(), parse_pairs(block[1:])
        if cmd == "broadcastmessage":
            self.on_message(p)
        elif cmd == "forcebroadcastmessage":
            self.on_notice(p)
        elif cmd == "channellist":
            self.on_channel_list(p)
        elif cmd == "closechannel":
            name = first(p, "Channel")
            self.wanted = [c for c in self.wanted if c != name]
            self.say("Channel closed by Bottle: " + clean(name))
            if not self.wanted:
                self.finished = True
        # User counts, votes and unknown commands need no action.

    def is_repeat(self, p):
        mid = first(p, "MID")
        if mid and mid in self.seen:
            return True
        if mid:
            self.seen.append(mid)
        return False

    def on_message(self, p):
        script = first(p, "Script")[:MAX_SCRIPT + 1]        # still too long to be performed
        if not script or self.is_repeat(p):
            return
        channel, ghost = first(p, "Channel"), first(p, "IfGhost")
        label = "%s  [%s]" % (time.strftime("%H:%M"), clean(channel))
        self.say(label + (" to %s: " % clean(ghost) if ghost else ": ") + readable(script))
        self.pass_on(script, channel, ghost)

    def on_notice(self, p):
        script, dialog = first(p, "Script")[:MAX_SCRIPT + 1], first(p, "DialogMessage")[:MAX_SCRIPT]
        if not (script or dialog) or self.is_repeat(p):
            return
        self.say("\a*** NOTICE FROM BOTTLE'S ADMINS ***")
        if dialog:
            self.say(clean(dialog))
        if script:
            self.say(readable(script))
            self.pass_on(script, "Notice", "")

    def pass_on(self, script, channel, ghost):
        ready, problem, links = prepare_script(script)
        for u in links:
            self.say("       link: " + clean(u))
        if problem:
            self.say("       (Not passed to the ghost: %s)" % clean(problem))
        elif self.speaker:
            self.speaker.add(sstp_request(ready, channel, ghost))

    def on_channel_list(self, p):
        # Entries look like "name (number of people)".
        self.confirmed = [head_count(e)[0] for e in p.get("entry", [])]
        if self.wanted and set(self.confirmed) >= set(self.wanted):
            if self.join_deadline is not None:
                self.say("Joined: " + ", ".join(clean(c) for c in self.wanted)
                         + ". Messages will appear here as they arrive.")
            self.join_deadline = None

    def session(self, choose=None):
        """One connection, from start to disconnect."""
        sock, reader = self.connect(self.luid)
        try:
            self.say("Connected to Bottle.")
            if choose:
                self.wanted = choose(self.cgi.channels(self.luid))
                if not self.wanted:
                    self.finished = True
                    return
            self.say("Joining... (this can take up to half a minute)")
            try:
                self.join()
            except BottleError:
                self.join(numbered=True)
            idle_from = time.monotonic()
            while not self.finished:
                # Wake up early only while waiting for the channel confirmation.
                limit = IDLE_LIMIT - (time.monotonic() - idle_from)
                if self.join_deadline is not None:
                    limit = min(limit, self.join_deadline - time.monotonic() + 0.05)
                sock.settimeout(max(limit, 0.05))
                try:
                    block = reader.next_block()
                except Disconnected:
                    if self.join_deadline is not None and time.monotonic() >= self.join_deadline:
                        self.check_join()
                        continue
                    raise
                idle_from = time.monotonic()
                self.handle(block)
                self.check_join()
        finally:
            sock.close()

    def run(self, choose, sleep=time.sleep):
        failures = 0
        while not self.finished:
            started = time.monotonic()
            try:
                self.session(None if self.wanted else choose)
            except Disconnected as e:
                if time.monotonic() - started > STABLE_AFTER:
                    failures = 0
                if failures >= len(RETRY_WAITS):
                    raise BottleError("Bottle still can't be reached, so Hato stopped trying.")
                wait = RETRY_WAITS[failures] + random.uniform(0, 15)
                failures += 1
                self.say("Disconnected: %s. Trying again in about %d minute(s)."
                         % (clean(str(e)), max(1, round(wait / 60))))
                sleep(wait)


# ------------------------------------------------------------------ command line

def choose_channels(channels):
    if not channels:
        raise BottleError("Bottle didn't list any channels.")
    print("\nChannels:")
    for i, c in enumerate(channels, 1):
        print("  %d. %s (%s people)  %s" % (i, clean(c["name"]), c["users"], c["info"]))
    while True:
        answer = input("Join which? Numbers separated by spaces, or Return to quit: ").split()
        if not answer:
            return []
        if all(a.isascii() and a.isdigit() and 1 <= int(a) <= len(channels) for a in answer):
            return [channels[n - 1]["name"] for n in sorted({int(a) for a in answer})]
        print("Please use the numbers shown above.")


def main():
    ap = argparse.ArgumentParser(description="Receive SSTP Bottle messages. It can't send any.")
    ap.add_argument("--no-ssp", action="store_true", help="only show messages here")
    args = ap.parse_args()

    store = IdStore()
    luid = store.load()
    if luid is None:
        print("First run: this asks bottle.mikage.to for an anonymous ID and saves it on this Mac.\n"
              "Bottle asks people to keep using the same one. Treat it like a password.")
        if in_maintenance():
            raise BottleError("Bottle is in its monthly maintenance (4-5 a.m. Japan time on the 4th). "
                              "Please try again later.")
        if input("Get an ID now? [y/N] ").strip().lower() not in ("y", "yes"):
            return
    store.folder.mkdir(parents=True, exist_ok=True)
    os.chmod(store.folder, 0o700)
    with open(store.folder / "lock", "w") as lock:      # Bottle allows one connection per ID
        try:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            raise BottleError("Bottle Receiver is already running.")
        cgi = Cgi()
        if luid is None:
            luid = store.load() or store.create(cgi.new_id)
            print("ID saved.")
        speaker = None
        if not args.no_ssp:
            speaker = Speaker(print)
            speaker.start()
        print("Receive-only. Press Control-C to stop.")
        Receiver(cgi, luid, speaker).run(choose_channels)


if __name__ == "__main__":
    try:
        main()
    except (KeyboardInterrupt, EOFError):
        print("\nStopped.")
    except (BottleError, Disconnected) as e:
        sys.exit(str(e))
