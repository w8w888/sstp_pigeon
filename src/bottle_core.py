"""The working part of the Hato app. The window (mac/Window.swift) draws what this reports.

Commands arrive as one JSON object per line on standard input; events leave the same way
on standard output. Nothing listens on the network, so web pages can't reach it.
The protocol itself is in bottle_receiver.py. Needs only Python 3.9 or later.
"""
import json
import os
import queue
import random
import re
import sqlite3
import socket
import sys
import tempfile
import threading
import time
import unicodedata
import fcntl
from pathlib import Path

import bottle_receiver as b
from bottle_receiver import BottleError, Disconnected, Quiet, clean, first

HERE = Path(__file__).resolve().parent
VERSION = next(p for p in (HERE / "VERSION", HERE.parent / "VERSION") if p.exists()).read_text().strip()    # in the app; in the repository
AGENT = "Hato for Mac ver %s (unofficial; macOS)" % VERSION
MAX_BYTES = 5000            # our own cap; a few archived messages reach 8000, but 99% are under 750
LONG_BYTES = 750
SAME_AGAIN = 5 * 60         # an identical message is refused for this long
PAGE = 100
MAX_ROWS = 100              # more speech bubbles than this are shown as one long one
MAX_NAME = 200
DEFAULTS = {
    "channels": [],         # rejoined at the next start
    "autoconnect": True,
    "play": "all",          # which messages the ghost performs: all, own (written for it), none
    "awake": True,          # the window keeps the Mac awake while connected
    "watch": [],            # words that flag a message
    "sound": True,
    "notify": True,         # the window shows a macOS notification for flagged messages
    "persist": True,        # keep the log on disk; if not, new messages are forgotten on quitting
    "draft": None,
}


# ------------------------------------------------------------------ writing scripts

# Characters a Mac types that Windows Shift_JIS spells differently.
_SAME = str.maketrans({"\u301c": "\uff5e", "\u2212": "\uff0d", "\u2014": "\u2015", "\u2016": "\u2225",
                       "\u00a5": "\uffe5", "\u00a2": "\uffe0", "\u00a3": "\uffe1", "\u00ac": "\uffe2",
                       "\u2022": "\u30fb", "\u2013": "-", "\u00a0": " ", "\u201f": "\u201d"})
_SEND_URL = re.compile(r"http://[^\s\]\\]+$")
_TOKEN = re.compile(r"\\URL(?:\[(?:\\.|[^\]\\]){0,2000}\])+|\\s\[(-?\d+)\]|\\s(\d)|\\n\[half\]|\\w\d|\\([a-zA-Z])|\\_[a-z]"
                    r"|\\(.)|([^\\]+)", re.S)


def for_windows(text):
    return unicodedata.normalize("NFC", text).translate(_SAME)


def from_rows(rows):
    """Lines of dialogue -> a script, laid out the way Bottle users write them."""
    out, speaker, spoken = [], 0, set()
    faces, said = {0: 0, 1: 10}, False
    for row in rows:
        text = str(row.get("text", "")).strip()
        if not text:
            continue
        who = 1 if row.get("who") else 0
        try:
            face = max(-1, min(99999, int(row.get("face"))))
        except (TypeError, ValueError):
            face = faces[who]
        if said:
            out.append("\\w9\\w9")
        if who != speaker:
            out.append("\\u" if who else "\\h")
        if who in spoken:
            out.append("\\n\\n")
        if face != faces[who]:
            out.append("\\s[%d]" % face)
        # A bracket straight after a tag would be read as part of it, so a tiny pause goes between.
        body = "\\n".join(("\\w1" if t.startswith("[") else "") + t for t in b._as_text(text).splitlines())
        out.append(body)
        speaker, faces[who], said = who, face, True
        spoken.add(who)
    return "\\t\\u\\s[10]\\h\\s[0]" + "".join(out) + "\\e" if said else ""


def to_rows(script):
    """A script -> who says what, with which face. Used to show messages and to edit them."""
    rows, who, faces, fresh = [], 0, {0: 0, 1: 10}, True

    def add(text):
        nonlocal fresh
        if fresh or not rows:
            rows.append({"who": who, "face": faces[who], "text": ""})
            fresh = False
        rows[-1]["text"] += text

    for m in _TOKEN.finditer(script):
        tag = m.group(0)
        if m.group(5) is not None:
            add(re.sub(r"[\r\n]", "", tag))
        elif tag.startswith("\\URL"):
            continue
        elif m.group(1) or m.group(2):
            faces[who] = max(-1, min(99999, int((m.group(1) or m.group(2))[:9])))     # the window can't read huge ones
            if not fresh and rows and rows[-1]["text"].strip():
                fresh = True
            elif rows and not fresh:
                rows[-1]["face"] = faces[who]
        elif tag.startswith("\\n"):
            if rows and not fresh:
                rows[-1]["text"] += "\n"
        elif m.group(3) in ("h", "u"):
            who, fresh = (0 if m.group(3) == "h" else 1), True
        elif m.group(3) == "c":
            fresh = True
        elif m.group(3) == "e":
            break
        elif m.group(4):
            add(m.group(4))
    for r in rows:
        r["text"] = clean(re.sub(r"\n{3,}", "\n\n", r["text"]).strip().replace("\n", "\ue000")).replace("\ue000", "\n")
    return [r for r in rows if r["text"]]


def shown_rows(script):
    """to_rows, but with the end of a very long exchange run together, so drawing it stays quick."""
    rows = to_rows(script)
    if len(rows) > MAX_ROWS:
        rows[MAX_ROWS - 1:] = [dict(rows[MAX_ROWS - 1], text="\n".join(r["text"] for r in rows[MAX_ROWS - 1:]))]
    return rows


def not_in_rows(script):
    """Tags that lines of dialogue can't hold, so switching to them would lose something."""
    tags = [m.group(0) for m in re.finditer(r"\\URL|\\_[sq]|\\c|\\.|" + b._META.pattern, script)]
    return list(dict.fromkeys(t for t in tags if t in ("\\URL", "\\_s", "\\_q", "\\c") or t[0] == "%"))


def check_script(script):
    """Check a script before it's sent. Bottle requires clients to block tags it doesn't allow.

    Returns (script ready to send, problems, warnings). Any problem means it can't be sent.
    """
    script = for_windows(re.sub(r"[\r\n]", "", script)).strip()
    problems, warnings = [], []
    if not script:
        return "", ["There's nothing to send yet."], []
    if b._UNSAFE.search(script):
        problems.append("It contains invisible control characters.")
    pos, urls, together = 0, 0, False
    while pos < len(script):
        ch = script[pos]
        if ch == "\\":
            m = b._TAG.match(script, pos)
            if not m:
                problems.append("Bottle doesn't allow this tag: %s  (write \\\\ for a backslash)" % clean(script[pos:pos + 12]))
                break
            tag = m.group(0)
            if m.group("url"):
                urls += 1
                args = re.findall(b._ARG, tag)
                links = args if len(args) == 1 else args[1::2]
                if len(args) == 2 or len(args) > 15 or (len(args) > 2 and len(args) % 2 == 0):
                    problems.append("The \\URL tag needs one address, or a cancel label and then pairs of address and label (up to 7).")
                elif not all(_SEND_URL.match(u) for u in links):
                    problems.append("The \\URL tag only takes addresses starting with http://. "
                                    "Put an https:// address in the text instead.")
            elif tag == "\\_s":
                together = not together
            elif together and tag in ("\\h", "\\u"):
                warnings.append("It changes speaker while both are speaking together (\\_s).")
            pos = m.end()
        elif ch == "%":
            m = b._META.match(script, pos)
            if not m:                       # an ordinary percent sign
                script = script[:pos] + "\\" + script[pos:]
                pos += 1
            pos = m.end() if m else pos + 1
        else:
            pos += 1
    if urls > 1:
        problems.append("Only one \\URL tag is allowed.")
    bad = sorted({c for c in script if not _fits(c)}, key=script.index)
    if bad:
        problems.append("Bottle can't carry these characters: " + " ".join(bad[:10]) + "  (emoji and some accents don't work)")
    if not problems and not to_rows(script) and not urls:
        problems.append("There's nothing to say yet.")
    if not re.search(r"(?<!\\)(?:\\\\)*\\e", script):
        script += "\\e"
    size = len(script.encode(b.ENC, "replace"))
    if size > MAX_BYTES:
        problems.append("It's too long: %d bytes. The limit is %d." % (size, MAX_BYTES))
    elif size > LONG_BYTES:
        warnings.append("It's long. Most messages are much shorter.")
    if not script.startswith("\\t"):
        warnings.append("Bottle suggests starting with \\t, so other events don't interrupt it.")
    return script, problems, list(dict.fromkeys(warnings))


def _fits(c):
    try:
        c.encode(b.ENC)
        return True
    except UnicodeEncodeError:
        return False


def folded(text):
    return unicodedata.normalize("NFKC", text).casefold()


# ----------------------------------------------------------------------- saved files

class Settings:
    def __init__(self, folder):
        self.path = Path(folder) / "settings.json"
        self.data = dict(DEFAULTS)
        try:
            saved = json.loads(self.path.read_text("utf-8"))
            self.update(saved, save=False)
        except (OSError, ValueError, AttributeError):
            pass

    def update(self, new, save=True):
        for k, v in new.items():
            if k in ("channels", "watch") and isinstance(v, list):
                self.data[k] = list(dict.fromkeys(str(x).strip() for x in v if str(x).strip()))[:200]
            elif k in ("autoconnect", "awake", "sound", "notify", "persist") and isinstance(v, bool):
                self.data[k] = v
            elif k == "play" and v in ("all", "own", "none"):
                self.data[k] = v
            elif k == "draft" and (v is None or isinstance(v, dict)):
                self.data[k] = v
        if save:
            fd, tmp = tempfile.mkstemp(dir=self.path.parent)
            with os.fdopen(fd, "w", encoding="utf-8") as f:
                json.dump(self.data, f, ensure_ascii=False, indent=1)
            os.replace(tmp, self.path)


class Log:
    """Every message, in a database only this user can read.

    With keep off, it works on a copy in memory: what was already saved still shows and stays on
    disk untouched, and anything new is gone when the app quits.
    """
    FIELDS = ("id", "at", "kind", "mid", "channel", "ghost", "script", "text", "people",
              "votes", "agrees", "voted", "agreed", "watch", "note")

    def __init__(self, folder, keep=True):
        self.path = Path(folder) / "log.sqlite3"
        self.lock = threading.RLock()
        self.kept, self.db = keep, self._open(keep)
        if not keep and self.path.exists():
            saved = self._open(True)
            saved.backup(self.db)
            saved.close()

    def _open(self, on_disk):
        if on_disk:
            os.close(os.open(self.path, os.O_CREAT | os.O_RDWR, 0o600))
            os.chmod(self.path, 0o600)
        db = sqlite3.connect(str(self.path) if on_disk else ":memory:", check_same_thread=False, isolation_level=None)
        db.row_factory = sqlite3.Row
        db.execute("""CREATE TABLE IF NOT EXISTS log (
            id INTEGER PRIMARY KEY, at REAL NOT NULL, kind TEXT NOT NULL,   -- message, sent, notice or event
            mid TEXT, channel TEXT DEFAULT '', ghost TEXT DEFAULT '', script TEXT DEFAULT '', text TEXT DEFAULT '',
            people INTEGER, votes INTEGER DEFAULT 0, agrees INTEGER DEFAULT 0,
            voted INTEGER DEFAULT 0, agreed INTEGER DEFAULT 0, watch INTEGER DEFAULT 0, note TEXT DEFAULT '')""")
        db.execute("CREATE UNIQUE INDEX IF NOT EXISTS one_mid ON log(mid) WHERE mid IS NOT NULL")
        return db

    def keep(self, on):
        """Switch between disk and memory without losing what's showing. Turning it on saves this session too."""
        with self.lock:
            if on == self.kept:
                return
            new = self._open(on)
            try:
                if on:
                    rows = [tuple(r) for r in self.db.execute("SELECT %s FROM log" % ",".join(self.FIELDS))]
                    new.execute("BEGIN")
                    new.executemany("INSERT OR REPLACE INTO log (%s) VALUES (%s)" % (
                        ",".join(self.FIELDS), ",".join("?" * len(self.FIELDS))), rows)
                    new.execute("COMMIT")
                else:
                    self.db.backup(new)
            except BaseException:
                new.close()
                raise
            old, self.db, self.kept = self.db, new, on
            old.close()

    def add(self, kind, **v):
        """Returns the new entry, or None if this message is already in the log."""
        v = dict(v, kind=kind, at=v.get("at") or time.time(), mid=v.get("mid") or None)
        with self.lock:
            cur = self.db.execute("INSERT OR IGNORE INTO log (%s) VALUES (%s)" % (
                ",".join(v), ",".join("?" * len(v))), list(v.values()))
            return self.get(cur.lastrowid) if cur.rowcount else None

    def change(self, row_id, **v):
        with self.lock:
            self.db.execute("UPDATE log SET %s WHERE id=?" % ",".join(k + "=?" for k in v), [*v.values(), row_id])
            return self.get(row_id)

    def get(self, row_id):
        with self.lock:
            r = self.db.execute("SELECT * FROM log WHERE id=?", (row_id,)).fetchone()
        return dict(r) if r else None

    def by_mid(self, mid):
        with self.lock:
            r = self.db.execute("SELECT * FROM log WHERE mid=?", (mid,)).fetchone()
        return dict(r) if r else None

    def page(self, text="", view="all", channel="", before=None, limit=PAGE):
        where, args = [], []
        for word in text.split():
            where.append("(text LIKE ? ESCAPE '!' OR ghost LIKE ? ESCAPE '!')")
            args += ["%" + re.sub(r"([!%_])", r"!\1", word) + "%"] * 2
        if view == "watch":
            where.append("watch=1")
        elif view == "sent":
            where.append("kind='sent'")
        if channel:
            where.append("channel=?")
            args.append(channel)
        if text or view != "all" or channel:
            where.append("kind<>'event'")
        if before:
            where.append("id<?")
            args.append(int(before))
        with self.lock:
            rows = self.db.execute("SELECT * FROM log %s ORDER BY id DESC LIMIT ?" % (
                "WHERE " + " AND ".join(where) if where else ""), [*args, limit + 1]).fetchall()
        return [dict(r) for r in reversed(rows[:limit])], len(rows) > limit

    def ghosts(self):
        with self.lock:
            return [r[0] for r in self.db.execute(
                "SELECT ghost FROM log WHERE ghost<>'' GROUP BY ghost ORDER BY COUNT(*) DESC LIMIT 200")]

    def export(self, path):
        """Tab-separated, in the same column order as Bottle's own monthly archives, plus one for yours."""
        def cell(x):
            text = re.sub(r"[\t\r\n]", " ", str("" if x is None else x))
            return "'" + text if text.startswith(("=", "+", "-", "@")) else text    # a spreadsheet would run it
        with self.lock:
            rows = self.db.execute("SELECT * FROM log WHERE kind<>'event' ORDER BY id").fetchall()
        with open(path, "w", encoding="utf-8") as f:
            f.write("Date\tMID\tChannel\tFor ghost\tPeople\tVotes\tAgrees\tScript\tYours\n")
            for r in rows:
                f.write("\t".join(cell(x) for x in (
                    time.strftime("%Y-%m-%d %H:%M:%S", time.localtime(r["at"])), r["mid"], r["channel"], r["ghost"],
                    r["people"], r["votes"], r["agrees"], r["script"], "yes" if r["kind"] == "sent" else "")) + "\n")
        return len(rows)

    def clear(self):
        """Deletes what's on disk too, even while the log is only being kept in memory."""
        with self.lock:
            if not self.kept and self.path.exists():
                saved = self._open(True)
                try:
                    saved.execute("DELETE FROM log")
                    saved.execute("VACUUM")
                finally:
                    saved.close()
            self.db.execute("DELETE FROM log")
            self.db.execute("VACUUM")


# ------------------------------------------------------------------------- the ghost

STANDARD_POSES = frozenset([*range(9), 10, 11])     # what nearly every ghost has
_POSE_TAG = re.compile(r"\\(?:s\[(-?\d+)\]|s(\d)|([hu])|.)", re.S)
_PICTURES = ("png", "apng", "gif", "webp", "bmp", "jpg", "jpeg")


def ask_ghost(addr, command):
    """The first line of the ghost program's answer, or None."""
    try:
        with socket.create_connection(addr, 3) as s:
            s.settimeout(5)
            s.sendall(("EXECUTE SSTP/1.3\r\nSender: Hato\r\nCommand: %s\r\nCharset: UTF-8\r\n\r\n" % command).encode())
            data = b""
            while len(data) < 4096:
                try:
                    more = s.recv(4096)
                except socket.timeout:
                    break
                if not more:
                    break
                data += more
                if data.count(b"\r\n\r\n") and data.rstrip().count(b"\r\n") >= 2:
                    break
    except OSError:
        return None
    head, _, body = data.decode("utf-8", "replace").partition("\r\n\r\n")
    if not re.match(r"SSTP/\d\.\d 200", head):
        return None
    return clean(body.strip().split("\r\n")[0]).strip() or None


def ghost_on_screen(addr):
    """The main character's name, or None if it can't be found out."""
    return (ask_ghost(addr, "GetName") or "").split(",")[0].strip() or None


def _numbers(text):
    """The poses in a surfaces.txt heading: '0,surface5-8,!6' -> {0, 5, 7, 8}."""
    yes, no = set(), set()
    for part in text.split(","):
        m = re.fullmatch(r"\s*(!?)\s*(?:surface)?(\d{1,9})(?:-(\d{1,9}))?\s*", part)
        if m:
            a, z = sorted((int(m[2]), int(m[3] or m[2])))
            (no if m[1] else yes).update(range(a, min(z, a + 9999) + 1))
    return yes - no


def poses_in(folder):
    """The poses a shell folder can show, as {0: main character's, 1: sidekick's}, or None if unknown.

    Follows Utatane: a pose is a picture named surfaceN, or a surfaces.txt entry made of
    other pictures or animations. Aliases can give a pose another number, for one character.
    """
    folder = Path(folder)
    try:
        names = sorted(os.listdir(folder))
        if sum((folder / n).stat().st_size for n in names if n.lower().endswith(".txt")) > 5_000_000:
            return None
        texts = [(folder / n).read_bytes() for n in names if re.fullmatch(r"(?i)surfaces.*\.txt|alias\.txt", n)]
    except OSError:
        return None
    pictures = {int(m[1]) for m in (re.fullmatch(r"(?i)surface(\d{1,9})\.(?:%s)" % "|".join(_PICTURES), n) for n in names) if m}
    parts, moving, aliases, defined = {}, set(), {0: {}, 1: {}}, set(pictures)
    for raw in texts:
        try:
            text = raw.decode("utf-8-sig")
        except UnicodeDecodeError:
            text = raw.decode(b.ENC, "replace")
        block = None
        for line in text.splitlines():
            line = re.sub(r"\s+//.*$", "", line).strip()
            head = re.sub(r"\s*\{\}?$", "", line)
            m = re.fullmatch(r"(sakura|kero|char[01])\.surface\.alias", head)
            if m:
                block = aliases[int(m[1] in ("kero", "char1"))]
            elif re.match(r"surface(?:\.append)?\s*\d", head):
                block = _numbers(re.sub(r"^surface(?:\.append)?", "", head))
                if head.startswith("surface.append"):
                    block &= defined        # it only adds to poses that already exist
                defined |= block
            elif line == "}":
                block = None
            elif isinstance(block, dict):
                m = re.fullmatch(r"(\d{1,9})\s*,\s*\[([\d\s,]+)\]", line)
                if m:
                    block[int(m[1])] = {int(n) for n in re.findall(r"\d{1,9}", m[2])}
            elif block:
                m = re.match(r"element\d+,[^,]*,([^,]+)", line)
                if m:
                    path = folder / m[1].strip().replace("\\", "/")
                    there = any(p.is_file() for p in ([path] if path.suffix else [path.with_suffix("." + x) for x in _PICTURES]))
                    for n in block:
                        parts[n] = parts.get(n, True) and there
                elif re.match(r"(?:animation)?\d+\.?(?:pattern|interval)", line):
                    moving |= block
    found = {n for n in pictures | moving if parts.get(n, True)} | {n for n, there in parts.items() if there}
    if not found:
        return None
    return {who: {n for n in found | set(also) if also.get(n, {n}) <= found} for who, also in aliases.items()}


def only_poses(script, poses):
    """The script without pose changes the ghost can't make. Its words are untouched."""
    who = 0

    def check(m):
        nonlocal who
        if m[3]:
            who = int(m[3] == "u")
        n = m[1] or m[2]
        return b.apart(script, m.end()) if n and int(n) >= 0 and int(n) not in poses[who] else m[0]
    return _POSE_TAG.sub(check, script)


class Stage(b.Speaker):
    """Passes messages to the ghost, unless the user's settings say not to."""

    def __init__(self, say, settings, addr, **kw):
        super().__init__(say, addr, **kw)
        self.settings = settings

    def deliver(self, item):
        script, channel, ghost, asked = item
        play = self.settings.data["play"]
        if not asked:
            if play == "none":
                return
            if play == "own":
                if not ghost:
                    return              # written for no ghost in particular
                name = ghost_on_screen(self.addr)
                if name and folded(name) != folded(ghost):
                    return
        else:
            self.down = False           # the user asked for this one, so say why if it fails
        super().deliver(b.sstp_request(self.fitted(script, ghost), channel, ghost))

    def fitted(self, script, ghost):
        """Leaves out poses this ghost doesn't have: Utatane stops at an error box over one."""
        if not re.search(r"\\s[\[\d]", script):
            return script
        folder = ask_ghost(self.addr, "GetProperty[currentghost.shelllist.current.path]")
        poses = poses_in(folder) if folder and os.path.isabs(folder) else None
        if not poses:
            name = ghost and ghost_on_screen(self.addr)
            if name and folded(name) == folded(ghost):
                return script               # written for this ghost, so trust it
            poses = {0: STANDARD_POSES, 1: STANDARD_POSES}
        return only_poses(script, poses)

    def clear(self):
        n = 0
        while True:
            try:
                self.q.get_nowait()
                self.q.task_done()
                n += 1
            except queue.Empty:
                return n


# ------------------------------------------------------------------------ connection

class Link(b.Receiver):
    """One stay-connected session with Bottle, reporting to the app instead of the Terminal."""
    TICK = 0.4

    def __init__(self, app, luid, **kw):
        super().__init__(app.cgi, luid, None, self.tell, **kw)
        self.app = app
        self.todo = queue.Queue()
        self.stop, self.reporting = threading.Event(), threading.Lock()
        self.nudge = threading.Event()
        self.woke = False
        self.channels = []
        self.online = False
        self.last_try = 0
        self.gave_up = False

    def tell(self, text):
        if not text.startswith("Joined: "):         # the channel list already shows that
            self.app.toast(text)

    def can_post(self, name):
        c = next((c for c in self.channels if c["name"] == name), None)
        return bool(self.online and c and not c["nopost"] and name in self.confirmed)

    def report(self):
        with self.reporting:            # so an older list can't arrive after a newer one
            joined, chosen = set(self.confirmed), self.app.settings.data["channels"]      # not self.wanted, which lags behind while Bottle is answering
            self.app.emit("channels", list=[dict(c, joined=c["name"] in joined, wanted=c["name"] in chosen,
                                                 open=self.can_post(c["name"])) for c in self.channels])

    def on_message(self, p):
        script = first(p, "Script")[:b.MAX_SCRIPT + 1]      # still too long to be performed
        if script and not self.is_repeat(p):
            self.app.arrived("message", script, *(clean(first(p, k))[:MAX_NAME] for k in ("Channel", "IfGhost", "MID")))

    def on_notice(self, p):
        script, dialog = first(p, "Script")[:b.MAX_SCRIPT + 1], clean(first(p, "DialogMessage"))[:b.MAX_SCRIPT]
        if (script or dialog) and not self.is_repeat(p):
            self.app.arrived("notice", script, "", "", clean(first(p, "MID"))[:MAX_NAME], dialog)

    def on_channel_list(self, p):
        super().on_channel_list(p)
        for e in p.get("entry", []):
            name, people = b.head_count(e)
            for c in self.channels:
                if people is not None and c["name"] == name:
                    c["users"] = str(people)
        self.report()

    def handle(self, block):
        cmd, p = block[0].strip().lower(), b.parse_pairs(block[1:])
        num = b.number(first(p, "Num").strip())
        if cmd == "allusers" and num is not None:
            self.app.emit("people", total=num)
        elif cmd == "channelusers" and num is not None:
            for c in self.channels:
                if c["name"] == first(p, "Channel"):
                    c["users"] = str(num)
            self.report()
        elif cmd in ("broadcastinformation", "forcebroadcastinformation"):
            kind = {"vote": "votes", "agree": "agrees"}.get(first(p, "Type").lower())
            if kind and num is not None:
                self.app.counted(clean(first(p, "MID"))[:MAX_NAME], kind, num)
        elif cmd == "closechannel":
            name = first(p, "Channel")
            self.wanted = [c for c in self.wanted if c != name]
            self.confirmed = [c for c in self.confirmed if c != name]
            self.channels = [c for c in self.channels if c["name"] != name]
            self.app.event("Bottle closed the channel " + clean(name) + ".")
            self.report()
        else:
            super().handle(block)

    def take(self, block):
        """One bad message mustn't end the connection."""
        try:
            self.handle(block)
        except (BottleError, Disconnected):
            raise
        except Exception as e:
            print("message failed: %r" % e, file=sys.stderr)
            self.app.event("Something from Bottle couldn't be read (%s)." % type(e).__name__)

    def rejoin(self):
        try:
            self.join()
        except BottleError:
            self.join(numbered=True)

    def session(self, choose=None):
        self.last_try, self.woke = time.monotonic(), False
        sock, reader = self.connect(self.luid)
        try:
            self.channels = self.cgi.channels(self.luid)
            names = [c["name"] for c in self.channels]
            self.wanted = [n for n in self.app.settings.data["channels"] if n in names]
            self.confirmed, self.online = [], True
            self.app.state("on")
            self.report()
            if self.wanted:
                self.rejoin()
            while not self.stop.is_set():
                sock.settimeout(self.TICK)
                try:
                    self.take(reader.next_block())
                except Quiet:
                    if time.monotonic() - reader.heard > b.IDLE_LIMIT:
                        raise
                if self.woke:           # the Mac was asleep, so this connection is probably dead
                    self.woke = False
                    raise Disconnected("the Mac was asleep")
                try:
                    names = self.todo.get_nowait()
                    while not self.todo.empty():        # only the latest choice matters
                        names = self.todo.get_nowait()
                    self.wanted = names
                    self.rejoin()
                    if not self.wanted:
                        self.confirmed, self.join_deadline = [], None
                    self.report()
                except queue.Empty:
                    pass
                self.check_join()
        finally:
            self.online, self.confirmed = False, []
            sock.close()
            self.report()

    def run(self):
        failures = 0
        try:
            while not self.stop.is_set():
                started = time.monotonic()
                self.app.state("connecting")
                try:
                    self.session()
                except Disconnected as e:
                    if self.stop.is_set():
                        break
                    why = clean(str(e))
                    if time.monotonic() - started > b.STABLE_AFTER:
                        failures = 0
                    if failures >= len(b.RETRY_WAITS):
                        self.gave_up = True
                        raise BottleError("Bottle still can't be reached, so Hato stopped trying.")
                    wait = 5 if why == "the Mac was asleep" else b.RETRY_WAITS[failures] + random.uniform(0, 15)
                    failures += 1
                    self.app.event("Disconnected: %s." % why)
                    self.app.state("waiting", why, retry_at=time.time() + wait)
                    self.nudge.clear()
                    self.nudge.wait(wait)
            self.app.release()
            self.app.state("off")
        except BottleError as e:
            self.app.release()
            self.app.event(str(e))
            self.app.state("error", str(e))
        except Exception as e:
            self.app.release()
            self.app.event("Something went wrong: %s" % type(e).__name__)
            self.app.state("error", "Something went wrong (%s). Please reconnect." % type(e).__name__)

    def close(self):
        self.stop.set()
        self.nudge.set()

    def retry(self):
        if time.monotonic() - self.last_try > 15:       # don't hammer the server
            self.nudge.set()
        else:
            self.app.toast("Give it a few seconds between tries.")


# --------------------------------------------------------------------------- the app

class App:
    def __init__(self, folder=b.DATA_DIR, out=sys.stdout, cgi=None, connect=b.connect_slpp, ssp=b.SSP_ADDR, stage=None):
        self.folder = Path(folder)
        self.folder.mkdir(parents=True, exist_ok=True)
        os.chmod(self.folder, 0o700)
        self.out, self.out_lock = out, threading.Lock()
        self.store, self.settings = b.IdStore(self.folder), Settings(self.folder)
        self.log = Log(self.folder, self.settings.data["persist"])
        self.cgi, self.connect_fn, self.ssp = cgi or b.Cgi(agent=AGENT), connect, ssp
        self.stage = stage or Stage(lambda t: self.toast(t.strip("()")), self.settings, ssp)
        self.link = self.thread = self.lock_file = None
        self.jobs = queue.Queue()           # sending and voting, one at a time
        self.now = {"status": "off"}
        self.recent = {}                    # (channel, script) -> when it was sent
        self.waiting = []                   # sent messages that haven't come back from the server yet
        self.log_lock = threading.RLock()

    # ---- telling the window

    def emit(self, what, **v):
        line = json.dumps(dict(v, event=what), ensure_ascii=True)
        with self.out_lock:
            try:
                self.out.write(line + "\n")
                self.out.flush()
            except (OSError, ValueError):
                pass

    def toast(self, text, bad=False):
        self.emit("toast", text=clean(str(text)), bad=bad)

    def state(self, status, text="", **v):
        self.now = dict(v, status=status, text=text)
        self.emit("state", **self.now)

    def shown(self, row):
        return dict(row, rows=shown_rows(row["script"]), links=b.prepare_script(row["script"])[2] if row["script"] else [])

    def event(self, text):
        self.emit("entry", item=self.shown(self.log.add("event", text=clean(text))))

    # ---- what arrives

    def watched(self, text, ghost):
        hay = folded(text + "\n" + ghost)
        return any(folded(w) in hay for w in self.settings.data["watch"])

    def arrived(self, kind, script, channel, ghost, mid, dialog=""):
        text = b.readable(script) or dialog
        ready, problem, _ = b.prepare_script(script) if script else (None, None, [])
        with self.log_lock:
            self.waiting = [w for w in self.waiting if time.time() - w[3] < 600]
            mine = next((w for w in self.waiting if w[0] == channel and w[1] == text), None)
            if mine:                        # one of ours, coming back round
                self.waiting.remove(mine)
                if mid and not self.log.by_mid(mid):
                    self.emit("change", item=self.shown(self.log.change(mine[2], mid=mid, note="")))
            else:
                row = self.log.add(kind, mid=mid, channel=channel, ghost=ghost, script=script, text=text,
                                   watch=int(kind == "message" and self.watched(text, ghost)),
                                   note=("Not passed to the ghost: " + clean(problem)) if problem else dialog if script else "")
                if not row:
                    return                  # already in the log, from before a reconnect
                self.emit("entry", item=self.shown(row), new=True)
        if ready:
            self.stage.add((ready, channel or "Notice", ghost, False))

    def counted(self, mid, kind, num):
        row = self.log.by_mid(mid) if mid else None
        if row and row[kind] != num:
            self.emit("change", item=self.shown(self.log.change(row["id"], **{kind: num})))

    # ---- commands from the window

    def command(self, c):
        name = str(c.get("do", ""))
        fn = getattr(self, "do_" + name, None)
        if not fn:
            return
        try:
            fn(**{k: v for k, v in c.items() if k != "do"})
        except (BottleError, Disconnected) as e:
            self.toast(e, bad=True)
        except Exception as e:
            print("command %s failed: %r" % (name, e), file=sys.stderr)
            self.toast("That didn't work (%s)." % type(e).__name__, bad=True)

    def do_hello(self):
        self.emit("settings", data=self.settings.data)
        self.do_search()
        self.emit("ghosts", list=self.log.ghosts())
        try:
            has_id = bool(self.store.load())
        except BottleError as e:
            return self.state("error", str(e))
        if self.link and self.thread.is_alive():
            self.emit("state", **self.now)
            self.link.report()
        elif not has_id:
            self.state("needs_id")
        elif self.settings.data["autoconnect"]:
            self.do_connect()
        else:
            self.state("off")

    def hold(self):
        """Bottle allows one connection per ID, so only one copy may run (the Terminal version included)."""
        if self.lock_file:
            return
        f = open(self.folder / "lock", "w")
        try:
            fcntl.flock(f, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError:
            f.close()
            raise BottleError("Another copy of Hato is already connected. If you just closed it, wait a moment and try again.")
        self.lock_file = f

    def release(self):
        f, self.lock_file = self.lock_file, None
        if f:
            f.close()

    def do_get_id(self):
        if self.store.load():
            return self.do_connect()
        if b.in_maintenance():
            raise BottleError("Bottle is in its monthly maintenance (4-5 a.m. Japan time on the 4th). Please try again later.")
        self.hold()
        self.state("connecting")
        try:
            self.store.create(self.cgi.new_id)
        except (BottleError, Disconnected) as e:
            self.release()
            self.state("needs_id", str(e))
            return
        self.do_connect()

    def do_show_id(self):
        """Only when asked. It works like a password, so it goes to the window and nowhere else."""
        self.emit("id", id=self.store.load() or "")

    def do_export_id(self, path):
        luid = self.store.load()
        if not luid:
            raise BottleError("There's no ID on this Mac yet.")
        if Path(path).resolve().parent == self.folder.resolve():
            raise BottleError("That's the folder Hato keeps its own files in. Please save the ID somewhere else.")
        try:
            b.write_id_file(path, luid)
        except OSError as e:
            raise BottleError("Your ID couldn't be saved there (%s)." % e.strerror)
        self.toast("Your ID was exported. Keep the file private.")

    def do_import_id(self, path, replace=False):
        """Never replaces a different ID without asking, and never connects: the other computer may still be."""
        new = b.read_id_file(path)
        try:
            old = self.store.load()
        except BottleError:
            old = ""                        # damaged, so an imported one can take its place
        if new == old:
            return self.toast("This Mac already has that ID.")
        if old is not None and not replace:
            return self.emit("replace_id", path=path)
        if self.thread and self.thread.is_alive():
            self.link.close()
            self.thread.join(35)
            if self.thread.is_alive():
                raise BottleError("Still disconnecting. Try again in a moment.")
        self.hold()
        try:
            kept = self.store.replace(new)
        except OSError as e:
            raise BottleError("The ID couldn't be saved (%s). Nothing was changed." % e.strerror)
        finally:
            self.release()
        self.link = None                    # so waking up doesn't reconnect with the old one
        self.state("off")
        self.toast("Your ID was imported. Click Connect to use it."
                   + (" Your previous ID was kept as %s." % kept if kept else ""))

    def do_connect(self):
        if self.thread and self.thread.is_alive():
            if self.link.stop.is_set():
                self.thread.join(35)
                if self.thread.is_alive():
                    return self.toast("Still disconnecting. Try again in a moment.", bad=True)
            else:
                return self.link.retry() if self.now["status"] == "waiting" else None
        try:
            luid = self.store.load()
            if not luid:
                return self.state("needs_id")
            self.hold()
        except BottleError as e:
            return self.state("error", str(e))
        self.link = Link(self, luid, connect=self.connect_fn)
        self.thread = threading.Thread(target=self.link.run, daemon=True)
        self.thread.start()

    def do_disconnect(self):
        if self.link:
            self.link.close()

    def do_woke(self):
        if self.link:
            self.link.woke = True
            self.link.nudge.set()
            if self.link.gave_up and not self.thread.is_alive():
                self.do_connect()

    def do_join(self, name, on):
        """Joins or leaves one channel. Only the change is passed on, so quick clicks can't undo each other."""
        self.settings.update({"channels": [c for c in self.settings.data["channels"] if c != name] + [name] * bool(on)})
        self.emit("settings", data=self.settings.data)
        if self.link and self.link.online:
            self.link.todo.put([n for n in self.settings.data["channels"]
                                if any(c["name"] == n for c in self.link.channels)])
            self.link.report()

    def do_settings(self, data):
        if isinstance(data.get("persist"), bool):
            try:
                with self.log_lock:
                    self.log.keep(data["persist"])
            except (OSError, sqlite3.Error) as e:
                data = {k: v for k, v in data.items() if k != "persist"}
                self.toast("Persistent logs couldn't be changed (%s)." % e, bad=True)
        self.settings.update(data)
        if set(data) != {"draft"}:
            self.emit("settings", data=self.settings.data)

    def do_search(self, text="", view="all", channel="", before=None, seq=0):
        with self.log_lock:
            rows, more = self.log.page(str(text), view, channel, before)
            self.emit("page", items=[self.shown(r) for r in rows], more=more, before=before, seq=seq)

    def _draft(self, rows, script):
        return from_rows(rows) if rows is not None else str(script or "")

    def do_check(self, rows=None, script=None, seq=0):
        ready, problems, warnings = check_script(self._draft(rows, script))
        self.emit("checked", seq=seq, script=ready, problems=problems, warnings=warnings,
                  bytes=len(ready.encode(b.ENC, "replace")), rows=to_rows(ready))

    def do_to_rows(self, script):
        self.emit("rows", rows=to_rows(script), lost=not_in_rows(script))

    def do_try(self, rows=None, script=None, ghost=""):
        ready, problems, _ = check_script(self._draft(rows, script))
        if problems:
            raise BottleError(problems[0])
        ready = b.prepare_script(ready)[0]
        # Like the official client, \t is dropped so the preview can be interrupted.
        self.stage.add((re.sub(r"^\\t", "", ready), "Preview", ghost, True))

    def do_play(self, id):
        row = self.log.get(id)
        ready, problem, _ = b.prepare_script(row["script"]) if row and row["script"] else (None, "there is no script", [])
        if problem:
            raise BottleError("Can't play it: " + clean(problem))
        self.stage.add((ready, row["channel"] or "Notice", row["ghost"], True))

    def do_clear_queue(self):
        n = self.stage.clear()
        self.toast("Skipped %d waiting message%s." % (n, "" if n == 1 else "s") if n else "No messages are waiting.")

    def do_post(self, channel, rows=None, script=None, ghost=""):
        self.jobs.put(lambda: self.post(str(channel), self._draft(rows, script), str(ghost)))

    def post(self, channel, draft, ghost):
        """Send one message to everyone in a channel. Never retried automatically."""
        def done(ok, text, unsure=False):
            self.emit("posted", ok=ok, text=clean(text), unsure=unsure)

        script, problems, _ = check_script(draft)
        ghost = for_windows(clean(ghost)).strip()
        if problems:
            return done(False, problems[0])
        if not all(_fits(c) for c in ghost):
            return done(False, "Bottle can't carry that ghost name.")
        if not self.link or not self.link.can_post(channel):
            return done(False, "You can only send to a channel you've joined that accepts messages.")
        key, now = (channel, script), time.time()
        if now - self.recent.get(key, 0) < SAME_AGAIN:
            return done(False, "You sent exactly this a moment ago, so it wasn't sent again.")
        text = b.readable(script)
        waiting = [channel, text, None, now]
        with self.log_lock:                 # it can come back before Bottle has even answered
            row = self.log.add("sent", channel=channel, ghost=ghost, script=script, text=text, note="Sending…",
                               watch=0)
            waiting[2] = row["id"]
            self.waiting = self.waiting[-20:] + [waiting]
        self.recent[key] = now
        extra = [("Channel", channel)] + ([("Ghost", ghost)] if ghost else []) + [("Talk", script)]
        try:
            p = self.cgi.call("sendBroadcast", self.link.luid, extra)
        except (BottleError, Disconnected) as e:
            if getattr(e, "refused", False) or getattr(e, "never_sent", False):
                self.recent.pop(key, None)
                if waiting in self.waiting:
                    self.waiting.remove(waiting)
                self.emit("entry", item=self.shown(self.log.change(row["id"], note="Not sent. " + clean(str(e)))))
                return done(False, "Not sent. " + str(e))
            note = "No clear answer from Bottle, so this may or may not have been sent."
            back = self.log.get(row["id"])["mid"]
            self.emit("entry", item=self.shown(self.log.change(row["id"], note="" if back else note)))
            return done(bool(back), "Sent." if back else note + " Wait to see if it appears before trying again.", not back)
        people = b.number(first(p, "Num").strip())
        self.emit("entry", item=self.shown(self.log.change(row["id"], note="", people=people)))
        done(True, "Sent to %d %s." % (people, "person" if people == 1 else "people") if people is not None else "Sent.")

    def do_vote(self, id, kind):
        self.jobs.put(lambda: self.vote(id, kind))

    def vote(self, row_id, kind):
        column, mark, word = {"Vote": ("votes", "voted", "vote"), "Agree": ("agrees", "agreed", "agreement")}[kind]
        row = self.log.get(row_id)
        if not row or not row["mid"] or row[mark]:
            return
        luid = self.store.load()
        if not luid:
            return
        try:
            p = self.cgi.call("voteMessage", luid, [("MID", row["mid"]), ("VoteType", kind)])
        except (BottleError, Disconnected) as e:
            return self.toast("Your %s wasn't counted. %s" % (word, e), bad=True)
        n = b.number(first(p, "Votes").strip())
        self.emit("change", item=self.shown(self.log.change(
            row_id, **{mark: 1, column: row[column] + 1 if n is None else n})))

    def do_export(self, path):
        n = self.log.export(path)
        self.toast("Exported %d message%s." % (n, "" if n == 1 else "s"))

    def do_clear_log(self):
        with self.log_lock:
            self.log.clear()
            self.waiting = []
        self.do_search()

    # ---- running

    def work(self):
        while True:
            job = self.jobs.get()
            try:
                job()
            except Exception as e:
                print("job failed: %r" % e, file=sys.stderr)
                self.toast("Something went wrong (%s)." % type(e).__name__, bad=True)
            finally:
                self.jobs.task_done()

    def run(self, lines):
        if not self.stage.is_alive():
            self.stage.start()
        threading.Thread(target=self.work, daemon=True).start()
        for line in lines:
            try:
                c = json.loads(line)
            except ValueError:
                continue
            if isinstance(c, dict):
                self.command(c)
        end = time.monotonic() + 35         # the window closed; let a message being sent finish
        while self.jobs.unfinished_tasks and time.monotonic() < end:
            time.sleep(0.05)
        if self.link:
            self.link.close()
            self.thread.join(3)


if __name__ == "__main__":
    sys.stdin.reconfigure(encoding="utf-8")
    App().run(sys.stdin)
