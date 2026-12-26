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
assert(saved.corner == .topRight && saved.folder == folder && saved.shortcut == Shortcut())
print("Passed selection, nudging, corner gestures, file collisions, formats and preferences")
