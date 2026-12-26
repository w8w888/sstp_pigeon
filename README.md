# Hato

Hato (鳩, "pigeon") is an unofficial app for Mac and Windows for [SSTP Bottle](http://bottle.mikage.to/), the message-in-a-bottle service for ukagaka desktop ghosts. It receives messages, passes them to a ghost program on your computer, sends messages, votes, and keeps a searchable log.

It isn't connected with or endorsed by SSTP Bottle's administrators.

## Status

- **Mac:** receiving has worked with the real server (December 24, 2026). **Sending and voting have only been tested against a pretend server.**
- **Windows:** new. **It has only been tested against a pretend server and a pretend ghost program**, not yet with the real Bottle or a real SSP.

Both versions have the same features and share one version number. Before 1.1, the Mac version was called Pigeon and the Windows version was called Jug.

## Install

**[Download the latest release](https://github.com/w8w888/sstp_pigeon/releases/latest)**, unzip it, and move Hato wherever you like.

| | You need | The first time you open it |
|---|---|---|
| **Mac** | macOS 14 or later, and Apple's Command Line Tools (`xcode-select --install`), which include the Python it uses | macOS blocks it, because it isn't signed by a company. Go to System Settings > Privacy & Security and click **Open Anyway**. |
| **Windows** | Windows 10 (version 1903 or later) or Windows 11 | Windows may warn you for the same reason. Click **More info**, then **Run anyway**. |

To have messages performed, also run a ghost program that listens for SSTP on port 9801, such as [Utatane](https://github.com/opera7133/Utatane) or [SSP](http://ssp.shillest.net/). Without one, messages only appear in the window.

**If you used Pigeon or Jug,** quit it before you open Hato. Hato keeps your ID, settings and log by itself. You can then delete the old app.

### Build it yourself

On a Mac:

```
git clone https://github.com/w8w888/sstp_pigeon.git
cd sstp_pigeon
mac/build.sh
```

This builds `Hato.app` and puts it in `~/Applications`, replacing any earlier copy.

On Windows, download the repository and double-click `windows\build.bat`. It makes `windows\build\Hato.exe` with the compiler that comes with Windows, so there's nothing to install.

## Use

Click **Get Started…** the first time to get an anonymous ID from Bottle, then tick the channels you want to join.

**If you already use Hato on another computer, bring your ID over instead of getting a second one.** Choose **Export ID…** there and **Import ID…** here, both in the File menu. The file holds only your ID, not your log. See [Moving your ID](MANUAL.md#moving-your-id).

**[Read the manual](MANUAL.md)** for everything else. It's also in Hato, under Help > Hato Manual.

On a Mac, there's also an older receive-only version for the Terminal: `python3 src/bottle_receiver.py`. It shares the app's ID, and only one of the two can be connected at a time.

## Bottle's rules

From the [protocol spec](http://bottle.mikage.to/doc/inside/slpp.html) and [introduction](http://bottle.mikage.to/doc/start.html), read December 24 and 26, 2026:

- **Keep one ID.** It's in a file named `luid` that only your account can read. Treat it like a password: don't share or delete it. If it's damaged, the app stops instead of asking for another.
- **A person runs it.** `robots.txt` asks automated tools to stay out of `/bottle2.cgi`, which every client needs, and out of the log pages. Don't schedule it, and don't let a script or AI assistant connect, send or vote.
- **Messages belong to their authors.** The log is for your own reading. Don't repost it. That's why exporting your ID leaves the log behind.
- **No offensive messages.** Bottle suggests watching for a while before posting.

The app says who it is in every request. It reconnects slowly (1 minute, rising to 15) and stops after 8 failed retries.

## How it handles sending

- Nothing is ever sent twice by itself. If Bottle gives no clear answer, the app says the message "may or may not have been sent".
- An identical message to the same channel is refused for 5 minutes.
- Read-only channels, channels you haven't joined and closed channels are refused.
- Emoji and other characters outside Windows Shift_JIS can't be sent.

## Your data

Your ID, settings and log stay on your computer, outside this repository: in `~/Library/Application Support/Bottle Receiver` on a Mac, and `%LOCALAPPDATA%\Hato` on Windows. Both use the same file formats. **Export…** writes the log as tab-separated text.

## Security

Messages come from strangers, over a connection Bottle doesn't encrypt, so anyone on the network path can read or change them, and can copy your ID.

- Only the tags Bottle allows reach the ghost. Anything else is shown but not performed.
- Messages are drawn as plain text. Links open only after you confirm the real site.
- The app doesn't listen on the network.

## Files

| Path | What it does |
|---|---|
| `VERSION`, `MANUAL.md` | The version number and manual, which both apps use |
| `src/bottle_receiver.py` | Mac: the protocol, and the receive-only Terminal version |
| `src/bottle_core.py` | Mac: sending, voting, the log, settings and reconnecting |
| `mac/` | Mac: the window, icon and `build.sh` |
| `tests/` | Mac: the tests |
| `windows/src/` | Windows: everything behind the window |
| `windows/app/` | Windows: the window, tray icon, colors and icon |
| `windows/tests/` | Windows: the tests |
| `notes/` | What changed in each release |
| `.github/workflows/` | Builds and tests both, and publishes them together |

The Mac version is Swift and Python. The Windows version is C# and WPF on .NET Framework 4.8, kept to C# 5 because that's what Windows' own compiler understands.

The tests contact nothing outside your computer. On a Mac:

```
python3 tests/test_bottle_receiver.py
python3 tests/test_bottle_core.py
tests/check.sh                  # drives the window without showing it
```

On Windows, `windows\tests\check.bat` runs them all.

To publish a release, change `VERSION`, write `notes/<version>.md`, and push a tag such as `v1.1`. GitHub then builds, tests and publishes both versions together.

## Where the two versions differ

- With the window closed, Hato stays in the Dock on a Mac, and near the clock on Windows.
- The list loads 100 messages at a time on a Mac, and 50 on Windows.
- Only the Mac has the Terminal version.
- Each has its own icon.

## Not included

- Downloading Bottle's past logs, because `robots.txt` asks automated tools not to. Read them in a browser.
- Switching to the ghost a message names, and connecting through a proxy.

## Where the spec and the official client differ

- **Connecting:** the spec shows `POST /`; client 2.75 sends `POST / HTTP/1.0`. This uses the second.
- **Joining channels:** the spec says `Entry: name`; client 2.75 sends `Ch1: name`. This uses the first, and tries the second once if the server doesn't confirm.

## Picture credit

The Mac icon is cropped from a plate in *Illustriertes Prachtwerk sämtlicher Taubenrassen* (1906), credited to Anton Schöner. It's listed as public domain by the [Public Domain Image Archive](https://pdimagearchive.org/images/ef2c5c18-5fe0-4dfc-b745-7d231ec30da8).

The Windows icon is "Cloud in a Bottle" from [selfh.st/icons](https://selfh.st/icons/), licensed [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). It's unchanged apart from being resized. `windows\build.bat icon` makes `hato.ico` from `icon.svg`.

## License

[MIT](LICENSE). It covers this code only, not the icons. Messages sent through Bottle belong to their authors.
