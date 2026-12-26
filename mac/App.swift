// Starts bottle_core.py, passes news and commands between it and the window, and looks after what concerns the Mac itself.
import AppKit
import UserNotifications

final class Controller: NSObject, NSApplicationDelegate, UNUserNotificationCenterDelegate {
    let coreFile: URL, manualFile: URL
    private(set) lazy var manual = ManualWindow(manualFile)
    private(set) var ui: Interface!
    var core: Process?, toCore: FileHandle?
    var buffer = Data()
    var activity: NSObjectProtocol?, activityKey = ""
    var keepAwake = true, sound = true, notify = true, askedToNotify = false, status = "off", unseen = 0
    var onEvent: (([String: Any]) -> Void)?          // for the window check

    /// Shows a notification: title, text, and the view to open when it's clicked. The window check replaces it.
    lazy var alert: (String, String, String) -> Void = { [weak self] in self?.post($0, $1, opens: $2) }
    private let center = Bundle.main.bundleIdentifier == nil ? nil : UNUserNotificationCenter.current()

    init(coreFile: URL, manualFile: URL) { self.coreFile = coreFile; self.manualFile = manualFile }

    func start() {
        signal(SIGPIPE, SIG_IGN)
        center?.delegate = self
        makeMenus()
        ui = Interface { [weak self] what, d in self?.tell(d.merging(["do": what]) { $1 }) }
        ui.export = { [weak self] in self?.export() }
        ui.saveID = { [weak self] in self?.saveID() }
        ui.openID = { [weak self] in self?.openID() }
        startCore()
    }
    func applicationDidFinishLaunching(_ n: Notification) {
        start()
        ui.window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            self?.tell(["do": "woke"])
        }
    }

    func applicationShouldHandleReopen(_ s: NSApplication, hasVisibleWindows: Bool) -> Bool {
        ui.window.makeKeyAndOrderFront(nil)
        return true
    }
    func applicationSupportsSecureRestorableState(_ s: NSApplication) -> Bool { true }
    func applicationDidBecomeActive(_ n: Notification) {
        unseen = 0
        NSApp.dockTile.badgeLabel = nil
        center?.removeAllDeliveredNotifications()
    }
    func applicationWillTerminate(_ n: Notification) { ui.flush(); try? toCore?.close() }     // the core stops when its input ends

    // MARK: the core

    func startCore() {
        let places = ["/Library/Developer/CommandLineTools/usr/bin/python3", "/opt/homebrew/bin/python3", "/usr/local/bin/python3"]
        guard let python = places.first(where: { FileManager.default.isExecutableFile(atPath: $0) }) else {
            return failed("Python wasn't found. Run xcode-select --install in Terminal, then open Pigeon again.")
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
            DispatchQueue.main.async { self?.failed("Pigeon's working part stopped. Quit and open the app again.") }
        }
        do { try p.run() } catch { return failed("Pigeon's working part couldn't start: \(error.localizedDescription)") }
        core = p
        toCore = input.fileHandleForWriting
        tell(["do": "hello"])
    }

    func failed(_ text: String) {
        status = "error"
        updateActivity()
        ui.fail(text)
    }

    func received(_ d: Data) {
        buffer.append(d)
        while let end = buffer.firstIndex(of: 10) {
            let line = buffer[buffer.startIndex..<end]
            buffer = Data(buffer[(end + 1)...])
            guard let e = (try? JSONSerialization.jsonObject(with: line)) as? [String: Any] else { continue }
            notice(e)
            ui.receive(e)
            onEvent?(e)
        }
    }

    /// The parts of the news that concern the Mac itself.
    func notice(_ e: [String: Any]) {
        switch e["event"] as? String {
        case "state":
            status = e["status"] as? String ?? "off"
            updateActivity()
        case "settings":
            let s = e["data"] as? [String: Any]
            keepAwake = s?["awake"] as? Bool ?? true
            sound = s?["sound"] as? Bool ?? true
            notify = s?["notify"] as? Bool ?? true
            if notify, !askedToNotify, s?["watch"] as? [String] ?? [] != [] {      // asks only once there's something to notify about
                askedToNotify = true
                center?.requestAuthorization(options: [.alert, .badge]) { _, _ in }
            }
            updateActivity()
        case "entry":
            guard e["new"] as? Bool == true, let m = e["item"] as? [String: Any],
                  m["watch"] as? Int == 1 || m["kind"] as? String == "notice" else { return }
            if sound { NSSound(named: "Glass")?.play() }
            if !NSApp.isActive {
                unseen += 1
                NSApp.dockTile.badgeLabel = String(unseen)
                NSApp.requestUserAttention(.informationalRequest)
                if notify {
                    let official = m["kind"] as? String == "notice", channel = m["channel"] as? String ?? ""
                    alert(official ? "Notice from Bottle's admins" : "Flagged message" + (channel.isEmpty ? "" : " in \(channel)"),
                          String((m["text"] as? String ?? "").prefix(300)), official ? "all" : "watch")
                }
            }
        default: break
        }
    }

    // MARK: notifications

    private func post(_ title: String, _ text: String, opens view: String) {
        let c = UNMutableNotificationContent()
        c.title = title
        c.body = text
        c.threadIdentifier = "messages"
        c.userInfo = ["view": view]
        center?.requestAuthorization(options: [.alert, .badge]) { [weak self] ok, _ in         // only asks the first time
            if ok { self?.center?.add(UNNotificationRequest(identifier: UUID().uuidString, content: c, trigger: nil)) }
        }
    }
    func userNotificationCenter(_ c: UNUserNotificationCenter, didReceive r: UNNotificationResponse, withCompletionHandler done: @escaping () -> Void) {
        let view = r.notification.request.content.userInfo["view"] as? String ?? "all"
        DispatchQueue.main.async { self.ui.open(view); done() }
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
        do { try toCore?.write(contentsOf: d) } catch { failed("Pigeon's working part stopped. Quit and open the app again.") }
    }

    func export() {
        let p = NSSavePanel()
        p.nameFieldStringValue = "Pigeon log.tsv"
        ui.window.makeKeyAndOrderFront(nil)
        p.beginSheetModal(for: ui.window) { [weak self] r in
            if r == .OK, let u = p.url { self?.tell(["do": "export", "path": u.path]) }
        }
    }

    func saveID() {
        let p = NSSavePanel()
        p.nameFieldStringValue = "Pigeon ID.pigeonid"
        ui.window.makeKeyAndOrderFront(nil)
        p.beginSheetModal(for: ui.window) { [weak self] r in
            if r == .OK, let u = p.url { self?.tell(["do": "export_id", "path": u.path]) }
        }
    }
    func openID() {
        let p = NSOpenPanel()
        p.message = "Choose the file you made with Export ID on your other computer."
        p.prompt = "Import"
        ui.window.makeKeyAndOrderFront(nil)
        p.beginSheetModal(for: ui.window) { [weak self] r in
            if r == .OK, let u = p.url { self?.tell(["do": "import_id", "path": u.path]) }
        }
    }

    // MARK: menus

    @objc func settings() { ui.settings.makeKeyAndOrderFront(nil) }
    @objc func help() { manual.makeKeyAndOrderFront(nil) }
    @objc func find() {
        if let m = NSApp.keyWindow as? ManualWindow { return m.find() }
        ui.window.makeKeyAndOrderFront(nil); ui.search.beginSearchInteraction()
    }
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
        _ = menu("Pigeon", [item("About Pigeon", #selector(NSApplication.orderFrontStandardAboutPanel(_:))), .separator(),
                            item("Settings…", #selector(settings), ",", true), .separator(),
                            item("Hide Pigeon", #selector(NSApplication.hide(_:)), "h"), others,
                            item("Show All", #selector(NSApplication.unhideAllApplications(_:))), .separator(),
                            item("Quit Pigeon", #selector(NSApplication.terminate(_:)), "q")])
        _ = menu("File", [item("Export Log…", #selector(exportMenu), "e", true), .separator(),
                          item("Export ID…", #selector(exportID), "", true), item("Import ID…", #selector(importID), "", true), .separator(), item("Close Window", #selector(NSWindow.performClose(_:)), "w")])
        _ = menu("Edit", [item("Undo", Selector(("undo:")), "z"), item("Redo", Selector(("redo:")), "Z"), .separator(),
                          item("Cut", #selector(NSText.cut(_:)), "x"), item("Copy", #selector(NSText.copy(_:)), "c"),
                          item("Paste", #selector(NSText.paste(_:)), "v"), item("Select All", #selector(NSText.selectAll(_:)), "a"),
                          .separator(), item("Search the Log", #selector(find), "f", true)])
        let full = item("Enter Full Screen", #selector(NSWindow.toggleFullScreen(_:)), "f"), side = item("Show Sidebar", #selector(NSSplitViewController.toggleSidebar(_:)), "s")
        full.keyEquivalentModifierMask = [.command, .control]; side.keyEquivalentModifierMask = [.command, .control]
        _ = menu("View", [side, .separator(), full])
        NSApp.windowsMenu = menu("Window", [item("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m"),
                                            item("Zoom", #selector(NSWindow.performZoom(_:)))])
        NSApp.helpMenu = menu("Help", [item("Pigeon Manual", #selector(help), "?", true), .separator(), item("Open Bottle's Website", #selector(site), "", true)])
        NSApp.mainMenu = bar
    }
    @objc func exportMenu() { export() }
    @objc func exportID() { ui.exportID() }
    @objc func importID() { ui.importID() }
}
