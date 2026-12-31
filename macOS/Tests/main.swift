import Foundation
#if canImport(CoreGraphics)
import CoreGraphics
#endif

for scale in [1.0, 1.5, 2.0] {
    var s = Selection(size: CGSize(width: 800, height: 600),
                      pixels: CGSize(width: 800 * scale, height: 600 * scale))
    assert(s.crop.isEmpty)
    s.anchor = CGPoint(x: 400, y: 300)
    s.move(to: CGPoint(x: 200, y: 100), square: false, reposition: false)
    assert(s.crop == CGRect(x: 200 * scale, y: 100 * scale, width: 200 * scale, height: 200 * scale))
    let original = s.crop.size
    s.move(to: CGPoint(x: 900, y: 700), square: false, reposition: true)
    assert(s.crop.size == original && s.rect.maxX == 800 && s.rect.maxY == 600)
    s.nudge(x: 1, y: 10)
    assert(s.crop.width == original.width - 1 && s.crop.height == original.height - 10)
    s.move(to: CGPoint(x: -20, y: 400), square: true, reposition: false)
    assert(s.crop.width == s.crop.height && s.rect.width == 200)
}
assert(Corner.topLeft.dismisses(-60) && !Corner.topRight.dismisses(-60))
assert(Corner.bottomRight.dismisses(50) && !Corner.bottomLeft.dismisses(50))
assert(Corner.bottomLeft.dragAction(dx: 3, dy: 2, pinModifier: false) == .none)
assert(Corner.bottomLeft.dragAction(dx: 12, dy: 8, pinModifier: false) == .external)
assert(Corner.bottomLeft.dragAction(dx: -3, dy: 12, pinModifier: false) == .external)
assert(Corner.bottomLeft.dragAction(dx: -12, dy: 2, pinModifier: false) == .swipe)
assert(Corner.bottomLeft.dragAction(dx: 12, dy: 8, pinModifier: true) == .pin)
assert(Corner.bottomRight.dragAction(dx: -12, dy: 4, pinModifier: false) == .external)
assert(Corner.bottomRight.dragAction(dx: 12, dy: 2, pinModifier: false) == .swipe)
assert(Corner.bottomRight.dragAction(dx: -12, dy: 4, pinModifier: true) == .pin)
// Space held through a drag moves it. A tap switches to windows, and a second tap goes back.
var mode = SelectionMode()
mode.pressSpace(dragging: true)
mode.pointerMoved()
assert(mode.moving && !mode.picking)
mode.releaseSpace()
assert(!mode.moving && !mode.picking)
mode.pressSpace(dragging: true)
mode.releaseSpace()
assert(mode.picking && !mode.moving)
mode.pressSpace(dragging: false)
mode.releaseSpace()
assert(!mode.picking)
for (source, content, frame) in [
    ((641, 480), (641, 480), (642, 480)), ((3, 200), (3, 200), (64, 200)),
    ((6016, 3384), (4096, 2304), (4096, 2304)), ((1440, 5120), (1152, 4096), (1152, 4096))
] {
    let layout = RecordingLayout(source: CGSize(width: source.0, height: source.1))
    assert(layout.content == CGSize(width: content.0, height: content.1))
    assert(layout.frame == CGSize(width: frame.0, height: frame.1))
}
let framed = RecordingLayout(source: CGSize(width: 2160, height: 3840), margin: 80)
assert(framed.frame.width <= 2304 && framed.frame.height <= 4096)
assert(framed.content.width == 2144 && framed.frame.height >= framed.content.height + 160)
let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
defer { try? FileManager.default.removeItem(at: folder) }
let now = Date()
let first = try Storage.save(Data([1]), folder: folder, jpeg: false, date: now)
let next = try Storage.save(Data([2]), folder: folder, jpeg: false, date: now)
let jpg = try Storage.save(Data([3]), folder: folder, jpeg: true, date: now)
let bytes = try Data(contentsOf: first)
assert(first != next && bytes == Data([1]) && first.pathExtension == "png" && jpg.pathExtension == "jpg")
var settings = Settings()
settings.corner = .topRight
settings.folder = folder
let saved = try JSONDecoder().decode(Settings.self, from: JSONEncoder().encode(settings))
assert(saved.corner == .topRight && saved.folder == folder && saved.shortcut == Shortcut() && saved.windowShadow)
settings.windowShadow = false
let disabled = try JSONDecoder().decode(Settings.self, from: JSONEncoder().encode(settings))
assert(!disabled.windowShadow)
print("Passed selection, nudging, corner gestures, file collisions, formats and preferences")

#if canImport(SwiftUI)
import SwiftUI

// Start letterboxed. Enlarging around a point keeps it under the pointer even
// as the image grows to fill the width. A pan cannot reveal empty margins.
var viewport = MarkupViewport(pixels: CGSize(width: 640, height: 480))
viewport.resize(CGSize(width: 500, height: 240))
assert(viewport.pixel(CGPoint(x: 80, y: 180)) == CGPoint(x: 160, y: 360))
viewport.magnify(to: 4, around: UnitPoint(x: 0.25, y: 0.75))
assert(viewport.pixel(CGPoint(x: 170, y: 180)) == CGPoint(x: 160, y: 360))
viewport.move(to: CGSize(width: -130, height: 900))
assert(viewport.pixel(CGPoint(x: 100, y: 66)) == CGPoint(x: 310, y: 33))
viewport.resize(CGSize(width: 250, height: 120))
assert(viewport.pixel(CGPoint(x: 50, y: 33)) == CGPoint(x: 310, y: 33))
viewport.magnify(to: 1)
assert(viewport.imageRect == CGRect(x: 0, y: 0, width: 160, height: 120))

let canvas = CGContext(data: nil, width: 317, height: 183, bitsPerComponent: 8, bytesPerRow: 0,
                       space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
canvas.setFillColor(CGColor(gray: 1, alpha: 1))
canvas.fill(CGRect(x: 0, y: 0, width: 317, height: 183))
let source = canvas.makeImage()!
let shadowed = NSBitmapImageRep(cgImage: try WindowShadow().render(source))
let inset = (shadowed.pixelsHigh - source.height) / 2
func brightness(_ y: Int) -> CGFloat { shadowed.colorAt(x: 100, y: y)!.usingColorSpace(.sRGB)!.redComponent }
assert(inset > 0 && shadowed.pixelsWide == source.width + 2 * inset)
assert(brightness(inset) > 0.99 && brightness(inset + source.height - 1) > 0.99)
assert(brightness(inset + source.height) < brightness(inset - 1) && brightness(inset - 1) < brightness(0))
var line = Path()
line.move(to: CGPoint(x: 16, y: 20))
line.addLine(to: CGPoint(x: 90, y: 20))
let marked = Markup(image: source, marks: [
    .stroke(line, .red), .stroke(Path(ellipseIn: CGRect(x: 100, y: 30, width: 80, height: 50)), .blue),
    .text("Note", CGPoint(x: 210, y: 110), .white)
]).pixels!
let options = try await ImageExport.measure(marked)
assert(options[.jpeg(92)] != options[.jpeg(45)])
for choice in ImageExport.choices {
    let data = options[choice]!
    let path = try Storage.save(data, folder: folder, jpeg: choice != .png)
    let reopened = try Data(contentsOf: path)
    let decoded = NSBitmapImageRep(data: reopened)!
    assert(reopened == data && decoded.pixelsWide == 317 && decoded.pixelsHigh == 183)
    if choice == .png {
        func sample(_ x: Int, _ y: Int) -> NSColor { decoded.colorAt(x: x, y: y)!.usingColorSpace(.sRGB)! }
        assert(sample(50, 20).greenComponent < 0.5 && sample(140, 30).redComponent < 0.5)
        assert(sample(211, 111).blueComponent < 0.5 && sample(50, 163).greenComponent > 0.95)
    }
}
let undone = Markup(image: source, marks: []).pixels!
let original = try ImageExport.png.encode(undone)
assert(NSBitmapImageRep(data: original)!.colorAt(x: 50, y: 20)!.usingColorSpace(.sRGB)!.greenComponent > 0.95)
print("Reopened the measured PNG and JPEG copies, checked mark placement and the unmarked source")

// Use a known cutout so this check does not depend on which subjects the installed Vision model detects.
canvas.clear(CGRect(x: 0, y: 0, width: 317, height: 183))
canvas.fillEllipse(in: CGRect(x: 130, y: 60, width: 80, height: 80))
var erase = Path()
erase.move(to: CGPoint(x: 120, y: 64))
erase.addLine(to: CGPoint(x: 200, y: 64))
var dab = Path()
dab.move(to: CGPoint(x: 175, y: 64))
dab.addLine(to: CGPoint(x: 175, y: 64))
let cutout = Markup(image: source, marks: [
    .stroke(line, .red), .edge(line, diameter: 12, restore: false),
    .edge(erase, diameter: 12, restore: false), .edge(dab, diameter: 6, restore: true)
], cutout: canvas.makeImage()!).pixels!
let transparent = try await ImageExport.measure(cutout, formats: [.png])
let reopened = NSBitmapImageRep(data: transparent[.png]!)!
assert(transparent.count == 1 && reopened.pixelsWide == 317 && reopened.pixelsHigh == 183)
assert(reopened.colorAt(x: 20, y: 80)!.alphaComponent == 0)
assert(reopened.colorAt(x: 150, y: 80)!.alphaComponent == 1)
assert(reopened.colorAt(x: 50, y: 20)!.alphaComponent == 1)
assert(reopened.colorAt(x: 158, y: 64)!.alphaComponent == 0)
assert(reopened.colorAt(x: 175, y: 64)!.alphaComponent == 1)
assert(reopened.colorAt(x: 158, y: 119)!.alphaComponent == 1)
print("Reopened a transparent PNG with an erased stroke, a restored dab and intact ink")
#endif
