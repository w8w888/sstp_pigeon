// The Bottle window. bottle_core.py does the work; index.html draws it; this joins the two.
import AppKit
import WebKit

final class Controller: NSObject, NSApplicationDelegate, WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate, NSWindowDelegate {
    let folder: URL, coreFile: URL
    var window: NSWindow!, web: WKWebView!
    var core: Process?, toCore: FileHandle?
    var buffer = Data()
    var activity: NSObjectProtocol?, activityKey = ""
    var keepAwake = true, sound = true, status = "off", unseen = 0
    var onEvent: (([String: Any]) -> Void)?          // for the window check

    init(folder: URL, coreFile: URL) {
        self.folder = folder
        self.coreFile = coreFile
    }

    func applicationDidFinishLaunching(_ n: Notification) {
        signal(SIGPIPE, SIG_IGN)
        makeMenus()
        makeWindow()
        startCore()
        load()
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.tell(["do": "woke"])
        }
    }

    func applicationShouldHandleReopen(_ s: NSApplication, hasVisibleWindows: Bool) -> Bool {
        window.makeKeyAndOrderFront(nil)
        return true
    }
    func applicationDidBecomeActive(_ n: Notification) { unseen = 0; NSApp.dockTile.badgeLabel = nil }
    func applicationWillTerminate(_ n: Notification) { try? toCore?.close() }     // the core stops when its input ends

    // MARK: window

    func makeWindow() {
        let c = WKWebViewConfiguration()
        c.websiteDataStore = .nonPersistent()
        c.userContentController.add(self, name: "app")
        c.preferences.inactiveSchedulingPolicy = .none
        web = WKWebView(frame: NSRect(x: 0, y: 0, width: 980, height: 720), configuration: c)
        web.navigationDelegate = self
        web.uiDelegate = self
        window = NSWindow(contentRect: web.frame, styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = "Bottle"
        window.contentMinSize = NSSize(width: 760, height: 560)
        window.isReleasedWhenClosed = false          // closing it keeps receiving; the Dock icon brings it back
        window.contentView = web
        window.center()
        window.setFrameAutosaveName("Bottle")
    }

    func load() {
        do {
            web.loadHTMLString(try String(contentsOf: folder.appendingPathComponent("index.html"), encoding: .utf8), baseURL: nil)
        } catch { NSAlert(error: error).runModal() }
    }

    // Only our own page may load here.
    func webView(_ w: WKWebView, decidePolicyFor a: WKNavigationAction, decisionHandler: @escaping @MainActor (WKNavigationActionPolicy) -> Void) {
        decisionHandler(a.request.url?.absoluteString == "about:blank" ? .allow : .cancel)
    }
    func webViewWebContentProcessDidTerminate(_ w: WKWebView) { load() }

    // MARK: the core

    func startCore() {
        let places = ["/Library/Developer/CommandLineTools/usr/bin/python3", "/opt/homebrew/bin/python3", "/usr/local/bin/python3"]
        guard let python = places.first(where: { FileManager.default.isExecutableFile(atPath: $0) }) else {
            return failed("Python wasn't found. Run xcode-select --install in Terminal, then open Bottle again.")
        }
        let p = Process(), input = Pipe(), output = Pipe()
        p.executableURL = URL(fileURLWithPath: python)
        p.arguments = ["-B", "-E", "-s", coreFile.path]
        p.standardInput = input
        p.standardOutput = output
        output.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            if d.isEmpty { h.readabilityHandler = nil }
            DispatchQueue.main.async { self?.received(d) }
        }
        p.terminationHandler = { [weak self] _ in
            DispatchQueue.main.async { self?.failed("Bottle's working part stopped. Quit and open the app again.") }
        }
        do { try p.run() } catch { return failed("Bottle's working part couldn't start: \(error.localizedDescription)") }
        core = p
        toCore = input.fileHandleForWriting
    }

    func failed(_ text: String) {
        status = "error"
        updateActivity()
        web.callAsyncJavaScript("window.fail(t)", arguments: ["t": text], in: nil, in: .page)
    }

    func received(_ d: Data) {
        buffer.append(d)
        while let end = buffer.firstIndex(of: 10) {
            let line = buffer[buffer.startIndex..<end]
            buffer = Data(buffer[(end + 1)...])
            guard let e = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any] else { continue }
            notice(e)
            web.callAsyncJavaScript("window.receive(e)", arguments: ["e": e], in: nil, in: .page)
            onEvent?(e)
        }
    }

    /// The parts of the news that concern the Mac itself. Done here because a hidden page can run slowly.
    func notice(_ e: [String: Any]) {
        switch e["event"] as? String {
        case "state":
            status = e["status"] as? String ?? "off"
            updateActivity()
        case "settings":
            let s = e["data"] as? [String: Any]
            keepAwake = s?["awake"] as? Bool ?? true
            sound = s?["sound"] as? Bool ?? true
            updateActivity()
        case "entry":
            guard e["new"] as? Bool == true, let m = e["item"] as? [String: Any],
                  m["watch"] as? Int == 1 || m["kind"] as? String == "notice" else { return }
            if sound { NSSound(named: "Glass")?.play() }
            if !NSApp.isActive {
                unseen += 1
                NSApp.dockTile.badgeLabel = String(unseen)
                NSApp.requestUserAttention(.informationalRequest)
            }
        default: break
        }
    }

    func updateActivity() {
        let live = ["on", "connecting", "waiting"].contains(status)
        let key = live ? (keepAwake ? "awake" : "live") : ""
        guard key != activityKey else { return }
        activityKey = key
        if let a = activity { ProcessInfo.processInfo.endActivity(a); activity = nil }
        if live {
            activity = ProcessInfo.processInfo.beginActivity(
                options: keepAwake ? [.userInitiatedAllowingIdleSystemSleep, .idleSystemSleepDisabled] : .userInitiatedAllowingIdleSystemSleep,
                reason: "Receiving Bottle messages")
        }
    }

    func tell(_ command: [String: Any]) {
        guard var d = try? JSONSerialization.data(withJSONObject: command) else { return }
        d.append(10)
        do { try toCore?.write(contentsOf: d) } catch { failed("Bottle's working part stopped. Quit and open the app again.") }
    }

    // MARK: requests from the page

    func userContentController(_ c: WKUserContentController, didReceive m: WKScriptMessage) {
        guard m.frameInfo.isMainFrame, let r = m.body as? [String: Any] else { return }
        if let command = r["core"] as? [String: Any], command["do"] as? String != "export" { tell(command) }
        if let s = r["copy"] as? String {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(s, forType: .string)
        }
        if let s = r["open"] as? String, let u = URL(string: s), ["http", "https"].contains(u.scheme?.lowercased() ?? "") {
            NSWorkspace.shared.open(u)
        }
        if r["export"] != nil { export() }
    }

    func export() {
        let p = NSSavePanel()
        p.nameFieldStringValue = "Bottle log.tsv"
        p.beginSheetModal(for: window) { [weak self] r in
            if r == .OK, let u = p.url { self?.tell(["do": "export", "path": u.path]) }
        }
    }

    // MARK: menus

    @objc func settings() { window.makeKeyAndOrderFront(nil); web.evaluateJavaScript("window.openSettings()") }
    @objc func find() { window.makeKeyAndOrderFront(nil); window.makeFirstResponder(web); web.evaluateJavaScript("document.getElementById('find').focus()") }
    @objc func site() { NSWorkspace.shared.open(URL(string: "http://bottle.mikage.to/")!) }

    func makeMenus() {
        let bar = NSMenu()
        func menu(_ title: String, _ items: [NSMenuItem]) -> NSMenu {
            let holder = NSMenuItem(), m = NSMenu(title: title)
            items.forEach(m.addItem)
            holder.submenu = m
            bar.addItem(holder)
            return m
        }
        func item(_ t: String, _ a: Selector, _ k: String = "", _ mine: Bool = false) -> NSMenuItem {
            let i = NSMenuItem(title: t, action: a, keyEquivalent: k)
            if mine { i.target = self }
            return i
        }
        let others = item("Hide Others", #selector(NSApplication.hideOtherApplications(_:)), "h")
        others.keyEquivalentModifierMask = [.command, .option]
        _ = menu("Bottle", [item("About Bottle", #selector(NSApplication.orderFrontStandardAboutPanel(_:))), .separator(),
                            item("Settings…", #selector(settings), ",", true), .separator(),
                            item("Hide Bottle", #selector(NSApplication.hide(_:)), "h"), others,
                            item("Show All", #selector(NSApplication.unhideAllApplications(_:))), .separator(),
                            item("Quit Bottle", #selector(NSApplication.terminate(_:)), "q")])
        _ = menu("File", [item("Export Log…", #selector(exportMenu), "e", true), item("Close Window", #selector(NSWindow.performClose(_:)), "w")])
        _ = menu("Edit", [item("Undo", Selector(("undo:")), "z"), item("Redo", Selector(("redo:")), "Z"), .separator(),
                          item("Cut", #selector(NSText.cut(_:)), "x"), item("Copy", #selector(NSText.copy(_:)), "c"),
                          item("Paste", #selector(NSText.paste(_:)), "v"), item("Select All", #selector(NSText.selectAll(_:)), "a"),
                          .separator(), item("Search the Log", #selector(find), "f", true)])
        NSApp.windowsMenu = menu("Window", [item("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m"),
                                            item("Zoom", #selector(NSWindow.performZoom(_:)))])
        NSApp.helpMenu = menu("Help", [item("Open Bottle's Website", #selector(site), "", true)])
        NSApp.mainMenu = bar
    }
    @objc func exportMenu() { window.makeKeyAndOrderFront(nil); export() }
}
