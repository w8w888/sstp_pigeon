# Hato Manual

Hato connects your Mac or Windows PC to [SSTP Bottle](http://bottle.mikage.to/), where people send short, anonymous scenes for desktop ghosts to perform. It's unofficial, and isn't connected with Bottle's administrators.

This manual covers both versions. They work the same way, and it says so where they differ.

## Getting started

1. Open Hato and click **Get Started…** at the bottom left, then **Get My ID**. This is your anonymous ID, and Hato saves it for you. You only do this once.
2. When the status says **Connected**, tick one or more channels in the sidebar.
3. Wait for messages. It can be quiet for hours.

**If you already use Hato on another computer, don't get a second ID.** See **Moving your ID** to bring yours over.

To see messages performed, also run a ghost program, such as [Utatane](https://github.com/opera7133/Utatane) on a Mac or [SSP](http://ssp.shillest.net/) on Windows. Without one, messages still appear in Hato.

It's a good idea to read for a while before sending anything.

## Channels

- **Tick a channel** to join it, or untick it to leave. Hato rejoins your channels next time.
- **Click a channel's name** to see only its messages. Click **All** to see everything again.
- **Read-only** channels, such as site updates, can't be sent to.

The number beside a channel is how many people are there.

## Reading messages

Bubbles on the left are the main character. Bubbles on the right are the partner. If a message says "for" and a name, it was written with that ghost in mind.

Under each message:

- **Play** has your ghost perform it again.
- **Reply** sets the channel and ghost to match, so you can write back. Your reply goes to everyone in the channel, not just to the author.
- **Copy Script** copies the message as a script.
- **Vote** says you enjoyed it. **Agree** is a lighter "me too". Both count right away and can't be undone.

If a message has a link, Hato shows you the address and the site it really goes to, and asks before opening it.

At the top of the window, search looks through everything in your log, or just the channel you're viewing. **Show Older Messages** appears at the top of a long list.

## Your ghost

By default, your ghost performs every message as it arrives. In Settings, you can choose:

- **Every message**
- **Only messages written for it**, which skips messages for other ghosts and ones that don't name a ghost
- **Nothing**, which just shows messages in Hato

Settings is in the Hato menu on a Mac, and in the File menu on Windows.

Some messages ask for poses your ghost doesn't have. Hato leaves those out, so your ghost says the words without changing pose.

If several messages are waiting to be performed, click **Skip Queue** (the triangle with a line, near the search box) to drop them. They stay in your log.

## Writing a message

1. Choose a channel under **To**. Only channels you've joined and can send to are listed.
2. In **For ghost**, type the name of the main character you're writing for, or leave it empty for the channel's usual ghost.
3. Write the first line. Choose who says it: **Main** or **Partner**.
4. Click **Add Line** for the next one.

The number beside each speaker is the face they make. Faces vary between ghosts, but these are common:

- 0 is normal, 2 is surprised, 4 is troubled, 5 is smiling and 7 is angry.
- 10 is the partner's normal face.

Click **Try on My Ghost** to see it performed on your computer only. Nothing is sent.

Your draft is saved as you write, so you can quit and come back to it.

## Sending

Click **Send…** to see a preview, then **Send** to confirm, or **Keep Editing** to go back. Pressing Return or Enter won't send.

**A sent message is public and permanent.** It goes to everyone in the channel and into Bottle's public log, and it can't be taken back. Your name isn't shown.

Good to know:

- Emoji and some accented letters can't be sent, because Bottle uses an older Japanese text format.
- The longest message Hato will send is 5,000 bytes, or about 2,500 Japanese characters. Most are much shorter.
- You can't send the same message to the same channel twice within 5 minutes.
- If Hato says a message "may or may not have been sent", wait to see if it appears before trying again. Hato never resends anything by itself.

To reuse something you've sent, find it under **Sent by You** and click **Edit Again**.

## Writing a script

Click **Script** to write SakuraScript, the language ghosts use. Hato tells you if something isn't allowed. The useful tags are:

- `\h` and `\u` switch to the main character or the partner.
- `\s[5]` changes the face, here to number 5.
- `\n` starts a new line, and `\n[half]` adds half a line of space.
- `\w1` to `\w9` pause, from very short to about half a second.
- `\c` clears the speech balloon.
- `\_q` shows text all at once. Use it again to go back to normal.
- `\_s` makes both characters speak together. Use it again to stop.
- `\URL[http://example.com/]` offers a link. Only one is allowed, and it must start with `http://`.
- `%username` becomes the reader's name, as their ghost knows it.
- `\\` writes a backslash. On Windows it can look like a yen sign.

Start with `\t`, which asks the ghost not to be interrupted, and end with `\e`. Hato adds the `\e` if you forget.

Click **Dialogue** to switch back. If the script uses something dialogue lines can't hold, such as a link, it stays a script so nothing is lost.

## Flagged words

In Settings, list words or names to watch for, one per line. The list starts empty. Messages that mention one turn yellow and are collected under **Flagged**.

Hato plays a sound when one arrives. If you're in another app, you also get a notification, and a count on the Dock icon or taskbar button. Notices from Bottle's administrators alert you the same way.

On a Mac, macOS asks the first time whether Hato may show notifications. You can change your answer in System Settings, under Notifications.

Only new messages are flagged, not ones already in your log.

## Your log

Hato keeps every message it receives and sends, on this computer only.

- **Export** (the arrow beside the search box) saves the log as a file you can open in a spreadsheet.
- **Persistent logs**, in Settings, keeps messages after you quit. When it's off, new messages are forgotten when you quit. Ones already saved stay until you delete the log.
- **Delete the Log…**, in Settings, erases every message saved on this computer. It doesn't affect Bottle's public log.

Messages belong to the people who wrote them, so please don't repost them.

## Staying connected

- **Closing the window** keeps Hato connected. To bring it back, click Hato's icon in the Dock on a Mac, or near the clock on Windows. Windows may keep it behind the small arrow there.
- **Quitting** disconnects you, so leave Hato running if you don't want to miss anything. On Windows, quit with **Exit and Disconnect** in the File menu, or right-click the icon near the clock.
- **If the connection drops**, Hato tries again after about a minute, then waits longer each time. Click **Try Now** to try sooner.
- **While connected**, Hato keeps your computer awake, though the screen can turn off. You can change this in Settings. Closing a laptop's lid still puts it to sleep.

To choose when to connect, turn off **Connect when Hato opens** in Settings.

## If something goes wrong

- **My ghost doesn't perform anything.** Check that your ghost program is running, that it accepts SSTP messages on port 9801, and that Settings isn't set to **Nothing**. Then click **Play** on a message.
- **It says the ghost isn't responding.** Your ghost program is open but stuck. If it's showing an error box, click **OK** on it. If that doesn't help, quit the ghost program and open it again.
- **It says Stopped.** The reason is shown below the status. Click **Connect** to try again.
- **It says another copy of Hato is already connected.** It may still be closing from last time, so wait a moment and click **Connect**. If the Mac's Terminal version is running, press Control-C there first.
- **I can't get an ID.** Bottle does maintenance from about 4 to 5 a.m. Japan time on the 4th of each month. Try again later.
- **Send… is gray.** Join a channel that isn't read-only, and check the message below what you've written.
- **No notifications appear.** They're only shown when you're in another app. Also check that Do Not Disturb is off, and that Hato is allowed: on a Mac, in System Settings, under Notifications; on Windows, in Settings, under System > Notifications.
- **Your computer won't open Hato.** It isn't signed by a company, so both systems warn you about a downloaded copy. On a Mac, try to open it once, then go to System Settings > Privacy & Security and click **Open Anyway**. On Windows, click **More info**, then **Run anyway**.

If you're still stuck, [report a problem](https://github.com/w8w888/sstp_pigeon/issues). Reports are public, so never include your ID.

## Your ID

Bottle knows you only by your anonymous ID, and asks each person to keep one for good. **Treat it like a password.** Don't share it, and don't delete it.

To see it, open Settings and click **Show** under **Your ID**. **Copy** puts it on this computer's clipboard. It's hidden again when you close Settings.

You can't see anyone else's ID, and they can't see yours. Messages on Bottle are anonymous.

## Moving your ID

You can use the same ID on another Mac or PC. Both need Hato 1.1 or later.

1. On the computer that has your ID, choose **Export ID…** in the File menu, and save the file.
2. Bring the file to the other computer, on a USB drive for example. Don't post it or send it to anyone.
3. Quit Hato on the first computer.
4. On the other computer, choose **Import ID…** in the File menu, and pick the file. Then click **Connect**.
5. Delete the file from both computers and the drive.

Use your ID on only one computer at a time, because Bottle allows one connection per ID.

**If the other computer already has a different ID**, Hato asks before replacing it. The old one is kept in the folder below, with a name starting `luid-replaced`.

**Only your ID moves.** Your log stays where it is, because [messages belong to the people who wrote them](http://bottle.mikage.to/doc/start.html), and Bottle asks that logs aren't passed around. Your settings and channels stay too, so choose those again.

Hato keeps your ID, settings and log in this folder:

- On a Mac: `~/Library/Application Support/Bottle Receiver`
- On Windows: `%LOCALAPPDATA%\Hato` (to open it, press Windows+R, paste that and press Enter)

## Staying safe

Anyone can write on Bottle, so Hato treats every message as untrusted. It only passes along the tags Bottle allows, which can't open websites, run programs or change your files.

**Bottle's connection isn't encrypted.** Someone on the same network, such as public Wi-Fi, could read messages, copy your ID or fake messages. Hato can't change that, so use a network you trust.

## Being a good guest

- Don't send anything offensive. Real people read every message.
- Connect, send and vote yourself. Bottle asks automated tools to stay away, so don't let a script or an AI assistant do it for you.

## Keyboard shortcuts

The Mac's is first, then Windows'.

- **⌘F** or **Ctrl+F** searches the log, or this manual if it's in front.
- **⌘E** or **Ctrl+E** exports the log.
- **⌘,** or **Ctrl+,** opens Settings.
- **⌘?** or **F1** opens this manual.
- **⌃⌘S** or **Ctrl+B** shows or hides the sidebar.
- **⌃⌘F** or **F11** switches full screen on or off.
- **⌘W** or **Ctrl+W** closes the window and stays connected.
- **⌘Q** or **Ctrl+Q** quits and disconnects.
- **Tab** moves to the next box while writing.
- **Space**, on Windows, ticks or unticks the channel you've selected.
