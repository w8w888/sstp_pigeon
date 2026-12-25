// Makes the app's icon from a square picture: swift icon.swift <picture> <folder.iconset>
import AppKit
let from = CommandLine.arguments[1], out = CommandLine.arguments[2]
let picture = NSBitmapImageRep(data: try! Data(contentsOf: URL(fileURLWithPath: from)))!.cgImage!
func draw(_ px: Int, _ name: String) {
    let r = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4,
                             hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    let g = NSGraphicsContext(bitmapImageRep: r)!, c = g.cgContext, u = CGFloat(px) / 1024
    let tile = CGRect(x: 100 * u, y: 100 * u, width: 824 * u, height: 824 * u)      // the size and corners macOS icons use
    c.interpolationQuality = .high
    c.addPath(CGPath(roundedRect: tile, cornerWidth: 185 * u, cornerHeight: 185 * u, transform: nil))
    c.clip()
    c.draw(picture, in: tile)
    g.flushGraphics()
    try! r.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: out + "/" + name))
}
// No 16 or 32: macOS puts a grey border around those, but shrinks the larger ones cleanly.
for s in [128, 256, 512] { draw(s, "icon_\(s)x\(s).png"); draw(s * 2, "icon_\(s)x\(s)@2x.png") }
