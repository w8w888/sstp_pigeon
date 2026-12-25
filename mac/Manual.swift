// The manual's window. It shows MANUAL.md, the same file people read on GitHub, with its sections down the side.
import AppKit

final class ManualWindow: NSWindow, NSTableViewDataSource, NSTableViewDelegate {
    let text = NSTextView(), table = NSTableView(), scroll = NSScrollView()
    private(set) var sections: [(name: String, at: Int)] = []
    private var following = false

    init(_ file: URL) {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 860, height: 660), styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView], backing: .buffered, defer: true)
        title = "Pigeon Manual"
        isReleasedWhenClosed = false
        tabbingMode = .disallowed
        text.isEditable = false
        text.isVerticallyResizable = true
        text.autoresizingMask = .width
        text.textContainer!.widthTracksTextView = true
        text.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        text.textContainerInset = NSSize(width: 34, height: 22)
        text.usesFindBar = true
        text.isIncrementalSearchingEnabled = true
        text.setAccessibilityLabel("Manual")
        scroll.documentView = text
        scroll.hasVerticalScroller = true
        table.style = .sourceList
        table.headerView = nil
        table.rowHeight = 28
        table.allowsEmptySelection = false
        table.addTableColumn(NSTableColumn(identifier: .init("section")))
        table.setAccessibilityLabel("Sections")
        let list = NSScrollView(), left = NSViewController(), right = NSViewController(), split = NSSplitViewController()
        list.documentView = table
        list.drawsBackground = false
        list.hasVerticalScroller = true
        list.autohidesScrollers = true
        left.view = list; right.view = scroll
        let side = NSSplitViewItem(sidebarWithViewController: left), main = NSSplitViewItem(viewController: right)
        side.minimumThickness = 200; side.maximumThickness = 260; side.canCollapse = false
        main.minimumThickness = 420
        split.addSplitViewItem(side); split.addSplitViewItem(main)
        contentViewController = split
        toolbar = NSToolbar(identifier: "Manual")           // gives it the same tall title bar as the main window
        toolbarStyle = .unified
        setContentSize(NSSize(width: 860, height: 660))
        contentMinSize = NSSize(width: 680, height: 420)
        center()

        let source = (try? String(contentsOf: file, encoding: .utf8)) ?? "# Pigeon Manual\n\nThe manual is missing from this copy of Pigeon. Read it at [GitHub](https://github.com/w8w888/sstp_pigeon/blob/main/MANUAL.md)."
        text.textStorage!.setAttributedString(draw(source))
        table.dataSource = self
        table.delegate = self
        table.reloadData()
        following = true                // starts at the very top, with the introduction showing
        table.selectRowIndexes([0], byExtendingSelection: false)
        following = false
        scroll.contentView.postsBoundsChangedNotifications = true
        NotificationCenter.default.addObserver(self, selector: #selector(follow), name: NSView.boundsDidChangeNotification, object: scroll.contentView)
    }

    /// Just the Markdown the manual uses: headings, paragraphs, two kinds of list, bold, code and links.
    private func draw(_ source: String) -> NSAttributedString {
        let out = NSMutableAttributedString()
        func add(_ s: String, size: CGFloat = 14, weight: NSFont.Weight = .regular, lead: String = "", above: CGFloat = 0, below: CGFloat = 8) {
            let p = NSMutableParagraphStyle()
            p.lineSpacing = 3; p.paragraphSpacing = below; p.paragraphSpacingBefore = above
            if !lead.isEmpty { p.headIndent = 24; p.tabStops = [NSTextTab(textAlignment: .left, location: 24)] }
            let line = NSMutableAttributedString(string: lead.isEmpty ? "" : lead + "\t", attributes: [.font: NSFont.systemFont(ofSize: size), .foregroundColor: NSColor.secondaryLabelColor])
            let words = (try? AttributedString(markdown: s, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace))) ?? AttributedString(s)
            for r in words.runs {
                let how = r.inlinePresentationIntent ?? []
                var a: [NSAttributedString.Key: Any] = [.foregroundColor: NSColor.labelColor, .font: how.contains(.code)
                    ? NSFont.monospacedSystemFont(ofSize: size - 1, weight: .medium) : NSFont.systemFont(ofSize: size, weight: how.contains(.stronglyEmphasized) ? .semibold : weight)]
                if let u = r.link { a[.link] = u }
                line.append(NSAttributedString(string: String(words[r.range].characters), attributes: a))
            }
            line.append(NSAttributedString(string: "\n"))
            line.addAttribute(.paragraphStyle, value: p, range: NSRange(location: 0, length: line.length))
            out.append(line)
        }
        for l in source.components(separatedBy: "\n") where !l.isEmpty {
            if l.hasPrefix("## ") {
                let name = String(l.dropFirst(3))
                sections.append((name, out.length))
                add(name, size: 20, weight: .bold, above: 20, below: 8)
            } else if l.hasPrefix("# ") { add(String(l.dropFirst(2)), size: 28, weight: .bold, below: 10) }
            else if l.hasPrefix("- ") { add(String(l.dropFirst(2)), lead: "•", below: 5) }
            else if let dot = l.range(of: ". "), Int(l[..<dot.lowerBound]) != nil { add(String(l[dot.upperBound...]), lead: l[..<dot.lowerBound] + ".", below: 5) }
            else { add(l) }
        }
        return out
    }

    private func y(_ i: Int) -> CGFloat {
        let m = text.layoutManager!, c = text.textContainer!
        m.ensureLayout(for: c)
        return m.boundingRect(forGlyphRange: m.glyphRange(forCharacterRange: NSRange(location: sections[i].at, length: 1), actualCharacterRange: nil), in: c).minY + text.textContainerOrigin.y
    }
    func jump(_ i: Int) {
        guard sections.indices.contains(i) else { return }
        let clip = scroll.contentView, top = -scroll.contentInsets.top
        following = true
        clip.scroll(to: NSPoint(x: 0, y: i == 0 ? top : max(top, min(y(i) - 14 + top, text.frame.height - clip.bounds.height))))
        scroll.reflectScrolledClipView(clip)
        following = false
    }
    /// Keeps the section you're reading marked down the side.
    @objc private func follow() {
        guard !following, !sections.isEmpty else { return }
        let here = scroll.contentView.bounds.minY + scroll.contentInsets.top + 60
        let i = sections.indices.last { y($0) <= here } ?? 0
        guard i != table.selectedRow else { return }
        following = true
        table.selectRowIndexes([i], byExtendingSelection: false)
        table.scrollRowToVisible(i)
        following = false
    }
    func find() {
        let i = NSMenuItem()
        i.tag = NSTextFinder.Action.showFindInterface.rawValue
        makeFirstResponder(text)
        text.performTextFinderAction(i)
    }

    func numberOfRows(in t: NSTableView) -> Int { sections.count }
    func tableView(_ t: NSTableView, viewFor c: NSTableColumn?, row: Int) -> NSView? {
        let cell = NSTableCellView(), l = label(sections[row].name)
        l.translatesAutoresizingMaskIntoConstraints = false
        cell.addSubview(l); cell.textField = l
        NSLayoutConstraint.activate([l.leadingAnchor.constraint(equalTo: cell.leadingAnchor, constant: 4), l.trailingAnchor.constraint(lessThanOrEqualTo: cell.trailingAnchor), l.centerYAnchor.constraint(equalTo: cell.centerYAnchor)])
        return cell
    }
    func tableViewSelectionDidChange(_ n: Notification) { if !following { jump(table.selectedRow) } }
}
