# sstp_pigeon

Pigeon is an unofficial Mac app for [SSTP Bottle](http://bottle.mikage.to/), the message-in-a-bottle service for ukagaka desktop ghosts. It receives messages, passes them to a ghost program on your Mac, sends messages, votes, and keeps a searchable log.

It isn't connected with or endorsed by SSTP Bottle's administrators.

## Status

Receiving has worked with the real server (December 24, 2026). **Sending and voting have only been tested against a pretend server.**

## Install

You need macOS 14 or later and Apple's Command Line Tools (`xcode-select --install`).

```
git clone https://github.com/w8w888/sstp_pigeon.git
cd sstp_pigeon
mac/build.sh
```

This builds `Pigeon.app` and puts it in `~/Applications`, replacing any earlier copy.

To have messages performed, also run a ghost program that listens for SSTP on port 9801, such as [Utatane](https://github.com/opera7133/Utatane) or SSP. Without one, messages only appear in the window.

## Use

The first time, press **Get started…** to get an anonymous ID from Bottle.

- **Channels:** tick the ones to join. They're rejoined next time. Click a channel's row to see only its messages.
- **Dialogue:** write who says what. *Main* is the main character and *Partner* is the sidekick. *Face* is the picture number: 0 is normal, and 10 is normal for the partner.
- **Script:** write the SakuraScript yourself. Tags Bottle doesn't allow are blocked.
- **For ghost:** the main character's name the message is written for, or blank for the channel's usual ghost.
- **Try on my ghost:** performs it on this Mac only.
- **Send…:** shows a preview and asks first. A sent message is public and can't be taken back.
- **Vote** is for a message you enjoyed. **Agree** is a lighter "me too".
- **Flagged:** messages that mention words you list in Settings, which starts empty. You get a notification, a sound and a count on the Dock icon.
- **Persistent logs** (in Settings, on by default): keeps messages after you quit. When off, new messages are forgotten when you quit. Ones already saved stay until you delete the log, and turning it back on saves the current session.

Closing the window keeps it receiving. Quit it to disconnect.

There's also an older receive-only version for the Terminal: `python3 src/bottle_receiver.py`. It shares the app's ID, and only one of the two can be connected at a time.

## Bottle's rules

From the [protocol spec](http://bottle.mikage.to/doc/inside/slpp.html), read December 24, 2026:

- **Keep one ID.** It's in `~/Library/Application Support/Bottle Receiver/luid`, readable only by you. Treat it like a password: don't share or delete it. If it's damaged, the app stops instead of asking for another.
- **A person runs it.** `robots.txt` asks automated tools to stay out of `/bottle2.cgi`, which every client needs, and out of the log pages. Don't schedule it, and don't let a script or AI assistant connect, send or vote.
- **Messages belong to their authors.** The log is for your own reading. Don't repost it.
- **No offensive messages.** Bottle suggests watching for a while before posting.

The app says who it is in every request. It reconnects slowly (1 minute, rising to 15) and stops after 8 failed retries.

## How it handles sending

- Nothing is ever sent twice by itself. If Bottle gives no clear answer, the app says the message "may or may not have been sent".
- An identical message to the same channel is refused for 5 minutes.
- Read-only channels, channels you haven't joined and closed channels are refused.
- Emoji and other characters outside Windows Shift_JIS can't be sent.

## Your data

Your ID, settings and log stay in `~/Library/Application Support/Bottle Receiver/`, outside this repository. **Export…** writes the log as tab-separated text.

## Files

| Path | What it does |
|---|---|
| `src/bottle_receiver.py` | The protocol, and the receive-only Terminal version |
| `src/bottle_core.py` | Sending, voting, the log, settings and reconnecting |
| `mac/` | The Mac app: its window, icon and `build.sh` |
| `tests/` | Tests that contact nothing outside your Mac |

```
python3 tests/test_bottle_receiver.py
python3 tests/test_bottle_core.py
tests/check.sh                  # drives the window without showing it
```

## Not included

- Downloading Bottle's past logs, because `robots.txt` asks automated tools not to. Read them in a browser.
- Switching to the ghost a message names, and connecting through a proxy.

## Where the spec and the official client differ

- **Connecting:** the spec shows `POST /`; client 2.75 sends `POST / HTTP/1.0`. This uses the second.
- **Joining channels:** the spec says `Entry: name`; client 2.75 sends `Ch1: name`. This uses the first, and tries the second once if the server doesn't confirm.

## Picture credit

The icon is cropped from a plate in *Illustriertes Prachtwerk sämtlicher Taubenrassen* (1906), credited to Anton Schöner. It's listed as public domain by the [Public Domain Image Archive](https://pdimagearchive.org/images/ef2c5c18-5fe0-4dfc-b745-7d231ec30da8).

## License

[MIT](LICENSE). It covers this code only. Messages sent through Bottle belong to their authors.
