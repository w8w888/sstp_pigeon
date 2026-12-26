// Drives the real window against pretend_core.py, without showing it. Built by check.sh.
import AppKit

@main struct Check {
    static var bad = 0, done = false
    @MainActor static func main() async {
        let here = URL(fileURLWithPath: CommandLine.arguments[1]), pictures = CommandLine.arguments[2]
        atexit { if !Check.done { print("FAIL  the check stopped early"); fflush(stdout); _exit(1) } }
        NSApplication.shared.setActivationPolicy(.prohibited)
        let c = Controller(coreFile: here.appendingPathComponent("tests/pretend_core.py"), manualFile: here.appendingPathComponent("MANUAL.md"))
        var alerts: [(title: String, text: String, view: String)] = []
        c.alert = { alerts.append(($0, $1, $2)) }       // notifications wait here too
        c.start()
        let ui = c.ui!, list = ui.list, compose = ui.compose, side = ui.sidebar
        var asked: NSAlert?, answered: (Interface.Answer) -> Void = { _ in }, panels: [String] = []
        ui.present = { asked = $0; answered = $1 }      // questions wait here instead of appearing
        ui.saveID = { panels.append("save") }; ui.openID = { panels.append("open") }
        func answer(_ yes: Bool) { answered(yes ? .yes : .no) }
        ui.window.setContentSize(NSSize(width: 1000, height: 720))

        func until(_ name: String, _ test: () -> Bool) async {
            for _ in 0..<100 {
                ui.window.layoutIfNeeded()
                if test() { print("ok    " + name); return }
                try? await Task.sleep(nanoseconds: 60_000_000)
            }
            bad += 1; print("FAIL  " + name)
        }
        func picture(_ name: String, of window: NSWindow? = nil, dark: Bool = false) async {
            let w = window ?? ui.window
            w.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            try? await Task.sleep(nanoseconds: 300_000_000)
            w.layoutIfNeeded()
            guard let v = w.contentView, let r = v.bitmapImageRepForCachingDisplay(in: v.bounds) else { return print("no picture") }
            w.effectiveAppearance.performAsCurrentDrawingAppearance {
                NSGraphicsContext.saveGraphicsState()
                NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: r)
                NSColor.windowBackgroundColor.setFill(); v.bounds.fill()
                NSGraphicsContext.restoreGraphicsState()
                v.cacheDisplay(in: v.bounds, to: r)
            }
            try? r.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: pictures + "/" + name + ".png"))
        }
        func words(_ v: NSView) -> String { (v is NSTextField ? (v as! NSTextField).stringValue + "\n" : v is NSButton ? (v as! NSButton).title + "\n" : "") + v.subviews.map(words).joined() }
        func cards() -> [Card] { list.rows.compactMap { if case .card(let id) = $0 { return list.card(id) } else { return nil } } }
        func shown() -> String { cards().map(words).joined() }
        func fitting() -> Bool {
            list.rows.indices.allSatisfy { i in
                guard case .card(let id) = list.rows[i], let k = list.card(id) else { return true }
                let r = list.table.rect(ofRow: i), room = NSRect(origin: .zero, size: r.size)
                return abs(r.height - k.fit(r.width)) < 0.5 && k.subviews.allSatisfy { room.contains($0.frame) }
            }
        }
        func sent() -> [Card] { cards().filter { $0.message.kind == "sent" } }
        func type(_ s: String, _ b: TextBox) { b.text.selectAll(nil); b.text.insertText(s, replacementRange: b.text.selectedRange()) }
        func press(_ b: NSButton) { if b.isEnabled { b.performClick(nil) } else { print("  can't press “\(b.title)”: it's off") } }
        func open() -> [String] { compose.to.itemArray.compactMap { $0.representedObject as? String } }
        func choose(_ view: String) { side.table.selectRowIndexes([side.items.firstIndex(of: .view(view))!], byExtendingSelection: false) }

        await until("connects by itself") { side.state.stringValue == "Connected" }
        await until("four messages shown") { cards().count == 4 }
        await until("people count") { side.why.stringValue.hasPrefix("88") }
        await until("vote count") { shown().contains("Vote 3") }
        await until("message text stays plain text") { shown().contains("<img src=x onerror=alert(1)><b>太字</b>") }
        await until("mention is flagged") { cards().filter { $0.message.watch }.count == 1 }
        await until("one notification, for the flagged message") { alerts.count == 1 && alerts[0].title == "Flagged message in 駅前繁華街" && alerts[0].text.contains("手紙") && alerts[0].view == "watch" }
        await until("read-only channel isn't offered") { open().count == 2 && !open().contains("更新情報") }
        await until("Send is off with nothing written") { !compose.send.isEnabled }
        await until("every message fits its row") { fitting() }
        await picture("1-start")
        type("こんばんは。100%元気？", compose.rows[0].box)
        press(compose.add)
        type("おう。", compose.rows[1].box)
        compose.ghost.stringValue = "なる"
        compose.check()
        await until("Send turns on") { compose.send.isEnabled }
        await until("second line is the partner's") { compose.rows[1].line.who == 1 && compose.rows[1].line.face == 10 }
        press(compose.trying); press(compose.send)
        await until("asks before sending") { asked.map { words($0.accessoryView!) } == "こんばんは。100%元気？\nおう。\n" && asked!.informativeText.contains("written for なる") }
        await until("Return doesn't send") { asked!.buttons[0].keyEquivalent == "" && asked!.buttons[1].title == "Keep Editing" }
        await picture("2-writing")
        if let a = asked { a.layout(); await picture("3-confirm", of: a.window) }
        answer(false)
        await until("cancel keeps the draft and sends nothing") { sent().isEmpty && !compose.sending && compose.rows[0].line.text.hasPrefix("こんばんは") }
        press(compose.send); answer(true)
        await until("sent, logged, reach shown") { sent().count == 1 && words(sent()[0]).contains("sent to 42") }
        await until("draft cleared after sending") { compose.rows.count == 1 && compose.rows[0].box.string.isEmpty }
        await until("own message can be voted on once back") { sent().first?.right.first?.title.hasPrefix("Vote") == true }
        press(cards()[0].right[0])
        await until("vote") { words(cards()[0]).contains("Voted 4") && !cards()[0].right[0].isEnabled }
        compose.kind.selectedSegment = 1; compose.kindChanged()
        type("\\h見て\\![open,x]\\e", compose.script)
        await until("forbidden tag explained") { compose.verdict.stringValue.contains("allow this tag") && !compose.send.isEnabled }
        await picture("4-script-dark", dark: true)
        await until("list stays at the newest message") { list.atEnd }
        type("\\h見て\\URL[http://a.jp/]\\e", compose.script)
        compose.kind.selectedSegment = 0; compose.kindChanged()
        await until("script with a link stays a script") { !compose.script.isHidden && compose.kind.selectedSegment == 1 && ui.toast.text.contains("URL") }
        type("\\hあ\\uい\\e", compose.script)
        compose.kind.selectedSegment = 0; compose.kindChanged()
        await until("plain script becomes dialogue") { compose.rows.count == 2 && compose.rows[1].box.string == "い" && compose.script.isHidden }
        press(cards()[1].subviews.compactMap { $0 as? Button }.first { $0.title.hasPrefix("http") }!)
        await until("asks before opening a link") { asked!.messageText.contains("link to example.com?") && asked!.informativeText.contains("http://example.com/") }
        answer(false)
        ui.search.searchField.stringValue = "こたつ"; ui.searched()
        await until("search") { cards().count == 1 }
        ui.search.searchField.stringValue = ""; ui.searched(); choose("watch")
        await until("flagged view") { cards().count == 1 && cards()[0].message.watch }
        choose("all")
        await until("back to all") { cards().count == 5 }
        func channel(_ name: String) { side.table.selectRowIndexes([side.items.firstIndex { if case .channel(let x) = $0 { return x.name == name }; return false }!], byExtendingSelection: false) }
        func arrive(_ id: Int, _ where: String) { ui.receive(["event": "entry", "new": true, "item": ["id": id, "at": 1_900_000_000.0, "kind": "message", "mid": "y\(id)", "channel": `where`, "text": "やあ", "script": ""]]) }
        channel("学園街")
        await until("clicking a channel shows only its messages") { cards().map { $0.message.channel } == ["学園街"] }
        await until("a short list starts below the toolbar") { list.contentInsets.top > 20 && list.contentView.bounds.minY == -list.contentInsets.top }
        arrive(9001, "駅前繁華街"); arrive(9002, "学園街")
        await until("only that channel's new messages are added") { cards().map { $0.message.id }.contains(9002) && cards().count == 2 }
        ui.search.searchField.stringValue = "こたつ"; ui.searched()
        await until("search stays inside the channel") { cards().isEmpty && !list.empty.isHidden }
        ui.open("watch")
        await until("a clicked notification opens Flagged") { cards().count == 1 && cards()[0].message.watch && ui.search.searchField.stringValue.isEmpty }
        choose("all")
        await until("all messages again") { cards().count == 5 }
        let ticks = side.items.indices.compactMap { (side.table.view(atColumn: 0, row: $0, makeIfNecessary: true)?.subviews.first as? NSStackView)?.views.first as? NSButton }
        press(ticks[1])
        await until("leaving a channel") { open() == ["駅前繁華街"] }
        press(ui.settings.ticks["persist"]!)
        ui.settings.play.selectItem(at: 1); ui.settings.play.sendAction(ui.settings.play.action, to: ui.settings.play.target)
        await until("settings saved") { ui.options["play"] as? String == "own" }
        await until("persistent logs off, messages still shown") { ui.options["persist"] as? Bool == false && cards().count == 5 }
        type("手紙\n\n こたつ ", ui.settings.words); ui.settings.saveWords()
        await until("flagged words saved") { ui.options["watch"] as? [String] == ["手紙", "こたつ"] }
        await picture("5-settings", of: ui.settings)
        let own = ui.settings
        await until("your ID starts hidden") { own.id.stringValue.hasPrefix("••") && !own.copyID.isEnabled }
        press(own.showID)
        await until("shows your ID when asked") { own.id.stringValue.hasPrefix("abc123") && own.copyID.isEnabled && own.showID.title == "Hide" }
        await picture("5b-settings-id", of: own)
        await until("Settings fits a small screen") { own.frame.height < 780 }
        press(own.showID)
        await until("hides it again") { own.id.stringValue.hasPrefix("••") && !own.copyID.isEnabled }
        press(own.showID)
        await until("shows it twice") { own.id.stringValue.hasPrefix("abc123") }
        own.windowWillClose(Notification(name: NSWindow.willCloseNotification))
        await until("closing Settings hides it") { own.id.stringValue.hasPrefix("••") }
        ui.receive(["event": "id", "id": "late"])
        await until("an answer after closing stays hidden") { own.id.stringValue.hasPrefix("••") }
        press(ui.settings.wipe)
        await until("asks before deleting the log") { asked!.messageText.contains("Delete") && asked!.buttons[0].keyEquivalent == "" }
        answer(false)
        channel("学園街")
        press(side.connect)
        await until("disconnects") { side.state.stringValue == "Not connected" && !compose.send.isEnabled }
        await until("channels stay readable while disconnected") { cards().map { $0.message.channel } == ["学園街"] && !words(side.table).contains("here") }
        choose("all")
        await until("all messages while disconnected") { cards().count == 5 }
        press(own.moveOut)
        await until("exporting your ID warns you first") { asked!.messageText.contains("Save your ID") && asked!.informativeText.contains("don't share it") && panels.isEmpty }
        answer(true)
        await until("then asks where to save it") { panels == ["save"] }
        press(own.bringIn)
        await until("importing asks for the file") { panels == ["save", "open"] }
        let file = URL(fileURLWithPath: pictures).appendingPathComponent("My ID.pigeonid")
        try? FileManager.default.removeItem(at: file)
        c.tell(["do": "export_id", "path": file.path])
        await until("saves the ID in a file") { ui.toast.text.contains("Saved your ID") && ((try? String(contentsOf: file, encoding: .utf8)) ?? "").contains("ID: abc123") }
        try? "Pigeon ID, version 1\n\nID: \(String(repeating: "zyx987.", count: 9))\n".write(to: file, atomically: true, encoding: .utf8)
        c.tell(["do": "import_id", "path": file.path])
        await until("asks before replacing an ID") { asked!.messageText.contains("Replace the ID") && asked!.buttons[0].keyEquivalent == "" }
        answer(true)
        await until("replaces it, and stays disconnected") { ui.toast.text.contains("Your ID is ready") && side.state.stringValue == "Not connected" }
        press(own.showID)
        await until("Settings shows the new one") { own.id.stringValue.hasPrefix("zyx987") }
        own.windowWillClose(Notification(name: NSWindow.willCloseNotification))
        try? FileManager.default.removeItem(at: file)
        press(ui.settings.ticks["notify"]!)
        await until("notifications can be turned off") { ui.options["notify"] as? Bool == false && !c.notify }
        ui.window.setContentSize(NSSize(width: 800, height: 560))
        await until("still at the newest message when made smaller") { list.atEnd }
        await picture("6-small")
        let help = NSApp.helpMenu!.items[0], manual = c.manual, source = try! String(contentsOf: c.manualFile, encoding: .utf8)
        manual.layoutIfNeeded()
        await until("the manual is in the Help menu") { help.title == "Pigeon Manual" && help.target === c && help.action == #selector(Controller.help) }
        await until("the manual shows every section, without Markdown marks") {
            manual.sections.map { $0.name } == source.components(separatedBy: "\n").filter { $0.hasPrefix("## ") }.map { String($0.dropFirst(3)) }
                && !manual.text.string.contains("**") && !manual.text.string.contains("`") && !manual.text.string.contains("](") && !manual.text.string.contains("#")
        }
        await until("tags in the manual keep their backslashes") { manual.text.string.contains("\\h and \\u switch") && manual.text.string.contains("\\\\ writes a backslash") }
        await until("the manual opens at the top") { manual.scroll.contentInsets.top > 20 && manual.scroll.contentView.bounds.minY == -manual.scroll.contentInsets.top && manual.table.selectedRow == 0 }
        await picture("8-manual", of: manual)
        manual.table.selectRowIndexes([5], byExtendingSelection: false)
        await until("choosing a section goes to it") { manual.scroll.contentView.bounds.minY > 500 && manual.table.selectedRow == 5 }
        manual.scroll.contentView.scroll(to: NSPoint(x: 0, y: -manual.scroll.contentInsets.top)); manual.scroll.reflectScrolledClipView(manual.scroll.contentView)
        await until("scrolling marks the section you're in") { manual.table.selectedRow == 0 }

        ui.receive(["event": "state", "status": "needs_id", "text": ""])
        press(side.connect)
        await until("first time: offers to get an ID, or bring one") { side.connect.title == "Get Started…" && asked!.messageText.contains("Get an anonymous ID") && asked!.buttons.map { $0.title } == ["Get My ID", "Not Now", "Import My ID…"] }
        if let a = asked { a.layout(); await picture("9-first-time", of: a.window) }
        answered(.other)
        await until("bringing one asks for the file") { panels == ["save", "open", "open"] }

        // A long log, made up here
        func made(_ i: Int) -> [String: Any] {
            ["id": i, "at": 1_700_000_000.0 + Double(i) * 600, "kind": "message", "mid": "x\(i)", "channel": "学園街", "script": "\\hx\\e",
             "rows": [["who": i % 2, "face": 0, "text": String(repeating: "長い話です。", count: i % 40 + 1)]]]
        }
        func top() -> CGFloat { list.contentView.bounds.minY }
        let began = Date()
        ui.receive(["event": "page", "items": (1001...1100).map(made), "more": true])
        ui.window.layoutIfNeeded()
        let took = Date().timeIntervalSince(began)
        await until("100 messages open quickly, at the newest") { took < 1 && list.atEnd && cards().count == 100 }
        ui.window.setContentSize(NSSize(width: 1100, height: 700))
        await until("long messages fit after resizing") { fitting() && list.atEnd }
        list.contentView.scroll(to: NSPoint(x: 0, y: 2000)); list.reflectScrolledClipView(list.contentView)
        ui.receive(["event": "entry", "item": made(1101), "new": true])
        await until("a new message doesn't move you while reading back") { abs(top() - 2000) < 1 && cards().count == 101 }
        let gap = list.table.frame.height - top()
        ui.receive(["event": "page", "items": (901...1000).map(made), "more": false, "before": 1001])
        await until("older messages load without losing your place") { cards().count == 201 && abs(list.table.frame.height - top() - gap) < 1 }
        await until("all 201 still fit") { fitting() }
        await picture("7-long")
        c.ui.flush()
        try? c.toCore?.close(); c.core?.waitUntilExit()
        print(bad == 0 ? "All window checks passed." : "\(bad) window checks FAILED.")
        done = true
        exit(bad == 0 ? 0 : 1)
    }
}
