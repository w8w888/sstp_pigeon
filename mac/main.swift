import AppKit

let resources = Bundle.main.resourceURL!
let controller = Controller(coreFile: resources.appendingPathComponent("bottle_core.py"), manualFile: resources.appendingPathComponent("MANUAL.md"))
NSApplication.shared.setActivationPolicy(.regular)
NSApplication.shared.delegate = controller
NSApplication.shared.run()
