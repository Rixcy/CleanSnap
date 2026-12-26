import AppKit
import ScreenCaptureKit

final class KeyPanel: NSPanel {
    override var canBecomeKey: Bool { true }
}

@MainActor
final class RegionCapture {
    private var panels: [NSPanel] = []
    private var monitor: Any?
    private var completion: ((CGImage?) -> Void)?

    func start(_ done: @escaping (CGImage?) -> Void) async throws {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        var frames: [(NSScreen, CGImage)] = []
        for screen in NSScreen.screens {
            guard let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32,
                  let display = content.displays.first(where: { $0.displayID == id }) else { continue }
            let filter = SCContentFilter(display: display, excludingWindows: [])
            let config = SCStreamConfiguration()
            config.width = Int((screen.frame.width * screen.backingScaleFactor).rounded())
            config.height = Int((screen.frame.height * screen.backingScaleFactor).rounded())
            config.showsCursor = false
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            frames.append((screen, image))
        }
        guard !frames.isEmpty else { throw CocoaError(.featureUnsupported) }
        completion = done
        // Freeze all displays before presenting any selection windows.
        for (screen, image) in frames {
            let panel = KeyPanel(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel],
                                 backing: .buffered, defer: false)
            panel.level = .screenSaver
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            panel.hidesOnDeactivate = false
            panel.acceptsMouseMovedEvents = true
            let view = RegionView(size: screen.frame.size, image: image)
            view.finish = { [weak self] in self?.close($0) }
            panel.contentView = view
            panel.setFrame(screen.frame, display: true)
            panel.orderFrontRegardless()
            panels.append(panel)
        }
        focus()?.window?.makeKey()
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .keyUp]) { [weak self] event in
            guard let view = self?.focus() else { return event }
            view.handle(event)
            return nil
        }
    }

    private func focus() -> RegionView? {
        let views = panels.compactMap { $0.contentView as? RegionView }
        return views.first { $0.dragging } ?? views.first { $0.window?.frame.contains(NSEvent.mouseLocation) == true } ?? views.first
    }

    func close(_ image: CGImage? = nil) {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        panels.forEach { $0.orderOut(nil) }
        panels.removeAll()
        let done = completion
        completion = nil
        done?(image)
    }
}

private final class RegionView: NSView {
    let image: CGImage
    private let bitmap: NSBitmapImageRep
    private var selection: Selection
    private var space = false
    var finish: ((CGImage?) -> Void)?
    var dragging: Bool { selection.anchor != nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    init(size: CGSize, image: CGImage) {
        self.image = image
        self.bitmap = NSBitmapImageRep(cgImage: image)
        selection = Selection(size: size, pixels: CGSize(width: image.width, height: image.height))
        super.init(frame: CGRect(origin: .zero, size: size))
        addTrackingArea(NSTrackingArea(rect: bounds, options: [.activeAlways, .mouseMoved, .mouseEnteredAndExited],
                                       owner: self, userInfo: nil))
    }
    required init?(coder: NSCoder) { fatalError() }

    override func viewDidMoveToWindow() {
        if let window {
            selection.cursor = selection.clamp(convert(window.mouseLocationOutsideOfEventStream, from: nil))
        }
    }

    override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
    override func mouseEntered(with event: NSEvent) { mouseMoved(with: event) }
    override func mouseExited(with event: NSEvent) { needsDisplay = true }
    override func mouseMoved(with event: NSEvent) {
        selection.move(to: convert(event.locationInWindow, from: nil),
                       square: event.modifierFlags.contains(.shift), reposition: space)
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        mouseMoved(with: event)
        selection.anchor = selection.cursor
    }
    override func mouseDragged(with event: NSEvent) { mouseMoved(with: event) }
    override func rightMouseDown(with event: NSEvent) { finish?(nil) }
    override func mouseUp(with event: NSEvent) { accept() }

    private func accept() {
        guard !selection.crop.isEmpty else {
            selection.anchor = nil
            needsDisplay = true
            return
        }
        finish?(image.cropping(to: selection.crop))
    }

    func handle(_ event: NSEvent) {
        if event.keyCode == 49 { space = event.type == .keyDown; return }
        guard event.type == .keyDown else { return }
        let step = event.modifierFlags.contains(.shift) ? 10 : 1
        switch event.keyCode {
        case 53: finish?(nil)
        case 36:
            if dragging { accept() } else { selection.anchor = selection.cursor }
        case 123: selection.nudge(x: -step, y: 0)
        case 124: selection.nudge(x: step, y: 0)
        case 125: selection.nudge(x: 0, y: step)
        case 126: selection.nudge(x: 0, y: -step)
        default:
            if event.charactersIgnoringModifiers?.lowercased() == "c" {
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(hex, forType: .string)
            }
        }
        needsDisplay = true
    }

    private var sample: CGPoint {
        let p = selection.pixel(selection.cursor)
        return CGPoint(x: min(p.x, selection.pixels.width - 1), y: min(p.y, selection.pixels.height - 1))
    }

    private var hex: String {
        guard let c = bitmap.colorAt(x: Int(sample.x), y: Int(sample.y))?.usingColorSpace(.sRGB) else { return "—" }
        let rgb = [c.redComponent, c.greenComponent, c.blueComponent].map { Int((min(1, max(0, $0)) * 255).rounded()) }
        return String(format: "#%02X%02X%02X", rgb[0], rgb[1], rgb[2])
    }

    override func draw(_ dirtyRect: NSRect) {
        NSGraphicsContext.current?.imageInterpolation = .none
        bitmap.draw(in: bounds, from: CGRect(origin: .zero, size: bitmap.size), operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        let r = selection.rect
        let mask = NSBezierPath(rect: bounds)
        mask.append(NSBezierPath(rect: r))
        mask.windingRule = .evenOdd
        NSColor.black.withAlphaComponent(0.28).setFill()
        mask.fill()
        guard dragging || window?.frame.contains(NSEvent.mouseLocation) == true else { return }

        let p = selection.cursor
        let lines = NSBezierPath()
        for x in dragging ? [r.minX, r.maxX] : [p.x] {
            lines.move(to: CGPoint(x: x, y: 0))
            lines.line(to: CGPoint(x: x, y: bounds.height))
        }
        for y in dragging ? [r.minY, r.maxY] : [p.y] {
            lines.move(to: CGPoint(x: 0, y: y))
            lines.line(to: CGPoint(x: bounds.width, y: y))
        }
        for (width, color) in [(CGFloat(2), NSColor.black), (CGFloat(1), NSColor.white)] {
            lines.lineWidth = width
            color.setStroke()
            lines.stroke()
        }
        let x = p.x + 162 > bounds.width ? p.x - 158 : p.x + 18
        let y = p.y + 202 > bounds.height ? p.y - 198 : p.y + 18
        let card = CGRect(x: max(0, x), y: max(0, y), width: 140, height: 180)
        NSColor.black.withAlphaComponent(0.9).setFill()
        NSBezierPath(roundedRect: card, xRadius: 8, yRadius: 8).fill()
        let loupe = CGRect(x: card.minX + 10, y: card.minY + 10, width: 120, height: 120)
        NSGraphicsContext.saveGraphicsState()
        NSBezierPath(rect: loupe).addClip()
        let zoom = CGRect(x: loupe.midX - (sample.x + 0.5) * 8, y: loupe.midY - (sample.y + 0.5) * 8,
                          width: selection.pixels.width * 8, height: selection.pixels.height * 8)
        bitmap.draw(in: zoom, from: CGRect(origin: .zero, size: bitmap.size), operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        NSGraphicsContext.restoreGraphicsState()
        NSColor.systemCyan.setStroke()
        NSBezierPath(rect: loupe.insetBy(dx: 56, dy: 56)).stroke()
        let crop = selection.crop
        let label = dragging ? "\(Int(crop.width)) × \(Int(crop.height)) px" : "\(Int(sample.x)), \(Int(sample.y))"
        ("\(label)\n\(hex)  C" as NSString).draw(at: CGPoint(x: loupe.minX, y: loupe.maxY + 6),
            withAttributes: [.font: NSFont.monospacedSystemFont(ofSize: 12, weight: .medium), .foregroundColor: NSColor.white])
    }
}
