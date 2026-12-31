import AppKit
import ScreenCaptureKit

final class KeyPanel: NSPanel {
    override var canBecomeKey: Bool { true }
}

enum CaptureTarget {
    case image(CGImage)
    /// An area of a display in points, and its size in pixels.
    case region(SCDisplay, CGRect, CGSize)
    case window(SCWindow)
}

@MainActor
final class RegionCapture {
    private var panels: [NSPanel] = []
    private var monitor: Any?
    private var completion: CheckedContinuation<CaptureTarget?, Never>?
    fileprivate var mode = SelectionMode() { didSet { panels.forEach { $0.contentView?.needsDisplay = true } } }

    /// Returns nil when cancelled. A recording gets the chosen region or window, a screenshot its image.
    func select(recording: Bool, shadow: Bool) async throws -> CaptureTarget? {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        let windows = Self.frontToBack(content.windows)
        var frames: [(NSScreen, SCDisplay, CGImage)] = []
        for screen in NSScreen.screens {
            guard let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32,
                  let display = content.displays.first(where: { $0.displayID == id }) else { continue }
            let filter = SCContentFilter(display: display, excludingWindows: [])
            let config = SCStreamConfiguration()
            config.width = Int((screen.frame.width * screen.backingScaleFactor).rounded())
            config.height = Int((screen.frame.height * screen.backingScaleFactor).rounded())
            config.showsCursor = false
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            frames.append((screen, display, image))
        }
        guard !frames.isEmpty else { throw CocoaError(.featureUnsupported) }
        mode = SelectionMode()
        // Freeze all displays before presenting any selection windows.
        for (screen, display, image) in frames {
            let panel = KeyPanel(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel],
                                 backing: .buffered, defer: false)
            panel.level = .screenSaver
            panel.animationBehavior = .none // A fading overlay would show in the first frames of a recording.
            panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            panel.hidesOnDeactivate = false
            panel.acceptsMouseMovedEvents = true
            let view = RegionView(size: screen.frame.size, image: image, owner: self, recording: recording)
            let origin = CGDisplayBounds(display.displayID).origin
            view.windows = windows.map { ($0, $0.frame.offsetBy(dx: -origin.x, dy: -origin.y)) }
            view.finish = { [weak self] in self?.close($0) }
            view.region = { .region(display, $0, $1) }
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
        let target = await withCheckedContinuation { completion = $0 }
        guard !recording, case .window(let window) = target else { return target }
        let image = try await Self.image(of: window)
        return .image(shadow ? try WindowShadow().render(image) : image)
    }

    // The window server lists windows front to back. ScreenCaptureKit does not promise an order.
    private static func frontToBack(_ windows: [SCWindow]) -> [SCWindow] {
        let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[CFString: Any]] ?? []
        return list.compactMap { info in
            // Skip the Dock, menu bar and other system layers above app windows.
            guard let id = info[kCGWindowNumber] as? CGWindowID, let layer = info[kCGWindowLayer] as? Int,
                  0..<Int(CGWindowLevelForKey(.dockWindow)) ~= layer,
                  (info[kCGWindowAlpha] as? Double ?? 1) > 0 else { return nil }
            return windows.first { $0.windowID == id }
        }
    }

    /// Captures the window itself, including parts behind other windows.
    private static func image(of window: SCWindow) async throws -> CGImage {
        let filter = SCContentFilter(desktopIndependentWindow: window)
        let config = SCStreamConfiguration()
        config.width = Int(filter.pixels.width)
        config.height = Int(filter.pixels.height)
        config.ignoreShadowsSingleWindow = true
        config.showsCursor = false
        return try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
    }

    private func focus() -> RegionView? {
        let views = panels.compactMap { $0.contentView as? RegionView }
        return views.first { $0.dragging } ?? views.first { $0.window?.frame.contains(NSEvent.mouseLocation) == true } ?? views.first
    }

    func close(_ target: CaptureTarget? = nil) {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        panels.forEach { $0.orderOut(nil) }
        panels.removeAll()
        let done = completion
        completion = nil
        done?.resume(returning: target)
    }
}

private final class RegionView: NSView {
    let image: CGImage
    private let bitmap: NSBitmapImageRep
    private var selection: Selection
    private unowned let owner: RegionCapture
    private let recording: Bool
    private var pressed: CGWindowID?
    var windows: [(window: SCWindow, frame: CGRect)] = []
    var region: ((CGRect, CGSize) -> CaptureTarget)?
    var finish: ((CaptureTarget?) -> Void)?
    var dragging: Bool { selection.anchor != nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    init(size: CGSize, image: CGImage, owner: RegionCapture, recording: Bool) {
        self.owner = owner
        self.recording = recording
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
        // A macOS prompt can take the keyboard while the overlay is up.
        if window?.isKeyWindow == false { window?.makeKey() }
        owner.mode.pointerMoved()
        selection.move(to: convert(event.locationInWindow, from: nil),
                       square: event.modifierFlags.contains(.shift), reposition: owner.mode.moving)
        needsDisplay = true
    }

    override func mouseDown(with event: NSEvent) {
        mouseMoved(with: event)
        if owner.mode.picking { pressed = hovered?.window.windowID } else { selection.anchor = selection.cursor }
    }
    override func mouseDragged(with event: NSEvent) { mouseMoved(with: event) }
    override func rightMouseDown(with event: NSEvent) { finish?(nil) }
    override func mouseUp(with event: NSEvent) {
        if !owner.mode.picking { accept() }
        else if let pressed, pressed == hovered?.window.windowID { accept() }
        pressed = nil
    }

    private var hovered: (window: SCWindow, frame: CGRect)? {
        windows.first { $0.frame.contains(selection.cursor) }
    }

    private func accept() {
        if owner.mode.picking {
            if let hovered { finish?(.window(hovered.window)) }
            return
        }
        guard !selection.crop.isEmpty else {
            selection.anchor = nil
            needsDisplay = true
            return
        }
        finish?(recording ? region?(selection.rect, selection.crop.size) : image.cropping(to: selection.crop).map { .image($0) })
    }

    func handle(_ event: NSEvent) {
        if event.keyCode == 49 {
            if event.type == .keyUp { owner.mode.releaseSpace() }
            else if !event.isARepeat { owner.mode.pressSpace(dragging: dragging) }
            if owner.mode.picking { selection.anchor = nil }
            return
        }
        guard event.type == .keyDown else { return }
        let step = event.modifierFlags.contains(.shift) ? 10 : 1
        switch event.keyCode {
        case 53: finish?(nil)
        case 36:
            if dragging || owner.mode.picking { accept() } else { selection.anchor = selection.cursor }
        case 123: selection.nudge(x: -step, y: 0)
        case 124: selection.nudge(x: step, y: 0)
        case 125: selection.nudge(x: 0, y: step)
        case 126: selection.nudge(x: 0, y: -step)
        default:
            if !owner.mode.picking && event.charactersIgnoringModifiers?.lowercased() == "c" {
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
        let pointed = window?.frame.contains(NSEvent.mouseLocation) == true
        let picking = owner.mode.picking
        let r = picking ? (pointed ? hovered?.frame.intersection(bounds) ?? .zero : .zero) : selection.rect
        let mask = NSBezierPath(rect: bounds)
        mask.append(NSBezierPath(rect: r))
        mask.windingRule = .evenOdd
        NSColor.black.withAlphaComponent(0.28).setFill()
        mask.fill()
        guard dragging || pointed else { return }
        defer { if !dragging { drawHint() } }
        if picking {
            NSColor.systemCyan.setStroke()
            let outline = NSBezierPath(rect: r.insetBy(dx: 1.5, dy: 1.5))
            outline.lineWidth = 3
            if !r.isEmpty { outline.stroke() }
            return
        }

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

    private func drawHint() {
        let action = recording ? "record" : "capture"
        let tips = owner.mode.picking ? ["Click a window to \(action)", "Space for area"]
            : ["Drag to \(action)", "Space for window"] + (recording ? [] : ["C for hex"])
        let text = NSAttributedString(string: (tips + ["Esc to cancel"]).joined(separator: "  •  "),
            attributes: [.font: NSFont.systemFont(ofSize: 13, weight: .medium), .foregroundColor: NSColor.white])
        let size = text.size()
        // Below the menu bar and any camera notch.
        let top = max(24, window?.screen?.safeAreaInsets.top ?? 0) + 16
        let pill = CGRect(x: bounds.midX - size.width / 2 - 16, y: top, width: size.width + 32, height: size.height + 14)
        NSColor.black.withAlphaComponent(0.9).setFill()
        NSBezierPath(roundedRect: pill, xRadius: pill.height / 2, yRadius: pill.height / 2).fill()
        text.draw(at: CGPoint(x: pill.minX + 16, y: pill.minY + 7))
    }
}
