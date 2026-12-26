// The window: a sidebar, the messages, and a place to write. It draws what bottle_core.py reports and sends it commands.
import AppKit

func pinned(_ v: NSView, in box: NSView, _ i: NSEdgeInsets = NSEdgeInsets()) {
    v.translatesAutoresizingMaskIntoConstraints = false
    box.addSubview(v)
    NSLayoutConstraint.activate([v.topAnchor.constraint(equalTo: box.topAnchor, constant: i.top), v.bottomAnchor.constraint(equalTo: box.bottomAnchor, constant: -i.bottom),
                                 v.leadingAnchor.constraint(equalTo: box.leadingAnchor, constant: i.left), v.trailingAnchor.constraint(equalTo: box.trailingAnchor, constant: -i.right)])
}
func stack(_ way: NSUserInterfaceLayoutOrientation, _ views: [NSView], gap: CGFloat = 8) -> NSStackView {
    let s = NSStackView(views: views)
    s.orientation = way
    s.spacing = gap
    s.alignment = way == .vertical ? .leading : .centerY
    return s
}
func spacer() -> NSView {
    let v = NSView()
    v.setContentHuggingPriority(.init(1), for: .horizontal)
    v.setContentCompressionResistancePriority(.init(1), for: .horizontal)
    return v
}

// MARK: sidebar

/// A row in the sidebar. The check box and small text are only used by channels.
final class ChannelCell: NSTableCellView {
    let tick = NSButton(checkboxWithTitle: "", target: nil, action: nil), detail = label("", size: 11, color: .secondaryLabelColor)
    func show(_ c: Channel) {
        tick.title = c.name
        tick.state = c.wanted ? .on : .off
        tick.lineBreakMode = .byTruncatingTail
        tick.setAccessibilityLabel("\(c.title), \(c.detail)")
        toolTip = c.info.isEmpty ? nil : c.info
        detail.stringValue = c.detail
    }
}

final class Sidebar: NSViewController, NSTableViewDataSource, NSTableViewDelegate {
    enum Item: Equatable { case title(String), view(String), channel(Channel), hint(String) }
    static let views = [("all", "All", "tray.full"), ("watch", "Flagged", "flag"), ("sent", "Sent by You", "paperplane")]
    let table = NSTableView(), dot = NSImageView(), state = label("Starting…", weight: .semibold)
    let why = label("", size: 11, color: .secondaryLabelColor, wraps: true)
    lazy var connect = Button("Connect") { [weak self] in self?.connecting() }
    private(set) var items: [Item] = []
    private var picked = Item.view("all"), loading = false
    /// A view and a channel; one of them is always the default.
    var chosen: (String, String) -> Void = { _, _ in }, ticked: (String, Bool) -> Void = { _, _ in }, connecting: () -> Void = {}

    override func loadView() {
        view = NSView(frame: NSRect(x: 0, y: 0, width: 240, height: 700))
        table.style = .sourceList
        table.headerView = nil
        table.addTableColumn(NSTableColumn(identifier: .init("item")))
        table.dataSource = self
        table.delegate = self
        table.floatsGroupRows = false
        table.allowsEmptySelection = false
        table.setAccessibilityLabel("Messages and channels")
        let scroll = NSScrollView()
        scroll.documentView = table
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        dot.image = NSImage(systemSymbolName: "circle.fill", accessibilityDescription: nil)
        dot.symbolConfiguration = .init(pointSize: 9, weight: .regular)
        let foot = stack(.vertical, [stack(.horizontal, [dot, state], gap: 6), why, connect], gap: 6)
        foot.setCustomSpacing(10, after: why)
        why.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        let line = NSBox()
        line.boxType = .separator
        for v in [scroll, line, foot] { v.translatesAutoresizingMaskIntoConstraints = false; view.addSubview(v) }
        NSLayoutConstraint.activate([
            scroll.topAnchor.constraint(equalTo: view.topAnchor), scroll.leadingAnchor.constraint(equalTo: view.leadingAnchor), scroll.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            line.topAnchor.constraint(equalTo: scroll.bottomAnchor), line.leadingAnchor.constraint(equalTo: view.leadingAnchor, constant: 16), line.trailingAnchor.constraint(equalTo: view.trailingAnchor, constant: -16),
            foot.topAnchor.constraint(equalTo: line.bottomAnchor, constant: 12), foot.leadingAnchor.constraint(equalTo: view.leadingAnchor, constant: 18),
            foot.trailingAnchor.constraint(equalTo: view.trailingAnchor, constant: -16), foot.bottomAnchor.constraint(equalTo: view.bottomAnchor, constant: -16),
            why.widthAnchor.constraint(equalTo: foot.widthAnchor)])
    }
    func show(_ channels: [Channel], hint: String?) {
        _ = view
        var new: [Item] = [.title("Messages")] + Sidebar.views.map { .view($0.0) } + [.title("Channels")]
        if let hint { new.append(.hint(hint)) } else { new += channels.map { .channel($0) } }
        guard new != items else { return }
        let old = items
        items = new
        if old.count == new.count, zip(old, new).allSatisfy({ Sidebar.same($0, $1) }) {         // the same rows, so a click in progress isn't lost
            for (row, item) in new.enumerated() where item != old[row] {
                if case .channel(let c) = item { (table.view(atColumn: 0, row: row, makeIfNecessary: false) as? ChannelCell)?.show(c) }
            }
            return
        }
        loading = true
        table.reloadData()
        loading = false
        pick(picked)
    }
    /// Selects a view or channel, or All if it's no longer listed.
    func pick(_ i: Item) {
        let row = items.firstIndex { Sidebar.same($0, i) } ?? 1
        loading = true
        table.selectRowIndexes([row], byExtendingSelection: false)
        loading = false
        tell()
    }
    private static func same(_ a: Item, _ b: Item) -> Bool {
        if case .channel(let x) = a, case .channel(let y) = b { return x.name == y.name }
        return a == b
    }
    private func tell() {
        guard items.indices.contains(table.selectedRow) else { return }
        picked = items[table.selectedRow]
        switch picked { case .view(let id): chosen(id, ""); case .channel(let c): chosen("all", c.name); default: break }
    }
    func numberOfRows(in t: NSTableView) -> Int { items.count }
    func tableView(_ t: NSTableView, isGroupRow row: Int) -> Bool { if case .title = items[row] { return true }; return false }
    func tableView(_ t: NSTableView, shouldSelectRow row: Int) -> Bool {
        switch items[row] { case .view, .channel: return true; default: return false }
    }
    func tableView(_ t: NSTableView, heightOfRow row: Int) -> CGFloat {
        switch items[row] { case .title: return 28; case .view: return 30; case .channel: return 42; case .hint: return 26 }
    }
    func tableView(_ t: NSTableView, viewFor c: NSTableColumn?, row: Int) -> NSView? {
        let cell = ChannelCell()
        func fill(_ v: NSView) {
            v.translatesAutoresizingMaskIntoConstraints = false
            cell.addSubview(v)
            NSLayoutConstraint.activate([v.leadingAnchor.constraint(equalTo: cell.leadingAnchor, constant: 2), v.trailingAnchor.constraint(lessThanOrEqualTo: cell.trailingAnchor, constant: -2), v.centerYAnchor.constraint(equalTo: cell.centerYAnchor)])
        }
        switch items[row] {
        case .title(let s):
            let l = label(s, size: 11, weight: .semibold, color: .secondaryLabelColor); cell.textField = l; fill(l)
        case .hint(let s):
            let l = label(s, size: 12, color: .secondaryLabelColor); cell.textField = l; fill(l)
        case .view(let id):
            let v = Sidebar.views.first { $0.0 == id }!
            let i = NSImageView(image: NSImage(systemSymbolName: v.2, accessibilityDescription: nil)!), l = label(v.1)
            i.widthAnchor.constraint(equalToConstant: 20).isActive = true
            cell.imageView = i; cell.textField = l
            fill(stack(.horizontal, [i, l], gap: 6))
        case .channel(let ch):
            cell.tick.target = self
            cell.tick.action = #selector(tick(_:))
            let s = stack(.vertical, [cell.tick, cell.detail], gap: 1)
            s.setCustomSpacing(1, after: cell.tick)
            fill(s)
            cell.detail.leadingAnchor.constraint(equalTo: cell.tick.leadingAnchor, constant: 20).isActive = true
            cell.show(ch)
        }
        return cell
    }
    func tableViewSelectionDidChange(_ n: Notification) {
        if !loading { tell() }
    }
    @objc func tick(_ b: NSButton) {
        let row = table.row(for: b)
        if items.indices.contains(row), case .channel(var c) = items[row] {
            c.wanted = b.state == .on
            items[row] = .channel(c)
            ticked(c.name, c.wanted)
        }
    }
}

// MARK: writing

/// One line of dialogue: who says it, with which face, and the words.
final class LineRow: NSStackView, NSTextFieldDelegate {
    var line: Line
    let who = NSPopUpButton(), face = NSTextField(), step = NSStepper(), box: TextBox, remove: Button
    let changed: () -> Void
    init(_ l: Line, number: Int, changed: @escaping () -> Void, removed: @escaping (LineRow) -> Void) {
        line = l
        self.changed = changed
        box = TextBox("Line \(number)", least: 30, most: 110, hint: number == 1 ? "What should the ghost say?" : "")
        var gone: () -> Void = {}
        remove = Button("", symbol: "minus.circle") { gone() }
        super.init(frame: .zero)
        gone = { [weak self] in if let self { removed(self) } }
        orientation = .horizontal
        alignment = .top
        spacing = 8
        who.addItems(withTitles: ["Main", "Partner"])
        who.selectItem(at: l.who == 0 ? 0 : 1)
        who.target = self; who.action = #selector(whoChanged)
        who.setAccessibilityLabel("Who speaks")
        face.stringValue = String(l.face)
        face.delegate = self
        face.alignment = .right
        face.toolTip = "Face number. Common ones: 0 normal, 2 surprised, 4 troubled, 5 smiling, 7 angry; partner 10"
        face.setAccessibilityLabel("Face number")
        step.minValue = -1; step.maxValue = 99999; step.valueWraps = false
        step.integerValue = l.face
        step.target = self; step.action = #selector(stepped)
        step.setAccessibilityLabel("Face number")
        box.string = l.text
        box.tint = Bubble.tint(l.who)
        box.changed = { [weak self] in guard let self else { return }; self.line.text = self.box.string; self.changed() }
        remove.isBordered = false
        remove.toolTip = "Remove this line"
        remove.setAccessibilityLabel("Remove line \(number)")
        let small = stack(.horizontal, [face, step], gap: 3)
        [who, small, box, remove].forEach(addArrangedSubview)
        NSLayoutConstraint.activate([who.widthAnchor.constraint(equalToConstant: 104), face.widthAnchor.constraint(equalToConstant: 52),
                                     who.heightAnchor.constraint(equalToConstant: 30), small.heightAnchor.constraint(equalToConstant: 30), remove.heightAnchor.constraint(equalToConstant: 30)])
        box.setContentHuggingPriority(.init(1), for: .horizontal)
    }
    required init?(coder: NSCoder) { fatalError() }
    @objc func whoChanged() {
        line.who = who.indexOfSelectedItem
        line.face = line.who == 0 ? 0 : 10
        face.stringValue = String(line.face); step.integerValue = line.face
        box.tint = Bubble.tint(line.who)
        changed()
    }
    @objc private func stepped() { line.face = step.integerValue; face.stringValue = String(line.face); changed() }
    func controlTextDidChange(_ n: Notification) {
        line.face = max(-1, min(99999, Int(face.stringValue) ?? (line.who == 0 ? 0 : 10)))
        step.integerValue = line.face
        changed()
    }
    func controlTextDidEndEditing(_ n: Notification) { face.stringValue = String(line.face) }
}

final class Compose: NSViewController, NSComboBoxDelegate {
    struct Checked { var script = "", problems = ["…"], warnings: [String] = [], bytes = 0, rows: [Line] = [] }
    let to = NSPopUpButton(), ghost = NSComboBox(), kind = NSSegmentedControl(labels: ["Dialogue", "Script"], trackingMode: .selectOne, target: nil, action: nil)
    let lines = NSStackView(), scroll = NSScrollView(), script = TextBox("Script", least: 92, most: 180, code: true), verdict = label("", size: 11, color: .secondaryLabelColor, wraps: true)
    lazy var add = Button("Add Line") { [weak self] in self?.addLine() }
    lazy var clear = Button("Clear") { [weak self] in self?.wipe() }
    lazy var trying = Button("Try on My Ghost") { [weak self] in guard let self else { return }; self.core("try", self.draft.merging(["ghost": self.ghost.stringValue]) { $1 }) }
    lazy var send = Button("Send…") { [weak self] in self?.review() }
    private(set) var rows: [LineRow] = [], checked = Checked(), sending = false, scripting = false
    private var channels: [Channel] = [], wantedChannel = "", seq = 0, linesTall: NSLayoutConstraint!, checking: DispatchWorkItem?, saving: DispatchWorkItem?
    var core: (String, Dict) -> Void = { _, _ in }, ask: (NSAlert, @escaping (Bool) -> Void) -> Void = { _, _ in }, toast: (String) -> Void = { _ in }

    override func loadView() {
        view = NSView(frame: NSRect(x: 0, y: 0, width: 700, height: 220))
        to.setAccessibilityLabel("Channel to send to")
        to.target = self; to.action = #selector(toChanged)
        ghost.completes = false
        ghost.numberOfVisibleItems = 12
        ghost.delegate = self
        ghost.setAccessibilityLabel("For ghost")
        ghost.toolTip = "The main character this is written for. Leave it empty for the channel's usual ghost."
        kind.selectedSegment = 0
        kind.target = self; kind.action = #selector(kindChanged)
        kind.setAccessibilityLabel("Write as")
        lines.orientation = .vertical
        lines.alignment = .leading
        lines.spacing = 6
        let page = Flipped()
        pinned(lines, in: page)
        page.translatesAutoresizingMaskIntoConstraints = false
        scroll.documentView = page
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        script.isHidden = true
        script.changed = { [weak self] in self?.check() }
        send.bezelColor = .controlAccentColor
        send.isEnabled = false; trying.isEnabled = false
        let top = stack(.horizontal, [label("To"), to, label("For ghost"), ghost, spacer(), kind])
        top.setCustomSpacing(16, after: to)
        let foot = stack(.horizontal, [add, clear, spacer(), trying, send])
        let all = stack(.vertical, [top, scroll, script, verdict, foot], gap: 10)
        verdict.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        verdict.maximumNumberOfLines = 3
        pinned(all, in: view, NSEdgeInsets(top: 12, left: 16, bottom: 14, right: 16))
        linesTall = scroll.heightAnchor.constraint(equalToConstant: 30)
        to.setContentCompressionResistancePriority(.init(400), for: .horizontal)
        let wide = ghost.widthAnchor.constraint(equalToConstant: 160)       // the channel's name matters more when space is short
        wide.priority = .init(300)
        ghost.setContentCompressionResistancePriority(.init(1), for: .horizontal)
        ghost.setContentHuggingPriority(.init(1), for: .horizontal)
        NSLayoutConstraint.activate([linesTall, wide, ghost.widthAnchor.constraint(greaterThanOrEqualToConstant: 96), page.widthAnchor.constraint(equalTo: scroll.contentView.widthAnchor),
                                     page.topAnchor.constraint(equalTo: scroll.contentView.topAnchor), page.leadingAnchor.constraint(equalTo: scroll.contentView.leadingAnchor)]
                                    + [top, scroll, script, verdict, foot].map { $0.widthAnchor.constraint(equalTo: all.widthAnchor) })
        setRows([Line()])
        show([])
    }
    override func viewDidLayout() { super.viewDidLayout(); fitLines() }
    private func fitLines() {
        let h = min(lines.fittingSize.height, max(70, (view.window?.contentLayoutRect.height ?? 700) * 0.27))
        if h != linesTall.constant { linesTall.constant = h }
    }

    // The draft
    var draft: Dict { scripting ? ["script": script.string] : ["rows": rows.map { $0.line.dict }] }
    var channel: String { to.selectedItem?.representedObject as? String ?? "" }
    func setRows(_ new: [Line], focus: Int? = nil) {
        rows.forEach { $0.removeFromSuperview() }
        rows = (new.isEmpty ? [Line()] : new).enumerated().map { i, l in
            let r = LineRow(l, number: i + 1, changed: { [weak self] in self?.check() }, removed: { [weak self] gone in
                guard let self else { return }
                self.setRows(self.rows.filter { $0 !== gone }.map { $0.line })
                self.check()
            })
            r.box.grew = { [weak self] in self?.fitLines() }
            lines.addArrangedSubview(r)
            r.widthAnchor.constraint(equalTo: lines.widthAnchor).isActive = true
            return r
        }
        fitLines()
        if let focus, rows.indices.contains(focus) {
            view.layoutSubtreeIfNeeded()
            view.window?.makeFirstResponder(rows[focus].box.text)
            rows[focus].scrollToVisible(rows[focus].bounds)
        }
    }
    func addLine() {
        let l = rows.map { $0.line }
        setRows(l + [Line(who: l.last?.who == 0 ? 1 : 0)], focus: l.count)
        check()
    }
    func wipe() { setRows([Line()]); script.string = ""; check() }
    func restore(_ d: Dict) {
        wantedChannel = d["channel"] as? String ?? ""
        ghost.stringValue = d["ghost"] as? String ?? ""
        if let r = d["rows"] as? [Dict], !r.isEmpty { setRows(r.map { Line($0) }) }
        if d["mode"] as? String == "script" { useScript(d["script"] as? String ?? "") }
    }
    func check() {
        checked.problems = ["…"]; ready()
        checking?.cancel(); saving?.cancel()
        let c = DispatchWorkItem { [weak self] in guard let self else { return }; self.seq += 1; self.core("check", self.draft.merging(["seq": self.seq]) { $1 }) }
        let s = DispatchWorkItem { [weak self] in self?.save() }
        checking = c; saving = s
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.12, execute: c)
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.8, execute: s)
    }
    private func save() {
        saving = nil
        core("settings", ["data": ["draft": draft.merging(["mode": scripting ? "script" : "rows", "ghost": ghost.stringValue, "channel": channel]) { $1 }]])
    }
    func flush() { if let s = saving { s.cancel(); save() } }

    func ready() {
        let fine = checked.problems.isEmpty
        send.isEnabled = fine && !channel.isEmpty && !sending
        trying.isEnabled = fine
        send.title = sending ? "Sending…" : "Send…"
    }
    func got(_ e: Dict) {
        guard e["seq"] as? Int == seq else { return }
        checked = Checked(script: e["script"] as? String ?? "", problems: e["problems"] as? [String] ?? [], warnings: e["warnings"] as? [String] ?? [],
                          bytes: e["bytes"] as? Int ?? 0, rows: (e["rows"] as? [Dict] ?? []).map { Line($0) })
        let empty = checked.script.isEmpty && checked.rows.isEmpty
        if empty { tell("") }
        else if let p = checked.problems.first { tell(p, .systemRed) }
        else if let w = checked.warnings.first { tell(w, .systemOrange) }
        else { tell(scripting ? "\(checked.bytes) bytes. Ready." : "\(checked.bytes) bytes. Script: \(checked.script)") }
        ready()
    }
    private func tell(_ s: String, _ c: NSColor = .secondaryLabelColor) { verdict.stringValue = s; verdict.textColor = c }

    // Dialogue or script
    @objc func kindChanged() {
        if kind.selectedSegment == 1 { if !scripting { useScript(checked.script) } }
        else if scripting {
            kind.selectedSegment = 1                    // the answer to this switches it, unless something would be lost
            core("to_rows", ["script": script.string])
        }
    }
    func useScript(_ s: String) { script.string = s; swap(true) }
    func gotRows(_ e: Dict) {
        let lost = e["lost"] as? [String] ?? []
        if !lost.isEmpty { return toast("This stays as a script: dialogue lines can't hold \(lost.joined(separator: " ")).") }
        setRows((e["rows"] as? [Dict] ?? []).map { Line($0) })
        swap(false)
    }
    private func swap(_ s: Bool) {
        scripting = s
        kind.selectedSegment = s ? 1 : 0
        scroll.isHidden = s; add.isHidden = s; script.isHidden = !s
        check()
    }

    // Where it goes
    func show(_ new: [Channel]) {
        let old = channel.isEmpty ? wantedChannel : channel, open = new.filter { $0.open }
        channels = new
        to.removeAllItems()
        for c in open {
            let i = NSMenuItem(title: c.title, action: nil, keyEquivalent: "")
            i.representedObject = c.name
            to.menu!.addItem(i)
        }
        if open.isEmpty { to.addItem(withTitle: "Join a channel first") }
        to.isEnabled = !open.isEmpty
        if !old.isEmpty { wantedChannel = old }
        pick(old)
        hint()
        ready()
    }
    private func hint() { ghost.placeholderString = channels.first { $0.name == channel }.flatMap { $0.ghost.isEmpty ? nil : $0.ghost } ?? "the usual one" }
    func pick(_ name: String) { if let i = to.itemArray.firstIndex(where: { $0.representedObject as? String == name }) { to.selectItem(at: i); hint() } }
    @objc func toChanged() { wantedChannel = channel; hint(); check() }
    func controlTextDidChange(_ n: Notification) { check() }
    func comboBoxSelectionDidChange(_ n: Notification) { DispatchQueue.main.async { self.check() } }
    func ghosts(_ list: [String]) { ghost.removeAllItems(); ghost.addItems(withObjectValues: list) }
    func ghost(_ name: String) { if ghost.indexOfItem(withObjectValue: name) == NSNotFound { ghost.addItem(withObjectValue: name) } }

    func reply(_ m: Message) {
        pick(m.channel); ghost.stringValue = m.ghost
        view.window?.makeFirstResponder(scripting ? script.text : rows.last?.box.text)
        check()
    }
    func editAgain(_ m: Message) { ghost.stringValue = m.ghost; pick(m.channel); useScript(m.script) }

    // Sending. What was shown in the sheet is exactly what goes out.
    func review() {
        guard send.isEnabled, let c = channels.first(where: { $0.name == channel }) else { return }
        let what = checked, name = ghost.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        let a = NSAlert()
        a.messageText = "Send this to everyone?"
        var s = "To \(c.name) (\(c.users) here), written for \(name.isEmpty ? "the channel's usual ghost" + (c.ghost.isEmpty ? "" : " (\(c.ghost))") : name)."
        if c.warnpost { s += "\n\n" + (c.info.isEmpty ? "This channel asks people to check before sending." : c.info) }
        for w in what.warnings { s += "\n\n" + w }
        a.informativeText = s + "\n\nBottle is public. This goes to everyone in the channel and into Bottle's public log, and it can't be taken back. Your name isn't shown."
        let page = Flipped(), bubbles = what.rows.map { Bubble($0) }
        bubbles.forEach(page.addSubview)
        let tall = place(bubbles, x: 0, y: 0, width: 360)
        page.frame = NSRect(x: 0, y: 0, width: 360, height: tall)
        let holder = NSScrollView(frame: NSRect(x: 0, y: 0, width: 376, height: min(240, tall)))
        holder.documentView = page
        holder.drawsBackground = false
        holder.hasVerticalScroller = true
        holder.autohidesScrollers = true
        a.accessoryView = holder
        a.addButton(withTitle: "Send").keyEquivalent = ""           // Return must not send by accident
        a.addButton(withTitle: "Keep Editing").keyEquivalent = "\u{1b}"
        ask(a) { [weak self] yes in
            guard let self, yes, !self.sending else { return }
            self.sending = true
            self.ready()
            self.core("post", ["channel": c.name, "script": what.script, "ghost": name])
        }
    }
    func posted(_ e: Dict) {
        sending = false
        let s = e["text"] as? String ?? ""
        toast(s)
        if e["ok"] as? Bool == true { wipe() } else { ready(); tell(s, .systemRed) }
    }
}

// MARK: settings

/// Changes take effect right away, as in other Mac apps.
final class SettingsWindow: NSWindow, NSWindowDelegate {
    let play = NSPopUpButton(), words = TextBox("Flag messages that mention", least: 92, most: 92)
    private(set) var ticks: [String: NSButton] = [:]
    lazy var wipe = Button("Delete the Log…") { [weak self] in self?.wiping() }
    lazy var showID = Button("Show") { [weak self] in self?.toggleID() }
    lazy var copyID = Button("Copy") { [weak self] in self?.copyTheID() }
    lazy var moveOut = Button("Export ID…") { [weak self] in self?.exporting() }
    lazy var bringIn = Button("Import ID…") { [weak self] in self?.importing() }
    let id = label("", wraps: true)
    var core: (String, Dict) -> Void = { _, _ in }, wiping: () -> Void = {}, exporting: () -> Void = {}, importing: () -> Void = {}
    private var now: Dict = [:], shownID = "", askedForID = false
    static let plays = [("all", "Every message"), ("own", "Only messages written for it"), ("none", "Nothing (just show them here)")]

    init() {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 520, height: 400), styleMask: [.titled, .closable], backing: .buffered, defer: true)
        title = "Hato Settings"
        isReleasedWhenClosed = false
        delegate = self
        play.addItems(withTitles: SettingsWindow.plays.map { $0.1 })
        play.target = self; play.action = #selector(played)
        play.setAccessibilityLabel("Your ghost performs")
        words.ended = { [weak self] in self?.saveWords() }
        func tick(_ key: String, _ s: String) -> NSButton {
            let b = NSButton(checkboxWithTitle: s, target: self, action: #selector(ticked(_:)))
            b.identifier = .init(key)
            ticks[key] = b
            return b
        }
        func soft(_ s: String) -> NSTextField { let l = label(s, size: 11, color: .secondaryLabelColor, wraps: true); l.preferredMaxLayoutWidth = 320; return l }
        let logs = stack(.vertical, [tick("persist", "Persistent logs"), soft("Keeps messages on this Mac after you quit. When off, new messages are forgotten when you quit; ones already saved stay until you delete the log."), wipe], gap: 6)
        logs.setCustomSpacing(10, after: logs.arrangedSubviews[1])
        id.font = .monospacedSystemFont(ofSize: 11, weight: .regular)
        id.lineBreakMode = .byCharWrapping
        id.preferredMaxLayoutWidth = 320
        id.setAccessibilityLabel("Your ID")
        let mine = stack(.vertical, [id, stack(.horizontal, [showID, copyID], gap: 8), soft("It works like a password: anyone who has it can use Bottle as you."),
                                    stack(.horizontal, [moveOut, bringIn], gap: 8), soft("Export saves your ID in a file, as a backup or to use elsewhere. Import uses an ID you already have.")], gap: 6)
        mine.setCustomSpacing(12, after: mine.arrangedSubviews[2])
        let grid = NSGridView(views: [
            [label("Your ghost performs:"), play],
            [label("Flag messages that mention:"), stack(.vertical, [words, soft("One word or name per line.")], gap: 4)],
            [NSGridCell.emptyContentView, stack(.vertical, [tick("sound", "Play a sound when one is flagged"), tick("notify", "Show a notification when one is flagged"),
                                                            soft("macOS asks you to allow these the first time. You can change it later in System Settings, under Notifications.")], gap: 6)],
            [label("Connection:"), stack(.vertical, [tick("autoconnect", "Connect when Hato opens"), tick("awake", "Keep the Mac awake while connected"), soft("Closing the lid still puts it to sleep.")], gap: 6)],
            [label("Log:"), logs],
            [label("Your ID:"), mine]])
        grid.column(at: 0).xPlacement = .trailing
        grid.rowAlignment = .firstBaseline
        grid.rowSpacing = 16
        grid.columnSpacing = 10
        grid.row(at: 1).rowAlignment = .none
        grid.row(at: 1).yPlacement = .top
        grid.row(at: 2).topPadding = -8
        words.widthAnchor.constraint(equalToConstant: 320).isActive = true
        let box = NSView()
        pinned(grid, in: box, NSEdgeInsets(top: 22, left: 24, bottom: 24, right: 24))
        contentView = box
        got(id: "")
        center()
    }

    /// The ID stays hidden until asked for, and is forgotten again when the window closes.
    func got(id new: String) {
        let asked = askedForID
        askedForID = false
        guard asked || new.isEmpty else { return }          // it came after the window closed
        shownID = new
        id.stringValue = !new.isEmpty ? new : asked ? "You don't have one yet." : String(repeating: "•", count: 24)
        id.isSelectable = !new.isEmpty
        showID.title = new.isEmpty ? "Show" : "Hide"
        copyID.title = "Copy"
        copyID.isEnabled = !new.isEmpty
        if let v = contentView { v.layoutSubtreeIfNeeded(); setContentSize(v.fittingSize) }
    }
    private func toggleID() { if shownID.isEmpty { askedForID = true; core("show_id", [:]) } else { got(id: "") } }
    private func copyTheID() {
        let p = NSPasteboard.general
        p.prepareForNewContents(with: .currentHostOnly)             // not to your other devices
        p.setString(shownID, forType: .string)
        p.setString("", forType: .init("org.nspasteboard.ConcealedType"))      // asks clipboard managers not to keep it
        copyID.title = "Copied"
    }
    func show(_ s: Dict) {
        now = s
        play.selectItem(at: SettingsWindow.plays.firstIndex { $0.0 == s["play"] as? String } ?? 0)
        for (k, b) in ticks { b.state = s[k] as? Bool ?? true ? .on : .off }
        if firstResponder !== words.text { words.string = (s["watch"] as? [String] ?? []).joined(separator: "\n") }
    }
    @objc private func played() { core("settings", ["data": ["play": SettingsWindow.plays[play.indexOfSelectedItem].0]]) }
    @objc private func ticked(_ b: NSButton) { core("settings", ["data": [b.identifier!.rawValue: b.state == .on]]) }
    func saveWords() {
        let new = words.string.split(whereSeparator: \.isNewline).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        if !now.isEmpty, new != now["watch"] as? [String] ?? [] { now["watch"] = new; core("settings", ["data": ["watch": new]]) }
    }
    func windowWillClose(_ n: Notification) { saveWords(); makeFirstResponder(nil); askedForID = false; got(id: "") }
}

// MARK: the whole window

final class Interface: NSObject, NSToolbarDelegate {
    let window: NSWindow, sidebar = Sidebar(), list = MessageList(), compose = Compose(), toast = Toast(), settings = SettingsWindow()
    let search = NSSearchToolbarItem(itemIdentifier: .init("search")), split = NSSplitViewController()
    private let core: (String, Dict) -> Void
    private(set) var channels: [Channel] = [], state: Dict = ["status": "off"], options: Dict = [:]
    private var ticking: [String: Bool] = [:]           // clicks the core hasn't answered yet
    private var people: Int?, view = "all", channel = "", text = "", seq = 0, loaded = false, clock: Timer?
    var export: () -> Void = {}, saveID: () -> Void = {}, openID: () -> Void = {}
    enum Answer { case yes, no, other }
    /// Shows a question over the window; its buttons mean yes, no and, if there's a third, other. The window check replaces it.
    lazy var present: (NSAlert, @escaping (Answer) -> Void) -> Void = { [weak self] a, done in
        guard let w = self?.window else { return }
        w.makeKeyAndOrderFront(nil)
        a.beginSheetModal(for: w) { r in
            let answer: Answer = r == .alertFirstButtonReturn ? .yes : r == .alertThirdButtonReturn ? .other : .no
            DispatchQueue.main.async { done(answer) }           // once this question is gone, because the answer may open another
        }
    }

    init(core: @escaping (String, Dict) -> Void) {
        self.core = core
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1000, height: 720), styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView], backing: .buffered, defer: false)
        super.init()
        let side = NSSplitViewItem(sidebarWithViewController: sidebar)
        side.minimumThickness = 232; side.maximumThickness = 320
        let main = NSViewController()
        main.view = NSView(frame: NSRect(x: 0, y: 0, width: 760, height: 720))
        let line = NSBox()
        line.boxType = .separator
        main.addChild(compose)
        for v in [list, line, compose.view] as [NSView] { v.translatesAutoresizingMaskIntoConstraints = false; main.view.addSubview(v) }
        main.view.addSubview(toast)
        NSLayoutConstraint.activate([
            list.topAnchor.constraint(equalTo: main.view.topAnchor), line.topAnchor.constraint(equalTo: list.bottomAnchor), compose.view.topAnchor.constraint(equalTo: line.bottomAnchor),
            compose.view.bottomAnchor.constraint(equalTo: main.view.bottomAnchor), list.heightAnchor.constraint(greaterThanOrEqualToConstant: 160),
            toast.centerXAnchor.constraint(equalTo: main.view.centerXAnchor), toast.topAnchor.constraint(equalTo: main.view.safeAreaLayoutGuide.topAnchor, constant: 12)]
            + [list, line, compose.view].flatMap { [$0.leadingAnchor.constraint(equalTo: main.view.leadingAnchor), $0.trailingAnchor.constraint(equalTo: main.view.trailingAnchor)] })
        split.addSplitViewItem(side)
        split.addSplitViewItem(NSSplitViewItem(viewController: main))
        window.contentViewController = split
        window.title = "Hato"
        window.tabbingMode = .disallowed
        window.contentMinSize = NSSize(width: 800, height: 560)
        window.isReleasedWhenClosed = false          // closing it keeps receiving; the Dock icon brings it back
        let bar = NSToolbar(identifier: "Hato")
        bar.delegate = self
        bar.displayMode = .iconOnly
        window.toolbar = bar
        window.toolbarStyle = .unified
        window.setContentSize(NSSize(width: 1000, height: 720))
        window.center()
        window.setFrameAutosaveName("Hato window")
        split.splitView.autosaveName = "Hato sidebar"

        search.searchField.target = self
        search.searchField.action = #selector(searched)
        search.searchField.placeholderString = "Search the log"
        sidebar.chosen = { [weak self] v, c in
            guard let self, v != self.view || c != self.channel else { return }
            self.view = v; self.channel = c
            self.search.searchField.placeholderString = c.isEmpty ? "Search the log" : "Search this channel"
            self.look()
        }
        sidebar.connecting = { [weak self] in self?.connect() }
        sidebar.ticked = { [weak self] name, on in
            guard let self, let i = self.channels.firstIndex(where: { $0.name == name }) else { return }
            self.channels[i].wanted = on
            self.ticking[name] = on
            self.core("join", ["name": name, "on": on])
        }
        list.act = { [weak self] in self?.did($0, $1) }
        list.older = { [weak self] in guard let self, let first = self.list.items.keys.min() else { return }; self.look(before: first) }
        compose.core = core
        compose.ask = { [weak self] a, done in self?.present(a) { done($0 == .yes) } }
        compose.toast = { [weak self] in self?.toast.say($0) }
        settings.core = core
        settings.wiping = { [weak self] in self?.askToWipe() }
        settings.exporting = { [weak self] in self?.exportID() }
        settings.importing = { [weak self] in self?.importID() }
        clock = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in if self?.status == "waiting" { self?.drawState() } }
        drawChannels(); drawState()
    }
    func flush() { settings.saveWords(); compose.flush() }

    // Toolbar
    private static let skip = NSToolbarItem.Identifier("skip"), out = NSToolbarItem.Identifier("export")
    func toolbarDefaultItemIdentifiers(_ t: NSToolbar) -> [NSToolbarItem.Identifier] { [.toggleSidebar, .sidebarTrackingSeparator, .flexibleSpace, Interface.skip, Interface.out, search.itemIdentifier] }
    func toolbarAllowedItemIdentifiers(_ t: NSToolbar) -> [NSToolbarItem.Identifier] { toolbarDefaultItemIdentifiers(t) }
    func toolbar(_ t: NSToolbar, itemForItemIdentifier id: NSToolbarItem.Identifier, willBeInsertedIntoToolbar: Bool) -> NSToolbarItem? {
        if id == search.itemIdentifier { return search }
        let i = NSToolbarItem(itemIdentifier: id), skip = id == Interface.skip
        i.label = skip ? "Skip Queue" : "Export"
        i.toolTip = skip ? "Drop messages waiting for the ghost to perform them" : "Export the log"
        i.image = NSImage(systemSymbolName: skip ? "forward.end" : "square.and.arrow.up", accessibilityDescription: i.label)
        i.isBordered = true
        i.target = self
        i.action = skip ? #selector(skipQueue) : #selector(exportLog)
        return i
    }
    @objc func skipQueue() { core("clear_queue", [:]) }
    @objc func exportLog() { export() }
    @objc func searched() {
        let t = search.searchField.stringValue.trimmingCharacters(in: .whitespaces)
        if t != text { text = t; look() }
    }

    // Status
    var status: String { state["status"] as? String ?? "off" }
    private func drawState() {
        let s = status
        let name = ["off": "Not connected", "connecting": "Connecting…", "on": "Connected", "waiting": "Reconnecting soon", "needs_id": "Not set up", "error": "Stopped"][s] ?? s
        var why = state["text"] as? String ?? ""
        if s == "on" { why = people.map { "\($0) \($0 == 1 ? "person" : "people") on Bottle" } ?? "" }
        if s == "waiting" {
            let t = max(0, Int(((state["retry_at"] as? Double ?? 0) - Date().timeIntervalSince1970).rounded()))
            why = "Lost the connection: \(why). Trying again in \(t > 90 ? "\(Int((Double(t) / 60).rounded())) minutes" : "\(t) seconds")."
        }
        if s == "needs_id" { why = "You need an anonymous ID first." }
        sidebar.state.stringValue = name
        sidebar.why.stringValue = why
        sidebar.why.isHidden = why.isEmpty
        sidebar.why.textColor = s == "error" ? .systemRed : .secondaryLabelColor
        sidebar.dot.contentTintColor = ["on": .systemGreen, "error": .systemRed, "connecting": .systemOrange, "waiting": .systemOrange][s] ?? .tertiaryLabelColor
        sidebar.connect.title = ["on": "Disconnect", "connecting": "Disconnect", "waiting": "Try Now", "needs_id": "Get Started…"][s] ?? "Connect"
        window.subtitle = name
    }
    private func drawChannels() {
        sidebar.show(channels, hint: !channels.isEmpty ? nil : status == "on" ? "Bottle didn't list any." : "Connect to see them.")
        compose.show(channels)
    }
    private func connect() {
        if status == "needs_id" { return askForID() }
        core(["on", "connecting"].contains(status) ? "disconnect" : "connect", [:])
    }
    func fail(_ text: String) { state = ["status": "error", "text": text]; drawState(); drawChannels() }

    // Questions
    private func ask(_ title: String, _ text: String, yes: String, no: String, other: String? = nil, risky: Bool = false, otherwise: @escaping () -> Void = {}, _ then: @escaping () -> Void) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        let y = a.addButton(withTitle: yes)
        a.addButton(withTitle: no).keyEquivalent = "\u{1b}"
        if let other { a.addButton(withTitle: other) }
        if risky { a.alertStyle = .critical; y.hasDestructiveAction = true; y.keyEquivalent = "" }
        present(a) { if $0 == .yes { then() } else if $0 == .other { otherwise() } }
    }
    private func askForID(_ problem: String = "") {
        ask("Get an anonymous ID", (problem.isEmpty ? "" : problem + "\n\n") + "Bottle gives each person one anonymous ID, and asks that you keep using the same one. This gets yours and saves it on this Mac, readable only by you.\n\nIf you already have an ID, import it instead.",
            yes: "Get My ID", no: "Not Now", other: "Import an ID…", otherwise: { [weak self] in self?.importID() }) { [weak self] in self?.core("get_id", [:]) }
    }
    func exportID() {
        settings.close()
        if status == "needs_id" { return toast.say("There's no ID on this Mac yet.") }
        ask("Export your ID?", "This saves your ID in a file that Hato can import. Your log and settings aren't included.\n\nAnyone who has the file can use Bottle as you, so keep it private.",
            yes: "Save…", no: "Cancel") { [weak self] in self?.saveID() }
    }
    func importID() { settings.close(); openID() }
    private func askToReplace(_ path: String) {
        ask("Replace the ID on this Mac?", "The file holds a different ID from the one you're using now. Bottle asks each person to keep one ID.\n\nThis disconnects you. Your current ID is kept in Hato's folder, in case you want it back.",
            yes: "Replace", no: "Keep Current ID", risky: true) { [weak self] in self?.core("import_id", ["path": path, "replace": true]) }
    }
    private func askToWipe() {
        settings.close()
        ask("Delete the whole log?", "Every message saved on this Mac will be deleted, including your own. This can't be undone. Export first if you want a copy.",
            yes: "Delete", no: "Keep It", risky: true) { [weak self] in self?.core("clear_log", [:]) }
    }
    private func did(_ m: Message, _ act: Card.Act) {
        switch act {
        case .play: core("play", ["id": m.id])
        case .reply: compose.reply(m)
        case .edit: compose.editAgain(m)
        case .vote: core("vote", ["id": m.id, "kind": "Vote"])
        case .agree: core("vote", ["id": m.id, "kind": "Agree"])
        case .copy:
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(m.script, forType: .string)
            toast.say("Copied.")
        case .link(let s):
            guard let u = URL(string: s), ["http", "https"].contains(u.scheme?.lowercased() ?? ""), let site = u.host(percentEncoded: false) else { return }
            // The real site, because an address can be made to look like another one's.
            ask("Open a link to \(site)?", "\(s.prefix(500))\(s.count > 500 ? "…" : "")\n\nSomeone on Bottle sent it. It opens in your browser.", yes: "Open", no: "Cancel", risky: true) { NSWorkspace.shared.open(u) }
        }
    }

    // The log
    func look(before: Int? = nil) {
        seq += 1
        var c: Dict = ["view": view, "channel": channel, "text": text, "seq": seq]
        if let before { c["before"] = before }
        core("search", c)
    }
    /// Brings the window forward with this view, ready to read. For a clicked notification.
    func open(_ v: String) {
        window.makeKeyAndOrderFront(nil)
        if !text.isEmpty { search.searchField.stringValue = ""; text = ""; look() }
        sidebar.pick(.view(v))
    }
    private func fits(_ m: Message) -> Bool {
        if !channel.isEmpty { return text.isEmpty && m.channel == channel && m.kind != "event" }
        return text.isEmpty && (view == "all" || view == "watch" && m.watch || view == "sent" && m.kind == "sent")
    }

    /// News from the core.
    func receive(_ e: Dict) {
        let item = (e["item"] as? Dict).flatMap { Message($0) }
        switch e["event"] as? String {
        case "state":
            state = e
            if status != "on" { for i in channels.indices { channels[i].open = false; channels[i].joined = false; channels[i].live = false } }
            drawState(); drawChannels()
            if status == "needs_id", let s = e["text"] as? String, !s.isEmpty { askForID(s) }
        case "people": people = e["total"] as? Int; drawState()
        case "channels":
            channels = (e["list"] as? [Dict] ?? []).map {
                var c = Channel($0)
                if let on = ticking[c.name] { if c.wanted == on { ticking[c.name] = nil } else { c.wanted = on } }      // sent before the click, so the click wins
                return c
            }
            drawChannels()
        case "settings":
            let first = options.isEmpty
            options = e["data"] as? Dict ?? [:]
            settings.show(options)
            if first { if let d = options["draft"] as? Dict { compose.restore(d) }; compose.check() }
        case "page":
            if let s = e["seq"] as? Int, s != 0, s != seq { return }
            let new = (e["items"] as? [Dict] ?? []).compactMap { Message($0) }, older = e["before"] is Int
            loaded = true
            list.more = e["more"] as? Bool ?? false
            list.empty.stringValue = !text.isEmpty || view != "all" ? "Nothing in the log matches." : !channel.isEmpty ? "No messages from this channel in the log yet." : "Nothing here yet. Join a channel, and messages will appear as people send them. It can be quiet for hours."
            if older { new.forEach { list.put($0) } } else { list.replace(new) }
            list.show(older ? .place : .end)
        case "entry":
            guard let m = item else { return }
            if list.items[m.id] != nil || fits(m) { list.put(m); list.show(m.kind == "sent" ? .end : .asIs, changed: m.id) }
            if !m.ghost.isEmpty { compose.ghost(m.ghost) }
        case "change": if let m = item, list.items[m.id] != nil { list.put(m); list.show(changed: m.id) }
        case "replace_id": askToReplace(e["path"] as? String ?? "")
        case "id": settings.got(id: e["id"] as? String ?? "")
        case "ghosts": compose.ghosts(e["list"] as? [String] ?? [])
        case "checked": compose.got(e)
        case "rows": compose.gotRows(e)
        case "posted": compose.posted(e)
        case "toast":
            toast.say(e["text"] as? String ?? "")
            if e["bad"] as? Bool == true { for r in list.rows { if case .card(let id) = r, let m = list.items[id], let c = list.cards[id], c.right.contains(where: { !$0.isEnabled }) { list.put(m); list.show(changed: id) } } }
        default: break
        }
    }
}
