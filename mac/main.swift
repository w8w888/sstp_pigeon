import AppKit

let controller = Controller(coreFile: Bundle.main.resourceURL!.appendingPathComponent("bottle_core.py"))
NSApplication.shared.setActivationPolicy(.regular)
NSApplication.shared.delegate = controller
NSApplication.shared.run()
