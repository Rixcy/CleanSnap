import Foundation
#if canImport(CoreGraphics)
import CoreGraphics
#endif

enum DragAction: Equatable {
    case none
    case swipe
    case external
    case pin
}

enum Corner: String, Codable, CaseIterable {
    case topLeft = "Top left", topRight = "Top right"
    case bottomLeft = "Bottom left", bottomRight = "Bottom right"

    var left: Bool { self == .topLeft || self == .bottomLeft }
    var top: Bool { self == .topLeft || self == .topRight }

    func edgePush(_ dx: CGFloat) -> CGFloat { left ? -dx : dx }
    func dismisses(_ dx: CGFloat) -> Bool { edgePush(dx) >= 50 }

    func dragAction(dx: CGFloat, dy: CGFloat, pinModifier: Bool) -> DragAction {
        guard hypot(dx, dy) > 6 else { return .none }
        if pinModifier { return .pin }
        let push = edgePush(dx)
        if push > 0 && push > abs(dy) * 0.75 { return .swipe }
        return .external
    }
}

struct Shortcut: Codable, Equatable {
    var code: UInt32 = 1
    var modifiers: UInt32 = 0x1800 // Carbon controlKey | optionKey
    var label = "Control + Option + S"

    static let record = Shortcut(code: 23, label: "Control + Option + 5")
}

struct Settings: Codable {
    var shortcut = Shortcut()
    var folder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Pictures/CleanSnap")
    var autoSave = true
    var autoCopy = true
    var jpeg = false
    var corner = Corner.bottomLeft
    var timeout = 0
    var login = false
    // Preferences saved before window shadows have no value for this key.
    private var savedWindowShadow: Bool?
    var windowShadow: Bool {
        get { savedWindowShadow ?? true }
        set { savedWindowShadow = newValue }
    }
}

// View points and source pixels both start at the top left. Round edges
// independently so the loupe, dimension label and saved crop agree.
struct Selection {
    let size: CGSize
    let pixels: CGSize
    var cursor = CGPoint.zero
    var anchor: CGPoint?

    func clamp(_ p: CGPoint) -> CGPoint {
        CGPoint(x: min(size.width, max(0, p.x)), y: min(size.height, max(0, p.y)))
    }

    func pixel(_ p: CGPoint) -> CGPoint {
        CGPoint(x: (p.x * pixels.width / size.width).rounded(),
                y: (p.y * pixels.height / size.height).rounded())
    }

    var crop: CGRect {
        guard let anchor else { return .zero }
        let a = pixel(anchor), b = pixel(cursor)
        return CGRect(x: min(a.x, b.x), y: min(a.y, b.y),
                      width: abs(a.x - b.x), height: abs(a.y - b.y))
    }

    var rect: CGRect {
        let r = crop
        return CGRect(x: r.minX * size.width / pixels.width, y: r.minY * size.height / pixels.height,
                      width: r.width * size.width / pixels.width, height: r.height * size.height / pixels.height)
    }

    mutating func move(to point: CGPoint, square: Bool, reposition: Bool) {
        let p = clamp(point)
        guard let a = anchor else { cursor = p; return }
        if reposition {
            let dx = min(size.width - max(a.x, cursor.x), max(-min(a.x, cursor.x), p.x - cursor.x))
            let dy = min(size.height - max(a.y, cursor.y), max(-min(a.y, cursor.y), p.y - cursor.y))
            anchor = CGPoint(x: a.x + dx, y: a.y + dy)
            cursor = CGPoint(x: cursor.x + dx, y: cursor.y + dy)
        } else if square {
            let side = min(abs(p.x - a.x), abs(p.y - a.y))
            cursor = CGPoint(x: a.x + (p.x < a.x ? -side : side), y: a.y + (p.y < a.y ? -side : side))
        } else {
            cursor = p
        }
    }

    mutating func nudge(x: Int, y: Int) {
        cursor = clamp(CGPoint(x: cursor.x + CGFloat(x) * size.width / pixels.width,
                               y: cursor.y + CGFloat(y) * size.height / pixels.height))
    }
}

/// Space moves a drag. Tapped, or pressed before a drag, it switches between areas and windows.
struct SelectionMode {
    private(set) var picking = false
    private(set) var moving = false
    private var moved = false

    mutating func pressSpace(dragging: Bool) {
        if dragging { moving = true; moved = false } else { picking.toggle() }
    }
    mutating func pointerMoved() { if moving { moved = true } }
    mutating func releaseSpace() {
        if moving && !moved { picking = true }
        moving = false
    }
}

/// H.264 needs even dimensions, and Macs encode it up to 4096 × 2304. Larger captures shrink to fit.
/// Small and odd ones are padded, without reading outside the selection.
struct RecordingLayout {
    let content: CGSize
    let frame: CGSize

    init(source: CGSize, margin: CGFloat = 0) {
        let scale = min(1, (4096 - 2 * margin) / max(source.width, source.height),
                        (2304 - 2 * margin) / min(source.width, source.height))
        content = CGSize(width: (source.width * scale).rounded(), height: (source.height * scale).rounded())
        func pad(_ length: CGFloat) -> CGFloat { max(64, (length / 2).rounded(.up) * 2 + 2 * margin) }
        frame = CGSize(width: pad(content.width), height: pad(content.height))
    }
}

enum Storage {
    static func save(_ data: Data, folder: URL, jpeg: Bool, date: Date = Date()) throws -> URL {
        try place(in: folder, extension: jpeg ? "jpg" : "png", date: date) { try data.write(to: $0, options: .withoutOverwriting) }
    }

    /// Finds a free name for a capture. `write` must fail rather than replace a file.
    static func place(in folder: URL, extension type: String, date: Date = Date(), write: (URL) throws -> Void) throws -> URL {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = "yyyy-MM-dd HH.mm.ss.SSS"
        let base = "CleanSnap " + formatter.string(from: date)
        var index = 0
        while true {
            let name = index == 0 ? base : "\(base) (\(index))"
            let url = folder.appendingPathComponent(name).appendingPathExtension(type)
            do {
                try write(url)
                return url
            } catch let error as NSError
                where error.domain == NSCocoaErrorDomain && error.code == NSFileWriteFileExistsError {
                index += 1
            }
        }
    }
}
