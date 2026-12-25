// Draws the app's icon (a bottle on water, with a note inside): swift icon.swift <folder.iconset>
import AppKit
let out = CommandLine.arguments[1]
func draw(_ px: Int, _ name: String) {
    let r = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4,
                             hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: r)
    let t = NSAffineTransform(); t.scale(by: CGFloat(px) / 100); t.concat()
    let tile = NSBezierPath(roundedRect: NSRect(x: 10, y: 10, width: 80, height: 80), xRadius: 18, yRadius: 18)
    NSGradient(starting: NSColor(srgbRed: 0.98, green: 0.90, blue: 0.74, alpha: 1), ending: NSColor(srgbRed: 0.55, green: 0.80, blue: 0.86, alpha: 1))!.draw(in: tile, angle: -90)
    tile.addClip()
    NSGraphicsContext.saveGraphicsState()
    let turn = NSAffineTransform(); turn.translateX(by: 50, yBy: 47); turn.rotate(byDegrees: -28); turn.concat()
    let b = NSBezierPath()
    b.move(to: NSPoint(x: -13, y: -28)); b.line(to: NSPoint(x: 13, y: -28)); b.line(to: NSPoint(x: 13, y: 6))
    b.curve(to: NSPoint(x: 5, y: 20), controlPoint1: NSPoint(x: 13, y: 14), controlPoint2: NSPoint(x: 5, y: 14))
    b.line(to: NSPoint(x: 5, y: 30)); b.line(to: NSPoint(x: -5, y: 30)); b.line(to: NSPoint(x: -5, y: 20))
    b.curve(to: NSPoint(x: -13, y: 6), controlPoint1: NSPoint(x: -5, y: 14), controlPoint2: NSPoint(x: -13, y: 14)); b.close()
    b.lineJoinStyle = .round; b.lineWidth = 3
    NSColor(srgbRed: 0.80, green: 0.95, blue: 0.90, alpha: 0.85).setFill(); b.fill()
    NSColor(srgbRed: 1, green: 0.98, blue: 0.92, alpha: 1).setFill(); NSBezierPath(rect: NSRect(x: -7, y: -20, width: 14, height: 22)).fill()
    NSColor(srgbRed: 0.45, green: 0.50, blue: 0.52, alpha: 1).setFill()
    for y in [-4, -9, -14] { NSBezierPath(rect: NSRect(x: -4.5, y: CGFloat(y), width: 9, height: 1.6)).fill() }
    NSColor(srgbRed: 0.05, green: 0.36, blue: 0.42, alpha: 1).setStroke(); b.stroke()
    NSColor(srgbRed: 0.68, green: 0.45, blue: 0.27, alpha: 1).setFill()
    NSBezierPath(roundedRect: NSRect(x: -4.5, y: 29, width: 9, height: 7), xRadius: 1.5, yRadius: 1.5).fill()
    NSGraphicsContext.restoreGraphicsState()
    let w = NSBezierPath(); w.move(to: NSPoint(x: 0, y: 30))
    for i in 0..<4 { let x = CGFloat(i) * 25; w.curve(to: NSPoint(x: x + 25, y: 30), controlPoint1: NSPoint(x: x + 9, y: 38), controlPoint2: NSPoint(x: x + 16, y: 22)) }
    w.line(to: NSPoint(x: 100, y: 0)); w.line(to: NSPoint(x: 0, y: 0)); w.close()
    NSColor(srgbRed: 0.05, green: 0.45, blue: 0.53, alpha: 0.88).setFill(); w.fill()
    try! r.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out + "/" + name))
}
for s in [16, 32, 128, 256, 512] { draw(s, "icon_\(s)x\(s).png"); draw(s * 2, "icon_\(s)x\(s)@2x.png") }
