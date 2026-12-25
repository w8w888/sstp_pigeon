import AppKit

let resources = Bundle.main.resourceURL!
let controller = Controller(folder: resources, coreFile: resources.appendingPathComponent("bottle_core.py"))
NSApplication.shared.setActivationPolicy(.regular)
NSApplication.shared.delegate = controller
NSApplication.shared.run()
