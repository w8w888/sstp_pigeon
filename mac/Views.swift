// The pieces the window is made of: messages, chat bubbles, text boxes and the list.
// Messages come from strangers, so their text only ever goes in as plain strings, never as HTML, RTF or live links.
import AppKit

typealias Dict = [String: Any]

struct Line {
    var who = 0, face = 0, text = ""
    init(who: Int = 0) { self.who = who; face = who == 0 ? 0 : 10 }
    init(_ d: Dict) {
        who = d["who"] as? Int ?? 0
        face = d["face"] as? Int ?? Int(d["face"] as? String ?? "") ?? (who == 0 ? 0 : 10)
        text = d["text"] as? String ?? ""
    }
    var dict: Dict { ["who": who, "face": face, "text": text] }
}

struct Message {
    let id: Int, at: Date, kind, mid, channel, ghost, script, text, note: String
    let people: Int?, votes, agrees: Int, voted, agreed, watch: Bool, rows: [Line], links: [String]
    init?(_ d: Dict) {
        guard let id = d["id"] as? Int else { return nil }
        func s(_ k: String) -> String { d[k] as? String ?? "" }
        func n(_ k: String) -> Int { d[k] as? Int ?? 0 }
        self.id = id
        at = Date(timeIntervalSince1970: d["at"] as? Double ?? 0)
        kind = s("kind"); mid = s("mid"); channel = s("channel"); ghost = s("ghost")
        script = s("script"); text = s("text"); note = s("note")
        people = d["people"] as? Int; votes = n("votes"); agrees = n("agrees")
        voted = n("voted") != 0; agreed = n("agreed") != 0; watch = n("watch") != 0
        rows = (d["rows"] as? [Dict] ?? []).map { Line($0) }
        links = d["links"] as? [String] ?? []
    }
}

struct Channel: Equatable {
    let name, info, ghost, users: String
    var wanted, joined, open: Bool, live = true         // live: connected, so the counts are current
    let nopost, warnpost: Bool
    init(_ d: Dict) {
        func s(_ k: String) -> String { d[k] as? String ?? "" }
        func b(_ k: String) -> Bool { d[k] as? Bool ?? false }
        name = s("name"); info = s("info"); ghost = s("ghost"); users = s("users")
        wanted = b("wanted"); joined = b("joined"); open = b("open"); nopost = b("nopost"); warnpost = b("warnpost")
    }
    static let english = ["更新情報": "Site updates", "駅前繁華街": "Station downtown", "海浜公園街": "Seaside park", "学園街": "School town", "山の温泉街": "Mountain hot springs"]
    var title: String { Channel.english[name].map { "\(name) (\($0))" } ?? name }
    var detail: String {
        [Channel.english[name], live ? "\(users) here" : nil, live && wanted && !joined ? "joining…" : nil, nopost ? "read-only" : nil].compactMap { $0 }.joined(separator: ", ")
    }
}

class Flipped: NSView { override var isFlipped: Bool { true } }

func label(_ text: String, size: CGFloat = NSFont.systemFontSize, weight: NSFont.Weight = .regular, color: NSColor = .labelColor, wraps: Bool = false) -> NSTextField {
    let l = wraps ? NSTextField(wrappingLabelWithString: text) : NSTextField(labelWithString: text)
    l.font = .systemFont(ofSize: size, weight: weight)
    l.textColor = color
    l.isSelectable = false
    if !wraps { l.lineBreakMode = .byTruncatingTail }
    return l
}

/// A button that remembers what to do.
final class Button: NSButton {
    private var act: () -> Void = {}
    convenience init(_ title: String, symbol: String? = nil, quiet: Bool = false, _ act: @escaping () -> Void) {
        self.init(title: title, target: nil, action: nil)
        self.act = act
        target = self
        action = #selector(go)
        if let symbol { image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil); imagePosition = title.isEmpty ? .imageOnly : .imageLeading }
        if quiet { bezelStyle = .accessoryBarAction; showsBorderOnlyWhileMouseInside = true; controlSize = .small; font = .systemFont(ofSize: NSFont.smallSystemFontSize) }
    }
    @objc private func go() { act() }
}

// MARK: messages

/// One stretch of speech: the main character on the left, the partner on the right.
final class Bubble: Flipped {
    let who: Int, words: NSTextField
    init(_ line: Line) {
        who = line.who
        words = label(line.text, size: 14, wraps: true)
        words.isSelectable = true
        super.init(frame: .zero)
        toolTip = "\(who == 0 ? "Main character" : "Partner"), face \(line.face)"
        words.setAccessibilityLabel(who == 0 ? "Main character" : "Partner")
        addSubview(words)
    }
    required init?(coder: NSCoder) { fatalError() }
    static func tint(_ who: Int) -> NSColor { (who == 0 ? NSColor.controlAccentColor : .systemOrange).withAlphaComponent(0.17) }

    func fit(_ width: CGFloat) {
        let s = words.cell!.cellSize(forBounds: NSRect(x: 0, y: 0, width: width - 22, height: 100_000))
        words.frame = NSRect(x: 11, y: 6, width: ceil(s.width), height: ceil(s.height))
        setFrameSize(NSSize(width: words.frame.width + 22, height: words.frame.height + 12))
    }
    override func draw(_ r: NSRect) {
        Bubble.tint(who).setFill()
        NSBezierPath(roundedRect: bounds, xRadius: 13, yRadius: 13).fill()
    }
}

/// Bubbles laid out down the page, for the message list and the preview before sending.
func place(_ bubbles: [Bubble], x: CGFloat, y: CGFloat, width: CGFloat) -> CGFloat {
    var y = y
    for b in bubbles {
        b.fit(width * 0.88)
        b.setFrameOrigin(NSPoint(x: b.who == 0 ? x : x + width - b.frame.width, y: y))
        y += b.frame.height + 5
    }
    return y
}

/// One message, with everything you can do to it.
final class Card: Flipped {
    enum Act { case play, reply, copy, edit, vote, agree, link(String) }
    let message: Message
    private let head: NSTextField, bubbles: [Bubble], plain: [NSView]
    private(set) var left: [Button] = [], right: [Button] = []
    private var measured: (width: CGFloat, height: CGFloat) = (0, 0)

    init(_ m: Message, act: @escaping (Card.Act) -> Void) {
        message = m
        head = label("", wraps: true)
        let title = NSMutableAttributedString()
        func add(_ s: String, bold: Bool = false, gap: String = "   ") {
            title.append(NSAttributedString(string: (title.length == 0 ? "" : gap) + s, attributes: [
                .font: NSFont.systemFont(ofSize: NSFont.smallSystemFontSize, weight: bold ? .semibold : .regular),
                .foregroundColor: bold ? NSColor.labelColor : .secondaryLabelColor]))
        }
        add(m.at.formatted(date: .omitted, time: .shortened))
        if m.kind == "notice" { add("Notice from Bottle's admins", bold: true) }
        if m.kind == "sent" { add("You", bold: true) }
        if !m.channel.isEmpty { add(m.channel) }
        if !m.ghost.isEmpty { add("for"); add(m.ghost, bold: true, gap: " ") }
        if m.kind == "sent", let n = m.people { add("sent to \(n)") }
        if m.watch { add("Mentions a flagged word", bold: true) }
        head.attributedStringValue = title

        bubbles = m.rows.isEmpty ? (m.text.isEmpty ? [] : { var l = Line(); l.text = m.text; return [Bubble(l)] }()) : m.rows.map { Bubble($0) }
        var plain: [NSView] = m.note.isEmpty ? [] : [label(m.note, size: 12, weight: .medium, wraps: true)]
        for u in m.links {
            let b = Button(u, symbol: "link", quiet: true) { act(.link(u)) }
            b.lineBreakMode = .byTruncatingMiddle
            plain.append(b)
        }
        self.plain = plain
        super.init(frame: .zero)
        if !m.script.isEmpty { left.append(Button("Play", symbol: "play.fill", quiet: true) { act(.play) }) }
        if m.kind == "message" { left.append(Button("Reply", symbol: "arrowshape.turn.up.left", quiet: true) { act(.reply) }) }
        if !m.script.isEmpty { left.append(Button("Copy Script", symbol: "doc.on.doc", quiet: true) { act(.copy) }) }
        if m.kind == "sent" { left.append(Button("Edit Again", symbol: "pencil", quiet: true) { act(.edit) }) }
        if m.kind != "notice", !m.mid.isEmpty {
            func count(_ s: String, _ n: Int) -> String { n == 0 ? s : "\(s) \(n)" }
            let v = Button(count(m.voted ? "Voted" : "Vote", m.votes), symbol: m.voted ? "star.fill" : "star", quiet: true) { [weak self] in self?.right[0].isEnabled = false; act(.vote) }
            let a = Button(count(m.agreed ? "Agreed" : "Agree", m.agrees), symbol: m.agreed ? "hand.thumbsup.fill" : "hand.thumbsup", quiet: true) { [weak self] in self?.right[1].isEnabled = false; act(.agree) }
            v.isEnabled = !m.voted; a.isEnabled = !m.agreed
            v.toolTip = "For a message you enjoyed"; a.toolTip = "A lighter “me too”"
            right = [v, a]
        }
        ([head] + bubbles + plain + left + right).forEach(addSubview)
    }
    required init?(coder: NSCoder) { fatalError() }

    /// Lays everything out for this width and returns the height it needs.
    @discardableResult func fit(_ width: CGFloat) -> CGFloat {
        if measured.width == width { return measured.height }
        let x: CGFloat = 26, inner = max(200, width - 52)
        var y: CGFloat = 13
        func text(_ l: NSTextField) {
            let h = ceil(l.cell!.cellSize(forBounds: NSRect(x: 0, y: 0, width: inner, height: 100_000)).height)
            l.frame = NSRect(x: x, y: y, width: inner, height: h)
            y += h + 6
        }
        text(head)
        y = place(bubbles, x: x, y: y, width: inner)
        for p in plain {
            if let l = p as? NSTextField { text(l) } else {
                let s = p.fittingSize
                p.frame = NSRect(x: x - 5, y: y, width: min(inner, s.width), height: s.height)
                y += s.height + 3
            }
        }
        var tall: CGFloat = 0, at = x - 5
        for b in left { let s = b.fittingSize; b.frame = NSRect(x: at, y: y, width: s.width, height: s.height); at += s.width + 3; tall = max(tall, s.height) }
        at = x + inner + 5
        for b in right.reversed() { let s = b.fittingSize; at -= s.width; b.frame = NSRect(x: at, y: y, width: s.width, height: s.height); at -= 3; tall = max(tall, s.height) }
        measured = (width, y + tall + 11)
        return measured.height
    }
    override func setFrameSize(_ s: NSSize) { super.setFrameSize(s); if s.width > 0 { fit(s.width) } }

    override func draw(_ r: NSRect) {
        let box = NSBezierPath(roundedRect: bounds.insetBy(dx: 14.5, dy: 4.5), xRadius: 12, yRadius: 12)
        NSColor.controlBackgroundColor.setFill(); box.fill()
        if message.watch { NSColor.systemYellow.withAlphaComponent(0.25).setFill(); box.fill() }
        (message.kind == "sent" ? NSColor.controlAccentColor : message.kind == "notice" ? .systemOrange : .separatorColor).setStroke()
        box.lineWidth = message.kind == "notice" ? 2 : 1
        box.stroke()
    }
}

/// The messages, oldest first, staying at the newest one unless you've scrolled up.
final class MessageList: NSScrollView, NSTableViewDataSource, NSTableViewDelegate {
    enum Row: Equatable { case older, day(String), event(Int), card(Int) }
    private(set) var items: [Int: Message] = [:], rows: [Row] = [], cards: [Int: Card] = [:]
    let table = NSTableView(), empty = label("", color: .secondaryLabelColor, wraps: true)
    var more = false, act: (Message, Card.Act) -> Void = { _, _ in }, older: () -> Void = {}
    private var stuck = true, size = NSSize.zero, moving = false

    init() {
        super.init(frame: NSRect(x: 0, y: 0, width: 700, height: 400))
        table.style = .plain
        table.headerView = nil
        table.backgroundColor = .clear
        table.intercellSpacing = .zero
        table.selectionHighlightStyle = .none
        table.columnAutoresizingStyle = .uniformColumnAutoresizingStyle
        table.addTableColumn(NSTableColumn(identifier: .init("message")))
        table.dataSource = self
        table.delegate = self
        table.setAccessibilityLabel("Messages")
        documentView = table
        hasVerticalScroller = true
        drawsBackground = false
        empty.alignment = .center
        empty.translatesAutoresizingMaskIntoConstraints = false
        addSubview(empty)
        NSLayoutConstraint.activate([empty.centerXAnchor.constraint(equalTo: centerXAnchor), empty.centerYAnchor.constraint(equalTo: centerYAnchor),
                                     empty.widthAnchor.constraint(equalToConstant: 340)])
        contentView.postsBoundsChangedNotifications = true
        contentView.postsFrameChangedNotifications = true
        NotificationCenter.default.addObserver(self, selector: #selector(scrolled), name: NSView.boundsDidChangeNotification, object: contentView)
        NotificationCenter.default.addObserver(self, selector: #selector(resized), name: NSView.frameDidChangeNotification, object: contentView)
    }
    required init?(coder: NSCoder) { fatalError() }

    private var width: CGFloat { max(260, table.tableColumns[0].width) }
    private var tall: CGFloat { rows.isEmpty ? 0 : table.rect(ofRow: rows.count - 1).maxY }        // the table itself may be stretched to fill the window
    private var top: CGFloat { -contentInsets.top }                                               // the list runs under the toolbar
    private var bottom: CGFloat { max(top, tall - contentView.bounds.height + contentInsets.bottom) }
    var atEnd: Bool { bottom - contentView.bounds.minY < 60 }
    @objc private func scrolled() { if !moving, contentView.bounds.size == size { stuck = atEnd } }
    @objc private func resized() {
        let wider = contentView.bounds.width != size.width
        size = contentView.bounds.size
        if wider { table.sizeLastColumnToFit(); quietly { table.noteHeightOfRows(withIndexesChanged: IndexSet(integersIn: 0..<rows.count)) } }
        if stuck { toEnd() }
    }
    private func quietly(_ work: () -> Void) {
        moving = true
        NSAnimationContext.runAnimationGroup { $0.duration = 0; $0.allowsImplicitAnimation = false; work() }
        moving = false
    }
    func toEnd() {
        table.layoutSubtreeIfNeeded()
        moving = true
        contentView.scroll(to: NSPoint(x: 0, y: bottom))
        reflectScrolledClipView(contentView)
        moving = false
        stuck = true
    }

    enum Keep { case asIs, end, place }
    func replace(_ list: [Message]) { items = [:]; cards = [:]; rows = []; table.reloadData(); list.forEach { items[$0.id] = $0 } }
    func put(_ m: Message) { items[m.id] = m; cards[m.id] = nil }

    /// Shows the current items. `changed` is a message whose card needs drawing again.
    func show(_ keep: Keep = .asIs, changed: Int? = nil) {
        let stick = keep == .end || keep == .asIs && stuck, fromEnd = tall - contentView.bounds.minY
        var new: [Row] = more ? [.older] : [], day = ""
        for m in items.values.sorted(by: { $0.id < $1.id }) {
            let d = m.at.formatted(.dateTime.weekday(.wide).month(.wide).day().year())
            if d != day { new.append(.day(d)); day = d }
            new.append(m.kind == "event" ? .event(m.id) : .card(m.id))
        }
        let old = rows
        rows = new
        quietly {
            if !old.isEmpty, new.starts(with: old) {            // only additions, so any selected text stays selected
                if new.count > old.count { table.insertRows(at: IndexSet(integersIn: old.count..<new.count), withAnimation: []) }
                if let id = changed, let i = old.firstIndex(where: { $0 == .card(id) || $0 == .event(id) }) {
                    table.reloadData(forRowIndexes: [i], columnIndexes: [0])
                    table.noteHeightOfRows(withIndexesChanged: [i])
                }
            } else { table.reloadData() }
        }
        table.layoutSubtreeIfNeeded()
        if stick { toEnd() } else if keep == .place {
            contentView.scroll(to: NSPoint(x: 0, y: max(top, tall - fromEnd)))
            reflectScrolledClipView(contentView)
        }
        empty.isHidden = !items.isEmpty
    }
    func card(_ id: Int) -> Card? {
        if let c = cards[id] { return c }
        guard let m = items[id] else { return nil }
        let c = Card(m) { [weak self] in self?.act(m, $0) }
        cards[id] = c
        return c
    }

    func numberOfRows(in t: NSTableView) -> Int { rows.count }
    func tableView(_ t: NSTableView, shouldSelectRow row: Int) -> Bool { false }
    func tableView(_ t: NSTableView, heightOfRow row: Int) -> CGFloat {
        switch rows[row] {
        case .card(let id): return card(id)?.fit(width) ?? 20
        case .older: return 44
        case .day: return 34
        case .event: return 24
        }
    }
    func tableView(_ t: NSTableView, viewFor c: NSTableColumn?, row: Int) -> NSView? {
        let inside: NSView
        switch rows[row] {
        case .card(let id): return card(id)
        case .older: inside = Button("Show Older Messages") { [weak self] in self?.older() }
        case .day(let d): inside = label(d, size: 11, weight: .semibold, color: .secondaryLabelColor)
        case .event(let id):
            let m = items[id]
            inside = label("\(m?.at.formatted(date: .omitted, time: .shortened) ?? "")   \(m?.text ?? "")", size: 11, color: .secondaryLabelColor)
        }
        let box = NSView()
        inside.translatesAutoresizingMaskIntoConstraints = false
        box.addSubview(inside)
        NSLayoutConstraint.activate([inside.centerXAnchor.constraint(equalTo: box.centerXAnchor), inside.centerYAnchor.constraint(equalTo: box.centerYAnchor),
                                     inside.widthAnchor.constraint(lessThanOrEqualTo: box.widthAnchor, constant: -28)])
        return box
    }
}

// MARK: text boxes

/// A plain text box that grows with what's typed. Nothing is "corrected", since Bottle's scripts must stay exactly as written.
final class TextBox: NSView, NSTextViewDelegate {
    final class Plain: NSTextView {
        var hint = "", focus: () -> Void = {}
        override func becomeFirstResponder() -> Bool { defer { focus() }; return super.becomeFirstResponder() }
        override func resignFirstResponder() -> Bool { defer { focus() }; return super.resignFirstResponder() }
        override func draw(_ r: NSRect) {
            super.draw(r)
            guard string.isEmpty, !hint.isEmpty else { return }
            hint.draw(at: NSPoint(x: textContainerInset.width + 5, y: textContainerInset.height), withAttributes: [.font: font!, .foregroundColor: NSColor.placeholderTextColor])
        }
    }
    let text = Plain(), scroll = NSScrollView()
    private let undo = UndoManager(), least: CGFloat, most: CGFloat
    private var tall: NSLayoutConstraint!
    var tint: NSColor? { didSet { needsDisplay = true } }
    var changed: () -> Void = {}, ended: () -> Void = {}, grew: () -> Void = {}

    init(_ name: String, least: CGFloat, most: CGFloat, hint: String = "", code: Bool = false) {
        self.least = least; self.most = most
        super.init(frame: NSRect(x: 0, y: 0, width: 200, height: least))
        text.frame = bounds
        text.hint = hint
        text.isRichText = false
        text.importsGraphics = false
        text.allowsUndo = true
        text.font = code ? .monospacedSystemFont(ofSize: 12.5, weight: .regular) : .systemFont(ofSize: 13)
        text.textColor = .textColor
        text.drawsBackground = false
        text.textContainerInset = NSSize(width: 3, height: 6)
        text.isVerticallyResizable = true
        text.autoresizingMask = .width
        text.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        text.textContainer!.widthTracksTextView = true
        text.isAutomaticQuoteSubstitutionEnabled = false
        text.isAutomaticDashSubstitutionEnabled = false
        text.isAutomaticTextReplacementEnabled = false
        text.isAutomaticSpellingCorrectionEnabled = false
        text.isAutomaticLinkDetectionEnabled = false
        text.isAutomaticDataDetectionEnabled = false
        text.smartInsertDeleteEnabled = false
        text.delegate = self
        text.setAccessibilityLabel(name)
        text.focus = { [weak self] in DispatchQueue.main.async { self?.needsDisplay = true } }
        scroll.documentView = text
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.translatesAutoresizingMaskIntoConstraints = false
        addSubview(scroll)
        tall = heightAnchor.constraint(equalToConstant: least)
        NSLayoutConstraint.activate([tall, scroll.topAnchor.constraint(equalTo: topAnchor, constant: 1), scroll.bottomAnchor.constraint(equalTo: bottomAnchor, constant: -1),
                                     scroll.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 2), scroll.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -2)])
    }
    required init?(coder: NSCoder) { fatalError() }

    var string: String {
        get { text.string }
        set { text.string = newValue; undo.removeAllActions(); text.needsDisplay = true; grow() }
    }
    func grow() {
        guard let m = text.layoutManager, let c = text.textContainer else { return }
        m.ensureLayout(for: c)
        let h = min(most, max(least, ceil(m.usedRect(for: c).height) + 14))
        if h != tall.constant { tall.constant = h; grew() }
    }
    override func layout() { super.layout(); grow() }
    override func draw(_ r: NSRect) {
        let on = window?.firstResponder === text, p = NSBezierPath(roundedRect: bounds.insetBy(dx: 1, dy: 1), xRadius: 7, yRadius: 7)
        NSColor.textBackgroundColor.setFill(); p.fill()
        if let tint { tint.setFill(); p.fill() }
        (on ? NSColor.keyboardFocusIndicatorColor : .separatorColor).setStroke()
        p.lineWidth = on ? 2 : 1
        p.stroke()
    }
    func textDidChange(_ n: Notification) { text.needsDisplay = true; grow(); changed() }
    func textDidEndEditing(_ n: Notification) { ended() }
    func undoManager(for view: NSTextView) -> UndoManager? { undo }
    func textView(_ v: NSTextView, doCommandBy s: Selector) -> Bool {       // Tab moves on, as in a form
        if s == #selector(NSResponder.insertTab(_:)) { window?.selectNextKeyView(nil); return true }
        if s == #selector(NSResponder.insertBacktab(_:)) { window?.selectPreviousKeyView(nil); return true }
        return false
    }
}

/// A short message over the window that goes away by itself.
final class Toast: NSVisualEffectView {
    private let words = label("", wraps: true)
    private var hiding: DispatchWorkItem?
    var text: String { words.stringValue }
    init() {
        super.init(frame: .zero)
        material = .popover
        blendingMode = .withinWindow
        state = .active
        wantsLayer = true
        layer?.cornerRadius = 12
        layer?.masksToBounds = true
        alphaValue = 0
        words.alignment = .center
        words.translatesAutoresizingMaskIntoConstraints = false
        translatesAutoresizingMaskIntoConstraints = false
        addSubview(words)
        NSLayoutConstraint.activate([words.topAnchor.constraint(equalTo: topAnchor, constant: 9), words.bottomAnchor.constraint(equalTo: bottomAnchor, constant: -9),
                                     words.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 16), words.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -16),
                                     words.widthAnchor.constraint(lessThanOrEqualToConstant: 420)])
    }
    required init?(coder: NSCoder) { fatalError() }
    override func hitTest(_ p: NSPoint) -> NSView? { nil }
    func say(_ s: String) {
        words.stringValue = s
        hiding?.cancel()
        animator().alphaValue = 1
        NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested, userInfo: [.announcement: s, .priority: NSAccessibilityPriorityLevel.high.rawValue])
        let w = DispatchWorkItem { [weak self] in self?.animator().alphaValue = 0 }
        hiding = w
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.5 + Double(s.count) * 0.045, execute: w)
    }
}
