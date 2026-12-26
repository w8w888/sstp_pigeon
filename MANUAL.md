# Pigeon Manual

Pigeon connects your Mac to [SSTP Bottle](http://bottle.mikage.to/), where people send short, anonymous scenes for desktop ghosts to perform. It's unofficial, and isn't connected with Bottle's administrators.

## Getting started

1. Open Pigeon and click **Get Started…** at the bottom left, then **Get My ID**. This is your anonymous ID, and Pigeon saves it for you. You only do this once.
2. When the status says **Connected**, tick one or more channels in the sidebar.
3. Wait for messages. It can be quiet for hours.

To see messages performed, also run a ghost program on your Mac, such as [Utatane](https://github.com/opera7133/Utatane). Without one, messages still appear in Pigeon.

It's a good idea to read for a while before sending anything.

## Channels

- **Tick a channel** to join it, or untick it to leave. Pigeon rejoins your channels next time.
- **Click a channel's row** to see only its messages. Click **All** to see everything again.
- **Read-only** channels, such as site updates, can't be sent to.

The number beside a channel is how many people are there.

## Reading messages

Bubbles on the left are the main character. Bubbles on the right are the partner. If a message says "for" and a name, it was written with that ghost in mind.

Under each message:

- **Play** has your ghost perform it again.
- **Reply** sets the channel and ghost to match, so you can write back. Your reply goes to everyone in the channel, not just to the author.
- **Copy Script** copies the message as a script.
- **Vote** says you enjoyed it. **Agree** is a lighter "me too". Both count right away and can't be undone.

If a message has a link, Pigeon shows you the address and the site it really goes to, and asks before opening it.

At the top of the window, search looks through everything in your log, or just the channel you're viewing. **Show Older Messages** appears at the top of a long list.

## Your ghost

By default, your ghost performs every message as it arrives. In Settings (in the Pigeon menu), you can choose:

- **Every message**
- **Only messages written for it**, which skips messages for other ghosts and ones that don't name a ghost
- **Nothing**, which just shows messages in Pigeon

Some messages ask for poses your ghost doesn't have. Pigeon leaves those out, so your ghost says the words without changing pose.

If several messages are waiting to be performed, click **Skip Queue** (the arrow with a line) in the toolbar to drop them. They stay in your log.

## Writing a message

1. Choose a channel in the **To** menu. Only channels you've joined and can send to are listed.
2. In **For ghost**, type the name of the main character you're writing for, or leave it empty for the channel's usual ghost.
3. Write the first line. Choose who says it: **Main** or **Partner**.
4. Click **Add Line** for the next one.

The number beside each speaker is the face they make. Faces vary between ghosts, but these are common:

- 0 is normal, 2 is surprised, 4 is troubled, 5 is smiling and 7 is angry.
- 10 is the partner's normal face.

Click **Try on My Ghost** to see it performed on your Mac only. Nothing is sent.

Your draft is saved as you write, so you can quit and come back to it.

## Sending

Click **Send…** to see a preview, then **Send** to confirm, or **Keep Editing** to go back. Pressing Return won't send.

**A sent message is public and permanent.** It goes to everyone in the channel and into Bottle's public log, and it can't be taken back. Your name isn't shown.

Good to know:

- Emoji and some accented letters can't be sent, because Bottle uses an older Japanese text format.
- The longest message Pigeon will send is 5,000 bytes, or about 2,500 Japanese characters. Most are much shorter.
- You can't send the same message to the same channel twice within 5 minutes.
- If Pigeon says a message "may or may not have been sent", wait to see if it appears before trying again. Pigeon never resends anything by itself.

To reuse something you've sent, find it under **Sent by You** and click **Edit Again**.

## Writing a script

Click **Script** to write SakuraScript, the language ghosts use. Pigeon tells you if something isn't allowed. The useful tags are:

- `\h` and `\u` switch to the main character or the partner.
- `\s[5]` changes the face, here to number 5.
- `\n` starts a new line, and `\n[half]` adds half a line of space.
- `\w1` to `\w9` pause, from very short to about half a second.
- `\c` clears the speech balloon.
- `\_q` shows text all at once. Use it again to go back to normal.
- `\_s` makes both characters speak together. Use it again to stop.
- `\URL[http://example.com/]` offers a link. Only one is allowed, and it must start with `http://`.
- `%username` becomes the reader's name, as their ghost knows it.
- `\\` writes a backslash.

Start with `\t`, which asks the ghost not to be interrupted, and end with `\e`. Pigeon adds the `\e` if you forget.

Click **Dialogue** to switch back. If the script uses something dialogue lines can't hold, such as a link, it stays a script so nothing is lost.

## Flagged words

In Settings, list words or names to watch for, one per line. The list starts empty. Messages that mention one turn yellow and are collected under **Flagged**.

Pigeon plays a sound when one arrives. If you're in another app, you also get a notification and a count on the Dock icon. Notices from Bottle's administrators alert you the same way.

The first time, macOS asks whether Pigeon may show notifications. You can change your answer in System Settings, under Notifications.

Only new messages are flagged, not ones already in your log.

## Your log

Pigeon keeps every message it receives and sends, on this Mac only.

- **Export** (the box with an arrow) saves the log as a file you can open in a spreadsheet.
- **Persistent logs**, in Settings, keeps messages after you quit. When it's off, new messages are forgotten when you quit. Ones already saved stay until you delete the log.
- **Delete the Log…**, in Settings, erases every message saved on this Mac. It doesn't affect Bottle's public log.

Messages belong to the people who wrote them, so please don't repost them.

## Staying connected

- **Closing the window** keeps Pigeon connected. Click its Dock icon to bring the window back.
- **Quitting** disconnects you, so leave Pigeon running if you don't want to miss anything.
- **If the connection drops**, Pigeon tries again after about a minute, then waits longer each time. Click **Try Now** to try sooner.
- **While connected**, Pigeon keeps your Mac awake. You can turn this off in Settings. Closing the lid still puts it to sleep.

To choose when to connect, turn off **Connect when the app opens** in Settings.

## If something goes wrong

- **My ghost doesn't perform anything.** Check that your ghost program is running, that it accepts SSTP messages on port 9801, and that Settings isn't set to **Nothing**. Then click **Play** on a message.
- **It says the ghost isn't responding.** Your ghost program is open but stuck. If it's showing an error box, click **OK** on it. If that doesn't help, quit the ghost program and open it again.
- **It says Stopped.** The reason is shown below the status. Click **Connect** to try again.
- **It says Pigeon is already connected in another window.** The Terminal version is running. Press Control-C there first.
- **I can't get an ID.** Bottle does maintenance from about 4 to 5 a.m. Japan time on the 4th of each month. Try again later.
- **Send… is gray.** Join a channel that isn't read-only, and check the message below what you've written.
- **No notifications appear.** They're only shown when you're in another app. Also check System Settings, under Notifications.

If you're still stuck, [report a problem](https://github.com/w8w888/sstp_pigeon/issues). Reports are public, so never include your ID.

## Your ID

Bottle knows you only by your anonymous ID, and asks each person to keep one for good. **Treat it like a password.** Don't share it, and don't delete it.

To see it, open Settings and click **Show** next to **Your ID**. **Copy** puts it on this Mac's clipboard. It's hidden again when you close Settings.

You can't see anyone else's ID, and they can't see yours. Messages on Bottle are anonymous.

It's kept with your settings and log in this folder:

`~/Library/Application Support/Bottle Receiver`

To move to a new Mac, quit Pigeon and copy that folder to the same place there. Use Pigeon on only one Mac at a time, because Bottle allows one connection per ID.

## Staying safe

Anyone can write on Bottle, so Pigeon treats every message as untrusted. It only passes along the tags Bottle allows, which can't open websites, run programs or change your files.

**Bottle's connection isn't encrypted.** Someone on the same network, such as public Wi-Fi, could read messages, copy your ID or fake messages. Pigeon can't change that, so use a network you trust.

## Being a good guest

- Don't send anything offensive. Real people read every message.
- Connect, send and vote yourself. Bottle asks automated tools to stay away, so don't let a script or an AI assistant do it for you.

## Keyboard shortcuts

- **⌘F** searches the log, or this manual if it's in front.
- **⌘E** exports the log.
- **⌘,** opens Settings.
- **⌘?** opens this manual.
- **⌃⌘S** shows or hides the sidebar.
- **⌘W** closes the window and stays connected.
- **⌘Q** quits and disconnects.
- **Tab** moves to the next box while writing.
